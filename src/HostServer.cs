using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace PVZCard.Coop;

public class HostServer
{
	private TcpListener _listener;

	private Thread _acceptThread;

	private volatile bool _running;

	private readonly List<Peer> _peers = new List<Peer>();

	private readonly object _gate = new object();

	public int Port { get; private set; }

	public IReadOnlyList<Peer> Peers
	{
		get
		{
			lock (_gate)
			{
				return _peers.ToArray();
			}
		}
	}

	public event Action<Peer> PeerConnected;

	public event Action<Peer, string> PeerMessage;

	public event Action<Peer, string> PeerClosed;

	public bool Start(int preferredPort, bool strict = false)
	{
		int num = (strict ? preferredPort : (preferredPort + 19));
		for (int i = preferredPort; i <= num; i++)
		{
			try
			{
				TcpListener tcpListener = CreateListener(i);
				tcpListener.Start();
				_listener = tcpListener;
				Port = i;
				_running = true;
				_acceptThread = new Thread(AcceptLoop)
				{
					IsBackground = true,
					Name = "CoopAccept"
				};
				_acceptThread.Start();
				Log.Info("server listening on " + i);
				return true;
			}
			catch (Exception)
			{
			}
		}
		Log.Error("no free tcp port near " + preferredPort + (strict ? " (fixed port requested)" : ""));
		return false;
	}

	private static TcpListener CreateListener(int port)
	{
		try
		{
			TcpListener tcpListener = new TcpListener(IPAddress.IPv6Any, port);
			if (EnableDualMode(tcpListener.Server))
			{
				Log.Info("listener mode: dual-stack (v4+v6)");
				return tcpListener;
			}
			try
			{
				tcpListener.Stop();
			}
			catch
			{
			}
		}
		catch (Exception)
		{
		}
		Log.Info("listener mode: ipv4 only");
		return new TcpListener(IPAddress.Any, port);
	}

	private static bool EnableDualMode(Socket s)
	{
		try
		{
			s.DualMode = true;
			return true;
		}
		catch
		{
		}
		try
		{
			s.SetSocketOption(SocketOptionLevel.IPv6, SocketOptionName.IPv6Only, optionValue: false);
			return true;
		}
		catch
		{
		}
		try
		{
			s.SetSocketOption(SocketOptionLevel.IPv6, SocketOptionName.IPv6Only, 0);
			return true;
		}
		catch
		{
		}
		return false;
	}

	public static string DescribeAddress(IPAddress a)
	{
		if (a == null)
		{
			return "?";
		}
		try
		{
			if (a.IsIPv4MappedToIPv6)
			{
				return a.MapToIPv4().ToString();
			}
		}
		catch
		{
		}
		return a.ToString();
	}

	private void AcceptLoop()
	{
		while (_running)
		{
			TcpClient tcpClient;
			try
			{
				tcpClient = _listener.AcceptTcpClient();
			}
			catch (Exception)
			{
				if (!_running)
				{
					break;
				}
				continue;
			}
			Attach(new Peer(tcpClient), DescribeAddress(((IPEndPoint)tcpClient.Client.RemoteEndPoint).Address));
		}
	}

	internal Peer AttachP2p(Stream stream) => Attach(new Peer(stream), "P2P");

	private Peer Attach(Peer peer, string address)
	{
		peer.Message += (p, message) => PeerMessage?.Invoke(p, message);
		peer.Closed += (p, reason) =>
		{
			lock (_gate)
			{
				_peers.Remove(p);
			}
			PeerClosed?.Invoke(p, reason);
		};
		lock (_gate)
		{
			if (!_running)
			{
				peer.Close();
				return peer;
			}
			if (_peers.Count >= 12)
			{
				peer.Close();
				return peer;
			}
			_peers.Add(peer);
		}
		Log.Info("peer connected from " + address);
		try { PeerConnected?.Invoke(peer); }
		catch (Exception ex) { Log.Error("PeerConnected handler: " + ex); }
		peer.Start();
		return peer;
	}

	public void Broadcast(Envelope envelope)
	{
		BroadcastExcept(null, envelope);
	}

	public void BroadcastExcept(Peer except, Envelope envelope)
	{
		CoopFrame frame;
		try { frame = CoopFrame.Encode(envelope.ToJson()); }
		catch (InvalidDataException error)
		{
			Log.Error("broadcast: " + error.Message);
			return;
		}
		foreach (Peer peer in Peers)
			if (peer != except && !string.IsNullOrEmpty(peer.Id)) peer.Send(frame);
	}

	public void Stop()
	{
		_running = false;
		try
		{
			_listener?.Stop();
		}
		catch
		{
		}
		foreach (Peer peer in Peers)
		{
			peer.Close();
		}
		lock (_gate)
		{
			_peers.Clear();
		}
	}
}
