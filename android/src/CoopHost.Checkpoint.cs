using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using UnityEngine;

namespace PVZCard.Coop.Android;

internal sealed partial class CoopHost
{
    internal const int MaxSaveNameLength = 32;
    internal sealed record Checkpoint(string Id, CoopCheckpoint.Point Point, string[] Members,
        Dictionary<string, string>? Backups = null, Dictionary<string, string[]>? Aliases = null, int[]? TeamRelics = null);
    internal sealed record SavedSlot(string SlotId, string Name, DateTimeOffset SavedAt, Checkpoint Save);
    private sealed record PendingSave(SavedSlot Slot, HashSet<string> Waiting, float Expires, SaveData? Restore = null);

    private readonly List<SavedSlot> _checkpoints = new();
    private (string Id, string Name)? _activeSlot;
    private bool _saveQueued;
    private (string Slot, CoopCheckpoint.Point Point)? _lastAutoSave;
    private float _autoSaveAt = -1f;
    private PendingSave? _saving;
    private Action? _afterExitSave;
    private float _exitSaveDeadline;

    internal void RequestExit(Action exit)
    {
        if (_afterExitSave != null) return;
        if (!Running || !_members.All(member => member.Connected && IsOnMap(member)) ||
            CoopCheckpoint.CurrentPoint() == null || _activeSlot == null)
        {
            EndRunForMenu();
            exit();
            return;
        }
        _afterExitSave = exit;
        _exitSaveDeadline = Time.realtimeSinceStartup + 10f;
        if (!SaveQueued) RequestCheckpoint();
    }

    private void TickExit(float now)
    {
        if (_afterExitSave == null || SaveQueued && now < _exitSaveDeadline) return;
        var exit = _afterExitSave;
        _afterExitSave = null;
        EndRunForMenu();
        exit();
    }

    private void EndRunForMenu()
    {
        if (!Running) return;
        _saving = null;
        _saveQueued = false;
        _seed = _battle = _turn = 0;
        _travel = null;
        _activeSlot = null;
        ResetBattle();
        foreach (var member in _members) member.Ready = member.Host;
        Broadcast("runOver", new JsonObject { ["reason"] = "host_left" }, true);
        _members.RemoveAll(member => !member.Connected);
        PublishRoom();
    }

    private static string CheckpointPath(string identity) => Path.Combine(SaveUtils.SaveRootPath,
        $"coop-room-{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..16]}.json");
    private string CheckpointDirectory => Path.ChangeExtension(CheckpointPath(_owner.Identity), ".slots");
    private bool CheckpointBusy => _saving != null;
    internal IReadOnlyList<SavedSlot> SavedSlots => _checkpoints;
    internal string? ActiveSaveName => _activeSlot?.Name;
    internal bool SaveQueued => _saveQueued || _saving is { Restore: null };

    private static bool ValidSaveName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= MaxSaveNameLength && !name.Any(char.IsControl);

    private bool ValidCheckpoint(Checkpoint? save) =>
        save is { Point: not null, Members.Length: > 0 and <= MaxPlayers } &&
        CoopCheckpoint.ValidId(save.Id) && save.Members.Any(key => MatchesKey(save, _owner, key));

    private void ReadCheckpoints()
    {
        try
        {
            foreach (string identity in _owner.ProfileKeys)
            {
                string legacyPath = CheckpointPath(identity);
                string directory = Path.ChangeExtension(legacyPath, ".slots");
                if (Directory.Exists(directory))
                    foreach (string path in Directory.EnumerateFiles(directory, "*.json"))
                    {
                        string id = Path.GetFileNameWithoutExtension(path);
                        if (CoopCheckpoint.ValidId(id) && ReadSave<SavedSlot>(path) is { } slot &&
                            slot.SlotId == id && ValidSaveName(slot.Name) && ValidCheckpoint(slot.Save) &&
                            !_checkpoints.Any(previous => previous.SlotId == slot.SlotId))
                            _checkpoints.Add(slot);
                    }
                if (File.Exists(legacyPath) && ReadSave<Checkpoint>(legacyPath) is { } legacy &&
                    ValidCheckpoint(legacy) && !_checkpoints.Any(slot => slot.SlotId == legacy.Id))
                    _checkpoints.Add(new SavedSlot(legacy.Id, "旧联机存档", File.GetLastWriteTimeUtc(legacyPath), legacy));
            }
            SortCheckpoints();
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] could not list room saves: {e.Message}");
        }
    }

    private static T? ReadSave<T>(string path) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(File.ReadAllText(path)); }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] could not read room save {Path.GetFileName(path)}: {e.Message}");
            return null;
        }
    }

    private void SortCheckpoints() => _checkpoints.Sort((left, right) =>
    {
        int date = right.SavedAt.CompareTo(left.SavedAt);
        return date != 0 ? date : StringComparer.Ordinal.Compare(left.Name, right.Name);
    });

    internal void RequestCheckpoint()
    {
        if (!Running || !CoopSession.RunActive || _activeSlot is not { } slot)
            return;
        if (CoopMap.Rogue?.player?.data is not { Health: > 0 })
        {
            CoopUi.ShowNotice("阵亡状态无法保存，复活后再试", 5f);
            return;
        }
        if (SaveQueued)
        {
            CoopUi.ShowNotice(_saving == null ? "正在等待在线队友回到地图" : "正在收集队友的存档数据", 5f);
            return;
        }
        _saveQueued = true;
        bool onMap = Connected.All(IsOnMap) && CoopCheckpoint.CurrentPoint() != null;
        CoopUi.ShowNotice(onMap ? $"正在保存「{slot.Name}」" : "已排队，在线队友回到地图后保存", 5f);
        CoopPlugin.Logger.LogInfo($"[coop] named checkpoint requested mapReady={onMap}");
    }

    private bool SaveBeforeTravel()
    {
        if (!_config.AutoSave || _activeSlot is not { } slot || _members.Any(member => !member.Connected) ||
            CoopCheckpoint.CurrentPoint() is not { } point || _lastAutoSave == (slot.Id, point)) return false;
        _saveQueued = true;
        return true;
    }

    private void TickCheckpoint(float now)
    {
        if (_saving is { } pending)
        {
            if (pending.Restore == null && !StillAtCheckpoint(pending.Slot.Save))
                RequeueCheckpoint();
            else if (now >= pending.Expires)
                CancelCheckpoint("等待队员确认超时，保留上次存档");
            return;
        }
        if (!Running || !CoopSession.RunActive || _activeSlot is not { } slot ||
            !_members.All(member => member.Connected && IsOnMap(member)) || CoopCheckpoint.CurrentPoint() is not { } point)
        {
            _autoSaveAt = -1f;
            return;
        }

        if (!_saveQueued)
        {
            if (!_config.AutoSave || _lastAutoSave == (slot.Id, point) || _members.Any(member => !member.Connected)) return;
            if (_autoSaveAt < 0f) _autoSaveAt = now + 2f;
            if (now < _autoSaveAt) return;
        }
        _lastAutoSave = (slot.Id, point);
        _autoSaveAt = -1f;

        var team = Connected.ToArray();
        _saveQueued = false;
        if (team.Any(p => p.Identity.Length == 0))
        {
            CoopUi.ShowNotice("在线队员需要更新联机插件后才能保存", 6f);
            return;
        }
        var save = new Checkpoint(Guid.NewGuid().ToString("N"), point, MemberKeys(team), new Dictionary<string, string>(),
            team.ToDictionary(member => member.Identity, member => member.ProfileKeys), TeamPlay.SavedRelics);
        if (!CoopCheckpoint.Capture(save.Id, point))
        {
            CoopUi.ShowNotice("手机房主写入检查点失败", 6f);
            return;
        }
        if (CoopCheckpoint.ReadSnapshot(save.Id) is { } hostSnapshot)
            save.Backups![_owner.Identity] = hostSnapshot;
        var named = new SavedSlot(slot.Id, slot.Name, DateTimeOffset.UtcNow, save);
        var pendingSave = new PendingSave(named, GuestIds(team), now + 8);
        _saving = pendingSave;
        if (pendingSave.Waiting.Count == 0)
            FinishCheckpoint(pendingSave);
        else
            Broadcast("checkpointReq", point.Encode(save.Id), false);
    }

    private bool StillAtCheckpoint(Checkpoint save) =>
        Connected.All(IsOnMap) && save.Members.SequenceEqual(MemberKeys(Connected)) &&
        CoopCheckpoint.CurrentPoint() == save.Point;

    private void OnCheckpointAck(Member member, JsonObject data, bool restoring)
    {
        if (_saving is not { } pending || Read(data, "checkpoint", "") != pending.Slot.Save.Id ||
            restoring != (pending.Restore != null) || !pending.Waiting.Remove(member.Id))
            return;
        if (!Read(data, "ok", false))
        {
            if (!restoring && !StillAtCheckpoint(pending.Slot.Save))
                RequeueCheckpoint();
            else
                CancelCheckpoint(restoring ? $"{member.Name} 的联机检查点不可用" : $"{member.Name} 未能保存，请重试");
            return;
        }
        if (!restoring && pending.Slot.Save.Backups is { } backups &&
            Read(data, "snapshot", "") is { Length: > 0 and <= CoopCheckpointBackup.MaxPayload } snapshot)
            backups[member.Identity] = snapshot;
        if (pending.Waiting.Count == 0)
            FinishCheckpoint(pending);
    }

    private void FinishCheckpoint(PendingSave pending)
    {
        _saving = null;
        var slot = pending.Slot;
        var save = slot.Save;
        if (pending.Restore is { } native)
        {
            if (!RoomReady || !TryMatchMembers(save, out _))
            {
                CoopUi.ShowNotice("队员状态已变动，请重新点继续游戏", 6f);
                return;
            }
            _activeSlot = (slot.SlotId, slot.Name);
            var restore = save.Point.Encode(save.Id);
            restore["resume"] = true;
            BeginRun(save.Point.Seed, restore, native);
            TeamPlay.Reset(save.TeamRelics);
            if (TeamPlay.Rules != 0) TeamPlay.Sync();
            return;
        }
        if (!StillAtCheckpoint(save))
        {
            RequeueCheckpoint();
            return;
        }
        try
        {
            Directory.CreateDirectory(CheckpointDirectory);
            string path = Path.Combine(CheckpointDirectory, slot.SlotId + ".json");
            string temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(slot));
            File.Move(temp, path, true);
            _checkpoints.RemoveAll(previous => previous.SlotId == slot.SlotId);
            _checkpoints.Add(slot);
            SortCheckpoints();
            CoopPlugin.Logger.LogInfo($"[coop] room checkpoint committed slot={slot.SlotId} members={save.Members.Length} map={save.Point.MapIndex} node={save.Point.Layer}/{save.Point.Node}");
            CoopUi.ShowNotice($"已保存「{slot.Name}」", 6f);
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] room checkpoint commit failed: {e.Message}");
            CoopUi.ShowNotice("房间存档写入失败，保留上次存档", 6f);
        }
    }

    private void CancelCheckpoint(string message)
    {
        _saving = null;
        _saveQueued = false;
        CoopUi.ShowNotice(message, 6f);
    }

    private void RequeueCheckpoint()
    {
        _saving = null;
        _saveQueued = true;
    }

    private bool TryMatchMembers(Checkpoint save, out Dictionary<Member, string> seats)
    {
        seats = new();
        var available = new HashSet<string>(save.Members, StringComparer.Ordinal);
        var team = Connected.ToArray();
        if (available.Count != team.Length) return false;
        foreach (var member in team)
            if (available.Remove(member.Identity)) seats.Add(member, member.Identity);
        foreach (var member in team)
        {
            if (seats.ContainsKey(member)) continue;
            var candidates = available.Where(key => MatchesKey(save, member, key)).ToArray();
            if (candidates.Length != 1) return false;
            available.Remove(candidates[0]);
            seats.Add(member, candidates[0]);
        }
        return true;
    }

    private static bool MatchesKey(Checkpoint save, Member member, string key) =>
        member.ProfileKeys.Contains(key) ||
        save.Aliases != null && save.Aliases.TryGetValue(key, out var aliases) && aliases.Any(member.ProfileKeys.Contains);

    internal bool CanResume(SavedSlot slot) => RoomReady && TryMatchMembers(slot.Save, out _);

    internal void ResumeCheckpoint(string slotId)
    {
        if (_checkpoints.Find(slot => slot.SlotId == slotId) is not { } selected || !CanResume(selected))
        {
            CoopUi.Toast("请让该存档的原队员全部加入并准备");
            return;
        }
        var save = selected.Save;
        if (!TryMatchMembers(save, out var seats)) return;
        var native = CoopCheckpoint.Load(save.Id, save.Point);
        if (native == null && save.Backups != null && save.Backups.TryGetValue(seats[_owner], out string? backup))
            native = CoopCheckpoint.RestoreBackup(save.Id, save.Point, backup);
        if (native == null)
        {
            CoopUi.Toast("本机联机检查点不存在或已损坏");
            return;
        }
        var pending = new PendingSave(selected, GuestIds(Connected), Time.realtimeSinceStartup + 8, native);
        _saving = pending;
        if (pending.Waiting.Count == 0)
            FinishCheckpoint(pending);
        else
        {
            foreach (var pair in seats)
            {
                if (pair.Key.Host) continue;
                var request = save.Point.Encode(save.Id);
                if (save.Backups != null && save.Backups.TryGetValue(pair.Value, out string? snapshot))
                    request["backup"] = snapshot;
                Deliver(pair.Key, "checkpointCheck", request);
            }
            CoopUi.Toast("正在核对原队员的检查点");
        }
    }

    private static HashSet<string> GuestIds(IEnumerable<Member> team) =>
        team.Where(p => !p.Host).Select(p => p.Id).ToHashSet();

    private static string[] MemberKeys(IEnumerable<Member> team) =>
        team.Select(p => p.Identity).OrderBy(id => id, StringComparer.Ordinal).ToArray();
}
