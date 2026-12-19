using System.Collections.Generic;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;
using UnityEngine.AI;

namespace CatCooks.Crews
{
    /// <summary>
    /// СТРЕМЯНКА / НОЖНИЧНЫЙ ПОДЪЁМНИК БРИГАД (v170). Объект сцены (NetworkObject), лежит/стоит где оставили.
    ///  • Раскладная лестница (лестница (3).prefab): кот несёт её СЛОЖЕННОЙ перед собой справа (как игрок в FoldingLadderItem),
    ///    ставит у места, по-настоящему раскладывает 2 секции через шарнир Hinge на 180° (без растягивания по Y!) и лезет по ступеням.
    ///  • Ножничный подъёмник (ScissorLift_Workshop): кот ЗАХОДИТ НА ПЛОЩАДКУ к пульту, САМ ВЕДЁТ подъёмник по крыше к месту
    ///    (как игрок в CCScissorLiftVehicle), встаёт сбоку от балки и поднимает платформу — рычаги ножниц честно раскладываются без растягивания.
    /// </summary>
    [DisallowMultipleComponent, RequireComponent(typeof(NetworkObject))]
    public sealed class CCLiftGear : NetworkBehaviour
    {
        public enum GearKind : byte { Ladder = 0, Scissor = 1 }

        public GearKind Kind = GearKind.Ladder;
        [Tooltip("Наибольшая высота, на которую поднимает (стремянка — высота ступени наверху; подъёмник — пол площадки), м")]
        [Min(0.5f)] public float MaxHeight = 2f;
        [Tooltip("Скорость площадки подъёмника, м/с")]
        public float LiftSpeed = 0.8f;

        private readonly SyncVar<Vector3> _pos = new SyncVar<Vector3>();
        private readonly SyncVar<float> _yaw = new SyncVar<float>();
        private readonly SyncVar<float> _h = new SyncVar<float>(0f);
        private readonly SyncVar<bool> _carried = new SyncVar<bool>(false);

        private CCCrewCat _holder, _carrier, _rider;
        private float _hTarget;
        private Transform _look, _platform, _scissor;
        private Transform[] _modelBars;
        private Transform[] _wheelPivots;
        private bool _hasLiftModel;
        private int _liftStages = 3;
        private float _dh;
        private bool _placed;
        private Vector3 _prevShowPos;
        private float _wheelAngle;

        // v170: реальная раскладная лестница на шарнире (лестница (3).prefab: ladder1 + Hinge → ladder2)
        private Transform _ladModel, _ladSideA, _ladSideB, _ladHinge;
        private bool _hasFoldingLadder;
        private Quaternion _ladHingeRest = Quaternion.identity;
        private Vector3 _ladHingeL, _ladFootAL, _ladAxisL;
        private float _ladTurnFolded = -34.7f, _ladTurnUnfolded = 140.3f;
        private float _ladHalfLen = 4.35f;

        // v170: серверное вождение ножничного подъёмника (кот стоит на площадке у пульта и сам доезжает!)
        private NavMeshPath _drivePath;
        private Vector3[] _driveCorners;
        private int _driveIdx;
        private bool _driving, _driveFailed;
        private Vector3 _driveGoal;
        private float _driveGoalYaw;
        private float _driveDeadline;
        private NavMeshObstacle _parkObstacle;
        private readonly RaycastHit[] _ceilHits = new RaycastHit[24];

        private const float LiftModelBase = 0.45f;
        private const float LiftModelMin = 0.72f;
        private const float LiftModelArm = 2.12f;
        private const float LiftModelHalfTrack = 0.59f;
        private const float LiftDriveSpeed = 2.65f;
        private const float LadderLeanDeg = 12f;

        public static readonly List<CCLiftGear> All = new List<CCLiftGear>();
        private void OnEnable() { if (!All.Contains(this)) All.Add(this); }
        private void OnDisable() { All.Remove(this); }

        public bool Free => _holder == null || !_holder.IsServerInitialized;
        public CCCrewCat Holder => _holder;
        /// <summary>Точка, куда встаёт кот на подъёмнике (пол площадки) — мир.</summary>
        public Vector3 PlatformPoint => transform.position + Vector3.up * (PlatformBase + _h.Value);
        /// <summary>Локальное смещение кота-оператора на площадке подъёмника (рядом с пультом, лицом вперёд).</summary>
        public Vector3 DriverLocalOffset => _hasLiftModel ? new Vector3(0.24f, 0.06f, 0.22f) : new Vector3(0.15f, 0.08f, 0.40f);
        public float Height => _h.Value;
        /// <summary>Площадка подъёмника (кот «стоит» на ней, пока едет и поднимается).</summary>
        public Transform PlatformT => _platform != null ? _platform : transform;
        public bool AtTarget => Mathf.Abs(_h.Value - _hTarget) < 0.03f;
        public bool Driving => _driving;
        public bool DriveFailed => _driveFailed;
        public bool HasFoldingLadder => _hasFoldingLadder;
        /// <summary>Полная длина разложенной лестницы (2 секции, м).</summary>
        public float UnfoldedLength => _hasFoldingLadder ? _ladHalfLen * 2f : MaxHeight;
        /// <summary>v171: реальная достижимая высота работы (м) — если лестница физически не достаёт, кот её НЕ берёт!</summary>
        public float RealMaxReach => Kind == GearKind.Ladder
            ? (_hasFoldingLadder ? Mathf.Min(MaxHeight, _ladHalfLen * 2f * Mathf.Cos(LadderLeanDeg * Mathf.Deg2Rad) - 0.5f) : MaxHeight)
            : (_hasLiftModel ? Mathf.Min(MaxHeight + 0.6f, LiftModelBase + LiftModelMin + MaxRealLiftDelta() + 0.6f) : MaxHeight);
        private float PlatformBase => Kind == GearKind.Scissor ? (_hasLiftModel ? LiftModelBase + LiftModelMin : 0.45f) : 0f;

        private void Awake()
        {
            BuildLook();
            if (Kind == GearKind.Scissor)
            {
                _parkObstacle = GetComponent<NavMeshObstacle>();
                if (_parkObstacle == null) _parkObstacle = gameObject.AddComponent<NavMeshObstacle>();
                _parkObstacle.shape = NavMeshObstacleShape.Box;
                _parkObstacle.center = new Vector3(0f, 0.9f, 0f);
                _parkObstacle.size = new Vector3(1.65f, 1.8f, 2.45f);
                _parkObstacle.carving = true;
                _parkObstacle.carveOnlyStationary = true;
            }
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            _pos.Value = transform.position;
            _yaw.Value = transform.eulerAngles.y;
            _h.Value = 0f; _hTarget = 0f;
            _driving = false; _driveFailed = false;
        }

        public override void OnStartNetwork()
        {
            base.OnStartNetwork();
            _placed = false;
            _prevShowPos = transform.position;
        }

        // ───────── сервер ─────────

        public static CCLiftGear Nearest(float needHeight, Vector3 p, float maxDist = 60f)
        {
            CCLiftGear best = null; float bd = maxDist * maxDist;
            foreach (CCLiftGear g in All)
            {
                if (g == null || !g.IsServerInitialized || !g.Free || g.RealMaxReach < needHeight) continue;
                float d = (g.transform.position - p).sqrMagnitude;
                // на малые высоты берём лестницу, на высокие (> 3.5 м) приоритет у ножничного подъёмника; если лестница не достаёт — RealMaxReach её отсекает!
                if (g.Kind == GearKind.Scissor && needHeight <= 2.2f) d *= 2.5f;
                if (g.Kind == GearKind.Ladder && needHeight > 3.5f) d *= 2.5f;
                if (d < bd) { bd = d; best = g; }
            }
            return best;
        }

        public bool ServerReserve(CCCrewCat cat)
        {
            if (!IsServerInitialized || !Free) return false;
            _holder = cat;
            _driving = false;
            _driveFailed = false;
            return true;
        }

        /// <summary>Отпустить: лестница плавно складывается на шарнире, подъёмник опускается (кот сходит, когда площадка внизу).</summary>
        public void ServerRelease(CCCrewCat cat)
        {
            if (_holder != cat) return;
            _carrier = null; _carried.Value = false;
            _driving = false; _driveFailed = false;
            _hTarget = 0f;
            _holder = null;
            if (_parkObstacle != null) _parkObstacle.enabled = true;
        }

        public Vector3 GrabPoint(Vector3 from)
        {
            if (Kind == GearKind.Scissor)
            {
                // вход на площадку подъёмника со стороны ступеньки (слева-сзади) или с ближайшей стороны
                Vector3 stepSide = transform.position - transform.right * 1.15f - transform.forward * 0.45f;
                if (NavMesh.SamplePosition(stepSide, out NavMeshHit nh, 0.9f, NavMesh.AllAreas)) return nh.position;
                Vector3 d = Vector3.ProjectOnPlane(from - transform.position, Vector3.up);
                if (d.sqrMagnitude < 0.01f) d = -transform.forward;
                return transform.position + d.normalized * 1.45f;
            }
            Vector3 dl = Vector3.ProjectOnPlane(from - transform.position, Vector3.up);
            if (dl.sqrMagnitude < 0.01f) dl = -transform.forward;
            return transform.position + dl.normalized * 0.75f;
        }

        /// <summary>Кот взял лестницу (несёт сложенной перед собой) или сел за пульт подъёмника.</summary>
        public void ServerCarry(CCCrewCat cat)
        {
            if (_holder != cat) return;
            _carrier = cat;
            _carried.Value = Kind == GearKind.Ladder;
            _hTarget = 0f;
        }

        /// <summary>v170: кот стоит на площадке ножничного подъёмника и ведёт его по навмешу в точку goal, разворачиваясь лицом к face.</summary>
        public void ServerDriveTo(CCCrewCat cat, Vector3 goal, Vector3 face)
        {
            if (!IsServerInitialized || _holder != cat || Kind != GearKind.Scissor) return;
            _carrier = null;
            _carried.Value = false;
            _hTarget = 0f;
            _driveGoal = SnapGround(goal);
            Vector3 f = Vector3.ProjectOnPlane(face - _driveGoal, Vector3.up);
            _driveGoalYaw = f.sqrMagnitude > 0.001f ? Quaternion.LookRotation(f).eulerAngles.y : _yaw.Value;
            _driving = true;
            _driveFailed = false;
            _driveDeadline = Time.time + 35f;
            if (_parkObstacle != null) _parkObstacle.enabled = false;

            if (_drivePath == null) _drivePath = new NavMeshPath();
            Vector3 start = _pos.Value;
            Vector3 sMesh = NavMesh.SamplePosition(start, out NavMeshHit sh, 2.5f, NavMesh.AllAreas) ? sh.position : start;
            Vector3 gMesh = NavMesh.SamplePosition(_driveGoal, out NavMeshHit gh, 2.5f, NavMesh.AllAreas) ? gh.position : _driveGoal;
            if (NavMesh.CalculatePath(sMesh, gMesh, NavMesh.AllAreas, _drivePath) && _drivePath.corners != null && _drivePath.corners.Length > 0)
            {
                _driveCorners = _drivePath.corners;
                _driveIdx = _driveCorners.Length > 1 ? 1 : 0;
            }
            else
            {
                _driveCorners = new[] { _driveGoal };
                _driveIdx = 0;
            }
        }

        /// <summary>Поставить у места работы: низ в at, «лицом» к face.</summary>
        public void ServerSetDown(Vector3 at, Vector3 face)
        {
            _carrier = null; _carried.Value = false; _driving = false;
            at = SnapGround(at);
            Vector3 f = Vector3.ProjectOnPlane(face - at, Vector3.up);
            _pos.Value = at;
            if (f.sqrMagnitude > 0.001f) _yaw.Value = Quaternion.LookRotation(f).eulerAngles.y;
            if (_parkObstacle != null) _parkObstacle.enabled = true;
        }

        /// <summary>Для подъёмника — высота подъёма (м); для раскладной лестницы — нужная высота работы (автоматически раскладывает шарнир).</summary>
        public void ServerRaise(float h)
        {
            if (Kind == GearKind.Ladder && _hasFoldingLadder)
            {
                // 0 = сложена, 0.35 = стремянка А-образно (до ~3.6 м), 1.0 = полностью разложена в 180° (~8.8 м)!
                _hTarget = h <= 0.05f ? 0f : (h > _ladHalfLen - 0.65f ? 1f : 0.35f);
            }
            else
            {
                float maxReal = Kind == GearKind.Scissor && _hasLiftModel ? MaxRealLiftDelta() : MaxHeight;
                _hTarget = Mathf.Clamp(h, 0f, Mathf.Min(MaxHeight, maxReal));
            }
        }

        public void ServerRide(CCCrewCat cat) { _rider = cat; }

        /// <summary>Точка на ступенях раскладной лестницы на высоте heightAboveBase (с учётом наклона лестницы, чтобы кот не врезался в стойки и балку).</summary>
        public Vector3 LadderClimbPoint(float heightAboveBase)
        {
            Vector3 fwd = Quaternion.Euler(0f, _yaw.Value, 0f) * Vector3.forward;
            float maxH = _hasFoldingLadder ? (_ladHalfLen * 2f * Mathf.Cos(LadderLeanDeg * Mathf.Deg2Rad) - 0.6f) : MaxHeight;
            float clampedH = Mathf.Clamp(heightAboveBase, 0.3f, Mathf.Max(0.5f, maxH));
            float leanForward = _h.Value > 0.5f ? Mathf.Tan(LadderLeanDeg * Mathf.Deg2Rad) * clampedH : 0f;
            // кот стоит ПЕРЕД ступеньками (чуть позади плоскости лестницы по -fwd), лицом к балке (+fwd)
            return _pos.Value + fwd * (leanForward - 0.28f) + Vector3.up * clampedH;
        }

        private float MaxRealLiftDelta()
        {
            // честная максимальная высота подъёма без растягивания плеча (sin max ~ 0.90)
            float maxH = _liftStages * LiftModelArm * 0.90f;
            return Mathf.Max(0.5f, maxH - LiftModelMin);
        }

        private Vector3 SnapGround(Vector3 at)
        {
            if (Physics.Raycast(at + Vector3.up * 1.4f, Vector3.down, out RaycastHit rh, 3.0f, ~0, QueryTriggerInteraction.Ignore))
                at.y = rh.point.y;
            else if (CCCrewNavMesh.HasRoofFloorY && Mathf.Abs(at.y - CCCrewNavMesh.LastRoofFloorY) < 1.2f)
                at.y = CCCrewNavMesh.LastRoofFloorY;
            return at;
        }

        private bool CeilingBlocked(float nextH)
        {
            if (Kind != GearKind.Scissor || _platform == null) return false;
            float curDeckY = _pos.Value.y + LiftModelBase + LiftModelMin + _h.Value;
            float step = Mathf.Max(0.15f, nextH - _h.Value);
            Vector3 center = new Vector3(_pos.Value.x, curDeckY + 0.95f, _pos.Value.z);
            Vector3 half = new Vector3(0.76f, 0.35f, 1.05f);
            Quaternion rot = Quaternion.Euler(0f, _yaw.Value, 0f);
            int n = Physics.BoxCastNonAlloc(center, half, Vector3.up, _ceilHits, rot, step + 0.35f, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Collider c = _ceilHits[i].collider;
                if (c == null || c.transform.IsChildOf(transform)) continue;
                if (c.GetComponentInParent<CCCrewCat>() != null) continue;
                Rigidbody rb = c.attachedRigidbody;
                if (rb != null && !rb.isKinematic) continue;
                return true;
            }
            return false;
        }

        private void Update()
        {
            if (IsServerInitialized) ServerStep();
            Show();
        }

        private void ServerStep()
        {
            float dt = Time.deltaTime;
            if (_driving)
            {
                if (_holder == null || !_holder.IsServerInitialized || Time.time > _driveDeadline)
                {
                    _driving = false; _driveFailed = true;
                    if (_parkObstacle != null) _parkObstacle.enabled = true;
                }
                else
                {
                    Vector3 cur = _pos.Value;
                    Vector3 target = (_driveCorners != null && _driveIdx < _driveCorners.Length) ? _driveCorners[_driveIdx] : _driveGoal;
                    Vector3 flat = new Vector3(target.x - cur.x, 0f, target.z - cur.z);
                    float dist = flat.magnitude;
                    if (dist < 0.28f)
                    {
                        if (_driveCorners != null && _driveIdx < _driveCorners.Length - 1)
                        {
                            _driveIdx++;
                        }
                        else
                        {
                            // доехали — плавно доворачиваем лицом к балке
                            _pos.Value = SnapGround(_driveGoal);
                            float nextYaw = Mathf.MoveTowardsAngle(_yaw.Value, _driveGoalYaw, 110f * dt);
                            _yaw.Value = nextYaw;
                            if (Mathf.Abs(Mathf.DeltaAngle(nextYaw, _driveGoalYaw)) < 2f)
                            {
                                _driving = false;
                                if (_parkObstacle != null) _parkObstacle.enabled = true;
                            }
                        }
                    }
                    else
                    {
                        Vector3 dir = flat / dist;
                        float wantYaw = Quaternion.LookRotation(dir).eulerAngles.y;
                        float yawNow = Mathf.MoveTowardsAngle(_yaw.Value, wantYaw, 115f * dt);
                        _yaw.Value = yawNow;
                        float align = Mathf.Clamp01(Vector3.Dot(Quaternion.Euler(0f, yawNow, 0f) * Vector3.forward, dir));
                        float move = LiftDriveSpeed * Mathf.Lerp(0.35f, 1f, align) * dt;
                        Vector3 next = cur + dir * Mathf.Min(move, dist);
                        next = SnapGround(next);
                        _pos.Value = next;
                    }
                }
            }
            else if (_carrier != null)
            {
                if (!_carrier) { _carrier = null; _carried.Value = false; }
                else if (Kind == GearKind.Ladder)
                {
                    Transform c = _carrier.transform;
                    _pos.Value = c.position;
                    _yaw.Value = c.eulerAngles.y;
                }
            }

            float sp = Kind == GearKind.Ladder ? (_hasFoldingLadder ? 1.1f : Mathf.Max(2.6f, LiftSpeed * 1.4f)) : LiftSpeed;
            if (Mathf.Abs(_h.Value - _hTarget) > 0.001f)
            {
                float nextH = Mathf.MoveTowards(_h.Value, _hTarget, sp * dt);
                if (Kind == GearKind.Scissor && nextH > _h.Value && CeilingBlocked(nextH))
                {
                    // упёрлись в балку/потолок — останавливаемся ровно ниже балки, не проходя сквозь сталь!
                    _hTarget = _h.Value;
                }
                else
                {
                    _h.Value = nextH;
                }
            }
            if (_rider != null)
            {
                if (!_rider || (_holder != _rider && _h.Value <= 0.01f))
                {
                    if (_rider)
                    {
                        _rider.ServerDetach();
                        // сходим рядом с подъёмником на твёрдый навмеш
                        Vector3 exit = GrabPoint(_rider.Position);
                        if (NavMesh.SamplePosition(exit, out NavMeshHit eh, 1.4f, NavMesh.AllAreas))
                            _rider.ServerPlace(eh.position);
                    }
                    _rider = null;
                }
            }
        }

        // ───────── вид (у всех) ─────────

        private void Show()
        {
            float dt = Time.deltaTime;
            float k = IsServerInitialized ? 1f : (1f - Mathf.Exp(-14f * dt));
            Vector3 p = _pos.Value;
            if (!_placed && IsClientInitialized == false && !IsServerInitialized) return;
            if (!_placed) { transform.position = p; _prevShowPos = p; _placed = true; }
            transform.position = Vector3.Lerp(transform.position, p, k);
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.Euler(0f, _yaw.Value, 0f), k);
            _dh = Mathf.Lerp(_dh, _h.Value, k);

            // вращаем колёса подъёмника пропорционально пройденному пути
            if (Kind == GearKind.Scissor && _wheelPivots != null)
            {
                Vector3 delta = transform.position - _prevShowPos; delta.y = 0f;
                float moved = Vector3.Dot(delta, transform.forward);
                if (Mathf.Abs(moved) > 0.0005f)
                {
                    _wheelAngle += (moved / 0.26f) * Mathf.Rad2Deg;
                    Quaternion wRot = Quaternion.Euler(_wheelAngle, 0f, 0f);
                    for (int i = 0; i < _wheelPivots.Length; i++)
                        if (_wheelPivots[i] != null) _wheelPivots[i].localRotation = wRot;
                }
            }
            _prevShowPos = transform.position;

            if (_look == null) return;
            if (Kind == GearKind.Ladder)
            {
                if (_hasFoldingLadder && _ladModel != null && _ladHinge != null)
                {
                    // v170: НИКАКОГО растягивания по Y! Реальный шарнир складывает/раскладывает 2 половины лестницы!
                    _look.localScale = Vector3.one;
                    float u = _carried.Value ? 0f : Mathf.Clamp01(_dh);
                    float turn;
                    if (u <= 0.35f)
                        turn = Mathf.Lerp(_ladTurnFolded, 0f, u / 0.35f);
                    else
                        turn = Mathf.Lerp(0f, _ladTurnUnfolded, (u - 0.35f) / 0.65f);
                    _ladHinge.localRotation = _ladHingeRest * Quaternion.AngleAxis(turn, Vector3.right);

                    if (_carried.Value)
                    {
                        // как у игрока (FoldingLadderItem.UpdateHeldPose): сложена, вертикально с лёгким наклоном СПЕРЕДИ-СПРАВА от кота!
                        Vector3 dir = Quaternion.AngleAxis(12f, Vector3.right) * Vector3.up;
                        Quaternion rot = LadderRootRotation(dir, Vector3.right);
                        Vector3 foot = new Vector3(0.36f, 0.14f, 0.56f);
                        Vector3 pos = LadderRootPosition(foot, rot);
                        _ladModel.localRotation = Quaternion.Slerp(_ladModel.localRotation, rot, k);
                        _ladModel.localPosition = Vector3.Lerp(_ladModel.localPosition, pos, k);
                    }
                    else
                    {
                        // поставлена: в сложенном / А-виде стоит прямо, при раскладывании в 180° — опирается вперёд на ~12° к балке!
                        float lean = u > 0.35f ? Mathf.Lerp(0f, LadderLeanDeg, (u - 0.35f) / 0.65f) : 0f;
                        Vector3 dir = Quaternion.AngleAxis(lean, Vector3.right) * Vector3.up;
                        Quaternion rot = LadderRootRotation(dir, Vector3.right);
                        Vector3 pos = LadderRootPosition(Vector3.zero, rot);
                        _ladModel.localRotation = Quaternion.Slerp(_ladModel.localRotation, rot, k);
                        _ladModel.localPosition = Vector3.Lerp(_ladModel.localPosition, pos, k);
                    }
                    _look.localPosition = Vector3.zero;
                    _look.localRotation = Quaternion.identity;
                }
                else
                {
                    float baseH = 2.3f;
                    float targetScaleY = _carried.Value ? 1f : Mathf.Max(1f, (baseH + _dh) / baseH);
                    _look.localScale = Vector3.Lerp(_look.localScale, new Vector3(1f, targetScaleY, 1f), k);
                    Quaternion want = _carried.Value ? Quaternion.Euler(12f, 0f, 0f) : Quaternion.identity;
                    _look.localRotation = Quaternion.Slerp(_look.localRotation, want, k);
                    _look.localPosition = Vector3.Lerp(_look.localPosition, _carried.Value ? new Vector3(0.35f, 0.15f, 0.55f) : Vector3.zero, k);
                }
            }
            else if (_platform != null)
            {
                if (_hasLiftModel)
                {
                    // v170: ЧЕСТНАЯ кинематика ножниц (как в CCScissorLiftVehicle.DrawPose) — постоянная длина плеча 2.12 м, БЕЗ растягивания!
                    float maxReal = LiftModelMin + MaxRealLiftDelta();
                    float liftH = Mathf.Clamp(LiftModelMin + _dh, LiftModelMin, maxReal);
                    _platform.localPosition = new Vector3(0f, LiftModelBase + liftH, 0f);
                    if (_modelBars != null)
                    {
                        float dy = liftH / _liftStages;
                        float arm = LiftModelArm;                                           // строго постоянная длина рычага!
                        float span = Mathf.Sqrt(Mathf.Max(0.06f, arm * arm - dy * dy));
                        int count = Mathf.Min(_modelBars.Length, _liftStages * 4);
                        for (int i = 0; i < count; i++)
                        {
                            Transform bar = _modelBars[i];
                            if (bar == null) continue;
                            int stage = i / 4;
                            float side = (i % 4) < 2 ? -1f : 1f;
                            bool crossing = (i % 2) != 0;
                            float x = side * LiftModelHalfTrack + (crossing ? 0.038f : -0.038f);
                            float z = (crossing ? 1f : -1f) * span * 0.5f;
                            Vector3 a = new Vector3(x, LiftModelBase + stage * dy, z);
                            Vector3 b = new Vector3(x, LiftModelBase + (stage + 1) * dy, -z);
                            bar.localPosition = (a + b) * 0.5f;
                            bar.localRotation = Quaternion.FromToRotation(Vector3.up, b - a);
                            bar.localScale = new Vector3(0.072f, arm + 0.06f, 0.115f);
                        }
                    }
                }
                else
                {
                    _platform.localPosition = new Vector3(0f, 0.45f + _dh, 0f);
                    if (_scissor != null) _scissor.localScale = new Vector3(1f, Mathf.Max(0.02f, _dh + 0.05f), 1f);
                }
            }
        }

        // ───────── геометрия раскладной лестницы (адаптация FoldingLadderItem) ─────────

        private void InitFoldingLadder(Transform model)
        {
            _hasFoldingLadder = false;
            _ladModel = model;
            _ladHinge = FindDeep(model, "Hinge");
            _ladSideA = FindDeep(model, "ladder1");
            _ladSideB = FindDeep(model, "ladder2");
            if (_ladHinge == null || _ladSideA == null || _ladSideB == null || !_ladSideB.IsChildOf(_ladHinge)) return;

            _ladHingeRest = _ladHinge.localRotation;
            Vector3 cA = MeshBoxCenter(_ladSideA), cB = MeshBoxCenter(_ladSideB);
            Vector3 hW = _ladHinge.position;
            Vector3 footAW = 2f * cA - hW;
            Vector3 footBW = 2f * cB - hW;
            Vector3 axisW = _ladHinge.TransformDirection(Vector3.right).normalized;

            _ladHingeL = model.InverseTransformPoint(hW);
            _ladFootAL = model.InverseTransformPoint(footAW);
            _ladAxisL = model.InverseTransformDirection(axisW).normalized;
            _ladHalfLen = (hW - footAW).magnitude;

            Vector3 dA = footAW - hW, dB = footBW - hW;
            float angle0 = Vector3.Angle(dA, dB);
            float sign = Vector3.Angle(dA, Quaternion.AngleAxis(2f, axisW) * dB) > angle0 ? 1f : -1f;
            _ladTurnFolded = sign * (5f - angle0);
            _ladTurnUnfolded = sign * (180f - angle0);
            _hasFoldingLadder = true;

            // по умолчанию на земле стоит аккуратно сложенной
            _ladHinge.localRotation = _ladHingeRest * Quaternion.AngleAxis(_ladTurnFolded, Vector3.right);
            Quaternion rot0 = LadderRootRotation(Vector3.up, Vector3.right);
            model.localRotation = rot0;
            model.localPosition = LadderRootPosition(Vector3.zero, rot0);
        }

        private static Vector3 MeshBoxCenter(Transform side)
        {
            bool any = false;
            Vector3 min = Vector3.zero, max = Vector3.zero;
            foreach (MeshFilter mf in side.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                Bounds b = mf.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = mf.transform.TransformPoint(b.center + Vector3.Scale(b.extents,
                        new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
                    if (!any) { min = max = corner; any = true; }
                    else { min = Vector3.Min(min, corner); max = Vector3.Max(max, corner); }
                }
            }
            return any ? (min + max) * 0.5f : side.position;
        }

        private Quaternion LadderRootRotation(Vector3 dir, Vector3 right)
        {
            Vector3 u = (_ladHingeL - _ladFootAL).normalized;
            Vector3 w = Vector3.ProjectOnPlane(_ladAxisL, u).normalized;
            Quaternion local = Quaternion.LookRotation(w, u);
            Quaternion world = Quaternion.LookRotation(right, dir);
            return world * Quaternion.Inverse(local);
        }

        private Vector3 LadderRootPosition(Vector3 footLocal, Quaternion rot) =>
            footLocal - rot * Vector3.Scale(_ladModel.localScale, _ladFootAL);

        private static Transform FindDeep(Transform root, string exactName)
        {
            if (root == null) return null;
            if (root.name == exactName) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform r = FindDeep(root.GetChild(i), exactName);
                if (r != null) return r;
            }
            return null;
        }

        private void BuildLook()
        {
            Transform old = transform.Find("Вид");
            if (old != null) Destroy(old.gameObject);
            _look = new GameObject("Вид").transform;
            _look.SetParent(transform, false);
            _hasLiftModel = false;
            _hasFoldingLadder = false;
            _modelBars = null;
            _wheelPivots = null;
            _platform = null;
            _scissor = null;
            if (Kind == GearKind.Ladder)
            {
                CCToolKit kit = CCToolKit.Active;
                if (kit != null && kit.Ladder != null)
                {
                    GameObject m = Instantiate(kit.Ladder, _look, false);
                    foreach (Collider c in m.GetComponentsInChildren<Collider>(true)) Destroy(c);
                    foreach (Rigidbody rb in m.GetComponentsInChildren<Rigidbody>(true)) Destroy(rb);
                    InitFoldingLadder(m.transform);
                    return;
                }
                Color al = new Color(0.78f, 0.8f, 0.83f), orange = new Color(1f, 0.5f, 0.1f);
                float H = MaxHeight + 0.4f, w = 0.5f, spread = 0.35f;
                for (int s = -1; s <= 1; s += 2)
                {
                    CCToolKit.Block(_look, PrimitiveType.Cube, new Vector3(s * w * 0.5f, H * 0.5f, -spread * 0.5f), new Vector3(0.05f, H, 0.05f), al, new Vector3(-8f, 0f, 0f));
                    CCToolKit.Block(_look, PrimitiveType.Cube, new Vector3(s * w * 0.5f, H * 0.5f, spread * 0.5f), new Vector3(0.05f, H, 0.05f), al, new Vector3(8f, 0f, 0f));
                }
                for (float y = 0.3f; y < H - 0.2f; y += 0.3f)
                    CCToolKit.Block(_look, PrimitiveType.Cube, new Vector3(0f, y, -spread * 0.5f + (y / H) * spread * 0.5f), new Vector3(w, 0.03f, 0.08f), al);
                CCToolKit.Block(_look, PrimitiveType.Cube, new Vector3(0f, H, 0f), new Vector3(w + 0.06f, 0.05f, 0.25f), orange);
            }
            else
            {
                CCToolKit kit = CCToolKit.Active;
                if (kit != null && kit.ScissorLift != null)
                {
                    GameObject m = Instantiate(kit.ScissorLift, _look, false);
                    foreach (Collider c in m.GetComponentsInChildren<Collider>(true)) Destroy(c);
                    foreach (Rigidbody rb in m.GetComponentsInChildren<Rigidbody>(true)) Destroy(rb);
                    Transform plat = FindDeep(m.transform, "Platform");
                    if (plat != null)
                    {
                        _platform = plat;
                        // v170: подбираем нужное число РЕАЛЬНЫХ секций ножниц (по 2.12 м каждая) под MaxHeight — рычаги никогда не растягиваются!
                        _liftStages = MaxHeight > 5.45f ? Mathf.Clamp(Mathf.CeilToInt((LiftModelMin + MaxHeight) / (LiftModelArm * 0.88f)), 3, 6) : 3;
                        _modelBars = new Transform[_liftStages * 4];
                        for (int i = 0; i < 12; i++) _modelBars[i] = FindDeep(m.transform, "ScissorBar" + i);
                        // если секций больше 3 — клонируем дополнительные реальные X-секции из первых 4 рычагов
                        for (int st = 3; st < _liftStages; st++)
                        {
                            for (int b = 0; b < 4; b++)
                            {
                                Transform tmpl = _modelBars[b];
                                if (tmpl == null) continue;
                                GameObject clone = Instantiate(tmpl.gameObject, tmpl.parent, false);
                                clone.name = "ScissorBar" + (st * 4 + b);
                                _modelBars[st * 4 + b] = clone.transform;
                            }
                        }
                        _wheelPivots = new[]
                        {
                            FindDeep(m.transform, "WheelPivot_Wheel_0_0"),
                            FindDeep(m.transform, "WheelPivot_Wheel_0_1"),
                            FindDeep(m.transform, "WheelPivot_Wheel_1_0"),
                            FindDeep(m.transform, "WheelPivot_Wheel_1_1")
                        };
                        _hasLiftModel = true;
                        return;
                    }
                    Destroy(m);
                }
                Color yel = new Color(1f, 0.72f, 0.05f), dark = new Color(0.15f, 0.15f, 0.17f), grey = new Color(0.5f, 0.52f, 0.55f);
                CCToolKit.Block(_look, PrimitiveType.Cube, new Vector3(0f, 0.25f, 0f), new Vector3(0.9f, 0.3f, 1.8f), yel);
                for (int i = 0; i < 4; i++)
                    CCToolKit.Block(_look, PrimitiveType.Cylinder, new Vector3((i & 1) == 0 ? -0.42f : 0.42f, 0.12f, (i & 2) == 0 ? -0.65f : 0.65f), new Vector3(0.24f, 0.05f, 0.24f), dark, new Vector3(0f, 0f, 90f));
                _scissor = new GameObject("Ножницы").transform;
                _scissor.SetParent(_look, false);
                _scissor.localPosition = new Vector3(0f, 0.4f, 0f);
                for (int s = -1; s <= 1; s += 2)
                {
                    CCToolKit.Block(_scissor, PrimitiveType.Cube, new Vector3(s * 0.38f, 0.5f, 0f), new Vector3(0.05f, 1.1f, 0.06f), grey, new Vector3(55f, 0f, 0f));
                    CCToolKit.Block(_scissor, PrimitiveType.Cube, new Vector3(s * 0.38f, 0.5f, 0f), new Vector3(0.05f, 1.1f, 0.06f), grey, new Vector3(-55f, 0f, 0f));
                }
                _platform = new GameObject("Площадка").transform;
                _platform.SetParent(_look, false);
                _platform.localPosition = new Vector3(0f, 0.45f, 0f);
                CCToolKit.Block(_platform, PrimitiveType.Cube, new Vector3(0f, 0.03f, 0f), new Vector3(0.95f, 0.06f, 1.85f), dark);
                for (int s = -1; s <= 1; s += 2)
                {
                    CCToolKit.Block(_platform, PrimitiveType.Cube, new Vector3(s * 0.46f, 0.55f, 0f), new Vector3(0.04f, 0.04f, 1.85f), yel);
                    CCToolKit.Block(_platform, PrimitiveType.Cube, new Vector3(0f, 0.55f, s * 0.9f), new Vector3(0.95f, 0.04f, 0.04f), yel);
                }
                CCToolKit.Block(_platform, PrimitiveType.Cube, new Vector3(0.3f, 0.45f, 0.8f), new Vector3(0.25f, 0.3f, 0.12f), dark);
            }
        }

        private void OnDrawGizmos()
        {
            Gizmos.color = Kind == GearKind.Ladder ? new Color(0.8f, 0.8f, 0.85f) : new Color(1f, 0.72f, 0.05f);
            Gizmos.DrawWireCube(transform.position + Vector3.up * (Kind == GearKind.Ladder ? 1.1f : 0.4f),
                Kind == GearKind.Ladder ? new Vector3(0.5f, 2.2f, 0.4f) : new Vector3(0.9f, 0.8f, 1.8f));
        }
    }
}
