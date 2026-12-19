using System.Collections.Generic;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;
using UnityEngine.AI;

namespace CatCooks.Crews
{
    /// <summary>
    /// v183. БРИГАДА САНТЕХНИКОВ (4 кота) — МОДУЛЬНЫЙ МОНТАЖ ТРУБОПРОВОДА ОТ ГОТОВЫХ УЗЛОВ СЦЕНЫ:
    ///  • Башенный кран #1 НЕ возит трубы по одной — он привозит ЦЕЛУЮ СВЯЗКУ труб (PipeBundle, 6 шт. в стропах)
    ///    на площадку PipeBundlePad в общей очереди крана!
    ///  • Бригада из 4 котов сама разбирает связку и тянет две параллельные нитки (синюю холодную + красную горячую)
    ///    прямо от существующего узла C_2_1_2 (с прямыми секциями, отводами 90°, задвижками, ревизионным люком и штуцером):
    ///      – Сантехник 1 + Сантехник 2: вдвоём тащат секцию трубы (или арматуру + опору), приставляют и ПРИДЕРЖИВАЮТ на стыке;
    ///      – Сантехник 3 (сварщик): подбегает со сварочным аппаратом, ВАРИТ стык с яркими искрами, зачищает болгаркой;
    ///      – Сантехник 4 (слесарь): ставит хомуты/опоры, протягивает фланцы ключом, крутит задвижки и делает опрессовку!
    /// </summary>
    [DisallowMultipleComponent, RequireComponent(typeof(NetworkObject))]
    public sealed class CCPlumberCrew : NetworkBehaviour
    {
        [System.Serializable]
        public sealed class PipeModuleSlot
        {
            public string Label;
            public Transform ModuleRoot;
            public Vector3 WeldWorldPos;
            public bool IsLongPipe = true;
            public bool IsValveOrHatch;
        }

        [Header("Ссылки сцены")]
        public CCWorkCrane TowerCrane;
        public Transform PipeBundleObj;
        public Transform PipeBundlePad;
        public Transform CranePickDepot;

        [Header("Участники (4 кота-сантехника)")]
        public CCCrewCat CarrierA;
        public CCCrewCat CarrierB;
        public CCCrewCat WelderCat;
        public CCCrewCat FitterCat;

        [Header("Модульная трасса труб (по порядку монтажа)")]
        public List<PipeModuleSlot> Modules = new List<PipeModuleSlot>();

        [Header("Параметры")]
        public int PipesPerBundle = 6;
        public float HoldCompletedSeconds = 40f;
        public bool Log = true;

        private enum CrewPhase : byte
        {
            NeedBundle,
            CraneDeliverBundle,
            UnhookBundle,
            CarryNextModule,
            HoldAndWeld,
            GrindAndBolt,
            PressureTest,
            HoldCompleted,
            MaintenanceReset
        }

        private readonly SyncVar<int> _builtCount = new SyncVar<int>(0);
        private readonly SyncVar<int> _bundleStock = new SyncVar<int>(0);
        private readonly SyncVar<bool> _weldingNow = new SyncVar<bool>(false);
        private readonly SyncVar<Vector3> _weldPoint = new SyncVar<Vector3>(Vector3.zero);
        private readonly SyncVar<bool> _slingActive = new SyncVar<bool>(false);

        private CrewPhase _phase = CrewPhase.NeedBundle;
        private float _phaseStart, _until;
        private int _testIdx;
        private int _lastShownBuilt = -1;
        private int _lastShownStock = -1;
        private Vector3 _padPos;
        private Quaternion _padRot;
        private bool _padSaved;
        private NavMeshObstacle _bundleObs;

        private readonly LineRenderer[] _slings = new LineRenderer[4];
        private readonly Transform[] _bundlePipesVisual = new Transform[6];
        private Transform _weldSparkRoot;
        private readonly Transform[] _sparkBits = new Transform[6];
        private Light _weldLight;
        private static Material s_slingMat, s_sparkMat;

        public string PhaseName => _phase.ToString();
        public int BuiltCount => _builtCount.Value;
        public int BundleStock => _bundleStock.Value;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            s_slingMat = s_sparkMat = null;
        }

        private void Awake()
        {
            CacheBundleVisuals();
            BuildRuntimeVisuals();
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            if (TowerCrane == null)
            {
                GameObject cr = GameObject.Find("кран башенный сборка на тест");
                if (cr != null) TowerCrane = cr.GetComponent<CCWorkCrane>();
            }
            SetupCat(CarrierA, 7, 1, CCTool.Wrench);
            SetupCat(CarrierB, 7, 1, CCTool.Hammer);
            SetupCat(WelderCat, 7, 1, CCTool.Welder);
            SetupCat(FitterCat, 7, 2, CCTool.Wrench);

            if (PipeBundlePad != null)
            {
                _padPos = PipeBundlePad.position;
                _padRot = PipeBundlePad.rotation;
                _padSaved = true;
            }
            else if (PipeBundleObj != null)
            {
                _padPos = PipeBundleObj.position;
                _padRot = PipeBundleObj.rotation;
                _padSaved = true;
            }

            if (PipeBundleObj != null)
            {
                Rigidbody rb = PipeBundleObj.GetComponent<Rigidbody>();
                if (rb != null) { rb.isKinematic = true; rb.useGravity = false; }
                _bundleObs = PipeBundleObj.GetComponent<NavMeshObstacle>();
                if (_bundleObs != null) _bundleObs.enabled = true;
            }

            // Стартуем сразу с первой привезённой связкой (4 трубы), чтобы сантехники сразу работали,
            // а на 5-м модуле уже позвали Башенный кран #1 привезти следующую связку целиком!
            _builtCount.Value = 0;
            _bundleStock.Value = Mathf.Min(4, PipesPerBundle);
            _weldingNow.Value = false;
            _slingActive.Value = false;
            Enter(CrewPhase.CarryNextModule);
        }

        private static void SetupCat(CCCrewCat c, byte brig, byte rank, CCTool big)
        {
            if (c == null) return;
            c.ServerSetBrigade(brig);
            c.ServerSetRank(rank);
            c.BigTool = big;
            c.Kit = (1 << (int)CCTool.Wrench) | (1 << (int)CCTool.Hammer) | (1 << (int)CCTool.Welder) |
                    (1 << (int)CCTool.Grinder) | (1 << (int)CCTool.Tape);
        }

        private void Update()
        {
            if (IsServerInitialized) ServerTick(Time.time);
            UpdateVisuals(Time.time);
        }

        private void Enter(CrewPhase p)
        {
            _phase = p;
            _phaseStart = Time.time;
        }

        // ───────── Серверная машина состояний ─────────

        private void ServerTick(float now)
        {
            if (Modules.Count == 0) return;

            if (PipeBundleObj != null && _padSaved && (TowerCrane == null || !TowerCrane.CustomCarrying || _phase != CrewPhase.CraneDeliverBundle))
            {
                if (_phase != CrewPhase.CraneDeliverBundle)
                {
                    PipeBundleObj.position = _padPos;
                    PipeBundleObj.rotation = _padRot;
                }
            }

            switch (_phase)
            {
                case CrewPhase.NeedBundle: StepNeedBundle(now); break;
                case CrewPhase.CraneDeliverBundle: StepCraneDeliverBundle(now); break;
                case CrewPhase.UnhookBundle: StepUnhookBundle(now); break;
                case CrewPhase.CarryNextModule: StepCarryNextModule(now); break;
                case CrewPhase.HoldAndWeld: StepHoldAndWeld(now); break;
                case CrewPhase.GrindAndBolt: StepGrindAndBolt(now); break;
                case CrewPhase.PressureTest: StepPressureTest(now); break;
                case CrewPhase.HoldCompleted: StepHoldCompleted(now); break;
                case CrewPhase.MaintenanceReset: StepMaintenanceReset(now); break;
            }
        }

        private void StepNeedBundle(float now)
        {
            _weldingNow.Value = false;
            _slingActive.Value = false;
            SendCatToWait(FitterCat, _padPos + new Vector3(-2.3f, 0f, 1.4f), _padPos, CCCrewActivity.Signal, "заказывает крану новую связку труб!");
            SendCatToWait(CarrierA, _padPos + new Vector3(2.2f, 0f, 1.5f), _padPos, CCCrewActivity.WaitPartner, "ждёт связку труб от башенного крана");
            SendCatToWait(CarrierB, _padPos + new Vector3(2.2f, 0f, -1.5f), _padPos, CCCrewActivity.WaitPartner, "готовит место под связку труб");
            SendCatToWait(WelderCat, _padPos + new Vector3(-2.3f, 0f, -1.5f), _padPos, CCCrewActivity.Inspect, "проверяет электроды перед сваркой труб");

            // Ждём свободный Башенный кран #1 в общей очереди (либо при длительной занятости >40 с привозят запасную связку)
            if (TowerCrane != null && PipeBundleObj != null && TowerCrane.InstallFree)
            {
                Vector3 pickPos = CranePickDepot != null ? CranePickDepot.position : new Vector3(2533.8f, 182.3f, 2110.2f);
                PipeBundleObj.position = pickPos;
                PipeBundleObj.rotation = _padRot;
                _bundleStock.Value = PipesPerBundle; // визуально полная связка летит по воздуху!

                Vector3 attachLocal = new Vector3(0f, 1.25f, 0f);
                Vector3 dropAttach = _padPos + Vector3.up * 1.25f;
                float clearY = Mathf.Max(pickPos.y + 2.5f, _padPos.y + 13.5f);
                CCCrewCat.ServerClearArea(_padPos, 3.2f);

                if (TowerCrane.ServerBeginCustomCarry(PipeBundleObj, attachLocal, dropAttach, clearY, true))
                {
                    if (_bundleObs != null) _bundleObs.enabled = false;
                    if (Log) Debug.Log("[Сантехники] Башенный кран #1 несёт полную связку труб (6 шт.) на площадку!", this);
                    Enter(CrewPhase.CraneDeliverBundle);
                    return;
                }
            }

            if (now - _phaseStart > 45f)
            {
                if (PipeBundleObj != null && _padSaved) { PipeBundleObj.position = _padPos; PipeBundleObj.rotation = _padRot; }
                _bundleStock.Value = PipesPerBundle;
                if (Log) Debug.Log("[Сантехники] связка труб доставлена на площадку (резерв)", this);
                Enter(CrewPhase.CarryNextModule);
            }
        }

        private void StepCraneDeliverBundle(float now)
        {
            _slingActive.Value = TowerCrane != null && TowerCrane.CustomCarrying;
            if (FitterCat != null && !FitterCat.Busy)
            {
                FitterCat.FaceTo(PipeBundleObj != null ? PipeBundleObj.position : _padPos);
                FitterCat.ServerSetActivity(CCCrewActivity.Signal);
                FitterCat.Status = "принимает связку труб с башенного крана!";
            }
            if (TowerCrane == null || !TowerCrane.CustomActive)
            {
                if (PipeBundleObj != null && _padSaved) { PipeBundleObj.position = _padPos; PipeBundleObj.rotation = _padRot; }
                _slingActive.Value = false;
                Enter(CrewPhase.CarryNextModule);
                return;
            }
            if (TowerCrane.CustomAtDrop || now - _phaseStart > 48f)
            {
                TowerCrane.ServerCustomRelease();
                if (PipeBundleObj != null && _padSaved) { PipeBundleObj.position = _padPos; PipeBundleObj.rotation = _padRot; }
                if (_bundleObs != null) _bundleObs.enabled = true;
                _slingActive.Value = false;
                if (FitterCat != null && !FitterCat.Busy)
                {
                    FitterCat.GoTo(SnapNav(_padPos + new Vector3(-1.8f, 0f, 0.8f)));
                    FitterCat.ServerSetActivity(CCCrewActivity.Walk);
                    FitterCat.Status = "идёт отцеплять стропы со связки труб";
                }
                Enter(CrewPhase.UnhookBundle);
            }
        }

        private void StepUnhookBundle(float now)
        {
            _slingActive.Value = false;
            if (FitterCat != null && !FitterCat.Busy)
            {
                if (!FitterCat.Arrived && !FitterCat.LostPath && now - _phaseStart < 7f) return;
                FitterCat.Stop();
                FitterCat.FaceTo(_padPos);
                FitterCat.ServerSetActivity(CCCrewActivity.CraneUnhook);
                FitterCat.Status = "снимает стропы со связки труб";
            }
            if (now - _phaseStart < 2.2f) return;
            if (Log) Debug.Log("[Сантехники] ✔ связка из 6 модулей труб принята — продолжаем монтаж трассы!", this);
            Enter(CrewPhase.CarryNextModule);
        }

        private int _carrySub;

        private void StepCarryNextModule(float now)
        {
            _weldingNow.Value = false;
            if (_builtCount.Value >= Modules.Count)
            {
                _testIdx = 0;
                Enter(CrewPhase.PressureTest);
                return;
            }
            if (_bundleStock.Value <= 0)
            {
                Enter(CrewPhase.NeedBundle);
                return;
            }

            PipeModuleSlot slot = Modules[_builtCount.Value];
            Vector3 jointPos = slot != null ? slot.WeldWorldPos : _padPos;
            bool longPipe = slot == null || slot.IsLongPipe;
            // Ставим сварщика/слесаря строго СНАРУЖИ двух ниток (южнее синей z=2017.5 или севернее красной z=2019.2),
            // чтобы коты никогда не лезли внутрь узкого зазора между смонтированными трубами!
            float outSign = (jointPos.z >= 2018.4f) ? 1f : -1f;
            Vector3 outSide = (jointPos.x >= 2583.5f && jointPos.z >= 2018.3f)
                ? new Vector3(1.45f, 0f, 0f)
                : new Vector3(0f, 0f, outSign * 1.45f);

            if (_carrySub == 0)
            {
                ReleaseAll();
                if (CarrierA != null) { CarrierA.GoTo(SnapNav(_padPos + new Vector3(-1.4f, 0f, 1.3f))); CarrierA.ServerSetActivity(CCCrewActivity.Walk); CarrierA.Status = $"идёт к связке за «{slot.Label}»"; }
                if (CarrierB != null) { CarrierB.GoTo(SnapNav(_padPos + new Vector3(1.4f, 0f, 1.3f))); CarrierB.ServerSetActivity(CCCrewActivity.Walk); CarrierB.Status = "идёт помочь вытащить трубу из связки"; }
                if (WelderCat != null) { WelderCat.ServerSetTool(CCTool.Welder); WelderCat.GoTo(SnapNav(jointPos + outSide + new Vector3(-0.6f, 0f, 0f))); WelderCat.ServerSetActivity(CCCrewActivity.Walk); WelderCat.Status = $"несёт сварочник к стыку «{slot.Label}»"; }
                if (FitterCat != null) { FitterCat.ServerSetTool(CCTool.Wrench); FitterCat.GoTo(SnapNav(jointPos + outSide + new Vector3(0.75f, 0f, 0f))); FitterCat.ServerSetActivity(CCCrewActivity.Walk); FitterCat.Status = "готовит хомуты и опоры на стыке"; }
                _carrySub = 1;
                _phaseStart = now;
                return;
            }

            if (_carrySub == 1)
            {
                bool aOk = CarrierA == null || CarrierA.Arrived || CarrierA.LostPath;
                bool bOk = CarrierB == null || CarrierB.Arrived || CarrierB.LostPath;
                if ((!aOk || !bOk) && now - _phaseStart < 15f) return;

                if (CarrierA != null) { CarrierA.Stop(); CarrierA.FaceTo(_padPos); CarrierA.ServerSetActivity(CCCrewActivity.PickUp); CarrierA.Status = $"вытягивает «{slot.Label}» из связки"; }
                if (CarrierB != null) { CarrierB.Stop(); CarrierB.FaceTo(_padPos); CarrierB.ServerSetActivity(CCCrewActivity.PickUp); CarrierB.Status = "подхватывает второй край трубы"; }
                _until = now + 1.0f;
                _carrySub = 2;
                return;
            }

            if (_carrySub == 2)
            {
                if (now < _until) return;
                _bundleStock.Value = Mathf.Max(0, _bundleStock.Value - 1);
                Vector3 carryTarget = SnapNav(jointPos + outSide * 1.15f + new Vector3(-1.15f, 0f, 0f));
                if (CarrierA != null)
                {
                    CarrierA.ServerSetCargo(CCCargo.Pipes, longPipe && CarrierB != null);
                    CarrierA.GoTo(carryTarget);
                    CarrierA.ServerSetActivity(longPipe ? CCCrewActivity.CarryPair : CCCrewActivity.Carry);
                    CarrierA.Status = $"несёт «{slot.Label}» на монтаж";
                }
                if (CarrierB != null)
                {
                    if (longPipe && CarrierA != null)
                    {
                        CarrierB.Follow(CarrierA, new Vector3(0f, 0f, -1.4f));
                        CarrierB.ServerSetActivity(CCCrewActivity.CarryPair);
                        CarrierB.Status = "несёт второй конец трубы (пара)";
                    }
                    else
                    {
                        CarrierB.ServerSetTool(CCTool.Wrench);
                        CarrierB.GoTo(SnapNav(jointPos + outSide * 1.15f + new Vector3(1.15f, 0f, 0f)));
                        CarrierB.ServerSetActivity(CCCrewActivity.Walk);
                        CarrierB.Status = "несёт фланец и прокладку к узлу";
                    }
                }
                _carrySub = 3;
                _phaseStart = now;
                return;
            }

            // _carrySub == 3: ждём прихода переносчиков к стыку
            bool delivered = CarrierA == null || CarrierA.Arrived || CarrierA.LostPath || now - _phaseStart > 22f;
            if (!delivered) return;

            if (CarrierA != null) { CarrierA.Stop(); CarrierA.ServerSetCargo(CCCargo.None, false); }
            if (CarrierB != null) { CarrierB.StopFollow(); CarrierB.Stop(); }

            // Включаем реальный модульный элемент трубы на стыке — теперь двое придерживают, сварщик варит, слесарь тянет болты!
            _builtCount.Value = Mathf.Min(Modules.Count, _builtCount.Value + 1);
            _weldPoint.Value = jointPos;
            _weldingNow.Value = true;
            _carrySub = 0;

            if (CarrierA != null) { CarrierA.FaceTo(jointPos); CarrierA.ServerSetTool(CCTool.None); CarrierA.ServerSetActivity(CCCrewActivity.HoldUp); CarrierA.Status = $"придерживает «{slot.Label}» под сварку!"; }
            if (CarrierB != null) { CarrierB.FaceTo(jointPos); CarrierB.ServerSetTool(CCTool.None); CarrierB.ServerSetActivity(CCCrewActivity.Guide); CarrierB.Status = "центрирует фланец трубы!"; }
            if (WelderCat != null) { WelderCat.Stop(); WelderCat.FaceTo(jointPos); WelderCat.ServerSetTool(CCTool.Welder); WelderCat.ServerSetActivity(CCCrewActivity.Weld); WelderCat.Status = $"приваривает стык «{slot.Label}»!"; }
            if (FitterCat != null) { FitterCat.Stop(); FitterCat.FaceTo(jointPos); FitterCat.ServerSetTool(CCTool.Wrench); FitterCat.ServerSetActivity(CCCrewActivity.Wrench); FitterCat.Status = "затягивает болты и хомут опоры"; }

            if (Log) Debug.Log($"[Сантехники] смонтирован модуль {_builtCount.Value}/{Modules.Count}: «{slot.Label}» — варим стык!", this);
            _until = now + 4.4f;
            Enter(CrewPhase.HoldAndWeld);
        }

        private void StepHoldAndWeld(float now)
        {
            _weldingNow.Value = true;
            Vector3 jp = _weldPoint.Value;
            if (WelderCat != null && !WelderCat.Busy) { WelderCat.FaceTo(jp); WelderCat.ServerSetTool(CCTool.Welder); WelderCat.ServerSetActivity(CCCrewActivity.Weld); }
            if (FitterCat != null && !FitterCat.Busy) { FitterCat.FaceTo(jp); FitterCat.ServerSetTool(CCTool.Wrench); FitterCat.ServerSetActivity(CCCrewActivity.Wrench); }
            if (CarrierA != null && !CarrierA.Busy) { CarrierA.FaceTo(jp); CarrierA.ServerSetActivity(CCCrewActivity.HoldUp); }
            if (CarrierB != null && !CarrierB.Busy) { CarrierB.FaceTo(jp); CarrierB.ServerSetActivity(CCCrewActivity.Guide); }

            if (now < _until) return;

            _weldingNow.Value = false;
            if (WelderCat != null) { WelderCat.ServerSetTool(CCTool.Grinder); WelderCat.ServerSetActivity(CCCrewActivity.Grind); WelderCat.Status = "зачищает сварной шов болгаркой"; }
            if (FitterCat != null) { FitterCat.ServerSetTool(CCTool.Wrench); FitterCat.ServerSetActivity(CCCrewActivity.Bolt); FitterCat.Status = "дотягивает фланцевые шпильки"; }
            if (CarrierA != null) { CarrierA.ServerSetTool(CCTool.Tape); CarrierA.ServerSetActivity(CCCrewActivity.Measure); CarrierA.Status = "проверяет уклон трубы уровнем"; }
            if (CarrierB != null) { CarrierB.ServerSetTool(CCTool.Hammer); CarrierB.ServerSetActivity(CCCrewActivity.Hammer); CarrierB.Status = "подбивает клин на опоре"; }
            _until = now + 2.6f;
            Enter(CrewPhase.GrindAndBolt);
        }

        private void StepGrindAndBolt(float now)
        {
            if (now < _until) return;
            ReleaseAll();
            _carrySub = 0;
            Enter(CrewPhase.CarryNextModule);
        }

        private void StepPressureTest(float now)
        {
            _weldingNow.Value = false;
            if (now - _phaseStart < 0.1f)
            {
                if (Log) Debug.Log("[Сантехники] все модули трассы сварены — проводим опрессовку, проверку задвижек и ревизионного люка!", this);
            }

            // Выбираем 2-3 ключевых узла (задвижки/люки) для обхода и проверки давления
            int targetSlot = -1;
            for (int i = _testIdx; i < Modules.Count; i++)
            {
                if (Modules[i] != null && Modules[i].IsValveOrHatch) { targetSlot = i; break; }
            }
            if (targetSlot < 0)
            {
                SendCatToWait(FitterCat, _padPos + new Vector3(-2f, 0f, 1f), _padPos, CCCrewActivity.Cheer, "опрессовка пройдена — давление держит!");
                SendCatToWait(WelderCat, _padPos + new Vector3(2f, 0f, 1f), _padPos, CCCrewActivity.Cheer, "все швы герметичны!");
                SendCatToWait(CarrierA, _padPos + new Vector3(-2f, 0f, -1.2f), _padPos, CCCrewActivity.Inspect, "контроль магистрали");
                SendCatToWait(CarrierB, _padPos + new Vector3(2f, 0f, -1.2f), _padPos, CCCrewActivity.Inspect, "контроль опор и фланцев");
                _until = now + HoldCompletedSeconds;
                Enter(CrewPhase.HoldCompleted);
                return;
            }

            PipeModuleSlot ms = Modules[targetSlot];
            Vector3 p = ms.WeldWorldPos;
            if (_carrySub == 0)
            {
                if (FitterCat != null) { FitterCat.GoTo(SnapNav(p + new Vector3(0f, 0f, 1.4f))); FitterCat.ServerSetTool(CCTool.Wrench); FitterCat.ServerSetActivity(CCCrewActivity.Walk); FitterCat.Status = $"идёт проверить «{ms.Label}»"; }
                if (WelderCat != null) { WelderCat.GoTo(SnapNav(p + new Vector3(0f, 0f, -1.4f))); WelderCat.ServerSetTool(CCTool.Tape); WelderCat.ServerSetActivity(CCCrewActivity.Walk); WelderCat.Status = "проверяет давление в ветке"; }
                _carrySub = 1;
                _phaseStart = now;
                return;
            }
            if (_carrySub == 1)
            {
                bool fOk = FitterCat == null || FitterCat.Arrived || FitterCat.LostPath;
                if (!fOk && now - _phaseStart < 12f) return;
                if (FitterCat != null) { FitterCat.Stop(); FitterCat.FaceTo(p); FitterCat.ServerSetActivity(CCCrewActivity.Wrench); FitterCat.Status = $"крутит задвижку / проверяет люк «{ms.Label}»"; }
                if (WelderCat != null) { WelderCat.Stop(); WelderCat.FaceTo(p); WelderCat.ServerSetActivity(CCCrewActivity.Measure); WelderCat.Status = "снимает показания опрессовки"; }
                _until = now + 3.2f;
                _carrySub = 2;
                return;
            }
            if (now >= _until)
            {
                _testIdx = targetSlot + 1;
                _carrySub = 0;
            }
        }

        private void StepHoldCompleted(float now)
        {
            if (now < _until) return;
            // Для бесконечной жизни стройки: перебираем последние 4 модуля (плановая врезка/замена ветки), сохраняя базу!
            if (Log) Debug.Log("[Сантехники] плановая модернизация дальнего участка магистрали — разбираем 4 секции и варим заново!", this);
            _builtCount.Value = Mathf.Max(0, Modules.Count - 4);
            _carrySub = 0;
            Enter(CrewPhase.MaintenanceReset);
        }

        private void StepMaintenanceReset(float now)
        {
            if (now - _phaseStart < 2.0f) return;
            Enter(CrewPhase.CarryNextModule);
        }

        private void ReleaseAll()
        {
            CCCrewCat[] arr = { CarrierA, CarrierB, WelderCat, FitterCat };
            for (int i = 0; i < arr.Length; i++)
            {
                if (arr[i] == null) continue;
                arr[i].StopFollow();
                arr[i].ServerSetCargo(CCCargo.None, false);
                arr[i].ServerSetTool(CCTool.None);
            }
        }

        private static void SendCatToWait(CCCrewCat c, Vector3 spot, Vector3 face, CCCrewActivity act, string status)
        {
            if (c == null || c.Busy) return;
            Vector3 nav = SnapNav(spot);
            if (!c.Moving && (c.Position - nav).sqrMagnitude > 2.2f * 2.2f)
            {
                c.GoTo(nav);
                c.ServerSetActivity(CCCrewActivity.Walk);
                c.Status = status;
            }
            else if (!c.Moving)
            {
                c.FaceTo(face);
                c.ServerSetActivity(act);
                c.Status = status;
            }
        }

        // ───────── Визуализация модулей, связки труб, 4 строп и искр сварки (у всех клиентов) ─────────

        private void CacheBundleVisuals()
        {
            if (PipeBundleObj == null) return;
            for (int i = 0; i < 6; i++)
                _bundlePipesVisual[i] = PipeBundleObj.Find($"PipeInBundle_{i + 1}");
        }

        private void BuildRuntimeVisuals()
        {
            if (s_slingMat == null)
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                s_slingMat = new Material(sh) { color = new Color(0.95f, 0.72f, 0.08f) };
                s_sparkMat = new Material(sh) { color = new Color(1.0f, 0.76f, 0.22f) };
                s_sparkMat.EnableKeyword("_EMISSION");
                s_sparkMat.SetColor("_EmissionColor", new Color(1.0f, 0.65f, 0.12f) * 4.5f);
            }

            for (int i = 0; i < 4; i++)
            {
                GameObject sg = new GameObject("PipeBundleSling_" + i);
                sg.transform.SetParent(transform, false);
                LineRenderer lr = sg.AddComponent<LineRenderer>();
                lr.positionCount = 2;
                lr.useWorldSpace = true;
                lr.startWidth = lr.endWidth = 0.045f;
                lr.sharedMaterial = s_slingMat;
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                lr.enabled = false;
                _slings[i] = lr;
            }

            _weldSparkRoot = new GameObject("PipeWeldSparks").transform;
            _weldSparkRoot.SetParent(transform, false);
            for (int i = 0; i < _sparkBits.Length; i++)
            {
                GameObject sp = GameObject.CreatePrimitive(PrimitiveType.Cube);
                sp.name = "Spark_" + i;
                Collider col = sp.GetComponent<Collider>();
                if (col != null) Destroy(col);
                sp.transform.SetParent(_weldSparkRoot, false);
                sp.transform.localScale = new Vector3(0.055f, 0.055f, 0.16f);
                Renderer r = sp.GetComponent<Renderer>();
                if (r != null) r.sharedMaterial = s_sparkMat;
                _sparkBits[i] = sp.transform;
            }
            GameObject lg = new GameObject("WeldFlashLight");
            lg.transform.SetParent(_weldSparkRoot, false);
            _weldLight = lg.AddComponent<Light>();
            _weldLight.type = LightType.Point;
            _weldLight.color = new Color(1.0f, 0.78f, 0.35f);
            _weldLight.range = 6.5f;
            _weldLight.intensity = 4.0f;
            _weldSparkRoot.gameObject.SetActive(false);
        }

        private void UpdateVisuals(float now)
        {
            // 1. Показываем ровно _builtCount смонтированных модульных элементов трубопровода
            int built = _builtCount.Value;
            if (built != _lastShownBuilt)
            {
                _lastShownBuilt = built;
                for (int i = 0; i < Modules.Count; i++)
                {
                    if (Modules[i] != null && Modules[i].ModuleRoot != null)
                        Modules[i].ModuleRoot.gameObject.SetActive(i < built);
                }
            }

            // 2. Показываем количество оставшихся труб внутри связки на PipeBundlePad
            int stock = _bundleStock.Value;
            if (stock != _lastShownStock)
            {
                _lastShownStock = stock;
                for (int i = 0; i < _bundlePipesVisual.Length; i++)
                {
                    if (_bundlePipesVisual[i] != null)
                        _bundlePipesVisual[i].gameObject.SetActive(i < stock);
                }
            }

            // 3. 4 стропы от крюка Башенного крана #1 к связке труб во время переноса
            bool showSlings = _slingActive.Value && TowerCrane != null && PipeBundleObj != null;
            Vector3 hookPos = showSlings ? TowerCrane.HookWorldPos : Vector3.zero;
            Vector3[] corners =
            {
                new Vector3(-0.35f, 0.32f, -1.1f), new Vector3(0.35f, 0.32f, -1.1f),
                new Vector3(-0.35f, 0.32f, 1.1f),  new Vector3(0.35f, 0.32f, 1.1f)
            };
            for (int i = 0; i < 4; i++)
            {
                if (_slings[i] == null) continue;
                _slings[i].enabled = showSlings;
                if (showSlings)
                {
                    _slings[i].SetPosition(0, hookPos);
                    _slings[i].SetPosition(1, PipeBundleObj.TransformPoint(corners[i]));
                }
            }

            // 4. Яркие искры сварки прямо на стыке трубы
            bool weld = _weldingNow.Value;
            if (_weldSparkRoot != null)
            {
                _weldSparkRoot.gameObject.SetActive(weld);
                if (weld)
                {
                    Vector3 wp = _weldPoint.Value + Vector3.up * 0.25f;
                    _weldSparkRoot.position = wp;
                    for (int i = 0; i < _sparkBits.Length; i++)
                    {
                        float ph = Mathf.Repeat(now * (4.2f + i * 0.7f) + i * 0.37f, 1f);
                        float ang = i * 1.05f + now * 3.1f;
                        Vector3 dir = new Vector3(Mathf.Cos(ang) * 0.65f, 0.45f - ph * 0.9f, Mathf.Sin(ang) * 0.65f);
                        _sparkBits[i].localPosition = dir * ph * 1.15f;
                        _sparkBits[i].localRotation = Quaternion.LookRotation(dir.sqrMagnitude > 0.001f ? dir : Vector3.up);
                        float sc = Mathf.Lerp(1.1f, 0.15f, ph);
                        _sparkBits[i].localScale = new Vector3(0.05f * sc, 0.05f * sc, 0.18f * sc);
                    }
                    if (_weldLight != null) _weldLight.intensity = 2.8f + Mathf.PingPong(now * 26f, 3.2f);
                }
            }
        }

        private static Vector3 SnapNav(Vector3 p)
        {
            float fl = CCCrewNavMesh.HasRoofFloorY ? CCCrewNavMesh.LastRoofFloorY : p.y;
            if (NavMesh.SamplePosition(new Vector3(p.x, fl + 0.2f, p.z), out NavMeshHit nh, 2.5f, NavMesh.AllAreas) &&
                Mathf.Abs(nh.position.y - fl) <= 1.0f)
                return nh.position;
            return NavMesh.SamplePosition(p, out nh, 4.0f, NavMesh.AllAreas) ? nh.position : p;
        }
    }
}
