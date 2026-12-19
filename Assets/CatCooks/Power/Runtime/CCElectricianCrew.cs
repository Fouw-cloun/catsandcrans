using System.Collections.Generic;
using CatCooks.Crews;
using FishNet.Object;
using UnityEngine;
using UnityEngine.AI;

namespace CatCooks.Power
{
    /// <summary>
    /// v180. БРИГАДА ЭЛЕКТРИКОВ (4 кота) — новая модульная инженерная электросеть:
    ///  • Кот 0 (Мастер-электрик): обслуживает дизель-генератор (открывает щиток, щёлкает рубильником, следит за сетью);
    ///  • Кот 1 (Кабельщик А — катушка): тянет физичный оранжевый силовой кабель от катушки к генератору (барабан крутится!)
    ///    и к распределительному тройнику 1;
    ///  • Кот 2 (Кабельщик Б — тройники): тянет физичный кабель от катушки к тройнику 2 и проверяет/подтягивает розетки;
    ///  • Кот 3 (Монтажник света): подключает физичными кабелями 3 переносных строительных прожектора на треногах
    ///    к тройникам и катушке, настраивает свет!
    /// Если игрок сдвинет прожектор/тройник и выдернет вилку — электрики сами заметят обрыв и прибегут воткнуть обратно!
    /// </summary>
    [DisallowMultipleComponent, RequireComponent(typeof(NetworkObject))]
    public sealed class CCElectricianCrew : NetworkBehaviour
    {
        [System.Serializable]
        public sealed class CableTask
        {
            public CCGroundCable Cable;
            public CCPowerNode FromNode;
            public int FromSocket;
            public CCPowerNode ToNode;
            public int ToSocket;
            public int AssignedCatIndex;
            [System.NonSerialized] public byte Step;       // 0=idle, 1=toFrom, 2=pullingToTarget, 3=plugging, 4=done
            [System.NonSerialized] public float PhaseStart;
            [System.NonSerialized] public float Until;
        }

        [Header("Участники (4 кота-электрика)")]
        public List<CCCrewCat> Cats = new List<CCCrewCat>();

        [Header("Узлы сети")]
        public CCPowerNode Generator;
        public CCPowerNode MainSpool;
        public List<CCPowerNode> Splitters = new List<CCPowerNode>();
        public List<CCPowerNode> Lamps = new List<CCPowerNode>();

        [Header("Линии (физичные кабели на полу)")]
        public List<CableTask> Tasks = new List<CableTask>();
        public bool Log = true;

        private int _masterStep; // 0=toGen, 1=openDoor, 2=waitLines, 3=flipOn, 4=patrol
        private float _masterUntil, _masterPhaseStart;
        private int _patrolIdx;
        private readonly float[] _patrolNextAt = new float[8];
        private readonly float[] _patrolWalkStart = new float[8];

        public override void OnStartServer()
        {
            base.OnStartServer();
            for (int i = 0; i < Cats.Count; i++)
            {
                CCCrewCat c = Cats[i];
                if (c == null) continue;
                c.ServerSetBrigade(6);
                c.ServerSetRank(i == 0 ? 2 : 1);
                c.BigTool = (i % 2 == 0) ? CCTool.Wrench : CCTool.Tape;
                c.Kit = (1 << (int)CCTool.Wrench) | (1 << (int)CCTool.Tape) | (1 << (int)CCTool.Hammer);
            }
            if (Generator != null)
            {
                Generator.ServerSetDoor(false);
                Generator.ServerSetSwitch(false);
            }
            for (int i = 0; i < Tasks.Count; i++)
                if (Tasks[i] != null) Tasks[i].Step = 0;

            _masterStep = 0;
            _masterPhaseStart = Time.time;
        }

        private void Update()
        {
            if (!IsServerInitialized || Cats.Count == 0) return;
            float now = Time.time;

            // Кот 0 — мастер у генератора и контроль сети
            StepMaster(now);

            // Коты 1, 2, 3 — параллельная протяжка своих физических кабелей (катушка, тройники, прожекторы)!
            for (int ci = 1; ci < Cats.Count; ci++)
                StepCableWorker(ci, now);
        }

        // ───────── Кот 0: Мастер-электрик (генератор + контроль линии) ─────────

        private void StepMaster(float now)
        {
            CCCrewCat m = Cats[0];
            if (m == null || m.Busy || Generator == null) return;

            Vector3 genFront = SnapNav(Generator.transform.position + Generator.transform.forward * 1.45f);
            switch (_masterStep)
            {
                case 0:
                    m.GoTo(genFront);
                    m.ServerSetActivity(CCCrewActivity.Walk);
                    m.Status = "идёт к генератору проверить щиток";
                    _masterPhaseStart = now;
                    _masterStep = 1;
                    break;

                case 1:
                    if (!m.Arrived && !m.LostPath && now - _masterPhaseStart < 14f) return;
                    m.Stop();
                    m.FaceTo(Generator.transform.position);
                    Generator.ServerSetDoor(true);
                    m.ServerSetTool(CCTool.Wrench);
                    m.ServerSetActivity(CCCrewActivity.Wrench);
                    m.Status = "открывает щиток генератора и проверяет автоматы";
                    _masterUntil = now + 3.0f;
                    _masterStep = 2;
                    break;

                case 2:
                    if (now < _masterUntil) return;
                    // ждём, пока подключится хотя бы магистраль «Генератор ↔ Катушка» (или 18 с), затем подаём ток!
                    bool mainLinked = Tasks.Count > 0 && Tasks[0] != null && Tasks[0].Cable != null && Tasks[0].Cable.IsConnectedBothEnds;
                    if (!mainLinked && now - _masterPhaseStart < 24f)
                    {
                        m.FaceTo(MainSpool != null ? MainSpool.transform.position : Generator.transform.position);
                        m.ServerSetTool(CCTool.None);
                        m.ServerSetActivity(CCCrewActivity.Signal);
                        m.Status = "ждёт подключения кабеля с катушки к генератору";
                        return;
                    }
                    m.FaceTo(Generator.transform.position);
                    m.ServerSetTool(CCTool.None);
                    m.ServerSetActivity(CCCrewActivity.Pull);
                    m.Status = "включает рубильник генератора — ⚡ ЕСТЬ ТОК!";
                    Generator.ServerSetSwitch(true);
                    if (Log) Debug.Log("[Электрики] ⚡ рубильник генератора ВКЛЮЧЁН — питание пошло по проводам!", this);
                    _masterUntil = now + 2.5f;
                    _masterStep = 3;
                    break;

                case 3:
                    if (now < _masterUntil) return;
                    m.ServerSetActivity(CCCrewActivity.Cheer);
                    m.Status = "проверяет свет на линии!";
                    _masterUntil = now + 3.5f;
                    _masterStep = 4;
                    break;

                case 4:
                    if (now < _masterUntil) return;
                    // Если генератор выключили — возвращаемся включить!
                    if (!Generator.SwitchOn) { _masterStep = 0; return; }
                    // Обход узлов электросети с проверкой напряжения и розеток
                    CCPowerNode checkNode = PickPatrolNode(_patrolIdx++);
                    if (checkNode != null)
                    {
                        Vector3 st = SnapNav(checkNode.transform.position + Quaternion.Euler(0f, _patrolIdx * 75f, 0f) * Vector3.forward * 1.45f);
                        m.GoTo(st);
                        m.ServerSetTool(CCTool.Tape);
                        m.ServerSetActivity(CCCrewActivity.Walk);
                        m.Status = $"обходит сеть: проверяет «{checkNode.DisplayName}»";
                        _masterPhaseStart = now;
                        _masterStep = 5;
                    }
                    else _masterUntil = now + 5f;
                    break;

                case 5:
                    if (!m.Arrived && !m.LostPath && now - _masterPhaseStart < 16f) return;
                    m.Stop();
                    m.ServerSetActivity(CCCrewActivity.Measure);
                    m.Status = "проверяет розетки и напряжение на линии";
                    _masterUntil = now + 4.5f;
                    _masterStep = 4;
                    break;
            }
        }

        // ───────── Коты 1–3: Протяжка физических кабелей по полу и ремонт обрывов ─────────

        private void StepCableWorker(int catIdx, float now)
        {
            CCCrewCat c = Cats[catIdx];
            if (c == null || c.Busy) return;

            // Ищем активную или требующую подключения/ремонта кабельную линию этого электрика
            CableTask active = null;
            for (int i = 0; i < Tasks.Count; i++)
            {
                CableTask t = Tasks[i];
                if (t == null || t.Cable == null || t.FromNode == null || t.ToNode == null) continue;
                if (t.AssignedCatIndex != catIdx) continue;
                // Если кабель уже подключён — но вдруг кто-то выдернул вилку, возвращаем в Step = 0 на ремонт!
                if (t.Step == 4 && !t.Cable.IsConnectedBothEnds)
                {
                    t.Step = 0;
                    if (Log) Debug.Log($"[Электрики] ⚠ обрыв линии «{t.FromNode.DisplayName} → {t.ToNode.DisplayName}» — {c.name} бежит переподключать!", this);
                }
                if (t.Step != 4) { active = t; break; }
            }

            if (active == null)
            {
                // Все линии этого электрика подключены — спокойно осматривает свои узлы / катушку с честным таймаутом
                int slot = catIdx < _patrolNextAt.Length ? catIdx : 0;
                if (c.Moving)
                {
                    if (c.LostPath || now - _patrolWalkStart[slot] > 16f)
                    {
                        c.Stop();
                        c.ServerSetTool(CCTool.Wrench);
                        c.ServerSetActivity(CCCrewActivity.Inspect);
                        c.Status = "осматривает кабельную трассу";
                        _patrolNextAt[slot] = now + 5.5f + catIdx * 1.1f;
                    }
                    return;
                }
                if (now >= _patrolNextAt[slot])
                {
                    _patrolNextAt[slot] = now + 7.5f + catIdx * 1.4f;
                    CCPowerNode n = PickPatrolNode(catIdx + Mathf.FloorToInt(now * 0.1f));
                    if (n != null)
                    {
                        Vector3 st = SnapNav(n.transform.position + Quaternion.Euler(0f, catIdx * 110f + _patrolIdx * 35f, 0f) * Vector3.forward * 1.95f);
                        if ((c.Position - st).sqrMagnitude > 2.4f * 2.4f)
                        {
                            c.GoTo(st);
                            c.ServerSetTool(CCTool.Wrench);
                            c.ServerSetActivity(CCCrewActivity.Walk);
                            c.Status = $"проверяет клеммы «{n.DisplayName}»";
                            _patrolWalkStart[slot] = now;
                        }
                        else
                        {
                            c.FaceTo(n.transform.position);
                            c.ServerSetTool(CCTool.Wrench);
                            c.ServerSetActivity(CCCrewActivity.Inspect);
                            c.Status = n.IsPowered ? "сеть под током — всё исправно!" : "ждёт включения генератора";
                        }
                    }
                }
                return;
            }

            switch (active.Step)
            {
                case 0:
                    c.ServerSetTool(CCTool.None);
                    c.GoTo(ApproachNode(active.FromNode, catIdx));
                    c.ServerSetActivity(CCCrewActivity.Walk);
                    c.Status = $"идёт к «{active.FromNode.DisplayName}» взять кабель";
                    active.PhaseStart = now;
                    active.Step = 1;
                    break;

                case 1:
                    if (!c.Arrived && !c.LostPath && now - active.PhaseStart < 18f) return;
                    c.Stop();
                    c.FaceTo(active.FromNode.transform.position);
                    c.ServerSetActivity(CCCrewActivity.PickUp);
                    c.Status = $"подключает и разматывает кабель от «{active.FromNode.DisplayName}»";
                    // Начинаем живую протяжку физичного кабеля прямо из лапы кота!
                    active.Cable.ServerStartPull(active.FromNode, active.FromSocket, c.transform, new Vector3(0.28f, 0.72f, 0.36f));
                    c.GoTo(ApproachNode(active.ToNode, catIdx));
                    c.ServerSetActivity(CCCrewActivity.Pull);
                    c.Status = $"тянет провод по полу к «{active.ToNode.DisplayName}»";
                    active.PhaseStart = now;
                    active.Step = 2;
                    break;

                case 2:
                    c.ServerSetActivity(CCCrewActivity.Pull);
                    if (!c.Arrived && !c.LostPath && now - active.PhaseStart < 24f) return;
                    c.Stop();
                    c.FaceTo(active.ToNode.transform.position);
                    active.Cable.ServerConnectEndB(active.ToNode, active.ToSocket);
                    c.ServerSetTool(CCTool.Wrench);
                    c.ServerSetActivity(CCCrewActivity.Wrench);
                    c.Status = $"втыкает вилку и фиксирует контакт в «{active.ToNode.DisplayName}»";
                    active.Until = now + 2.4f;
                    active.Step = 3;
                    if (Log) Debug.Log($"[Электрики] ✔ подключена линия «{active.FromNode.DisplayName} → {active.ToNode.DisplayName}»", this);
                    break;

                case 3:
                    if (now < active.Until) return;
                    c.ServerSetTool(CCTool.None);
                    c.ServerSetActivity(CCCrewActivity.Inspect);
                    c.Status = $"линия «{active.ToNode.DisplayName}» подключена!";
                    active.Step = 4;
                    break;
            }
        }

        private CCPowerNode PickPatrolNode(int idx)
        {
            var pool = new List<CCPowerNode>();
            if (MainSpool != null) pool.Add(MainSpool);
            for (int i = 0; i < Splitters.Count; i++) if (Splitters[i] != null) pool.Add(Splitters[i]);
            for (int i = 0; i < Lamps.Count; i++) if (Lamps[i] != null) pool.Add(Lamps[i]);
            if (pool.Count == 0) return Generator;
            return pool[Mathf.Abs(idx) % pool.Count];
        }

        private static Vector3 ApproachNode(CCPowerNode node, int salt)
        {
            Vector3 p = node.transform.position;
            float dist = node.Kind == CCPowerNode.NodeKind.Generator ? 1.65f : 1.25f;
            Vector3 dir = Quaternion.Euler(0f, salt * 65f, 0f) * node.transform.forward;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.01f) dir = Vector3.forward;
            return SnapNav(p + dir.normalized * dist);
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
