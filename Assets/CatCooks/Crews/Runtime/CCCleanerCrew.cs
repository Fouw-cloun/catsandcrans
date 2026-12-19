using System.Collections.Generic;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;
using UnityEngine.AI;

namespace CatCooks.Crews
{
    /// <summary>
    /// v183. УБОРЩИКИ СТРОЙКИ (3 кота: 2 сборщика с мешками/пакетами мусора + 1 подметала с метлой + сброс в Самосвал):
    ///  • По площадке динамически появляются кучки строительного мусора (обломки бетона, щепки, цементная пыль);
    ///  • 2 сборщика бегают по случайным кучкам, набивают строительный мешок (пакет растёт в лапах по мере наполнения!),
    ///    затем бегут к Самосвалу (DumpTruck_Workshop_Clean) и закидывают полный мешок в кузов!
    ///  • 1 подметала с метлой (CCTool.Broom) носится по разным участкам стройки и подметает пол с лёгким облачком пыли!
    /// </summary>
    [DisallowMultipleComponent, RequireComponent(typeof(NetworkObject))]
    public sealed class CCCleanerCrew : NetworkBehaviour
    {
        [Header("Участники (3 кота-уборщика)")]
        public CCCrewCat BagCollectorA;
        public CCCrewCat BagCollectorB;
        public CCCrewCat SweeperCat;

        [Header("Сброс мусора (Самосвал)")]
        public Transform DumpTruck;
        public Vector3 DumpDropLocalOffset = new Vector3(0f, 1.55f, 0.9f);
        public Vector3 DumpStandOffsetWorld = new Vector3(-3.3f, 0f, 0.8f);

        [Header("Зоны появления кучек мусора (случайный обход)")]
        public List<Vector3> DebrisAnchors = new List<Vector3>();

        [Header("Параметры")]
        public int BagsBeforeDump = 3;
        public bool Log = true;

        private sealed class CollectorState
        {
            public CCCrewCat Cat;
            public int Step; // 0=pickPile, 1=walkPile, 2=scoop, 3=walkDump, 4=toss
            public int TargetPile = -1;
            public int FillCount;
            public float Until, PhaseStart;
        }

        private readonly SyncVar<int> _pileMask = new SyncVar<int>(0);
        private readonly SyncVar<int> _dumpedBagsTotal = new SyncVar<int>(0);
        private readonly SyncVar<byte> _bagFillA = new SyncVar<byte>(0);
        private readonly SyncVar<byte> _bagFillB = new SyncVar<byte>(0);
        private readonly SyncVar<bool> _sweepingNow = new SyncVar<bool>(false);
        private readonly SyncVar<Vector3> _sweepPos = new SyncVar<Vector3>(Vector3.zero);

        private readonly CollectorState[] _collectors = new CollectorState[2];
        private int _sweepStep;
        private int _sweepTarget = -1;
        private float _sweepUntil, _sweepStart, _nextRespawnAt;

        private readonly List<Transform> _pileVisuals = new List<Transform>();
        private Transform _bagVisA, _bagVisB;
        private Transform _dumpHeapVisual;
        private Transform _dustPuffRoot;
        private readonly Transform[] _dustBalls = new Transform[4];
        private int _lastMask = -1;
        private int _lastDumped = -1;

        private static Material s_bagMat, s_debrisA, s_debrisB, s_dustMat;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            s_bagMat = s_debrisA = s_debrisB = s_dustMat = null;
        }

        private void Awake()
        {
            BuildVisuals();
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            if (DumpTruck == null)
            {
                GameObject dt = GameObject.Find("DumpTruck_Workshop_Clean");
                if (dt != null) DumpTruck = dt.transform;
            }
            SetupCat(BagCollectorA, 8, 1, CCTool.None);
            SetupCat(BagCollectorB, 8, 1, CCTool.None);
            SetupCat(SweeperCat, 8, 1, CCTool.Broom);

            _collectors[0] = new CollectorState { Cat = BagCollectorA, Step = 0 };
            _collectors[1] = new CollectorState { Cat = BagCollectorB, Step = 0 };

            // Включаем стартовые 7 случайных кучек мусора по стройке
            int count = Mathf.Min(DebrisAnchors.Count, 20);
            int mask = 0;
            for (int i = 0; i < count; i++)
                if (i % 2 == 0) mask |= (1 << i);
            if (mask == 0 && count > 0) mask = 1;
            _pileMask.Value = mask;
            _dumpedBagsTotal.Value = 0;
            _nextRespawnAt = Time.time + 9f;
            _sweepStep = 0;
        }

        private static void SetupCat(CCCrewCat c, byte brig, byte rank, CCTool big)
        {
            if (c == null) return;
            c.ServerSetBrigade(brig);
            c.ServerSetRank(rank);
            c.BigTool = big;
            c.Kit = (1 << (int)CCTool.Broom) | (1 << (int)CCTool.Shovel);
        }

        private void Update()
        {
            if (IsServerInitialized) ServerTick(Time.time);
            UpdateVisuals(Time.time);
        }

        private void ServerTick(float now)
        {
            if (DebrisAnchors.Count == 0) return;

            // Периодически подсыпаем новые кучки строительного мусора в свободные точки (до 9 активных)
            if (now >= _nextRespawnAt)
            {
                _nextRespawnAt = now + 8.5f;
                int maxIdx = Mathf.Min(DebrisAnchors.Count, 20);
                int active = CountBits(_pileMask.Value, maxIdx);
                if (active < Mathf.Min(9, maxIdx))
                {
                    int start = Random.Range(0, maxIdx);
                    for (int k = 0; k < maxIdx; k++)
                    {
                        int idx = (start + k) % maxIdx;
                        if ((_pileMask.Value & (1 << idx)) == 0)
                        {
                            _pileMask.Value |= (1 << idx);
                            break;
                        }
                    }
                }
            }

            StepCollector(_collectors[0], 0, now);
            StepCollector(_collectors[1], 1, now);
            StepSweeper(now);
        }

        private void StepCollector(CollectorState st, int idx, float now)
        {
            CCCrewCat c = st.Cat;
            if (c == null || c.Busy) return;

            switch (st.Step)
            {
                case 0: // выбор случайной активной кучки мусора (не занятой вторым уборщиком)
                {
                    if (st.FillCount >= BagsBeforeDump)
                    {
                        Vector3 dumpStand = DumpStandWorld(idx);
                        c.GoTo(dumpStand);
                        c.ServerSetCargo(CCCargo.Bag, false);
                        c.ServerSetActivity(CCCrewActivity.Carry);
                        c.Status = "несёт полный мешок мусора к самосвалу!";
                        st.PhaseStart = now;
                        st.Step = 3;
                        break;
                    }

                    int otherTarget = _collectors[1 - idx] != null ? _collectors[1 - idx].TargetPile : -1;
                    int chosen = PickRandomActivePile(otherTarget);
                    if (chosen < 0)
                    {
                        // Все кучки убраны — патрулирует случайную точку
                        Vector3 rnd = DebrisAnchors[Random.Range(0, DebrisAnchors.Count)];
                        c.GoTo(SnapNav(rnd));
                        c.ServerSetActivity(CCCrewActivity.Walk);
                        c.Status = "ищет мусор на стройплощадке";
                        st.Until = now + 5f;
                        st.Step = 2;
                        st.TargetPile = -1;
                        break;
                    }

                    st.TargetPile = chosen;
                    Vector3 spot = SnapNav(DebrisAnchors[chosen] + Quaternion.Euler(0f, idx * 140f, 0f) * Vector3.forward * 0.75f);
                    c.GoTo(spot);
                    c.ServerSetCargo(st.FillCount > 0 ? CCCargo.Bag : CCCargo.None, false);
                    c.ServerSetActivity(st.FillCount > 0 ? CCCrewActivity.Carry : CCCrewActivity.Walk);
                    c.Status = $"бежит собрать мусор в пакет ({st.FillCount}/{BagsBeforeDump})";
                    st.PhaseStart = now;
                    st.Step = 1;
                    break;
                }

                case 1: // идёт к кучке
                    if (!c.Arrived && !c.LostPath && now - st.PhaseStart < 18f) return;
                    c.Stop();
                    if (st.TargetPile >= 0 && st.TargetPile < DebrisAnchors.Count)
                        c.FaceTo(DebrisAnchors[st.TargetPile]);
                    c.ServerSetActivity(CCCrewActivity.PickUp);
                    c.Status = "собирает строительный мусор в пакет";
                    st.Until = now + 2.1f;
                    st.Step = 2;
                    break;

                case 2: // собирает кучку в мешок
                    if (now < st.Until) return;
                    if (st.TargetPile >= 0)
                    {
                        _pileMask.Value &= ~(1 << st.TargetPile);
                        st.FillCount = Mathf.Min(BagsBeforeDump, st.FillCount + 1);
                        if (idx == 0) _bagFillA.Value = (byte)st.FillCount;
                        else _bagFillB.Value = (byte)st.FillCount;
                        c.ServerSetCargo(CCCargo.Bag, false);
                    }
                    st.TargetPile = -1;
                    st.Step = 0;
                    break;

                case 3: // несёт полный мешок к самосвалу
                    if (!c.Arrived && !c.LostPath && now - st.PhaseStart < 24f) return;
                    c.Stop();
                    if (DumpTruck != null) c.FaceTo(DumpTruck.position);
                    c.ServerSetActivity(CCCrewActivity.PutDown);
                    c.Status = "закидывает мешок с мусором в кузов самосвала!";
                    st.Until = now + 1.4f;
                    st.Step = 4;
                    break;

                case 4: // сбрасывает мешок в кузов
                    if (now < st.Until) return;
                    st.FillCount = 0;
                    if (idx == 0) _bagFillA.Value = 0;
                    else _bagFillB.Value = 0;
                    c.ServerSetCargo(CCCargo.None, false);
                    _dumpedBagsTotal.Value = _dumpedBagsTotal.Value + 1;
                    if (Log && _dumpedBagsTotal.Value % 3 == 1)
                        Debug.Log($"[Уборщики] ✔ {c.name} закинул полный мешок мусора в кузов самосвала (всего мешков: {_dumpedBagsTotal.Value})", this);
                    st.Step = 0;
                    break;
            }
        }

        private void StepSweeper(float now)
        {
            CCCrewCat c = SweeperCat;
            if (c == null || c.Busy) return;

            switch (_sweepStep)
            {
                case 0:
                    _sweepingNow.Value = false;
                    _sweepTarget = Random.Range(0, DebrisAnchors.Count);
                    Vector3 spot = SnapNav(DebrisAnchors[_sweepTarget] + new Vector3(0.6f, 0f, -0.6f));
                    c.ServerSetTool(CCTool.Broom);
                    c.GoTo(spot);
                    c.ServerSetActivity(CCCrewActivity.Walk);
                    c.Status = "бежит с метлой подметать площадку";
                    _sweepStart = now;
                    _sweepStep = 1;
                    break;

                case 1:
                    if (!c.Arrived && !c.LostPath && now - _sweepStart < 20f) return;
                    c.Stop();
                    Vector3 dirt = DebrisAnchors[_sweepTarget];
                    c.FaceTo(dirt);
                    c.ServerSetTool(CCTool.Broom);
                    c.ServerSetActivity(CCCrewActivity.Sweep);
                    c.Status = "активно подметает строительную пыль метлой!";
                    _sweepPos.Value = dirt;
                    _sweepingNow.Value = true;
                    _sweepUntil = now + 4.8f;
                    _sweepStep = 2;
                    break;

                case 2:
                    if (now < _sweepUntil) return;
                    _sweepingNow.Value = false;
                    // Подмёл пыль в кучку — теперь сборщики с пакетами смогут её подобрать!
                    if (_sweepTarget >= 0 && _sweepTarget < 20)
                        _pileMask.Value |= (1 << _sweepTarget);
                    _sweepStep = 0;
                    break;
            }
        }

        private int PickRandomActivePile(int exclude)
        {
            int maxIdx = Mathf.Min(DebrisAnchors.Count, 20);
            int start = Random.Range(0, maxIdx);
            for (int k = 0; k < maxIdx; k++)
            {
                int i = (start + k) % maxIdx;
                if (i == exclude) continue;
                if ((_pileMask.Value & (1 << i)) != 0) return i;
            }
            return (exclude >= 0 && (_pileMask.Value & (1 << exclude)) != 0) ? exclude : -1;
        }

        private Vector3 DumpStandWorld(int idx)
        {
            if (DumpTruck == null) return SnapNav(transform.position);
            Vector3 side = idx == 0 ? DumpStandOffsetWorld : new Vector3(-DumpStandOffsetWorld.x, 0f, DumpStandOffsetWorld.z);
            return SnapNav(DumpTruck.position + side);
        }

        private static int CountBits(int mask, int maxBits)
        {
            int c = 0;
            for (int i = 0; i < maxBits; i++) if ((mask & (1 << i)) != 0) c++;
            return c;
        }

        // ───────── Визуал кучек мусора, растущих пакетов в лапах, пыли от метлы и наполнения кузова самосвала ─────────

        private void BuildVisuals()
        {
            EnsureMats();

            // 1. Кучки строительного мусора (без коллайдеров — коты и техника не цепляются!)
            Transform pilesRoot = new GameObject("DebrisPilesVisual").transform;
            pilesRoot.SetParent(transform, false);
            _pileVisuals.Clear();
            int maxIdx = Mathf.Min(DebrisAnchors.Count, 20);
            for (int i = 0; i < maxIdx; i++)
            {
                Transform pile = new GameObject("Debris_" + i).transform;
                pile.SetParent(pilesRoot, false);
                pile.position = DebrisAnchors[i];
                for (int k = 0; k < 5; k++)
                {
                    float ang = (i * 1.7f + k * 1.25f);
                    float rad = 0.14f + (k % 3) * 0.12f;
                    GameObject chunk = GameObject.CreatePrimitive(k % 2 == 0 ? PrimitiveType.Cube : PrimitiveType.Sphere);
                    Collider col = chunk.GetComponent<Collider>();
                    if (col != null) Destroy(col);
                    chunk.transform.SetParent(pile, false);
                    chunk.transform.localPosition = new Vector3(Mathf.Cos(ang) * rad, 0.06f + (k % 2) * 0.04f, Mathf.Sin(ang) * rad);
                    chunk.transform.localRotation = Quaternion.Euler(k * 25f, ang * 45f, k * 17f);
                    chunk.transform.localScale = k == 0 ? new Vector3(0.38f, 0.12f, 0.34f) : new Vector3(0.16f, 0.10f, 0.14f);
                    Renderer r = chunk.GetComponent<Renderer>();
                    if (r != null) r.sharedMaterial = (k % 2 == 0) ? s_debrisA : s_debrisB;
                }
                pile.gameObject.SetActive(false);
                _pileVisuals.Add(pile);
            }

            // 2. Визуал мусорного пакета рядом с лапой у сборщиков (растёт по мере наполнения!)
            _bagVisA = MakeTrashBagVisual("TrashBag_A");
            _bagVisB = MakeTrashBagVisual("TrashBag_B");

            // 3. Облачко пыли при подметании метлой
            _dustPuffRoot = new GameObject("SweepDustPuffs").transform;
            _dustPuffRoot.SetParent(transform, false);
            for (int i = 0; i < _dustBalls.Length; i++)
            {
                GameObject d = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                Collider col = d.GetComponent<Collider>();
                if (col != null) Destroy(col);
                d.transform.SetParent(_dustPuffRoot, false);
                d.transform.localScale = Vector3.one * 0.25f;
                Renderer r = d.GetComponent<Renderer>();
                if (r != null) r.sharedMaterial = s_dustMat;
                _dustBalls[i] = d.transform;
            }
            _dustPuffRoot.gameObject.SetActive(false);

            // 4. Куча сброшенных мешков в кузове самосвала
            if (DumpTruck != null)
            {
                GameObject h = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                h.name = "DumpTrashHeap";
                Collider col = h.GetComponent<Collider>();
                if (col != null) Destroy(col);
                h.transform.SetParent(DumpTruck, false);
                h.transform.localPosition = DumpDropLocalOffset;
                h.transform.localScale = new Vector3(1.6f, 0.1f, 2.2f);
                Renderer r = h.GetComponent<Renderer>();
                if (r != null) r.sharedMaterial = s_bagMat;
                h.SetActive(false);
                _dumpHeapVisual = h.transform;
            }
        }

        private Transform MakeTrashBagVisual(string name)
        {
            Transform root = new GameObject(name).transform;
            root.SetParent(transform, false);
            GameObject body = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Collider c1 = body.GetComponent<Collider>(); if (c1 != null) Destroy(c1);
            body.transform.SetParent(root, false);
            body.transform.localPosition = Vector3.zero;
            body.transform.localScale = new Vector3(0.42f, 0.50f, 0.42f);
            Renderer r1 = body.GetComponent<Renderer>(); if (r1 != null) r1.sharedMaterial = s_bagMat;

            GameObject knot = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Collider c2 = knot.GetComponent<Collider>(); if (c2 != null) Destroy(c2);
            knot.transform.SetParent(root, false);
            knot.transform.localPosition = new Vector3(0f, 0.28f, 0f);
            knot.transform.localScale = new Vector3(0.14f, 0.08f, 0.14f);
            Renderer r2 = knot.GetComponent<Renderer>(); if (r2 != null) r2.sharedMaterial = s_bagMat;

            root.gameObject.SetActive(false);
            return root;
        }

        private void UpdateVisuals(float now)
        {
            int mask = _pileMask.Value;
            if (mask != _lastMask)
            {
                _lastMask = mask;
                for (int i = 0; i < _pileVisuals.Count; i++)
                    if (_pileVisuals[i] != null)
                        _pileVisuals[i].gameObject.SetActive((mask & (1 << i)) != 0);
            }

            UpdateCatBag(_bagVisA, BagCollectorA, _bagFillA.Value, now);
            UpdateCatBag(_bagVisB, BagCollectorB, _bagFillB.Value, now);

            if (_dumpHeapVisual != null && _dumpedBagsTotal.Value != _lastDumped)
            {
                _lastDumped = _dumpedBagsTotal.Value;
                int visN = _lastDumped % 12;
                _dumpHeapVisual.gameObject.SetActive(visN > 0);
                if (visN > 0)
                {
                    float h = Mathf.Lerp(0.35f, 1.35f, visN / 11f);
                    _dumpHeapVisual.localScale = new Vector3(1.85f, h, 2.6f);
                }
            }

            bool sw = _sweepingNow.Value;
            if (_dustPuffRoot != null)
            {
                _dustPuffRoot.gameObject.SetActive(sw);
                if (sw)
                {
                    _dustPuffRoot.position = _sweepPos.Value;
                    for (int i = 0; i < _dustBalls.Length; i++)
                    {
                        float ph = Mathf.Repeat(now * 1.4f + i * 0.25f, 1f);
                        float ang = i * 1.6f + now * 1.2f;
                        _dustBalls[i].localPosition = new Vector3(Mathf.Cos(ang) * 0.45f * ph, 0.15f + ph * 0.55f, Mathf.Sin(ang) * 0.45f * ph);
                        float sc = Mathf.Sin(ph * Mathf.PI) * 0.34f;
                        _dustBalls[i].localScale = Vector3.one * Mathf.Max(0.02f, sc);
                    }
                }
            }
        }

        private static void UpdateCatBag(Transform bag, CCCrewCat cat, byte fill, float now)
        {
            if (bag == null) return;
            bool show = cat != null && fill > 0;
            bag.gameObject.SetActive(show);
            if (!show) return;
            float sc = Mathf.Lerp(0.65f, 1.25f, (fill - 1) / 2f);
            float swing = Mathf.Sin(now * 6.5f) * 0.06f;
            bag.position = cat.transform.TransformPoint(new Vector3(0.42f, 0.58f + swing, 0.36f));
            bag.rotation = cat.transform.rotation * Quaternion.Euler(swing * 90f, 0f, -12f);
            bag.localScale = Vector3.one * sc;
        }

        private static void EnsureMats()
        {
            if (s_bagMat != null) return;
            Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            s_bagMat = new Material(sh) { color = new Color(0.14f, 0.19f, 0.28f) }; // плотный тёмно-синий мусорный мешок
            s_debrisA = new Material(sh) { color = new Color(0.58f, 0.56f, 0.52f) }; // бетонные обломки
            s_debrisB = new Material(sh) { color = new Color(0.72f, 0.53f, 0.31f) }; // деревянные щепки / картон
            s_dustMat = new Material(sh) { color = new Color(0.84f, 0.80f, 0.72f) }; // облачко пыли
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
