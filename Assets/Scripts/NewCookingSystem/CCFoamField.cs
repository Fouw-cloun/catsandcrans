using System.Collections.Generic;
using UnityEngine;

namespace CatCooks.Food
{
    // v95: вынесено из CCStyleStand.cs (стенд стиля удалён) — пена яичной массы в таре (CookwareLiquidVisual)

    /// <summary>
    /// v23.22: ПЕНА ЯИЧНОЙ МАССЫ — настоящие объёмные пузырьки-купола (не рисунок): лежат естественными кучками
    /// (5 кучек плавают по поверхности, пузырьки вокруг них не налезают друг на друга), разного размера (мелких больше),
    /// медленно вырастают, живут несколько секунд и лопаются, потом появляются снова. Работает в любой таре и на стенде.
    /// </summary>
    public sealed class CCFoamField : MonoBehaviour
    {
        public CookwareLiquidVisual Lv;
        public Vector3 Center;
        public float Radius = 0.2f;
        public float SurfaceY;
        public Color Color = new Color(1f, 0.95f, 0.8f, 1f);
        public bool Active;
        public int Count = 40;

        private sealed class B { public Transform T; public MeshRenderer Mr; public Vector2 P; public float Size, Life, Dur; public int C; }
        private readonly List<B> _b = new List<B>();
        private readonly Vector2[] _cl = new Vector2[5], _clV = new Vector2[5];
        private bool _clInit;
        private MaterialPropertyBlock _mpb;
        private static readonly int ColId = Shader.PropertyToID("_BaseColor"), PopId = Shader.PropertyToID("_Pop");

        private void OnDisable() { foreach (B b in _b) if (b.T != null) b.T.gameObject.SetActive(false); }

        private void OnDestroy() { foreach (B b in _b) if (b.T != null) Destroy(b.T.gameObject); }

        private void Update()
        {
            Material mat = CookwareLiquidVisual.FoamBubbleMat;
            Mesh mesh = CookwareLiquidVisual.FoamBubbleMesh;
            if (!Active || mat == null || mesh == null || Radius <= 1e-4f) { foreach (B b in _b) if (b.T != null && b.T.gameObject.activeSelf) b.T.gameObject.SetActive(false); return; }
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (!_clInit)
            {
                _clInit = true;
                for (int c = 0; c < _cl.Length; c++) { _cl[c] = Random.insideUnitCircle * 0.65f; _clV[c] = Random.insideUnitCircle.normalized * Random.Range(0.05f, 0.1f); }   // v23.23: плавают заметнее
            }
            for (int c = 0; c < _cl.Length; c++)                                    // кучки медленно плавают
            {
                _cl[c] += _clV[c] * dt;
                if (_cl[c].magnitude > 0.7f) { _cl[c] = _cl[c].normalized * 0.7f; _clV[c] = -_clV[c]; }
            }
            while (_b.Count < Count)
            {
                var go = new GameObject("FoamBubble (auto)") { hideFlags = HideFlags.DontSave };
                go.layer = gameObject.layer;
                go.transform.SetParent(transform, true);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var b = new B { T = go.transform, Mr = go.AddComponent<MeshRenderer>(), Life = 99f, Dur = 1f };
                b.Mr.sharedMaterial = mat;
                b.Mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                b.Life = 0f; b.Dur = 0f;                                            // сразу появиться
                _b.Add(b);
            }
            foreach (B b in _b)
            {
                b.Life += dt;
                if (b.Life >= b.Dur) Respawn(b);
                float grow = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(b.Life / 0.6f));
                float pop = Mathf.Clamp01((b.Life - (b.Dur - 0.25f)) / 0.25f);
                float wob = b.Size * 0.6f;                                          // v23.23: каждый ещё чуть «гуляет» сам
                b.P += (_clV[b.C] * Radius + new Vector2(Mathf.Sin(Time.time * 0.7f + b.Size * 900f), Mathf.Cos(Time.time * 0.6f + b.Size * 700f)) * wob) * dt;
                if (b.P.magnitude > Radius * 0.88f) b.P = b.P.normalized * Radius * 0.88f;
                Vector3 w = Center + new Vector3(b.P.x, 0f, b.P.y);
                float sy = SurfaceY;
                if (Lv != null && !Lv.TryGetSurfaceY(w, out sy)) sy = SurfaceY;
                float sz = b.Size * grow;
                w.y = sy - sz * 0.12f;
                if (!b.T.gameObject.activeSelf) b.T.gameObject.SetActive(true);
                b.T.position = w;
                b.T.rotation = Quaternion.identity;
                // v23.38: размер — в МЕТРАХ мира. Тара может быть увеличена (корыто, банка — масштаб 200): делим на масштаб родителя,
                // иначе пузырь выходил в сотни раз больше и «взрывался» на всю сцену
                Vector3 ps = transform.lossyScale;
                b.T.localScale = new Vector3(sz / Mathf.Max(1e-5f, Mathf.Abs(ps.x)), sz * 0.8f / Mathf.Max(1e-5f, Mathf.Abs(ps.y)), sz / Mathf.Max(1e-5f, Mathf.Abs(ps.z)));
                _mpb.SetColor(ColId, Color);
                _mpb.SetFloat(PopId, pop);
                b.Mr.SetPropertyBlock(_mpb);
            }
        }

        private void Respawn(B nb)
        {
            for (int tries = 0; tries < 8; tries++)
            {
                int c = Random.Range(0, _cl.Length);
                bool free = Random.value < 0.15f;                                   // немного одиночных по всей поверхности
                Vector2 p = free ? Random.insideUnitCircle * 0.8f : _cl[c] + Random.insideUnitCircle * 0.16f;
                if (p.magnitude > 0.85f) continue;
                float size = Mathf.Min(Radius, 0.45f) * (0.05f + 0.11f * Mathf.Pow(Random.value, 2.2f));   // v23.38: в огромной таре пузыри не больше ~7 см
                Vector2 pw = p * Radius;
                bool ok = true;
                foreach (B o in _b)
                {
                    if (o == nb || o.Life >= o.Dur) continue;
                    if ((o.P - pw).sqrMagnitude < (o.Size + size) * (o.Size + size) * 0.2f) { ok = false; break; }   // не налезают
                }
                if (!ok && tries < 7) continue;
                nb.P = pw; nb.Size = size; nb.C = c; nb.Life = 0f; nb.Dur = Random.Range(15f, 35f);    // v23.23: лопаются редко
                return;
            }
        }
    }
}
