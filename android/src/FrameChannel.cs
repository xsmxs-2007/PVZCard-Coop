using System;
using System.IO;
using System.Net.Sockets;
using System.Text;

namespace PVZCard.Coop.Android;

/// <summary>
/// Wire format shared with the PC patch (PVZCard.Coop / coop_net.cpp):
/// 4-byte little-endian int32 length, then that many bytes of UTF-8 JSON.
/// </summary>
public sealed class FrameChannel : IDisposable
{
    private const int MaxFrame = 4 * 1024 * 1024;

    private readonly TcpClient? _tcp;
    private readonly Stream _stream;
    private readonly object _writeLock = new();
    private readonly byte[] _header = new byte[4];

    public FrameChannel(TcpClient tcp, int readTimeout = 120_000)
    {
        _tcp = tcp;
        _tcp.NoDelay = true;
        _stream = tcp.GetStream();
        _stream.ReadTimeout = readTimeout;
        _stream.WriteTimeout = 2_000;
    }

    internal FrameChannel(Stream stream) => _stream = stream;

    internal bool UsesP2p => _stream is P2pDataStream;

    internal void CompleteP2pHandshake() => (_stream as P2pDataStream)?.CompleteHandshake();

    internal void AllowIdle()
    {
        CompleteP2pHandshake();
        if (_stream.CanTimeout)
            _stream.ReadTimeout = System.Threading.Timeout.Infinite;
    }

    public string? ReadFrame()
    {
        if (!ReadExactly(_header, 4))
            return null;

        int len = _header[0] | (_header[1] << 8) | (_header[2] << 16) | (_header[3] << 24);
        if (len <= 0 || len > MaxFrame)
            throw new InvalidDataException($"bad frame length {len}");

        var body = new byte[len];
        if (!ReadExactly(body, len))
            return null;

        return Encoding.UTF8.GetString(body);
    }

    public void WriteFrame(string json) => WriteFrame(json, transient: false);

    internal bool WriteFrame(string json, bool transient)
    {
        var body = Encoding.UTF8.GetBytes(json);
        if (body.Length > MaxFrame)
            throw new InvalidDataException($"frame too large {body.Length}");

        lock (_writeLock)
        {
            var frame = new byte[4 + body.Length];
            frame[0] = (byte)(body.Length & 0xFF);
            frame[1] = (byte)((body.Length >> 8) & 0xFF);
            frame[2] = (byte)((body.Length >> 16) & 0xFF);
            frame[3] = (byte)((body.Length >> 24) & 0xFF);
            Buffer.BlockCopy(body, 0, frame, 4, body.Length);
            if (transient && _stream is P2pDataStream p2p)
                return p2p.WriteFrame(frame, 0, frame.Length, transient: true);
            _stream.Write(frame, 0, frame.Length);
            _stream.Flush();
            return true;
        }
    }

    private bool ReadExactly(byte[] buffer, int count)
    {
        int got = 0;
        while (got < count)
        {
            int n;
            try
            {
                n = _stream.Read(buffer, got, count - got);
            }
            catch (IOException) when (got > 0)
            {
                throw;
            }

            if (n == 0)
                return false;
            got += n;
        }

        return true;
    }

    public void Dispose()
    {
        try { _stream.Dispose(); } catch { /* ignore */ }
        try { _tcp?.Dispose(); } catch { /* ignore */ }
    }
}
