using System;
using System.Collections.Generic;
using FishNet.Object;
using UnityEngine;
using UnityEngine.AI;

namespace CatCooks.Crews
{
    /// <summary>
    /// v173. ЭКИПАЖ АВТОКРАНА (2 кота на «Автокран Workshop»):
    ///  • Кот 1 (DriverCat) — сидит ровно на водительском кресле SEAT1 за рулём, объезжает стены/колонны/технику
    ///    (BoxCast всего габарита шасси), выходит к рычагу и выставляет/задвигает опоры (аутригеры).
    ///  • Кот 2 (OperatorCat) — сидит ровно на операторском кресле SEAT1.002 между двумя джойстиками,
    ///    плавно и безопасно управляет стрелой и крюком (без рывков!).
    ///  • Строповка: 4 видимых жгута строповки от крюка к углам банки бетона + мягкое затухающее покачивание маятника!
    /// Если в кабину садится игрок — коты мгновенно уступают управление.
    /// </summary>
    [DisallowMultipleComponent, RequireComponent(typeof(NetworkObject))]
    public sealed class CCMobileCraneCrew : NetworkBehaviour
    {
        [Header("Техника (Автокран Workshop)")]
        public CCWorkshopCraneChassis Chassis;
        public CraneState State;
        public CraneOperatorSeat OperatorSeat;
        public CCMobileCraneWinch Winch;
        public CCCranePadHandle DeployHandle;
        public CCCranePadHandle RetractHandle;

        [Header("Экипаж (2 кота)")]
        public CCCrewCat DriverCat;
        public CCCrewCat OperatorCat;

        [Header("Параметры")]
        public float DriveSpeed = 2.4f;
        public float MaxBoomReach = 14.5f;
        public float MinBoomReach = 3.8f;
        public bool Log = true;

        public static CCMobileCraneCrew Active { get; private set; }

        private enum JobPhase : byte
        {
            Idle,
            DriverToRetractLever,
            RetractingPads,
            DriverToCab,
            DrivingTruck,
            DriverToDeployLever,
            DeployingPads,
            OperatorToCab,
            AimCargo,
            LowerCargo,
            AttachStraps,
            HoistCargo,
            SwingDrop,
            LowerDrop,
            RetractHook
        }

        private struct CraneTask
        {
            public Transform Cargo;
            public Vector3 DropPos;
            public Action OnDone;
            public string Label;
        }

        private readonly Queue<CraneTask> _queue = new Queue<CraneTask>();
        private CraneTask _cur;
        private bool _hasTask;
        private JobPhase _phase;
        private float _until, _phaseStart;

        // навигация автокрана с проверкой габарита (без проезда сквозь стены/машины!)
        private NavMeshPath _drivePath;
        private Vector3[] _driveCorners;
        private int _driveIdx;
        private Vector3 _driveGoal;
        private float _driveGoalYaw;
        private float _chassisGroundOff;
        private float _driveBlockedT;
        private Rigidbody _chassisRb;
        private bool _chassisWasKinematic;
        private bool _chassisKinSaved;
        private float _driveYawVel;
        private float _driveSpeedCur;
        private Vector3 _steerAvoidDir;
        private float _steerAvoidUntil;
        private readonly RaycastHit[] _groundHits = new RaycastHit[16];
        private readonly RaycastHit[] _driveHits = new RaycastHit[24];
        private readonly Collider[] _clearHits = new Collider[24];

        // плавная динамика стрелы и крюка (SmoothDamp, без резких рывков!)
        private float _aiRot, _aiPitch = 30f, _aiExt = 0.15f, _aiHook = 1.0f;
        private float _velRot, _velPitch, _velExt, _velHook;

        // строповка + мягкий физический маятник банки на жгутах
        private bool _cargoHooked;
        private Rigidbody _cargoRb;
        private bool _cargoWasKinematic;
        private float _cargoPivotToBottom = 1.05f;
        private float _cargoPivotToTop = 0.08f;
        private float _hookTipDrop = 0.92f;
        private Vector3 _prevHookPos, _prevHookVel;
        private Vector2 _swingDeg, _swingVel;
        private float _cargoBaseYaw;

        // визуальные 4 жгута строповки (на всех клиентах)
        private Transform _strapCargo;
        private LineRenderer[] _strapLines;
        private Vector3[] _strapLocalCorners;
        private static Material s_strapMat;

        // точные локальные точки реальных кресел (измерены в Автокран Workshop, чуть глубже к спинке чтобы ноги не торчали)
        private static readonly Vector3 DriverSeatLocal = new Vector3(-0.73f, 1.90f, 2.50f);
        private static readonly Vector3 PassengerSeatLocal = new Vector3(0.73f, 1.90f, 2.50f);
        private static readonly Vector3 OperatorSeatLocal = new Vector3(-0.65f, 1.40f, -0.86f);

        public bool Busy => _hasTask || _phase != JobPhase.Idle;

        private void OnEnable() { if (Active == null) Active = this; }
        private void OnDisable()
        {
            RestoreChassisPhysics();
            if (Active == this) Active = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { Active = null; s_strapMat = null; }

        private void Awake() { AutoWire(); }

        public void AutoWire()
        {
            if (Chassis == null) Chassis = FindFirstObjectByType<CCWorkshopCraneChassis>();
            if (Chassis != null)
            {
                if (State == null) State = Chassis.GetComponent<CraneState>();
                if (OperatorSeat == null) OperatorSeat = Chassis.GetComponent<CraneOperatorSeat>();
                if (Winch == null) Winch = Chassis.GetComponent<CCMobileCraneWinch>();
                if (DeployHandle == null || RetractHandle == null)
                {
                    foreach (CCCranePadHandle h in Chassis.GetComponentsInChildren<CCCranePadHandle>(true))
                    {
                        if (h.deploy && DeployHandle == null) DeployHandle = h;
                        if (!h.deploy && RetractHandle == null) RetractHandle = h;
                    }
                }
            }
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            AutoWire();
            if (Chassis != null)
            {
                float gY = GroundY(Chassis.transform.position);
                _chassisGroundOff = Mathf.Clamp(Chassis.transform.position.y - gY, -0.35f, 0.5f);
            }
            if (OperatorSeat != null)
            {
                _aiRot = OperatorSeat.CurrentRotate;
                _aiPitch = Mathf.Clamp(OperatorSeat.CurrentPitch, 20f, 55f);
                _aiExt = OperatorSeat.CurrentExtend;
                _aiHook = OperatorSeat.CurrentHook;
            }
        }

        /// <summary>Сервер: поставить в очередь перенос груза/банки бетона автокраном к dropPos.</summary>
        public bool ServerRequestRelocate(Transform cargo, Vector3 dropPos, string label = "груз", Action onDone = null)
        {
            if (!IsServerInitialized || cargo == null || Chassis == null || State == null || OperatorSeat == null) return false;
            if (_hasTask && _cur.Cargo == cargo) return true;
            foreach (CraneTask t in _queue) if (t.Cargo == cargo) return true;
            _queue.Enqueue(new CraneTask { Cargo = cargo, DropPos = dropPos, Label = label, OnDone = onDone });
            if (Log) Debug.Log($"[Автокран] заявка: перенести «{label}» в {dropPos:F1}", this);
            return true;
        }

        private void Update()
        {
            if (IsServerInitialized && Chassis != null && State != null && OperatorSeat != null)
            {
                if (Chassis.HasDriver || OperatorSeat.HasDriver)
                {
                    YieldToPlayer();
                }
                else if (!_hasTask)
                {
                    if (_queue.Count > 0)
                    {
                        _cur = _queue.Dequeue();
                        _hasTask = true;
                        StartTask();
                    }
                    else
                    {
                        IdleCrew();
                    }
                }
                else if (_cur.Cargo == null)
                {
                    FinishTask(false);
                }
                else
                {
                    StepTask(Time.deltaTime, Time.time);
                }
            }
        }

        private void LateUpdate()
        {
            UpdateStrapVisuals();
        }

        private void SetChassisAiKinematic(bool on)
        {
            if (Chassis == null) return;
            if (_chassisRb == null) _chassisRb = Chassis.GetComponent<Rigidbody>();
            if (_chassisRb == null) return;
            if (on)
            {
                if (!_chassisKinSaved) { _chassisWasKinematic = _chassisRb.isKinematic; _chassisKinSaved = true; }
                if (!_chassisRb.isKinematic)
                {
                    _chassisRb.linearVelocity = Vector3.zero;
                    _chassisRb.angularVelocity = Vector3.zero;
                }
                _chassisRb.isKinematic = true;
            }
            else
            {
                RestoreChassisPhysics();
            }
        }

        private void RestoreChassisPhysics()
        {
            if (_chassisRb != null && _chassisKinSaved)
            {
                _chassisRb.isKinematic = _chassisWasKinematic;
                if (!_chassisRb.isKinematic)
                {
                    _chassisRb.linearVelocity = Vector3.zero;
                    _chassisRb.angularVelocity = Vector3.zero;
                }
                _chassisKinSaved = false;
            }
        }

        private void YieldToPlayer()
        {
            Chassis.AiDriving = false;
            Chassis.aiVisualOverride = false;
            RestoreChassisPhysics();
            ReleaseCargo();
            if (DriverCat != null && DriverCat.Attached) DriverCat.ServerDetach();
            if (OperatorCat != null && OperatorCat.Attached) OperatorCat.ServerDetach();
        }

        private void IdleCrew()
        {
            Chassis.AiDriving = false;
            Chassis.aiVisualOverride = false;
            RestoreChassisPhysics();
            if (DriverCat != null && !DriverCat.Attached && !DriverCat.Moving)
            {
                Vector3 spot = SafeOutsideCrane(-3.2f, 1.5f);
                if ((DriverCat.Position - spot).sqrMagnitude > 3.2f * 3.2f)
                    DriverCat.GoTo(spot);
                else
                {
                    DriverCat.ServerSetActivity(CCCrewActivity.Inspect);
                    DriverCat.FaceTo(Chassis.transform.position);
                    DriverCat.Status = "водитель автокрана (ждёт вызов)";
                }
            }
            if (OperatorCat != null && !OperatorCat.Attached && !OperatorCat.Moving)
            {
                Vector3 spot = SafeOutsideCrane(3.2f, -1.0f);
                if ((OperatorCat.Position - spot).sqrMagnitude > 3.2f * 3.2f)
                    OperatorCat.GoTo(spot);
                else
                {
                    OperatorCat.ServerSetActivity(CCCrewActivity.Idle);
                    OperatorCat.FaceTo(Chassis.transform.position);
                    OperatorCat.Status = "оператор автокрана (ждёт вызов)";
                }
            }
        }

        private void StartTask()
        {
            _phaseStart = Time.time;
            _velRot = _velPitch = _velExt = _velHook = 0f;
            Vector3 mid = (_cur.Cargo.position + _cur.DropPos) * 0.5f;
            Vector3 cPos = Chassis.transform.position;
            float dCargo = FlatDist(cPos, _cur.Cargo.position);
            float dDrop = FlatDist(cPos, _cur.DropPos);
            bool needDrive = dCargo > MaxBoomReach - 1.5f || dDrop > MaxBoomReach - 1.5f || dCargo < MinBoomReach;

            if (needDrive)
            {
                _driveGoal = PickParkSpot(mid, _cur.Cargo.position, _cur.DropPos, out _driveGoalYaw);
                if (State.IsDeployed)
                {
                    EnterPhase(JobPhase.DriverToRetractLever);
                    SendDriverToLever(RetractHandle, "идёт к рычагу задвинуть опоры");
                }
                else
                {
                    EnterPhase(JobPhase.DriverToCab);
                    SendDriverToCab();
                }
            }
            else if (!State.IsDeployed)
            {
                EnterPhase(JobPhase.DriverToDeployLever);
                SendDriverToLever(DeployHandle, "идёт поставить автокран на опоры");
            }
            else
            {
                EnterPhase(JobPhase.OperatorToCab);
                SendOperatorToCab();
            }
        }

        private void EnterPhase(JobPhase p)
        {
            _phase = p;
            _phaseStart = Time.time;
        }

        private void KeepSeatedFacing()
        {
            if (DriverCat != null && DriverCat.Attached)
            {
                DriverCat.FaceTo(Chassis.transform.position + Chassis.transform.forward * 10f);
                DriverCat.ServerSetActivity(CCCrewActivity.LiftDrive);
            }
            if (OperatorCat != null && OperatorCat.Attached)
            {
                if (_phase == JobPhase.DrivingTruck)
                {
                    OperatorCat.FaceTo(Chassis.transform.position + Chassis.transform.forward * 10f);
                    OperatorCat.ServerSetActivity(CCCrewActivity.Idle);
                }
                else
                {
                    Transform tw = OperatorSeat.TowerBase != null ? OperatorSeat.TowerBase : Chassis.transform;
                    OperatorCat.FaceTo(tw.position + tw.forward * 10f);
                    OperatorCat.ServerSetActivity(CCCrewActivity.LiftDrive);
                }
            }
        }

        private void StepTask(float dt, float now)
        {
            KeepSeatedFacing();

            switch (_phase)
            {
                case JobPhase.DriverToRetractLever:
                    if (DriverCat == null || DriverCat.Arrived || DriverCat.LostPath ||
                        FlatDist(DriverCat.Position, LeverPos(RetractHandle)) < 2.35f || now - _phaseStart > 8f)
                    {
                        if (DriverCat != null)
                        {
                            DriverCat.Stop();
                            DriverCat.FaceTo(LeverPos(RetractHandle));
                            DriverCat.ServerSetActivity(CCCrewActivity.ToolUp);
                            DriverCat.Status = "задвигает опоры рычагом";
                        }
                        _until = now + 1.0f;
                        EnterPhase(JobPhase.RetractingPads);
                    }
                    break;

                case JobPhase.RetractingPads:
                    if (now < _until) return;
                    if (State.IsDeployed) State.ServerToggle();
                    if (now < _until + 1.2f) return;
                    EnterPhase(JobPhase.DriverToCab);
                    SendDriverToCab();
                    break;

                case JobPhase.DriverToCab:
                {
                    Vector3 cabDoor = SafeOutsideCrane(-3.0f, 2.2f);
                    if (DriverCat == null || DriverCat.Arrived || DriverCat.LostPath ||
                        FlatDist(DriverCat.Position, cabDoor) < 2.4f || now - _phaseStart > 8f)
                    {
                        if (DriverCat != null)
                        {
                            DriverCat.Stop();
                            DriverCat.ServerAttach(Chassis.transform, DriverSeatLocal, cabDoor);
                            DriverCat.FaceTo(Chassis.transform.position + Chassis.transform.forward * 10f);
                            DriverCat.ServerSetActivity(CCCrewActivity.LiftDrive);
                            DriverCat.Status = "ведёт автокран из кабины";
                        }
                        if (OperatorCat != null && !OperatorCat.Attached)
                        {
                            OperatorCat.Stop();
                            OperatorCat.ServerAttach(Chassis.transform, PassengerSeatLocal, SafeOutsideCrane(3.0f, 2.2f));
                            OperatorCat.FaceTo(Chassis.transform.position + Chassis.transform.forward * 10f);
                            OperatorCat.ServerSetActivity(CCCrewActivity.Idle);
                            OperatorCat.Status = "едет в кабине автокрана";
                        }
                        StartDrive(_driveGoal);
                        EnterPhase(JobPhase.DrivingTruck);
                    }
                    break;
                }

                case JobPhase.DrivingTruck:
                    if (StepDrive(dt) || now - _phaseStart > 28f)
                    {
                        Chassis.AiDriving = false;
                        RestoreChassisPhysics();
                        DetachToGround(DriverCat, -3.2f, 0.4f);
                        DetachToGround(OperatorCat, 3.2f, -0.8f);
                        EnterPhase(JobPhase.DriverToDeployLever);
                        SendDriverToLever(DeployHandle, "ставит автокран на опоры");
                    }
                    break;

                case JobPhase.DriverToDeployLever:
                    if (DriverCat == null || DriverCat.Arrived || DriverCat.LostPath ||
                        FlatDist(DriverCat.Position, LeverPos(DeployHandle)) < 2.35f || now - _phaseStart > 8f)
                    {
                        if (DriverCat != null)
                        {
                            DriverCat.Stop();
                            DriverCat.FaceTo(LeverPos(DeployHandle));
                            DriverCat.ServerSetActivity(CCCrewActivity.ToolDown);
                            DriverCat.Status = "выдвигает опоры рычагом";
                        }
                        _until = now + 1.0f;
                        EnterPhase(JobPhase.DeployingPads);
                    }
                    break;

                case JobPhase.DeployingPads:
                    if (now < _until) return;
                    if (!State.IsDeployed) State.ServerToggle();
                    if (now < _until + 1.3f) return;
                    if (DriverCat != null) { DriverCat.ServerSetActivity(CCCrewActivity.Signal); DriverCat.Status = "опоры выставлены — командует оператору"; }
                    EnterPhase(JobPhase.OperatorToCab);
                    SendOperatorToCab();
                    break;

                case JobPhase.OperatorToCab:
                {
                    Vector3 opDoor = SafeOutsideCrane(3.0f, -0.8f);
                    if (OperatorCat == null || OperatorCat.Arrived || OperatorCat.LostPath ||
                        FlatDist(OperatorCat.Position, opDoor) < 2.5f || now - _phaseStart > 8f)
                    {
                        if (OperatorCat != null)
                        {
                            OperatorCat.Stop();
                            Transform tw = OperatorSeat.TowerBase != null ? OperatorSeat.TowerBase : Chassis.transform;
                            OperatorCat.ServerAttach(tw, OperatorSeatLocal, opDoor);
                            OperatorCat.FaceTo(tw.position + tw.forward * 10f);
                            OperatorCat.ServerSetActivity(CCCrewActivity.LiftDrive);
                            OperatorCat.Status = "плавно наводит стрелу на " + _cur.Label;
                        }
                        EnterPhase(JobPhase.AimCargo);
                    }
                    break;
                }

                case JobPhase.AimCargo:
                {
                    ComputeBoomTarget(_cur.Cargo.position, out float tRot, out float tPitch, out float tExt);
                    bool at = MoveBoomSmooth(tRot, tPitch, tExt, 1.4f, dt, false);
                    if (at || now - _phaseStart > 13f)
                    {
                        CCCrewCat.ServerClearArea(_cur.Cargo.position, 2.8f, DriverCat, OperatorCat);
                        if (OperatorCat != null) OperatorCat.Status = "плавно опускает крюк к: " + _cur.Label;
                        EnterPhase(JobPhase.LowerCargo);
                    }
                    break;
                }

                case JobPhase.LowerCargo:
                {
                    ComputeBoomTarget(_cur.Cargo.position, out float tRot, out float tPitch, out float tExt);
                    float wantHook = HookLengthFor(_cur.Cargo.position.y + _hookTipDrop + 1.15f);
                    bool at = MoveBoomSmooth(tRot, tPitch, tExt, wantHook, dt, true);
                    if (at || now - _phaseStart > 10f)
                    {
                        CCCrewCat.ServerClearArea(_cur.Cargo.position, 3.0f, DriverCat, OperatorCat);
                        if (DriverCat != null) DriverCat.Status = "цепляет жгуты строповки";
                        _until = now + 1.1f;
                        HookCargo(_cur.Cargo);
                        EnterPhase(JobPhase.AttachStraps);
                    }
                    break;
                }

                case JobPhase.AttachStraps:
                    UpdateHookedCargo(dt);
                    if (now < _until) return;
                    if (OperatorCat != null) OperatorCat.Status = "плавно поднимает " + _cur.Label;
                    EnterPhase(JobPhase.HoistCargo);
                    break;

                case JobPhase.HoistCargo:
                {
                    UpdateHookedCargo(dt);
                    bool at = MoveBoomSmooth(_aiRot, 44f, _aiExt, 1.55f, dt, true);
                    if (at || now - _phaseStart > 9f)
                    {
                        if (OperatorCat != null) OperatorCat.Status = "переносит " + _cur.Label + " к бригаде";
                        EnterPhase(JobPhase.SwingDrop);
                    }
                    break;
                }

                case JobPhase.SwingDrop:
                {
                    UpdateHookedCargo(dt);
                    ComputeBoomTarget(_cur.DropPos, out float tRot, out float tPitch, out float tExt);
                    bool at = MoveBoomSmooth(tRot, tPitch, tExt, 1.65f, dt, false);
                    if (at || now - _phaseStart > 14f)
                    {
                        CCCrewCat.ServerClearArea(_cur.DropPos, 2.8f, DriverCat, OperatorCat);
                        if (OperatorCat != null) OperatorCat.Status = "аккуратно опускает " + _cur.Label;
                        EnterPhase(JobPhase.LowerDrop);
                    }
                    break;
                }

                case JobPhase.LowerDrop:
                {
                    UpdateHookedCargo(dt);
                    ComputeBoomTarget(_cur.DropPos, out float tRot, out float tPitch, out float tExt);
                    float dropY = GroundY(_cur.DropPos);
                    float cargoFinalY = dropY + _cargoPivotToBottom + 0.02f;
                    float wantHook = HookLengthFor(cargoFinalY + _cargoPivotToTop + 1.05f + _hookTipDrop);
                    bool at = MoveBoomSmooth(tRot, tPitch, tExt, wantHook, dt, true);
                    if (at || now - _phaseStart > 10f)
                    {
                        ReleaseCargoAt(new Vector3(_cur.DropPos.x, cargoFinalY, _cur.DropPos.z));
                        if (OperatorCat != null) OperatorCat.Status = "снял стропы с " + _cur.Label;
                        EnterPhase(JobPhase.RetractHook);
                    }
                    break;
                }

                case JobPhase.RetractHook:
                {
                    bool at = MoveBoomSmooth(_aiRot, 32f, 0.12f, 1.0f, dt, false);
                    if (at || now - _phaseStart > 7f)
                    {
                        DetachToGround(OperatorCat, 2.7f, -0.5f);
                        FinishTask(true);
                    }
                    break;
                }
            }
        }

        private void FinishTask(bool ok)
        {
            ReleaseCargo();
            Action cb = _cur.OnDone;
            _hasTask = false;
            _phase = JobPhase.Idle;
            if (ok && cb != null) cb();
        }

        // ───────── вождение шасси с полным габаритным контролем препятствий ─────────

        private Vector3 LeverPos(CCCranePadHandle h) =>
            h != null ? h.transform.position : Chassis.transform.TransformPoint(new Vector3(-1.3f, 0.5f, -0.5f));

        private Vector3 SafeOutsideCrane(float sideX, float fwdZ)
        {
            Transform t = Chassis.transform;
            float sign = sideX < 0f ? -1f : 1f;
            float baseSide = Mathf.Max(2.85f, Mathf.Abs(sideX));
            float[] mults = { 1.0f, 1.25f, -1.0f, -1.25f };
            float fl = CCCrewNavMesh.HasRoofFloorY ? CCCrewNavMesh.LastRoofFloorY : t.position.y;
            for (int i = 0; i < mults.Length; i++)
            {
                Vector3 cand = t.position + t.right * (sign * baseSide * mults[i]) + t.forward * fwdZ;
                cand.y = fl;
                if (NavMesh.SamplePosition(cand, out NavMeshHit nh, 1.4f, NavMesh.AllAreas) && Mathf.Abs(nh.position.y - fl) <= 0.7f)
                    return nh.position;
            }
            return SnapNav(t.position + t.right * (sign * 3.4f) + t.forward * fwdZ);
        }

        private void SendDriverToLever(CCCranePadHandle h, string status)
        {
            if (DriverCat == null) return;
            Vector3 lp = LeverPos(h);
            Vector3 outDir = Vector3.ProjectOnPlane(lp - Chassis.transform.position, Vector3.up);
            outDir = outDir.sqrMagnitude > 0.01f ? outDir.normalized : -Chassis.transform.right;
            Vector3 spot = NavMesh.SamplePosition(lp + outDir * 1.45f, out NavMeshHit nh, 1.4f, NavMesh.AllAreas)
                ? nh.position : SafeOutsideCrane(-3.1f, -0.5f);
            DriverCat.GoTo(spot);
            DriverCat.ServerSetActivity(CCCrewActivity.Walk);
            DriverCat.Status = status;
        }

        private void SendDriverToCab()
        {
            if (DriverCat == null) return;
            DriverCat.GoTo(SafeOutsideCrane(-3.0f, 2.2f));
            DriverCat.ServerSetActivity(CCCrewActivity.Walk);
            DriverCat.Status = "садится в кабину водителя";
        }

        private void SendOperatorToCab()
        {
            if (OperatorCat == null) return;
            OperatorCat.GoTo(SafeOutsideCrane(3.0f, -0.8f));
            OperatorCat.ServerSetActivity(CCCrewActivity.Walk);
            OperatorCat.Status = "садится в кабину оператора";
        }

        private void DetachToGround(CCCrewCat cat, float sideX, float fwdZ)
        {
            if (cat == null || !cat.Attached) return;
            cat.ServerDetach();
            cat.ServerPlace(SafeOutsideCrane(sideX, fwdZ));
        }

        private CCVehicleAckermann.State _ackState;
        private static readonly CCVehicleAckermann.Config CraneDriveCfg = CCVehicleAckermann.Config.Truck(1f);

        private void StartDrive(Vector3 goal)
        {
            Chassis.AiDriving = true;
            Chassis.aiVisualOverride = true;
            SetChassisAiKinematic(true);
            _driveBlockedT = 0f;
            _driveYawVel = 0f;
            _driveSpeedCur = 0f;
            _steerAvoidUntil = 0f;
            _ackState.Reset();
            if (_drivePath == null) _drivePath = new NavMeshPath();
            Vector3 s = SnapNav(Chassis.transform.position);
            Vector3 g = SnapNav(goal);
            if (NavMesh.CalculatePath(s, g, NavMesh.AllAreas, _drivePath) && _drivePath.corners != null && _drivePath.corners.Length > 0)
            {
                _driveCorners = _drivePath.corners;
                _driveIdx = _driveCorners.Length > 1 ? 1 : 0;
            }
            else
            {
                _driveCorners = new[] { g };
                _driveIdx = 0;
            }
        }

        private bool PathAheadBlocked(Vector3 pos, Quaternion rot, Vector3 moveDir, float checkDist)
        {
            Vector3 center = pos + Vector3.up * 1.65f;
            Vector3 half = new Vector3(1.85f, 1.15f, 3.25f);
            int n = Physics.BoxCastNonAlloc(center, half, moveDir, _driveHits, rot, checkDist, ~0, QueryTriggerInteraction.Ignore);
            float floorY = CCCrewNavMesh.HasRoofFloorY ? CCCrewNavMesh.LastRoofFloorY : pos.y;
            for (int i = 0; i < n; i++)
            {
                Collider col = _driveHits[i].collider;
                if (col == null || col.isTrigger) continue;
                if (col.transform.IsChildOf(Chassis.transform)) continue;
                if (col.GetComponentInParent<CCCrewCat>() != null) continue;
                if (_cur.Cargo != null && col.transform.IsChildOf(_cur.Cargo)) continue;
                Bounds b = col.bounds;
                if (b.max.y < floorY + 0.25f || b.min.y > floorY + 3.6f) continue; // пол крыши / верхние балки выше кабины
                return true;
            }
            return false;
        }

        private bool IsSpotClearForCrane(Vector3 pos, float yaw)
        {
            Quaternion rot = Quaternion.Euler(0f, yaw, 0f);
            Vector3 center = pos + Vector3.up * 1.75f;
            Vector3 half = new Vector3(2.10f, 1.25f, 3.65f);
            int n = Physics.OverlapBoxNonAlloc(center, half, _clearHits, rot, ~0, QueryTriggerInteraction.Ignore);
            float floorY = CCCrewNavMesh.HasRoofFloorY ? CCCrewNavMesh.LastRoofFloorY : pos.y;
            for (int i = 0; i < n; i++)
            {
                Collider col = _clearHits[i];
                if (col == null || col.isTrigger) continue;
                if (col.transform.IsChildOf(Chassis.transform)) continue;
                if (col.GetComponentInParent<CCCrewCat>() != null) continue;
                if (_cur.Cargo != null && col.transform.IsChildOf(_cur.Cargo)) continue;
                Bounds b = col.bounds;
                if (b.max.y < floorY + 0.25f || b.min.y > floorY + 3.6f) continue;
                return false;
            }
            return true;
        }

        private bool StepDrive(float dt)
        {
            float safeDt = Mathf.Min(dt, 0.05f);
            Transform tr = Chassis.transform;
            Vector3 cur = tr.position;
            // плавный переход к следующей точке пути заранее (без рывков на углах навмеша!)
            while (_driveCorners != null && _driveIdx < _driveCorners.Length - 1)
            {
                Vector3 cFlat = new Vector3(_driveCorners[_driveIdx].x - cur.x, 0f, _driveCorners[_driveIdx].z - cur.z);
                if (cFlat.magnitude < 1.85f) _driveIdx++;
                else break;
            }
            Vector3 tgt = (_driveCorners != null && _driveIdx < _driveCorners.Length) ? _driveCorners[_driveIdx] : _driveGoal;
            Vector3 flat = new Vector3(tgt.x - cur.x, 0f, tgt.z - cur.z);
            float dist = flat.magnitude;
            if (dist < 1.35f)
            {
                _ackState.SignedSpeed = Mathf.MoveTowards(_ackState.SignedSpeed, 0f, 4.5f * safeDt);
                _ackState.SteerDeg = Mathf.MoveTowards(_ackState.SteerDeg, 0f, 95f * safeDt);
                Chassis.aiVisualOverride = true;
                Chassis.aiForwardSpeed = _ackState.SignedSpeed;
                Chassis.aiSteerAngle = _ackState.SteerDeg;
                // v178: никаких разворотов на месте вокруг своей оси — остановились, как реальный автокран!
                if (Mathf.Abs(_ackState.SignedSpeed) < 0.12f)
                {
                    Chassis.aiForwardSpeed = 0f;
                    Chassis.aiSteerAngle = 0f;
                    return true;
                }
                return false;
            }

            Vector3 dir = flat / dist;
            float now = Time.time;
            if (now < _steerAvoidUntil && _steerAvoidDir.sqrMagnitude > 0.01f)
            {
                dir = _steerAvoidDir;
            }
            else if (PathAheadBlocked(cur, tr.rotation, dir, 1.85f))
            {
                Vector3 leftDir = Quaternion.Euler(0f, -38f, 0f) * dir;
                Vector3 rightDir = Quaternion.Euler(0f, 38f, 0f) * dir;
                if (!PathAheadBlocked(cur, Quaternion.LookRotation(leftDir), leftDir, 1.65f))
                {
                    dir = leftDir;
                    _steerAvoidDir = leftDir;
                    _steerAvoidUntil = now + 0.85f;
                    _driveBlockedT = 0f;
                }
                else if (!PathAheadBlocked(cur, Quaternion.LookRotation(rightDir), rightDir, 1.65f))
                {
                    dir = rightDir;
                    _steerAvoidDir = rightDir;
                    _steerAvoidUntil = now + 0.85f;
                    _driveBlockedT = 0f;
                }
                else
                {
                    _ackState.SignedSpeed = Mathf.MoveTowards(_ackState.SignedSpeed, 0f, 5f * safeDt);
                    Chassis.aiForwardSpeed = _ackState.SignedSpeed;
                    _driveBlockedT += safeDt;
                    if (_driveBlockedT > 1.35f) return true;
                    return false;
                }
            }
            else
            {
                _driveBlockedT = 0f;
            }

            Vector3 steerTarget = cur + dir * Mathf.Max(dist, 3.0f);
            bool arrived = CCVehicleAckermann.StepTo(tr, steerTarget, 1.25f, false, in CraneDriveCfg, safeDt, ref _ackState, out Vector3 travelDir);
            Vector3 p = tr.position;
            p.y = Mathf.Lerp(cur.y, GroundY(p) + _chassisGroundOff, 1f - Mathf.Exp(-10f * safeDt));
            tr.position = p;

            Chassis.aiVisualOverride = true;
            Chassis.aiForwardSpeed = _ackState.SignedSpeed;
            Chassis.aiSteerAngle = _ackState.SteerDeg;
            if (Mathf.Abs(_ackState.SignedSpeed) > 0.25f)
                CCCrewCat.ServerClearArea(p + travelDir * 4.2f, 3.6f, DriverCat, OperatorCat);
            return arrived;
        }

        private Vector3 PickParkSpot(Vector3 mid, Vector3 cargoPos, Vector3 dropPos, out float bestYaw)
        {
            float fl = CCCrewNavMesh.HasRoofFloorY ? CCCrewNavMesh.LastRoofFloorY : mid.y;
            Vector3 best = Chassis.transform.position;
            bestYaw = Chassis.transform.eulerAngles.y;
            float bestScore = float.MaxValue;
            float[] radii = { 7.5f, 9.5f, 6.0f };
            for (int ri = 0; ri < radii.Length; ri++)
            {
                float rad = radii[ri];
                for (int i = 0; i < 12; i++)
                {
                    float ang = i * 30f * Mathf.Deg2Rad;
                    Vector3 cand = new Vector3(mid.x + Mathf.Cos(ang) * rad, fl, mid.z + Mathf.Sin(ang) * rad);
                    if (!NavMesh.SamplePosition(cand, out NavMeshHit nh, 1.6f, NavMesh.AllAreas)) continue;
                    if (Mathf.Abs(nh.position.y - fl) > 0.7f) continue;
                    float dc = FlatDist(nh.position, cargoPos), dd = FlatDist(nh.position, dropPos);
                    if (dc > MaxBoomReach - 1.2f || dd > MaxBoomReach - 1.2f || dc < MinBoomReach || dd < MinBoomReach) continue;
                    Vector3 f = Vector3.ProjectOnPlane(mid - nh.position, Vector3.up);
                    float yw = f.sqrMagnitude > 0.01f ? Quaternion.LookRotation(f).eulerAngles.y : bestYaw;
                    if (!IsSpotClearForCrane(nh.position, yw)) continue;
                    float sc = Mathf.Abs(dc - 7.8f) + Mathf.Abs(dd - 7.8f) + FlatDist(nh.position, Chassis.transform.position) * 0.3f;
                    if (sc < bestScore) { bestScore = sc; best = nh.position; bestYaw = yw; }
                }
            }
            return best;
        }

        // ───────── плавное управление стрелой и крюком (без рывков!) ─────────

        private void ComputeBoomTarget(Vector3 worldPos, out float rotDeg, out float pitchDeg, out float extend01)
        {
            Transform tw = OperatorSeat.TowerBase != null ? OperatorSeat.TowerBase : Chassis.transform;
            Vector3 localDir = Chassis.transform.InverseTransformDirection(worldPos - tw.position);
            localDir.y = 0f;
            rotDeg = localDir.sqrMagnitude > 0.01f ? Mathf.Atan2(localDir.x, localDir.z) * Mathf.Rad2Deg : _aiRot;
            float dist = FlatDist(tw.position, worldPos);
            extend01 = Mathf.Clamp01((dist - 4.2f) / 9.5f);
            pitchDeg = Mathf.Clamp(Mathf.Lerp(54f, 24f, extend01), OperatorSeat.PitchLimit.x + 8f, OperatorSeat.PitchLimit.y - 6f);
        }

        private float HookLengthFor(float targetY)
        {
            float topY = (Winch != null && Winch.upperBlock != null) ? Winch.upperBlock.position.y : (Chassis.transform.position.y + 8f);
            return Mathf.Clamp(topY - targetY, OperatorSeat.HookLimit.x, OperatorSeat.HookLimit.y);
        }

        private bool MoveBoomSmooth(float tRot, float tPitch, float tExt, float tHook, float dt, bool precisionHook)
        {
            float safeDt = Mathf.Min(dt, 0.05f);
            _aiRot = Mathf.SmoothDampAngle(_aiRot, tRot, ref _velRot, 0.55f, 18f, safeDt);
            _aiPitch = Mathf.SmoothDamp(_aiPitch, tPitch, ref _velPitch, 0.55f, 11f, safeDt);
            _aiExt = Mathf.SmoothDamp(_aiExt, tExt, ref _velExt, 0.50f, 0.22f, safeDt);
            _aiHook = Mathf.SmoothDamp(_aiHook, tHook, ref _velHook, precisionHook ? 0.45f : 0.35f, precisionHook ? 1.45f : 2.1f, safeDt);
            OperatorSeat.ServerAiSetPose(_aiRot, _aiPitch, _aiExt, _aiHook);

            return Mathf.Abs(Mathf.DeltaAngle(_aiRot, tRot)) < 2.2f &&
                   Mathf.Abs(_aiPitch - tPitch) < 2.2f &&
                   Mathf.Abs(_aiExt - tExt) < 0.035f &&
                   Mathf.Abs(_aiHook - tHook) < 0.22f;
        }

        // ───────── строповка (4 жгута) и мягкое покачивание банки на крюке ─────────

        private Vector3 CurrentHookWorldPos()
        {
            if (Winch != null && Winch.hook != null) return Winch.hook.position;
            if (Winch != null && Winch.upperBlock != null) return Winch.upperBlock.position + Vector3.down * _aiHook;
            return Chassis.transform.position + Vector3.up * 4f;
        }

        private Vector3 CurrentHookTipPos() => CurrentHookWorldPos() + Vector3.down * _hookTipDrop;

        private void HookCargo(Transform cargo)
        {
            if (cargo == null) return;
            _cargoHooked = true;
            _cargoRb = cargo.GetComponent<Rigidbody>();
            if (_cargoRb != null)
            {
                _cargoWasKinematic = _cargoRb.isKinematic;
                _cargoRb.linearVelocity = Vector3.zero;
                _cargoRb.angularVelocity = Vector3.zero;
                _cargoRb.isKinematic = true;
            }
            Bounds b = new Bounds(cargo.position, Vector3.one);
            bool any = false;
            foreach (Renderer r in cargo.GetComponentsInChildren<Renderer>(true))
            {
                if (!any) { b = r.bounds; any = true; }
                else b.Encapsulate(r.bounds);
            }
            _cargoPivotToBottom = Mathf.Clamp(cargo.position.y - b.min.y, 0.05f, 1.6f);
            _cargoPivotToTop = Mathf.Clamp(b.max.y - cargo.position.y, 0.02f, 1.6f);
            if (Winch != null && Winch.hook != null)
            {
                Bounds hb = new Bounds(Winch.hook.position, Vector3.zero);
                bool ha = false;
                foreach (Renderer r in Winch.hook.GetComponentsInChildren<Renderer>(true))
                {
                    if (!ha) { hb = r.bounds; ha = true; }
                    else hb.Encapsulate(r.bounds);
                }
                if (ha) _hookTipDrop = Mathf.Clamp(Winch.hook.position.y - hb.min.y, 0.2f, 1.35f);
            }
            _prevHookPos = CurrentHookTipPos();
            _prevHookVel = Vector3.zero;
            _swingDeg = Vector2.zero;
            _swingVel = Vector2.zero;
            _cargoBaseYaw = cargo.eulerAngles.y;

            NetworkObject cNob = cargo.GetComponent<NetworkObject>();
            RpcSetStraps(true, cNob);
        }

        private void UpdateHookedCargo(float dt)
        {
            if (!_cargoHooked || _cur.Cargo == null) return;
            float safeDt = Mathf.Clamp(dt, 0.002f, 0.05f);
            Vector3 hookTip = CurrentHookTipPos();
            Vector3 hookVel = (hookTip - _prevHookPos) / safeDt;
            Vector3 hookAcc = Vector3.ClampMagnitude((hookVel - _prevHookVel) / safeDt, 12f);
            _prevHookPos = hookTip;
            _prevHookVel = hookVel;

            // мягкая маятниковая физика (2 оси) с сильным демпфированием
            const float omega = 2.6f;
            const float damp = 2.4f;
            Vector2 drive = new Vector2(-hookAcc.z * 3.8f, hookAcc.x * 3.8f);
            _swingVel += (drive - _swingDeg * (omega * omega) - _swingVel * damp) * safeDt;
            _swingDeg = Vector2.ClampMagnitude(_swingDeg + _swingVel * safeDt, 11f);

            Quaternion swingRot = Quaternion.Euler(_swingDeg.x, 0f, _swingDeg.y);
            float slingDrop = _cargoPivotToTop + 1.05f;
            Vector3 hangPos = hookTip + swingRot * (Vector3.down * slingDrop);
            _cur.Cargo.position = hangPos;
            // сохраняем базовый поворот банки (у banka1 (1) родной поворот (-90, yaw, 0) от FBX!) + лёгкий маятниковый наклон
            _cur.Cargo.rotation = swingRot * Quaternion.Euler(-90f, _cargoBaseYaw, 0f);
        }

        private void ReleaseCargoAt(Vector3 worldPos)
        {
            if (_cur.Cargo != null)
            {
                _cur.Cargo.position = worldPos;
                _cur.Cargo.rotation = Quaternion.Euler(-90f, _cargoBaseYaw, 0f);
            }
            ReleaseCargo();
        }

        private void ReleaseCargo()
        {
            if (!_cargoHooked) return;
            _cargoHooked = false;
            if (_cargoRb != null)
            {
                _cargoRb.isKinematic = _cargoWasKinematic;
                _cargoRb = null;
            }
            RpcSetStraps(false, null);
        }

        [ObserversRpc(BufferLast = true)]
        private void RpcSetStraps(bool on, NetworkObject cargoNob)
        {
            if (!on || cargoNob == null)
            {
                _strapCargo = null;
                if (_strapLines != null)
                    for (int i = 0; i < _strapLines.Length; i++)
                        if (_strapLines[i] != null) _strapLines[i].enabled = false;
                return;
            }
            _strapCargo = cargoNob.transform;
            EnsureStrapLines();
            // считаем 4 верхних угла борта банки в её локальных координатах
            Bounds wb = new Bounds(_strapCargo.position, Vector3.one);
            bool any = false;
            foreach (Renderer r in _strapCargo.GetComponentsInChildren<Renderer>(true))
            {
                if (!any) { wb = r.bounds; any = true; }
                else wb.Encapsulate(r.bounds);
            }
            Vector3 c = wb.center;
            float rx = wb.extents.x * 0.82f, rz = wb.extents.z * 0.82f;
            float topY = wb.max.y - 0.06f;
            _strapLocalCorners = new[]
            {
                _strapCargo.InverseTransformPoint(new Vector3(c.x + rx, topY, c.z + rz)),
                _strapCargo.InverseTransformPoint(new Vector3(c.x - rx, topY, c.z + rz)),
                _strapCargo.InverseTransformPoint(new Vector3(c.x - rx, topY, c.z - rz)),
                _strapCargo.InverseTransformPoint(new Vector3(c.x + rx, topY, c.z - rz)),
            };
            for (int i = 0; i < _strapLines.Length; i++)
                if (_strapLines[i] != null) _strapLines[i].enabled = true;
        }

        private void EnsureStrapLines()
        {
            if (_strapLines != null) return;
            if (s_strapMat == null)
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Lit");
                if (sh == null) sh = Shader.Find("Sprites/Default");
                s_strapMat = new Material(sh) { color = new Color(0.98f, 0.56f, 0.08f) };
            }
            _strapLines = new LineRenderer[4];
            for (int i = 0; i < 4; i++)
            {
                var go = new GameObject("RiggingStrap_" + i);
                go.transform.SetParent(transform, false);
                var lr = go.AddComponent<LineRenderer>();
                lr.positionCount = 2;
                lr.startWidth = 0.072f;
                lr.endWidth = 0.058f;
                lr.useWorldSpace = true;
                lr.sharedMaterial = s_strapMat;
                lr.enabled = false;
                _strapLines[i] = lr;
            }
        }

        private void UpdateStrapVisuals()
        {
            if (_strapCargo == null || _strapLines == null || _strapLocalCorners == null) return;
            Vector3 hookTip = CurrentHookTipPos();
            for (int i = 0; i < 4; i++)
            {
                LineRenderer lr = _strapLines[i];
                if (lr == null || !lr.enabled) continue;
                lr.SetPosition(0, hookTip);
                lr.SetPosition(1, _strapCargo.TransformPoint(_strapLocalCorners[i]));
            }
        }

        // ───────── утилиты ─────────

        private static float FlatDist(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private static Vector3 SnapNav(Vector3 p) =>
            NavMesh.SamplePosition(p, out NavMeshHit nh, 3.5f, NavMesh.AllAreas) ? nh.position : p;

        private static Vector3 StandBeside(Transform t, float rightOff, float fwdOff) =>
            SnapNav(t.position + t.right * rightOff + t.forward * fwdOff);

        private float GroundY(Vector3 p)
        {
            float baseY = CCCrewNavMesh.HasRoofFloorY ? CCCrewNavMesh.LastRoofFloorY : p.y;
            int n = Physics.RaycastNonAlloc(new Vector3(p.x, baseY + 1.8f, p.z), Vector3.down, _groundHits, 4.5f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.NegativeInfinity;
            for (int i = 0; i < n; i++)
            {
                Collider col = _groundHits[i].collider;
                if (col == null) continue;
                if (Chassis != null && col.transform.IsChildOf(Chassis.transform)) continue;
                if (col.GetComponentInParent<CCCrewCat>() != null) continue;
                if (_cur.Cargo != null && col.transform.IsChildOf(_cur.Cargo)) continue;
                Rigidbody rb = col.attachedRigidbody;
                if (rb != null && !rb.isKinematic) continue;
                if (_groundHits[i].point.y > best && Mathf.Abs(_groundHits[i].point.y - baseY) < 1.5f)
                    best = _groundHits[i].point.y;
            }
            return float.IsNegativeInfinity(best) ? baseY : best;
        }
    }
}
