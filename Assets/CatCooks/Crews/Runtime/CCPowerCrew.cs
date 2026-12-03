using System.Collections.Generic;
using UnityEngine;

namespace CatCooks.Crews
{
    /// <summary>
    /// v150. ЭЛЕКТРИКИ (5 котов). Точки бригады — где стоят столбы (по порядку, от трансформатора).
    ///  1) землекоп роет ямы; двое носят столб со штабеля НА ПЛЕЧАХ (вдвоём), кладут у ямы и поднимают; землекоп засыпает и трамбует,
    ///     верхолаз проверяет отвес, бригадир сверяет с чертежом;
    ///  2) провода: землекоп берёт конец с катушки (катушка крутится) и тянет к столбу, подаёт верхолазу — тот лезет на столб и крепит на изолятор;
    ///  3) бригадир подключает линию к трансформатору и включает рубильник — горят фонари на столбах и прожекторы;
    ///  4) через LitSeconds «плановое отключение»: выключают, снимают провода, опускают столбы и уносят на штабель — и всё сначала.
    /// Трансформатор, катушка, прожекторы, столбы — модели проекта (Power_*), если меню их нашло, иначе из блоков.
    /// </summary>
    public sealed class CCPowerCrew : CCCrewTeam
    {
        [Header("Электрики")]
        [Tooltip("Трансформатор (локально)")] public Vector3 TransformerAt = new Vector3(-4f, 0f, -3f);
        [Tooltip("Катушка провода")] public Vector3 SpoolAt = new Vector3(-2.5f, 0f, -5.5f);
        [Tooltip("Штабель столбов")] public Vector3 PolesAt = new Vector3(-7f, 0f, -5f);
        [Tooltip("Место отдыха")] public Vector3 RestAt = new Vector3(-6f, 0f, 0f);
        [Tooltip("Высота крепления провода на столбе, м")] [Min(3f)] public float WireHeight = 5.7f;
        [Tooltip("Сколько секунд линия горит до планового отключения")] [Min(5f)] public float LitSeconds = 35f;

        private enum St : byte { Build, Wire, Power, Lit, Down }

        private sealed class Post
        {
            public Vector3 Base, Lie;
            public int Hole = -1, Pole = -1, Wire = -1;
            public bool Dug;
            public byte S;                                                    // 0 — нет, 1 — лежит, 2 — стоит, 3 — с проводом
        }

        private readonly List<Post> _p = new List<Post>();
        private St _st = St.Build;
        private int _trafo = -1, _spool = -1, _stack = -1, _stackN, _carryK = -1, _lowerK = -1, _pullS = -1;
        private readonly List<int> _lamps = new List<int>();
        private float _litUntil;
        private bool _on;

        private Vector3 Climb(Post p) => p.Base - p.Lie * 0.45f;
        private Vector3 Top(Post p) => p.Base + Vector3.up * WireHeight;
        private Vector3 Anchor(int s) => s < 0 ? GetProp(_trafo).P + Vector3.up * 1.85f : Top(_p[s]);
        private Vector3 Side(Post p) => p.Base + Vector3.Cross(Vector3.up, p.Lie) * 0.9f;
        private Vector3 RestPoint(int i) => Around(W(RestAt), i, 1.4f);
        protected override Vector3 Home(int i) => RestPoint(i);
        protected override float StallSeconds => 240f;

        protected override void OnBegin()
        {
            float yaw = transform.eulerAngles.y;
            if (Points.Count == 0) Points.Add(Vector3.zero);
            _p.Clear();
            for (int k = 0; k < Points.Count; k++)
            {
                Vector3 b = Ground(WP(k));
                Vector3 line = k + 1 < Points.Count ? WP(k + 1) - WP(k) : k > 0 ? WP(k) - WP(k - 1) : transform.forward;
                line = Flat(line);
                if (line.sqrMagnitude < 0.01f) line = transform.forward;
                Vector3 lie = Vector3.Cross(Vector3.up, line.normalized);                    // столб лежит поперёк линии
                _p.Add(new Post { Base = b, Lie = lie });
            }
            _trafo = AddProp(CCTeamProp.Transformer, Ground(W(TransformerAt)), yaw, 0f);
            _spool = AddProp(CCTeamProp.Spool, Ground(W(SpoolAt)), yaw + 90f, 1f, 0f);
            _stackN = _p.Count;
            _stack = AddProp(CCTeamProp.Stack, Ground(W(PolesAt)), yaw, _stackN, 3f);
            _lamps.Clear();
            Vector3 t = GetProp(_trafo).P;
            _lamps.Add(AddProp(CCTeamProp.Lamp, Ground(t + transform.right * 2.5f), yaw + 180f, 0f));
            _lamps.Add(AddProp(CCTeamProp.Lamp, Ground(t - transform.right * 2.5f + transform.forward * 1.5f), yaw + 200f, 0f));
            _st = St.Build;
        }

        public override bool TryFocus(out Vector3 p)
        {
            p = W(Vector3.zero);
            foreach (Post q in _p) if (q.S < 2 || (_st == St.Wire && q.S == 2)) { p = q.Base; return true; }
            p = GetProp(_trafo).P;
            return true;
        }

        protected override void TeamTick(float now)
        {
            if (_p.Count == 0) return;
            switch (_st)
            {
                case St.Build:
                {
                    bool all = _carryK < 0;
                    foreach (Post q in _p) if (q.S < 2 || q.Hole >= 0) all = false;
                    if (all) { _st = St.Wire; _pullS = -1; Say("столбы стоят — тянут провода"); Progress(); }
                    break;
                }
                case St.Wire:
                {
                    bool all = true;
                    foreach (Post q in _p) if (q.S != 3) all = false;
                    if (all) { _st = St.Power; Say("провода натянуты — подключают трансформатор"); Progress(); }
                    break;
                }
                case St.Lit:
                    if (now >= _litUntil) { _st = St.Down; Say("плановое отключение — разбирают линию"); Progress(); }
                    break;
                case St.Down:
                {
                    bool all = _carryK < 0 && _lowerK < 0 && !_on;
                    foreach (Post q in _p) if (q.Pole >= 0 || q.Wire >= 0) all = false;
                    if (all)
                    {
                        foreach (Post q in _p) { q.S = 0; q.Dug = false; }
                        _st = St.Build;
                        PropA(_spool, 1f);
                        Say("линию разобрали — строят заново");
                        Progress();
                    }
                    break;
                }
            }
            if (!PhaseDue(now)) return;
            int up = 0, wired = 0;
            foreach (Post q in _p) { if (q.S >= 2) up++; if (q.Wire >= 0 && GetProp(q.Wire).Cat < 0) wired++; }
            string st = _st == St.Build ? "ставят столбы" : _st == St.Wire ? "тянут провода" : _st == St.Power ? "подключают" :
                        _st == St.Lit ? $"свет горит ещё {Mathf.Max(0f, _litUntil - now):0} с" : "разбирают";
            Phase($"{st} · столбов {up}/{_p.Count} · проводов {wired}/{_p.Count} · на штабеле {_stackN}" + (_on ? " · ⚡ ВКЛ" : ""));
        }

        protected override CCRoutine NextFor(int i, CCCrewCat c, float now)
        {
            switch (i)
            {
                case 0: return Chief(c, now);
                case 1: return Carrier(c);
                case 2: return Helper(c);
                case 3: return Digger(c);
                case 4: return Climber(c);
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

        private Post Pending()
        {
            foreach (Post q in _p) if (q.S < 2) return q;
            return null;
        }

        private CCRoutine Chief(CCCrewCat c, float now)
        {
            var r = new CCRoutine();
            Vector3 tf = GetProp(_trafo).P;
            Vector3 front = tf + transform.forward * 1.2f;
            switch (_st)
            {
                case St.Power:
                    r.Go(front, "к трансформатору");
                    r.Act(CCCrewActivity.Wrench, CCTool.Wrench, 3f, tf, "подключает линию к трансформатору");
                    r.Act(CCCrewActivity.Pull, CCTool.None, 1.5f, tf, "включает рубильник");
                    r.Do(() =>
                    {
                        if (_st != St.Power) return;
                        _on = true;
                        PropA(_trafo, 1f);
                        foreach (Post q in _p) if (q.Pole >= 0) PropB(q.Pole, 2f);
                        foreach (int l in _lamps) PropA(l, 1f);
                        _st = St.Lit; _litUntil = Time.time + LitSeconds;
                        Say("⚡ линия под напряжением — свет горит");
                        Progress();
                    });
                    r.Act(CCCrewActivity.Cheer, CCTool.None, 2f, tf, "радуется: горит!");
                    return r;
                case St.Down:
                    if (_on)
                    {
                        r.Go(front, "к трансформатору");
                        r.Act(CCCrewActivity.Pull, CCTool.None, 1.5f, tf, "выключает рубильник");
                        r.Do(() =>
                        {
                            _on = false;
                            PropA(_trafo, 0f);
                            foreach (Post q in _p) if (q.Pole >= 0) PropB(q.Pole, 1f);
                            foreach (int l in _lamps) PropA(l, 0f);
                            Progress();
                        });
                        r.Act(CCCrewActivity.Signal, CCTool.None, 1.5f, _p[0].Base, "кричит: «снято напряжение!»");
                        return r;
                    }
                    break;
                case St.Lit:
                    r.Go(Around(tf, 2, 2.2f), "любуется линией");
                    r.Act(CCCrewActivity.Plan, CCTool.None, 4f, _p[_p.Count - 1].Base, "сверяет линию с чертежом");
                    r.Act(CCCrewActivity.Point, CCTool.None, 2f, Top(_p[Random.Range(0, _p.Count)]), "показывает на фонарь");
                    return r;
            }
            Post p = Pending();
            if (p == null) p = _p[Random.Range(0, _p.Count)];
            r.Go(p.Base - p.Lie * 2.2f + Vector3.Cross(Vector3.up, p.Lie) * 1.5f, "к столбу");
            r.Act(CCCrewActivity.Plan, CCTool.None, 2.5f, p.Base, "сверяет с чертежом");
            r.Act(CCCrewActivity.Point, CCTool.None, 1.5f, p.Base + Vector3.up * 2f, "показывает: «ровнее!»");
            return r;
        }

        private CCRoutine Carrier(CCCrewCat c)
        {
            var r = new CCRoutine();
            CCCrewCat help = Cat(2);
            Vector3 stack = GetProp(_stack).P;
            if (_st == St.Build && _carryK < 0)
            {
                int k = -1;
                for (int j = 0; j < _p.Count; j++) if (_p[j].Dug && _p[j].Pole < 0 && _p[j].S == 0) { k = j; break; }
                if (k >= 0 && _stackN > 0)
                {
                    Post p = _p[k];
                    _carryK = k;
                    Vector3 l1 = p.Base + p.Lie * 1.6f + Vector3.Cross(Vector3.up, p.Lie) * 0.7f;
                    r.Go(stack + p.Lie * 0.5f, "к штабелю столбов");
                    r.Wait(() => help == null || Vector3.Distance(help.Position, c.Position) < 3f, 15f, CCCrewActivity.WaitPartner, stack, "ждёт напарника");
                    r.Act(CCCrewActivity.PickUp, CCTool.None, 1f, stack, "поднимает столб на плечо");
                    r.Do(() => { _stackN = Mathf.Max(0, _stackN - 1); PropA(_stack, _stackN); PairUp(c, help, CCCargo.Pole); });
                    r.Go(p.Base + p.Lie * 0.8f, "несут столб вдвоём", CCCrewActivity.CarryPair);
                    r.Act(CCCrewActivity.PutDown, CCTool.None, 1f, p.Base, "кладут столб у ямы");
                    r.Do(() => { PairDown(c, help); p.Pole = AddProp(CCTeamProp.Pole, p.Base, YawOf(p.Lie), 0f, 1f); p.S = 1; });
                    r.Go(l1, "под столб");
                    r.Act(CCCrewActivity.HoldUp, CCTool.None, 1.4f, p.Base + p.Lie * 3f, "поднимают столб: раз…");
                    r.Do(() => PropA(p.Pole, 0.35f));
                    r.Act(CCCrewActivity.Push, CCTool.None, 1.4f, p.Base + Vector3.up * 3f, "два…");
                    r.Do(() => PropA(p.Pole, 0.7f));
                    r.Act(CCCrewActivity.Push, CCTool.None, 1.4f, p.Base + Vector3.up * 3f, "взяли!");
                    r.Do(() => { PropA(p.Pole, 1f); p.S = 2; _carryK = -1; Progress(); });
                    return r;
                }
            }
            if (_st == St.Down && _carryK < 0 && _lowerK < 0)
            {
                bool wires = false;
                foreach (Post q in _p) if (q.Wire >= 0) wires = true;
                int k = -1;
                if (!wires) for (int j = _p.Count - 1; j >= 0; j--) if (_p[j].Pole >= 0) { k = j; break; }
                if (k >= 0)
                {
                    Post p = _p[k];
                    _lowerK = k;
                    Vector3 l1 = p.Base + p.Lie * 1.6f + Vector3.Cross(Vector3.up, p.Lie) * 0.7f;
                    r.Go(l1, "к столбу");
                    r.Act(CCCrewActivity.HoldUp, CCTool.None, 1.5f, p.Base + Vector3.up * 3f, "придерживает столб");
                    r.Do(() => PropA(p.Pole, 0.6f));
                    r.Act(CCCrewActivity.HoldUp, CCTool.None, 1.5f, p.Base + p.Lie * 3f, "опускают потихоньку…");
                    r.Do(() => PropA(p.Pole, 0.25f));
                    r.Act(CCCrewActivity.Push, CCTool.None, 1f, p.Base + p.Lie * 3f, "положили");
                    r.Do(() => { PropA(p.Pole, 0f); p.S = 1; _lowerK = -1; _carryK = k; });
                    r.Go(p.Base + p.Lie * 0.8f, "к комлю столба");
                    r.Wait(() => help == null || Vector3.Distance(help.Position, c.Position) < 5.5f, 15f, CCCrewActivity.WaitPartner, p.Base, "ждёт напарника");
                    r.Act(CCCrewActivity.PickUp, CCTool.None, 1f, p.Base, "поднимают столб на плечи");
                    r.Do(() => { RemoveProp(p.Pole); p.Pole = -1; p.S = 0; PairUp(c, help, CCCargo.Pole); });
                    r.Go(stack + p.Lie * 0.5f, "несут столб на штабель", CCCrewActivity.CarryPair);
                    r.Act(CCCrewActivity.PutDown, CCTool.None, 1f, stack, "кладут на штабель");
                    r.Do(() => { PairDown(c, help); _stackN++; PropA(_stack, _stackN); _carryK = -1; Progress(); });
                    return r;
                }
            }
            if (_st == St.Wire)
            {
                Vector3 sp = GetProp(_spool).P;
                r.Go(sp + transform.right * 1.1f, "к катушке");
                r.Wait(() => _pullS >= 0, 6f, CCCrewActivity.Idle, sp, "ждёт команды");
                r.Do(() => PropB(_spool, 1f));
                r.Act(CCCrewActivity.Pull, CCTool.None, 3f, sp, "отматывает провод с катушки");
                r.Do(() => PropB(_spool, 0f));
                return r;
            }
            return _st == St.Lit || _st == St.Power ? Cheer(1) : Rest(1);
        }

        private CCRoutine Cheer(int i)
        {
            var r = new CCRoutine();
            r.Go(Around(GetProp(_trafo).P, i + 3, 3f), "смотрит на свет");
            r.Act(i % 2 == 0 ? CCCrewActivity.Cheer : CCCrewActivity.Talk, CCTool.None, 3f, Top(_p[Mathf.Min(i, _p.Count - 1)]), "любуется: горит!");
            r.Act(CCCrewActivity.Smoke, CCTool.None, 3f, W(Vector3.zero), "перекур");
            return r;
        }

        private CCRoutine Helper(CCCrewCat c)
        {
            var r = new CCRoutine();
            CCCrewCat lead = Cat(1);
            if (_carryK >= 0 && lead != null && (_st == St.Build || _st == St.Down))
            {
                Post p = _p[_carryK];
                Vector3 meet = _st == St.Build ? GetProp(_stack).P - p.Lie * 1.5f : p.Base + p.Lie * 4.5f;
                if (!c.Following)
                {
                    r.Go(meet, "к напарнику");
                    r.Wait(() => c.Following || _carryK < 0, 20f, CCCrewActivity.WaitPartner, lead.Position, "ждёт, когда возьмут столб");
                }
                r.Wait(() => !c.Following, 60f, CCCrewActivity.CarryPair, lead.Position, "несёт столб вдвоём");
                if (_st == St.Build)
                {
                    r.Go(p.Base + p.Lie * 1.6f - Vector3.Cross(Vector3.up, p.Lie) * 0.7f, "под столб");
                    r.Act(CCCrewActivity.Push, CCTool.None, 4f, p.Base + Vector3.up * 3f, "толкает столб вверх");
                }
                return r;
            }
            if (_lowerK >= 0)
            {
                Post p = _p[_lowerK];
                r.Go(p.Base + p.Lie * 1.6f - Vector3.Cross(Vector3.up, p.Lie) * 0.7f, "к столбу");
                r.Act(CCCrewActivity.HoldUp, CCTool.None, 4f, p.Base + Vector3.up * 3f, "страхует столб");
                return r;
            }
            if (_st == St.Build)
            {
                Post p = Pending();
                if (p != null)
                {
                    r.Go(Side(p) + p.Lie * 1.5f, "к яме");
                    r.Act(CCCrewActivity.Inspect, CCTool.None, 2f, p.Base, "смотрит, глубоко ли");
                    return r;
                }
            }
            if (_st == St.Wire)
            {
                Post p = _p[Mathf.Clamp(_pullS, 0, _p.Count - 1)];
                r.Go(p.Base - p.Lie * 2.5f, "к линии");
                r.Act(CCCrewActivity.Point, CCTool.None, 2f, Top(p), "следит за проводом: «не провисает?»");
                return r;
            }
            return _st == St.Lit || _st == St.Power ? Cheer(2) : Rest(2);
        }

        private CCRoutine Digger(CCCrewCat c)
        {
            var r = new CCRoutine();
            if (_st == St.Build)
            {
                // засыпать ямы под стоящими столбами
                foreach (Post q in _p)
                {
                    if (q.S != 2 || q.Hole < 0) continue;
                    Post p = q;
                    r.Go(Side(p), "к столбу");
                    r.Act(CCCrewActivity.Shovel, CCTool.Shovel, 2.5f, p.Base, "засыпает яму");
                    r.Act(CCCrewActivity.Sledge, CCTool.Sledge, 2f, p.Base, "трамбует");
                    r.Do(() => { RemoveProp(p.Hole); p.Hole = -1; Progress(); });
                    return r;
                }
                // вырыть следующую
                foreach (Post q in _p)
                {
                    if (q.Dug || q.S != 0) continue;
                    Post p = q;
                    r.Go(Side(p), "к месту столба");
                    r.Do(() => { if (p.Hole < 0) p.Hole = AddProp(CCTeamProp.Hole, p.Base, 0f, 0.3f); });
                    r.Act(CCCrewActivity.Shovel, CCTool.Shovel, 3f, p.Base, "копает яму");
                    r.Do(() => PropA(p.Hole, 0.7f));
                    r.Act(CCCrewActivity.Shovel, CCTool.Shovel, 3f, p.Base, "копает глубже");
                    r.Do(() => { PropA(p.Hole, 1f); p.Dug = true; Progress(); });
                    return r;
                }
            }
            if (_st == St.Wire && _pullS < 0)
            {
                for (int s = 0; s < _p.Count; s++)
                {
                    Post p = _p[s];
                    if (p.Wire >= 0 || p.S != 2) continue;
                    int ss = s;
                    _pullS = s;
                    Vector3 sp = GetProp(_spool).P;
                    CCCrewCat climber = Cat(4);
                    r.Go(sp - transform.right * 1.1f, "к катушке");
                    r.Act(CCCrewActivity.PickUp, CCTool.None, 1f, sp, "берёт конец провода");
                    r.Do(() => { p.Wire = AddProp(CCTeamProp.Wire, Anchor(ss - 1), 0f, 0.5f); PropCat(p.Wire, 3); PropB(_spool, 1f); });
                    r.Go(Climb(p) - p.Lie * 0.9f, "тянет провод к столбу " + (ss + 1), CCCrewActivity.Pull);
                    r.Do(() => PropB(_spool, 0f));
                    r.Wait(() => climber == null || Vector3.Distance(Flat(climber.Position), Flat(Climb(p))) < 1.4f, 25f, CCCrewActivity.WaitPartner, Climb(p), "ждёт верхолаза");
                    r.Act(CCCrewActivity.Signal, CCTool.None, 1f, Top(p), "подаёт провод наверх");
                    r.Do(() => { PropCat(p.Wire, 4); _pullS = -1; Progress(); });
                    return r;
                }
            }
            if (_st == St.Down)
            {
                Vector3 sp = GetProp(_spool).P;
                r.Go(sp - transform.right * 1.1f, "к катушке");
                r.Do(() => PropB(_spool, 1f));
                r.Act(CCCrewActivity.Pull, CCTool.None, 3f, sp, "сматывает провод на катушку");
                r.Do(() => PropB(_spool, 0f));
                return r;
            }
            return _st == St.Lit || _st == St.Power ? Cheer(3) : Rest(3);
        }

        private CCRoutine Climber(CCCrewCat c)
        {
            var r = new CCRoutine();
            if (_st == St.Wire)
            {
                for (int s = 0; s < _p.Count; s++)
                {
                    Post p = _p[s];
                    if (p.Wire < 0 || p.S != 2) continue;
                    int ss = s;
                    r.Go(Climb(p), "к столбу " + (ss + 1));
                    r.Wait(() => GetProp(p.Wire).Cat == 4, 30f, CCCrewActivity.WaitPartner, Top(p), "ждёт провод");
                    r.Act(CCCrewActivity.Inspect, CCTool.None, 0.8f, Top(p), "надевает когти");
                    r.Climb(Climb(p) + Vector3.up * (WireHeight - 1.1f), Climb(p), "лезет на столб");
                    r.Act(CCCrewActivity.Wrench, CCTool.Wrench, 2.5f, Top(p), "крепит провод на изоляторе");
                    r.Do(() =>
                    {
                        PropCat(p.Wire, -1); PropQ(p.Wire, Anchor(ss)); PropA(p.Wire, 0.35f); p.S = 3;
                        PropA(_spool, Mathf.Max(0.15f, GetProp(_spool).A - 1f / Mathf.Max(1, _p.Count)));
                        Progress();
                    });
                    r.Act(CCCrewActivity.Signal, CCTool.None, 1f, Anchor(ss - 1), "машет: «готово!»");
                    return r;
                }
            }
            if (_st == St.Down && !_on)
            {
                for (int s = _p.Count - 1; s >= 0; s--)
                {
                    Post p = _p[s];
                    if (p.Wire < 0) continue;
                    int ss = s;
                    r.Go(Climb(p), "к столбу " + (ss + 1));
                    r.Climb(Climb(p) + Vector3.up * (WireHeight - 1.1f), Climb(p), "лезет на столб");
                    r.Act(CCCrewActivity.Wrench, CCTool.Wrench, 2.5f, Top(p), "снимает провод с изолятора");
                    r.Do(() => { RemoveProp(p.Wire); p.Wire = -1; p.S = 2; PropA(_spool, Mathf.Min(1f, GetProp(_spool).A + 1f / Mathf.Max(1, _p.Count))); Progress(); });
                    return r;
                }
            }
            if (_st == St.Build)
            {
                foreach (Post q in _p)
                {
                    if (q.S != 2) continue;
                    r.Go(q.Base - q.Lie * 1.8f, "к столбу");
                    r.Act(CCCrewActivity.Measure, CCTool.Tape, 2f, q.Base + Vector3.up * 3f, "проверяет отвес");
                    return r;
                }
            }
            return _st == St.Lit || _st == St.Power ? Cheer(4) : Rest(4);
        }

        protected override void OnReset()
        {
            _carryK = -1; _lowerK = -1; _pullS = -1;
            PropB(_spool, 0f);
            int placed = 0;
            foreach (Post q in _p)
            {
                if (q.Pole >= 0)
                {
                    placed++;
                    if (q.S == 1) { PropA(q.Pole, 1f); q.S = 2; }                               // лежал — считать поднятым
                }
                if (q.Wire >= 0 && GetProp(q.Wire).Cat >= 0)                                    // провод «в лапах» — убрать
                { RemoveProp(q.Wire); q.Wire = -1; if (q.S == 3) q.S = 2; }
            }
            _stackN = Mathf.Max(0, _p.Count - placed);
            PropA(_stack, _stackN);
        }
    }
}
