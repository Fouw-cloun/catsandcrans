using System.Collections.Generic;
using FishNet.Object;
using UnityEngine;
using UnityEngine.AI;

namespace CatCooks.Crews
{
    /// <summary>
    /// v175. БРИГАДА МОНОЛИТЧИКОВ-ОПАЛУБЩИКОВ (4 кота = 2 рабочие пары).
    /// Собирает многоразовую металлическую опалубку с телескопическими опорами (CCColumnFormwork) вокруг готовых стальных колонн:
    ///  1) Пара А (коты 0+1) и Пара Б (коты 2+3) параллельно носят металлические щиты со штабеля вдвоём (CarryPair)
    ///     и монтируют их по 4 сторонам колонны (0:+Z, 1:-Z, 2:+X, 3:-X), затягивая угловые замки;
    ///  2) Все 4 кота берут по телескопической опоре-раскосу, выставляют напольные пятки и прикручивают опоры ключами/дрелью;
    ///  3) Колонна переводится в статус ReadyForPour (готова под заливку бетононасосом / рюмкой!), а бригада идёт к следующей колонне.
    /// </summary>
    [DisallowMultipleComponent, RequireComponent(typeof(NetworkObject))]
    public sealed class CCFormworkCrew : NetworkBehaviour
    {
        [Header("Участники (4 кота = 2 пары)")]
        public List<CCCrewCat> Cats = new List<CCCrewCat>();

        [Header("Зона работы и штабель щитов")]
        public string CrewLabel = "Монолитчики 1";
        public int BrigadeColorIndex = 3;
        public Transform PanelRackSpot;
        public List<CCColumnFormwork> ColumnSlots = new List<CCColumnFormwork>();
        public float CureSeconds = 14.0f;
        public bool Log = true;

        private enum PairStep : byte { Idle, ToRack, PickPanel, CarryToSide, BoltPanel, Done }
        private enum PropStep : byte { Idle, ToRack, PickProp, ToFoot, BoltProp, Done }

        private sealed class PanelPair
        {
            public CCCrewCat A, B;
            public int[] Sides;
            public int SideIdx;
            public PairStep Step;
            public float Until, PhaseStart;
        }

        private sealed class PropWorker
        {
            public CCCrewCat Cat;
            public int Side;
            public PropStep Step;
            public float Until, PhaseStart;
        }

        private enum CrewPhase : byte { PickColumn, MountingPanels, MountingProps, FinalCheck, PouringAssist, Stripping, PatrolReady }

        private CrewPhase _phase = CrewPhase.PickColumn;
        private CCColumnFormwork _cur;
        private CCColumnFormwork _pourAssistCol;
        private float _phaseStart, _until;
        private bool _stripWorking;
        private readonly PanelPair[] _pairs = new PanelPair[2];
        private readonly PropWorker[] _propWorkers = new PropWorker[4];
        private readonly Dictionary<CCColumnFormwork, float> _cureReadyAt = new Dictionary<CCColumnFormwork, float>();
        private Transform _rackVisual;

        private static Material s_rackSteelMat, s_rackYellowMat, s_rackTubeMat, s_rackWoodMat;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            s_rackSteelMat = s_rackYellowMat = s_rackTubeMat = s_rackWoodMat = null;
        }

        private void Awake()
        {
            BuildRackVisual();
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            for (int i = 0; i < Cats.Count; i++)
            {
                CCCrewCat c = Cats[i];
                if (c == null) continue;
                c.ServerSetBrigade(BrigadeColorIndex);
                c.ServerSetRank(1);
                c.BigTool = (i % 2 == 0) ? CCTool.Wrench : CCTool.Hammer;
                c.Kit = (1 << (int)CCTool.Wrench) | (1 << (int)CCTool.Hammer) | (1 << (int)CCTool.Drill) |
                        (1 << (int)CCTool.Crowbar) | (1 << (int)CCTool.Hose) | (1 << (int)CCTool.Vibrator);
            }
            _cureReadyAt.Clear();
            for (int i = 0; i < ColumnSlots.Count; i++)
                if (ColumnSlots[i] != null && ColumnSlots[i].IsServerInitialized)
                    ColumnSlots[i].ServerResetEmpty();

            _phase = CrewPhase.PickColumn;
            _phaseStart = Time.time;
        }

        private void Update()
        {
            if (!IsServerInitialized || Cats.Count < 2) return;
            float now = Time.time;

            // регистрируем схватывание бетона на всех залитых колоннах зоны
            for (int i = 0; i < ColumnSlots.Count; i++)
            {
                CCColumnFormwork fw = ColumnSlots[i];
                if (fw == null) continue;
                if (fw.State == CCColumnFormwork.FormState.Curing)
                {
                    if (!_cureReadyAt.ContainsKey(fw)) _cureReadyAt[fw] = now + CureSeconds;
                }
                else
                {
                    _cureReadyAt.Remove(fw);
                }
            }

            // приоритет 1: если бетононасос ИЛИ рюмка бетона на башенном кране прямо сейчас подаёт бетон в одну из наших колонн —
            // вся бригада монолитчиков бросает текущую сборку, бежит принимать подачу и вибрировать бетон!
            CCColumnFormwork pourTarget = FindOwnedActivePourTarget(out bool isBucketPour);
            if (pourTarget != null && _phase != CrewPhase.PouringAssist)
            {
                BeginPouringAssist(pourTarget, isBucketPour, now);
            }

            switch (_phase)
            {
                case CrewPhase.PickColumn: StepPickColumn(now); break;
                case CrewPhase.MountingPanels: StepMountingPanels(now); break;
                case CrewPhase.MountingProps: StepMountingProps(now); break;
                case CrewPhase.FinalCheck: StepFinalCheck(now); break;
                case CrewPhase.PouringAssist: StepPouringAssist(now); break;
                case CrewPhase.Stripping: StepStripping(now); break;
                case CrewPhase.PatrolReady: StepPatrolReady(now); break;
            }
        }

        private bool OwnsColumn(CCColumnFormwork fw)
        {
            if (fw == null) return false;
            for (int i = 0; i < ColumnSlots.Count; i++)
                if (ColumnSlots[i] == fw) return true;
            return false;
        }

        private CCColumnFormwork FindOwnedActivePourTarget(out bool isBucket)
        {
            isBucket = false;
            CCConcretePumpCrew pump = CCConcretePumpCrew.Active;
            if (pump != null && pump.ActivePourTarget != null && OwnsColumn(pump.ActivePourTarget))
                return pump.ActivePourTarget;
            CCMonolithCraneOps craneOps = CCMonolithCraneOps.Active;
            if (craneOps != null && craneOps.ActivePourTarget != null && OwnsColumn(craneOps.ActivePourTarget))
            {
                isBucket = true;
                return craneOps.ActivePourTarget;
            }
            return null;
        }

        private void ReleaseAllCats()
        {
            for (int i = 0; i < Cats.Count; i++)
            {
                CCCrewCat c = Cats[i];
                if (c == null) continue;
                c.StopFollow();
                c.ServerSetCargo(CCCargo.None, false);
                c.ServerSetTool(CCTool.None);
            }
        }

        private Vector3 RackPos() => PanelRackSpot != null ? PanelRackSpot.position : transform.position;

        // ───────── 1. Выбор следующей готовой колонны ─────────

        private void StepPickColumn(float now)
        {
            // приоритет 2: если бетон в какой-то колонне схватился — делаем распалубку (и освобождаем щиты под 2-й ярус)!
            for (int i = 0; i < ColumnSlots.Count; i++)
            {
                CCColumnFormwork fw = ColumnSlots[i];
                if (fw != null && fw.IsServerInitialized && fw.State == CCColumnFormwork.FormState.Curing &&
                    _cureReadyAt.TryGetValue(fw, out float readyAt) && now >= readyAt)
                {
                    BeginStripping(fw, now);
                    return;
                }
            }

            CCColumnFormwork next = null;
            float bestD = float.MaxValue;
            Vector3 rp = RackPos();
            for (int i = 0; i < ColumnSlots.Count; i++)
            {
                CCColumnFormwork fw = ColumnSlots[i];
                if (fw == null || !fw.IsServerInitialized) continue;
                if (fw.State != CCColumnFormwork.FormState.Empty && fw.State != CCColumnFormwork.FormState.Assembling) continue;
                if (fw.IsCompletedFull) continue;
                float d = (fw.transform.position - rp).sqrMagnitude;
                if (d < bestD) { bestD = d; next = fw; }
            }

            if (next == null)
            {
                _phase = CrewPhase.PatrolReady;
                _phaseStart = now;
                return;
            }

            _cur = next;
            _phase = CrewPhase.MountingPanels;
            _phaseStart = now;
            if (Log) Debug.Log($"[{CrewLabel}] начинаем сборку опалубки на «{_cur.name}» (ярус {_cur.Tier + 1})", this);

            // Пара А (0+1) монтирует стороны 0 и 1; Пара Б (2+3) — стороны 2 и 3 одновременно!
            _pairs[0] = new PanelPair { A = Cats[0], B = Cats[1], Sides = new[] { 0, 1 }, SideIdx = 0, Step = PairStep.Idle };
            _pairs[1] = Cats.Count >= 4
                ? new PanelPair { A = Cats[2], B = Cats[3], Sides = new[] { 2, 3 }, SideIdx = 0, Step = PairStep.Idle }
                : new PanelPair { Step = PairStep.Done };
        }

        // ───────── 2. Переноска и монтаж 4 металлических щитов парами ─────────

        private void StepMountingPanels(float now)
        {
            if (_cur == null) { _phase = CrewPhase.PickColumn; return; }
            bool allDone = true;
            for (int pi = 0; pi < 2; pi++)
            {
                PanelPair p = _pairs[pi];
                if (p == null || p.Step == PairStep.Done) continue;
                allDone = false;
                StepOnePair(p, pi, now);
            }
            if (allDone)
            {
                if (_cur.Tier >= 1)
                {
                    // 2-й ярус (5.05..10.10 м) опирается прямо на бетонный воротник 1-го яруса — напольные раскосы не нужны!
                    _cur.ServerSetReadyForPour();
                    _until = now + 2.2f;
                    _phase = CrewPhase.FinalCheck;
                    if (Log) Debug.Log($"[{CrewLabel}] ✔ опалубка 2-го яруса на «{_cur.name}» (5..10 м) закреплена — ГОТОВА К ЗАЛИВКЕ!", this);
                    return;
                }
                // 1-й ярус: переходим к установке 4 телескопических опор-раскосов
                _phase = CrewPhase.MountingProps;
                _phaseStart = now;
                for (int i = 0; i < 4; i++)
                {
                    CCCrewCat c = i < Cats.Count ? Cats[i] : null;
                    _propWorkers[i] = new PropWorker { Cat = c, Side = i, Step = c != null ? PropStep.Idle : PropStep.Done };
                }
                if (Log) Debug.Log($"[{CrewLabel}] 4 щита на «{_cur.name}» смонтированы — ставим опоры-раскосы", this);
            }
        }

        private void StepOnePair(PanelPair p, int pairIndex, float now)
        {
            if (p.A == null || p.B == null) { p.Step = PairStep.Done; return; }
            if (p.A.Busy || p.B.Busy) return;
            int side = p.Sides[Mathf.Clamp(p.SideIdx, 0, p.Sides.Length - 1)];
            Vector3 rack = RackPos();
            Vector3 rackOff = pairIndex == 0 ? new Vector3(-2.35f, 0f, 1.1f) : new Vector3(2.45f, 0f, -1.1f);

            switch (p.Step)
            {
                case PairStep.Idle:
                    if ((_cur.PanelMask & (1 << side)) != 0)
                    {
                        p.SideIdx++;
                        p.Step = p.SideIdx < p.Sides.Length ? PairStep.Idle : PairStep.Done;
                        break;
                    }
                    p.A.ServerSetTool(CCTool.None); p.B.ServerSetTool(CCTool.None);
                    p.A.ServerSetCargo(CCCargo.None, false); p.B.StopFollow();
                    p.A.GoTo(SnapFloor(rack + rackOff, rack.y));
                    p.B.GoTo(SnapFloor(rack + rackOff + new Vector3(0f, 0f, -0.95f), rack.y));
                    p.A.ServerSetActivity(CCCrewActivity.Walk); p.B.ServerSetActivity(CCCrewActivity.Walk);
                    p.A.Status = "идут к штабелю за щитом опалубки";
                    p.B.Status = "идёт за щитом опалубки (пара)";
                    p.Step = PairStep.ToRack;
                    p.PhaseStart = now;
                    break;

                case PairStep.ToRack:
                    if ((!p.A.Arrived && !p.A.LostPath || !p.B.Arrived && !p.B.LostPath) && now - p.PhaseStart < 18f) return;
                    p.A.Stop(); p.B.Stop();
                    p.A.FaceTo(rack); p.B.FaceTo(rack);
                    p.A.ServerSetActivity(CCCrewActivity.PickUp); p.B.ServerSetActivity(CCCrewActivity.PickUp);
                    p.A.Status = "берут металлический щит опалубки";
                    p.B.Status = "подхватывает край щита";
                    p.Until = now + 0.9f;
                    p.Step = PairStep.PickPanel;
                    break;

                case PairStep.PickPanel:
                    if (now < p.Until) return;
                    p.A.ServerSetCargo(CCCargo.FormworkPanel, true);
                    p.B.Follow(p.A, new Vector3(0f, 0f, -1.35f));
                    p.A.ServerSetActivity(CCCrewActivity.CarryPair); p.B.ServerSetActivity(CCCrewActivity.CarryPair);
                    p.A.Status = "несут щит опалубки к колонне";
                    p.B.Status = "несёт щит опалубки (напарник)";
                    Vector3 sideStand = SnapFloor(_cur.SideApproachWorld(side, 1.15f), _cur.transform.position.y);
                    p.A.GoTo(sideStand);
                    p.Step = PairStep.CarryToSide;
                    p.PhaseStart = now;
                    break;

                case PairStep.CarryToSide:
                    p.A.ServerSetActivity(CCCrewActivity.CarryPair);
                    if (!p.A.Arrived && !p.A.LostPath && now - p.PhaseStart < 28f) return;
                    p.A.Stop();
                    p.B.StopFollow(); p.B.Stop();
                    p.A.ServerSetCargo(CCCargo.None, false);
                    _cur.ServerSetPanel(side, true);
                    Vector3 colCenter = _cur.transform.position;
                    p.A.FaceTo(colCenter); p.B.FaceTo(colCenter);
                    p.A.ServerSetTool(CCTool.Wrench); p.B.ServerSetTool(CCTool.Hammer);
                    p.A.ServerSetActivity(CCCrewActivity.Wrench); p.B.ServerSetActivity(CCCrewActivity.Hammer);
                    p.A.Status = "стягивает замки щита ключом";
                    p.B.Status = "подбивает клинья опалубки";
                    p.Until = now + 3.2f;
                    p.Step = PairStep.BoltPanel;
                    break;

                case PairStep.BoltPanel:
                    if (now < p.Until) return;
                    p.A.ServerSetTool(CCTool.None); p.B.ServerSetTool(CCTool.None);
                    p.SideIdx++;
                    p.Step = p.SideIdx < p.Sides.Length ? PairStep.Idle : PairStep.Done;
                    if (p.Step == PairStep.Done)
                    {
                        p.A.Status = "щиты закреплены";
                        p.B.Status = "ждёт установку опор";
                        p.A.ServerSetActivity(CCCrewActivity.Inspect);
                        p.B.ServerSetActivity(CCCrewActivity.Inspect);
                    }
                    break;
            }
        }

        // ───────── 3. Монтаж 4 телескопических опор-раскосов ─────────

        private void StepMountingProps(float now)
        {
            if (_cur == null) { _phase = CrewPhase.PickColumn; return; }
            bool allDone = true;
            Vector3 rack = RackPos();
            for (int i = 0; i < 4; i++)
            {
                PropWorker w = _propWorkers[i];
                if (w == null || w.Step == PropStep.Done || w.Cat == null) continue;
                allDone = false;
                CCCrewCat c = w.Cat;
                if (c.Busy) continue;

                switch (w.Step)
                {
                    case PropStep.Idle:
                        if ((_cur.PropMask & (1 << w.Side)) != 0)
                        {
                            w.Step = PropStep.Done;
                            break;
                        }
                        c.ServerSetTool(CCTool.None);
                        Vector3 rSpot = SnapFloor(rack + Quaternion.Euler(0f, i * 90f, 0f) * Vector3.forward * 2.45f, rack.y);
                        c.GoTo(rSpot);
                        c.ServerSetActivity(CCCrewActivity.Walk);
                        c.Status = "идёт за телескопической опорой";
                        w.PhaseStart = now;
                        w.Step = PropStep.ToRack;
                        break;

                    case PropStep.ToRack:
                        if (!c.Arrived && !c.LostPath && now - w.PhaseStart < 18f) break;
                        c.Stop();
                        c.FaceTo(rack);
                        c.ServerSetActivity(CCCrewActivity.PickUp);
                        c.Status = "берёт опору-раскос";
                        w.Until = now + 0.7f;
                        w.Step = PropStep.PickProp;
                        break;

                    case PropStep.PickProp:
                        if (now < w.Until) break;
                        c.ServerSetTool(CCTool.Crowbar);
                        Vector3 foot = SnapFloor(_cur.PropFootWorld(w.Side), _cur.transform.position.y);
                        c.GoTo(foot);
                        c.ServerSetActivity(CCCrewActivity.Walk);
                        c.Status = "несёт опору к колонне";
                        w.PhaseStart = now;
                        w.Step = PropStep.ToFoot;
                        break;

                    case PropStep.ToFoot:
                        if (!c.Arrived && !c.LostPath && now - w.PhaseStart < 22f) break;
                        c.Stop();
                        _cur.ServerSetProp(w.Side, true);
                        c.FaceTo(_cur.transform.position);
                        c.ServerSetTool(i % 2 == 0 ? CCTool.Drill : CCTool.Wrench);
                        c.ServerSetActivity(i % 2 == 0 ? CCCrewActivity.Drill : CCCrewActivity.Wrench);
                        c.Status = i % 2 == 0 ? "анкерит пятку опоры к полу" : "выкручивает винтовой упор";
                        w.Until = now + 3.0f;
                        w.Step = PropStep.BoltProp;
                        break;

                    case PropStep.BoltProp:
                        if (now < w.Until) break;
                        c.ServerSetTool(CCTool.None);
                        c.ServerSetActivity(CCCrewActivity.Inspect);
                        c.Status = "опора выставлена по уровню";
                        w.Step = PropStep.Done;
                        break;
                }
            }

            if (allDone)
            {
                _cur.ServerSetReadyForPour();
                _until = now + 2.6f;
                _phase = CrewPhase.FinalCheck;
                if (Log) Debug.Log($"[{CrewLabel}] ✔ опалубка на «{_cur.name}» полностью собрана с опорами — ГОТОВА К ЗАЛИВКЕ!", this);
            }
        }

        // ───────── 4. Контроль вертикальности и переход к следующей колонне ─────────

        private void StepFinalCheck(float now)
        {
            for (int i = 0; i < Cats.Count; i++)
            {
                CCCrewCat c = Cats[i];
                if (c == null || c.Busy) continue;
                if (_cur != null) c.FaceTo(_cur.transform.position);
                c.ServerSetActivity(i == 0 ? CCCrewActivity.Measure : CCCrewActivity.Inspect);
                c.Status = i == 0 ? "проверяет вертикаль опалубки" : "опалубка готова под бетон!";
            }
            if (now >= _until)
            {
                _cur = null;
                _phase = CrewPhase.PickColumn;
                _phaseStart = now;
            }
        }

        // ───────── 5. Приём бетона с бетононасоса или рюмки башенного крана (наводят подачу и вибрируют!) ─────────

        private void BeginPouringAssist(CCColumnFormwork col, bool isBucket, float now)
        {
            ReleaseAllCats();
            _pourAssistCol = col;
            _phase = CrewPhase.PouringAssist;
            _phaseStart = now;
            if (Log)
            {
                string src = isBucket ? "рюмка бетона на башенном кране" : "бетононасос";
                Debug.Log($"[{CrewLabel}] {src} подаёт бетон в «{col.name}» (ярус {col.Tier + 1}) — монолитчики принимают бетон и вибрируют!", this);
            }
            for (int i = 0; i < Cats.Count; i++)
            {
                CCCrewCat c = Cats[i];
                if (c == null || c.Busy) continue;
                Vector3 st = SnapFloor(col.SideApproachWorld(i % 4, 1.35f), col.transform.position.y);
                c.GoTo(st);
                c.ServerSetActivity(CCCrewActivity.Walk);
                c.Status = i < 2
                    ? (isBucket ? "бежит принимать рюмку и открывать затвор" : "бежит принимать хобот бетононасоса")
                    : "несёт глубинный вибратор к колонне";
            }
        }

        private void StepPouringAssist(float now)
        {
            CCConcretePumpCrew pump = CCConcretePumpCrew.Active;
            CCMonolithCraneOps craneOps = CCMonolithCraneOps.Active;
            bool pumpActive = _pourAssistCol != null && pump != null && pump.ActivePourTarget == _pourAssistCol;
            bool bucketActive = _pourAssistCol != null && craneOps != null && craneOps.ActivePourTarget == _pourAssistCol;
            bool stillActive = (pumpActive || bucketActive) &&
                               (_pourAssistCol.State == CCColumnFormwork.FormState.ReadyForPour ||
                                _pourAssistCol.State == CCColumnFormwork.FormState.Pouring);
            if (!stillActive)
            {
                ReleaseAllCats();
                _pourAssistCol = null;
                _phase = CrewPhase.PickColumn;
                _phaseStart = now;
                return;
            }

            Vector3 colPos = _pourAssistCol.transform.position;
            bool pouringNow = (pumpActive && pump.IsPouringColumn(_pourAssistCol)) ||
                              (bucketActive && craneOps.IsPouringColumn(_pourAssistCol));
            for (int i = 0; i < Cats.Count; i++)
            {
                CCCrewCat c = Cats[i];
                if (c == null || c.Busy) continue;
                Vector3 st = SnapFloor(_pourAssistCol.SideApproachWorld(i % 4, 1.35f), colPos.y);
                if (!c.Arrived && !c.LostPath && (c.Position - st).sqrMagnitude > 1.8f * 1.8f && now - _phaseStart < 10f)
                    continue;
                c.FaceTo(colPos);
                if (i < 2)
                {
                    if (bucketActive)
                    {
                        c.ServerSetTool(CCTool.None);
                        c.ServerSetActivity(pouringNow ? CCCrewActivity.Pull : CCCrewActivity.Guide);
                        c.Status = pouringNow ? "держит затвор рюмки — льёт бетон в опалубку!" : "наводит рюмку на кране над опалубкой";
                    }
                    else
                    {
                        c.ServerSetTool(CCTool.Hose);
                        c.ServerSetActivity(pouringNow ? CCCrewActivity.Pour : CCCrewActivity.Guide);
                        c.Status = pouringNow ? "направляет хобот бетононасоса в опалубку!" : "сигналит оператору стрелы бетононасоса";
                    }
                }
                else
                {
                    c.ServerSetTool(CCTool.Vibrator);
                    c.ServerSetActivity(pouringNow ? CCCrewActivity.Vibrate : CCCrewActivity.Inspect);
                    c.Status = pouringNow ? "уплотняет бетон глубинным вибратором!" : "готовит вибратор к приёму бетона";
                }
            }
        }

        // ───────── 6. Распалубка после схватывания бетона (ярус 1 → перестановка на ярус 2!) ─────────

        private void BeginStripping(CCColumnFormwork col, float now)
        {
            ReleaseAllCats();
            _cur = col;
            _stripWorking = false;
            _phase = CrewPhase.Stripping;
            _phaseStart = now;
            if (Log) Debug.Log($"[{CrewLabel}] бетон в «{col.name}» (ярус {col.Tier + 1}) схватился — начинаем распалубку!", this);
            for (int i = 0; i < Cats.Count; i++)
            {
                CCCrewCat c = Cats[i];
                if (c == null || c.Busy) continue;
                Vector3 st = SnapFloor(col.SideApproachWorld(i % 4, 1.25f), col.transform.position.y);
                c.GoTo(st);
                c.ServerSetActivity(CCCrewActivity.Walk);
                c.Status = "идёт на распалубку колонны";
            }
        }

        private void StepStripping(float now)
        {
            if (_cur == null) { _phase = CrewPhase.PickColumn; return; }
            if (!_stripWorking)
            {
                bool allNear = true;
                for (int i = 0; i < Cats.Count; i++)
                {
                    CCCrewCat c = Cats[i];
                    if (c == null || c.Busy) continue;
                    if (!c.Arrived && !c.LostPath && now - _phaseStart < 12f) { allNear = false; break; }
                }
                if (!allNear) return;
                _stripWorking = true;
                _until = now + 3.6f;
                for (int i = 0; i < Cats.Count; i++)
                {
                    CCCrewCat c = Cats[i];
                    if (c == null || c.Busy) continue;
                    c.FaceTo(_cur.transform.position);
                    c.ServerSetTool(i % 2 == 0 ? CCTool.Wrench : CCTool.Crowbar);
                    c.ServerSetActivity(i % 2 == 0 ? CCCrewActivity.Wrench : CCCrewActivity.Hammer);
                    c.Status = i % 2 == 0 ? "откручивает замки опалубки" : "отрывает металлические щиты ломом";
                }
                return;
            }

            if (now < _until) return;

            int oldTier = _cur.Tier;
            _cur.ServerStripReusableShell();
            _cureReadyAt.Remove(_cur);
            ReleaseAllCats();
            if (Log)
            {
                if (oldTier == 0)
                    Debug.Log($"[{CrewLabel}] ✔ распалубка 1-го яруса «{_cur.name}» завершена — нижний монолит 5 м готов, переставляем щиты на 2-й ярус!", this);
                else
                    Debug.Log($"[{CrewLabel}] ✔ распалубка 2-го яруса «{_cur.name}» завершена — колонна ПОЛНОСТЬЮ МОНОЛИТНАЯ (10.1 м)!", this);
            }
            _cur = null;
            _phase = CrewPhase.PickColumn;
            _phaseStart = now;
        }

        // ───────── 7. Когда все колонны зоны в опалубке или монолите — обходят и ждут заливку / схватывание ─────────

        private void StepPatrolReady(float now)
        {
            // если какая-то колонна готова к распалубке или стала Empty (ярус 2) — сразу берём в работу!
            for (int i = 0; i < ColumnSlots.Count; i++)
            {
                CCColumnFormwork fw = ColumnSlots[i];
                if (fw == null) continue;
                if (fw.State == CCColumnFormwork.FormState.Empty && !fw.IsCompletedFull)
                {
                    _phase = CrewPhase.PickColumn;
                    return;
                }
                if (fw.State == CCColumnFormwork.FormState.Curing && _cureReadyAt.TryGetValue(fw, out float readyAt) && now >= readyAt)
                {
                    _phase = CrewPhase.PickColumn;
                    return;
                }
            }
            if (now - _phaseStart < 6f) return;
            _phaseStart = now;
            for (int i = 0; i < Cats.Count; i++)
            {
                CCCrewCat c = Cats[i];
                if (c == null || c.Busy || c.Moving) continue;
                if (ColumnSlots.Count > 0)
                {
                    CCColumnFormwork fw = ColumnSlots[(i + Mathf.FloorToInt(now * 0.1f)) % ColumnSlots.Count];
                    if (fw != null)
                    {
                        Vector3 st = SnapFloor(fw.PropFootWorld(i % 4), fw.transform.position.y);
                        if ((c.Position - st).sqrMagnitude > 2.2f * 2.2f)
                        {
                            c.GoTo(st);
                            c.ServerSetActivity(CCCrewActivity.Walk);
                            c.Status = "обходит готовые опалубки";
                        }
                        else
                        {
                            c.FaceTo(fw.transform.position);
                            c.ServerSetTool(CCTool.Wrench);
                            c.ServerSetActivity(CCCrewActivity.Inspect);
                            c.Status = "ждёт бетононасос / рюмку";
                        }
                    }
                }
            }
        }

        // ───────── Визуал штабеля щитов и опор (на всех клиентах) ─────────

        private void BuildRackVisual()
        {
            if (PanelRackSpot == null || PanelRackSpot.Find("FormworkRackVisual") != null) return;
            EnsureRackMats();
            var root = new GameObject("FormworkRackVisual").transform;
            root.SetParent(PanelRackSpot, false);

            // деревянные подкладки-брусья
            Box(root, "SkidL", new Vector3(-0.7f, 0.06f, 0f), new Vector3(0.16f, 0.12f, 2.2f), s_rackWoodMat);
            Box(root, "SkidR", new Vector3(0.7f, 0.06f, 0f), new Vector3(0.16f, 0.12f, 2.2f), s_rackWoodMat);

            // пачка сложенных горизонтально металлических щитов (сине-жёлтых)
            for (int k = 0; k < 5; k++)
            {
                float y = 0.17f + k * 0.13f;
                Box(root, "StackSkin_" + k, new Vector3(0f, y, 0f), new Vector3(1.55f, 0.08f, 2.35f), s_rackSteelMat);
                Box(root, "StackRibA_" + k, new Vector3(0f, y + 0.045f, -0.75f), new Vector3(1.58f, 0.04f, 0.10f), s_rackYellowMat);
                Box(root, "StackRibB_" + k, new Vector3(0f, y + 0.045f, 0.75f), new Vector3(1.58f, 0.04f, 0.10f), s_rackYellowMat);
            }

            // пирамида-кассета с телескопическими опорами-раскосами рядом со щитами
            for (int r = 0; r < 6; r++)
            {
                float rx = 1.25f + (r % 3) * 0.16f;
                float ry = 0.14f + (r / 3) * 0.16f;
                Box(root, "PropStock_" + r, new Vector3(rx, ry, 0f), new Vector3(0.09f, 0.09f, 2.55f), r % 2 == 0 ? s_rackTubeMat : s_rackYellowMat);
            }

            // NavMeshObstacle, чтобы коты красиво огибали сам штабель
            NavMeshObstacle obs = PanelRackSpot.GetComponent<NavMeshObstacle>();
            if (obs == null) obs = PanelRackSpot.gameObject.AddComponent<NavMeshObstacle>();
            obs.shape = NavMeshObstacleShape.Box;
            obs.center = new Vector3(0.35f, 0.55f, 0f);
            obs.size = new Vector3(2.8f, 1.1f, 2.8f);
            obs.carving = true;
            obs.carveOnlyStationary = true;

            _rackVisual = root;
        }

        private static void Box(Transform parent, string name, Vector3 lp, Vector3 sc, Material mat)
        {
            GameObject g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            g.name = name;
            Collider col = g.GetComponent<Collider>();
            if (col != null)
            {
                if (Application.isPlaying) Destroy(col);
                else DestroyImmediate(col);
            }
            g.transform.SetParent(parent, false);
            g.transform.localPosition = lp;
            g.transform.localScale = sc;
            Renderer r = g.GetComponent<Renderer>();
            if (r != null) r.sharedMaterial = mat;
        }

        private static void EnsureRackMats()
        {
            if (s_rackSteelMat != null) return;
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Standard");
            s_rackSteelMat = new Material(sh) { color = new Color(0.16f, 0.36f, 0.50f) };
            s_rackYellowMat = new Material(sh) { color = new Color(0.95f, 0.72f, 0.10f) };
            s_rackTubeMat = new Material(sh) { color = new Color(0.68f, 0.71f, 0.75f) };
            s_rackWoodMat = new Material(sh) { color = new Color(0.55f, 0.39f, 0.22f) };
        }

        private static Vector3 SnapFloor(Vector3 want, float refY)
        {
            if (NavMesh.SamplePosition(new Vector3(want.x, refY + 0.2f, want.z), out NavMeshHit nh, 2.6f, NavMesh.AllAreas) &&
                Mathf.Abs(nh.position.y - refY) <= 1.1f)
                return nh.position;
            if (NavMesh.SamplePosition(want, out nh, 4.0f, NavMesh.AllAreas))
                return nh.position;
            return new Vector3(want.x, refY, want.z);
        }
    }
}
