using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace PVZCard.Coop.Android;

internal sealed partial class CoopHost
{
    internal List<TeamMember> TeamMembers() => Connected.Select(p => new TeamMember(p.Id,
        p.Scene == (int)SceneType.OverWorld && !p.Busy && !p.EventOpen, p.Entered, p.Dead, p.Won)).ToList();

    internal void TeamChanged() => _lastAutoSave = null;

    internal void ToggleTeamRule(int flag)
    {
        if (Running || CheckpointBusy) return;
        if (_members.Any(p => !p.Host && !p.TeamFeatures))
        {
            CoopUi.Toast("请先让队友更新联机插件");
            return;
        }
        TeamPlay.Rules ^= flag;
        PublishRoom();
    }

    internal void SendTeamState(string payload) =>
        Broadcast("teamState", new JsonObject { ["payload"] = payload }, false);

    internal void SendTeamGift(string target, int battle, string receipt, int choice)
    {
        if (Connected.FirstOrDefault(p => p.Id == target)?.Peer is { } peer)
            Send(peer, "teamGift", new JsonObject { ["battle"] = battle, ["receipt"] = receipt, ["choice"] = choice });
    }
}
