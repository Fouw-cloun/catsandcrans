using System.Collections.Generic;
using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>Пена крепится к треугольникам поверхности и остаётся на ней при плеске.</summary>
    internal sealed class KvassFoamSurface
    {
        private const int ShorePatches = 10, FloatingPatches = 3, Traces = 8;
        private const int Patches = ShorePatches + FloatingPatches + Traces;
        private const int Sides = 28, Rings = 9, VerticesPerPatch = 1 + Rings * Sides;
        private static Material _material;
        private static bool _loaded;
        private readonly Mesh _mesh;
        private readonly MeshRenderer _renderer;
        private readonly Vector3[] _vertices = new Vector3[Patches * VerticesPerPatch];
        private readonly Vector2[] _samples = new Vector2[Patches * VerticesPerPatch];
        private readonly float[] _profile = new float[Patches * VerticesPerPatch];
        private readonly int _liquidSides;
        private float _nextUpdate;

        private KvassFoamSurface(Transform liquid, int liquidSides)
        {
            _liquidSides = liquidSides;
            var go = new GameObject("Kvass foam and lace (auto)") { hideFlags = HideFlags.DontSave, layer = liquid.gameObject.layer };
            go.transform.SetParent(liquid, false);
            _renderer = go.AddComponent<MeshRenderer>();
            _renderer.sharedMaterial = _material;
            _renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _renderer.enabled = false;
            _mesh = new Mesh { name = "Kvass foam and lace", hideFlags = HideFlags.DontSave };
            _mesh.MarkDynamic();
            go.AddComponent<MeshFilter>().sharedMesh = _mesh;

            var uv = new Vector2[_vertices.Length];
            var colors = new Color32[_vertices.Length];
            var indices = new List<int>(Patches * Sides * (Rings * 6 - 3));
            for (int patch = 0; patch < Patches; patch++)
            {
                int start = patch * VerticesPerPatch;
                float seed = patch * 2.399963f;
                bool trace = patch >= ShorePatches + FloatingPatches;
                Vector2 textureCenter = new Vector2(patch * .241f, .5f);
                SetSample(start, Vector2.zero, 0f, trace, seed, textureCenter);
                for (int ring = 1; ring <= Rings; ring++)
                for (int side = 0; side < Sides; side++)
                {
                    float angle = side * Mathf.PI * 2f / Sides;
                    float r = ring / (float)Rings;
                    var point = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * r;
                    SetSample(start + Index(ring, side), point, angle, trace, seed, textureCenter);
                }
                for (int side = 0; side < Sides; side++)
                {
                    int next = (side + 1) % Sides;
                    indices.Add(start); indices.Add(start + Index(1, next)); indices.Add(start + Index(1, side));
                    for (int ring = 1; ring < Rings; ring++)
                    {
                        int a = start + Index(ring, side), b = start + Index(ring, next);
                        int c = start + Index(ring + 1, side), d = start + Index(ring + 1, next);
                        indices.Add(a); indices.Add(b); indices.Add(c);
                        indices.Add(b); indices.Add(d); indices.Add(c);
                    }
                }
            }
            _mesh.vertices = _vertices;
            _mesh.uv = uv;
            _mesh.colors32 = colors;
            _mesh.SetTriangles(indices, 0);

            void SetSample(int i, Vector2 point, float angle, bool trace, float seed, Vector2 center)
            {
                float edge = 1f + .105f * Mathf.Cos(angle * 2f + seed) +
                             .090f * Mathf.Sin(angle * 3f - seed * .76f) +
                             .050f * Mathf.Cos(angle * 5f + seed);
                _samples[i] = point * edge;
                uv[i] = point * .5f + center;
                float r = point.magnitude;
                _profile[i] = trace ? .018f * (1f - r * r) : Height(point, seed);
                float body = trace ? 0f : 1f - Mathf.SmoothStep(0f, 1f, (r - .47f) / .48f);
                float alpha = (1f - Mathf.SmoothStep(0f, 1f, (r - .66f) / .29f)) *
                              (trace ? .28f : Mathf.Lerp(.36f, 1f, body));
                colors[i] = new Color32((byte)(255f * body), 0, 0, (byte)(255f * alpha));
            }
        }

        internal static KvassFoamSurface Create(Transform liquid, int sides)
        {
            if (!_loaded)
            {
                _loaded = true;
                Shader shader = Resources.Load<Shader>("DrinkArt/KvassFoam");
                if (shader != null && shader.isSupported)
                    _material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            }
            return _material != null ? new KvassFoamSurface(liquid, sides) : null;
        }

        internal void Hide() => _renderer.enabled = false;

        internal void Update(Vector3[] liquid, int liquidRings, Vector3 surfaceUp, float radius, float agitation)
        {
            if (radius < .009f) { Hide(); return; }
            float t = Time.time;
            if (_renderer.enabled && t < _nextUpdate) return;
            _nextUpdate = t + .033f;
            float height = Mathf.Min(.183f, radius * .154f);
            float clearance = Mathf.Clamp(radius * .003f, .0005f, .009f);
            Vector3 rise = _renderer.transform.InverseTransformVector(surfaceUp * height);
            Vector3 bias = _renderer.transform.InverseTransformVector(surfaceUp * clearance);

            for (int patch = 0; patch < Patches; patch++)
            {
                bool shore = patch < ShorePatches;
                bool trace = patch >= ShorePatches + FloatingPatches;
                int index = trace ? patch - ShorePatches - FloatingPatches : shore ? patch : patch - ShorePatches;
                float seed = patch * 2.399963f;
                float uneven = .5f + .5f * Mathf.Sin(seed * 3.2f);
                float spacing = Mathf.PI * 2f / (shore || trace ? ShorePatches : FloatingPatches);
                float bankOffset = .099f * Mathf.Sin(index * 1.67f + .4f);
                float angle = index * spacing + t * (shore ? .014f : .024f) +
                              .045f * Mathf.Sin(t * .62f + seed) + (trace ? .21f + bankOffset : shore ? bankOffset : .43f);
                Vector2 outward = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                Vector2 tangent = new Vector2(-outward.y, outward.x);
                float width = trace ? Mathf.Lerp(.027f, .052f, uneven) :
                              shore ? Mathf.Lerp(.112f, .168f, uneven) : Mathf.Lerp(.075f, .115f, uneven);
                float length = trace ? Mathf.Lerp(.057f, .119f, uneven) :
                               shore ? Mathf.Lerp(.145f, .228f, 1f - uneven) : Mathf.Lerp(.095f, .145f, uneven);
                float fromCenter = trace ? .64f : shore ? .795f : .40f + .13f * uneven;
                fromCenter += (shore ? .024f : .052f) * Mathf.Sin(seed + t * .38f);
                Vector2 center = outward * Mathf.Min(fromCenter, .964f - width * 1.19f);
                float volume = Mathf.Lerp(.45f, 1f, uneven) * (shore ? 1f : .65f);
                float bob = 1f + (.065f + agitation * .09f) * Mathf.Sin(t * (1.38f + uneven) + seed);
                int start = patch * VerticesPerPatch;
                int end = start + VerticesPerPatch;
                for (int i = start; i < end; i++)
                {
                    Vector2 sample = _samples[i];
                    Vector2 point = center + outward * (sample.x * width) + tangent * (sample.y * length);
                    _vertices[i] = SampleLiquid(liquid, liquidRings, point) + bias + rise * (_profile[i] * volume * bob);
                }
            }

            _mesh.vertices = _vertices;
            _mesh.RecalculateNormals();
            _mesh.RecalculateBounds();
            _renderer.enabled = true;
        }

        private Vector3 SampleLiquid(Vector3[] liquid, int rings, Vector2 point)
        {
            float angle = Mathf.Repeat(Mathf.Atan2(point.y, point.x) / (2f * Mathf.PI), 1f) * _liquidSides;
            int side = Mathf.FloorToInt(angle);
            float across = angle - side;
            side %= _liquidSides;
            int next = (side + 1) % _liquidSides;
            float radial = Mathf.Min(.984f, point.magnitude);
            float r = rings * (1f - Mathf.Pow(1f - radial, .625f));
            int ring = Mathf.FloorToInt(r);
            float outward = r - ring;
            int outer = 1 + ring * _liquidSides;
            Vector3 upperA = liquid[outer + side], upperB = liquid[outer + next];
            if (ring == 0) return Vector3.LerpUnclamped(liquid[0], Vector3.LerpUnclamped(upperA, upperB, across), outward);
            int inner = outer - _liquidSides;
            Vector3 lowerA = liquid[inner + side], lowerB = liquid[inner + next];
            if (across + outward <= 1f)
                return lowerA + (lowerB - lowerA) * across + (upperA - lowerA) * outward;
            return upperB + (upperA - upperB) * (1f - across) + (lowerB - upperB) * (1f - outward);
        }

        private static float Height(Vector2 p, float seed)
        {
            float combined = 0f;
            for (int i = 0; i < 5; i++)
            {
                float a = i * 2.399963f + seed;
                float radius = i == 0 ? .02f : .36f + .055f * Mathf.Cos(a);
                var center = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius;
                float width = i == 0 ? .66f : .44f + .15f * Mathf.Abs(Mathf.Sin(i * 3.18f + seed));
                float falloff = Mathf.Clamp01(1f - (p - center).sqrMagnitude / (width * width));
                float bubble = falloff * falloff * (.49f + .23f * Mathf.Sin(a * 2f));
                // Мягко соединяем выпуклости в один сгусток у основания.
                combined += (1f - combined) * bubble;
            }
            float taper = 1f - Mathf.SmoothStep(0f, 1f, (p.magnitude - .44f) / .54f);
            return (.15f + combined * 1.12f) * taper;
        }

        private static int Index(int ring, int side) => 1 + (ring - 1) * Sides + side;

        internal void Destroy()
        {
            if (_renderer != null) SafeDestroy.Kill(_renderer.gameObject);
            if (_mesh != null) SafeDestroy.Kill(_mesh);
        }
    }
}
