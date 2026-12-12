using System.Collections.Generic;
using CatCooks.Food.Tools;
using FishNet.Connection;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;
using KR = CatCooks.Food.CookRecipeBook.Kroshka;

namespace CatCooks.Food
{
    /// <summary>
    /// КРОШКА-КАРТОШКА — компонент на префабе целой картошки (рядом с Food Piece и Food Sliceable).
    ///
    /// v179 — НАДРЕЗ: печёную картошку (Запечённое, Недоготовлено, Сгорело) пила не режет кружками, а надрезает
    ///   сверху вдоль: штрих — +NotchStep глубины. 50–80 % — «надрезана»; глубже — насквозь, «Картошка развалилась».
    ///   v181: до раскрытия надрез НЕ рисуется (никакой тёмной полоски) — глубина только на шкале подсказки.
    /// v181 — НАЧИНКА МАСТЕРКОМ (картошка лежит, мастерок в руке):
    ///   • ПКМ мастерком по надрезанной — раскрыть две «скорлупки». Мелкий надрез — дорежь. Развалившаяся — плашмя.
    ///   • ЛКМ мастерком по ведру с маслом — набрать; ПКМ по раскрытой картошке — кинуть 1 порцию (остальное в мастерке).
    ///     Масла больше 2 — «Картошка в масле».
    ///   • ПКМ мастерком по картошке с маслом — размять (3 раза).
    ///   • ЛКМ по таре с тёртым сыром — набрать; ПКМ по картошке — 1 порция. Горячая (до HotSeconds после духовки) — плавится;
    ///     остывшая — «Сыр не расплавился».
    ///   • Масло + размято + сыр → продукт «Крошка-картошка».
    ///   Бросок мастерком — общий механизм IScoopReceiver (как специи на рёбра); раскрыть/размять — перехват ПКМ мастерка
    ///   (ScoopItem.ClaimRmb, цепочкой — котлеты не ломаются).
    /// v181 — УСТОЙЧИВОСТЬ (сервер): печёная картошка, отпущенная из руки, СТАВИТСЯ перед котом надрезом вверх
    ///   (вдоль взгляда) и лежит кинематикой — не катится, не прыгает, сторож тела её не телепортирует.
    ///   Брошенная — долетает, а когда успокоится, встаёт надрезом вверх там, где упала. Опора ушла — падает и снова встаёт.
    /// v182 — ПОДАЧА: отпустил готовую картошку возле тарелки (Kroshka Plate) — ложится НА тарелку надрезом вверх и
    ///   едет с ней (несёшь тарелку — картошка не падает). Тарелка её не «глотает» в порции — считает звёзды (KroshkaPlate).
    /// Состояние — SyncVar: видят все и опоздавшие. Логика — на сервере.
    /// </summary>
    public sealed class KroshkaPotato : NetworkBehaviour, IScoopReceiver, IFoodPutHandler
    {
        /// <summary>Стадия надреза.</summary>
        public const byte Whole = 0, Shallow = 1, Notched = 2, Broken = 3;
        /// <summary>Флаги ошибок (для оценки).</summary>
        public const byte FlagOily = 1, FlagCold = 2, FlagCheeseBeforeMash = 4;

        [SerializeField] private float _reach = 3.5f;
        [Tooltip("Насколько впереди кота ставится отпущенная печёная картошка, м.")]
        [SerializeField] private float _placeAhead = 0.7f;
        [SerializeField] private bool _log = true;

        private readonly SyncVar<byte> _depth = new SyncVar<byte>(0);          // глубина надреза × 200
        private readonly SyncVar<byte> _stage = new SyncVar<byte>(Whole);
        private readonly SyncVar<bool> _open = new SyncVar<bool>(false);
        private readonly SyncVar<byte> _butter = new SyncVar<byte>(0);
        private readonly SyncVar<byte> _mash = new SyncVar<byte>(0);
        private readonly SyncVar<byte> _cheese = new SyncVar<byte>(0);
        private readonly SyncVar<byte> _flags = new SyncVar<byte>(0);
        private readonly SyncVar<bool> _done = new SyncVar<bool>(false);
        // v182: на какой тарелке лежит и где (в осях тарелки)
        private readonly SyncVar<NetworkObject> _plate = new SyncVar<NetworkObject>();
        private readonly SyncVar<Vector3> _plateLocal = new SyncVar<Vector3>();
        private readonly SyncVar<Quaternion> _plateRot = new SyncVar<Quaternion>();
        private readonly SyncVar<Vector3> _plateBaseScale = new SyncVar<Vector3>();

        /// <summary>v182: все картофелины (тарелки ищут свои).</summary>
        public static readonly List<KroshkaPotato> All = new List<KroshkaPotato>();
        private Collider[] _cols;
        private bool _colsOff;
        private bool _scaledForServing;

        private FoodPiece _food;
        private Rigidbody _rb;
        private Vector3 _lc, _le;
        private bool _alongX, _measured;
        private float _acc, _hotAt = -999f, _hotCheckAt, _mashAt;

        // устойчивость (сервер)
        private const byte ModeFree = 0, ModeHeld = 1, ModePlaced = 2, ModeSettle = 3, ModePlated = 4;
        private byte _mode;
        private PlayerHand _lastHand;
        private float _supportAt, _settleFrom, _calm;
        private static readonly RaycastHit[] s_hits = new RaycastHit[16];

        // вид
        private Transform _shellA, _shellB, _mound;
        private Renderer _moundR;
        private MaterialPropertyBlock _mpb;
        private readonly List<Renderer> _body = new List<Renderer>();
        private int _shownKey = -1;
        private static Material s_flesh;

        // продукты
        private static ProductDef s_butter, s_cheese, s_done;
        private static float s_resolveAt;

        // подсказка и мастерок (у себя)
        private static KroshkaPotato s_aim;
        private static int s_frame = -1;
        private static float s_aimAt, s_clickAt, s_msgUntil;
        private static string s_msg;
        private static GUIStyle s_style;
        private static System.Func<Camera, bool> s_prevRmb, s_ourRmb;
        private static bool s_inClaim;

        public float Depth01 => _depth.Value / 200f;
        public byte Stage => _stage.Value;
        public bool IsNotched => _stage.Value == Notched;
        public bool IsBroken => _stage.Value == Broken;
        public bool IsOpen => _open.Value;
        public int Butter => _butter.Value;
        public bool Mashed => _mash.Value >= KR.MashPresses;
        public int Cheese => _cheese.Value;
        public byte Flags => _flags.Value;
        public bool IsDone => _done.Value;
        public FoodPiece Food => _food;
        /// <summary>v182: тарелка, на которой лежит (NetworkObject тарелки) или null.</summary>
        public NetworkObject PlateNob => _plate.Value;
        internal int ServingSlot { get; private set; } = -1;

        /// <summary>Пила режет НАДРЕЗ (а не кружки): картошка печёная.</summary>
        public bool WantsCut
        {
            get
            {
                if (_food == null || _food.IsConsumed) return false;
                FoodState s = _food.State;
                return s == FoodState.Baked || s == FoodState.Undercooked || s == FoodState.Burnt || s == FoodState.Overcooked;
            }
        }

        /// <summary>Печёная (или уже раскрыта/готова) — её правила: мастерок, устойчивость.</summary>
        public bool IsKroshka => WantsCut || _open.Value || _done.Value;

        /// <summary>Ещё можно резать: не насквозь и не раскрыта.</summary>
        public bool CanNotch => WantsCut && _stage.Value != Broken && !_open.Value;
        public float SecondsPerStep => KR.NotchSeconds;
        public string CutLabel => _open.Value ? "раскрыта — резать нечего" : $"надрез {Depth01 * 100f:0}% (нужно {KR.CutMin * 100f:0}–{KR.CutMax * 100f:0}%)";

        private void Awake()
        {
            _food = GetComponent<FoodPiece>();
            _rb = GetComponent<Rigidbody>();
            _cols = GetComponentsInChildren<Collider>(true);
            Measure();
        }

        private void OnEnable() { if (!All.Contains(this)) All.Add(this); }
        private void OnDisable() { All.Remove(this); }

        public override void OnStartNetwork()
        {
            base.OnStartNetwork();
            RefreshLook();
        }

        public override void OnStopNetwork()
        {
            RestoreServingScale();
            ServingSlot = -1;
            base.OnStopNetwork();
        }

        // ───────────────────────── сервер: надрез ─────────────────────────

        [Server]
        public void ServerNotchStep()
        {
            if (!CanNotch) return;
            float d = Mathf.Min(1.27f, Depth01 + KR.NotchStep);
            _depth.Value = (byte)Mathf.RoundToInt(d * 200f);
            byte was = _stage.Value;
            byte now = d > KR.CutMax ? Broken : d >= KR.CutMin ? Notched : Shallow;
            if (now != was)
            {
                _stage.Value = now;
                Say(now == Broken ? $"✖ прорезал НАСКВОЗЬ ({d * 100f:0}%) — «{KR.Broken}» (развалилась на половинки)"
                  : now == Notched ? $"✔ надрезана на {d * 100f:0}% — хватит, отпусти пилу. Мастерком ПКМ — раскрыть"
                  : $"надрез {d * 100f:0}% — мелко, ещё");
            }
        }

        [Server]
        public void ServerNotchWork(float seconds)
        {
            _acc += seconds;
            while (_acc >= KR.NotchSeconds && CanNotch)
            {
                _acc -= KR.NotchSeconds;
                ServerNotchStep();
            }
        }

        public void ServerStopWork() => _acc = 0f;

        public Vector3 CutPoint() => transform.TransformPoint(_lc + Vector3.up * _le.y);

        // ───────────────────────── мастерок: ПКМ — раскрыть / размять ─────────────────────────

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void HookScoop()
        {
            if (s_ourRmb == null) s_ourRmb = OurRmb;
            if (ScoopItem.ClaimRmb == s_ourRmb) return;
            s_prevRmb = ScoopItem.ClaimRmb;                                      // котлеты (и кто ещё) — по цепочке
            ScoopItem.ClaimRmb = s_ourRmb;
        }

        private static bool OurRmb(Camera cam)
        {
            if (s_inClaim) return false;
            s_inClaim = true;
            try
            {
                if (ClaimTrowel(cam)) return true;
                return s_prevRmb != null && s_prevRmb(cam);
            }
            finally { s_inClaim = false; }
        }

        /// <summary>У себя, мастерок в руке: прицел на лежащую печёную картошку — ПКМ раскрывает / разминает (не бросок).</summary>
        private static bool ClaimTrowel(Camera cam)
        {
            if (cam == null) return false;
            KroshkaPotato k = AimRay(cam);
            if (k == null || k._food == null || k._food.IsHeld || !k.IsKroshka) return false;
            // раскрытая: масло и сыр — БРОСКОМ мастерка (IScoopReceiver); перехват — только размять
            bool claim = !k._open.Value || (!k._done.Value && k._butter.Value > 0 && !k.Mashed);
            if (!claim) return false;
            if (Input.GetMouseButtonDown(1) && Time.time >= s_clickAt)
            {
                s_clickAt = Time.time + 0.15f;
                k.CmdTrowel();
            }
            return true;
        }

        private static KroshkaPotato AimRay(Camera cam)
        {
            Ray ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            if (!Physics.Raycast(ray, out RaycastHit h, 4f, ~0, QueryTriggerInteraction.Ignore) || h.collider == null) return null;
            return h.collider.GetComponentInParent<KroshkaPotato>();
        }

        [ServerRpc(RequireOwnership = false)]
        private void CmdTrowel(NetworkConnection conn = null)
        {
            PlayerHand hand = HandOf(conn);
            if (hand == null || _food == null || _food.IsConsumed || _food.ServerHolder != null) return;
            if (!(hand.HeldItem is ScoopItem)) { Tell(conn, "нужен мастерок в руке"); return; }
            if ((hand.transform.position - transform.position).sqrMagnitude > (_reach + 1f) * (_reach + 1f)) return;
            if (!IsKroshka) return;
            Resolve();

            if (!_open.Value)
            {
                if (_stage.Value == Whole) { Tell(conn, "сначала надрежь сверху пилой (50–80 %), потом раскрывай"); return; }
                if (_stage.Value == Shallow) { Tell(conn, $"надрез мелкий ({Depth01 * 100f:0}%) — не раскрыть, дорежь пилой до {KR.CutMin * 100f:0}%"); return; }
                _open.Value = true;
                Tell(conn, _stage.Value == Broken ? "развалившаяся раскрыта плашмя — начинять можно, но не красиво"
                                                  : "✔ раскрыта! Набери мастерком масло (ЛКМ по ведру) и ПКМ — кинь в картошку");
                RefreshLook();
                return;
            }
            if (_done.Value) { Tell(conn, $"уже «{KR.Done}» — неси на тарелку"); return; }
            if (_butter.Value == 0) { Tell(conn, "сначала масло: ЛКМ мастерком по ведру с маслом, потом ПКМ по картошке"); return; }
            if (Mashed) { Tell(conn, "размято — теперь тёртый сыр: ЛКМ по таре с сыром, ПКМ по картошке"); return; }
            if (Time.time < _mashAt) return;
            _mashAt = Time.time + 0.2f;
            _mash.Value = (byte)(_mash.Value + 1);
            Tell(conn, Mashed ? "✔ мякоть размята с маслом — теперь тёртый сыр (ЛКМ по таре, ПКМ по картошке)" : $"разминаю… {_mash.Value}/{KR.MashPresses}");
            Check();
        }

        private static PlayerHand HandOf(NetworkConnection conn)
        {
            if (conn == null) return null;
            foreach (PlayerHand h in FindObjectsByType<PlayerHand>(FindObjectsSortMode.None))
                if (h != null && h.Owner == conn) return h;
            return null;
        }

        private void Tell(NetworkConnection conn, string s)
        {
            Say(s);
            if (conn != null && conn.IsActive) TgtTell(conn, s);
        }

        [TargetRpc]
        private void TgtTell(NetworkConnection conn, string s)
        {
            s_msg = s;
            s_msgUntil = Time.time + 3f;
        }

        // ───────────────────────── мастерок: бросок масла и сыра (сервер) ─────────────────────────

        /// <summary>ПКМ мастерком с маслом или тёртым сыром высыпает набранное по раскрытой картошке.</summary>
        public int ServerReceiveScoop(ushort product, FoodState state, int count, Vector3 point, Vector3 normal, out string why)
        {
            why = null;
            if (_food == null || _food.IsConsumed || count <= 0) return 0;
            if (!IsKroshka) { why = "картошка не печёная — начинять рано"; return 0; }
            if (!_open.Value) { why = "сначала раскрой: ПКМ мастерком по надрезанной картошке"; return 0; }
            if (_done.Value) { why = $"уже «{KR.Done}» — больше не надо"; return 0; }
            Resolve();

            if (s_butter != null && product == s_butter.Id)
            {
                _butter.Value = (byte)Mathf.Min(255, _butter.Value + count);
                if (_butter.Value > KR.MaxButter) { _flags.Value = (byte)(_flags.Value | FlagOily); Say($"✖ масла {_butter.Value} — «{KR.Oily}», плывёт"); }
                else Say(_butter.Value == 1 ? "масло в мякоти — ПКМ мастерком: размять (3 раза)" : $"масла {_butter.Value} порции — хватит");
                Check();
                return count;
            }
            if (s_cheese != null && product == s_cheese.Id)
            {
                if (state != FoodState.Grated) { why = "сыр нужен ТЁРТЫЙ: дольку — в измельчитель"; return 0; }
                _cheese.Value = (byte)Mathf.Min(255, _cheese.Value + count);
                bool hot = Time.time - _hotAt <= KR.HotSeconds;
                if (!hot) { _flags.Value = (byte)(_flags.Value | FlagCold); Say($"✖ картошка остыла — «{KR.ColdCheese}» (начинять горячей, сразу из духовки)"); }
                else Say("сыр на горячей мякоти — плавится");
                if (!Mashed) _flags.Value = (byte)(_flags.Value | FlagCheeseBeforeMash);
                Check();
                return count;
            }
            why = "в мастерке не масло и не тёртый сыр — в крошку-картошку это не кладут";
            return 0;
        }

        /// <summary>Всё есть — продукт «Крошка-картошка».</summary>
        private void Check()
        {
            RefreshLook();
            if (_done.Value || _butter.Value == 0 || !Mashed || _cheese.Value == 0) return;
            _done.Value = true;
            if (s_done != null) _food.ServerSetProductState(s_done, _food.State);
            string err = "";
            if (_stage.Value == Broken) err += $" · {KR.Broken}";
            if ((_flags.Value & FlagOily) != 0) err += $" · {KR.Oily}";
            if ((_flags.Value & FlagCold) != 0) err += $" · {KR.ColdCheese}";
            if (_food.State == FoodState.Burnt) err += $" · {KR.Coal}";
            if (_food.State == FoodState.Undercooked) err += $" · {KR.RawInside}";
            if (_food.Clean < KR.CleanOk) err += $" · {KR.Sandy}";
            Say($"✔ «{KR.Done}» готова{(err.Length > 0 ? " — ошибки:" + err : " — без ошибок!")}");
            RefreshLook();
        }

        private static void Resolve()
        {
            if (s_butter != null && s_cheese != null && s_done != null) return;
            if (Time.unscaledTime < s_resolveAt) return;
            s_resolveAt = Time.unscaledTime + 3f;
            FoodDatabase db = FoodDatabase.Instance;
            if (db == null) return;
            if (s_butter == null) s_butter = MacaronTitles.Find(db, KR.Butter);
            if (s_cheese == null) s_cheese = MacaronTitles.Find(db, KR.Cheese);
            if (s_cheese == null) s_cheese = MacaronTitles.Find(db, "Сыр твердый");
            if (s_done == null) s_done = MacaronTitles.Find(db, KR.Done);
        }

        private void Say(string s)
        {
            if (_log) Debug.Log("[Крошка-картошка] " + s, this);
        }

        // ───────────────────────── сервер: горячая ли ─────────────────────────

        private void ServerHotCheck()
        {
            if (Time.time < _hotCheckAt) return;
            _hotCheckAt = Time.time + 0.5f;
            foreach (KroshkaOvenNests k in KroshkaOvenNests.All)
            {
                if (k == null || k.Oven == null || k.Oven.TemperatureC < 120f) continue;
                if (KroshkaOvenNests.Pick(transform.position, out KroshkaOvenNests kk, out _) && kk == k) { _hotAt = Time.time; return; }
            }
        }

        // ───────────────────────── сервер: устойчивость ─────────────────────────

        private void ServerStability()
        {
            if (_food == null || _food.IsConsumed || _rb == null) { _mode = ModeFree; return; }
            PlayerHand hand = _food.ServerHolder;
            if (hand != null)
            {
                _lastHand = hand;
                _mode = ModeHeld;
                if (_plate.Value != null) { RestoreServingScale(); _plate.Value = null; }
                ServingSlot = -1;
                return;
            }
            if (_plate.Value != null) { _mode = ModePlated; return; }             // на тарелке — едет с ней (LateUpdate)
            if (_mode == ModePlated)
            {
                RestoreServingScale();
                ServingSlot = -1;
                _rb.isKinematic = false;
                StartSettle();
                return;
            }
            if (!IsKroshka || _food.IsStacked || Carried() || KroshkaOvenNests.IsPinnedAnywhere(_food))
            {
                _lastHand = null; _mode = ModeFree; return;
            }

            switch (_mode)
            {
                case ModeHeld:                                                   // только что отпустили
                {
                    PlayerHand was = _lastHand;
                    _lastHand = null;
                    bool thrown = !_rb.isKinematic && _rb.linearVelocity.sqrMagnitude > 1.5f * 1.5f;
                    if (!thrown && was != null && PlaceInFront(was)) return;
                    StartSettle();
                    return;
                }
                case ModePlaced:
                    if (!_rb.isKinematic) { StartSettle(); return; }             // кто-то столкнул / разбудил
                    if (Time.time >= _supportAt)
                    {
                        _supportAt = Time.time + 0.4f;
                        if (!HasSupport()) { _rb.isKinematic = false; StartSettle(); }
                    }
                    return;
                case ModeSettle:
                    if (_rb.isKinematic) { SnapHere(); return; }
                    bool calm = _rb.linearVelocity.sqrMagnitude < 0.2f * 0.2f && _rb.angularVelocity.sqrMagnitude < 1.5f * 1.5f;
                    _calm = calm ? _calm + Time.deltaTime : 0f;
                    if (_calm > 0.3f || Time.time - _settleFrom > 4f) SnapHere();
                    return;
                default:                                                         // лежала сама по себе (из гнезда, со старта)
                    if (_rb.isKinematic) SnapHere(); else StartSettle();
                    return;
            }
        }

        /// <summary>Едет в чём-то подвижном (тачка, лоток с телом) — не трогаем.</summary>
        private bool Carried()
        {
            Transform p = transform.parent;
            return p != null && p.GetComponentInParent<Rigidbody>() != null;
        }

        private void StartSettle()
        {
            _mode = ModeSettle;
            _settleFrom = Time.time;
            _calm = 0f;
        }

        /// <summary>Отпустил G — картошка встаёт перед котом надрезом вверх, вдоль взгляда.</summary>
        private bool PlaceInFront(PlayerHand hand)
        {
            if (hand.ServerAimFresh && (_done.Value || _open.Value))
            {
                Cookware aimed = ShashlikPlate.AimedPlate(hand.ServerAimOrigin, hand.ServerAimDir, ToolRay.Reach(3f), transform);
                if (aimed != null && PlaceOnPlate(KroshkaPlate.GetOrAdd(aimed))) return true;
            }
            Vector3 eye = PhysicsStability.EyeOf(hand);
            if (eye == Vector3.zero) return false;
            Transform root = hand.transform.root;
            Vector3 dir = transform.position - eye;
            dir.y = 0f;
            if (dir.sqrMagnitude < 1e-4f) { dir = root.forward; dir.y = 0f; }
            if (dir.sqrMagnitude < 1e-4f) return false;
            dir.Normalize();

            float dist = _placeAhead;
            if (FirstHit(eye, dir, dist + 0.15f, root, out RaycastHit wall)) dist = Mathf.Max(0.3f, wall.distance - 0.15f);
            Vector3 top = eye + dir * dist + Vector3.up * 0.05f;
            if (_done.Value || _open.Value)                                      // v182: тарелка рядом — кладём НА неё
            {
                KroshkaPlate plate = KroshkaPlate.Near(top, 0.55f, eye.y);
                if (plate != null && PlaceOnPlate(plate)) return true;
            }
            if (!FirstHit(top, Vector3.down, 3f, root, out RaycastHit floor)) return false;
            KroshkaPlate under = floor.collider != null ? floor.collider.GetComponentInParent<KroshkaPlate>() : null;
            if (under != null && PlaceOnPlate(under)) return true;
            Place(floor.point, dir);
            return true;
        }

        /// <summary>Успокоилась (или кинематика) — встаёт надрезом вверх там, где лежит; поворот вдоль — как лежала.</summary>
        private void SnapHere()
        {
            Vector3 along = transform.TransformDirection(_alongX ? Vector3.right : Vector3.forward);
            along.y = 0f;
            if (along.sqrMagnitude < 1e-4f) { along = transform.up; along.y = 0f; }
            if (along.sqrMagnitude < 1e-4f) along = Vector3.forward;
            along.Normalize();
            Vector3 c = transform.TransformPoint(_lc);
            if (FirstHit(c + Vector3.up * 0.25f, Vector3.down, 1.2f, null, out RaycastHit floor))
            {
                KroshkaPlate under = floor.collider != null ? floor.collider.GetComponentInParent<KroshkaPlate>() : null;   // v182: долетела до тарелки
                if (under != null && PlaceOnPlate(under)) return;
                Place(floor.point, along);
            }
            else StartSettle();                                                  // под ней пусто — пусть падает дальше
        }

        private void Place(Vector3 point, Vector3 flatAlong)
        {
            Quaternion rot = Quaternion.LookRotation(flatAlong, Vector3.up);
            if (_alongX) rot = rot * Quaternion.Euler(0f, -90f, 0f);             // длинная ось X — тоже вдоль взгляда
            Vector3 bottom = Vector3.Scale(transform.lossyScale, new Vector3(_lc.x, _lc.y - _le.y, _lc.z));
            Vector3 pos = point + Vector3.up * 0.003f - rot * bottom;
            PlacePose(pos, rot);
        }

        private void PlacePose(Vector3 pos, Quaternion rot)
        {
            if (!_rb.isKinematic) { _rb.linearVelocity = Vector3.zero; _rb.angularVelocity = Vector3.zero; }
            _rb.isKinematic = true;
            _rb.position = pos;
            _rb.rotation = rot;
            transform.SetPositionAndRotation(pos, rot);
            _mode = ModePlaced;
            _supportAt = Time.time + 0.4f;
        }

        /// <summary>v184: ЛКМ готовой картошкой по тарелке кладёт гарнир надрезом вверх.</summary>
        internal bool ServerServeHeld(UseContext ctx)
        {
            if (!base.IsServerInitialized || !(_done.Value || _open.Value) || ctx.Hand == null || ctx.Hand.HeldItem != _food) return false;
            Cookware aimed = ShashlikPlate.AimedPlate(ctx.Origin, ctx.Direction, ToolRay.Reach(3f), transform);
            if (aimed == null) return false;
            KroshkaPlate plate = KroshkaPlate.GetOrAdd(aimed);
            if (!plate.CanServe()) { Tell(ctx.Hand.Owner, "поставь свободную тарелку на стол"); return true; }
            if (plate.FreePotatoSlot(this) < 0) { Tell(ctx.Hand.Owner, $"на тарелке уже {KR.PotatoesPerServing} картофелины"); return true; }
            ctx.Hand.ServerDrop(ctx.Direction);
            PlaceOnPlate(plate);
            return true;
        }

        private bool PlaceOnPlate(KroshkaPlate plate)
        {
            NetworkObject nob = plate.Net;
            if (_rb == null || !plate.CanServe()) return false;
            int slot = plate.FreePotatoSlot(this);
            if (slot < 0) return false;

            RestoreServingScale();
            Quaternion frame = plate.ServingRotation();
            Quaternion angle = Quaternion.Euler(0f, (slot == 0 ? 80f : 100f) - (_alongX ? 90f : 0f), 0f);
            float radius = plate.Radius();
            Bounds bounds = KroshkaPlate.ServingBounds(transform, angle);
            float fitX = radius * 0.70f / Mathf.Max(0.001f, bounds.size.x);
            float fitZ = radius * 0.55f / Mathf.Max(0.001f, bounds.size.z);
            float scale = Mathf.Min(1f, Mathf.Min(fitX, fitZ));
            Vector3 spot = plate.Surface(plate.PotatoSpot(slot, frame, radius));
            Vector3 bottom = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
            _plateBaseScale.Value = transform.localScale;
            transform.localScale *= scale;
            _scaledForServing = true;
            PlacePose(spot + frame * (Vector3.up * 0.003f - bottom * scale), frame * angle);
            Transform pt = nob.transform;
            _plateLocal.Value = pt.InverseTransformPoint(transform.position);
            _plateRot.Value = Quaternion.Inverse(pt.rotation) * transform.rotation;
            ServingSlot = slot;
            _plate.Value = nob;
            _lastHand = null;
            _mode = ModePlated;
            plate.RefreshRating();
            Say($"на тарелке «{plate.name}» — {(_done.Value ? "звёзды над тарелкой" : "ещё не дофарширована")}");
            return true;
        }

        private void RestoreServingScale()
        {
            if (!_scaledForServing) return;
            Vector3 scale = _plateBaseScale.Value;
            if (scale.sqrMagnitude > 0f) transform.localScale = scale;
            _scaledForServing = false;
        }

        /// <summary>v182: тара спрашивает, глотать ли. Тарелка крошки-картошки — нет: лежит собой (флаги ошибок целы).</summary>
        public bool ServerHandlePut(Cookware cw, out bool put)
        {
            put = false;
            if (!IsKroshka || cw == null) return false;
            return cw.GetComponent<KroshkaPlate>() != null;                      // true + put=false — не в порции, лежит сама
        }

        /// <summary>v182: у всех — лежит на тарелке: поза по тарелке (несут — едет), тарелка в руке — коллайдеры выкл.</summary>
        private void LateUpdate()
        {
            NetworkObject nob = _plate.Value;
            if (nob == null || _food == null || _food.IsHeld || _food.IsHeldNet)
            {
                RestoreServingScale();
                if (_colsOff) { if (_food != null && (_food.IsHeld || _food.IsHeldNet)) _colsOff = false; else SetCols(true); }   // в руке коллайдеры ведёт FoodPiece
                return;
            }
            _scaledForServing = true;
            Transform pt = nob.transform;
            Quaternion lr = _plateRot.Value;
            if (lr.x * lr.x + lr.y * lr.y + lr.z * lr.z + lr.w * lr.w < 0.5f) lr = Quaternion.identity;
            Vector3 pos = pt.TransformPoint(_plateLocal.Value);
            Quaternion rot = pt.rotation * lr;
            if (_rb != null)
            {
                if (base.IsServerInitialized && !_rb.isKinematic) _rb.isKinematic = true;
                if (_rb.isKinematic) { _rb.position = pos; _rb.rotation = rot; }
            }
            transform.SetPositionAndRotation(pos, rot);
            InteractableItem carrier = nob.GetComponent<InteractableItem>();
            bool carried = carrier != null && carrier.IsHeldNet;
            if (carried != _colsOff) SetCols(!carried);
        }

        private void SetCols(bool on)
        {
            _colsOff = !on;
            if (_cols == null) return;
            foreach (Collider c in _cols) if (c != null) c.enabled = on;
        }

        private bool HasSupport()
        {
            Vector3 b = transform.TransformPoint(new Vector3(_lc.x, _lc.y - _le.y, _lc.z));
            return FirstHit(b + Vector3.up * 0.04f, Vector3.down, 0.12f, null, out _);
        }

        /// <summary>Ближайшее твёрдое: не сама картошка, не коты, не триггеры, не катящаяся еда.</summary>
        private bool FirstHit(Vector3 from, Vector3 dir, float len, Transform ignoreRoot, out RaycastHit best)
        {
            best = default(RaycastHit);
            int n = Physics.RaycastNonAlloc(from, dir, s_hits, len, ~0, QueryTriggerInteraction.Ignore);
            float bd = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                RaycastHit h = s_hits[i];
                Collider c = h.collider;
                if (c == null || h.distance >= bd) continue;
                if (c.transform.IsChildOf(transform)) continue;
                if (ignoreRoot != null && c.transform.IsChildOf(ignoreRoot)) continue;
                if (c.GetComponentInParent<PlayerInteractor>() != null) continue;
                Rigidbody arb = c.attachedRigidbody;
                if (arb != null && !arb.isKinematic && c.GetComponentInParent<FoodPiece>() != null) continue;
                bd = h.distance;
                best = h;
            }
            return bd < float.MaxValue;
        }

        // ───────────────────────── вид ─────────────────────────

        private void Measure()
        {
            Vector3 mn = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue), mx = -mn;
            bool any = false;
            _body.Clear();
            foreach (MeshFilter mf in GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf == null || mf.sharedMesh == null) continue;
                Renderer r = mf.GetComponent<Renderer>();
                if (r != null) _body.Add(r);
                Bounds b = mf.sharedMesh.bounds;
                for (int k = 0; k < 8; k++)
                {
                    Vector3 p = b.center + Vector3.Scale(b.extents, new Vector3((k & 1) == 0 ? -1f : 1f, (k & 2) == 0 ? -1f : 1f, (k & 4) == 0 ? -1f : 1f));
                    Vector3 l = transform.InverseTransformPoint(mf.transform.TransformPoint(p));
                    mn = Vector3.Min(mn, l); mx = Vector3.Max(mx, l);
                }
                any = true;
            }
            if (!any) { _lc = Vector3.zero; _le = new Vector3(0.04f, 0.035f, 0.06f); }
            else { _lc = (mn + mx) * 0.5f; _le = (mx - mn) * 0.5f; }
            _alongX = _le.x > _le.z;
            _measured = true;
        }

        private int LookKey() =>
            _stage.Value | ((_open.Value ? 1 : 0) << 2) | (Mathf.Min(_butter.Value, 3) << 3) | (Mathf.Min(_mash.Value, 3) << 5) |
            (Mathf.Min(_cheese.Value, 3) << 7) | ((_done.Value ? 1 : 0) << 9) | ((_food != null ? (int)_food.State : 0) << 10);

        private void Update()
        {
            if (LookKey() != _shownKey) RefreshLook();
            if (base.IsServerInitialized)
            {
                if (WantsCut) ServerHotCheck();
                ServerStability();
            }
            if (base.IsClientInitialized)
            {
                HookScoop();                                                     // котлеты переназначают ПКМ мастерка — встаём в цепочку снова
                AimOnce();
            }
        }

        private void RefreshLook()
        {
            _shownKey = LookKey();
            if (!_measured) Measure();
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            if (_open.Value) { ShowOpen(); return; }

            // v181: не раскрыта — обычная картошка, надрез не рисуем (глубина — на шкале подсказки)
            foreach (Renderer r in _body) if (r != null && !r.enabled) r.enabled = true;
            if (_shellA != null) { _shellA.gameObject.SetActive(false); _shellB.gameObject.SetActive(false); }
            if (_mound != null) _mound.gameObject.SetActive(false);
        }

        /// <summary>Раскрытая: тело прячем, две скорлупки (кожура + мякоть на срезе) раздвинуты наружу, между ними — горка начинки.</summary>
        private void ShowOpen()
        {
            foreach (Renderer r in _body) if (r != null && r.enabled) r.enabled = false;
            Material skin = BodyMaterial();
            if (s_flesh == null && skin != null)
            {
                s_flesh = new Material(skin) { name = "Kroshka_Flesh (runtime)" };
                SetColor(s_flesh, new Color(0.97f, 0.90f, 0.64f));
                if (s_flesh.HasProperty("_BaseMap")) s_flesh.SetTexture("_BaseMap", null);
                if (s_flesh.HasProperty("_MainTex")) s_flesh.SetTexture("_MainTex", null);
            }
            if (_shellA == null)
            {
                _shellA = Shell(+1f);
                _shellB = Shell(-1f);
            }
            var mats = new[] { skin, s_flesh };
            foreach (Transform t in new[] { _shellA, _shellB })
            {
                t.gameObject.SetActive(true);
                MeshRenderer mr = t.GetComponent<MeshRenderer>();
                if (skin != null && mr.sharedMaterial != skin) mr.sharedMaterials = mats;
            }
            float ang = _stage.Value == Broken ? KR.BrokenAngle : KR.OpenAngle;
            Vector3 alongV = _alongX ? Vector3.right : Vector3.forward, acrossV = _alongX ? Vector3.forward : Vector3.right;
            Quaternion qa = Quaternion.AngleAxis(ang, alongV);
            if (Vector3.Dot(qa * Vector3.up, acrossV) < 0f) qa = Quaternion.AngleAxis(-ang, alongV);
            _shellA.localRotation = qa;
            _shellB.localRotation = Quaternion.Inverse(qa);

            // горка начинки
            bool any = _butter.Value > 0 || _mash.Value > 0 || _cheese.Value > 0;
            if (!any) { if (_mound != null) _mound.gameObject.SetActive(false); return; }
            if (_mound == null)
            {
                _mound = new GameObject("Начинка").transform;
                _mound.gameObject.layer = gameObject.layer;
                _mound.SetParent(transform, false);
                _mound.gameObject.AddComponent<MeshFilter>().sharedMesh = MoundMesh();
                _moundR = _mound.gameObject.AddComponent<MeshRenderer>();
                if (s_flesh != null) _moundR.sharedMaterial = s_flesh;
            }
            _mound.gameObject.SetActive(true);
            Color c = _done.Value ? new Color(0.96f, 0.70f, 0.24f)
                    : _cheese.Value > 0 ? new Color(0.99f, 0.78f, 0.30f)
                    : Mashed ? new Color(0.97f, 0.89f, 0.62f)
                    : new Color(0.99f, 0.86f, 0.40f);
            _mpb.Clear(); SetColor(_mpb, c);
            _moundR.SetPropertyBlock(_mpb);
            float k = Mashed ? 1f : 0.55f;                                       // масло кусочком — горка меньше
            if (_cheese.Value > 0) k = 1.15f;
            _mound.localPosition = new Vector3(_lc.x, _lc.y - _le.y * 0.55f, _lc.z);
            _mound.localScale = new Vector3(1f, k, 1f);
        }

        private Material BodyMaterial()
        {
            foreach (Renderer r in _body) if (r != null && r.sharedMaterial != null) return r.sharedMaterial;
            return null;
        }

        private static void SetColor(Material m, Color c)
        {
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
        }

        private static void SetColor(MaterialPropertyBlock b, Color c) { b.SetColor("_BaseColor", c); b.SetColor("_Color", c); }

        /// <summary>Половинка картошки (side: +1 / −1 поперёк): кожура — полуэллипсоид с буграми, срез — мякоть. Начало — шарнир внизу.</summary>
        private Transform Shell(float side)
        {
            var go = new GameObject(side > 0f ? "Скорлупка A" : "Скорлупка B");
            go.layer = gameObject.layer;
            go.transform.SetParent(transform, false);
            float ax = _alongX ? _le.x : _le.z, ay = _le.y, az = _alongX ? _le.z : _le.x;
            Vector3 hinge = _lc + Vector3.down * ay * 0.85f;
            go.transform.localPosition = hinge;
            Vector3 alongV = _alongX ? Vector3.right : Vector3.forward, acrossV = (_alongX ? Vector3.forward : Vector3.right) * side;
            Vector3 P(float al, float up, float ac) => alongV * al + Vector3.up * up + acrossV * ac + (_lc - hinge);

            const int nT = 20, nP = 12;
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var skinT = new List<int>(); var fleshT = new List<int>();
            Vector3 center = _lc - hinge;
            for (int i = 0; i <= nT; i++)
            {
                float t = Mathf.PI * i / nT, s = Mathf.Sin(t);
                for (int j = 0; j <= nP; j++)
                {
                    float ph = -Mathf.PI * 0.5f + Mathf.PI * j / nP;
                    float lump = 1f + 0.04f * Mathf.Sin(t * 7f + ph * 3f + side) + 0.025f * Mathf.Sin(t * 13f - ph * 5f);
                    v.Add(P(-ax * Mathf.Cos(t), ay * s * Mathf.Sin(ph) * lump, az * 0.98f * s * Mathf.Cos(ph) * lump));
                    uv.Add(new Vector2(i / (float)nT, j / (float)nP));
                }
            }
            for (int i = 0; i < nT; i++)
                for (int j = 0; j < nP; j++)
                {
                    int a = i * (nP + 1) + j, b = a + nP + 1;
                    Tri(v, skinT, a, b, a + 1, center, true);
                    Tri(v, skinT, a + 1, b, b + 1, center, true);
                }
            // срез — мякоть (плоскость поперёк = 0): полоски между верхом и низом
            int f0 = v.Count;
            for (int i = 0; i <= nT; i++)
            {
                float t = Mathf.PI * i / nT, s = Mathf.Sin(t);
                v.Add(P(-ax * Mathf.Cos(t), ay * s * 0.97f, 0f)); uv.Add(new Vector2(i / (float)nT, 1f));
                v.Add(P(-ax * Mathf.Cos(t), -ay * s * 0.97f, 0f)); uv.Add(new Vector2(i / (float)nT, 0f));
            }
            Vector3 skinSide = center + acrossV * 10f;                             // срез смотрит ОТ кожуры (к середине картошки)
            for (int i = 0; i < nT; i++)
            {
                int a = f0 + i * 2, b = a + 2;
                Tri(v, fleshT, a, b, a + 1, skinSide, true);
                Tri(v, fleshT, a + 1, b, b + 1, skinSide, true);
            }
            var m = new Mesh { name = "Kroshka_Shell" };
            m.SetVertices(v); m.SetUVs(0, uv);
            m.subMeshCount = 2;
            m.SetTriangles(skinT, 0); m.SetTriangles(fleshT, 1);
            m.RecalculateNormals(); m.RecalculateBounds();
            go.AddComponent<MeshFilter>().sharedMesh = m;
            go.AddComponent<MeshRenderer>();
            return go.transform;
        }

        /// <summary>Треугольник с нормалью от точки ref (outward = true) или к ней (false).</summary>
        private static void Tri(List<Vector3> v, List<int> t, int a, int b, int c, Vector3 refPt, bool outward)
        {
            Vector3 n = Vector3.Cross(v[b] - v[a], v[c] - v[a]);
            Vector3 mid = (v[a] + v[b] + v[c]) / 3f;
            float dot = Vector3.Dot(n, mid - refPt);
            bool flip = outward ? dot < 0f : dot > 0f;
            if (flip) { t.Add(a); t.Add(c); t.Add(b); } else { t.Add(a); t.Add(b); t.Add(c); }
        }

        /// <summary>Горка начинки: приплюснутый купол с комочками вдоль картошки.</summary>
        private Mesh MoundMesh()
        {
            float ax = (_alongX ? _le.x : _le.z) * 0.72f, ay = _le.y * 0.75f, az = (_alongX ? _le.z : _le.x) * 0.6f;
            Vector3 alongV = _alongX ? Vector3.right : Vector3.forward, acrossV = _alongX ? Vector3.forward : Vector3.right;
            const int nT = 16, nP = 16;
            var v = new List<Vector3>(); var t = new List<int>();
            for (int i = 0; i <= nT; i++)
            {
                float a = Mathf.PI * i / nT, s = Mathf.Sin(a);
                for (int j = 0; j <= nP; j++)
                {
                    float ph = Mathf.PI * j / nP;                                // 0..π — верхняя половина
                    float lump = 1f + 0.08f * Mathf.Sin(a * 9f + ph * 4f) * Mathf.Sin(ph * 3f);
                    v.Add(alongV * (-ax * Mathf.Cos(a)) + Vector3.up * (ay * s * Mathf.Sin(ph) * lump) + acrossV * (az * s * Mathf.Cos(ph) * lump));
                }
            }
            for (int i = 0; i < nT; i++)
                for (int j = 0; j < nP; j++)
                {
                    int p = i * (nP + 1) + j, q = p + nP + 1;
                    Tri(v, t, p, q, p + 1, Vector3.down * ay, true);
                    Tri(v, t, p + 1, q, q + 1, Vector3.down * ay, true);
                }
            var m = new Mesh { name = "Kroshka_Filling" };
            m.SetVertices(v); m.SetTriangles(t, 0);
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        // ───────────────────────── подсказка у себя ─────────────────────────

        private static void AimOnce()
        {
            if (s_frame == Time.frameCount || Time.time < s_aimAt) return;
            s_frame = Time.frameCount;
            s_aimAt = Time.time + 0.12f;
            Camera cam = Camera.main;
            s_aim = cam != null ? AimRay(cam) : null;
        }

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            if (s_style == null) s_style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 15, fontStyle = FontStyle.Bold };
            float cx = Screen.width * 0.5f, y = Screen.height * 0.66f;
            if (s_aim != this)
            {
                if (s_aim == null && s_msg != null && Time.time < s_msgUntil && base.IsClientInitialized && IsFirstAlive())
                    Label(new Rect(cx - 420f, y, 840f, 22f), s_msg, new Color(1f, 0.92f, 0.6f));
                return;
            }
            if (!IsKroshka && Depth01 <= 0f) return;
            if (s_msg != null && Time.time < s_msgUntil) Label(new Rect(cx - 420f, y - 24f, 840f, 22f), s_msg, new Color(1f, 0.92f, 0.6f));
            if (_open.Value) { DrawFill(cx, y); return; }

            float d = Depth01;
            const float W = 360f, H = 14f;
            string title = _stage.Value == Broken ? $"✖ прорезал насквозь — «{KR.Broken}» · мастерком ПКМ — раскрыть плашмя"
                         : _stage.Value == Notched ? "✔ надрезана — ОТПУСТИ пилу · мастерком ПКМ — раскрыть"
                         : d > 0f ? "надрез мелкий — ещё штрих пилой"
                         : "печёная картошка: пилой сверху вдоль — надрез (не насквозь!)";
            Label(new Rect(cx - 420f, y, 840f, 22f), title, _stage.Value == Notched ? new Color(0.7f, 1f, 0.6f) : _stage.Value == Broken ? new Color(1f, 0.55f, 0.5f) : Color.white);
            const float Max = 1.1f;
            Rect bar = new Rect(cx - W * 0.5f, y + 24f, W, H);
            Color old = GUI.color;
            Fill(new Rect(bar.x - 2f, bar.y - 2f, W + 4f, H + 4f), new Color(0f, 0f, 0f, 0.65f));
            Fill(new Rect(bar.x, bar.y, W * KR.CutMin / Max, H), new Color(0.55f, 0.5f, 0.42f));
            Fill(new Rect(bar.x + W * KR.CutMin / Max, bar.y, W * (KR.CutMax - KR.CutMin) / Max, H), new Color(0.45f, 0.8f, 0.3f));
            Fill(new Rect(bar.x + W * KR.CutMax / Max, bar.y, W * (1f - KR.CutMax / Max), H), new Color(0.8f, 0.2f, 0.15f));
            Fill(new Rect(bar.x + W * Mathf.Clamp01(d / Max) - 2f, bar.y - 4f, 4f, H + 8f), Color.white);
            GUI.color = old;
            Label(new Rect(cx - 420f, bar.y + H + 3f, 840f, 20f), $"глубина {d * 100f:0}% · нужно {KR.CutMin * 100f:0}–{KR.CutMax * 100f:0}%", Color.white);
        }

        /// <summary>Сообщение без прицела рисует одна картофелина (не все сразу).</summary>
        private bool IsFirstAlive()
        {
            if (s_first == null || !s_first.isActiveAndEnabled) s_first = this;
            return s_first == this;
        }
        private static KroshkaPotato s_first;

        /// <summary>Раскрытая: чек-лист начинки и что дальше.</summary>
        private void DrawFill(float cx, float y)
        {
            string Mark(bool ok) => ok ? "✔" : "·";
            string line = $"{Mark(_butter.Value > 0)} масло {_butter.Value}/1   {Mark(Mashed)} размять {Mathf.Min(_mash.Value, KR.MashPresses)}/{KR.MashPresses}   {Mark(_cheese.Value > 0)} сыр {_cheese.Value}/1";
            string next = _done.Value ? $"✔ «{KR.Done}» — ЛКМ по тарелке с картошкой в руке"
                        : _butter.Value == 0 ? "мастерок: ЛКМ по ведру с маслом (сливки → вибратор) · ПКМ по картошке — кинуть"
                        : !Mashed ? "ПКМ мастерком по картошке — размять мякоть с маслом"
                        : "мастерок: ЛКМ по таре с тёртым сыром (долька → измельчитель) · ПКМ по картошке — кинуть";
            string warn = "";
            if ((_flags.Value & FlagOily) != 0) warn += $"  ✖ {KR.Oily}";
            if ((_flags.Value & FlagCold) != 0) warn += $"  ✖ {KR.ColdCheese}";
            if (_stage.Value == Broken) warn += $"  ✖ {KR.Broken}";
            Label(new Rect(cx - 420f, y, 840f, 22f), line, Color.white);
            Label(new Rect(cx - 420f, y + 22f, 840f, 22f), next, _done.Value ? new Color(0.7f, 1f, 0.6f) : new Color(1f, 0.92f, 0.6f));
            if (warn.Length > 0) Label(new Rect(cx - 420f, y + 44f, 840f, 22f), warn.Trim(), new Color(1f, 0.55f, 0.5f));
        }

        private static void Fill(Rect r, Color c) { GUI.color = c; GUI.DrawTexture(r, Texture2D.whiteTexture); }

        private static void Label(Rect r, string text, Color c)
        {
            Color old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.7f);
            GUI.Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), text, s_style);
            GUI.color = c;
            GUI.Label(r, text, s_style);
            GUI.color = old;
        }
    }
}
