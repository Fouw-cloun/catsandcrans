using System.Collections.Generic;
using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// v87. ОБЛАЧКА-ПОДСКАЗКИ НАД ТАРОЙ — объёмное пухлое облачко (как в «садовых» играх) с картинкой:
    ///   • появляется, только когда в таре узнаётся рецепт (минимум два разных компонента) — над пустой и над одним продуктом нет;
    ///   • показывает ОДНО главное: чего не хватает (продукт + «+»), чего много (продукт + «−»), что лишнее (продукт + «✖»),
    ///     а когда всё собрано — ДЕЙСТВИЕ (взбить, нагреть, заморозить, топтать…); пока готовится — то же действие, качается живее;
    ///   • детали с чертежа (соль, перец, ваниль…) облачко не подсказывает;
    ///   • появляется «пуфом» с пружинкой, дышит, покачивается, смена картинки — с подпрыгиванием, уходит — сжимается;
    ///   • всегда повёрнуто к камере, размер подстраивается под расстояние.
    /// Картинки — BubbleIconArt (художник кладёт PNG в Resources/RecipeIcons/…). Временная картинка продукта
    /// подписывается названием под ней. Видно до Range метров, не больше MaxBubbles сразу. Создаётся само.
    /// </summary>
    public sealed class RecipeBubbles : MonoBehaviour
    {
        public static bool Enabled = true;
        public static float Range = 9f;
        public static int MaxBubbles = 6;
        /// <summary>Высота облачка над верхом тары, м.</summary>
        public static float Lift = 0.45f;

        private static RecipeBubbles _inst;
        private static Mesh _cloudMesh, _puffMesh, _quad;
        private static Material _cloudMat, _iconMat, _labelMat;
        private static Font _font;

        private readonly Dictionary<Cookware, Bubble> _live = new Dictionary<Cookware, Bubble>();
        private readonly List<Cookware> _pick = new List<Cookware>();
        private readonly List<Cookware> _drop = new List<Cookware>();
        private float _next;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (_inst != null) return;
            var go = new GameObject("RecipeBubbles (auto)") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(go);
            _inst = go.AddComponent<RecipeBubbles>();
        }

        // ───────────────────────── что подсказать ─────────────────────────

        private struct Hint
        {
            public bool Valid;
            public ProductDef Product;     // показать продукт
            public string Action;          // или действие
            public char Badge;             // '+', '-', 'x' или '\0'
            public bool Running;
            public string Key => Product != null ? "p" + Product.Id + Badge : "a" + Action + (Running ? "!" : "");
        }

        private static Hint Compute(Cookware cw)
        {
            var h = new Hint();
            if (cw == null) return h;
            if (TatinRules.TryReadMix(cw, out var mix))
            {
                if (mix.Dough > 0) return h;
                h.Product = TatinRules.MixProblem(mix, out h.Badge);
                h.Valid = h.Product != null || mix.Quality > 0;
                if (h.Product == null)
                {
                    h.Badge = '\0';
                    h.Action = "Перемешать";
                    h.Running = cw.TatinMixProgress > 0;
                }
                return h;
            }
            CCConcreteTruckVehicle truck = cw.GetComponentInParent<CCConcreteTruckVehicle>();
            if (truck != null && truck.cookware == cw &&
                (truck.KvassStage != CookRecipeBook.Kvass.Stage.None || !string.IsNullOrEmpty(truck.KvassHint))) return h;
            if (cw.IsEmpty)
            {
                bool loose = false;
                foreach (FoodPiece p in cw.Loose) if (p != null && !p.IsConsumed) { loose = true; break; }
                if (!loose) return h;
            }
            CookwareJournal j = CookwareJournal.Of(cw);
            if (j == null) return h;
            j.Sync();
            List<CookRecipeBook.TipView> tips = CookRecipeBook.Analyze(cw, j, 1);
            if (tips.Count == 0) return h;                                  // рецепт не узнан (нужно хотя бы два компонента)
            CookRecipeBook.TipView t = tips[0];
            if (t.Recipe == null || t.Recipe.IsMistake) return h;
            if (CookRecipeBook.Kvass.IsMixRecipe(t.Recipe)) return h;
            if (t.Running && t.Recipe.Steps.Count > 0)
            {
                h.Valid = true; h.Running = true;
                h.Action = ActionOf(t.Recipe.Steps[Mathf.Clamp(t.Step, 0, t.Recipe.Steps.Count - 1)].Kind, cw);
                return h;
            }
            // 1) кусками — измельчить
            foreach (CookRecipeBook.TipRow r in t.Rows)
                if (!r.Hidden && r.Pending > 0 && (r.Status == -1 || (r.Status == 3 && r.Have <= 0)))
                { h.Valid = true; h.Action = cw.GetComponent<CookwareStomp>() != null ? "Топтать" : "Измельчить"; return h; }
            // 2) грязное
            foreach (CookRecipeBook.TipRow r in t.Rows)
                if (!r.Hidden && r.Status == 2) { h.Valid = true; h.Action = "Помыть"; return h; }
            // 3) не хватает (основа — первой)
            foreach (CookRecipeBook.TipRow r in t.Rows)
            {
                if (r.Hidden || r.Product == null) continue;
                if ((r.Status == 3 && r.Have <= 0) || r.Status == -1) { h.Valid = true; h.Product = r.Product; h.Badge = '+'; return h; }
            }
            // 4) много
            foreach (CookRecipeBook.TipRow r in t.Rows)
                if (!r.Hidden && r.Product != null && r.Status == 1) { h.Valid = true; h.Product = r.Product; h.Badge = '-'; return h; }
            // 5) лишнее
            if (t.ExtraProducts.Count > 0) { h.Valid = true; h.Product = t.ExtraProducts[0]; h.Badge = 'x'; return h; }
            // 6) всё есть — что делать
            if (t.Ready && t.Recipe.Steps.Count > 0)
            {
                h.Valid = true;
                h.Action = ActionOf(t.Recipe.Steps[0].Kind, cw);
            }
            return h;
        }

        private static string ActionOf(CookStepKind k, Cookware cw)
        {
            switch (k)
            {
                case CookStepKind.Whip: return "Взбить";
                case CookStepKind.Mix:
                case CookStepKind.KvassMix: return "Перемешать";
                case CookStepKind.Grind: return cw != null && cw.GetComponent<CookwareStomp>() != null ? "Топтать" : "Измельчить";
                case CookStepKind.Freeze: return "Заморозить";
                case CookStepKind.Heat:
                case CookStepKind.Simmer:
                case CookStepKind.Stew:
                case CookStepKind.Caramelize: return "Нагреть";
                case CookStepKind.Roast: return "Обжарить";
                case CookStepKind.Melt: return "Растопить";
                case CookStepKind.Fry: return "Жарить";
                case CookStepKind.SimmerStir: return "Мешать на огне";
                case CookStepKind.Pound: return "Отбить";
                case CookStepKind.Scorch:
                case CookStepKind.Burn: return "Снять с огня";
                default: return "Подождать";
            }
        }

        // ───────────────────────── цикл ─────────────────────────

        private void Update()
        {
            Camera cam = Camera.main;
            if (!Enabled || cam == null)
            {
                foreach (var kv in _live) kv.Value.Hide();
            }
            else if (Time.time >= _next)
            {
                _next = Time.time + 0.2f;
                Refresh(cam);
            }

            _drop.Clear();
            foreach (var kv in _live)
            {
                if (kv.Key == null || !kv.Value.Tick(cam)) _drop.Add(kv.Key);
            }
            foreach (Cookware c in _drop)
            {
                if (_live.TryGetValue(c, out Bubble b)) b.Destroy();
                _live.Remove(c);
            }
        }

        private void Refresh(Camera cam)
        {
            Vector3 eye = cam.transform.position, fwd = cam.transform.forward;
            _pick.Clear();
            foreach (Cookware cw in Cookware.All)
            {
                if (cw == null || !cw.isActiveAndEnabled) continue;
                Vector3 d = cw.MouthPoint - eye;
                float dist = d.magnitude;
                if (dist > Range || dist < 0.05f) continue;
                if (Vector3.Dot(d / dist, fwd) < 0.25f) continue;           // за спиной / сбоку — не тратим
                _pick.Add(cw);
            }
            _pick.Sort((a, b) => (a.MouthPoint - eye).sqrMagnitude.CompareTo((b.MouthPoint - eye).sqrMagnitude));
            if (_pick.Count > MaxBubbles) _pick.RemoveRange(MaxBubbles, _pick.Count - MaxBubbles);

            foreach (var kv in _live) kv.Value.Wanted = false;
            foreach (Cookware cw in _pick)
            {
                Hint h = Compute(cw);
                if (!h.Valid) continue;
                if (!_live.TryGetValue(cw, out Bubble b)) { b = new Bubble(cw); _live[cw] = b; }
                b.Wanted = true;
                b.Show(h);
            }
            foreach (var kv in _live) if (!kv.Value.Wanted) kv.Value.Hide();
        }

        // ───────────────────────── одно облачко ─────────────────────────

        private sealed class Bubble
        {
            public bool Wanted;
            private readonly Cookware _cw;
            private readonly GameObject _root;
            private readonly Transform _body, _icon, _badge;
            private readonly MeshRenderer _cloudR, _tail1R, _tail2R, _iconR, _badgeR;
            private readonly TextMesh _label;
            private readonly MaterialPropertyBlock _mpb = new MaterialPropertyBlock();
            private string _key;
            private float _appear, _target, _pop, _phase, _topY = float.NaN;
            private bool _running;

            public Bubble(Cookware cw)
            {
                _cw = cw;
                EnsureAssets();
                _phase = Random.value * 10f;
                _root = new GameObject("Облачко-подсказка (auto)") { hideFlags = HideFlags.DontSave };
                _body = new GameObject("Body").transform;
                _body.SetParent(_root.transform, false);

                _cloudR = Part("Cloud", _cloudMesh, _cloudMat, _body, Vector3.zero, Vector3.one);
                _tail1R = Part("Tail1", _puffMesh, _cloudMat, _body, new Vector3(-0.13f, -0.25f, 0f), Vector3.one * 0.11f);
                _tail2R = Part("Tail2", _puffMesh, _cloudMat, _body, new Vector3(-0.19f, -0.35f, 0f), Vector3.one * 0.065f);

                _iconR = Part("Icon", _quad, _iconMat, _body, new Vector3(0f, 0.025f, -0.135f), Vector3.one * 0.26f);
                _icon = _iconR.transform;
                _badgeR = Part("Badge", _quad, _iconMat, _body, new Vector3(0.13f, 0.12f, -0.15f), Vector3.one * 0.11f);
                _badge = _badgeR.transform;

                var lg = new GameObject("Label");
                lg.transform.SetParent(_body, false);
                lg.transform.localPosition = new Vector3(0f, -0.115f, -0.14f);
                _label = lg.AddComponent<TextMesh>();
                _label.font = _font;
                _label.GetComponent<MeshRenderer>().sharedMaterial = _labelMat;
                _label.fontSize = 48; _label.characterSize = 0.0042f;
                _label.anchor = TextAnchor.MiddleCenter; _label.alignment = TextAlignment.Center;
                _label.color = new Color(0.22f, 0.24f, 0.32f);
                _root.SetActive(false);
            }

            private static MeshRenderer Part(string n, Mesh m, Material mat, Transform parent, Vector3 pos, Vector3 scale)
            {
                var g = new GameObject(n);
                g.transform.SetParent(parent, false);
                g.transform.localPosition = pos; g.transform.localScale = scale;
                g.AddComponent<MeshFilter>().sharedMesh = m;
                MeshRenderer r = g.AddComponent<MeshRenderer>();
                r.sharedMaterial = mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                return r;
            }

            public void Show(Hint h)
            {
                _target = 1f;
                _running = h.Running;
                if (!_root.activeSelf) { _root.SetActive(true); _appear = 0f; }
                if (h.Key == _key) return;
                _key = h.Key;
                _pop = 1f;                                                   // подпрыгнуть при смене картинки
                bool isArt;
                Texture2D tex;
                string label = "";
                if (h.Product != null) { tex = BubbleIconArt.Product(h.Product, out isArt); if (!isArt) label = Short(h.Product.Title); }
                else { tex = BubbleIconArt.Action(h.Action, out isArt); if (!isArt) label = h.Action.ToLowerInvariant(); }
                _mpb.Clear(); _mpb.SetTexture("_BaseMap", tex); _iconR.SetPropertyBlock(_mpb);
                _badgeR.gameObject.SetActive(h.Badge != '\0');
                if (h.Badge != '\0') { _mpb.Clear(); _mpb.SetTexture("_BaseMap", BubbleIconArt.Badge(h.Badge)); _badgeR.SetPropertyBlock(_mpb); }
                _label.text = label;
                _label.gameObject.SetActive(label.Length > 0);
            }

            private static string Short(string t)
            {
                if (string.IsNullOrEmpty(t)) return "";
                t = t.Trim();
                return t.Length <= 14 ? t : t.Substring(0, 13) + "…";
            }

            public void Hide() { _target = 0f; Wanted = false; }

            /// <summary>false — облачко ушло совсем (можно удалить).</summary>
            public bool Tick(Camera cam)
            {
                if (_cw == null) return false;
                float dt = Time.deltaTime;
                _appear = Mathf.MoveTowards(_appear, _target, dt * (_target > _appear ? 3.2f : 4.5f));
                if (_appear <= 0f && _target <= 0f) { _root.SetActive(false); return false; }      // ушло — удалить
                if (!_root.activeSelf) return true;

                // где: над верхом тары
                if (float.IsNaN(_topY) || Time.frameCount % 30 == 0) _topY = TopOf(_cw);
                Vector3 m = _cw.MouthPoint;
                float dist = cam != null ? Vector3.Distance(cam.transform.position, m) : 3f;
                float size = Mathf.Clamp(dist / 3.2f, 0.85f, 2.1f);
                float t = Time.time + _phase;
                float bob = Mathf.Sin(t * 1.7f) * 0.025f * size;
                _root.transform.position = new Vector3(m.x, _topY + Lift * size + bob, m.z);
                if (cam != null) _root.transform.rotation = Quaternion.LookRotation(_root.transform.position - cam.transform.position, Vector3.up);

                // появление «пуфом» с пружинкой
                float k = Spring(_appear);
                float sway = Mathf.Sin(t * 1.1f) * (_running ? 6f : 3f);
                _body.localRotation = Quaternion.Euler(0f, 0f, sway);
                _body.localScale = Vector3.one * (size * k);

                // картинка подпрыгивает при смене, а пока готовится — пульсирует
                _pop = Mathf.MoveTowards(_pop, 0f, dt * 3f);
                float popS = 1f + Mathf.Sin(_pop * Mathf.PI) * 0.22f;
                float pulse = _running ? 1f + Mathf.Sin(t * 6f) * 0.06f : 1f;
                _icon.localScale = Vector3.one * 0.26f * popS * pulse;
                _icon.localRotation = Quaternion.Euler(0f, 0f, _running ? Mathf.Sin(t * 5f) * 8f : 0f);
                _badge.localScale = Vector3.one * 0.11f * (1f + Mathf.Sin(t * 4f) * 0.08f);

                float fade = Mathf.Clamp01(_appear * 1.4f);
                SetFade(_cloudR, fade); SetFade(_tail1R, fade); SetFade(_tail2R, fade);
                return true;
            }

            private void SetFade(Renderer r, float f)
            {
                _mpb.Clear(); r.GetPropertyBlock(_mpb); _mpb.SetFloat("_Fade", f); r.SetPropertyBlock(_mpb);
            }

            private static float Spring(float x)
            {
                if (x <= 0f) return 0f;
                if (x >= 1f) return 1f;
                // перелёт ~12% и назад
                return 1f + Mathf.Sin(x * Mathf.PI * 1.25f) * (1f - x) * 0.35f - Mathf.Pow(1f - x, 3f);
            }

            private static float TopOf(Cookware cw)
            {
                float y = cw.MouthPoint.y;
                Collider iv = cw.InsideVolume;
                if (iv != null && iv.enabled) y = Mathf.Max(y, iv.bounds.max.y);
                return y;
            }

            public void Destroy() { if (_root != null) Object.Destroy(_root); }
        }

        // ───────────────────────── меши и материалы ─────────────────────────

        private static void EnsureAssets()
        {
            if (_cloudMesh != null) return;
            _cloudMesh = BuildCloud();
            _puffMesh = BuildSphere(1f, 14, 10, 0.37f, 1f);
            _quad = BuildQuad();
            Shader cs = Resources.Load<Shader>("CatCooksBubble/BubbleCloud") ?? Shader.Find("CatCooks/BubbleCloud");
            Shader isd = Resources.Load<Shader>("CatCooksBubble/BubbleIcon") ?? Shader.Find("CatCooks/BubbleIcon");
            if (cs == null) cs = Shader.Find("Universal Render Pipeline/Unlit");
            if (isd == null) isd = Shader.Find("Universal Render Pipeline/Unlit");
            _cloudMat = new Material(cs) { name = "Bubble Cloud (auto)" };
            _iconMat = new Material(isd) { name = "Bubble Icon (auto)" };
            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (_font != null) _labelMat = new Material(_font.material) { name = "Bubble Label (auto)", renderQueue = 3040 };   // поверх облачка
        }

        /// <summary>Пухлое облачко: большой центральный пух + венок пухов по эллипсу, приплюснуто по глубине.</summary>
        private static Mesh BuildCloud()
        {
            var verts = new List<Vector3>(); var norms = new List<Vector3>(); var cols = new List<Color>(); var tris = new List<int>();
            const float depth = 0.6f;
            void Puff(Vector3 c, float r, float phase)
            {
                int start = verts.Count;
                const int lon = 18, lat = 12;
                for (int y = 0; y <= lat; y++)
                {
                    float v = y / (float)lat;
                    float th = v * Mathf.PI;
                    for (int x = 0; x <= lon; x++)
                    {
                        float u = x / (float)lon;
                        float ph = u * Mathf.PI * 2f;
                        Vector3 n = new Vector3(Mathf.Sin(th) * Mathf.Cos(ph), Mathf.Cos(th), Mathf.Sin(th) * Mathf.Sin(ph));
                        Vector3 p = c + new Vector3(n.x * r, n.y * r, n.z * r * depth);
                        verts.Add(p);
                        norms.Add(new Vector3(n.x, n.y, n.z / depth).normalized);
                        cols.Add(new Color(phase, 0f, 0f, 1f));
                    }
                }
                for (int y = 0; y < lat; y++)
                    for (int x = 0; x < lon; x++)
                    {
                        int a = start + y * (lon + 1) + x, b = a + lon + 1;
                        tris.Add(a); tris.Add(a + 1); tris.Add(b);
                        tris.Add(a + 1); tris.Add(b + 1); tris.Add(b);
                    }
            }
            Puff(new Vector3(0f, 0.01f, 0f), 0.17f, 0f);
            const int ring = 8;
            for (int i = 0; i < ring; i++)
            {
                float a = i / (float)ring * Mathf.PI * 2f + 0.2f;
                float r = 0.095f + 0.025f * Mathf.Abs(Mathf.Sin(i * 1.7f));
                Vector3 c = new Vector3(Mathf.Cos(a) * 0.19f, Mathf.Sin(a) * 0.105f + 0.005f, 0f);
                Puff(c, r, (i + 1) / (float)(ring + 1));
            }
            var m = new Mesh { name = "Bubble Cloud (auto)" };
            m.SetVertices(verts); m.SetNormals(norms); m.SetColors(cols); m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            return m;
        }

        private static Mesh BuildSphere(float r, int lon, int lat, float phase, float depth)
        {
            var verts = new List<Vector3>(); var norms = new List<Vector3>(); var cols = new List<Color>(); var tris = new List<int>();
            for (int y = 0; y <= lat; y++)
            {
                float th = y / (float)lat * Mathf.PI;
                for (int x = 0; x <= lon; x++)
                {
                    float ph = x / (float)lon * Mathf.PI * 2f;
                    Vector3 n = new Vector3(Mathf.Sin(th) * Mathf.Cos(ph), Mathf.Cos(th), Mathf.Sin(th) * Mathf.Sin(ph));
                    verts.Add(new Vector3(n.x, n.y, n.z * depth) * r);
                    norms.Add(n); cols.Add(new Color(phase, 0, 0, 1));
                }
            }
            for (int y = 0; y < lat; y++)
                for (int x = 0; x < lon; x++)
                {
                    int a = y * (lon + 1) + x, b = a + lon + 1;
                    tris.Add(a); tris.Add(a + 1); tris.Add(b);
                    tris.Add(a + 1); tris.Add(b + 1); tris.Add(b);
                }
            var m = new Mesh { name = "Bubble Puff (auto)" };
            m.SetVertices(verts); m.SetNormals(norms); m.SetColors(cols); m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            return m;
        }

        private static Mesh BuildQuad()
        {
            var m = new Mesh { name = "Bubble Quad (auto)" };
            m.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f) };
            m.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
            m.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
            m.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            m.RecalculateBounds();
            return m;
        }
    }
}
