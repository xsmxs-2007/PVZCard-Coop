using System;
using System.IO;
using System.Net.Sockets;
using System.Threading;

namespace PVZCard.Coop;

public class Peer
{
    private readonly CoopFrameChannel channel;

    public string Id;
    public string Name;
    public bool IsHostPeer;
    internal bool MobileWaves;
    internal bool CoopHeartbeat;
    internal float LastCoopMessage;

    public bool Alive => !channel.IsClosed;
    internal bool Finishing => channel.Finishing;
    public event Action<Peer, string> Message;
    public event Action<Peer, string> Closed;

    public Peer(TcpClient client) : this(new CoopFrameChannel(client)) { }

    internal Peer(Stream stream) : this(new CoopFrameChannel(stream)) { }

    private Peer(CoopFrameChannel channel)
    {
        this.channel = channel;
        channel.Closed += reason => Closed?.Invoke(this, reason);
    }

    internal void CompleteHandshake() => channel.CompleteHandshake();

    public void Start() => new Thread(ReadLoop) { IsBackground = true, Name = "CoopPeerRead" }.Start();

    private void ReadLoop()
    {
        string reason = "eof";
        try
        {
            while (Alive && channel.ReadFrame() is string json)
            {
                try { Message?.Invoke(this, json); }
                catch (Exception error) { Log.Error("peer message handler: " + error); }
            }
        }
        catch (Exception error) { reason = error.GetType().Name + ": " + error.Message; }
        finally { channel.Close(reason); }
    }

    internal void Dispatch(CoopMessagePump pump, int characters, Action apply) => channel.Dispatch(pump, characters, apply);

    internal void Send(CoopFrame frame) => channel.Send(frame);

    public void Send(Envelope envelope) => Send(envelope.ToJson());

    public void Send(string json)
    {
        try { Send(CoopFrame.Encode(json)); }
        catch (InvalidDataException error) { Log.Error("send: " + error.Message); }
    }

    internal void SendSpectatorState(Envelope envelope)
    {
        try
        {
            channel.Send(CoopFrame.Encode(envelope.ToJson()),
                CoopMessagePump.SnapshotRoute(envelope.d?.Value<string>("from"), envelope.d?.Value<string>("to")));
        }
        catch (InvalidDataException error) { Log.Error("spectator send: " + error.Message); }
    }

    internal void Finish(Envelope envelope, Action complete = null)
    {
        if (channel.Finish(CoopFrame.Encode(envelope.ToJson()), complete)) return;
        Close();
        complete?.Invoke();
    }

    public void Close() => channel.Close("local close");
}
