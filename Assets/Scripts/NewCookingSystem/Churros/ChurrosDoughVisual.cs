using UnityEngine;

namespace CatCooks.Food
{
    internal sealed class ChurrosDoughVisual
    {
        private const int Sides = 40;
        private const int Rings = 12;
        private const float DrawInterval = 0.05f;
        private readonly CookwareLiquidVisual _liquid;
        private readonly MeshRenderer _renderer;
        private readonly Mesh _mesh;
        private readonly Vector3[] _vertices = new Vector3[1 + Sides * Rings];
        private readonly Vector2[] _dirs = new Vector2[Sides];
        private readonly float[] _angles = new float[Sides];
        private float _nextDraw;
        private float _lastFill = -1f;
        private float _lastProgress = -1f;
        private float _progress;
        private float _moving;
        private float _phase;

        internal ChurrosDoughVisual(CookwareLiquidVisual liquid)
        {
            _liquid = liquid;
            var model = new GameObject("Поверхность заварного теста (auto)")
            {
                hideFlags = HideFlags.DontSave,
                layer = liquid.gameObject.layer
            };
            model.transform.SetParent(liquid.transform, false);
            _mesh = new Mesh { name = "Заварное тесто", hideFlags = HideFlags.DontSave };
            _mesh.MarkDynamic();
            model.AddComponent<MeshFilter>().sharedMesh = _mesh;
            _renderer = model.AddComponent<MeshRenderer>();
            _renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _renderer.enabled = false;

            var uv = new Vector2[_vertices.Length];
            uv[0] = Vector2.one * .5f;
            for (int i = 0; i < Sides; i++)
            {
                float a = i * (2f * Mathf.PI / Sides);
                _angles[i] = a;
                _dirs[i] = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                for (int band = 0; band < Rings; band++)
                    uv[1 + band * Sides + i] = uv[0] + _dirs[i] * (.48f * (band + 1) / Rings);
            }
            _mesh.vertices = _vertices;
            _mesh.uv = uv;
            _mesh.triangles = SurfaceTriangles();
        }

        internal void Draw(float fill, float progress, bool stirring, Material material)
        {
            if (_renderer == null || material == null) { Hide(); return; }

            if (_renderer.sharedMaterial != material) _renderer.sharedMaterial = material;
            Vector3 scale = _liquid.ChouxLocalMeshScale;
            if (_renderer.transform.localScale != scale) _renderer.transform.localScale = scale;

            float dt = Mathf.Min(Time.deltaTime, .07f);
            _moving = Mathf.MoveTowards(_moving, stirring ? 1f : 0f, dt * 3f);
            _progress = Mathf.MoveTowards(_progress, progress, dt * 3f);
            _phase = Mathf.Repeat(_phase + dt * _moving * 1.9f, 2f * Mathf.PI);

            bool volumeChanged = !Mathf.Approximately(fill, _lastFill);
            bool draw = !_renderer.enabled || volumeChanged ||
                (Time.time >= _nextDraw && (_moving > 0f || Mathf.Abs(_progress - _lastProgress) > .001f));
            if (!draw) return;
            _nextDraw = Time.time + DrawInterval;
            _lastFill = fill;
            _lastProgress = _progress;

            float amount = Mathf.Sqrt(Mathf.Clamp01(fill));
            float center = Mathf.Lerp(.035f, .15f, amount);
            float relief = Mathf.Lerp(.105f, .19f, amount) * Mathf.Lerp(.74f, 1f, _progress);
            _vertices[0] = _liquid.ChouxSurfaceVertex(Vector2.right, 0f, center);
            for (int band = 0; band < Rings; band++)
            {
                float r = (band + 1f) / Rings;
                float banks = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.24f, .86f, r));
                float ridges = banks * (1f - .42f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.84f, 1f, r)));
                for (int i = 0; i < Sides; i++)
                {
                    float a = _angles[i];
                    float flow = a + r * 1.12f - _phase;
                    float sweep = .5f + .5f * Mathf.Sin(flow * 5f + .7f * Mathf.Sin(a * 3f + r * 9f));
                    float fold = sweep * sweep;
                    float roll = .5f + .5f * Mathf.Sin(a * 4f - r * 17f + _phase);
                    float depth = center + relief * (banks * .30f + ridges * (.53f * fold + .17f * roll));
                    float lip = .983f + .009f * Mathf.Sin(a * 5f + _phase) + .004f * Mathf.Sin(a * 9f);
                    _vertices[1 + band * Sides + i] = _liquid.ChouxSurfaceVertex(_dirs[i], r * lip, depth);
                }
            }
            _mesh.vertices = _vertices;
            _mesh.RecalculateNormals();
            _mesh.RecalculateBounds();
            _renderer.enabled = true;
        }

        internal void Hide()
        {
            if (_renderer != null) _renderer.enabled = false;
        }

        internal void Dispose()
        {
            if (_mesh != null) Object.Destroy(_mesh);
            if (_renderer != null) Object.Destroy(_renderer.gameObject);
        }

        private static int[] SurfaceTriangles()
        {
            var triangles = new int[Sides * (1 + (Rings - 1) * 2) * 3];
            int index = 0;
            for (int band = 0; band < Rings; band++)
            for (int side = 0; side < Sides; side++)
            {
                int vertex = 1 + band * Sides + side;
                int next = 1 + band * Sides + (side + 1) % Sides;
                if (band == 0)
                {
                    triangles[index++] = 0;
                    triangles[index++] = next;
                    triangles[index++] = vertex;
                }
                else
                {
                    int inner = vertex - Sides;
                    int innerNext = next - Sides;
                    triangles[index++] = inner;
                    triangles[index++] = next;
                    triangles[index++] = vertex;
                    triangles[index++] = inner;
                    triangles[index++] = innerNext;
                    triangles[index++] = next;
                }
            }
            return triangles;
        }
    }
}
