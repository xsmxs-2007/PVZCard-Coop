using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace PVZCard.Coop.Android;

/// <summary>One non-interactive canvas mesh for ink, reprojected when the map camera moves.</summary>
internal static class CoopPaintMesh
{
    private static RectTransform? _rect;
    private static CanvasRenderer? _renderer;
    private static Mesh? _mesh;
    private static Il2CppSystem.Collections.Generic.List<Vector3>? _vertices;
    private static Il2CppSystem.Collections.Generic.List<Color32>? _colors;
    private static Il2CppSystem.Collections.Generic.List<int>? _indices;
    private static Matrix4x4 _projection;
    private static Vector3 _origin;
    private static Vector2 _size;
    private static bool _dirty = true;

    internal static void Initialize(Transform parent)
    {
        var layer = new GameObject("CoopMapInk");
        layer.transform.SetParent(parent, false);
        layer.transform.SetAsFirstSibling();
        _rect = layer.AddComponent<RectTransform>();
        _rect.anchorMin = Vector2.zero;
        _rect.anchorMax = Vector2.one;
        _rect.offsetMin = _rect.offsetMax = Vector2.zero;
        _renderer = layer.AddComponent<CanvasRenderer>();
        _vertices = new Il2CppSystem.Collections.Generic.List<Vector3>();
        _colors = new Il2CppSystem.Collections.Generic.List<Color32>();
        _indices = new Il2CppSystem.Collections.Generic.List<int>();
        layer.SetActive(false);
    }

    internal static void Invalidate() => _dirty = true;

    internal static void Hide()
    {
        if (_rect != null && _rect.gameObject.activeSelf)
        {
            _rect.gameObject.SetActive(false);
            _dirty = true;
        }
    }

    internal static void Draw(Camera camera, Vector3 origin, List<CoopPaint.Stroke> strokes)
    {
        if (_rect == null)
            return;
        if (strokes.Count == 0)
        {
            Hide();
            return;
        }

        Matrix4x4 projection = camera.projectionMatrix * camera.worldToCameraMatrix;
        Vector2 size = _rect.rect.size;
        if (!_dirty && _mesh != null && projection == _projection && origin == _origin && size == _size)
            return;

        _projection = projection;
        _origin = origin;
        _size = size;
        _dirty = false;
        _vertices!.Clear();
        _colors!.Clear();
        _indices!.Clear();

        foreach (var stroke in strokes)
        {
            if (stroke.Points.Count < 2)
                continue;
            Vector3 previous = ToViewport(camera, origin, stroke.Points[0]);
            var color = (Color32)stroke.Color;
            color.a = 240;
            for (int index = 1; index < stroke.Points.Count; index++)
            {
                Vector3 next = ToViewport(camera, origin, stroke.Points[index]);
                if (previous.z > 0f && next.z > 0f)
                {
                    Vector2 a = new((previous.x - 0.5f) * size.x, (previous.y - 0.5f) * size.y);
                    Vector2 b = new((next.x - 0.5f) * size.x, (next.y - 0.5f) * size.y);
                    AddSegment(a, b, color);
                }
                previous = next;
            }
        }

        if (_mesh == null)
        {
            // Unity can unload an unreferenced mesh while changing scenes.
            _mesh = new Mesh { name = "CoopMapInk", hideFlags = HideFlags.DontSave };
            _mesh.MarkDynamic();
        }
        _mesh.Clear();
        _mesh.SetVertices(_vertices);
        _mesh.SetColors(_colors);
        _mesh.SetTriangles(_indices, 0);
        if (!_rect.gameObject.activeSelf)
        {
            _rect.gameObject.SetActive(true);
            _renderer!.SetMaterial(Graphic.defaultGraphicMaterial, Texture2D.whiteTexture);
        }
        _renderer!.SetMesh(_mesh);
    }

    private static Vector3 ToViewport(Camera camera, Vector3 origin, Vector2 point) =>
        camera.WorldToViewportPoint(origin + new Vector3(point.x, 0f, point.y));

    private static void AddSegment(Vector2 a, Vector2 b, Color32 color)
    {
        Vector2 delta = b - a;
        if (delta.sqrMagnitude < 0.01f)
            return;
        const float halfWidth = 2.7f;
        Vector2 along = delta.normalized * halfWidth;
        Vector2 across = new(-along.y, along.x);
        int start = _vertices!.Count;
        _vertices.Add(a - along - across);
        _vertices.Add(a - along + across);
        _vertices.Add(b + along + across);
        _vertices.Add(b + along - across);
        for (int index = 0; index < 4; index++)
            _colors!.Add(color);
        _indices!.Add(start);
        _indices.Add(start + 1);
        _indices.Add(start + 2);
        _indices.Add(start);
        _indices.Add(start + 2);
        _indices.Add(start + 3);
    }
}
