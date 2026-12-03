using System.Collections.Generic;
using UnityEngine;

namespace CatCooks.Crews
{
    /// <summary>
    /// v150. ЛЕСА И ПОДЪЁМНИК (3 кота, крыша дома). Работают на каменщиков:
    ///  • каменщики взяли стену → бригада лесов заранее носит рамы к стене (штабель у стены);
    ///  • каменщики выложили низ (половину) и отошли → ставят рамы по очереди, кладут настил, лесенка с торца;
    ///    верхолаз на ножничном подъёмнике (CCLiftGear) подъезжает и крепит перила (нет подъёмника — лезет по лесенке);
    ///  • леса готовы → каменщики лезут на настил и кладут верх стены оттуда (подносчики подают им снизу);
    ///  • стена готова и на настиле никого → разбирают в обратном порядке и уносят рамы на штабель.
    /// Нет этой бригады или леса не успели за ScaffoldWait (поле прораба) — каменщики кладут верх с пола, как раньше.
    /// </summary>
    public sealed class CCScaffoldCrew : CCCrewTeam
    {
        [Header("Леса")]
        [Tooltip("Ножничный подъёмник (сетевой объект с CCLiftGear «Подъёмник»). Меню 15 создаёт сам")]
        public CCLiftGear Lift;
        [Tooltip("Штабель рам лесов (локально)")] public Vector3 StackAt = new Vector3(-3f, 0f, -3f);
        [Tooltip("Стоянка подъёмника")] public Vector3 LiftAt = new Vector3(-3f, 0f, 2.5f);
        [Tooltip("Место отдыха")] public Vector3 RestAt = new Vector3(-5f, 0f, 0f);
        [Tooltip("Высота настила над полом, м")] [Range(1.2f, 2.6f)] public float DeckHeight = 1.8f;
        [Tooltip("Рам на штабеле")] [Min(4)] public int Frames = 16;

        /// <summary>Бригада лесов на сцене (сервер). null — лесов нет, каменщики кладут с пола.</summary>
        public static CCScaffoldCrew Active
        {
            get
            {
                foreach (CCCrewTeam t in All)
                    if (t is CCScaffoldCrew s && s.IsServerInitialized && s.Cats.Count >= 2 && s.isActiveAndEnabled) return s;
                return null;
            }
        }

        private sealed class Bay
        {
            public int Key;
            public Vector3 C, Out, Along, StageAt;
            public float Len, Floor;
            public int Prop = -1, Stage = -1, Staged, Placed, Need;
            public byte S;                                    // 0 — заявка (носят рамы к стене), 1 — ставят, 2 — готово, 3 — разбирают
            public bool Wanted, Released, Deck, Rails;
        }

        private readonly Dictionary<int, Bay> _bays = new Dictionary<int, Bay>();
        private int _stack = -1, _stackN;
        private bool _liftBusy;

        protected override Vector3 Home(int i) => Around(W(RestAt), i, 1.3f);
        protected override int RankOf(int i) => 1;
        protected override float StallSeconds => 300f;

        // ───────── для каменщиков ─────────

        /// <summary>Каменщики взяли стену: леса понадобятся. wallFloorCenter — середина линии, где стоят каменщики (на полу),
        /// outDir — от стены к ним (внутрь клетки), len — длина стены.</summary>
        public void Ask(int key, Vector3 wallFloorCenter, Vector3 outDir, float len, float floorY)
        {
            if (_bays.ContainsKey(key)) return;
            outDir = Flat(outDir).normalized;
            var b = new Bay
            {
                Key = key, C = wallFloorCenter, Out = outDir, Along = Vector3.Cross(Vector3.up, outDir), Len = Mathf.Max(1.5f, len), Floor = floorY
            };
            b.Need = Mathf.Max(2, Mathf.CeilToInt(b.Len / 2f) + 1);
            b.StageAt = b.C + b.Out * 1.7f;
            _bays[key] = b;
            Say($"заявка каменщиков: леса у стены (длина {b.Len:0.0} м, рам {b.Need})");
            Progress();
        }

        /// <summary>Каменщики выложили низ — ставить сейчас.</summary>
        public void Need(int key) { if (_bays.TryGetValue(key, out Bay b) && !b.Wanted) { b.Wanted = true; Say("каменщики ждут леса — ставят"); Progress(); } }

        /// <summary>Леса у стены готовы: высота настила.</summary>
        public bool Ready(int key, out float deckY)
        {
            deckY = 0f;
            if (!_bays.TryGetValue(key, out Bay b) || b.S != 2) return false;
            deckY = b.Floor + DeckHeight;
            return true;
        }

        /// <summary>Стена готова — леса разобрать (когда на настиле никого).</summary>
        public void Release(int key) { if (_bays.TryGetValue(key, out Bay b)) { b.Released = true; Progress(); } }

        // ───────── бригада ─────────

        protected override void OnBegin()
        {
            _stackN = Frames;
            _stack = AddProp(CCTeamProp.Stack, Ground(W(StackAt)), transform.eulerAngles.y, Mathf.Min(16, _stackN), 2f);
            if (Lift != null && Lift.IsServerInitialized && OnLevel(W(LiftAt), 1.5f, out Vector3 lp)) Lift.ServerSetDown(lp, W(Vector3.zero));
            if (Lift == null) Say("подъёмника нет — перила крепят с лесенки");
        }

        public override bool TryFocus(out Vector3 p)
        {
            foreach (var kv in _bays) if (kv.Value.S < 3) { p = kv.Value.C; return true; }
            p = W(Vector3.zero);
            return false;
        }

        private Vector3 FramePos(Bay b, int i)
        {
            float x = -b.Len * 0.5f + b.Len * i / Mathf.Max(1, b.Need - 1);
            return b.C + b.Along * x;
        }

        private bool DeckEmpty(Bay b)
        {
            float y = b.Floor + DeckHeight;
            for (int i = 0; i < b.Need; i++)
                if (CCCrewCat.AnyNear(new Vector3(FramePos(b, i).x, y, FramePos(b, i).z), 1.6f, null)) return false;
            return true;
        }

        protected override void TeamTick(float now)
        {
            if (_bays.Count == 0) Progress();                                                   // заявок нет — отдыхать можно сколько угодно
            var drop = new List<int>();
            foreach (var kv in _bays)
            {
                Bay b = kv.Value;
                if (b.S == 0 && b.Wanted && b.Staged >= b.Need) { b.S = 1; Say("рамы у стены — ставят леса"); Progress(); }
                if (b.S == 1 && b.Placed >= b.Need && b.Deck && b.Rails) { b.S = 2; Say("леса готовы — каменщики, наверх!"); Progress(); }
                if (b.Released && b.S <= 2 && DeckEmpty(b))
                {
                    if (b.Placed == 0 && b.Staged == 0) drop.Add(kv.Key);
                    else if (b.S != 3) { b.S = 3; Say("стена готова — разбирают леса"); Progress(); }
                }
                if (b.S == 3 && b.Placed == 0 && b.Staged == 0 && !b.Deck && !b.Rails) drop.Add(kv.Key);
            }
            foreach (int k in drop)
            {
                Bay b = _bays[k];
                RemoveProp(b.Prop); RemoveProp(b.Stage);
                _bays.Remove(k);
            }
            if (!PhaseDue(now)) return;
            var sb = new System.Text.StringBuilder();
            foreach (var kv in _bays)
            {
                Bay b = kv.Value;
                sb.Append(b.S == 0 ? (b.Wanted ? "носят рамы (каменщики ждут)" : "носят рамы заранее") : b.S == 1 ? "ставят" : b.S == 2 ? "готово" : "разбирают")
                  .Append($" {b.Placed}/{b.Need}, у стены {b.Staged}; ");
            }
            Phase((sb.Length > 0 ? sb.ToString() : "заявок нет") + $" · на штабеле {_stackN}" + (_liftBusy ? " · подъёмник в работе" : ""));
        }

        private Bay Pick(params byte[] states)
        {
            Bay best = null;
            foreach (var kv in _bays)
            {
                Bay b = kv.Value;
                foreach (byte s in states)
                    if (b.S == s && (best == null || (b.Wanted && !best.Wanted))) best = b;
            }
            return best;
        }

        private void EnsureBayProp(Bay b)
        {
            if (b.Prop >= 0) return;
            b.Prop = AddProp(CCTeamProp.ScaffoldBay, b.C, YawOf(-b.Out), 0f, 0f);
            PropQ(b.Prop, new Vector3(b.Len, DeckHeight, 1.0f));
        }

        private void UpdateBay(Bay b)
        {
            if (b.Prop < 0) return;
            PropA(b.Prop, b.Placed / (float)Mathf.Max(1, b.Need));
            PropB(b.Prop, b.Rails ? 2f : b.Deck ? 1f : 0f);
        }

        private void EnsureStage(Bay b)
        {
            if (b.Stage < 0) b.Stage = AddProp(CCTeamProp.Stack, Ground(b.StageAt), YawOf(b.Along), 0f, 2f);
            PropA(b.Stage, b.Staged);
        }

        protected override CCRoutine NextFor(int i, CCCrewCat c, float now)
        {
            if (i == 2) return LiftMan(c);
            return Fitter(i, c);
        }

        private CCRoutine Fitter(int i, CCCrewCat c)
        {
            var r = new CCRoutine();
            Vector3 stack = GetProp(_stack).P;
            // 1) разбирать
            Bay d = Pick(3);
            if (d != null && !d.Rails)
            {
                Bay b = d;
                if (b.Deck)
                {
                    r.Go(b.C + b.Out * 0.9f, "к лесам");
                    r.Act(CCCrewActivity.Dock, CCTool.Crowbar, 2f, b.C + Vector3.up * DeckHeight, "снимает настил");
                    r.Do(() => { b.Deck = false; UpdateBay(b); c.ServerSetCargo(CCCargo.Board, false); });
                    r.Go(b.StageAt + b.Along, "уносит доски", CCCrewActivity.Carry);
                    r.Act(CCCrewActivity.PutDown, CCTool.None, 1f, b.StageAt, "кладёт доски");
                    r.Do(() => c.ServerSetCargo(CCCargo.None, false));
                    return r;
                }
                if (b.Placed > 0)
                {
                    int k = b.Placed - 1;
                    r.Go(FramePos(b, k) + b.Out * 0.9f, "к раме");
                    r.Act(CCCrewActivity.Wrench, CCTool.Wrench, 1.8f, FramePos(b, k) + Vector3.up, "откручивает хомуты");
                    r.Do(() => { if (b.Placed > 0) b.Placed--; UpdateBay(b); c.ServerSetCargo(CCCargo.Scaffold, false); });
                    r.Go(stack, "несёт раму на штабель", CCCrewActivity.Carry);
                    r.Act(CCCrewActivity.PutDown, CCTool.None, 1f, stack, "кладёт раму на штабель");
                    r.Do(() => { c.ServerSetCargo(CCCargo.None, false); _stackN++; PropA(_stack, Mathf.Min(16, _stackN)); Progress(); });
                    return r;
                }
                if (b.Staged > 0)
                {
                    r.Go(b.StageAt, "к рамам у стены");
                    r.Act(CCCrewActivity.PickUp, CCTool.None, 1f, b.StageAt, "берёт раму");
                    r.Do(() => { if (b.Staged > 0) b.Staged--; EnsureStage(b); c.ServerSetCargo(CCCargo.Scaffold, false); });
                    r.Go(stack, "несёт раму на штабель", CCCrewActivity.Carry);
                    r.Act(CCCrewActivity.PutDown, CCTool.None, 1f, stack, "кладёт раму на штабель");
                    r.Do(() => { c.ServerSetCargo(CCCargo.None, false); _stackN++; PropA(_stack, Mathf.Min(16, _stackN)); Progress(); });
                    return r;
                }
            }
            // 2) ставить (каменщики ждут)
            Bay e = Pick(1);
            if (e != null)
            {
                Bay b = e;
                if (b.Placed < b.Need && b.Staged > 0)
                {
                    int k = b.Placed + (i == 1 && b.Placed + 1 < b.Need ? 1 : 0);
                    r.Go(b.StageAt, "к рамам у стены");
                    r.Act(CCCrewActivity.PickUp, CCTool.None, 1f, b.StageAt, "берёт раму");
                    r.Do(() => { if (b.Staged > 0) b.Staged--; EnsureStage(b); c.ServerSetCargo(CCCargo.Scaffold, false); });
                    r.Go(FramePos(b, k) + b.Out * 0.9f, "несёт раму к месту", CCCrewActivity.Carry);
                    r.Act(CCCrewActivity.HoldUp, CCTool.None, 1.2f, FramePos(b, k) + Vector3.up, "ставит раму");
                    r.Do(() => { c.ServerSetCargo(CCCargo.None, false); EnsureBayProp(b); if (b.Placed < b.Need) b.Placed++; UpdateBay(b); Progress(); });
                    r.Act(CCCrewActivity.Wrench, CCTool.Wrench, 1.8f, FramePos(b, k) + Vector3.up, "затягивает хомуты");
                    r.Act(CCCrewActivity.Measure, CCTool.Tape, 1f, FramePos(b, k) + Vector3.up * 1.5f, "проверяет уровнем");
                    return r;
                }
                if (b.Placed >= b.Need && !b.Deck)
                {
                    r.Go(b.StageAt, "за досками настила");
                    r.Act(CCCrewActivity.PickUp, CCTool.None, 1f, b.StageAt, "берёт доски");
                    r.Do(() => c.ServerSetCargo(CCCargo.Board, false));
                    r.Go(b.C + b.Out * 0.9f + b.Along * (i == 0 ? -0.8f : 0.8f), "несёт доски", CCCrewActivity.Carry);
                    r.Act(CCCrewActivity.HoldUp, CCTool.None, 1.5f, b.C + Vector3.up * DeckHeight, "закидывает настил наверх");
                    r.Do(() => { c.ServerSetCargo(CCCargo.None, false); b.Deck = true; UpdateBay(b); Progress(); });
                    r.Act(CCCrewActivity.Hammer, CCTool.Hammer, 1.5f, b.C + Vector3.up * DeckHeight, "прибивает настил");
                    return r;
                }
                r.Go(b.C + b.Out * 1.2f + b.Along * (i == 0 ? -1f : 1f), "у лесов");
                r.Act(CCCrewActivity.Inspect, CCTool.None, 2f, b.C + Vector3.up * DeckHeight, "проверяет леса");
                return r;
            }
            // 3) заранее носить рамы к стене
            Bay s = Pick(0);
            if (s != null && s.Staged + 0 < s.Need && _stackN > 0)
            {
                Bay b = s;
                r.Go(stack, "к штабелю рам");
                r.Act(CCCrewActivity.PickUp, CCTool.None, 1f, stack, "берёт раму лесов");
                r.Do(() => { _stackN = Mathf.Max(0, _stackN - 1); PropA(_stack, Mathf.Min(16, _stackN)); c.ServerSetCargo(CCCargo.Scaffold, false); });
                r.Go(b.StageAt, "несёт раму к стене", CCCrewActivity.Carry);
                r.Act(CCCrewActivity.PutDown, CCTool.None, 1f, b.StageAt, "кладёт раму у стены");
                r.Do(() => { c.ServerSetCargo(CCCargo.None, false); b.Staged++; EnsureStage(b); Progress(); });
                return r;
            }
            if (s != null)
            {
                r.Go(s.C + s.Out * 1.4f + s.Along * (i == 0 ? -1.2f : 1.2f), "у будущих лесов");
                r.Act(CCCrewActivity.Measure, CCTool.Tape, 2f, s.C, "размечает под леса");
                r.Act(CCCrewActivity.Smoke, CCTool.None, 3f, s.C, "ждёт, пока каменщики выложат низ");
                return r;
            }
            r.Go(Home(i), "отдыхает");
            r.Act(i == 0 ? CCCrewActivity.Hammer : CCCrewActivity.Smoke, i == 0 ? CCTool.Hammer : CCTool.None, 4f, GetProp(_stack).P, i == 0 ? "чинит раму" : "перекур");
            return r;
        }

        /// <summary>Верхолаз: перила — с подъёмника (подвозит, поднимается, крепит, опускается, отгоняет на стоянку).</summary>
        private CCRoutine LiftMan(CCCrewCat c)
        {
            var r = new CCRoutine();
            Bay e = Pick(1);
            Bay d = Pick(3);
            Bay b = e != null && e.Placed >= e.Need && e.Deck && !e.Rails ? e : d != null && d.Rails ? d : null;
            if (b == null)
            {
                if (e != null)
                {
                    r.Go(e.C + e.Out * 1.6f, "у лесов");
                    r.Act(CCCrewActivity.Point, CCTool.None, 2f, e.C + Vector3.up * DeckHeight, "показывает, куда ставить раму");
                    return r;
                }
                r.Go(Home(2), "отдыхает");
                r.Act(CCCrewActivity.Rest, CCTool.None, 4f, W(Vector3.zero), "сидит у подъёмника");
                return r;
            }
            Bay bb = b;
            bool mount = bb.S == 1;
            Vector3 work = bb.C + Vector3.up * (DeckHeight + 0.6f);
            Vector3 spot = bb.C + bb.Along * (bb.Len * 0.5f + 1.4f) + bb.Out * 0.3f;
            CCLiftGear g = Lift;
            bool lift = g != null && g.IsServerInitialized && (g.Free || g.Holder == c) && OnLevel(spot, 0.8f, out spot);
            if (lift)
            {
                _liftBusy = true;
                r.Go(g.GrabPoint(c.Position), "к подъёмнику");
                r.Do(() => { if (g.Holder != c) g.ServerReserve(c); g.ServerCarry(c); });
                r.Go(spot + bb.Out * 1.2f, "ведёт подъёмник к лесам", CCCrewActivity.LiftDrive);
                r.Do(() =>
                {
                    g.ServerSetDown(spot, bb.C);
                    c.ServerAttach(g.PlatformT, Vector3.zero, c.Position);
                    g.ServerRide(c);
                    g.ServerRaise(DeckHeight + 0.4f);
                });
                r.Wait(() => g.AtTarget, 10f, CCCrewActivity.LiftDrive, work, "поднимается на подъёмнике");
                r.Act(CCCrewActivity.Wrench, CCTool.Wrench, 2.5f, work, mount ? "крепит перила" : "снимает перила");
                r.Act(CCCrewActivity.Drill, CCTool.Drill, 1.5f, work, mount ? "закручивает стяжки" : "откручивает стяжки");
                r.Do(() => { bb.Rails = mount; UpdateBay(bb); Progress(); });
                r.Do(() => g.ServerRaise(0f));
                r.Wait(() => g.AtTarget, 10f, CCCrewActivity.LiftDrive, work, "опускается");
                r.Do(() => { c.ServerDetach(); g.ServerCarry(c); });
                r.Go(W(LiftAt), "отгоняет подъёмник на стоянку", CCCrewActivity.LiftDrive);
                r.Do(() => { g.ServerSetDown(Ground(W(LiftAt)), W(Vector3.zero)); g.ServerRelease(c); _liftBusy = false; });
                return r;
            }
            // без подъёмника: по лесенке с торца
            Vector3 ladderBase = bb.C - bb.Along * (bb.Len * 0.5f + 0.25f);
            Vector3 top = new Vector3(ladderBase.x, bb.Floor + DeckHeight, ladderBase.z) + bb.Along * 0.4f;
            r.Go(ladderBase, "к лесенке");
            r.Climb(top, ladderBase, "лезет по лесенке");
            r.Act(CCCrewActivity.Wrench, CCTool.Wrench, 3f, work, mount ? "крепит перила" : "снимает перила");
            r.Do(() => { bb.Rails = mount; UpdateBay(bb); Progress(); });
            r.Go(ladderBase - bb.Along * 0.8f, "слезает");
            return r;
        }

        protected override void OnLevelChanged(float dy)
        {
            // этаж готов: леса старого этажа остались внутри дома — снять заявки, рамы «вернулись» на штабель
            foreach (var kv in _bays) { RemoveProp(kv.Value.Prop); RemoveProp(kv.Value.Stage); }
            _bays.Clear();
            ResetAll("новый этаж");
        }

        protected override void OnReset()
        {
            CCCrewCat lm = Cat(2);
            if (Lift != null && Lift.IsServerInitialized && lm != null)
            {
                if (lm.Attached) lm.ServerDetach();
                Lift.ServerRaise(0f);
                Lift.ServerRelease(lm);
            }
            _liftBusy = false;
            int out_ = 0;
            foreach (var kv in _bays) out_ += kv.Value.Placed + kv.Value.Staged;
            _stackN = Mathf.Max(0, Frames - out_);
            PropA(_stack, Mathf.Min(16, _stackN));
        }
    }
}
