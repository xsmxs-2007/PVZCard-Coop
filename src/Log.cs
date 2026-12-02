using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace PVZCard.Coop;

public static class Log
{
	private static readonly object Gate = new object();

	public static string FilePath;

	public static bool Verbose;

	private const long MaxBytes = 2097152L;

	private static long _bytes = -1L;

	private static readonly StringBuilder Buf = new StringBuilder(8192);

	private static int _lastFlushMs = Environment.TickCount;

	private static void RotateIfNeeded()
	{
		try
		{
			if (_bytes < 0)
			{
				_bytes = (File.Exists(FilePath) ? new FileInfo(FilePath).Length : 0);
			}
			if (_bytes < 2097152)
			{
				return;
			}
			string text = FilePath + ".old";
			try
			{
				if (File.Exists(text))
				{
					File.Delete(text);
				}
			}
			catch
			{
			}
			try
			{
				File.Move(FilePath, text);
			}
			catch
			{
			}
			_bytes = 0L;
		}
		catch
		{
		}
	}

	public static void Info(string msg)
	{
		try
		{
			if (FilePath == null)
			{
				FilePath = Path.Combine(Application.persistentDataPath, "coop.log");
			}
			string value = DateTime.Now.ToString("HH:mm:ss.fff") + " " + msg + Environment.NewLine;
			lock (Gate)
			{
				Buf.Append(value);
				if (Buf.Length >= 8192 || Environment.TickCount - _lastFlushMs >= 500)
				{
					FlushLocked();
				}
			}
		}
		catch
		{
		}
		try
		{
			Debug.Log("[Coop] " + msg);
		}
		catch
		{
		}
	}

	public static void Tick()
	{
		if (Buf.Length == 0 || Environment.TickCount - _lastFlushMs < 500)
		{
			return;
		}
		lock (Gate)
		{
			FlushLocked();
		}
	}

	public static void Flush()
	{
		lock (Gate)
		{
			FlushLocked();
		}
	}

	private static void FlushLocked()
	{
		try
		{
			if (Buf.Length == 0)
			{
				return;
			}
			RotateIfNeeded();
			string text = Buf.ToString();
			File.AppendAllText(FilePath, text);
			if (_bytes >= 0)
			{
				_bytes += text.Length;
			}
		}
		catch
		{
		}
		Buf.Length = 0;
		_lastFlushMs = Environment.TickCount;
	}

	public static void Error(string msg)
	{
		Info("ERROR " + msg);
		try
		{
			Debug.LogError("[Coop] " + msg);
		}
		catch
		{
		}
	}
}
