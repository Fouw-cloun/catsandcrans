using System.Collections.Generic;
using UnityEngine;

namespace CatCooks.Food
{
    internal sealed class KvassPressureMesh : MonoBehaviour
    {
        private MeshFilter _filter;
        private Mesh _source, _mesh;
        private Vector3[] _rest, _expanded, _vertices, _restNormals;
        private float _lastStrength, _nextUpdate;

        internal static KvassPressureMesh Bind(MeshFilter filter, Transform frame, bool lid)
        {
            if (filter == null || filter.sharedMesh == null || !filter.sharedMesh.isReadable ||
                filter.sharedMesh.vertexCount == 0)
                return null;

            var visual = filter.gameObject.AddComponent<KvassPressureMesh>();
            visual._filter = filter;
            visual._source = filter.sharedMesh;
            visual._mesh = Instantiate(visual._source);
            visual._mesh.name = lid ? "Mixer lid pressure" : "Mixer drum pressure";
            visual._mesh.hideFlags = HideFlags.DontSave;
            visual._mesh.MarkDynamic();
            if (lid && visual._mesh.subMeshCount == 1) SubdivideLid(visual._mesh);

            visual._rest = visual._mesh.vertices;
            visual._restNormals = visual._mesh.normals;
            visual._vertices = new Vector3[visual._rest.Length];
            visual._expanded = new Vector3[visual._rest.Length];

            Matrix4x4 toFrame = frame.worldToLocalMatrix * filter.transform.localToWorldMatrix;
            Matrix4x4 toMesh = toFrame.inverse;
            var bounds = new Bounds(toFrame.MultiplyPoint3x4(visual._rest[0]), Vector3.zero);
            foreach (Vector3 vertex in visual._rest)
                bounds.Encapsulate(toFrame.MultiplyPoint3x4(vertex));

            Vector3 center = bounds.center;
            Vector3 extents = bounds.extents;
            for (int i = 0; i < visual._rest.Length; i++)
            {
                Vector3 p = toFrame.MultiplyPoint3x4(visual._rest[i]) - center;
                Vector3 offset = lid ? LidBend(p, extents) : DrumBulge(p, extents);
                visual._expanded[i] = toMesh.MultiplyVector(offset);
            }

            filter.sharedMesh = visual._mesh;
            return visual;
        }

        private static Vector3 DrumBulge(Vector3 p, Vector3 extents)
        {
            float end = Mathf.Abs(p.z) / Mathf.Max(.001f, extents.z);
            float shoulder = Mathf.SmoothStep(0f, 1f, end / .62f);
            float lip = Mathf.SmoothStep(0f, 1f, (end - .68f) / .32f);
            float bulge = Mathf.Lerp(.30f, .52f, shoulder) * (1f - .84f * lip);
            return new Vector3(p.x * bulge, p.y * bulge * (p.y < 0f ? .58f : 1f),
                               p.z * (.085f * (1f - lip)));
        }

        private static Vector3 LidBend(Vector3 p, Vector3 extents)
        {
            float x = p.x / Mathf.Max(.001f, extents.x);
            float z = p.z / Mathf.Max(.001f, extents.z);
            float dome = Mathf.Clamp01(1f - x * x - z * z);
            return Vector3.up * (dome * dome * Mathf.Min(extents.x, extents.z) * .68f);
        }

        internal void Apply(float strength)
        {
            if (Mathf.Approximately(_lastStrength, strength)) return;
            if (strength > 0f && (Time.time < _nextUpdate || Mathf.Abs(strength - _lastStrength) < .006f)) return;
            _lastStrength = strength;
            _nextUpdate = Time.time + .033f;
            for (int i = 0; i < _rest.Length; i++)
                _vertices[i] = _rest[i] + _expanded[i] * strength;
            _mesh.vertices = _vertices;
            if (strength == 0f) _mesh.normals = _restNormals;
            else _mesh.RecalculateNormals();
            _mesh.RecalculateBounds();
        }

        private static void SubdivideLid(Mesh mesh)
        {
            var vertices = new List<Vector3>(mesh.vertices);
            var normals = new List<Vector3>(mesh.normals);
            var uv = new List<Vector2>(mesh.uv);
            var triangles = new List<int>(mesh.GetTriangles(0));
            while (uv.Count < vertices.Count) uv.Add(Vector2.zero);
            bool hasNormals = normals.Count == vertices.Count;

            for (int pass = 0; pass < 3; pass++)
            {
                var refined = new List<int>(triangles.Count * 4);
                var edges = new Dictionary<long, int>();
                for (int i = 0; i < triangles.Count; i += 3)
                {
                    int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
                    int ab = Midpoint(a, b), bc = Midpoint(b, c), ca = Midpoint(c, a);
                    refined.Add(a); refined.Add(ab); refined.Add(ca);
                    refined.Add(ab); refined.Add(b); refined.Add(bc);
                    refined.Add(ca); refined.Add(bc); refined.Add(c);
                    refined.Add(ab); refined.Add(bc); refined.Add(ca);
                }
                triangles = refined;

                int Midpoint(int a, int b)
                {
                    long edge = ((long)Mathf.Min(a, b) << 32) | (uint)Mathf.Max(a, b);
                    if (edges.TryGetValue(edge, out int index)) return index;
                    index = vertices.Count;
                    edges.Add(edge, index);
                    vertices.Add((vertices[a] + vertices[b]) * .5f);
                    uv.Add((uv[a] + uv[b]) * .5f);
                    if (hasNormals) normals.Add((normals[a] + normals[b]).normalized);
                    return index;
                }
            }

            mesh.Clear();
            if (vertices.Count > ushort.MaxValue) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(triangles, 0);
            if (hasNormals) mesh.SetNormals(normals);
            else mesh.RecalculateNormals();
        }

        private void OnDestroy()
        {
            if (_filter != null && _filter.sharedMesh == _mesh) _filter.sharedMesh = _source;
            if (_mesh != null) SafeDestroy.Kill(_mesh);
        }
    }
}
