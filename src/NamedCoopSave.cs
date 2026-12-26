using System;
using System.Collections.Generic;
using System.Linq;
using Game;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace PVZCard.Coop;

public partial class CoopSession
{
    private CoopSave activeNamedSave;
    private bool saveQueued;
    internal bool TeamSaving => saveQueued || SavingBeforeExit;
    internal void TeamChanged() => autoSaveTravel = -1;
    private string saveRequest;
    private int saveTravelSerial;
    private int autoSaveTravel = -1;
    private float autoSaveAt = -1f;
    private readonly HashSet<string> waitingSavePlayers = new();
    private readonly Dictionary<string, string> savedPlayerJson = new();

    private System.Action afterExitSave;
    private float exitSaveDeadline;
    private bool applyingSavedExit;
    internal bool SavingBeforeExit => afterExitSave != null;

    internal bool DeferHostExit(System.Action exit)
    {
        if (afterExitSave != null) return true;
        if (applyingSavedExit || !CanCaptureNamedSave()) return false;
        afterExitSave = exit;
        exitSaveDeadline = Time.realtimeSinceStartup + 7f;
        if (!saveQueued) RequestSave();
        return true;
    }

    private void TickSavedExit()
    {
        if (afterExitSave == null || saveQueued && Time.realtimeSinceStartup < exitSaveDeadline) return;
        var exit = afterExitSave;
        afterExitSave = null;
        applyingSavedExit = true;
        try { exit(); }
        finally { applyingSavedExit = false; }
    }

    internal string ActiveSaveName => activeNamedSave?.name;

    private void ClearNamedSave()
    {
        afterExitSave = null;
        activeNamedSave = null;
        saveQueued = false;
        autoSaveTravel = -1;
        autoSaveAt = -1f;
        FinishSaveRequest();
    }

    private void FinishSaveRequest()
    {
        saveRequest = null;
        _pendingSaveAt = -1;
        waitingSavePlayers.Clear();
        savedPlayerJson.Clear();
    }

    public void RequestSave()
    {
        if (!IsHost || !RunActive || RunStarting) return;
        if (LocalDead || BaseMonoManager<RogueManager>.Instance?.player?.data is not { Health: > 0 })
        {
            CoopUI.Notify("阵亡状态无法保存，复活后再试", new Color(1f, .6f, .45f));
            return;
        }
        if (saveQueued)
        {
            CoopUI.Notify(saveRequest == null ? "正在等待全队回到地图" : "正在收集队友的存档数据");
            return;
        }
        activeNamedSave ??= new CoopSave
        {
            slotId = Guid.NewGuid().ToString("N"),
            name = "联机存档 " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss")
        };
        saveQueued = true;
        CoopUI.Notify(CanCaptureNamedSave() ? "正在保存「" + ActiveSaveName + "」" : "已排队，全队回到地图后保存");
    }

    private bool CanCaptureNamedSave() =>
        IsHost && RunActive && !RunStarting && !InBattle && !LocalDead && !LocalBusy && !LocalEventOpen &&
        !TeamPlay.BlocksMap && vanillaEventRoute is not { Applied: false } &&
        SceneSwitcher.Instance is { IsSwitching: false, CurrentSceneType: SceneType.OverWorld } &&
        Players.All(player => player.host || !player.connected ||
            (player.scene == (int)SceneType.OverWorld && !player.busy && !player.eventOpen));

    private bool SaveBeforeTravel()
    {
        if (!CanCaptureNamedSave()) return false;
        if (saveQueued) return true;
        if (!CoopConfig.Current.autoSave || activeNamedSave == null ||
            autoSaveTravel == TravelSerial || Players.Any(player => !player.connected)) return false;
        autoSaveTravel = TravelSerial;
        saveQueued = true;
        return true;
    }

    private void TickNamedSave()
    {
        bool mapReady = CanCaptureNamedSave();
        if (!mapReady) autoSaveAt = -1f;
        if (!saveQueued && CoopConfig.Current.autoSave && activeNamedSave != null && mapReady &&
            autoSaveTravel != TravelSerial && Players.All(player => player.connected))
        {
            if (autoSaveAt < 0f) autoSaveAt = Time.realtimeSinceStartup + 2f;
            if (Time.realtimeSinceStartup >= autoSaveAt)
            {
                autoSaveTravel = TravelSerial;
                saveQueued = true;
            }
        }
        if (!saveQueued) return;
        if (!IsHost || !RunActive)
        {
            saveQueued = false;
            FinishSaveRequest();
            return;
        }
        if (!mapReady || (saveRequest != null && saveTravelSerial != TravelSerial))
        {
            if (saveRequest != null) FinishSaveRequest();
            return;
        }
        if (saveRequest == null)
        {
            saveRequest = Guid.NewGuid().ToString("N");
            saveTravelSerial = TravelSerial;
            _pendingSaveAt = Time.realtimeSinceStartup + 5f;
            foreach (var player in Players)
            {
                if (player.host || !player.connected || string.IsNullOrEmpty(player.id)) continue;
                waitingSavePlayers.Add(player.id);
                Server?.Broadcast(Env.Make("deckReq", new { target = player.id, from = CoopConfig.Current.id, saveRequest }));
            }
        }

        waitingSavePlayers.RemoveWhere(id => !Players.Any(player => player.id == id && player.connected));
        if (waitingSavePlayers.Count > 0 && Time.realtimeSinceStartup < _pendingSaveAt) return;
        saveQueued = false;
        if (waitingSavePlayers.Count == 0)
        {
            DoSave();
            autoSaveTravel = TravelSerial;
            autoSaveAt = -1f;
        }
        else CoopUI.Notify("队友的存档数据未收到，请重试", new Color(1f, .6f, .45f), 5f);
        FinishSaveRequest();
    }

    private bool RecordSaveReply(Peer peer, JObject data)
    {
        string request = data?.Value<string>("saveRequest");
        if (saveRequest != null && data?.Value<string>("to") == CoopConfig.Current.id && data.Value<bool?>("relicsOnly") != true &&
            (request == null || request == saveRequest) && waitingSavePlayers.Contains(peer.Id) &&
            data["cards"] is JArray cards && !string.IsNullOrWhiteSpace(data.Value<string>("playerJson")))
        {
            CacheDeck(peer.Id, peer.Name, cards.ToObject<List<string>>());
            savedPlayerJson[peer.Id] = data.Value<string>("playerJson");
            waitingSavePlayers.Remove(peer.Id);
            return true;
        }
        return request != null;
    }
}


[HarmonyPatch(typeof(GameSceneManager), nameof(GameSceneManager.LoadScene), typeof(string), typeof(bool))]
internal static class P_SaveBeforeMenu
{
    private static bool Prefix(string __0, bool __1) =>
        __0 != "Menu" || !CoopSession.I.DeferHostExit(() => GameSceneManager.LoadScene(__0, __1));
}
