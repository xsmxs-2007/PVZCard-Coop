using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;

namespace PVZCard.Coop;

public class ClientLink
{
	private Peer _peer;

	public string LastError;

	public bool Connected
	{
		get
		{
			if (_peer != null)
			{
				return _peer.Alive;
			}
			return false;
		}
	}

	public event Action<string> Message;

	public event Action<string> Closed;

	public bool Connect(string host, int port)
	{
		LastError = null;
		List<IPAddress> list = ResolveTargets(host);
		if (list.Count == 0)
		{
			LastError = "找不到该 IP：" + host;
			Log.Error("connect failed: cannot resolve " + host);
			return false;
		}
		SocketError socketError = SocketError.Success;
		string text = null;
		foreach (IPAddress item in list)
		{
			try
			{
				TcpClient tcpClient = new TcpClient(item.AddressFamily);
				tcpClient.NoDelay = true;
				IAsyncResult asyncResult = tcpClient.BeginConnect(item, port, null, null);
				if (!asyncResult.AsyncWaitHandle.WaitOne(3000))
				{
					tcpClient.Close();
					socketError = SocketError.TimedOut;
					Log.Error("connect timeout " + item?.ToString() + ":" + port);
					continue;
				}
				tcpClient.EndConnect(asyncResult);
				Attach(new Peer(tcpClient));
				Log.Info("connected to " + item?.ToString() + ":" + port);
				return true;
			}
			catch (SocketException ex)
			{
				socketError = ex.SocketErrorCode;
				text = ex.Message;
				Log.Error("connect " + item?.ToString() + ":" + port + " failed: " + ex.SocketErrorCode);
			}
			catch (Exception ex2)
			{
				text = ex2.Message;
				Log.Error("connect " + item?.ToString() + ":" + port + " error: " + ex2.Message);
			}
		}
		switch (socketError)
		{
		case SocketError.ConnectionRefused:
			LastError = "连接被拒绝：对方还没有创建房间，或端口不对";
			break;
		case SocketError.HostNotFound:
		case SocketError.NoData:
			LastError = "找不到该 IP：" + host;
			break;
		case SocketError.TimedOut:
			LastError = "连接超时：检查防火墙/是否同一局域网";
			break;
		default:
			if (!string.IsNullOrEmpty(text))
			{
				LastError = "连接失败：" + text;
			}
			else
			{
				LastError = "连接失败：" + socketError;
			}
			break;
		}
		Log.Error("connect gave up: " + LastError);
		return false;
	}

	internal void Attach(Stream stream) => Attach(new Peer(stream));
	internal void CompleteHandshake() => _peer?.CompleteHandshake();

	internal void Dispatch(CoopMessagePump pump, int characters, Action apply) => _peer?.Dispatch(pump, characters, apply);

	internal void Finish(Envelope envelope, Action complete = null)
	{
		var peer = _peer;
		_peer = null;
		if (peer == null) complete?.Invoke();
		else peer.Finish(envelope, complete);
	}

	private void Attach(Peer peer)
	{
		_peer = peer;
		peer.Message += (_, message) => Message?.Invoke(message);
		peer.Closed += (_, reason) => Closed?.Invoke(reason);
		peer.Start();
	}

	private static List<IPAddress> ResolveTargets(string host)
	{
		List<IPAddress> list = new List<IPAddress>();
		if (string.IsNullOrWhiteSpace(host))
		{
			return list;
		}
		string text = host.Trim();
		if (text.Length > 2 && text[0] == '[' && text[text.Length - 1] == ']')
		{
			text = text.Substring(1, text.Length - 2);
		}
		if (IPAddress.TryParse(text, out var address))
		{
			list.Add(address);
			return list;
		}
		try
		{
			IPAddress[] hostAddresses = Dns.GetHostAddresses(text);
			List<IPAddress> list2 = new List<IPAddress>();
			IPAddress[] array = hostAddresses;
			foreach (IPAddress iPAddress in array)
			{
				if (iPAddress.AddressFamily == AddressFamily.InterNetwork)
				{
					if (!list.Contains(iPAddress))
					{
						list.Add(iPAddress);
					}
				}
				else if (iPAddress.AddressFamily == AddressFamily.InterNetworkV6 && !list2.Contains(iPAddress))
				{
					list2.Add(iPAddress);
				}
			}
			list.AddRange(list2);
		}
		catch (Exception ex)
		{
			Log.Error("resolve " + text + " failed: " + ex.Message);
		}
		return list;
	}

	public void Send(Envelope envelope)
	{
		_peer?.Send(envelope);
	}

	internal void SendSpectatorState(Envelope envelope) => _peer?.SendSpectatorState(envelope);

	public void Close()
	{
		Peer peer = _peer;
		_peer = null;
		peer?.Close();
	}
}
