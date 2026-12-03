using System.Collections.Generic;
using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// v69–71. СОДЕРЖИМОЕ КОНУСНОЙ ТАРЫ (рюмка) — честный конус по объёму вместо «растекающейся» кучки.
    /// Два слоя: ГУЩА снизу (жмых, давленая клюква — матовая, комковатая, с пятнами кожицы) и ЖИДКОСТЬ сверху
    /// (сок — гладкий, блестящий). Уровень: порций / вместимость × объём полости → высота в усечённом конусе.
    /// Стандартные горка и жидкость тары скрыты (растекались за стенки узкой воронки). Только вид, у всех.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Cookware))]
    public sealed class CookwareConeFill : MonoBehaviour
    {
        [Tooltip("Насколько уже стенок рисовать (запас на грани и толщину стенки)")]
        [Range(0.8f, 1f)][SerializeField] private float _inset = 0.95f;
        [Range(8, 64)][SerializeField] private int _sides = 28;
        [Tooltip("Гладкость жидкости / гущи")]
        [Range(0f, 1f)][SerializeField] private float _liquidSmooth = 0.8f, _solidSmooth = 0.15f;
        [Tooltip("Плотность пятен на гуще (повторов текстуры на метр)")]
        [SerializeField] private float _speckleTiling = 1.6f;
        [Tooltip("Скрывать стандартные горку и жидкость тары (HeapAnchor / LiquidAnchor)")]
        [SerializeField] private bool _hideStock = true;

        private sealed class Layer
        {
            public Transform T; public Mesh Mesh; public MeshRenderer R; public Material Mat;
            public float T0 = -1f, T1 = -1f; public Color C; public bool Cap;
        }

        private MeshFilter _fruitTop;
        private MaterialPropertyBlock _fruitBlock;
        private MorsLook _solidArtwork;
        private Cookware _cw;
        private CookwareCavity _cav;
        private Layer _solid, _liquid;
        private Transform _heapA, _liqA;
        private static Texture2D _speckle;

        private void Awake()
        {
            _cw = GetComponent<Cookware>();
            _cav = GetComponent<CookwareCavity>();
            _heapA = transform.Find("HeapAnchor");
            _liqA = transform.Find("LiquidAnchor");
        }

        private Layer MakeLayer(string name, bool solid)
        {
            var go = new GameObject(name) { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(transform, false);
            var l = new Layer { T = go.transform };
            go.AddComponent<MeshFilter>().sharedMesh = l.Mesh = new Mesh { name = name };
            l.Mesh.MarkDynamic();
            l.R = go.AddComponent<MeshRenderer>();
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Standard");
            l.Mat = new Material(sh);
            float sm = solid ? _solidSmooth : _liquidSmooth;
            if (l.Mat.HasProperty("_Smoothness")) l.Mat.SetFloat("_Smoothness", sm);
            if (l.Mat.HasProperty("_Glossiness")) l.Mat.SetFloat("_Glossiness", sm);
            if (l.Mat.HasProperty("_Cull")) l.Mat.SetFloat("_Cull", 0f);
            if (solid)
            {
                Texture2D tex = Speckle();
                if (l.Mat.HasProperty("_BaseMap")) l.Mat.SetTexture("_BaseMap", tex);
                l.Mat.mainTexture = tex;
            }
            l.R.sharedMaterial = l.Mat;
            l.R.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return l;
        }

        private void LateUpdate()
        {
            if (_cw == null || _cav == null) return;
            if (_hideStock) { Hide(_heapA); Hide(_liqA); }

            int nS = 0, nL = 0;
            PrepLook prepSolid = PrepLook.None, prepFluid = PrepLook.None;
            MorsLook onlySolid = MorsLook.None, onlyLiquid = MorsLook.None;
            Vector3 cS = Vector3.zero, cL = Vector3.zero;
            FoodDatabase db = FoodDatabase.Instance;
            for (int i = 0; i < _cw.ViewCount; i++)
            {
                BagView v = _cw.GetView(i);
                if (v.Count <= 0) continue;
                ProductDef d = db != null ? db.Get(v.Product) : null;
                Color c = d != null ? d.BaseColor : new Color(0.6f, 0.2f, 0.2f);
                bool liquid = d != null && FoodHeapLook.IsLiquid(d, v.State);
                var kind = d == null || FoodStateInfo.IsSpoiled(v.State) || v.State == FoodState.Frozen ? MorsLook.None : MorsArt.Identify(d.Title);
                if (liquid) onlyLiquid = nL == 0 || onlyLiquid == kind ? kind : MorsLook.None;
                else onlySolid = nS == 0 || onlySolid == kind ? kind : MorsLook.None;
                var prep = CutletPrepArt.Fresh(d,v.State);
                if (liquid) prepFluid = nL == 0 || prepFluid == prep ? prep : PrepLook.None;
                else prepSolid = nS == 0 || prepSolid == prep ? prep : PrepLook.None;
                if (liquid) { cL += new Vector3(c.r, c.g, c.b) * v.Count; nL += v.Count; }
                else { cS += new Vector3(c.r, c.g, c.b) * v.Count; nS += v.Count; }
            }
            int cap = _cw.Def != null ? Mathf.Max(1, _cw.Def.Capacity) : 60;
            float tS = nS > 0 ? LevelFor(Mathf.Clamp01(nS / (float)cap)) : 0f;
            float tAll = nS + nL > 0 ? LevelFor(Mathf.Clamp01((nS + nL) / (float)cap)) : 0f;

            Show(ref _solid, "ConeFill Solid (auto)", true, nS > 0, 0f, tS, nS > 0 ? Col(cS / nS) : default, nL == 0);
            Show(ref _liquid, "ConeFill Liquid (auto)", false, nL > 0, tS, tAll, nL > 0 ? Col(cL / nL) : default, true);
            FruitLayers(onlySolid, onlyLiquid, tS, nL == 0);
            if (CutletPrepArt.Liquid(prepFluid) && _liquid != null) _liquid.R.sharedMaterial = CutletPrepArt.Paint(prepFluid) ?? _liquid.Mat;
            if (prepSolid != PrepLook.None && !CutletPrepArt.Liquid(prepSolid) && _solid != null)
                _solid.R.sharedMaterial = CutletPrepArt.Paint(prepSolid) ?? _solid.Mat;
        }

        private void FruitLayers(MorsLook solid, MorsLook liquid, float level, bool uncovered)
        {
            if (_liquid != null)
                _liquid.R.sharedMaterial = (MorsArt.IsDrink(liquid) ? MorsArt.Paint(liquid) : null) ?? _liquid.Mat;
            bool pulp = (solid == MorsLook.Crushed || solid == MorsLook.Pomace) && MorsArt.Paint(solid) != null;
            if (_solid != null && _solidArtwork != solid)
            {
                _solidArtwork = solid;
                _solid.R.sharedMaterial = pulp ? MorsArt.Paint(solid) : _solid.Mat;
                if (pulp)
                {
                    if (_fruitBlock == null) _fruitBlock = new MaterialPropertyBlock();
                    _fruitBlock.SetFloat("_ConeTile",solid == MorsLook.Pomace ? 2f : 3f);
                    _solid.R.SetPropertyBlock(_fruitBlock);
                }
                else _solid.R.SetPropertyBlock(null);
            }
            bool show = uncovered && pulp && level > 0 && level < .995f;
            if (_fruitTop != null) _fruitTop.gameObject.SetActive(show);
            if (!show) return;
            if (_fruitTop == null)
            {
                var obj=new GameObject("Ягодная мякоть");
                obj.transform.SetParent(transform,false);
                _fruitTop=obj.AddComponent<MeshFilter>();
                obj.AddComponent<MeshRenderer>();
            }
            _fruitTop.sharedMesh=MorsArt.Shape(solid);
            _fruitTop.GetComponent<MeshRenderer>().sharedMaterial=MorsArt.Paint(solid);
            Transform top = _fruitTop.transform;
            top.SetPositionAndRotation(_cav.PointAt(level,0,0),_cav.FrameWorld);
            Vector2 half = _cav.HalfAt(level)*(_inset*.97f);
            float headroom = Vector3.Distance(top.position,_cav.PointAt(1f,0,0));
            top.localScale=Vector3.one;
            Vector3 scale=top.lossyScale;
            top.localScale=new Vector3(half.x/Mathf.Max(.0001f,Mathf.Abs(scale.x)),
                Mathf.Min(headroom*.78f, Mathf.Min(half.x,half.y)*.32f)/Mathf.Max(.0001f,Mathf.Abs(scale.y)),
                half.y/Mathf.Max(.0001f,Mathf.Abs(scale.z)));
        }

        private static Color Col(Vector3 v) => new Color(v.x, v.y, v.z, 1f);

        private void Show(ref Layer l, string name, bool solid, bool on, float t0, float t1, Color c, bool cap)
        {
            if (!on) { if (l != null) l.R.enabled = false; return; }
            if (l == null) l = MakeLayer(name, solid);
            l.R.enabled = true;
            t1 = Mathf.Max(t1, t0 + 0.002f);
            if (Mathf.Abs(t0 - l.T0) > 0.0005f || Mathf.Abs(t1 - l.T1) > 0.0005f || cap != l.Cap)
            {
                Build(l, t0, t1, cap, solid);
                l.T0 = t0; l.T1 = t1; l.Cap = cap;
            }
            if (c != l.C)
            {
                l.C = c;
                if (l.Mat.HasProperty("_BaseColor")) l.Mat.SetColor("_BaseColor", c);
                l.Mat.color = c;
            }
        }

        private static void Hide(Transform a)
        {
            if (a == null) return;
            foreach (Renderer rr in a.GetComponentsInChildren<Renderer>(true)) if (rr.enabled) rr.enabled = false;
        }

        /// <summary>Высота (доля глубины) для доли объёма — численно по радиусам полости.</summary>
        private float LevelFor(float frac)
        {
            if (frac <= 0f) return 0f;
            const int N = 48;
            float total = 0f;
            float[] acc = new float[N + 1];
            for (int i = 0; i < N; i++)
            {
                float ra = _cav.HalfAt(i / (float)N).x, rb = _cav.HalfAt((i + 1) / (float)N).x;
                total += ra * ra + ra * rb + rb * rb;
                acc[i + 1] = total;
            }
            float target = frac * total;
            for (int i = 0; i < N; i++)
                if (acc[i + 1] >= target)
                    return (i + (target - acc[i]) / Mathf.Max(1e-6f, acc[i + 1] - acc[i])) / N;
            return 1f;
        }

        private void Build(Layer l, float t0, float t1, bool cap, bool solid)
        {
            int S = _sides;
            const int Rings = 6;
            var verts = new List<Vector3>(); var norms = new List<Vector3>(); var uvs = new List<Vector2>(); var tris = new List<int>();
            Vector3 c0 = _cav.PointAt(t0, 0f, 0f), c1 = _cav.PointAt(t1, 0f, 0f);
            Vector3 axis = (c1 - c0).sqrMagnitude > 1e-8f ? (c1 - c0).normalized : transform.up;
            float tile = solid ? _speckleTiling : 0.3f;
            for (int ring = 0; ring <= Rings; ring++)
            {
                float t = Mathf.Lerp(t0, t1, ring / (float)Rings);
                float rad = _cav.HalfAt(t).x * _inset;
                Vector3 ct = _cav.PointAt(t, 0f, 0f);
                for (int s = 0; s <= S; s++)
                {
                    float a = s / (float)S * Mathf.PI * 2f;
                    Vector3 w = _cav.PointAt(t, Mathf.Cos(a) * rad, Mathf.Sin(a) * rad);
                    verts.Add(l.T.InverseTransformPoint(w));
                    norms.Add(l.T.InverseTransformDirection((w - ct).normalized));
                    uvs.Add(new Vector2(s / (float)S * rad * 2f * Mathf.PI * tile, Vector3.Dot(w - c0, axis) * tile));
                }
            }
            for (int ring = 0; ring < Rings; ring++)
                for (int s = 0; s < S; s++)
                {
                    int a0 = ring * (S + 1) + s, a1 = a0 + 1, b0 = a0 + S + 1, b1 = b0 + 1;
                    tris.Add(a0); tris.Add(b0); tris.Add(a1);
                    tris.Add(a1); tris.Add(b0); tris.Add(b1);
                }
            // верх слоя — поверхность (у гущи под соком — всё равно рисуем: видно сквозь край)
            int centre = verts.Count;
            verts.Add(l.T.InverseTransformPoint(c1)); norms.Add(l.T.InverseTransformDirection(axis)); uvs.Add(Vector2.zero);
            float rt = _cav.HalfAt(t1).x * _inset;
            int capStart = verts.Count;
            Quaternion fr = Quaternion.Inverse(_cav.FrameWorld);
            for (int s = 0; s <= S; s++)
            {
                float a = s / (float)S * Mathf.PI * 2f;
                Vector3 w = _cav.PointAt(t1, Mathf.Cos(a) * rt, Mathf.Sin(a) * rt);
                verts.Add(l.T.InverseTransformPoint(w));
                norms.Add(l.T.InverseTransformDirection(axis));
                Vector3 lp = fr * (w - c1);
                uvs.Add(new Vector2(lp.x, lp.z) * tile);
            }
            for (int s = 0; s < S; s++) { tris.Add(centre); tris.Add(capStart + s + 1); tris.Add(capStart + s); }
            l.Mesh.Clear();
            l.Mesh.SetVertices(verts);
            l.Mesh.SetNormals(norms);
            l.Mesh.SetUVs(0, uvs);
            l.Mesh.SetTriangles(tris, 0);
            l.Mesh.RecalculateBounds();
        }

        /// <summary>Текстура гущи: комки (светлее/темнее) + тёмные пятна кожицы + светлые семечки. Белая основа — красится цветом продукта.</summary>
        private static Texture2D Speckle()
        {
            if (_speckle != null) return _speckle;
            const int N = 128;
            var t = new Texture2D(N, N, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat, name = "PulpSpeckle (auto)" };
            var rnd = new System.Random(1234);
            var px = new Color[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float n = Mathf.PerlinNoise(x * 0.09f, y * 0.09f) * 0.6f + Mathf.PerlinNoise(x * 0.27f + 31f, y * 0.27f + 17f) * 0.4f;
                    float v = Mathf.Lerp(0.72f, 1.08f, n);                         // комковатость
                    px[y * N + x] = new Color(v, v, v, 1f);
                }
            // кожица — тёмные рваные пятна
            for (int k = 0; k < 70; k++)
            {
                int cx = rnd.Next(N), cy = rnd.Next(N);
                float r = 1.5f + (float)rnd.NextDouble() * 3.5f, sq = 0.4f + (float)rnd.NextDouble() * 0.9f;
                for (int dy = -6; dy <= 6; dy++)
                    for (int dx = -6; dx <= 6; dx++)
                    {
                        float d = Mathf.Sqrt(dx * dx * sq + dy * dy / sq);
                        if (d > r) continue;
                        int ix = (cx + dx + N) % N, iy = (cy + dy + N) % N;
                        float k2 = Mathf.Clamp01((r - d) / 1.2f) * 0.6f;
                        px[iy * N + ix] *= 1f - k2;
                    }
            }
            // семечки — светлые точки
            for (int k = 0; k < 140; k++)
            {
                int cx = rnd.Next(N), cy = rnd.Next(N);
                Color c = new Color(1.6f, 1.45f, 1.1f, 1f);
                px[cy * N + cx] = c;
                px[cy * N + (cx + 1) % N] = Color.Lerp(px[cy * N + (cx + 1) % N], c, 0.5f);
            }
            for (int i = 0; i < px.Length; i++) { Color c = px[i]; px[i] = new Color(Mathf.Clamp01(c.r), Mathf.Clamp01(c.g), Mathf.Clamp01(c.b), 1f); }
            t.SetPixels(px);
            t.Apply(true);
            _speckle = t;
            return t;
        }

        private void OnDestroy()
        {
            foreach (Layer l in new[] { _solid, _liquid })
            {
                if (l == null) continue;
                if (l.Mesh != null) Destroy(l.Mesh);
                if (l.Mat != null) Destroy(l.Mat);
                if (l.T != null) Destroy(l.T.gameObject);
            }
        }
    }
}
