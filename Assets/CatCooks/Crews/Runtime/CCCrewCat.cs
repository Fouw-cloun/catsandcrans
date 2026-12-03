using System.Collections.Generic;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;
using UnityEngine.AI;

namespace CatCooks.Crews
{
    /// <summary>
    /// КОТ БРИГАДЫ (шаг 1). Ходит по навмешу (сервер), всем остальным виден через NetworkTransform.
    /// Где навмеша нет (верхние этажи, пока нет плиты, или работа «на лесах») — подходит снизу и лезет вертикально.
    /// Тяжёлый груз несут вдвоём: помощник идёт за ведущим, груз — между ними.
    ///
    /// Анимации пока «формальные»: у модели есть только ходьба — она играет, пока кот движется, остальное —
    /// процедурные покачивания. Когда художник сделает клипы — заведи в Animator параметры (см. AnimParam*):
    ///   Speed (float) — скорость ходьбы; Activity (int) — номер CCCrewActivity; Carry (bool); Pair (bool).
    /// Нужные клипы: Idle, Walk, Carry (над головой), CarryPair (за край, вдвоём), PickUp, PutDown, Hammer,
    ///   Climb, ClimbDown, WaitPartner (оглядывается), Cheer (деталь готова), Rest (сидит), Lost (чешет затылок).
    /// v98 работы: Weld (сварка), Bolt (болты вверху), HoldUp (держит деталь), Kneel (на коленях укладывает),
    ///   Glaze (вставляет стекло), Mortar (мажет раствор), Wrench (ключ), Measure (рулетка/уровень).
    /// </summary>
    [DisallowMultipleComponent, RequireComponent(typeof(NetworkObject), typeof(NavMeshAgent))]
    public sealed class CCCrewCat : NetworkBehaviour
    {
        [Tooltip("Модель кота (дочерний объект). Пусто — первый дочерний с рендером")]
        public Transform Visual;
        [Tooltip("Цветная «каска»-метка бригады над головой: цвет = бригада. Выключи, когда у ролей будут свои модели")]
        public bool BrigadeHat = true;
        [Header("Рефлексы (v106)")]
        [Tooltip("Уворачиваться от едущей техники, перепрыгивать/обходить мелочь, отлетать при ударе")]
        public bool Reflexes = true;
        [Min(1f)] public float RunSpeed = 6f;
        [Tooltip("Радиус тела кота (коллайдер и проверки)")]
        [Min(0.1f)] public float BodyRadius = 0.28f;
        public Animator Anim;
        [Min(0.3f)] public float WalkSpeed = 2.4f;
        [Min(0.3f)] public float ClimbSpeed = 1.8f;
        [Tooltip("Параметры Animator (если есть такие — выставляются; нет — не страшно)")]
        public string AnimParamSpeed = "Speed", AnimParamActivity = "Activity", AnimParamCarry = "Carry", AnimParamPair = "Pair";

        private readonly SyncVar<byte> _activity = new SyncVar<byte>((byte)CCCrewActivity.Idle);
        private readonly SyncVar<byte> _cargo = new SyncVar<byte>((byte)CCCargo.None);
        private readonly SyncVar<bool> _pair = new SyncVar<bool>(false);
        private readonly SyncVar<byte> _brigade = new SyncVar<byte>(0);
        // v110: инструмент в лапе и положенный рядом
        private readonly SyncVar<byte> _tool = new SyncVar<byte>((byte)CCTool.None);
        private readonly SyncVar<byte> _toolDown = new SyncVar<byte>((byte)CCTool.None);
        private readonly SyncVar<Vector3> _toolDownAt = new SyncVar<Vector3>();
        // v112: коробка инструмента (сварочный аппарат, коробка гвоздей): у кого, стоит ли на полу и где
        private readonly SyncVar<byte> _box = new SyncVar<byte>((byte)CCTool.None);
        private readonly SyncVar<bool> _boxDown = new SyncVar<bool>(false);
        private readonly SyncVar<Vector3> _boxAt = new SyncVar<Vector3>();
        // v115: верёвка альпиниста (точка страховки)
        private readonly SyncVar<bool> _rope = new SyncVar<bool>(false);
        private readonly SyncVar<Vector3> _ropeAt = new SyncVar<Vector3>();

        public CCCrewActivity Activity => (CCCrewActivity)_activity.Value;
        public CCCargo Cargo => (CCCargo)_cargo.Value;
        public int Brigade => _brigade.Value;
        public CCTool Tool => (CCTool)_tool.Value;
        public CCTool ToolLying => (CCTool)_toolDown.Value;
        public Vector3 ToolLyingAt => _toolDownAt.Value;
        /// <summary>Сервер: большой инструмент, который кот носит с собой (кувалда, сварка…). Малые — всегда на поясе.</summary>
        [System.NonSerialized] public CCTool BigTool = CCTool.None;
        /// <summary>Сервер: есть ли у кота такой инструмент (пояс или свой большой).</summary>
        public bool HasTool(CCTool t) => t == CCTool.None || CCCrew.Belt(t) || BigTool == t || ToolLying == t || (Kit & (1 << (int)t)) != 0;
        /// <summary>Сервер (v112): все большие инструменты при себе (биты по CCTool). Монтажник берёт в ящике всё нужное на деталь.</summary>
        [System.NonSerialized] public int Kit;
        /// <summary>Коробка какого инструмента у кота (сварка, пистолет) — None, если нет.</summary>
        public CCTool BoxTool => (CCTool)_box.Value;
        /// <summary>Коробка стоит на полу (а не в лапе).</summary>
        public bool BoxPlaced => _box.Value != (byte)CCTool.None && _boxDown.Value;
        public Vector3 BoxAt => _boxAt.Value;
        /// <summary>Сервер: что кот делает словами (подписи над котами, отладка).</summary>
        public string Status = "";

        public static readonly Color[] BrigadeColors =
        {
            new Color(1f, 0.82f, 0.1f), new Color(1f, 0.45f, 0.1f), new Color(0.2f, 0.7f, 1f),
            new Color(0.35f, 0.9f, 0.35f), new Color(0.9f, 0.3f, 0.85f), new Color(0.95f, 0.95f, 0.95f)
        };

        // ───────── движение (сервер) ─────────
        private enum LegKind { Path, Climb, Glide, Replan, Beam, Rope, Resume }   // v137: Resume — снова идти к цели (после того как уступил дорогу)
        private struct Leg { public LegKind Kind; public Vector3 To; public bool RopeOff; }
        private readonly Queue<Leg> _legs = new Queue<Leg>();
        private NavMeshAgent _agent;
        private NavMeshPath _path;
        private Vector3 _goal, _climbBase;
        private bool _offMesh, _hasLeg, _moving, _lost;
        private bool _deadlineByPath;                                   // v133: срок шага уже пересчитан по длине пути
        private Leg _leg;
        private float _legDeadline;
        private CCCrewCat _leader;
        private Vector3 _followOffset;

        /// <summary>Сервер: дошёл до цели последнего GoTo.</summary>
        public bool Arrived => !_moving && !_lost && _leader == null;
        public bool LostPath => _lost;
        public bool Following => _leader != null;
        public Vector3 Position => transform.position;

        private void Awake()
        {
            _agent = GetComponent<NavMeshAgent>();
            _agent.enabled = false;
            _path = new NavMeshPath();
            if (Visual == null)
                foreach (Transform t in transform) if (t.GetComponentInChildren<Renderer>() != null) { Visual = t; break; }
            if (Anim == null && Visual != null) Anim = Visual.GetComponentInChildren<Animator>();
            if (Anim != null) Anim.applyRootMotion = false;
            if (Visual != null) { _visualHome = Visual.localPosition; _visualRot = Visual.localRotation; _visualScale = Visual.localScale; }
            MeasureHeight();
            // v106: кот — не пустой: капсула (игрок и техника в него упираются), кинематическое тело (двигаем сами)
            _col = GetComponent<CapsuleCollider>();
            if (_col == null) _col = gameObject.AddComponent<CapsuleCollider>();
            _col.direction = 1;
            _col.radius = BodyRadius;
            _col.height = Mathf.Max(BodyRadius * 2.2f, _height);
            _col.center = Vector3.up * _col.height * 0.5f;
            _body = GetComponent<Rigidbody>();
            if (_body == null) _body = gameObject.AddComponent<Rigidbody>();
            _body.isKinematic = true; _body.useGravity = false; _body.interpolation = RigidbodyInterpolation.None;
            _jumpy = (Mathf.Abs(name.GetHashCode()) % 100) / 100f;
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            _agent.speed = WalkSpeed;
            _agent.angularSpeed = 540f;
            _agent.acceleration = 14f;
            _agent.stoppingDistance = 0.15f;
            _agent.autoBraking = true;
            _agent.obstacleAvoidanceType = ObstacleAvoidanceType.HighQualityObstacleAvoidance;   // v138: аккуратнее расходятся
            _agent.avoidancePriority = 30 + Mathf.Abs(name.GetHashCode()) % 40;                 // v116: коты расходятся, а не толкаются на месте
            _agent.radius = 0.4f;                                                                 // v138: «личное место» шире тела — не ходят вплотную
            _climbBase = transform.position;
            _everMesh = TryEnterMesh(transform.position, 3f);
            if (!s_cats.Contains(this)) s_cats.Add(this);
        }

        public override void OnStopServer()
        {
            s_cats.Remove(this);
            base.OnStopServer();
        }

        // ───────── v137: уступать дорогу ─────────
        private static readonly List<CCCrewCat> s_cats = new List<CCCrewCat>();
        /// <summary>Кто кому уступает: 0 — монтирует деталь (ему уступают все), 1 — подсобка, 2 — без дела. Ставит прораб.</summary>
        [System.NonSerialized] public int YieldRank = 2;
        [Tooltip("v137: перепрыгивать / обходить мелкие предметы на ходу (рефлекс). Выключено — идёт, не дёргаясь")]
        public bool HopItems = true;
        private float _yieldAt;

        /// <summary>Сервер: прораб задаёт важность кота (монтаж — 0). Важнее — меньше приоритет агента (Unity: меньше — главнее).</summary>
        public void ServerSetRank(int rank)
        {
            YieldRank = Mathf.Clamp(rank, 0, 2);
            if (_agent != null) _agent.avoidancePriority = 20 + YieldRank * 25 + Mathf.Abs(GetInstanceID()) % 10;
        }

        /// <summary>Кот, который стоит у меня на пути (ближе 1.3 м, впереди по ходу).</summary>
        private CCCrewCat Blocker()
        {
            Vector3 me = transform.position, fwd = _goal - me; fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.01f) fwd = transform.forward;
            fwd.Normalize();
            CCCrewCat best = null; float bd = 1.3f * 1.3f;
            foreach (CCCrewCat o in s_cats)
            {
                if (o == null || o == this) continue;
                Vector3 d = o.transform.position - me;
                if (Mathf.Abs(d.y) > 0.8f) continue;
                d.y = 0f;
                float sq = d.sqrMagnitude;
                if (sq >= bd || Vector3.Dot(d, fwd) < -0.2f) continue;
                bd = sq; best = o;
            }
            return best;
        }

        /// <summary>Отойти в сторону от линии движения (dir) на ~1.4 м и, если шёл куда-то, потом снова идти туда.</summary>
        public bool ServerSideStep(Vector3 dir)
        {
            if (!IsServerInitialized || !_agent.enabled || !_agent.isOnNavMesh || _hold || _leader != null || _attachT != null) return false;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.01f) dir = transform.forward;
            dir.Normalize();
            Vector3 perp = Vector3.Cross(Vector3.up, dir);
            Vector3 me = transform.position;
            foreach (float side in new[] { 1f, -1f })
                foreach (float r in new[] { 1.4f, 0.9f, 2f })
                {
                    Vector3 w = me + perp * side * r - dir * 0.3f;
                    if (!NavMesh.SamplePosition(w, out NavMeshHit h, 0.5f, NavMesh.AllAreas) || Mathf.Abs(h.position.y - me.y) > 0.4f) continue;
                    Vector3 goal = _goal; bool was = _moving;
                    _legs.Clear(); _hasLeg = false; _lost = false; _moving = true; _stuckT = 0f;
                    _legs.Enqueue(new Leg { Kind = LegKind.Path, To = h.position });
                    if (was && (goal - h.position).sqrMagnitude > 0.25f) _legs.Enqueue(new Leg { Kind = LegKind.Resume, To = goal });
                    _yieldAt = Time.time + 2.5f;
                    return true;
                }
            return false;
        }

        /// <summary>Застрял на ходу: кто-то стоит на пути. Менее важный уступает (отходит в сторону): тот, кто стоит, или я сам.</summary>
        private bool TryYield()
        {
            if (Time.time < _yieldAt) return false;
            CCCrewCat o = Blocker();
            if (o == null) return false;
            _yieldAt = Time.time + 2f;
            Vector3 dir = _goal - transform.position;
            bool heYields = o.YieldRank > YieldRank || (o.YieldRank == YieldRank && o.GetInstanceID() < GetInstanceID());
            if (heYields && Time.time >= o._yieldAt && o.ServerSideStep(dir)) { o.Status = "уступает дорогу " + name; return true; }
            if (ServerSideStep(o.transform.position - transform.position)) { Status = "пропускает " + o.name; return true; }
            return false;
        }

        public override void OnStartNetwork()
        {
            base.OnStartNetwork();
            _cargo.OnChange += (a, b, s) => RefreshProp();
            _pair.OnChange += (a, b, s) => RefreshProp();
            _brigade.OnChange += (a, b, s) => RefreshHat();
            _tool.OnChange += (a, b, s) => RefreshTool();
            _toolDown.OnChange += (a, b, s) => RefreshToolDown();
            _toolDownAt.OnChange += (a, b, s) => RefreshToolDown();
            _box.OnChange += (a, b, s) => RefreshBox();
            _boxDown.OnChange += (a, b, s) => RefreshBox();
            _boxAt.OnChange += (a, b, s) => RefreshBox();
            RefreshHat(); RefreshProp(); RefreshTool(); RefreshToolDown(); RefreshBox();
        }

        /// <summary>Сервер (v112): какая коробка у кота (None — нет). Новая — в лапе.</summary>
        public void ServerSetBox(CCTool t)
        {
            if (!IsServerInitialized) return;
            if (!CCCrew.HasBox(t)) t = CCTool.None;
            if (_box.Value == (byte)t) return;
            _boxDown.Value = false;
            _box.Value = (byte)t;
        }

        /// <summary>Сервер (v112): поставить коробку на пол (работает только ручкой/пистолетом).</summary>
        public void ServerBoxDown(Vector3 at)
        {
            if (!IsServerInitialized || _box.Value == (byte)CCTool.None || _boxDown.Value) return;
            _boxAt.Value = at;
            _boxDown.Value = true;
        }

        /// <summary>Сервер (v112): забрать коробку с пола в лапу.</summary>
        public void ServerBoxUp() { if (IsServerInitialized && _boxDown.Value) _boxDown.Value = false; }

        private bool TryEnterMesh(Vector3 near, float radius)
        {
            if (NavMesh.SamplePosition(near, out NavMeshHit hit, radius, NavMesh.AllAreas))
            {
                _agent.enabled = true;
                _agent.Warp(hit.position);
                _offMesh = false;
                return true;
            }
            _agent.enabled = false;
            _offMesh = true;
            return false;
        }

        /// <summary>Сервер: переставить кота (старт уровня, арена переехала). Сбрасывает путь, встаёт на навмеш, если он уже есть.</summary>
        public void ServerPlace(Vector3 p)
        {
            if (!IsServerInitialized) return;
            _legs.Clear(); _hasLeg = false; _moving = false; _lost = false; _leader = null; _stepIn = false;
            if (_agent.enabled) _agent.enabled = false;
            transform.position = p;
            _hold = false; _beamBack = null;
            _everMesh = TryEnterMesh(p, 3f);
            _climbBase = transform.position;
        }

        public void ServerSetBrigade(int b) { if (IsServerInitialized) _brigade.Value = (byte)Mathf.Clamp(b, 0, 255); }
        public void ServerSetActivity(CCCrewActivity a)
        {
            if (!IsServerInitialized) return;
            if (_rx == Rx.Dodge || _rx == Rx.Knocked || _rx == Rx.GetUp) { _rxWanted = (byte)a; _rxHasWanted = true; return; }   // рефлекс важнее
            if (_hasLeg && (_leg.Kind == LegKind.Climb || _leg.Kind == LegKind.Beam || _leg.Kind == LegKind.Rope) && (a == CCCrewActivity.Walk || a == CCCrewActivity.Idle))
            { _beforeClimb = (byte)a; return; }                                 // лезет / идёт по балке — своя поза
            if (_activity.Value != (byte)a) _activity.Value = (byte)a;
        }
        public void ServerSetCargo(CCCargo c, bool pair) { if (!IsServerInitialized) return; _cargo.Value = (byte)c; _pair.Value = pair; }

        /// <summary>Сервер: инструмент в лапу (None — убрать за пояс / в сумку).</summary>
        public void ServerSetTool(CCTool t) { if (IsServerInitialized && _tool.Value != (byte)t) _tool.Value = (byte)t; }

        /// <summary>Сервер: положить инструмент из лапы на землю рядом (нужны обе лапы — стыковать, держать).</summary>
        public void ServerToolDown(Vector3 at)
        {
            if (!IsServerInitialized || _tool.Value == (byte)CCTool.None) return;
            if (_toolDown.Value != (byte)CCTool.None) { _tool.Value = (byte)CCTool.None; return; }   // уже лежит другой — этот за пояс
            _toolDownAt.Value = at;
            _toolDown.Value = _tool.Value;
            _tool.Value = (byte)CCTool.None;
        }

        /// <summary>Сервер: поднять свой лежащий инструмент (в лапу).</summary>
        public void ServerToolUp()
        {
            if (!IsServerInitialized || _toolDown.Value == (byte)CCTool.None) return;
            _tool.Value = _toolDown.Value;
            _toolDown.Value = (byte)CCTool.None;
        }

        /// <summary>Сервер: встать на движущуюся точку (площадка подъёмника). Сойти — ServerDetach или любой GoTo.</summary>
        public void ServerAttach(Transform t, Vector3 offset, Vector3 groundBase)
        {
            if (!IsServerInitialized || t == null) return;
            _hold = true;
            _legs.Clear(); _hasLeg = false; _moving = false; _lost = false; _leader = null;
            if (_agent.enabled) { if (_agent.isOnNavMesh) _agent.ResetPath(); _agent.enabled = false; }
            _offMesh = true;
            _attachT = t; _attachOff = offset; _climbBase = groundBase;
        }

        public void ServerDetach()
        {
            if (_attachT == null) return;
            _attachT = null;
            if (!TryEnterMesh(transform.position, 0.6f)) _offMesh = true;
        }
        private Transform _attachT;
        private Vector3 _attachOff;
        public bool Attached => _attachT != null;

        /// <summary>Сервер (v113): залезть наверх у основания (стремянка стоит там) и шагнуть на точку наверху (плита соседа, балка).
        /// Слезать потом — там же (любой GoTo вниз сам вернётся к основанию).</summary>
        public void ServerClimbTo(Vector3 top, Vector3 basePoint)
        {
            if (!IsServerInitialized) return;
            _hold = true; _stepIn = false;
            _leader = null; _attachT = null; _beamBack = null;
            if (_rope.Value) _rope.Value = false;
            _goal = top; _legs.Clear(); _hasLeg = false; _lost = false; _moving = true; _stuckT = 0f; _stuckTries = 0;
            if (Vector3.ProjectOnPlane(transform.position - basePoint, Vector3.up).sqrMagnitude > 0.04f)
                _legs.Enqueue(new Leg { Kind = LegKind.Glide, To = new Vector3(basePoint.x, transform.position.y, basePoint.z) });
            _legs.Enqueue(new Leg { Kind = LegKind.Climb, To = new Vector3(basePoint.x, top.y, basePoint.z) });
            _legs.Enqueue(new Leg { Kind = LegKind.Glide, To = top });
            _climbBase = basePoint;
        }

        /// <summary>Сервер (v113): пройти по балкам через точки (кот уже наверху). Любой следующий GoTo сперва вернёт его тем же путём.</summary>
        public void ServerWalkBeam(Vector3[] pts)
        {
            if (!IsServerInitialized || pts == null || pts.Length == 0) return;
            _hold = true;
            _leader = null; _attachT = null;
            _legs.Clear(); _hasLeg = false; _lost = false; _moving = true; _goal = pts[pts.Length - 1];
            var back = new List<Leg>();
            for (int i = pts.Length - 2; i >= 0; i--) back.Add(new Leg { Kind = LegKind.Beam, To = pts[i] });
            back.Add(new Leg { Kind = LegKind.Beam, To = transform.position });
            foreach (Vector3 q in pts) _legs.Enqueue(new Leg { Kind = LegKind.Beam, To = q });
            _beamBack = back.ToArray();
        }

        /// <summary>Сервер (v115): альпинист. Стоит наверху у края (anchor — точка страховки): шагнуть через край (over)
        /// и спуститься по верёвке до down. Следующий GoTo сперва поднимет его по верёвке и вернёт на anchor.</summary>
        public void ServerRappel(Vector3 anchor, Vector3 over, Vector3 down)
        {
            if (!IsServerInitialized) return;
            _hold = true;
            _leader = null; _attachT = null;
            _legs.Clear(); _hasLeg = false; _lost = false; _moving = true; _goal = down;
            _ropeAt.Value = anchor + Vector3.up * 0.15f;
            _rope.Value = true;
            _legs.Enqueue(new Leg { Kind = LegKind.Glide, To = over });
            _legs.Enqueue(new Leg { Kind = LegKind.Rope, To = down });
            _beamBack = new[]
            {
                new Leg { Kind = LegKind.Rope, To = over },
                new Leg { Kind = LegKind.Glide, To = anchor, RopeOff = true }
            };
        }

        /// <summary>v136: шагнуть вплотную к детали (с края навмеша — к самому стыку, «потрогать руками»). Стоит там нарочно,
        /// навмеш не ищет; любой следующий GoTo вернёт его тем же путём к точке, откуда шагнул.</summary>
        public void ServerStepTo(Vector3 p)
        {
            if (!IsServerInitialized) return;
            _leader = null; _attachT = null; _beamBack = null;
            if (_rope.Value) _rope.Value = false;
            if (!_hold && !_offMesh) _climbBase = transform.position;
            _hold = true; _stepIn = true;
            _goal = p; _legs.Clear(); _hasLeg = false; _lost = false; _moving = true; _stuckT = 0f; _stuckTries = 0;
            _legs.Enqueue(new Leg { Kind = LegKind.Glide, To = p });
        }
        /// <summary>v138: спуститься с края плиты на балку ниже (у стыка): шаг к краю, слезть вниз. Назад — тем же путём (GoTo).</summary>
        public void ServerDescendTo(Vector3 beamPoint)
        {
            if (!IsServerInitialized) return;
            _leader = null; _attachT = null; _beamBack = null;
            if (_rope.Value) _rope.Value = false;
            if (!_hold && !_offMesh) _climbBase = transform.position;
            _hold = true; _stepIn = true;
            _goal = beamPoint; _legs.Clear(); _hasLeg = false; _lost = false; _moving = true; _stuckT = 0f; _stuckTries = 0;
            _legs.Enqueue(new Leg { Kind = LegKind.Glide, To = new Vector3(beamPoint.x, transform.position.y, beamPoint.z) });
            _legs.Enqueue(new Leg { Kind = LegKind.Climb, To = beamPoint });
        }

        /// <summary>v138: пройти по балке к точке (та же высота; ниже/выше — сперва спуститься).</summary>
        public void ServerBeamTo(Vector3 p)
        {
            if (!IsServerInitialized) return;
            if (Mathf.Abs(p.y - transform.position.y) > 0.3f) { ServerDescendTo(p); return; }
            _leader = null; _attachT = null; _beamBack = null;
            if (!_hold && !_offMesh) _climbBase = transform.position;
            _hold = true; _stepIn = true;
            _goal = p; _legs.Clear(); _hasLeg = false; _lost = false; _moving = true; _stuckT = 0f; _stuckTries = 0;
            _legs.Enqueue(new Leg { Kind = LegKind.Beam, To = p });
        }

        /// <summary>v138: есть ли другой кот ближе r к точке (по горизонтали, на той же высоте ±0.8).</summary>
        public static bool AnyNear(Vector3 p, float r, CCCrewCat except)
        {
            foreach (CCCrewCat o in s_cats)
            {
                if (o == null || o == except) continue;
                Vector3 d = o.transform.position - p;
                if (Mathf.Abs(d.y) > 0.8f) continue;
                d.y = 0f;
                if (d.sqrMagnitude < r * r) return true;
            }
            return false;
        }

        private float _sepAt, _pauseUntil;
        private const float MinGap = 0.75f;                     // v138: ближе стоять нельзя — кто-то отойдёт

        private bool IYield(CCCrewCat o) =>
            o._hold || YieldRank > o.YieldRank || (YieldRank == o.YieldRank && GetInstanceID() < o.GetInstanceID());

        /// <summary>v138: стоит вплотную к другому — менее важный отходит на шаг (не стоят «друг в друге»).</summary>
        private void Separate()
        {
            if (_hold || _offMesh || !_agent.enabled || !_agent.isOnNavMesh || _leader != null || _attachT != null || _rx != Rx.None) return;
            Vector3 me = transform.position;
            foreach (CCCrewCat o in s_cats)
            {
                if (o == null || o == this) continue;
                Vector3 d = me - o.transform.position;
                if (Mathf.Abs(d.y) > 0.8f) continue;
                d.y = 0f;
                if (d.sqrMagnitude > MinGap * MinGap || !IYield(o)) continue;
                if (d.sqrMagnitude < 0.0004f) d = transform.right;
                Vector3 w = me + d.normalized * (MinGap + 0.4f);
                if (!NavMesh.SamplePosition(w, out NavMeshHit h, 0.5f, NavMesh.AllAreas) || Mathf.Abs(h.position.y - me.y) > 0.4f)
                {
                    w = me + Vector3.Cross(Vector3.up, d.normalized) * (MinGap + 0.4f);
                    if (!NavMesh.SamplePosition(w, out h, 0.5f, NavMesh.AllAreas) || Mathf.Abs(h.position.y - me.y) > 0.4f) return;
                }
                _legs.Clear(); _hasLeg = false; _lost = false; _moving = true; _stuckT = 0f;
                _legs.Enqueue(new Leg { Kind = LegKind.Path, To = h.position });
                return;
            }
        }

        /// <summary>v138: на ходу рядом (ближе 0.65 м) идёт другой кот — менее важный пропускает (пауза), а не идёт вплотную.</summary>
        private bool TooCloseMoving()
        {
            Vector3 me = transform.position, v = _agent.velocity; v.y = 0f;
            if (v.sqrMagnitude < 0.04f) return false;
            foreach (CCCrewCat o in s_cats)
            {
                if (o == null || o == this || !o._moving) continue;
                Vector3 d = o.transform.position - me;
                if (Mathf.Abs(d.y) > 0.8f) continue;
                d.y = 0f;
                if (d.sqrMagnitude > 0.65f * 0.65f || Vector3.Dot(d, v) < 0f) continue;   // он рядом и впереди/сбоку по ходу
                if (IYield(o)) return true;
            }
            return false;
        }

        private bool _stepIn;
        /// <summary>v136: стоит вплотную к детали (шагнул с навмеша нарочно).</summary>
        public bool SteppedIn => _stepIn;

        /// <summary>Сервер (v129): перешагнуть к точке напрямую (короткий прыжок через бортик/щель, когда кот оказался на «островке» навмеша).</summary>
        public void ServerHopTo(Vector3 p)
        {
            if (!IsServerInitialized) return;
            _leader = null; _attachT = null; _beamBack = null; _hold = false; _stepIn = false;
            if (_rope.Value) _rope.Value = false;
            _goal = p; _legs.Clear(); _hasLeg = false; _lost = false; _moving = true; _stuckT = 0f; _stuckTries = 0;
            _legs.Enqueue(new Leg { Kind = LegKind.Glide, To = p });
            Status = "перебирается";
        }

        /// <summary>v131: простое движение — только по навмешу к ближайшей достижимой точке у цели. Никаких лазаний и «полётов».</summary>
        [System.NonSerialized] public bool SimpleMove;

        private void GoSimple(Vector3 goal)
        {
            if (!_agent.enabled || !_agent.isOnNavMesh) TryEnterMesh(transform.position, 10f);
            if (!_agent.enabled || !_agent.isOnNavMesh) { _lost = true; _moving = false; Status = "не может дойти"; return; }
            Vector3 tgt = goal;
            if (NavMesh.SamplePosition(goal, out NavMeshHit h, 2.5f, NavMesh.AllAreas)) tgt = h.position;
            var path = new NavMeshPath();
            if (_agent.CalculatePath(tgt, path) && path.corners.Length > 0 && path.status != NavMeshPathStatus.PathComplete)
                tgt = path.corners[path.corners.Length - 1];                                  // не дойти до самой — ближайшая точка на пути
            _goal = tgt;
            _legs.Enqueue(new Leg { Kind = LegKind.Path, To = tgt });
        }

        /// <summary>Стоит на балке / висит на верёвке (вернётся тем же путём при следующем GoTo).</summary>
        public bool OnBeam => _beamBack != null;
        public bool OnRope => _rope.Value;
        /// <summary>v125: стоит на навмеше (может ходить по путям).</summary>
        public bool OnMesh => _agent != null && _agent.enabled && _agent.isOnNavMesh;
        public bool HeldOffMesh => _hold;
        private Leg[] _beamBack;
        private bool _hold;                                       // v125: стоит не на навмеше нарочно (стремянка, балка, верёвка, подъёмник)
        private float _stuckT; private int _stuckTries;

        /// <summary>Сервер: идти к точке. Нет навмеша до неё — дойти снизу и залезть. Стоишь «на лесах» — сперва слезть.</summary>
        public void GoTo(Vector3 goal)
        {
            if (!IsServerInitialized) return;
            _leader = null;
            _attachT = null;                                                     // сошёл с площадки (слезет вниз к _climbBase)
            _goal = goal; _legs.Clear(); _hasLeg = false; _lost = false; _moving = true; _stuckT = 0f; _stuckTries = 0;
            if (_beamBack != null)                                               // v113: с балки — назад тем же путём, потом как обычно
            {
                Leg[] back = _beamBack; _beamBack = null;
                foreach (Leg q in back) _legs.Enqueue(q);
                _legs.Enqueue(new Leg { Kind = LegKind.Replan, To = goal });
                return;
            }
            bool held = _hold; _hold = false; _stepIn = false;
            if (SimpleMove && !held && _beamBack == null) { GoSimple(goal); return; }       // v131: простые коты — только по навмешу
            if (_offMesh && !held && (TryEnterMesh(transform.position, 1.5f) ||
                Vector3.ProjectOnPlane(_climbBase - transform.position, Vector3.up).sqrMagnitude > 16f && TryEnterMesh(transform.position, 10f)))
            {
                // v125: просто стоял мимо навмеша (спавн, после рефлекса) — встал на ближайший и идёт как обычно
                _climbBase = transform.position;
            }
            if (_offMesh)
            {
                Vector3 p = transform.position;
                if (Vector3.Distance(new Vector3(p.x, 0, p.z), new Vector3(goal.x, 0, goal.z)) < 0.6f && Mathf.Abs(p.y - goal.y) < 0.4f) { _moving = false; return; }
                // рядом на той же высоте (леса, балки) — просто перейти, не слезая
                if (Vector3.Distance(new Vector3(p.x, 0, p.z), new Vector3(goal.x, 0, goal.z)) < 3f && Mathf.Abs(p.y - goal.y) < 0.4f)
                { _legs.Enqueue(new Leg { Kind = LegKind.Glide, To = goal }); return; }
                if (p.y < _climbBase.y - 0.3f)
                {
                    // v138: стоит ниже (на балке) — сперва залезть наверх на месте, потом перейти к точке схода
                    _legs.Enqueue(new Leg { Kind = LegKind.Climb, To = new Vector3(p.x, _climbBase.y, p.z) });
                    _legs.Enqueue(new Leg { Kind = LegKind.Glide, To = _climbBase });
                }
                else
                {
                    _legs.Enqueue(new Leg { Kind = LegKind.Glide, To = new Vector3(_climbBase.x, p.y, _climbBase.z) });
                    if (Mathf.Abs(_climbBase.y - p.y) > 0.3f) _legs.Enqueue(new Leg { Kind = LegKind.Climb, To = _climbBase });   // v136: та же высота — без «лазания»
                }
            }
            _legs.Enqueue(new Leg { Kind = LegKind.Replan, To = goal });
        }

        /// <summary>Сервер: помощник идёт за ведущим (несут вдвоём). offset — в осях ведущего.</summary>
        public void Follow(CCCrewCat leader, Vector3 offset)
        {
            if (!IsServerInitialized) return;
            _legs.Clear(); _hasLeg = false; _moving = false; _lost = false;
            _leader = leader; _followOffset = offset;
            if (_agent.enabled) _agent.enabled = false;
            _offMesh = true;
        }

        public void StopFollow()
        {
            if (_leader == null) return;
            _climbBase = _leader._climbBase;
            _leader = null;
            if (!TryEnterMesh(transform.position, 0.6f)) _offMesh = true;
        }

        public void Stop()
        {
            _legs.Clear(); _hasLeg = false; _moving = false;
            if (_agent.enabled && _agent.isOnNavMesh) _agent.ResetPath();
        }

        public void FaceTo(Vector3 p)
        {
            Vector3 d = Vector3.ProjectOnPlane(p - transform.position, Vector3.up);
            if (d.sqrMagnitude > 0.001f) _faceTarget = Quaternion.LookRotation(d);
            _hasFace = true;
        }
        private Quaternion _faceTarget; private bool _hasFace;

        private void Plan(Vector3 goal)
        {
            // 1. дойти пешком?
            if (!_offMesh && _agent.enabled && _agent.isOnNavMesh &&
                NavMesh.SamplePosition(goal, out NavMeshHit gh, 0.8f, NavMesh.AllAreas) &&
                _agent.CalculatePath(gh.position, _path) && _path.status == NavMeshPathStatus.PathComplete)
            {
                _legs.Enqueue(new Leg { Kind = LegKind.Path, To = gh.position });
                return;
            }
            // 2. стоим наверху (на «острове» навмеша без лестниц) — сперва слезть там, где залезали
            Vector3 cur = transform.position;
            if (cur.y > _climbBase.y + 0.5f)
            {
                _legs.Enqueue(new Leg { Kind = LegKind.Glide, To = new Vector3(_climbBase.x, cur.y, _climbBase.z) });
                _legs.Enqueue(new Leg { Kind = LegKind.Climb, To = _climbBase });
                _legs.Enqueue(new Leg { Kind = LegKind.Replan, To = goal });
                return;
            }
            // 3. дойти до места под целью и залезть
            Vector3 baseP;
            if (FindBase(goal, out baseP) && Vector3.ProjectOnPlane(goal - baseP, Vector3.up).sqrMagnitude < 2.5f * 2.5f)   // v116: не «плыть» по воздуху далеко
            {
                _legs.Enqueue(new Leg { Kind = LegKind.Path, To = baseP });
                if (Mathf.Abs(goal.y - baseP.y) > 0.3f) _legs.Enqueue(new Leg { Kind = LegKind.Climb, To = new Vector3(baseP.x, goal.y, baseP.z) });
                _legs.Enqueue(new Leg { Kind = LegKind.Glide, To = goal });
                _climbBase = baseP;
                return;
            }
            if (!_planRetry && TryEnterMesh(transform.position, 10f))                 // v125: не на навмеше — встать на ближайший и ещё раз
            {
                _planRetry = true; _climbBase = transform.position;
                Plan(goal);
                _planRetry = false;
                return;
            }
            _lost = true; _moving = false;
            Status = "не может дойти";
        }
        private bool _planRetry;

        private bool FindBase(Vector3 goal, out Vector3 basePoint)
        {
            basePoint = goal;
            if (!_agent.enabled || !_agent.isOnNavMesh) return false;
            float[] radii = { 2f, 5f, 10f, 20f, 40f };
            Vector3[] probes = { goal, new Vector3(goal.x, transform.position.y, goal.z) };
            foreach (Vector3 probe in probes)
                foreach (float r in radii)
                {
                    if (!NavMesh.SamplePosition(probe, out NavMeshHit h, r, NavMesh.AllAreas)) continue;
                    if (h.position.y > goal.y + 0.5f) continue;                 // не залезать сверху вниз на цель выше
                    if (h.position.y < Mathf.Min(goal.y, transform.position.y) - 1.0f) continue;   // v114: не спускаться на нижний этаж ради подъёма
                    if (_agent.CalculatePath(h.position, _path) && _path.status == NavMeshPathStatus.PathComplete)
                    { basePoint = h.position; return true; }
                }
            return false;
        }

        private void Update()
        {
            if (IsServerInitialized) ServerMove();
            Animate();
        }

        private bool _everMesh;
        private byte _beforeClimb;
        private float _retryMesh;

        private void ServerMove()
        {
            float dt = Time.deltaTime;
            // навмеш строится в первом кадре сервера — кот, появившийся раньше, встаёт на него, как только тот готов
            if (!_everMesh && _leader == null && Time.time > _retryMesh)
            {
                // навмеш строится в первом кадре сервера: встать на него, как только готов (v125: и если уже дали задание, и дальше — до 10 м)
                _retryMesh = Time.time + 0.5f;
                _everMesh = TryEnterMesh(transform.position, 3f) || TryEnterMesh(transform.position, 10f);
                if (_everMesh) { _climbBase = transform.position; _hold = false; _beamBack = null; if (_moving) { _legs.Clear(); _hasLeg = false; _lost = false; _legs.Enqueue(new Leg { Kind = LegKind.Replan, To = _goal }); } }
                else return;
            }
            else if (_offMesh && !_hold && _beamBack == null && _leader == null && _attachT == null && _rx == Rx.None && Time.time > _retryMesh &&
                     (!_hasLeg || _leg.Kind == LegKind.Path || _leg.Kind == LegKind.Replan))
            {
                _retryMesh = Time.time + 0.5f;                                       // v125: стоит мимо навмеша без причины — встать на него
                if (TryEnterMesh(transform.position, 1.0f)) _climbBase = transform.position;
            }
            if (_attachT != null)
            {
                transform.position = _attachT.position + _attachOff;
                Face(dt);
                return;
            }
            if (Reflexes && ReflexStep(dt)) return;
            if (_leader != null)
            {
                Vector3 want = _leader.transform.position + _leader.transform.rotation * _followOffset;
                Vector3 p = Vector3.MoveTowards(transform.position, want, Mathf.Max(WalkSpeed * 1.4f, Vector3.Distance(transform.position, want) * 6f) * dt);
                transform.SetPositionAndRotation(p, Quaternion.Slerp(transform.rotation, _leader.transform.rotation, 10f * dt));
                return;
            }
            if (!_moving)
            {
                Face(dt);
                if (Time.time >= _sepAt) { _sepAt = Time.time + 0.4f; Separate(); }             // v138: не стоять друг в друге
                return;
            }
            if (!_hasLeg)
            {
                if (_legs.Count == 0) { _moving = false; return; }
                _leg = _legs.Dequeue(); _hasLeg = true;
                StartLeg();
                if (!_hasLeg) return;
            }
            switch (_leg.Kind)
            {
                case LegKind.Path:
                    if (!_agent.enabled || !_agent.isOnNavMesh) { _hasLeg = false; return; }
                    if (_pauseUntil > 0f)                                                        // v138: пропускает идущего рядом
                    {
                        if (Time.time < _pauseUntil) { _stuckT = 0f; _legDeadline += dt; break; }
                        _pauseUntil = 0f; _agent.isStopped = false;
                    }
                    else if (Time.time >= _sepAt && TooCloseMoving())
                    {
                        _pauseUntil = Time.time + 0.6f; _sepAt = Time.time + 1.6f; _agent.isStopped = true;
                        break;
                    }
                    if (!_deadlineByPath && !_agent.pathPending && _agent.hasPath)
                    {
                        // v133: срок — по длине настоящего пути (в обход дыр он вдвое длиннее прямой), а не по прямой
                        _deadlineByPath = true;
                        Vector3[] pc = _agent.path.corners;
                        float plen = 0f;
                        for (int pk = 1; pk < pc.Length; pk++) plen += Vector3.Distance(pc[pk - 1], pc[pk]);
                        _legDeadline = Mathf.Max(_legDeadline, Time.time + 10f + plen / Mathf.Max(0.5f, WalkSpeed) * 2.5f);
                    }
                    if (!_agent.pathPending && _agent.remainingDistance <= _agent.stoppingDistance + 0.25f) { _hasLeg = false; _stuckT = 0f; }
                    else if (!_agent.pathPending && _agent.remainingDistance < 0.8f && _agent.velocity.sqrMagnitude < 0.04f && (_stuckT += dt) > 0.6f)
                    { _hasLeg = false; _stuckT = 0f; _agent.ResetPath(); }                 // v122: почти дошёл, место занято/угол — считать, что пришёл (не толкаться)
                    else if (Time.time > _legDeadline) { _lost = true; _moving = false; _hasLeg = false; Status = "застрял"; }
                    else if (!_agent.pathPending && _agent.velocity.sqrMagnitude < 0.01f && _rx == Rx.None)
                    {
                        // v113: стоит на месте, хотя идёт — переложить путь; второй раз — проскочить к цели (если близко)
                        _stuckT += dt;
                        if (_stuckT > 1.2f && TryYield()) { _stuckT = 0f; break; }               // v137: уступить / попросить уступить дорогу
                        if (_stuckT > 1.8f)
                        {
                            _stuckT = 0f; _stuckTries++;
                            Vector3 to = _leg.To;
                            if (_stuckTries == 1) { _agent.ResetPath(); _agent.SetDestination(to); }
                            else if (Vector3.Distance(transform.position, to) < 2f && Mathf.Abs(to.y - transform.position.y) < 0.3f &&
                                     !Physics.Linecast(transform.position + Vector3.up * 0.4f, to + Vector3.up * 0.4f, ~0, QueryTriggerInteraction.Ignore))
                            {                                                    // v116: проскочить — только рядом и если между ними пусто (не сквозь стену)
                                _agent.ResetPath(); _agent.enabled = false; _offMesh = true;
                                _leg = new Leg { Kind = LegKind.Glide, To = to };
                            }
                            else { _hasLeg = false; _legs.Clear(); _legs.Enqueue(new Leg { Kind = LegKind.Replan, To = _goal }); if (_stuckTries > 3) { _lost = true; _moving = false; Status = "застрял"; } }
                        }
                    }
                    else _stuckT = 0f;
                    break;
                case LegKind.Climb:
                case LegKind.Glide:
                case LegKind.Beam:
                case LegKind.Rope:
                {
                    float sp = _leg.Kind == LegKind.Climb ? ClimbSpeed : _leg.Kind == LegKind.Rope ? ClimbSpeed * 0.7f : _leg.Kind == LegKind.Beam ? WalkSpeed * 0.55f : WalkSpeed;
                    Vector3 p = Vector3.MoveTowards(transform.position, _leg.To, sp * dt);
                    Vector3 flat = Vector3.ProjectOnPlane(_leg.To - transform.position, Vector3.up);
                    if (_leg.Kind != LegKind.Climb && _leg.Kind != LegKind.Rope && flat.sqrMagnitude > 0.01f && !_rope.Value) transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(flat), 10f * dt);
                    transform.position = p;
                    if ((p - _leg.To).sqrMagnitude < 0.0004f)
                    {
                        _hasLeg = false;
                        if (_leg.Kind == LegKind.Climb || _leg.Kind == LegKind.Rope) _activity.Value = _beforeClimb;
                        if (_leg.Kind == LegKind.Beam && (_legs.Count == 0 || _legs.Peek().Kind != LegKind.Beam)) _activity.Value = _beforeClimb;
                        if (_leg.RopeOff) _rope.Value = false;                           // поднялся и отстегнулся
                        // слез на землю / пришёл на готовую плиту — снова на навмеш (на балке и верёвке — нет: идём дальше)
                        if (_legs.Count == 0 || (_legs.Peek().Kind != LegKind.Glide && _legs.Peek().Kind != LegKind.Beam && _legs.Peek().Kind != LegKind.Rope))
                            if (!_stepIn && NavMesh.SamplePosition(p, out NavMeshHit h, 0.35f, NavMesh.AllAreas)) { _agent.enabled = true; _agent.Warp(h.position); _offMesh = false; }   // v136: шагнул к детали — стоит там
                    }
                    break;
                }
            }
        }

        private void StartLeg()
        {
            switch (_leg.Kind)
            {
                case LegKind.Replan: _hasLeg = false; Plan(_leg.To); break;
                case LegKind.Resume: _hasLeg = false; if (SimpleMove) GoSimple(_leg.To); else Plan(_leg.To); break;   // v137: дальше к цели
                case LegKind.Path:
                    if (!_agent.enabled || !_agent.isOnNavMesh) { _hasLeg = false; return; }
                    _agent.isStopped = false; _pauseUntil = 0f;
                    _agent.SetDestination(_leg.To);
                    _legDeadline = Time.time + 8f + Vector3.Distance(transform.position, _leg.To) / Mathf.Max(0.5f, WalkSpeed) * 2f;
                    _deadlineByPath = false;                                             // v133: уточнится по длине пути, когда он посчитается
                    break;
                default:
                    if (_agent.enabled) { if (_agent.isOnNavMesh) _agent.ResetPath(); _agent.enabled = false; }
                    _offMesh = true;
                    if (_leg.Kind == LegKind.Climb)
                    {
                        _beforeClimb = _activity.Value;
                        _activity.Value = (byte)(_leg.To.y >= transform.position.y ? CCCrewActivity.Climb : CCCrewActivity.ClimbDown);
                    }
                    else if (_leg.Kind == LegKind.Beam && _activity.Value != (byte)CCCrewActivity.BeamWalk)
                    {
                        _beforeClimb = _activity.Value;
                        _activity.Value = (byte)CCCrewActivity.BeamWalk;
                    }
                    else if (_leg.Kind == LegKind.Rope)
                    {
                        _beforeClimb = _activity.Value == (byte)CCCrewActivity.Rappel || _activity.Value == (byte)CCCrewActivity.RopeClimb ? (byte)CCCrewActivity.Idle : _activity.Value;
                        _activity.Value = (byte)(_leg.To.y < transform.position.y ? CCCrewActivity.Rappel : CCCrewActivity.RopeClimb);
                    }
                    break;
            }
        }

        private void Face(float dt)
        {
            if (!_hasFace) return;
            transform.rotation = Quaternion.Slerp(transform.rotation, _faceTarget, 8f * dt);
        }

        /// <summary>Сервер: двигается ли сейчас вертикально (лезет).</summary>
        public bool Climbing => _hasLeg && _leg.Kind == LegKind.Climb;

        // ───────── рефлексы (сервер, v106) ─────────

        private enum Rx : byte { None, Dodge, Hop, Side, Knocked, GetUp }
        private const float Gravity = 18f;
        private Rx _rx;
        private float _rxUntil, _rxStart, _rxNext, _rxHop, _rxItemUntil, _immuneUntil, _jumpy;
        private int _rxSide;
        private Vector3 _rxVel, _rxLand, _rxHome, _rxResumeGoal;
        private bool _rxResume, _rxHasWanted;
        private byte _rxActBefore, _rxWanted;
        private Rigidbody _rxLastItem;
        private CCCrewHazards.Hazard _rxHazard;
        private CapsuleCollider _col;
        private Rigidbody _body;

        /// <summary>Сервер: сейчас уворачивается / летит / встаёт (прораб не должен считать это «застрял»).</summary>
        public bool Busy => _rx == Rx.Dodge || _rx == Rx.Knocked || _rx == Rx.GetUp;

        /// <summary>true — рефлекс сам двигает кота в этом кадре (обычный путь ждёт).</summary>
        private bool ReflexStep(float dt)
        {
            CCCrewHazards.Tick();
            if (_rx == Rx.Knocked) { FlyStep(dt); return true; }
            if (_rx == Rx.GetUp) { if (Time.time >= _rxUntil) EndReflex(); return true; }

            bool sense = Time.time >= _rxNext;
            if (sense)
            {
                _rxNext = Time.time + 0.08f;
                if (Time.time >= _immuneUntil && !Climbing && CCCrewHazards.Hit(transform.position, BodyRadius, _height, out CCCrewHazards.Hazard hit))
                { StartKnock(hit); return true; }
            }
            bool onMesh = _agent.enabled && _agent.isOnNavMesh && !_offMesh && _leader == null;
            if (_rx == Rx.Dodge)
            {
                if (!onMesh || Time.time >= _rxUntil) { EndReflex(); return true; }
                if (sense)
                {
                    bool threat = CCCrewHazards.Threat(transform.position, BodyRadius, 1.6f, out CCCrewHazards.Hazard th2, out Vector3 away2);
                    bool arrived = !_agent.pathPending && _agent.remainingDistance <= 0.4f;
                    if (!threat && arrived) { EndReflex(); return true; }
                    if (threat && arrived && th2 != null) StartDodge(th2, away2);           // всё ещё на пути — ещё отбежать
                }
                return true;
            }
            if (sense && onMesh && CCCrewHazards.Threat(transform.position, BodyRadius, 1.6f, out CCCrewHazards.Hazard th, out Vector3 away))
            { StartDodge(th, away); return true; }
            if (HopItems && sense && onMesh && _rx == Rx.None && _moving && _agent.velocity.sqrMagnitude > 0.5f && Time.time > _rxSideNext)   // v122: не чаще раза в 3 с
            {
                CCCrewHazards.Hazard item = CCCrewHazards.SmallAhead(transform.position, _agent.velocity, 1.0f, BodyRadius);
                if (item != null && (item.Body != _rxLastItem || Time.time > _rxItemUntil)) StartHopOrSide(item);
            }
            if (_rx == Rx.Hop || _rx == Rx.Side) HopSideStep(dt);
            return false;
        }

        private void SaveForReflex()
        {
            if (_rx == Rx.Dodge || _rx == Rx.Knocked || _rx == Rx.GetUp) return;   // уже сохранено
            if (_rx == Rx.Hop) { _agent.baseOffset = 0f; if (_activity.Value == (byte)CCCrewActivity.Jump) _activity.Value = _rxActBefore; }
            _rxResume = _moving; _rxResumeGoal = _goal; _rxHome = transform.position;
            _rxActBefore = _activity.Value; _rxHasWanted = false;
        }

        private bool DodgePoint(Vector3 want, Vector3 from, CCCrewHazards.Hazard h, out Vector3 p)
        {
            p = want;
            if (!NavMesh.SamplePosition(want, out NavMeshHit hit, 1.5f, NavMesh.AllAreas)) return false;
            if (Mathf.Abs(hit.position.y - from.y) > 0.8f) return false;
            if (CCCrewHazards.OnPath(hit.position, h, BodyRadius + 0.3f)) return false;
            p = hit.position; return true;
        }

        /// <summary>Отбежать вбок от пути техники (куда она едет — предсказано).</summary>
        private void StartDodge(CCCrewHazards.Hazard h, Vector3 away)
        {
            SaveForReflex();
            _rxHazard = h;
            Vector3 pos = transform.position;
            Vector3 vd = new Vector3(h.Vel.x, 0f, h.Vel.z);
            vd = vd.sqrMagnitude > 0.01f ? vd.normalized : Vector3.zero;
            float dist = h.Radius + BodyRadius + 2f;
            if (!DodgePoint(pos + away * dist - vd * 0.6f, pos, h, out Vector3 target) &&
                !DodgePoint(pos + away * dist * 1.6f, pos, h, out target) &&
                !DodgePoint(pos - away * dist - vd * 0.6f, pos, h, out target))
                target = pos + away * 1.5f;
            _rx = Rx.Dodge;
            _rxUntil = Time.time + 2.5f;
            _agent.speed = RunSpeed; _agent.acceleration = 40f; _agent.isStopped = false;
            _agent.SetDestination(target);
            _activity.Value = (byte)CCCrewActivity.Flee;
        }

        private bool SafeLanding(Vector3 want, Vector3 from, CCCrewHazards.Hazard h, out Vector3 land)
        {
            land = want;
            if (!NavMesh.SamplePosition(want, out NavMeshHit hit, 1.2f, NavMesh.AllAreas)) return false;
            if (Mathf.Abs(hit.position.y - from.y) > 1.2f) return false;                   // не с крыши вниз
            if (CCCrewHazards.OnPath(hit.position, h, 0.5f)) return false;
            land = hit.position; return true;
        }

        /// <summary>Сбила техника: отлететь вбок от её пути (в безопасную сторону: на навмеш, не с края, не под колёса).</summary>
        private void StartKnock(CCCrewHazards.Hazard h)
        {
            SaveForReflex();
            if (_leader != null) { _climbBase = _leader._climbBase; _leader = null; }       // оторвало от напарника
            _rxHazard = h;
            Vector3 pos = transform.position;
            Vector3 v = new Vector3(h.Vel.x, 0f, h.Vel.z);
            float sp = v.magnitude;
            Vector3 vd = sp > 0.01f ? v / sp : -transform.forward;
            Vector3 perp = new Vector3(-vd.z, 0f, vd.x);
            float side = Vector3.Dot(new Vector3(pos.x - h.Pos.x, 0f, pos.z - h.Pos.z), perp) >= 0f ? 1f : -1f;
            float reach = Mathf.Clamp(2f + sp * 0.35f, 2f, 7f);
            if (!SafeLanding(pos + perp * side * reach + vd * sp * 0.2f, pos, h, out Vector3 land) &&
                !SafeLanding(pos - perp * side * reach + vd * sp * 0.2f, pos, h, out land) &&
                !SafeLanding(pos + perp * side * 1.5f, pos, h, out land) &&
                !SafeLanding(pos - perp * side * 1.5f, pos, h, out land))
                land = pos + perp * side * 1.2f;
            float T = Mathf.Clamp(0.55f + sp * 0.03f, 0.55f, 1.1f);
            _rxVel = (land - pos) / T;
            _rxVel.y = (land.y - pos.y) / T + 0.5f * Gravity * T;
            _rxLand = land; _rxStart = Time.time; _rxUntil = Time.time + T;
            _rx = Rx.Knocked;
            if (_agent.enabled) { if (_agent.isOnNavMesh) _agent.ResetPath(); _agent.baseOffset = 0f; _agent.enabled = false; }
            _legs.Clear(); _hasLeg = false; _moving = false;
            _offMesh = true;
            _activity.Value = (byte)CCCrewActivity.Knocked;
            _immuneUntil = Time.time + T + 1.5f;
            Status = "сбили!";
        }

        private void FlyStep(float dt)
        {
            transform.position += _rxVel * dt;
            _rxVel.y -= Gravity * dt;
            if (Time.time < _rxUntil) return;
            transform.position = _rxLand;
            _climbBase = _rxLand;
            _rx = Rx.GetUp; _rxUntil = Time.time + 1.1f;
            _activity.Value = (byte)CCCrewActivity.GetUp;
            TryEnterMesh(_rxLand, 1.5f);
        }

        private float _rxSideNext;

        private void StartHopOrSide(CCCrewHazards.Hazard item)
        {
            _rxSideNext = Time.time + 3f;
            _rxLastItem = item.Body; _rxItemUntil = Time.time + 2f;
            _rxStart = Time.time; _rxUntil = Time.time + 0.5f;
            if (item.Height < 0.9f && UnityEngine.Random.value < 0.35f + 0.5f * _jumpy)
            {
                _rx = Rx.Hop;
                _rxHop = Mathf.Clamp(item.Height + 0.15f, 0.25f, 1.1f);
                _rxActBefore = _activity.Value;
                _activity.Value = (byte)CCCrewActivity.Jump;
            }
            else
            {
                _rx = Rx.Side;
                Vector3 q = item.Pos - transform.position;
                _rxSide = Vector3.Dot(q, transform.right) > 0f ? -1 : 1;                 // предмет справа — шаг влево
            }
        }

        private void HopSideStep(float dt)
        {
            if (Time.time >= _rxUntil || !_agent.enabled)
            {
                if (_rx == Rx.Hop)
                {
                    if (_agent.enabled) _agent.baseOffset = 0f;
                    if (_activity.Value == (byte)CCCrewActivity.Jump) _activity.Value = _rxActBefore;
                }
                _rx = Rx.None; return;
            }
            float k = (Time.time - _rxStart) / Mathf.Max(0.01f, _rxUntil - _rxStart);
            if (_rx == Rx.Hop) _agent.baseOffset = Mathf.Sin(k * Mathf.PI) * _rxHop;
            else if (_agent.isOnNavMesh) _agent.Move(transform.right * _rxSide * 1.6f * dt);
        }

        private void EndReflex()
        {
            Rx was = _rx;
            _rx = Rx.None; _rxHazard = null;
            if (_agent.enabled) { _agent.speed = WalkSpeed; _agent.acceleration = 14f; _agent.baseOffset = 0f; }
            if (was != Rx.Dodge && was != Rx.Knocked && was != Rx.GetUp) return;
            byte back = _rxHasWanted ? _rxWanted : _rxActBefore;
            if (back == (byte)CCCrewActivity.Flee || back == (byte)CCCrewActivity.Knocked || back == (byte)CCCrewActivity.GetUp || back == (byte)CCCrewActivity.Jump)
                back = (byte)CCCrewActivity.Idle;
            _activity.Value = back;
            _rxHasWanted = false;
            Status = "";
            if (_rxResume) GoTo(_rxResumeGoal);
            else if ((transform.position - _rxHome).sqrMagnitude > 0.25f) GoTo(_rxHome);
        }

        // ───────── вид (у всех) ─────────

        private Vector3 _visualHome, _visualScale = Vector3.one, _lastPos;
        private Quaternion _visualRot = Quaternion.identity;
        private float _height = 1f, _speedSmooth, _phase;
        private GameObject _prop, _hat;
        private int _pSpeed = -1, _pActivity = -1, _pCarry = -1, _pPair = -1;

        private void MeasureHeight()
        {
            if (Visual == null) return;
            bool any = false; Bounds b = default;
            foreach (Renderer r in Visual.GetComponentsInChildren<Renderer>())
            { if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds); }
            if (any) _height = Mathf.Max(0.3f, b.max.y - transform.position.y);
            if (Anim != null)
                foreach (AnimatorControllerParameter p in Anim.parameters)
                {
                    if (p.name == AnimParamSpeed && p.type == AnimatorControllerParameterType.Float) _pSpeed = p.nameHash;
                    if (p.name == AnimParamActivity && p.type == AnimatorControllerParameterType.Int) _pActivity = p.nameHash;
                    if (p.name == AnimParamCarry && p.type == AnimatorControllerParameterType.Bool) _pCarry = p.nameHash;
                    if (p.name == AnimParamPair && p.type == AnimatorControllerParameterType.Bool) _pPair = p.nameHash;
                }
        }

        private void Animate()
        {
            float dt = Mathf.Max(1e-4f, Time.deltaTime);
            Vector3 pos = transform.position;
            float sp = Vector3.ProjectOnPlane(pos - _lastPos, Vector3.up).magnitude / dt;
            _lastPos = pos;
            _speedSmooth = Mathf.Lerp(_speedSmooth, Mathf.Min(sp, 8f), 1f - Mathf.Exp(-10f * dt));
            CCCrewActivity a = Activity;
            bool moving = _speedSmooth > 0.25f;
            if (_col != null) _col.enabled = a != CCCrewActivity.Knocked;                  // в полёте не цепляется за технику

            if (Anim != null)
            {
                if (_pSpeed != -1) Anim.SetFloat(_pSpeed, _speedSmooth);
                if (_pActivity != -1) Anim.SetInteger(_pActivity, (int)a);
                if (_pCarry != -1) Anim.SetBool(_pCarry, Cargo != CCCargo.None || a == CCCrewActivity.CarryPair);
                if (_pPair != -1) Anim.SetBool(_pPair, _pair.Value || a == CCCrewActivity.CarryPair);
                // только ходьба: играет, пока идёт / лезет, иначе стоп-кадр
                if (_pSpeed == -1) Anim.speed = moving || a == CCCrewActivity.Climb || a == CCCrewActivity.ClimbDown ? Mathf.Clamp(_speedSmooth / 2f, 0.6f, 1.6f) : 0f;
            }
            if (Visual == null) return;

            // процедурные заглушки анимаций (заменятся клипами)
            _phase += dt;
            Vector3 off = Vector3.zero; Quaternion rot = Quaternion.identity; Vector3 sc = Vector3.one;
            float h = _height;
            switch (a)
            {
                case CCCrewActivity.Hammer:
                    rot = Quaternion.Euler(Mathf.Max(0f, Mathf.Sin(_phase * 9f)) * 18f, 0f, 0f);
                    off = Vector3.up * Mathf.Abs(Mathf.Sin(_phase * 9f)) * 0.03f * h; break;
                case CCCrewActivity.Climb:
                case CCCrewActivity.ClimbDown:
                    rot = Quaternion.Euler(-12f, 0f, Mathf.Sin(_phase * 8f) * 8f); break;
                case CCCrewActivity.PickUp:
                case CCCrewActivity.PutDown:
                    sc = new Vector3(1f, 0.85f, 1f); rot = Quaternion.Euler(25f, 0f, 0f); break;
                case CCCrewActivity.Cheer:
                    off = Vector3.up * Mathf.Abs(Mathf.Sin(_phase * 6f)) * 0.06f * h; break;                // v134: не прыгает
                case CCCrewActivity.Rest:
                    sc = new Vector3(1.08f, 0.8f, 1.08f); break;
                case CCCrewActivity.WaitPartner:
                    rot = Quaternion.Euler(0f, Mathf.Sin(_phase * 1.1f) * 10f, 0f); break;                 // v116: оглядывается, не крутится
                case CCCrewActivity.Lost:
                    rot = Quaternion.Euler(4f, Mathf.Sin(_phase * 0.9f) * 12f, Mathf.Sin(_phase * 3f) * 3f); break;
                case CCCrewActivity.Carry:
                case CCCrewActivity.CarryPair:
                    if (moving) off = Vector3.up * Mathf.Abs(Mathf.Sin(_phase * 8f)) * 0.03f * h; break;
                // v98: разные работы (заглушки до клипов)
                case CCCrewActivity.Weld:
                    sc = new Vector3(1f, 0.9f, 1f); rot = Quaternion.Euler(20f, 0f, Mathf.Sin(_phase * 40f) * 1.5f); break;
                case CCCrewActivity.Bolt:
                    rot = Quaternion.Euler(-12f, 0f, Mathf.Sin(_phase * 6f) * 10f); break;                    // v134: крутит ключ, а не себя
                case CCCrewActivity.HoldUp:
                    sc = new Vector3(0.95f, 1.1f, 0.95f); rot = Quaternion.Euler(-8f, 0f, Mathf.Sin(_phase * 3f) * 3f); break;
                case CCCrewActivity.Kneel:
                    sc = new Vector3(1.05f, 0.7f, 1.05f); rot = Quaternion.Euler(15f + Mathf.Sin(_phase * 4f) * 5f, 0f, 0f); break;
                case CCCrewActivity.Glaze:
                    rot = Quaternion.Euler(Mathf.Sin(_phase * 2f) * 6f, 0f, 0f); off = Vector3.up * Mathf.Abs(Mathf.Sin(_phase * 2f)) * 0.02f * h; break;
                case CCCrewActivity.Mortar:
                    rot = Quaternion.Euler(20f, Mathf.Sin(_phase * 5f) * 25f, 0f); break;
                case CCCrewActivity.Wrench:
                    rot = Quaternion.Euler(10f, 0f, Mathf.Sin(_phase * 7f) * 12f); break;
                case CCCrewActivity.Measure:
                    rot = Quaternion.Euler(-5f, Mathf.Sin(_phase * 1.2f) * 8f, 0f); break;                   // v134: не вертится
                // v106: рефлексы и кран
                case CCCrewActivity.Flee:
                    rot = Quaternion.Euler(18f, 0f, Mathf.Sin(_phase * 16f) * 6f); off = Vector3.up * Mathf.Abs(Mathf.Sin(_phase * 14f)) * 0.06f * h; break;
                case CCCrewActivity.Jump:
                    sc = new Vector3(1f, 0.85f, 1f); rot = Quaternion.Euler(-15f, 0f, 0f); break;
                case CCCrewActivity.Knocked:
                    rot = Quaternion.Euler(_phase * 720f, 0f, _phase * 330f); break;
                case CCCrewActivity.GetUp:
                    sc = new Vector3(1.1f, 0.75f, 1.1f); rot = Quaternion.Euler(0f, 0f, Mathf.Sin(_phase * 12f) * 10f); break;
                case CCCrewActivity.CraneHook:
                case CCCrewActivity.CraneUnhook:
                    sc = new Vector3(0.95f, 1.08f, 0.95f); rot = Quaternion.Euler(-14f, Mathf.Sin(_phase * 4f) * 10f, 0f); break;
                case CCCrewActivity.Signal:
                    rot = Quaternion.Euler(-6f, 0f, Mathf.Sin(_phase * 6f) * 15f); break;
                // v110: инструменты, монтаж, стремянки и подъёмники
                case CCCrewActivity.Sledge:
                    rot = Quaternion.Euler(-20f + Mathf.Max(0f, Mathf.Sin(_phase * 4.5f)) * 55f, 0f, 0f);
                    off = Vector3.up * Mathf.Abs(Mathf.Sin(_phase * 4.5f)) * 0.05f * h; break;
                case CCCrewActivity.NailGun:
                    rot = Quaternion.Euler(12f + (Mathf.Repeat(_phase * 3f, 1f) < 0.15f ? -10f : 0f), Mathf.Sin(_phase * 1.5f) * 12f, 0f); break;
                case CCCrewActivity.Drill:
                    rot = Quaternion.Euler(6f, 0f, Mathf.Sin(_phase * 55f) * 1.2f); off = Vector3.forward * Mathf.Sin(_phase * 2f) * 0.02f * h; break;
                case CCCrewActivity.Guide:
                    rot = Quaternion.Euler(-18f, Mathf.Sin(_phase * 1.2f) * 6f, Mathf.Sin(_phase * 5f) * 12f); break;
                case CCCrewActivity.Dock:
                    sc = new Vector3(1f, 0.92f, 1f); rot = Quaternion.Euler(-10f + Mathf.Sin(_phase * 3f) * 8f, 0f, 0f);
                    off = Vector3.forward * Mathf.Abs(Mathf.Sin(_phase * 3f)) * 0.04f * h; break;
                case CCCrewActivity.ToolDown:
                case CCCrewActivity.ToolUp:
                    sc = new Vector3(1f, 0.8f, 1f); rot = Quaternion.Euler(35f, 0f, 0f); break;
                case CCCrewActivity.LadderCarry:
                    rot = Quaternion.Euler(4f, 0f, -6f); if (moving) off = Vector3.up * Mathf.Abs(Mathf.Sin(_phase * 8f)) * 0.03f * h; break;
                case CCCrewActivity.LiftDrive:
                    rot = Quaternion.Euler(14f, 0f, 0f); break;
                case CCCrewActivity.Inspect:
                    rot = Quaternion.Euler(-10f + Mathf.Sin(_phase * 0.9f) * 8f, Mathf.Sin(_phase * 0.7f) * 10f, 0f); break;
                // v112
                case CCCrewActivity.Grind:
                    sc = new Vector3(1f, 0.92f, 1f); rot = Quaternion.Euler(18f, Mathf.Sin(_phase * 2.5f) * 14f, Mathf.Sin(_phase * 60f) * 1f); break;
                case CCCrewActivity.BoxDown:
                case CCCrewActivity.BoxUp:
                    sc = new Vector3(1f, 0.82f, 1f); rot = Quaternion.Euler(30f, 0f, 8f); break;
                case CCCrewActivity.Rappel:
                    rot = Quaternion.Euler(-25f, 0f, Mathf.Sin(_phase * 4f) * 5f); off = Vector3.back * 0.15f * h; break;
                case CCCrewActivity.RopeClimb:
                    rot = Quaternion.Euler(-30f, 0f, Mathf.Sin(_phase * 7f) * 7f); off = Vector3.back * 0.12f * h; break;
                case CCCrewActivity.BeamWalk:
                    rot = Quaternion.Euler(4f, 0f, Mathf.Sin(_phase * 3.1f) * 9f); off = Vector3.right * Mathf.Sin(_phase * 3.1f) * 0.015f * h; break;
                case CCCrewActivity.Smoke:
                    sc = new Vector3(1.05f, 0.9f, 1.05f); rot = Quaternion.Euler(-4f, Mathf.Sin(_phase * 0.6f) * 10f, 0f);
                    off = Vector3.up * Mathf.Sin(_phase * 0.8f) * 0.01f * h; break;
                // v150: новые бригады (заглушки до клипов)
                case CCCrewActivity.Shovel:
                {
                    float k = Mathf.Repeat(_phase * 0.9f, 1f);                                     // зачерпнул — поднял — бросил
                    rot = Quaternion.Euler(k < 0.4f ? 30f : Mathf.Lerp(30f, -12f, (k - 0.4f) / 0.6f), k < 0.4f ? 0f : (k - 0.4f) * 40f, 0f);
                    sc = new Vector3(1f, k < 0.4f ? 0.88f : 1f, 1f); break;
                }
                case CCCrewActivity.Sweep:
                    rot = Quaternion.Euler(16f, Mathf.Sin(_phase * 3.2f) * 22f, 0f); break;
                case CCCrewActivity.Point:
                    rot = Quaternion.Euler(-8f, Mathf.Sin(_phase * 0.8f) * 6f, -6f + Mathf.Sin(_phase * 5f) * 3f); break;
                case CCCrewActivity.Pull:
                    rot = Quaternion.Euler(-16f + Mathf.Sin(_phase * 2.4f) * 6f, 0f, 0f); off = Vector3.back * Mathf.Abs(Mathf.Sin(_phase * 2.4f)) * 0.04f * h; break;
                case CCCrewActivity.Pour:
                    rot = Quaternion.Euler(22f, Mathf.Sin(_phase * 0.7f) * 18f, 0f); off = Vector3.up * Mathf.Sin(_phase * 9f) * 0.008f * h; break;
                case CCCrewActivity.Stir:
                    sc = new Vector3(1f, 0.92f, 1f); rot = Quaternion.Euler(22f, Mathf.Sin(_phase * 3f) * 14f, Mathf.Cos(_phase * 3f) * 6f); break;
                case CCCrewActivity.Plan:
                    rot = Quaternion.Euler(10f, Mathf.Sin(_phase * 0.5f) * 5f, 0f); off = Vector3.up * Mathf.Sin(_phase * 0.9f) * 0.008f * h; break;
                case CCCrewActivity.Vibrate:
                    sc = new Vector3(1f, 0.9f, 1f); rot = Quaternion.Euler(18f, 0f, Mathf.Sin(_phase * 70f) * 1.5f); off = Vector3.right * Mathf.Sin(_phase * 63f) * 0.006f * h; break;
                case CCCrewActivity.Float:
                    rot = Quaternion.Euler(12f, Mathf.Sin(_phase * 1.6f) * 16f, 0f); off = Vector3.forward * Mathf.Sin(_phase * 1.6f) * 0.05f * h; break;
                case CCCrewActivity.Jackhammer:
                    sc = new Vector3(1f, 0.93f + Mathf.Abs(Mathf.Sin(_phase * 38f)) * 0.03f, 1f); rot = Quaternion.Euler(14f, 0f, Mathf.Sin(_phase * 41f) * 2f);
                    off = Vector3.up * Mathf.Abs(Mathf.Sin(_phase * 38f)) * 0.012f * h; break;
                case CCCrewActivity.Talk:
                    rot = Quaternion.Euler(Mathf.Sin(_phase * 2.2f) * 4f, Mathf.Sin(_phase * 0.9f) * 9f, Mathf.Sin(_phase * 1.7f) * 4f);
                    off = Vector3.up * Mathf.Abs(Mathf.Sin(_phase * 4.4f)) * 0.01f * h; break;
                case CCCrewActivity.Push:
                    rot = Quaternion.Euler(20f, 0f, 0f); if (moving) off = Vector3.up * Mathf.Abs(Mathf.Sin(_phase * 7f)) * 0.02f * h; break;
            }
            UpdateCable();
            UpdateRope();
            Visual.localPosition = Vector3.Lerp(Visual.localPosition, _visualHome + Visual.parent.InverseTransformVector(off), 1f - Mathf.Exp(-18f * dt));
            Visual.localRotation = Quaternion.Slerp(Visual.localRotation, _visualRot * rot, 1f - Mathf.Exp(-14f * dt));
            Visual.localScale = Vector3.Lerp(Visual.localScale, Vector3.Scale(_visualScale, sc), 1f - Mathf.Exp(-12f * dt));
        }

        // ───────── инструмент (вид, у всех) ─────────

        private GameObject _toolGo, _toolDownGo, _boxGo;
        private LineRenderer _cable;
        private Transform _lhand;
        private bool _lhandLooked;

        private Transform LeftHand()
        {
            if (_lhandLooked) return _lhand;
            _lhandLooked = true;
            if (Visual == null) return null;
            foreach (Transform t in Visual.GetComponentsInChildren<Transform>(true))
            {
                string n = t.name.ToLowerInvariant().Replace(" ", "");
                if (n.Contains("lefthand") || n.Contains("hand_l") || n.Contains("hand.l") || n.Contains("handl") || n.Contains("l_hand") || n.Contains("lhand") ||
                    n.Contains("кисть_l") || n.Contains("рука_l") || (n.Contains("hand") && n.Contains("left"))) { _lhand = t; break; }
            }
            return _lhand;
        }

        /// <summary>Коробка: в левой лапе (или у бедра) либо на полу; у сварки — кабель до ручки.</summary>
        private void RefreshBox()
        {
            if (_boxGo != null) Destroy(_boxGo);
            _boxGo = null;
            CCTool t = BoxTool;
            if (t != CCTool.None)
            {
                if (_boxDown.Value)
                {
                    _boxGo = CCToolKit.MakeBox(t, null, out _, out _);
                    if (_boxGo != null) { _boxGo.transform.position = _boxAt.Value; _boxGo.transform.rotation = Quaternion.Euler(0f, transform.eulerAngles.y + 30f, 0f); }
                }
                else
                {
                    Transform lh = LeftHand();
                    Transform parent = lh != null ? lh : transform;
                    _boxGo = CCToolKit.MakeBox(t, parent, out Vector3 hp, out Quaternion hr);
                    if (_boxGo != null)
                    {
                        if (lh != null) { _boxGo.transform.localPosition = parent.InverseTransformVector(hp); _boxGo.transform.rotation = transform.rotation * hr; }
                        else { _boxGo.transform.localPosition = new Vector3(-0.26f, _height * 0.28f, 0.05f); _boxGo.transform.localRotation = hr; }
                        _boxGo.SetActive(Cargo == CCCargo.None);
                    }
                }
            }
            bool cable = t == CCTool.Welder && _boxGo != null;
            if (cable && _cable == null)
            {
                var g = new GameObject("Кабель сварки");
                _cable = g.AddComponent<LineRenderer>();
                _cable.positionCount = 6; _cable.useWorldSpace = true;
                _cable.startWidth = _cable.endWidth = 0.018f;
                _cable.sharedMaterial = CCToolKit.Mat(new Color(0.08f, 0.08f, 0.09f));
                _cable.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            if (_cable != null) _cable.gameObject.SetActive(cable);
        }

        private LineRenderer _ropeLine;

        /// <summary>v115: верёвка альпиниста — от точки страховки наверху до пояса кота.</summary>
        private void UpdateRope()
        {
            bool on = _rope.Value;
            if (!on) { if (_ropeLine != null && _ropeLine.gameObject.activeSelf) _ropeLine.gameObject.SetActive(false); return; }
            if (_ropeLine == null)
            {
                var g = new GameObject("Верёвка альпиниста");
                _ropeLine = g.AddComponent<LineRenderer>();
                _ropeLine.positionCount = 2; _ropeLine.useWorldSpace = true;
                _ropeLine.startWidth = _ropeLine.endWidth = 0.025f;
                _ropeLine.sharedMaterial = CCToolKit.Mat(new Color(1f, 0.45f, 0.05f));
                _ropeLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                var anchor = CCToolKit.Block(g.transform, PrimitiveType.Cube, Vector3.zero, new Vector3(0.12f, 0.06f, 0.12f), new Color(0.2f, 0.2f, 0.22f));
                anchor.name = "Анкер";
            }
            if (!_ropeLine.gameObject.activeSelf) _ropeLine.gameObject.SetActive(true);
            Vector3 a = _ropeAt.Value;
            _ropeLine.transform.position = a;
            _ropeLine.SetPosition(0, a);
            _ropeLine.SetPosition(1, transform.position + Vector3.up * _height * 0.55f);
        }

        /// <summary>Кабель сварки: от аппарата до ручки, с провисом.</summary>
        private void UpdateCable()
        {
            if (_cable == null || !_cable.gameObject.activeSelf || _boxGo == null) return;
            Vector3 a = _boxGo.transform.position + Vector3.up * 0.15f;
            Vector3 b = _toolGo != null && _toolGo.activeInHierarchy ? _toolGo.transform.position : transform.position + Vector3.up * _height * 0.45f;
            float sag = Mathf.Clamp(Vector3.Distance(a, b) * 0.25f, 0.05f, 0.6f);
            for (int i = 0; i < 6; i++)
            {
                float k = i / 5f;
                _cable.SetPosition(i, Vector3.Lerp(a, b, k) + Vector3.down * Mathf.Sin(k * Mathf.PI) * sag);
            }
        }
        private Transform _hand;
        private bool _handLooked;

        private Transform Hand()
        {
            if (_handLooked) return _hand;
            _handLooked = true;
            if (Visual == null) return null;
            foreach (Transform t in Visual.GetComponentsInChildren<Transform>(true))
            {
                string n = t.name.ToLowerInvariant().Replace(" ", "");
                if (n.Contains("righthand") || n.Contains("hand_r") || n.Contains("hand.r") || n.Contains("handr") || n.Contains("r_hand") || n.Contains("rhand") ||
                    n.Contains("кисть_r") || n.Contains("рука_r") || (n.Contains("hand") && n.Contains("right"))) { _hand = t; break; }
            }
            return _hand;
        }

        private void RefreshTool()
        {
            if (_toolGo != null) Destroy(_toolGo);
            _toolGo = null;
            CCTool t = Tool;
            if (t == CCTool.None) return;
            Transform hand = Hand();
            Transform parent = hand != null ? hand : transform;
            _toolGo = CCToolKit.Make(t, parent, out Vector3 hp, out Quaternion hr);
            if (_toolGo == null) return;
            if (hand != null) { _toolGo.transform.localPosition = parent.InverseTransformVector(hp); _toolGo.transform.rotation = transform.rotation * hr; }
            else { _toolGo.transform.localPosition = new Vector3(0.22f, _height * 0.5f, 0.22f); _toolGo.transform.localRotation = Quaternion.Euler(70f, 0f, 0f) * hr; }
            _toolGo.SetActive(Cargo == CCCargo.None);
        }

        private void RefreshToolDown()
        {
            if (_toolDownGo != null) Destroy(_toolDownGo);
            _toolDownGo = null;
            CCTool t = ToolLying;
            if (t == CCTool.None) return;
            _toolDownGo = CCToolKit.Make(t, null, out _, out _);
            if (_toolDownGo == null) return;
            _toolDownGo.transform.position = _toolDownAt.Value + Vector3.up * 0.03f;
            _toolDownGo.transform.rotation = Quaternion.Euler(90f, transform.eulerAngles.y + 60f, 0f);
        }

        private void RefreshProp()
        {
            if (_toolGo != null) _toolGo.SetActive(Cargo == CCCargo.None);
            if (_boxGo != null && !_boxDown.Value) _boxGo.SetActive(Cargo == CCCargo.None);
            if (_prop != null) Destroy(_prop);
            _prop = null;
            CCCargo c = Cargo;
            if (c == CCCargo.None) return;
            _prop = CCCrew.MakeProp(c, transform, "Груз");
            CCCrew.HoldWay way = CCCrew.Hold(c);
            if (_pair.Value)                                             // вдвоём: на уровне груди, тянется назад к помощнику (держат за концы)
                _prop.transform.localPosition = new Vector3(0f, (c == CCCargo.Pole ? _height * 0.85f : _height * 0.6f), -CCCrew.PairGap(c) * 0.5f);
            else if (way == CCCrew.HoldWay.Side)                         // v150: ведро / мешок — в лапе сбоку
                _prop.transform.localPosition = new Vector3(0.32f, _height * 0.28f, 0.08f);
            else if (way == CCCrew.HoldWay.Chest)                        // v150: чертёж, ящик, катушка — перед грудью
                _prop.transform.localPosition = new Vector3(0f, _height * 0.6f, 0.32f);
            else                                                         // один: над головой
                _prop.transform.localPosition = new Vector3(0f, _height + CCCrew.PropSize(c).y * 0.5f + 0.05f, 0.05f);
            if (c == CCCargo.Glass && !_pair.Value && !CCPartProps.Has(c)) _prop.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        }

        /// <summary>Материал кота (из поля «Cat Material» у прораба): на все рендеры модели, кроме каски и груза.</summary>
        public void ApplySkin(Material m)
        {
            if (m == null) return;
            Transform root = Visual != null ? Visual : transform;
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (_hat != null && r.gameObject == _hat) continue;
                if (_prop != null && r.transform.IsChildOf(_prop.transform)) continue;
                if (r.name == "Каска бригады") continue;
                Material[] arr = r.sharedMaterials;
                if (arr.Length == 0) arr = new Material[1];
                bool diff = false;
                for (int i = 0; i < arr.Length; i++) if (arr[i] != m) { arr[i] = m; diff = true; }
                if (diff) r.sharedMaterials = arr;
            }
        }

        private void RefreshHat()
        {
            if (!BrigadeHat)
            {
                if (_hat != null) { Destroy(_hat); _hat = null; }
                return;
            }
            if (_hat == null)
            {
                _hat = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                _hat.name = "Каска бригады";
                Destroy(_hat.GetComponent<Collider>());
                _hat.transform.SetParent(Visual != null ? Visual : transform, true);
                _hat.transform.position = transform.position + Vector3.up * (_height + 0.02f);
                _hat.transform.localScale = Vector3.one;
                Vector3 ls = _hat.transform.lossyScale;
                _hat.transform.localScale = new Vector3(0.36f / Mathf.Max(1e-3f, ls.x), 0.16f / Mathf.Max(1e-3f, ls.y), 0.4f / Mathf.Max(1e-3f, ls.z));
            }
            var r = _hat.GetComponent<Renderer>();
            Color col = BrigadeColors[_brigade.Value % BrigadeColors.Length];
            var m = new Material(r.sharedMaterial) { color = col };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", col);
            r.sharedMaterial = m;
        }

#if UNITY_EDITOR
        /// <summary>v122: в окне Scene (хост) — куда кот идёт: зелёная — дошёл, жёлтая — идёт, красная — не может дойти; голубая — по воздуху/балке/верёвке.</summary>
        private void OnDrawGizmos()
        {
            if (!Application.isPlaying || !IsServerInitialized) return;
            Vector3 p = transform.position + Vector3.up * 0.1f;
            Gizmos.color = _lost ? Color.red : _moving ? Color.yellow : new Color(0.3f, 1f, 0.3f);
            if (_moving || _lost) Gizmos.DrawLine(p, _goal + Vector3.up * 0.1f);
            Gizmos.DrawWireSphere(_goal + Vector3.up * 0.1f, 0.15f);
            if (_hasLeg && _leg.Kind != LegKind.Path) { Gizmos.color = new Color(0.3f, 0.8f, 1f); Gizmos.DrawLine(p, _leg.To); }
            if (_agent != null && _agent.enabled && _agent.hasPath)
            {
                Gizmos.color = new Color(1f, 0.85f, 0.2f, 0.6f);
                Vector3[] cs = _agent.path.corners;
                for (int i = 1; i < cs.Length; i++) Gizmos.DrawLine(cs[i - 1] + Vector3.up * 0.05f, cs[i] + Vector3.up * 0.05f);
            }
        }
#endif

        public override void OnStopNetwork()
        {
            if (_prop != null) Destroy(_prop);
            if (_toolDownGo != null) Destroy(_toolDownGo);
            if (_boxGo != null && _boxDown.Value) Destroy(_boxGo);
            if (_cable != null) Destroy(_cable.gameObject);
            if (_ropeLine != null) Destroy(_ropeLine.gameObject);
            base.OnStopNetwork();
        }
    }
}
