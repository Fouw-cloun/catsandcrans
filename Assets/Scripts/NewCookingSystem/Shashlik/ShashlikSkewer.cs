using System.Collections.Generic;
using FishNet;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;
using SH = CatCooks.Food.CookRecipeBook.Shashlik;

namespace CatCooks.Food
{
    /// <summary>
    /// v155: ШАМПУР-АРМАТУРА (набор 1, шаг 2 — нанизать). Берётся со стойки (ShashlikSkewerRack), F — в руку.
    ///
    ///   v170 МЯСО ЧЕРЕЗ ЛУК: в таре после маринада лежат куски мяса и кольца лука (каждый собой).
    ///   ЛКМ по куску мяса — нанизать его, ЛКМ по кольцу лука — нанизать кольцо (сам выбираешь, что брать).
    ///   ЛКМ по таре мимо кусков — шампур берёт сам и ЧЕРЕДУЕТ: мясо → лук → мясо → лук → мясо.
    ///   Мяса на шампуре SH.SkewerPieces (3) — это 1 порция ужина; лука между ними — сколько хочешь, до кольца на кусок (+1).
    ///   Берётся лучшее, что есть: «Шашлык маринованный» → «Мясо в маринаде» → сырая шея кусками → «перемаринован».
    ///   ПКМ по таре — снять последнее обратно в тару (ошибся — переделал): кусок/кольцо снова лежит в таре.
    ///   Полный шампур — дальше на раму над костром (шаг 3).
    ///
    ///   v171 ЖАРКА (шаг 3): ЛКМ по раме над костром (ShashlikGrillRack) — положить шампур на раму. Жарится сторона, что внизу;
    ///   R на раме — повернуть весь ряд на четверть. Четыре стороны: корочка каждой своя (0 сырая → золотая → тёмная → угли).
    ///   Внутри — своя температура (щупом: ЛКМ зажать, ткнуть в мясо). Готов: внутри 72–90 °C и все 4 стороны золотые.
    ///   Недожарен (внутри меньше 72 или бледная сторона), пережарен (внутри больше 90 или тёмная сторона), угли (сторона сгорела).
    ///   F по шампуру на раме — снять. ЛКМ по тарелке жареным шампуром — куски и кольца падают на тарелку (ShashlikPlate), шампур пустой.
    ///
    /// Каждый кусок помнит, ЧТО нанизали (для оценки на шаге 3): маринованный — потолок 5★, в маринаде (рано сняли) — 4★,
    /// сырой без маринада — 3★, перемаринован — 2★; лук маринованный — 5★, лук без маринада — 4★.
    /// На кусках и кольцах виден маринад (крапинки перца и соли — ShashlikMarinadeCoat).
    ///
    /// ═══ НА КОРНЕ ═══ NetworkObject · NetworkTransform · Rigidbody · Box Collider · этот компонент. Модель — дочерний «Rod».
    /// Куски на шампуре рисуются кодом: мясо — меш куска (ставит меню Шашлык → 5), кольцо лука — вид настоящего кольца
    /// (FoodLookCache; нет — кольцо кодом).
    /// </summary>
    public sealed class ShashlikSkewer : PickupItem
    {
        public enum Piece : byte { None = 0, Raw = 1, InMarinade = 2, Marinated = 3, Over = 4, Onion = 5, OnionMarinated = 6 }

        [Header("Куски на шампуре (ставит меню)")]
        [SerializeField] private Mesh _pieceMesh;
        [SerializeField] private Material[] _pieceMaterials;
        [SerializeField] private Vector3 _pieceScale = Vector3.one;
        [Tooltip("Центр первого куска (у ручки), м по оси X шампура")]
        [SerializeField] private float _firstAt = 0.5f;
        [Tooltip("Шаг между кусками, м")]
        [SerializeField] private float _step = 0.4f;
        [Range(1, 6)][SerializeField] private int _maxPieces = SH.SkewerPieces;

        [Header("v170: кольцо лука на шампуре (пусто — вид настоящего кольца из игры)")]
        [SerializeField] private Mesh _onionMesh;
        [SerializeField] private Material[] _onionMaterials;
        [Tooltip("Толщина кольца вдоль шампура, доля шага мяса (если не понять по модели)")]
        [Range(0.1f, 0.8f)][SerializeField] private float _onionWidth = 0.3f;

        [Header("v171: снять на тарелку — запасные префабы куска и кольца (ставит меню Шашлык → 7)")]
        [SerializeField] private NetworkObject _meatPrefab;
        [SerializeField] private NetworkObject _onionPrefab;

        [Header("Работа")]
        [SerializeField] private float _reach = 3f;
        [SerializeField] private bool _log = true;

        private readonly SyncVar<byte> _count = new SyncVar<byte>(0);
        /// <summary>Что нанизано: по 3 бита на кусок (Piece).</summary>
        private readonly SyncVar<uint> _kinds = new SyncVar<uint>(0);

        private readonly HeldToolLook _look = new HeldToolLook();
        private Transform[] _shown;
        private int[] _shownType;               // 0 — пусто, 1 — мясо, 2 — кольцо (вид из игры), 3 — кольцо кодом
        private readonly Dictionary<Renderer, Material[]> _ownMats = new Dictionary<Renderer, Material[]>();
        private MaterialPropertyBlock _mpb;
        private string _hint = "";
        private float _hintUntil;

        private ProductDef _neck, _inMar, _mar, _over, _onion, _onionMar;

        // ── v171: ЖАРКА ──
        /// <summary>Внутри: готово с этой температуры, пересушено — выше этой (°C).</summary>
        public const float CoreDoneC = 72f, CoreDryC = 90f;
        /// <summary>Корочка стороны 0..255: золотая — от GoldMin до GoldMax, темнее — пережарена, от Coal — угли.</summary>
        public const int GoldMin = 100, GoldMax = 185, Coal = 236;
        /// <summary>Скорость корочки стороны над полным огнём (ед./с): золотая (128) за 30 с, угли — за минуту.</summary>
        public static float CrustRate = 128f / 30f;
        /// <summary>Нагрев середины над полным огнём, °C/с: 20 → 72 примерно за 2 минуты.</summary>
        public static float CoreRate = 0.45f;
        public enum Doneness : byte { Raw = 0, Under = 1, Done = 2, Over = 3, Coal = 4 }

        public static readonly List<ShashlikSkewer> All = new List<ShashlikSkewer>();
        private readonly SyncVar<uint> _crust = new SyncVar<uint>(0);          // 4 стороны по байту
        private readonly SyncVar<byte> _core = new SyncVar<byte>(20);           // середина, °C
        private readonly SyncVar<byte> _turn = new SyncVar<byte>(0);            // какая сторона внизу (0..3)
        private readonly SyncVar<byte> _heat = new SyncVar<byte>(0);            // сила жара под шампуром 0..255 (дымок)
        private readonly float[] _crustF = new float[4];
        private float _coreF = 20f;
        private bool _grillInit;
        private float _wispAt;

        /// <summary>Сервер: на какой раме лежит (null — не на раме).</summary>
        public ShashlikGrillRack ServerRack { get; private set; }

        /// <summary>Сервер: откуда кусок (чтобы ПКМ вернуть его в тару собой) — префаб и порции.</summary>
        private int[] _srvPrefab;
        private byte[] _srvCount;

        public int Count => _count.Value;
        public int MaxPieces => _maxPieces;
        /// <summary>Мест на шампуре всего: мясо + лук между кусками и по краям.</summary>
        public int MaxSlots => Mathf.Min(10, _maxPieces * 2 + 1);
        public int MeatCount { get { int n = 0; for (int i = 0; i < _count.Value; i++) if (IsMeat(KindAt(i))) n++; return n; } }
        public int OnionCount { get { int n = 0; for (int i = 0; i < _count.Value; i++) if (IsOnion(KindAt(i))) n++; return n; } }
        public bool IsFull => MeatCount >= _maxPieces || _count.Value >= MaxSlots;
        public bool IsEmpty => _count.Value == 0;
        public Piece KindAt(int i) => i < 0 || i >= _count.Value ? Piece.None : (Piece)((_kinds.Value >> (i * 3)) & 7u);

        public static bool IsMeat(Piece k) => k == Piece.Raw || k == Piece.InMarinade || k == Piece.Marinated || k == Piece.Over;
        public static bool IsOnion(Piece k) => k == Piece.Onion || k == Piece.OnionMarinated;

        /// <summary>Потолок оценки за то, что нанизано (худший кусок): 5 / 4 / 3 / 2 звезды.</summary>
        public int StarCap
        {
            get
            {
                int cap = 5;
                for (int i = 0; i < _count.Value; i++) cap = Mathf.Min(cap, Cap(KindAt(i)));
                return cap;
            }
        }

        public static int Cap(Piece k) => k == Piece.Marinated ? 5 : k == Piece.InMarinade ? 4 : k == Piece.Raw ? 3 : k == Piece.Over ? 2
                                        : k == Piece.OnionMarinated ? 5 : k == Piece.Onion ? 4 : 5;

        public static string Name(Piece k) => k == Piece.Marinated ? "мясо маринованное" : k == Piece.InMarinade ? "мясо в маринаде (не промариновалось)"
                                            : k == Piece.Raw ? "мясо сырое без маринада" : k == Piece.Over ? "мясо перемариновано"
                                            : k == Piece.OnionMarinated ? "лук маринованный" : k == Piece.Onion ? "лук без маринада" : "—";

        protected override void Awake()
        {
            base.Awake();
            _canPickup = true;
        }

        private void OnEnable() { if (!All.Contains(this)) All.Add(this); }
        private void OnDisable() { All.Remove(this); }

        public override void OnStartNetwork()
        {
            base.OnStartNetwork();
            _count.OnChange += OnPiecesChanged;
            _kinds.OnChange += OnKindsChanged;
            _crust.OnChange += OnCrustChanged;
            ShowPieces();
        }

        public override void OnStopNetwork()
        {
            base.OnStopNetwork();
            _count.OnChange -= OnPiecesChanged;
            _kinds.OnChange -= OnKindsChanged;
            _crust.OnChange -= OnCrustChanged;
        }

        private void OnCrustChanged(uint prev, uint next, bool asServer)
        {
            if (asServer && base.IsClientInitialized) return;
            ShowPieces();
        }

        private void OnPiecesChanged(byte prev, byte next, bool asServer)
        {
            if (asServer && base.IsClientInitialized) return;
            ShowPieces();
        }

        private void OnKindsChanged(uint prev, uint next, bool asServer)
        {
            if (asServer && base.IsClientInitialized) return;
            ShowPieces();
        }

        private void Resolve()
        {
            FoodDatabase db = FoodDatabase.Instance;
            if (db == null) return;
            if (_neck == null) _neck = MacaronTitles.Find(db, SH.Neck);
            if (_inMar == null) _inMar = MacaronTitles.Find(db, SH.InMarinade);
            if (_mar == null) _mar = MacaronTitles.Find(db, SH.Marinated);
            if (_over == null) _over = MacaronTitles.Find(db, SH.Over);
            if (_onion == null) _onion = MacaronTitles.Find(db, SH.Onion);
            if (_onionMar == null) _onionMar = MacaronTitles.Find(db, SH.OnionMarinated);
        }

        private ProductDef ProductOf(Piece k) => k == Piece.Marinated ? _mar : k == Piece.InMarinade ? _inMar : k == Piece.Over ? _over : k == Piece.Raw ? _neck
                                               : k == Piece.OnionMarinated ? (_onionMar != null ? _onionMar : _onion) : k == Piece.Onion ? _onion : null;

        private Piece KindOf(ushort product)
        {
            if (_mar != null && product == _mar.Id) return Piece.Marinated;
            if (_inMar != null && product == _inMar.Id) return Piece.InMarinade;
            if (_over != null && product == _over.Id) return Piece.Over;
            if (_neck != null && product == _neck.Id) return Piece.Raw;
            if (_onionMar != null && product == _onionMar.Id) return Piece.OnionMarinated;
            if (_onion != null && product == _onion.Id) return Piece.Onion;
            return Piece.None;
        }

        /// <summary>Этот лежащий кусок можно нанизать: кусок мяса или КОЛЬЦО лука (нарезанное, не целая луковица).</summary>
        private Piece KindOfLoose(FoodPiece p)
        {
            Piece k = KindOf(p.ProductId);
            if ((k == Piece.Raw || IsOnion(k)) && p.State != FoodState.Pieces) return Piece.None;
            return k;
        }

        // ───────────────────────── ЛКМ / ПКМ ─────────────────────────

        /// <summary>ЛКМ: нанизать кусок из тары или лежащий кусок.</summary>
        public override void ServerPrimaryUse(UseContext ctx)
        {
            Resolve();
            if (_neck == null) { Say("нет продукта «Свиная шея» — меню Шашлык → 1"); return; }
            Cookware plate = ShashlikPlate.AimedPlate(ctx.Origin, ctx.Direction, ToolRay.Reach(_reach), transform);
            if (plate != null)
            {
                if (IsGrilled) ServeTo(plate);
                else Say(IsEmpty ? "шампур пустой" : "сначала пожарь: на раму над костром (ЛКМ по раме)");
                return;
            }
            // v171: рама над костром — положить жарить
            ShashlikGrillRack rack = ShashlikGrillRack.AimedBy(ctx.Origin, ctx.Direction, ToolRay.Reach(_reach), out Vector3 rackAt);
            if (rack != null)
            {
                if (IsEmpty) { Say("шампур пустой — сначала нанизать мясо (ЛКМ по ведру с маринадом)"); return; }
                if (!rack.ServerPlaceSkewer(this, rackAt)) Say("на раме нет места — сними готовый шампур (F)");
                return;
            }
            if (IsGrilled)
            {
                Say($"шампур жареный ({DoneName(Done)}) — ЛКМ по тарелке: снять куски на тарелку");
                return;
            }
            Aim(ctx, out FoodPiece piece, out Cookware cw);
            if (ShashlikPlate.IsPlate(cw)) return;
            if (IsFull) { Say($"шампур полный (мяса {MeatCount}/{_maxPieces}) — неси на раму над костром"); return; }
            if (piece != null) { ThreadLoose(piece, cw); return; }
            if (cw != null) { ThreadFrom(cw); return; }
            Say("ЛКМ по куску мяса или кольцу лука в таре — нанизать (по таре — само: мясо, лук, мясо…)");
        }

        /// <summary>ПКМ: снять последний кусок обратно в тару.</summary>
        public override void ServerSecondaryUse(UseContext ctx)
        {
            Resolve();
            if (IsEmpty) { Say("шампур пустой"); return; }
            if (IsGrilled) { Say("жареное назад в маринад не снять — ЛКМ по тарелке"); return; }
            Aim(ctx, out _, out Cookware cw);
            if (cw == null) { Say("ПКМ по таре — снять последнее обратно"); return; }
            int i = _count.Value - 1;
            Piece k = KindAt(i);
            ProductDef p = ProductOf(k);
            if (p == null) return;
            EnsureSrv();
            bool back = SpawnBack(cw, p, _srvPrefab[i], _srvCount[i]);
            if (!back)
            {
                if (IsOnion(k)) { Say("кольцо не вернуть — не знаю его модели"); return; }
                FoodState st = k == Piece.Raw ? FoodState.Pieces : p.StartState;
                if (cw.ServerAddContent(p.Id, st, 1, 0, false) <= 0) { Say("в таре нет места"); return; }
            }
            _srvPrefab[i] = -1; _srvCount[i] = 0;
            SetPieces(i, _kinds.Value & ~(7u << (i * 3)));
            Say($"снял ({Name(k)}) обратно — на шампуре мяса {MeatCount}/{_maxPieces}, лука {OnionCount}");
        }

        /// <summary>Кусок обратно в тару — тем же префабом, тем же продуктом (лежит собой). false — префаба не знаем.</summary>
        private bool SpawnBack(Cookware cw, ProductDef p, int prefabId, int count)
        {
            if (prefabId < 0 || InstanceFinder.NetworkManager == null) return false;
            NetworkObject prefab = InstanceFinder.NetworkManager.GetPrefab(prefabId, true);
            if (prefab == null) return false;
            Vector3 at = cw.MouthPoint + Vector3.up * 0.08f + Random.insideUnitSphere * 0.05f;
            NetworkObject nob = Instantiate(prefab, at, Random.rotation);
            FoodPiece fp = nob.GetComponent<FoodPiece>();
            if (fp != null) fp.ServerPreset(p, FoodState.Pieces, 100, 0, 100);
            InstanceFinder.ServerManager.Spawn(nob.gameObject);
            if (fp != null && count > 1) fp.ServerSetCount(count);
            return true;
        }

        private void ThreadFrom(Cookware cw)
        {
            Piece last = KindAt(_count.Value - 1);
            bool onionRoom = CanOnion();
            // чередуем: после мяса — кольцо лука (если есть), потом снова мясо
            if (IsMeat(last) && onionRoom && TakeOnion(cw)) return;
            if (MeatCount < _maxPieces && TakeMeat(cw)) return;
            if (!IsOnion(last) && onionRoom && TakeOnion(cw)) return;
            string what = cw.Def != null ? cw.Def.Title : cw.name;
            Say(IsOnion(last) ? $"в «{what}» больше нет мяса — после лука нужен кусок мяса"
                              : $"в «{what}» нет мяса для шашлыка (маринованного, в маринаде или кусков шеи)");
        }

        private bool CanOnion() => OnionCount < _maxPieces + 1 && _count.Value < MaxSlots && MeatCount < _maxPieces;

        /// <summary>Лучший кусок мяса: лежащий куском в таре или из содержимого — у кого потолок выше.</summary>
        private bool TakeMeat(Cookware cw)
        {
            FoodPiece bestLoose = null; Piece bestKind = Piece.None;
            foreach (FoodPiece lp in cw.Loose)
            {
                if (lp == null || lp.IsConsumed || lp.IsHeld) continue;
                Piece k = KindOfLoose(lp);
                if (!IsMeat(k)) continue;
                if (bestLoose == null || Cap(k) > Cap(bestKind)) { bestLoose = lp; bestKind = k; }
            }
            ProductDef bestContent = null; Piece contentKind = Piece.None;
            ProductDef[] order = { _mar, _inMar, _neck, _over };
            foreach (ProductDef p in order)
            {
                if (p == null || cw.CountOf(p.Id) <= 0) continue;
                bestContent = p; contentKind = KindOf(p.Id);
                break;
            }
            if (bestContent != null && (bestLoose == null || Cap(contentKind) > Cap(bestKind)))
            {
                if (cw.ServerTake(bestContent.Id, 1) > 0) { Add(contentKind, -1, 0); return true; }
            }
            return bestLoose != null && TakePiece(bestLoose, bestKind, cw);
        }

        /// <summary>Кольцо лука, лежащее в таре (маринованное — первым).</summary>
        private bool TakeOnion(Cookware cw)
        {
            FoodPiece best = null; Piece bestKind = Piece.None;
            foreach (FoodPiece lp in cw.Loose)
            {
                if (lp == null || lp.IsConsumed || lp.IsHeld) continue;
                Piece k = KindOfLoose(lp);
                if (!IsOnion(k)) continue;
                if (best == null || Cap(k) > Cap(bestKind)) { best = lp; bestKind = k; }
            }
            return best != null && TakePiece(best, bestKind, cw);
        }

        /// <summary>Снять лежащий кусок на шампур: одна порция из куска (много порций — кусок остаётся меньше на порцию).</summary>
        private bool TakePiece(FoodPiece p, Piece k, Cookware cw)
        {
            int prefab = p.NetworkObject != null && p.NetworkObject.PrefabId != NetworkObject.UNSET_PREFABID_VALUE ? p.NetworkObject.PrefabId : -1;
            if (p.Count > 1) { p.ServerSetCount(p.Count - 1); Add(k, prefab, 1); return true; }
            if (cw != null && InLoose(cw, p))
            {
                if (!cw.ServerConsumeLoose(p)) return false;
            }
            else
            {
                if (!p.ServerTryConsume()) return false;
                if (p.NetworkObject != null && p.NetworkObject.IsSpawned) p.NetworkObject.Despawn();
            }
            Add(k, prefab, 1);
            return true;
        }

        private static bool InLoose(Cookware cw, FoodPiece p)
        {
            if (cw == null) return false;
            foreach (FoodPiece x in cw.Loose) if (x == p) return true;
            return false;
        }

        private void ThreadLoose(FoodPiece p, Cookware cw)
        {
            Piece k = KindOfLoose(p);
            if (k == Piece.None)
            {
                Piece raw = KindOf(p.ProductId);
                if (raw == Piece.Raw) Say("это целый кусок шеи — сначала отпили кусок (пила)");
                else if (IsOnion(raw)) Say("это целая луковица — сначала нарежь кольцами (пила)");
                else Say($"«{(p.Def != null ? p.Def.Title : p.name)}» на шампур не идёт — только мясо для шашлыка и кольца лука");
                return;
            }
            if (IsMeat(k) && MeatCount >= _maxPieces) { Say($"мяса уже {_maxPieces} куска — шампур полный"); return; }
            if (IsOnion(k))
            {
                if (!CanOnion()) { Say("лука хватит — дальше только мясо (или неси на раму)"); return; }
                if (IsOnion(KindAt(_count.Value - 1))) { Say("лук уже есть — теперь кусок мяса"); return; }
            }
            TakePiece(p, k, cw);
        }

        private void Add(Piece k, int prefab, int count)
        {
            int i = _count.Value;
            if (i >= MaxSlots) return;
            EnsureSrv();
            _srvPrefab[i] = prefab; _srvCount[i] = (byte)Mathf.Clamp(count, 0, 255);
            uint kinds = (_kinds.Value & ~(7u << (i * 3))) | ((uint)k << (i * 3));
            SetPieces(i + 1, kinds);
            Say(IsFull ? $"нанизал ({Name(k)}) — шампур полный: мяса {MeatCount}, лука {OnionCount}. Неси на раму над костром"
                       : $"нанизал ({Name(k)}) — мяса {MeatCount}/{_maxPieces}, лука {OnionCount}" + (IsMeat(k) ? " · дальше кольцо лука" : " · дальше мясо"));
        }

        private void EnsureSrv()
        {
            if (_srvPrefab != null && _srvPrefab.Length == 10) return;
            _srvPrefab = new int[10]; _srvCount = new byte[10];
            for (int i = 0; i < 10; i++) _srvPrefab[i] = -1;
        }

        private void SetPieces(int count, uint kinds)
        {
            _kinds.Value = kinds;
            _count.Value = (byte)Mathf.Clamp(count, 0, MaxSlots);
            if (!base.IsClientInitialized) ShowPieces();                 // выделенный сервер — видом не занимается, но пусть будет верно
        }

        /// <summary>Шаг 3 (жарка) — снять все куски (подали, упали в огонь).</summary>
        [Server]
        public void ServerClear()
        {
            EnsureSrv();
            for (int i = 0; i < _srvPrefab.Length; i++) { _srvPrefab[i] = -1; _srvCount[i] = 0; }
            SetPieces(0, 0);
            ServerResetGrill();
        }

        /// <summary>
        /// Куда целимся. Кусок в таре важнее самой тары (луч сначала входит в полость тары — раньше брался не тот кусок).
        /// Кусок за стенкой чужой тары не берётся.
        /// </summary>
        private void Aim(UseContext ctx, out FoodPiece piece, out Cookware cw)
        {
            piece = null; cw = null;
            Vector3 dir = ctx.Direction.sqrMagnitude > 1e-6f ? ctx.Direction.normalized : transform.forward;
            RaycastHit[] hits = Physics.RaycastAll(ctx.Origin, dir, ToolRay.Reach(_reach), ~0, QueryTriggerInteraction.Collide);
            float dP = float.MaxValue, dC = float.MaxValue;
            foreach (RaycastHit h in hits)
            {
                Collider c = h.collider;
                if (c == null || h.distance < 0.15f) continue;
                if (c.transform.IsChildOf(transform) || c is CharacterController) continue;
                FoodPiece p = c.GetComponentInParent<FoodPiece>();
                if (p != null && !c.isTrigger)
                {
                    if (p.IsConsumed || p.IsHeld || h.distance >= dP) continue;
                    dP = h.distance; piece = p;
                    continue;
                }
                Cookware w = c.GetComponentInParent<Cookware>();
                if (w != null && h.distance < dC) { dC = h.distance; cw = w; }
            }
            if (piece == null) return;
            if (cw == null) return;
            if (dP <= dC + 0.02f || InLoose(cw, piece)) return;           // кусок ближе тары или лежит в ней — берём кусок (тара — откуда)
            piece = null;                                                    // кусок за стенкой — берём из тары
        }

        private void Say(string s)
        {
            if (_log) Debug.Log($"[Шампур] «{name}»: {s}", this);
            ObsHint(s);
        }

        /// <summary>Подсказка над прицелом у того, кто держит (рисует только владелец).</summary>
        [ObserversRpc]
        private void ObsHint(string s)
        {
            _hint = s;
            _hintUntil = Time.time + 3f;
        }

        // ───────────────────────── v171: ЖАРКА ─────────────────────────

        public int CrustAt(int side) => (int)((_crust.Value >> ((side & 3) * 8)) & 0xFFu);
        public float CoreC => _core.Value;
        public int Turn => _turn.Value & 3;
        public float Heat01 => _heat.Value / 255f;
        public float CrustAvg { get { float a = 0f; for (int i = 0; i < 4; i++) a += CrustAt(i); return a * 0.25f; } }
        public int CrustMax { get { int m = 0; for (int i = 0; i < 4; i++) m = Mathf.Max(m, CrustAt(i)); return m; } }
        public int CrustMin { get { int m = 255; for (int i = 0; i < 4; i++) m = Mathf.Min(m, CrustAt(i)); return m; } }
        /// <summary>Побывал на огне (дальше — только на тарелку).</summary>
        public bool IsGrilled => !IsEmpty && (CrustMax > 20 || _core.Value > 40);

        public Doneness Done
        {
            get
            {
                if (!IsGrilled) return Doneness.Raw;
                if (CrustMax >= Coal) return Doneness.Coal;
                if (_core.Value > CoreDryC || CrustMax > GoldMax) return Doneness.Over;
                if (_core.Value < CoreDoneC || CrustMin < GoldMin) return Doneness.Under;
                return Doneness.Done;
            }
        }

        public static string DoneName(Doneness d) => d == Doneness.Done ? "прожарен ✔" : d == Doneness.Under ? "недожарен" : d == Doneness.Over ? "пережарен"
                                                   : d == Doneness.Coal ? "угли" : "сырой";

        /// <summary>Корочка 0..100: все стороны в золотой зоне — 100; бледнее или темнее — меньше.</summary>
        public int CrustScore
        {
            get
            {
                float sum = 0f;
                for (int i = 0; i < 4; i++)
                {
                    int c = CrustAt(i);
                    sum += c < GoldMin ? 100f * c / GoldMin : c <= GoldMax ? 100f : Mathf.Max(0f, 100f - (c - GoldMax) * 100f / (255f - GoldMax));
                }
                return Mathf.RoundToInt(sum * 0.25f);
            }
        }

        /// <summary>Сколько сторон золотые / подгорели (для щупа).</summary>
        public void Sides(out int golden, out int pale, out int dark)
        {
            golden = 0; pale = 0; dark = 0;
            for (int i = 0; i < 4; i++)
            {
                int c = CrustAt(i);
                if (c < GoldMin) pale++; else if (c <= GoldMax) golden++; else dark++;
            }
        }

        /// <summary>Подпись для щупа: что видно снаружи (температуру щуп показывает сам).</summary>
        public string ProbeLabel()
        {
            Sides(out int g, out int pale, out int dark);
            string s = $"шашлык · корочка {g}/4";
            if (dark > 0) s += $" · подгорело {dark}";
            else if (pale > 0 && IsGrilled) s += $" · бледных {pale}";
            if (CrustMax >= Coal) s += " · УГЛИ";
            return s;
        }

        /// <summary>Радиус куска вокруг шампура, м.</summary>
        public float MeatRadius
        {
            get
            {
                if (_pieceMesh == null) return 0.12f;
                Vector3 e = Vector3.Scale(_pieceMesh.bounds.extents, _pieceScale);
                return Mathf.Max(0.04f, Mathf.Max(Mathf.Abs(e.y), Mathf.Abs(e.z)));
            }
        }

        /// <summary>Шампур с мясом, в который воткнули щуп (точка внутри мяса, с запасом). null — нет.</summary>
        public static ShashlikSkewer ProbeAt(Vector3 p)
        {
            ShashlikSkewer best = null; float bd = float.MaxValue;
            for (int i = 0; i < All.Count; i++)
            {
                ShashlikSkewer sk = All[i];
                if (sk == null || sk.IsEmpty || sk.MeatCount == 0) continue;
                Vector3 l = sk.transform.InverseTransformPoint(p);
                float x0 = sk._firstAt - sk._step * 0.8f, x1 = sk._firstAt + (sk._maxPieces - 0.2f) * sk._step;
                if (l.x < x0 || l.x > x1) continue;
                float rad = new Vector2(l.y, l.z).magnitude;
                if (rad > sk.MeatRadius + 0.15f || rad >= bd) continue;
                bd = rad; best = sk;
            }
            return best;
        }

        /// <summary>Луч (камера) проходит через мясо на шампуре ближе maxDist — точка в середине куска. Для щупа.</summary>
        public static bool RayHitMeat(Vector3 origin, Vector3 dir, float maxDist, out Vector3 at)
        {
            at = Vector3.zero;
            if (dir.sqrMagnitude < 1e-6f) return false;
            dir.Normalize();
            float best = float.MaxValue;
            for (int i = 0; i < All.Count; i++)
            {
                ShashlikSkewer sk = All[i];
                if (sk == null || sk.IsEmpty || sk.MeatCount == 0) continue;
                Vector3 a = sk.transform.TransformPoint(new Vector3(sk._firstAt - sk._step * 0.5f, 0f, 0f));
                Vector3 b = sk.transform.TransformPoint(new Vector3(sk._firstAt + (sk._maxPieces - 0.5f) * sk._step, 0f, 0f));
                // ближайшие точки луча и отрезка мяса
                Vector3 u = dir, v = b - a, w0 = origin - a;
                float A = 1f, B = Vector3.Dot(u, v), C = Vector3.Dot(v, v), D = Vector3.Dot(u, w0), E = Vector3.Dot(v, w0);
                float den = A * C - B * B;
                float sc = den > 1e-8f ? (B * E - C * D) / den : 0f;
                float tc = den > 1e-8f ? (A * E - B * D) / den : (C > 1e-8f ? E / C : 0f);
                tc = Mathf.Clamp01(tc);
                sc = Mathf.Max(0f, Vector3.Dot(a + v * tc - origin, u));
                if (sc > maxDist || sc >= best) continue;
                Vector3 pr = origin + u * sc, ps = a + v * tc;
                if ((pr - ps).magnitude > sk.MeatRadius * 1.1f) continue;
                best = sc; at = ps;
            }
            return best < float.MaxValue;
        }

        /// <summary>Рама кладёт шампур к себе / снимает. Сервер.</summary>
        public void ServerSetRack(ShashlikGrillRack rack)
        {
            ServerRack = rack;
            if (rack == null && _heat.Value != 0) _heat.Value = 0;
        }

        /// <summary>R на раме: повернуть на четверть — вниз другая сторона. Сервер.</summary>
        public void ServerTurnStep() => _turn.Value = (byte)((_turn.Value + 1) & 3);

        private void EnsureGrill()
        {
            if (_grillInit) return;
            _grillInit = true;
            for (int i = 0; i < 4; i++) _crustF[i] = CrustAt(i);
            _coreF = _core.Value;
        }

        /// <summary>
        /// Жарится над огнём dt секунд при температуре над колоннами tempC (костёр: без раздува ≈140 °C, с шинами до 240).
        /// Сильнее всего — сторона внизу, бока — вчетверть, верх — чуть. Середина греется от всего. Сервер.
        /// </summary>
        public void ServerGrill(float dt, float tempC)
        {
            if (IsEmpty) { if (_heat.Value != 0) _heat.Value = 0; return; }
            float k = Mathf.Clamp01((tempC - 60f) / 160f);
            byte hb = (byte)Mathf.RoundToInt(k * 255f);
            if (Mathf.Abs(hb - _heat.Value) >= 6 || (hb == 0) != (_heat.Value == 0)) _heat.Value = hb;
            if (k <= 0f) return;
            EnsureGrill();
            int down = Turn;
            uint packed = 0;
            for (int sd = 0; sd < 4; sd++)
            {
                float w = sd == down ? 1f : sd == ((down + 2) & 3) ? 0.06f : 0.22f;
                _crustF[sd] = Mathf.Min(255f, _crustF[sd] + CrustRate * k * w * dt);
                packed |= (uint)Mathf.Clamp(Mathf.FloorToInt(_crustF[sd]), 0, 255) << (sd * 8);
            }
            _coreF = Mathf.Min(130f, _coreF + CoreRate * k * dt);
            if (packed != _crust.Value) _crust.Value = packed;
            byte cb = (byte)Mathf.Clamp(Mathf.FloorToInt(_coreF), 0, 255);
            if (cb != _core.Value) _core.Value = cb;
            if (_log && Time.time >= _grillLogAt)
            {
                _grillLogAt = Time.time + 10f;
                Debug.Log($"[Шампур] «{name}»: жарится {tempC:0} °C · стороны {CrustAt(0)}/{CrustAt(1)}/{CrustAt(2)}/{CrustAt(3)} (внизу {down + 1}) · внутри {_coreF:0} °C → {DoneName(Done)}", this);
            }
        }
        private float _grillLogAt;

        private void ServerResetGrill()
        {
            for (int i = 0; i < 4; i++) _crustF[i] = 0f;
            _coreF = 20f; _grillInit = true;
            _crust.Value = 0; _core.Value = 20; _turn.Value = 0; _heat.Value = 0;
        }

        /// <summary>v184: раскладываем порцию на тарелке, сохраняя состояние каждого куска.</summary>
        private void ServeTo(Cookware cw)
        {
            KroshkaPlate plate = KroshkaPlate.GetOrAdd(cw);
            if (!plate.CanServe()) { Say("поставь свободную тарелку на стол"); return; }
            ShashlikPlate shashlik = ShashlikPlate.GetOrAdd(cw);
            shashlik.RefreshRating();
            if (shashlik.HasPlatedPieces || shashlik.Meat > 0) { Say("на тарелке уже есть шашлык — возьми другую тарелку"); return; }

            Doneness d = Done;
            FoodState st = d == Doneness.Coal ? FoodState.Burnt : d == Doneness.Over ? FoodState.Overcooked
                         : d == Doneness.Under ? FoodState.Undercooked : FoodState.Fried;
            byte cook = _core.Value;
            byte form = (byte)Mathf.Clamp(CrustScore, 0, 100);
            EnsureSrv();
            int n = _count.Value;
            var prefabs = new NetworkObject[n];
            var products = new ProductDef[n];
            for (int i = 0; i < n; i++)
            {
                Piece k = KindAt(i);
                products[i] = ProductOf(k);
                NetworkObject prefab = IsOnion(k) ? _onionPrefab : _meatPrefab;
                if (prefab == null && _srvPrefab[i] >= 0 && InstanceFinder.NetworkManager != null)
                    prefab = InstanceFinder.NetworkManager.GetPrefab(_srvPrefab[i], true);
                if (prefab == null || products[i] == null || prefab.GetComponent<FoodPiece>() == null)
                {
                    Say("для подачи нужен сетевой префаб куска или кольца (меню Шашлык → 7)");
                    return;
                }
                prefabs[i] = prefab;
            }

            var serving = new ShashlikServingPiece[n];
            Quaternion frame = plate.ServingRotation();
            Transform target = cw.transform;
            float radius = plate.Radius();
            int meatCount = MeatCount;
            bool stack = meatCount >= 1 && meatCount <= 3 && OnionCount <= 2;
            int meatIndex = 0, onionIndex = 0;
            float supportTop = float.PositiveInfinity;
            bool served = false;
            try
            {
                for (int i = 0; i < n; i++)
                {
                    NetworkObject nob = Instantiate(prefabs[i], plate.Center(), Quaternion.identity);
                    serving[i].Piece = nob;
                    FoodPiece piece = nob.GetComponent<FoodPiece>();
                    piece.ServerPreset(products[i], st, 100, cook, form);
                    ShashlikPlate.Pin(piece);
                    if (!stack)
                    {
                        Vector3 spot = plate.Surface(plate.ShashlikGridSpot(i, n, frame, radius, out float width));
                        FitServingPiece(piece, spot, frame, Quaternion.identity, width, width);
                    }
                    else if (IsOnion(KindAt(i)))
                    {
                        PlaceServingOnion(piece, plate, frame, radius, meatCount, onionIndex++);
                    }
                    else
                    {
                        float top = PlaceServingMeat(piece, plate, frame, radius, meatCount, meatIndex++, supportTop);
                        supportTop = Mathf.Min(supportTop, top);
                    }
                    serving[i].LocalPosition = target.InverseTransformPoint(piece.transform.position);
                    serving[i].LocalRotation = Quaternion.Inverse(target.rotation) * piece.transform.rotation;
                    serving[i].Scale = piece.transform.localScale;
                    InstanceFinder.ServerManager.Spawn(piece.gameObject);
                    if (!nob.IsSpawned)
                    {
                        Say("кусок не появился — проверь FishNet Default Prefabs");
                        return;
                    }
                    piece.ServerSetCount(Mathf.Max(1, (int)_srvCount[i]));
                }
                cw.ServedShashlik.Clear();
                cw.ServedShashlik.AddRange(serving);
                served = true;
            }
            finally
            {
                if (!served)
                    foreach (ShashlikServingPiece placed in serving)
                    {
                        NetworkObject piece = placed.Piece;
                        if (piece == null) continue;
                        if (piece.IsSpawned) piece.Despawn();
                        else Destroy(piece.gameObject);
                    }
            }
            Say($"на тарелке: мяса {MeatCount}, лука {OnionCount} — {DoneName(d)} (внутри {cook} °C, корочка {form}%)");
            ServerClear();
            shashlik.RefreshRating();
        }

        private static float PlaceServingMeat(FoodPiece piece, KroshkaPlate plate, Quaternion frame, float radius,
            int count, int index, float supportTop)
        {
            bool onTop = index == 2;
            float z = count == 1 || onTop ? 0f : index == 0 ? -0.21f : 0.21f;
            Vector3 offset = new Vector3(onTop ? 0.325f : 0.335f, 0f, z);
            Vector3 spot = plate.Surface(plate.Center() + frame * (radius * offset));
            if (onTop) spot.y += Mathf.Max(0f, supportTop - spot.y) * 0.80f;
            Quaternion angle = onTop ? Quaternion.Euler(-5f, 19f, 10f)
                : index == 0 ? Quaternion.Euler(3f, -16f, -5f) : Quaternion.Euler(-4f, 12f, 5f);
            return FitServingPiece(piece, spot, frame, angle, radius * 0.57f, radius * (onTop ? 0.54f : 0.50f));
        }

        private static void PlaceServingOnion(FoodPiece piece, KroshkaPlate plate, Quaternion frame, float radius,
            int meatCount, int index)
        {
            // Плоскость кольца зависит от осей импортированного меша.
            Vector3 size = KroshkaPlate.ServingBounds(piece.transform, Quaternion.identity).size;
            Vector3 normal = size.x < size.y && size.x < size.z ? Vector3.right
                : size.z < size.y ? Vector3.forward : Vector3.up;
            Vector3 lean = index == 0 ? new Vector3(-0.38f, 0.86f, 0.34f) : new Vector3(0.40f, 0.74f, -0.53f);
            Quaternion angle = Quaternion.FromToRotation(normal, lean.normalized);
            Vector3 offset = new Vector3(index == 0 ? 0.20f : 0.49f, 0f, index == 0 ? -0.02f : 0.04f);
            Vector3 spot = plate.Surface(plate.Center() + frame * (radius * offset));
            if (meatCount >= 2) spot.y += radius * (index == 0 ? 0.07f : 0.16f);
            FitServingPiece(piece, spot, frame, angle, radius * 0.35f, radius * 0.35f);
        }

        private static float FitServingPiece(FoodPiece piece, Vector3 spot, Quaternion frame, Quaternion angle, float width, float depth)
        {
            Transform tr = piece.transform;
            Bounds bounds = KroshkaPlate.ServingBounds(tr, angle);
            float fitX = width / Mathf.Max(0.001f, bounds.size.x);
            float fitZ = depth / Mathf.Max(0.001f, bounds.size.z);
            float scale = Mathf.Min(1f, Mathf.Min(fitX, fitZ));
            Vector3 bottom = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
            Quaternion rotation = frame * angle;
            tr.localScale *= scale;
            tr.SetPositionAndRotation(spot + frame * (Vector3.up * 0.003f - bottom * scale), rotation);
            Rigidbody body = piece.GetComponent<Rigidbody>();
            if (body != null) { body.position = tr.position; body.rotation = rotation; }
            return spot.y + 0.003f + bounds.size.y * scale;
        }

        /// <summary>Дымок от жарящегося мяса (у каждого игрока свой, по жару с сервера).</summary>
        private void Update()
        {
            if (!base.IsClientInitialized || _heat.Value == 0 || IsEmpty || Time.time < _wispAt) return;
            float k = Heat01;
            float crust = CrustAvg;
            _wispAt = Time.time + Mathf.Lerp(0.6f, 0.12f, k) * (crust > GoldMax ? 0.6f : 1f);
            int n = _count.Value;
            int i = Random.Range(0, n);
            float x = _firstAt + (n > 1 ? i / (float)(n - 1) : 0.5f) * (_maxPieces - 1) * _step;
            Vector3 at = transform.TransformPoint(new Vector3(x, 0f, 0f)) + Vector3.up * (MeatRadius * 0.6f);
            float dark = Mathf.Clamp01((crust - 150f) / 90f);
            Color col = Color.Lerp(new Color(0.86f, 0.84f, 0.82f, 0.35f), new Color(0.22f, 0.20f, 0.19f, 0.55f), dark);
            CCHeatFx.Wisp(at, Vector3.up * Random.Range(0.35f, 0.6f) + Random.insideUnitSphere * 0.08f, MeatRadius * Random.Range(0.7f, 1.2f), col, Random.Range(1.2f, 2f));
        }

        // ───────────────────────── вид ─────────────────────────

        private BoxCollider _box;
        private Vector3 _boxSize;
        private bool _boxCached;

        /// <summary>v171: с мясом коллайдер шампура — по мясу (F по куску на раме берёт шампур, лежит на кусках), пустой — по стержню.</summary>
        private void FitBox()
        {
            if (!_boxCached) { _boxCached = true; _box = GetComponent<BoxCollider>(); if (_box != null) _boxSize = _box.size; }
            if (_box == null) return;
            Vector3 want = _boxSize;
            if (_count.Value > 0)
            {
                float d = MeatRadius * 1.8f;
                want = new Vector3(_boxSize.x, Mathf.Max(_boxSize.y, d), Mathf.Max(_boxSize.z, d));
            }
            if (_box.size != want) _box.size = want;
        }

        private void ShowPieces()
        {
            FitBox();
            int slots = MaxSlots;
            if (_shown == null || _shown.Length != slots) { _shown = new Transform[slots]; _shownType = new int[slots]; }
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            Resolve();
            int n = Mathf.Min(_count.Value, slots);

            // ширина каждого вдоль шампура: мясо — шаг, кольцо — его толщина; всё вместе не длиннее места под мясо
            float onionW = OnionWidth();
            float total = 0f;
            for (int i = 0; i < n; i++) total += IsOnion(KindAt(i)) ? onionW : _step;
            float span = _maxPieces * _step;
            float k = total > span && total > 1e-4f ? span / total : 1f;
            float x = _firstAt - _step * 0.5f;
            int meatIdx = 0;

            for (int i = 0; i < slots; i++)
            {
                Piece kind = i < n ? KindAt(i) : Piece.None;
                int want = kind == Piece.None ? 0 : IsOnion(kind) ? (OnionLook() != null || _onionMesh != null ? 2 : 3) : (_pieceMesh != null ? 1 : 0);
                // v172: кольцо было собрано из вида, меш которого уже уничтожен (огрызок луковицы) — собрать заново
                if (_shownType[i] == 2 && _shown[i] != null && !SlotAlive(_shown[i])) _shownType[i] = -1;
                if (_shownType[i] != want || (want != 0 && _shown[i] == null))
                {
                    if (_shown[i] != null) DestroySlot(_shown[i]);
                    _shown[i] = want == 1 ? BuildMeat(i) : want == 2 ? BuildOnion(i) : want == 3 ? BuildTorus(i) : null;
                    _shownType[i] = want;
                }
                if (_shown[i] == null) continue;
                bool on = kind != Piece.None;
                _shown[i].gameObject.SetActive(on);
                if (!on) continue;

                float w = (IsOnion(kind) ? onionW : _step) * k;
                Vector3 lp = new Vector3(x + w * 0.5f, 0f, 0f);
                x += w;
                if (IsMeat(kind))
                {
                    _shown[i].localPosition = lp;
                    _shown[i].localRotation = Quaternion.Euler((meatIdx % 2 == 0 ? 12f : -16f) + meatIdx * 37f, 0f, 0f);   // v157: куски повёрнуты вразнобой
                    meatIdx++;
                }
                else
                {
                    _shown[i].localPosition = lp;
                    _shown[i].localRotation = Quaternion.Euler(i * 53f, 0f, 0f);
                }
                Paint(_shown[i], kind);
            }
        }

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor"), ColorId = Shader.PropertyToID("_Color"),
                                    DonenessId = Shader.PropertyToID("_Doneness"), BurntId = Shader.PropertyToID("_Burnt"), AmountId = Shader.PropertyToID("_Amount");

        /// <summary>
        /// Цвет куска: СВОЙ цвет материала (мясо — мясное, жир — белый, лук — свой) × маринад × жарка.
        /// v171: раньше мясу ставился почти белый цвет поверх материала — мясо на шампуре было белым.
        /// </summary>
        private void Paint(Transform slot, Piece kind)
        {
            Material coat = ShashlikMarinadeLook.MaterialOf(CoatOf(kind));
            float crust = CrustAvg;
            foreach (Renderer r in slot.GetComponentsInChildren<Renderer>(true))
            {
                if (!_ownMats.TryGetValue(r, out Material[] own)) { own = ShashlikMarinadeLook.OwnOf(r.sharedMaterials); _ownMats[r] = own; }
                ShashlikMarinadeLook.Apply(r, own, coat);
                for (int i = 0; i < own.Length; i++)
                {
                    Material m = own[i];
                    if (m == null) continue;
                    Color b = m.HasProperty(BaseColorId) ? m.GetColor(BaseColorId) : m.HasProperty(ColorId) ? m.GetColor(ColorId) : Color.white;
                    Color c = Grill(Mul(b, KindMul(kind)), crust);
                    r.GetPropertyBlock(_mpb, i);
                    _mpb.SetColor(BaseColorId, c);
                    _mpb.SetColor(ColorId, c);
                    if (m.HasProperty(DonenessId)) _mpb.SetFloat(DonenessId, Mathf.Clamp01(crust / GoldMax));
                    if (m.HasProperty(BurntId)) _mpb.SetFloat(BurntId, Mathf.Clamp01((crust - GoldMax) / (255f - GoldMax)));
                    r.SetPropertyBlock(_mpb, i);
                }
                if (coat != null)
                {
                    // маринад подсыхает на огне: блеск и соль уходят, перец остаётся
                    r.GetPropertyBlock(_mpb, own.Length);
                    _mpb.SetFloat(AmountId, Mathf.Lerp(1f, 0.35f, Mathf.Clamp01(crust / 160f)));
                    r.SetPropertyBlock(_mpb, own.Length);
                }
            }
        }

        private static Color Mul(Color a, Color b) => new Color(a.r * b.r, a.g * b.g, a.b * b.b, a.a);

        /// <summary>Маринад чуть меняет цвет мяса: промаринованное темнее, перемаринованное бледнее и серее.</summary>
        private static Color KindMul(Piece k) => k == Piece.Marinated ? new Color(0.90f, 0.84f, 0.80f)
                                              : k == Piece.InMarinade ? new Color(0.96f, 0.92f, 0.90f)
                                              : k == Piece.Over ? new Color(1.02f, 1.05f, 1.06f)
                                              : Color.white;

        /// <summary>Жарка: свой цвет → золотисто-коричневый → тёмный → угли (по корочке 0..255).</summary>
        public static Color Grill(Color raw, float crust)
        {
            Color gold = new Color(0.68f, 0.42f, 0.19f, raw.a), dark = new Color(0.33f, 0.20f, 0.11f, raw.a), coal = new Color(0.07f, 0.06f, 0.05f, raw.a);
            if (crust <= 0.5f) return raw;
            if (crust < 128f) return Color.Lerp(raw, gold, crust / 128f * 0.85f);
            if (crust < 200f) return Color.Lerp(Color.Lerp(raw, gold, 0.85f), dark, (crust - 128f) / 72f);
            return Color.Lerp(dark, coal, Mathf.Clamp01((crust - 200f) / 50f));
        }

        private static ShashlikMarinadeLook.Coat CoatOf(Piece k) => k == Piece.InMarinade ? ShashlikMarinadeLook.Coat.MeatIn
                                                             : k == Piece.Marinated ? ShashlikMarinadeLook.Coat.MeatMarinated
                                                             : k == Piece.Over ? ShashlikMarinadeLook.Coat.MeatOver
                                                             : k == Piece.OnionMarinated ? ShashlikMarinadeLook.Coat.Onion
                                                             : ShashlikMarinadeLook.Coat.None;


        private static bool SlotAlive(Transform t)
        {
            foreach (MeshFilter mf in t.GetComponentsInChildren<MeshFilter>(true)) if (mf.sharedMesh == null) return false;
            return true;
        }

        private void DestroySlot(Transform t)
        {
            foreach (Renderer r in t.GetComponentsInChildren<Renderer>(true)) _ownMats.Remove(r);
            Destroy(t.gameObject);
        }

        private Transform BuildMeat(int i)
        {
            var go = new GameObject("ShashlikPiece" + i);
            go.transform.SetParent(transform, false);
            go.transform.localScale = _pieceScale;
            go.AddComponent<MeshFilter>().sharedMesh = _pieceMesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            if (_pieceMaterials != null && _pieceMaterials.Length > 0) mr.sharedMaterials = _pieceMaterials;
            go.SetActive(false);
            return go.transform;
        }

        // ── кольцо лука ──

        private static FoodLookCache.Look _ringLook;
        private static ushort _ringFor;
        private static float _ringTryAt;

        private static FoodLookCache.Look _prefabRing;
        private static NetworkObject _prefabRingFrom;

        /// <summary>
        /// Вид кольца лука на шампуре. v172: в первую очередь — ПРЕФАБ КОЛЬЦА (Slice Prefabs луковицы, ставит меню Шашлык → 7):
        /// он есть у всех игроков всегда. Раньше брался «самый маленький вид лука, что видели в игре» — а это оказывался
        /// последний огрызок разрезанной луковицы: его меш (срез) уничтожается вместе с луковицей → кольцо невидимое.
        /// </summary>
        private FoodLookCache.Look OnionLook()
        {
            if (_onionPrefab != null)
            {
                if (_prefabRingFrom != _onionPrefab || _prefabRing == null) { _prefabRing = LookOf(_onionPrefab.gameObject); _prefabRingFrom = _onionPrefab; }
                if (_prefabRing != null) return _prefabRing;
            }
            if (_onion == null) return null;
            if (_ringLook != null && _ringFor == _onion.Id && LookAlive(_ringLook)) return _ringLook;
            _ringLook = null;
            if (Time.time < _ringTryAt) return null;
            _ringTryAt = Time.time + 2f;
            FoodLookCache.Look best = null;
            for (int s = 0; s < 6; s++)
            {
                FoodLookCache.Look l = FoodLookCache.Get(_onion.Id, s);
                if (l == null) break;
                if (l.Count > 2 || !LookAlive(l)) continue;                // целая луковица и её огрызки (срез) — не кольцо
                if (best == null || l.Size < best.Size) best = l;
            }
            if (best != null) { _ringLook = best; _ringFor = _onion.Id; }
            return _ringLook;
        }

        /// <summary>Меши вида живы и это не срез луковицы (меш среза — временный, «… (срез)»).</summary>
        private static bool LookAlive(FoodLookCache.Look l)
        {
            if (l == null || l.Parts == null || l.Parts.Length == 0) return false;
            foreach (FoodLookCache.Part p in l.Parts)
                if (p.Mesh == null || (p.Mesh.name != null && p.Mesh.name.EndsWith("(срез)"))) return false;
            return true;
        }

        /// <summary>Вид префаба (как FoodLookCache.Note): меши и материалы относительно корня + масштаб корня.</summary>
        private static FoodLookCache.Look LookOf(GameObject go)
        {
            if (go == null) return null;
            Transform root = go.transform;
            var parts = new List<FoodLookCache.Part>();
            foreach (MeshFilter mf in go.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                MeshRenderer mr = mf.GetComponent<MeshRenderer>();
                if (mr == null || !mr.enabled) continue;
                Matrix4x4 rel = root.worldToLocalMatrix * mf.transform.localToWorldMatrix;
                parts.Add(new FoodLookCache.Part { Mesh = mf.sharedMesh, Mats = mr.sharedMaterials, Pos = rel.GetColumn(3), Rot = rel.rotation, Scale = rel.lossyScale });
            }
            if (parts.Count == 0) return null;
            return new FoodLookCache.Look { Parts = parts.ToArray(), RootScale = root.lossyScale, Count = 1, Size = 0.1f };
        }

        /// <summary>Толщина кольца вдоль шампура, м.</summary>
        private float OnionWidth()
        {
            Mesh m = _onionMesh;
            if (m != null) return Mathf.Max(0.01f, Mathf.Min(m.bounds.size.x, Mathf.Min(m.bounds.size.y, m.bounds.size.z)) + 0.01f);
            FoodLookCache.Look l = OnionLook();
            if (l != null && RingBounds(l, out Bounds b))
            {
                Vector3 s = b.size;
                return Mathf.Clamp(Mathf.Min(s.x, Mathf.Min(s.y, s.z)) + 0.01f, 0.01f, _step);
            }
            return _step * _onionWidth;
        }

        /// <summary>Габарит кольца в мире (без поворота куска), м.</summary>
        private static bool RingBounds(FoodLookCache.Look l, out Bounds b)
        {
            b = new Bounds();
            bool any = false;
            foreach (FoodLookCache.Part p in l.Parts)
            {
                if (p.Mesh == null) continue;
                Matrix4x4 m = Matrix4x4.Scale(l.RootScale) * Matrix4x4.TRS(p.Pos, p.Rot, p.Scale);
                Bounds mb = p.Mesh.bounds;
                for (int c = 0; c < 8; c++)
                {
                    Vector3 v = mb.center + Vector3.Scale(mb.extents, new Vector3((c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1, (c & 4) == 0 ? -1 : 1));
                    Vector3 w = m.MultiplyPoint3x4(v);
                    if (!any) { b = new Bounds(w, Vector3.zero); any = true; } else b.Encapsulate(w);
                }
            }
            return any;
        }

        private Transform BuildOnion(int i)
        {
            if (_onionMesh == null && OnionLook() == null) return BuildTorus(i);
            var holder = new GameObject("ShashlikOnion" + i);
            holder.transform.SetParent(transform, false);
            var inner = new GameObject("Ring");
            inner.transform.SetParent(holder.transform, false);
            Vector3 ps = transform.lossyScale;
            Vector3 inv = new Vector3(1f / Mathf.Max(1e-4f, ps.x), 1f / Mathf.Max(1e-4f, ps.y), 1f / Mathf.Max(1e-4f, ps.z));
            Bounds b;
            if (_onionMesh != null)
            {
                var go = new GameObject("Mesh");
                go.transform.SetParent(inner.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = _onionMesh;
                MeshRenderer mr = go.AddComponent<MeshRenderer>();
                if (_onionMaterials != null && _onionMaterials.Length > 0) mr.sharedMaterials = _onionMaterials;
                inner.transform.localScale = inv;
                b = _onionMesh.bounds;
            }
            else
            {
                FoodLookCache.Look l = OnionLook();
                foreach (FoodLookCache.Part p in l.Parts)
                {
                    if (p.Mesh == null) continue;
                    var go = new GameObject("Part");
                    go.transform.SetParent(inner.transform, false);
                    go.transform.localPosition = p.Pos;
                    go.transform.localRotation = p.Rot;
                    go.transform.localScale = p.Scale;
                    go.AddComponent<MeshFilter>().sharedMesh = p.Mesh;
                    MeshRenderer mr = go.AddComponent<MeshRenderer>();
                    mr.sharedMaterials = ShashlikMarinadeLook.OwnOf(p.Mats);
                }
                inner.transform.localScale = Vector3.Scale(l.RootScale, inv);
                RingBounds(l, out b);
                // RingBounds — уже в мировых метрах (с масштабом куска); переводим центр в метры шампура
                b = new Bounds(Vector3.Scale(b.center, inv), Vector3.Scale(b.size, inv));
                inner.transform.localRotation = ThinToX(b.size);
                inner.transform.localPosition = -(inner.transform.localRotation * b.center);
                holder.SetActive(false);
                return holder.transform;
            }
            // свой меш: габарит в его координатах × масштаб
            Vector3 sz = Vector3.Scale(b.size, inner.transform.localScale);
            Vector3 ctr = Vector3.Scale(b.center, inner.transform.localScale);
            inner.transform.localRotation = ThinToX(sz);
            inner.transform.localPosition = -(inner.transform.localRotation * ctr);
            holder.SetActive(false);
            return holder.transform;
        }

        /// <summary>Поворот: самая тонкая ось кольца — вдоль шампура (X), шампур проходит через дырку.</summary>
        private static Quaternion ThinToX(Vector3 size)
        {
            if (size.x <= size.y && size.x <= size.z) return Quaternion.identity;
            if (size.y <= size.z) return Quaternion.FromToRotation(Vector3.up, Vector3.right);
            return Quaternion.FromToRotation(Vector3.forward, Vector3.right);
        }

        private static Mesh _torus;
        private static Material _torusMat;

        /// <summary>Нет вида кольца (никто ещё не резал лук у этого игрока) — кольцо кодом.</summary>
        private Transform BuildTorus(int i)
        {
            var go = new GameObject("ShashlikOnionRing" + i);
            go.transform.SetParent(transform, false);
            float r = 0.12f;
            if (_pieceMesh != null)
            {
                Vector3 s = Vector3.Scale(_pieceMesh.bounds.size, _pieceScale);
                r = Mathf.Max(0.03f, Mathf.Max(s.y, s.z) * 0.45f);
            }
            if (_torus == null) _torus = Torus(1f, 0.16f, 28, 10);
            go.transform.localScale = new Vector3(r, r, r);
            go.AddComponent<MeshFilter>().sharedMesh = _torus;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            if (_torusMat == null)
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Lit");
                if (sh == null) sh = Shader.Find("Standard");
                if (sh != null)
                {
                    _torusMat = new Material(sh) { name = "Кольцо лука (код)", hideFlags = HideFlags.DontSave };
                    Color c = new Color(0.95f, 0.90f, 0.86f);
                    if (_torusMat.HasProperty("_BaseColor")) _torusMat.SetColor("_BaseColor", c);
                    if (_torusMat.HasProperty("_Color")) _torusMat.SetColor("_Color", c);
                }
            }
            if (_torusMat != null) mr.sharedMaterial = _torusMat;
            go.SetActive(false);
            return go.transform;
        }

        /// <summary>Тор вокруг оси X, радиус R, трубка r.</summary>
        private static Mesh Torus(float R, float r, int seg, int side)
        {
            var v = new List<Vector3>(); var nrm = new List<Vector3>(); var t = new List<int>();
            for (int i = 0; i <= seg; i++)
            {
                float a = i / (float)seg * Mathf.PI * 2f;
                Vector3 c = new Vector3(0f, Mathf.Cos(a), Mathf.Sin(a)) * R;
                Vector3 radial = c.normalized;
                for (int j = 0; j <= side; j++)
                {
                    float b = j / (float)side * Mathf.PI * 2f;
                    Vector3 n = radial * Mathf.Cos(b) + Vector3.right * Mathf.Sin(b) * 0.6f;
                    n.Normalize();
                    v.Add(c + radial * (Mathf.Cos(b) * r) + Vector3.right * (Mathf.Sin(b) * r * 0.6f));
                    nrm.Add(n);
                }
            }
            int row = side + 1;
            for (int i = 0; i < seg; i++)
                for (int j = 0; j < side; j++)
                {
                    int a0 = i * row + j, a1 = a0 + 1, b0 = a0 + row, b1 = b0 + 1;
                    t.Add(a0); t.Add(b0); t.Add(a1);
                    t.Add(a1); t.Add(b0); t.Add(b1);
                }
            var m = new Mesh { name = "Кольцо лука (тор)", hideFlags = HideFlags.DontSave };
            m.SetVertices(v); m.SetNormals(nrm); m.SetTriangles(t, 0);
            m.RecalculateBounds();
            return m;
        }

        // ───────────────────────── в руке ─────────────────────────

        public override void UpdateHeldPose(Transform handAnchor)
        {
            _look.Pose(handAnchor);
            base.UpdateHeldPose(handAnchor);
        }

        public override void ServerOnDrop(PlayerHand hand, Vector3 tossDirection, float force = 0f)
        {
            _look.Release();
            base.ServerOnDrop(hand, tossDirection, force);
        }

        public override void ServerOnPickup(PlayerHand hand)
        {
            base.ServerOnPickup(hand);
            ServerRack = null;                                   // сняли с рамы — не жарится
            if (_heat.Value != 0) _heat.Value = 0;
        }

        private void OnGUI()
        {
            if (!base.IsOwner || !_look.Held || Event.current.type != EventType.Repaint) return;
            string s = Time.time < _hintUntil && !string.IsNullOrEmpty(_hint) ? _hint
                     : IsGrilled ? $"шампур жареный — ЛКМ по тарелке: снять куски на тарелку"
                     : IsFull ? $"шампур полный (мяса {MeatCount}, лука {OnionCount}) — неси на раму над костром · ПКМ по таре — снять"
                     : $"мяса {MeatCount}/{_maxPieces}, лука {OnionCount} · ЛКМ по куску мяса / кольцу лука — нанизать (по таре — само по очереди) · ПКМ по таре — снять";
            GUI.Label(new Rect(Screen.width * 0.5f - 300f, Screen.height * 0.66f, 600f, 24f), s);
        }

#if UNITY_EDITOR
        public void EditorSetup(Mesh pieceMesh, Material[] mats, Vector3 pieceScale, float firstAt, float step, int maxPieces)
        {
            _pieceMesh = pieceMesh; _pieceMaterials = mats; _pieceScale = pieceScale;
            _firstAt = firstAt; _step = step; _maxPieces = Mathf.Clamp(maxPieces, 1, 6);
            UnityEditor.EditorUtility.SetDirty(this);
        }

        public void EditorSetupOnion(Mesh mesh, Material[] mats)
        {
            _onionMesh = mesh; _onionMaterials = mats;
            UnityEditor.EditorUtility.SetDirty(this);
        }

        public void EditorSetupServe(NetworkObject meat, NetworkObject onion)
        {
            _meatPrefab = meat; _onionPrefab = onion;
            UnityEditor.EditorUtility.SetDirty(this);
        }

        public float EditorFirstAt => _firstAt;
        public float EditorStep => _step;
        public Mesh EditorPieceMesh => _pieceMesh;
        public Vector3 EditorPieceScale => _pieceScale;
#endif
    }
}
