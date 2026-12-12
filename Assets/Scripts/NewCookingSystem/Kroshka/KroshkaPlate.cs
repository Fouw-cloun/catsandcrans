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
    /// ПОДАЧА: ЛКМ по тарелке с картошкой в руке или G рядом — ложится надрезом вверх
    ///   и едет с ней (тарелку несут F — картошка не падает). Тарелка её в порции НЕ глотает — картофелина лежит собой
    ///   и помнит ошибки повара (KroshkaPotato).
    /// ЗВЁЗДЫ (среднее по поданным картофелинам), числа — CookRecipeBook.Kroshka:
    ///   1 — «Крошка-картошка» на тарелке;  2 — запечена в окне (не сырая, не уголь);  3 — помыта (без песка);
    ///   4 — надрез аккуратный (не насквозь);  5 — начинка удалась: масла в меру, сыр расплавился.
    ///   Потолки: с песком 2★, сырая 2★, уголь 3★, развалилась 3★, в масле 3★, холодный сыр 4★.
    /// Считает каждый у себя по синхронизированному состоянию картошки. Набрала звёзды — золотой фонтанчик.
    /// v183: кот-едок (CatEater) берёт звёзды тарелки как оценку гарнира; шашлык — своими звёздами (ShashlikPlate), тарелка — среднее.
    /// </summary>
    [RequireComponent(typeof(Cookware))]
    [DisallowMultipleComponent]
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
        private int _lastStars = -1, _lastCount, _count, _firstStars, _secondStars;
        private KroshkaPotato _best;

        public int Stars { get; private set; }
        /// <summary>v183: сколько картофелин лежит на тарелке (не в руке).</summary>
        public int Count => _count;
        public KroshkaPotato Best => _best;
        public NetworkObject Net => _net != null ? _net : (_net = GetComponentInParent<NetworkObject>());
        internal bool InUse { get; set; }

        internal static KroshkaPlate GetOrAdd(Cookware plate)
        {
            KroshkaPlate existing = plate.GetComponent<KroshkaPlate>();
            return existing != null ? existing : plate.gameObject.AddComponent<KroshkaPlate>();
        }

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
                if (r == null || r is ParticleSystemRenderer || r is LineRenderer || !r.enabled || (r.gameObject.hideFlags & HideFlags.DontSave) != 0) continue;
                if (r.name.Contains("(auto)") || (r.transform.parent != null && r.transform.parent.name.Contains("(auto)"))) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            return b;
        }

        internal float Radius()
        {
            Bounds b = PlateBounds();
            return Mathf.Max(0.08f, Mathf.Min(b.extents.x, b.extents.z));
        }

        /// <summary>Центр дна в мире.</summary>
        public Vector3 Center()
        {
            if (_anchor != null) return _anchor.position;
            Bounds b = PlateBounds();
            return new Vector3(b.center.x, b.min.y + b.size.y * 0.3f, b.center.z);
        }

        /// <summary>Оси подачи на тарелке, лежащей на столе.</summary>
        internal Quaternion ServingRotation()
        {
            Vector3 forward = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
            if (forward.sqrMagnitude < 0.01f) forward = Vector3.Cross(transform.right, Vector3.up);
            return Quaternion.LookRotation(forward, Vector3.up);
        }

        internal bool CanServe()
        {
            NetworkObject me = Net;
            InteractableItem carrier = me != null ? me.GetComponent<InteractableItem>() : null;
            return me != null && me.IsSpawned && !InUse && (carrier == null || !carrier.IsHeldNet);
        }

        internal int FreePotatoSlot(KroshkaPotato self)
        {
            NetworkObject me = Net;
            int used = 0;
            foreach (KroshkaPotato k in KroshkaPotato.All)
                if (k != null && k != self && k.PlateNob == me && k.Food != null && !k.Food.IsConsumed && !k.Food.IsHeld && k.ServingSlot >= 0)
                    used |= 1 << k.ServingSlot;
            for (int slot = 0; slot < KR.PotatoesPerServing; slot++)
                if ((used & (1 << slot)) == 0) return slot;
            return -1;
        }

        internal Vector3 PotatoSpot(int slot, Quaternion rotation, float radius) =>
            Center() + rotation * (radius * new Vector3(-0.34f, 0f, slot == 0 ? -0.285f : 0.285f));

        internal Vector3 ShashlikGridSpot(int index, int count, Quaternion rotation, float radius, out float width)
        {
            int rows = (count + 1) / 2;
            float stride = rows > 1 ? radius * 1.03f / (rows - 1) : 0f;
            width = rows > 1 ? Mathf.Min(radius * 0.32f, stride * 0.8f) : radius * 0.32f;
            float x = radius * (count == 1 ? 0.39f : index % 2 == 0 ? 0.21f : 0.57f);
            float z = (index / 2 - (rows - 1) * 0.5f) * stride;
            return Center() + rotation * new Vector3(x, 0f, z);
        }

        /// <summary>Габариты видимых мешей в осях тарелки после запланированного поворота еды.</summary>
        internal static Bounds ServingBounds(Transform root, Quaternion rotation)
        {
            Matrix4x4 basis = Matrix4x4.TRS(Vector3.zero, rotation, root.lossyScale) * root.worldToLocalMatrix;
            Bounds bounds = new Bounds();
            bool any = false;
            foreach (MeshFilter model in root.GetComponentsInChildren<MeshFilter>())
            {
                if (model.sharedMesh == null || !model.TryGetComponent(out MeshRenderer renderer) || !renderer.enabled) continue;
                Bounds mesh = model.sharedMesh.bounds;
                Matrix4x4 matrix = basis * model.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 sign = new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f);
                    Vector3 point = matrix.MultiplyPoint3x4(mesh.center + Vector3.Scale(mesh.extents, sign));
                    if (any) bounds.Encapsulate(point);
                    else { bounds = new Bounds(point, Vector3.zero); any = true; }
                }
            }
            return bounds;
        }

        internal Vector3 Surface(Vector3 point)
        {
            if (_anchor != null) return point;
            Bounds bounds = PlateBounds();
            var ray = new Ray(new Vector3(point.x, bounds.max.y + 0.1f, point.z), Vector3.down);
            float best = float.MaxValue;
            foreach (Collider col in GetComponentsInChildren<Collider>())
            {
                if (!col.enabled || col.isTrigger || !col.Raycast(ray, out RaycastHit hit, bounds.size.y + 0.25f) || hit.distance >= best) continue;
                point.y = hit.point.y;
                best = hit.distance;
            }
            return point;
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
            RefreshRating();
        }

        internal void RefreshRating()
        {
            NetworkObject me = Net;
            _best = null; _count = 0;
            int bestS = -1, sum = 0;
            _firstStars = 0;
            _secondStars = 0;
            if (me != null)
                foreach (KroshkaPotato k in KroshkaPotato.All)
                {
                    if (k == null || k.PlateNob != me || k.Food == null || k.Food.IsConsumed || k.Food.IsHeld || k.Food.IsHeldNet) continue;
                    _count++;
                    int sc = Score(k);
                    sum += sc;
                    if (_count == 1) _firstStars = sc;
                    else if (_count == 2) _secondStars = sc;
                    if (sc > bestS) { bestS = sc; _best = k; }
                }
            int was = Stars;
            Stars = _count > 0 ? Mathf.RoundToInt(sum / (float)_count) : 0;
            if (Stars == _lastStars && _count == _lastCount) return;
            if (Stars > was && Stars > 0)
            {
                Bounds b = PlateBounds();
                CelebrationStars.Burst(new Vector3(b.center.x, b.max.y + 0.05f, b.center.z), 0.5f, CelebrationStars.Gold, 6 + Stars * 4);
            }
            if (_log && _best != null && FishNet.InstanceFinder.IsServerStarted)
            {
                string details = _count == 1 ? Explain(_best) : $"{_firstStars}★ и {_secondStars}★";
                Debug.Log($"[Крошка-картошка] тарелка «{name}»: {_count}/{KR.PotatoesPerServing}, средняя {Stars}★ — {details}", this);
            }
            _lastStars = Stars;
            _lastCount = _count;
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
            Vector3 w = ShashlikPlate.LabelPoint(_cw);
            if ((w - cam.transform.position).sqrMagnitude > 64f) return;
            Vector3 sp = cam.WorldToScreenPoint(w);
            if (sp.z <= 0f) return;
            if (s_style == null) s_style = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.MiddleCenter, fontSize = 13, wordWrap = false, richText = true };
            string text;
            if (_count > 1)
                text = $"Крошка-картошка {_count}/{KR.PotatoesPerServing} · {_firstStars}★ и {_secondStars}★   {new string('★', Stars)}{new string('☆', 5 - Stars)}";
            else if (_best == null || !_best.IsDone)
                text = $"Картошка {_count}/{KR.PotatoesPerServing} · не дофарширована — масло → размять ×3 → тёртый сыр";
            else
            {
                FoodState st = _best.Food.State;
                string bake = st == FoodState.Undercooked ? "<color=#FF8A6A>сырая</color>"
                            : st == FoodState.Burnt || st == FoodState.Overcooked ? "<color=#FF8A6A>уголь</color>"
                            : Mark(true) + " запечена";
                text = $"Крошка-картошка {_count}/{KR.PotatoesPerServing} · {bake} · помыта {Mark(Washed(_best))} · надрез {Mark(NeatCut(_best))}" +
                       $" · масло {Mark((_best.Flags & KroshkaPotato.FlagOily) == 0)} · сыр плавленый {Mark((_best.Flags & KroshkaPotato.FlagCold) == 0)}" +
                       $"   {new string('★', Stars)}{new string('☆', 5 - Stars)}";
            }
            Vector2 size = s_style.CalcSize(new GUIContent(text));
            ShashlikPlate shashlik = _cw.GetComponent<ShashlikPlate>();
            float offset = shashlik != null && shashlik.ShowsRating ? size.y + 8f : 0f;
            GUI.Box(new Rect(sp.x - size.x * 0.5f - 4f, Screen.height - sp.y - size.y - offset, size.x + 8f, size.y + 4f), text, s_style);
        }

        private static string Mark(bool ok) => ok ? "<color=#7CFC6A>✔</color>" : "<color=#FF8A6A>✖</color>";
    }
}
