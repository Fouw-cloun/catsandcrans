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
        public bool Moving => _moving;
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
        /// <summary>Точка на навмеше, с которой кот сходил на балку/лестницу (для безопасного возврата).</summary>
        public Vector3 ClimbBase => _climbBase;

        private float _walkFactor = 1f;

        private void Awake()
        {
            _agent = GetComponent<NavMeshAgent>();
            _agent.enabled = false;
            _path = new NavMeshPath();
            _phase = UnityEngine.Random.Range(0f, 25f);                                       // v160: чтобы коты не качались синхронно как метрономы
            if (Visual == null)
                foreach (Transform t in transform) if (t.GetComponentInChildren<Renderer>() != null) { Visual = t; break; }
            if (Anim == null && Visual != null) Anim = Visual.GetComponentInChildren<Animator>();
            if (Anim != null) Anim.applyRootMotion = false;
            if (Visual != null) { _visualHome = Visual.localPosition; _visualRot = Visual.localRotation; _visualScale = Visual.localScale; }
            MeasureHeight();
            CacheRigBones();
            // v106/v165: капсула плотно по телу (коты между собой игнорируют физ. коллизии, чтобы не прыгать друг на друга и не толкаться!)
            _col = GetComponent<CapsuleCollider>();
            if (_col == null) _col = gameObject.AddComponent<CapsuleCollider>();
            _col.direction = 1;
            _col.radius = Mathf.Min(BodyRadius, 0.22f);
            _col.height = Mathf.Max(0.95f, _height);
            _col.center = Vector3.up * _col.height * 0.5f;
            _body = GetComponent<Rigidbody>();
            if (_body == null) _body = gameObject.AddComponent<Rigidbody>();
            _body.isKinematic = true; _body.useGravity = false; _body.interpolation = RigidbodyInterpolation.None;
            if (!s_allCats.Contains(this)) s_allCats.Add(this);
            IgnoreOtherCats();
            _jumpy = (Mathf.Abs(name.GetHashCode()) % 100) / 100f;
        }

        private static readonly List<CCCrewCat> s_allCats = new List<CCCrewCat>();

        private void OnDestroy() { s_allCats.Remove(this); }

        private void IgnoreOtherCats()
        {
            if (_col == null) return;
            for (int i = s_allCats.Count - 1; i >= 0; i--)
            {
                CCCrewCat o = s_allCats[i];
                if (o == null) { s_allCats.RemoveAt(i); continue; }
                if (o == this || o._col == null) continue;
                Physics.IgnoreCollision(_col, o._col, true);
            }
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            _walkFactor = UnityEngine.Random.Range(0.86f, 1.15f);                                // v160: разный темп шага, чтобы не ходили строем
            _agent.speed = WalkSpeed * _walkFactor;
            _agent.angularSpeed = 540f;
            _agent.acceleration = 14f;
            _agent.stoppingDistance = 0.15f;
            _agent.autoBraking = true;
            _agent.obstacleAvoidanceType = ObstacleAvoidanceType.MedQualityObstacleAvoidance;     // v166: плавное огибание друг друга без резких толчков
            _agent.avoidancePriority = 30 + Mathf.Abs(name.GetHashCode()) % 40;
            _agent.radius = 0.30f;                                                               // v166: золотая середина — не слипаются и не выталкивают с края
            _climbBase = transform.position;
            _everMesh = TryEnterMesh(transform.position, 3f);
            if (!s_cats.Contains(this)) s_cats.Add(this);
            IgnoreOtherCats();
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

        private static readonly float[] s_sideSigns = { 1f, -1f };
        private static readonly float[] s_sideRadii = { 1.4f, 0.9f, 2f };
        private static readonly float[] s_baseRadii = { 2f, 5f, 10f, 20f, 40f };
        private readonly RaycastHit[] _glideHits = new RaycastHit[8];
        private float _steerAt;

        /// <summary>Отойти в сторону от линии движения (dir) на ~1.4 м и, если шёл куда-то, потом снова идти туда.</summary>
        public bool ServerSideStep(Vector3 dir)
        {
            if (!IsServerInitialized || !_agent.enabled || !_agent.isOnNavMesh || _hold || _leader != null || _attachT != null) return false;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.01f) dir = transform.forward;
            dir.Normalize();
            Vector3 perp = Vector3.Cross(Vector3.up, dir);
            Vector3 me = transform.position;
            for (int si = 0; si < s_sideSigns.Length; si++)
            {
                float side = s_sideSigns[si];
                for (int ri = 0; ri < s_sideRadii.Length; ri++)
                {
                    float r = s_sideRadii[ri];
                    Vector3 w = me + perp * side * r - dir * 0.3f;
                    if (!NavMesh.SamplePosition(w, out NavMeshHit h, 0.5f, NavMesh.AllAreas) || Mathf.Abs(h.position.y - me.y) > 0.4f) continue;
                    if (!_agent.CalculatePath(h.position, _path) || _path.status != NavMeshPathStatus.PathComplete) continue;
                    Vector3 goal = _goal; bool was = _moving;
                    _legs.Clear(); _hasLeg = false; _lost = false; _moving = true; _stuckT = 0f;
                    _legs.Enqueue(new Leg { Kind = LegKind.Path, To = h.position });
                    if (was && (goal - h.position).sqrMagnitude > 0.25f) _legs.Enqueue(new Leg { Kind = LegKind.Resume, To = goal });
                    _yieldAt = Time.time + 2.5f;
                    return true;
                }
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

        /// <summary>Сервер (v113/v170): залезть наверх у основания (стремянка стоит там). diagonal=true — прямо по наклонной разложенной лестнице.</summary>
        public void ServerClimbTo(Vector3 top, Vector3 basePoint, bool diagonal = false)
        {
            if (!IsServerInitialized) return;
            _hold = true; _stepIn = false;
            _leader = null; _attachT = null; _beamBack = null;
            if (_rope.Value) _rope.Value = false;
            _goal = top; _legs.Clear(); _hasLeg = false; _lost = false; _moving = true; _stuckT = 0f; _stuckTries = 0;
            if (diagonal)
            {
                Vector3 climbStart = new Vector3(basePoint.x, transform.position.y, basePoint.z);
                if ((transform.position - climbStart).sqrMagnitude > 0.09f)
                    _legs.Enqueue(new Leg { Kind = LegKind.Glide, To = climbStart });
                _legs.Enqueue(new Leg { Kind = LegKind.Climb, To = top });
                _climbBase = basePoint;
                return;
            }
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
        private Vector3 _beamEntry, _beamSlabEdge;
        private bool _hasBeamRoute;

        /// <summary>v138/v166: спуститься с края плиты строго НА ОСЬ стальной балки и идти по ней (ноль полётов по диагонали над проёмом!).</summary>
        public void ServerDescendTo(Vector3 beamPoint)
        {
            if (!IsServerInitialized) return;
            _leader = null; _attachT = null; _beamBack = null;
            if (_rope.Value) _rope.Value = false;
            if (!_hold && !_offMesh) _climbBase = transform.position;
            _hold = true; _stepIn = true;
            _goal = beamPoint; _legs.Clear(); _hasLeg = false; _lost = false; _moving = true; _stuckT = 0f; _stuckTries = 0;

            Vector3 cur = transform.position;
            float dx = beamPoint.x - cur.x, dz = beamPoint.z - cur.z;
            float dist = Mathf.Sqrt(dx * dx + dz * dz);
            // v170: короткий спуск бочком с края плиты прямо на балку перед котом (до 2.95 м)
            if (dist <= 2.95f && cur.y > beamPoint.y + 0.15f && cur.y - beamPoint.y < 1.35f)
            {
                Vector3 dir = dist > 0.05f ? new Vector3(dx / dist, 0f, dz / dist) : transform.forward;
                Vector3 lip = beamPoint - dir * Mathf.Min(0.45f, dist * 0.4f);
                lip.y = cur.y;
                _beamSlabEdge = cur;
                _beamEntry = beamPoint;
                _hasBeamRoute = true;
                if ((lip - cur).sqrMagnitude > 0.04f)
                    _legs.Enqueue(new Leg { Kind = LegKind.Glide, To = lip });
                _legs.Enqueue(new Leg { Kind = LegKind.Climb, To = beamPoint });
                return;
            }
            if (dist <= 1.25f)
            {
                _beamSlabEdge = cur;
                _beamEntry = beamPoint;
                _hasBeamRoute = true;
                _legs.Enqueue(new Leg { Kind = LegKind.Glide, To = new Vector3(beamPoint.x, cur.y, beamPoint.z) });
                _legs.Enqueue(new Leg { Kind = LegKind.Climb, To = beamPoint });
                return;
            }

            // выравниваемся по оси стальной балки ЕЩЁ НА ПЛИТЕ, потом спускаемся строго на балку и идём ровно по её центру!
            bool alongZ = Mathf.Abs(dz) >= Mathf.Abs(dx);
            Vector3 slabEdge = alongZ
                ? new Vector3(beamPoint.x, cur.y, cur.z)
                : new Vector3(cur.x, cur.y, beamPoint.z);
            if (NavMesh.SamplePosition(slabEdge, out NavMeshHit sh, 1.2f, NavMesh.AllAreas) && Mathf.Abs(sh.position.y - cur.y) < 0.45f)
                slabEdge = new Vector3(alongZ ? beamPoint.x : sh.position.x, cur.y, alongZ ? sh.position.z : beamPoint.z);
            else
                slabEdge = cur;

            float stepOut = 0.65f;
            Vector3 entry = alongZ
                ? new Vector3(beamPoint.x, beamPoint.y, slabEdge.z + Mathf.Sign(dz) * Mathf.Min(stepOut, Mathf.Abs(dz)))
                : new Vector3(slabEdge.x + Mathf.Sign(dx) * Mathf.Min(stepOut, Mathf.Abs(dx)), beamPoint.y, beamPoint.z);

            // v169: если точка спуска попадает прямо в торчащий вертикальный пенёк колонны (коллайдер на уровне груди кота) — сдвигаемся чуть дальше по балке от колонны!
            if (Physics.CheckSphere(new Vector3(entry.x, cur.y + 0.25f, entry.z), 0.34f, ~0, QueryTriggerInteraction.Ignore))
            {
                float extra = 1.35f;
                entry = alongZ
                    ? new Vector3(beamPoint.x, beamPoint.y, slabEdge.z + Mathf.Sign(dz) * Mathf.Min(extra, Mathf.Abs(dz)))
                    : new Vector3(slabEdge.x + Mathf.Sign(dx) * Mathf.Min(extra, Mathf.Abs(dx)), beamPoint.y, beamPoint.z);
            }

            _beamSlabEdge = slabEdge;
            _beamEntry = entry;
            _hasBeamRoute = true;

            if ((slabEdge - cur).sqrMagnitude > 0.04f)
                _legs.Enqueue(new Leg { Kind = LegKind.Glide, To = slabEdge });
            _legs.Enqueue(new Leg { Kind = LegKind.Glide, To = new Vector3(entry.x, cur.y, entry.z) });
            _legs.Enqueue(new Leg { Kind = LegKind.Climb, To = entry });
            if ((beamPoint - entry).sqrMagnitude > 0.04f)
                _legs.Enqueue(new Leg { Kind = LegKind.Beam, To = beamPoint });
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

        /// <summary>v138/v166: есть ли другой кот ближе r к точке (либо уже идёт прямо в неё — чтобы двое не вставали в одну точку!).</summary>
        public static bool AnyNear(Vector3 p, float r, CCCrewCat except)
        {
            float r2 = r * r;
            foreach (CCCrewCat o in s_cats)
            {
                if (o == null || o == except) continue;
                Vector3 d = o.transform.position - p;
                if (Mathf.Abs(d.y) <= 0.8f) { d.y = 0f; if (d.sqrMagnitude < r2) return true; }
                if (o._moving)
                {
                    Vector3 g = o._goal - p;
                    if (Mathf.Abs(g.y) <= 0.8f) { g.y = 0f; if (g.sqrMagnitude < r2 * 0.85f) return true; }
                }
            }
            return false;
        }

        private float _sepAt, _pauseUntil;
        private const float MinGap = 0.75f;                     // v138: ближе стоять нельзя — кто-то отойдёт

        private bool IYield(CCCrewCat o) =>
            o._hold || YieldRank > o.YieldRank || (YieldRank == o.YieldRank && GetInstanceID() < o.GetInstanceID());

        private static bool IsLooseActivity(CCCrewActivity a) =>
            a == CCCrewActivity.Idle || a == CCCrewActivity.Rest || a == CCCrewActivity.Smoke ||
            a == CCCrewActivity.WaitPartner || a == CCCrewActivity.Lost || a == CCCrewActivity.Talk;

        /// <summary>v138/v165: мягко разводим только реально слипшихся стоящих котов (< 0.46 м), без дёргания и пинков.</summary>
        private void Separate()
        {
            if (_hold || _offMesh || !_agent.enabled || !_agent.isOnNavMesh || _leader != null || _attachT != null || _rx != Rx.None) return;
            bool loose = IsLooseActivity(Activity);
            float gap = loose ? 0.56f : 0.38f;
            Vector3 me = transform.position;
            foreach (CCCrewCat o in s_cats)
            {
                if (o == null || o == this) continue;
                Vector3 d = me - o.transform.position;
                if (Mathf.Abs(d.y) > 0.7f) continue;
                d.y = 0f;
                if (d.sqrMagnitude > gap * gap || !IYield(o)) continue;
                if (d.sqrMagnitude < 0.0004f) d = transform.right;
                float step = loose ? 0.72f : 0.48f;
                Vector3 w = me + d.normalized * step;
                if (!NavMesh.SamplePosition(w, out NavMeshHit h, 0.5f, NavMesh.AllAreas) || Mathf.Abs(h.position.y - me.y) > 0.4f)
                {
                    w = me + Vector3.Cross(Vector3.up, d.normalized) * step;
                    if (!NavMesh.SamplePosition(w, out h, 0.5f, NavMesh.AllAreas) || Mathf.Abs(h.position.y - me.y) > 0.4f) return;
                }
                if (!_agent.CalculatePath(h.position, _path) || _path.status != NavMeshPathStatus.PathComplete) return;
                _legs.Clear(); _hasLeg = false; _lost = false; _moving = true; _stuckT = 0f;
                _legs.Enqueue(new Leg { Kind = LegKind.Path, To = h.position });
                return;
            }
        }

        private float _bumpCd, _tumbleCd;

        /// <summary>v170: твёрдое личное пространство (коты НЕ проходят сквозь друг друга!), лёгкие столкновения-толчки и редкие смешные падения с подъёмом!</summary>
        private void ResolveCatCollisions(float dt)
        {
            if (_offMesh || _hold || !_agent.enabled || !_agent.isOnNavMesh || _leader != null || _attachT != null || _rx != Rx.None) return;
            Vector3 me = transform.position;
            Vector3 myVel = _agent.velocity; myVel.y = 0f;
            float now = Time.time;
            const float hardGap = 0.56f;
            const float bumpGap = 0.60f;
            Vector3 totalPush = Vector3.zero;

            for (int i = 0; i < s_cats.Count; i++)
            {
                CCCrewCat o = s_cats[i];
                if (o == null || o == this || o._attachT != null || o._rx == Rx.Knocked || o._rx == Rx.GetUp) continue;
                Vector3 d = me - o.transform.position;
                if (Mathf.Abs(d.y) > 0.7f) continue;
                d.y = 0f;
                float dist = d.magnitude;
                if (dist >= bumpGap) continue;

                Vector3 away = dist > 0.005f ? (d / dist) : (GetInstanceID() > o.GetInstanceID() ? transform.right : -transform.right);

                // 1) жёсткое расталкивание при перекрытии (< 0.56 м), чтобы никогда не проходить сквозь друг друга!
                if (dist < hardGap)
                {
                    float overlap = hardGap - dist;
                    float share = (o._offMesh || o._hold) ? 1f : 0.55f;
                    totalPush += away * (overlap * share);
                }

                // 2) реакция на столкновение на ходу (обрабатываем один раз на пару: только у кота с меньшим InstanceID)
                if (GetInstanceID() < o.GetInstanceID() && now >= _bumpCd && now >= o._bumpCd)
                {
                    Vector3 oVel = (o._agent != null && o._agent.enabled && o._agent.isOnNavMesh) ? o._agent.velocity : Vector3.zero;
                    oVel.y = 0f;
                    float closing = Vector3.Dot(oVel - myVel, away);
                    float maxSpd = Mathf.Max(myVel.magnitude, oVel.magnitude);
                    if (closing > 1.05f || (dist < 0.44f && maxSpd > 1.25f))
                    {
                        bool canTumbleMe = Activity != CCCrewActivity.LadderCarry && _leader == null && now >= _tumbleCd && now >= _immuneUntil;
                        bool canTumbleO = o.Activity != CCCrewActivity.LadderCarry && o._leader == null && !o._offMesh && !o._hold && now >= o._tumbleCd && now >= o._immuneUntil;
                        bool hardBump = closing > 1.25f && (canTumbleMe || canTumbleO) && UnityEngine.Random.value < 0.07f;
                        if (hardBump)
                        {
                            // очень редкое столкновение лбами: мягко отшатывается и приседает на пол (без сальто!), затем встаёт и продолжает работу
                            CCCrewCat victim = (canTumbleMe && (!canTumbleO || IYield(o))) ? this : o;
                            CCCrewCat other = victim == this ? o : this;
                            Vector3 fallDir = victim == this ? away : -away;
                            victim.StartCatBumpTumble(fallDir);
                            other._bumpCd = now + 2.8f;
                            other._pauseUntil = Mathf.Max(other._pauseUntil, now + 0.30f);
                            if (other._agent != null && other._agent.enabled && other._agent.isOnNavMesh) other._agent.isStopped = true;
                            other.Status = "ой, осторожнее!";
                            return;
                        }
                        else
                        {
                            // обычное расхождение плечами: плавно разошлись без толчков и падений
                            _bumpCd = now + 2.0f;
                            o._bumpCd = now + 2.0f;
                            ApplyNavNudge(away * 0.16f);
                            if (!o._offMesh && !o._hold && o._agent != null && o._agent.enabled && o._agent.isOnNavMesh)
                                o.ApplyNavNudge(-away * 0.16f);
                            CCCrewCat yielder = IYield(o) ? this : o;
                            yielder._pauseUntil = Mathf.Max(yielder._pauseUntil, now + 0.22f);
                            if (yielder._agent != null && yielder._agent.enabled && yielder._agent.isOnNavMesh) yielder._agent.isStopped = true;
                        }
                    }
                }
            }

            if (totalPush.sqrMagnitude > 1e-5f)
            {
                Vector3 step = Vector3.ClampMagnitude(totalPush, 0.35f);
                ApplyNavNudge(step);
            }
        }

        private void ApplyNavNudge(Vector3 delta)
        {
            if (!_agent.enabled || !_agent.isOnNavMesh) return;
            Vector3 cand = transform.position + delta;
            if (NavMesh.SamplePosition(cand, out NavMeshHit nh, 0.35f, NavMesh.AllAreas) && Mathf.Abs(nh.position.y - transform.position.y) < 0.35f)
                _agent.Move(nh.position - transform.position);
        }

        /// <summary>v174: редкое мягкое падение при столкновении лбами — короткий приземлённый откат на пол (без сальто!), подъём и возврат к работе.</summary>
        private void StartCatBumpTumble(Vector3 awayDir)
        {
            SaveForReflex();
            if (_leader != null) { _climbBase = _leader._climbBase; _leader = null; }
            Vector3 pos = transform.position;
            awayDir.y = 0f;
            if (awayDir.sqrMagnitude < 0.01f) awayDir = -transform.forward;
            awayDir.Normalize();
            float hopDist = UnityEngine.Random.Range(0.50f, 0.78f);
            Vector3 land = pos;
            if (NavMesh.SamplePosition(pos + awayDir * hopDist, out NavMeshHit nh, 1.0f, NavMesh.AllAreas) && Mathf.Abs(nh.position.y - pos.y) <= 0.45f)
                land = nh.position;
            else if (NavMesh.SamplePosition(pos + awayDir * 0.35f, out nh, 0.9f, NavMesh.AllAreas) && Mathf.Abs(nh.position.y - pos.y) <= 0.45f)
                land = nh.position;

            float T = 0.32f;
            _rxVel = (land - pos) / T;
            _rxVel.y = 1.45f; // совсем низкий подскок (~0.12 м), без подброса в воздух
            _rxLand = land; _rxStart = Time.time; _rxUntil = Time.time + T;
            _rx = Rx.Knocked;
            if (_agent.enabled) { if (_agent.isOnNavMesh) _agent.ResetPath(); _agent.baseOffset = 0f; _agent.enabled = false; }
            _legs.Clear(); _hasLeg = false; _moving = false;
            _offMesh = true;
            _activity.Value = (byte)CCCrewActivity.Knocked;
            _immuneUntil = Time.time + T + 2.4f;
            _bumpCd = Time.time + 4.0f;
            _tumbleCd = Time.time + 26f;
            Status = "ой, столкнулись!";
        }

        /// <summary>v174: вежливо попросить всех котов в радиусе от опасной точки (крюк/строповка/груз) плавно отступить в сторону.</summary>
        public static void ServerClearArea(Vector3 center, float radius, CCCrewCat ignoreA = null, CCCrewCat ignoreB = null)
        {
            float r2 = radius * radius;
            for (int i = 0; i < s_cats.Count; i++)
            {
                CCCrewCat c = s_cats[i];
                if (c == null || c == ignoreA || c == ignoreB) continue;
                if (!c.IsServerInitialized || c.Attached || c.Busy || c.Climbing || c.OnBeam || c.OnRope || c._hold || c._leader != null) continue;
                if (!c._agent.enabled || !c._agent.isOnNavMesh) continue;
                Vector3 d = c.transform.position - center;
                if (Mathf.Abs(d.y) > 1.6f) continue;
                d.y = 0f;
                if (d.sqrMagnitude >= r2) continue;
                Vector3 away = d.sqrMagnitude > 0.01f ? d.normalized : c.transform.right;
                float wantDist = radius + 0.9f;
                Vector3 dst = center + away * wantDist;
                if (!NavMesh.SamplePosition(dst, out NavMeshHit nh, 1.5f, NavMesh.AllAreas) || Mathf.Abs(nh.position.y - c.transform.position.y) > 0.6f)
                {
                    Vector3 perp = new Vector3(-away.z, 0f, away.x);
                    if (!NavMesh.SamplePosition(c.transform.position + perp * 2.0f, out nh, 1.5f, NavMesh.AllAreas)) continue;
                }
                c.SaveForReflex();
                c._rx = Rx.Dodge;
                c._rxUntil = Time.time + 2.0f;
                c._agent.speed = c.RunSpeed * 0.92f;
                c._agent.acceleration = 28f;
                c._agent.isStopped = false;
                c._agent.SetDestination(nh.position);
                c._activity.Value = (byte)CCCrewActivity.Flee;
                c._immuneUntil = Time.time + 2.5f;
                c.Status = "отходит от крюка";
            }
        }

        /// <summary>v166: плавное мягкое расхождение прямо на ходу (без обрыва пути и без пинков!), чтобы коты не застревали друг в друге.</summary>
        private void SoftPushApart(float dt)
        {
            ResolveCatCollisions(dt);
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
            if (NavMesh.SamplePosition(goal, out NavMeshHit h, 0.8f, NavMesh.AllAreas) ||
                NavMesh.SamplePosition(goal, out h, 2.2f, NavMesh.AllAreas))
                tgt = h.position;
            if (!_agent.CalculatePath(tgt, _path) || _path.corners.Length == 0 || _path.status == NavMeshPathStatus.PathInvalid)
            {
                _lost = true; _moving = false; Status = "не может дойти"; return;
            }
            if (_path.status != NavMeshPathStatus.PathComplete)
            {
                Vector3 last = _path.corners[_path.corners.Length - 1];
                Vector3 gap = last - tgt; gap.y = 0f;
                // v158: если до цели дальше 2.5 м, не делаем вид что «дошли» и не работаем в воздухе
                if (gap.sqrMagnitude > 2.5f * 2.5f)
                {
                    _lost = true; _moving = false; Status = "не может дойти"; return;
                }
                tgt = last;
            }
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
        private float _stuckT, _kickCd, _cableTripCd; private int _stuckTries;

        /// <summary>v177: забавный «пинок» ногой, чтобы оттолкнуть мешающую банку с бетоном (макс. ~16-35 кг) или мелкий предмет и пройти дальше.</summary>
        private void PerformPropKick(Rigidbody propRb, float propMass, Vector3 moveDir)
        {
            if (propRb == null || propRb.isKinematic) return;
            _kickCd = Time.time + 2.2f;
            CCCrewHazards.MarkNudged(propRb, 2.5f);
            Vector3 toProp = propRb.worldCenterOfMass - transform.position;
            toProp.y = 0f;
            Vector3 fwd = moveDir; fwd.y = 0f;
            Vector3 kickDir = toProp.sqrMagnitude > 0.01f ? toProp.normalized : (fwd.sqrMagnitude > 0.01f ? fwd.normalized : transform.forward);
            // слегка толкаем ещё и вбок от траектории, чтобы банка не катилась прямо перед котом дальше!
            Vector3 side = new Vector3(-kickDir.z, 0f, kickDir.x) * (UnityEngine.Random.value < 0.5f ? 1f : -1f);
            Vector3 impulseDir = (kickDir * 0.72f + side * 0.68f).normalized;
            FaceTo(propRb.worldCenterOfMass);

            // тяжёлую банку с бетоном (~16 кг) просто сдвигаем в сторону (~0.8 м), а мелочь (<= 5 кг) отпинываем чуть бодрее
            float speedGain = propMass >= 10f ? 2.35f : 3.4f;
            float liftGain = propMass >= 10f ? 0.65f : 1.45f;
            propRb.AddForce((impulseDir * speedGain + Vector3.up * liftGain) * propRb.mass, ForceMode.Impulse);
            propRb.AddTorque(new Vector3(side.z, 0.35f, -side.x) * (propMass >= 10f ? 4f : 2.5f), ForceMode.Impulse);
            Status = propMass >= 10f ? "отпихивает банку ногой!" : "отпинывает мелочь с дороги!";
            if (_agent.enabled && _agent.isOnNavMesh && _hasLeg && _leg.Kind == LegKind.Path)
                _agent.SetDestination(_leg.To);
        }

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
                    // v166: с балки СНАЧАЛА возвращаемся ПЕШКОМ ПО БАЛКЕ до края плиты (_beamEntry), и только там залезаем наверх на плиту (ноль полётов над проёмом!)
                    if (_hasBeamRoute)
                    {
                        Vector3 entry = new Vector3(_beamEntry.x, p.y, _beamEntry.z);
                        if ((entry - p).sqrMagnitude > 0.04f)
                            _legs.Enqueue(new Leg { Kind = LegKind.Beam, To = entry });
                        _legs.Enqueue(new Leg { Kind = LegKind.Climb, To = new Vector3(entry.x, _climbBase.y, entry.z) });
                        _legs.Enqueue(new Leg { Kind = LegKind.Glide, To = _beamSlabEdge });
                        _hasBeamRoute = false;
                    }
                    else
                    {
                        Vector3 backDir = new Vector3(_climbBase.x - p.x, 0f, _climbBase.z - p.z);
                        Vector3 edgeBelow = backDir.sqrMagnitude > 0.49f
                            ? new Vector3(_climbBase.x - backDir.normalized.x * 0.55f, p.y, _climbBase.z - backDir.normalized.z * 0.55f)
                            : new Vector3(p.x, p.y, p.z);
                        if ((edgeBelow - p).sqrMagnitude > 0.04f)
                            _legs.Enqueue(new Leg { Kind = LegKind.Beam, To = edgeBelow });
                        _legs.Enqueue(new Leg { Kind = LegKind.Climb, To = new Vector3(edgeBelow.x, _climbBase.y, edgeBelow.z) });
                        _legs.Enqueue(new Leg { Kind = LegKind.Glide, To = _climbBase });
                    }
                }
                else
                {
                    if (p.y > _climbBase.y + 0.35f)
                    {
                        // v170: спуск прямо по наклонной лестнице к её основанию (без горизонтального полёта по воздуху!)
                        _legs.Enqueue(new Leg { Kind = LegKind.Climb, To = _climbBase });
                    }
                    else
                    {
                        _legs.Enqueue(new Leg { Kind = LegKind.Glide, To = new Vector3(_climbBase.x, p.y, _climbBase.z) });
                        if (Mathf.Abs(_climbBase.y - p.y) > 0.3f) _legs.Enqueue(new Leg { Kind = LegKind.Climb, To = _climbBase });
                    }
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
            for (int pIdx = 0; pIdx < 2; pIdx++)
            {
                Vector3 probe = pIdx == 0 ? goal : new Vector3(goal.x, transform.position.y, goal.z);
                for (int ri = 0; ri < s_baseRadii.Length; ri++)
                {
                    float r = s_baseRadii[ri];
                    if (!NavMesh.SamplePosition(probe, out NavMeshHit h, r, NavMesh.AllAreas)) continue;
                    if (h.position.y > goal.y + 0.5f) continue;                 // не залезать сверху вниз на цель выше
                    if (h.position.y < Mathf.Min(goal.y, transform.position.y) - 1.0f) continue;   // v114: не спускаться на нижний этаж ради подъёма
                    if (_agent.CalculatePath(h.position, _path) && _path.status == NavMeshPathStatus.PathComplete)
                    { basePoint = h.position; return true; }
                }
            }
            return false;
        }

        private bool GlideClear(Vector3 from, Vector3 to)
        {
            Vector3 d = to - from;
            float dist = d.magnitude;
            if (dist < 0.05f) return true;
            Vector3 dir = d / dist;
            int n = Physics.SphereCastNonAlloc(from + Vector3.up * 0.45f, BodyRadius * 0.8f, dir, _glideHits, dist, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Collider col = _glideHits[i].collider;
                if (col == null || col.transform.IsChildOf(transform)) continue;
                if (col.GetComponentInParent<CCCrewCat>() != null) continue;
                return false;
            }
            return true;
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
                // v170: локальные координаты площадки (кот стоит ровно у пульта подъёмника даже при поворотах!)
                transform.position = _attachT.TransformPoint(_attachOff);
                Face(dt);
                return;
            }
            // v177: жёсткая страховка — кот (если не сидит в кабине/на балке) НИКОГДА не остаётся внутри габарита техники!
            if (Reflexes && !Climbing && !OnBeam && !OnRope && _attachT == null && _leader == null &&
                CCCrewHazards.PushOutOfVehicles(transform.position, BodyRadius, out Vector3 outsideVeh))
            {
                if (_agent.enabled && _agent.isOnNavMesh)
                {
                    _agent.Warp(outsideVeh);
                    if (_moving && _hasLeg && _leg.Kind == LegKind.Path) _agent.SetDestination(_leg.To);
                }
                else
                {
                    transform.position = outsideVeh;
                }
            }
            if (Reflexes && ReflexStep(dt)) return;
            if (_leader != null)
            {
                Vector3 want = _leader.transform.position + _leader.transform.rotation * _followOffset;
                // v173: напарник при переноске вдвоём держится на валидном навмеше и не лезет сквозь ящики/площадку доставки!
                if (NavMesh.SamplePosition(want, out NavMeshHit fh, 1.3f, NavMesh.AllAreas) && Mathf.Abs(fh.position.y - _leader.transform.position.y) < 0.6f)
                    want = fh.position;
                else
                    want = Vector3.Lerp(want, _leader.transform.position, 0.45f);
                Vector3 p = Vector3.MoveTowards(transform.position, want, Mathf.Max(WalkSpeed * 1.45f, Vector3.Distance(transform.position, want) * 6f) * dt);
                transform.SetPositionAndRotation(p, Quaternion.Slerp(transform.rotation, _leader.transform.rotation, 10f * dt));
                return;
            }
            if (!_moving)
            {
                Face(dt);
                ResolveCatCollisions(dt);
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
                    SoftPushApart(dt);
                    if (!_agent.enabled || !_agent.isOnNavMesh) return;
                    if (_pauseUntil > 0f)
                    {
                        if (Time.time < _pauseUntil) { _stuckT = 0f; _legDeadline += dt; break; }
                        _pauseUntil = 0f; _agent.isStopped = false;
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
                    else if (!_agent.pathPending && _agent.velocity.sqrMagnitude < 0.04f && _rx == Rx.None)
                    {
                        // v173/v177: анти-ловушка — если кот упёрся в банку бетона или мелкий предмет (<= 35 кг),
                        // слегка отпихивает его ногой и проходит дальше; если в технику/стену — обходит сбоку!
                        _stuckT += dt;
                        if (_stuckT > 0.45f && Time.time >= _kickCd)
                        {
                            Vector3 fwdKick = _leg.To - transform.position;
                            if (CCCrewHazards.FindKickableProp(transform.position, fwdKick, BodyRadius, out Rigidbody propRb, out float propMass))
                            {
                                PerformPropKick(propRb, propMass, fwdKick);
                                _stuckT = 0f;
                                break;
                            }
                        }
                        if (_stuckT > 0.9f && TryYield()) { _stuckT = 0f; break; }
                        if (_stuckT > 1.35f)
                        {
                            _stuckT = 0f; _stuckTries++;
                            Vector3 to = _leg.To;
                            if (_stuckTries == 1)
                            {
                                Vector3 fwd = to - transform.position;
                                if (CCCrewHazards.BlockedAhead(transform.position, fwd, 2.4f, BodyRadius + 0.1f, out _, out Vector3 steer) && ServerSideStep(steer))
                                    break;
                                if (ServerSideStep(Vector3.Cross(Vector3.up, fwd.sqrMagnitude > 0.01f ? fwd.normalized : transform.forward)))
                                    break;
                                _agent.ResetPath(); _agent.SetDestination(to);
                            }
                            else if (_stuckTries == 2)
                            {
                                // пробуем обход в противоположную сторону
                                Vector3 fwd = to - transform.position;
                                if (ServerSideStep(-Vector3.Cross(Vector3.up, fwd.sqrMagnitude > 0.01f ? fwd.normalized : transform.forward)))
                                    break;
                                _agent.ResetPath(); _agent.SetDestination(to);
                            }
                            else if (Vector3.Distance(transform.position, to) < 1.6f && Mathf.Abs(to.y - transform.position.y) < 0.3f &&
                                     NavMesh.SamplePosition(to, out _, 0.4f, NavMesh.AllAreas) && GlideClear(transform.position, to))
                            {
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
                    Vector3 curP = transform.position;
                    Vector3 p = Vector3.MoveTowards(curP, _leg.To, sp * dt);
                    // v170: при коротком Glide/Beam не проскальзываем сквозь колонны и твёрдые детали — обтекаем по касательной!
                    if (_leg.Kind == LegKind.Glide && !_stepIn)
                    {
                        Vector3 seg = p - curP;
                        float segLen = seg.magnitude;
                        if (segLen > 0.002f)
                        {
                            int nh = Physics.SphereCastNonAlloc(curP + Vector3.up * 0.52f, 0.24f, seg / segLen, _glideHits, segLen + 0.14f, ~0, QueryTriggerInteraction.Ignore);
                            for (int hi = 0; hi < nh; hi++)
                            {
                                Collider col = _glideHits[hi].collider;
                                if (col == null || col.transform.IsChildOf(transform)) continue;
                                if (col.GetComponentInParent<CCCrewCat>() != null || col.GetComponentInParent<CCLiftGear>() != null) continue;
                                Vector3 nrm = _glideHits[hi].normal; nrm.y = 0f;
                                if (nrm.sqrMagnitude > 0.01f)
                                {
                                    Vector3 slide = Vector3.ProjectOnPlane(seg, nrm.normalized);
                                    p = curP + slide;
                                }
                                break;
                            }
                        }
                    }
                    Vector3 flat = Vector3.ProjectOnPlane(_leg.To - curP, Vector3.up);
                    if (_leg.Kind == LegKind.Climb) Face(dt);
                    else if (_leg.Kind != LegKind.Rope && flat.sqrMagnitude > 0.01f && !_rope.Value) transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(flat), 10f * dt);
                    transform.position = p;
                    bool glideBlocked = false;
                    if (_leg.Kind == LegKind.Glide && !_stepIn)
                    {
                        if ((p - curP).sqrMagnitude < 0.000004f) _stuckT += dt;
                        else _stuckT = 0f;
                        if (_stuckT > 0.75f || Time.time > _legDeadline) glideBlocked = true;
                    }
                    if ((p - _leg.To).sqrMagnitude < 0.0004f || glideBlocked)
                    {
                        _hasLeg = false;
                        _stuckT = 0f;
                        if (_leg.Kind == LegKind.Climb || _leg.Kind == LegKind.Rope) _activity.Value = _beforeClimb;
                        if (_leg.Kind == LegKind.Beam && (_legs.Count == 0 || _legs.Peek().Kind != LegKind.Beam)) _activity.Value = _beforeClimb;
                        if (_leg.RopeOff) _rope.Value = false;                           // поднялся и отстегнулся
                        // слез на землю / пришёл на готовую плиту — снова на навмеш (на балке и верёвке — нет: идём дальше)
                        if (_legs.Count == 0 || (_legs.Peek().Kind != LegKind.Glide && _legs.Peek().Kind != LegKind.Beam && _legs.Peek().Kind != LegKind.Rope))
                            if (!_stepIn && NavMesh.SamplePosition(p, out NavMeshHit h, glideBlocked ? 1.5f : 0.35f, NavMesh.AllAreas)) { _agent.enabled = true; _agent.Warp(h.position); _offMesh = false; }   // v136: шагнул к детали — стоит там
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
                    _stuckT = 0f;
                    _legDeadline = Time.time + 5.5f + Vector3.Distance(transform.position, _leg.To) / Mathf.Max(0.4f, WalkSpeed) * 2.2f;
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

        /// <summary>Сервер (v158): напарник заметил едущую технику — ведущий уводит пару в сторону.</summary>
        public void ServerAlertThreat(CCCrewHazards.Hazard h, Vector3 away)
        {
            if (!IsServerInitialized || !Reflexes || h == null || Busy || Climbing || OnRope || OnBeam || _attachT != null) return;
            if (!_agent.enabled || !_agent.isOnNavMesh)
            {
                if (!TryEnterMesh(transform.position, 2.2f)) return;
            }
            StartDodge(h, away);
        }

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
                    bool threat = CCCrewHazards.Threat(transform.position, BodyRadius, 2.2f, out CCCrewHazards.Hazard th2, out Vector3 away2);
                    bool arrived = !_agent.pathPending && _agent.remainingDistance <= 0.45f;
                    if (!threat && arrived) { EndReflex(); return true; }
                    if (threat && arrived && th2 != null) StartDodge(th2, away2);           // всё ещё на пути — ещё отбежать
                }
                return true;
            }
            // v158: уворот работает и для несущих вдвоём, и для шагнувших к стыку (_stepIn) — везде, где кот на полу, а не на балке/верёвке
            bool canDodge = !Climbing && !OnRope && !OnBeam && _attachT == null;
            if (sense && canDodge && CCCrewHazards.Threat(transform.position, BodyRadius, 2.2f, out CCCrewHazards.Hazard th, out Vector3 away))
            {
                if (_leader != null)
                {
                    // если напарник в опасности — командуем ведущему увести пару целиком
                    if (!_leader.Busy) _leader.ServerAlertThreat(th, away);
                    else if (CCCrewHazards.OnPath(transform.position, th, BodyRadius + 0.4f, 0.8f))
                    {
                        StopFollow();
                        if (_agent.enabled && _agent.isOnNavMesh) { StartDodge(th, away); return true; }
                    }
                }
                else
                {
                    if (!onMesh && _stepIn)
                    {
                        if (TryEnterMesh(transform.position, 2.2f)) { _stepIn = false; _hold = false; onMesh = true; }
                    }
                    if (onMesh) { StartDodge(th, away); return true; }
                }
            }
            // v158: локальный объезд стоячей крупной техники/помех, не вырезанных в навмеше
            if (sense && onMesh && _rx == Rx.None && _moving && Time.time >= _steerAt && _agent.velocity.sqrMagnitude > 0.25f)
            {
                if (CCCrewHazards.BlockedAhead(transform.position, _agent.velocity, 1.8f, BodyRadius, out _, out Vector3 steer))
                {
                    _steerAt = Time.time + 1.8f;
                    ServerSideStep(steer);
                }
            }
            // v158: мелочь под лапами (картошка, куски еды) — кот на ходу слегка отталкивает её лапой в сторону
            if (HopItems && sense && onMesh && _rx == Rx.None && _moving && _agent.velocity.sqrMagnitude > 0.18f)
            {
                CCCrewHazards.Hazard tiny = CCCrewHazards.TinyUnderFoot(transform.position, _agent.velocity, BodyRadius);
                if (tiny != null) NudgeItem(tiny, _agent.velocity, false);

                // v180: физичные кабели электросети на полу — лапа реально сдвигает кабель, а изредка бегущий кот смешно спотыкается о провод!
                if (Time.time >= _cableTripCd && CatCooks.Power.CCGroundCable.TryTripWalker(transform.position, _agent.velocity, BodyRadius, out _))
                {
                    _cableTripCd = Time.time + 16f;
                    if (_agent.velocity.sqrMagnitude > 2.2f && UnityEngine.Random.value < 0.22f && Time.time >= _tumbleCd)
                    {
                        StartCatBumpTumble(_agent.velocity);
                        Status = "споткнулся о провод!";
                        return true;
                    }
                }
            }
            // v158: средние физические предметы (бидон, кастрюля, ящик) — комбинированно и рандомно перепрыгивает или обходит дугой
            if (HopItems && sense && onMesh && _rx == Rx.None && _moving && _agent.velocity.sqrMagnitude > 0.2f && Time.time > _rxSideNext)
            {
                CCCrewHazards.Hazard item = CCCrewHazards.SmallAhead(transform.position, _agent.velocity, 1.35f, BodyRadius);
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
            if (Mathf.Abs(hit.position.y - from.y) > 0.65f) return false;
            if (CCCrewHazards.OnPath(hit.position, h, BodyRadius + 0.55f, 2.2f)) return false;
            if (_agent.enabled && _agent.isOnNavMesh && (!_agent.CalculatePath(hit.position, _path) || _path.status != NavMeshPathStatus.PathComplete)) return false;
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
            float dist = h.Radius + BodyRadius + 2.2f;
            bool found =
                DodgePoint(pos + away * dist - vd * 0.7f, pos, h, out Vector3 target) ||
                DodgePoint(pos + away * dist * 1.5f, pos, h, out target) ||
                DodgePoint(pos - away * dist - vd * 0.7f, pos, h, out target) ||
                DodgePoint(pos + away * 1.6f + vd * 0.5f, pos, h, out target) ||
                DodgePoint(pos - away * 1.6f + vd * 0.5f, pos, h, out target);
            if (!found)
            {
                // v158: у самого края крыши не выбегаем в пустоту — берём ближайшую точку на навмеше подальше от корпуса
                Vector3 back = pos - h.Pos; back.y = 0f;
                back = back.sqrMagnitude > 0.01f ? back.normalized : away;
                if (NavMesh.SamplePosition(pos + back * 2.2f, out NavMeshHit eh, 2.2f, NavMesh.AllAreas) && Mathf.Abs(eh.position.y - pos.y) <= 0.65f)
                    target = eh.position;
                else
                    target = pos;
            }
            _rx = Rx.Dodge;
            _rxUntil = Time.time + 2.6f;
            _agent.speed = RunSpeed; _agent.acceleration = 40f; _agent.isStopped = false;
            _agent.SetDestination(target);
            _activity.Value = (byte)CCCrewActivity.Flee;
            Status = "уворачивается от техники!";
        }

        private bool SafeLanding(Vector3 want, Vector3 from, CCCrewHazards.Hazard h, out Vector3 land)
        {
            land = want;
            if (!NavMesh.SamplePosition(want, out NavMeshHit hit, 1.2f, NavMesh.AllAreas)) return false;
            if (Mathf.Abs(hit.position.y - from.y) > 1.2f) return false;                   // не с крыши вниз
            if (CCCrewHazards.OnPath(hit.position, h, 0.55f, 1.8f)) return false;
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
            {
                // v158: страховка от вылета с крыши — приземляем на ближайший валидный участок навмеша этого этажа
                if (NavMesh.SamplePosition(pos + perp * side * 1.2f, out NavMeshHit nh, 3.5f, NavMesh.AllAreas) && Mathf.Abs(nh.position.y - pos.y) <= 1.2f)
                    land = nh.position;
                else
                    land = pos;
            }
            float T = Mathf.Clamp(0.42f + sp * 0.02f, 0.42f, 0.68f);
            _rxVel = (land - pos) / T;
            _rxVel.y = Mathf.Min(3.4f, (land.y - pos.y) / T + 0.5f * Gravity * T * 0.65f);
            _rxLand = land; _rxStart = Time.time; _rxUntil = Time.time + T;
            _rx = Rx.Knocked;
            if (_agent.enabled) { if (_agent.isOnNavMesh) _agent.ResetPath(); _agent.baseOffset = 0f; _agent.enabled = false; }
            _legs.Clear(); _hasLeg = false; _moving = false;
            _offMesh = true;
            _activity.Value = (byte)CCCrewActivity.Knocked;
            _immuneUntil = Time.time + T + 1.8f;
            Status = "отпрыгнул!";
        }

        private void FlyStep(float dt)
        {
            Vector3 next = transform.position + _rxVel * dt;
            if (next.y < _rxLand.y) next.y = _rxLand.y;
            transform.position = next;
            _rxVel.y -= Gravity * dt;
            if (Time.time < _rxUntil) return;
            transform.position = _rxLand;
            _climbBase = _rxLand;
            _rx = Rx.GetUp; _rxUntil = Time.time + 0.85f;
            _activity.Value = (byte)CCCrewActivity.GetUp;
            TryEnterMesh(_rxLand, 1.5f);
        }

        private float _rxSideNext;
        private Vector3 _rxHopBoost;

        /// <summary>v158: лёгкий пинок/толчок лапой для мелочи под ногами (картошка) или сдвиг в узком проходе.</summary>
        private void NudgeItem(CCCrewHazards.Hazard item, Vector3 walkVel, bool heavyFallback)
        {
            if (item == null || item.Body == null || item.Body.isKinematic) return;
            if (item.Item != null && item.Item.ServerHolder != null) return;
            item.LastNudgeAt = Time.time + (heavyFallback ? 0.9f : 0.55f);

            Vector3 fwd = walkVel; fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.01f) fwd = transform.forward;
            fwd.Normalize();
            Vector3 perp = new Vector3(-fwd.z, 0f, fwd.x);
            float sideSign = Vector3.Dot(item.Pos - transform.position, perp);
            if (Mathf.Abs(sideSign) < 0.04f) sideSign = UnityEngine.Random.value < 0.5f ? 1f : -1f;
            else sideSign = Mathf.Sign(sideSign);

            float massFactor = Mathf.Clamp(1.35f / Mathf.Max(0.35f, item.Body.mass), 0.3f, 1.15f);
            Vector3 pushDir = (fwd * 0.72f + perp * (sideSign * 0.85f) + Vector3.up * (heavyFallback ? 0.22f : 0.42f)).normalized;
            float speed = (heavyFallback ? 2.1f : UnityEngine.Random.Range(2.2f, 3.3f)) * massFactor;
            item.Body.AddForce(pushDir * speed, ForceMode.VelocityChange);
            item.Body.AddTorque(UnityEngine.Random.insideUnitSphere * (heavyFallback ? 1.5f : 4.5f), ForceMode.VelocityChange);
        }

        /// <summary>v158: обойти физический предмет (бидон/кастрюлю/ящик) по дуге на навмеше и вернуться к своей цели.</summary>
        private bool TryAvoidItem(CCCrewHazards.Hazard item)
        {
            if (!_agent.enabled || !_agent.isOnNavMesh || _hold || _leader != null || _attachT != null) return false;
            Vector3 me = transform.position;
            Vector3 dir = _goal - me; dir.y = 0f;
            if (dir.sqrMagnitude < 0.04f) dir = _agent.velocity;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.01f) dir = transform.forward;
            dir.Normalize();

            Vector3 perp = Vector3.Cross(Vector3.up, dir);
            float preferred = Vector3.Dot(item.Pos - me, perp) > 0f ? -1f : 1f;       // предмет справа — сначала пробуем обход слева
            float clear = Mathf.Clamp(item.Radius + BodyRadius + 0.42f, 0.7f, 1.75f);
            float fwdStep = Mathf.Clamp(item.Radius + 0.55f, 0.55f, 1.4f);

            for (int si = 0; si < 2; si++)
            {
                float side = si == 0 ? preferred : -preferred;
                for (int ri = 0; ri < 2; ri++)
                {
                    float mult = ri == 0 ? 1f : 1.38f;
                    Vector3 bypass = item.Pos + perp * (side * clear * mult) + dir * (fwdStep * 0.45f);
                    bypass.y = me.y;
                    if (!NavMesh.SamplePosition(bypass, out NavMeshHit h, 0.55f, NavMesh.AllAreas)) continue;
                    if (Mathf.Abs(h.position.y - me.y) > 0.4f) continue;
                    Vector3 flatToItem = h.position - item.Pos; flatToItem.y = 0f;
                    if (flatToItem.magnitude < item.Radius + BodyRadius + 0.15f) continue;
                    if (!_agent.CalculatePath(h.position, _path) || _path.status != NavMeshPathStatus.PathComplete) continue;

                    Vector3 origGoal = _goal; bool wasMoving = _moving;
                    _legs.Clear(); _hasLeg = false; _lost = false; _moving = true; _stuckT = 0f;
                    _legs.Enqueue(new Leg { Kind = LegKind.Path, To = h.position });
                    if (wasMoving && (origGoal - h.position).sqrMagnitude > 0.25f)
                        _legs.Enqueue(new Leg { Kind = LegKind.Resume, To = origGoal });
                    return true;
                }
            }
            return false;
        }

        private void StartHopOrSide(CCCrewHazards.Hazard item)
        {
            _rxSideNext = Time.time + 0.9f;
            _rxLastItem = item.Body; _rxItemUntil = Time.time + 1.8f;

            // можно ли перепрыгнуть: не слишком высокий/широкий предмет, кот не несёт вдвоём, и за предметом есть навмеш (не обрыв!)
            Vector3 fwd = _agent.velocity; fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.01f) fwd = transform.forward;
            fwd.Normalize();
            Vector3 landProbe = item.Pos + fwd * (item.Radius + BodyRadius + 0.35f);
            landProbe.y = transform.position.y;
            bool safeBeyond = NavMesh.SamplePosition(landProbe, out NavMeshHit lh, 0.7f, NavMesh.AllAreas) && Mathf.Abs(lh.position.y - transform.position.y) <= 0.45f;
            bool canHop = safeBeyond && item.Height <= 0.78f && item.Radius <= 0.52f && !_pair.Value && _leader == null;

            // рандомный выбор между «перепрыгнуть» и «обойти» (с грузом прыгают реже, без груза — чаще)
            float hopChance = Cargo != CCCargo.None ? (0.2f + 0.25f * _jumpy) : (0.42f + 0.35f * _jumpy);
            bool wantHop = canHop && UnityEngine.Random.value < hopChance;

            if (wantHop)
            {
                float dur = Mathf.Clamp(0.46f + item.Radius * 0.35f, 0.46f, 0.65f);
                _rxStart = Time.time; _rxUntil = Time.time + dur;
                _rx = Rx.Hop;
                _rxHop = Mathf.Clamp(item.Height + 0.22f, 0.32f, 1.05f);
                _rxHopBoost = fwd * 0.9f;
                _rxActBefore = _activity.Value;
                _activity.Value = (byte)CCCrewActivity.Jump;
                return;
            }

            // обход по навмешу (предпочтительно: обходит аккуратной дугой, не падает с края и не цепляет второй бок)
            if (TryAvoidItem(item)) return;

            // запасной вариант 1: если обойти негде (узкий проход), но перепрыгнуть можно — всё-таки прыгаем
            if (canHop)
            {
                float dur = Mathf.Clamp(0.46f + item.Radius * 0.35f, 0.46f, 0.65f);
                _rxStart = Time.time; _rxUntil = Time.time + dur;
                _rx = Rx.Hop;
                _rxHop = Mathf.Clamp(item.Height + 0.22f, 0.32f, 1.05f);
                _rxHopBoost = fwd * 0.9f;
                _rxActBefore = _activity.Value;
                _activity.Value = (byte)CCCrewActivity.Jump;
                return;
            }

            // запасной вариант 2: короткий шаг вбок или лёгкий толчок предмета (если лёгкий/средний)
            if (item.Body != null && item.Body.mass <= 18f)
            {
                NudgeItem(item, _agent.velocity, true);
                return;
            }
            _rxStart = Time.time; _rxUntil = Time.time + 0.55f;
            _rx = Rx.Side;
            Vector3 q = item.Pos - transform.position;
            _rxSide = Vector3.Dot(q, transform.right) > 0f ? -1 : 1;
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
            if (_rx == Rx.Hop)
            {
                _agent.baseOffset = Mathf.Sin(k * Mathf.PI) * _rxHop;
                if (_agent.isOnNavMesh) _agent.Move(_rxHopBoost * dt);
            }
            else if (_agent.isOnNavMesh) _agent.Move(transform.right * _rxSide * 1.8f * dt);
        }

        private void EndReflex()
        {
            Rx was = _rx;
            _rx = Rx.None; _rxHazard = null;
            if (_agent.enabled) { _agent.speed = WalkSpeed * _walkFactor; _agent.acceleration = 14f; _agent.baseOffset = 0f; }
            if (was != Rx.Dodge && was != Rx.Knocked && was != Rx.GetUp) return;
            byte back = _rxHasWanted ? _rxWanted : _rxActBefore;
            if (back == (byte)CCCrewActivity.Flee || back == (byte)CCCrewActivity.Knocked || back == (byte)CCCrewActivity.GetUp || back == (byte)CCCrewActivity.Jump)
                back = (byte)CCCrewActivity.Idle;
            _activity.Value = back;
            _rxHasWanted = false;
            Status = _rxResume ? "возвращается к работе" : "продолжает работу";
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
            if (Anim != null && Anim.runtimeAnimatorController != null)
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

            if (Anim != null && Anim.runtimeAnimatorController != null)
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
                    // приземлённый комичный завал на спину/попу (без вертолётного сальто!)
                    sc = new Vector3(1.06f, 0.88f, 1.06f);
                    rot = Quaternion.Euler(-74f, 0f, Mathf.Sin(_phase * 8f) * 8f);
                    off = Vector3.down * 0.22f * h; break;
                case CCCrewActivity.GetUp:
                    sc = new Vector3(1.06f, 0.84f, 1.06f);
                    rot = Quaternion.Euler(-22f + Mathf.Sin(_phase * 6f) * 8f, 0f, Mathf.Sin(_phase * 9f) * 6f);
                    off = Vector3.down * 0.08f * h; break;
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
            AnimateTool(a);
            UpdateWorkVfx(a, dt);
            Visual.localPosition = Vector3.Lerp(Visual.localPosition, _visualHome + Visual.parent.InverseTransformVector(off), 1f - Mathf.Exp(-18f * dt));
            Visual.localRotation = Quaternion.Slerp(Visual.localRotation, _visualRot * rot, 1f - Mathf.Exp(-14f * dt));
            Visual.localScale = Vector3.Lerp(Visual.localScale, Vector3.Scale(_visualScale, sc), 1f - Mathf.Exp(-12f * dt));
        }

        // ───────── v162: процедурные позы рук поверх T-pose (автоматически отключаются, когда появятся клипы с параметром Activity) ─────────

        private Transform _armL, _foreL, _armR, _foreR;
        private bool _hasNativeHat;

        private void CacheRigBones()
        {
            if (Visual == null) return;
            foreach (Transform t in Visual.GetComponentsInChildren<Transform>(true))
            {
                string n = t.name;
                string low = n.ToLowerInvariant();
                if (low.StartsWith("hat") && t.GetComponent<Renderer>() != null) _hasNativeHat = true;
                if (n == "DEF-upper_arm.L") _armL = t;
                else if (n == "DEF-forearm.L") _foreL = t;
                else if (n == "DEF-upper_arm.R") _armR = t;
                else if (n == "DEF-forearm.R") _foreR = t;
            }
        }

        private void LateUpdate()
        {
            // если у аниматора уже есть параметр Activity (ручные клипы) — не вмешиваемся в кости рук
            if (_pActivity != -1 || Visual == null) return;
            if (_armR == null && _armL == null) return;
            PoseArms(Activity);
        }

        /// <summary>v163: детерминированное наведение оси +Y кости по worldDir без накопления скручивания (roll) между кадрами!</summary>
        private static void AimBoneY(Transform bone, Vector3 worldDir, Vector3 refZ)
        {
            if (bone == null || worldDir.sqrMagnitude < 1e-4f) return;
            Vector3 y = worldDir.normalized;
            Vector3 z = Vector3.ProjectOnPlane(refZ, y);
            if (z.sqrMagnitude < 1e-4f) z = Vector3.ProjectOnPlane(Vector3.up, y);
            if (z.sqrMagnitude < 1e-4f) z = Vector3.ProjectOnPlane(Vector3.forward, y);
            bone.rotation = Quaternion.LookRotation(z.normalized, y);
        }

        private void PoseArms(CCCrewActivity a)
        {
            Vector3 fwd = transform.forward;
            Vector3 up = transform.up;
            Vector3 right = transform.right;

            // по умолчанию: расслабленные опущенные лапы (выходим из T-позы!)
            Vector3 uR = (-up * 0.92f + right * 0.22f + fwd * 0.14f);
            Vector3 fR = (-up * 0.85f + fwd * 0.45f + right * 0.08f);
            Vector3 uL = (-up * 0.92f - right * 0.22f + fwd * 0.14f);
            Vector3 fL = (-up * 0.85f + fwd * 0.45f - right * 0.08f);

            // v169: если кот реально идёт/бежит — НИКОГДА не машет молотком/кувалдой/сваркой на бегу!
            if (_speedSmooth > 0.42f && a != CCCrewActivity.Climb && a != CCCrewActivity.ClimbDown && a != CCCrewActivity.LadderCarry && a != CCCrewActivity.LiftDrive)
            {
                float sw = Mathf.Sin(_phase * (a == CCCrewActivity.Flee ? 14f : 7.5f)) * 0.42f;
                uR = (-up * 0.88f + right * 0.18f + fwd * sw);
                fR = (-up * 0.72f + fwd * (0.35f + sw * 0.7f));
                uL = (-up * 0.88f - right * 0.18f - fwd * sw);
                fL = (-up * 0.72f + fwd * (0.35f - sw * 0.7f));
            }
            else switch (a)
            {
                case CCCrewActivity.Hammer:
                {
                    float s = Mathf.Sin(_phase * 9f);
                    uR = (fwd * 0.78f + up * (0.25f + s * 0.55f) - right * 0.1f);
                    fR = (fwd * 0.7f + up * (0.15f + s * 0.75f) - right * 0.15f);
                    uL = (-up * 0.75f + fwd * 0.45f - right * 0.18f);
                    fL = (fwd * 0.75f - up * 0.35f);
                    break;
                }
                case CCCrewActivity.Sledge:
                {
                    float s = Mathf.Sin(_phase * 4.5f);
                    float y = -0.35f + Mathf.Max(0f, s) * 1.05f;
                    uR = (fwd * 0.75f + up * y - right * 0.25f);
                    fR = (fwd * 0.85f + up * (y + 0.15f) - right * 0.32f);
                    uL = (fwd * 0.75f + up * y + right * 0.25f);
                    fL = (fwd * 0.85f + up * (y + 0.15f) + right * 0.32f);
                    break;
                }
                case CCCrewActivity.Weld:
                {
                    float weave = Mathf.Sin(_phase * 5.5f) * 0.16f;
                    // правая лапа тянет электрод вперёд к шву балки, левая прикрывает глаза/держит маску
                    uR = (fwd * 0.88f - up * 0.28f + right * weave);
                    fR = (fwd * 0.92f - up * 0.22f + right * (weave - 0.12f));
                    uL = (fwd * 0.55f + up * 0.45f + right * 0.18f);
                    fL = (up * 0.65f + fwd * 0.35f + right * 0.38f);
                    break;
                }
                case CCCrewActivity.Grind:
                {
                    float sweep = Mathf.Sin(_phase * 3.0f) * 0.24f;
                    // обе лапы держат болгарку впереди у шва и водят вдоль стыка
                    uR = (fwd * 0.88f - up * 0.26f + right * (sweep - 0.14f));
                    fR = (fwd * 0.94f - up * 0.18f + right * (sweep - 0.22f));
                    uL = (fwd * 0.84f - up * 0.28f + right * (sweep + 0.22f));
                    fL = (fwd * 0.92f - up * 0.2f + right * (sweep + 0.26f));
                    break;
                }
                case CCCrewActivity.NailGun:
                case CCCrewActivity.Drill:
                {
                    float kick = a == CCCrewActivity.NailGun && Mathf.Repeat(_phase * 3f, 1f) < 0.18f ? 0.22f : 0f;
                    uR = (fwd * 0.9f + up * (-0.1f + kick) - right * 0.08f);
                    fR = (fwd * 0.95f + up * (0.05f + kick) - right * 0.12f);
                    break;
                }
                case CCCrewActivity.HoldUp:
                case CCCrewActivity.Glaze:
                {
                    uR = (fwd * 0.72f + up * 0.55f - right * 0.08f);
                    fR = (fwd * 0.65f + up * 0.72f);
                    uL = (fwd * 0.72f + up * 0.55f + right * 0.08f);
                    fL = (fwd * 0.65f + up * 0.72f);
                    break;
                }
                case CCCrewActivity.Signal:
                case CCCrewActivity.Guide:
                case CCCrewActivity.Cheer:
                {
                    float wv = Mathf.Sin(_phase * 7f) * 0.35f;
                    uR = (up * 0.82f + fwd * 0.32f + right * (0.28f + wv));
                    fR = (up * 0.9f + fwd * 0.25f + right * (0.15f + wv));
                    if (a == CCCrewActivity.Guide || a == CCCrewActivity.Cheer)
                    {
                        uL = (up * 0.82f + fwd * 0.32f - right * (0.28f + wv));
                        fL = (up * 0.9f + fwd * 0.25f - right * (0.15f + wv));
                    }
                    break;
                }
                case CCCrewActivity.Point:
                case CCCrewActivity.Talk:
                {
                    float g = Mathf.Sin(_phase * 4.5f) * 0.18f;
                    uR = (fwd * 0.88f + up * (0.18f + g) + right * 0.1f);
                    fR = (fwd * 0.95f + up * (0.22f + g));
                    break;
                }
                case CCCrewActivity.LadderCarry:
                {
                    // обе лапы тянутся вперёд-вправо, придерживая сложенную вертикальную лестницу перед собой
                    uR = (fwd * 0.82f + right * 0.42f + up * 0.12f);
                    fR = (fwd * 0.88f + right * 0.35f + up * 0.25f);
                    uL = (fwd * 0.82f + right * 0.38f - up * 0.08f);
                    fL = (fwd * 0.86f + right * 0.45f + up * 0.08f);
                    break;
                }
                case CCCrewActivity.LiftDrive:
                {
                    // обе лапы впереди на пульте управления ножничного подъёмника
                    uR = (fwd * 0.85f + right * 0.24f + up * 0.08f);
                    fR = (fwd * 0.94f + right * 0.18f + up * 0.15f);
                    uL = (fwd * 0.85f - right * 0.08f + up * 0.05f);
                    fL = (fwd * 0.92f + right * 0.08f + up * 0.12f);
                    break;
                }
            }

            // v164: если кот несёт в левой лапе тяжёлый аппарат (сварочник), левая лапа ровно опущена вниз (как с чемоданом)
            bool carryBox = BoxTool != CCTool.None && !_boxDown.Value && Cargo == CCCargo.None;
            if (carryBox && a != CCCrewActivity.Weld && a != CCCrewActivity.Grind)
            {
                uL = (-up * 0.94f - right * 0.28f + fwd * 0.06f);
                fL = (-up * 0.98f - right * 0.08f + fwd * 0.05f);
            }

            // при опущенной лапе локальный +Z кости смотрит вперёд (как в bind-позе), при вытянутой вперёд — вверх (инструмент строго вертикален!)
            Vector3 refR = Vector3.Dot(fR.normalized, fwd) > 0.55f ? up : fwd;
            Vector3 refL = carryBox ? fwd : (Vector3.Dot(fL.normalized, fwd) > 0.55f ? up : fwd);
            AimBoneY(_armR, uR, refR);
            AimBoneY(_foreR, fR, refR);
            AimBoneY(_armL, uL, refL);
            AimBoneY(_foreL, fL, refL);
        }

        // ───────── v161: визуальные эффекты работы инструментов (сварка, болгарка, кувалда/молоток) ─────────

        private ParticleSystem _sparkPs, _smokePs;
        private Light _arcLight;
        private GameObject _arcGlow;
        private float _lastStrikePhase;
        private static Material s_sparkMat, s_smokeMat;
        private static Texture2D s_circleTex;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCatStatics() { s_cats.Clear(); s_allCats.Clear(); s_sparkMat = null; s_smokeMat = null; s_circleTex = null; }

        /// <summary>Мягкая круглая текстура для дыма и искр (чтобы URP Particles не рисовал серые квадраты!).</summary>
        private static Texture2D SoftCircleTex()
        {
            if (s_circleTex != null) return s_circleTex;
            const int N = 32;
            s_circleTex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[N * N];
            float half = (N - 1) * 0.5f;
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float dx = (x - half) / half, dy = (y - half) / half;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(1f - d);
                    a = a * a * (3f - 2f * a);
                    px[y * N + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
            s_circleTex.SetPixels32(px);
            s_circleTex.Apply(false, true);
            return s_circleTex;
        }

        private static Material MakeParticleMat(Color tint, bool additive)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (sh == null) sh = Shader.Find("Particles/Standard Unlit");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            var m = new Material(sh);
            Texture2D tex = SoftCircleTex();
            m.mainTexture = tex;
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            m.color = tint;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", tint);
            // включаем прозрачность (Transparent + Alpha/Additive) для URP Particles/Unlit
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", additive ? 2f : 0f);
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)(additive ? UnityEngine.Rendering.BlendMode.One : UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha));
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = 3000;
            return m;
        }

        private static Material SparkMat()
        {
            if (s_sparkMat == null) s_sparkMat = MakeParticleMat(Color.white, true);
            return s_sparkMat;
        }

        private static Material SmokeMat()
        {
            if (s_smokeMat == null) s_smokeMat = MakeParticleMat(new Color(0.88f, 0.9f, 0.94f, 0.38f), false);
            return s_smokeMat;
        }

        private void EnsureWorkVfx()
        {
            if (_sparkPs != null) return;

            var sparkGo = new GameObject("Искры инструмента");
            sparkGo.transform.SetParent(transform, false);
            _sparkPs = sparkGo.AddComponent<ParticleSystem>();
            var sm = _sparkPs.main;
            sm.loop = true;
            sm.playOnAwake = false;
            sm.simulationSpace = ParticleSystemSimulationSpace.World;
            sm.startLifetime = new ParticleSystem.MinMaxCurve(0.22f, 0.55f);
            sm.startSpeed = new ParticleSystem.MinMaxCurve(2.5f, 6.0f);
            sm.startSize = new ParticleSystem.MinMaxCurve(0.025f, 0.055f);
            sm.gravityModifier = 1.6f;
            sm.maxParticles = 120;
            var em = _sparkPs.emission;
            em.rateOverTime = 0f;
            var sh = _sparkPs.shape;
            sh.shapeType = ParticleSystemShapeType.Cone;
            sh.angle = 32f;
            sh.radius = 0.04f;
            var col = _sparkPs.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(new Color(1f, 0.96f, 0.7f), 0f), new GradientColorKey(new Color(1f, 0.55f, 0.1f), 0.5f), new GradientColorKey(new Color(0.9f, 0.2f, 0.02f), 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.9f, 0.7f), new GradientAlphaKey(0f, 1f) }
            );
            col.color = grad;
            var sr = sparkGo.GetComponent<ParticleSystemRenderer>();
            sr.renderMode = ParticleSystemRenderMode.Stretch;
            sr.velocityScale = 0.06f;
            sr.lengthScale = 1.4f;
            sr.sharedMaterial = SparkMat();
            _sparkPs.Play();

            var smokeGo = new GameObject("Дым сварки");
            smokeGo.transform.SetParent(transform, false);
            _smokePs = smokeGo.AddComponent<ParticleSystem>();
            var dm = _smokePs.main;
            dm.loop = true;
            dm.playOnAwake = false;
            dm.simulationSpace = ParticleSystemSimulationSpace.World;
            dm.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.5f);
            dm.startSpeed = new ParticleSystem.MinMaxCurve(0.35f, 0.85f);
            dm.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.22f);
            dm.gravityModifier = -0.18f;
            dm.maxParticles = 40;
            var dem = _smokePs.emission;
            dem.rateOverTime = 0f;
            var dsh = _smokePs.shape;
            dsh.shapeType = ParticleSystemShapeType.Sphere;
            dsh.radius = 0.06f;
            var dr = smokeGo.GetComponent<ParticleSystemRenderer>();
            dr.sharedMaterial = SmokeMat();
            _smokePs.Play();

            var lightGo = new GameObject("Свет дуги");
            lightGo.transform.SetParent(transform, false);
            _arcLight = lightGo.AddComponent<Light>();
            _arcLight.type = LightType.Point;
            _arcLight.range = 4.5f;
            _arcLight.intensity = 0f;
            _arcLight.enabled = false;

            _arcGlow = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            _arcGlow.name = "Вспышка дуги";
            Destroy(_arcGlow.GetComponent<Collider>());
            _arcGlow.transform.SetParent(lightGo.transform, false);
            _arcGlow.transform.localScale = Vector3.one * 0.045f;
            var glowRend = _arcGlow.GetComponent<Renderer>();
            glowRend.sharedMaterial = MakeParticleMat(new Color(0.65f, 0.92f, 1f, 0.95f), true);
            glowRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            glowRend.receiveShadows = false;
            _arcGlow.SetActive(false);
        }

        private Vector3 ToolTipWorld()
        {
            // v163: точка контакта инструмента со швом балки (кончик держака/диска перед лапой кота)
            Vector3 front = transform.position + transform.forward * 0.54f + Vector3.up * (_height * 0.42f);
            if (_toolGo != null && _toolGo.activeInHierarchy)
                return Vector3.Lerp(_toolGo.transform.position + transform.forward * 0.22f, front, 0.4f);
            return front;
        }

        private void UpdateWorkVfx(CCCrewActivity a, float dt)
        {
            // v169: на бегу никаких искр и дуги сварки!
            bool movingNow = _speedSmooth > 0.42f;
            bool weld = !movingNow && a == CCCrewActivity.Weld;
            bool grind = !movingNow && a == CCCrewActivity.Grind;
            bool strike = !movingNow && (a == CCCrewActivity.Sledge || a == CCCrewActivity.Hammer || a == CCCrewActivity.NailGun);
            if (!weld && !grind && !strike)
            {
                if (_sparkPs != null) { var em = _sparkPs.emission; em.rateOverTime = 0f; }
                if (_smokePs != null) { var em = _smokePs.emission; em.rateOverTime = 0f; }
                if (_arcLight != null) _arcLight.enabled = false;
                if (_arcGlow != null && _arcGlow.activeSelf) _arcGlow.SetActive(false);
                return;
            }
            EnsureWorkVfx();
            Vector3 tip = ToolTipWorld();

            if (weld)
            {
                // яркая сине-белая дуга + фонтан сварочных искр + лёгкий дымок
                _sparkPs.transform.position = tip;
                _sparkPs.transform.rotation = Quaternion.LookRotation((Vector3.up * 0.65f - transform.forward * 0.55f).normalized);
                var em = _sparkPs.emission; em.rateOverTime = 48f;
                var sm = _sparkPs.main; sm.startSpeed = new ParticleSystem.MinMaxCurve(2.2f, 5.2f);

                _smokePs.transform.position = tip + Vector3.up * 0.06f;
                var dem = _smokePs.emission; dem.rateOverTime = 10f;

                float flicker = 0.5f + 0.5f * Mathf.PerlinNoise(_phase * 28f, GetInstanceID() * 0.13f);
                bool flash = flicker > 0.35f;
                _arcLight.transform.position = tip;
                _arcLight.color = new Color(0.55f, 0.85f, 1f);
                _arcLight.intensity = flash ? (3.5f + flicker * 4.5f) : 0.4f;
                _arcLight.enabled = true;
                _arcGlow.SetActive(flash);
                _arcGlow.transform.localScale = Vector3.one * (0.032f + flicker * 0.038f);
            }
            else if (grind)
            {
                // направленный сноп оранжевых искр болгарки!
                _sparkPs.transform.position = tip;
                Vector3 sprayDir = (transform.right * 0.75f - transform.forward * 0.55f + Vector3.up * 0.3f).normalized;
                _sparkPs.transform.rotation = Quaternion.LookRotation(sprayDir);
                var em = _sparkPs.emission; em.rateOverTime = 72f;
                var sm = _sparkPs.main; sm.startSpeed = new ParticleSystem.MinMaxCurve(4.0f, 7.5f);

                var dem = _smokePs.emission; dem.rateOverTime = 4f;
                _smokePs.transform.position = tip;

                float flicker = 0.5f + 0.5f * Mathf.PerlinNoise(_phase * 35f, GetInstanceID() * 0.29f);
                _arcLight.transform.position = tip;
                _arcLight.color = new Color(1f, 0.55f, 0.12f);
                _arcLight.intensity = 1.6f + flicker * 2.2f;
                _arcLight.enabled = true;
                _arcGlow.SetActive(false);
            }
            else
            {
                // короткие всплески искр на каждый удар кувалдой/молотком или выстрел гвоздемёта
                var em = _sparkPs.emission; em.rateOverTime = 0f;
                var dem = _smokePs.emission; dem.rateOverTime = 0f;
                _arcLight.enabled = false;
                if (_arcGlow.activeSelf) _arcGlow.SetActive(false);

                float rate = a == CCCrewActivity.Sledge ? 4.5f : a == CCCrewActivity.Hammer ? 9f : 3f;
                float cycle = Mathf.Floor(_phase * rate / (Mathf.PI * 2f));
                if (cycle != _lastStrikePhase)
                {
                    _lastStrikePhase = cycle;
                    _sparkPs.transform.position = tip;
                    _sparkPs.transform.rotation = Quaternion.LookRotation((Vector3.up - transform.forward * 0.3f).normalized);
                    var sm = _sparkPs.main; sm.startSpeed = new ParticleSystem.MinMaxCurve(1.8f, 4.0f);
                    _sparkPs.Emit(a == CCCrewActivity.Sledge ? 14 : 7);
                }
            }
        }

        // ───────── инструмент (вид, у всех) ─────────

        private GameObject _toolGo, _toolDownGo, _boxGo;
        private Vector3 _toolBasePos;
        private Quaternion _toolBaseRot = Quaternion.identity;
        private LineRenderer _cable;
        private Transform _lhand;
        private bool _lhandLooked;

        /// <summary>v159: временные процедурные движения самого инструмента в лапе (до появления ручных клипов).</summary>
        private void AnimateTool(CCCrewActivity a)
        {
            if (_toolGo == null || !_toolGo.activeSelf) return;
            if (_speedSmooth > 0.42f)
            {
                _toolGo.transform.localPosition = _toolBasePos;
                _toolGo.transform.localRotation = _toolBaseRot;
                return;
            }
            Vector3 dp = Vector3.zero;
            Quaternion dr = Quaternion.identity;
            switch (a)
            {
                case CCCrewActivity.Hammer:
                    dr = Quaternion.Euler(Mathf.Sin(_phase * 11f) * 38f, 0f, 0f);
                    break;
                case CCCrewActivity.Sledge:
                    dr = Quaternion.Euler(-25f + Mathf.Max(0f, Mathf.Sin(_phase * 4.5f)) * 75f, 0f, 0f);
                    break;
                case CCCrewActivity.Weld:
                    dp = new Vector3(Mathf.Sin(_phase * 6f) * 0.03f, Mathf.Sin(_phase * 42f) * 0.008f, 0.04f);
                    dr = Quaternion.Euler(15f, Mathf.Sin(_phase * 6f) * 14f, 0f);
                    break;
                case CCCrewActivity.Grind:
                    dp = new Vector3(Mathf.Sin(_phase * 3f) * 0.04f, Mathf.Sin(_phase * 58f) * 0.007f, 0.04f);
                    dr = Quaternion.Euler(12f, Mathf.Sin(_phase * 3f) * 16f, Mathf.Sin(_phase * 58f) * 4f);
                    break;
                case CCCrewActivity.Drill:
                case CCCrewActivity.Jackhammer:
                    dp = new Vector3(Mathf.Sin(_phase * 52f) * 0.006f, Mathf.Sin(_phase * 48f) * 0.006f, 0.03f + Mathf.Sin(_phase * 3f) * 0.02f);
                    break;
                case CCCrewActivity.NailGun:
                    dp = new Vector3(0f, 0f, Mathf.Repeat(_phase * 3f, 1f) < 0.16f ? -0.035f : 0.02f);
                    break;
                case CCCrewActivity.Wrench:
                case CCCrewActivity.Bolt:
                    dr = Quaternion.Euler(0f, 0f, Mathf.Sin(_phase * 7f) * 28f);
                    break;
                case CCCrewActivity.Dock:
                    dr = Quaternion.Euler(Mathf.Sin(_phase * 3.2f) * 20f, 0f, 0f);
                    break;
            }
            _toolGo.transform.localPosition = _toolBasePos + dp;
            _toolGo.transform.localRotation = _toolBaseRot * dr;
        }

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
                    Transform parent = lh != null ? lh : (Visual != null ? Visual : transform);
                    _boxGo = CCToolKit.MakeBox(t, parent, out Vector3 hp, out Quaternion hr);
                    if (_boxGo != null)
                    {
                        // v159: локальные оси кости лапы (без привязки к случайному мировому повороту кота при спавне!)
                        if (lh != null) { _boxGo.transform.localPosition = hp; _boxGo.transform.localRotation = hr; }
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

        /// <summary>Кабель сварки: от аппарата до ручки, с провисом (скрываем, если в руке уже болгарка, а не держак).</summary>
        private void UpdateCable()
        {
            if (_cable == null) return;
            bool show = _boxGo != null && BoxTool == CCTool.Welder && Tool == CCTool.Welder;
            if (_cable.gameObject.activeSelf != show) _cable.gameObject.SetActive(show);
            if (!show) return;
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
            Transform parent = hand != null ? hand : (Visual != null ? Visual : transform);
            _toolGo = CCToolKit.Make(t, parent, out Vector3 hp, out Quaternion hr);
            if (_toolGo == null) return;
            // v159: строго локальные координаты кости DEF-hand.R — инструмент держится стабильно при любом повороте кота
            if (hand != null)
            {
                _toolBasePos = hp;
                _toolBaseRot = hr;
            }
            else
            {
                _toolBasePos = new Vector3(0.22f, _height * 0.5f, 0.22f);
                _toolBaseRot = Quaternion.Euler(70f, 0f, 0f) * hr;
            }
            _toolGo.transform.localPosition = _toolBasePos;
            _toolGo.transform.localRotation = _toolBaseRot;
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
            _toolDownGo.transform.position = _toolDownAt.Value + Vector3.up * 0.04f;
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
            // v159: привязываем груз к Visual, чтобы при наклонах/шагах/отлёте он двигался вместе с телом кота
            Transform propParent = Visual != null ? Visual : transform;
            _prop = CCCrew.MakeProp(c, propParent, "Груз");
            Vector3 ps = propParent.lossyScale;
            Vector3 own = _prop.transform.localScale;
            _prop.transform.localScale = new Vector3(own.x / Mathf.Max(1e-3f, ps.x), own.y / Mathf.Max(1e-3f, ps.y), own.z / Mathf.Max(1e-3f, ps.z));
            CCCrew.HoldWay way = CCCrew.Hold(c);
            Vector3 localOff;
            if (_pair.Value)                                             // вдвоём: на уровне груди, тянется назад к помощнику (держат за концы)
                localOff = new Vector3(0f, (c == CCCargo.Pole ? _height * 0.85f : _height * 0.6f), -CCCrew.PairGap(c) * 0.5f);
            else if (way == CCCrew.HoldWay.Side)                         // v150: ведро / мешок — в лапе сбоку
                localOff = new Vector3(0.32f, _height * 0.28f, 0.08f);
            else if (way == CCCrew.HoldWay.Chest)                        // v150: чертёж, ящик, катушка — перед грудью
                localOff = new Vector3(0f, _height * 0.6f, 0.32f);
            else                                                         // один: над головой
                localOff = new Vector3(0f, _height + CCCrew.PropSize(c).y * 0.5f + 0.05f, 0.05f);
            _prop.transform.localPosition = new Vector3(localOff.x / Mathf.Max(1e-3f, ps.x), localOff.y / Mathf.Max(1e-3f, ps.y), localOff.z / Mathf.Max(1e-3f, ps.z));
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
            // v162: у модели «кот с гейм ригом» уже есть своя нормальная каска (hat.001) — не лепим сверху жёлтый «блин»!
            if (!BrigadeHat || _hasNativeHat)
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
