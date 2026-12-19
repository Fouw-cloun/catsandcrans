using System.Collections.Generic;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;
using UnityEngine.AI;

namespace CatCooks.Crews
{
    /// <summary>
    /// v178. ЖИВАЯ ПОДВИЖНАЯ СВЯЗКА «СМЕННЫЙ БЕТОНОВОЗ + БЕТОНОНАСОС» (2 + 2 кота):
    ///  • Реальная автомобильная кинематика Аккермана (CCVehicleAckermann): никаких разворотов на месте вокруг своей оси!
    ///    Передние колёса плавно поворачиваются в сторону поворота, все 6 колёс вращаются строго вокруг своих центров мешей!
    ///  • Чистая стыковка с зазором 10.35 м (откидной жёлоб бетоновоза выставлен ровно по центру -Z,
    ///    хвост сложенной стрелы насоса приподнимается на -18°, ничего ни во что не врезается).
    ///  • Медленная, тяжёлая, гидравлическая работа реальной 4-секционной стрелы (22°/с) в 2 этапа
    ///    (сначала подъём вверх над балками и поворот башни, затем плавное раскрытие с проверкой на балки Physics.Linecast!).
    /// </summary>
    [DisallowMultipleComponent, RequireComponent(typeof(NetworkObject))]
    public sealed class CCConcretePumpCrew : NetworkBehaviour
    {
        [Header("Техника (выделенный клон бетоновоза + бетононасос)")]
        public Transform PumpRoot;
        public CCConcreteTruckVehicle SupplyTruck;
        public Transform TruckSwapZone;

        [Header("Экипаж Бетоновоза (2 кота)")]
        public CCCrewCat TruckDriverCat;
        public CCCrewCat TruckChuteCat;

        [Header("Экипаж Бетононасоса (2 кота)")]
        public CCCrewCat PumpDriverCat;
        public CCCrewCat PumpOperatorCat;

        [Header("Параметры")]
        public float PourDurationSeconds = 11.5f;
        public float RefillDurationSeconds = 7.5f;
        public float RealBoomReachMin = 5.2f;
        public float RealBoomReachMax = 16.5f;
        public float TruckCapacityRefills = 3.0f;
        public float RefillSeparation = 10.35f;
        public bool Log = true;

        public static CCConcretePumpCrew Active { get; private set; }

        private enum PumpPhase : byte
        {
            IdleAtRefill,
            RefillPrepare,
            RefillAdjustChute,
            RefillPumpTank,
            DriveToColumn,
            DeployAndAim,
            PouringColumn,
            StowBoom,
            DriveToRefill,
            WaitingTruckSwap
        }

        // сетевые состояния
        private readonly SyncVar<float> _turretYaw = new SyncVar<float>(0f);
        private readonly SyncVar<Vector4> _boomAngles = new SyncVar<Vector4>(Vector4.zero);
        private readonly SyncVar<float> _boomUnfold01 = new SyncVar<float>(0f);
        private readonly SyncVar<bool> _outriggersOut = new SyncVar<bool>(false);
        private readonly SyncVar<bool> _truckPouring = new SyncVar<bool>(false);
        private readonly SyncVar<bool> _pumpPouring = new SyncVar<bool>(false);
        private readonly SyncVar<float> _hopperFill = new SyncVar<float>(0.65f);
        private readonly SyncVar<Vector3> _pourTargetWorld = new SyncVar<Vector3>(Vector3.zero);
        private readonly SyncVar<float> _truckCharge = new SyncVar<float>(1f);
        private readonly SyncVar<float> _pumpTank = new SyncVar<float>(1f);
        private readonly SyncVar<float> _steerDeg = new SyncVar<float>(0f);

        private PumpPhase _phase = PumpPhase.IdleAtRefill;
        private float _phaseStart, _pourProgress;
        private CCColumnFormwork _targetCol;

        // реальная автомобильная езда Аккермана
        private readonly List<Vector3> _driveWaypoints = new List<Vector3>(8);
        private int _wpIndex;
        private CCVehicleAckermann.State _driveState;
        private static readonly CCVehicleAckermann.Config PumpDriveCfg = CCVehicleAckermann.Config.Truck(-1f);
        private Vector3 _lastPumpPos;
        private bool _driveForRefill;

        // реальные узлы Concrete pump.fbx + центрированные пивоты колёс (без орбиты!)
        private Transform _turret, _arm1, _arm2, _arm3, _arm4, _hoseTip, _hopper, _pult;
        private readonly Transform[] _arms = new Transform[4];
        private readonly Quaternion[] _armRest = new Quaternion[4];
        private readonly Transform[] _outriggers = new Transform[4];
        private readonly Vector3[] _outriggerHome = new Vector3[4];

        private struct WheelRig
        {
            public Transform SteerPivot; // только у передних поворотных колёс
            public Transform SpinPivot;  // строго в геометрическом центре меша колеса!
            public float Radius;
        }
        private readonly List<WheelRig> _wheelRigs = new List<WheelRig>(6);

        private Quaternion _turretRest, _hoseTipRest;
        private Vector3 _hoseEndLocal = new Vector3(-0.01f, 0.01f, -0.54f);
        private bool _pumpRigBound;

        // только 2 реалистичные струи бетона + уровень бетона в бункере
        private LineRenderer _truckStreamLine;
        private LineRenderer _pourJetLine;
        private Transform _hopperConcreteVisual;
        private float _curTurretYaw, _curBoomUnfold, _curOutrigger, _curSteerDeg;
        private Vector4 _curBoomAngles;
        private float _wheelSpinDeg;

        private static Material s_concreteStreamMat, s_hopperConcreteMat;

        private static readonly Vector3 PumpDriverSeatLocal = new Vector3(0.73f, 1.92f, -2.55f);
        private static readonly Vector3 PumpPassengerSeatLocal = new Vector3(-0.73f, 1.92f, -2.55f);
        private static readonly Vector3 TruckDriverSeatLocal = new Vector3(-0.73f, 1.92f, 2.52f);

        // Зазорный приподнятый угол хвоста сложенной стрелы при заправке (чтобы не цеплять воронку бетоновоза!)
        private static readonly Vector4 RefillClearanceBoom = new Vector4(-18f, 0f, 0f, 0f);

        public CCColumnFormwork ActivePourTarget => (_phase == PumpPhase.PouringColumn || _phase == PumpPhase.DeployAndAim) ? _targetCol : null;
        public CCColumnFormwork ReservedColumn =>
            (_phase == PumpPhase.DriveToColumn || _phase == PumpPhase.DeployAndAim || _phase == PumpPhase.PouringColumn) ? _targetCol : null;
        public bool IsPouringColumn(CCColumnFormwork col) => col != null && _targetCol == col && _phase == PumpPhase.PouringColumn;
        public bool NeedsTruckSwap => _truckCharge.Value <= 0.02f;
        public float TruckCharge01 => _truckCharge.Value;
        public float PumpTank01 => _pumpTank.Value;
        public string PhaseName => _phase.ToString();

        /// <summary>Вызывается для теста или событий: опустошить грушу бетоновоза, чтобы запустить смену башенным краном.</summary>
        public void ServerForceEmptyTruck()
        {
            if (!IsServerInitialized) return;
            _truckCharge.Value = 0f;
            if (_phase == PumpPhase.IdleAtRefill || _phase == PumpPhase.RefillPrepare || _phase == PumpPhase.RefillAdjustChute || _phase == PumpPhase.RefillPumpTank)
            {
                _truckPouring.Value = false;
                if (SupplyTruck != null) SupplyTruck.ServerAiSetMixer(0, 0, false);
                EnterPhase(PumpPhase.WaitingTruckSwap);
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Active = null;
            s_concreteStreamMat = s_hopperConcreteMat = null;
        }

        private void OnEnable() { if (Active == null) Active = this; }
        private void OnDisable() { if (Active == this) Active = null; }

        private void Awake()
        {
            BindPumpRig();
            BuildRuntimeVisuals();
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            BindPumpRig();
            _truckCharge.Value = 1f;
            _pumpTank.Value = 0.25f;
            _hopperFill.Value = 0.25f;
            if (TruckDriverCat != null) { TruckDriverCat.ServerSetBrigade(5); TruckDriverCat.ServerSetRank(1); }
            if (TruckChuteCat != null) { TruckChuteCat.ServerSetBrigade(5); TruckChuteCat.ServerSetRank(1); }
            if (PumpDriverCat != null) { PumpDriverCat.ServerSetBrigade(2); PumpDriverCat.ServerSetRank(1); }
            if (PumpOperatorCat != null) { PumpOperatorCat.ServerSetBrigade(2); PumpOperatorCat.ServerSetRank(1); }
            if (PumpRoot != null) _lastPumpPos = PumpRoot.position;
            _phase = PumpPhase.IdleAtRefill;
            _phaseStart = Time.time;
        }

        public void ServerNotifyNewFullTruck(CCConcreteTruckVehicle newTruck = null)
        {
            if (!IsServerInitialized) return;
            if (newTruck != null) SupplyTruck = newTruck;
            _truckCharge.Value = 1f;
            if (_phase == PumpPhase.WaitingTruckSwap)
                EnterPhase(PumpPhase.IdleAtRefill);
        }

        private void Update()
        {
            if (IsServerInitialized) ServerTick(Time.deltaTime, Time.time);
            UpdateVisuals(Time.deltaTime);
        }

        // ───────── Серверная логика ─────────

        private void ServerTick(float dt, float now)
        {
            if (PumpRoot == null) return;

            if (SupplyTruck != null)
            {
                CCMonolithCraneOps craneOps = CCMonolithCraneOps.Active;
                bool truckInCraneSwap = craneOps != null && craneOps.IsSwappingTruck;
                Rigidbody trb = SupplyTruck.GetComponent<Rigidbody>();
                if (truckInCraneSwap)
                {
                    SupplyTruck.aiVisualOverride = true;
                    SupplyTruck.aiForwardSpeed = 0f;
                    SupplyTruck.aiSteerAngle = 0f;
                    if (trb != null && !trb.isKinematic)
                    {
                        trb.linearVelocity = Vector3.zero;
                        trb.angularVelocity = Vector3.zero;
                        trb.isKinematic = true;
                    }
                    _truckPouring.Value = false;
                }
                else if (SupplyTruck.HasDriver)
                {
                    SupplyTruck.aiVisualOverride = false;
                    if (trb != null && trb.isKinematic) trb.isKinematic = false;
                    _truckPouring.Value = false;
                    if (TruckDriverCat != null && TruckDriverCat.Attached) DetachSafe(TruckDriverCat, SupplyTruck.transform, -3.4f, 2.0f);
                    return;
                }
                else
                {
                    SupplyTruck.aiVisualOverride = true;
                    SupplyTruck.aiForwardSpeed = 0f;
                    SupplyTruck.aiSteerAngle = 0f;
                    if (trb != null && !trb.isKinematic)
                    {
                        trb.linearVelocity = Vector3.zero;
                        trb.angularVelocity = Vector3.zero;
                        trb.isKinematic = true;
                    }
                }
            }

            switch (_phase)
            {
                case PumpPhase.IdleAtRefill: StepIdleAtRefill(dt, now); break;
                case PumpPhase.RefillPrepare: StepRefillPrepare(dt, now); break;
                case PumpPhase.RefillAdjustChute: StepRefillAdjustChute(dt, now); break;
                case PumpPhase.RefillPumpTank: StepRefillPumpTank(dt, now); break;
                case PumpPhase.DriveToColumn: StepDrive(dt, now); break;
                case PumpPhase.DeployAndAim: StepDeployAndAim(dt, now); break;
                case PumpPhase.PouringColumn: StepPouring(dt, now); break;
                case PumpPhase.StowBoom: StepStowBoom(dt, now); break;
                case PumpPhase.DriveToRefill: StepDrive(dt, now); break;
                case PumpPhase.WaitingTruckSwap: StepWaitingTruckSwap(now); break;
            }
        }

        private void EnterPhase(PumpPhase p)
        {
            _phase = p;
            _phaseStart = Time.time;
        }

        private Vector3 RefillDockPos() =>
            TruckSwapZone != null ? TruckSwapZone.position - TruckSwapZone.forward * RefillSeparation : (PumpRoot != null ? PumpRoot.position : transform.position);

        private Quaternion RefillDockRot() => TruckSwapZone != null ? TruckSwapZone.rotation : (PumpRoot != null ? PumpRoot.rotation : Quaternion.identity);

        private Vector3 TruckStandbyPos() =>
            TruckSwapZone != null ? TruckSwapZone.position + TruckSwapZone.forward * 2.4f : (SupplyTruck != null ? SupplyTruck.transform.position : transform.position);

        // ───────── 1. Выбор действия: заправка или выезд к колонне ─────────

        private void StepIdleAtRefill(float dt, float now)
        {
            _truckPouring.Value = false;
            _pumpPouring.Value = false;
            _steerDeg.Value = 0f;
            if (SupplyTruck != null) SupplyTruck.ServerAiSetMixer(0, 0, false);

            if (_pumpTank.Value < 0.48f)
            {
                if (_truckCharge.Value <= 0.02f) { EnterPhase(PumpPhase.WaitingTruckSwap); return; }
                if (FlatDist(PumpRoot.position, RefillDockPos()) > 2.4f || Quaternion.Angle(PumpRoot.rotation, RefillDockRot()) > 25f)
                {
                    BeginDriveTo(RefillDockPos(), true);
                    return;
                }
                if (Log) Debug.Log("[Бетоновоз → Бетононасос] начинаем заправку бункера бетононасоса!", this);
                _boomAngles.Value = RefillClearanceBoom; // слегка приподнимаем сложенную стрелу, чтобы не задеть воронку груши!
                SendTruckCrewForRefill();
                EnterPhase(PumpPhase.RefillPrepare);
                return;
            }

            _boomAngles.Value = Vector4.zero;
            CCColumnFormwork ready = PickReadyColumn();
            if (ready != null)
            {
                _targetCol = ready;
                float dist = FlatDist(TurretWorldPos(), ready.transform.position);
                if (dist >= RealBoomReachMin && dist <= RealBoomReachMax)
                {
                    if (Log) Debug.Log($"[Бетононасос] колонна «{ready.name}» в зоне реальной стрелы ({dist:F1} м) — раскладываемся!", this);
                    PrepareForDeploy();
                    EnterPhase(PumpPhase.DeployAndAim);
                }
                else
                {
                    Vector3 parkPos = PickPumpParkSpot(ready.transform.position);
                    if (Log) Debug.Log($"[Бетононасос] едем по-автомобильному к «{ready.name}» (ярус {ready.Tier + 1}) → {parkPos:F1}", this);
                    BeginDriveTo(parkPos, false);
                }
                return;
            }

            bool swappingNow = CCMonolithCraneOps.Active != null && CCMonolithCraneOps.Active.IsSwappingTruck;
            if (!swappingNow) MoveTruckSmooth(TruckStandbyPos(), RefillDockRot(), 1.3f, dt);
            KeepIdleCat(PumpDriverCat, SafeOutside(PumpRoot, 3.3f, -2.5f), PumpRoot.position, "водитель бетононасоса (ждёт опалубку)");
            KeepIdleCat(PumpOperatorCat, PultStandWorld(), PumpRoot.position, "оператор стрелы (ждёт опалубку)");
            if (SupplyTruck != null)
            {
                KeepIdleCat(TruckDriverCat, SafeOutside(SupplyTruck.transform, -3.4f, 2.1f), SupplyTruck.transform.position, "водитель бетоновоза (наготове)");
                KeepIdleCat(TruckChuteCat, TruckLeverStandWorld(), SupplyTruck.transform.position, "оператор лотка бетоновоза (ждёт)");
            }
        }

        // ───────── 2. Заправка с чистым зазором и прямым жёлобом ─────────

        private void SendTruckCrewForRefill()
        {
            if (SupplyTruck == null) return;
            if (TruckDriverCat != null && !TruckDriverCat.Attached)
            {
                TruckDriverCat.GoTo(SafeOutside(SupplyTruck.transform, -3.3f, 2.2f));
                TruckDriverCat.ServerSetActivity(CCCrewActivity.Walk);
                TruckDriverCat.Status = "садится подать бетоновоз к бункеру";
            }
            if (TruckChuteCat != null && !TruckChuteCat.Attached)
            {
                TruckChuteCat.GoTo(TruckChuteHandWorld());
                TruckChuteCat.ServerSetActivity(CCCrewActivity.Walk);
                TruckChuteCat.Status = "идёт к заднему лотку бетоновоза";
            }
            if (PumpOperatorCat != null && !PumpOperatorCat.Attached)
            {
                PumpOperatorCat.GoTo(PultStandWorld());
                PumpOperatorCat.ServerSetActivity(CCCrewActivity.Walk);
                PumpOperatorCat.Status = "приподнимает стрелу и принимает бетон";
            }
        }

        private void StepRefillPrepare(float dt, float now)
        {
            if (SupplyTruck == null) { _pumpTank.Value = 1f; EnterPhase(PumpPhase.IdleAtRefill); return; }
            _boomAngles.Value = RefillClearanceBoom;

            if (TruckDriverCat != null)
            {
                if (!TruckDriverCat.Attached && (TruckDriverCat.Arrived || TruckDriverCat.LostPath || now - _phaseStart > 4.5f))
                {
                    TruckDriverCat.Stop();
                    TruckDriverCat.ServerAttach(SupplyTruck.transform, TruckDriverSeatLocal, SafeOutside(SupplyTruck.transform, -3.4f, 2.0f));
                    TruckDriverCat.ServerSetActivity(CCCrewActivity.LiftDrive);
                    TruckDriverCat.Status = "подаёт бетоновоз с зазором под жёлоб";
                }
                if (TruckDriverCat.Attached)
                {
                    TruckDriverCat.FaceTo(SupplyTruck.transform.position + SupplyTruck.transform.forward * 10f);
                    if (TruckSwapZone != null)
                        MoveTruckSmooth(TruckSwapZone.position, TruckSwapZone.rotation, 1.6f, dt);
                }
            }

            // Плавная доводка насоса, если остановился чуть в стороне от RefillDockPos
            bool truckAligned = TruckSwapZone == null || FlatDist(SupplyTruck.transform.position, TruckSwapZone.position) < 0.22f;
            bool chuteCatNear = TruckChuteCat == null || TruckChuteCat.Arrived || TruckChuteCat.LostPath || now - _phaseStart > 6f;
            if ((truckAligned && chuteCatNear && now - _phaseStart > 2.2f) || now - _phaseStart > 7.5f)
            {
                if (TruckChuteCat != null)
                {
                    TruckChuteCat.Stop();
                    TruckChuteCat.FaceTo(TruckChuteOutWorld());
                    TruckChuteCat.ServerSetActivity(CCCrewActivity.Push);
                    TruckChuteCat.Status = "вручную выставляет лоток по центру бункера!";
                }
                SupplyTruck.ServerAiSetMixer(0, 1, false); // чуть отвёл — затем вернёт ровно по центру (step 0)
                EnterPhase(PumpPhase.RefillAdjustChute);
            }
        }

        private void StepRefillAdjustChute(float dt, float now)
        {
            if (SupplyTruck == null) { EnterPhase(PumpPhase.IdleAtRefill); return; }
            _boomAngles.Value = RefillClearanceBoom;
            if (TruckDriverCat != null && TruckDriverCat.Attached)
                TruckDriverCat.FaceTo(SupplyTruck.transform.position + SupplyTruck.transform.forward * 10f);

            float el = now - _phaseStart;
            if (el < 1.8f)
            {
                if (el > 0.85f) SupplyTruck.ServerAiSetMixer(0, 0, false); // ровно по центру бункера!
                if (TruckChuteCat != null)
                {
                    TruckChuteCat.FaceTo(TruckChuteOutWorld());
                    TruckChuteCat.ServerSetActivity(CCCrewActivity.Push);
                    TruckChuteCat.Status = "выравнивает жёлоб ровно над бункером";
                }
                return;
            }

            if (TruckChuteCat != null)
            {
                Vector3 leverSpot = TruckLeverStandWorld();
                if (!TruckChuteCat.Moving && FlatDist(TruckChuteCat.Position, leverSpot) > 1.35f && el < 6.5f)
                {
                    TruckChuteCat.GoTo(leverSpot);
                    TruckChuteCat.ServerSetActivity(CCCrewActivity.Walk);
                    TruckChuteCat.Status = "идёт к рычагам вращения и подачи";
                    return;
                }
                if (TruckChuteCat.Moving && !TruckChuteCat.Arrived && !TruckChuteCat.LostPath && el < 6.5f)
                    return;
                TruckChuteCat.Stop();
                TruckChuteCat.FaceTo(SupplyTruck.transform.position);
                TruckChuteCat.ServerSetActivity(CCCrewActivity.ToolDown);
                TruckChuteCat.Status = "включает рычаги барабана и подачи!";
            }

            SupplyTruck.ServerAiSetMixer(1, 0, true);
            _truckPouring.Value = true;
            EnterPhase(PumpPhase.RefillPumpTank);
        }

        private void StepRefillPumpTank(float dt, float now)
        {
            if (SupplyTruck == null) { _pumpTank.Value = 1f; EnterPhase(PumpPhase.IdleAtRefill); return; }
            _boomAngles.Value = RefillClearanceBoom;
            _truckPouring.Value = true;
            SupplyTruck.ServerAiSetMixer(1, 0, true);

            if (TruckDriverCat != null && TruckDriverCat.Attached)
                TruckDriverCat.FaceTo(SupplyTruck.transform.position + SupplyTruck.transform.forward * 10f);
            if (TruckChuteCat != null)
            {
                TruckChuteCat.FaceTo(SupplyTruck.transform.position);
                TruckChuteCat.ServerSetActivity(CCCrewActivity.Inspect);
                TruckChuteCat.Status = $"сливает бетон в бункер ({Mathf.RoundToInt(_pumpTank.Value * 100f)}%)";
            }
            if (PumpOperatorCat != null && !PumpOperatorCat.Attached)
            {
                PumpOperatorCat.FaceTo(HopperWorldPos());
                PumpOperatorCat.ServerSetActivity(CCCrewActivity.Inspect);
                PumpOperatorCat.Status = $"контролирует заполнение бункера ({Mathf.RoundToInt(_pumpTank.Value * 100f)}%)";
            }

            float dur = Mathf.Max(4f, RefillDurationSeconds);
            float add = dt / dur;
            _pumpTank.Value = Mathf.Clamp01(_pumpTank.Value + add);
            _hopperFill.Value = Mathf.Clamp(_pumpTank.Value, 0.2f, 0.96f);
            _truckCharge.Value = Mathf.Max(0f, _truckCharge.Value - add / Mathf.Max(1f, TruckCapacityRefills));

            if (_pumpTank.Value >= 0.995f || _truckCharge.Value <= 0.01f)
            {
                _truckPouring.Value = false;
                SupplyTruck.ServerAiSetMixer(0, 0, false);
                _boomAngles.Value = Vector4.zero;
                if (Log) Debug.Log($"[Бетоновоз → Бетононасос] ✔ заправка завершена ({Mathf.RoundToInt(_pumpTank.Value * 100f)}%), остаток груши {Mathf.RoundToInt(_truckCharge.Value * 100f)}%", this);
                EnterPhase(PumpPhase.IdleAtRefill);
            }
        }

        // ───────── 3. Автомобильная езда Аккермана по свободным коридорам ─────────

        private void BeginDriveTo(Vector3 destPos, bool forRefill)
        {
            _driveForRefill = forRefill;
            _truckPouring.Value = false;
            _pumpPouring.Value = false;
            _outriggersOut.Value = false;
            _boomAngles.Value = Vector4.zero;
            _boomUnfold01.Value = 0f;
            _turretYaw.Value = 0f;
            _driveState.Reset();
            _driveWaypoints.Clear();
            _wpIndex = 0;

            Vector3 cur = PumpRoot.position;
            float fl = cur.y;
            const float laneX = 2560.0f;
            bool crossingMid = (cur.z > 2056f && destPos.z < 2048f) || (cur.z < 2048f && destPos.z > 2056f);
            if (crossingMid)
            {
                if (cur.z > destPos.z)
                {
                    _driveWaypoints.Add(new Vector3(laneX, fl, 2067.0f));
                    _driveWaypoints.Add(new Vector3(laneX, fl, 2045.0f));
                }
                else
                {
                    _driveWaypoints.Add(new Vector3(laneX, fl, 2045.0f));
                    _driveWaypoints.Add(new Vector3(laneX, fl, 2067.5f));
                }
            }

            if (forRefill && TruckSwapZone != null)
            {
                // Выходим на прямую линию ПЕРЕД площадкой заправки (-6.5 м перед RefillDockPos),
                // чтобы аккуратно и ровно сдать задом к бункеру по одной оси (без разворота на месте)!
                Vector3 approach = RefillDockPos() - TruckSwapZone.forward * 5.8f;
                approach.y = fl;
                if (FlatDist(cur, approach) > 2.5f)
                    _driveWaypoints.Add(approach);
            }
            _driveWaypoints.Add(new Vector3(destPos.x, fl, destPos.z));

            if (PumpDriverCat != null && !PumpDriverCat.Attached)
            {
                PumpDriverCat.GoTo(SafeOutside(PumpRoot, 3.2f, -2.5f));
                PumpDriverCat.ServerSetActivity(CCCrewActivity.Walk);
                PumpDriverCat.Status = "садится за руль бетононасоса";
            }
            if (PumpOperatorCat != null && !PumpOperatorCat.Attached)
            {
                PumpOperatorCat.GoTo(SafeOutside(PumpRoot, -3.2f, -2.5f));
                PumpOperatorCat.ServerSetActivity(CCCrewActivity.Walk);
                PumpOperatorCat.Status = "садится в кабину бетононасоса";
            }

            EnterPhase(forRefill ? PumpPhase.DriveToRefill : PumpPhase.DriveToColumn);
        }

        private void StepDrive(float dt, float now)
        {
            if (SupplyTruck != null && !_driveForRefill && (CCMonolithCraneOps.Active == null || !CCMonolithCraneOps.Active.IsSwappingTruck))
            {
                MoveTruckSmooth(TruckStandbyPos(), RefillDockRot(), 1.3f, dt);
                if (TruckDriverCat != null && TruckDriverCat.Attached)
                    TruckDriverCat.Status = "ждёт бетононасос в кабине бетоновоза";
            }

            if (PumpDriverCat != null && !PumpDriverCat.Attached && (PumpDriverCat.Arrived || PumpDriverCat.LostPath || now - _phaseStart > 4.5f))
            {
                PumpDriverCat.Stop();
                PumpDriverCat.ServerAttach(PumpRoot, PumpDriverSeatLocal, SafeOutside(PumpRoot, 3.2f, -2.5f));
                PumpDriverCat.ServerSetActivity(CCCrewActivity.LiftDrive);
                PumpDriverCat.Status = _driveForRefill ? "ведёт бетононасос на дозаправку" : "ведёт бетононасос к опалубке";
            }
            if (PumpOperatorCat != null && !PumpOperatorCat.Attached && (PumpOperatorCat.Arrived || PumpOperatorCat.LostPath || now - _phaseStart > 4.5f))
            {
                PumpOperatorCat.Stop();
                PumpOperatorCat.ServerAttach(PumpRoot, PumpPassengerSeatLocal, SafeOutside(PumpRoot, -3.2f, -2.5f));
                PumpOperatorCat.ServerSetActivity(CCCrewActivity.LiftDrive);
                PumpOperatorCat.Status = "едет с бетононасосом к точке заливки";
            }

            if (PumpDriverCat != null && !PumpDriverCat.Attached) return;
            if (PumpDriverCat != null) PumpDriverCat.FaceTo(PumpRoot.position - PumpRoot.forward * 10f);
            if (PumpOperatorCat != null && PumpOperatorCat.Attached) PumpOperatorCat.FaceTo(PumpRoot.position - PumpRoot.forward * 10f);

            // ждём полного сложения стрелы и опор перед выездом
            if (_curBoomUnfold > 0.08f || _curOutrigger > 0.12f || Vector4.Distance(_curBoomAngles, Vector4.zero) > 10f) return;

            if (_wpIndex >= _driveWaypoints.Count)
            {
                _steerDeg.Value = 0f;
                if (_driveForRefill) EnterPhase(PumpPhase.IdleAtRefill);
                else { PrepareForDeploy(); EnterPhase(PumpPhase.DeployAndAim); }
                return;
            }

            Vector3 wp = _driveWaypoints[_wpIndex];
            bool isLast = _wpIndex == _driveWaypoints.Count - 1;
            bool preferRev = _driveForRefill && isLast;
            float arriveR = isLast ? 0.85f : 2.1f;

            bool reached = CCVehicleAckermann.StepTo(PumpRoot, wp, arriveR, preferRev, in PumpDriveCfg, dt, ref _driveState, out Vector3 travelDir);
            _steerDeg.Value = _driveState.SteerDeg;

            // Мягко просим котов на пути отойти в сторону
            if (Mathf.Abs(_driveState.SignedSpeed) > 0.25f)
                CCCrewCat.ServerClearArea(PumpRoot.position + travelDir * 4.5f, 3.8f, PumpDriverCat, PumpOperatorCat);

            if (reached || (!isLast && FlatDist(PumpRoot.position, wp) < arriveR))
            {
                _wpIndex++;
            }
            else if (now - _phaseStart > 38f)
            {
                // страховка от вечного манёвра
                _wpIndex = _driveWaypoints.Count;
            }
        }

        // ───────── 4. Опоры и медленная 2-этапная IK-наводка реальной стрелы (в обход балок!) ─────────

        private void PrepareForDeploy()
        {
            _steerDeg.Value = 0f;
            _outriggersOut.Value = true;
            if (PumpOperatorCat != null && PumpOperatorCat.Attached)
                DetachSafe(PumpOperatorCat, PumpRoot, -3.2f, -0.8f);
            if (PumpOperatorCat != null)
            {
                PumpOperatorCat.GoTo(PultStandWorld());
                PumpOperatorCat.ServerSetActivity(CCCrewActivity.Walk);
                PumpOperatorCat.Status = "идёт к пульту управления стрелой";
            }
            if (PumpDriverCat != null && PumpDriverCat.Attached)
            {
                PumpDriverCat.ServerSetActivity(CCCrewActivity.LiftDrive);
                PumpDriverCat.Status = "держит давление гидронасоса";
            }
        }

        private void StepDeployAndAim(float dt, float now)
        {
            if (_targetCol == null || _targetCol.State != CCColumnFormwork.FormState.ReadyForPour)
            {
                EnterPhase(PumpPhase.StowBoom);
                return;
            }
            if (PumpDriverCat != null && PumpDriverCat.Attached)
                PumpDriverCat.FaceTo(PumpRoot.position - PumpRoot.forward * 10f);

            if (PumpOperatorCat != null && !PumpOperatorCat.Attached)
            {
                if (!PumpOperatorCat.Moving || PumpOperatorCat.Arrived || PumpOperatorCat.LostPath || now - _phaseStart > 4f)
                {
                    PumpOperatorCat.Stop();
                    PumpOperatorCat.FaceTo(PumpRoot.position);
                    PumpOperatorCat.ServerSetActivity(CCCrewActivity.LiftDrive);
                    PumpOperatorCat.Status = "плавно раскладывает стрелу над балками";
                }
            }

            Vector3 mouth = _targetCol.PourMouthWorld;
            _pourTargetWorld.Value = mouth;
            float wantYaw = ComputeTurretYawTo(mouth);

            // 2-этапная тяжёлая гидравлика:
            // Этап 1: сначала поднимаем 1-е колено высоко вверх (-74°) и медленно поворачиваем башню (чтобы не задеть нижние балки!),
            // Этап 2: затем плавно раскрываем все 4 колена по IK точно в горловину опалубки!
            float yawErr = Mathf.Abs(Mathf.DeltaAngle(_curTurretYaw, wantYaw));
            _turretYaw.Value = Mathf.MoveTowardsAngle(_turretYaw.Value, wantYaw, 24f * dt);
            _boomUnfold01.Value = Mathf.MoveTowards(_boomUnfold01.Value, 1f, 0.26f * dt);

            if (yawErr > 22f || _curBoomAngles.x > -45f)
            {
                // высокий безопасный «транспортный» подъём над конструкциями во время поворота башни
                _boomAngles.Value = new Vector4(-76f, -35f, 30f, -25f);
            }
            else
            {
                _boomAngles.Value = SolveBoomIK(wantYaw, mouth);
            }

            bool yawOk = yawErr < 3.5f;
            bool armOk = Vector4.Distance(_curBoomAngles, _boomAngles.Value) < 4.5f && _curBoomUnfold > 0.92f;
            if ((yawOk && armOk && now - _phaseStart > 3.5f) || now - _phaseStart > 13.0f)
            {
                _turretYaw.Value = wantYaw;
                _boomAngles.Value = SolveBoomIK(wantYaw, mouth);
                _boomUnfold01.Value = 1f;
                _pumpPouring.Value = true;
                _pourProgress = 0f;
                EnterPhase(PumpPhase.PouringColumn);
            }
        }

        // ───────── 5. Подача бетона ─────────

        private void StepPouring(float dt, float now)
        {
            if (_targetCol == null) { EnterPhase(PumpPhase.StowBoom); return; }
            Vector3 mouth = _targetCol.PourMouthWorld;
            _pourTargetWorld.Value = mouth;
            _pumpPouring.Value = true;

            float dur = Mathf.Max(5f, PourDurationSeconds);
            _pourProgress = Mathf.Clamp01(_pourProgress + dt / dur);
            _targetCol.ServerSetPourFill(_pourProgress);

            _pumpTank.Value = Mathf.Max(0f, _pumpTank.Value - (0.50f / dur) * dt);
            _hopperFill.Value = Mathf.Clamp(_pumpTank.Value + Mathf.Sin(now * 4f) * 0.04f, 0.08f, 0.96f);

            if (PumpOperatorCat != null && !PumpOperatorCat.Attached)
            {
                PumpOperatorCat.FaceTo(mouth);
                PumpOperatorCat.ServerSetActivity(CCCrewActivity.LiftDrive);
                PumpOperatorCat.Status = $"качает бетон в опалубку ({Mathf.RoundToInt(_pourProgress * 100f)}%)";
            }
            if (PumpDriverCat != null && PumpDriverCat.Attached)
                PumpDriverCat.FaceTo(PumpRoot.position - PumpRoot.forward * 10f);

            if (_pourProgress >= 0.995f)
            {
                _targetCol.ServerSetPourFill(1f);
                if (Log) Debug.Log($"[Бетононасос] ✔ заливка «{_targetCol.name}» (ярус {_targetCol.Tier + 1}) завершена! Запас бункера: {Mathf.RoundToInt(_pumpTank.Value * 100f)}%", this);
                _pumpPouring.Value = false;
                _targetCol = null;
                EnterPhase(PumpPhase.StowBoom);
            }
        }

        private void StepStowBoom(float dt, float now)
        {
            _pumpPouring.Value = false;

            if (_pumpTank.Value >= 0.48f)
            {
                CCColumnFormwork nearCol = PickReadyColumnWithinReach();
                if (nearCol != null)
                {
                    _targetCol = nearCol;
                    EnterPhase(PumpPhase.DeployAndAim);
                    return;
                }
            }

            // Сначала аккуратно подбираем наружные колена высоко над балками, потом плавно возвращаем башню в 0°
            float el = now - _phaseStart;
            if (el < 2.2f && Mathf.Abs(_curTurretYaw) > 18f)
                _boomAngles.Value = new Vector4(-70f, -20f, 15f, -15f);
            else
                _boomAngles.Value = Vector4.zero;

            _boomUnfold01.Value = Mathf.MoveTowards(_boomUnfold01.Value, 0f, 0.28f * dt);
            _turretYaw.Value = Mathf.MoveTowardsAngle(_turretYaw.Value, 0f, 26f * dt);

            if ((_curBoomUnfold <= 0.05f && Vector4.Distance(_curBoomAngles, Vector4.zero) < 6f && Mathf.Abs(_curTurretYaw) < 5f) || el > 9.5f)
            {
                _outriggersOut.Value = false;
                if (_pumpTank.Value >= 0.48f)
                {
                    CCColumnFormwork farCol = PickReadyColumn();
                    if (farCol != null)
                    {
                        _targetCol = farCol;
                        BeginDriveTo(PickPumpParkSpot(farCol.transform.position), false);
                        return;
                    }
                }
                if (FlatDist(PumpRoot.position, RefillDockPos()) > 2.4f)
                    BeginDriveTo(RefillDockPos(), true);
                else
                    EnterPhase(PumpPhase.IdleAtRefill);
            }
        }

        private void StepWaitingTruckSwap(float now)
        {
            if (TruckDriverCat != null)
            {
                if (TruckDriverCat.Attached && SupplyTruck != null) DetachSafe(TruckDriverCat, SupplyTruck.transform, -3.4f, 2.0f);
                TruckDriverCat.ServerSetActivity(CCCrewActivity.Signal);
                TruckDriverCat.Status = "бетоновоз пуст — вызывает смену краном!";
            }
            if (TruckChuteCat != null)
            {
                TruckChuteCat.ServerSetActivity(CCCrewActivity.WaitPartner);
                TruckChuteCat.Status = "ждёт новый полный бетоновоз";
            }
            // Если на сцене активна система смены бетоновоза Башенным краном #1 — ждём реальный подъём/возврат краном!
            // Аварийный таймаут 110 с — только на случай, если кран навсегда заблокирован игроком.
            CCMonolithCraneOps craneOps = CCMonolithCraneOps.Active;
            float fallbackWait = (craneOps != null && craneOps.IsServerInitialized) ? 110.0f : 8.0f;
            if (now - _phaseStart >= fallbackWait)
            {
                _truckCharge.Value = 1f;
                if (Log) Debug.Log("[Бетоновоз] доставлена свежая партия бетона на площадку смены", this);
                EnterPhase(PumpPhase.IdleAtRefill);
            }
        }

        // ───────── Подбор колонн и стоянок ─────────

        private CCColumnFormwork PickReadyColumn()
        {
            if (PumpRoot == null) return null;
            CCMonolithCraneOps craneOps = CCMonolithCraneOps.Active;
            CCColumnFormwork bucketRes = craneOps != null ? craneOps.ReservedColumn : null;
            CCColumnFormwork best = null;
            float bestD = float.MaxValue;
            Vector3 p = PumpRoot.position;
            for (int i = 0; i < CCColumnFormwork.All.Count; i++)
            {
                CCColumnFormwork fw = CCColumnFormwork.All[i];
                if (fw == null || !fw.IsServerInitialized || !fw.IsReadyForPour) continue;
                if (fw == bucketRes) continue;
                float sq = FlatSqrDist(fw.transform.position, p);
                if (sq < bestD) { bestD = sq; best = fw; }
            }
            return best;
        }

        private CCColumnFormwork PickReadyColumnWithinReach()
        {
            if (PumpRoot == null) return null;
            CCMonolithCraneOps craneOps = CCMonolithCraneOps.Active;
            CCColumnFormwork bucketRes = craneOps != null ? craneOps.ReservedColumn : null;
            CCColumnFormwork best = null;
            float bestD = float.MaxValue;
            Vector3 tp = TurretWorldPos();
            for (int i = 0; i < CCColumnFormwork.All.Count; i++)
            {
                CCColumnFormwork fw = CCColumnFormwork.All[i];
                if (fw == null || !fw.IsServerInitialized || !fw.IsReadyForPour) continue;
                if (fw == bucketRes) continue;
                float d = FlatDist(fw.transform.position, tp);
                if (d >= RealBoomReachMin && d <= RealBoomReachMax && d < bestD) { bestD = d; best = fw; }
            }
            return best;
        }

        private Vector3 PickPumpParkSpot(Vector3 colPos)
        {
            float fl = PumpRoot != null ? PumpRoot.position.y : 165.89f;
            if (colPos.z >= 2050f)
            {
                float px = Mathf.Clamp(colPos.x + (colPos.x < 2560f ? 5.2f : -2.5f), 2558.5f, 2565.5f);
                float pz = colPos.z > 2080f ? 2073.0f : 2069.5f;
                return new Vector3(px, fl, pz);
            }
            else
            {
                float pz = Mathf.Clamp(colPos.z + (colPos.z < 2020f ? 8.5f : 5.5f), 2021.5f, 2036.5f);
                return new Vector3(2559.2f, fl, pz);
            }
        }

        // ───────── Реальная 4-суставная CCD IK с проверкой на балки здания (не проходит сквозь конструкции!) ─────────

        private Vector4 SolveBoomIK(float yawDeg, Vector3 targetMouthWorld)
        {
            if (!_pumpRigBound || _turret == null || _arms[0] == null || _hoseTip == null)
                return new Vector4(-65f, -120f, 165f, -80f);

            Quaternion saveT = _turret.localRotation;
            Quaternion s0 = _arms[0].localRotation, s1 = _arms[1].localRotation, s2 = _arms[2].localRotation, s3 = _arms[3].localRotation;

            Vector3 desiredHinge = targetMouthWorld + Vector3.up * 2.15f;
            float floorY = PumpRoot.position.y;
            float minJointY = floorY + 3.4f;
            _turret.localRotation = Quaternion.AngleAxis(yawDeg, Vector3.up) * _turretRest;

            // Пробуем 2 стартовых свода: сначала высокий перекидной свод поверх балок (если на пути есть горизонтальные балки — второй свод ещё выше!)
            Vector4 bestSol = new Vector4(-72f, -135f, 165f, -95f);
            float bestScore = float.MaxValue;
            float[] seedA1 = { -75f, -85f };
            float[] seedA2 = { -155f, -140f };

            for (int attempt = 0; attempt < 2; attempt++)
            {
                float[] ang = { seedA1[attempt], seedA2[attempt], 145f, -135f };
                float[] minA = { -88f, -178f, -178f, -178f };
                float[] maxA = { attempt == 1 ? -48f : -22f, 178f, 178f, 178f };
                float archMinY = attempt == 1 ? floorY + 8.5f : minJointY;

                for (int k = 0; k < 4; k++)
                    _arms[k].localRotation = _armRest[k] * Quaternion.Euler(ang[k], 0f, 0f);

                for (int iter = 0; iter < 26; iter++)
                {
                    for (int k = 3; k >= 0; k--)
                    {
                        Transform jt = _arms[k];
                        Vector3 axis = jt.right;
                        Vector3 curVec = Vector3.ProjectOnPlane(_hoseTip.position - jt.position, axis);
                        Vector3 wantVec = Vector3.ProjectOnPlane(desiredHinge - jt.position, axis);
                        if (curVec.sqrMagnitude < 1e-4f || wantVec.sqrMagnitude < 1e-4f) continue;

                        float delta = Mathf.Clamp(Vector3.SignedAngle(curVec, wantVec, axis), -26f, 26f);
                        float oldA = ang[k];
                        float cand = Mathf.Clamp(oldA + delta, minA[k], maxA[k]);
                        jt.localRotation = _armRest[k] * Quaternion.Euler(cand, 0f, 0f);

                        if (_arms[1].position.y < minJointY || _arms[2].position.y < archMinY || _arms[3].position.y < minJointY)
                            jt.localRotation = _armRest[k] * Quaternion.Euler(oldA, 0f, 0f);
                        else
                            ang[k] = cand;
                    }
                    if ((_hoseTip.position - desiredHinge).sqrMagnitude < 0.02f) break;
                }

                float err = Vector3.Distance(_hoseTip.position, desiredHinge);
                int beamHits = CountBoomBeamIntersections();
                float score = err + beamHits * 4.5f;
                if (score < bestScore)
                {
                    bestScore = score;
                    bestSol = new Vector4(ang[0], ang[1], ang[2], ang[3]);
                }
                if (beamHits == 0 && err < 0.6f) break;
            }

            _turret.localRotation = saveT;
            _arms[0].localRotation = s0; _arms[1].localRotation = s1; _arms[2].localRotation = s2; _arms[3].localRotation = s3;
            return bestSol;
        }

        private int CountBoomBeamIntersections()
        {
            int hits = 0;
            if (SegmentHitsStructure(_arms[0].position, _arms[1].position)) hits++;
            if (SegmentHitsStructure(_arms[1].position, _arms[2].position)) hits++;
            if (SegmentHitsStructure(_arms[2].position, _arms[3].position)) hits++;
            if (SegmentHitsStructure(_arms[3].position, _hoseTip.position)) hits++;
            return hits;
        }

        private bool SegmentHitsStructure(Vector3 a, Vector3 b)
        {
            if (!Physics.Linecast(a, b, out RaycastHit hit, ~0, QueryTriggerInteraction.Ignore)) return false;
            Transform ht = hit.transform;
            if (ht == null) return false;
            if (PumpRoot != null && ht.IsChildOf(PumpRoot)) return false;
            if (SupplyTruck != null && ht.IsChildOf(SupplyTruck.transform)) return false;
            if (_targetCol != null && ht.IsChildOf(_targetCol.transform)) return false;
            if (ht.GetComponentInParent<CCCrewCat>() != null) return false;
            // игнорируем саму целевую стальную колонну в пределах 1.3 м от точки заливки
            if (_targetCol != null && FlatDist(hit.point, _targetCol.transform.position) < 1.35f) return false;
            return true;
        }

        private float ComputeTurretYawTo(Vector3 worldPos)
        {
            Transform origin = _turret != null ? _turret : PumpRoot;
            Vector3 localDir = PumpRoot.InverseTransformDirection(worldPos - origin.position);
            localDir.y = 0f;
            if (localDir.sqrMagnitude < 0.01f) return 0f;
            return Mathf.Atan2(localDir.x, localDir.z) * Mathf.Rad2Deg;
        }

        // ───────── Привязка костей и центрированных пивотов колёс ─────────

        private void BindPumpRig()
        {
            if (_pumpRigBound || PumpRoot == null) return;
            _turret = FindDeep(PumpRoot, "Cube.002");
            _arm1 = FindDeep(PumpRoot, "Cube.003");
            _arm2 = FindDeep(PumpRoot, "Cube.004");
            _arm3 = FindDeep(PumpRoot, "Cube.005");
            _arm4 = FindDeep(PumpRoot, "Cube.006");
            _hoseTip = FindDeep(PumpRoot, "Cylinder.002");
            _hopper = FindDeep(PumpRoot, "Cube.001");
            _pult = FindDeep(PumpRoot, "pult");

            _arms[0] = _arm1; _arms[1] = _arm2; _arms[2] = _arm3; _arms[3] = _arm4;
            if (_turret != null) _turretRest = _turret.localRotation;
            for (int k = 0; k < 4; k++)
                if (_arms[k] != null) _armRest[k] = _arms[k].localRotation;

            if (_hoseTip != null)
            {
                _hoseTipRest = _hoseTip.localRotation;
                MeshFilter mf = _hoseTip.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null)
                {
                    Bounds mb = mf.sharedMesh.bounds;
                    _hoseEndLocal = new Vector3(mb.center.x, mb.center.y, mb.min.z);
                }
            }

            for (int i = 0; i < 4; i++)
            {
                _outriggers[i] = FindDeep(PumpRoot, $"support moving.00{i + 1}");
                if (_outriggers[i] != null) _outriggerHome[i] = _outriggers[i].localPosition;
            }

            // v178: создаём ЦЕНТРИРОВАННЫЕ пивоты строго в геометрическом центре меша каждого колеса (mr.bounds.center),
            // т.к. у tire.001..004 в FBX пивот сдвинут на 1.57 м по Z! Плюс передние колёса получают SteerPivot для поворота руля!
            BuildWheelPivots();
            _pumpRigBound = true;
        }

        private void BuildWheelPivots()
        {
            _wheelRigs.Clear();
            string[] wNames = { "fortire left", "fortire right", "tire.001", "tire.002", "tire.003", "tire.004" };
            for (int i = 0; i < wNames.Length; i++)
            {
                Transform meshT = FindDeep(PumpRoot, wNames[i]);
                if (meshT == null) continue;
                bool isFront = i < 2;
                Renderer mr = meshT.GetComponent<Renderer>();
                Vector3 centerWorld = mr != null ? mr.bounds.center : meshT.position;
                float radius = mr != null ? Mathf.Max(0.35f, mr.bounds.extents.y) : 0.65f;

                Transform existingSpin = PumpRoot.Find("WheelSpin_" + wNames[i]);
                if (existingSpin != null)
                {
                    Transform existingSteer = isFront ? existingSpin.parent : null;
                    _wheelRigs.Add(new WheelRig { SteerPivot = existingSteer != PumpRoot ? existingSteer : null, SpinPivot = existingSpin, Radius = radius });
                    continue;
                }

                Transform parentForSpin = PumpRoot;
                Transform steerPivot = null;
                if (isFront)
                {
                    steerPivot = new GameObject("WheelSteer_" + wNames[i]).transform;
                    steerPivot.SetParent(PumpRoot, false);
                    steerPivot.position = centerWorld;
                    steerPivot.rotation = PumpRoot.rotation;
                    parentForSpin = steerPivot;
                }

                Transform spinPivot = new GameObject("WheelSpin_" + wNames[i]).transform;
                spinPivot.SetParent(parentForSpin, false);
                spinPivot.position = centerWorld;
                spinPivot.rotation = PumpRoot.rotation;

                meshT.SetParent(spinPivot, true);
                _wheelRigs.Add(new WheelRig { SteerPivot = steerPivot, SpinPivot = spinPivot, Radius = radius });
            }
        }

        private void BuildRuntimeVisuals()
        {
            EnsureMaterials();
            if (_truckStreamLine == null) _truckStreamLine = CreateLine("TruckToHopperStream", 8, 0.16f, 0.22f, s_concreteStreamMat);
            if (_pourJetLine == null) _pourJetLine = CreateLine("PumpPourJet", 6, 0.15f, 0.22f, s_concreteStreamMat);

            if (_hopperConcreteVisual == null && _hopper != null && PumpRoot != null)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = "HopperConcreteSurface";
                Collider col = go.GetComponent<Collider>();
                if (col != null) Destroy(col);
                go.transform.SetParent(PumpRoot, false);
                go.transform.localPosition = new Vector3(0f, 0.85f, 4.42f);
                go.transform.localScale = new Vector3(1.15f, 0.18f, 0.92f);
                Renderer r = go.GetComponent<Renderer>();
                if (r != null) r.sharedMaterial = s_hopperConcreteMat;
                _hopperConcreteVisual = go.transform;
            }
        }

        // ───────── Плавный тяжёлый визуал колёс, руля, стрелы и струй ─────────

        private void UpdateVisuals(float dt)
        {
            if (!_pumpRigBound) BindPumpRig();
            if (PumpRoot == null) return;
            float cdt = Mathf.Min(dt, 0.05f);

            // Медленная тяжёлая гидравлика стрелы (макс. ~22–26°/с, без рывков и телепортов!)
            _curTurretYaw = Mathf.MoveTowardsAngle(_curTurretYaw, _turretYaw.Value, 26f * cdt);
            _curBoomUnfold = Mathf.MoveTowards(_curBoomUnfold, _boomUnfold01.Value, 0.30f * cdt);
            _curOutrigger = Mathf.MoveTowards(_curOutrigger, _outriggersOut.Value ? 1f : 0f, 0.75f * cdt);
            _curSteerDeg = Mathf.MoveTowards(_curSteerDeg, _steerDeg.Value, 105f * cdt);

            float jRate = 24f * cdt;
            _curBoomAngles = new Vector4(
                Mathf.MoveTowards(_curBoomAngles.x, _boomAngles.Value.x, jRate),
                Mathf.MoveTowards(_curBoomAngles.y, _boomAngles.Value.y, jRate * 1.45f),
                Mathf.MoveTowards(_curBoomAngles.z, _boomAngles.Value.z, jRate * 1.45f),
                Mathf.MoveTowards(_curBoomAngles.w, _boomAngles.Value.w, jRate * 1.45f));

            // 0) Центрированное вращение всех 6 колёс + видимый поворот передних колёс рулём!
            Vector3 deltaPos = PumpRoot.position - _lastPumpPos;
            deltaPos.y = 0f;
            float moved = deltaPos.magnitude;
            if (moved > 0.0005f && moved < 2.0f)
            {
                // кабина смотрит по -forward; движение вперёд = +dot(delta, -forward) → колесо катится по -X в локальных осях PumpRoot
                float dirSign = Vector3.Dot(deltaPos, -PumpRoot.forward) >= 0f ? -1f : 1f;
                float avgR = _wheelRigs.Count > 0 ? _wheelRigs[0].Radius : 0.65f;
                _wheelSpinDeg = Mathf.Repeat(_wheelSpinDeg + dirSign * (moved / avgR) * Mathf.Rad2Deg, 360f);
            }
            _lastPumpPos = PumpRoot.position;

            for (int i = 0; i < _wheelRigs.Count; i++)
            {
                WheelRig wr = _wheelRigs[i];
                if (wr.SteerPivot != null)
                    wr.SteerPivot.localRotation = Quaternion.Euler(0f, _curSteerDeg, 0f);
                if (wr.SpinPivot != null)
                    wr.SpinPivot.localRotation = Quaternion.Euler(_wheelSpinDeg, 0f, 0f);
            }

            // 1) 4 телескопические опоры
            for (int i = 0; i < 4; i++)
                if (_outriggers[i] != null)
                    _outriggers[i].localPosition = _outriggerHome[i] + new Vector3(0f, -0.48f * _curOutrigger, 0f);

            // 2) Реальная башня и 4 колена Z-стрелы
            if (_turret != null) _turret.localRotation = Quaternion.AngleAxis(_curTurretYaw, Vector3.up) * _turretRest;
            for (int i = 0; i < 4; i++)
                if (_arms[i] != null)
                    _arms[i].localRotation = _armRest[i] * Quaternion.Euler(_curBoomAngles[i], 0f, 0f);

            // 3) Родной резиновый рукав на конце (Cylinder.002) свободно свисает строго вниз
            if (_hoseTip != null)
            {
                if (_curBoomUnfold > 0.15f)
                {
                    Quaternion restWorld = _hoseTip.parent != null ? _hoseTip.parent.rotation * _hoseTipRest : _hoseTipRest;
                    Vector3 freeAxis = restWorld * Vector3.back;
                    Quaternion hangWorld = Quaternion.FromToRotation(freeAxis, Vector3.down) * restWorld;
                    float sway = _pumpPouring.Value ? Mathf.Sin(Time.time * 8f) * 3.0f : 0f;
                    hangWorld = Quaternion.AngleAxis(sway, Vector3.right) * hangWorld;
                    _hoseTip.rotation = Quaternion.Slerp(restWorld, hangWorld, Mathf.InverseLerp(0.15f, 0.7f, _curBoomUnfold));
                }
                else
                {
                    _hoseTip.localRotation = _hoseTipRest;
                }
            }

            // 4) Уровень бетона в бункере
            if (_hopperConcreteVisual != null)
            {
                float hf = _hopperFill.Value;
                _hopperConcreteVisual.gameObject.SetActive(hf > 0.03f);
                if (hf > 0.03f)
                {
                    float y = Mathf.Lerp(0.66f, 1.06f, hf) + Mathf.Sin(Time.time * 5f) * 0.015f;
                    _hopperConcreteVisual.localPosition = new Vector3(0f, y, 4.42f);
                }
            }

            // 5) Прямая струя бетона из выровненного жёлоба бетоновоза точно в центр бункера
            if (_truckStreamLine != null)
            {
                bool on = _truckPouring.Value && SupplyTruck != null;
                _truckStreamLine.enabled = on;
                if (on)
                {
                    Vector3 a = TruckChuteOutWorld();
                    Vector3 b = HopperWorldPos();
                    for (int i = 0; i < 8; i++)
                    {
                        float t = i / 7f;
                        Vector3 pt = Vector3.Lerp(a, b, t);
                        pt.y += Mathf.Sin(t * Mathf.PI) * 0.10f - t * t * 0.16f;
                        pt.x += Mathf.Sin(Time.time * 14f + i) * 0.015f;
                        _truckStreamLine.SetPosition(i, pt);
                    }
                }
            }

            // 6) Вертикальная струя бетона из кончика родного рукава Cylinder.002 в опалубку
            if (_pourJetLine != null)
            {
                bool jet = _pumpPouring.Value && _pourTargetWorld.Value.sqrMagnitude > 1f;
                _pourJetLine.enabled = jet;
                if (jet)
                {
                    Vector3 hoseOut = RealHoseEndWorldPos();
                    Vector3 mouth = _pourTargetWorld.Value;
                    Vector3 targetIn = new Vector3(mouth.x, mouth.y - 1.6f, mouth.z);
                    for (int i = 0; i < 6; i++)
                    {
                        float t = i / 5f;
                        Vector3 pt = Vector3.Lerp(hoseOut, targetIn, t);
                        pt.x += Mathf.Sin(Time.time * 18f + i * 1.4f) * 0.022f;
                        pt.z += Mathf.Cos(Time.time * 15f + i * 1.2f) * 0.022f;
                        _pourJetLine.SetPosition(i, pt);
                    }
                }
            }
        }

        // ───────── Утилиты ─────────

        private void MoveTruckSmooth(Vector3 wantPos, Quaternion wantRot, float speed, float dt)
        {
            if (SupplyTruck == null || SupplyTruck.HasDriver) return;
            Transform tt = SupplyTruck.transform;
            Vector3 cur = tt.position;
            Vector3 to = new Vector3(wantPos.x - cur.x, 0f, wantPos.z - cur.z);
            float d = to.magnitude;
            if (d > 0.04f || Mathf.Abs(cur.y - wantPos.y) > 0.02f)
            {
                Vector3 next = Vector3.MoveTowards(cur, wantPos, speed * dt);
                float signedSpd = Vector3.Dot(next - cur, tt.forward) >= 0f ? speed : -speed;
                tt.position = next;
                SupplyTruck.aiVisualOverride = true;
                SupplyTruck.aiForwardSpeed = d > 0.04f ? signedSpd : 0f;
                SupplyTruck.aiSteerAngle = 0f;
            }
            if (Quaternion.Angle(tt.rotation, wantRot) > 0.2f)
                tt.rotation = Quaternion.RotateTowards(tt.rotation, wantRot, 28f * dt);
        }

        private Vector3 TurretWorldPos() => _turret != null ? _turret.position : (PumpRoot != null ? PumpRoot.position : transform.position);

        private Vector3 RealHoseEndWorldPos()
        {
            if (_hoseTip != null) return _hoseTip.TransformPoint(_hoseEndLocal);
            if (_arm4 != null) return _arm4.position;
            return PumpRoot != null ? PumpRoot.position + Vector3.up * 6f : transform.position;
        }

        public Vector3 HopperWorldPos() =>
            _hopper != null ? _hopper.position + Vector3.up * 0.42f : (PumpRoot != null ? PumpRoot.TransformPoint(new Vector3(0f, 1.0f, 4.42f)) : transform.position);

        private Vector3 TruckChuteOutWorld()
        {
            if (SupplyTruck != null && SupplyTruck.chuteOutlet != null) return SupplyTruck.chuteOutlet.position;
            if (SupplyTruck != null) return SupplyTruck.transform.TransformPoint(new Vector3(0f, 1.48f, -4.85f));
            return HopperWorldPos() + Vector3.up * 0.8f;
        }

        private Vector3 PultStandWorld()
        {
            if (_pult != null && PumpRoot != null) return SnapNav(_pult.position - PumpRoot.right * 1.75f);
            return SafeOutside(PumpRoot, -3.25f, -0.8f);
        }

        private Vector3 TruckChuteHandWorld() =>
            SupplyTruck != null ? SafeOutside(SupplyTruck.transform, -2.95f, -3.85f) : transform.position;

        private Vector3 TruckLeverStandWorld() =>
            SupplyTruck != null ? SafeOutside(SupplyTruck.transform, 3.05f, 1.45f) : transform.position;

        private static void KeepIdleCat(CCCrewCat cat, Vector3 spot, Vector3 face, string status)
        {
            if (cat == null || cat.Attached || cat.Busy) return;
            if (!cat.Moving && (cat.Position - spot).sqrMagnitude > 2.6f * 2.6f)
            {
                cat.GoTo(spot);
                cat.ServerSetActivity(CCCrewActivity.Walk);
            }
            else if (!cat.Moving)
            {
                cat.FaceTo(face);
                cat.ServerSetActivity(CCCrewActivity.Idle);
                cat.Status = status;
            }
        }

        private static void DetachSafe(CCCrewCat cat, Transform veh, float sideX, float fwdZ)
        {
            if (cat == null || !cat.Attached) return;
            cat.ServerDetach();
            cat.ServerPlace(SafeOutside(veh, sideX, fwdZ));
        }

        private static Vector3 SafeOutside(Transform t, float sideX, float fwdZ)
        {
            if (t == null) return Vector3.zero;
            float fl = CCCrewNavMesh.HasRoofFloorY ? CCCrewNavMesh.LastRoofFloorY : t.position.y;
            float sign = sideX < 0f ? -1f : 1f;
            float absSide = Mathf.Max(2.95f, Mathf.Abs(sideX));
            float[] mults = { 1.0f, 1.25f, -1.0f, -1.25f };
            for (int i = 0; i < mults.Length; i++)
            {
                Vector3 cand = t.position + t.right * (sign * absSide * mults[i]) + t.forward * fwdZ;
                cand.y = fl;
                if (NavMesh.SamplePosition(cand, out NavMeshHit nh, 1.5f, NavMesh.AllAreas) && Mathf.Abs(nh.position.y - fl) <= 0.7f)
                    return nh.position;
            }
            return SnapNav(t.position + t.right * (sign * 3.6f) + t.forward * fwdZ);
        }

        private static Vector3 SnapNav(Vector3 p) =>
            NavMesh.SamplePosition(p, out NavMeshHit nh, 3.5f, NavMesh.AllAreas) ? nh.position : p;

        private static float FlatDist(Vector3 a, Vector3 b) => Mathf.Sqrt(FlatSqrDist(a, b));
        private static float FlatSqrDist(Vector3 a, Vector3 b) { float dx = a.x - b.x, dz = a.z - b.z; return dx * dx + dz * dz; }

        private static Transform FindDeep(Transform root, string exactName)
        {
            if (root == null) return null;
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == exactName) return t;
            return null;
        }

        private LineRenderer CreateLine(string name, int count, float w0, float w1, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.positionCount = count;
            lr.startWidth = w0;
            lr.endWidth = w1;
            lr.useWorldSpace = true;
            lr.sharedMaterial = mat;
            lr.enabled = false;
            return lr;
        }

        private static void EnsureMaterials()
        {
            if (s_concreteStreamMat != null) return;
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Standard");
            s_concreteStreamMat = new Material(sh) { color = new Color(0.56f, 0.58f, 0.55f) };
            if (s_concreteStreamMat.HasProperty("_Smoothness")) s_concreteStreamMat.SetFloat("_Smoothness", 0.45f);
            s_hopperConcreteMat = new Material(sh) { color = new Color(0.54f, 0.56f, 0.54f) };
            if (s_hopperConcreteMat.HasProperty("_Smoothness")) s_hopperConcreteMat.SetFloat("_Smoothness", 0.40f);
        }
    }
}
