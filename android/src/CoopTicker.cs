using System;
using UnityEngine;

namespace PVZCard.Coop.Android;

/// <summary>
/// A tiny injected MonoBehaviour whose only job is to drain the main-thread queue every frame,
/// including in the menu / overworld where BattleManager.Update does not exist.
/// Registered with ClassInjector.RegisterTypeInIl2Cpp (BepInEx 6 / Il2CppInterop 1.5 API).
/// Public: il2cpp class injection reflects over the type, so keep it public and keep the IntPtr ctor.
/// </summary>
public sealed class CoopTicker : MonoBehaviour
{
    private bool _paused;

    public CoopTicker(IntPtr pointer) : base(pointer)
    {
    }

    private void Update()
    {
        MainThreadPump.Drain();
        CoopRuntime.Host?.Tick();
        CoopP2p.Tick();
        CoopSession.Tick();
        CoopUi.Tick();
    }

    private void LateUpdate()
    {
        bool inBattle = !_paused && CoopSession.RunActive && CoopSession.InBattle && CoopRuntime.IsConnected &&
            CoopSession.PlayerCount > 1;
        bool lastSurvivor = inBattle && !CoopSession.LocalDead && !CoopSession.LocalWon &&
            CoopRoster.AllTeammatesDead(CoopSession.BattleId);
        CoopSurvivorMusic.Tick(inBattle, lastSurvivor);
        CoopSpectator.LateTick();
    }

    private void OnApplicationPause(bool paused)
    {
        _paused = paused;
        if (paused) CoopSurvivorMusic.Suspend();
    }

    private void OnDestroy() => CoopSurvivorMusic.Suspend();
}
