using System.Collections.Generic;
using Game;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace PVZCard.Coop;

public static partial class CoopPaint
{
    private static readonly HashSet<string> erasePending = new();

    private static string NextStrokeId() =>
        $"{CoopConfig.Current.id}-{++_strokeSeq}-{(int)(Time.realtimeSinceStartup * 1000f)}";

    private static void EraseAt(Camera camera, Vector2 mouse)
    {
        const float radius = 16f;
        var session = CoopSession.I;
        for (int i = _strokes.Count - 1; i >= 0; i--)
        {
            var stroke = _strokes[i];
            if (erasePending.Contains(stroke.id)) continue;
            var pieces = ClipStroke(camera, mouse, radius, stroke.pts);
            if (pieces == null) continue;
            if (session.IsHost)
                ReplaceStroke(i, pieces);
            else if (session.IsClient && erasePending.Add(stroke.id))
            {
                var segments = new JArray();
                foreach (var piece in pieces)
                {
                    var points = new JArray();
                    foreach (var point in piece)
                    {
                        points.Add(point.x);
                        points.Add(point.y);
                    }
                    segments.Add(points);
                }
                SendPaintMessage(new JObject { ["p"] = "r", ["id"] = stroke.id, ["pieces"] = segments });
            }
        }
    }

    private static List<List<Vector2>> ClipStroke(Camera camera, Vector2 mouse, float radius, List<Vector2> points)
    {
        if (points.Count == 0) return null;
        var previousScreen = MapToGui(camera, points[0]) - mouse;
        if (points.Count == 1)
            return previousScreen.sqrMagnitude < radius * radius ? new List<List<Vector2>>() : null;

        bool hit = false;
        var pieces = new List<List<Vector2>>();
        var current = new List<Vector2> { points[0] };
        for (int i = 1; i < points.Count; i++)
        {
            var screen = MapToGui(camera, points[i]) - mouse;
            var start = previousScreen;
            previousScreen = screen;
            var edge = screen - start;
            float lengthSquared = edge.sqrMagnitude;
            float dot = Vector2.Dot(start, edge);
            float discriminant = dot * dot - lengthSquared * (start.sqrMagnitude - radius * radius);
            float enter = 0, exit = 0;
            if (discriminant > 0 && lengthSquared > 0)
            {
                float root = Mathf.Sqrt(discriminant);
                enter = Mathf.Clamp01((-dot - root) / lengthSquared);
                exit = Mathf.Clamp01((-dot + root) / lengthSquared);
            }
            if (enter >= exit)
            {
                if (current.Count == 0) current.Add(points[i - 1]);
                current.Add(points[i]);
                continue;
            }
            hit = true;
            if (enter > 0) current.Add(Vector2.Lerp(points[i - 1], points[i], enter));
            if (current.Count > 1) pieces.Add(current);
            current = new List<Vector2>();
            if (exit < 1)
            {
                current.Add(Vector2.Lerp(points[i - 1], points[i], exit));
                current.Add(points[i]);
            }
        }
        if (current.Count > 1) pieces.Add(current);
        return hit ? pieces : null;
    }

    // The host replaces each old stroke once, then sends ordinary delete and start messages.
    internal static bool TryHandleEraseRequest(string json)
    {
        var message = JObject.Parse(json);
        if (message.Value<string>("p") != "r") return false;
        var rogue = BaseMonoManager<RogueManager>.Instance;
        if (!CoopSession.I.RunActive || rogue == null || message.Value<int?>("map") != rogue.CurrentMapIndex ||
            message["pieces"] is not JArray segments || segments.Count > MaxPoints) return true;
        string id = message.Value<string>("id");
        int index = _strokes.FindIndex(stroke => stroke.id == id);
        if (index < 0) return true;
        var pieces = new List<List<Vector2>>();
        int totalPoints = 0;
        foreach (var segment in segments)
        {
            if (segment is not JArray points || points.Count < 4 || points.Count > 2 * (MaxPoints + 2) ||
                points.Count % 2 != 0) return true;
            totalPoints += points.Count / 2;
            if (totalPoints > MaxPoints * 2) return true;
            var piece = new List<Vector2>();
            for (int i = 0; i < points.Count; i += 2)
            {
                float x = points[i].Value<float>(), y = points[i + 1].Value<float>();
                if (float.IsNaN(x) || float.IsNaN(y) || float.IsInfinity(x) || float.IsInfinity(y)) return true;
                piece.Add(new Vector2(x, y));
            }
            pieces.Add(piece);
        }
        ReplaceStroke(index, pieces);
        return true;
    }

    private static void ReplaceStroke(int index, List<List<Vector2>> pieces)
    {
        var stroke = _strokes[index];
        _strokes.RemoveAt(index);
        if (_local == stroke) _local = null;
        SendPaintMessage(new JObject { ["p"] = "d", ["id"] = stroke.id });
        foreach (var points in pieces)
        {
            var piece = new Stroke { id = NextStrokeId(), color = stroke.color, pts = points };
            _strokes.Add(piece);
            Send("s", piece, points);
        }
        Log.Info($"paint: erase {stroke.id}, pieces={pieces.Count}");
    }
}
