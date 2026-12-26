using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using static PVZCard.Coop.P2pNative;

namespace PVZCard.Coop;

internal sealed class P2pDataStream : Stream
{
    internal const int ChunkSize = 16 * 1024;
    private const int MaxQueuedBytes = 8 * 1024 * 1024;
    private const int TransientQueueThreshold = 32 * 1024;
    private const int HandshakeTimeoutMs = 15_000;
    private const int ReceiveFallbackMs = 1_000;
    private const int WriteStallMs = 4_000;
    private readonly object channelGate = new();
    private readonly object writeGate = new();
    private readonly object readSignal = new();
    private readonly byte[] received = new byte[ChunkSize];
    private readonly ChannelCallback wakeReader;
    private readonly int openedAt = Environment.TickCount;
    private int channel;
    private int readVersion, handshakeComplete;
    private int pendingOffset, pendingCount;

    internal P2pDataStream(int channel)
    {
        this.channel = channel;
        wakeReader = (_, _) => SignalReader();
        rtcSetAvailableCallback(channel, wakeReader);
        rtcSetClosedCallback(channel, wakeReader);
    }

    internal void CompleteHandshake() => Volatile.Write(ref handshakeComplete, 1);

    private void SignalReader()
    {
        lock (readSignal)
        {
            Interlocked.Increment(ref readVersion);
            Monitor.Pulse(readSignal);
        }
    }

    public override bool CanRead => Volatile.Read(ref channel) >= 0;
    public override bool CanWrite => CanRead;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        if (count == 0) return 0;
        while (pendingCount == 0)
        {
            int version = Volatile.Read(ref readVersion);
            lock (channelGate)
            {
                if (channel < 0) return 0;
                if (Volatile.Read(ref handshakeComplete) == 0 &&
                    unchecked(Environment.TickCount - openedAt) >= HandshakeTimeoutMs)
                    throw new IOException("P2P 入房握手超时");
                int length = received.Length;
                int result = rtcReceiveMessage(channel, received, ref length);
                if (result == 0 && length > 0)
                {
                    pendingOffset = 0;
                    pendingCount = length;
                    break;
                }
                if (rtcIsClosed(channel)) return 0;
                if (result != Unavailable) throw new IOException("P2P 数据通道接收出错");
            }
            lock (readSignal)
            {
                // A callback may run between receiving no data and taking this lock.
                if (version == readVersion) Monitor.Wait(readSignal, ReceiveFallbackMs);
            }
        }
        int copied = Math.Min(count, pendingCount);
        Buffer.BlockCopy(received, pendingOffset, buffer, offset, copied);
        pendingOffset += copied;
        pendingCount -= copied;
        return copied;
    }

    public override void Write(byte[] buffer, int offset, int count) => WriteFrame(buffer, offset, count, transient: false);

    internal bool WriteFrame(byte[] buffer, int offset, int count, bool transient)
    {
        lock (writeGate)
        {
            int started = Environment.TickCount;
            while (true)
            {
                lock (channelGate)
                {
                    if (channel < 0 || !rtcIsOpen(channel)) throw new IOException("P2P 数据通道已关闭");
                    int queued = rtcGetBufferedAmount(channel);
                    if (queued < 0) throw new IOException("无法读取 P2P 发送缓冲区");
                    if (transient && (queued >= TransientQueueThreshold || count > MaxQueuedBytes - queued))
                        return false;
                    if (count <= MaxQueuedBytes - queued)
                    {
                        SendChunks(buffer, offset, count);
                        return true;
                    }
                }
                if (unchecked(Environment.TickCount - started) >= WriteStallMs)
                    throw new IOException("P2P 发送队列等待超时");
                Thread.Sleep(20);
            }
        }
    }

    private void SendChunks(byte[] buffer, int offset, int count)
    {
        var pinned = GCHandle.Alloc(buffer, GCHandleType.Pinned);
        try
        {
            while (count > 0)
            {
                int length = Math.Min(ChunkSize, count);
                if (rtcSendMessage(channel, IntPtr.Add(pinned.AddrOfPinnedObject(), offset), length) < 0)
                    throw new IOException("P2P 数据通道发送失败");
                offset += length;
                count -= length;
            }
        }
        finally { pinned.Free(); }
    }

    internal void Drain()
    {
        int started = Environment.TickCount;
        do
        {
            lock (channelGate)
                if (channel < 0 || !rtcIsOpen(channel) || rtcGetBufferedAmount(channel) <= 0) return;
            Thread.Sleep(20);
        } while (unchecked(Environment.TickCount - started) < 1_000);
    }

    protected override void Dispose(bool disposing)
    {
        int closedChannel;
        lock (channelGate)
        {
            closedChannel = channel;
            Volatile.Write(ref channel, -1);
        }
        if (closedChannel >= 0)
        {
            SignalReader();
            rtcDeleteDataChannel(closedChannel);
            GC.KeepAlive(wakeReader);
        }
        base.Dispose(disposing);
    }

    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}
