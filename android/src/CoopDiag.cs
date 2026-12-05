using System;
using System.IO;
using BepInEx;

namespace PVZCard.Coop.Android;

/// <summary>
/// Tiny append-only report next to the plugin config. LogOutput.log is huge and interleaved with the
/// game's own output, so a one-line-per-event file is what we actually ask the user to send back:
/// version, handshake, run seed, map reseed + board shape, battle ids, host notices.
/// </summary>
internal static class CoopDiag
{
    private static readonly object Gate = new();
    private static string? _path;

    private static string FilePath =>
        _path ??= Path.Combine(Paths.ConfigPath, "coop_report.txt");

    /// <summary>Start a fresh report for this game launch (the plugin is loaded once per process).</summary>
    internal static void NewSession()
    {
        try
        {
            lock (Gate)
            {
                File.WriteAllText(FilePath,
                    $"# {DateTime.Now:yyyy-MM-dd HH:mm:ss} plugin {CoopPlugin.VersionString}{Environment.NewLine}");
            }
        }
        catch
        {
            // diagnostics must never break the plugin
        }

        // One environment line saves a round-trip when a report comes back from a device we have
        // never seen (GPU / OS version decides whether a crash is ours or the IL2CPP runtime's).
        try
        {
            var si = UnityEngine.SystemInfo.deviceModel + " | " + UnityEngine.SystemInfo.operatingSystem +
                     " | api " + UnityEngine.SystemInfo.graphicsDeviceType +
                     " | " + UnityEngine.Screen.width + "x" + UnityEngine.Screen.height;
            Line("device", si);
        }
        catch
        {
            // SystemInfo is best-effort only
        }
    }

    internal static void Line(string tag, string detail)
    {
        try
        {
            lock (Gate)
            {
                File.AppendAllText(FilePath, $"{DateTime.Now:HH:mm:ss} {tag} {detail}{Environment.NewLine}");
            }
        }
        catch
        {
            // ignore
        }
    }
}
