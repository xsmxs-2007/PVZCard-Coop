#nullable enable

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using static PVZCard.Coop.P2pNative;

namespace PVZCard.Coop;

internal sealed class P2pConnection : IDisposable
{
    internal const int MaxDescriptionBytes = 12 * 1024;
    internal const float HostedReconnectGrace = 75f;
    private const string ChannelLabel = "PVZCard-Coop";
    private const float ReconnectChannelTimeout = 8f;
    private readonly ConcurrentQueue<int> channels = new();
    private readonly StateCallback onState;
    private readonly EventCallback onGathering, onChannel;
    private int connection = -1, gathering, state, waitingChannel = -1;
    private float waitingUntil = float.PositiveInfinity;
    private P2pDataStream? attached;

    internal string SignalId { get; }
    internal bool HasRemoteDescription { get; private set; }
    internal bool Connected => Volatile.Read(ref state) == (int)ConnectionState.Connected;
    internal bool Failed => Volatile.Read(ref state) >= (int)ConnectionState.Failed;
    internal bool HasOpenStream => attached?.CanRead == true;
    internal float IdleSince { get; set; }

    internal P2pConnection(string signalId)
    {
        SignalId = signalId;
        Load();
        onState = (_, value, _) => Volatile.Write(ref state, (int)value);
        onGathering = (_, value, _) => Volatile.Write(ref gathering, value);
        onChannel = (_, channel, _) => channels.Enqueue(channel);

        string stun = Environment.GetEnvironmentVariable("PVZCOOP_P2P_STUN") ?? "stun:stun.cloudflare.com:3478";
        bool useStun = !string.IsNullOrWhiteSpace(stun) && !stun.Equals("off", StringComparison.OrdinalIgnoreCase);
        var config = new Configuration { DisableAutoNegotiation = 1, MaxMessageSize = P2pDataStream.ChunkSize };
        IntPtr server = IntPtr.Zero;
        try
        {
            if (useStun)
            {
                server = Marshal.StringToHGlobalAnsi(stun);
                config.IceServers = Marshal.AllocHGlobal(IntPtr.Size);
                Marshal.WriteIntPtr(config.IceServers, server);
                config.IceServerCount = 1;
            }
            connection = Check(rtcCreatePeerConnection(ref config), "初始化 WebRTC");
            Check(rtcSetStateChangeCallback(connection, onState), "绑定连接事件");
            Check(rtcSetGatheringStateChangeCallback(connection, onGathering), "绑定地址发现事件");
            Check(rtcSetDataChannelCallback(connection, onChannel), "绑定数据通道事件");
        }
        catch
        {
            Dispose();
            throw;
        }
        finally
        {
            if (server != IntPtr.Zero) Marshal.FreeHGlobal(server);
            if (config.IceServers != IntPtr.Zero) Marshal.FreeHGlobal(config.IceServers);
        }
    }

    internal void CreateOffer()
    {
        waitingChannel = Check(rtcCreateDataChannel(connection, ChannelLabel), "建立数据通道");
        Check(rtcSetLocalDescription(connection, "offer"), "生成邀请");
    }

    internal void CreateAnswer(string offer)
    {
        ApplyRemote(offer, "offer");
        Check(rtcSetLocalDescription(connection, "answer"), "生成应答");
    }

    internal void ApplyRemote(string description, string type)
    {
        Check(rtcSetRemoteDescription(connection, description, type), "读取配对数据");
        HasRemoteDescription = true;
    }

    internal string? LocalDescription()
    {
        if (Volatile.Read(ref gathering) != 2) return null;
        var description = new byte[MaxDescriptionBytes];
        int size = Check(rtcGetLocalDescription(connection, description, description.Length), "读取本地配对数据");
        return Encoding.UTF8.GetString(description, 0, size - 1);
    }

    internal void OpenReconnectChannel(float now)
    {
        if (!Connected || HasOpenStream) return;
        if (waitingChannel >= 0)
        {
            if (now < waitingUntil || rtcIsOpen(waitingChannel)) return;
            rtcDeleteDataChannel(waitingChannel);
            waitingChannel = -1;
        }
        waitingChannel = Check(rtcCreateDataChannel(connection, ChannelLabel), "重新建立数据通道");
        waitingUntil = now + ReconnectChannelTimeout;
    }

    internal P2pDataStream? TakeOpenStream()
    {
        while (channels.TryDequeue(out int channel))
        {
            var label = new byte[64];
            int length = rtcGetDataChannelLabel(channel, label, label.Length);
            if (waitingChannel < 0 && length > 0 && Encoding.UTF8.GetString(label, 0, length - 1) == ChannelLabel)
            {
                waitingChannel = channel;
                waitingUntil = float.PositiveInfinity;
            }
            else rtcDeleteDataChannel(channel);
        }
        if (waitingChannel < 0 || HasOpenStream) return null;
        if (rtcIsClosed(waitingChannel))
        {
            rtcDeleteDataChannel(waitingChannel);
            waitingChannel = -1;
            return null;
        }
        if (!rtcIsOpen(waitingChannel)) return null;
        attached = new P2pDataStream(waitingChannel);
        waitingChannel = -1;
#if PVZCOOP_ANDROID
        Android.CoopPlugin.Logger.LogInfo("P2P WebRTC data channel open" + CandidateTypes());
#else
        Log.Info("P2P WebRTC data channel open" + CandidateTypes());
#endif
        return attached;
    }

    private string CandidateTypes()
    {
        var local = new byte[512];
        var remote = new byte[512];
        if (rtcGetSelectedCandidatePair(connection, local, local.Length, remote, remote.Length) < 0) return "";
        return " (" + CandidateType(local) + "/" + CandidateType(remote) + ")";
    }

    private static string CandidateType(byte[] candidate)
    {
        string text = Encoding.UTF8.GetString(candidate);
        if (text.Contains(" typ srflx")) return "srflx";
        if (text.Contains(" typ prflx")) return "prflx";
        return text.Contains(" typ host") ? "host" : "ICE";
    }

    internal void DisposeAfterDrain()
    {
        if (!HasOpenStream) { Dispose(); return; }
        var stream = attached!;
        _ = Task.Run(async () =>
        {
            int started = Environment.TickCount;
            while (stream.CanRead && unchecked(Environment.TickCount - started) < 6_000)
                await Task.Delay(25).ConfigureAwait(false);
            Dispose();
        });
    }

    public void Dispose()
    {
        attached?.Dispose();
        if (waitingChannel >= 0) rtcDeleteDataChannel(waitingChannel);
        waitingChannel = -1;
        if (connection >= 0) rtcDeletePeerConnection(connection);
        connection = -1;
        while (channels.TryDequeue(out int channel)) rtcDeleteDataChannel(channel);
    }

    private static int Check(int result, string operation) =>
        result >= 0 ? result : throw new IOException($"{operation}失败（{result}）");
}
