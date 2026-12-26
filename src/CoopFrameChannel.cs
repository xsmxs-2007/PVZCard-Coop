#nullable enable
using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace PVZCard.Coop;

internal sealed class CoopFrame
{
    internal const int MaxPayload = 4 * 1024 * 1024;
    internal const int HeaderSize = sizeof(int);
    internal readonly byte[] Bytes;

    private CoopFrame(byte[] bytes) => Bytes = bytes;

    internal static CoopFrame Encode(string json)
    {
        int size = Encoding.UTF8.GetByteCount(json);
        if (size <= 0 || size > MaxPayload)
            throw new InvalidDataException($"联机消息长度超限（{size} 字节）");

        var bytes = new byte[HeaderSize + size];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, size);
        Encoding.UTF8.GetBytes(json, 0, json.Length, bytes, HeaderSize);
        return new CoopFrame(bytes);
    }
}

/// <summary>Ordered frames over TCP or the reliable WebRTC data channel.</summary>
internal sealed class CoopFrameChannel : IDisposable
{
    private const int MaxReliableBytes = 16 * 1024 * 1024;
    private const int MaxReliableFrames = 1024;
    private const int MaxSnapshotBytes = 2 * 1024 * 1024;
    private const int MaxSnapshotRoutes = 16;
    private const int MaxIncomingBytes = 16 * 1024 * 1024;
    private const int MaxIncomingFrames = 96;
    private const int HandshakeTimeoutMs = 15_000;
    private const int WriteTimeoutMs = 2_000;

    private readonly Stream stream;
    private readonly TcpClient? tcp;
    private readonly object gate = new();
    private readonly byte[] header = new byte[CoopFrame.HeaderSize];
    private readonly Queue<CoopFrame> reliable = new();
    private readonly LinkedList<(string route, CoopFrame frame)> snapshots = new();
    private readonly Dictionary<string, LinkedListNode<(string route, CoopFrame frame)>> snapshotRoutes = new();
    private readonly object receivingGate = new();
    private int receivingBytes, receivingFrames;
    private int reliableBytes, snapshotBytes;
    private bool writing, finishing;
    private volatile bool closed;
    private Action? afterClose;

    internal event Action<string>? Closed;
    internal bool IsClosed => closed;
    internal bool Finishing { get { lock (gate) return finishing; } }

    internal CoopFrameChannel(TcpClient tcp) : this(tcp.GetStream())
    {
        this.tcp = tcp;
        tcp.NoDelay = true;
        stream.ReadTimeout = HandshakeTimeoutMs;
        stream.WriteTimeout = WriteTimeoutMs;
    }

    internal CoopFrameChannel(Stream stream) => this.stream = stream;

    internal void CompleteHandshake()
    {
        (stream as P2pDataStream)?.CompleteHandshake();
        if (stream.CanTimeout && !closed)
        {
            try { stream.ReadTimeout = Timeout.Infinite; }
            catch (ObjectDisposedException) { }
            catch (IOException) when (closed) { }
        }
    }

    internal string? ReadFrame()
    {
        if (!ReadExactly(header, header.Length, allowEof: true)) return null;
        int size = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (size <= 0 || size > CoopFrame.MaxPayload)
            throw new InvalidDataException($"无效的联机消息长度（{size} 字节）");

        byte[] body = ArrayPool<byte>.Shared.Rent(size);
        try
        {
            ReadExactly(body, size, allowEof: false);
            return Encoding.UTF8.GetString(body, 0, size);
        }
        finally { ArrayPool<byte>.Shared.Return(body); }
    }

    private bool ReadExactly(byte[] buffer, int count, bool allowEof)
    {
        for (int read = 0; read < count;)
        {
            int length = stream.Read(buffer, read, count - read);
            if (length <= 0)
            {
                if (allowEof && read == 0) return false;
                throw new EndOfStreamException("联机消息在接收中断开");
            }
            read += length;
        }
        return true;
    }

    internal bool Send(CoopFrame frame, string? snapshotRoute = null)
    {
        lock (gate)
        {
            if (closed || finishing) return false;
            if (snapshotRoute != null ? QueueSnapshot(snapshotRoute, frame) : QueueReliable(frame))
            {
                WakeWriter();
                return true;
            }
            if (snapshotRoute != null) return false;
        }
        Close("联机发送积压超限");
        return false;
    }

    internal bool Finish(CoopFrame? finalFrame = null, Action? completed = null)
    {
        lock (gate)
        {
            if (closed || finishing || finalFrame != null && !QueueReliable(finalFrame)) return false;
            finishing = true;
            afterClose = completed;
            snapshots.Clear();
            snapshotRoutes.Clear();
            snapshotBytes = 0;
            WakeWriter();
            return true;
        }
    }

    private bool QueueReliable(CoopFrame frame)
    {
        if (reliable.Count >= MaxReliableFrames || frame.Bytes.Length > MaxReliableBytes - reliableBytes) return false;
        reliable.Enqueue(frame);
        reliableBytes += frame.Bytes.Length;
        return true;
    }

    private bool QueueSnapshot(string route, CoopFrame frame)
    {
        if (frame.Bytes.Length > MaxSnapshotBytes) return false;
        if (snapshotRoutes.TryGetValue(route, out var old))
        {
            snapshotBytes -= old.Value.frame.Bytes.Length;
            snapshotBytes += frame.Bytes.Length;
            old.Value = (route, frame);
            while (snapshotBytes > MaxSnapshotBytes) RemoveSnapshot(snapshots.First!);
            return snapshotRoutes.ContainsKey(route);
        }
        while (snapshots.Count >= MaxSnapshotRoutes || frame.Bytes.Length > MaxSnapshotBytes - snapshotBytes)
            RemoveSnapshot(snapshots.First!);
        snapshotRoutes.Add(route, snapshots.AddLast((route, frame)));
        snapshotBytes += frame.Bytes.Length;
        return true;
    }

    private CoopFrame RemoveSnapshot(LinkedListNode<(string route, CoopFrame frame)> node)
    {
        var (route, frame) = node.Value;
        snapshotRoutes.Remove(route);
        snapshots.Remove(node);
        snapshotBytes -= frame.Bytes.Length;
        return frame;
    }

    private void WakeWriter()
    {
        if (!writing)
        {
            writing = true;
            new Thread(WriteLoop) { IsBackground = true, Name = "CoopNetworkWriter" }.Start();
        }
        else Monitor.Pulse(gate);
    }

    private bool Take(out CoopFrame? frame, out bool transient)
    {
        lock (gate)
        {
            while (!closed)
            {
                if (reliable.Count > 0)
                {
                    frame = reliable.Dequeue();
                    reliableBytes -= frame.Bytes.Length;
                    transient = false;
                    return true;
                }
                if (finishing) break;
                if (snapshots.First is { } node)
                {
                    frame = RemoveSnapshot(node);
                    transient = true;
                    return true;
                }
                Monitor.Wait(gate);
            }
        }

        frame = null;
        transient = false;
        return false;
    }

    private void WriteLoop()
    {
        string reason = "发送结束";
        try
        {
            while (Take(out var frame, out bool transient))
            {
                byte[] bytes = frame!.Bytes;
                if (stream is P2pDataStream p2p)
                    p2p.WriteFrame(bytes, 0, bytes.Length, transient);
                else
                    stream.Write(bytes, 0, bytes.Length);
            }
            if (Finishing && !closed && stream is P2pDataStream draining)
                draining.Drain();
        }
        catch (Exception e) { reason = e.GetType().Name + ": " + e.Message; }
        finally { Close(reason); }
    }

    // Apply backpressure to the reader, never to Unity's game loop.
    internal bool Dispatch(CoopMessagePump pump, int characters, Action apply)
    {
        // Account for the decoded UTF-16 payload retained by the parser.
        int bytes = characters * sizeof(char);
        lock (receivingGate)
        {
            while (!closed && (receivingFrames >= MaxIncomingFrames || bytes > MaxIncomingBytes - receivingBytes))
                Monitor.Wait(receivingGate);
            if (closed) return false;
            receivingBytes += bytes;
            receivingFrames++;
        }
        pump.Post(() =>
        {
            try { apply(); }
            finally
            {
                lock (receivingGate)
                {
                    receivingBytes -= bytes;
                    receivingFrames--;
                    Monitor.Pulse(receivingGate);
                }
            }
        });
        return true;
    }

    internal void Close(string reason)
    {
        Action? completed;
        lock (gate)
        {
            if (closed) return;
            closed = true;
            reliable.Clear();
            snapshots.Clear();
            snapshotRoutes.Clear();
            completed = afterClose;
            afterClose = null;
            Monitor.Pulse(gate);
        }

        lock (receivingGate) Monitor.Pulse(receivingGate);
        try { stream.Dispose(); } catch { }
        try { tcp?.Dispose(); } catch { }
        try { Closed?.Invoke(reason); } catch { }
        try { completed?.Invoke(); } catch { }
    }

    public void Dispose() => Close("连接已关闭");
}
