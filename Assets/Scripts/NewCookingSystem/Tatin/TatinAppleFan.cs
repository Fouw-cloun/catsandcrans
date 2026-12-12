using System.Collections.Generic;
using UnityEngine;

namespace CatCooks.Food
{
    internal sealed class TatinAppleFan
    {
        private const int MaxVisibleSlices = 160;
        private const float StewTenthsPerStage = TatinRules.StewSeconds * 10f;
        private static readonly int StewProgress = Shader.PropertyToID("_AppleStew");
        private static readonly int SinkDistance = Shader.PropertyToID("_AppleSink");

        private static readonly int TartCut = Shader.PropertyToID("_TartCut");

        private readonly (Vector3[] Vertices, Vector3[] Normals, Vector2[] UV, int[] Indices, Vector3 Size)[] _sources;
        private readonly List<Vector3> _vertices = new(), _normals = new();
        private readonly List<Vector2> _uv = new(), _aging = new();
        private readonly List<int> _indices = new();
        private readonly Mesh _mesh;
        private readonly MeshRenderer _renderer;
        private readonly MaterialPropertyBlock _properties;
        private int _visible, _target, _lastNetworkStew, _lastAdded, _lastDrawnStew = -1;
        private float _radius;

        internal TatinAppleFan(TatinAssets assets, Transform parent)
        {
            _sources = new (Vector3[], Vector3[], Vector2[], int[], Vector3)[assets.Slices.Length - 2];
            for (int i = 0; i < _sources.Length; i++)
            {
                Mesh mesh = assets.Slices[i + 1].GetComponentInChildren<MeshFilter>().sharedMesh;
                _sources[i] = (mesh.vertices, mesh.normals, mesh.uv, mesh.GetTriangles(0), mesh.bounds.size);
            }

            var visual = new GameObject("Apple fan") { hideFlags = HideFlags.DontSave };
            visual.transform.SetParent(parent, false);
            _mesh = TatinArt.MakeMesh("Apple fan mesh");
            _mesh.MarkDynamic();
            visual.AddComponent<MeshFilter>().sharedMesh = _mesh;
            _renderer = visual.AddComponent<MeshRenderer>();
            _renderer.sharedMaterial = assets.AppleFan;
            _renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _renderer.enabled = false;
            _properties = new MaterialPropertyBlock();
        }

        internal void Refresh(int count, int target, float radius, int stewTenths, IReadOnlyList<int> addedAt)
        {
            int slots = Mathf.Min(target, MaxVisibleSlices);
            int added = Mathf.Min(Mathf.Min(count, target), addedAt?.Count ?? count);
            int visible = Mathf.CeilToInt(added * slots / (float)target);

            if (target != _target || radius != _radius || visible < _visible || stewTenths < _lastNetworkStew)
            {
                _mesh.Clear();
                _vertices.Clear();
                _normals.Clear();
                _uv.Clear();
                _aging.Clear();
                _indices.Clear();
                _visible = _lastAdded = 0;
                _lastDrawnStew = -1;
                _target = target;
                _radius = radius;
            }
            _lastNetworkStew = stewTenths;
            bool show = visible > 0;
            if (_renderer.enabled != show) _renderer.enabled = show;
            if (visible == 0) return;

            if (_visible < visible)
            {
                for (int i = _visible; i < visible; i++)
                    AppendSlice(i, slots, addedAt != null ? addedAt[i * target / slots] : 0);
                _mesh.SetVertices(_vertices);
                _mesh.SetNormals(_normals);
                _mesh.SetUVs(0, _uv);
                _mesh.SetUVs(1, _aging);
                _mesh.SetTriangles(_indices, 0);
                Bounds bounds = _mesh.bounds;
                bounds.Expand(new Vector3(0f, .034f * radius, 0f));
                _mesh.bounds = bounds;
                _visible = visible;
            }

            int drawnStew = Mathf.Min(stewTenths, _lastAdded + Mathf.RoundToInt(StewTenthsPerStage));
            if (drawnStew == _lastDrawnStew) return;
            _lastDrawnStew = drawnStew;
            _properties.SetFloat(StewProgress, drawnStew / StewTenthsPerStage);
            _properties.SetFloat(SinkDistance, .017f * radius);
            _renderer.SetPropertyBlock(_properties);
        }

        internal void KeepFrom(Rect remaining)
        {
            // Layout is cut from left to right, then row by row.
            _properties.SetVector(TartCut, new Vector4(remaining.yMin, remaining.yMax, remaining.xMin, _radius));
            _renderer.SetPropertyBlock(_properties);
        }

        private void AppendSlice(int index, int slots, int addedAt)
        {
            Vector3 place = TatinArt.Fan(index, slots, _radius, out Quaternion rotation, out float diameter, out int layer);
            var (vertices, normals, uv, indices, size) = _sources[index % _sources.Length];
            float scale = diameter / Mathf.Max(.01f, Mathf.Max(size.x, size.z));
            float rise = .032f + layer * TatinArt.AppleLayerRise + (index % 3) * .003f;
            place.y = _radius * rise + size.y * scale * .17f;
            int first = _vertices.Count;
            var age = new Vector2(addedAt / StewTenthsPerStage, 0f);
            for (int i = 0; i < vertices.Length; i++)
            {
                _vertices.Add(place + rotation * (vertices[i] * scale));
                _normals.Add(rotation * normals[i]);
                _uv.Add(uv[i]);
                _aging.Add(age);
            }
            foreach (int i in indices) _indices.Add(first + i);
            _lastAdded = addedAt;
        }

        internal void Destroy() => SafeDestroy.Kill(_mesh);
    }
}
