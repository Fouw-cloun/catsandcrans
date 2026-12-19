using System.Collections.Generic;
using CatCooks.Food;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;
using UnityEngine.AI;

namespace CatCooks.Crews
{
    /// <summary>
    /// v181. ОПЕРАЦИИ БАШЕННОГО КРАНА ДЛЯ МОНОЛИТЧИКОВ (2 выделенных кота-такелажника/бадейщика):
    ///  1) СМЕНА ПУСТОГО/ПОЛНОГО БЕТОНОВОЗА НА TruckSwapZone:
    ///     когда бак сменного бетоновоза пустеет (PumpCrew.NeedsTruckSwap), такелажники стропуют машину,
    ///     Башенный кран #1 поднимает пустой бетоновоз на 4 стропах, уносит за край крыши (OffRoofSwapDepot),
    ///     меняет на свежий полный и опускает обратно точно на жёлтую разметку TruckSwapZone!
    ///  2) ЧЕРЕДОВАНИЕ ЗАЛИВОК С «РЮМКОЙ БЕТОНА» (рюмка бетона (1).prefab с настоящим механическим затвором RyumkaGate!):
    ///     такелажники заправляют выделенную рюмку густым бетоном на площадке BucketPad, стропуют за 4 проушины ushko1..4,
    ///     Башенный кран #1 подаёт её по воздуху к свободной готовой опалубке (в приоритете 2-й ярус или вторая бригада,
    ///     пока бетононасос занят!), открывается настоящий затвор RyumkaGate, льётся бетон, а пустая рюмка возвращается на базу!
    /// </summary>
    [DisallowMultipleComponent, RequireComponent(typeof(NetworkObject))]
    public sealed class CCMonolithCraneOps : NetworkBehaviour
    {
        [Header("Ссылки сцены")]
        public CCWorkCrane TowerCrane;
        public CCConcretePumpCrew PumpCrew;
        public Transform CrewBucket;
        public RyumkaGate BucketGate;
        public Transform BucketPad;
        public Transform OffRoofSwapDepot;

        [Header("Такелажники / бадейщики монолита (2 кота)")]
        public CCCrewCat RiggerA;
        public CCCrewCat RiggerB;

        [Header("Параметры")]
        public float BucketFillSeconds = 5.5f;
        public float BucketPourSeconds = 9.5f;
        public float BucketCooldownSeconds = 16.0f;
        public bool Log = true;

        public static CCMonolithCraneOps Active { get; private set; }

        private enum OpPhase : byte
        {
            Idle,
            // Смена бетоновоза башенным краном
            SwapRigging,
            SwapLiftingOut,
            SwapAtDepot,
            SwapReturningFull,
            SwapUnhook,
            // Заливка колонны рюмкой бетона башенным краном
            BucketFilling,
            BucketRigging,
            BucketLiftingToCol,
            BucketPouring,
            BucketReturning,
            BucketUnhook
        }

        private readonly SyncVar<float> _bucketFill = new SyncVar<float>(0f);
        private readonly SyncVar<bool> _pouringStream = new SyncVar<bool>(false);
        private readonly SyncVar<byte> _slingMode = new SyncVar<byte>(0); // 0=выкл, 1=рюмка, 2=бетоновоз
        private readonly SyncVar<Vector3> _pourMouthWorld = new SyncVar<Vector3>(Vector3.zero);

        private OpPhase _phase = OpPhase.Idle;
        private float _phaseStart, _pourProgress, _nextBucketAllowedAt;
        private CCColumnFormwork _targetCol;
        private Vector3 _bucketHomePos;
        private Quaternion _bucketHomeRot;
        private bool _homeSaved;

        // 4 стропы + бетон внутри конуса рюмки + вертикальная струя бетона из затвора
        private readonly Transform[] _ushki = new Transform[4];
        private readonly LineRenderer[] _slings = new LineRenderer[4];
        private LineRenderer _pourLine;
        private Transform _bucketConcreteVisual;
        private NavMeshObstacle _bucketObstacle;
        private Rigidbody _bucketRb;

        private static Material s_slingMat, s_concreteMat;

        public CCColumnFormwork ActivePourTarget =>
            (_phase == OpPhase.BucketLiftingToCol || _phase == OpPhase.BucketPouring) ? _targetCol : null;
        public CCColumnFormwork ReservedColumn =>
            (_phase == OpPhase.BucketFilling || _phase == OpPhase.BucketRigging ||
             _phase == OpPhase.BucketLiftingToCol || _phase == OpPhase.BucketPouring) ? _targetCol : null;
        public bool IsPouringColumn(CCColumnFormwork col) => col != null && _targetCol == col && _phase == OpPhase.BucketPouring;
        public bool IsSwappingTruck =>
            _phase == OpPhase.SwapRigging || _phase == OpPhase.SwapLiftingOut || _phase == OpPhase.SwapAtDepot ||
            _phase == OpPhase.SwapReturningFull || _phase == OpPhase.SwapUnhook;
        public string PhaseName => _phase.ToString();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Active = null;
            s_slingMat = s_concreteMat = null;
        }

        private void OnEnable() { if (Active == null) Active = this; }
        private void OnDisable() { if (Active == this) Active = null; }

        private void Awake()
        {
            BindBucketParts();
            BuildVisuals();
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            if (PumpCrew == null) PumpCrew = CCConcretePumpCrew.Active;
            if (TowerCrane == null)
            {
                GameObject cr = GameObject.Find("кран башенный сборка на тест");
                if (cr != null) TowerCrane = cr.GetComponent<CCWorkCrane>();
            }
            if (CrewBucket != null)
            {
                _bucketRb = CrewBucket.GetComponent<Rigidbody>();
                if (_bucketRb != null) { _bucketRb.isKinematic = true; _bucketRb.useGravity = false; }
                _bucketHomePos = BucketPad != null ? BucketPad.position : CrewBucket.position;
                _bucketHomeRot = CrewBucket.rotation;
                _homeSaved = true;
                if (BucketGate == null) BucketGate = CrewBucket.GetComponent<RyumkaGate>();
                if (BucketGate != null) BucketGate.ServerSetGate(RyumkaGate.GateState.Closed);
                _bucketObstacle = CrewBucket.GetComponent<NavMeshObstacle>();
                if (_bucketObstacle != null) _bucketObstacle.enabled = true;
            }
            if (RiggerA != null) { RiggerA.ServerSetBrigade(4); RiggerA.ServerSetRank(1); }
            if (RiggerB != null) { RiggerB.ServerSetBrigade(4); RiggerB.ServerSetRank(1); }
            _phase = OpPhase.Idle;
            _phaseStart = Time.time;
            _nextBucketAllowedAt = Time.time + 14f;
        }

        private void Update()
        {
            if (IsServerInitialized) ServerTick(Time.deltaTime, Time.time);
            UpdateVisuals();
        }

        // ───────── Серверная логика ─────────

        private void ServerTick(float dt, float now)
        {
            if (TowerCrane == null) return;

            // v182: Cookware.Start() на префабе рюмки может выключить isKinematic — принудительно держим
            // выделенную рюмку монолитчиков кинематичной, чтобы её не толкали коты/банка и не тянула гравитация!
            if (_bucketRb != null)
            {
                if (!_bucketRb.isKinematic)
                {
                    _bucketRb.linearVelocity = Vector3.zero;
                    _bucketRb.angularVelocity = Vector3.zero;
                    _bucketRb.isKinematic = true;
                }
                if (_bucketRb.useGravity) _bucketRb.useGravity = false;
            }
            if (CrewBucket != null && _homeSaved && !TowerCrane.CustomCarrying &&
                (_phase == OpPhase.Idle || _phase == OpPhase.BucketFilling || _phase == OpPhase.BucketRigging || _phase == OpPhase.BucketUnhook))
            {
                CrewBucket.position = _bucketHomePos;
                CrewBucket.rotation = _bucketHomeRot;
            }

            switch (_phase)
            {
                case OpPhase.Idle: StepIdle(now); break;
                case OpPhase.SwapRigging: StepSwapRigging(now); break;
                case OpPhase.SwapLiftingOut: StepSwapLiftingOut(now); break;
                case OpPhase.SwapAtDepot: StepSwapAtDepot(now); break;
                case OpPhase.SwapReturningFull: StepSwapReturningFull(now); break;
                case OpPhase.SwapUnhook: StepSwapUnhook(now); break;
                case OpPhase.BucketFilling: StepBucketFilling(dt, now); break;
                case OpPhase.BucketRigging: StepBucketRigging(now); break;
                case OpPhase.BucketLiftingToCol: StepBucketLiftingToCol(now); break;
                case OpPhase.BucketPouring: StepBucketPouring(dt, now); break;
                case OpPhase.BucketReturning: StepBucketReturning(now); break;
                case OpPhase.BucketUnhook: StepBucketUnhook(now); break;
            }
        }

        private void Enter(OpPhase p)
        {
            _phase = p;
            _phaseStart = Time.time;
        }

        private void StepIdle(float now)
        {
            _slingMode.Value = 0;
            _pouringStream.Value = false;

            // Приоритет 1: СМЕНА ПУСТОГО БЕТОНОВОЗА БАШЕННЫМ КРАНОМ НА TruckSwapZone!
            if (PumpCrew != null && PumpCrew.NeedsTruckSwap && PumpCrew.SupplyTruck != null && !PumpCrew.SupplyTruck.HasDriver)
            {
                if (Log) Debug.Log("[Монолит · Кран] пустой бетоновоз на TruckSwapZone — такелажники готовят строповку для смены краном!", this);
                SendRiggersTo(PumpCrew.SupplyTruck.transform.position, 3.3f, "идёт строповать пустой бетоновоз");
                Enter(OpPhase.SwapRigging);
                return;
            }

            // Приоритет 2: ЧЕРЕДОВАНИЕ ЗАЛИВОК С «РЮМКОЙ БЕТОНА» (особенно на 2-й ярус или когда насос занят другой колонной!)
            if (CrewBucket != null && now >= _nextBucketAllowedAt)
            {
                CCColumnFormwork col = PickColumnForBucket();
                if (col != null)
                {
                    _targetCol = col;
                    _bucketFill.Value = 0f;
                    if (BucketGate != null) BucketGate.ServerSetGate(RyumkaGate.GateState.Closed);
                    if (Log) Debug.Log($"[Монолит · Рюмка] готовим рюмку бетона для колонны «{col.name}» (ярус {col.Tier + 1})!", this);
                    SendRiggersTo(_bucketHomePos, 2.1f, "идёт заправлять рюмку бетоном");
                    Enter(OpPhase.BucketFilling);
                    return;
                }
            }

            // Дежурство у площадки рюмки
            if (_homeSaved)
            {
                KeepIdle(RiggerA, SnapNav(_bucketHomePos + new Vector3(-2.1f, 0f, 1.4f)), _bucketHomePos, "такелажник монолита (у рюмки)");
                KeepIdle(RiggerB, SnapNav(_bucketHomePos + new Vector3(2.1f, 0f, 1.4f)), _bucketHomePos, "бадейщик монолита (ждёт заявку)");
            }
        }

        // ───────── 1. СМЕНА БЕТОНОВОЗА БАШЕННЫМ КРАНОМ ─────────

        private void StepSwapRigging(float now)
        {
            if (PumpCrew == null || PumpCrew.SupplyTruck == null || !PumpCrew.NeedsTruckSwap) { Enter(OpPhase.Idle); return; }
            bool arrived = BothRiggersNearOrTimeout(now, 8f);
            if (!arrived) return;

            RiggersWork(PumpCrew.SupplyTruck.transform.position, CCCrewActivity.CraneHook, "стропует бетоновоз под крюк крана");
            if (now - _phaseStart < 2.8f) return;

            // Ждём освобождения Башенного крана #1 (честная очередь с монтажниками!)
            if (!TowerCrane.InstallFree)
            {
                if (RiggerA != null) RiggerA.Status = "ждёт башенный кран на смену бетоновоза";
                return;
            }

            Transform tr = PumpCrew.SupplyTruck.transform;
            Rigidbody trb = tr.GetComponent<Rigidbody>();
            if (trb != null) trb.isKinematic = true;
            // просим котов вокруг отойти перед подъёмом грузовика!
            CCCrewCat.ServerClearArea(tr.position, 5.5f, RiggerA, RiggerB);

            Vector3 depotPos = OffRoofSwapDepot != null ? OffRoofSwapDepot.position : new Vector3(2526f, 160f, 2068f);
            Vector3 attachLocal = new Vector3(0f, 4.2f, 0f);
            Vector3 depotAttach = depotPos + Vector3.up * 4.2f;
            float clearY = (CCCrewNavMesh.HasRoofFloorY ? CCCrewNavMesh.LastRoofFloorY : 165.89f) + 15.0f;

            if (TowerCrane.ServerBeginCustomCarry(tr, attachLocal, depotAttach, clearY, true))
            {
                if (Log) Debug.Log("[Монолит · Кран] Башенный кран #1 забирает пустой бетоновоз с TruckSwapZone!", this);
                SendRiggersTo(_bucketHomePos, 2.4f, "отходит: кран поднимает бетоновоз!");
                Enter(OpPhase.SwapLiftingOut);
            }
        }

        private void StepSwapLiftingOut(float now)
        {
            _slingMode.Value = TowerCrane.CustomCarrying ? (byte)2 : (byte)0;
            if (!TowerCrane.CustomActive) { Enter(OpPhase.Idle); return; }
            if (TowerCrane.CustomAtDrop || now - _phaseStart > 45f)
            {
                if (Log) Debug.Log("[Монолит · Кран] пустой бетоновоз сдан — цепляем свежий полный бетоновоз!", this);
                Enter(OpPhase.SwapAtDepot);
            }
        }

        private void StepSwapAtDepot(float now)
        {
            _slingMode.Value = 2;
            if (now - _phaseStart < 2.2f) return;
            Vector3 swapPos = PumpCrew.TruckSwapZone != null ? PumpCrew.TruckSwapZone.position : new Vector3(2578.3f, 165.89f, 2069.5f);
            Vector3 swapAttach = swapPos + Vector3.up * 4.2f;
            TowerCrane.ServerCustomMoveTo(swapAttach, true);
            if (Log) Debug.Log("[Монолит · Кран] Башенный кран #1 несёт свежий полный бетоновоз на TruckSwapZone!", this);
            Enter(OpPhase.SwapReturningFull);
        }

        private void StepSwapReturningFull(float now)
        {
            _slingMode.Value = 2;
            if (!TowerCrane.CustomActive) { Enter(OpPhase.Idle); return; }
            if (TowerCrane.CustomAtDrop || now - _phaseStart > 45f)
            {
                TowerCrane.ServerCustomRelease();
                if (PumpCrew != null && PumpCrew.SupplyTruck != null && PumpCrew.TruckSwapZone != null)
                {
                    PumpCrew.SupplyTruck.transform.position = PumpCrew.TruckSwapZone.position;
                    PumpCrew.SupplyTruck.transform.rotation = PumpCrew.TruckSwapZone.rotation;
                }
                _slingMode.Value = 0;
                SendRiggersTo(PumpCrew.SupplyTruck.transform.position, 3.3f, "идёт отцеплять свежий бетоновоз");
                Enter(OpPhase.SwapUnhook);
            }
        }

        private void StepSwapUnhook(float now)
        {
            _slingMode.Value = 0;
            if (PumpCrew != null && PumpCrew.SupplyTruck != null && PumpCrew.TruckSwapZone != null)
            {
                PumpCrew.SupplyTruck.transform.position = PumpCrew.TruckSwapZone.position;
                PumpCrew.SupplyTruck.transform.rotation = PumpCrew.TruckSwapZone.rotation;
            }
            bool near = BothRiggersNearOrTimeout(now, 7f);
            if (!near) return;
            if (PumpCrew != null && PumpCrew.SupplyTruck != null)
                RiggersWork(PumpCrew.SupplyTruck.transform.position, CCCrewActivity.CraneUnhook, "отцепляет стропы от нового бетоновоза");
            if (now - _phaseStart < 2.4f) return;

            if (PumpCrew != null) PumpCrew.ServerNotifyNewFullTruck();
            if (Log) Debug.Log("[Монолит · Кран] ✔ новый полный бетоновоз установлен на TruckSwapZone и передан экипажу!", this);
            Enter(OpPhase.Idle);
        }

        // ───────── 2. ЗАЛИВКА ОПАЛУБКИ «РЮМКОЙ БЕТОНА» БАШЕННЫМ КРАНОМ ─────────

        private void StepBucketFilling(float dt, float now)
        {
            if (_targetCol == null || _targetCol.State != CCColumnFormwork.FormState.ReadyForPour) { Enter(OpPhase.Idle); return; }
            if (!BothRiggersNearOrTimeout(now, 9f)) return;

            RiggersWork(_bucketHomePos, CCCrewActivity.Shovel, "заполняет рюмку бетоном");
            float dur = Mathf.Max(3f, BucketFillSeconds);
            _bucketFill.Value = Mathf.Clamp01(_bucketFill.Value + dt / dur);
            if (_bucketFill.Value >= 0.99f)
            {
                _bucketFill.Value = 1f;
                Enter(OpPhase.BucketRigging);
            }
        }

        private void StepBucketRigging(float now)
        {
            if (_targetCol == null || _targetCol.State != CCColumnFormwork.FormState.ReadyForPour) { Enter(OpPhase.Idle); return; }
            RiggersWork(_bucketHomePos, CCCrewActivity.CraneHook, "цепляет 4 стропы за проушины рюмки");
            if (now - _phaseStart < 2.0f) return;

            if (!TowerCrane.InstallFree)
            {
                if (RiggerA != null) RiggerA.Status = "ждёт башенный кран поднять рюмку";
                return;
            }

            // Точка петли строп рюмки: в локальных координатах рюмки (scale 1.5) ≈ (0, 2.84, 0)
            Vector3 attachLocal = new Vector3(0.01f, 2.84f, 0.02f);
            Vector3 mouth = _targetCol.PourMouthWorld;
            _pourMouthWorld.Value = mouth;
            // Ставим низ затвора рюмки (~0.35 м от корня рюмки) ровно на +0.85 м над горловиной опалубки!
            Vector3 bucketRootAtCol = mouth + Vector3.up * 0.55f;
            Vector3 dropAttachWorld = bucketRootAtCol + Vector3.Scale(attachLocal, CrewBucket.lossyScale);
            float clearY = Mathf.Max(mouth.y + 3.5f, (CCCrewNavMesh.HasRoofFloorY ? CCCrewNavMesh.LastRoofFloorY : 165.89f) + 12.5f);

            CCCrewCat.ServerClearArea(_bucketHomePos, 3.2f, RiggerA, RiggerB);
            if (TowerCrane.ServerBeginCustomCarry(CrewBucket, attachLocal, dropAttachWorld, clearY, true))
            {
                if (_bucketObstacle != null) _bucketObstacle.enabled = false;
                if (Log) Debug.Log($"[Монолит · Рюмка] Башенный кран #1 понес полную рюмку бетона к «{_targetCol.name}» (ярус {_targetCol.Tier + 1})!", this);
                Enter(OpPhase.BucketLiftingToCol);
            }
        }

        private void StepBucketLiftingToCol(float now)
        {
            _slingMode.Value = TowerCrane.CustomCarrying ? (byte)1 : (byte)0;
            if (!TowerCrane.CustomActive) { Enter(OpPhase.Idle); return; }
            if (RiggerA != null) { RiggerA.FaceTo(CrewBucket.position); RiggerA.ServerSetActivity(CCCrewActivity.Signal); RiggerA.Status = "сигналит крановщику (рюмка в воздухе)"; }
            if (RiggerB != null) { RiggerB.FaceTo(CrewBucket.position); RiggerB.ServerSetActivity(CCCrewActivity.Inspect); RiggerB.Status = "следит за подачей рюмки"; }

            if (TowerCrane.CustomAtDrop || now - _phaseStart > 40f)
            {
                if (_targetCol == null)
                {
                    ReturnBucketHome();
                    return;
                }
                _pourProgress = 0f;
                if (BucketGate != null) BucketGate.ServerSetGate(RyumkaGate.GateState.Open);
                _pouringStream.Value = true;
                if (Log) Debug.Log($"[Монолит · Рюмка] открыт механический затвор RyumkaGate — заливаем «{_targetCol.name}» (ярус {_targetCol.Tier + 1})!", this);
                Enter(OpPhase.BucketPouring);
            }
        }

        private void StepBucketPouring(float dt, float now)
        {
            _slingMode.Value = 1;
            if (_targetCol == null)
            {
                ReturnBucketHome();
                return;
            }
            _pourMouthWorld.Value = _targetCol.PourMouthWorld;
            _pouringStream.Value = true;
            float dur = Mathf.Max(5f, BucketPourSeconds);
            _pourProgress = Mathf.Clamp01(_pourProgress + dt / dur);
            _targetCol.ServerSetPourFill(_pourProgress);
            _bucketFill.Value = Mathf.Clamp01(1f - _pourProgress);

            if (_pourProgress >= 0.995f)
            {
                _targetCol.ServerSetPourFill(1f); // уходит в FormState.Curing!
                if (Log) Debug.Log($"[Монолит · Рюмка] ✔ заливка рюмкой «{_targetCol.name}» (ярус {_targetCol.Tier + 1}) завершена!", this);
                _targetCol = null;
                ReturnBucketHome();
            }
        }

        private void ReturnBucketHome()
        {
            _pouringStream.Value = false;
            if (BucketGate != null) BucketGate.ServerSetGate(RyumkaGate.GateState.Closed);
            Vector3 attachLocal = new Vector3(0.01f, 2.84f, 0.02f);
            Vector3 homeAttach = _bucketHomePos + Vector3.Scale(attachLocal, CrewBucket.lossyScale);
            TowerCrane.ServerCustomMoveTo(homeAttach, true);
            Enter(OpPhase.BucketReturning);
        }

        private void StepBucketReturning(float now)
        {
            _slingMode.Value = 1;
            _pouringStream.Value = false;
            if (!TowerCrane.CustomActive) { Enter(OpPhase.Idle); return; }
            if (TowerCrane.CustomAtDrop || now - _phaseStart > 40f)
            {
                TowerCrane.ServerCustomRelease();
                if (CrewBucket != null)
                {
                    CrewBucket.position = _bucketHomePos;
                    CrewBucket.rotation = _bucketHomeRot;
                }
                if (_bucketObstacle != null) _bucketObstacle.enabled = true;
                _slingMode.Value = 0;
                SendRiggersTo(_bucketHomePos, 2.2f, "отцепляет пустую рюмку от крана");
                Enter(OpPhase.BucketUnhook);
            }
        }

        private void StepBucketUnhook(float now)
        {
            _slingMode.Value = 0;
            if (CrewBucket != null && _homeSaved)
            {
                CrewBucket.position = _bucketHomePos;
                CrewBucket.rotation = _bucketHomeRot;
            }
            if (!BothRiggersNearOrTimeout(now, 6f)) return;
            RiggersWork(_bucketHomePos, CCCrewActivity.CraneUnhook, "снимает стропы с пустой рюмки");
            if (now - _phaseStart < 1.8f) return;
            _nextBucketAllowedAt = now + BucketCooldownSeconds;
            Enter(OpPhase.Idle);
        }

        // ───────── Выбор колонны для рюмки (чередование с бетононасосом!) ─────────

        private CCColumnFormwork PickColumnForBucket()
        {
            CCColumnFormwork pumpTarget = PumpCrew != null ? PumpCrew.ReservedColumn : null;
            CCColumnFormwork best = null;
            int bestScore = -1;
            for (int i = 0; i < CCColumnFormwork.All.Count; i++)
            {
                CCColumnFormwork fw = CCColumnFormwork.All[i];
                if (fw == null || !fw.IsServerInitialized || !fw.IsReadyForPour) continue;
                if (fw == pumpTarget) continue; // не перебиваем колонну, к которой уже едет или которую заливает бетононасос!
                if (!TowerCrane.Reaches(fw.transform.position, 2.0f)) continue;
                // Приоритет: 2-й ярус (высота 10 м — идеально под башенный кран с рюмкой!), затем свободная колонна пока насос занят!
                int score = (fw.Tier >= 1 ? 10 : 0) + (pumpTarget != null ? 5 : 1);
                if (score > bestScore) { bestScore = score; best = fw; }
            }
            return best;
        }

        // ───────── Визуал 4 строп, бетона в рюмке и струи бетона из затвора ─────────

        private void BindBucketParts()
        {
            if (CrewBucket == null) return;
            for (int i = 0; i < 4; i++)
                _ushki[i] = FindDeep(CrewBucket, "ushko" + (i + 1));
        }

        private void BuildVisuals()
        {
            EnsureMaterials();
            for (int i = 0; i < 4; i++)
            {
                var go = new GameObject("CraneSling_" + i);
                go.transform.SetParent(transform, false);
                var lr = go.AddComponent<LineRenderer>();
                lr.positionCount = 2;
                lr.startWidth = 0.045f;
                lr.endWidth = 0.045f;
                lr.useWorldSpace = true;
                lr.sharedMaterial = s_slingMat;
                lr.enabled = false;
                _slings[i] = lr;
            }

            var pGo = new GameObject("BucketPourStream");
            pGo.transform.SetParent(transform, false);
            _pourLine = pGo.AddComponent<LineRenderer>();
            _pourLine.positionCount = 6;
            _pourLine.startWidth = 0.24f;
            _pourLine.endWidth = 0.30f;
            _pourLine.useWorldSpace = true;
            _pourLine.sharedMaterial = s_concreteMat;
            _pourLine.enabled = false;

            if (CrewBucket != null && CrewBucket.Find("BucketConcreteLevel") == null)
            {
                GameObject disc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                disc.name = "BucketConcreteLevel";
                Collider c = disc.GetComponent<Collider>();
                if (c != null) Destroy(c);
                disc.transform.SetParent(CrewBucket, false);
                disc.transform.localPosition = new Vector3(0.01f, 1.35f, 0.02f);
                disc.transform.localScale = new Vector3(1.55f, 0.08f, 1.55f);
                Renderer r = disc.GetComponent<Renderer>();
                if (r != null) r.sharedMaterial = s_concreteMat;
                disc.SetActive(false);
                _bucketConcreteVisual = disc.transform;
            }
        }

        private void UpdateVisuals()
        {
            // 1) Уровень густого бетона в конусе рюмки
            if (_bucketConcreteVisual != null)
            {
                float f = _bucketFill.Value;
                _bucketConcreteVisual.gameObject.SetActive(f > 0.03f);
                if (f > 0.03f)
                {
                    float y = Mathf.Lerp(0.95f, 1.68f, f);
                    float d = Mathf.Lerp(0.85f, 2.05f, f);
                    _bucketConcreteVisual.localPosition = new Vector3(0.01f, y, 0.02f);
                    _bucketConcreteVisual.localScale = new Vector3(d, 0.08f, d);
                }
            }

            // 2) 4 стропы от крюка Башенного крана к рюмке или бетоновозу
            byte sm = _slingMode.Value;
            Vector3 hookPos = TowerCrane != null ? TowerCrane.HookWorldPos + Vector3.down * 0.25f : Vector3.zero;
            for (int i = 0; i < 4; i++)
            {
                LineRenderer lr = _slings[i];
                if (lr == null) continue;
                bool on = sm != 0 && TowerCrane != null;
                Vector3 anchor = Vector3.zero;
                if (sm == 1 && CrewBucket != null)
                {
                    anchor = _ushki[i] != null ? _ushki[i].position : CrewBucket.TransformPoint(new Vector3(i < 2 ? 1.1f : -1.1f, 2.0f, i % 2 == 0 ? 0.9f : -0.9f));
                }
                else if (sm == 2 && PumpCrew != null && PumpCrew.SupplyTruck != null)
                {
                    Transform tt = PumpCrew.SupplyTruck.transform;
                    float sx = i < 2 ? 1.3f : -1.3f;
                    float sz = i % 2 == 0 ? 2.6f : -2.6f;
                    anchor = tt.TransformPoint(new Vector3(sx, 1.8f, sz));
                }
                else on = false;

                lr.enabled = on;
                if (on) { lr.SetPosition(0, hookPos); lr.SetPosition(1, anchor); }
            }

            // 3) Толстая струя бетона из открытого затвора рюмки прямо в опалубку
            if (_pourLine != null)
            {
                bool pour = _pouringStream.Value && CrewBucket != null && _pourMouthWorld.Value.sqrMagnitude > 1f;
                _pourLine.enabled = pour;
                if (pour)
                {
                    Vector3 top = BucketGate != null ? BucketGate.Outlet : CrewBucket.position;
                    Vector3 bot = _pourMouthWorld.Value + Vector3.down * 1.4f;
                    for (int i = 0; i < 6; i++)
                    {
                        float t = i / 5f;
                        Vector3 pt = Vector3.Lerp(top, bot, t);
                        pt.x += Mathf.Sin(Time.time * 18f + i) * 0.03f;
                        pt.z += Mathf.Cos(Time.time * 16f + i) * 0.03f;
                        _pourLine.SetPosition(i, pt);
                    }
                }
            }
        }

        // ───────── Утилиты для пары такелажников ─────────

        private void SendRiggersTo(Vector3 target, float rad, string status)
        {
            if (RiggerA != null && !RiggerA.Busy)
            {
                RiggerA.GoTo(SnapNav(target + new Vector3(-rad, 0f, 0.5f)));
                RiggerA.ServerSetActivity(CCCrewActivity.Walk);
                RiggerA.Status = status;
            }
            if (RiggerB != null && !RiggerB.Busy)
            {
                RiggerB.GoTo(SnapNav(target + new Vector3(rad, 0f, -0.5f)));
                RiggerB.ServerSetActivity(CCCrewActivity.Walk);
                RiggerB.Status = status;
            }
        }

        private bool BothRiggersNearOrTimeout(float now, float timeout)
        {
            if (now - _phaseStart > timeout) return true;
            bool aOk = RiggerA == null || RiggerA.Arrived || RiggerA.LostPath || !RiggerA.Moving;
            bool bOk = RiggerB == null || RiggerB.Arrived || RiggerB.LostPath || !RiggerB.Moving;
            return aOk && bOk;
        }

        private void RiggersWork(Vector3 facePos, CCCrewActivity act, string status)
        {
            if (RiggerA != null && !RiggerA.Busy) { RiggerA.Stop(); RiggerA.FaceTo(facePos); RiggerA.ServerSetActivity(act); RiggerA.Status = status; }
            if (RiggerB != null && !RiggerB.Busy) { RiggerB.Stop(); RiggerB.FaceTo(facePos); RiggerB.ServerSetActivity(act); RiggerB.Status = status; }
        }

        private static void KeepIdle(CCCrewCat cat, Vector3 spot, Vector3 face, string status)
        {
            if (cat == null || cat.Busy) return;
            if (!cat.Moving && (cat.Position - spot).sqrMagnitude > 2.4f * 2.4f) { cat.GoTo(spot); cat.ServerSetActivity(CCCrewActivity.Walk); }
            else if (!cat.Moving) { cat.FaceTo(face); cat.ServerSetActivity(CCCrewActivity.Idle); cat.Status = status; }
        }

        private static Vector3 SnapNav(Vector3 p)
        {
            float fl = CCCrewNavMesh.HasRoofFloorY ? CCCrewNavMesh.LastRoofFloorY : p.y;
            if (NavMesh.SamplePosition(new Vector3(p.x, fl + 0.2f, p.z), out NavMeshHit nh, 2.8f, NavMesh.AllAreas) &&
                Mathf.Abs(nh.position.y - fl) <= 1.0f)
                return nh.position;
            return NavMesh.SamplePosition(p, out nh, 4.5f, NavMesh.AllAreas) ? nh.position : p;
        }

        private static Transform FindDeep(Transform root, string exact)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == exact) return t;
            return null;
        }

        private static void EnsureMaterials()
        {
            if (s_slingMat != null) return;
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Standard");
            s_slingMat = new Material(sh) { color = new Color(0.96f, 0.76f, 0.12f) };
            s_concreteMat = new Material(sh) { color = new Color(0.56f, 0.58f, 0.55f) };
            if (s_concreteMat.HasProperty("_Smoothness")) s_concreteMat.SetFloat("_Smoothness", 0.42f);
        }
    }
}
