using System.Collections.Generic;
using FishNet;
using UnityEngine;
using SH = CatCooks.Food.CookRecipeBook.Shashlik;

namespace CatCooks.Food
{
    /// <summary>
    /// v171: ТАРЕЛКА ШАШЛЫКА — подача и звёзды. Вешается сама на каждую тарелку (Cookware, в названии «тарел» / plate).
    /// На тарелку шашлык попадает с шампура: ЛКМ жареным шампуром по тарелке — 3 куска мяса и кольца лука падают собой.
    ///
    /// Звёзды (1–5):
    ///   1 — шашлык на тарелке (жареное мясо);
    ///   2 — прожарен: внутри 72–90 °C (не недожарен и не пересушен);
    ///   3 — корочка: все 4 стороны золотые (не бледные, не тёмные);
    ///   4 — промаринован («Шашлык маринованный»; рано снятый из маринада — нет, перемаринованный — максимум 2★);
    ///   5 — с луком: кольца лука на тарелке (жареные, не угли).
    /// Угли — максимум 1★. Подсказка над тарелкой (видно с 8 м). Каждый игрок считает сам по кускам (они синхронизированы).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ShashlikPlate : MonoBehaviour
    {
        [SerializeField] private bool _hud = true;
        [SerializeField] private bool _log = true;

        private Cookware _cw;
        private float _at;
        private int _meat, _onion, _lastStars = -1;
        private bool _done, _gold, _marinated, _over, _coal, _under;
        private float _coreAvg;
        public int Stars { get; private set; }
        public int Meat => _meat;
        public int Onion => _onion;

        private static ProductDef _neck, _inMar, _mar, _overP, _onionRaw, _onionMar;
        private static float _resolveAt;
        private static readonly Collider[] _buf = new Collider[64];
        private readonly HashSet<FoodPiece> _seen = new HashSet<FoodPiece>();

        private void Awake() => _cw = GetComponent<Cookware>();

        /// <summary>Эта тара — тарелка (по названию тары или объекта).</summary>
        public static bool IsPlate(Cookware cw)
        {
            if (cw == null) return false;
            if (cw.GetComponent<ShashlikPlate>() != null) return true;
            string t = cw.Def != null && cw.Def.Title != null ? cw.Def.Title.ToLowerInvariant() : "";
            string n = cw.name.ToLowerInvariant();
            return t.Contains("тарел") || t.Contains("plate") || t.Contains("блюд") || n.Contains("тарел") || n.Contains("plate") || n.Contains("tarel");
        }

        /// <summary>Габарит тарелки по видимым мешам (мир).</summary>
        public static Bounds PlateBounds(Cookware cw)
        {
            Bounds b = new Bounds(cw.transform.position, Vector3.zero);
            bool any = false;
            foreach (Renderer r in cw.GetComponentsInChildren<Renderer>())
            {
                if (r == null || r is ParticleSystemRenderer || !r.enabled || (r.gameObject.hideFlags & HideFlags.DontSave) != 0) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            if (!any) b = new Bounds(cw.MouthPoint, Vector3.one * 0.3f);
            return b;
        }

        private static void Resolve()
        {
            if (_neck != null && _inMar != null && _mar != null && _overP != null && _onionRaw != null && _onionMar != null) return;
            if (Time.unscaledTime < _resolveAt) return;
            _resolveAt = Time.unscaledTime + 3f;
            FoodDatabase db = FoodDatabase.Instance;
            if (db == null) return;
            if (_neck == null) _neck = MacaronTitles.Find(db, SH.Neck);
            if (_inMar == null) _inMar = MacaronTitles.Find(db, SH.InMarinade);
            if (_mar == null) _mar = MacaronTitles.Find(db, SH.Marinated);
            if (_overP == null) _overP = MacaronTitles.Find(db, SH.Over);
            if (_onionRaw == null) _onionRaw = MacaronTitles.Find(db, SH.Onion);
            if (_onionMar == null) _onionMar = MacaronTitles.Find(db, SH.OnionMarinated);
        }

        private static bool Is(ProductDef d, ushort id) => d != null && d.Id == id;
        private static bool IsMeatId(ushort id) => Is(_neck, id) || Is(_inMar, id) || Is(_mar, id) || Is(_overP, id);
        private static bool IsOnionId(ushort id) => Is(_onionRaw, id) || Is(_onionMar, id);
        private static bool Grilled(FoodState s) => s == FoodState.Fried || s == FoodState.Undercooked || s == FoodState.Overcooked || s == FoodState.Burnt;

        private void Update()
        {
            if (_cw == null || Time.time < _at) return;
            _at = Time.time + 0.3f;
            Resolve();
            _meat = 0; _onion = 0; _done = true; _gold = true; _marinated = true; _over = false; _coal = false; _under = false;
            float coreSum = 0f; int coreN = 0;
            Bounds pb = PlateBounds(_cw);
            Vector3 c = new Vector3(pb.center.x, pb.max.y + 0.15f, pb.center.z);
            Vector3 half = new Vector3(Mathf.Max(0.1f, pb.extents.x) + 0.05f, Mathf.Max(0.25f, pb.extents.y + 0.25f), Mathf.Max(0.1f, pb.extents.z) + 0.05f);
            int n = Physics.OverlapBoxNonAlloc(c, half, _buf, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
            _seen.Clear();
            for (int i = 0; i < n; i++)
            {
                FoodPiece fp = _buf[i] != null ? _buf[i].GetComponentInParent<FoodPiece>() : null;
                if (fp == null || fp.IsConsumed || fp.IsHeld || !_seen.Add(fp)) continue;
                if (!Grilled(fp.State)) continue;
                ushort id = fp.ProductId;
                if (IsMeatId(id)) Count(id, fp.State, fp.Count, fp.Cook, fp.FormScore, ref coreSum, ref coreN);
                else if (IsOnionId(id)) { if (fp.State != FoodState.Burnt) _onion += Mathf.Max(1, fp.Count); }
            }
            // тарелка проглотила куски (если она «съедает») — по содержимому
            for (int i = 0; i < _cw.ViewCount; i++)
            {
                BagView v = _cw.GetView(i);
                if (v.Count <= 0 || !Grilled(v.State)) continue;
                if (IsMeatId(v.Product)) Count(v.Product, v.State, v.Count, 0, 255, ref coreSum, ref coreN);
                else if (IsOnionId(v.Product) && v.State != FoodState.Burnt) _onion += v.Count;
            }
            _coreAvg = coreN > 0 ? coreSum / coreN : 0f;
            int s = 0;
            if (_meat > 0)
            {
                s = 1;
                if (!_coal)
                {
                    if (_done) s++;
                    if (_gold) s++;
                    if (_marinated && !_over) s++;
                    if (_onion > 0) s++;
                    if (_over) s = Mathf.Min(s, 2);
                }
            }
            Stars = s;
            if (s != _lastStars)
            {
                if (_log && s > 0 && InstanceFinder.IsServerStarted)
                    Debug.Log($"[Шашлык] «{name}»: {s}★ — мяса {_meat}, лука {_onion}, " + (_coal ? "УГЛИ" : _done ? "прожарен" : _under ? "недожарен" : "пережарен") +
                              (_gold ? ", корочка золотая" : ", корочка не та") + (_over ? ", перемаринован" : _marinated ? ", маринованный" : ", без маринада"), this);
                _lastStars = s;
            }
        }

        private void Count(ushort id, FoodState st, int count, byte cook, byte form, ref float coreSum, ref int coreN)
        {
            _meat += Mathf.Max(1, count);
            if (st == FoodState.Burnt) _coal = true;
            if (st != FoodState.Fried) _done = false;
            if (st == FoodState.Undercooked) _under = true;
            if (form != 255 && form < 80) _gold = false;
            if (!Is(_mar, id)) _marinated = false;
            if (Is(_overP, id)) _over = true;
            if (cook > 0) { coreSum += cook; coreN++; }
        }

        // ───────────────────────── сама вешается на тарелки ─────────────────────────

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            var go = new GameObject("Shashlik Plates (auto)") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(go);
            go.AddComponent<Attacher>();
        }

        private sealed class Attacher : MonoBehaviour
        {
            private float _next;
            private void Update()
            {
                if (Time.unscaledTime < _next) return;
                _next = Time.unscaledTime + 1.5f;
                if (!InstanceFinder.IsClientStarted && !InstanceFinder.IsServerStarted) return;
                for (int i = 0; i < Cookware.All.Count; i++)
                {
                    Cookware c = Cookware.All[i];
                    if (c == null || c.GetComponent<ShashlikPlate>() != null || !IsPlate(c)) continue;
                    c.gameObject.AddComponent<ShashlikPlate>();
                }
            }
        }

        // ───────────────────────── подсказка ─────────────────────────

        private static GUIStyle _style;

        private void OnGUI()
        {
            if (!_hud || Event.current.type != EventType.Repaint || _cw == null || _meat == 0) return;
            Camera cam = Camera.main;
            if (cam == null) return;
            Bounds pb = PlateBounds(_cw);
            Vector3 w = new Vector3(pb.center.x, pb.max.y + 0.6f, pb.center.z);
            if ((w - cam.transform.position).sqrMagnitude > 64f) return;
            Vector3 sp = cam.WorldToScreenPoint(w);
            if (sp.z <= 0f) return;
            if (_style == null) _style = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.MiddleCenter, fontSize = 13, wordWrap = false, richText = true };
            string doneTxt = _coal ? "<color=#FF8A6A>угли</color>" : _done ? Mark(true) + " прожарен" : _under ? "<color=#FFD36A>недожарен</color>" : "<color=#FF8A6A>пережарен</color>";
            string text = $"Шашлык {_meat} кус. · {doneTxt}" + (_coreAvg > 0f ? $" ({_coreAvg:0} °C)" : "") + $" · корочка {Mark(_gold && !_coal)}" +
                          $" · маринад {(_over ? "<color=#FF8A6A>перемаринован</color>" : Mark(_marinated))} · лук {Mark(_onion > 0)}" +
                          (Stars > 0 ? "   " + new string('★', Stars) + new string('☆', 5 - Stars) : "");
            Vector2 size = _style.CalcSize(new GUIContent(text));
            GUI.Box(new Rect(sp.x - size.x * 0.5f - 4f, Screen.height - sp.y - size.y, size.x + 8f, size.y + 4f), text, _style);
        }

        private static string Mark(bool ok) => ok ? "<color=#7CFC6A>✔</color>" : "—";
    }
}
