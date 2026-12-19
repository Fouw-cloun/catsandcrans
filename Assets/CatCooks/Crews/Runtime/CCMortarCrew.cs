using System.Collections.Generic;
using CatCooks.Level;
using CatCooks.SiteTools;
using FishNet.Object;
using UnityEngine;
using UnityEngine.AI;

namespace CatCooks.Crews
{
    /// <summary>
    /// v173. БРИГАДА КАМЕНЩИКОВ / РАСТВОРЩИКОВ (4 кота):
    ///  1) Обвязка мешков цемента и песка → коты носят мешки ПО ДВОЕ (CarryPair) к бетономешалке или банке бетона.
    ///  2) Вода из трубы: кот с гаечным ключом (spanner1) открывает выход/вентиль, подключает шланг и брандспойт,
    ///     у бетономешалки ЗАЛЕЗАЕТ НА СТРЕМЯНКУ и поливает живой струёй WaterJet прямо ВНУТРЬ горловины барабана!
    ///  3) Замес: бетономешалка работает дольше (~15 с), двое при необходимости катят её на колёсах;
    ///     в банке бетона (banka1 (1)) — красивое густое текстурированное заполнение точно по внутренней полости тары (CookwareLiquidVisual)!
    ///  4) Автокран (2 кота) по заявке подносит банку на 4 жгутах строповки поближе к швам.
    ///  5) Все 4 кота набирают раствор в крупные вёдра (bucket) и с мастерками (shelma) индивидуально замазывают щели
    ///     между плитами крыши — мультяшные швы с густой текстурой бетона, каплями и мазками по краям!
    /// </summary>
    [DisallowMultipleComponent, RequireComponent(typeof(NetworkObject))]
    public sealed class CCMortarCrew : NetworkBehaviour
    {
        [Header("Участники (4 кота)")]
        public List<CCCrewCat> Cats = new List<CCCrewCat>();

        [Header("Ссылки сцены (автопоиск при пустом)")]
        public CCHouseBuild Site;
        public ConcreteMixer Mixer;
        public Transform ConcreteTub;
        public HydrantNut WaterOutlet;
        public HydrantNut WaterValve;
        public HoseRingItem HoseRing;
        public NozzleGunItem NozzleGun;
        public CCLiftGear MixerLadder;
        public Transform BagDropSpot;
        public Transform RestPoint;

        [Header("Параметры")]
        public int BagsPerDelivery = 6;
        public int BatchesPerMix = 12;
        [Tooltip("Сколько секунд крутится бетономешалка на один замес")]
        public float MixerRunSeconds = 15.0f;
        public bool Log = true;

        private enum BatchPhase : byte
        {
            NeedBags,
            RollingMixer,
            CarryingBags,
            GettingWater,
            Mixing,
            PouringFromMixer,
            Grouting
        }

        private sealed class Seam
        {
            public int Id;
            public Vector3 A, B, Mid;
            public bool Done;
            public CCCrewCat ClaimedBy;
        }

        private sealed class GroutWorker
        {
            public CCCrewCat Cat;
            public int Step;
            public int Charges;
            public Seam Target;
            public float Until;
            public Vector3 LastSupplyPos;
            public float NextTrackAt;
        }

        private BatchPhase _phase = BatchPhase.NeedBags;
        private float _phaseStart, _until;
        private bool _useMixer = true;
        private int _bagsLeft;
        private int _bagsAdded;
        private int _mortarPool;
        private bool _pairCarryStarted;
        private int _carrySubStep;
        private int _waterSubStep;          // 0=к трубе, 1=ключ, 2=к мешалке/стремянке, 3=лезет на стремянку, 4=льёт в горловину, 5=слезает и закрывает
        private Vector3 _nozzleHomePos;
        private Quaternion _nozzleHomeRot;
        private bool _nozzleSaved;
        private bool _mixerRollInit;
        private Vector3 _mixerRollGoal;
        private float _mixerPivotH = 0.79f;
        private Transform _bagBundleRoot;
        private readonly List<GameObject> _bagVisuals = new List<GameObject>();
        private Transform _tubMortarVisual;
        private float _tubFillShown;
        private readonly List<Seam> _seams = new List<Seam>();
        private readonly List<GroutWorker> _workers = new List<GroutWorker>();
        private bool _seamsBuilt;
        private float _nextCraneReq;
        private readonly RaycastHit[] _groundHits = new RaycastHit[16];
        private readonly Collider[] _vehCheck = new Collider[12];

        private static Texture2D s_concreteTex;
        private static Mesh s_tubConcreteMesh;
        private static Material s_mortarMat, s_tubConcreteMat, s_splatterMat, s_cementBagMat, s_sandBagMat, s_strapMat, s_woodMat;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            s_concreteTex = null; s_tubConcreteMesh = null;
            s_mortarMat = s_tubConcreteMat = s_splatterMat = s_cementBagMat = s_sandBagMat = s_strapMat = s_woodMat = null;
        }

        private void Awake() { AutoWire(); }

        public void AutoWire()
        {
            if (Site == null) Site = FindFirstObjectByType<CCHouseBuild>();
            if (Mixer == null) Mixer = FindFirstObjectByType<ConcreteMixer>();
            if (ConcreteTub == null)
            {
                GameObject tb = GameObject.Find("banka1 (1)");
                if (tb == null) tb = GameObject.Find("рюмка бетона (1)");
                if (tb == null) tb = GameObject.Find("banka1");
                if (tb != null) ConcreteTub = tb.transform;
            }
            if (HoseRing == null) HoseRing = FindFirstObjectByType<HoseRingItem>();
            if (NozzleGun == null) NozzleGun = FindFirstObjectByType<NozzleGunItem>();
            if (MixerLadder == null && Mixer != null)
            {
                CCLiftGear best = null; float bd = float.MaxValue;
                foreach (CCLiftGear g in FindObjectsByType<CCLiftGear>(FindObjectsSortMode.None))
                {
                    if (g == null || g.Kind != CCLiftGear.GearKind.Ladder) continue;
                    float d = (g.transform.position - Mixer.transform.position).sqrMagnitude;
                    if (d < bd) { bd = d; best = g; }
                }
                MixerLadder = best;
            }
            if (WaterOutlet == null || WaterValve == null)
            {
                foreach (HydrantNut hn in FindObjectsByType<HydrantNut>(FindObjectsSortMode.None))
                {
                    if (hn == null) continue;
                    if (hn.Kind == HydrantNut.NutKind.SideOutlet && hn.transform.position.y > 164f && hn.transform.position.y < 172f)
                    {
                        if (WaterOutlet == null) WaterOutlet = hn;
                        if (WaterValve == null && hn.TopValve != null) WaterValve = hn.TopValve;
                    }
                }
                if (WaterValve == null)
                {
                    foreach (CCColdPipeValve cv in FindObjectsByType<CCColdPipeValve>(FindObjectsSortMode.None))
                        if (cv != null && cv.fluid == CCPipeFluid.Cold && cv.nut != null && cv.transform.position.y > 164f && cv.transform.position.y < 172f)
                        { WaterValve = cv.nut; break; }
                }
            }
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            AutoWire();
            _workers.Clear();
            foreach (CCCrewCat c in Cats)
            {
                if (c == null) continue;
                c.ServerSetBrigade(1);
                c.ServerSetRank(1);
                _workers.Add(new GroutWorker { Cat = c });
            }
            if (Mixer != null)
            {
                float gY = GroundY(Mixer.transform.position);
                _mixerPivotH = Mathf.Clamp(Mixer.transform.position.y - gY, 0.02f, 2.0f);
            }
            if (NozzleGun != null)
            {
                _nozzleHomePos = NozzleGun.transform.position;
                _nozzleHomeRot = NozzleGun.transform.rotation;
                _nozzleSaved = true;
            }
            SpawnBagBundle(BagsPerDelivery);
            EnterPhase(BatchPhase.CarryingBags);
        }

        private void Update()
        {
            // лёгкое живое колыхание поверхности густого бетона в банке (у всех клиентов)
            if (_tubMortarVisual != null && _tubMortarVisual.gameObject.activeSelf && _tubFillShown > 0.05f)
            {
                float wob = Mathf.Sin(Time.time * 2.1f) * 0.9f;
                _tubMortarVisual.localRotation = Quaternion.Euler(wob, 0f, Mathf.Cos(Time.time * 1.7f) * 0.9f);
            }

            if (!IsServerInitialized || Cats.Count == 0) return;
            if (!_seamsBuilt && CCCrewNavMesh.HasRoofFloorY)
            {
                BuildRoofSeams();
                _seamsBuilt = true;
            }

            float now = Time.time;
            switch (_phase)
            {
                case BatchPhase.NeedBags: StepNeedBags(now); break;
                case BatchPhase.RollingMixer: StepRollingMixer(Time.deltaTime, now); break;
                case BatchPhase.CarryingBags: StepCarryingBags(now); break;
                case BatchPhase.GettingWater: StepGettingWater(now); break;
                case BatchPhase.Mixing: StepMixing(now); break;
                case BatchPhase.PouringFromMixer: StepPouringFromMixer(now); break;
                case BatchPhase.Grouting: StepGrouting(now); break;
            }
        }

        private void EnterPhase(BatchPhase p)
        {
            _phase = p;
            _phaseStart = Time.time;
            _pairCarryStarted = false;
            _carrySubStep = 0;
            _waterSubStep = 0;
            _mixerRollInit = false;
        }

        private Vector3 ActiveStationPos()
        {
            if (_useMixer && Mixer != null) return Mixer.transform.position;
            if (ResolveLiveSupply(out Vector3 livePos, out _)) return livePos;
            return RestPoint != null ? RestPoint.position : transform.position;
        }

        private Vector3 MixerBowlMouthPos()
        {
            if (Mixer != null && Mixer.Drum != null)
            {
                Renderer r = Mixer.Drum.GetComponent<Renderer>();
                if (r != null) return new Vector3(r.bounds.center.x, r.bounds.max.y - 0.12f, r.bounds.center.z);
                return Mixer.Drum.position + Vector3.up * 0.85f;
            }
            return ActiveStationPos() + Vector3.up * 1.45f;
        }

        private Vector3 MixerLadderBasePos()
        {
            Vector3 mouth = MixerBowlMouthPos();
            float fl = GroundY(mouth);
            // ставим нашу реальную раскладную стремянку с чистой стороны от барабана (не втыкаемся в раму и не лезем к бетоновозу!)
            Vector3 pref = Mixer != null ? Mixer.transform.right : Vector3.right;
            pref.y = 0f;
            if (pref.sqrMagnitude < 0.01f) pref = Vector3.right;
            pref.Normalize();
            Vector3[] dirs = { pref, -pref, Mixer != null ? -Mixer.transform.forward : Vector3.back, Mixer != null ? Mixer.transform.forward : Vector3.forward };
            for (int i = 0; i < dirs.Length; i++)
            {
                Vector3 d = dirs[i]; d.y = 0f;
                if (d.sqrMagnitude < 0.01f) continue;
                Vector3 cand = new Vector3(mouth.x, fl, mouth.z) + d.normalized * 1.65f;
                if (NavMesh.SamplePosition(cand, out NavMeshHit nh, 0.9f, NavMesh.AllAreas) &&
                    Mathf.Abs(nh.position.y - fl) <= 0.5f && !NearAnyVehicle(nh.position, 2.2f))
                    return nh.position;
            }
            return SnapNav(new Vector3(mouth.x, fl, mouth.z) + pref * 1.65f);
        }

        private bool NearAnyVehicle(Vector3 pos, float radius)
        {
            int n = Physics.OverlapSphereNonAlloc(pos + Vector3.up * 0.9f, radius, _vehCheck, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Collider c = _vehCheck[i];
                if (c != null && c.GetComponentInParent<NetworkVehicle>() != null) return true;
            }
            return false;
        }

        private Vector3 SafeStationSpot(Vector3 station, float baseAngleDeg, float dist)
        {
            float fl = GroundY(station);
            for (int k = 0; k < 8; k++)
            {
                float ang = baseAngleDeg + k * 45f;
                Vector3 cand = new Vector3(station.x, fl, station.z) + Quaternion.Euler(0f, ang, 0f) * Vector3.forward * dist;
                if (NavMesh.SamplePosition(cand, out NavMeshHit nh, 0.9f, NavMesh.AllAreas) &&
                    Mathf.Abs(nh.position.y - fl) <= 0.6f && !NearAnyVehicle(nh.position, 2.4f))
                    return nh.position;
            }
            return SnapNav(station + Quaternion.Euler(0f, baseAngleDeg, 0f) * Vector3.forward * dist);
        }

        private Vector3 BagZonePos()
        {
            if (BagDropSpot != null) return BagDropSpot.position;
            if (RestPoint != null) return RestPoint.position + new Vector3(-3.2f, 0f, -2.0f);
            return ActiveStationPos() + new Vector3(-4.5f, 0f, 0f);
        }

        // ───────── 1. Доставка обвязки мешков ─────────

        private void StepNeedBags(float now)
        {
            for (int i = 0; i < Cats.Count; i++)
            {
                CCCrewCat c = Cats[i];
                if (c == null) continue;
                c.ServerSetActivity(i == 0 ? CCCrewActivity.Signal : CCCrewActivity.WaitPartner);
                c.FaceTo(BagZonePos());
                c.Status = i == 0 ? "машет крану: давай мешки цемента!" : "ждёт обвязку мешков";
            }
            if (now - _phaseStart >= 4.5f)
            {
                SpawnBagBundle(BagsPerDelivery);
                if (Log) Debug.Log("[Растворщики] доставлена новая обвязка мешков (цемент + песок)", this);
                DecideNextStation();
            }
        }

        private void DecideNextStation()
        {
            if (Mixer != null && ConcreteTub != null) _useMixer = !_useMixer;
            else _useMixer = Mixer != null;
            _bagsAdded = 0;

            Seam nextS = NextUngroutedSeam(ActiveStationPos());
            if (ConcreteTub != null && nextS != null && CCMobileCraneCrew.Active != null && Time.time >= _nextCraneReq)
            {
                float dist = FlatDist(ConcreteTub.position, nextS.Mid);
                if (dist > 7.0f)
                {
                    Vector3 drop = SafeStationSpot(nextS.Mid, 35f, 2.5f);
                    if (CCMobileCraneCrew.Active.ServerRequestRelocate(ConcreteTub, drop, "банка с бетоном"))
                        _nextCraneReq = Time.time + 35f;
                }
            }

            if (_useMixer && Mixer != null && !Mixer.IsPlayerGrabbing && nextS != null && FlatDist(Mixer.transform.position, nextS.Mid) > 16f)
            {
                _mixerRollGoal = SnapNav(nextS.Mid + new Vector3(2.8f, 0f, -2.2f));
                EnterPhase(BatchPhase.RollingMixer);
                return;
            }
            EnterPhase(BatchPhase.CarryingBags);
        }

        // ───────── 1b. Перекатывание бетономешалки на колёсах вдвоём ─────────

        private void StepRollingMixer(float dt, float now)
        {
            if (Mixer == null || Mixer.IsPlayerGrabbing || Cats.Count < 2) { EnterPhase(BatchPhase.CarryingBags); return; }
            CCCrewCat c0 = Cats[0], c1 = Cats[1];
            if (!_mixerRollInit)
            {
                _mixerRollInit = true;
                Vector3 side = Mixer.transform.right * 1.05f;
                c0.GoTo(SnapNav(Mixer.transform.position + side));
                c1.GoTo(SnapNav(Mixer.transform.position - side));
                c0.Status = "идёт катить бетономешалку";
                c1.Status = "помогает катить бетономешалку";
                return;
            }
            if (FlatDist(c0.Position, Mixer.transform.position) > 2.8f && now - _phaseStart < 10f) return;

            Vector3 cur = Mixer.transform.position;
            Vector3 flat = new Vector3(_mixerRollGoal.x - cur.x, 0f, _mixerRollGoal.z - cur.z);
            float dist = flat.magnitude;
            if (dist < 0.85f || now - _phaseStart > 20f)
            {
                c0.ServerDetach(); c1.ServerDetach();
                c0.ServerPlace(SafeStationSpot(Mixer.transform.position, 90f, 1.55f));
                c1.ServerPlace(SafeStationSpot(Mixer.transform.position, -90f, 1.55f));
                EnterPhase(BatchPhase.CarryingBags);
                return;
            }

            Vector3 dir = flat / dist;
            Vector3 next = cur + dir * Mathf.Min(dist, 2.0f * dt);
            next.y = GroundY(next) + _mixerPivotH;
            Mixer.transform.position = next;
            Transform wh = Mixer.transform.Find("wheels");
            if (wh != null) wh.Rotate(Vector3.right * (140f * dt), Space.Self);

            c0.ServerAttach(Mixer.transform, new Vector3(0.011f, -0.01f, 0f), next);
            c1.ServerAttach(Mixer.transform, new Vector3(-0.011f, -0.01f, 0f), next);
            c0.FaceTo(_mixerRollGoal); c1.FaceTo(_mixerRollGoal);
            c0.ServerSetActivity(CCCrewActivity.Push); c1.ServerSetActivity(CCCrewActivity.Push);
            c0.Status = "катит бетономешалку на колёсах"; c1.Status = "катит бетономешалку вдвоём";
        }

        // ───────── 2. Переноска мешков цемента/песка ПО ДВОЕ ─────────

        private void StepCarryingBags(float now)
        {
            if (Cats.Count < 2) { EnterPhase(BatchPhase.GettingWater); return; }
            CCCrewCat a = Cats[0], b = Cats[1];
            Vector3 bagsPos = BagZonePos();
            Vector3 dst = ActiveStationPos();
            for (int i = 2; i < Cats.Count; i++)
            {
                CCCrewCat helper = Cats[i];
                if (helper == null || helper.Busy) continue;
                Vector3 st = SafeStationSpot(dst, i * 115f, 2.0f);
                if (FlatDist(helper.Position, dst) > 3.2f)
                {
                    if (!helper.Moving) { helper.GoTo(st); helper.ServerSetActivity(CCCrewActivity.Walk); helper.Status = "идёт готовить место замеса"; }
                }
                else if (!helper.Moving)
                {
                    helper.FaceTo(dst);
                    helper.ServerSetTool(i == 2 ? CCTool.Shovel : CCTool.Wrench);
                    helper.ServerSetActivity(CCCrewActivity.Inspect);
                    helper.Status = i == 2 ? "готовит лопату к замесу" : "проверяет подачу воды";
                }
            }

            if (_bagsAdded >= 2)
            {
                a.ServerSetCargo(CCCargo.None, false); b.StopFollow();
                EnterPhase(BatchPhase.GettingWater);
                return;
            }
            if (_bagsLeft <= 0) { EnterPhase(BatchPhase.NeedBags); return; }

            switch (_carrySubStep)
            {
                case 0:
                    if (!_pairCarryStarted)
                    {
                        _pairCarryStarted = true;
                        a.ServerSetTool(CCTool.None); b.ServerSetTool(CCTool.None);
                        a.GoTo(SnapNav(bagsPos + Vector3.right * 0.85f));
                        b.GoTo(SnapNav(bagsPos - Vector3.right * 0.85f));
                        a.ServerSetActivity(CCCrewActivity.Walk); b.ServerSetActivity(CCCrewActivity.Walk);
                        a.Status = "идёт за мешком (вдвоём)"; b.Status = "идёт за мешком (напарник)";
                    }
                    if ((a.Arrived && b.Arrived) || now - _phaseStart > 16f)
                    {
                        a.FaceTo(bagsPos); b.FaceTo(bagsPos);
                        a.ServerSetActivity(CCCrewActivity.PickUp); b.ServerSetActivity(CCCrewActivity.PickUp);
                        a.Status = _bagsAdded == 0 ? "поднимают мешок цемента вдвоём" : "поднимают мешок песка вдвоём";
                        _until = now + 0.9f;
                        _carrySubStep = 1;
                    }
                    break;

                case 1:
                    if (now < _until) return;
                    ConsumeOneBagVisual();
                    CCCargo bagCargo = _bagsAdded == 0 ? CCCargo.Mortar : CCCargo.Sand;
                    a.ServerSetCargo(bagCargo, true);
                    b.Follow(a, new Vector3(0f, 0f, -1.35f));
                    a.ServerSetActivity(CCCrewActivity.CarryPair); b.ServerSetActivity(CCCrewActivity.CarryPair);
                    a.Status = _bagsAdded == 0 ? "несут мешок цемента вдвоём" : "несут мешок песка вдвоём";
                    b.Status = "помогает нести мешок";
                    a.GoTo(SnapNav(dst + (a.Position - dst).normalized * 1.55f));
                    _carrySubStep = 2;
                    break;

                case 2:
                    a.ServerSetActivity(CCCrewActivity.CarryPair);
                    if (a.Arrived || a.LostPath || now - _phaseStart > 35f)
                    {
                        b.StopFollow();
                        a.ServerSetCargo(CCCargo.None, false);
                        a.FaceTo(dst); b.FaceTo(dst);
                        a.ServerSetActivity(CCCrewActivity.Pour); b.ServerSetActivity(CCCrewActivity.PutDown);
                        a.Status = _bagsAdded == 0 ? "засыпает цемент" : "засыпает песок";
                        _until = now + 1.4f;
                        _carrySubStep = 3;
                    }
                    break;

                case 3:
                    if (now < _until) return;
                    _bagsAdded++;
                    if (_useMixer && Mixer != null) Mixer.ServerSetMortarFill(_bagsAdded * 0.28f);
                    else SetTubVisual(_bagsAdded * 0.30f);
                    _pairCarryStarted = false;
                    _carrySubStep = 0;
                    _phaseStart = now;
                    break;
            }
        }

        // ───────── 3. Вода: ключ → труба → шланг → НАША стремянка (CCLiftGear) у бетономешалки → заливка струёй ВНУТРЬ барабана! ─────────

        private void StepGettingWater(float now)
        {
            CCCrewCat wCat = Cats.Count >= 4 ? Cats[3] : Cats[0];
            Vector3 dst = _useMixer ? MixerBowlMouthPos() : (ActiveStationPos() + Vector3.up * 0.55f);
            Vector3 station = ActiveStationPos();

            // остальные 3 кота ждут строго у активной бетономешалки/банки (не у бетоновоза!)
            for (int i = 0; i < Cats.Count; i++)
            {
                CCCrewCat c = Cats[i];
                if (c == null || c == wCat || c.Busy) continue;
                if (FlatDist(c.Position, station) > 3.2f)
                {
                    if (!c.Moving) { c.GoTo(SafeStationSpot(station, i * 110f, 2.0f)); c.ServerSetActivity(CCCrewActivity.Walk); c.Status = "идёт к месту замеса"; }
                }
                else if (!c.Moving)
                {
                    c.FaceTo(station);
                    c.ServerSetActivity(CCCrewActivity.WaitPartner);
                    c.Status = "ждёт воду для замеса";
                }
            }

            if (WaterValve == null && WaterOutlet == null)
            {
                if (now - _phaseStart > 2.5f) EnterPhase(BatchPhase.Mixing);
                return;
            }

            Vector3 pipePos = WaterOutlet != null ? WaterOutlet.transform.position : WaterValve.transform.position;
            Vector3 ladderBase = _useMixer ? MixerLadderBasePos() : SafeStationSpot(ActiveStationPos(), 45f, 1.95f);

            switch (_waterSubStep)
            {
                case 0:
                    wCat.ServerSetTool(CCTool.Wrench);
                    wCat.GoTo(SnapNav(pipePos + Vector3.forward * 1.15f));
                    wCat.ServerSetActivity(CCCrewActivity.Walk);
                    wCat.Status = "идёт с ключом открыть трубу воды";
                    _waterSubStep = 1;
                    break;

                case 1:
                    if (!wCat.Arrived && !wCat.LostPath && now - _phaseStart < 14f) return;
                    wCat.FaceTo(pipePos);
                    wCat.ServerSetTool(CCTool.Wrench);
                    wCat.ServerSetActivity(CCCrewActivity.Wrench);
                    wCat.Status = "откручивает трубу гаечным ключом";
                    if (WaterOutlet != null) WaterOutlet.ServerCatOpenOutlet();
                    if (WaterValve != null) WaterValve.ServerSetLever(true);
                    if (HoseRing != null && WaterOutlet != null && !HoseRing.IsAttached)
                        HoseRing.ServerAttachTo(WaterOutlet);
                    _until = now + 1.8f;
                    _waterSubStep = 2;
                    break;

                case 2:
                    if (now < _until) return;
                    if (_useMixer && MixerLadder != null && (MixerLadder.Free || MixerLadder.Holder == wCat))
                    {
                        MixerLadder.ServerReserve(wCat);
                        MixerLadder.ServerSetDown(ladderBase, dst);
                        MixerLadder.ServerRaise(1.55f); // раскладывает НАШУ реальную стремянку (лестница (3)) в А-форму!
                    }
                    wCat.ServerSetTool(CCTool.Hose);
                    wCat.GoTo(ladderBase);
                    wCat.ServerSetActivity(CCCrewActivity.Walk);
                    wCat.Status = _useMixer ? "несёт брандспойт к стремянке у бетономешалки" : "тянет брандспойт к банке";
                    _waterSubStep = 3;
                    break;

                case 3:
                    if (!wCat.Arrived && !wCat.LostPath && now - _phaseStart < 28f) return;
                    if (_useMixer)
                    {
                        Vector3 climbTop = (MixerLadder != null && MixerLadder.Holder == wCat)
                            ? MixerLadder.LadderClimbPoint(1.50f)
                            : (ladderBase + Vector3.up * 1.42f);
                        wCat.FaceTo(dst);
                        wCat.ServerClimbTo(climbTop, ladderBase, true);
                        wCat.Status = "лезет на стремянку залить воду в барабан";
                        _waterSubStep = 4;
                    }
                    else
                    {
                        StartSprayingWater(wCat, dst, now);
                        _waterSubStep = 5;
                    }
                    break;

                case 4:
                    wCat.FaceTo(dst);
                    if (!wCat.Arrived && !wCat.LostPath && now - _phaseStart < 34f) return;
                    StartSprayingWater(wCat, dst, now);
                    _waterSubStep = 5;
                    break;

                case 5:
                    if (now < _until)
                    {
                        wCat.FaceTo(dst);
                        if (NozzleGun != null && !NozzleGun.IsHeld) AimNozzleAt(wCat, dst);
                        return;
                    }
                    if (NozzleGun != null && !NozzleGun.IsHeld)
                    {
                        NozzleGun.ServerCatSetFiring(false);
                        if (_nozzleSaved) { NozzleGun.transform.position = _nozzleHomePos; NozzleGun.transform.rotation = _nozzleHomeRot; }
                        if (NozzleGun.Body != null) NozzleGun.Body.isKinematic = false;
                    }
                    // v191: НЕ перекрываем основной вентиль WaterValve (раньше ServerSetLever(false) отключал воду у брандспойта игрока!)
                    wCat.ServerSetTool(CCTool.None);
                    if (!wCat.OnMesh) wCat.GoTo(ladderBase);
                    if (MixerLadder != null && MixerLadder.Holder == wCat) MixerLadder.ServerRelease(wCat);
                    wCat.Status = "залил воду и выключил ствол";
                    EnterPhase(BatchPhase.Mixing);
                    break;
            }
        }

        private void StartSprayingWater(CCCrewCat wCat, Vector3 targetMouth, float now)
        {
            wCat.FaceTo(targetMouth);
            wCat.ServerSetActivity(CCCrewActivity.Pour);
            wCat.Status = _useMixer ? "льёт воду со стремянки прямо в барабан" : "заливает воду из брандспойта в банку";
            AimNozzleAt(wCat, targetMouth);
            if (NozzleGun != null && !NozzleGun.IsHeld)
            {
                if (NozzleGun.Body != null) NozzleGun.Body.isKinematic = true;
                NozzleGun.ServerCatSetFiring(true);
            }
            _until = now + 4.2f;
        }

        private void AimNozzleAt(CCCrewCat wCat, Vector3 targetMouth)
        {
            if (NozzleGun == null || NozzleGun.IsHeld) return;
            // v174: у NozzleGunItem струя JetDroplets бьёт строго по +transform.forward (раньше было -dir и кот лил воду в себя!)
            Vector3 flatToMouth = Vector3.ProjectOnPlane(targetMouth - wCat.Position, Vector3.up);
            Vector3 fwd = flatToMouth.sqrMagnitude > 0.01f ? flatToMouth.normalized : wCat.transform.forward;
            Vector3 aimFrom = wCat.Position + Vector3.up * 0.72f + fwd * 0.56f;
            Vector3 target = targetMouth - Vector3.up * 0.24f;
            Vector3 dir = (target - aimFrom).normalized;
            NozzleGun.transform.position = aimFrom;
            if (dir.sqrMagnitude > 0.01f) NozzleGun.transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
        }

        // ───────── 4. Замес: бетономешалка крутится дольше (15 с) ИЛИ лопатами в банке ─────────

        private void StepMixing(float now)
        {
            Vector3 dst = ActiveStationPos();
            float elapsed = now - _phaseStart;
            float mixDur = Mathf.Max(8f, MixerRunSeconds);
            if (_useMixer && Mixer != null)
            {
                for (int i = 0; i < Cats.Count; i++)
                {
                    CCCrewCat c = Cats[i];
                    if (c == null || c.Busy) continue;
                    // гарантируем, что ВСЕ коты подходят именно к бетономешалке, а не стоят на полпути у бетоновоза!
                    if (FlatDist(c.Position, dst) > 2.95f)
                    {
                        if (!c.Moving)
                        {
                            c.GoTo(SafeStationSpot(dst, i * 95f, 1.75f));
                            c.ServerSetActivity(CCCrewActivity.Walk);
                            c.Status = "подходит к бетономешалке";
                        }
                        continue;
                    }
                    if (i == 0)
                    {
                        c.FaceTo(dst);
                        c.ServerSetTool(CCTool.None);
                        c.ServerSetActivity(CCCrewActivity.Inspect);
                        c.Status = "мешает бетон в бетономешалке";
                        Mixer.ServerSetSpinning(true);
                        Mixer.ServerSetMortarFill(Mathf.Lerp(0.55f, 1.0f, Mathf.Clamp01(elapsed / mixDur)));
                    }
                    else if (i == 1)
                    {
                        c.FaceTo(dst);
                        c.ServerSetTool(CCTool.Shovel);
                        c.ServerSetActivity(CCCrewActivity.Stir);
                        c.Status = "подсыпает смесь лопатой в барабан";
                    }
                    else
                    {
                        c.FaceTo(dst);
                        c.ServerSetTool(i == 2 ? CCTool.Trowel : CCTool.None);
                        c.ServerSetActivity(CCCrewActivity.Inspect);
                        c.Status = i == 2 ? "готовит ведро и мастерок" : "следит за замесом";
                    }
                }
                if (elapsed >= mixDur) EnterPhase(BatchPhase.PouringFromMixer);
            }
            else
            {
                for (int i = 0; i < Cats.Count; i++)
                {
                    CCCrewCat c = Cats[i];
                    if (c == null || c.Busy) continue;
                    if (FlatDist(c.Position, dst) > 2.85f)
                    {
                        if (!c.Moving) { c.GoTo(SafeStationSpot(dst, i * 90f, 1.85f)); c.ServerSetActivity(CCCrewActivity.Walk); c.Status = "подходит к банке бетона"; }
                        continue;
                    }
                    c.FaceTo(dst);
                    if (i < 2)
                    {
                        c.ServerSetTool(CCTool.Shovel);
                        c.ServerSetActivity(CCCrewActivity.Stir);
                        c.Status = "мешает густой бетон в банке лопатой";
                    }
                    else
                    {
                        c.ServerSetTool(CCTool.Trowel);
                        c.ServerSetActivity(CCCrewActivity.Inspect);
                        c.Status = "готовится набирать раствор в ведро";
                    }
                }
                SetTubVisual(Mathf.Lerp(0.50f, 1.0f, Mathf.Clamp01(elapsed / 9.5f)));
                if (elapsed >= 9.5f)
                {
                    _mortarPool = BatchesPerMix;
                    StartGrouting();
                }
            }
        }

        private void StepPouringFromMixer(float now)
        {
            if (Mixer == null) { _mortarPool = BatchesPerMix; StartGrouting(); return; }
            float elapsed = now - _phaseStart;
            CCCrewCat op = Cats[0];
            op.FaceTo(Mixer.transform.position);
            op.ServerSetActivity(CCCrewActivity.Pull);
            op.Status = "выгружает готовый бетон из мешалки";
            if (elapsed < 3.4f)
            {
                Mixer.ServerSetTurnAngle(Mathf.Lerp(0f, 54f, elapsed / 2.6f));
                SetTubVisual(Mathf.Clamp01(elapsed / 3.0f));
            }
            else
            {
                Mixer.ServerSetTurnAngle(0f);
                Mixer.ServerSetSpinning(false);
                Mixer.ServerSetMortarFill(0.18f);
                _mortarPool = BatchesPerMix;
                StartGrouting();
            }
        }

        // ───────── 5. Индивидуальная замазка щелей между плит ─────────

        private void StartGrouting()
        {
            EnterPhase(BatchPhase.Grouting);
            if (ConcreteTub != null && CCMobileCraneCrew.Active != null && Time.time >= _nextCraneReq)
            {
                Seam nextS = NextUngroutedSeam(ConcreteTub.position);
                if (nextS != null && FlatDist(ConcreteTub.position, nextS.Mid) > 7.5f)
                {
                    Vector3 drop = SafeStationSpot(nextS.Mid, 40f, 2.5f);
                    if (CCMobileCraneCrew.Active.ServerRequestRelocate(ConcreteTub, drop, "банка с бетоном"))
                        _nextCraneReq = Time.time + 40f;
                }
            }
            for (int i = 0; i < _workers.Count; i++)
            {
                GroutWorker w = _workers[i];
                w.Step = 0; w.Charges = 0; w.Target = null; w.Until = 0f;
            }
        }

        /// <summary>v178: динамическая проверка банки с бетоном (ConcreteTub):
        /// если игрок перенёс банку в другое место — коты сразу перестраивают маршрут к новой точке;
        /// если банку держит игрок в руках, поднял кран или скинул с крыши — коты не ломаются, а ищут другую банку / бетономешалку или вежливо ждут!</summary>
        private bool ResolveLiveSupply(out Vector3 livePos, out bool isWaitingForHeldTub)
        {
            isWaitingForHeldTub = false;
            float roofY = CCCrewNavMesh.HasRoofFloorY ? CCCrewNavMesh.LastRoofFloorY : (RestPoint != null ? RestPoint.position.y : transform.position.y);

            if (ConcreteTub != null && ConcreteTub.gameObject.activeInHierarchy)
            {
                Vector3 tp = ConcreteTub.position;
                bool onRoof = Mathf.Abs(tp.y - roofY) < 4.5f;
                InteractableItem item = ConcreteTub.GetComponent<InteractableItem>();
                bool heldByPlayer = item != null && item.ServerHolder != null;
                Rigidbody rb = ConcreteTub.GetComponent<Rigidbody>();
                bool liftedByCrane = rb != null && rb.isKinematic && tp.y > roofY + 2.4f;

                if (heldByPlayer || liftedByCrane)
                {
                    isWaitingForHeldTub = true;
                    livePos = tp;
                    return false;
                }
                if (onRoof)
                {
                    livePos = tp;
                    return true;
                }
                // банку сбросили с крыши — попробуем найти другую свободную банку на крыше!
                ConcreteTub = FindAlternateRoofTub(roofY);
                if (ConcreteTub != null)
                {
                    livePos = ConcreteTub.position;
                    return true;
                }
            }
            else
            {
                ConcreteTub = FindAlternateRoofTub(roofY);
                if (ConcreteTub != null)
                {
                    livePos = ConcreteTub.position;
                    return true;
                }
            }

            // запасной вариант: если всех банок нет на крыше — черпаем прямо из бетономешалки!
            if (Mixer != null)
            {
                livePos = Mixer.transform.position;
                return true;
            }
            livePos = RestPoint != null ? RestPoint.position : transform.position;
            return true;
        }

        private static Transform FindAlternateRoofTub(float roofY)
        {
            string[] names = { "banka1 (1)", "banka1", "banka1 (2)", "banka1 (3)" };
            for (int i = 0; i < names.Length; i++)
            {
                GameObject g = GameObject.Find(names[i]);
                if (g == null || !g.activeInHierarchy) continue;
                if (Mathf.Abs(g.transform.position.y - roofY) < 4.5f)
                    return g.transform;
            }
            return null;
        }

        private void StepGrouting(float now)
        {
            bool anyActive = false;
            bool supplyReady = ResolveLiveSupply(out Vector3 supplyPos, out bool tubHeldOrLifted);

            for (int i = 0; i < _workers.Count; i++)
            {
                GroutWorker w = _workers[i];
                CCCrewCat c = w.Cat;
                if (c == null || c.Busy) { anyActive = true; continue; }

                switch (w.Step)
                {
                    case 0:
                        if (_mortarPool <= 0)
                        {
                            if (c.Moving || c.LostPath) c.Stop();
                            c.ServerSetTool(CCTool.None);
                            c.ServerSetBox(CCTool.None);
                            c.ServerSetActivity(CCCrewActivity.Idle);
                            c.Status = "раствор кончился — ждёт новый замес";
                            break;
                        }
                        anyActive = true;
                        if (!supplyReady)
                        {
                            c.Stop();
                            c.FaceTo(supplyPos);
                            c.ServerSetActivity(CCCrewActivity.WaitPartner);
                            c.Status = tubHeldOrLifted ? "ждёт, пока вернут банку с бетоном" : "ищет банку с раствором";
                            break;
                        }
                        Vector3 scoopSpot = SnapNav(supplyPos + Quaternion.Euler(0f, i * 90f, 0f) * Vector3.forward * 1.55f);
                        c.GoTo(scoopSpot);
                        c.ServerSetTool(CCTool.Trowel);
                        c.ServerSetBox(CCTool.Trowel);
                        c.ServerSetActivity(CCCrewActivity.Walk);
                        c.Status = "идёт набрать раствор в ведро";
                        w.LastSupplyPos = supplyPos;
                        w.NextTrackAt = now + 0.45f;
                        w.Step = 1;
                        w.Until = now + 22f;
                        break;

                    case 1:
                        anyActive = true;
                        if (!supplyReady)
                        {
                            c.Stop();
                            c.FaceTo(supplyPos);
                            c.ServerSetActivity(CCCrewActivity.WaitPartner);
                            c.Status = "ждёт, пока поставят банку с бетоном на пол";
                            w.Step = 0;
                            break;
                        }
                        // v178: ДИНАМИЧЕСКОЕ ПЕРЕСТРОЕНИЕ МАРШРУТА — если игрок сдвинул банку более чем на 1.0 м, кот сразу перенаправляется к новому месту!
                        if (now >= w.NextTrackAt)
                        {
                            w.NextTrackAt = now + 0.45f;
                            if (FlatDist(supplyPos, w.LastSupplyPos) > 1.0f)
                            {
                                Vector3 newScoop = SnapNav(supplyPos + Quaternion.Euler(0f, i * 90f, 0f) * Vector3.forward * 1.55f);
                                c.GoTo(newScoop);
                                c.Status = "идёт за перенесённой банкой бетона!";
                                w.LastSupplyPos = supplyPos;
                                w.Until = now + 20f;
                            }
                        }
                        if (!c.Arrived && !c.LostPath && now < w.Until) break;
                        // Если дошёл до старой точки, а банку только что утащили — НЕ черпаем воздух, а идём к новому месту!
                        if (FlatDist(c.Position, supplyPos) > 3.2f)
                        {
                            w.Step = 0;
                            break;
                        }
                        c.Stop();
                        c.FaceTo(supplyPos);
                        c.ServerSetActivity(CCCrewActivity.PickUp);
                        c.Status = "набирает густой раствор в ведро";
                        int take = Mathf.Min(3, _mortarPool);
                        _mortarPool -= take;
                        w.Charges = Mathf.Max(1, take);
                        SetTubVisual(Mathf.Clamp01(_mortarPool / (float)Mathf.Max(1, BatchesPerMix)));
                        w.Until = now + 1.1f;
                        w.Step = 2;
                        break;

                    case 2:
                        anyActive = true;
                        if (now < w.Until) break;
                        if (w.Charges <= 0) { w.Step = 0; break; }
                        w.Target = ClaimSeam(c);
                        if (w.Target == null) { ResetSeams(); w.Target = ClaimSeam(c); }
                        if (w.Target == null) { w.Step = 0; break; }
                        c.GoTo(SnapNav(w.Target.A));
                        c.ServerSetTool(CCTool.Trowel);
                        c.ServerSetBox(CCTool.Trowel);
                        c.ServerSetActivity(CCCrewActivity.Walk);
                        c.Status = "несёт ведро к шву между плит";
                        w.Until = now + 22f;
                        w.Step = 3;
                        break;

                    case 3:
                        anyActive = true;
                        if (!c.Arrived && !c.LostPath && now < w.Until) break;
                        c.FaceTo(w.Target.Mid);
                        c.ServerSetTool(CCTool.Trowel);
                        c.ServerSetActivity(CCCrewActivity.Mortar);
                        c.Status = "замазывает щель между плит мастерком";
                        w.Until = now + 2.4f;
                        w.Step = 4;
                        break;

                    case 4:
                        anyActive = true;
                        if (now < w.Until) break;
                        c.GoTo(SnapNav(w.Target.B));
                        c.ServerSetActivity(CCCrewActivity.Walk);
                        c.Status = "ведёт замазку вдоль шва";
                        w.Until = now + 12f;
                        w.Step = 5;
                        break;

                    case 5:
                        anyActive = true;
                        if (!c.Arrived && !c.LostPath && now < w.Until) break;
                        c.FaceTo(w.Target.Mid);
                        c.ServerSetActivity(CCCrewActivity.Float);
                        c.Status = "затирает шов раствором";
                        w.Until = now + 2.2f;
                        w.Step = 6;
                        break;

                    case 6:
                        anyActive = true;
                        if (now < w.Until) break;
                        if (w.Target != null)
                        {
                            w.Target.Done = true;
                            w.Target.ClaimedBy = null;
                            RpcShowGroutStrip(w.Target.Id, w.Target.A, w.Target.B);
                            w.Target = null;
                        }
                        w.Charges--;
                        w.Step = w.Charges > 0 ? 2 : 0;
                        break;
                }
            }

            if (!anyActive && _mortarPool <= 0)
            {
                SetTubVisual(0.06f);
                if (Mixer != null) Mixer.ServerSetMortarFill(0f);
                if (_bagsLeft <= 0) EnterPhase(BatchPhase.NeedBags);
                else DecideNextStation();
            }
        }

        // ───────── швы между плитами + мультяшные капли/мазки бетона ─────────

        private void BuildRoofSeams()
        {
            _seams.Clear();
            if (Site == null || Site.House == null || !Site.Arena.Ok) return;
            CityModuleHouse h = Site.House;
            int F = Site.Arena.Floor;
            float fl = CCCrewNavMesh.HasRoofFloorY ? CCCrewNavMesh.LastRoofFloorY : Site.Arena.Rest.y;
            float half = Site.HalfPitch;
            var seen = new HashSet<long>();
            int id = 0;

            foreach (CityModuleHouse.Cell cell in h.Cells)
            {
                if (cell == null || cell.Y != F - 1) continue;
                var c = new Vector3Int(cell.X, cell.Y, cell.Z);
                if (!Site.SlabStands(c)) continue;
                Vector3 center = h.transform.TransformPoint(h.LocalPos(cell.X, F, cell.Z));
                center.y = fl;
                int[] sides = { 0, 2 };
                for (int si = 0; si < sides.Length; si++)
                {
                    int s = sides[si];
                    Vector3Int nb = CCHouseBuild.NextCell(c, s);
                    if (!Site.SlabStands(nb)) continue;
                    long key = ((long)(c.x + 100) << 24) | ((long)(c.z + 100) << 8) | (long)s;
                    if (!seen.Add(key)) continue;

                    Vector3 dir = Site.SideDir(s);
                    Vector3 along = Site.SideDir(s == 0 ? 2 : 0);
                    Vector3 edge = center + dir * half;
                    // v175: шов ровно по всей длине стыка плит, с отступом ~0.95 м от углов, чтобы НЕ свисал в квадратные вырезы колонн!
                    float usableHalf = Mathf.Max(1.0f, half - 0.98f);
                    Vector3 a = edge - along * usableHalf; a.y = fl;
                    Vector3 b = edge + along * usableHalf; b.y = fl;
                    Vector3 midPt = edge; midPt.y = fl;
                    if (!NavMesh.SamplePosition(midPt, out NavMeshHit hm, 1.4f, NavMesh.AllAreas)) continue;
                    if (!NavMesh.SamplePosition(a, out _, 1.6f, NavMesh.AllAreas)) continue;
                    if (!NavMesh.SamplePosition(b, out _, 1.6f, NavMesh.AllAreas)) continue;
                    _seams.Add(new Seam { Id = id++, A = a, B = b, Mid = hm.position });
                }
            }
            if (Log) Debug.Log($"[Растворщики] найдено швов между плитами крыши: {_seams.Count}", this);
        }

        private Seam ClaimSeam(CCCrewCat cat)
        {
            Seam best = null; float bd = float.MaxValue;
            Vector3 from = cat.Position;
            for (int i = 0; i < _seams.Count; i++)
            {
                Seam s = _seams[i];
                if (s.Done || (s.ClaimedBy != null && s.ClaimedBy != cat)) continue;
                float d = (s.Mid - from).sqrMagnitude;
                if (d < bd) { bd = d; best = s; }
            }
            if (best != null) best.ClaimedBy = cat;
            return best;
        }

        private Seam NextUngroutedSeam(Vector3 from)
        {
            Seam best = null; float bd = float.MaxValue;
            for (int i = 0; i < _seams.Count; i++)
            {
                Seam s = _seams[i];
                if (s.Done) continue;
                float d = (s.Mid - from).sqrMagnitude;
                if (d < bd) { bd = d; best = s; }
            }
            return best;
        }

        private void ResetSeams()
        {
            for (int i = 0; i < _seams.Count; i++) { _seams[i].Done = false; _seams[i].ClaimedBy = null; }
        }

        [ObserversRpc]
        private void RpcShowGroutStrip(int id, Vector3 a, Vector3 b)
        {
            string stripName = "GroutSeam_" + id;
            if (transform.Find(stripName) != null) return;
            EnsureMaterials();
            var rnd = new System.Random(id * 7919 + 1337);
            Vector3 mid = (a + b) * 0.5f;
            Vector3 d = b - a; d.y = 0f;
            float len = Mathf.Max(0.9f, d.magnitude);
            Quaternion rot = d.sqrMagnitude > 0.001f ? Quaternion.LookRotation(d.normalized, Vector3.up) : Quaternion.identity;

            var root = new GameObject(stripName).transform;
            root.SetParent(transform, true);
            root.SetPositionAndRotation(new Vector3(mid.x, mid.y + 0.01f, mid.z), rot);

            // 1) мультяшная слегка волнистая густая полоса раствора строго в границах стыка (концы НЕ вылезают в вырезы колонн!)
            int segs = Mathf.Clamp(Mathf.RoundToInt(len / 0.85f), 5, 10);
            float segLen = len / segs;
            for (int k = 0; k < segs; k++)
            {
                bool isEnd = k == 0 || k == segs - 1;
                float halfCap = segLen * (isEnd ? 0.48f : 0.56f);
                float zOff = -len * 0.5f + segLen * (k + 0.5f);
                // крайние сегменты чуть сдвигаем внутрь, чтобы скруглённый торец капсулы не выходил за [-len/2, +len/2]
                if (k == 0) zOff = Mathf.Max(zOff, -len * 0.5f + halfCap);
                else if (k == segs - 1) zOff = Mathf.Min(zOff, len * 0.5f - halfCap);
                float xJit = ((float)rnd.NextDouble() - 0.5f) * 0.042f;
                float w = 0.22f + (float)rnd.NextDouble() * 0.08f;
                float h = 0.032f + (float)rnd.NextDouble() * 0.015f;
                float yawJit = isEnd ? 0f : ((float)rnd.NextDouble() - 0.5f) * 4.5f;
                var seg = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                seg.name = "Bead_" + k;
                Collider col = seg.GetComponent<Collider>();
                if (col != null) Destroy(col);
                seg.transform.SetParent(root, false);
                seg.transform.localPosition = new Vector3(xJit, h * 0.35f, zOff);
                seg.transform.localRotation = Quaternion.Euler(90f, yawJit, 0f);
                seg.transform.localScale = new Vector3(w, halfCap, h);
                Renderer r = seg.GetComponent<Renderer>();
                if (r != null) r.sharedMaterial = s_mortarMat;
            }

            // 2) мультяшные капли, брызги и мазки мастерка строго внутри длины стыка (без вылета над дырами)!
            int drops = Mathf.Clamp(Mathf.RoundToInt(len * 2.0f), 8, 15);
            for (int k = 0; k < drops; k++)
            {
                float zOff = ((float)rnd.NextDouble() - 0.5f) * (len * 0.86f);
                float side = (k % 2 == 0 ? 1f : -1f);
                float xOff = side * (0.14f + (float)rnd.NextDouble() * 0.26f);
                float rx = 0.06f + (float)rnd.NextDouble() * 0.13f;
                float rz = rx * (0.85f + (float)rnd.NextDouble() * 0.95f);
                float ry = 0.016f + (float)rnd.NextDouble() * 0.016f;
                var drop = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                drop.name = "Drop_" + k;
                Collider col = drop.GetComponent<Collider>();
                if (col != null) Destroy(col);
                drop.transform.SetParent(root, false);
                drop.transform.localPosition = new Vector3(xOff, ry * 0.35f, zOff);
                drop.transform.localRotation = Quaternion.Euler(0f, (float)rnd.NextDouble() * 360f, 0f);
                drop.transform.localScale = new Vector3(rx, ry, rz);
                Renderer r = drop.GetComponent<Renderer>();
                if (r != null) r.sharedMaterial = (k % 3 == 0) ? s_splatterMat : s_mortarMat;
            }
        }

        // ───────── временный визуал обвязки мешков и густой текстурированный бетон в банке ─────────

        private void SpawnBagBundle(int count) { _bagsLeft = count; RpcSpawnBagBundle(BagZonePos(), count); }
        private void ConsumeOneBagVisual() { if (_bagsLeft > 0) _bagsLeft--; RpcUpdateBagCount(_bagsLeft); }

        [ObserversRpc(BufferLast = true)]
        private void RpcSpawnBagBundle(Vector3 at, int count)
        {
            EnsureMaterials();
            if (_bagBundleRoot != null) Destroy(_bagBundleRoot.gameObject);
            _bagVisuals.Clear();
            at.y = GroundY(at);
            var root = new GameObject("Обвязка мешков (цемент + песок)").transform;
            root.SetParent(transform, true);
            root.position = at;
            _bagBundleRoot = root;

            CreateBox(root, "Поддон", new Vector3(0f, 0.06f, 0f), new Vector3(1.35f, 0.12f, 1.15f), s_woodMat);
            for (int i = 0; i < count; i++)
            {
                int layer = i / 3;
                int slot = i % 3;
                Vector3 lp = new Vector3((slot - 1) * 0.40f, 0.22f + layer * 0.20f, (layer % 2 == 0 ? 0.04f : -0.04f));
                Material mat = (i % 2 == 0) ? s_cementBagMat : s_sandBagMat;
                GameObject bag = CreateBox(root, "Мешок_" + i, lp, new Vector3(0.36f, 0.18f, 0.68f), mat);
                _bagVisuals.Add(bag);
            }
            CreateBox(root, "Лента_1", new Vector3(-0.28f, 0.36f, 0f), new Vector3(0.04f, 0.56f, 1.18f), s_strapMat);
            CreateBox(root, "Лента_2", new Vector3(0.28f, 0.36f, 0f), new Vector3(0.04f, 0.56f, 1.18f), s_strapMat);
        }

        [ObserversRpc(BufferLast = true)]
        private void RpcUpdateBagCount(int left)
        {
            for (int i = 0; i < _bagVisuals.Count; i++)
                if (_bagVisuals[i] != null) _bagVisuals[i].SetActive(i < left);
        }

        private void SetTubVisual(float fill01) => RpcSetTubVisual(Mathf.Clamp01(fill01));

        [ObserversRpc(BufferLast = true)]
        private void RpcSetTubVisual(float fill01)
        {
            _tubFillShown = fill01;
            if (ConcreteTub == null) return;
            if (fill01 <= 0.01f)
            {
                if (_tubMortarVisual != null) _tubMortarVisual.gameObject.SetActive(false);
                return;
            }
            EnsureMaterials();
            if (_tubMortarVisual == null)
            {
                // v173: красивое густое заполнение по реальной прямоугольной форме полости banka1 (1) (halfSize=1.04×1.40, maxH=0.78)!
                Transform anchor = ConcreteTub.Find("LiquidAnchor");
                Transform parent = anchor != null ? anchor : ConcreteTub;
                var go = new GameObject("TubThickConcreteVisual");
                go.transform.SetParent(parent, false);
                var mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = GetTubConcreteMesh();
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = s_tubConcreteMat;
                _tubMortarVisual = go.transform;
            }
            _tubMortarVisual.gameObject.SetActive(true);
            Vector3 ps = _tubMortarVisual.parent.lossyScale;
            float invX = 1f / Mathf.Max(0.01f, Mathf.Abs(ps.x));
            float invY = 1f / Mathf.Max(0.01f, Mathf.Abs(ps.y));
            float invZ = 1f / Mathf.Max(0.01f, Mathf.Abs(ps.z));

            // banka1 (1): стенки слегка расширяются кверху (от 0.86 до 1.00 ширины), высота полости ~0.76 м
            float h = Mathf.Lerp(0.14f, 0.68f, fill01);
            float taper = Mathf.Lerp(0.84f, 0.98f, fill01);
            _tubMortarVisual.localPosition = new Vector3(0f, h * invY, 0f);
            _tubMortarVisual.localRotation = Quaternion.identity;
            _tubMortarVisual.localScale = new Vector3(2.04f * taper * invX, 1f * invY, 2.72f * taper * invZ);
        }

        private static Mesh GetTubConcreteMesh()
        {
            if (s_tubConcreteMesh != null) return s_tubConcreteMesh;
            // сетка 10×12 с лёгкими густыми наплывами и мягким мениском у бортов
            int nx = 10, nz = 12;
            var verts = new Vector3[(nx + 1) * (nz + 1)];
            var uvs = new Vector2[verts.Length];
            var tris = new int[nx * nz * 6];
            for (int iz = 0; iz <= nz; iz++)
            {
                float vz = iz / (float)nz;
                float z = vz - 0.5f;
                for (int ix = 0; ix <= nx; ix++)
                {
                    float vx = ix / (float)nx;
                    float x = vx - 0.5f;
                    float edge = Mathf.Max(Mathf.Abs(x) * 2f, Mathf.Abs(z) * 2f);
                    float mound = Mathf.Cos(x * Mathf.PI) * Mathf.Cos(z * Mathf.PI) * 0.045f;
                    float swirl = Mathf.Sin(x * 13f + z * 9f) * 0.016f + Mathf.Cos(z * 15f - x * 7f) * 0.012f;
                    float rimDrop = edge > 0.85f ? -(edge - 0.85f) * 0.14f : 0f;
                    int idx = iz * (nx + 1) + ix;
                    verts[idx] = new Vector3(x, mound + swirl * (1f - edge * 0.4f) + rimDrop, z);
                    uvs[idx] = new Vector2(vx * 2.2f, vz * 2.8f);
                }
            }
            int ti = 0;
            for (int iz = 0; iz < nz; iz++)
                for (int ix = 0; ix < nx; ix++)
                {
                    int a = iz * (nx + 1) + ix;
                    int b = a + 1;
                    int c = a + (nx + 1);
                    int d = c + 1;
                    tris[ti++] = a; tris[ti++] = c; tris[ti++] = b;
                    tris[ti++] = b; tris[ti++] = c; tris[ti++] = d;
                }
            s_tubConcreteMesh = new Mesh { name = "ThickConcreteSurface" };
            s_tubConcreteMesh.vertices = verts;
            s_tubConcreteMesh.uv = uvs;
            s_tubConcreteMesh.triangles = tris;
            s_tubConcreteMesh.RecalculateNormals();
            s_tubConcreteMesh.RecalculateBounds();
            return s_tubConcreteMesh;
        }

        private static Texture2D GetConcreteTexture()
        {
            if (s_concreteTex != null) return s_concreteTex;
            const int S = 256;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, true) { name = "StylizedThickConcreteTex", wrapMode = TextureWrapMode.Repeat };
            var px = new Color32[S * S];
            var rnd = new System.Random(4242);
            for (int y = 0; y < S; y++)
            {
                float fy = y / (float)S;
                for (int x = 0; x < S; x++)
                {
                    float fx = x / (float)S;
                    // мультяшная фактура густого цементного раствора: мягкие разводы замеса + зерно песка + редкие камешки
                    float swirl = Mathf.PerlinNoise(fx * 5f + Mathf.Sin(fy * 6.28f) * 0.35f, fy * 5f + Mathf.Cos(fx * 6.28f) * 0.35f);
                    float grain = Mathf.PerlinNoise(fx * 24f + 7.1f, fy * 24f + 3.4f);
                    float speck = rnd.NextDouble() < 0.045 ? (rnd.NextDouble() < 0.5 ? -0.11f : 0.08f) : 0f;
                    float v = Mathf.Clamp01(0.46f + (swirl - 0.5f) * 0.16f + (grain - 0.5f) * 0.09f + speck);
                    byte r = (byte)Mathf.Clamp(Mathf.RoundToInt((v + 0.02f) * 255f), 0, 255);
                    byte g = (byte)Mathf.Clamp(Mathf.RoundToInt((v + 0.015f) * 255f), 0, 255);
                    byte b = (byte)Mathf.Clamp(Mathf.RoundToInt((v - 0.01f) * 255f), 0, 255);
                    px[y * S + x] = new Color32(r, g, b, 255);
                }
            }
            tex.SetPixels32(px);
            tex.Apply(true);
            s_concreteTex = tex;
            return s_concreteTex;
        }

        private static GameObject CreateBox(Transform parent, string name, Vector3 lp, Vector3 sc, Material mat, Vector3 euler = default)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            g.name = name;
            Collider col = g.GetComponent<Collider>();
            if (col != null) Destroy(col);
            g.transform.SetParent(parent, false);
            g.transform.localPosition = lp;
            g.transform.localRotation = Quaternion.Euler(euler);
            g.transform.localScale = sc;
            Renderer r = g.GetComponent<Renderer>();
            if (r != null) r.sharedMaterial = mat;
            return g;
        }

        private static void EnsureMaterials()
        {
            if (s_mortarMat != null) return;
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Standard");
            Texture2D cTex = GetConcreteTexture();

            s_mortarMat = new Material(sh) { color = new Color(0.86f, 0.85f, 0.82f) };
            s_mortarMat.mainTexture = cTex;
            if (s_mortarMat.HasProperty("_Smoothness")) s_mortarMat.SetFloat("_Smoothness", 0.22f);

            s_tubConcreteMat = new Material(sh) { color = new Color(0.78f, 0.78f, 0.75f) };
            s_tubConcreteMat.mainTexture = cTex;
            if (s_tubConcreteMat.HasProperty("_Smoothness")) s_tubConcreteMat.SetFloat("_Smoothness", 0.34f);

            s_splatterMat = new Material(sh) { color = new Color(0.76f, 0.75f, 0.71f) };
            s_splatterMat.mainTexture = cTex;
            if (s_splatterMat.HasProperty("_Smoothness")) s_splatterMat.SetFloat("_Smoothness", 0.28f);

            s_cementBagMat = new Material(sh) { color = new Color(0.70f, 0.68f, 0.63f) };
            s_sandBagMat = new Material(sh) { color = new Color(0.84f, 0.73f, 0.52f) };
            s_strapMat = new Material(sh) { color = new Color(0.95f, 0.48f, 0.08f) };
            s_woodMat = new Material(sh) { color = new Color(0.58f, 0.42f, 0.24f) };
        }

        private static float FlatDist(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private static Vector3 SnapNav(Vector3 p) =>
            NavMesh.SamplePosition(p, out NavMeshHit nh, 3.5f, NavMesh.AllAreas) ? nh.position : p;

        private float GroundY(Vector3 p)
        {
            float baseY = CCCrewNavMesh.HasRoofFloorY ? CCCrewNavMesh.LastRoofFloorY : p.y;
            int n = Physics.RaycastNonAlloc(new Vector3(p.x, baseY + 1.8f, p.z), Vector3.down, _groundHits, 4.5f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.NegativeInfinity;
            for (int i = 0; i < n; i++)
            {
                Collider col = _groundHits[i].collider;
                if (col == null) continue;
                if (Mixer != null && col.transform.IsChildOf(Mixer.transform)) continue;
                if (ConcreteTub != null && col.transform.IsChildOf(ConcreteTub)) continue;
                if (col.GetComponentInParent<CCCrewCat>() != null) continue;
                Rigidbody rb = col.attachedRigidbody;
                if (rb != null && !rb.isKinematic) continue;
                if (_groundHits[i].point.y > best && Mathf.Abs(_groundHits[i].point.y - baseY) < 1.5f)
                    best = _groundHits[i].point.y;
            }
            return float.IsNegativeInfinity(best) ? baseY : best;
        }
    }
}
