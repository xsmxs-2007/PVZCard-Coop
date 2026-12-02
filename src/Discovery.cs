using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using UnityEngine;

namespace PVZCard.Coop;

public class Discovery
{
	public const int DiscoveryPort = 47777;

	public const string AppTag = "pvzcoop";

	private UdpClient _listener;

	private Thread _thread;

	private volatile bool _running;

	private UdpClient _beacon;

	private float _beaconTimer;

	public string RoomName;

	public string HostName;

	public int TcpPort;

	public int PlayerCount;

	public int MaxPlayers = 4;

	public bool Started;

	public ConcurrentQueue<RoomInfo> Found = new ConcurrentQueue<RoomInfo>();

	public readonly Dictionary<string, float> LastSeen = new Dictionary<string, float>();

	private static List<string> _unicast;

	private static float _unicastRefresh;

	private static List<string> _broadcasts;

	private static float _broadcastRefresh;

	public void StartListener()
	{
		if (!_running)
		{
			_running = true;
			_thread = new Thread(ListenLoop)
			{
				IsBackground = true,
				Name = "CoopDiscovery"
			};
			_thread.Start();
		}
	}

	private void ListenLoop()
	{
		try
		{
			_listener = new UdpClient();
			_listener.ExclusiveAddressUse = false;
			_listener.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, optionValue: true);
			_listener.Client.Bind(new IPEndPoint(IPAddress.Any, 47777));
			Log.Info("discovery listening on " + 47777);
		}
		catch (Exception ex)
		{
			Log.Error("discovery listen failed: " + ex.Message);
			_running = false;
			return;
		}
		IPEndPoint remoteEP = new IPEndPoint(IPAddress.Any, 0);
		while (_running)
		{
			try
			{
				byte[] bytes = _listener.Receive(ref remoteEP);
				string text = Encoding.UTF8.GetString(bytes);
				if (text.Contains("pvzcoop"))
				{
					RoomInfo roomInfo = JsonConvert.DeserializeObject<RoomInfo>(text);
					if (roomInfo != null && !(roomInfo.app != "pvzcoop"))
					{
						string text2 = remoteEP.Address.ToString();
						roomInfo.ip = (IsSelfAddress(text2) ? "127.0.0.1" : text2);
						Found.Enqueue(roomInfo);
					}
				}
			}
			catch (Exception)
			{
				if (!_running)
				{
					break;
				}
			}
		}
	}

	public void StartBeacon(string room, string hostName, int tcpPort, int players, int max, bool started)
	{
		RoomName = room;
		HostName = hostName;
		TcpPort = tcpPort;
		PlayerCount = players;
		MaxPlayers = max;
		Started = started;
		if (_beacon == null)
		{
			try
			{
				_beacon = new UdpClient();
				_beacon.EnableBroadcast = true;
			}
			catch (Exception ex)
			{
				Log.Error("beacon init failed: " + ex.Message);
			}
		}
		_beaconTimer = 0f;
	}

	public void StopBeacon()
	{
		try
		{
			_beacon?.Close();
		}
		catch
		{
		}
		_beacon = null;
	}

	public void Tick(float dt)
	{
		if (_beacon == null)
		{
			return;
		}
		_beaconTimer -= dt;
		if (_beaconTimer > 0f)
		{
			return;
		}
		_beaconTimer = 1f;
		try
		{
			RoomInfo value = new RoomInfo
			{
				app = "pvzcoop",
				v = 1,
				room = RoomName,
				hostName = HostName,
				port = TcpPort,
				count = PlayerCount,
				max = MaxPlayers,
				state = (Started ? "run" : "lobby")
			};
			byte[] bytes = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(value));
			_beacon.Send(bytes, bytes.Length, new IPEndPoint(IPAddress.Broadcast, 47777));
			foreach (string item in LocalAddresses())
			{
				try
				{
					IPEndPoint endPoint = new IPEndPoint(IPAddress.Parse(item), 47777);
					_beacon.Send(bytes, bytes.Length, endPoint);
				}
				catch
				{
				}
			}
		}
		catch (Exception ex)
		{
			Log.Info("beacon send failed: " + ex.Message);
		}
	}

	public static List<string> LocalUnicast()
	{
		if (_unicast != null && Time.realtimeSinceStartup - _unicastRefresh < 30f)
		{
			return _unicast;
		}
		_unicastRefresh = Time.realtimeSinceStartup;
		List<string> list = new List<string> { "127.0.0.1", "::1" };
		try
		{
			NetworkInterface[] allNetworkInterfaces = NetworkInterface.GetAllNetworkInterfaces();
			foreach (NetworkInterface networkInterface in allNetworkInterfaces)
			{
				if (networkInterface.OperationalStatus != OperationalStatus.Up)
				{
					continue;
				}
				foreach (UnicastIPAddressInformation unicastAddress in networkInterface.GetIPProperties().UnicastAddresses)
				{
					AddressFamily addressFamily = unicastAddress.Address.AddressFamily;
					if (addressFamily == AddressFamily.InterNetwork || addressFamily == AddressFamily.InterNetworkV6)
					{
						string item = unicastAddress.Address.ToString();
						if (!list.Contains(item))
						{
							list.Add(item);
						}
					}
				}
			}
		}
		catch
		{
		}
		_unicast = list;
		return list;
	}

	public static bool IsSelfAddress(string ip)
	{
		if (string.IsNullOrEmpty(ip))
		{
			return false;
		}
		if (!IPAddress.TryParse(ip.Trim().Trim('[', ']'), out var address))
		{
			return false;
		}
		if (IPAddress.IsLoopback(address))
		{
			return true;
		}
		foreach (string item in LocalUnicast())
		{
			if (IPAddress.TryParse(item, out var address2) && address2.Equals(address))
			{
				return true;
			}
		}
		return false;
	}

	public static string PreferLoopback(string ip)
	{
		if (string.IsNullOrEmpty(ip))
		{
			return ip;
		}
		string text = ip.Trim();
		if (!IsSelfAddress(text))
		{
			return text;
		}
		if (IPAddress.TryParse(text.Trim('[', ']'), out var address) && address.AddressFamily == AddressFamily.InterNetworkV6)
		{
			return "::1";
		}
		return "127.0.0.1";
	}

	public static List<string> LocalAddresses()
	{
		if (_broadcasts != null && Time.realtimeSinceStartup - _broadcastRefresh < 30f)
		{
			return _broadcasts;
		}
		_broadcastRefresh = Time.realtimeSinceStartup;
		List<string> list = new List<string>();
		try
		{
			NetworkInterface[] allNetworkInterfaces = NetworkInterface.GetAllNetworkInterfaces();
			foreach (NetworkInterface networkInterface in allNetworkInterfaces)
			{
				if (networkInterface.OperationalStatus != OperationalStatus.Up || networkInterface.NetworkInterfaceType == NetworkInterfaceType.Loopback)
				{
					continue;
				}
				foreach (UnicastIPAddressInformation unicastAddress in networkInterface.GetIPProperties().UnicastAddresses)
				{
					if (unicastAddress.Address.AddressFamily != AddressFamily.InterNetwork)
					{
						continue;
					}
					IPAddress iPv4Mask = unicastAddress.IPv4Mask;
					if (iPv4Mask == null)
					{
						continue;
					}
					byte[] addressBytes = unicastAddress.Address.GetAddressBytes();
					byte[] addressBytes2 = iPv4Mask.GetAddressBytes();
					if (addressBytes.Length == 4 && addressBytes2.Length == 4)
					{
						byte[] array = new byte[4];
						for (int j = 0; j < 4; j++)
						{
							array[j] = (byte)(addressBytes[j] | (~addressBytes2[j] & 0xFF));
						}
						string item = array[0] + "." + array[1] + "." + array[2] + "." + array[3];
						if (!list.Contains(item))
						{
							list.Add(item);
						}
					}
				}
			}
		}
		catch
		{
		}
		_broadcasts = list;
		return list;
	}

	public void Stop()
	{
		_running = false;
		try
		{
			_listener?.Close();
		}
		catch
		{
		}
		_listener = null;
		StopBeacon();
	}
}
