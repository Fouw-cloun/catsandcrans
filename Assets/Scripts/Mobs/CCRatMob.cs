using System.Collections.Generic;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;
using Food = CatCooks.Food;

/// <summary>
/// v186: КРЫСА СТРОЙКИ — живой моб зоны игрока и костра.
///
///  • Ползает и носится по всей рабочей области игрока (строго по твёрдому полу — не зависает на рамах шампуров,
///    оббегает тачки, столы, технику и колесо раздувания костра BellowsL!);
///  • Чаще всего тянется к зоне костра (BonfirePit) и плит;
///  • Прыгает в тары по многоступенчатой траектории:
///      Пол → Ступенька подставки (podstavka) → Верх опоры → Край/бортик посуды → Прыжок внутрь блюда!
///  • В режиме decorativeOnly = true (базовый этап) весело барахтается в таре, но НЕ портит порции игрока;
///  • Временный тестовый флаг allowEmptyHotCookwareForTests = true разрешает прыгать в любую пищевую тару
///    на огне / у костра (даже пустую, пока в текущем наборе нет масла);
///  • Противодействие:
///      – Пустая лапа (ЛКМ): обычный шлепок (knockSpeed = 7.5 м/с);
///      – Лопата в руке (ScoopItem + ЛКМ): мощный бейсбольный удар (shovelKnockSpeed = 22 м/с, up = 11.5 м/с) —
///        крыса с кувырками улетает ДАЛЕКО и возвращается через respawnDelay!
/// </summary>
public sealed class CCRatMob : NetworkBehaviour
{
    public enum RatState : byte { Run = 0, Sit = 1, Jump = 2, Stunned = 3, Hidden = 4, InDish = 5 }

    public static readonly List<CCRatMob> All = new();

    [Header("Режим поведения")]
    [Tooltip("true = декоративный базовый режим (прыгает в тары и барахтается, но НЕ портит еду игрока). Выключи для режима Хаоса.")]
    public bool decorativeOnly = true;
    [Tooltip("ВРЕМЕННО ДЛЯ ТЕСТОВ: true = крыса прыгает в ЛЮБУЮ пищевую тару на огне/у костра (даже пустую, без масла). Выключи на релизе!")]
    public bool allowEmptyHotCookwareForTests = true;

    [Header("Бег и зона костра")]
    [Tooltip("Скорость бега, м/с")] public float runSpeed = 2.9f;
    [Tooltip("Бегает в этом радиусе от точки появления, м")] public float wanderRadius = 15f;
    [Tooltip("Точка костра (если пусто — находится BonfirePit автоматически)")] public Transform bonfireAnchor;
    [Tooltip("Радиус тусовки вокруг костра, м")] public float bonfireRadius = 10f;
    [Tooltip("Вероятность выбрать прогулочную точку именно у костра (0..1)")] [Range(0f, 1f)] public float bonfireBias = 0.65f;
    [Tooltip("Слои земли (по ним бегает)")] public LayerMask groundMask = ~0;

    [Header("Пакости (приоритет: сковорода с маслом / костёр / готовящиеся тары)")]
    [Tooltip("Чует тару в этом радиусе, м")] public float smellRadius = 28f;
    [Tooltip("Раз в столько секунд (± половина) ищет горячую/готовящуюся тару")] public float mischiefEvery = 4.5f;
    [Tooltip("Сколько сидит/барахтается в таре, с")] public float dishTime = 7.5f;
    [Tooltip("Сколько порций портит в секунду, когда decorativeOnly = false")] public int spoilPerSecond = 2;
    [Tooltip("Доп. запас дистанции прыжка от края чаши посуды, м")] public float jumpReach = 1.85f;

    [Header("Удар игрока (лапа / лопата)")]
    [Tooltip("Через сколько секунд после удара появляется снова")] public float respawnDelay = 20f;
    [Tooltip("Отлёт от пустой лапы (горизонталь / вверх), м/с")] public float knockSpeed = 7.5f;
    public float knockUp = 5f;
    [Tooltip("Дальний бейсбольный отлёт от ЛОПАТЫ в руке (горизонталь / вверх), м/с")] public float shovelKnockSpeed = 22f;
    public float shovelKnockUp = 11.5f;
    [Tooltip("Макс. время полёта после удара лопатой, с")] public float shovelFlyDuration = 4.2f;

    [Header("Система безопасности (анти-застревание)")]
    [Tooltip("Если крыса застряла и не сдвигается > 0.45 м столько секунд — переспавнится рядом на безопасном полу, с")]
    public float stuckRespawnSeconds = 7.5f;

    [Header("Огонь и горячая сковорода → лапами вверх (предмет)")]
    [Tooltip("Префаб дохлой крысы лапами вверх (CCDeadRatItem + PickupItem)")]
    public CCDeadRatItem deadRatPrefab;
    [Tooltip("true = в огне костра или на горячей сковороде/кастрюле крыса падает лапами вверх и становится физичным предметом")]
    public bool turnIntoItemOnFire = true;
    [Tooltip("Сколько секунд барахтается на горячей сковороде, прежде чем шлёпнуться лапами вверх, с")]
    public float hotFaintDelay = 1.2f;

    [Header("Отладка")] public bool log = true;

    // ───── сеть ─────
    private readonly SyncVar<byte> _state = new(0);
    public RatState State => (RatState)_state.Value;

    // ───── сервер ─────
    private Vector3 _home, _goal;
    private float _stateUntil, _nextMischief, _stuckCheck, _spoilAcc;
    private Vector3 _stuckPos;
    private Vector3 _wdAnchorPos;
    private float _wdSince, _dishEnteredAt;
    private Food.Cookware _dish;
    private Vector3 _dishLocal;

    // Многоступенчатый маршрут прыжков (ступенька 1 → опора 2 → край посуды → внутрь блюда!)
    private struct ClimbStep
    {
        public Vector3 Point;
        public float PauseAfter;
        public bool IsInsideDish;
        public bool IsExitFloor;
    }
    private readonly List<ClimbStep> _climbQueue = new List<ClimbStep>(6);
    private int _climbIdx = -1;
    private bool _climbingNow;
    private Vector3 _jumpA, _jumpB;
    private float _jumpT0, _jumpDur, _jumpH;
    private ClimbStep _activeJump;

    private Vector3 _vel, _spinAxis;
    private float _flySpinSpeed = 900f;
    private readonly RaycastHit[] _hits = new RaycastHit[24];
    private readonly List<Bounds> _tireZones = new List<Bounds>();

    // ───── вид ─────
    private Transform _model, _body, _head, _earL, _earR, _stars;
    private readonly Transform[] _legs = new Transform[4]; // FL FR BL BR
    private readonly List<Transform> _tail = new();
    private readonly Dictionary<Transform, Quaternion> _rest = new();
    private Vector3 _bodyRestPos;
    private Renderer[] _renderers;
    private Vector3 _lastPos;
    private float _speedSmooth, _phase, _stateT, _vy;
    private RatState _shownState;

    private void Awake()
    {
        _model = transform.Find("Model");
        if (_model == null) return;
        _body = Deep(_model, "Body"); _head = Deep(_model, "Head");
        _earL = Deep(_model, "EarL"); _earR = Deep(_model, "EarR");
        _stars = Deep(_model, "Stars");
        _legs[0] = Deep(_model, "LegFL"); _legs[1] = Deep(_model, "LegFR");
        _legs[2] = Deep(_model, "LegBL"); _legs[3] = Deep(_model, "LegBR");
        for (int i = 0; i < 12; i++) { Transform t = Deep(_model, "Tail" + i); if (t == null) break; _tail.Add(t); }
        foreach (Transform t in new[] { _body, _head, _earL, _earR, _legs[0], _legs[1], _legs[2], _legs[3] })
            if (t != null) _rest[t] = t.localRotation;
        foreach (Transform t in _tail) _rest[t] = t.localRotation;
        if (_body != null) _bodyRestPos = _body.localPosition;
        _renderers = GetComponentsInChildren<Renderer>(true);
        _lastPos = transform.position;
    }

    private static Transform Deep(Transform root, string name)
    {
        if (root.name == name) return root;
        foreach (Transform c in root) { Transform r = Deep(c, name); if (r != null) return r; }
        return null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() { All.Clear(); }

    private void OnEnable() { if (!All.Contains(this)) All.Add(this); }
    private void OnDisable() => All.Remove(this);

    public override void OnStartServer()
    {
        base.OnStartServer();
        if (bonfireAnchor == null)
        {
            var bf = Object.FindFirstObjectByType<CatCooks.Food.Tools.BonfirePit>();
            if (bf != null) bonfireAnchor = bf.transform;
        }
        CacheTireAvoidZones();
        _home = transform.position;
        PushOutOfTireZones(ref _home);
        SnapFloor(ref _home);
        transform.position = _home;
        _stuckPos = _home;
        _wdAnchorPos = _home;
        _wdSince = Time.time;
        _stuckCheck = Time.time + 0.8f;
        NewGoal();
        _nextMischief = Time.time + Random.Range(2f, mischiefEvery);
    }

    public override void OnStartClient()
    {
        base.OnStartClient();
        _state.OnChange += (a, b, s) => { _stateT = 0f; ApplyHidden(); };
        ApplyHidden();
    }

    private void CacheTireAvoidZones()
    {
        _tireZones.Clear();
        foreach (var tb in Object.FindObjectsByType<SimpleTireBounce>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (tb == null) continue;
            Transform root = tb.transform.parent != null ? tb.transform.parent : tb.transform;
            Bounds b = default; bool has = false;
            foreach (Collider col in root.GetComponentsInChildren<Collider>(true))
            {
                if (col == null) continue;
                if (!has) { b = col.bounds; has = true; } else b.Encapsulate(col.bounds);
            }
            if (has)
            {
                b.Expand(new Vector3(1.1f, 2.0f, 1.1f));
                _tireZones.Add(b);
            }
        }
    }

    private bool IsInTireZone(Vector3 p)
    {
        for (int i = 0; i < _tireZones.Count; i++)
        {
            Bounds b = _tireZones[i];
            if (p.x >= b.min.x && p.x <= b.max.x && p.z >= b.min.z && p.z <= b.max.z)
                return true;
        }
        return false;
    }

    private void PushOutOfTireZones(ref Vector3 p)
    {
        for (int i = 0; i < _tireZones.Count; i++)
        {
            Bounds b = _tireZones[i];
            if (p.x >= b.min.x && p.x <= b.max.x && p.z >= b.min.z && p.z <= b.max.z)
            {
                Vector3 d = new Vector3(p.x - b.center.x, 0f, p.z - b.center.z);
                if (d.sqrMagnitude < 0.01f) d = Vector3.back;
                d.Normalize();
                float rad = Mathf.Max(b.extents.x, b.extents.z) + 0.6f;
                p.x = b.center.x + d.x * rad;
                p.z = b.center.z + d.z * rad;
            }
        }
    }

    // ═════════════════════════ УДАР ИГРОКА (ЛАПА / ЛОПАТА) ═════════════════════════

    [Server]
    public bool ServerKnock(Vector3 dir, Vector3 from) =>
        ServerLaunch(dir, from, knockSpeed, knockUp, 2.2f, 900f, "получила лапой — летит!");

    [Server]
    public bool ServerShovelBat(Vector3 dir, Vector3 from) =>
        ServerLaunch(dir, from, shovelKnockSpeed, shovelKnockUp, shovelFlyDuration, 1850f, "получила ЛОПАТОЙ — улетела в стратосферу!");

    [Server]
    private bool ServerLaunch(Vector3 dir, Vector3 from, float horizSpeed, float upSpeed, float duration, float spinDegPerSec, string logMsg)
    {
        RatState s = State;
        if (s == RatState.Stunned || s == RatState.Hidden) return false;
        dir = Vector3.ProjectOnPlane(dir, Vector3.up).normalized;
        if (dir.sqrMagnitude < .01f) dir = Vector3.ProjectOnPlane(transform.position - from, Vector3.up).normalized;
        if (dir.sqrMagnitude < .01f) dir = transform.forward;
        _vel = dir * horizSpeed + Vector3.up * upSpeed;
        _spinAxis = Vector3.Cross(Vector3.up, dir).normalized;
        if (_spinAxis.sqrMagnitude < .01f) _spinAxis = Vector3.right;
        _flySpinSpeed = spinDegPerSec;
        _dish = null;
        _climbingNow = false;
        _climbQueue.Clear();
        _climbIdx = -1;
        Set(RatState.Stunned, duration);
        if (log) Debug.Log($"[Крыса] {logMsg} (v={horizSpeed:0} м/с)", this);
        return true;
    }

    public static CCRatMob FindInCone(Vector3 origin, Vector3 direction, float maxDist, float maxAngleDeg = 48f, bool requireServer = true)
    {
        Vector3 flat = Vector3.ProjectOnPlane(direction, Vector3.up);
        if (flat.sqrMagnitude < 0.001f) return null;
        flat.Normalize();
        CCRatMob best = null;
        float bestScore = float.MaxValue;
        for (int i = 0; i < All.Count; i++)
        {
            CCRatMob rat = All[i];
            if (rat == null) continue;
            if (requireServer && !rat.IsServerInitialized) continue;
            RatState st = rat.State;
            if (st == RatState.Stunned || st == RatState.Hidden) continue;
            Vector3 to = rat.transform.position + Vector3.up * 0.12f - origin;
            float dist = to.magnitude;
            if (dist > maxDist) continue;
            Vector3 toFlat = Vector3.ProjectOnPlane(to, Vector3.up);
            float ang = toFlat.sqrMagnitude < 0.01f ? 0f : Vector3.Angle(flat, toFlat);
            if (ang > maxAngleDeg) continue;
            float score = dist + ang * 0.025f;
            if (score < bestScore) { bestScore = score; best = rat; }
        }
        return best;
    }

    // ═════════════════════════ СЕРВЕР: ПОВЕДЕНИЕ ═════════════════════════

    private void Set(RatState s, float seconds)
    {
        _state.Value = (byte)s;
        _stateUntil = Time.time + seconds;
    }

    private void Update()
    {
        if (IsServerInitialized) ServerTick(Time.deltaTime);
        if (IsClientInitialized || IsServerInitialized) Animate(Time.deltaTime);
    }

    private void ServerTick(float dt)
    {
        if (CheckSafetyWatchdog()) return;
        switch (State)
        {
            case RatState.Run: Run(dt); break;
            case RatState.Sit: SitTick(); break;
            case RatState.Jump: JumpTick(); break;
            case RatState.InDish: DishTick(dt); break;
            case RatState.Stunned: FlyTick(dt); break;
            case RatState.Hidden:
                if (Time.time >= _stateUntil) Respawn();
                break;
        }
    }

    // ───────── v187: Система безопасности — авто-переспавн при застревании или вылете за высоту ─────────

    private bool CheckSafetyWatchdog()
    {
        RatState st = State;
        if (st == RatState.Hidden || st == RatState.Stunned || st == RatState.InDish)
        {
            _wdAnchorPos = transform.position;
            _wdSince = Time.time;
            return false;
        }

        Vector3 pos = transform.position;
        if ((pos - _wdAnchorPos).sqrMagnitude >= 0.45f * 0.45f)
        {
            _wdAnchorPos = pos;
            _wdSince = Time.time;
        }

        bool stuckLong = stuckRespawnSeconds > 1f && (Time.time - _wdSince) >= stuckRespawnSeconds;
        bool badHeight = (st == RatState.Run || (st == RatState.Sit && !_climbingNow)) &&
                         (pos.y < _home.y - 1.5f || pos.y > _home.y + 5.5f);
        bool hungJump = st == RatState.Jump && Time.time > _stateUntil + 1.5f;

        if (!stuckLong && !badHeight && !hungJump) return false;

        string why = badHeight ? $"вне высоты (y={pos.y:F2})" : hungJump ? "завис прыжок" : $"застряла на {Time.time - _wdSince:F1} с";
        SafetyRespawnNear(why);
        return true;
    }

    [Server]
    public Vector3 ServerForceSafetyRespawn() => SafetyRespawnNear("принудительный тест безопасности");

    private Vector3 SafetyRespawnNear(string reason)
    {
        Vector3 safe = FindSafeRelocateSpot(transform.position);
        transform.SetPositionAndRotation(safe, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
        _dish = null;
        _climbingNow = false;
        _climbQueue.Clear();
        _climbIdx = -1;
        _stuckPos = safe;
        _wdAnchorPos = safe;
        _wdSince = Time.time;
        _stuckCheck = Time.time + 0.85f;
        _nextMischief = Time.time + 2.5f;
        NewGoal();
        Set(RatState.Run, 99f);
        if (log) Debug.Log($"[Крыса] система безопасности ({reason}) — переспавнена в безопасной точке {safe:F1}", this);
        return safe;
    }

    private Vector3 FindSafeRelocateSpot(Vector3 nearPos)
    {
        // Сначала ищем чуть другую чистую точку рядом (2..6.5 м от текущего места), затем вокруг _home
        for (int attempt = 0; attempt < 24; attempt++)
        {
            Vector3 center = attempt < 14 ? nearPos : _home;
            float minR = attempt < 14 ? 2.0f : 1.0f;
            float maxR = attempt < 14 ? 6.5f : Mathf.Min(wanderRadius, 10f);
            float ang = (attempt * 47f + Random.Range(-15f, 15f)) * Mathf.Deg2Rad;
            float dist = Random.Range(minR, maxR);
            Vector3 cand = new Vector3(center.x + Mathf.Cos(ang) * dist, _home.y, center.z + Mathf.Sin(ang) * dist);
            if (IsInTireZone(cand)) continue;
            if (bonfireAnchor != null)
            {
                Vector3 df = cand - bonfireAnchor.position; df.y = 0f;
                if (df.sqrMagnitude < 2.8f * 2.8f) continue;
            }
            if (!SnapFloor(ref cand)) continue;
            if (BlockedAhead(cand, Vector3.forward, 0.55f) || BlockedAhead(cand, Vector3.back, 0.55f) ||
                BlockedAhead(cand, Vector3.right, 0.55f) || BlockedAhead(cand, Vector3.left, 0.55f))
                continue;
            return cand;
        }
        Vector3 fb = _home;
        PushOutOfTireZones(ref fb);
        SnapFloor(ref fb);
        return fb;
    }

    private void Run(float dt)
    {
        // Поиск горячей / готовящейся тары
        if (_dish == null && Time.time >= _nextMischief)
        {
            _nextMischief = Time.time + mischiefEvery * Random.Range(0.7f, 1.3f);
            Food.Cookware target = FindDish();
            if (target != null)
            {
                _dish = target;
                if (log) Debug.Log($"[Крыса] учуяла «{(target.Def != null ? target.Def.Title : target.name)}» — бежит к подставке!", this);
            }
        }

        Vector3 pos = transform.position;
        if (turnIntoItemOnFire && IsInOpenFire(pos))
        {
            ServerTurnIntoDeadRatItem(pos + Vector3.up * 0.14f, "угодила прямо в огонь костра — перевернулась лапами вверх и стала предметом!");
            return;
        }
        if (IsInTireZone(pos))
        {
            PushOutOfTireZones(ref pos);
            SnapFloor(ref pos);
            transform.position = pos;
        }

        if (_dish != null)
        {
            if (!Tempting(_dish))
            {
                _dish = null;
            }
            else
            {
                GetDishGeometry(_dish, out Vector3 bowlCenter, out float bowlRad, out _, out _);
                Vector3 flat = bowlCenter - pos; flat.y = 0f;
                float triggerDist = bowlRad + jumpReach;
                if (flat.magnitude <= triggerDist)
                {
                    BeginDishClimb(pos, _dish);
                    return;
                }
                // Целимся к наружному краю чаши/подставки со стороны крысы (а не в центр огня!)
                Vector3 dirFromBowl = -flat.normalized;
                _goal = bowlCenter + dirFromBowl * (bowlRad + 0.65f);
                _goal.y = _home.y;
            }
        }

        Vector3 to = _goal - pos; to.y = 0f;
        if (_dish == null && to.magnitude < 0.4f)
        {
            float r = Random.value;
            if (r < 0.35f) { _climbingNow = false; Set(RatState.Sit, Random.Range(1.0f, 2.4f)); return; }
            if (r < 0.55f)
            {
                Vector3 b = pos + transform.forward * Random.Range(0.55f, 1.15f);
                if (!IsInTireZone(b) && !BlockedAhead(pos, transform.forward, 1.25f) && SnapFloor(ref b))
                {
                    StartSingleJump(pos, b, false, false, 0f);
                    return;
                }
            }
            NewGoal();
            return;
        }

        Vector3 dir = to.sqrMagnitude > 0.0001f ? to.normalized : transform.forward;

        // Если впереди препятствие (тачка, рама шампуров, колесо, стол, подставка!) или открытый огонь при обычной прогулке — пробуем мягкий обход по углу!
        bool fireAhead = _dish == null && IsNearOpenFire(pos + dir * 0.85f, 1.85f);
        if (fireAhead || IsInTireZone(pos + dir * 0.75f) || BlockedAhead(pos, dir, 0.72f))
        {
            // Если мы уже близко к целевой посуде — значит упёрлись в её подставку! Сразу начинаем каскад прыжков!
            if (_dish != null)
            {
                GetDishGeometry(_dish, out Vector3 bc, out float br, out _, out _);
                Vector3 f = bc - pos; f.y = 0f;
                if (f.magnitude <= br + jumpReach + 1.35f)
                {
                    BeginDishClimb(pos, _dish);
                    return;
                }
            }

            // Ищем чистое направление обхода (±45°, ±85°, ±125°)
            float[] steerAngles = { 45f, -45f, 85f, -85f, 125f, -125f };
            bool foundSteer = false;
            for (int i = 0; i < steerAngles.Length; i++)
            {
                Vector3 cand = Quaternion.Euler(0f, steerAngles[i], 0f) * dir;
                if (!(_dish == null && IsNearOpenFire(pos + cand * 0.9f, 1.85f)) &&
                    !IsInTireZone(pos + cand * 0.85f) && !BlockedAhead(pos, cand, 0.80f))
                {
                    dir = cand;
                    foundSteer = true;
                    break;
                }
            }
            if (!foundSteer)
            {
                NewGoal();
                return;
            }
        }

        Quaternion look = Quaternion.LookRotation(dir, Vector3.up);
        transform.rotation = Quaternion.RotateTowards(transform.rotation, look, 580f * dt);
        Vector3 next = pos + transform.forward * (runSpeed * dt);
        if (IsInTireZone(next) || !SnapFloor(ref next))
        {
            if (_dish != null)
            {
                GetDishGeometry(_dish, out Vector3 bc, out float br, out _, out _);
                Vector3 f = bc - pos; f.y = 0f;
                if (f.magnitude <= br + jumpReach + 1.5f) { BeginDishClimb(pos, _dish); return; }
            }
            NewGoal();
            return;
        }
        transform.position = next;

        // Быстрый анти-залипатель (каждые 0.8 с): если не сдвинулась на 0.22 м — сразу меняет цель в свободную сторону!
        if (Time.time >= _stuckCheck)
        {
            if ((transform.position - _stuckPos).sqrMagnitude < 0.05f)
            {
                if (_dish != null)
                {
                    GetDishGeometry(_dish, out Vector3 bc, out float br, out _, out _);
                    Vector3 f = bc - transform.position; f.y = 0f;
                    if (f.magnitude <= br + jumpReach + 1.6f) { BeginDishClimb(transform.position, _dish); return; }
                }
                PickEscapeGoal(transform.position);
            }
            _stuckPos = transform.position;
            _stuckCheck = Time.time + 0.85f;
        }
    }

    /// <summary>Двухуровневая проверка препятствий впереди (видит и ножки тачки/стола, и нависающее корыто/раму/подставку).</summary>
    private bool BlockedAhead(Vector3 pos, Vector3 dir, float dist)
    {
        float[] heights = { 0.18f, 0.48f };
        for (int h = 0; h < heights.Length; h++)
        {
            int n = Physics.SphereCastNonAlloc(pos + Vector3.up * heights[h], 0.16f, dir, _hits, dist, groundMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Collider col = _hits[i].collider;
                if (IgnoreSelfOrPlayer(col)) continue;
                if (_hits[i].normal.y >= 0.72f) continue; // пологий пол — не стена
                return true;
            }
        }
        return false;
    }

    private void PickEscapeGoal(Vector3 pos)
    {
        for (int i = 0; i < 12; i++)
        {
            Vector3 d = Quaternion.Euler(0f, i * 30f + Random.Range(-10f, 10f), 0f) * Vector3.forward;
            Vector3 cand = pos + d * Random.Range(2.5f, 4.5f);
            cand.y = _home.y;
            if (IsInTireZone(cand) || BlockedAhead(pos, d, 1.4f)) continue;
            if (SnapFloor(ref cand)) { _goal = cand; return; }
        }
        NewGoal();
    }

    // ───────── v186: Многоступенчатое запрыгивание: Пол → Ступенька → Верх подставки → Край посуды → Блюдо! ─────────

    private void GetDishGeometry(Food.Cookware dish, out Vector3 bowlCenter, out float bowlRad, out float rimY, out float insideY)
    {
        Vector3 mouth = dish.MouthPoint;
        bowlCenter = new Vector3(mouth.x, dish.transform.position.y, mouth.z);
        bowlRad = 0.35f;
        rimY = mouth.y;
        insideY = mouth.y - 0.05f;

        // Собираем реальные стенки/дно чаши (без длинной ручки сковороды!), если они есть
        bool hasWalls = false;
        Bounds wb = default;
        Collider[] cols = dish.GetComponentsInChildren<Collider>(false);
        for (int i = 0; i < cols.Length; i++)
        {
            Collider c = cols[i];
            if (c == null || c.isTrigger) continue;
            string cn = c.name.ToLowerInvariant();
            if (cn.StartsWith("wall") || cn.StartsWith("bottom"))
            {
                if (!hasWalls) { wb = c.bounds; hasWalls = true; }
                else wb.Encapsulate(c.bounds);
            }
        }

        if (hasWalls)
        {
            bowlCenter = wb.center;
            bowlRad = Mathf.Clamp(Mathf.Min(wb.extents.x, wb.extents.z), 0.22f, 2.2f);
            rimY = Mathf.Max(wb.max.y, mouth.y);
            insideY = Mathf.Lerp(wb.min.y + 0.14f, wb.max.y - 0.08f, 0.35f);
        }
        else
        {
            Renderer[] rends = dish.GetComponentsInChildren<Renderer>(false);
            if (rends.Length > 0)
            {
                Bounds rb = rends[0].bounds;
                for (int i = 1; i < rends.Length; i++) if (rends[i] != null) rb.Encapsulate(rends[i].bounds);
                bowlRad = Mathf.Clamp(Mathf.Min(rb.extents.x, rb.extents.z) * 0.9f, 0.22f, 2.2f);
                rimY = Mathf.Max(rb.max.y, mouth.y);
                insideY = Mathf.Lerp(rb.min.y + 0.15f, rimY - 0.10f, 0.4f);
            }
        }
    }

    private void BeginDishClimb(Vector3 fromPos, Food.Cookware dish)
    {
        if (dish == null) { NewGoal(); Set(RatState.Run, 99f); return; }

        GetDishGeometry(dish, out Vector3 bowlCenter, out float bowlRad, out float rimY, out float insideY);
        Vector3 dirToRat = fromPos - bowlCenter; dirToRat.y = 0f;
        if (dirToRat.sqrMagnitude < 0.001f) dirToRat = -transform.forward;
        dirToRat.Normalize();

        _climbQueue.Clear();

        // Шаг 1 и 2: Ищем реальные ступеньки белой подставки podstavka (нижний уступ ~166.11 и верх опоры ~166.98)
        if (rimY - fromPos.y > 0.35f)
        {
            if (TryFindStepSurface(fromPos, bowlCenter, dirToRat, bowlRad, dish, fromPos.y + 0.12f, fromPos.y + 0.55f, out Vector3 lowStep))
                _climbQueue.Add(new ClimbStep { Point = lowStep, PauseAfter = 0.18f });

            if (TryFindStepSurface(fromPos, bowlCenter, dirToRat, bowlRad, dish, fromPos.y + 0.65f, rimY - 0.18f, out Vector3 highStand))
                _climbQueue.Add(new ClimbStep { Point = highStand, PauseAfter = 0.28f });
        }

        // Шаг 3: Край / ободок посуды (сидит на бортике и принюхивается внутрь!)
        Vector3 rimApproach = _climbQueue.Count > 0 ? _climbQueue[_climbQueue.Count - 1].Point : fromPos;
        Vector3 rimDir = rimApproach - bowlCenter; rimDir.y = 0f;
        if (rimDir.sqrMagnitude < 0.001f) rimDir = dirToRat;
        rimDir.Normalize();
        Vector3 rimPt = new Vector3(bowlCenter.x + rimDir.x * bowlRad, rimY + 0.04f, bowlCenter.z + rimDir.z * bowlRad);
        _climbQueue.Add(new ClimbStep { Point = rimPt, PauseAfter = 0.42f });

        // Шаг 4: Финальный прыжок с края посуды прямо внутрь блюда!
        Vector3 insidePt = new Vector3(bowlCenter.x, insideY, bowlCenter.z);
        _climbQueue.Add(new ClimbStep { Point = insidePt, PauseAfter = 0f, IsInsideDish = true });

        _climbingNow = true;
        _climbIdx = 0;
        if (log) Debug.Log($"[Крыса] начала {_climbQueue.Count}-ступенчатый подъём на «{(dish.Def != null ? dish.Def.Title : dish.name)}» (rimY={rimY:F2})!", this);
        LaunchClimbStep(fromPos, _climbQueue[0]);
    }

    private bool TryFindStepSurface(Vector3 fromPos, Vector3 bowlCenter, Vector3 dirToRat, float bowlRad, Food.Cookware dish,
        float minY, float maxY, out Vector3 bestPt)
    {
        bestPt = fromPos;
        if (minY >= maxY) return false;
        float bestScore = float.MaxValue;
        bool found = false;

        // Ищем реальную ступеньку подставки (podstavka) в секторе со стороны крысы
        float[] radii = { bowlRad * 0.55f, bowlRad * 0.85f, bowlRad + 0.15f, bowlRad + 0.55f, bowlRad + 1.05f, bowlRad + 1.55f };
        float[] angles = { 0f, -28f, 28f, -58f, 58f, -90f, 90f };
        for (int ri = 0; ri < radii.Length; ri++)
        {
            for (int ai = 0; ai < angles.Length; ai++)
            {
                Vector3 pDir = Quaternion.Euler(0f, angles[ai], 0f) * dirToRat;
                Vector3 probe = new Vector3(bowlCenter.x + pDir.x * radii[ri], maxY + 0.25f, bowlCenter.z + pDir.z * radii[ri]);
                if (IsInTireZone(probe)) continue;
                int n = Physics.RaycastNonAlloc(probe, Vector3.down, _hits, (maxY - minY) + 0.55f, groundMask, QueryTriggerInteraction.Ignore);
                for (int h = 0; h < n; h++)
                {
                    Collider col = _hits[h].collider;
                    if (col == null || col.isTrigger || _hits[h].normal.y < 0.78f) continue;
                    if (IgnoreSelfOrPlayer(col) || col.transform.IsChildOf(dish.transform)) continue;
                    if (col.GetComponentInParent<NetworkVehicle>() != null || col.GetComponentInParent<SimpleTireBounce>() != null) continue;
                    if (col.GetComponentInParent<Food.ShashlikGrillRack>() != null) continue;
                    float hy = _hits[h].point.y;
                    if (hy >= minY && hy <= maxY)
                    {
                        float sc = Vector3.Distance(fromPos, _hits[h].point) + Mathf.Abs(angles[ai]) * 0.01f;
                        if (sc < bestScore)
                        {
                            bestScore = sc;
                            bestPt = _hits[h].point;
                            found = true;
                        }
                    }
                }
            }
        }
        return found;
    }

    private void LaunchClimbStep(Vector3 fromPos, ClimbStep step)
    {
        _activeJump = step;
        _jumpA = fromPos;
        _jumpB = step.Point;
        float d = Vector3.Distance(new Vector3(fromPos.x, 0, fromPos.z), new Vector3(step.Point.x, 0, step.Point.z));
        float dy = Mathf.Abs(step.Point.y - fromPos.y);
        _jumpDur = Mathf.Clamp(0.24f + d * 0.18f + dy * 0.18f, 0.22f, 0.85f);
        _jumpH = Mathf.Max(0f, step.Point.y - fromPos.y) + 0.24f + d * 0.10f;
        _jumpT0 = Time.time;
        FaceFlat(step.Point);
        Set(RatState.Jump, _jumpDur + 0.1f);
    }

    private void StartSingleJump(Vector3 fromPos, Vector3 toPos, bool isInside, bool isExitFloor, float pauseAfter)
    {
        _climbingNow = false;
        _climbQueue.Clear();
        _climbIdx = -1;
        LaunchClimbStep(fromPos, new ClimbStep { Point = toPos, PauseAfter = pauseAfter, IsInsideDish = isInside, IsExitFloor = isExitFloor });
    }

    private void SitTick()
    {
        if (_climbingNow && _climbIdx >= 0 && _climbIdx < _climbQueue.Count)
        {
            if (_dish == null && !_activeJump.IsExitFloor)
            {
                JumpDownToSafeFloor(transform.position);
                return;
            }
            if (_dish != null) FaceFlat(_dish.MouthPoint);
            if (Time.time >= _stateUntil)
            {
                _climbIdx++;
                if (_climbIdx < _climbQueue.Count)
                {
                    // Если это последний шаг внутрь — обновляем свежую позицию блюда на случай, если его чуть подвинули
                    ClimbStep nextStep = _climbQueue[_climbIdx];
                    if (nextStep.IsInsideDish && _dish != null)
                    {
                        GetDishGeometry(_dish, out Vector3 bc, out _, out _, out float iy);
                        nextStep.Point = new Vector3(bc.x, iy, bc.z);
                    }
                    LaunchClimbStep(transform.position, nextStep);
                }
                else
                {
                    _climbingNow = false;
                    NewGoal();
                    Set(RatState.Run, 99f);
                }
            }
            return;
        }
        if (Time.time >= _stateUntil) { NewGoal(); Set(RatState.Run, 99f); }
    }

    private void JumpTick()
    {
        float t = Mathf.Clamp01((Time.time - _jumpT0) / _jumpDur);
        Vector3 p = Vector3.Lerp(_jumpA, _jumpB, t);
        float baseY = Mathf.Lerp(_jumpA.y, _jumpB.y, t);
        p.y = baseY + _jumpH * 4f * t * (1f - t);
        transform.position = p;
        if (t < 1f) return;

        if (_activeJump.IsInsideDish && _dish != null)
        {
            _climbingNow = false;
            _climbQueue.Clear();
            _climbIdx = -1;
            _dishLocal = _dish.transform.InverseTransformPoint(transform.position);
            _dishEnteredAt = Time.time;
            _spoilAcc = 0f;
            Set(RatState.InDish, dishTime);
            if (log) Debug.Log($"[Крыса] ✔ запрыгнула с края прямо в «{(_dish.Def != null ? _dish.Def.Title : _dish.name)}»{(decorativeOnly ? " (декор — барахтается!)" : " — портит еду!")} Лупани лопатой (ЛКМ)!", this);
            return;
        }

        if (_climbingNow && _climbIdx >= 0 && _climbIdx < _climbQueue.Count - 1)
        {
            if (_dish != null) FaceFlat(_dish.MouthPoint);
            Set(RatState.Sit, Mathf.Max(0.14f, _activeJump.PauseAfter));
            return;
        }

        _climbingNow = false;
        _climbQueue.Clear();
        _climbIdx = -1;
        NewGoal();
        Set(RatState.Run, 99f);
    }

    private void DishTick(float dt)
    {
        if (_dish == null) { JumpDownToSafeFloor(transform.position); return; }
        transform.position = _dish.transform.TransformPoint(_dishLocal);
        transform.Rotate(0f, 55f * dt, 0f, Space.World);

        // v187: На горячей сковороде / в посуде на огне крыса шлёпается лапами вверх и становится физичным предметом!
        if (turnIntoItemOnFire && IsDishHot(_dish) && Time.time - _dishEnteredAt >= hotFaintDelay)
        {
            string dishTitle = _dish.Def != null && !string.IsNullOrEmpty(_dish.Def.Title) ? _dish.Def.Title : _dish.name;
            ServerTurnIntoDeadRatItem(transform.position + Vector3.up * 0.12f, $"шлёпнулась лапами вверх на горячей «{dishTitle}» — стала предметом!");
            return;
        }

        if (!decorativeOnly && spoilPerSecond > 0)
        {
            _spoilAcc += dt * spoilPerSecond;
            if (_spoilAcc >= 1f)
            {
                int n = Mathf.FloorToInt(_spoilAcc);
                _spoilAcc -= n;
                _dish.ServerSpoilPortions(n);
            }
        }
        if (Time.time < _stateUntil && Tempting(_dish, true)) return;

        // Красиво выпрыгиваем обратно: сначала на край посуды → затем на чистый пол!
        Vector3 from = transform.position;
        GetDishGeometry(_dish, out Vector3 bc, out float br, out float rimY, out _);
        Vector3 exitDir = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Vector3.forward;
        Vector3 rimOut = new Vector3(bc.x + exitDir.x * br, rimY + 0.05f, bc.z + exitDir.z * br);
        Vector3 floorOut = FindSafeFloorNear(bc, exitDir, br + 2.1f);

        Food.Cookware was = _dish;
        _dish = null;
        _nextMischief = Time.time + mischiefEvery;
        if (log) Debug.Log($"[Крыса] набарахталась в «{(was.Def != null ? was.Def.Title : was.name)}» — выпрыгивает обратно через край", this);

        _climbQueue.Clear();
        _climbQueue.Add(new ClimbStep { Point = rimOut, PauseAfter = 0.22f, IsExitFloor = true });
        _climbQueue.Add(new ClimbStep { Point = floorOut, PauseAfter = 0f, IsExitFloor = true });
        _climbingNow = true;
        _climbIdx = 0;
        LaunchClimbStep(from, _climbQueue[0]);
    }

    private void JumpDownToSafeFloor(Vector3 from)
    {
        _dish = null;
        Vector3 floor = FindSafeFloorNear(from, transform.forward, 2.2f);
        StartSingleJump(from, floor, false, true, 0f);
    }

    private Vector3 FindSafeFloorNear(Vector3 center, Vector3 preferDir, float dist)
    {
        for (int i = 0; i < 12; i++)
        {
            Vector3 d = Quaternion.Euler(0f, i * 30f, 0f) * preferDir;
            Vector3 cand = new Vector3(center.x + d.x * dist, _home.y, center.z + d.z * dist);
            if (IsInTireZone(cand)) continue;
            if (bonfireAnchor != null)
            {
                Vector3 df = cand - bonfireAnchor.position; df.y = 0f;
                if (df.sqrMagnitude < 2.2f * 2.2f) continue;
            }
            if (SnapFloor(ref cand)) return cand;
        }
        return _home;
    }

    private void FlyTick(float dt)
    {
        _vel += Vector3.down * 16f * dt;
        Vector3 p = transform.position + _vel * dt;
        transform.position = p;
        transform.Rotate(_spinAxis, _flySpinSpeed * dt, Space.World);
        bool landed = false;
        if (_stateT > 0.35f && _vel.y < 0f && Physics.Raycast(p + Vector3.up * 0.3f, Vector3.down, out RaycastHit h, 0.4f, groundMask, QueryTriggerInteraction.Ignore) && !IgnoreSelfOrPlayer(h.collider))
            landed = true;
        if (p.y < _home.y - 25f) landed = true;
        if (landed || Time.time >= _stateUntil)
        {
            Set(RatState.Hidden, respawnDelay);
            if (log) Debug.Log($"[Крыса] улетела далеко — вернётся через {respawnDelay:0} с", this);
        }
    }

    private bool IsNearOpenFire(Vector3 p, float radius)
    {
        if (bonfireAnchor == null) return false;
        Vector3 d = p - bonfireAnchor.position;
        if (Mathf.Abs(d.y) > 0.95f) return false;
        d.y = 0f;
        return d.sqrMagnitude < radius * radius;
    }

    private bool IsInOpenFire(Vector3 p) => IsNearOpenFire(p, 1.05f);

    private bool IsDishHot(Food.Cookware c)
    {
        if (c == null) return false;
        if (c.ExternalTemperatureC >= 45f) return true;
        Food.CookwareHeat heat = c.GetComponent<Food.CookwareHeat>();
        if (heat != null && (heat.ServerBoiling || heat.TemperatureC >= 45f))
            return true;
        if (bonfireAnchor != null)
        {
            Vector3 dbf = c.transform.position - bonfireAnchor.position; dbf.y = 0f;
            if (dbf.sqrMagnitude < 4.6f * 4.6f) return true;
        }
        return false;
    }

    [Server]
    private void ServerTurnIntoDeadRatItem(Vector3 spawnPos, string reason)
    {
        if (deadRatPrefab != null && ServerManager != null)
        {
            Quaternion rot = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
            CCDeadRatItem inst = Instantiate(deadRatPrefab, spawnPos, rot);
            ServerManager.Spawn(inst.gameObject);
            Rigidbody rb = inst.GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.isKinematic = false;
                rb.linearVelocity = Vector3.up * 1.05f + new Vector3(Random.Range(-0.22f, 0.22f), 0f, Random.Range(-0.22f, 0.22f));
                rb.angularVelocity = new Vector3(Random.Range(-1.2f, 1.2f), Random.Range(-2.5f, 2.5f), Random.Range(-1.2f, 1.2f));
            }
        }
        else if (deadRatPrefab == null)
        {
            Debug.LogWarning("[Крыса] deadRatPrefab не назначен — не удалось заспавнить предмет дохлой крысы!", this);
        }

        _dish = null;
        _climbingNow = false;
        _climbQueue.Clear();
        _climbIdx = -1;
        Set(RatState.Hidden, respawnDelay);
        if (log) Debug.Log($"[Крыса] {reason} (новая появится через {respawnDelay:0} с)", this);
    }

    private void Respawn()
    {
        Vector3 spawn = FindSafeRelocateSpot(_home);
        transform.SetPositionAndRotation(spawn, Quaternion.Euler(0, Random.Range(0f, 360f), 0));
        _stuckPos = spawn;
        _wdAnchorPos = spawn;
        _wdSince = Time.time;
        NewGoal();
        _nextMischief = Time.time + mischiefEvery;
        Set(RatState.Run, 99f);
        if (log) Debug.Log("[Крыса] снова на стройке", this);
    }

    private void NewGoal()
    {
        bool nearBonfire = bonfireAnchor != null && Random.value < bonfireBias;
        Vector3 center = nearBonfire ? bonfireAnchor.position : _home;
        float rad = nearBonfire ? bonfireRadius : wanderRadius;
        for (int i = 0; i < 14; i++)
        {
            Vector2 c = Random.insideUnitCircle * rad;
            Vector3 p = new Vector3(center.x + c.x, _home.y, center.z + c.y);
            if (IsInTireZone(p)) continue;
            if (bonfireAnchor != null)
            {
                Vector3 df = p - bonfireAnchor.position; df.y = 0f;
                if (df.sqrMagnitude < 2.4f * 2.4f) continue; // не ставим прогулочную цель внутрь костра/опор
            }
            if (SnapFloor(ref p)) { _goal = p; return; }
        }
        _goal = _home;
    }

    private void FaceFlat(Vector3 worldTarget)
    {
        Vector3 f = worldTarget - transform.position; f.y = 0f;
        if (f.sqrMagnitude > 0.001f) transform.rotation = Quaternion.LookRotation(f.normalized, Vector3.up);
    }

    /// <summary>Ставит точку строго на твёрдый статичный пол (игнорирует рамы шампуров, тачки, посуду, технику и колёса!).</summary>
    private bool SnapFloor(ref Vector3 p)
    {
        int n = Physics.RaycastNonAlloc(new Vector3(p.x, _home.y + 0.9f, p.z), Vector3.down, _hits, 2.2f, groundMask, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue; bool ok = false; float y = _home.y;
        for (int i = 0; i < n; i++)
        {
            Collider col = _hits[i].collider;
            if (col == null || col.isTrigger || _hits[i].normal.y < 0.78f) continue;
            if (!IsStaticFloorCollider(col)) continue;
            float hy = _hits[i].point.y;
            if (Mathf.Abs(hy - _home.y) > 0.35f) continue;
            if (_hits[i].distance < best) { best = _hits[i].distance; y = hy; ok = true; }
        }
        if (ok) p.y = y;
        return ok;
    }

    private bool IsStaticFloorCollider(Collider col)
    {
        if (IgnoreSelfOrPlayer(col)) return false;
        if (col.attachedRigidbody != null) return false; // любые переносные/физичные предметы (тачки, рамы, сковороды, ящики)
        if (col.GetComponentInParent<Food.Cookware>() != null) return false;
        if (col.GetComponentInParent<Food.ShashlikGrillRack>() != null) return false;
        if (col.GetComponentInParent<NetworkVehicle>() != null) return false;
        if (col.GetComponentInParent<SimpleTireBounce>() != null) return false;
        if (col.transform.parent != null && (col.transform.parent.name.StartsWith("Bellows") || col.transform.parent.name.StartsWith("podstavka"))) return false;
        return true;
    }

    private bool IgnoreSelfOrPlayer(Collider c)
    {
        if (c == null) return true;
        if (c.transform.IsChildOf(transform)) return true;
        if (c.GetComponentInParent<PlayerInteractor>() != null) return true;
        if (c.GetComponentInParent<Food.FoodPiece>() != null) return true;
        if (c.GetComponentInParent<CCRatMob>() != null) return true;
        if (c.GetComponentInParent<CCDeadRatItem>() != null) return true;
        return false;
    }

    // ───── выбор тары: высший приоритет — сковорода / кастрюля на огне у костра! ─────

    private Food.Cookware FindDish()
    {
        Food.Cookware best = null;
        float bestScore = -1f;
        float maxSq = smellRadius * smellRadius;
        for (int i = 0; i < Food.Cookware.All.Count; i++)
        {
            Food.Cookware c = Food.Cookware.All[i];
            if (c == null || !c.IsServerInitialized) continue;
            float score = ScoreDish(c);
            if (score <= 0f) continue;
            // пропускаем только тары на совсем другом этаже (> 4.2 м выше пола — большая сковорода/кастрюля на podstavka отлично проходит!)
            if (Mathf.Abs(c.MouthPoint.y - _home.y) > 4.2f) continue;
            bool taken = false;
            for (int r = 0; r < All.Count; r++) if (All[r] != this && All[r]._dish == c) { taken = true; break; }
            if (taken) continue;
            float sq = (c.MouthPoint - transform.position).sqrMagnitude;
            if (sq > maxSq) continue;
            float finalScore = score - Mathf.Sqrt(sq) * 1.2f;
            if (finalScore > bestScore) { bestScore = finalScore; best = c; }
        }
        return best;
    }

    private static bool IsConstructionContainer(Food.Cookware c)
    {
        if (c == null) return true;
        if (c.GetComponentInParent<NetworkVehicle>() != null) return true;
        string title = (c.Def != null && !string.IsNullOrEmpty(c.Def.Title)) ? c.Def.Title.ToLowerInvariant() : c.name.ToLowerInvariant();
        if (title.Contains("рюмка") || title.Contains("drum") || title.Contains("truck") || title.Contains("bucket") ||
            title.Contains("ковш") || title.Contains("опалубк") || title.Contains("тачк") || title.Contains("бетон"))
            return true;
        return false;
    }

    private static bool HasPattyOnDish(Food.Cookware c)
    {
        if (c == null) return false;
        Vector3 mp = c.MouthPoint;
        var patties = Food.CutletPatty.All;
        for (int i = 0; i < patties.Count; i++)
        {
            var p = patties[i];
            if (p == null) continue;
            Vector3 d = p.transform.position - mp;
            if (Mathf.Abs(d.y) < 0.8f && d.x * d.x + d.z * d.z < 2.2f * 2.2f)
                return true;
        }
        return false;
    }

    private float ScoreDish(Food.Cookware c)
    {
        if (c == null || IsConstructionContainer(c)) return 0f;
        bool hasContents = c.TotalCount > 0 || HasPattyOnDish(c);
        bool hot = IsDishHot(c);

        if (!hasContents && !(allowEmptyHotCookwareForTests && hot)) return 0f;

        string nm = (c.Def != null && !string.IsNullOrEmpty(c.Def.Title) ? c.Def.Title : c.name).ToLowerInvariant();
        bool isPan = nm.Contains("сковор") || nm.Contains("pan") || nm.Contains("фритюр") || nm.Contains("fry") || c.GetComponent<Food.CodOilPan>() != null;
        bool isPotOrCauldron = nm.Contains("кастрюл") || nm.Contains("казан") || nm.Contains("pot") || nm.Contains("ведро") || nm.Contains("корыт");

        if (isPan && hot) return hasContents ? 150f : 130f;
        if (hot && (isPotOrCauldron || hasContents || allowEmptyHotCookwareForTests)) return hasContents ? 110f : 95f;
        for (int i = 0; i < c.ViewCount; i++)
        {
            Food.FoodState s = c.GetView(i).State;
            if (s != Food.FoodState.Raw) return 55f;
        }
        return (hasContents && (isPan || isPotOrCauldron)) ? 35f : 0f;
    }

    private bool Tempting(Food.Cookware c, bool inside = false)
    {
        if (c == null || IsConstructionContainer(c)) return false;
        if (ScoreDish(c) > 0f) return true;
        return inside && (c.TotalCount > 0 || HasPattyOnDish(c));
    }

    // ═════════════════════════ ВИД (у всех) ═════════════════════════

    private void ApplyHidden()
    {
        bool hide = State == RatState.Hidden;
        if (_renderers != null) foreach (Renderer r in _renderers) if (r != null) r.enabled = !hide;
        if (_stars != null) _stars.gameObject.SetActive(State == RatState.Stunned);
    }

    private void Animate(float dt)
    {
        if (_model == null) return;
        if (_shownState != State) { _shownState = State; _stateT = 0f; ApplyHidden(); }
        _stateT += dt;

        Vector3 pos = transform.position;
        Vector3 d = pos - _lastPos; _lastPos = pos;
        float vy = dt > 0f ? d.y / dt : 0f;
        _vy = Mathf.Lerp(_vy, vy, 10f * dt);
        d.y = 0f;
        float speed = dt > 0f ? d.magnitude / dt : 0f;
        _speedSmooth = Mathf.Lerp(_speedSmooth, Mathf.Min(speed, 6f), 8f * dt);

        float t = Time.time;
        float body = 0f, bodyY = 0f, head = 0f, headYaw = 0f, ear = 0f;
        float fl = 0f, fr = 0f, bl = 0f, br = 0f, tailWave = 0f, tailLift = 0f;

        switch (State)
        {
            case RatState.Run:
            {
                float k = Mathf.Clamp01(_speedSmooth / 2f);
                _phase += dt * (6f + _speedSmooth * 5f);
                float s = Mathf.Sin(_phase), c = Mathf.Cos(_phase);
                fl = fr = s * 45f * k; bl = br = -s * 50f * k;
                fr += 8f * k; br -= 8f * k;
                body = c * 6f * k; bodyY = Mathf.Abs(c) * .02f * k;
                head = -c * 5f * k;
                tailWave = Mathf.Sin(_phase * .5f) * 18f; tailLift = 5f;
                ear = -15f * k;
                break;
            }
            case RatState.Sit:
            case RatState.InDish:
            {
                float up = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(_stateT * 4f));
                body = -55f * up; bodyY = .07f * up;
                bl = br = 55f * up;
                fl = fr = -70f * up + Mathf.Sin(t * (State == RatState.InDish ? 22f : 3f)) * (State == RatState.InDish ? 18f : 4f);
                head = 40f * up + (State == RatState.InDish ? Mathf.Sin(t * 22f) * 8f : 0f);
                headYaw = State == RatState.Sit ? Mathf.Sin(t * 1.7f) * 35f : 0f;
                ear = Mathf.Sin(t * 9f) > .9f ? 25f : 0f;
                tailWave = Mathf.Sin(t * 1.3f) * 25f; tailLift = -10f;
                break;
            }
            case RatState.Jump:
            {
                float stretch = Mathf.Clamp(_vy * .12f, -1f, 1f);
                body = -stretch * 25f;
                fl = fr = 55f * Mathf.Abs(stretch) + 20f; bl = br = -60f;
                head = stretch * 15f;
                tailWave = 0f; tailLift = 15f * stretch;
                ear = -30f;
                break;
            }
            case RatState.Stunned:
            {
                float f = t * 28f;
                fl = Mathf.Sin(f) * 60f; fr = Mathf.Sin(f + 1.7f) * 60f;
                bl = Mathf.Sin(f + 3.1f) * 60f; br = Mathf.Sin(f + 4.4f) * 60f;
                head = Mathf.Sin(t * 13f) * 20f; headYaw = Mathf.Sin(t * 9f) * 30f;
                tailWave = Mathf.Sin(t * 20f) * 40f;
                ear = 35f;
                if (_stars != null) _stars.Rotate(0f, 360f * dt, 0f, Space.Self);
                break;
            }
        }

        Rot(_body, Quaternion.Euler(body, 0f, 0f));
        if (_body != null) _body.localPosition = _bodyRestPos + Vector3.up * bodyY;
        Rot(_head, Quaternion.Euler(head, headYaw, 0f));
        Rot(_earL, Quaternion.Euler(0f, 0f, ear));
        Rot(_earR, Quaternion.Euler(0f, 0f, -ear));
        Rot(_legs[0], Quaternion.Euler(fl, 0f, 0f));
        Rot(_legs[1], Quaternion.Euler(fr, 0f, 0f));
        Rot(_legs[2], Quaternion.Euler(bl, 0f, 0f));
        Rot(_legs[3], Quaternion.Euler(br, 0f, 0f));
        for (int i = 0; i < _tail.Count; i++)
            Rot(_tail[i], Quaternion.Euler(tailLift / (i + 1), Mathf.Sin(t * 4f - i * .7f) * tailWave * .35f + (i == 0 ? tailWave * .3f : 0f), 0f));
    }

    private void Rot(Transform tr, Quaternion add)
    {
        if (tr == null || !_rest.TryGetValue(tr, out Quaternion r)) return;
        tr.localRotation = Quaternion.Slerp(tr.localRotation, r * add, 0.35f);
    }
}
