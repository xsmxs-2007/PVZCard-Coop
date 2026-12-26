#nullable enable
using System.Collections.Generic;
using System.Linq;
#if PVZCOOP_ANDROID
using PVZCard.Coop.Android;
using System.Text.Json.Nodes;
#endif

namespace PVZCard.Coop;

internal static partial class TeamPlay
{
#if PVZCOOP_ANDROID
    internal static string Self => CoopRoster.SelfId;
    private static bool Owner => CoopRuntime.Host != null;
    private static bool Running => CoopSession.RunActive;
    private static bool Saving => CoopRuntime.Host!.SaveQueued;
    private static List<TeamMember> Members() => CoopRuntime.Host!.TeamMembers();
    private static void InvalidateAutoSave() => CoopRuntime.Host!.TeamChanged();
    internal static string PlayerName(string id) => CoopInspection.SafeName(CoopRoster.Snapshot().Find(p => p.Id == id)?.Name ?? "队友");
    internal static void Notice(string text) => CoopUi.ShowNotice(text, 3);
    private static void SendRemote(string payload) => CoopRuntime.Send("teamAction", new JsonObject { ["payload"] = payload });
    private static void BroadcastState(string payload) => CoopRuntime.Host!.SendTeamState(payload);
    private static void SendGift(string target, int battle, string receipt, int choice) =>
        CoopRuntime.Host!.SendTeamGift(target, battle, receipt, choice);
#else
    private static CoopSession Session => CoopSession.I;
    internal static string Self => CoopConfig.Current.id;
    private static bool Owner => Session.IsHost;
    private static bool Running => Session.RunActive;
    private static bool Saving => Session.TeamSaving;
    private static List<TeamMember> Members() => Session.Players.Where(p => p.connected)
        .Select(p => new TeamMember(p.id, p.scene == (int)SceneType.OverWorld && !p.busy && !p.eventOpen,
            p.battleId == Session.CurrentBattleId && p.inBattle, p.dead, p.won && p.battleId == Session.CurrentBattleId)).ToList();
    private static void InvalidateAutoSave() => Session.TeamChanged();
    internal static string PlayerName(string id) => Session.Players.Find(p => p.id == id)?.name ?? "队友";
    internal static void Notice(string text) => CoopUI.Notify(text);
    private static void SendRemote(string payload) => Session.Link?.Send(Env.Make("teamAction", new { payload }));
    private static void BroadcastState(string payload) => Session.Server?.Broadcast(Env.Make("teamState", new { payload }));
    private static void SendGift(string target, int battle, string receipt, int choice) =>
        Session.Server?.Peers.FirstOrDefault(p => p.Id == target && p.Alive)?.Send(
            Env.Make("teamGift", new { battle, receipt, choice }));
#endif
}
