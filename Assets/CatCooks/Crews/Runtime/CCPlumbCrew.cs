using System.Collections.Generic;
using UnityEngine;

namespace CatCooks.Crews
{
    /// <summary>
    /// v150. САНТЕХНИКИ (5 котов). Точки бригады — трасса трубопровода (по порядку); длинные участки делятся на трубы по MaxPipe.
    ///  • Кран по заказу (общая очередь крана, как у каменщиков) привозит трубы в кучу PipePile; мастер встречает груз и отцепляет стропы.
    ///    Кран не достаёт / нет поддона труб — трубы подвозят «машиной» (куча пополняется сама, медленнее).
    ///  • Опорщик ставит опоры и забивает анкеры; двое носят трубы вдвоём, кладут на опоры и держат; слесарь РАЗДВИГАЕТ телескопическую трубу
    ///    до соседней, затягивает муфту и подваривает стык.
    ///  • Опрессовка: мастер ставит манометр и качает давление; иногда течь — слесарь бежит подтягивать, качают снова.
    ///  • Потом разборка: муфты откручивают, трубы задвигают и уносят на стеллаж (его увозят), опоры выдёргивают — и снова (снова нужен кран).
    /// </summary>
    public sealed class CCPlumbCrew : CCCrewTeam
    {
        [Header("Сантехники")]
        [Tooltip("Куча труб (CCMaterialStock, роль «куча»): сюда кран привозит трубы. Меню 17 создаёт её само")]
        public CCMaterialStock PipePile;
        [Tooltip("Где лежит куча труб (локально): кран опускает сюда")] public Vector3 PileAt = new Vector3(-5f, 0f, -4f);
        [Tooltip("Стеллаж б/у труб (их увозят)")] public Vector3 RackAt = new Vector3(-7f, 0f, 2f);
        [Tooltip("Ящик с опорами и муфтами")] public Vector3 BoxAt = new Vector3(-4f, 0f, 1.5f);
        [Tooltip("Место отдыха")] public Vector3 RestAt = new Vector3(-6f, 0f, 5f);
        [Tooltip("Длина одной трубы, м (длинный участок трассы — несколько труб)")] [Min(1.5f)] public float MaxPipe = 3.5f;
        [Tooltip("Высота трубы на опорах, м")] [Min(0.2f)] public float PipeHeight = 0.6f;
        [Tooltip("Сколько секунд трубопровод стоит под давлением до разборки")] [Min(5f)] public float HoldSeconds = 25f;
        [Tooltip("Труб за один рейс крана")] [Range(1, 6)] public int CraneUnits = 3;

        private enum St : byte { Build, Test, Hold, Down }

        private sealed class Seg
        {
            public Vector3 A, B;
            public int Pipe = -1;
            public byte S;                                                     // 0 — нет, 2 — лежит (задвинута), 3 — раздвинута, 4 — соединена
        }

        private readonly List<Seg> _s = new List<Seg>();
        private readonly List<Vector3> _supAt = new List<Vector3>();
        private readonly List<int> _sup = new List<int>();
        private St _st = St.Build;
        private int _carry = -1, _fit = -1, _leak = -1, _gauge = -1, _rack = -1, _rackN, _box = -1;
        private bool _tested;
        private float _holdUntil, _truckAt, _rackOut;
        private CCCrewBoss.CraneTicket _ticket;
        private bool _noCraneLogged;
        private float _orderAt;
        private Vector3 _meet;

        protected override void Awake()
        {
            base.Awake();
            CCCrewBoss.KeepCargo.Add(CCCargo.Pipes);                                         // прораб «только монтаж» не трогает поддоны труб
            if (PipePile != null) PipePile.Keep = true;
        }

        private Vector3 RestPoint(int i) => Around(W(RestAt), i, 1.4f);
        protected override Vector3 Home(int i) => RestPoint(i);
        protected override float StallSeconds => 240f;
        private Vector3 Up => Vector3.up * PipeHeight;
        private Vector3 Perp(Seg g) { Vector3 d = Flat(g.B - g.A); return d.sqrMagnitude < 1e-4f ? Vector3.right : Vector3.Cross(Vector3.up, d.normalized); }
        private Vector3 Mid(Seg g) => (g.A + g.B) * 0.5f;
        private bool SupOk(int k) => k >= 0 && k < _sup.Count && _sup[k] >= 0;

        protected override void OnBegin()
        {
            float yaw = transform.eulerAngles.y;
            if (Points.Count < 2) { Points.Clear(); Points.Add(new Vector3(0f, 0f, -5f)); Points.Add(new Vector3(0f, 0f, 5f)); }
            _s.Clear(); _supAt.Clear(); _sup.Clear();
            for (int k = 0; k + 1 < Points.Count; k++)
            {
                Vector3 a = Ground(WP(k)), b = Ground(WP(k + 1));
                int n = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(a, b) / MaxPipe));
                for (int j = 0; j < n; j++)
                {
                    Vector3 p0 = Vector3.Lerp(a, b, j / (float)n), p1 = Vector3.Lerp(a, b, (j + 1) / (float)n);
                    _s.Add(new Seg { A = p0, B = p1 });
                    _supAt.Add(p0);
                }
            }
            _supAt.Add(_s[_s.Count - 1].B);
            for (int k = 0; k < _supAt.Count; k++) _sup.Add(-1);
            _rack = AddProp(CCTeamProp.Stack, Ground(W(RackAt)), yaw, 0f, 1f);
            _box = AddProp(CCTeamProp.Box, Ground(W(BoxAt)), yaw, 0f);
            if (PipePile != null)
            {
                PipePile.Keep = true;
                PipePile.ServerPlace(Ground(W(PileAt)), CCCargo.Pipes, Mathf.Max(1, CraneUnits));
            }
            else Say("нет кучи труб (PipePile) — трубы будут появляться сами");
            _st = St.Build;
        }

        public override bool TryFocus(out Vector3 p)
        {
            foreach (Seg g in _s) if (g.S < 4) { p = Mid(g); return true; }
            p = _s.Count > 0 ? _s[_s.Count - 1].B : W(Vector3.zero);
            return true;
        }

        private int Need()
        {
            int n = 0;
            foreach (Seg g in _s) if (g.Pipe < 0) n++;
            if (_carry >= 0) n--;
            return Mathf.Max(0, n);
        }

        private int PileHave => PipePile != null ? PipePile.Count + PipePile.Incoming : 0;

        protected override void TeamTick(float now)
        {
            if (_s.Count == 0) return;
            // трубы: заказ крану, а не может — «машина»
            if (_st == St.Build && PipePile != null && PipePile.IsServerInitialized)
            {
                int need = Need();
                if (need > PipePile.Count && (_ticket == null || !_ticket.Pending) && now >= _orderAt)
                {
                    _orderAt = now + 10f;
                    CCCrewBoss boss = CCCrewBoss.Instance;
                    CCWorkCrane cr = boss != null ? CCCrewBoss.CraneFor(CCCargo.Pipes, PipePile.transform.position) : null;
                    if (cr != null && PileHave < need)
                    {
                        _ticket = boss.OrderDelivery(PipePile, Mathf.Min(CraneUnits, need - PileHave), TeamName + ": трубы ×" + Mathf.Min(CraneUnits, need - PileHave));
                        if (_ticket != null) Say("заказали крану трубы (очередь крана «" + cr.name + "»)");
                    }
                    else if (cr == null)
                    {
                        if (!_noCraneLogged) { _noCraneLogged = true; Say("ни один кран не может привезти трубы к куче (нет поддона труб у крана или куча вне вылета) — подвозят машиной"); }
                        _orderAt = now + 1f;
                        if (_truckAt <= 0f) _truckAt = now + Sec(25f);
                        else if (now >= _truckAt) { _truckAt = 0f; if (PipePile.ServerReservePut()) PipePile.ServerPut(); Progress(); }
                    }
                }
            }
            if (_rackN >= 8)
            {
                if (_rackOut <= 0f) _rackOut = now + 12f;
                else if (now >= _rackOut) { _rackOut = 0f; _rackN = 0; PropA(_rack, 0f); Say("б/у трубы увезли"); }
            }
            switch (_st)
            {
                case St.Build:
                {
                    bool all = _carry < 0 && _fit < 0;
                    foreach (Seg g in _s) if (g.S != 4) all = false;
                    if (all) { _st = St.Test; _tested = false; Say("трасса собрана — опрессовка"); Progress(); }
                    break;
                }
                case St.Test:
                    if (_tested) { _st = St.Hold; _holdUntil = now + HoldSeconds; Say("давление держит!"); Progress(); }
                    break;
                case St.Hold:
                    if (now >= _holdUntil) { _st = St.Down; RemoveProp(_gauge); _gauge = -1; Say("разборка трассы"); Progress(); }
                    break;
                case St.Down:
                {
                    bool all = _carry < 0 && _fit < 0;
                    foreach (Seg g in _s) if (g.Pipe >= 0) all = false;
                    foreach (int sp in _sup) if (sp >= 0) all = false;
                    if (all) { foreach (Seg g in _s) g.S = 0; _st = St.Build; Say("разобрали — собирают заново"); Progress(); }
                    break;
                }
            }
            if (!PhaseDue(now)) return;
            int laid = 0, joined = 0, sups = 0;
            foreach (Seg g in _s) { if (g.Pipe >= 0) laid++; if (g.S == 4) joined++; }
            foreach (int sp in _sup) if (sp >= 0) sups++;
            string st = _st == St.Build ? "монтаж" : _st == St.Test ? "опрессовка" + (_leak >= 0 ? " — ТЕЧЬ!" : "") : _st == St.Hold ? $"под давлением ещё {Mathf.Max(0f, _holdUntil - now):0} с" : "разборка";
            string crane = _ticket != null && _ticket.Pending ? (_ticket.Running ? " · кран везёт трубы" : " · заказ крану в очереди") : "";
            Phase($"{st} · опор {sups}/{_sup.Count} · труб {laid}/{_s.Count}, соединено {joined} · в куче {(PipePile != null ? PipePile.Count : 0)}{crane}");
        }

        protected override CCRoutine NextFor(int i, CCCrewCat c, float now)
        {
            switch (i)
            {
                case 0: return Foreman(c);
                case 1: return Lead(c);
                case 2: return Helper(c);
                case 3: return Supports(c);
                case 4: return Fitter(c);
                default: return Rest(i);
            }
        }

        private CCRoutine Rest(int i)
        {
            var r = new CCRoutine();
            r.Go(RestPoint(i), "отдыхает");
            r.Act(i % 2 == 0 ? CCCrewActivity.Smoke : CCCrewActivity.Rest, CCTool.None, 4f, W(Vector3.zero), "перекур");
            return r;
        }

        private CCRoutine Foreman(CCCrewCat c)
        {
            var r = new CCRoutine();
            Seg last = _s[_s.Count - 1];
            Vector3 gaugeAt = last.B + Perp(last) * 0.9f;
            // кран опускает трубы в нашу кучу — встретить
            if (PipePile != null && _ticket != null && _ticket.Crane != null && _ticket.Crane.LowersTo(PipePile))
            {
                Vector3 pp = PipePile.transform.position;
                r.Go(PipePile.ApproachPoint(c.Position, 2), "встречает трубы с крана");
                r.Act(CCCrewActivity.Guide, CCTool.None, 2.5f, pp + Vector3.up * 1.5f, "машет крановщику: «майна!»");
                r.Act(CCCrewActivity.CraneUnhook, CCTool.None, 1.5f, pp, "отцепляет стропы");
                return r;
            }
            if (_st == St.Test)
            {
                r.Go(gaugeAt + Perp(last) * 0.7f, "к концу трассы");
                if (_gauge < 0) { r.Act(CCCrewActivity.Wrench, CCTool.Wrench, 2f, gaugeAt, "ставит манометр"); r.Do(() => { if (_gauge < 0) _gauge = AddProp(CCTeamProp.Gauge, gaugeAt, YawOf(-Perp(last)), 0f); }); }
                if (_leak >= 0)
                {
                    r.Act(CCCrewActivity.Point, CCTool.None, 2f, Mid(_s[_leak]), "показывает на течь");
                    r.Wait(() => _leak < 0, 25f, CCCrewActivity.Lost, Mid(_s[Mathf.Max(0, _leak)]), "ждёт, пока подтянут");
                    return r;
                }
                r.Act(CCCrewActivity.Pull, CCTool.None, 1.5f, gaugeAt, "качает давление");
                r.Do(() => PropA(_gauge, 0.45f));
                r.Act(CCCrewActivity.Pull, CCTool.None, 1.5f, gaugeAt, "качает ещё");
                r.Do(() => PropA(_gauge, 0.9f));
                r.Act(CCCrewActivity.Inspect, CCTool.None, 2.5f, gaugeAt + Vector3.up, "смотрит на стрелку");
                r.Do(() =>
                {
                    if (_st != St.Test) return;
                    if (Random.value < 0.4f) { _leak = Random.Range(0, _s.Count); PropA(_gauge, 0.35f); Say($"течь на трубе {_leak + 1}!"); }
                    else { PropA(_gauge, 1f); _tested = true; }
                    Progress();
                });
                return r;
            }
            if (_st == St.Hold)
            {
                r.Go(gaugeAt + Perp(last) * 0.7f, "у манометра");
                r.Act(CCCrewActivity.Plan, CCTool.None, 3f, gaugeAt, "записывает давление");
                r.Act(CCCrewActivity.Cheer, CCTool.None, 1.5f, gaugeAt, "доволен: держит!");
                return r;
            }
            Seg g = null;
            foreach (Seg q in _s) if (q.S < 4) { g = q; break; }
            if (g == null) g = _s[Random.Range(0, _s.Count)];
            r.Go(Mid(g) + Perp(g) * 2f, "к трассе");
            r.Act(CCCrewActivity.Plan, CCTool.None, 2.5f, Mid(g), "сверяет трассу с чертежом");
            r.Act(CCCrewActivity.Point, CCTool.None, 1.5f, Mid(g), "показывает, куда класть трубу");
            return r;
        }

        private bool TakePipe()
        {
            if (PipePile == null) return true;                                                   // кучи нет — трубы «есть»
            if (!PipePile.IsServerInitialized || PipePile.Available <= 0) return false;
            if (!PipePile.ServerReserveTake()) return false;
            if (!PipePile.ServerTake()) { PipePile.ServerCancelTake(); return false; }
            return true;
        }

        private CCRoutine Lead(CCCrewCat c)
        {
            var r = new CCRoutine();
            CCCrewCat help = Cat(2);
            if (_st == St.Build && _carry < 0)
            {
                for (int k = 0; k < _s.Count; k++)
                {
                    Seg g = _s[k];
                    if (g.Pipe >= 0 || g.S != 0 || !SupOk(k) || !SupOk(k + 1)) continue;
                    _carry = k;
                    Vector3 pile = PipePile != null ? PipePile.transform.position : W(PileAt);
                    Vector3 stand = PipePile != null ? PipePile.ApproachPoint(c.Position, 0) : pile + Vector3.right;
                    _meet = stand;
                    bool got = false;
                    r.Go(stand, "к куче труб");
                    r.Wait(() => PipePile == null || PipePile.Available > 0, 25f, CCCrewActivity.WaitPartner, pile, "ждёт трубы с крана");
                    r.Wait(() => help == null || Vector3.Distance(help.Position, c.Position) < 3f, 15f, CCCrewActivity.WaitPartner, pile, "ждёт напарника");
                    r.Act(CCCrewActivity.PickUp, CCTool.None, 1f, pile, "берёт трубу");
                    r.Do(() => { got = TakePipe(); if (got) PairUp(c, help, CCCargo.Pipes); else { _carry = -1; c.Status = "труб нет"; } });
                    r.Go(Mid(g) + Perp(g) * 0.8f, "несут трубу вдвоём", CCCrewActivity.CarryPair);
                    r.Act(CCCrewActivity.PutDown, CCTool.None, 1f, Mid(g) + Up, "кладут трубу на опоры");
                    r.Do(() =>
                    {
                        if (!got) return;
                        PairDown(c, help);
                        if (g.Pipe < 0) { g.Pipe = AddProp(CCTeamProp.Pipe, g.A + Up, 0f, 0.11f, 0f); PropQ(g.Pipe, g.B + Up); }
                        g.S = 2; _carry = -1; Progress();
                    });
                    r.Act(CCCrewActivity.HoldUp, CCTool.None, 2.5f, Mid(g) + Up, "держит трубу, пока раздвигают");
                    return r;
                }
            }
            if (_st == St.Down && _carry < 0)
            {
                for (int k = _s.Count - 1; k >= 0; k--)
                {
                    Seg g = _s[k];
                    if (g.Pipe < 0 || g.S != 2) continue;
                    _carry = k;
                    Vector3 rack = GetProp(_rack).P;
                    r.Go(Mid(g) + Perp(g) * 0.8f, "к трубе");
                    r.Wait(() => help == null || Vector3.Distance(help.Position, c.Position) < 3.5f, 15f, CCCrewActivity.WaitPartner, Mid(g), "ждёт напарника");
                    r.Act(CCCrewActivity.PickUp, CCTool.None, 1f, Mid(g) + Up, "снимает трубу с опор");
                    r.Do(() => { RemoveProp(g.Pipe); g.Pipe = -1; g.S = 0; PairUp(c, help, CCCargo.Pipes); });
                    r.Go(rack, "несут трубу на стеллаж", CCCrewActivity.CarryPair);
                    r.Act(CCCrewActivity.PutDown, CCTool.None, 1f, rack, "кладут на стеллаж");
                    r.Do(() => { PairDown(c, help); _rackN++; PropA(_rack, Mathf.Min(14, _rackN)); _carry = -1; Progress(); });
                    return r;
                }
            }
            if (_st == St.Test || _st == St.Hold)
            {
                Seg g = _s[Random.Range(0, _s.Count)];
                r.Go(Mid(g) - Perp(g) * 1.2f, "вдоль трассы");
                r.Act(CCCrewActivity.Inspect, CCTool.None, 2.5f, Mid(g) + Up, "слушает, не шипит ли");
                return r;
            }
            return Rest(1);
        }

        private CCRoutine Helper(CCCrewCat c)
        {
            var r = new CCRoutine();
            CCCrewCat lead = Cat(1);
            if (_carry >= 0 && lead != null)
            {
                Seg g = _s[_carry];
                Vector3 meet = _st == St.Down ? Mid(g) - Perp(g) * 0.8f + Flat(g.B - g.A).normalized * 1.2f
                                             : _meet + Flat(_meet - (PipePile != null ? PipePile.transform.position : W(PileAt))).normalized * 1.3f;
                if (!c.Following)
                {
                    r.Go(meet, "к напарнику");
                    r.Wait(() => c.Following || _carry < 0, 30f, CCCrewActivity.WaitPartner, lead.Position, "ждёт, когда возьмут трубу");
                }
                r.Wait(() => !c.Following, 60f, CCCrewActivity.CarryPair, lead.Position, "несёт трубу вдвоём");
                if (_st == St.Build)
                {
                    r.Go(g.B - Perp(g) * 0.8f, "к концу трубы");
                    r.Act(CCCrewActivity.HoldUp, CCTool.None, 2.5f, g.B + Up, "придерживает конец трубы");
                }
                return r;
            }
            if (_st == St.Test || _st == St.Hold)
            {
                Seg g = _s[Random.Range(0, _s.Count)];
                r.Go(g.A - Perp(g) * 1.2f, "вдоль трассы");
                r.Act(CCCrewActivity.Measure, CCTool.Tape, 2f, g.A + Up, "проверяет уклон уровнем");
                return r;
            }
            return Rest(2);
        }

        private CCRoutine Supports(CCCrewCat c)
        {
            var r = new CCRoutine();
            Vector3 box = GetProp(_box).P;
            if (_st == St.Build)
            {
                for (int k = 0; k < _supAt.Count; k++)
                {
                    if (_sup[k] >= 0) continue;
                    int kk = k;
                    Vector3 at = _supAt[k];
                    Seg g = _s[Mathf.Min(k, _s.Count - 1)];
                    r.Go(box, "к ящику с опорами");
                    r.Act(CCCrewActivity.PickUp, CCTool.None, 1f, box, "берёт опору");
                    r.Do(() => c.ServerSetCargo(CCCargo.Box, false));
                    r.Go(at + Perp(g) * 0.8f, "несёт опору", CCCrewActivity.Carry);
                    r.Act(CCCrewActivity.PutDown, CCTool.None, 1f, at, "ставит опору");
                    r.Do(() => { c.ServerSetCargo(CCCargo.None, false); if (_sup[kk] < 0) _sup[kk] = AddProp(CCTeamProp.PipeSupport, at, YawOf(Perp(g)), PipeHeight - 0.05f); Progress(); });
                    r.Act(CCCrewActivity.Sledge, CCTool.Sledge, 2.2f, at, "забивает анкер кувалдой");
                    r.Act(CCCrewActivity.Measure, CCTool.Tape, 1.2f, at + Up, "выставляет высоту");
                    return r;
                }
            }
            if (_st == St.Down)
            {
                bool pipes = false;
                foreach (Seg g in _s) if (g.Pipe >= 0) pipes = true;
                if (!pipes)
                    for (int k = _supAt.Count - 1; k >= 0; k--)
                    {
                        if (_sup[k] < 0) continue;
                        int kk = k;
                        Vector3 at = _supAt[k];
                        Seg g = _s[Mathf.Min(k, _s.Count - 1)];
                        r.Go(at + Perp(g) * 0.8f, "к опоре");
                        r.Act(CCCrewActivity.Dock, CCTool.Crowbar, 2f, at, "выдёргивает опору ломом");
                        r.Do(() => { RemoveProp(_sup[kk]); _sup[kk] = -1; c.ServerSetCargo(CCCargo.Box, false); });
                        r.Go(box, "несёт опору в ящик", CCCrewActivity.Carry);
                        r.Act(CCCrewActivity.PutDown, CCTool.None, 1f, box, "кладёт в ящик");
                        r.Do(() => { c.ServerSetCargo(CCCargo.None, false); Progress(); });
                        return r;
                    }
            }
            return _st == St.Hold ? Rest(3) : Idle3(c);
        }

        private CCRoutine Idle3(CCCrewCat c)
        {
            var r = new CCRoutine();
            Seg g = _s[Random.Range(0, _s.Count)];
            r.Go(g.A + Perp(g) * 1.3f, "проверяет опоры");
            r.Act(CCCrewActivity.Hammer, CCTool.Hammer, 1.5f, g.A, "подбивает клин");
            return r;
        }

        private CCRoutine Fitter(CCCrewCat c)
        {
            var r = new CCRoutine();
            if (_st == St.Test && _leak >= 0)
            {
                Seg g = _s[_leak];
                r.Go(g.A - Perp(g) * 0.7f, "бежит к течи");
                r.Act(CCCrewActivity.Wrench, CCTool.Wrench, 3f, g.A + Up, "подтягивает муфту");
                r.Act(CCCrewActivity.Weld, CCTool.Welder, 2f, g.A + Up, "подваривает");
                r.Do(() => { _leak = -1; Progress(); });
                return r;
            }
            if (_st == St.Build && _fit < 0)
            {
                for (int k = 0; k < _s.Count; k++)
                {
                    Seg g = _s[k];
                    if (g.Pipe < 0 || g.S < 2 || g.S >= 4) continue;
                    _fit = k;
                    r.Go(g.B - Perp(g) * 0.7f + Flat(g.A - g.B).normalized * 0.6f, "к трубе " + (k + 1));
                    if (g.S == 2)
                    {
                        r.Act(CCCrewActivity.Pull, CCTool.None, 1.4f, g.B + Up, "раздвигает трубу");
                        r.Do(() => PropB(g.Pipe, 0.5f));
                        r.Act(CCCrewActivity.Pull, CCTool.None, 1.4f, g.B + Up, "дотягивает до соседней");
                        r.Do(() => { PropB(g.Pipe, 1f); g.S = 3; });
                    }
                    r.Act(CCCrewActivity.Wrench, CCTool.Wrench, 2.2f, g.A + Up, "затягивает муфту");
                    r.Act(CCCrewActivity.Weld, CCTool.Welder, 2f, g.B + Up, "подваривает стык");
                    r.Do(() => { if (g.Pipe >= 0) g.S = 4; _fit = -1; Progress(); });
                    return r;
                }
            }
            if (_st == St.Down && _fit < 0)
            {
                for (int k = _s.Count - 1; k >= 0; k--)
                {
                    Seg g = _s[k];
                    if (g.Pipe < 0 || g.S < 3) continue;
                    _fit = k;
                    r.Go(g.B - Perp(g) * 0.7f, "к трубе " + (k + 1));
                    r.Act(CCCrewActivity.Wrench, CCTool.Wrench, 2f, g.A + Up, "откручивает муфту");
                    r.Act(CCCrewActivity.Pull, CCTool.None, 1.4f, g.B + Up, "задвигает трубу");
                    r.Do(() => { PropB(g.Pipe, 0f); g.S = 2; _fit = -1; Progress(); });
                    return r;
                }
            }
            if (_st == St.Hold)
            {
                Seg g = _s[Random.Range(0, _s.Count)];
                r.Go(g.B + Perp(g) * 1.1f, "вдоль трассы");
                r.Act(CCCrewActivity.Wrench, CCTool.Wrench, 2f, g.B + Up, "подтягивает на всякий случай");
                return r;
            }
            return Rest(4);
        }

        protected override void OnReset()
        {
            _carry = -1; _fit = -1;
            if (_st == St.Test) _leak = -1;
            foreach (Seg g in _s)
            {
                if (g.Pipe >= 0 && g.S < 2) g.S = 2;
                if (g.Pipe < 0) g.S = 0;
            }
        }
    }
}
