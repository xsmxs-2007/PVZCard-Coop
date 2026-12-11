using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace PVZCard.Coop.Android;

internal sealed class CoopLanServer : IDisposable
{
    internal sealed class Peer(FrameChannel channel) : IDisposable
    {
        private readonly FrameChannel _channel = channel;
        private readonly BlockingCollection<(string Frame, bool Transient)> _outbox = new(64);
        private const int MaxPending = 24;
        private readonly SemaphoreSlim _pending = new(MaxPending);
        private int _closed;

        internal bool Closed => Volatile.Read(ref _closed) != 0;
        internal bool Finishing => _outbox.IsAddingCompleted;
        internal void Accepted() => _channel.AllowIdle();

        internal void Send(string frame, bool spectatorState = false)
        {
            if (Closed)
                return;
            bool transient = spectatorState && _channel.UsesP2p;
            if (transient && _outbox.Count != 0)
                return;
            try
            {
                if (!_outbox.TryAdd((frame, transient)) && !transient)
                    Dispose();
            }
            catch (InvalidOperationException)
            {
                // The connection is already closing.
            }
        }

        internal void Finish() => _outbox.CompleteAdding();

        internal void Read(Action<Peer, string, JsonNode?> receive)
        {
            _ = Task.Run(Write);
            try
            {
                while (!Closed && _channel.ReadFrame() is { } frame)
                {
                    if (JsonNode.Parse(frame) is not JsonObject message ||
                        message["t"] is not JsonValue kind || !kind.TryGetValue<string>(out var type))
                        break;
                    if (_channel.UsesP2p && type == "watchState" && _pending.CurrentCount <= MaxPending - 4)
                        continue;
                    if (!_pending.Wait(0))
                        break;
                    MainThreadPump.Post(() =>
                    {
                        try { receive(this, type, message["d"]); }
                        finally { _pending.Release(); }
                    });
                }
            }
            catch (Exception e) when (e is System.IO.IOException or ObjectDisposedException or System.Text.Json.JsonException)
            {
                // The peer disconnected or sent an invalid frame.
            }
            finally
            {
                Dispose();
            }
        }

        private void Write()
        {
            try
            {
                foreach (var (frame, transient) in _outbox.GetConsumingEnumerable())
                    _channel.WriteFrame(frame, transient);
            }
            catch (Exception e) when (e is System.IO.IOException or ObjectDisposedException)
            {
                // The reader or the room owner closed the connection.
            }
            finally
            {
                Dispose();
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _closed, 1) != 0)
                return;
            _outbox.CompleteAdding();
            _channel.Dispose();
        }
    }

    private readonly TcpListener _listener;
    private readonly ConcurrentDictionary<Peer, byte> _connections = new();
    private readonly Action<Peer, string, JsonNode?> _receive;
    private readonly Action<Peer> _closed;
    private volatile bool _disposed;

    internal CoopLanServer(int port, Action<Peer, string, JsonNode?> receive, Action<Peer> closed)
    {
        _receive = receive;
        _closed = closed;
        _listener = Listen(port);
        _ = Task.Run(Accept);
    }

    private static TcpListener Listen(int port)
    {
        if (Socket.OSSupportsIPv6)
        {
            var dual = new TcpListener(IPAddress.IPv6Any, port);
            try
            {
                dual.Server.DualMode = true;
                dual.Start(12);
                return dual;
            }
            catch (Exception e) when (e is SocketException or NotSupportedException)
            {
                dual.Stop();
            }
        }
        var listener = new TcpListener(IPAddress.Any, port);
        listener.Start(12);
        return listener;
    }

    private async Task Accept()
    {
        while (!_disposed)
        {
            try
            {
                var socket = await _listener.AcceptTcpClientAsync().ConfigureAwait(false);
                Attach(new FrameChannel(socket, 15_000));
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException or InvalidOperationException)
            {
                if (!_disposed)
                    CoopPlugin.Logger.LogWarning($"[coop] LAN listener stopped: {e.Message}");
                return;
            }
        }
    }

    internal void Attach(FrameChannel channel)
    {
        if (_disposed || _connections.Count >= 12)
        {
            channel.Dispose();
            return;
        }
        var peer = new Peer(channel);
        _connections.TryAdd(peer, 0);
        if (_disposed)
            peer.Dispose();
        _ = Task.Run(() =>
        {
            try { peer.Read(_receive); }
            finally
            {
                _connections.TryRemove(peer, out _);
                MainThreadPump.Post(() => _closed(peer));
            }
        });
    }

    public void Dispose()
    {
        _disposed = true;
        _listener.Stop();
        foreach (var peer in _connections.Keys)
            if (!peer.Finishing)
                peer.Dispose();
    }
}
