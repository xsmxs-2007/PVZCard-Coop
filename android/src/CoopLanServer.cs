using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace PVZCard.Coop.Android;

internal sealed class CoopLanServer : IDisposable
{
    internal sealed class Peer(CoopFrameChannel channel) : IDisposable
    {
        internal bool Closed => channel.IsClosed;
        internal bool Finishing => channel.Finishing;
        internal void Accepted() => channel.CompleteHandshake();

        internal void Send(CoopFrame frame, string? snapshotRoute = null) => channel.Send(frame, snapshotRoute);

        internal void Finish(CoopFrame? finalFrame = null)
        {
            if (!channel.Finish(finalFrame)) Dispose();
        }

        internal void Read(Action<Peer, string, JsonNode?> receive)
        {
            try
            {
                while (!Closed && channel.ReadFrame() is { } frame)
                {
                    if (JsonNode.Parse(frame) is not JsonObject message ||
                        message["t"] is not JsonValue kind || !kind.TryGetValue<string>(out var type))
                        break;
                    var data = message["d"];
                    if (CoopMessagePump.IsReplaceableSnapshot(type, data is JsonObject snapshot && snapshot["description"] is JsonObject))
                    {
                        string? target = data is JsonObject payload ? CoopHost.Read(payload, "to", "") : null;
                        MainThreadPump.PostSnapshot(this, CoopMessagePump.SnapshotRoute(null, target),
                            () => receive(this, type, data), frame.Length);
                    }
                    else if (!MainThreadPump.Dispatch(channel, frame.Length, () => receive(this, type, data)))
                        break;
                }
            }
            catch (Exception e) when (e is System.IO.IOException or ObjectDisposedException or System.Text.Json.JsonException)
            {
                // The peer disconnected or sent an invalid frame.
            }
            finally { Dispose(); }
        }

        public void Dispose() => channel.Dispose();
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
                Attach(new CoopFrameChannel(socket));
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException or InvalidOperationException)
            {
                if (!_disposed)
                    CoopPlugin.Logger.LogWarning($"[coop] LAN listener stopped: {e.Message}");
                return;
            }
        }
    }

    internal void Attach(CoopFrameChannel channel)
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
