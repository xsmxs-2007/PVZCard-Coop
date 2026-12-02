using System;
using System.IO;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace PVZCard.Coop;

[BepInPlugin(Id, "PVZCard 局域网联机", CoopVersion.Plugin)]
[BepInProcess("PVZCard.exe")]
public sealed class Plugin : BaseUnityPlugin
{
    private const string Id = "pvzcard.coop.windows";

    private void Awake()
    {
        if (File.Exists(Path.Combine(Paths.ManagedPath, "PVZCard.Coop.dll")))
        {
            Logger.LogError("检测到旧版 Managed 联机补丁。请先用旧补丁自带的卸载脚本还原游戏，再启动 BepInEx 版。");
            return;
        }

        var harmony = new Harmony(Id);
        try
        {
            CoopConfig.Load();
            Log.Verbose = CoopConfig.Current.debug;
            CoopPaint.Init(Environment.GetCommandLineArgs(), CoopConfig.Current);
            harmony.PatchAll(typeof(Plugin).Assembly);
            Application.runInBackground = true;
            Application.quitting += Log.Flush;
            gameObject.AddComponent<CoopRuntime>();
            Logger.LogInfo($"联机模组已就绪，游戏 {Application.version}，协议 {CoopVersion.Value}。");
        }
        catch (Exception error)
        {
            Logger.LogError(error);
            try { harmony.UnpatchSelf(); }
            catch (Exception rollbackError) { Logger.LogError(rollbackError); }
        }
    }
}
