using System;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace PVZCard.Coop;

public class Peer
{
	private readonly TcpClient _client;

	private readonly Stream _stream;

	private readonly object _writeLock = new object();

	private Thread _reader;

	private int _closed;
	private int sendingSpectatorState;

	public string Id;

	public string Name;

	public bool IsHostPeer;

	internal bool MobileWaves;
	internal bool CoopHeartbeat;
	internal float LastCoopMessage;

	public bool Alive => Volatile.Read(ref _closed) == 0;

	public event Action<Peer, string> Message;

	public event Action<Peer, string> Closed;

	public Peer(TcpClient client)
	{
		_client = client;
		_client.NoDelay = true;
		_stream = client.GetStream();
	}

	internal Peer(Stream stream) => _stream = stream;
	internal void CompleteHandshake() => (_stream as P2pDataStream)?.CompleteHandshake();

	public void Start()
	{
		_reader = new Thread(ReadLoop)
		{
			IsBackground = true,
			Name = "CoopPeerRead"
		};
		_reader.Start();
	}

	private void ReadLoop()
	{
		string arg = "closed";
		try
		{
			byte[] array = new byte[4];
			while (Alive)
			{
				if (!ReadExact(array, 4))
				{
					arg = "eof";
					break;
				}
				int num = BitConverter.ToInt32(array, 0);
				if (num <= 0 || num > 4194304)
				{
					arg = "bad length " + num;
					break;
				}
				byte[] array2 = new byte[num];
				if (!ReadExact(array2, num))
				{
					arg = "eof body";
					break;
				}
				string arg2 = Encoding.UTF8.GetString(array2);
				try
				{
					this.Message?.Invoke(this, arg2);
				}
				catch (Exception ex)
				{
					Log.Error("peer message handler: " + ex);
				}
			}
		}
		catch (Exception ex2)
		{
			arg = ex2.GetType().Name + ": " + ex2.Message;
		}
		finally
		{
			Close(arg);
		}
	}

	private bool ReadExact(byte[] buffer, int count)
	{
		int num;
		for (int i = 0; i < count; i += num)
		{
			num = _stream.Read(buffer, i, count - i);
			if (num <= 0)
			{
				return false;
			}
		}
		return true;
	}

	public void Send(string json) => Send(json, transient: false);

	private void Send(string json, bool transient)
	{
		if (!Alive)
		{
			return;
		}
		byte[] bytes = Encoding.UTF8.GetBytes(json);
		byte[] array = new byte[4 + bytes.Length];
		Buffer.BlockCopy(BitConverter.GetBytes(bytes.Length), 0, array, 0, 4);
		Buffer.BlockCopy(bytes, 0, array, 4, bytes.Length);
		lock (_writeLock)
		{
			try
			{
				if (transient && _stream is P2pDataStream p2p)
					p2p.WriteFrame(array, 0, array.Length, transient: true);
				else
				{
					_stream.Write(array, 0, array.Length);
					_stream.Flush();
				}
			}
			catch (Exception ex)
			{
				Log.Info("send failed: " + ex.Message);
				Close();
			}
		}
	}

	public void Send(Envelope envelope)
	{
		Send(envelope.ToJson());
	}

	internal void SendSpectatorState(Envelope envelope)
	{
		if (!Alive || Interlocked.CompareExchange(ref sendingSpectatorState, 1, 0) != 0) return;
		ThreadPool.QueueUserWorkItem(_ =>
		{
			try { Send(envelope.ToJson(), transient: true); }
			catch (Exception ex) { Log.Error("spectator send: " + ex.Message); }
			finally { Volatile.Write(ref sendingSpectatorState, 0); }
		});
	}

	public void Close() => Close("local close");

	private void Close(string reason)
	{
		if (Interlocked.Exchange(ref _closed, 1) != 0)
		{
			return;
		}
		try
		{
			_stream.Close();
		}
		catch
		{
		}
		try
		{
			_client?.Close();
		}
		catch
		{
		}
		try
		{
			this.Closed?.Invoke(this, reason);
		}
		catch
		{
		}
	}
}
