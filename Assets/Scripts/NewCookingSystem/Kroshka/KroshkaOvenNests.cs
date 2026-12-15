using System.Collections.Generic;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// v178–v179: ГНЁЗДА ИЗ ПЕНОФОЛА НА РЕШЁТКЕ ДУХОВКИ-БОЧКИ (крошка-картошка, шаг 3).
    ///
    ///   • Решётка духовки ЛОГИЧЕСКИ поделена на 2–3 места (меню CatCooks → Крошка-картошка → 3).
    ///   • Пенофол в руке, ЛКМ держать ~1.5 с на месте решётки → ГНЕЗДО-ЛОДОЧКА из пенофола (открытое).
    ///     Целые картофелины, брошенные в открытое гнездо, сами встают на места рядами. F по картофелине — забрать.
    ///   • ЛКМ пенофолом по открытому гнезду → ЗАКРЫТО: пенофол облепляет картошку сверху (v179: сетка по буграм картошин).
    ///     ЛКМ по закрытому → открыть (v179). ПКМ: закрытое → открыть; открытое → снять гнездо.
    ///   • Духовка печёт всё внутри сама (процесс «Запекать», от 120 °C). В закрытом гнезде — по рецепту (~1 игровой час).
    ///     Целая картошка НЕ под закрытым пенофолом печётся в (1 + No Foil Extra) раз быстрее — легко уходит в уголь.
    ///   • v179: ШКАЛА ЗАПЕКАНИЯ гнезда (взгляд на гнездо): сырая → почти → ГОТОВА (зелёное) → передержка → уголь.
    ///     Считает сервер по каждой картофелине в гнезде (то же время, что духовка), в сеть — байт на гнездо.
    ///   • v181: закрытое гнездо открывается и ПУСТОЙ РУКОЙ — F по пенофолу (рулон брать не надо).
    ///   • v181: давление духовки — гнездо под пенофолом не даёт, открытое гнездо = ОДНА вещь (а не каждая картофелина:
    ///     12 картошин рвали крышку за ~20 с — духовка «сама открывалась»).
    /// ═══ ОБЪЕКТ ═══ дочерний у духовки «Гнёзда крошки-картошки»: NetworkObject + этот компонент; места — его дети (пустышки).
    /// </summary>
    public sealed class KroshkaOvenNests : InteractableItem, IAimedInteract
    {
        public static readonly List<KroshkaOvenNests> All = new List<KroshkaOvenNests>();

        /// <summary>Состояние места на решётке.</summary>
        public const int None = 0, Open = 1, Closed = 2;
        /// <summary>Шкала запекания: столько «идеалов» (BakeSeconds) помещается в полную шкалу.</summary>
        public const float GaugeSpan = 1.6f;

        [Header("Места на решётке (меню ставит само)")]
        [SerializeField] private Transform[] _zones = new Transform[0];
        [Tooltip("Размер места, м: X — ширина, Y — высота над решёткой (запас), Z — глубина")]
        [SerializeField] private Vector3[] _sizes = new Vector3[0];
        [Tooltip("Полость духовки (Box Collider, Is Trigger) — что в ней, то в духовке")]
        [SerializeField] private Collider _chamber;
        [Tooltip("Материал пенофола (серебро)")]
        [SerializeField] private Material _foilMat;

        [Header("Места под картошку")]
        [SerializeField] private float _cellAcross = 0.44f, _cellAlong = 0.68f;

        [Header("Без пенофола")]
        [Tooltip("Целая картошка не под закрытым пенофолом получает столько ДОПОЛНИТЕЛЬНОЙ работы «Запекать» (1.5 — в 2.5 раза быстрее)")]
        [SerializeField] private float _noFoilExtra = 1.5f;
        [Tooltip("С какой температуры духовка печёт продукты (как Bake Food From C у духовки)")]
        [SerializeField] private float _bakeFromC = 120f;

        [SerializeField] private float _tick = 0.2f;
        [SerializeField] private bool _log = true;

        private readonly SyncVar<byte> _state = new SyncVar<byte>(0);         // 2 бита на место
        private readonly SyncVar<uint> _counts = new SyncVar<uint>(0);       // 4 бита на место
        private readonly SyncVar<uint> _gauge = new SyncVar<uint>(0);        // 8 бит на место: время / (BakeSeconds × GaugeSpan)

        private BakeOven _oven;
        private FoodPiece[][] _slots;
        private GameObject[] _boats, _covers;
        private float[] _coverAgain;
        private readonly Dictionary<FoodPiece, float> _lift = new Dictionary<FoodPiece, float>();
        private readonly Dictionary<FoodPiece, float> _bakeT = new Dictionary<FoodPiece, float>();
        private readonly HashSet<FoodPiece> _seen = new HashSet<FoodPiece>();
        private readonly Collider[] _hits = new Collider[96];
        private float _nextTick, _lastTick;

        private int _hudZone = -1;
        private float _hudAt, _hudUntil;
        private static GUIStyle _style;

        public int ZoneCount => _zones != null ? _zones.Length : 0;
        public int StateOf(int i) => i >= 0 && i < 4 ? (_state.Value >> (i * 2)) & 3 : None;
        public int CountIn(int i) => i >= 0 && i < 8 ? (int)((_counts.Value >> (i * 4)) & 15u) : 0;
        /// <summary>Шкала запекания гнезда 0..1 (1 = GaugeSpan идеалов). Идеал — 1 / GaugeSpan.</summary>
        public float Gauge01(int i) => i >= 0 && i < 4 ? ((_gauge.Value >> (i * 8)) & 255u) / 255f : 0f;
        public BakeOven Oven => _oven;

        protected override void Awake()
        {
            base.Awake();
            _canPickup = false;                                                  // гнёзда в руку не берут — F открывает пенофол
            _oven = GetComponentInParent<BakeOven>();
            int n = ZoneCount;
            _boats = new GameObject[n];
            _covers = new GameObject[n];
            _coverAgain = new float[n];
            BuildSlots();
        }

        private void OnEnable() { if (!All.Contains(this)) All.Add(this); }
        private void OnDisable() { ReleaseVegetables(); All.Remove(this); }

        public override void OnStartNetwork()
        {
            base.OnStartNetwork();
            _state.OnChange += OnState;
            ApplyLook(false);
        }

        public override void OnStopNetwork()
        {
            ReleaseVegetables();
            base.OnStopNetwork();
            if(ramekin)Destroy(ramekin);
            for(int i=0;i<4;i++){vegSeen[i]=0;vegSeconds[i]=0;if(vegRoots[i])Destroy(vegRoots[i]);drawnBath[i]=0;if(bathViews[i])Destroy(bathViews[i]);}
            _state.OnChange -= OnState;
        }

        private void OnState(byte prev, byte next, bool asServer)
        {
            if (asServer && base.IsClientInitialized) return;                  // хост — один раз
            ApplyLook(true);
        }

        private void SetState(int i, int st)
        {
            int v = _state.Value & ~(3 << (i * 2));
            v |= (st & 3) << (i * 2);
            _state.Value = (byte)v;
            ApplyLook(true);
        }

        // ───────────────────────── вид гнёзд (у всех) ─────────────────────────

        private void ApplyLook(bool changed)
        {
            for (int i = 0; i < ZoneCount; i++)
            {
                if (_zones[i] == null) continue;
                int st = StateOf(i);
                if (st >= Open && _boats[i] == null) _boats[i] = MakeFoil(i, false);
                if (_boats[i] != null && _boats[i].activeSelf != (st >= Open)) _boats[i].SetActive(st >= Open);
                if (st >= Closed)
                {
                    // пенофол облепляет то, что сейчас лежит в гнезде; ещё раз через 0.7 с — картошка у клиентов могла доехать
                    if (_covers[i] == null || changed) RebuildCover(i);
                    _coverAgain[i] = Time.time + 0.7f;
                }
                if (_covers[i] != null && _covers[i].activeSelf != (st >= Closed)) _covers[i].SetActive(st >= Closed);
            }
        }

        private void RebuildCover(int i)
        {
            if (_covers[i] != null) Destroy(_covers[i]);
            _covers[i] = MakeFoil(i, true);
        }

        /// <summary>
        /// Лист пенофола сеткой: лодочка — плоское дно и мятые бортики; крышка — облепляет бугры картошин
        /// (по габаритам моделей в гнезде) + складки, края опущены до решётки. Коллайдер — только у крышки.
        /// </summary>
        private GameObject MakeFoil(int i, bool cover)
        {
            Vector3 s = Size(i);
            Transform z = _zones[i];
            var root = new GameObject(cover ? "Пенофол сверху" : "Гнездо из пенофола (лодочка)");
            root.layer = gameObject.layer;
            root.transform.SetParent(z, false);
            const int nx = 28, nz = 28;
            float m = cover ? 0.07f : 0.05f;
            float w = s.x + m * 2f, d = s.z + m * 2f;
            var hgt = new float[nx + 1, nz + 1];

            // бугры картошин (крышка)
            var bumps = new List<Vector4>();                                     // x, z — центр; y — верх; w — радиус по X (по Z — в bz)
            var bz = new List<float>();
            if (cover)
            {
                Vector3 c = z.TransformPoint(new Vector3(0f, 0.4f, 0f));
                int n = Physics.OverlapBoxNonAlloc(c, new Vector3(s.x * 0.5f + 0.1f, 0.6f, s.z * 0.5f + 0.1f), _hits, z.rotation, ~0, QueryTriggerInteraction.Ignore);
                _seen.Clear();
                for (int h = 0; h < n; h++)
                {
                    FoodPiece p = _hits[h] != null ? _hits[h].GetComponentInParent<FoodPiece>() : null;
                    if (p == null || !_seen.Add(p) || p.IsHeld) continue;
                    LocalBox(p, z, out Vector3 lc, out Vector3 le);
                    bumps.Add(new Vector4(lc.x, lc.z, lc.y + le.y, le.x + 0.03f));
                    bz.Add(le.z + 0.03f);
                }
            }

            for (int ix = 0; ix <= nx; ix++)
                for (int iz = 0; iz <= nz; iz++)
                {
                    float x = -w * 0.5f + w * ix / nx, zz = -d * 0.5f + d * iz / nz;
                    float edge = Mathf.Min(Mathf.Min(x + w * 0.5f, w * 0.5f - x), Mathf.Min(zz + d * 0.5f, d * 0.5f - zz));
                    float wr = Wrinkle(x, zz, i);
                    float y;
                    if (!cover)
                    {
                        // лодочка: дно у решётки, у краёв — бортик ~11 см, загнут наружу и помят
                        float k = Mathf.Clamp01(1f - edge / 0.09f);
                        y = 0.004f + k * k * 0.11f + wr * (0.3f + k);
                    }
                    else
                    {
                        float top = 0.07f;                                       // пусто — плоский лист
                        for (int b = 0; b < bumps.Count; b++)
                        {
                            float u = (x - bumps[b].x) / bumps[b].w, v = (zz - bumps[b].y) / bz[b];
                            float r2 = u * u + v * v;
                            if (r2 >= 1f) continue;
                            float t = bumps[b].z * Mathf.Pow(1f - r2, 0.35f);
                            if (t > top) top = t;
                        }
                        float k = Mathf.Clamp01(edge / 0.1f);                     // края опущены до решётки
                        y = Mathf.Lerp(0.01f, top + 0.035f, Mathf.SmoothStep(0f, 1f, k)) + wr;
                    }
                    hgt[ix, iz] = y;
                }
            if (cover) Smooth(hgt, nx, nz);

            var v3 = new Vector3[(nx + 1) * (nz + 1)];
            var uv = new Vector2[v3.Length];
            float maxY = 0f;
            for (int ix = 0; ix <= nx; ix++)
                for (int iz = 0; iz <= nz; iz++)
                {
                    int k = ix * (nz + 1) + iz;
                    v3[k] = new Vector3(-w * 0.5f + w * ix / nx, hgt[ix, iz], -d * 0.5f + d * iz / nz);
                    uv[k] = new Vector2(ix / (float)nx, iz / (float)nz);
                    if (hgt[ix, iz] > maxY) maxY = hgt[ix, iz];
                }
            var tri = new int[nx * nz * 6];
            int t0 = 0;
            for (int ix = 0; ix < nx; ix++)
                for (int iz = 0; iz < nz; iz++)
                {
                    int a = ix * (nz + 1) + iz, b = a + nz + 1;
                    tri[t0++] = a; tri[t0++] = a + 1; tri[t0++] = b;
                    tri[t0++] = b; tri[t0++] = a + 1; tri[t0++] = b + 1;
                }
            var mesh = new Mesh { name = cover ? "Penofol_Cover" : "Penofol_Boat" };
            mesh.vertices = v3; mesh.uv = uv; mesh.triangles = tri;
            mesh.RecalculateNormals(); mesh.RecalculateBounds();

            root.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer mr = root.AddComponent<MeshRenderer>();
            if (_foilMat != null) mr.sharedMaterial = _foilMat;
            if (cover)
            {
                int inter = LayerMask.NameToLayer("Interactable");               // v181: F пустой рукой — по пенофолу
                if (inter >= 0) root.layer = inter;
                var box = root.AddComponent<BoxCollider>();
                box.center = new Vector3(0f, maxY * 0.5f, 0f);
                box.size = new Vector3(w, maxY + 0.02f, d);
            }
            return root;
        }

        /// <summary>Мятость листа: сумма синусов (у всех одинаковая — от номера места).</summary>
        private static float Wrinkle(float x, float z, int seed)
        {
            float s = seed * 1.7f;
            return 0.006f * Mathf.Sin(x * 23f + s) * Mathf.Sin(z * 19f - s) + 0.004f * Mathf.Sin((x + z) * 41f + s * 2f) + 0.003f * Mathf.Sin(x * 67f - z * 53f);
        }

        private static void Smooth(float[,] h, int nx, int nz)
        {
            var c = (float[,])h.Clone();
            for (int ix = 1; ix < nx; ix++)
                for (int iz = 1; iz < nz; iz++)
                {
                    float avg = (c[ix - 1, iz] + c[ix + 1, iz] + c[ix, iz - 1] + c[ix, iz + 1] + c[ix, iz] * 2f) / 6f;
                    h[ix, iz] = Mathf.Max(avg, c[ix, iz] * 0.97f);                // сглаживаем, но бугры не проседают
                }
        }

        /// <summary>Габарит модели куска в осях места (центр и полуразмеры).</summary>
        private static void LocalBox(FoodPiece p, Transform z, out Vector3 center, out Vector3 ext)
        {
            Vector3 mn = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue), mx = -mn;
            bool any = false;
            foreach (Renderer r in p.GetComponentsInChildren<Renderer>())
            {
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                Bounds b = r.bounds;
                for (int k = 0; k < 8; k++)
                {
                    Vector3 w = b.center + Vector3.Scale(b.extents, new Vector3((k & 1) == 0 ? -1f : 1f, (k & 2) == 0 ? -1f : 1f, (k & 4) == 0 ? -1f : 1f));
                    Vector3 l = z.InverseTransformPoint(w);
                    mn = Vector3.Min(mn, l); mx = Vector3.Max(mx, l);
                }
                any = true;
            }
            if (!any) { center = z.InverseTransformPoint(p.transform.position); ext = new Vector3(0.2f, 0.2f, 0.3f); return; }
            center = (mn + mx) * 0.5f;
            ext = (mx - mn) * 0.5f;
        }

        // ───────────────────────── места под картошку ─────────────────────────

        private Vector3 Size(int i) => i < _sizes.Length ? _sizes[i] : new Vector3(1f, 0.4f, 1f);

        // У открытой лодочки нет твёрдого коллайдера, но место на решётке уже занято.
        internal bool OverlapsFoil(Vector3 center, Vector3 across, Vector3 along)
        {
            for (int i = 0; i < ZoneCount; i++)
            {
                Transform zone = _zones[i];
                if (zone == null || StateOf(i) == None) continue;
                Vector3 size = Size(i);
                Vector3 point = zone.InverseTransformPoint(center);
                Vector3 a = zone.InverseTransformVector(across), b = zone.InverseTransformVector(along);
                const float foilLip = 0.07f;
                if (Mathf.Abs(point.x) < size.x * 0.5f + foilLip + Mathf.Abs(a.x) + Mathf.Abs(b.x) &&
                    Mathf.Abs(point.z) < size.z * 0.5f + foilLip + Mathf.Abs(a.z) + Mathf.Abs(b.z))
                    return true;
            }
            return false;
        }

        private void BuildSlots()
        {
            int n = ZoneCount;
            _slots = new FoodPiece[n][];
            for (int i = 0; i < n; i++) _slots[i] = new FoodPiece[Capacity(i)];
        }

        public int Capacity(int i)
        {
            Layout(i, out int across, out int along, out _);
            return Mathf.Clamp(across * along, 1, 15);
        }

        private void Layout(int i, out int across, out int along, out bool alongX)
        {
            Vector3 s = Size(i);
            alongX = s.x > s.z;
            float lenAlong = alongX ? s.x : s.z, lenAcross = alongX ? s.z : s.x;
            along = Mathf.Max(1, Mathf.FloorToInt(lenAlong / Mathf.Max(0.1f, _cellAlong)));
            across = Mathf.Max(1, Mathf.FloorToInt(lenAcross / Mathf.Max(0.1f, _cellAcross)));
        }

        private Vector3 SlotLocal(int i, int s)
        {
            Layout(i, out int across, out int along, out bool alongX);
            Vector3 sz = Size(i);
            float lenAlong = alongX ? sz.x : sz.z, lenAcross = alongX ? sz.z : sz.x;
            int a = s % across, b = s / across;
            float offAcross = (a + 0.5f) * lenAcross / across - lenAcross * 0.5f;
            float offAlong = (b + 0.5f) * lenAlong / along - lenAlong * 0.5f;
            return alongX ? new Vector3(offAlong, 0.008f, offAcross) : new Vector3(offAcross, 0.008f, offAlong);
        }

        private Quaternion SlotRot(int i)
        {
            Layout(i, out _, out _, out bool alongX);
            return _zones[i].rotation * (alongX ? Quaternion.Euler(0f, 90f, 0f) : Quaternion.identity);
        }

        /// <summary>Место решётки под точкой (взгляд, луч инструмента): по всем духовкам. Запас 0.15 м по краям.</summary>
        public static bool Pick(Vector3 point, out KroshkaOvenNests nests, out int index)
        {
            nests = null; index = -1;
            float best = float.MaxValue;
            foreach (KroshkaOvenNests k in All)
            {
                if (k == null || k._zones == null) continue;
                for (int i = 0; i < k._zones.Length; i++)
                {
                    Transform t = k._zones[i];
                    if (t == null) continue;
                    Vector3 l = t.InverseTransformPoint(point);
                    Vector3 s = k.Size(i);
                    if (Mathf.Abs(l.x) > s.x * 0.5f + 0.15f || Mathf.Abs(l.z) > s.z * 0.5f + 0.15f || l.y < -0.35f || l.y > s.y + 0.6f) continue;
                    float d = new Vector2(l.x, l.z).sqrMagnitude;
                    if (d < best) { best = d; nests = k; index = i; }
                }
            }
            return nests != null;
        }

        // ───────────────────────── v181: F пустой рукой ─────────────────────────

        /// <summary>F по закрытому пенофолу — открыть гнездо (рулон не нужен).</summary>
        public void ServerInteractAt(PlayerInteractor interactor, Vector3 hitPoint)
        {
            if (!Pick(hitPoint, out KroshkaOvenNests k, out int i) || k != this) return;
            if (StateOf(i) == Closed) { SetState(i, Open); Say($"гнездо {i + 1} открыто рукой: картошку можно брать (F)"); }
            else if (StateOf(i) == Open) Say($"гнездо {i + 1} открыто — бери картошку (F по картофелине)");
        }

        public override void ServerInteract(PlayerInteractor interactor) { }      // в руку не берётся

        private void Say(string s) { if (_log) Debug.Log($"[Крошка-картошка] «{(_oven != null ? _oven.name : name)}»: {s}", this); }

        /// <summary>v181: картофелина стоит в каком-нибудь гнезде (для давления духовки — не считать поштучно).</summary>
        public static bool IsPinnedAnywhere(FoodPiece p)
        {
            if (p == null) return false;
            foreach (KroshkaOvenNests k in All)
                if (k != null && k._slots != null && k.IsPinned(p, out _)) return true;
            return false;
        }

        /// <summary>
        /// v181: сколько ОТКРЫТЫХ гнёзд с картошкой в этой духовке — каждое для давления одна «выпечка».
        /// Под пенофолом пар остаётся в фольге — давления не даёт (раньше каждая картофелина считалась отдельно:
        /// 12 картошин рвали крышку духовки за ~20 с).
        /// </summary>
        public static int NestsBakingIn(BakeOven oven)
        {
            int n = 0;
            foreach (KroshkaOvenNests k in All)
                if (k != null && k._oven == oven && k._slots != null)
                    for (int i = 0; i < k._slots.Length; i++) if (k.StateOf(i) != Closed && k.CountNow(i) > 0) n++;
            return n;
        }

        // ───────────────────────── пенофол (сервер) ─────────────────────────

        /// <summary>ЛКМ пенофолом: пусто → гнездо-лодочка; лодочка → закрыть сверху; закрытое → открыть.</summary>
        [Server]
        public bool ServerFoil(int i, out string hint)
        {
            hint = null;
            if (i < 0 || i >= ZoneCount || Bath(i)>0 || Veg(i)>0) return false;
            int st = StateOf(i);
            if (st == None)
            {
                SetState(i, Open);
                hint = $"место {i + 1}: гнездо из пенофола готово — бросай картошку (до {Capacity(i)} шт.), потом ЛКМ пенофолом — закрыть";
            }
            else if (st == Open)
            {
                SetState(i, Closed);
                int n = CountNow(i);
                hint = n > 0 ? $"гнездо {i + 1} закрыто пенофолом: картошин {n} из {Capacity(i)} — печётся по рецепту, смотри шкалу"
                             : $"гнездо {i + 1} закрыто, но оно ПУСТОЕ";
            }
            else
            {
                SetState(i, Open);
                hint = $"гнездо {i + 1} открыто: картошку можно брать (F)";
            }
            if (_log) Debug.Log($"[Крошка-картошка] «{(_oven != null ? _oven.name : name)}»: {hint}", this);
            return true;
        }

        /// <summary>ПКМ пенофолом: закрытое → открыть; открытое → снять гнездо (картошка остаётся на решётке).</summary>
        [Server]
        public bool ServerUnfoil(int i, out string hint)
        {
            hint = null;
            if (i < 0 || i >= ZoneCount || Bath(i)>0 || Veg(i)>0) return false;
            int st = StateOf(i);
            if (st == None) { hint = $"на месте {i + 1} гнезда нет"; return false; }
            if (st == Closed)
            {
                SetState(i, Open);
                hint = $"гнездо {i + 1} открыто: картошку можно брать (F)";
            }
            else
            {
                for (int s = 0; s < _slots[i].Length; s++)
                {
                    FoodPiece p = _slots[i][s];
                    if (p == null) continue;
                    Free(i, s);
                    Rigidbody rb = p.GetComponent<Rigidbody>();
                    if (rb != null) rb.isKinematic = false;
                }
                SetState(i, None);
                hint = $"гнездо {i + 1} снято — картошка лежит на решётке без пенофола (подгорит)";
            }
            if (_log) Debug.Log($"[Крошка-картошка] «{(_oven != null ? _oven.name : name)}»: {hint}", this);
            return true;
        }

        private int CountNow(int i)
        {
            int n = 0;
            if (_slots == null || i >= _slots.Length) return 0;
            foreach (FoodPiece p in _slots[i]) if (p != null) n++;
            return n;
        }

        // ───────────────────────── сервер: места, жар, шкала ─────────────────────────

        private void Update()
        {
            if (base.IsServerInitialized && Time.time >= _nextTick)
            {
                float dt = _lastTick > 0f ? Mathf.Min(1f, Time.time - _lastTick) : _tick;
                _lastTick = Time.time;
                _nextTick = Time.time + _tick;
                ServerTick(dt);
                BakeCream(dt);BakeVeg(dt);
            }
            if (base.IsClientInitialized)
            {
                DrawBaths();DrawVegetables();
                LocalAim();
                for (int i = 0; i < ZoneCount; i++)
                    if (_coverAgain[i] > 0f && Time.time >= _coverAgain[i])
                    {
                        _coverAgain[i] = 0f;
                        if (StateOf(i) == Closed) RebuildCover(i);
                    }
            }
        }

        private void ServerTick(float dt)
        {
            if (_slots == null || _slots.Length != ZoneCount) BuildSlots();
            bool hot = _oven != null && _oven.TemperatureC >= _bakeFromC;
            float speed = _oven != null ? _oven.BakeSpeed : 1f;
            uint counts = 0, gauge = 0;
            for (int i = 0; i < ZoneCount; i++)
            {
                if (_zones[i] == null) continue;
                FoodPiece[] sl = _slots[i];
                float sum = 0f; int n = 0;
                for (int s = 0; s < sl.Length; s++)
                {
                    FoodPiece p = sl[s];
                    if (p == null) { sl[s] = null; continue; }
                    if (p.IsConsumed || p.IsHeld) { Free(i, s); continue; }
                    Pose(p, i, s);
                    // то же время, что даёт духовка (+ лишнее без пенофола)
                    float t = _bakeT.TryGetValue(p, out float was) ? was : StartBake(p);
                    if (hot) t += dt * speed * (StateOf(i) == Closed ? 1f : 1f + _noFoilExtra);
                    _bakeT[p] = t;
                    sum += t; n++;
                }
                if (StateOf(i) == Open && Bath(i)==0 && Veg(i)==0) Collect(i);
                counts |= (uint)Mathf.Min(15, CountNow(i)) << (i * 4);
                float g = n > 0 ? sum / n / (CookRecipeBook.Kroshka.BakeSeconds * GaugeSpan) : 0f;
                gauge |= (uint)Mathf.RoundToInt(Mathf.Clamp01(g) * 255f) << (i * 8);
            }
            if (_counts.Value != counts) _counts.Value = counts;
            if (_gauge.Value != gauge) _gauge.Value = gauge;
            NoFoilHeat(dt);
        }

        /// <summary>С чего начинать счёт картошки, которая уже пеклась (по её состоянию).</summary>
        private static float StartBake(FoodPiece p)
        {
            float ideal = CookRecipeBook.Kroshka.BakeSeconds;
            switch (p.State)
            {
                case FoodState.Baked: return ideal;
                case FoodState.Burnt: return ideal * (1f + CookRecipeBook.Kroshka.BakeWindow);
                case FoodState.Undercooked: return ideal * 0.5f;
                default: return ideal * (1f - CookRecipeBook.Kroshka.BakeWindow) * p.Progress01;
            }
        }

        private void Free(int i, int s)
        {
            FoodPiece p = _slots[i][s];
            _slots[i][s] = null;
            if (p != null) { _lift.Remove(p); _bakeT.Remove(p); }
        }

        private bool IsPinned(FoodPiece p, out int zone)
        {
            zone = -1;
            for (int i = 0; i < _slots.Length; i++)
                foreach (FoodPiece q in _slots[i])
                    if (q == p) { zone = i; return true; }
            return false;
        }

        private void Collect(int i)
        {
            Transform t = _zones[i];
            Vector3 s = Size(i);
            Vector3 c = t.TransformPoint(new Vector3(0f, 0.35f, 0f));
            Vector3 half = new Vector3(s.x * 0.5f + 0.05f, 0.45f, s.z * 0.5f + 0.05f);
            int n = Physics.OverlapBoxNonAlloc(c, half, _hits, t.rotation, ~0, QueryTriggerInteraction.Ignore);
            _seen.Clear();
            for (int h = 0; h < n; h++)
            {
                Collider col = _hits[h];
                if (col == null) continue;
                FoodPiece p = col.GetComponentInParent<FoodPiece>();
                if (p == null || !_seen.Add(p) || p.IsConsumed || p.IsHeld) continue;
                if (IsPinned(p, out _)) continue;
                if (!FoodMeasure.IsWholePotato(p)) continue;
                int free = System.Array.IndexOf(_slots[i], null);
                if (free < 0) return;
                Pin(p, i, free);
            }
        }

        private void Pin(FoodPiece p, int i, int s)
        {
            NetworkObject nob = p.NetworkObject;
            if (nob != null && nob.Owner.IsValid) nob.RemoveOwnership();
            Rigidbody rb = p.GetComponent<Rigidbody>();
            if (rb != null)
            {
                if (!rb.isKinematic) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
                rb.isKinematic = true;
            }
            p.transform.rotation = SlotRot(i);
            float lift = 0.18f;
            bool any = false;
            Bounds b = default(Bounds);
            foreach (Renderer r in p.GetComponentsInChildren<Renderer>())
            {
                if (r == null || !r.enabled) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            if (any) lift = p.transform.position.y - b.min.y + 0.005f;
            _lift[p] = lift;
            _slots[i][s] = p;
            if (!_bakeT.ContainsKey(p)) _bakeT[p] = StartBake(p);
            Pose(p, i, s);
            if (_log) Debug.Log($"[Крошка-картошка] картофелина в гнезде {i + 1}, место {s + 1}/{_slots[i].Length}", p);
        }

        private void Pose(FoodPiece p, int i, int s)
        {
            Vector3 pos = _zones[i].TransformPoint(SlotLocal(i, s));
            pos.y += _lift.TryGetValue(p, out float l) ? l : 0.18f;
            Quaternion rot = SlotRot(i);
            if ((p.transform.position - pos).sqrMagnitude < 1e-5f && Quaternion.Angle(p.transform.rotation, rot) < 0.5f) return;
            Rigidbody rb = p.GetComponent<Rigidbody>();
            if (rb != null)
            {
                if (!rb.isKinematic) rb.isKinematic = true;
                rb.position = pos; rb.rotation = rot;
            }
            p.transform.SetPositionAndRotation(pos, rot);
        }

        private void NoFoilHeat(float dt)
        {
            if (_oven == null || _chamber == null || _noFoilExtra <= 0f || _oven.TemperatureC < _bakeFromC) return;
            Bounds cb = _chamber.bounds;
            int n = Physics.OverlapBoxNonAlloc(cb.center, cb.extents, _hits, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
            _seen.Clear();
            for (int h = 0; h < n; h++)
            {
                Collider col = _hits[h];
                if (col == null) continue;
                FoodPiece p = col.GetComponentInParent<FoodPiece>();
                if (p == null || !_seen.Add(p) || p.IsConsumed || p.IsHeld) continue;
                if (!cb.Contains(p.transform.position)) continue;
                if (IsPinned(p, out int zone) && StateOf(zone) == Closed) continue;
                if (!FoodMeasure.IsWholePotato(p)) continue;
                p.ServerAddWork(FoodProcess.Bake, dt * _oven.BakeSpeed * _noFoilExtra);
            }
        }

        // ───────────────────────── подсказка и шкала у себя ─────────────────────────

        // Authoritative world objects, up to 8 vegetables and 4 garlic cloves per rack.
        readonly FoodPiece[,] produce=new FoodPiece[4,12];
        readonly Vector3[,] centres=new Vector3[4,12];
        readonly int[,] units=new int[4,12];
        static int GarlicCount(uint v)=>Number(v,4)>0?4:(int)(v>>28)&3;
        static bool UsableVeg(FoodPiece p)
        {
            if(!p || !p.NetworkObject || !p.NetworkObject.IsSpawned || p.IsConsumed || p.IsHeld || p.IsHeldNet || p.IsStacked ||
                p.StackCount!=0 || p.SpentRamen || FoodStateInfo.IsSpoiled(p.State))return false;
            return p.State==FoodState.Raw || p.State==FoodState.Dirty || p.State==FoodState.Washed || p.State==FoodState.Peeled ||
                   p.State==FoodState.None || ((p.State==FoodState.Pieces || p.State==FoodState.Pounded) && CoffeePrep.GarlicUnits(p)>0);
        }
        void Recount(int i)
        {
            if(Cuts(Veg(i))>=20)return;
            uint counts=0;int garlic=0;
            for(int j=0;j<12;j++)
            {
                if(!produce[i,j])continue;
                if(j<8)counts+=1u<<(2*(j/2));else garlic+=units[i,j];
            }
            counts|=garlic==4?256u:(uint)garlic<<28;
            if(counts!=(Veg(i)&0x300003ffu))VegRow(i).Value=counts;
        }
        void FreeVeg(int i,int j)
        {
            var p=produce[i,j];produce[i,j]=null;units[i,j]=0;
            if(!p || p.VegRack!=this)return;
            p.VegRack=null;
            if(!p.IsHeld && !p.IsStacked && p.TryGetComponent<Rigidbody>(out var body))body.isKinematic=false;
        }
        internal void ReleaseVegetable(FoodPiece p)
        {
            for(int i=0;i<4;i++)for(int j=0;j<12;j++)
                if(produce[i,j]==p){FreeVeg(i,j);Recount(i);return;}
        }
        void ReleaseVegetables()
        {
            for(int i=0;i<4;i++)for(int j=0;j<12;j++)FreeVeg(i,j);
        }
        void PlaceVeg(int i,int j,Rigidbody body)
        {
            var z=_zones[i];var s=Size(i);
            int cell=Mathf.Min(j,8);
            float x=(cell%3-1)*s.x*.31f, y=(cell/3-1)*s.z*.31f;
            if(j>=8 && units[i,j]<4)
            {
                x+=((j-8)%2-.5f)*s.x*.13f;
                y+=((j-8)/2-.5f)*s.z*.13f;
            }
            var pos=z.TransformPoint(new Vector3(x,.015f,y)+centres[i,j]);
            var rot=z.rotation*Quaternion.Euler(0,s.z>s.x?90:0,0);
            if(!body.isKinematic)
            {
                body.linearVelocity=Vector3.zero;body.angularVelocity=Vector3.zero;body.isKinematic=true;
            }
            if((pos-body.position).sqrMagnitude>.000001f || Quaternion.Angle(rot,body.rotation)>.1f)
            {
                body.position=pos;body.rotation=rot;
                body.transform.SetPositionAndRotation(pos,rot);
            }
        }
        void FixedUpdate()
        {
            if(!IsServerInitialized || _state.Value==0 || !CoffeePrep.VegAvailable)return;
            for(int i=0;i<Mathf.Min(4,ZoneCount);i++)
            {
                if(StateOf(i)!=Open || Bath(i)!=0 || CountNow(i)!=0 || Cuts(Veg(i))>=20)continue;
                var z=_zones[i];
                if(!z || !z.gameObject.activeInHierarchy)continue;
                for(int j=0;j<12;j++)
                {
                    var p=produce[i,j];
                    if(!p)continue;
                    if(!UsableVeg(p) || p.VegRack!=this || CoffeePrep.VegIndex(p)!=Mathf.Min(4,j/2) || !p.TryGetComponent<Rigidbody>(out var rb))
                        FreeVeg(i,j);
                    else PlaceVeg(i,j,rb);
                }
                Recount(i);
                if(Loaded(Veg(i)))continue;
                Vector3 size=Size(i);
                float height=Mathf.Clamp(size.y,.34f,.78f);
                var scale=z.lossyScale;
                var half=new Vector3(size.x*.5f+.09f,height*.5f+.05f,size.z*.5f+.09f);
                int hits=Physics.OverlapBoxNonAlloc(z.TransformPoint(Vector3.up*(height*.5f)),Vector3.Scale(half,
                    new Vector3(Mathf.Abs(scale.x),Mathf.Abs(scale.y),Mathf.Abs(scale.z))),_hits,z.rotation,~0,QueryTriggerInteraction.Ignore);
                _seen.Clear();
                for(int h=0;h<hits;h++)
                {
                    var col=_hits[h];var rb=col.attachedRigidbody;
                    if(!rb || rb.isKinematic || !rb.TryGetComponent<FoodPiece>(out var p) || !_seen.Add(p) ||
                       p.VegRack || !UsableVeg(p) || IsPinnedAnywhere(p))continue;
                    int kind=CoffeePrep.VegIndex(p);
                    if(kind<0 || (kind<4 && Number(Veg(i),kind)>=2))continue;
                    Vector3 local=z.InverseTransformPoint(rb.worldCenterOfMass);
                    if(local.y<-.05f || local.y>height+.08f || Mathf.Abs(local.x)>half.x || Mathf.Abs(local.z)>half.z)continue;
                    // Select the nearest open cell, so neighbouring trays cannot steal a drop.
                    if(!Pick(z.TransformPoint(new Vector3(local.x,0,local.z)),out var owner,out int zone) || owner!=this || zone!=i)continue;
                    int amount=kind==4?CoffeePrep.GarlicUnits(p):1;
                    if(kind==4 && (amount<1 || GarlicCount(Veg(i))+amount>4))continue;
                    int j=2*kind,end=kind==4?12:j+2;
                    while(j<end && produce[i,j])j++;
                    if(j>=end)continue;
                    if(p.NetworkObject.Owner!=null && p.NetworkObject.Owner.IsValid)p.NetworkObject.RemoveOwnership();
                    p.ServerStopWork();p.VegRack=this;produce[i,j]=p;units[i,j]=amount;
                    centres[i,j]=Vector3.zero;
                    PlaceVeg(i,j,rb);
                    LocalBox(p,z,out var centre,out var extent);
                    var shift=z.InverseTransformPoint(p.transform.position)-centre;
                    shift.y+=extent.y;
                    centres[i,j]=shift;
                    PlaceVeg(i,j,rb);Recount(i);
                }
            }
        }
        bool CutBatch(int i)
        {
            Recount(i);
            if(!Loaded(Veg(i)))return false;
            for(int j=0;j<12;j++)
            {
                var p=produce[i,j];
                if(p && (!UsableVeg(p) || p.VegRack!=this || CoffeePrep.VegIndex(p)!=Mathf.Min(4,j/2)))return false;
            }
            for(int j=0;j<12;j++)
            {
                var p=produce[i,j];
                if(!p)continue;
                produce[i,j]=null;units[i,j]=0;p.VegRack=null;
                p.ServerTryConsume();p.NetworkObject.Despawn();
            }
            return true;
        }

        // Per rack: five 2-bit ingredient counts, cut ticks, honey, bake seconds and portions.
        readonly SyncVar<uint> vegA=new(0),vegB=new(0),vegC=new(0),vegD=new(0);
        readonly float[] vegSeconds=new float[4],nextCut=new float[4];
        readonly GameObject[] vegRoots=new GameObject[4];
        readonly uint[] vegSeen=new uint[4];
        SyncVar<uint> VegRow(int i)=>i==0?vegA:i==1?vegB:i==2?vegC:vegD;
        internal uint Veg(int i)=>i>=0 && i<4 && i<ZoneCount?VegRow(i).Value:0;
        static int Number(uint v,int k)=>(int)(v>>(2*k))&3;
        static int Cuts(uint v)=>(int)(v>>10)&31;
        static int Glaze(uint v)=>(int)(v>>15)&3;
        static int Roasted(uint v)=>(int)(v>>17)&127;
        static int Servings(uint v)=>(int)(v>>24)&15;
        static bool Loaded(uint v)=>(v&1023u)==426u;
        internal static bool AimVeg(Ray ray,float reach,Transform player,Transform tool,bool empty,out KroshkaOvenNests rack,out int index)
        {
            rack=null;index=-1;
            if(!CoffeePrep.VegAvailable || Vector3.Dot(ray.direction,Vector3.down)<.025f)return false;
            float best=reach;
            foreach(var k in All)
            {
                if(!k || !k.isActiveAndEnabled)continue;
                for(int i=0;i<Mathf.Min(k.ZoneCount,4);i++)
                {
                    if(k.StateOf(i)!=Open || k.Bath(i)>0 || k.CountIn(i)>0 || (!empty && k.Veg(i)==0))continue;
                    var zone=k._zones[i];
                    if(!zone || !zone.gameObject.activeInHierarchy)continue;
                    var plane=new Plane(zone.up,zone.TransformPoint(Vector3.up*.075f));
                    if(!plane.Raycast(ray,out float d) || !(d<best))continue;
                    var local=zone.InverseTransformPoint(ray.GetPoint(d));var size=k.Size(i);
                    if(Mathf.Abs(local.x)>size.x*.5f || Mathf.Abs(local.z)>size.z*.5f)continue;
                    best=d;rack=k;index=i;
                }
            }
            if(!rack)return false;
            foreach(var h in Physics.RaycastAll(ray,Mathf.Max(0,best-.04f),~0,QueryTriggerInteraction.Ignore))
            {
                var t=h.collider.transform;
                if((player && t.IsChildOf(player)) || (tool && t.IsChildOf(tool)))continue;
                if(h.collider.GetComponentInParent<FoodPiece>() is FoodPiece vegetable && CoffeePrep.VegIndex(vegetable)>=0)continue;
                return false;
            }
            return true;
        }
        internal void VegAction(PlayerHand hand,int i)
        {
            if(!IsServerInitialized || !hand || !hand.HeldItem || i<0 || i>=4 || i>=ZoneCount ||
               StateOf(i)!=Open || Bath(i)>0 || CountNow(i)>0)return;
            var held=hand.HeldItem;var row=VegRow(i);uint v=row.Value;
            if(held is ISawTool saw && saw.IsSawing && Loaded(v) && Cuts(v)<20 && Time.time>=nextCut[i])
            {
                if(Cuts(v)==19 && !CutBatch(i))return;
                nextCut[i]=Time.time+.085f;
                row.Value=v+(1u<<10);return;
            }
            if(Servings(v)<1 || !held.TryGetComponent<Cookware>(out var plate) || !AsianFinish.Dish(plate) ||
               !plate.IsEmpty || plate.HasLoosePieces || plate.AsianInUse)return;
            byte quality=(byte)(Roasted(v)>=65?40:Roasted(v)>=55?80:100);
            if(plate.ServerAddPinch(CoffeePrep.A.RoastVegetables.Id,FoodState.Ready,1,quality,false)!=1)return;
            if(Servings(v)==1){row.Value=0;vegSeconds[i]=0;SetState(i,None);}
            else row.Value=v-(1u<<24);
        }
        internal Vector3 VegetableCentre(int i)=>_zones[i].TransformPoint(Vector3.up*.08f);
        internal bool AddHoney(int i)
        {
            uint v=Veg(i);
            if(!IsServerInitialized || Cuts(v)!=20 || Glaze(v)>=2)return false;
            VegRow(i).Value=v+(1u<<15);return true;
        }
        void BakeVeg(float dt)
        {
            if(!_oven || _oven.TemperatureC<140)return;
            for(int i=0;i<Mathf.Min(4,ZoneCount);i++)
            {
                uint v=Veg(i);
                if(Glaze(v)!=2 || Roasted(v)>=65 || Servings(v)>0 && Servings(v)<12)continue;
                vegSeconds[i]+=dt*_oven.BakeSpeed*Mathf.Clamp(_oven.TemperatureC/180f,.7f,1.5f);
                int t=Mathf.Min(65,Mathf.FloorToInt(vegSeconds[i]));
                if(t<=Roasted(v))continue;
                uint changed=(v&~(127u<<17))|((uint)t<<17);
                if(t>=35 && Servings(v)==0)changed|=12u<<24;
                VegRow(i).Value=changed;
            }
        }
        string VegHint(int i)
        {
            uint v=Veg(i);
            if(!Loaded(v))return $"Овощи · морковь {Number(v,0)}/2 · лук {Number(v,1)}/2 · кабачок {Number(v,2)}/2 · перец {Number(v,3)}/2 · чеснок {GarlicCount(v)}/4 зуб. · бросай в поддон";
            if(Cuts(v)<20)return $"Пила · держи ЛКМ на овощах · {Cuts(v)*5}%";
            if(Glaze(v)<2)return $"Мёд · банка ПКМ · {Glaze(v)}/2";
            if(Servings(v)==0)return $"Овощи · от 140 °C · запекание {Roasted(v)}/35";
            string state=Roasted(v)>=65?"Подгорели":Roasted(v)>=55?"Сильно зажарены":"Готово";
            return $"{state} · {Servings(v)}/12 · ЛКМ пустой тарелкой";
        }
        void DrawVegetables()
        {
            if(!CoffeePrep.VegAvailable)return;
            for(int i=0;i<Mathf.Min(4,ZoneCount);i++)
            {
                uint v=Veg(i);
                int roast=Roasted(v)>=65?2:Roasted(v)>=35?1:0;
                uint key=(v&~(127u<<17))|((uint)roast<<17);
                if(vegSeen[i]==key)continue;
                vegSeen[i]=key;
                if(vegRoots[i])Destroy(vegRoots[i]);
                if(Cuts(v)<20 || !_zones[i])continue;
                var root=vegRoots[i]=new GameObject("Овощи на решётке");
                root.transform.SetParent(_zones[i],false);
                var s=Size(i);
                int remaining=Servings(v)>0?Servings(v):12;
                float scale=Mathf.Min(s.x,s.z)*.36f;
                if(roast==0 && Glaze(v)>0)
                {
                    for(int stripe=0;stripe<Glaze(v);stripe++)
                    {
                        var trail=new GameObject("Медовая глазурь").AddComponent<LineRenderer>();
                        trail.transform.SetParent(root.transform,false);
                        trail.useWorldSpace=false;trail.sharedMaterial=CoffeePrep.A.VegGlaze;
                        trail.startWidth=trail.endWidth=.027f*scale;
                        trail.positionCount=45;trail.numCornerVertices=2;
                        for(int q=0;q<45;q++)
                        {
                            float u=q/44f;
                            trail.SetPosition(q,new Vector3((u-.5f)*s.x*.82f,.02f+.12f*scale,
                                (stripe*.39f-.195f+.14f*Mathf.Sin(22*u+stripe))*s.z));
                        }
                    }
                }
                for(int j=0;j<9;j++)
                {
                    int kind=j/2;
                    if(Number(v,kind)<=j%2)continue;
                    float x=(j%3-1)*s.x*.31f,z=(j/3-1)*s.z*.31f;
                    for(int m=0;m<4;m++)
                    {
                        if((j+9*m)*12>=remaining*36)continue;
                        float dx=(m%2-.5f)*s.x*.143f,dz=(m/2-.5f)*s.z*.143f;
                        CoffeePrep.VegModel(root.transform,kind,true,roast,new Vector3(x+dx,.015f+.054f*scale,z+dz),scale*.91f,j+m);
                    }
                }
            }
        }

        // Four rack zones. Each byte holds 0 (normal), 1..5 (tray + water), 6..9 (+ cups).
        readonly SyncVar<uint> baths=new SyncVar<uint>(0);
        // A byte per mould. 0 empty, 1..46 baking, 50..79 sugar, 80..119 caramel, 120 burnt, 255 served.
        readonly SyncVar<uint> rackA=new(0),rackB=new(0),rackC=new(0),rackD=new(0);
        readonly float[] partialTime=new float[16];
        SyncVar<uint> Row(int i)=>i==0?rackA:i==1?rackB:i==2?rackC:rackD;
        int Step(int i,int j)=>(int)((Row(i).Value>>(8*j))&255u);
        void Change(int i,int j,int next)
        {
            int shift=j*8;
            var row=Row(i);
            row.Value=(row.Value & ~(255u<<shift)) | ((uint)next<<shift);
            partialTime[4*i+j]=0;
        }
        int Filled(int i)
        {
            int n=0;
            for(int j=0;j<4;j++)if(Step(i,j)>0 && Step(i,j)!=255)n++;
            return n;
        }
        static int Look(int t)=>t==255?7:t>=120?6:t>=110?8:t>=80?5:t>=65?4:t>=50?3:t>=46?2:t>0?1:0;
        static Vector3 Centre(Vector3 s,int j)=>new Vector3((j%2-.5f)*Mathf.Max(.1f,s.x-.14f)*.5f,.012f,
            (j/2-.5f)*Mathf.Max(.1f,s.z-.14f)*.5f);
        static float Radius(Vector3 s)=>.216f*Mathf.Max(.1f,Mathf.Min(s.x,s.z)-.14f);
        internal static bool AimCup(Ray ray,float reach,Transform user,Transform tool,out KroshkaOvenNests oven,out int i,out int j,out Vector3 hit)
        {
            oven=null;i=j=-1;hit=default;
            if(!(ray.direction.sqrMagnitude>.99f && ray.direction.sqrMagnitude<1.01f))return false;
            float best=reach;
            foreach(var k in All)
            {
                if(!k || !k.isActiveAndEnabled || k.baths.Value==0)continue;
                for(int slot=0;slot<Mathf.Min(4,k.ZoneCount);slot++)
                {
                    int n=k.Bath(slot)-5;
                    var z=k._zones[slot];
                    if(n<1 || !z || !z.gameObject.activeInHierarchy)continue;
                    var plane=new Plane(z.up,z.TransformPoint(Vector3.up*.14f));
                    if(!plane.Raycast(ray,out float dist) || !(dist<best) || Vector3.Dot(ray.direction,z.up)>=0)continue;
                    var point=ray.GetPoint(dist);
                    var local=z.InverseTransformPoint(point);
                    var size=k.Size(slot);
                    for(int cup=0;cup<n;cup++)
                    {
                        Vector3 diff=local-Centre(size,cup);diff.y=0;
                        if(diff.magnitude>Radius(size) || k.Step(slot,cup)==255)continue;
                        oven=k;i=slot;j=cup;hit=point;best=dist;
                        break;
                    }
                }
            }
            if(!oven)return false;
            foreach(var h in Physics.RaycastAll(ray,Mathf.Max(0,best-.025f),~0,QueryTriggerInteraction.Ignore))
            {
                var t=h.collider.transform;
                if((user && t.IsChildOf(user)) || (tool && t.IsChildOf(tool)))continue;
                return false;
            }
            return true;
        }
        internal bool CanFill(int i,int j)=>j>=0 && j<Bath(i)-5 && Step(i,j)==0;
        internal int PourCustard(int i,int j)
        {
            if(!IsServerInitialized || !CanFill(i,j))return 0;
            Change(i,j,1);return 1;
        }
        internal bool Sugar(int i,int j)
        {
            if(!IsServerInitialized || Step(i,j)!=46)return false;
            Change(i,j,50);return true;
        }
        internal void Plate(int i,int j,Cookware plate)
        {
            if(!IsServerInitialized || !CoffeePrep.A || !CoffeePrep.A.Brulee || !AsianFinish.Dish(plate) ||
               !plate.IsEmpty || plate.HasLoosePieces || plate.AsianInUse || !plate.IsServerInitialized)return;
            int t=Step(i,j);
            if(t<80 || t==255)return;
            byte grade=(byte)(t>=120?40:t>=110?80:100);
            if(plate.ServerAddPinch(CoffeePrep.A.Brulee.Id,FoodState.Ready,1,grade,false)!=1)return;
            Change(i,j,255);
            if(Row(i).Value==uint.MaxValue){Row(i).Value=0;SetBath(i,5);}
        }
        void BakeCream(float dt)
        {
            if(baths.Value==0)return;
            bool torch=false;
            for(int i=0;i<Mathf.Min(4,ZoneCount);i++)
            for(int j=0;j<Bath(i)-5;j++)
            {
                int t=Step(i,j);
                if(t>=50 && t<120)torch=true;
                if(t<=0 || t>=46 || !_oven || _oven.TemperatureC<_bakeFromC)continue;
                Advance(i,j,dt*Mathf.Clamp01(_oven.BakeSpeed),46);
            }
            if(!torch)return;
            HeatJets.Prune();
            foreach(var jet in HeatJets.All)
            {
                if(!jet.JetActive || jet.JetLength<=0)continue;
                if(!AimCup(new Ray(jet.JetOrigin,jet.JetDirection),jet.JetLength,null,jet.JetRoot,
                    out var k,out int i,out int j,out _) || k!=this)continue;
                int t=Step(i,j);
                if(t>=50 && t<120)Advance(i,j,dt*10,120);
            }
        }
        void Advance(int i,int j,float amount,int limit)
        {
            int index=4*i+j;
            float total=partialTime[index]+amount;
            int whole=Mathf.FloorToInt(total);
            if(whole>0)Change(i,j,Mathf.Min(limit,Step(i,j)+whole));
            partialTime[index]=Step(i,j)==limit?0:total-whole;
        }
        int hover=-1,hoverSlot=-1;
        string CupHint(int i,int j)
        {
            int t=Step(i,j);
            string action=t==0?"ЛКМ половником — налить крем":t<46?$"Духовка от {_bakeFromC:0} °C · {t-1}/45 с":
                t==46?"ПКМ мастерком — посыпать сахаром":t<80?$"Горелкой сверху · {(t-50)*.1f:0.0}/3 с":
                (t>=120?"Подгорело":t>=110?"Тёмная карамель":"Готово · убери огонь")+" · ЛКМ пустой тарелкой";
            return $"Крем-брюле · форма {j+1} · {action}";
        }
        readonly GameObject[] bathViews=new GameObject[4];
        readonly int[] drawnBath=new int[4];
        Mesh ramekin;
        internal int Bath(int i)=>i>=0 && i<4 && i<ZoneCount?(int)((baths.Value>>(8*i))&255u):0;
        void SetBath(int i,int value)
        {
            int shift=i*8;
            baths.Value=(baths.Value & ~(255u<<shift)) | ((uint)value<<shift);
        }
        internal void FoldBath(int i,bool start)
        {
            if(!IsServerInitialized || i<0 || i>=ZoneCount || i>=4 || !_zones[i])return;
            int b=Bath(i);
            if(start && b==0 && StateOf(i)==None && CountIn(i)==0)
            {
                SetBath(i,1);SetState(i,Open);
            }
            else if(b>=5 && b<9)SetBath(i,b+1);
        }
        internal int FillBath(int i,int amount)
        {
            int b=Bath(i);
            if(!IsServerInitialized || b<1 || b>=5 || amount<=0)return 0;
            int used=Mathf.Min(amount,5-b);
            SetBath(i,b+used);
            return used;
        }
        internal void ClearCup(int i,int j)
        {
            if(IsServerInitialized && Step(i,j)>0 && Step(i,j)<255)Change(i,j,0);
        }
        internal void UndoBath(int i)
        {
            int b=Bath(i);
            if(!IsServerInitialized || b==0)return;
            if(Filled(i)>0)return;
            if(Row(i).Value!=0){Row(i).Value=0;SetBath(i,5);return;}
            if(b>5)SetBath(i,b-1);
            else if(b>1)SetBath(i,1);
            else {SetBath(i,0);SetState(i,None);}
        }

        Mesh FoldedCup()
        {
            if(ramekin)return ramekin;
            const int segments=64;
            float[] radius={0,.73f,.94f,1,.99f,.87f,.72f,0};
            float[] level={0,0,.92f,.95f,1,.97f,.37f,.37f};
            var vertices=new Vector3[segments*radius.Length];
            var indices=new List<int>();
            for(int j=0;j<radius.Length;j++)
            for(int k=0;k<segments;k++)
            {
                float a=2*Mathf.PI*k/segments;
                float r=radius[j]*(k%2==0?1:.962f);
                int p=j*segments+k,q=j*segments+(k+1)%segments;
                vertices[p]=new Vector3(Mathf.Cos(a)*r,level[j],Mathf.Sin(a)*r);
                if(j>0)indices.AddRange(new[]{p-segments,p,q,q,q-segments,p-segments});
            }
            ramekin=new Mesh{name="Пенофол · крем-брюле",vertices=vertices,triangles=indices.ToArray()};
            ramekin.RecalculateNormals();ramekin.RecalculateBounds();
            return ramekin;
        }

        void DrawBaths()
        {
            for(int i=0;i<Mathf.Min(4,ZoneCount);i++)
            {
                int b=Bath(i);
                int key=b;
                for(int slot=0;slot<4;slot++)key=key*9+Look(Step(i,slot));
                if(drawnBath[i]==key)continue;
                drawnBath[i]=key;
                if(bathViews[i])Destroy(bathViews[i]);
                if(b<=1 || !_zones[i])continue;
                var root=bathViews[i]=new GameObject("Крем-брюле · водяная баня");
                root.transform.SetParent(_zones[i],false);
                var s=Size(i);
                float w=Mathf.Max(.1f,s.x-.14f),d=Mathf.Max(.1f,s.z-.14f);
                var water=GameObject.CreatePrimitive(PrimitiveType.Quad);
                water.GetComponent<Collider>().enabled=false;
                water.name="Вода";
                water.transform.SetParent(root.transform,false);
                float level=.008f+.013f*Mathf.Min(4,b-1);
                water.transform.localPosition=Vector3.up*level;
                water.transform.localRotation=Quaternion.Euler(90,0,0);
                float inset=.18f*(1-Mathf.Sqrt((level-.004f)/.11f));
                water.transform.localScale=new Vector3(s.x+.10f-inset,s.z+.10f-inset,1);
                var mr=water.GetComponent<Renderer>();
                if(CoffeePrep.A && CoffeePrep.A.BathWater)mr.sharedMaterial=CoffeePrep.A.BathWater;
                mr.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
                float r=.216f*Mathf.Min(w,d);
                for(int j=0;j<b-5;j++)
                {
                    int stage=Step(i,j);
                    if(stage==255)continue;
                    var cup=new GameObject("Формочка "+(j+1));
                    cup.transform.SetParent(root.transform,false);
                    cup.transform.localPosition=new Vector3((j%2-.5f)*w*.5f,.012f,(j/2-.5f)*d*.5f);
                    cup.transform.localScale=new Vector3(r,.145f,r);
                    cup.AddComponent<MeshFilter>().sharedMesh=FoldedCup();
                    cup.AddComponent<MeshRenderer>().sharedMaterial=_foilMat;
                    if(stage>0 && CoffeePrep.A && CoffeePrep.A.CustardSkin)
                    {
                        var cream=GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                        cream.GetComponent<Collider>().enabled=false;
                        cream.name="Крем-брюле";
                        cream.transform.SetParent(cup.transform,false);
                        cream.transform.localPosition=Vector3.up*.63f;
                        cream.transform.localScale=new Vector3(1.59f,.202f,1.59f);
                        cream.GetComponent<Renderer>().sharedMaterial=CoffeePrep.A.CustardSkin;
                        if(stage>=46)CoffeePrep.Crust(cup.transform,stage);
                    }
                }
            }
        }

        Renderer highlighted;
        MaterialPropertyBlock focus;
        void Highlight(int zone,int index)
        {
            if(highlighted)highlighted.SetPropertyBlock(null);
            highlighted=null;
            if(zone<0 || index<0 || !bathViews[zone])return;
            var target=bathViews[zone].transform.Find("Формочка "+(index+1));
            if(!target || !target.TryGetComponent<Renderer>(out highlighted))return;
            focus??=new MaterialPropertyBlock();
            var gold=new Color(1f,.77f,.25f);
            focus.SetColor("_Color",gold);
            focus.SetColor("_BaseColor",gold);
            highlighted.SetPropertyBlock(focus);
        }

        private void LocalAim()
        {
            if (Time.time < _hudAt) return;
            _hudAt = Time.time + 0.15f;
            Camera cam = Camera.main;
            if (cam == null) return;
            hover=-1;Highlight(-1,-1);
            if(AimVeg(new Ray(cam.transform.position,cam.transform.forward),5f,cam.transform.root,null,false,out var rack,out int vegSlot) && rack==this)
            {_hudZone=vegSlot;_hudUntil=Time.time+.3f;return;}
            if(AimCup(new Ray(cam.transform.position,cam.transform.forward),5f,cam.transform.root,null,
                out var aim,out int zone,out int cup,out _) && aim==this)
            {
                Highlight(zone,cup);hover=cup;hoverSlot=zone;_hudZone=zone;_hudUntil=Time.time+.3f;return;
            }
            if (Physics.Raycast(cam.transform.position, cam.transform.forward, out RaycastHit hit, 4f, ~0, QueryTriggerInteraction.Ignore) &&
                Pick(hit.point, out KroshkaOvenNests k, out int i) && k == this)
            {
                _hudZone = i;
                _hudUntil = Time.time + 0.3f;
            }
        }

        private void OnGUI()
        {
            if (_hudZone < 0 || Time.time > _hudUntil || Event.current.type != EventType.Repaint) return;
            if (_style == null) _style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 15, fontStyle = FontStyle.Bold };
            int i = _hudZone, st = StateOf(i);
            int b=Bath(i);
            string what = b>0 ? (b<5?$"Крем-брюле · вода {b-1}/4 · ЛКМ половником":b<9?$"Крем-брюле · формочки {b-5}/4 · держи ЛКМ пенофолом":$"Крем-брюле · порций {Filled(i)}/4 · наведи на формочку") :
                st == None ? $"Место {i + 1} · пенофол ЛКМ — картошка · Shift + ЛКМ — крем-брюле"
                        : st == Open ? $"гнездо {i + 1} открыто: картошин {CountIn(i)} из {Capacity(i)} — бросай картошку · пенофолом ЛКМ: закрыть"
                        : $"гнездо {i + 1} под пенофолом: картошин {CountIn(i)} · F пустой рукой — открыть";
            if(CoffeePrep.VegAvailable && st==Open && b==0 && CountIn(i)==0)
                what=Veg(i)>0?VegHint(i):"Открытый поддон · брось овощи или картошку · можно стопкой";
            else if(Veg(i)>0)what=VegHint(i);
            else if(hover>=0 && hoverSlot==i)what=CupHint(i,hover);
            else if(b>=6 && Filled(i)>0)
            {
                int remaining=0,done=0;
                for(int j=0;j<b-5;j++)
                {
                    int t=Step(i,j);
                    if(t>0 && t<46)remaining=Mathf.Max(remaining,46-t);
                    if(t>=46 && t!=255)done++;
                }
                what=$"Крем-брюле · запечено {done}/{Filled(i)} · "+(remaining>0?$"осталось {remaining} с при закрытой дверце":"наведи на форму");
            }
            string heat = _oven != null ? $" · духовка {_oven.TemperatureC:0} °C{(_oven.TemperatureC < _bakeFromC ? " (не печёт)" : "")}" : "";
            float cx = Screen.width * 0.5f, y = Screen.height * 0.6f;
            Shadowed(new Rect(cx - 470f, y, 940f, 24f), what + heat, Color.white);
            if (b>0 || st == None || CountIn(i) == 0) return;

            // ── шкала запекания: сырая | почти | ГОТОВА | передержка | уголь ──
            float g = Gauge01(i);
            float span = GaugeSpan, win = CookRecipeBook.Kroshka.BakeWindow;
            float ready = (1f - win) / span, ideal = 1f / span, spoil = (1f + win) / span;
            const float W = 420f, H = 16f;
            Rect bar = new Rect(cx - W * 0.5f, y + 28f, W, H);
            Color old = GUI.color;
            Fill(new Rect(bar.x - 2f, bar.y - 2f, W + 4f, H + 4f), new Color(0f, 0f, 0f, 0.65f));
            Fill(new Rect(bar.x, bar.y, W * ready, H), new Color(0.55f, 0.5f, 0.42f));                         // сырая
            Fill(new Rect(bar.x + W * ready, bar.y, W * (ideal - ready), H), new Color(0.55f, 0.75f, 0.3f));  // почти — готова
            Fill(new Rect(bar.x + W * ideal, bar.y, W * (spoil - ideal), H), new Color(0.85f, 0.6f, 0.15f));  // передержка
            Fill(new Rect(bar.x + W * spoil, bar.y, W * (1f - spoil), H), new Color(0.12f, 0.1f, 0.09f));     // уголь
            Fill(new Rect(bar.x + W * ideal - 1f, bar.y - 3f, 2f, H + 6f), Color.white);                       // идеал
            Fill(new Rect(bar.x + W * Mathf.Clamp01(g) - 2f, bar.y - 5f, 4f, H + 10f), new Color(1f, 0.25f, 0.2f));   // где сейчас
            GUI.color = old;
            string verdict = g < ready ? $"сырая — печётся ({g / ready * 100f:0}% до готовности)"
                           : g < ideal ? "почти готова — можно доставать, лучше подождать до белой черты"
                           : g < spoil ? "ГОТОВА — доставай! дальше пересохнет"
                           : "передержал — кожура в уголь";
            Shadowed(new Rect(cx - 470f, bar.y + H + 4f, 940f, 22f), verdict, g >= ready && g < spoil ? new Color(0.7f, 1f, 0.6f) : Color.white);
        }

        private static void Fill(Rect r, Color c) { GUI.color = c; GUI.DrawTexture(r, Texture2D.whiteTexture); }

        private static void Shadowed(Rect r, string text, Color c)
        {
            Color old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.7f);
            GUI.Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), text, _style);
            GUI.color = c;
            GUI.Label(r, text, _style);
            GUI.color = old;
        }

#if UNITY_EDITOR
        public void EditorSetup(Transform[] zones, Vector3[] sizes, Collider chamber, Material foil)
        {
            _zones = zones; _sizes = sizes; _chamber = chamber; _foilMat = foil;
            UnityEditor.EditorUtility.SetDirty(this);
        }
        public int EditorCapacity(int i) => Capacity(i);
#endif
    }
}
