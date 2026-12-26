using System.Linq;

namespace PVZCard.Coop;

public partial class CoopSession
{
    private VanillaEventRoute vanillaEventRoute;

    private void BeginVanillaEventRoute(Envelope travel, int battleId, string eventId)
    {
        vanillaEventRoute = eventId == VanillaEventRoute.EventId && travel.d?.Value<bool?>("vanillaRoute") == true
            ? new VanillaEventRoute(battleId) : null;
    }

    internal bool VoteVanillaEventRoute(int choice)
    {
        if (!RunActive || vanillaEventRoute is not { Applying: false, Applied: false } route)
            return false;
        if (route.Result >= 0 || Reconnecting)
            return true;

        if (IsHost)
        {
            route.Vote(LocalPlayer.id, choice);
            CheckVanillaEventRoute();
        }
        else
        {
            SendToHost(Env.Make(VanillaEventRoute.VoteMessage, new { battleId = route.BattleId, choice }));
        }
        if (!route.Applied)
            CoopUI.Notify("路标已投票，等待队友选择");
        return true;
    }

    private void CheckVanillaEventRoute()
    {
        if (!RunActive || vanillaEventRoute is not { } route ||
            !route.Resolve(Players.Where(player => player.connected).Select(player => player.id), LocalPlayer.id))
            return;
        route.ApplyResult();
        Server?.Broadcast(VanillaEventRouteResult(route));
        Log.Info($"vanilla signpost route resolved battle={route.BattleId} choice={route.Result}");
    }

    private static Envelope VanillaEventRouteResult(VanillaEventRoute route) =>
        Env.Make(VanillaEventRoute.ResultMessage, new { battleId = route.BattleId, choice = route.Result });
}
