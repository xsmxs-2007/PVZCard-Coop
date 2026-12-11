#nullable enable

using System;
using System.IO;
using UnityEngine;
#if PVZCOOP_ANDROID
using PVZCard.Coop.Android;
#else
using UnityEngine.Networking;
#endif

namespace PVZCard.Coop;

internal static class CoopSurvivorMusic
{
    private static readonly string TrackPath = Path.Combine(
        Path.GetDirectoryName(typeof(CoopSurvivorMusic).Assembly.Location) ?? AppContext.BaseDirectory,
        "audio", "last-survivor.mp3");

    private static AudioSource? original;
    private static bool unavailable;
    private static bool playing;

    internal static void Tick(bool inBattle, bool lastSurvivor)
    {
        if (unavailable) return;
        try
        {
            var scene = inBattle ? SceneSwitcher.Instance : null;
            if (scene == null || scene.CurrentSceneType != SceneType.Battle)
            {
                Stop();
                return;
            }

            bool ready = PrepareTrack();
            var manager = lastSurvivor && ready ? BaseMonoManager<MusicManager>.Instance : null;
            if (manager == null)
            {
                Stop();
                return;
            }

            Play(manager);
        }
        catch (Exception error)
        {
            Stop();
            unavailable = true;
#if PVZCOOP_ANDROID
            CoopPlugin.Logger.LogWarning($"[coop] survivor music: {error.Message}");
#else
            Log.Error("survivor music: " + error.Message);
#endif
        }
    }

#if PVZCOOP_ANDROID
    // This game's IL2CPP build keeps AudioSource but strips AudioClip creation and MP3 loading.
    private static AndroidJavaObject? media;
    private static float originalVolume;
    private static float lastVolume = -1f;

    private static bool PrepareTrack()
    {
        if (media != null) return true;
        if (!File.Exists(TrackPath))
        {
            unavailable = true;
            return false;
        }

        var player = new AndroidJavaObject("android.media.MediaPlayer");
        AndroidJavaObject? builder = null, gameUsage = null, musicContent = null, attributes = null;
        try
        {
            builder = new AndroidJavaObject("android.media.AudioAttributes$Builder");
            gameUsage = builder.Call<AndroidJavaObject>("setUsage", 14); // USAGE_GAME
            musicContent = gameUsage.Call<AndroidJavaObject>("setContentType", 2); // CONTENT_TYPE_MUSIC
            attributes = musicContent.Call<AndroidJavaObject>("build");
            player.Call("setAudioAttributes", attributes);
            player.Call("setDataSource", TrackPath);
            player.Call("prepare");
            player.Call("setLooping", true);
            media = player;
            return true;
        }
        catch
        {
            Release(player);
            throw;
        }
        finally
        {
            attributes?.Dispose();
            musicContent?.Dispose();
            gameUsage?.Dispose();
            builder?.Dispose();
        }
    }

    private static void Play(MusicManager manager)
    {
        var source = manager.audioSource;
        if (source == null || media == null) return;

        float volume = manager.GetVolume01();
        if (lastVolume != volume)
        {
            media.Call("setVolume", volume, volume);
            lastVolume = volume;
        }

        if (!playing || original != source)
        {
            RestoreNativeMusic();
            original = source;
            originalVolume = source.volume;
            media.Call("start");
            playing = true;
        }

        // The native fade coroutine can update the source gain during a battle.
        float nativeVolume = source.volume;
        if (nativeVolume != 0f)
        {
            originalVolume = nativeVolume;
            source.volume = 0f;
        }
    }

    private static void Stop()
    {
        RestoreNativeMusic();
        if (!playing || media == null) return;

        playing = false;
        try
        {
            media.Call("pause");
            media.Call("seekTo", 0);
        }
        catch
        {
            ReleaseMedia();
        }
    }

    internal static void Suspend()
    {
        Stop();
        ReleaseMedia();
    }

    private static void ReleaseMedia()
    {
        if (media == null) return;
        Release(media);
        media = null;
        lastVolume = -1f;
    }

    private static void Release(AndroidJavaObject player)
    {
        try { player.Call("release"); }
        catch (Exception) { }
        finally { player.Dispose(); }
    }

    private static void RestoreNativeMusic()
    {
        if (original != null)
        {
            if (original.volume == 0f) original.volume = originalVolume;
            var manager = BaseMonoManager<MusicManager>.Instance;
            if (manager != null && manager.audioSource == original)
                manager.SetVolume01(manager.GetVolume01());
        }
        original = null;
    }
#else
    private static UnityWebRequest? request;
    private static AudioClip? track;
    private static AudioSource? replacement;
    private static bool originalMute;

    private static bool PrepareTrack()
    {
        if (track != null) return true;
        if (request == null)
        {
            if (!File.Exists(TrackPath))
            {
                unavailable = true;
                return false;
            }
            request = UnityWebRequestMultimedia.GetAudioClip(new Uri(TrackPath).AbsoluteUri, AudioType.MPEG);
            ((DownloadHandlerAudioClip)request.downloadHandler).compressed = true;
            request.SendWebRequest();
            return false;
        }

        if (!request.isDone) return false;
        using (request)
        {
            if (request.result != UnityWebRequest.Result.Success)
                throw new IOException(request.error);
            track = DownloadHandlerAudioClip.GetContent(request);
            if (track == null || track.length <= 0f)
                throw new IOException("无法解码独存战斗音乐");
            track.name = "PVZCard Coop Last Survivor";
        }
        request = null;
        return true;
    }

    private static void Play(MusicManager manager)
    {
        var source = manager.GetComponent<AudioSource>();
        if (source == null) return;
        if (playing && original == source)
        {
            replacement!.volume = source.outputAudioMixerGroup == null ? manager.GetVolume01() : 1f;
            replacement.mute = originalMute;
            return;
        }

        Stop();
        if (replacement == null)
        {
            var player = new GameObject("PVZCard Coop Last Survivor Music");
            player.transform.SetParent(manager.transform, false);
            replacement = player.AddComponent<AudioSource>();
            replacement.playOnAwake = false;
            replacement.loop = true;
        }
        replacement.outputAudioMixerGroup = source.outputAudioMixerGroup;
        replacement.volume = source.outputAudioMixerGroup == null ? manager.GetVolume01() : 1f;
        original = source;
        originalMute = source.mute;
        replacement.mute = originalMute;
        replacement.clip = track;
        replacement.Play();
        source.mute = true;
        playing = true;
    }

    private static void Stop()
    {
        if (original != null) original.mute = originalMute;
        original = null;
        if (playing && replacement != null) replacement.Stop();
        playing = false;
    }
#endif
}
