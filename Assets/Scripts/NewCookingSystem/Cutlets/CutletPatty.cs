using System.Collections.Generic;
using FishNet;
using FishNet.Connection;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;
using CatCooks.Food.Tools;

namespace CatCooks.Food
{
    /// <summary>
    /// КОТЛЕТА — от комка фарша до панировки (части 2–3; жарка — часть 4).
    /// Префаб-заготовка: меню Котлеты → 4 (сохранить префабом), Котлеты → 5.
    ///
    /// ЧАСТЬ 2 — ФОРМОВКА:
    ///   • Мастерок «Фарш отбитый» бросить (ПКМ) на стол/доску — кучка сама становится КОМКОМ (этот предмет).
    ///     Ещё мастерок в комок — комок больше (от Min Portions до Max Portions).
    ///   • Мастерок в руке, смотришь на комок, ЛКМ ЗАЖАТЬ и водить мышью ПО КРУГУ: камера стоит, мастерок ходит по котлете
    ///     кругами, комок округляется и плющится. Turns Needed кругов → «Котлета сформована».
    /// ЧАСТЬ 4 — ЖАРКА:
    ///   • В сковороду — сливочное масло и подсолнечное (мастерок / нажатие бутылки). Котлету в руке — ПКМ по сковороде:
    ///     ложится ровно на дно. Жарится НИЖНЯЯ сторона (Side Seconds до золотой; зелёная зона 80–125%, с 160% — горит).
    ///   • R — перевернуть, дожарить вторую. Обе стороны в зелёной зоне → «Котлета жареная». Без масла — жарится быстрее и пригорает.
    /// ЧАСТЬ 3 — ПАНИРОВКА:
    ///   • Мастерком «Панировочные сухари» (из мешка или из ведра) — бросить (ПКМ) на котлету: сухари ложатся горкой сверху.
    ///   • ЛКМ по котлете мастерком — ПРИХЛОПНУТЬ: каждый хлопок вдавливает сухари (+25% на эту сторону).
    ///   • R (смотришь на котлету) — ПЕРЕВЕРНУТЬ, панировать вторую сторону. Обе стороны от 80% → «В панировке».
    /// Вид — свой меш у каждого игрока по SyncVar'ам: комок → котлета; сверху и снизу — корочка из сухарей по %.
    /// </summary>
    [DefaultExecutionOrder(10000)]          // поза мастерка — после того, как рука поставила его на место
    [RequireComponent(typeof(FoodPiece))]
    public sealed class CutletPatty : NetworkBehaviour, IScoopReceiver, IFoodWorkHandler, IFoodPutHandler, IFoodSecondaryHandler, IHeldMouseCapture
    {
        // ═══ v36: ЛЕПКА В ЛАПАХ ═══
        //   • ЛКМ пустой лапой по таре с «Фарш отбитый» — в лапах комок (стандартная порция, CutletSettings.PawPortions).
        //   • Комок в лапах: ЛКМ / ПКМ ПОПЕРЕМЕННО В РИТМ (полоска у прицела) — шлепки. Попал — котлета лепится быстрее,
        //     серия попаданий (и между котлетами!) ускоряет: ×1.1 … ×2. Мимо ритма / той же лапой — мнётся, серия сгорает.
        //   • Иногда котлета ВЫСКАЛЬЗЫВАЕТ: летит вверх — F, поймать. Не поймал — шмяк: мятая, с пола — грязная.
        //   • Сформовал — дальше конвейер: положить (ПКМ/бросок) в лоток с сухарями — низ обваливается сам,
        //     ЛКМ лапой по котлете — перевернуть, обвалять второй бок; потом — сковорода (как было).
        [Header("v36: лепка в лапах (ЛКМ/ПКМ в ритм)")]
        [Tooltip("Темп: секунд между шлепками")]
        [Range(0.2f, 1f)][SerializeField] private float _beat = 0.42f;
        [Tooltip("Попадание в ритм: ± секунд")]
        [Range(0.03f, 0.3f)][SerializeField] private float _window = 0.12f;
        [Tooltip("Шлепков в ритм на котлету (без серии)")]
        [Range(2, 16)][SerializeField] private int _slapsNeeded = 6;
        [Tooltip("Шанс выскользнуть: при попадании / при промахе")]
        [Range(0f, 0.2f)][SerializeField] private float _slipGood = 0.012f;
        [Range(0f, 0.5f)][SerializeField] private float _slipBad = 0.09f;
        [Tooltip("Сколько секунд можно поймать выскользнувшую (F)")]
        [Range(0.5f, 4f)][SerializeField] private float _catchSeconds = 1.6f;
        [Header("v36: лоток с сухарями")]
        [Tooltip("Секунд, за которые нижний бок обваливается в лотке")]
        [Range(0.3f, 5f)][SerializeField] private float _trayCoatSeconds = 1.2f;

        [Header("Масса")]
        [Range(1, 20)][SerializeField] private int _minPortions = 4;
        [Range(2, 24)][SerializeField] private int _maxPortions = 8;
        [Tooltip("Радиус котлеты из Min Portions порций, м (при масштабе мира 4)")]
        [SerializeField] private float _pattyRadius = 0.64f;
        [Tooltip("v37c: множитель размера котлеты (1 — как раньше, 0.67 — в 1.5 раза меньше)")]
        [Range(0.3f, 1.5f)][SerializeField] private float _sizeK = 0.67f;

        [Header("Формовка")]
        [Tooltip("Сколько полных кругов мышью до ровной котлеты")]
        [Range(1f, 12f)][SerializeField] private float _turnsNeeded = 4f;
        [Tooltip("Дальность, м")]
        [SerializeField] private float _reach = 4f;

        [Header("Панировка")]
        [Tooltip("Порций сухарей на одну сторону (мастерок = 2)")]
        [Range(1, 8)][SerializeField] private int _crumbsPerSide = 2;
        [Tooltip("Хлопков на сторону")]
        [Range(1, 10)][SerializeField] private int _patsPerSide = 4;
        [SerializeField] private KeyCode _flipKey = KeyCode.R;
        [Tooltip("v39: переворот клавишей (R). Выкл — только мини-игрой: лапой в сухарях, лопатой/мастерком на сковороде")]
        [SerializeField] private bool _keyFlip = false;

        [Header("Жарка")]
        [Tooltip("Секунд на сторону до золотой корочки (сковорода на огне)")]
        [Min(2f)][SerializeField] private float _sideSeconds = 20f;
        [Tooltip("v40: растянуть жарку: при 170–180 °C сторона золотится за Side Seconds × это (20 × 1.5 = 30 с)")]
        [Range(0.5f, 4f)][SerializeField] private float _fryTimeK = 1.5f;
        [Tooltip("Без масла — во сколько раз быстрее и пригорает")]
        [Range(1f, 3f)][SerializeField] private float _dryPanSpeed = 1.7f;

        [Header("Вид")]
        [Tooltip("Материал с цветом в вершинах (мультяшный материал игры)")]
        [SerializeField] private Material _material;
        [SerializeField] private bool _hud = true;
        [SerializeField] private bool _log = true;

        private readonly SyncVar<byte> _shape = new SyncVar<byte>(0);      // 0..255 — комок → ровная котлета
        private readonly SyncVar<byte> _loose = new SyncVar<byte>(0);      // сухари горкой сверху, в половинках порции
        private readonly SyncVar<byte> _coatTop = new SyncVar<byte>(0);    // 0..255 — панировка сверху
        private readonly SyncVar<byte> _coatBot = new SyncVar<byte>(0);    // 0..255 — снизу
        private readonly SyncVar<byte> _fryTop = new SyncVar<byte>(0);     // 0..255 = 0..2 (1 — золотая)
        private readonly SyncVar<byte> _fryBot = new SyncVar<byte>(0);
        private readonly SyncVar<byte> _fat = new SyncVar<byte>(0);        // 1 — сливочное масло было, 2 — подсолнечное
        public const float GoldFrom = 0.8f, GoldTo = 1.25f, BurnAt = 1.6f;
        // v39: без масла котлета ПРИЛИПАЕТ (нагар снизу) — отскребать лопатой/мастерком: ЛКМ по котлете Scrape Hits раз
        private readonly SyncVar<bool> _stuck = new SyncVar<bool>(false);
        private readonly SyncVar<byte> _scrapeLeft = new SyncVar<byte>(0);
        [Header("v39: прилипла без масла")]
        [Tooltip("Сколько ударов лопатой/мастерком отскрести прилипшую котлету")]
        [Range(1, 20)][SerializeField] private int _scrapeHits = 6;
        [Tooltip("Без масла прилипает, когда нижняя сторона прожарилась на столько (1 — золотая)")]
        [Range(0.1f, 1.5f)][SerializeField] private float _stickAt = 0.45f;
        public bool Stuck => _stuck.Value;
        // v38: ТЕМПЕРАТУРА ВНУТРИ (термощуп). Фарш готов с 71 °C, с 92 °C — пересушен.
        public const float CoreDoneC = 71f, CoreDryC = 92f, CoreStartC = 15f;
        private readonly SyncVar<byte> _coreNet = new SyncVar<byte>((byte)CoreStartC);
        private float _core = CoreStartC;
        /// <summary>Температура в середине котлеты, °C (то, что покажет термощуп).</summary>
        public float CoreC => base.IsServerInitialized ? _core : _coreNet.Value;
        public bool CoreDone => CoreC >= CoreDoneC;
        private readonly SyncVar<byte> _wonk = new SyncVar<byte>(0);       // v36: кривизна 0..255 (мимо ритма, шмяк, плохой фарш)
        private readonly SyncVar<bool> _bad = new SyncVar<bool>(false);    // v36: из плохого фарша
        /// <summary>v36: вкус (сервер): соль и перец от нормы — для котов-едоков.</summary>
        [System.NonSerialized] public float ServerSalt = 1f, ServerPepper = 1f;
        public float Wonk01 => _wonk.Value / 255f;
        public bool FromBadMince => _bad.Value;
        public int MinPortions => _minPortions;
        public int MaxPortions => _maxPortions;

        private FoodPiece _food;
        private Transform _model;
        private Mesh _mesh;
        private BoxCollider _box;
        private (int portions, byte shape, byte wonk, byte topCoat, byte bottomCoat,
                 byte loose, byte topFry, byte bottomFry) _builtState;
        private float _shapeAcc, _sendAt;
        private bool _shaping;
        private float _prevAngle, _toolAngle, _toolBlend, _patT = -1f, _flipT = -1f;
        private bool _hasPrev;
        private FirstPersonController _fpc;
        private Transform _trowel;

        public float Shape01 => _shape.Value / 255f;
        public int Portions => _food != null ? _food.Count : _minPortions;
        public bool Shaped => _shape.Value >= 255;
        public float CoatTop01 => _coatTop.Value / 255f;
        public float CoatBot01 => _coatBot.Value / 255f;
        public bool Breaded => CoatTop01 >= 0.8f && CoatBot01 >= 0.8f;
        public float FryTop => _fryTop.Value / 255f * 2f;
        public float FryBot => _fryBot.Value / 255f * 2f;
        public bool FriedBoth => FryTop >= GoldFrom && FryBot >= GoldFrom;
        public bool Burnt => FryTop >= BurnAt || FryBot >= BurnAt;
        public bool InGoldBoth => FriedBoth && FryTop <= GoldTo && FryBot <= GoldTo;
        public bool BothFats => (_fat.Value & 3) == 3;
        private float _fryLogAt;
        private string _fryWhy;

        private void Awake()
        {
            _food = GetComponent<FoodPiece>();
            _box = GetComponent<BoxCollider>();
            MeshRenderer own = GetComponent<MeshRenderer>();
            if (own != null) own.enabled = false;
        }

        // ───────────────────────── МАСТЕРОК: ФАРШ / СУХАРИ ─────────────────────────

        public int ServerReceiveScoop(ushort product, FoodState state, int count, Vector3 point, Vector3 normal, out string why)
        {
            why = null;
            ProductDef d = FoodDatabase.Instance != null ? FoodDatabase.Instance.Get(product) : null;
            string t = d != null && d.Title != null ? d.Title.Trim().ToLowerInvariant() : "";
            if (t.Contains("сухар"))
            {
                if (!Shaped) { why = "сначала сформуй котлету (мастерок, ЛКМ зажать и по кругу), потом сухари"; return 0; }
                int roomL = Mathf.Max(0, _crumbsPerSide * 2 * 2 - _loose.Value);                 // до двух сторон в запас
                if (roomL <= 0) { why = "сухарей сверху и так горка — прихлопни мастерком (ЛКМ)"; return 0; }
                int tookC = Mathf.Min(count, Mathf.CeilToInt(roomL / 2f));
                _loose.Value = (byte)Mathf.Min(255, _loose.Value + tookC * 2);
                if (_log) Debug.Log($"[Котлета] «{name}»: сухари сверху +{tookC} порц. — прихлопни мастерком (ЛКМ)", this);
                return tookC;
            }
            if (t == "фарш для котлет") { why = "фарш ещё не отбит — кувалдой по ведру 8 ударов"; return 0; }
            bool badM = t == CookRecipeBook.Cutlets.BadPounded.ToLowerInvariant();
            if (t != "фарш отбитый" && !badM) { why = "на котлету — «Фарш отбитый» (комок) или «Панировочные сухари» (сформованная)"; return 0; }
            if (badM && !_bad.Value) _bad.Value = true;                         // v36: подмешали плохой — вся котлета плохая
            if (_shape.Value > 40) { why = "котлету уже формуют — новый фарш брось рядом, отдельным комком"; return 0; }
            int room = _maxPortions - _food.Count;
            if (room <= 0) { why = $"комок и так большой ({_food.Count} порц.) — остальное брось рядом"; return 0; }
            int took = Mathf.Min(room, count);
            _food.ServerSetCount(_food.Count + took);
            if (_log) Debug.Log($"[Котлета] «{name}»: +{took} порц. фарша — {_food.Count} (нужно от {_minPortions})", this);
            return took;
        }

        // ───────────────────────── ВВОД (у того, кто держит мастерок) ─────────────────────────

        private void Update()
        {
            OwnerInput();
            Rebuild();
            if (base.IsServerInitialized) { ServerFryTick(Time.deltaTime); ServerCoreTick(Time.deltaTime); ServerTrayTick(Time.deltaTime); ServerSlipTick(); }
            TickFryFx();
            BeamInput();
            SampleGraph();
        }

        private float _fryFxAt;

        /// <summary>Клиентский визуал жарки: пар, шкворчащие капли масла, тёмный дым при пережарке/сухой сковороде.</summary>
        private void TickFryFx()
        {
            byte fs = _fryState.Value;
            if (fs != FS_Both && fs != FS_Dry && !_stuck.Value) return;
            if (Time.time < _fryFxAt) return;
            float bot = FryBot;
            bool danger = fs == FS_Dry || _stuck.Value || bot > GoldTo || Burnt;
            _fryFxAt = Time.time + (danger ? Random.Range(0.10f, 0.18f) : Random.Range(0.18f, 0.32f));
            float r = _mesh != null ? Mathf.Max(0.08f, _mesh.bounds.extents.x * 0.75f) : 0.14f;
            Vector2 rnd = Random.insideUnitCircle * r;
            Vector3 at = transform.position + new Vector3(rnd.x, 0.04f, rnd.y);
            if (danger)
            {
                // Предупреждающий дым пережарки / сухой сковороды
                Color smoke = Burnt ? new Color(0.16f, 0.14f, 0.13f, 0.58f) : new Color(0.38f, 0.34f, 0.30f, 0.44f);
                CCHeatFx.Wisp(at, Vector3.up * Random.Range(0.35f, 0.65f) + new Vector3(rnd.x * 0.4f, 0f, rnd.y * 0.4f),
                              Random.Range(0.14f, 0.24f), smoke, Random.Range(0.75f, 1.25f));
            }
            else
            {
                // Аппетитный тёплый пар и редкие брызги золотистого масла
                Color steam = bot >= GoldFrom ? new Color(1f, 0.94f, 0.80f, 0.34f) : new Color(1f, 0.98f, 0.95f, 0.24f);
                CCHeatFx.Wisp(at, Vector3.up * Random.Range(0.24f, 0.48f), Random.Range(0.10f, 0.18f), steam, Random.Range(0.65f, 1.05f));
                if (Random.value < 0.45f)
                {
                    Vector3 pop = new Vector3(Random.Range(-0.45f, 0.45f), Random.Range(0.75f, 1.35f), Random.Range(-0.45f, 0.45f));
                    CCPowderFx.Crumb(at, pop, new Color(1f, 0.82f, 0.35f), Random.Range(0.008f, 0.015f), true);
                }
            }
        }

        private void OwnerInput()
        {
            LocalCatchInput();
            if (_food != null && CCHands.HeldByLocal(_food)) { StopShaping(); HandFormInput(); return; }   // v36: в лапах — лепка шлепками
            if (_food == null || _food.IsConsumed || _food.IsHeld) { StopShaping(); return; }
            Camera cam = Camera.main;
            if (cam == null) { StopShaping(); return; }
            Ray ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));

            // переворот — R, глядя на котлету
            if (_keyFlip && Shaped && Input.GetKeyDown(_flipKey) && AimedPatty(ray) == this && !HoldsTool(cam, "SanderItem"))
            {
                _flipT = 0f;
                CmdFlip();
            }

            if (Shaped)
            {
                StopShaping();
                // хлопок мастерком — ЛКМ по котлете
                if (_loose.Value > 0 && Input.GetMouseButtonDown(0) && AimedPatty(ray) == this && HoldsTool(cam, "ScoopItem"))
                {
                    _patT = 0f;
                    CmdPat();
                }
                return;
            }

            if (!Input.GetMouseButton(0)) { StopShaping(); return; }
            if (!_shaping)
            {
                if (!Input.GetMouseButtonDown(0)) return;
                if (AimedPatty(ray) != this) return;
                if (!HoldsTool(cam, "ScoopItem"))
                {
                    if (_log) Debug.Log("[Котлета] формуют МАСТЕРКОМ: возьми мастерок (F) и зажми ЛКМ на комке", this);
                    return;
                }
                if (_food.Count < _minPortions)
                {
                    if (_log) Debug.Log($"[Котлета] мало фарша: {_food.Count} из {_minPortions} порц. — брось ещё мастерок на комок (ПКМ)", this);
                    return;
                }
                _shaping = true; _hasPrev = false;
                if (_log) Debug.Log($"[Котлета] «{name}»: формую — води мышью по кругу (форма {Mathf.RoundToInt(Shape01 * 100f)}%)", this);
            }
            // круги мышью: копим поворот направления движения (полный круг = 360°); мастерок ходит по кругу так же
            Vector2 d = new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y"));
            if (d.sqrMagnitude > 0.0004f)
            {
                float a = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
                if (_hasPrev)
                {
                    float signed = Mathf.DeltaAngle(_prevAngle, a);
                    float turn = Mathf.Abs(signed);
                    if (turn < 90f) { _shapeAcc += turn / 360f; _toolAngle += signed * Mathf.Deg2Rad; }
                }
                _prevAngle = a; _hasPrev = true;
            }
            if (Time.time >= _sendAt && _shapeAcc > 0.02f)
            {
                _sendAt = Time.time + 0.1f;
                CmdShape(_shapeAcc);
                _shapeAcc = 0f;
            }
        }

        private void StopShaping()
        {
            if (!_shaping) return;
            _shaping = false; _hasPrev = false;
            if (_fpc != null) _fpc.SpeedMultiplier = 1f;                         // v37c: без сброса взгляда
            if (_shapeAcc > 0f) { CmdShape(_shapeAcc); _shapeAcc = 0f; }
        }

        private void LateUpdate()
        {
            // камера стоит, пока формуешь (как у пилы и растирания специй)
            if (_shaping && _fpc != null) { _fpc.HoldLook(); _fpc.SpeedMultiplier = 0f; }
            AnimateTrowel();
            AnimateSlap();
            FollowScoop();
        }

        /// <summary>
        /// Мастерок в руке: при формовке — ходит кругами по котлете, лезвием по фаршу; при хлопке — шлёп сверху.
        /// Ставим ПОСЛЕ руки (порядок выполнения 10000); по сети позу разносит NetworkTransform мастерка.
        /// </summary>
        private void AnimateTrowel()
        {
            bool pat = _patT >= 0f;
            if (pat) { _patT += Time.deltaTime; if (_patT > 0.3f) _patT = -1f; }
            if (_flipT >= 0f) { _flipT += Time.deltaTime; if (_flipT > 0.35f) _flipT = -1f; }
            float want = _shaping || pat ? 1f : 0f;
            _toolBlend = Mathf.MoveTowards(_toolBlend, want, Time.deltaTime * 8f);
            if (_toolBlend <= 0.001f || _trowel == null || _mesh == null) return;
            Bounds b = _mesh.bounds;
            float R = Mathf.Max(b.extents.x, b.extents.z) * Mathf.Abs(transform.lossyScale.x);
            Vector3 top = transform.TransformPoint(new Vector3(b.center.x, b.max.y, b.center.z));
            Vector3 pos; Quaternion rot;
            if (pat && !_shaping)
            {
                float k = _patT / 0.3f;
                float h = k < 0.4f ? Mathf.Lerp(R * 0.5f, 0.01f, k / 0.4f) : Mathf.Lerp(0.01f, R * 0.5f, (k - 0.4f) / 0.6f);
                pos = top + Vector3.up * h;
                Vector3 fwd = Vector3.ProjectOnPlane(Camera.main != null ? Camera.main.transform.forward : Vector3.forward, Vector3.up);
                if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
                rot = Quaternion.LookRotation(fwd.normalized, Vector3.up) * Quaternion.Euler(80f, 0f, 0f);    // лезвие плашмя
            }
            else
            {
                float a = _toolAngle;
                Vector3 radial = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                Vector3 tangent = new Vector3(-Mathf.Sin(a), 0f, Mathf.Cos(a));
                pos = top + radial * R * 0.55f + Vector3.up * (R * 0.06f);
                rot = Quaternion.LookRotation(tangent, Vector3.up) * Quaternion.Euler(60f, 0f, -20f);
            }
            _trowel.position = Vector3.Lerp(_trowel.position, pos, _toolBlend);
            _trowel.rotation = Quaternion.Slerp(_trowel.rotation, rot, _toolBlend);
        }

        private static readonly List<CutletPatty> _all = new List<CutletPatty>();
        public static IReadOnlyList<CutletPatty> All => _all;
        private void OnEnable() { if (!_all.Contains(this)) _all.Add(this); }
        private void OnDisable() { _all.Remove(this); if (_shaping) StopShaping(); }

        /// <summary>Котлета, к центру которой луч проходит ближе всех (в пределах досягаемости и радиуса). null — ни одной.</summary>
        private CutletPatty AimedPatty(Ray ray)
        {
            CutletPatty best = null; float bd = float.MaxValue;
            for (int i = 0; i < _all.Count; i++)
            {
                CutletPatty p = _all[i];
                if (p == null || p._food == null || p._food.IsConsumed || p._food.IsHeld || p._carrier.Value != null) continue;
                Bounds b = p._mesh != null ? p._mesh.bounds : new Bounds(Vector3.zero, Vector3.one * 0.3f);
                Vector3 c = p.transform.TransformPoint(b.center);
                Vector3 to = c - ray.origin;
                float along = Vector3.Dot(to, ray.direction);
                if (along < 0f || along > p._reach + b.extents.magnitude) continue;
                float off = (to - ray.direction * along).magnitude;
                float allow = Mathf.Max(0.12f, Mathf.Max(b.extents.x, b.extents.z) * Mathf.Abs(p.transform.lossyScale.x) * 1.3f);
                if (off > allow) continue;
                float score = off / allow + along * 0.01f;
                if (score < bd) { bd = score; best = p; }
            }
            return best;
        }

        /// <summary>В руке у этого игрока предмет такого класса (ScoopItem — мастерок/лопата)? По предмету, которым он владеет.</summary>
        private bool HoldsTool(Camera cam, string typeName)
        {
            if (_fpc == null) _fpc = cam.GetComponentInParent<FirstPersonController>();
            if (_fpc == null) _fpc = Object.FindFirstObjectByType<FirstPersonController>();
            foreach (InteractableItem it in Object.FindObjectsByType<InteractableItem>(FindObjectsSortMode.None))
            {
                if (it == null || !it.IsOwner || it.GetType().Name != typeName) continue;
                if (typeName == "ScoopItem") _trowel = it.transform;
                return true;
            }
            return false;
        }

        // ───────────────────────── СЕРВЕР ─────────────────────────

        [ServerRpc(RequireOwnership = false)]
        private void CmdShape(float turns)
        {
            if (_food == null || _food.IsConsumed || Shaped || _food.Count < _minPortions) return;
            turns = Mathf.Clamp(turns, 0f, 1f);
            int was = Mathf.FloorToInt(Shape01 * 4f);
            int v = Mathf.Clamp(_shape.Value + Mathf.RoundToInt(turns / _turnsNeeded * 255f), 0, 255);
            _shape.Value = (byte)v;
            int now = Mathf.FloorToInt(Shape01 * 4f);
            if (_log && now > was && now < 4) Debug.Log($"[Котлета] «{name}»: форма {now * 25}%", this);
            if (Shaped)
            {
                _food.ServerSetProductState(null, FoodState.Shaped);
                if (_log) Debug.Log($"[Котлета] «{name}»: СФОРМОВАНА — ровная круглая ({_food.Count} порц.). Дальше: на сухари (лоток/кучка), ЛКМ лапой по дуге — перевернуть", this);
            }
        }

        [ServerRpc(RequireOwnership = false)]
        private void CmdPat()
        {
            if (!Shaped || _food == null || _food.IsConsumed) return;
            if (_loose.Value == 0)
            {
                if (_log) Debug.Log($"[Котлета] «{name}»: хлопать нечего — брось сухари мастерком (ПКМ) на котлету", this);
                return;
            }
            int per = Mathf.Max(1, _patsPerSide);
            int use = Mathf.Max(1, Mathf.RoundToInt(_crumbsPerSide * 2f / per));           // половинок порции за хлопок
            use = Mathf.Min(use, _loose.Value);
            float add = use / (_crumbsPerSide * 2f);
            _loose.Value = (byte)(_loose.Value - use);
            int top = Mathf.Clamp(_coatTop.Value + Mathf.RoundToInt(add * 255f), 0, 255);
            bool wasBreaded = Breaded;
            _coatTop.Value = (byte)top;
            RpcPatFx();
            if (_log) Debug.Log($"[Котлета] «{name}»: прихлопнул — сверху {Mathf.RoundToInt(CoatTop01 * 100f)}%, снизу {Mathf.RoundToInt(CoatBot01 * 100f)}%" +
                                (CoatTop01 >= 0.8f && CoatBot01 < 0.8f ? " · переверни лопатой (ПКМ зажать, по дуге)" : ""), this);
            if (!wasBreaded && Breaded)
            {
                _food.ServerSetProductState(null, FoodState.Breaded);
                if (_log) Debug.Log($"[Котлета] «{name}»: В ПАНИРОВКЕ — с двух сторон. Дальше — сковорода с маслом, ПКМ по ней котлетой", this);
            }
        }

        [ServerRpc(RequireOwnership = false)]
        private void CmdFlip() { ServerFlip(); }

        [Server]
        private void ServerFlip()
        {
            if (!Shaped || _food == null || _food.IsConsumed) return;
            if (_stuck.Value) { if (_log) Debug.Log($"[Котлета] «{name}»: ПРИЛИПЛА — не перевернуть, сначала отскреби лопатой (ЛКМ по котлете)", this); return; }
            byte t = _coatTop.Value; _coatTop.Value = _coatBot.Value; _coatBot.Value = t;
            byte f = _fryTop.Value; _fryTop.Value = _fryBot.Value; _fryBot.Value = f;
            _flips.Value = (byte)(_flips.Value + 1);
            _fryAcc = 0f;
            if (_loose.Value > 0)
            {
                if (_log) Debug.Log($"[Котлета] «{name}»: перевернул — несхваченные сухари осыпались ({_loose.Value / 2f:0.#} порц.)", this);
                _loose.Value = 0;
            }
            // v39: ложится на то же место — без подскока (иначе котлеты в сковороде налезали друг на друга)
            Rigidbody rb = GetComponent<Rigidbody>();
            if (rb != null && !rb.isKinematic) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
            if (_log) Debug.Log(FryTop > 0.01f || FryBot > 0.01f
                ? $"[Котлета] «{name}»: перевернул — жарится сторона {Mathf.RoundToInt(FryBot * 100f)}%, сверху {Mathf.RoundToInt(FryTop * 100f)}%"
                : $"[Котлета] «{name}»: перевернул — сверху {Mathf.RoundToInt(CoatTop01 * 100f)}%, снизу {Mathf.RoundToInt(CoatBot01 * 100f)}%", this);
        }

        // ───────────────────────── ЖАРКА — сама, пока лежит в таре на огне (сковорода или кастрюля с маслом) ─────────────────────────

        private const byte FS_None = 0, FS_Cold = 1, FS_Dry = 2, FS_Butter = 3, FS_Oil = 4, FS_Both = 5, FS_Water = 6, FS_Raw = 7;
        private readonly SyncVar<byte> _fryState = new SyncVar<byte>(0);   // что сейчас с котлетой в таре (для HUD у всех)
        private readonly SyncVar<byte> _flips = new SyncVar<byte>(0);      // чётность — какая сторона внизу (для графика)
        private Cookware _pan;
        private float _panAt;
        private float _fryAcc;                                             // сервер: недокопленная доля прожарки нижней стороны

        /// <summary>Сковорода/кастрюля сама шлёт «Жарить/Варить» кускам — котлета это глотает и жарится своим тиком (ниже).</summary>
        public bool ServerHandleWork(FoodPiece piece, FoodProcess process, float seconds, float quality01)
        {
            return process == FoodProcess.Fry || process == FoodProcess.Bake || process == FoodProcess.Boil || process == FoodProcess.Torch;
        }

        public void ServerStopWork(FoodPiece piece) { }

        private void SetFS(byte v) { if (_fryState.Value != v) _fryState.Value = v; }

        /// <summary>Сервер, каждый кадр: тара под котлетой на огне → жарится нижняя сторона.</summary>
        private void ServerFryTick(float dt)
        {
            if (_food == null || _food.IsConsumed || _food.IsHeld || _carrier.Value != null) { _pan = null; _cooledPan = null; SetFS(FS_None); return; }
            if (Time.time >= _panAt)
            {
                _panAt = Time.time + 0.25f;
                _pan = PanUnder();
                if (_pan != null && _pan != _cooledPan)                          // v40: холодная котлета остужает сковороду
                {
                    _cooledPan = _pan;
                    CookwareHeat h = _pan.GetComponent<CookwareHeat>();
                    if (h != null) h.ServerCoolBy(Portions * 0.5f, _core);
                }
            }
            if (_pan == null) { SetFS(FS_None); return; }
            if (!_pan.IsHeating) { SetFS(FS_Cold); return; }
            if (!Shaped) { SetFS(FS_Raw); FryHint("сначала сформуй котлету, потом жарь"); return; }
            if (Burnt) return;
            int fat = Fats(_pan);
            if ((fat & 3) == 0 && (fat & 4) != 0) { SetFS(FS_Water); FryHint("в воде/молоке котлету не жарят — нужна сковорода или кастрюля с маслом"); return; }
            fat &= 3;
            if (fat != 0 && (_fat.Value | fat) != _fat.Value) _fat.Value = (byte)(_fat.Value | fat);
            float speed = fat == 0 ? _dryPanSpeed : 1f;      // v39: сливочное или подсолнечное — одно и то же; без масла — пригорает быстрее
            // v38: корочка — от температуры сковороды: со 110 °C, при 180 — как раньше, 240 — почти вдвое быстрее (и горит)
            float panT = PanTemp();
            float tempK = FryRateAt(panT);
            if (tempK <= 0.01f) { SetFS(FS_Cold); FryHint("сковорода ещё не прогрелась — котлета не жарится, а тушится"); return; }
            speed *= tempK;
            if (fat == 0) { SetFS(FS_Dry); FryHint("сухая сковорода — котлета ПРИГОРАЕТ и прилипнет! налей масло (сливочное или подсолнечное)"); }
            else SetFS(FS_Both);
            // Копим дробь на сервере: за кадр прибавка ~0.0008 — меньше шага байта (1/127), без накопителя жарка стояла на 0%.
            float was = FryBot;
            _fryAcc += dt * speed / (_sideSeconds * _fryTimeK);
            float want = Mathf.Min(2f, was + _fryAcc);
            byte b = (byte)Mathf.Clamp(Mathf.FloorToInt(want / 2f * 255f), 0, 255);
            if (b != _fryBot.Value) { _fryBot.Value = b; _fryAcc = want - FryBot; }
            float now = FryBot;
            if (fat == 0 && !_stuck.Value && now >= _stickAt)
            {
                _stuck.Value = true;
                _scrapeLeft.Value = (byte)Mathf.Clamp(_scrapeHits, 1, 255);
                _food.PickupLocked = true;
                if (_log) Debug.Log($"[Котлета] «{name}»: ПРИЛИПЛА к сухой сковороде — снизу чёрный нагар! Отскреби: лопата/мастерок, ЛКМ по котлете ×{_scrapeHits}", this);
            }
            if (_log && Mathf.FloorToInt(was * 4f) != Mathf.FloorToInt(now * 4f))
            {
                if (now >= BurnAt) Debug.Log($"[Котлета] «{name}»: СГОРЕЛА снизу", this);
                else if (now >= GoldFrom && was < GoldFrom) Debug.Log($"[Котлета] «{name}»: низ золотой — " + (FryTop >= GoldFrom ? "готова, снимай!" : "переверни лопатой (ПКМ зажать, по дуге)"), this);
                else if (now > GoldTo && was <= GoldTo) Debug.Log($"[Котлета] «{name}»: низ темнеет — переверни/сними, а то сгорит", this);
                else if (now < GoldFrom) Debug.Log($"[Котлета] «{name}»: жарится в «{_pan.name}» {Mathf.RoundToInt(now * 100f)}%", this);
            }
            if (Burnt) _food.ServerSetProductState(null, FoodState.Burnt);
            else if (FriedBoth && _food.State != FoodState.Fried)
            {
                if (_core >= CoreDoneC) { _food.ServerSetProductState(null, FoodState.Fried); if (_log) Debug.Log($"[Котлета] «{name}»: ЖАРЕНАЯ — корочка с двух сторон и прожарилась внутри. На тарелку", this); }
                else FryHint("корочка с двух сторон есть — а внутри? проверь термощупом (готова с 71 °C)");
            }
        }

        private CookwareHeat _panHeat;
        private Cookware _panHeatOf, _cooledPan;

        /// <summary>
        /// v40: скорость корочки от температуры сковороды (1 — как надо). До 120 °C не жарится; 120→170 плавно до 1;
        /// дальше растёт медленно: 200 °C ×1.3, 240 °C ×1.7. Плавная кривая — без «сгорела за секунды».
        /// </summary>
        public static float FryRateAt(float t)
        {
            if (t <= 120f) return 0f;
            if (t <= 170f) { float k = (t - 120f) / 50f; return k * k * (3f - 2f * k); }
            return 1f + (t - 170f) / 100f;
        }

        /// <summary>v38: температура сковороды под котлетой (CookwareHeat), °C. Без него — «на огне 180».</summary>
        private float PanTemp()
        {
            if (_pan == null) return 20f;
            if (_panHeatOf != _pan) { _panHeatOf = _pan; _panHeat = _pan.GetComponent<CookwareHeat>(); }
            if (_panHeat != null) return _panHeat.TemperatureC;
            return _pan.IsHeating ? 180f : 20f;
        }

        /// <summary>
        /// v38: середина котлеты. Греется от сковороды (снизу, какой стороной ни лежит): тянется к min(0.6·T сковороды, 100 °C).
        /// При 180 °C — ~40 с до 71 °C (как корочка с двух сторон). Сильный огонь: корочка готова раньше, а внутри сырая.
        /// Сняли — медленно остывает. Большая котлета — дольше.
        /// </summary>
        private void ServerCoreTick(float dt)
        {
            if (_food == null || _food.IsConsumed || dt <= 0f) return;
            float te = 20f, k = 0.006f;
            if (_pan != null && !_food.IsHeld && Shaped)
            {
                float pt = PanTemp();
                te = Mathf.Clamp(pt * 0.6f, 20f, 100f);
                if (pt > 40f) k = 0.0283f;
            }
            k /= Mathf.Pow(Mathf.Max(1, Portions) / (float)Mathf.Max(1, _minPortions), 0.66f);
            float was = _core;
            _core = Mathf.Lerp(_core, te, 1f - Mathf.Exp(-k * dt));
            byte b = (byte)Mathf.Clamp(Mathf.RoundToInt(_core), 0, 255);
            if (b != _coreNet.Value) _coreNet.Value = b;
            if (_log && was < CoreDryC && _core >= CoreDryC) Debug.Log($"[Котлета] «{name}»: внутри {_core:0} °C — пересушивается!", this);
        }

        private void FryHint(string why)
        {
            if (_log && (why != _fryWhy || Time.time >= _fryLogAt)) { _fryLogAt = Time.time + 6f; Debug.Log($"[Котлета] «{name}»: {why}", this); }
            _fryWhy = why;
        }

        /// <summary>Тара с огнём, в которой лежит котлета (сковорода, кастрюля). Тарелки/миски без огня — не в счёт.</summary>
        private Cookware PanUnder()
        {
            Vector3 p = _mesh != null ? transform.TransformPoint(_mesh.bounds.center) : transform.position + Vector3.up * 0.05f;
            Cookware best = null; float bd = float.MaxValue;
            foreach (Cookware cw in Cookware.All)
            {
                if (cw == null || cw.Def == null || !cw.Def.NeedsHeatSource) continue;
                Collider iv = cw.InsideVolume;
                bool inside = cw.IsInside(p);
                Collider c = iv != null ? iv : cw.GetComponent<Collider>();
                if (!inside && c != null)
                {
                    Bounds bb = c.bounds;
                    bb.Expand(new Vector3(0.1f, 0.4f, 0.1f));       // котлета лежит на самом дне — чуть ниже «полости»
                    inside = bb.Contains(p);
                }
                if (!inside) continue;
                float d = (cw.transform.position - p).sqrMagnitude;
                if (d < bd) { bd = d; best = cw; }
            }
            return best;
        }


        /// <summary>Жиры в таре: 1 — сливочное масло, 2 — подсолнечное/растительное.</summary>
        private static int Fats(Cookware cw)
        {
            FoodDatabase db = FoodDatabase.Instance;
            if (db == null) return 3;
            int f = 0;
            for (int i = 0; i < cw.ViewCount; i++)
            {
                BagView v = cw.GetView(i);
                if (v.Count <= 0) continue;
                ProductDef d = db.Get(v.Product);
                if (d == null || string.IsNullOrEmpty(d.Title)) continue;
                string t = d.Title.ToLowerInvariant();
                if (t.Contains("сливочное масло") || t.Contains("масло сливоч")) f |= 1;
                else if (t.Contains("масло") && (t.Contains("подсолнеч") || t.Contains("растител"))) f |= 2;
                else if (t == "вода" || t.Contains("молоко") || t.Contains("бульон") || t.Contains("сливки")) f |= 4;
            }
            return f;
        }

        /// <summary>В любой таре котлета лежит собой (не растворяется в порции) — жарится, её можно достать.</summary>
        public bool ServerHandlePut(Cookware cw, out bool put)
        {
            put = true;
            if (cw.Def != null && !cw.Def.Absorbs) return false;     // сковорода и так держит куском
            cw.ServerAdoptLoose(_food);
            return true;
        }

        /// <summary>ПКМ котлетой в руке по сковороде — ровно на дно (рядом с другими котлетами, не внахлёст).</summary>
        public bool ServerHandleSecondary(FoodPiece piece, UseContext ctx)
        {
            if (ctx.Hand == null) return false;
            Vector3 dir = ctx.Direction.sqrMagnitude > 1e-6f ? ctx.Direction.normalized : Vector3.forward;
            Cookware pan = PanAlong(ctx.Origin, dir);
            if (pan == null) { if (_log) Debug.Log("[Котлета] ПКМ — смотри на сковороду (котлета ляжет на дно)", this); return false; }
            ctx.Hand.ServerDrop(dir, 0f);
            ServerPlaceIn(pan, dir);
            return true;
        }

        /// <summary>Тара по лучу (сковорода, тарелка, лоток).</summary>
        private Cookware PanAlong(Vector3 origin, Vector3 dir)
        {
            Cookware pan = null;
            RaycastHit[] hits = Physics.RaycastAll(origin, dir, 5f, ~0, QueryTriggerInteraction.Collide);
            float best = float.MaxValue;
            foreach (RaycastHit h in hits)
            {
                if (h.collider == null || h.transform.IsChildOf(transform) || h.distance >= best) continue;
                if (h.collider.GetComponentInParent<PlayerInteractor>() != null) continue;
                Cookware cw = h.collider.GetComponentInParent<Cookware>();
                if (cw == null) continue;
                best = h.distance; pan = cw;
            }
            return pan;
        }

        /// <summary>Ровно на дно тары, на свободное место рядом с другими котлетами (не внахлёст). Сервер; котлета уже не в руке.</summary>
        private void ServerPlaceIn(Cookware pan, Vector3 dir)
        {
            CookwareFillTuner tuner = pan.GetComponent<CookwareFillTuner>();
            Vector3 c; float rPan;
            if (tuner != null) { c = tuner.HeapCenterWorld; rPan = tuner.HeapBottomR; }
            else
            {
                Bounds bb = pan.InsideVolume != null ? pan.InsideVolume.bounds : new Bounds(pan.transform.position, Vector3.one * 0.5f);
                c = new Vector3(bb.center.x, bb.min.y, bb.center.z); rPan = Mathf.Min(bb.extents.x, bb.extents.z);
            }
            Bounds mb = _mesh != null ? _mesh.bounds : new Bounds(Vector3.zero, Vector3.one * 0.5f);
            float halfL = mb.extents.x, halfW = mb.extents.z;
            Vector3 right = Vector3.ProjectOnPlane(Quaternion.LookRotation(dir) * Vector3.right, Vector3.up);
            if (right.sqrMagnitude < 1e-4f) right = Vector3.right;
            right.Normalize();
            Vector3 fwd = Vector3.Cross(right, Vector3.up);
            // свободное место: сетка вокруг центра — бок о бок поперёк и в ряд вдоль; ближайшее к центру свободное
            Vector3 target = c; bool found = false; float bestD = float.MaxValue;
            float stepW = halfW * 2.3f, stepL = halfL * 2.15f;
            for (int i = -3; i <= 3; i++)
                for (int j = -2; j <= 2; j++)
                {
                    Vector3 cand = c + fwd * (i * stepW) + right * (j * stepL);
                    float dc = Vector3.Distance(cand, c);
                    if (dc >= bestD || (dc > rPan * 1.05f && (i != 0 || j != 0))) continue;
                    bool free = true;
                    foreach (CutletPatty o in _all)
                    {
                        if (o == null || o == this || o._food == null || o._food.IsHeld || o._food.IsConsumed) continue;
                        Vector3 op = o.transform.position; op.y = cand.y;
                        Vector3 rel = op - cand;
                        if (Mathf.Abs(Vector3.Dot(rel, fwd)) < halfW * 1.9f && Mathf.Abs(Vector3.Dot(rel, right)) < halfL * 1.9f) { free = false; break; }
                    }
                    if (free) { bestD = dc; target = cand; found = true; }
                }
            if (!found && _log) Debug.Log("[Котлета] в сковороде тесно — легла в центр поверх", this);
            Rigidbody rb = GetComponent<Rigidbody>();
            Quaternion rot = Quaternion.FromToRotation(Vector3.right, right);                                // длинная ось (X) — поперёк взгляда
            Vector3 pos = target + Vector3.up * 0.01f;
            if (rb != null) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; rb.position = pos; rb.rotation = rot; }
            transform.SetPositionAndRotation(pos, rot);
            if (_log) Debug.Log($"[Котлета] «{name}»: на сковороду «{pan.name}»" + (Fats(pan) == 0 && pan.Def != null && pan.Def.NeedsHeatSource ? " — ⚠ масла нет, пригорит" : ""), this);
        }

        // ───────────────────────── v41: НА ЛОПАТУ (ЛКМ коротко лопатой/мастерком) ─────────────────────────
        //   Клик (коротко, без дуги) — котлета ложится на лопату и едет на ней. Ещё клик — положить, куда смотришь:
        //   в сковороду/тарелку/лоток — ровно на свободное место, иначе — на стол/пол под прицелом.
        //   Зажал и повёл по дуге — это переворот (как раньше). Бросил лопату (G) — котлета падает.
        private readonly SyncVar<NetworkObject> _carrier = new SyncVar<NetworkObject>(null);
        [Header("v41: на лопате")]
        [Tooltip("Подвинуть котлету на полотне лопаты (в осях лопаты), если легла не туда")]
        [SerializeField] private Vector3 _scoopNudge = Vector3.zero;
        public bool OnScoop => _carrier.Value != null;
        private Vector3 _bladeLocal;
        private Transform _bladeOf;

        /// <summary>Котлета, которая сейчас на моей лопате (локально). null — нет.</summary>
        private static CutletPatty MineOnScoop()
        {
            PlayerHand h = CCHands.Local;
            if (h == null || !(h.HeldItem is ScoopItem sc)) return null;
            NetworkObject no = sc.NetworkObject;
            for (int i = 0; i < _all.Count; i++)
                if (_all[i] != null && _all[i]._carrier.Value == no) return _all[i];
            return null;
        }

        [ServerRpc(RequireOwnership = false)]
        private void CmdTakeOnScoop(NetworkConnection conn = null)
        {
            if (!Shaped || _food == null || _food.IsConsumed || _food.IsHeld || _stuck.Value || _carrier.Value != null) return;
            PlayerHand hand = HandOf(conn);
            if (hand == null || !(hand.HeldItem is ScoopItem sc) || (hand.transform.position - transform.position).sqrMagnitude > 6f * 6f) return;
            for (int i = 0; i < _all.Count; i++) if (_all[i] != null && _all[i]._carrier.Value == sc.NetworkObject) return;   // на лопате уже лежит
            foreach (Cookware cw in Cookware.All) if (cw != null) cw.ServerDropLoose(_food);
            _carrier.Value = sc.NetworkObject;
            Rigidbody rb = GetComponent<Rigidbody>();
            if (rb != null) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; rb.isKinematic = true; }
            SetSolid(false);
            _food.PickupLocked = true;
            if (_log) Debug.Log($"[Котлета] «{name}»: на лопате — ЛКМ: положить (в сковороду, на тарелку, на стол)", this);
        }

        [ServerRpc(RequireOwnership = false)]
        private void CmdPutFromScoop(Vector3 origin, Vector3 dir, NetworkConnection conn = null)
        {
            PlayerHand hand = HandOf(conn);
            if (hand == null || _carrier.Value == null || !(hand.HeldItem is ScoopItem sc) || sc.NetworkObject != _carrier.Value) return;
            dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : hand.transform.forward;
            if ((origin - hand.transform.position).sqrMagnitude > 9f) origin = hand.transform.position + Vector3.up;
            ServerReleaseScoop();
            Cookware pan = PanAlong(origin, dir);
            if (pan != null) { ServerPlaceIn(pan, dir); return; }
            // на стол / пол под прицелом, плашмя
            Vector3 at = transform.position;
            RaycastHit[] hits = Physics.RaycastAll(origin, dir, 4f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            foreach (RaycastHit h in hits)
            {
                if (h.collider == null || h.transform.IsChildOf(transform) || h.collider.GetComponentInParent<PlayerInteractor>() != null || h.distance >= best) continue;
                if (h.collider.GetComponentInParent<ScoopItem>() != null) continue;
                best = h.distance; at = h.point;
            }
            Vector3 right = Vector3.ProjectOnPlane(Quaternion.LookRotation(dir) * Vector3.right, Vector3.up);
            if (right.sqrMagnitude < 1e-4f) right = Vector3.right;
            Quaternion rot = Quaternion.FromToRotation(Vector3.right, right.normalized);
            Vector3 pos = at + Vector3.up * 0.02f;
            Rigidbody rb = GetComponent<Rigidbody>();
            if (rb != null) { rb.position = pos; rb.rotation = rot; }
            transform.SetPositionAndRotation(pos, rot);
            if (_log) Debug.Log($"[Котлета] «{name}»: сняли с лопаты", this);
        }

        [Server]
        private void ServerReleaseScoop()
        {
            if (_carrier.Value == null) return;
            _carrier.Value = null;
            Rigidbody rb = GetComponent<Rigidbody>();
            if (rb != null) { rb.isKinematic = false; rb.useGravity = true; rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
            SetSolid(true);
            if (!_stuck.Value) _food.PickupLocked = false;
        }

        private void SetSolid(bool on)
        {
            foreach (Collider c in GetComponentsInChildren<Collider>(true)) if (c != null && !c.isTrigger) c.enabled = on;
        }

        private static PlayerHand HandOf(NetworkConnection conn)
        {
            foreach (PlayerHand h in Object.FindObjectsByType<PlayerHand>(FindObjectsSortMode.None))
                if (h != null && h.Owner == conn) return h;
            return null;
        }

        /// <summary>У всех: котлета едет на полотне лопаты. Сервер: лопату бросили / выпустили — котлета падает.</summary>
        private void FollowScoop()
        {
            NetworkObject no = _carrier.Value;
            if (no == null) return;
            ScoopItem sc = no.GetComponent<ScoopItem>();
            if (sc == null) { if (base.IsServerInitialized) ServerReleaseScoop(); return; }
            if (base.IsServerInitialized && !(no.Owner != null && no.Owner.IsValid))   // лопату положили — котлета соскользнула
            {
                ServerReleaseScoop();
                return;
            }
            Transform t = sc.transform;
            if (_bladeOf != t)
            {
                _bladeOf = t;
                Bounds b = new Bounds(t.position, Vector3.zero); bool any = false;
                foreach (Renderer r in t.GetComponentsInChildren<Renderer>())
                {
                    if (r is ParticleSystemRenderer || r.transform.IsChildOf(transform)) continue;
                    if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
                }
                // полотно — дальний от ручки конец: центр рендеров, сдвинутый вперёд
                Vector3 c = t.InverseTransformPoint(b.center);
                Vector3 far = t.InverseTransformPoint(b.center + t.forward * b.extents.magnitude * 0.35f);
                _bladeLocal = Vector3.Lerp(c, far, 0.6f);
            }
            Vector3 fwd = Vector3.ProjectOnPlane(t.forward, Vector3.up);
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            Vector3 pos = t.TransformPoint(_bladeLocal) + t.rotation * _scoopNudge + Vector3.up * 0.03f;
            Quaternion rot = Quaternion.LookRotation(fwd.normalized, Vector3.up);
            transform.SetPositionAndRotation(pos, rot);
            if (base.IsServerInitialized) { Rigidbody rb = GetComponent<Rigidbody>(); if (rb != null) { rb.position = pos; rb.rotation = rot; } }
        }

        // ───────────────────────── v36: ЛЕПКА В ЛАПАХ (ЛКМ/ПКМ в ритм) ─────────────────────────

        /// <summary>Серия попаданий в ритм — общая для всех котлет этого игрока (держится, пока лепишь одну за другой).</summary>
        private static int _combo;
        private static float _comboAt = -10f;
        private const float ComboKeep = 5f;                      // между котлетами — до 5 с, серия не сгорает
        private float _lastSlapAt = -10f;
        private int _lastBtn = -1;
        private float _slapFxT = -1f;
        private int _slapSide;
        private bool _slapGood;
        private string _formMsg;
        private float _formMsgUntil;
        private Color _formMsgCol = Color.white;
        private Vector3 _modelBasePos;
        private bool _modelBaseSet;

        /// <summary>Комок в лапах у меня, не сформован — ЛКМ/ПКМ мои (не бросок).</summary>
        public bool CapturesMouse => _food != null && !Shaped && _food.Count >= _minPortions && CCHands.HeldByLocal(_food);

        private float Window => _window * (_bad.Value ? 0.7f : 1f);
        private static float ComboK(int combo) => 1f + Mathf.Min(combo, 10) * 0.1f;

        private void HandFormInput()
        {
            if (Shaped) return;
            if (_food.Count < _minPortions)
            {
                if (Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1)) FormMsg($"мало фарша ({_food.Count} из {_minPortions}) — брось комок в тару и возьми заново", new Color(1f, 0.7f, 0.4f));
                return;
            }
            int btn = Input.GetMouseButtonDown(0) ? 0 : Input.GetMouseButtonDown(1) ? 1 : -1;
            if (btn < 0) return;
            float now = Time.time;
            if (now - _comboAt > ComboKeep) _combo = 0;
            float since = now - _lastSlapAt;
            bool fresh = since > _beat * 2.5f;
            bool good, perfect = false;
            string verdict;
            if (fresh)
            {
                // первый шлепок (или долго думал) — ритм начинается отсюда. Посреди котлеты пауза — серия сгорает
                good = true;
                if (Shape01 > 0.01f && _combo > 0) { _combo = 0; verdict = "сбился с ритма"; }
                else verdict = _combo > 0 ? $"серия ×{ComboK(_combo):0.0}" : "шлёп!";
            }
            else if (btn == _lastBtn) { good = false; verdict = "той же лапой!"; }
            else
            {
                float err = since - _beat;
                good = Mathf.Abs(err) <= Window;
                perfect = Mathf.Abs(err) <= Window * 0.4f;
                verdict = good ? (perfect ? "ИДЕАЛЬНО!" : "шлёп!") : (err < 0f ? "рано!" : "поздно!");
            }
            if (good) _combo++; else _combo = 0;
            float amount = good ? ComboK(_combo) * (perfect ? 1.15f : 1f) : 0.4f;
            float wonk = good ? 0f : 0.07f;
            _lastSlapAt = now; _lastBtn = btn; _comboAt = now;
            FormMsg(verdict + (good && _combo >= 3 ? $"  серия {_combo}" : ""), good ? (perfect ? new Color(0.5f, 1f, 0.45f) : Color.white) : new Color(1f, 0.55f, 0.4f));
            SlapFx(btn, good);
            CmdSlap(amount, wonk, good, btn);
        }

        private void FormMsg(string m, Color c) { _formMsg = m; _formMsgCol = c; _formMsgUntil = Time.time + 0.9f; }

        [ServerRpc(RequireOwnership = true)]
        private void CmdSlap(float amount, float wonk, bool good, int side)
        {
            if (_food == null || _food.IsConsumed || Shaped || _food.Count < _minPortions) return;
            amount = Mathf.Clamp(amount, 0f, 2.5f);
            int was = Mathf.FloorToInt(Shape01 * 4f);
            _shape.Value = (byte)Mathf.Clamp(_shape.Value + Mathf.RoundToInt(amount / Mathf.Max(1, _slapsNeeded) * 255f), 0, 255);
            if (wonk > 0f) AddWonk(Mathf.Clamp(wonk, 0f, 0.2f));
            RpcSlapFx(side, good);
            if (Shaped)
            {
                _food.ServerSetProductState(null, FoodState.Shaped);
                if (_log) Debug.Log($"[Котлета] «{name}»: СЛЕПЛЕНА ({_food.Count} порц.)" + (Wonk01 > 0.5f ? " — кривая, бугристая" : Wonk01 > 0.2f ? " — чуть помятая" : " — ровная!") +
                                    (_bad.Value ? " · из плохого фарша" : "") + ". Дальше — в лоток с сухарями (ЛКМ лапой — перевернуть) или мастерком", this);
                return;
            }
            int now = Mathf.FloorToInt(Shape01 * 4f);
            if (_log && now > was) Debug.Log($"[Котлета] «{name}»: лепится {now * 25}%", this);
            float chance = (good ? _slipGood : _slipBad) * (_bad.Value ? 1.5f : 1f);
            if (Random.value < chance) ServerSlip();
        }

        /// <summary>v36: комок из плохого фарша (кучка на столе).</summary>
        [Server] public void ServerMarkBad() { if (_bad.Value) return; _bad.Value = true; if (_wonk.Value < 70) _wonk.Value = 70; }

        private void AddWonk(float v) => _wonk.Value = (byte)Mathf.Clamp(_wonk.Value + Mathf.RoundToInt(v * 255f), 0, 255);

        [ObserversRpc]
        private void RpcPatFx()
        {
            Vector3 c = _mesh != null ? transform.TransformPoint(_mesh.bounds.center) : transform.position + Vector3.up * 0.05f;
            Color crumbCol = new Color(0.95f, 0.72f, 0.34f);
            CCPowderFx.Puff(c + Vector3.up * 0.03f, Vector3.up, crumbCol, 0.16f, 0.8f);
            for (int i = 0; i < 6; i++)
            {
                Vector3 v = new Vector3(Random.Range(-0.8f, 0.8f), Random.Range(0.6f, 1.3f), Random.Range(-0.8f, 0.8f));
                CCPowderFx.Crumb(c, v, crumbCol, Random.Range(0.012f, 0.022f), false);
            }
        }

        [ObserversRpc(ExcludeOwner = true)]
        private void RpcSlapFx(int side, bool good) { SlapFx(side, good); }

        private void SlapFx(int side, bool good)
        {
            _slapFxT = 0f; _slapSide = side; _slapGood = good;
            if (_mesh == null) return;
            Vector3 c = transform.TransformPoint(_mesh.bounds.center);
            Color meatCol = new Color(0.82f, 0.44f, 0.40f);
            if (!good)
            {
                CCPowderFx.Hit(c, Vector3.up, meatCol, 0.12f, 0.5f, 0.6f);   // брызги фарша при промахе
            }
            else
            {
                for (int i = 0; i < 2; i++)
                {
                    Vector3 v = new Vector3(Random.Range(-0.55f, 0.55f), Random.Range(0.45f, 0.9f), Random.Range(-0.55f, 0.55f));
                    CCPowderFx.Crumb(c, v, meatCol, Random.Range(0.008f, 0.014f), true);
                }
            }
        }

        /// <summary>Комок в лапах при шлепке: сплющивается и прыгает в ту лапу, которой шлёпнули.</summary>
        private void AnimateSlap()
        {
            if (_model == null) return;
            if (!_modelBaseSet) { _modelBasePos = _model.localPosition; _modelBaseSet = true; _seenFlips = _flips.Value; }
            float R = _mesh != null ? _mesh.bounds.extents.x : 0.2f;
            Vector3 pos = _modelBasePos, scale = Vector3.one;
            Quaternion rot = Quaternion.identity;
            // шлепок в лапах: сплющился и прыгнул к той лапе
            if (_slapFxT >= 0f)
            {
                _slapFxT += Time.deltaTime;
                float k = Mathf.Clamp01(_slapFxT / 0.2f);
                float w = Mathf.Sin(k * Mathf.PI);
                float sq = (_slapGood ? 0.28f : 0.4f) * w;
                scale = new Vector3(1f + sq * 0.6f, 1f - sq, 1f + sq * 0.6f);
                pos += Vector3.right * ((_slapSide == 0 ? -1f : 1f) * R * 0.35f * w);
                if (k >= 1f) _slapFxT = -1f;
            }
            // v37: переворот — дугой: подлетает, кувырок через бок, ложится другой стороной
            if (_flips.Value != _seenFlips)
            {
                _seenFlips = _flips.Value;
                _flipArcT = _lastDragShown > 0.7f ? -1f : 0f;                     // перевернули мышью — уже лежит как надо
                _lastDragShown = 0f;
            }
            float drag = DragShown;
            if (drag > 0.001f && _flipArcT < 0f)
            {
                _lastDragShown = drag;
                Quaternion dr = Quaternion.AngleAxis(180f * drag, Vector3.right);   // кувырок через длинный бок
                Vector3 c = _mesh != null ? _mesh.bounds.center : Vector3.zero;
                pos += c - dr * c + Vector3.up * (Mathf.Sin(drag * Mathf.PI) * R * 1.2f);
                rot = dr;
            }
            else if (_fdPick != this && _flipDrag.Value == 0 && _flipArcT < 0f && _lastDragShown > 0f && _lastDragShown < 0.7f) _lastDragShown = 0f;
            if (_flipArcT >= 0f)
            {
                _flipArcT += Time.deltaTime;
                float k = Mathf.Clamp01(_flipArcT / 0.45f);
                float e = k * k * (3f - 2f * k);
                rot = Quaternion.AngleAxis(180f * (1f - e), Vector3.right);        // начинаем «как было» (данные уже перевёрнуты) → 0
                Vector3 c = _mesh != null ? _mesh.bounds.center : Vector3.zero;
                pos += c - rot * c;                                                   // крутим вокруг середины котлеты
                pos += Vector3.up * (Mathf.Sin(k * Mathf.PI) * R * 1.6f) + Vector3.right * (Mathf.Sin(k * Mathf.PI) * R * 0.5f);
                if (k >= 1f) _flipArcT = -1f;
            }
            _model.localScale = scale;
            _model.localPosition = pos;
            _model.localRotation = rot;
        }

        private int _seenFlips;
        private float _flipArcT = -1f;

        // ───────────────────────── v37b: ПЕРЕВОРОТ МИНИ-ИГРОЙ (ЛКМ за краешек + мышью по дуге) ─────────────────────────
        //   Пустые лапы, ЛКМ зажать на слепленной котлете — взял за краешек, камера стоит.
        //   Веди мышью ПО ДУГЕ (полукруг): котлета поднимается и переворачивается вслед за мышью.
        //   Довёл до конца — легла другой стороной. Отпустил раньше — шлёпнулась обратно.
        //   Слишком резко (быстрее Flip Min Seconds) — перекрутил: сухари сверху осыпались, котлета помялась.
        [Header("v37b: переворот мышью по дуге")]
        [Tooltip("Сколько градусов поворота мыши по дуге = полный переворот (полукруг = 180)")]
        [Range(90f, 540f)][SerializeField] private float _flipArcDegrees = 200f;
        [Tooltip("Быстрее — перекрутил (сухари осыпались)")]
        [Range(0f, 1.5f)][SerializeField] private float _flipMinSeconds = 0.35f;

        private readonly SyncVar<byte> _flipDrag = new SyncVar<byte>(0);    // 0..255 — насколько приподнята (видно всем)
        private static CutletPatty _fdPick;            // локально: какую котлету держим за край
        private static float _fdStart, _fdSendAt, _fdPrevA, _fdSent = -1f;
        private static bool _fdHasPrev, _fdTool;
        private static int _fdBtn;
        private static FirstPersonController _fdFpc;
        private float _fdLocal;                         // у того, кто переворачивает: свой прогресс (без задержки сети)
        private float _lastDragShown;
        public bool InFlipDrag => _flipDrag.Value > 0;

        private float DragShown => _fdPick == this ? _fdLocal : _flipDrag.Value / 255f;

        /// <summary>Ввод мини-игры — у одного экземпляра на клиенте (первая котлета в списке).</summary>
        private void BeamInput()
        {
            if (_all.Count == 0 || _all[0] != this) return;
            Camera cam = Camera.main;
            if (cam == null) return;
            if (UiModal.AnyOpen) { FlipDragEnd(false); return; }
            PlayerHand hand = CCHands.Local;
            bool paws = hand != null && !hand.HasItem;
            bool tool = hand != null && hand.HeldItem is ScoopItem;                 // v39: лопата / мастерок
            bool free = paws || tool;
            // v42: ЛОПАТОЙ — ЛКМ клик: взять на лопату / положить / отскрести; ПКМ зажать + дуга: перевернуть.
            //      ЛАПОЙ — ЛКМ зажать + дуга: перевернуть (в сухарях).
            if (_fdPick == null && tool && Input.GetMouseButtonDown(0))
            {
                CutletPatty carried = MineOnScoop();
                if (carried != null) { carried.CmdPutFromScoop(cam.transform.position, cam.transform.forward); return; }
                CutletPatty p = AimedPatty(cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f)));
                if (p != null && p.Shaped && !p._food.IsHeld && p._loose.Value == 0)
                {
                    if (p._stuck.Value) { p.CmdScrape(); p.ScrapeFx(); }
                    else { p.CmdTakeOnScoop(); p.FormMsg("на лопате — ЛКМ: положить", new Color(0.6f, 0.9f, 1f)); }
                }
                return;
            }
            int btn = tool ? 1 : 0;
            if (_fdPick == null && free && Input.GetMouseButtonDown(btn) && (tool || MineOnScoop() == null))
            {
                CutletPatty p = AimedPatty(cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f)));
                if (p != null && p.Shaped && !p._food.IsHeld && p._stuck.Value)
                {
                    p.FormMsg(tool ? "прилипла! сначала отскреби: ЛКМ лопатой" : "прилипла! отскреби лопатой или мастерком", new Color(1f, 0.55f, 0.4f));
                    p = null;
                }
                if (p != null && paws && p.OnHotPan)
                {
                    p.FormMsg("горячо! переворачивай лопатой: ПКМ зажать и по дуге", new Color(1f, 0.6f, 0.4f));
                    p = null;
                }
                if (p != null && p.Shaped && !p._food.IsHeld)
                {
                    _fdPick = p; p._fdLocal = 0f; _fdStart = Time.time; _fdHasPrev = false; _fdSent = -1f; _fdTool = tool; _fdBtn = btn;
                    if (_fdFpc == null) _fdFpc = cam.GetComponentInParent<FirstPersonController>();
                    if (_fdFpc == null) _fdFpc = Object.FindFirstObjectByType<FirstPersonController>();
                }
            }
            if (_fdPick == null) return;
            if (_fdPick._food == null || _fdPick._food.IsConsumed || _fdPick._food.IsHeld || !free || _fdPick._stuck.Value) { FlipDragEnd(false); return; }
            if (!Input.GetMouseButton(_fdBtn)) { FlipDragEnd(false); return; }
            if (_fdFpc != null) { _fdFpc.HoldLook(); _fdFpc.SpeedMultiplier = 0f; }
            // дуга: копим поворот НАПРАВЛЕНИЯ движения мыши (прямо — не считается, только по кругу)
            Vector2 d = new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y"));
            if (d.sqrMagnitude > 0.0004f)
            {
                float a = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
                if (_fdHasPrev)
                {
                    float turn = Mathf.Abs(Mathf.DeltaAngle(_fdPrevA, a));
                    if (turn < 90f) _fdPick._fdLocal = Mathf.Clamp01(_fdPick._fdLocal + turn / _flipArcDegrees);
                }
                _fdPrevA = a; _fdHasPrev = true;
            }
            if (_fdPick._fdLocal >= 1f) { FlipDragEnd(true); return; }
            if (Time.time >= _fdSendAt && Mathf.Abs(_fdPick._fdLocal - _fdSent) > 0.02f)
            {
                _fdSendAt = Time.time + 0.1f; _fdSent = _fdPick._fdLocal;
                _fdPick.CmdFlipDrag(_fdPick._fdLocal);
            }
        }

        private static void FlipDragEnd(bool done)
        {
            if (_fdFpc != null) _fdFpc.SpeedMultiplier = 1f;                     // v37c: камера остаётся где была (без сброса взгляда в центр)
            CutletPatty p = _fdPick;
            _fdPick = null;
            if (p == null) return;
            if (done)
            {
                bool tooFast = Time.time - _fdStart < p._flipMinSeconds;
                p._lastDragShown = 1f;
                p.CmdFlipDone(tooFast);
                p.FormMsg(tooFast ? "перекрутил! сухари осыпались" : "перевернул!", tooFast ? new Color(1f, 0.6f, 0.4f) : new Color(0.5f, 1f, 0.45f));
            }
            else
            {
                if (p._fdLocal > 0.05f) p.FormMsg("не докрутил — шлёпнулась обратно", new Color(1f, 0.85f, 0.4f));
                p.CmdFlipDrag(0f);
            }
            p._fdLocal = 0f;
        }

        /// <summary>Котлета на горячей сковороде (жарится или сухо пригорает) — лапой не взяться.</summary>
        public bool OnHotPan { get { byte fs = _fryState.Value; return fs == FS_Dry || fs == FS_Butter || fs == FS_Oil || fs == FS_Both; } }

        private float _scrapeAt;

        [ServerRpc(RequireOwnership = false)]
        private void CmdScrape()
        {
            if (!_stuck.Value || _food == null || _food.IsConsumed || Time.time < _scrapeAt) return;
            _scrapeAt = Time.time + 0.18f;
            int left = Mathf.Max(0, _scrapeLeft.Value - 1);
            _scrapeLeft.Value = (byte)left;
            RpcScrape();
            if (left > 0) { if (_log) Debug.Log($"[Котлета] «{name}»: скребу — ещё {left}", this); return; }
            _stuck.Value = false;
            _food.PickupLocked = false;
            if (_log) Debug.Log($"[Котлета] «{name}»: ОТСКРЁБ — котлета свободна, снизу чёрный нагар", this);
        }

        [ObserversRpc(ExcludeOwner = false)]
        private void RpcScrape() { if (_fdPick == null) ScrapeFx(); }

        private float _scrapeFxAt;
        private void ScrapeFx()
        {
            if (Time.time < _scrapeFxAt) return;
            _scrapeFxAt = Time.time + 0.1f;
            _slapFxT = 0f; _slapSide = Random.value < 0.5f ? 0 : 1; _slapGood = true;         // дёрнулась
            Vector3 at = _mesh != null ? transform.TransformPoint(new Vector3(_mesh.bounds.center.x, _mesh.bounds.min.y, _mesh.bounds.center.z)) : transform.position;
            CCPowderFx.Hit(at, Vector3.up, new Color(0.12f, 0.08f, 0.05f), 0.12f, 0.7f, 0.8f);  // чёрная крошка нагара
        }

        /// <summary>v39: лопата (ScoopItem) не черпает, когда целишься в слепленную котлету — ЛКМ там = перевернуть / отскрести.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void HookScoop()
        {
            ScoopItem.ClaimLmb = cam =>
            {
                if (_fdPick != null) return true;
                if (!Input.GetMouseButtonDown(0) || _all.Count == 0 || _all[0] == null) return false;
                if (MineOnScoop() != null) return true;                                   // v41: положить котлету с лопаты
                CutletPatty p = _all[0].AimedPatty(cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f)));
                return p != null && p.Shaped && p._food != null && !p._food.IsHeld;
            };
            ScoopItem.ClaimRmb = cam =>                                                   // v42: ПКМ лопатой по котлете — переворот, не бросок
            {
                if (_fdPick != null && _fdBtn == 1) return true;
                if (!Input.GetMouseButtonDown(1) || _all.Count == 0 || _all[0] == null) return false;
                CutletPatty p = _all[0].AimedPatty(cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f)));
                return p != null && p.Shaped && p._food != null && !p._food.IsHeld;
            };
        }

        [ServerRpc(RequireOwnership = false)]
        private void CmdFlipDrag(float prog)
        {
            if (!Shaped || _food == null || _food.IsConsumed || _food.IsHeld) { _flipDrag.Value = 0; return; }
            _flipDrag.Value = (byte)Mathf.RoundToInt(Mathf.Clamp(prog, 0f, 0.99f) * 255f);
        }

        [ServerRpc(RequireOwnership = false)]
        private void CmdFlipDone(bool tooFast)
        {
            _flipDrag.Value = 0;
            if (!Shaped || _food == null || _food.IsConsumed || _food.IsHeld) return;
            ServerFlip();
            if (!tooFast) return;
            _coatTop.Value = (byte)Mathf.RoundToInt(_coatTop.Value * 0.65f);        // перекрутил: с верха осыпалось
            AddWonk(0.08f);
            if (_mesh != null) RpcSplat(transform.TransformPoint(_mesh.bounds.center));
            if (_log) Debug.Log($"[Котлета] «{name}»: перекрутил — сухари сверху осыпались ({Mathf.RoundToInt(CoatTop01 * 100f)}%)", this);
        }

        // ── выскользнула ──
        private float _slipT = -10f;            // у всех: когда выскользнула (для «ЛОВИ!»)
        private float _serverSlipAt = -10f;
        private float _slipFromY;

        [Server]
        private void ServerSlip()
        {
            PlayerHand hand = HandHolding();
            if (hand == null) return;
            Vector3 fwd = Vector3.ProjectOnPlane(hand.transform.forward, Vector3.up).normalized;
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
            hand.ServerDrop(fwd, 0f);
            Rigidbody rb = GetComponent<Rigidbody>();
            if (rb != null && !rb.isKinematic)
            {
                rb.linearVelocity = Vector3.up * Random.Range(4f, 5.5f) + fwd * Random.Range(0.6f, 1.6f) + Vector3.Cross(Vector3.up, fwd) * Random.Range(-1f, 1f);
                rb.angularVelocity = Random.onUnitSphere * 8f;
            }
            _serverSlipAt = Time.time;
            _slipFromY = transform.position.y;
            if (_log) Debug.Log($"[Котлета] «{name}»: ВЫСКОЛЬЗНУЛА! F — поймать", this);
            RpcSlip();
        }

        [ObserversRpc]
        private void RpcSlip() { _slipT = Time.time; _lastSlapAt = -10f; }

        private PlayerHand HandHolding()
        {
            foreach (PlayerHand h in Object.FindObjectsByType<PlayerHand>(FindObjectsSortMode.None))
                if (h != null && (Object)h.HeldItem == _food) return h;
            return null;
        }

        /// <summary>У всех: летит — F, и она снова в лапах (если рядом и лапы пустые).</summary>
        private void LocalCatchInput()
        {
            if (Time.time - _slipT > _catchSeconds || !Input.GetKeyDown(KeyCode.F)) return;
            PlayerHand h = CCHands.Local;
            if (h == null || h.HasItem || (h.transform.position - transform.position).sqrMagnitude > 4.5f * 4.5f) return;
            _slipT = -10f;
            CmdCatch();
        }

        [ServerRpc(RequireOwnership = false)]
        private void CmdCatch(NetworkConnection conn = null)
        {
            if (_food == null || _food.IsConsumed || _food.IsHeld || Time.time - _serverSlipAt > _catchSeconds + 0.4f) return;
            foreach (PlayerHand h in Object.FindObjectsByType<PlayerHand>(FindObjectsSortMode.None))
            {
                if (h == null || h.Owner != conn || h.HasItem) continue;
                if ((h.transform.position - transform.position).sqrMagnitude > 5f * 5f) return;
                if (h.ServerTryHold(_food))
                {
                    _serverSlipAt = -10f;
                    if (_log) Debug.Log($"[Котлета] «{name}»: ПОЙМАЛ!", this);
                }
                return;
            }
        }

        /// <summary>Сервер: не поймали — шмякнулась: помялась; упала ниже, чем летела (на пол) — ещё и грязная.</summary>
        private void ServerSlipTick()
        {
            if (_serverSlipAt < 0f || _food == null) return;
            if (_food.IsHeld) { _serverSlipAt = -10f; return; }
            float t = Time.time - _serverSlipAt;
            Rigidbody rb = GetComponent<Rigidbody>();
            bool still = rb == null || rb.isKinematic || rb.linearVelocity.sqrMagnitude < 0.16f;
            if (t < 0.35f || (!still && t < 5f)) return;
            _serverSlipAt = -10f;
            bool floor = _slipFromY - transform.position.y > 0.6f;
            AddWonk(0.25f);
            if (floor) _food.ServerDirty(0.6f);
            if (_log) Debug.Log($"[Котлета] «{name}»: ШМЯК — " + (floor ? "об пол: помятая и грязная" : "помялась"), this);
            if (_mesh != null) RpcSplat(transform.TransformPoint(_mesh.bounds.center));
        }

        [ObserversRpc]
        private void RpcSplat(Vector3 at) { CCPowderFx.Hit(at, Vector3.up, new Color(0.8f, 0.45f, 0.42f), 0.2f, 1f, 1f); }

        // ── ЛКМ пустой лапой: взять комок из тары / перевернуть котлету ──

        /// <summary>Сервер (из шлепка лапой): по котлете — перевернуть; по таре с отбитым фаршем — комок в лапы. true — обработано.</summary>
        public static bool ServerPawUse(PlayerInteractor pi, Vector3 origin, Vector3 dir)
        {
            if (pi == null || pi.Hand == null || pi.Hand.HasItem) return false;
            float reach = pi.Reach + 0.5f;
            RaycastHit[] hits = Physics.RaycastAll(origin, dir, reach, ~0, QueryTriggerInteraction.Collide);
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            Cookware cwHit = null;
            foreach (RaycastHit h in hits)
            {
                if (h.collider == null || h.collider.GetComponentInParent<PlayerInteractor>() != null) continue;
                CutletPatty p = h.collider.GetComponentInParent<CutletPatty>();
                if (p != null && p._food != null && !p._food.IsHeld && !p._food.IsConsumed)
                {
                    return p.Shaped;                                             // v37b: переворот за край ведёт клиент (BeamInput)
                }
                Cookware c = h.collider.GetComponentInParent<Cookware>();
                if (c != null && cwHit == null) cwHit = c;                       // котлета может лежать дальше, внутри этой тары
                if (!h.collider.isTrigger) break;                                // стенка/дно/стол — дальше не тянемся
            }
            return cwHit != null && ServerTakeLump(pi, cwHit);
        }


        /// <summary>Из тары — стандартный комок отбитого (или плохого отбитого) фарша прямо в лапы.</summary>
        private static bool ServerTakeLump(PlayerInteractor pi, Cookware cw)
        {
            FoodDatabase db = FoodDatabase.Instance;
            if (db == null) return false;
            ProductDef good = null, bad = null;
            for (int i = 0; i < cw.ViewCount; i++)
            {
                BagView v = cw.GetView(i);
                if (v.Count <= 0) continue;
                ProductDef d = db.Get(v.Product);
                if (d == null) continue;
                if (d.Title == CookRecipeBook.Cutlets.Pounded) good = d;
                else if (d.Title == CookRecipeBook.Cutlets.BadPounded) bad = d;
            }
            ProductDef src = good != null ? good : bad;
            if (src == null) return false;
            CutletSettings st = CutletSettings.Instance;
            if (st == null || st.PattyPrefab == null) { Debug.LogWarning("[Котлеты] нет CutletSettings с префабом котлеты — меню Котлеты → 4, 5", cw); return true; }
            CutletPatty proto = st.PattyPrefab.GetComponent<CutletPatty>();
            int want = Mathf.Clamp(st.PawPortions, proto != null ? proto._minPortions : 1, proto != null ? proto._maxPortions : 24);
            int have = cw.CountOf(src.Id);
            if (have < (proto != null ? proto._minPortions : 1)) { Debug.Log($"[Котлеты] в «{cw.name}» мало фарша на котлету ({have} порц.)", cw); return true; }
            int n = Mathf.Min(want, have);
            float salt = 1f, pepper = 1f;
            CookwareTaste.TryGet(cw, src.Id, out salt, out pepper);
            ProductDef pattyDef = null;
            for (int id = 1; id < 4096 && pattyDef == null; id++) { ProductDef d = db.Get((ushort)id); if (d != null && d.Title == CookRecipeBook.Cutlets.Patty) pattyDef = d; }
            if (pattyDef == null) { Debug.LogWarning("[Котлеты] нет продукта «Котлета» — Котлеты → 1", cw); return true; }
            Vector3 at = pi.AimOrigin.position + pi.AimOrigin.forward * 0.6f;
            GameObject go = Object.Instantiate(st.PattyPrefab, at, Quaternion.identity);
            FoodPiece fp = go.GetComponent<FoodPiece>();
            CutletPatty cp = go.GetComponent<CutletPatty>();
            if (fp == null || cp == null) { Object.Destroy(go); Debug.LogError("[Котлеты] на префабе котлеты нет FoodPiece/CutletPatty", st.PattyPrefab); return true; }
            fp.ServerPreset(pattyDef, FoodState.Raw, (byte)100, 0, 100);
            InstanceFinder.ServerManager.Spawn(go);
            int took = cw.ServerTake(src.Id, n);
            fp.ServerSetCount(Mathf.Max(1, took));
            cp._bad.Value = src == bad;
            if (cp._bad.Value) cp._wonk.Value = 70;                              // плохой фарш — сразу бугристый
            cp.ServerSalt = salt; cp.ServerPepper = pepper;
            pi.Hand.ServerTryHold(fp);
            Debug.Log($"[Котлета] комок в лапах ({took} порц." + (src == bad ? ", плохой фарш" : "") + "). ЛКМ / ПКМ по очереди в ритм — лепить", go);
            return true;
        }

        // ── лоток с сухарями: низ обваливается сам, ЛКМ лапой — перевернуть ──
        private Cookware _tray;
        private float _trayAt, _trayAcc, _trayHintAt;
        private static ProductDef _crumbsDef;

        private void ServerTrayTick(float dt)
        {
            if (!Shaped || _food == null || _food.IsConsumed || _food.IsHeld || _carrier.Value != null) { _tray = null; return; }
            if (_flipDrag.Value > 0) { _tray = null; _trayHeap = null; return; }   // держат за край — не обваливается
            if (Time.time >= _trayAt) { _trayAt = Time.time + 0.25f; _tray = TrayUnder(); _trayHeap = _tray == null ? HeapUnder() : null; }
            if ((_tray == null && _trayHeap == null) || CoatBot01 >= 1f) return;
            float was = CoatBot01;
            _trayAcc += dt / _trayCoatSeconds;
            // сухарей на бок — _crumbsPerSide порций: берём по одной, пока обваливается
            float per = 1f / Mathf.Max(1, _crumbsPerSide);
            while (_trayAcc >= per)
            {
                int got = _tray != null ? _tray.ServerTake(_crumbsDef.Id, 1) : (_trayHeap != null && _trayHeap.Count > 0 ? _trayHeap.ServerTake(1) : 0);
                if (got <= 0)
                {
                    if (_log && Time.time >= _trayHintAt) { _trayHintAt = Time.time + 5f; Debug.Log($"[Котлета] «{name}»: сухари под котлетой кончились — досыпь", this); }
                    _trayHeap = null;
                    _trayAcc = 0f; return;
                }
                _trayAcc -= per;
                _coatBot.Value = (byte)Mathf.Clamp(_coatBot.Value + Mathf.RoundToInt(per * 255f), 0, 255);
            }
            if (_log && was < 0.8f && CoatBot01 >= 0.8f)
                Debug.Log($"[Котлета] «{name}»: низ в сухарях ✔" + (CoatTop01 >= 0.8f ? "" : " — ЛКМ лапой: перевернуть"), this);
            if (!Breaded || _food.State == FoodState.Breaded) return;
            _food.ServerSetProductState(null, FoodState.Breaded);
            if (_log) Debug.Log($"[Котлета] «{name}»: В ПАНИРОВКЕ — на сковороду", this);
        }

        private FoodHeap _trayHeap;
        private static readonly List<FoodHeap> _crumbHeaps = new List<FoodHeap>();
        private static float _crumbHeapsAt;

        /// <summary>v37: кучка сухарей на столе/полу прямо под котлетой (насыпали из мешка).</summary>
        private FoodHeap HeapUnder()
        {
            if (_crumbsDef == null) return null;
            if (Time.time >= _crumbHeapsAt)
            {
                _crumbHeapsAt = Time.time + 0.5f;
                _crumbHeaps.Clear();
                foreach (FoodHeap h in Object.FindObjectsByType<FoodHeap>(FindObjectsSortMode.None))
                    if (h != null && h.Count > 0 && h.Def == _crumbsDef) _crumbHeaps.Add(h);
            }
            if (_crumbHeaps.Count == 0) return null;
            Bounds mb = _mesh != null ? _mesh.bounds : new Bounds(Vector3.zero, Vector3.one * 0.4f);
            float R = Mathf.Max(0.25f, Mathf.Max(mb.extents.x, mb.extents.z) * Mathf.Abs(transform.lossyScale.x));
            Vector3 p = transform.position;
            FoodHeap best = null; float bd = float.MaxValue;
            foreach (FoodHeap h in _crumbHeaps)
            {
                if (h == null || h.Count <= 0) continue;
                Vector3 d = h.transform.position - p;
                if (Mathf.Abs(d.y) > 0.4f) continue;
                d.y = 0f;
                float dd = d.magnitude;
                if (dd < R * 1.1f && dd < bd) { bd = dd; best = h; }
            }
            return best;
        }

        /// <summary>Тара с сухарями, в которой лежит котлета (лоток, ведро).</summary>
        private Cookware TrayUnder()
        {
            if (_crumbsDef == null)
            {
                FoodDatabase db = FoodDatabase.Instance;
                if (db == null) return null;
                for (int id = 1; id < 4096 && _crumbsDef == null; id++) { ProductDef d = db.Get((ushort)id); if (d != null && d.Title == CookRecipeBook.Cutlets.Crumbs) _crumbsDef = d; }
                if (_crumbsDef == null) return null;
            }
            Vector3 p = _mesh != null ? transform.TransformPoint(_mesh.bounds.center) : transform.position + Vector3.up * 0.05f;
            foreach (Cookware cw in Cookware.All)
            {
                if (cw == null || cw.CountOf(_crumbsDef.Id) <= 0) continue;
                bool inside = cw.IsInside(p);
                if (!inside)
                {
                    Collider c = cw.InsideVolume != null ? cw.InsideVolume : cw.GetComponent<Collider>();
                    if (c != null) { Bounds bb = c.bounds; bb.Expand(new Vector3(0.1f, 0.4f, 0.1f)); inside = bb.Contains(p); }
                }
                if (inside) return cw;
            }
            return null;
        }

        // ── подсказки у прицела ──
        private static Texture2D _px;
        private static GUIStyle _formStyle;

        private void FormGUI()
        {
            if (_food == null || Shaped || !CCHands.HeldByLocal(_food)) return;
            if (_px == null) { _px = new Texture2D(1, 1) { hideFlags = HideFlags.DontSave }; _px.SetPixel(0, 0, Color.white); _px.Apply(); }
            if (_formStyle == null) _formStyle = new GUIStyle(GUI.skin.label) { richText = true, alignment = TextAnchor.MiddleCenter, fontSize = 18, fontStyle = FontStyle.Bold };
            float cx = Screen.width * 0.5f, cy = Screen.height * 0.5f + 70f;
            float W = 320f, H = 14f;
            // полоска ритма: зелёная зона в центре, метка едет к ней со стороны НУЖНОЙ лапы
            GUI.color = new Color(0f, 0f, 0f, 0.45f); GUI.DrawTexture(new Rect(cx - W * 0.5f, cy, W, H), _px);
            float zone = Window / _beat * W * 0.5f;
            GUI.color = new Color(0.4f, 1f, 0.45f, 0.55f); GUI.DrawTexture(new Rect(cx - zone, cy, zone * 2f, H), _px);
            GUI.color = new Color(1f, 1f, 1f, 0.9f); GUI.DrawTexture(new Rect(cx - 1f, cy - 3f, 2f, H + 6f), _px);
            float since = Time.time - _lastSlapAt;
            bool started = since <= _beat * 2.5f;
            int next = _lastBtn == 0 ? 1 : 0;
            if (started)
            {
                float k = Mathf.Clamp(since / _beat, 0f, 2f);                  // 1 — пора
                float side = next == 0 ? -1f : 1f;
                float x = cx + side * (1f - k) * W * 0.5f;
                bool inZone = Mathf.Abs(since - _beat) <= Window;
                GUI.color = inZone ? new Color(0.5f, 1f, 0.45f) : new Color(1f, 0.85f, 0.3f);
                GUI.DrawTexture(new Rect(x - 5f, cy - 6f, 10f, H + 12f), _px);
            }
            GUI.color = Color.white;
            string hand = !started ? "ЛКМ или ПКМ — начать" : next == 0 ? "◀ ЛКМ" : "ПКМ ▶";
            GUI.Label(new Rect(cx - 200f, cy + H + 4f, 400f, 24f), $"<size=15>{hand} · лепится {Mathf.RoundToInt(Shape01 * 100f)}%</size>", _formStyle);
            if (_combo >= 2 && Time.time - _comboAt <= ComboKeep)
                GUI.Label(new Rect(cx - 200f, cy - 34f, 400f, 28f), $"<color=#FFD36A>СЕРИЯ {_combo}  ×{ComboK(_combo):0.0}</color>", _formStyle);
            if (Time.time < _formMsgUntil && !string.IsNullOrEmpty(_formMsg))
            {
                GUI.color = _formMsgCol;
                GUI.Label(new Rect(cx - 200f, cy - 62f, 400f, 28f), _formMsg, _formStyle);
                GUI.color = Color.white;
            }
        }

        /// <summary>v37b: держишь котлету за край — дуга-подсказка и сколько осталось.</summary>
        private void FlipGUI()
        {
            bool mine = _fdPick == this;
            bool msg = Time.time < _formMsgUntil && !string.IsNullOrEmpty(_formMsg) && !CCHands.HeldByLocal(_food);
            if (!mine && !msg) return;
            if (_formStyle == null) _formStyle = new GUIStyle(GUI.skin.label) { richText = true, alignment = TextAnchor.MiddleCenter, fontSize = 18, fontStyle = FontStyle.Bold };
            float cx = Screen.width * 0.5f, cy = Screen.height * 0.5f;
            if (mine)
            {
                if (_px == null) { _px = new Texture2D(1, 1) { hideFlags = HideFlags.DontSave }; _px.SetPixel(0, 0, Color.white); _px.Apply(); }
                // полукруг из точек: пройденная часть — зелёная
                const int N = 24; float r = 70f;
                for (int i = 0; i <= N; i++)
                {
                    float k = i / (float)N, a = Mathf.PI * (1f - k);
                    Vector2 q = new Vector2(cx + Mathf.Cos(a) * r, cy - Mathf.Sin(a) * r);
                    GUI.color = k <= _fdLocal ? new Color(0.45f, 1f, 0.45f, 0.95f) : new Color(1f, 1f, 1f, 0.35f);
                    GUI.DrawTexture(new Rect(q.x - 4f, q.y - 4f, 8f, 8f), _px);
                }
                GUI.color = Color.white;
                GUI.Label(new Rect(cx - 220f, cy + 20f, 440f, 26f), $"<size=15>веди мышью по дуге · переворот {Mathf.RoundToInt(_fdLocal * 100f)}%</size>", _formStyle);
            }
            if (msg)
            {
                GUI.color = _formMsgCol;
                GUI.Label(new Rect(cx - 220f, cy - 110f, 440f, 28f), _formMsg, _formStyle);
                GUI.color = Color.white;
            }
        }

        private void CatchGUI()
        {
            if (Time.time - _slipT > _catchSeconds) return;
            PlayerHand h = CCHands.Local;
            if (h == null || h.HasItem || (h.transform.position - transform.position).sqrMagnitude > 4.5f * 4.5f) return;
            if (_formStyle == null) _formStyle = new GUIStyle(GUI.skin.label) { richText = true, alignment = TextAnchor.MiddleCenter, fontSize = 18, fontStyle = FontStyle.Bold };
            GUI.Label(new Rect(Screen.width * 0.5f - 200f, Screen.height * 0.5f - 90f, 400f, 40f), "<size=30><color=#FF6A4A>ЛОВИ! [F]</color></size>", _formStyle);
        }

        // ───────────────────────── ВИД ─────────────────────────

        private readonly PattyAppearance _appearance = new PattyAppearance();

        private void Rebuild()
        {
            var state = (Portions, _shape.Value, _wonk.Value, _coatTop.Value, _coatBot.Value,
                _loose.Value, _fryTop.Value, _fryBot.Value);
            if (_model != null && _builtState.Equals(state)) return;
            _builtState = state;
            if (_model == null)
            {
                var go = new GameObject("CutletModel (auto)") { hideFlags = HideFlags.DontSave };
                go.layer = gameObject.layer;
                _model = go.transform; _model.SetParent(transform, false);
                _mesh = new Mesh { name = "Cutlet", hideFlags = HideFlags.DontSave };
                go.AddComponent<MeshFilter>().sharedMesh = _mesh;
                MeshRenderer mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = PattyAppearance.Material ?? (_material != null ? _material : Fallback());
            }
            float scale = Mathf.Max(0.25f, MeatCutSettings.WorldScale) / 4f;
            float mass = Mathf.Pow(Mathf.Max(1, Portions) / (float)_minPortions, 1f / 3f);
            float radius = _pattyRadius * _sizeK * scale * mass;
            if (!_appearance.Draw(_mesh,radius,Shape01,CoatTop01,CoatBot01,_loose.Value,FryTop,FryBot,Wonk01))
                BuildMesh(_mesh,radius,Shape01,CoatTop01,CoatBot01,_loose.Value,FryTop,FryBot,GetInstanceID(),Wonk01);
            else
                _appearance.Display(_model,radius,Shape01,CoatTop01,CoatBot01,_loose.Value,FryTop,FryBot,Wonk01);
            if (_box != null)
            {
                Bounds b = _mesh.bounds;
                _box.center = b.center;
                _box.size = new Vector3(Mathf.Max(0.02f, b.size.x), Mathf.Max(0.02f, b.size.y), Mathf.Max(0.02f, b.size.z));
            }
        }

        private struct Shp { public Vector3[] Bump; public float[] BumpA; public float R, K, W; }

        /// <summary>
        /// Точка поверхности по направлению (th: 0 — верх, π — низ; ph — вокруг). Комок (бугристый, высокий) ↔ «лодочка»
        /// (вытянутый овал, сужается к концам, купол сверху, плоское дно). Низ на y = 0.
        /// </summary>
        private static Vector3 Surf(Shp s, float th, float ph)
        {
            float R = s.R;
            Vector3 d = new Vector3(Mathf.Sin(th) * Mathf.Cos(ph), Mathf.Cos(th), Mathf.Sin(th) * Mathf.Sin(ph));
            float n = 1f;
            for (int b = 0; b < s.Bump.Length; b++) { float dd = Vector3.Dot(d, s.Bump[b]); if (dd > 0.6f) n += s.BumpA[b] * (dd - 0.6f) / 0.4f; }
            n += 0.06f * Mathf.Sin(ph * 5f + th * 3f) + 0.05f * Mathf.Sin(ph * 9f - th * 7f);
            Vector3 lump = new Vector3(d.x * R * 0.72f * n, (d.y * 0.5f + 0.5f) * R * 1.15f * n, d.z * R * 0.72f * n);
            float ct = Mathf.Cos(th), st = Mathf.Sin(th);
            float sy = Mathf.Sign(ct) * Mathf.Pow(Mathf.Abs(ct), 0.6f);
            float rxz = Mathf.Pow(Mathf.Max(0f, st), 0.6f);
            float cp = Mathf.Cos(ph), sp = Mathf.Sin(ph);
            float L = R * 1.45f, W = R * 0.8f * (1f - 0.22f * cp * cp);              // к концам уже — «лодочка»
            float H = R * 0.85f * (1f - 0.2f * cp * cp);                            // к концам ниже
            Vector3 boat = new Vector3(cp * rxz * L, (sy * 0.5f + 0.5f) * H, sp * rxz * W);
            if (sy < 0f) boat.y *= 0.6f;                                              // дно приплюснуто
            Vector3 res = Vector3.Lerp(lump, boat, s.K);
            if (s.W > 0.001f)                                                         // v36: кривая — бугры, «уши», перекос
            {
                float bump = (n - 1f) * 1.4f + 0.18f * Mathf.Sin(ph * 3f + 1.3f) + 0.1f * Mathf.Sin(ph * 2f - th);
                res.x *= 1f + s.W * bump; res.z *= 1f + s.W * bump * 0.8f;
                res.y *= 1f + s.W * (0.35f * (n - 1f) + 0.25f * Mathf.Cos(ph));
            }
            return res;
        }

        /// <summary>Корочка по жарке: 0 — сырая, 1 — золотая, 1.6+ — горелая.</summary>
        private static Color Fry(Color c, float f)
        {
            if (f <= 0.001f) return c;
            Color gold = new Color(0.78f, 0.50f, 0.22f), burnt = new Color(0.22f, 0.13f, 0.07f);
            Color g = Color.Lerp(c, Color.Lerp(c * 0.6f, gold, 0.7f), Mathf.Clamp01(f));
            return f <= GoldTo ? g : Color.Lerp(g, burnt, Mathf.Clamp01((f - GoldTo) / (BurnAt - GoldTo)));
        }

        /// <summary>
        /// Меш котлеты: поверхность (комок → лодочка); панировка — сотни мелких крошек по поверхности (доля = %),
        /// под ними — светлая основа (не розовое мясо); несхваченные сухари — тонкий слой крошек сверху.
        /// Жарка красит сторону: золотистая → коричневая → горелая.
        /// </summary>
        private static void BuildMesh(Mesh m, float R, float k, float coatTop, float coatBot, int loose, float fryTop, float fryBot, int seed, float wonk = 0f)
        {
            const int La = 18, Lo = 36;
            var v = new List<Vector3>(); var c = new List<Color>(); var t = new List<int>();
            var rnd = new System.Random(seed);
            var sh = new Shp { Bump = new Vector3[6], BumpA = new float[6], R = R, K = k, W = wonk };
            for (int i = 0; i < 6; i++)
            {
                Vector3 d = new Vector3((float)rnd.NextDouble() * 2 - 1, (float)rnd.NextDouble() * 1.4f - 0.4f, (float)rnd.NextDouble() * 2 - 1);
                sh.Bump[i] = d.sqrMagnitude > 1e-4f ? d.normalized : Vector3.up;
                sh.BumpA[i] = 0.25f + 0.3f * (float)rnd.NextDouble();
            }
            Color meat = Color.Lerp(new Color(0.82f, 0.45f, 0.42f), new Color(0.62f, 0.45f, 0.40f), wonk), dark = new Color(0.68f, 0.32f, 0.30f), onion = new Color(0.95f, 0.92f, 0.85f);
            Color crumbBase = new Color(0.86f, 0.72f, 0.50f);
            for (int i = 0; i <= La; i++)
            {
                float th = Mathf.PI * i / La;
                for (int j = 0; j <= Lo; j++)
                {
                    float ph = 2f * Mathf.PI * (j % Lo) / Lo;
                    v.Add(Surf(sh, th, ph));
                    float dy = Mathf.Cos(th);
                    float coat = dy > 0.1f ? coatTop : dy < -0.1f ? coatBot : (coatTop + coatBot) * 0.5f;
                    float fry = dy > 0.1f ? fryTop : dy < -0.1f ? fryBot : Mathf.Max(fryTop, fryBot) * 0.7f;
                    float sp2 = Mathf.Sin(ph * 13f + th * 17f + seed * 0.1f) * Mathf.Sin(ph * 7f - th * 11f);
                    Color col = sp2 > 0.75f ? onion : Color.Lerp(meat, dark, Mathf.Abs(Mathf.Sin(ph * 4f + th * 6f)) * 0.5f);
                    col = Color.Lerp(col, crumbBase, Mathf.Clamp01(coat * 1.3f));        // под панировкой — светлая основа
                    c.Add(Fry(col, fry));
                }
            }
            for (int i = 0; i < La; i++)
                for (int j = 0; j < Lo; j++)
                {
                    int a = i * (Lo + 1) + j, b = a + Lo + 1;
                    t.Add(a); t.Add(a + 1); t.Add(b);
                    t.Add(a + 1); t.Add(b + 1); t.Add(b);
                }
            // крошки панировки — по всей покрытой поверхности
            Color c1 = new Color(0.94f, 0.82f, 0.56f), c2 = new Color(0.86f, 0.67f, 0.38f), c3 = new Color(0.74f, 0.54f, 0.30f);
            for (int side = 0; side < 2; side++)
            {
                float coat = side == 0 ? coatTop : coatBot, fry = side == 0 ? fryTop : fryBot;
                int nC = Mathf.RoundToInt(coat * 520f);
                for (int q = 0; q < nC; q++)
                {
                    // верх: th 0..0.58π, низ: 0.42π..π (с бортиком)
                    float u = (float)rnd.NextDouble();
                    float th = side == 0 ? Mathf.Acos(1f - u * 1.25f) : Mathf.PI - Mathf.Acos(1f - u * 1.25f);
                    float ph = (float)rnd.NextDouble() * Mathf.PI * 2f;
                    Vector3 p = Surf(sh, th, ph);
                    Vector3 nrm = (Surf(sh, Mathf.Max(0.001f, th - 0.02f), ph) - Surf(sh, Mathf.Min(Mathf.PI - 0.001f, th + 0.02f), ph));
                    Vector3 tan = Surf(sh, th, ph + 0.02f) - Surf(sh, th, ph - 0.02f);
                    Vector3 nn = Vector3.Cross(nrm, tan).normalized;
                    if (Vector3.Dot(nn, p - new Vector3(0f, R * 0.3f, 0f)) < 0f) nn = -nn;
                    float s = R * (0.010f + 0.012f * (float)rnd.NextDouble());
                    float w = (float)rnd.NextDouble();
                    Color col = w < 0.4f ? c1 : w < 0.8f ? c2 : c3;
                    Crumb(v, c, t, p + nn * s * 0.3f, nn, s, Fry(col, fry), rnd);
                }
            }
            // несхваченные сухари — тонкий слой крошек по верху
            if (loose > 0)
            {
                int nL = Mathf.Min(420, loose * 70);
                for (int q = 0; q < nL; q++)
                {
                    float u = (float)rnd.NextDouble();
                    float th = Mathf.Acos(1f - u * 0.9f);
                    float ph = (float)rnd.NextDouble() * Mathf.PI * 2f;
                    Vector3 p = Surf(sh, th, ph) + Vector3.up * R * (0.01f + 0.025f * (float)rnd.NextDouble());
                    float s = R * (0.009f + 0.01f * (float)rnd.NextDouble());
                    float w = (float)rnd.NextDouble();
                    Crumb(v, c, t, p, Vector3.up, s, w < 0.5f ? c1 : c2, rnd);
                }
            }
            m.Clear();
            if (v.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.SetVertices(v); m.SetColors(c); m.SetTriangles(t, 0);
            m.RecalculateNormals(); m.RecalculateBounds();
        }

        /// <summary>Крошка: неровный приплюснутый многогранник, лежит на поверхности (нормаль nn).</summary>
        private static void Crumb(List<Vector3> v, List<Color> c, List<int> t, Vector3 p, Vector3 nn, float s, Color col, System.Random rnd)
        {
            Vector3 a = Vector3.Cross(nn, Mathf.Abs(nn.y) > 0.9f ? Vector3.right : Vector3.up).normalized, b = Vector3.Cross(nn, a);
            float rot = (float)rnd.NextDouble() * 6.283f;
            Vector3 ax = a * Mathf.Cos(rot) + b * Mathf.Sin(rot), bz = Vector3.Cross(nn, ax);
            int i0 = v.Count;
            for (int k = 0; k < 8; k++)
            {
                float jx = 0.7f + 0.6f * (float)rnd.NextDouble(), jz = 0.7f + 0.6f * (float)rnd.NextDouble();
                Vector3 q = p + ax * ((k & 1) == 0 ? -s : s) * jx + nn * ((k & 2) == 0 ? -s * 0.35f : s * 0.35f) + bz * ((k & 4) == 0 ? -s : s) * jz * 0.8f;
                v.Add(q); c.Add(k >= 2 && (k & 2) != 0 ? col : col * 0.9f);
            }
            int[] f = { 0, 2, 3, 0, 3, 1, 4, 5, 7, 4, 7, 6, 0, 1, 5, 0, 5, 4, 2, 6, 7, 2, 7, 3, 0, 4, 6, 0, 6, 2, 1, 3, 7, 1, 7, 5 };
            // ориентация граней по факту: наружу от центра крошки
            for (int k = 0; k < f.Length; k += 3)
            {
                Vector3 A = v[i0 + f[k]], B = v[i0 + f[k + 1]], C = v[i0 + f[k + 2]];
                Vector3 fc = (A + B + C) / 3f;
                if (Vector3.Dot(Vector3.Cross(B - A, C - A), fc - p) >= 0f) { t.Add(i0 + f[k]); t.Add(i0 + f[k + 1]); t.Add(i0 + f[k + 2]); }
                else { t.Add(i0 + f[k]); t.Add(i0 + f[k + 2]); t.Add(i0 + f[k + 1]); }
            }
        }

        private static Material _fb;
        private static Material Fallback()
        {
            if (_fb != null) return _fb;
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            _fb = new Material(sh) { hideFlags = HideFlags.DontSave };
            return _fb;
        }

#if UNITY_EDITOR
        public void EditorSetMaterial(Material m) { _material = m; }
#endif

        private void OnDestroy()
        {
            if (_shaping && _fpc != null) _fpc.SpeedMultiplier = 1f;
            _appearance.Release();
            if (_mesh != null) Destroy(_mesh);
        }

        // ───────────────────────── ПОДСКАЗКА ─────────────────────────

        private static GUIStyle _style, _small;
        private const int GraphN = 100;                       // точек графика (по 0.4 с — 40 с)
        private readonly float[] _hA = new float[GraphN], _hB = new float[GraphN];
        private int _hN;
        private float _hAt;

        /// <summary>У каждого игрока: копим историю прожарки обеих сторон для графика над котлетой.</summary>
        private void SampleGraph()
        {
            byte fs = _fryState.Value;
            bool active = fs == FS_Dry || fs == FS_Butter || fs == FS_Oil || fs == FS_Both;
            if (!active || Time.time < _hAt) return;
            _hAt = Time.time + 0.4f;
            bool odd = (_flips.Value & 1) != 0;
            if (_hN == GraphN)
            {
                System.Array.Copy(_hA, 1, _hA, 0, GraphN - 1);
                System.Array.Copy(_hB, 1, _hB, 0, GraphN - 1);
                _hN--;
            }
            _hA[_hN] = odd ? FryTop : FryBot;          // сторона 1 — та, что легла вниз первой
            _hB[_hN] = odd ? FryBot : FryTop;
            _hN++;
        }

        private string FryText()
        {
            int fb = Mathf.RoundToInt(FryBot * 100f), ft = Mathf.RoundToInt(FryTop * 100f);
            if (Burnt) return "Котлета <color=#FF8A6A>сгорела</color>";
            if (InGoldBoth && _food != null && _food.State != FoodState.Fried) return "Корочка золотая <color=#7CFC6A>✔</color> — а внутри? <color=#FFD36A>проверь термощупом</color>";
            if (InGoldBoth) return "Котлета жареная <color=#7CFC6A>✔</color> — на тарелку!";
            if (FryBot >= GoldFrom && FryTop < GoldFrom) return $"Низ золотой ✔ — <color=#FFD36A>переверни (ЛКМ по дуге)</color> · верх {ft}%";
            if (FryBot > GoldTo) return $"<color=#FF8A6A>Низ темнеет {fb}%</color> — переверни/сними!";
            if (FriedBoth && _food != null && _food.State != FoodState.Fried) return $"Корочка тёмная — а внутри? проверь термощупом (низ {fb}%, верх {ft}%)";
            if (FriedBoth) return $"Котлета жареная ✔ — снимай (низ {fb}%, верх {ft}%)";
            return $"Жарится низ {fb}% · ещё ~{Mathf.CeilToInt(Mathf.Max(0f, GoldFrom - FryBot) * _sideSeconds)} с · верх {ft}%";
        }

        private void OnGUI()
        {
            if (Event.current.type == EventType.Repaint) { FormGUI(); CatchGUI(); FlipGUI(); }    // v36, v37b
            if (!_hud || Event.current.type != EventType.Repaint || _food == null || _food.IsConsumed || _food.IsHeld) return;
            Camera cam = Camera.main;
            if (cam == null || _mesh == null) return;
            Bounds mb = _mesh.bounds;
            Vector3 w = transform.TransformPoint(new Vector3(mb.center.x, mb.max.y, mb.center.z)) + Vector3.up * 0.3f;
            if ((w - cam.transform.position).sqrMagnitude > 100f) return;
            Vector3 s = cam.WorldToScreenPoint(w);
            if (s.z <= 0f) return;
            string text; float bar = -1f;
            int top = Mathf.RoundToInt(CoatTop01 * 100f), bot = Mathf.RoundToInt(CoatBot01 * 100f);
            byte fs = _fryState.Value;
            bool fried = FryTop > 0.01f || FryBot > 0.01f;
            bool active = fs == FS_Dry || fs == FS_Butter || fs == FS_Oil || fs == FS_Both;
            bool graph = _hN > 1 || active;
            if (fs == FS_Water) text = "<color=#FF8A6A>В воде/молоке котлету не жарят</color> — нужна сковорода/кастрюля с маслом";
            else if (fs == FS_Raw) text = "Сначала сформуй котлету (мастерок, ЛКМ зажать и по кругу)";
            else if (fs == FS_Cold) text = (fried ? FryText() : "Котлета в сковороде") + "\n<color=#FFD36A>Огня нет — поставь на огонь (или ещё греется)</color>";
            else if (active || fried)
            {
                text = FryText();
                if (active && !Burnt)
                {
                    if (fs == FS_Dry) text += "\n<color=#FF8A6A>Сухо — пригорает! Налей масло</color>";

                }
            }
            else if (Breaded) text = "Котлета в панировке <color=#7CFC6A>✔</color> — на сковороду с маслом (ПКМ по сковороде)";
            else if (Shaped)
            {
                bar = (CoatTop01 + CoatBot01) * 0.5f;
                if (_loose.Value > 0) text = $"Сухари сверху — прихлопни мастерком (ЛКМ) · сверху {top}% · снизу {bot}%";
                else if (CoatTop01 >= 0.8f) text = $"Сверху {top}% ✔ — переверни (ЛКМ по дуге) и вторую сторону · снизу {bot}%";
                else text = $"Панировка: сухари мастерком на котлету (ПКМ) · сверху {top}% · снизу {bot}%";
            }
            else if (_food.Count < _minPortions) text = $"Комок фарша {_food.Count}/{_minPortions} порц. — брось ещё мастерок (ПКМ по комку)";
            else { bar = Shape01; text = _shaping ? $"Формуешь… {Mathf.RoundToInt(Shape01 * 100f)}% — води по кругу" : $"Формовать: мастерок, ЛКМ зажать и водить по кругу — {Mathf.RoundToInt(Shape01 * 100f)}%"; }

            if (_style == null) _style = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.MiddleCenter, fontSize = 13, wordWrap = false, richText = true };
            if (_small == null) _small = new GUIStyle(GUI.skin.label) { fontSize = 10, richText = true, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(0, 0, 0, 0) };
            if (_stuck.Value) text = $"<color=#FF8A6A>ПРИЛИПЛА!</color> Отскреби лопатой: ЛКМ по котлете ×{_scrapeLeft.Value}\n" + text;
            Vector2 size = _style.CalcSize(new GUIContent(text));
            const float GW = 250f, GH = 74f;
            float bw = Mathf.Max(size.x + 12f, graph ? GW + 16f : 160f);
            float gh = graph ? GH + 22f : 0f;
            float bh = size.y + (bar >= 0f ? 14f : 4f) + gh;
            Rect box = new Rect(s.x - bw * 0.5f, Screen.height - s.y - bh, bw, bh);
            Color was = GUI.color;
            if (graph)
            {
                GUI.color = new Color(0f, 0f, 0f, 0.55f);
                GUI.DrawTexture(new Rect(box.x, box.y, box.width, gh), Texture2D.whiteTexture);
                GUI.color = was;
                DrawGraph(new Rect(box.x + (box.width - GW) * 0.5f, box.y + 4f, GW, GH));
                box = new Rect(box.x, box.y + gh, box.width, bh - gh);
            }
            GUI.Box(box, text, _style);
            if (bar < 0f) return;
            Rect r = new Rect(box.x + 6f, box.yMax - 9f, box.width - 12f, 6f);
            GUI.color = new Color(0f, 0f, 0f, 0.65f); GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = Shaped ? new Color(0.90f, 0.70f, 0.40f) : new Color(0.95f, 0.6f, 0.2f);
            GUI.DrawTexture(new Rect(r.x, r.y, r.width * Mathf.Clamp01(bar), r.height), Texture2D.whiteTexture);
            GUI.color = was;
        }

        /// <summary>График прожарки: по X — время (40 с), по Y — прожарка 0..180%. Зелёная полоса — золотая корочка, красная — горит.
        /// Оранжевая линия — сторона 1, жёлтая — сторона 2; толстая — та, что сейчас внизу (жарится).</summary>
        private void DrawGraph(Rect g)
        {
            const float YMax = 1.8f;
            Color was = GUI.color;
            GUI.color = new Color(0.12f, 0.10f, 0.08f, 0.9f); GUI.DrawTexture(g, Texture2D.whiteTexture);
            float yGold0 = g.yMax - g.height * (GoldFrom / YMax), yGold1 = g.yMax - g.height * (GoldTo / YMax), yBurn = g.yMax - g.height * (BurnAt / YMax);
            GUI.color = new Color(0.30f, 0.75f, 0.30f, 0.45f); GUI.DrawTexture(new Rect(g.x, yGold1, g.width, yGold0 - yGold1), Texture2D.whiteTexture);
            GUI.color = new Color(0.85f, 0.25f, 0.15f, 0.45f); GUI.DrawTexture(new Rect(g.x, g.y, g.width, yBurn - g.y), Texture2D.whiteTexture);
            GUI.color = new Color(1f, 1f, 1f, 0.15f);
            for (int k = 1; k < 4; k++) GUI.DrawTexture(new Rect(g.x + g.width * k / 4f, g.y, 1f, g.height), Texture2D.whiteTexture);   // каждые 10 с
            GUI.color = was;
            bool odd = (_flips.Value & 1) != 0;                       // внизу сейчас сторона 2?
            Color cA = new Color(1f, 0.55f, 0.15f), cB = new Color(1f, 0.92f, 0.35f);
            float dx = g.width / (GraphN - 1);
            for (int i = 1; i < _hN; i++)
            {
                Vector2 a0 = new Vector2(g.x + (i - 1) * dx, g.yMax - g.height * Mathf.Min(_hA[i - 1], YMax) / YMax);
                Vector2 a1 = new Vector2(g.x + i * dx, g.yMax - g.height * Mathf.Min(_hA[i], YMax) / YMax);
                Vector2 b0 = new Vector2(g.x + (i - 1) * dx, g.yMax - g.height * Mathf.Min(_hB[i - 1], YMax) / YMax);
                Vector2 b1 = new Vector2(g.x + i * dx, g.yMax - g.height * Mathf.Min(_hB[i], YMax) / YMax);
                Line(b0, b1, odd ? 3f : 1.5f, cB);
                Line(a0, a1, odd ? 1.5f : 3f, cA);
            }
            if (_hN > 0)
            {
                float x = g.x + (_hN - 1) * dx;
                GUI.color = new Color(1f, 1f, 1f, 0.5f); GUI.DrawTexture(new Rect(x, g.y, 1f, g.height), Texture2D.whiteTexture); GUI.color = was;
            }
            GUI.Label(new Rect(g.x + 3f, yGold0 - 12f, 80f, 12f), "<color=#BFFFBF>золотая</color>", _small);
            GUI.Label(new Rect(g.x + 3f, g.y + 1f, 80f, 12f), "<color=#FFB0A0>горит</color>", _small);
            float ly = g.yMax + 3f;
            int a = Mathf.RoundToInt((odd ? FryTop : FryBot) * 100f), b = Mathf.RoundToInt((odd ? FryBot : FryTop) * 100f);
            GUI.Label(new Rect(g.x, ly, g.width * 0.5f, 14f), $"<color=#FF8C26>━ сторона 1: {a}%</color>" + (odd ? "" : " ▼"), _small);
            GUI.Label(new Rect(g.x + g.width * 0.5f, ly, g.width * 0.5f, 14f), $"<color=#FFEB59>━ сторона 2: {b}%</color>" + (odd ? " ▼" : ""), _small);
        }

        private static void Line(Vector2 a, Vector2 b, float width, Color c)
        {
            Vector2 d = b - a;
            float len = d.magnitude;
            if (len < 0.01f) return;
            Matrix4x4 m = GUI.matrix;
            Color was = GUI.color;
            GUI.color = c;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, a);
            GUI.DrawTexture(new Rect(a.x, a.y - width * 0.5f, len + 0.5f, width), Texture2D.whiteTexture);
            GUI.matrix = m;
            GUI.color = was;
        }
    }
}
