using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using Game;
using Game.Scene.OverWorld;
using HarmonyLib;
using UnityEngine;

namespace PVZCard.Coop.Android;

internal static class CoopPaint
{
    internal enum Tool { Browse, Pen, Eraser }

    internal sealed class Stroke(string id, Color color)
    {
        internal readonly string Id = id;
        internal readonly Color Color = color;
        internal readonly List<Vector2> Points = new();
    }

    private const string InputHandle = "CoopMapPaint";
    private const int MaxPoints = 600;
    private const int MaxMapPoints = 8192;
    private const int MaxStrokes = 96;
    private static readonly List<Stroke> Strokes = new();
    private static readonly Dictionary<string, float> PendingErase = new();
    private static Stroke? _local;
    private static int _sentPoints;
    private static float _nextSend;
    private static bool _gesture;
    private static Vector2? _lastErasePointer;
    private static int _map = -1;
    private static Transform? _origin;

    internal static Tool Current { get; private set; }
    internal static bool BlocksMapClick => Current != Tool.Browse;

    internal static void SetOrigin(Transform origin) => _origin = origin;

    internal static void Toggle(Tool tool)
    {
        if (Current == tool)
        {
            StopTool();
            return;
        }

        if (Current == Tool.Browse)
        {
            if (!MyInput.IsEnabled || _origin == null || !CoopRuntime.IsConnected)
                return;
            MyInput.Handle(InputHandle);
        }
        FinishStroke();
        _lastErasePointer = null;
        _gesture = false;
        Current = tool;
    }

    internal static void StopTool()
    {
        if (Current == Tool.Browse)
            return;
        FinishStroke();
        _gesture = false;
        _lastErasePointer = null;
        Current = Tool.Browse;
        MyInput.ReturnHandle(InputHandle);
    }

    internal static void Reset()
    {
        StopTool();
        ClearStrokes();
        _origin = null;
        _map = -1;
    }

    internal static void ClearBoard()
    {
        // The local board can be empty while the host still has strokes, for example after a reconnect.
        if (!UpdateChapter() || !Send(new JsonObject { ["p"] = "c" }))
            return;
        ClearStrokes();
        CoopPlugin.Logger.LogInfo("[coop] map paint clear sent");
    }

    private static void ClearStrokes()
    {
        Strokes.Clear();
        PendingErase.Clear();
        _local = null;
        _sentPoints = 0;
        _gesture = false;
        _lastErasePointer = null;
        CoopPaintMesh.Invalidate();
    }

    private static bool UpdateChapter()
    {
        if (!CoopSession.RunActive || CoopMap.Rogue is not { } rogue)
            return false;
        int index = rogue.CurrentMapIndex;
        if (index != _map)
        {
            ClearStrokes();
            _map = index;
        }
        return index >= 0;
    }

    internal static void Tick(bool visible, bool overUi)
    {
        if (!visible || !UpdateChapter() || _origin == null || Camera.main is not { } camera || camera == null)
        {
            StopTool();
            CoopPaintMesh.Hide();
            return;
        }

        if (!CoopRuntime.IsConnected)
            StopTool();
        if (Current != Tool.Browse)
        {
            if (Input.GetMouseButtonDown(0))
            {
                _gesture = !overUi;
                _lastErasePointer = null;
            }
            if (!Input.GetMouseButton(0))
            {
                FinishStroke();
                _gesture = false;
            }
            if (overUi)
                _lastErasePointer = null;
            if (_gesture && !overUi)
            {
                Vector2 pointer = Input.mousePosition;
                if (Current == Tool.Pen)
                    AddPoint(camera, pointer);
                else if (_lastErasePointer is not { } last || (pointer - last).sqrMagnitude >= 4f)
                {
                    Erase(camera, _lastErasePointer ?? pointer, pointer);
                    _lastErasePointer = pointer;
                }
            }
        }
        CoopPaintMesh.Draw(camera, _origin.position, Strokes);
    }

    private static void AddPoint(Camera camera, Vector2 pointer)
    {
        Vector3 origin = _origin!.position;
        var ray = camera.ScreenPointToRay(pointer);
        if (!new Plane(Vector3.up, origin).Raycast(ray, out float distance))
            return;
        Vector3 offset = ray.GetPoint(distance) - origin;
        var point = new Vector2(offset.x, offset.z);

        if (_local == null)
        {
            if (!ColorUtility.TryParseHtmlString(CoopDamageFeedback.ColorAt(CoopRoster.PlayerIndex(CoopRoster.SelfId)), out var color))
                color = Color.white;
            _local = new Stroke($"{CoopRoster.SelfId}-{Guid.NewGuid():N}", color);
            _local.Points.Add(point);
            return;
        }

        var stroke = _local;
        var last = Project(camera, origin, stroke.Points[^1]);
        if ((last - pointer).sqrMagnitude < 25f)
            return;
        stroke.Points.Add(point);
        if (stroke.Points.Count == 2)
        {
            if (!SendStroke("s", stroke, 0))
            {
                _local = null;
                return;
            }
            Strokes.Add(stroke);
            _sentPoints = 2;
            _nextSend = Time.unscaledTime + 0.05f;
        }
        else if (Time.unscaledTime >= _nextSend && SendStroke("a", stroke, _sentPoints))
        {
            _sentPoints = stroke.Points.Count;
            _nextSend = Time.unscaledTime + 0.05f;
        }

        Trim();
        CoopPaintMesh.Invalidate();
        if (stroke.Points.Count >= MaxPoints)
        {
            FinishStroke();
            _local = new Stroke($"{CoopRoster.SelfId}-{Guid.NewGuid():N}", stroke.Color);
            _local.Points.Add(point);
        }
    }

    private static void FinishStroke()
    {
        if (_local is { } stroke && _sentPoints >= 2)
            SendStroke("e", stroke, 0);
        _local = null;
        _sentPoints = 0;
    }

    private static bool SendStroke(string phase, Stroke stroke, int firstPoint) => Send(new JsonObject
    {
        ["p"] = phase,
        ["id"] = stroke.Id,
        ["o"] = CoopRoster.SelfId,
        ["c"] = new JsonArray(stroke.Color.r, stroke.Color.g, stroke.Color.b),
        ["pts"] = WritePoints(stroke.Points, firstPoint),
    });

    private static bool Send(JsonObject message)
    {
        message["map"] = _map;
        return CoopRuntime.Send("extra", new JsonObject
        {
            ["key"] = "paint", ["data"] = message.ToJsonString(), ["from"] = CoopRoster.SelfId,
        });
    }

    internal static void OnExtra(JsonNode? data)
    {
        if (data is not JsonObject envelope || !string.Equals(Text(envelope["key"]), "paint", StringComparison.OrdinalIgnoreCase) ||
            Text(envelope["data"]) is not { Length: > 0 and <= 65536 } json || !UpdateChapter())
            return;

        try
        {
            if (JsonNode.Parse(json) is not JsonObject message || message["map"] is not JsonValue map ||
                !map.TryGetValue<int>(out int index) || index != _map)
                return;

            string phase = Text(message["p"]) ?? "a";
            if (phase == "c")
            {
                ClearStrokes();
                return;
            }
            if (Text(message["id"]) is not { Length: > 0 and <= 128 } id)
                return;

            var stroke = Strokes.Find(item => item.Id == id);
            if (phase == "d")
            {
                PendingErase.Remove(id);
                if (stroke != null)
                {
                    Strokes.Remove(stroke);
                    if (_local == stroke)
                    {
                        _local = null;
                        _sentPoints = 0;
                        _gesture = false;
                    }
                    CoopPaintMesh.Invalidate();
                }
                return;
            }

            if (phase is not ("s" or "a" or "e") || (stroke == null && phase != "s"))
                return;
            var points = ReadPoints(message["pts"]);
            if (points == null)
                return;

            if (stroke == null)
            {
                stroke = new Stroke(id, ReadColor(message["c"]));
                Strokes.Add(stroke);
            }
            if (phase is "s" or "e")
                stroke.Points.Clear();
            stroke.Points.AddRange(points);
            if (stroke.Points.Count > MaxPoints)
                stroke.Points.RemoveRange(0, stroke.Points.Count - MaxPoints);
            Trim();
            CoopPaintMesh.Invalidate();
        }
        catch (System.Text.Json.JsonException ex)
        {
            CoopPlugin.Logger.LogDebug($"[coop] ignored map paint data: {ex.Message}");
        }
    }

    private static void Trim()
    {
        int count = 0;
        foreach (var stroke in Strokes)
            count += stroke.Points.Count;
        while (Strokes.Count > MaxStrokes || count > MaxMapPoints)
        {
            int index = Strokes[0] == _local ? 1 : 0;
            var old = Strokes[index];
            Strokes.RemoveAt(index);
            PendingErase.Remove(old.Id);
            count -= old.Points.Count;
        }
    }

    private static void Erase(Camera camera, Vector2 start, Vector2 pointer)
    {
        Vector3 origin = _origin!.position;
        float radius = Mathf.Max(22f, Screen.height * 0.022f);
        float now = Time.unscaledTime;
        foreach (var stroke in Strokes)
        {
            if (PendingErase.TryGetValue(stroke.Id, out float until) && until > now)
                continue;
            var pieces = Clip(camera, origin, start, pointer, radius, stroke.Points);
            if (pieces == null)
                continue;

            var segments = new JsonArray();
            foreach (var piece in pieces)
                segments.Add(WritePoints(piece, 0));
            if (Send(new JsonObject { ["p"] = "r", ["id"] = stroke.Id, ["pieces"] = segments }))
                PendingErase[stroke.Id] = now + 1.5f;
        }
    }

    // Clip against the entire path between touch samples. The host assigns IDs to the pieces.
    private static List<List<Vector2>>? Clip(Camera camera, Vector3 origin, Vector2 start, Vector2 end, float radius,
        List<Vector2> points)
    {
        if (points.Count == 0)
            return null;
        var sweep = end - start;
        var previous = Project(camera, origin, points[0]) - start;
        if (points.Count == 1)
            return ClipEraserPath(previous, Vector2.zero, sweep, radius, out _, out _) ? [] : null;

        var pieces = new List<List<Vector2>>();
        var current = new List<Vector2> { points[0] };
        bool hit = false;
        for (int i = 1; i < points.Count; i++)
        {
            var segmentStart = previous;
            previous = Project(camera, origin, points[i]) - start;
            if (!ClipEraserPath(segmentStart, previous - segmentStart, sweep, radius, out float enter, out float exit))
            {
                if (current.Count == 0)
                    current.Add(points[i - 1]);
                current.Add(points[i]);
                continue;
            }
            hit = true;
            if (enter > 0f)
                current.Add(Vector2.Lerp(points[i - 1], points[i], enter));
            if (current.Count > 1)
                pieces.Add(current);
            current = new List<Vector2>();
            if (exit < 1f)
            {
                current.Add(Vector2.Lerp(points[i - 1], points[i], exit));
                current.Add(points[i]);
            }
        }
        if (current.Count > 1)
            pieces.Add(current);
        return hit ? pieces : null;
    }

    private static bool ClipEraserPath(Vector2 start, Vector2 edge, Vector2 sweep, float radius,
        out float enter, out float exit)
    {
        float first = 1f, last = 0f;
        float edgeLength = edge.sqrMagnitude;
        float sweepLength = sweep.magnitude;
        IncludeCircle(start);
        if (sweepLength > 0f)
        {
            IncludeCircle(start - sweep);
            Vector2 axis = sweep / sweepLength;
            Vector2 perpendicular = new(-axis.y, axis.x);
            float a = 0f, b = 1f;
            if (ClipAxis(Vector2.Dot(start, axis), Vector2.Dot(edge, axis), 0f, sweepLength, ref a, ref b) &&
                ClipAxis(Vector2.Dot(start, perpendicular), Vector2.Dot(edge, perpendicular), -radius, radius, ref a, ref b))
                Include(a, b);
        }
        enter = first;
        exit = last;
        return enter < exit;

        void IncludeCircle(Vector2 offset)
        {
            float outside = offset.sqrMagnitude - radius * radius;
            if (edgeLength <= 0f)
            {
                if (outside < 0f)
                    Include(0f, 1f);
                return;
            }
            float dot = Vector2.Dot(offset, edge);
            float discriminant = dot * dot - edgeLength * outside;
            if (discriminant <= 0f)
                return;
            float root = Mathf.Sqrt(discriminant);
            Include(Mathf.Max(0f, (-dot - root) / edgeLength), Mathf.Min(1f, (-dot + root) / edgeLength));
        }

        void Include(float a, float b)
        {
            if (a >= b)
                return;
            first = Mathf.Min(first, a);
            last = Mathf.Max(last, b);
        }
    }

    private static bool ClipAxis(float start, float delta, float low, float high, ref float enter, ref float exit)
    {
        if (Mathf.Abs(delta) < .0001f)
            return start >= low && start <= high;
        float a = (low - start) / delta, b = (high - start) / delta;
        enter = Mathf.Max(enter, Mathf.Min(a, b));
        exit = Mathf.Min(exit, Mathf.Max(a, b));
        return enter < exit;
    }

    private static Vector2 Project(Camera camera, Vector3 origin, Vector2 point) =>
        camera.WorldToScreenPoint(origin + new Vector3(point.x, 0f, point.y));

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static JsonArray WritePoints(List<Vector2> points, int first)
    {
        var data = new JsonArray();
        for (int i = first; i < points.Count; i++)
        {
            data.Add(points[i].x);
            data.Add(points[i].y);
        }
        return data;
    }

    private static List<Vector2>? ReadPoints(JsonNode? node)
    {
        if (node == null)
            return new List<Vector2>();
        if (node is not JsonArray data || data.Count > (MaxPoints + 2) * 2 || data.Count % 2 != 0)
            return null;
        var points = new List<Vector2>(data.Count / 2);
        for (int i = 0; i < data.Count; i += 2)
        {
            float x = Number(data[i]);
            float y = Number(data[i + 1]);
            if (!float.IsFinite(x) || !float.IsFinite(y) || Mathf.Abs(x) > 10000f || Mathf.Abs(y) > 10000f)
                return null;
            points.Add(new Vector2(x, y));
        }
        return points;
    }

    private static Color ReadColor(JsonNode? node)
    {
        if (node is not JsonArray { Count: >= 3 } data)
            return Color.white;
        float r = Number(data[0]), g = Number(data[1]), b = Number(data[2]);
        return float.IsFinite(r) && float.IsFinite(g) && float.IsFinite(b)
            ? new Color(Mathf.Clamp01(r), Mathf.Clamp01(g), Mathf.Clamp01(b)) : Color.white;
    }

    private static float Number(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<float>(out float result) ? result : float.NaN;
}

[HarmonyPatch(typeof(MapRenderer), nameof(MapRenderer.GenerateNodeEntitys))]
internal static class CoopPaintMapLayoutPatch
{
    private static void Prefix(MapRenderer __instance, out UnityEngine.Random.State? __state)
    {
        __state = null;
        if (!CoopSession.RunActive || CoopMap.Rogue is not { } rogue)
            return;
        CoopPaint.SetOrigin(__instance.GenerateOrigin);
        // Match the Windows node offsets without changing the game's subsequent random draws.
        __state = UnityEngine.Random.state;
        UnityEngine.Random.InitState(rogue.Seed);
    }

    private static void Finalizer(UnityEngine.Random.State? __state)
    {
        if (__state.HasValue)
            UnityEngine.Random.state = __state.Value;
    }
}
