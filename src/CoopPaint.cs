using System;
using System.Collections.Generic;
using Game;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace PVZCard.Coop;

public static partial class CoopPaint
{
	private class Stroke
	{
		public string id;

		public List<Vector2> pts = new List<Vector2>();

		public float born;

		public Color color = Color.white;

		public bool mine;
	}

	public enum Tool
	{
		None,
		Pen,
		Eraser
	}

	private const string ExtraKey = "paint";

	private const float SendInterval = 0.05f;

	private const int MaxPoints = 600;

	private static readonly List<Stroke> _strokes = new List<Stroke>();

	private static Stroke _local;

	private static float _lastSend;

	private static bool _subscribed;

	private static Texture2D _white;

	private static int _strokeSeq;

	public static bool Enabled = true;

	public static KeyCode Key = KeyCode.LeftAlt;

	public static Tool Current = Tool.None;

	private static int _mapId;

	internal static Transform MapOrigin;

	private static float _testAt = -1f;

	private static bool _testDone;

	public static bool PaintingBlock
	{
		get
		{
			CoopSession i = CoopSession.I;
			if (Enabled && Current != Tool.None && i != null && i.RunActive)
			{
				return i.LocalScene == SceneType.OverWorld;
			}
			return false;
		}
	}

	private static Camera MapCam
	{
		get
		{
			Camera main = Camera.main;
			if (main != null && main.isActiveAndEnabled)
			{
				return main;
			}
			try
			{
				Camera[] array = UnityEngine.Object.FindObjectsOfType<Camera>();
				for (int i = 0; i < array.Length; i++)
				{
					if (array[i] != null && array[i].isActiveAndEnabled)
					{
						return array[i];
					}
				}
			}
			catch
			{
			}
			return null;
		}
	}

	public static int StrokeCount => _strokes.Count;

	public static void Init(string[] args, CoopConfig cfg)
	{
		try
		{
			foreach (string text in args)
			{
				if (text.StartsWith("--coop-testtool=", StringComparison.OrdinalIgnoreCase))
				{
					string text2 = text.Substring("--coop-testtool=".Length).Trim().ToLowerInvariant();
					Current = ((text2 == "pen") ? Tool.Pen : ((text2 == "eraser") ? Tool.Eraser : Tool.None));
				}
				if (text == "--coop-paint=off" || text == "--coop-paint=0")
				{
					Enabled = false;
				}
				if (text == "--coop-paint=on" || text == "--coop-paint=1")
				{
					Enabled = true;
				}
				if (text.StartsWith("--coop-paint-key=", StringComparison.OrdinalIgnoreCase))
				{
					string text3 = text.Substring("--coop-paint-key=".Length).Trim();
					if (Enum.TryParse<KeyCode>(text3, ignoreCase: true, out var result))
					{
						Key = result;
					}
					else if (string.Equals(text3, "alt", StringComparison.OrdinalIgnoreCase))
					{
						Key = KeyCode.LeftAlt;
					}
					else if (string.Equals(text3, "ctrl", StringComparison.OrdinalIgnoreCase))
					{
						Key = KeyCode.LeftControl;
					}
					else if (string.Equals(text3, "shift", StringComparison.OrdinalIgnoreCase))
					{
						Key = KeyCode.LeftShift;
					}
				}
			}
			Log.Info("paint: enabled=" + Enabled + " key=" + Key);
		}
		catch (Exception ex)
		{
			Log.Error("paint init: " + ex.Message);
		}
	}

	private static void Subscribe()
	{
		if (_subscribed)
		{
			return;
		}
		CoopSession i = CoopSession.I;
		if (i == null)
		{
			return;
		}
		i.OnExtra += delegate(string key, string data)
		{
			if (string.Equals(key, "paint", StringComparison.OrdinalIgnoreCase))
			{
				OnRemote(data);
			}
		};
		_subscribed = true;
	}

	private static Color MyColor()
	{
		CoopSession i = CoopSession.I;
		int index = 0;
		try
		{
			for (int j = 0; j < i.Players.Count; j++)
			{
				if (i.Players[j] != null && i.Players[j].id == CoopConfig.Current.id)
				{
					index = j;
					break;
				}
			}
		}
		catch
		{
		}
		return ColorUtil.Of(index);
	}

	public static void Tick(float dt)
	{
		if (!Enabled)
		{
			return;
		}
		Subscribe();
		TestTick();
		try
		{
			CoopSession i = CoopSession.I;
			if (i == null || !i.RunActive)
			{
				_local = null;
				_mapId = 0;
				Current = Tool.None;
				if (_strokes.Count > 0)
				{
					_strokes.Clear();
					erasePending.Clear();
				}
			}
			else if (i.LocalScene != SceneType.OverWorld)
			{
				if (_local != null)
				{
					Send("e", _local, _local.pts);
					_local = null;
				}
			}
			else
			{
				CheckChapter();
			}
		}
		catch (Exception ex)
		{
			Log.Error("paint tick: " + ex.Message);
		}
	}

	private static void CheckChapter()
	{
		try
		{
			RogueManager instance = BaseMonoManager<RogueManager>.Instance;
			if (instance == null)
			{
				return;
			}
			int num = instance.CurrentMapIndex + 1;
			if (_mapId == 0)
			{
				_mapId = num;
			}
			else if (num != _mapId)
			{
				_mapId = num;
				if (_strokes.Count > 0)
				{
					_strokes.Clear();
					erasePending.Clear();
					_local = null;
				}
				Log.Info("paint: new chapter -> cleared");
			}
		}
		catch
		{
		}
	}

	public static void ClearAll(bool broadcast)
	{
		_strokes.Clear();
		erasePending.Clear();
		_local = null;
		if (broadcast)
		{
			SendPaintMessage(new JObject { ["p"] = "c" });
		}
		Log.Info("paint: clear all broadcast=" + broadcast);
	}

	private static void SendPaintMessage(JObject message)
	{
		try
		{
			message["map"] = BaseMonoManager<RogueManager>.Instance.CurrentMapIndex;
			CoopSession.I.SendExtra("paint", message.ToString(Formatting.None));
		}
		catch (Exception ex)
		{
			Log.Error("paint send raw: " + ex.Message);
		}
	}

	private static bool TryMapPoint(Camera cam, Vector2 mouse, out Vector2 point)
	{
		point = default;
		if (MapOrigin == null) return false;
		Vector3 origin = MapOrigin.position;
		Ray ray = cam.ScreenPointToRay(new Vector3(mouse.x, Screen.height - mouse.y));
		if (!new Plane(Vector3.up, origin).Raycast(ray, out float distance)) return false;
		Vector3 offset = ray.GetPoint(distance) - origin;
		point = new Vector2(offset.x, offset.z);
		return true;
	}

	private static Vector2 MapToGui(Camera cam, Vector2 point)
	{
		Vector3 screen = cam.WorldToScreenPoint(MapOrigin.position + new Vector3(point.x, 0f, point.y));
		return new Vector2(screen.x, Screen.height - screen.y);
	}

	private static void Send(string phase, Stroke st, List<Vector2> delta)
	{
		try
		{
			JObject jObject = new JObject();
			jObject["map"] = BaseMonoManager<RogueManager>.Instance.CurrentMapIndex;
			jObject["p"] = phase;
			jObject["id"] = st.id;
			jObject["o"] = CoopConfig.Current.id;
			jObject["c"] = new JArray(st.color.r, st.color.g, st.color.b);
			if (delta != null && delta.Count > 0)
			{
				JArray jArray = new JArray();
				for (int i = 0; i < delta.Count; i++)
				{
					jArray.Add(delta[i].x);
					jArray.Add(delta[i].y);
				}
				jObject["pts"] = jArray;
			}
			CoopSession.I.SendExtra("paint", jObject.ToString(Formatting.None));
		}
		catch (Exception ex)
		{
			Log.Error("paint send: " + ex.Message);
		}
	}

	private static void OnRemote(string json)
	{
		try
		{
			CoopSession i = CoopSession.I;
			if (i == null || !i.RunActive || BaseMonoManager<RogueManager>.Instance == null) return;
			JObject jObject = JObject.Parse(json);
			if (jObject.Value<int?>("map") != BaseMonoManager<RogueManager>.Instance.CurrentMapIndex) return;
			CheckChapter();
			string text = jObject["p"]?.ToObject<string>() ?? "a";
			if (text == "c")
			{
				_strokes.Clear();
				erasePending.Clear();
				_local = null;
				return;
			}
			if (text == "d")
			{
				string text2 = jObject["id"]?.ToObject<string>();
				if (string.IsNullOrEmpty(text2))
				{
					return;
				}
				erasePending.Remove(text2);
				for (int num = _strokes.Count - 1; num >= 0; num--)
				{
					if (_strokes[num].id == text2)
					{
						if (_local == _strokes[num]) _local = null;
						_strokes.RemoveAt(num);
					}
				}
				return;
			}
			string text3 = jObject["id"]?.ToObject<string>() ?? "";
			if (string.IsNullOrEmpty(text3))
			{
				return;
			}
			Stroke stroke = null;
			for (int j = 0; j < _strokes.Count; j++)
			{
				if (_strokes[j].id == text3)
				{
					stroke = _strokes[j];
					break;
				}
			}
			if (stroke == null)
			{
				// Points and end messages already in transit must not restore an erased stroke.
				if (text != "s") return;
				stroke = new Stroke
				{
					id = text3,
					born = Time.realtimeSinceStartup,
					mine = false
				};
				try
				{
					if (jObject["c"] is JArray { Count: >=3 } jArray)
					{
						stroke.color = new Color(jArray[0].ToObject<float>(), jArray[1].ToObject<float>(), jArray[2].ToObject<float>(), 1f);
					}
				}
				catch
				{
				}
				_strokes.Add(stroke);
			}
			if (jObject["pts"] is JArray jArray2)
			{
				if (text == "e") stroke.pts.Clear();
				for (int k = 0; k + 1 < jArray2.Count; k += 2)
				{
					stroke.pts.Add(new Vector2(jArray2[k].ToObject<float>(), jArray2[k + 1].ToObject<float>()));
				}
				if (Log.Verbose) Log.Info($"paint received {text} points={stroke.pts.Count}");
				if (stroke.pts.Count > 600)
				{
					stroke.pts.RemoveRange(0, stroke.pts.Count - 600);
				}
			}
		}
		catch (Exception ex)
		{
			Log.Error("paint recv: " + ex.Message);
		}
	}

	public static void Draw()
	{
		if (!Enabled)
		{
			return;
		}
		CoopSession i = CoopSession.I;
		if (i == null || !i.RunActive || i.LocalScene != SceneType.OverWorld || CoopUI.BlocksInput)
		{
			return;
		}
		try
		{
			var cam = MapCam;
			if (cam == null || MapOrigin == null) return;
			var mouse = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
			if (Event.current.type == EventType.Repaint) HandleInput(cam, mouse);
			if (_strokes.Count == 0)
			{
				return;
			}
			if (_white == null)
			{
				_white = new Texture2D(1, 1, TextureFormat.RGBA32, mipChain: false);
				_white.SetPixel(0, 0, Color.white);
				_white.Apply();
			}
			Matrix4x4 matrix = GUI.matrix;
			Color color = GUI.color;
			GUI.matrix = Matrix4x4.identity;
			try
			{
				float num2 = Screen.height;
				for (int j = 0; j < _strokes.Count; j++)
				{
					Stroke stroke = _strokes[j];
					if (stroke != null && stroke.pts.Count >= 2)
					{
						Color c = new Color(stroke.color.r, stroke.color.g, stroke.color.b, 0.95f);
						float w = Mathf.Max(2f, num2 * 0.003f);
						for (int k = 1; k < stroke.pts.Count; k++)
						{
							Vector2 a = MapToGui(cam, stroke.pts[k - 1]);
							Vector2 b = MapToGui(cam, stroke.pts[k]);
							DrawLine(a, b, c, w);
						}
					}
				}
			}
			finally
			{
				GUI.matrix = matrix;
				GUI.color = color;
			}
		}
		catch (Exception ex)
		{
			Log.Error("paint draw: " + ex.Message);
		}
	}

	private static void HandleInput(Camera cam, Vector2 mp)
	{
		try
		{
			float realtimeSinceStartup = Time.realtimeSinceStartup;
			bool flag = Current != Tool.None && Input.GetMouseButton(0) && !CoopUI.BlocksPointer;
			if (!flag || Current != Tool.Eraser) erasePending.Clear();
			if (flag && Current == Tool.Eraser)
			{
				EraseAt(cam, mp);
			}
			else if (flag && TryMapPoint(cam, mp, out Vector2 vector))
			{
				if (_local == null)
				{
					Stroke stroke = new Stroke
					{
						id = NextStrokeId(),
						born = realtimeSinceStartup
					};
					stroke.color = MyColor();
					stroke.mine = true;
					_local = stroke;
					_strokes.Add(_local);
					Send("s", _local, null);
				}
				Vector2 a = ((_local.pts.Count > 0) ? _local.pts[_local.pts.Count - 1] : new Vector2(-1f, -1f));
				if (_local.pts.Count == 0 || Vector2.Distance(MapToGui(cam, a), mp) > 2f)
				{
					_local.pts.Add(vector);
					if (_local.pts.Count > 600)
					{
						_local.pts.RemoveAt(0);
					}
					if (realtimeSinceStartup - _lastSend >= 0.05f)
					{
						_lastSend = realtimeSinceStartup;
						Send("a", _local, new List<Vector2> { vector });
					}
				}
			}
			else if (_local != null)
			{
				Send("e", _local, _local.pts);
				_local = null;
			}
		}
		catch (Exception ex)
		{
			Log.Error("paint input: " + ex.Message);
		}
	}

	private static void DrawLine(Vector2 a, Vector2 b, Color c, float w)
	{
		Vector2 vector = b - a;
		float magnitude = vector.magnitude;
		if (magnitude < 0.01f)
		{
			return;
		}
		Matrix4x4 matrix = GUI.matrix;
		Color color = GUI.color;
		try
		{
			GUI.color = c;
			GUIUtility.RotateAroundPivot(Mathf.Atan2(vector.y, vector.x) * 57.29578f, a);
			GUI.DrawTexture(new Rect(a.x, a.y - w * 0.5f, magnitude, w), _white, ScaleMode.StretchToFill, alphaBlend: true);
		}
		finally
		{
			GUI.matrix = matrix;
			GUI.color = color;
		}
	}

	public static void TestTick()
	{
		if (_testDone)
		{
			return;
		}
		string[] commandLineArgs = Environment.GetCommandLineArgs();
		if (_testAt < 0f)
		{
			float result = -1f;
			for (int i = 0; i < commandLineArgs.Length; i++)
			{
				if (commandLineArgs[i].StartsWith("--coop-testpaint=", StringComparison.OrdinalIgnoreCase))
				{
					float.TryParse(commandLineArgs[i].Substring("--coop-testpaint=".Length), out result);
				}
			}
			if (result <= 0f)
			{
				_testDone = true;
			}
			else
			{
				_testAt = Time.realtimeSinceStartup + result;
			}
			return;
		}
		CoopSession i2 = CoopSession.I;
		if (i2 == null || !i2.RunActive || i2.LocalScene != SceneType.OverWorld || Time.realtimeSinceStartup < _testAt)
		{
			return;
		}
		_testDone = true;
		try
		{
			Stroke stroke = new Stroke
			{
				id = CoopConfig.Current.id + "-test-" + (int)(Time.realtimeSinceStartup * 1000f),
				born = Time.realtimeSinceStartup,
				color = MyColor(),
				mine = true
			};
			for (int j = 0; j <= 12; j++)
			{
				stroke.pts.Add(new Vector2(0.35f + (float)j * 0.02f, 0.45f + Mathf.Sin((float)j * 0.5f) * 0.08f));
			}
			_strokes.Add(stroke);
			Send("s", stroke, null);
			Send("a", stroke, stroke.pts);
			Log.Info("paint: test stroke injected (" + stroke.pts.Count + " pts)");
		}
		catch (Exception ex)
		{
			Log.Error("paint test: " + ex.Message);
		}
	}
}
