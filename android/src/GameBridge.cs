using System.Collections.Generic;
using System.Text.Json.Nodes;

namespace PVZCard.Coop.Android;

/// <summary>
/// Game-dependent half of the plugin. Everything here runs on the Unity main thread.
/// Only instantiated when EnableGameHooks is true, so the network layer keeps working
/// even if the IL2CPP interop surface does not load.
/// </summary>
internal sealed class GameBridge : ICoopGameBridge
{
    public void OnMessage(string type, JsonNode? data)
    {
        switch (type)
        {
            case "welcome":
                CoopRoster.ApplyWelcome(data);
                CoopSession.OnWelcome(data);
                break;

            case "saveFile":
                CoopSession.OnDesktopSavePart(data);
                break;

            case "startRun":
                CoopSession.OnStartRun(data);
                break;

            case "checkpointReq":
            case "checkpointCheck":
                CoopCheckpoint.OnRequest(data, type == "checkpointCheck");
                break;

            case "resume":
                CoopSession.OnResume(data);
                break;

            case "resumeLobby":
                if (CoopSession.RunActive)
                    CoopSession.OnRunOver(null);
                break;

            case "resumeDenied":
                if (CoopSession.RunActive)
                    CoopSession.OnRunOver(null);
                CoopUi.ShowNotice("原房间席位已失效，正在尝试重新加入", 6f);
                break;

            case "notice":
                CoopSession.OnNotice(data);
                break;

            case "players":
                CoopRoster.ApplyRoom(data);
                CoopSession.OnPlayers(data);
                break;

            // The host's room broadcast (joins/leaves, lobby sliders) is called "room", not "players".
            case "room":
                CoopRoster.ApplyRoom(data);
                CoopSession.OnPlayers(data);
                CoopSession.ApplyRoomScales(data);
                break;

            case "travel":
                CoopSession.OnTravel(data);
                break;

            case "teamState":
                TeamPlay.ReceiveState(data?["payload"]?.GetValue<string>() ?? "");
                break;

            case "teamGift" when data is JsonObject gift:
                TeamPlay.ReceiveGift(CoopHost.Read(gift, "battle", -1), CoopHost.Read(gift, "receipt", ""),
                    CoopHost.Read(gift, "choice", -1));
                break;

            case VanillaEventRoute.ResultMessage:
                CoopSession.OnVanillaEventRouteResult(data);
                break;

            case "turnExecute":
                CoopSession.OnTurnExecute(data);
                break;

            case "turnCancelAck":
                CoopSession.OnTurnCancelAck(data);
                break;

            case "deckReq":
                CoopInspection.OnRequest(data);
                break;

            case "deckData":
                CoopInspection.OnData(data);
                break;

            case "extra":
                CoopPaint.OnExtra(data);
                break;

            case "san":
                CoopRoster.ApplySan(data);
                break;

            case "bufferUsed":
                CoopBattle.OnBufferUsed(data);
                break;

            case "resyncData":
                CoopSession.OnResyncData(data);
                break;

            case "nodeReplaced":
                CoopBattle.OnNodeReplaced(data);
                break;

            case "enemyHp":
                if (data != null)
                    EnemySync.OnEnemyHp(data);
                break;

            case "waveSpawn":
                WaveSpawn.OnWaveSpawn(data);
                break;

            case "wavePreview":
                WaveSpawn.OnWavePreview(data);
                break;

            case "watchFollow":
            case "watchStop":
                CoopSpectator.OnFollow(type, data);
                break;
            case "watchState":
                CoopSpectator.OnState(data);
                break;

            case "enemyBuffs":
                EnemyBuffs.OnEnemyBuffs(data);
                break;

            case "pirateState":
                PirateBoss.OnState(data);
                break;

            case "escapedIds":
                EnemySync.OnEscapedIds(data);
                break;

            case "escaped":
                // guests send this; the host relays it back as escapedIds
                CoopPlugin.Logger.LogInfo($"[coop] escaped (host relay): {data?.ToJsonString()}");
                break;

            case "hpSnapshot":
                EnemySync.OnHpSnapshot(data);
                break;

            case "someoneWon":
                CoopSession.OnTeammateWon(data);
                break;

            case "enemyMax":
                if (data != null)
                    EnemySync.OnEnemyMax(data);
                break;

            case "turnState":
                // Host re-broadcasts this whenever the ready set changes; only the adopt path logs.
                CoopSession.OnTurnState(data);
                break;

            case "allWon":
                CoopSession.OnAllWon(data);
                break;

            case "hostOut":
            case "hostDown":
                if (CoopSession.RunActive && CoopSession.InBattle && !CoopSession.LocalDead && !CoopSession.LocalWon &&
                    data?["battleId"]?.GetValue<int>() == CoopSession.BattleId)
                    CoopUi.ShowNotice("房主已阵亡，存活队员继续战斗", 8f);
                break;

            case "runOver":
                CoopSession.OnRunOver(data);
                break;

            // Anything the host sends that we do not implement yet. Log each type once: the report
            // file then shows exactly which messages a real session dropped, instead of guessing.
            default:
                if (Seen.Add(type))
                {
                    var preview = data?.ToJsonString() ?? "";
                    if (preview.Length > 240)
                        preview = preview.Substring(0, 240) + "...";
                    CoopPlugin.Logger.LogWarning($"[coop] unhandled message '{type}': {preview}");
                    CoopDiag.Line("unhandled", $"{type} {preview}");
                }

                break;
        }
    }

    private static readonly HashSet<string> Seen = new();
}
