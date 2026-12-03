using System.Collections.Generic;
using UnityEngine;

namespace CatCooks.Crews
{
    /// <summary>
    /// v150. НАЧАЛЬСТВО (2–3 кота). Ходят группой: главный с чертежом в лапах впереди, остальные — следом.
    /// Подходят к тому, что сейчас делают (монтаж на крыше, другие бригады, точки бригады), смотрят в чертёж, тычут пальцем,
    /// инженер меряет, третий спорит; иногда — совещание у стола с чертежами или перекур. Никому не мешают (уступают всем).
    /// </summary>
    public sealed class CCInspectorCrew : CCCrewTeam
    {
        [Header("Начальство")]
        [Tooltip("Стол с чертежами (локально)")] public Vector3 TableAt = new Vector3(-3f, 0f, -3f);
        [Tooltip("Как далеко от места стоят, м")] [Min(1.5f)] public float Distance = 2.6f;
        [Tooltip("Ходить и к другим бригадам (если они на том же навмеше)")] public bool VisitTeams = true;
        [Tooltip("Ходить к деталям дома, которые сейчас монтируют / строят")] public bool VisitHouse = true;

        private enum G : byte { Pick, Walk, Look, Meet }
        private G _g = G.Pick;
        private Vector3 _focus, _stand;
        private string _what = "";
        private int _table = -1, _visits;
        private float _stageUntil;
        private readonly List<Vector3> _seen = new List<Vector3>();

        protected override int RankOf(int i) => 2;                                           // начальству не уступают — оно уступает
        protected override Vector3 Home(int i) => Around(W(TableAt) - transform.forward * 1.6f, i, 1.2f);

        protected override void OnBegin()
        {
            _table = AddProp(CCTeamProp.Table, Ground(W(TableAt)), transform.eulerAngles.y, 0f);
            CCCrewCat boss = Cat(0);
            if (boss != null) boss.ServerSetCargo(CCCargo.Blueprint, false);
            _g = G.Pick;
        }

        public override bool TryFocus(out Vector3 p) { p = _focus; return false; }

        /// <summary>Куда пойти: работа дома, другие бригады, свои точки — чтобы не ходить в одно место подряд.</summary>
        private bool Choose(out Vector3 focus, out string what)
        {
            var cand = new List<KeyValuePair<Vector3, string>>();
            if (VisitHouse && Site != null && Site.IsServerInitialized)
            {
                int n = 0;
                for (int i = 0; i < Site.Pieces.Count && n < 12; i++)
                {
                    CCHouseBuild.Piece p = Site.Pieces[i];
                    if (!Site.Claimed(i)) continue;
                    Vector3 c = p.Bounds.center;
                    if (OnRoof && Mathf.Abs(c.y - FloorY) > 4f) continue;
                    cand.Add(new KeyValuePair<Vector3, string>(new Vector3(c.x, FloorY, c.z), "смотрят монтаж: " + p.Label));
                    n++;
                }
            }
            if (VisitTeams)
                foreach (CCCrewTeam t in All)
                {
                    if (t == null || t == this || !t.IsServerInitialized || t.OnRoof != OnRoof) continue;
                    if (t.TryFocus(out Vector3 f)) cand.Add(new KeyValuePair<Vector3, string>(f, "проверяют бригаду «" + t.TeamName + "»"));
                }
            for (int i = 0; i < Points.Count; i++) cand.Add(new KeyValuePair<Vector3, string>(WP(i), "обход: точка " + (i + 1)));
            foreach (CCWorkCrane cr in CCWorkCrane.All)
                if (cr != null && !OnRoof) cand.Add(new KeyValuePair<Vector3, string>(cr.transform.position, "смотрят на кран «" + cr.name + "»"));
            // перемешать и взять первый достижимый, не из недавних
            for (int i = cand.Count - 1; i > 0; i--) { int j = Random.Range(0, i + 1); var t = cand[i]; cand[i] = cand[j]; cand[j] = t; }
            foreach (var kv in cand)
            {
                bool recent = false;
                foreach (Vector3 s in _seen) if (Flat(s - kv.Key).sqrMagnitude < 9f) recent = true;
                if (recent && cand.Count > 2) continue;
                Vector3 dir = Flat(kv.Key - W(TableAt));
                dir = dir.sqrMagnitude > 0.01f ? dir.normalized : transform.forward;
                for (int k = 0; k < 6; k++)
                {
                    Vector3 tryAt = kv.Key - Quaternion.Euler(0f, k * 60f, 0f) * dir * Distance;
                    if (!FreeSpot(tryAt, Cat(0), 1.2f, out Vector3 st)) continue;
                    focus = kv.Key; what = kv.Value; _stand = st;
                    return true;
                }
            }
            focus = W(Vector3.zero); what = "";
            return false;
        }

        protected override void TeamTick(float now)
        {
            if (_g == G.Pick)
            {
                float roll = Random.value;
                if (_visits > 0 && roll < 0.18f) { _g = G.Meet; _what = "совещание у стола"; _focus = GetProp(_table).P; _stageUntil = now + Sec(14f); }
                else if (Choose(out Vector3 f, out string what)) { _g = G.Walk; _focus = f; _what = what; }
                else { _g = G.Meet; _what = "совещание у стола"; _focus = GetProp(_table).P; _stageUntil = now + Sec(14f); }
                _visits++;
                _seen.Add(_focus); if (_seen.Count > 4) _seen.RemoveAt(0);
                Progress();
            }
            if (_g == G.Meet && now >= _stageUntil) { _g = G.Pick; }
            if (PhaseDue(now)) Phase((_g == G.Walk ? "идут: " : _g == G.Look ? "на месте: " : "") + _what);
        }

        protected override CCRoutine NextFor(int i, CCCrewCat c, float now)
        {
            var r = new CCRoutine();
            CCCrewCat lead = Cat(0);
            if (i == 0 && c.Cargo != CCCargo.Blueprint) c.ServerSetCargo(CCCargo.Blueprint, false);
            if (_g == G.Meet)
            {
                Vector3 t = GetProp(_table).P;
                r.Go(Around(t, i, 1.3f, transform.eulerAngles.y * Mathf.Deg2Rad), "к столу с чертежами");
                r.Act(CCCrewActivity.Plan, CCTool.None, 3f, t, "склонился над чертежами");
                r.Act(i == 1 ? CCCrewActivity.Point : CCCrewActivity.Talk, CCTool.None, 2.5f, t, i == 1 ? "тычет в чертёж" : "спорит");
                r.Act(i == 2 ? CCCrewActivity.Smoke : CCCrewActivity.Plan, CCTool.None, 3f, t, i == 2 ? "курит, слушает" : "думает");
                return r;
            }
            if (_g == G.Walk)
            {
                if (i == 0)
                {
                    r.Go(_stand, "ведёт обход с чертежом");
                    r.Do(() => { if (_g == G.Walk) { _g = G.Look; Progress(); } });
                    return r;
                }
                // остальные — следом, чуть позади (по навмешу, не вплотную)
                if (lead == null) return Idle(i);
                Vector3 back = Flat(-lead.transform.forward);
                if (back.sqrMagnitude < 0.01f) back = -transform.forward;
                Vector3 side = Vector3.Cross(Vector3.up, back.normalized) * (i == 1 ? 1f : -1f);
                Vector3 follow = lead.Position + back.normalized * 1.7f + side * 1.1f;
                if (Flat(c.Position - follow).sqrMagnitude > 2.25f) r.Go(follow, "идёт за начальником", CCCrewActivity.Walk, 1.2f);
                r.Wait(() => _g != G.Walk || lead == null || Flat(c.Position - (lead.Position + back.normalized * 1.7f)).sqrMagnitude > 9f, 1.5f, CCCrewActivity.Idle, lead.Position, "идёт за начальником");
                return r;
            }
            if (_g == G.Look)
            {
                Vector3 f = _focus + Vector3.up * 1.2f;
                if (i == 0)
                {
                    r.Act(CCCrewActivity.Plan, CCTool.None, 3f, f, "сверяет с чертежом");
                    r.Act(CCCrewActivity.Point, CCTool.None, 2.5f, f, "тычет пальцем: «а это что?»");
                    r.Act(CCCrewActivity.Talk, CCTool.None, 2f, f, "обсуждает");
                    r.Act(CCCrewActivity.Plan, CCTool.None, 2f, f, "ещё раз в чертёж");
                    float roll = Random.value;
                    r.Act(roll < 0.4f ? CCCrewActivity.Cheer : roll < 0.75f ? CCCrewActivity.Lost : CCCrewActivity.Inspect, CCTool.None, 2f, f,
                          roll < 0.4f ? "доволен!" : roll < 0.75f ? "чешет затылок" : "присматривается");
                    r.Do(() => { if (_g == G.Look) { _g = G.Pick; Progress(); } });
                    return r;
                }
                Vector3 near = _focus + Flat(c.Position - _focus).normalized * (Distance * 0.7f) + Vector3.Cross(Vector3.up, Flat(c.Position - _focus).normalized) * (i == 1 ? 0.9f : -0.9f);
                r.Go(near, "подходит ближе", CCCrewActivity.Walk, 1.2f);
                if (i == 1)
                {
                    r.Act(CCCrewActivity.Measure, CCTool.Tape, 3f, f, "меряет рулеткой");
                    r.Act(CCCrewActivity.Talk, CCTool.None, 2f, f, "докладывает размеры");
                }
                else
                {
                    r.Act(CCCrewActivity.Point, CCTool.None, 2f, f, "тоже тычет пальцем");
                    r.Act(CCCrewActivity.Talk, CCTool.None, 3f, f, "спорит");
                }
                r.Wait(() => _g != G.Look, 8f, CCCrewActivity.Idle, f, "слушает начальника");
                return r;
            }
            return Idle(i);
        }

        private CCRoutine Idle(int i)
        {
            var r = new CCRoutine();
            r.Go(Home(i), "у вагончика");
            r.Act(CCCrewActivity.Talk, CCTool.None, 2f, W(TableAt), "обсуждает планы");
            return r;
        }

        protected override void OnReset()
        {
            _g = G.Pick;
            CCCrewCat boss = Cat(0);
            if (boss != null) boss.ServerSetCargo(CCCargo.Blueprint, false);
        }
    }
}
