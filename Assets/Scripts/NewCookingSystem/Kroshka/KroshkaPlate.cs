using System.Collections.Generic;
using FishNet.Object;
using UnityEngine;
using KR = CatCooks.Food.CookRecipeBook.Kroshka;

namespace CatCooks.Food
{
    /// <summary>
    /// ТАРЕЛКА КРОШКИ-КАРТОШКИ — подача и звёзды. Вешается на тарелку (Cookware), меню Крошка-картошка → 5.
    /// С Cutlet / Dessert / Gnocchi Plate уживается: подсказка — только когда на тарелке крошка-картошка.
    ///
    /// ПОДАЧА: готовую «Крошку-картошку» отпустить (G) возле тарелки — ложится НА тарелку надрезом вверх
    ///   и едет с ней (тарелку несут F — картошка не падает). Тарелка её в порции НЕ глотает — картофелина лежит собой
    ///   и помнит ошибки повара (KroshkaPotato).
    /// ЗВЁЗДЫ (лучшая картофелина на тарелке), числа — CookRecipeBook.Kroshka:
    ///   1 — «Крошка-картошка» на тарелке;  2 — запечена в окне (не сырая, не уголь);  3 — помыта (без песка);
    ///   4 — надрез аккуратный (не насквозь);  5 — начинка удалась: масла в меру, сыр расплавился.
    ///   Потолки: с песком 2★, сырая 2★, уголь 3★, развалилась 3★, в масле 3★, холодный сыр 4★.
    /// Считает каждый у себя по синхронизированному состоянию картошки. Набрала звёзды — золотой фонтанчик.
    /// Позже тарелка шашлыка возьмёт эти звёзды как гарнир.
    /// </summary>
    [RequireComponent(typeof(Cookware))]
    public sealed class KroshkaPlate : MonoBehaviour
    {
        public static readonly List<KroshkaPlate> All = new List<KroshkaPlate>();

        [Tooltip("Центр на дне тарелки (пусто — FoodAnchor / DessertAnchor или по габариту)")]
        [SerializeField] private Transform _anchor;
        [SerializeField] private bool _hud = true;
        [SerializeField] private bool _log = true;

        private Cookware _cw;
        private NetworkObject _net;
        private float _at;
        private int _lastStars = -1, _count;
        private KroshkaPotato _best;

        public int Stars { get; private set; }
        public KroshkaPotato Best => _best;
        public NetworkObject Net => _net != null ? _net : (_net = GetComponentInParent<NetworkObject>());

        private void Awake()
        {
            _cw = GetComponent<Cookware>();
            _net = GetComponentInParent<NetworkObject>();
            if (_anchor == null) _anchor = transform.Find("FoodAnchor");
            if (_anchor == null) _anchor = transform.Find("DessertAnchor");
        }

        private void OnEnable() { if (!All.Contains(this)) All.Add(this); }
        private void OnDisable() { All.Remove(this); }

#if UNITY_EDITOR
        public void EditorSetup(Transform anchor) { _anchor = anchor; }
#endif

        // ───────────────────────── место на тарелке ─────────────────────────

        public Bounds PlateBounds()
        {
            Bounds b = new Bounds(transform.position, Vector3.zero);
            bool any = false;
            foreach (Renderer r in GetComponentsInChildren<Renderer>())
            {
                if (r == null || r is ParticleSystemRenderer || (r.gameObject.hideFlags & HideFlags.DontSave) != 0) continue;
                if (r.name.Contains("(auto)") || (r.transform.parent != null && r.transform.parent.name.Contains("(auto)"))) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            return b;
        }

        private float Radius()
        {
            Bounds b = PlateBounds();
            return Mathf.Max(0.08f, Mathf.Max(b.extents.x, b.extents.z));
        }

        /// <summary>Центр дна в мире.</summary>
        public Vector3 Center()
        {
            if (_anchor != null) return _anchor.position;
            Bounds b = PlateBounds();
            return new Vector3(b.center.x, b.min.y + b.size.y * 0.3f, b.center.z);
        }

        /// <summary>Сервер: свободное место (центр, потом по кругу) — не на другую картошку.</summary>
        public Vector3 FreeSpot(KroshkaPotato self)
        {
            Vector3 c = Center();
            float r = Radius() * 0.42f;
            Vector3 right = transform.right, fwd = transform.forward;
            right.y = 0f; fwd.y = 0f;
            right = right.sqrMagnitude > 1e-4f ? right.normalized : Vector3.right;
            fwd = fwd.sqrMagnitude > 1e-4f ? fwd.normalized : Vector3.forward;
            Vector3[] spots = { c, c + right * r, c - right * r, c + fwd * r, c - fwd * r };
            NetworkObject me = Net;
            foreach (Vector3 s in spots)
            {
                bool busy = false;
                foreach (KroshkaPotato k in KroshkaPotato.All)
                {
                    if (k == null || k == self || k.PlateNob != me) continue;
                    Vector3 d = k.transform.position - s; d.y = 0f;
                    if (d.sqrMagnitude < r * r * 0.5f) { busy = true; break; }
                }
                if (!busy) return s;
            }
            return c;
        }

        /// <summary>Тарелка рядом с точкой (по горизонтали в радиусе тарелки + reach, не выше глаз).</summary>
        public static KroshkaPlate Near(Vector3 point, float reach, float maxY)
        {
            KroshkaPlate best = null;
            float bd = float.MaxValue;
            foreach (KroshkaPlate p in All)
            {
                if (p == null || !p.isActiveAndEnabled) continue;
                InteractableItem it = p.GetComponentInParent<InteractableItem>();
                if (it != null && it.IsHeldNet) continue;                        // тарелка в чьей-то руке — не сюда
                Vector3 c = p.Center();
                if (c.y > maxY || c.y < point.y - 2.2f) continue;
                Vector3 d = c - point; d.y = 0f;
                float lim = p.Radius() + reach;
                if (d.sqrMagnitude > lim * lim || d.sqrMagnitude >= bd) continue;
                bd = d.sqrMagnitude; best = p;
            }
            return best;
        }

        // ───────────────────────── звёзды ─────────────────────────

        private void Update()
        {
            if (Time.time < _at) return;
            _at = Time.time + 0.3f;
            NetworkObject me = Net;
            _best = null; _count = 0;
            int bestS = -1;
            if (me != null)
                foreach (KroshkaPotato k in KroshkaPotato.All)
                {
                    if (k == null || k.PlateNob != me || k.Food == null || k.Food.IsConsumed || k.Food.IsHeld) continue;
                    _count++;
                    int sc = Score(k);
                    if (sc > bestS) { bestS = sc; _best = k; }
                }
            int was = Stars;
            Stars = _best != null ? Score(_best) : 0;
            if (Stars == _lastStars) return;
            if (Stars > was && Stars > 0)
            {
                Bounds b = PlateBounds();
                CelebrationStars.Burst(new Vector3(b.center.x, b.max.y + 0.05f, b.center.z), 0.5f, CelebrationStars.Gold, 6 + Stars * 4);
            }
            if (_log && _best != null && FishNet.InstanceFinder.IsServerStarted)
                Debug.Log($"[Крошка-картошка] тарелка «{name}»: {Stars}★ — {Explain(_best)}", this);
            _lastStars = Stars;
        }

        public static bool BakedOk(KroshkaPotato k) => k.Food != null && k.Food.State == FoodState.Baked;
        public static bool Washed(KroshkaPotato k) => k.Food != null && k.Food.Clean >= KR.CleanOk;
        public static bool NeatCut(KroshkaPotato k) => !k.IsBroken;
        public static bool GoodFill(KroshkaPotato k) => (k.Flags & (KroshkaPotato.FlagOily | KroshkaPotato.FlagCold)) == 0;

        /// <summary>Звёзды одной картофелины на тарелке (0 — не готова).</summary>
        public static int Score(KroshkaPotato k)
        {
            if (k == null || !k.IsDone || k.Food == null) return 0;
            int s = 1;
            if (BakedOk(k)) s++;
            if (Washed(k)) s++;
            if (NeatCut(k)) s++;
            if (GoodFill(k)) s++;
            int cap = 5;
            FoodState st = k.Food.State;
            if (!Washed(k)) cap = Mathf.Min(cap, KR.CapSandy);
            if (st == FoodState.Undercooked) cap = Mathf.Min(cap, KR.CapRaw);
            if (st == FoodState.Burnt || st == FoodState.Overcooked) cap = Mathf.Min(cap, KR.CapCoal);
            if (k.IsBroken) cap = Mathf.Min(cap, KR.CapBroken);
            if ((k.Flags & KroshkaPotato.FlagOily) != 0) cap = Mathf.Min(cap, KR.CapOily);
            if ((k.Flags & KroshkaPotato.FlagCold) != 0) cap = Mathf.Min(cap, KR.CapCold);
            return Mathf.Clamp(Mathf.Min(s, cap), 1, 5);
        }

        private static string Explain(KroshkaPotato k)
        {
            var e = new List<string>();
            FoodState st = k.Food != null ? k.Food.State : FoodState.Raw;
            if (st == FoodState.Undercooked) e.Add(KR.RawInside);
            if (st == FoodState.Burnt || st == FoodState.Overcooked) e.Add(KR.Coal);
            if (!Washed(k)) e.Add(KR.Sandy);
            if (k.IsBroken) e.Add(KR.Broken);
            if ((k.Flags & KroshkaPotato.FlagOily) != 0) e.Add(KR.Oily);
            if ((k.Flags & KroshkaPotato.FlagCold) != 0) e.Add(KR.ColdCheese);
            return e.Count == 0 ? "без ошибок" : string.Join(", ", e);
        }

        // ───────────────────────── подсказка над тарелкой ─────────────────────────

        private static GUIStyle s_style;

        private void OnGUI()
        {
            if (!_hud || Event.current.type != EventType.Repaint || _count == 0) return;
            Camera cam = Camera.main;
            if (cam == null) return;
            Bounds pb = PlateBounds();
            Vector3 w = new Vector3(pb.center.x, pb.max.y + 0.75f, pb.center.z);
            if ((w - cam.transform.position).sqrMagnitude > 64f) return;
            Vector3 sp = cam.WorldToScreenPoint(w);
            if (sp.z <= 0f) return;
            if (s_style == null) s_style = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.MiddleCenter, fontSize = 13, wordWrap = false, richText = true };
            string text;
            if (_best == null || !_best.IsDone)
                text = "Картошка не дофарширована — мастерком: масло → размять ×3 → тёртый сыр";
            else
            {
                FoodState st = _best.Food.State;
                string bake = st == FoodState.Undercooked ? "<color=#FF8A6A>сырая</color>"
                            : st == FoodState.Burnt || st == FoodState.Overcooked ? "<color=#FF8A6A>уголь</color>"
                            : Mark(true) + " запечена";
                text = $"Крошка-картошка · {bake} · помыта {Mark(Washed(_best))} · надрез {Mark(NeatCut(_best))}" +
                       $" · масло {Mark((_best.Flags & KroshkaPotato.FlagOily) == 0)} · сыр плавленый {Mark((_best.Flags & KroshkaPotato.FlagCold) == 0)}" +
                       $"   {new string('★', Stars)}{new string('☆', 5 - Stars)}";
            }
            Vector2 size = s_style.CalcSize(new GUIContent(text));
            GUI.Box(new Rect(sp.x - size.x * 0.5f - 4f, Screen.height - sp.y - size.y, size.x + 8f, size.y + 4f), text, s_style);
        }

        private static string Mark(bool ok) => ok ? "<color=#7CFC6A>✔</color>" : "<color=#FF8A6A>✖</color>";
    }
}
