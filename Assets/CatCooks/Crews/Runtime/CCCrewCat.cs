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

        public CCCrewActivity Activity => (CCCrewActivity)_activity.Value;
        public CCCargo Cargo => (CCCargo)_cargo.Value;
        public int Brigade => _brigade.Value;
        /// <summary>Сервер: что кот делает словами (подписи над котами, отладка).</summary>
        public string Status = "";

        public static readonly Color[] BrigadeColors =
        {
            new Color(1f, 0.82f, 0.1f), new Color(1f, 0.45f, 0.1f), new Color(0.2f, 0.7f, 1f),
            new Color(0.35f, 0.9f, 0.35f), new Color(0.9f, 0.3f, 0.85f), new Color(0.95f, 0.95f, 0.95f)
        };

        // ───────── движение (сервер) ─────────
        private enum LegKind { Path, Climb, Glide, Replan }
        private struct Leg { public LegKind Kind; public Vector3 To; }
        private readonly Queue<Leg> _legs = new Queue<Leg>();
        private NavMeshAgent _agent;
        private NavMeshPath _path;
        private Vector3 _goal, _climbBase;
        private bool _offMesh, _hasLeg, _moving, _lost;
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
            _agent.obstacleAvoidanceType = ObstacleAvoidanceType.LowQualityObstacleAvoidance;
            _climbBase = transform.position;
            _everMesh = TryEnterMesh(transform.position, 3f);
        }

        public override void OnStartNetwork()
        {
            base.OnStartNetwork();
            _cargo.OnChange += (a, b, s) => RefreshProp();
            _pair.OnChange += (a, b, s) => RefreshProp();
            _brigade.OnChange += (a, b, s) => RefreshHat();
            RefreshHat(); RefreshProp();
        }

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
            _legs.Clear(); _hasLeg = false; _moving = false; _lost = false; _leader = null;
            if (_agent.enabled) _agent.enabled = false;
            transform.position = p;
            _climbBase = p;
            _everMesh = TryEnterMesh(p, 3f);
        }

        public void ServerSetBrigade(int b) { if (IsServerInitialized) _brigade.Value = (byte)Mathf.Clamp(b, 0, 255); }
        public void ServerSetActivity(CCCrewActivity a)
        {
            if (!IsServerInitialized) return;
            if (_rx == Rx.Dodge || _rx == Rx.Knocked || _rx == Rx.GetUp) { _rxWanted = (byte)a; _rxHasWanted = true; return; }   // рефлекс важнее
            if (_activity.Value != (byte)a) _activity.Value = (byte)a;
        }
        public void ServerSetCargo(CCCargo c, bool pair) { if (!IsServerInitialized) return; _cargo.Value = (byte)c; _pair.Value = pair; }

        /// <summary>Сервер: идти к точке. Нет навмеша до неё — дойти снизу и залезть. Стоишь «на лесах» — сперва слезть.</summary>
        public void GoTo(Vector3 goal)
        {
            if (!IsServerInitialized) return;
            _leader = null;
            _goal = goal; _legs.Clear(); _hasLeg = false; _lost = false; _moving = true;
            if (_offMesh)
            {
                Vector3 p = transform.position;
                if (Vector3.Distance(new Vector3(p.x, 0, p.z), new Vector3(goal.x, 0, goal.z)) < 0.6f && Mathf.Abs(p.y - goal.y) < 0.4f) { _moving = false; return; }
                // рядом на той же высоте (леса, балки) — просто перейти, не слезая
                if (Vector3.Distance(new Vector3(p.x, 0, p.z), new Vector3(goal.x, 0, goal.z)) < 3f && Mathf.Abs(p.y - goal.y) < 0.4f)
                { _legs.Enqueue(new Leg { Kind = LegKind.Glide, To = goal }); return; }
                _legs.Enqueue(new Leg { Kind = LegKind.Glide, To = new Vector3(_climbBase.x, p.y, _climbBase.z) });
                _legs.Enqueue(new Leg { Kind = LegKind.Climb, To = _climbBase });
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
            if (FindBase(goal, out baseP))
            {
                _legs.Enqueue(new Leg { Kind = LegKind.Path, To = baseP });
                if (Mathf.Abs(goal.y - baseP.y) > 0.3f) _legs.Enqueue(new Leg { Kind = LegKind.Climb, To = new Vector3(baseP.x, goal.y, baseP.z) });
                _legs.Enqueue(new Leg { Kind = LegKind.Glide, To = goal });
                _climbBase = baseP;
                return;
            }
            _lost = true; _moving = false;
            Status = "не может дойти";
        }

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
            if (!_everMesh && _leader == null && !_hasLeg && Time.time > _retryMesh)
            {
                _retryMesh = Time.time + 0.5f;
                _everMesh = TryEnterMesh(transform.position, 3f);
                if (!_everMesh) return;
            }
            if (Reflexes && ReflexStep(dt)) return;
            if (_leader != null)
            {
                Vector3 want = _leader.transform.position + _leader.transform.rotation * _followOffset;
                Vector3 p = Vector3.MoveTowards(transform.position, want, Mathf.Max(WalkSpeed * 1.4f, Vector3.Distance(transform.position, want) * 6f) * dt);
                transform.SetPositionAndRotation(p, Quaternion.Slerp(transform.rotation, _leader.transform.rotation, 10f * dt));
                return;
            }
            if (!_moving) { Face(dt); return; }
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
                    if (!_agent.pathPending && _agent.remainingDistance <= _agent.stoppingDistance + 0.25f) _hasLeg = false;
                    else if (Time.time > _legDeadline) { _lost = true; _moving = false; _hasLeg = false; Status = "застрял"; }
                    break;
                case LegKind.Climb:
                case LegKind.Glide:
                {
                    float sp = _leg.Kind == LegKind.Climb ? ClimbSpeed : WalkSpeed;
                    Vector3 p = Vector3.MoveTowards(transform.position, _leg.To, sp * dt);
                    Vector3 flat = Vector3.ProjectOnPlane(_leg.To - transform.position, Vector3.up);
                    if (_leg.Kind == LegKind.Glide && flat.sqrMagnitude > 0.01f) transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(flat), 10f * dt);
                    transform.position = p;
                    if ((p - _leg.To).sqrMagnitude < 0.0004f)
                    {
                        _hasLeg = false;
                        if (_leg.Kind == LegKind.Climb) _activity.Value = _beforeClimb;
                        // слез на землю / пришёл на готовую плиту — снова на навмеш
                        if (_legs.Count == 0 || _legs.Peek().Kind != LegKind.Glide)
                            if (NavMesh.SamplePosition(p, out NavMeshHit h, 0.35f, NavMesh.AllAreas)) { _agent.enabled = true; _agent.Warp(h.position); _offMesh = false; }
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
                case LegKind.Path:
                    if (!_agent.enabled || !_agent.isOnNavMesh) { _hasLeg = false; return; }
                    _agent.isStopped = false;
                    _agent.SetDestination(_leg.To);
                    _legDeadline = Time.time + 8f + Vector3.Distance(transform.position, _leg.To) / Mathf.Max(0.5f, WalkSpeed) * 2f;
                    break;
                default:
                    if (_agent.enabled) { if (_agent.isOnNavMesh) _agent.ResetPath(); _agent.enabled = false; }
                    _offMesh = true;
                    if (_leg.Kind == LegKind.Climb)
                    {
                        _beforeClimb = _activity.Value;
                        _activity.Value = (byte)(_leg.To.y >= transform.position.y ? CCCrewActivity.Climb : CCCrewActivity.ClimbDown);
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
            if (sense && onMesh && _rx == Rx.None && _moving && _agent.velocity.sqrMagnitude > 0.2f)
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

        private void StartHopOrSide(CCCrewHazards.Hazard item)
        {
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
                    off = Vector3.up * Mathf.Abs(Mathf.Sin(_phase * 10f)) * 0.25f * h; break;
                case CCCrewActivity.Rest:
                    sc = new Vector3(1.08f, 0.8f, 1.08f); break;
                case CCCrewActivity.WaitPartner:
                    rot = Quaternion.Euler(0f, Mathf.Sin(_phase * 2.2f) * 35f, 0f); break;
                case CCCrewActivity.Lost:
                    rot = Quaternion.Euler(0f, Mathf.Sin(_phase * 1.3f) * 70f, Mathf.Sin(_phase * 5f) * 6f); break;
                case CCCrewActivity.Carry:
                case CCCrewActivity.CarryPair:
                    if (moving) off = Vector3.up * Mathf.Abs(Mathf.Sin(_phase * 8f)) * 0.03f * h; break;
                // v98: разные работы (заглушки до клипов)
                case CCCrewActivity.Weld:
                    sc = new Vector3(1f, 0.9f, 1f); rot = Quaternion.Euler(20f, 0f, Mathf.Sin(_phase * 40f) * 1.5f); break;
                case CCCrewActivity.Bolt:
                    rot = Quaternion.Euler(-12f, Mathf.Sin(_phase * 6f) * 15f, 0f); break;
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
                    rot = Quaternion.Euler(-5f, Mathf.Sin(_phase * 1.5f) * 25f, 0f); break;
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
            }
            Visual.localPosition = Vector3.Lerp(Visual.localPosition, _visualHome + Visual.parent.InverseTransformVector(off), 1f - Mathf.Exp(-18f * dt));
            Visual.localRotation = Quaternion.Slerp(Visual.localRotation, _visualRot * rot, 1f - Mathf.Exp(-14f * dt));
            Visual.localScale = Vector3.Lerp(Visual.localScale, Vector3.Scale(_visualScale, sc), 1f - Mathf.Exp(-12f * dt));
        }

        private void RefreshProp()
        {
            if (_prop != null) Destroy(_prop);
            _prop = null;
            CCCargo c = Cargo;
            if (c == CCCargo.None) return;
            _prop = CCCrew.MakeProp(c, transform, "Груз");
            if (_pair.Value)                                             // вдвоём: на уровне груди, тянется назад к помощнику (держат за концы)
                _prop.transform.localPosition = new Vector3(0f, _height * 0.6f, -CCCrew.PairGap(c) * 0.5f);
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

        public override void OnStopNetwork()
        {
            if (_prop != null) Destroy(_prop);
            base.OnStopNetwork();
        }
    }
}
