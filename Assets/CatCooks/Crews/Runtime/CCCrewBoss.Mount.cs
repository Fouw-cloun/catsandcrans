using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace CatCooks.Crews
{
    /// <summary>
    /// v135. МОНТАЖ ПО ШАГАМ (бригады с ролями). Каждый кот бригады получает «сценарий» — очередь шагов:
    /// подойти к точке у стыка, сделать движение инструментом столько-то секунд, положить инструмент, взять аппарат…
    ///  • Монтажники А и Б (пока кран везёт): кладут инструмент у стыка, размечают рулеткой, обходят стык, проверяют опору,
    ///    встают на приём. Деталь опускается — принимают руками с двух сторон, стыкуют ломом.
    ///  • После отцепки каждый на своём конце: осаживает кувалдой, смотрит зазор, заходит с другой стороны стыка,
    ///    добивает, сверлит под болты, наживляет и затягивает ключом, проверяет.
    ///  • Сварщик: несёт аппарат к стыку А, ставит его, опускает маску, варит корень шва, переходит вдоль шва — второй проход,
    ///    зачищает болгаркой, проверяет, сматывает кабель — и то же у стыка Б.
    ///  • Высокие детали (балки над головой): держат оттяжки, сверяют отметку, проверяют снизу (без сварки).
    ///  • Стеклянная рама фасада: придерживают, сверлят под анкеры, затягивают, проходят шов герметиком.
    /// Деталь готова, когда закончили все трое.
    /// </summary>
    public sealed partial class CCCrewBoss
    {
        private struct RStep
        {
            public byte K;                                  // 0 — подойти, 1 — движение, 2 — положить инструмент, 3 — взять аппарат, 4 — шагнуть вплотную
            public Vector3 P, Face;
            public CCCrewActivity A;
            public CCTool T;
            public float Sec;
            public string Say;
        }

        private sealed class Routine
        {
            public readonly Queue<RStep> Q = new Queue<RStep>();
            public bool Has;
            public RStep Cur;
            public float Until;

            public Routine Go(Vector3 p, string say) { Q.Enqueue(new RStep { K = 0, P = p, Say = say }); return this; }
            public Routine Act(CCCrewActivity a, CCTool t, float sec, Vector3 face, string say)
            { Q.Enqueue(new RStep { K = 1, A = a, T = t, Sec = sec, Face = face, Say = say }); return this; }
            public Routine Put(Vector3 face, string say) { Q.Enqueue(new RStep { K = 2, Face = face, Say = say }); return this; }
            public Routine BoxUp(string say) { Q.Enqueue(new RStep { K = 3, Say = say }); return this; }
            /// <summary>v136: шагнуть вплотную к детали (с края навмеша), чтобы работать руками у самого стыка.</summary>
            public Routine Near(Vector3 p, string say) { Q.Enqueue(new RStep { K = 4, P = p, Say = say }); return this; }
            /// <summary>v138: по балке к точке (на высоте балки).</summary>
            public Routine Beam(Vector3 p, string say) { Q.Enqueue(new RStep { K = 5, P = p, Say = say }); return this; }
            /// <summary>v150: залезть на леса: от basePt вверх, шагнуть на top.</summary>
            public Routine Climb(Vector3 top, Vector3 basePt, string say) { Q.Enqueue(new RStep { K = 6, P = top, Face = basePt, Say = say }); return this; }
        }

        /// <summary>Шаг сценария. true — сценарий кончился (или кота/сценария нет).</summary>
        private static bool RunRoutine(CCCrewCat c, Routine rt, float floor, float now)
        {
            if (c == null || rt == null) return true;
            if (!rt.Has)
            {
                if (rt.Q.Count == 0) return true;
                rt.Cur = rt.Q.Dequeue(); rt.Has = true;
                RStep st = rt.Cur;
                if (!string.IsNullOrEmpty(st.Say)) c.Status = st.Say;
                switch (st.K)
                {
                    case 0:
                    {
                        // точка не на полу котов (над дырой, за краем) — шаг пропустить
                        if (!NavMesh.SamplePosition(st.P + Vector3.up * 0.1f, out NavMeshHit h, 0.6f, NavMesh.AllAreas) || Mathf.Abs(h.position.y - floor) > 0.6f)
                        { rt.Has = false; return false; }
                        Vector3 d = c.Position - h.position; d.y = 0f;
                        if (d.sqrMagnitude < 0.05f) { rt.Has = false; return false; }
                        if (CCCrewCat.AnyNear(h.position, 0.6f, c)) { rt.Has = false; return false; }   // v138: там стоит другой — шаг пропустить
                        c.GoTo(h.position);
                        c.ServerSetActivity(CCCrewActivity.Walk);
                        rt.Until = now + 20f;
                        break;
                    }
                    case 1:
                        if (st.T != CCTool.None) UseTool(c, st.T, floor);
                        c.FaceTo(st.Face);
                        c.ServerSetActivity(st.A);
                        rt.Until = now + st.Sec;
                        break;
                    case 4:
                    {
                        // вплотную — только на твёрдое (рядом с навмешем, не над дырой) и недалеко; иначе — обычный подход
                        Vector3 d = st.P - c.Position; d.y = 0f;
                        if (d.sqrMagnitude < 0.02f) { rt.Has = false; return false; }
                        if (!NearOk(st.P, floor)) { rt.Has = false; return false; }
                        if (CCCrewCat.AnyNear(new Vector3(st.P.x, floor, st.P.z), 0.6f, c)) { rt.Has = false; return false; }   // v138: точка занята — не лезть в другого
                        if (d.magnitude > 2.5f) { c.GoTo(st.P); rt.Cur = new RStep { K = 0, P = st.P, Say = st.Say }; rt.Until = now + 20f; c.ServerSetActivity(CCCrewActivity.Walk); break; }
                        c.ServerStepTo(new Vector3(st.P.x, floor, st.P.z));
                        c.ServerSetActivity(CCCrewActivity.Walk);
                        rt.Until = now + 6f;
                        break;
                    }
                    case 5:
                    {
                        Vector3 d = st.P - c.Position; d.y = 0f;
                        if (d.sqrMagnitude < 0.02f && Mathf.Abs(st.P.y - c.Position.y) < 0.1f) { rt.Has = false; return false; }
                        if (CCCrewCat.AnyNear(st.P, 0.6f, c)) { rt.Has = false; return false; }
                        c.ServerBeamTo(st.P);
                        rt.Until = now + 8f;
                        break;
                    }
                    case 6:
                        if (Mathf.Abs(st.P.y - c.Position.y) < 0.15f && (st.P - c.Position).sqrMagnitude < 0.05f) { rt.Has = false; return false; }
                        c.ServerClimbTo(st.P, st.Face);
                        c.ServerSetActivity(CCCrewActivity.Climb);
                        rt.Until = now + 12f;
                        break;
                    case 2:
                        UseTool(c, CCTool.None, floor);                                            // положить инструмент рядом на пол
                        c.FaceTo(st.Face);
                        c.ServerSetActivity(CCCrewActivity.ToolDown);
                        rt.Until = now + 0.8f;
                        break;
                    default:
                        c.ServerBoxUp();
                        c.ServerSetActivity(CCCrewActivity.BoxUp);
                        rt.Until = now + 0.8f;
                        break;
                }
                return false;
            }
            RStep cur = rt.Cur;
            if (cur.K == 0 || cur.K == 4 || cur.K == 5 || cur.K == 6)
            {
                if (c.Arrived || c.LostPath || now > rt.Until) rt.Has = false;
                return false;
            }
            if (cur.K == 1) { c.FaceTo(cur.Face); c.ServerSetActivity(cur.A); }                   // рефлекс мог перебить позу
            if (now >= rt.Until) rt.Has = false;
            return false;
        }

        // ───────── геометрия стыков ─────────

        /// <summary>Стыки пары: точка детали, ближайшая к месту каждого монтажника (на полу котов).</summary>
        private void EnsureJoints(Job j)
        {
            if (j.HasJ) return;
            j.HasJ = true;
            CCHouseBuild.Piece p = j.Site.Pieces[j.Piece];
            float fl = FloorY(j);
            j.WA = j.RL != null ? j.RL.Spot : j.Lead.Position;
            j.WB = j.RH != null ? j.RH.Spot : (j.Help != null ? j.Help.Position : j.WA);
            j.WA.y = fl; j.WB.y = fl;
            j.JA = Joint(p.Bounds, j.WA, fl);
            j.JB = Joint(p.Bounds, j.WB, fl);
            j.TA = Touch(j.JA, j.WA); j.TB = Touch(j.JB, j.WB);
            j.BeamA = j.BeamB = false;
            // v138: средняя балка в дыре пола котов — монтажники спускаются на боковые балки у её торцов
            if (p.Stage == CCPieceStage.Beams && p.Elem == 4 && AtCatLevel(j.Site, p))
            {
                float bt = p.Bounds.max.y + 0.02f;                                                // верх балок клетки (средняя — на их уровне)
                Vector3 dx = j.Site.SideDir(0), dz = j.Site.SideDir(2);
                float lx = Mathf.Abs(dx.x) * p.Bounds.size.x + Mathf.Abs(dx.z) * p.Bounds.size.z;
                float lz = Mathf.Abs(dz.x) * p.Bounds.size.x + Mathf.Abs(dz.z) * p.Bounds.size.z;
                bool alongX = lx >= lz;
                int s1 = alongX ? 0 : 2, s2 = alongX ? 1 : 3;
                Vector3 axis = j.Site.SideDir(s1), perp = j.Site.SideDir(alongX ? 2 : 0);
                float ext = Mathf.Max(lx, lz) * 0.5f;
                Vector3 e1 = AtY(p.Bounds.center + axis * ext, bt), e2 = AtY(p.Bounds.center - axis * ext, bt);
                bool aIs1 = (Flat(e1 - j.WA)) <= (Flat(e2 - j.WA));
                Vector3 ea = aIs1 ? e1 : e2, eb = aIs1 ? e2 : e1;
                int sa = aIs1 ? s1 : s2, sb = aIs1 ? s2 : s1;
                float pa = Vector3.Dot(j.WA - ea, perp) >= 0f ? 1f : -1f, pb = Vector3.Dot(j.WB - eb, perp) >= 0f ? 1f : -1f;
                if (j.Site.BeamStands(p.Cell, sa))
                {
                    j.BeamA = true; j.SA = ea + perp * pa * 0.7f - axis * (aIs1 ? 0.12f : -0.12f); j.SA2 = ea - perp * pa * 0.7f - axis * (aIs1 ? 0.12f : -0.12f);
                    j.JA = ea;
                }
                if (j.Site.BeamStands(p.Cell, sb))
                {
                    j.BeamB = true; j.SB = eb + perp * pb * 0.7f + axis * (aIs1 ? 0.12f : -0.12f); j.SB2 = eb - perp * pb * 0.7f + axis * (aIs1 ? 0.12f : -0.12f);
                    j.JB = eb;
                }
            }
        }

        private static Vector3 Joint(Bounds b, Vector3 w, float fl)
        {
            Vector3 q = b.ClosestPoint(new Vector3(w.x, b.center.y, w.z));
            return new Vector3(q.x, fl, q.z);
        }

        /// <summary>Точка «с другой стороны стыка»: от стыка в сторону кота, со сдвигом вбок (sign — в какую сторону).</summary>
        private static Vector3 Around(Vector3 J, Vector3 W, float sign, float back, float aside)
        {
            Vector3 v = W - J; v.y = 0f;
            if (v.sqrMagnitude < 0.01f) v = Vector3.forward;
            v.Normalize();
            Vector3 perp = Vector3.Cross(Vector3.up, v) * sign;
            Vector3 r = J + v * back + perp * aside;
            r.y = W.y;
            return r;
        }

        private static Vector3 FaceAt(Vector3 J, float y) => new Vector3(J.x, y, J.z);
        private static float Flat(Vector3 v) { v.y = 0f; return v.sqrMagnitude; }

        /// <summary>v136: точка у самого стыка: в 0.4 м от детали со стороны кота.</summary>
        private static Vector3 Touch(Vector3 J, Vector3 W, float gap = 0.4f)
        {
            Vector3 v = W - J; v.y = 0f;
            if (v.sqrMagnitude < gap * gap) return W;
            Vector3 r = J + v.normalized * gap;
            r.y = W.y;
            return r;
        }

        /// <summary>v136: сюда можно шагнуть: в пределах 0.6 м от навмеша пола котов (край плиты, не середина дыры).</summary>
        private static bool NearOk(Vector3 p, float floor) =>
            NavMesh.SamplePosition(new Vector3(p.x, floor + 0.1f, p.z), out NavMeshHit h, 0.6f, NavMesh.AllAreas) && Mathf.Abs(h.position.y - floor) < 0.5f;

        // ───────── сценарии ─────────

        /// <summary>Пока кран везёт деталь: подготовка места стыка.</summary>
        private static Routine PrepRoutine(Vector3 J, Vector3 W, bool second, float fl)
        {
            Vector3 F = FaceAt(J, fl + 0.3f);
            Vector3 W2 = Around(J, W, second ? -1f : 1f, 0.8f, 0.9f);
            var r = new Routine();
            if (!second)
            {
                r.Put(F, "кладёт инструмент у стыка");
                r.Act(CCCrewActivity.Measure, CCTool.Tape, 2.5f, F, "размечает стык рулеткой");
                r.Go(W2, "обходит стык");
                r.Act(CCCrewActivity.Kneel, CCTool.None, 2f, F, "проверяет опорную пластину");
                r.Act(CCCrewActivity.Measure, CCTool.Tape, 1.5f, F, "сверяет отметку");
                r.Go(W, "встаёт на приём детали");
            }
            else
            {
                r.Act(CCCrewActivity.Inspect, CCTool.None, 2f, F, "осматривает опору");
                r.Put(F, "кладёт инструмент у стыка");
                r.Go(W2, "заходит сбоку");
                r.Act(CCCrewActivity.Measure, CCTool.Tape, 2.5f, F, "меряет вылет");
                r.Act(CCCrewActivity.Kneel, CCTool.None, 1.5f, F, "чистит опору от мусора");
                r.Go(W, "встаёт на приём детали");
            }
            return r;
        }

        /// <summary>После отцепки: монтажник крепит свой конец.</summary>
        /// <summary>v138: монтажник на балке у торца средней балки: работает с балки, ходит по ней на другую сторону стыка.</summary>
        private static Routine BeamMountRoutine(Vector3 J, Vector3 S, Vector3 S2, bool second)
        {
            Vector3 F = J + Vector3.up * 0.15f;
            var r = new Routine();
            r.Beam(S, "стоит на балке у стыка");
            if (!second)
            {
                r.Act(CCCrewActivity.Sledge, CCTool.Sledge, 3f, F, "осаживает балку кувалдой");
                r.Act(CCCrewActivity.Kneel, CCTool.None, 1.4f, F, "присел на балке, смотрит зазор");
                r.Beam(S2, "переходит по балке на другую сторону стыка");
                r.Act(CCCrewActivity.Sledge, CCTool.Sledge, 2f, F, "добивает до упора");
                r.Act(CCCrewActivity.Drill, CCTool.Drill, 3f, F, "сверлит отверстие под болт");
                r.Act(CCCrewActivity.Bolt, CCTool.Wrench, 2.5f, F, "наживляет болты");
                r.Beam(S, "возвращается по балке");
                r.Act(CCCrewActivity.Drill, CCTool.Drill, 2.5f, F, "второе отверстие");
                r.Act(CCCrewActivity.Bolt, CCTool.Wrench, 3f, F, "затягивает болты ключом");
            }
            else
            {
                r.Act(CCCrewActivity.Dock, CCTool.Crowbar, 2f, F, "подводит ломом свой торец");
                r.Act(CCCrewActivity.Drill, CCTool.Drill, 3f, F, "сверлит отверстие под болт");
                r.Act(CCCrewActivity.Bolt, CCTool.Wrench, 2.5f, F, "наживляет болты");
                r.Beam(S2, "переходит по балке");
                r.Act(CCCrewActivity.Sledge, CCTool.Sledge, 2.5f, F, "подбивает кувалдой");
                r.Act(CCCrewActivity.Kneel, CCTool.None, 1.2f, F, "присел, смотрит зазор");
                r.Beam(S, "возвращается по балке");
                r.Act(CCCrewActivity.Bolt, CCTool.Wrench, 3f, F, "затягивает болты ключом");
            }
            r.Act(CCCrewActivity.Inspect, CCTool.None, 1.5f, F, "проверяет стык");
            return r;
        }

        private static Routine MountRoutine(Vector3 J, Vector3 W, bool second, float fl, bool high, bool glass)
        {
            Vector3 F = FaceAt(J, fl + 0.3f);
            Vector3 W2 = Around(J, W, second ? -1f : 1f, 0.8f, 0.9f);
            Vector3 T = Touch(J, W), T2 = Around(J, W, second ? -1f : 1f, 0.45f, 0.75f);   // v136: у самого стыка и с другой его стороны
            var r = new Routine();
            if (high)
            {
                Vector3 up = F + Vector3.up * 3f;
                r.Act(CCCrewActivity.HoldUp, CCTool.None, 3f, up, "держит оттяжку");
                r.Act(CCCrewActivity.Measure, CCTool.Tape, 2.5f, F, "сверяет отметку рулеткой");
                r.Go(W2, "заходит с другой стороны");
                r.Act(CCCrewActivity.Inspect, CCTool.None, 2.5f, up, "проверяет стык снизу");
                r.Go(W, "возвращается");
                r.Act(CCCrewActivity.Signal, CCTool.None, 1.5f, up, "показывает: готово");
                return r;
            }
            if (glass)
            {
                r.Near(T, "подходит к раме");
                r.Act(CCCrewActivity.HoldUp, CCTool.None, 2.5f, F, "придерживает раму");
                r.Act(CCCrewActivity.Drill, CCTool.Drill, 3f, F, "сверлит под анкер");
                r.Near(T2, "переходит к другому краю рамы");
                r.Act(CCCrewActivity.Drill, CCTool.Drill, 2.5f, F, "второй анкер");
                r.Act(CCCrewActivity.Bolt, CCTool.Wrench, 2.5f, F, "затягивает анкеры");
                r.Act(CCCrewActivity.Glaze, CCTool.None, 3f, F, "проходит шов герметиком");
                r.Near(T, "отходит");
                r.Act(CCCrewActivity.Inspect, CCTool.None, 1.5f, F, "проверяет раму");
                return r;
            }
            if (!second)
            {
                r.Near(T, "подходит вплотную к стыку");
                r.Act(CCCrewActivity.Sledge, CCTool.Sledge, 3f, F, "осаживает деталь кувалдой");
                r.Act(CCCrewActivity.Kneel, CCTool.None, 1.4f, F, "смотрит зазор в стыке");
                r.Near(T2, "заходит с другой стороны стыка");
                r.Act(CCCrewActivity.Sledge, CCTool.Sledge, 2f, F, "добивает до упора");
                r.Act(CCCrewActivity.Drill, CCTool.Drill, 3f, F, "сверлит отверстие под болт");
                r.Act(CCCrewActivity.Bolt, CCTool.Wrench, 2.5f, F, "наживляет болты");
                r.Near(T, "возвращается к торцу");
                r.Act(CCCrewActivity.Drill, CCTool.Drill, 2.5f, F, "второе отверстие");
                r.Act(CCCrewActivity.Bolt, CCTool.Wrench, 3f, F, "затягивает болты ключом");
                r.Act(CCCrewActivity.Inspect, CCTool.None, 1.5f, F, "проверяет стык");
            }
            else
            {
                r.Near(T, "подходит вплотную к стыку");
                r.Act(CCCrewActivity.Dock, CCTool.Crowbar, 2f, F, "подводит ломом свой конец");
                r.Act(CCCrewActivity.Drill, CCTool.Drill, 3f, F, "сверлит отверстие под болт");
                r.Act(CCCrewActivity.Bolt, CCTool.Wrench, 2.5f, F, "наживляет болты");
                r.Near(T2, "заходит с другой стороны стыка");
                r.Act(CCCrewActivity.Sledge, CCTool.Sledge, 2.5f, F, "подбивает кувалдой");
                r.Act(CCCrewActivity.Kneel, CCTool.None, 1.2f, F, "смотрит зазор");
                r.Act(CCCrewActivity.Drill, CCTool.Drill, 2.5f, F, "второе отверстие");
                r.Near(T, "возвращается к торцу");
                r.Act(CCCrewActivity.Bolt, CCTool.Wrench, 3f, F, "затягивает болты ключом");
                r.Act(CCCrewActivity.Inspect, CCTool.None, 1.5f, F, "проверяет стык");
            }
            return r;
        }

        /// <summary>Сварщик: оба стыка по очереди (встаёт не на место монтажника, а с другой стороны от него).</summary>
        private static Routine WeldRoutine(Vector3 JA, Vector3 WA, Vector3 JB, Vector3 WB, float fl)
        {
            var r = new Routine();
            for (int k = 0; k < 2; k++)
            {
                Vector3 J = k == 0 ? JA : JB, W = k == 0 ? WA : WB;
                float side = k == 0 ? -1f : 1f;                                                    // монтажник обходит стык в другую сторону
                Vector3 F = FaceAt(J, fl + 0.2f);
                Vector3 w0 = Around(J, W, side, 0.9f, 1.1f);
                Vector3 w1 = Around(J, W, side, 0.45f, 0.85f);                                    // v136: вплотную к шву
                Vector3 w2 = Around(J, W, side, 0.45f, 1.35f);
                string n = k == 0 ? "№1" : "№2";
                r.Go(w0, "несёт сварочный аппарат к стыку " + n);
                r.Near(w1, "подходит к шву вплотную");
                r.Act(CCCrewActivity.BoxDown, CCTool.Welder, 0.9f, F, "ставит аппарат, тянет кабель");
                r.Act(CCCrewActivity.Kneel, CCTool.None, 0.8f, F, "опускает маску");
                r.Act(CCCrewActivity.Weld, CCTool.Welder, 4f, F, "варит корень шва " + n);
                r.Near(w2, "переходит вдоль шва");
                r.Act(CCCrewActivity.Weld, CCTool.Welder, 3f, F, "второй проход шва " + n);
                r.Act(CCCrewActivity.Grind, CCTool.Grinder, 2.5f, F, "зачищает шов болгаркой");
                r.Act(CCCrewActivity.Inspect, CCTool.None, 1.2f, F, "проверяет шов");
                r.BoxUp("сматывает кабель, берёт аппарат");
            }
            return r;
        }

        // ───────── места у деталей ─────────

        /// <summary>v135: места пары у детали в дыре пола котов — у её торцов, на соседних готовых плитах, 0.7 м за краем дыры.
        /// Кандидаты — по краю каждой соседней плиты; каждому концу детали — ближайший (второй — не ближе 1.5 м к первому).</summary>
        private static bool EdgeStands(CCHouseBuild site, CCHouseBuild.Piece p, out Vector3 a, out Vector3 b)
        {
            a = b = p.Bounds.center;
            float floor = site.Arena.Rest.y;
            float half = site.HalfPitch;
            Vector3 cc = site.CellFloor(p.Cell);
            var cand = new List<Vector3>();
            for (int s = 0; s < 4; s++)
            {
                if (!site.SlabStands(CCHouseBuild.NextCell(p.Cell, s))) continue;
                Vector3 dir = site.SideDir(s), perp = site.SideDir(s < 2 ? 2 : 0);
                for (int u = -2; u <= 2; u++) cand.Add(AtY(cc + dir * (half + 0.7f) + perp * (half * 0.4f * u), floor));
            }
            if (cand.Count < 2) return false;
            PieceEnds(site, p, floor, out Vector3 e1, out Vector3 e2);
            a = ClosestOf(cand, e1, a, false);
            b = ClosestOf(cand, e2, a, true);
            return true;
        }

        /// <summary>Концы детали по её длинной оси (на высоте пола котов).</summary>
        private static void PieceEnds(CCHouseBuild site, CCHouseBuild.Piece p, float floor, out Vector3 e1, out Vector3 e2)
        {
            Bounds B = p.Bounds;
            Vector3 dx = site.SideDir(0), dz = site.SideDir(2);
            float lx = Mathf.Abs(dx.x) * B.size.x + Mathf.Abs(dx.z) * B.size.z;
            float lz = Mathf.Abs(dz.x) * B.size.x + Mathf.Abs(dz.z) * B.size.z;
            Vector3 axis = lx >= lz ? dx : dz;
            float ext = Mathf.Max(lx, lz) * 0.5f;
            e1 = AtY(B.center + axis * ext, floor);
            e2 = AtY(B.center - axis * ext, floor);
        }

        private static Vector3 ClosestOf(List<Vector3> cand, Vector3 target, Vector3 other, bool apart)
        {
            Vector3 best = cand[0]; float bd = float.MaxValue;
            foreach (Vector3 c in cand)
            {
                if (apart) { Vector3 o = c - other; o.y = 0f; if (o.sqrMagnitude < 1.5f * 1.5f) continue; }
                Vector3 d = c - target; d.y = 0f;
                if (d.sqrMagnitude < bd) { bd = d.sqrMagnitude; best = c; }
            }
            return best;
        }

        /// <summary>v135: стеклянная рама фасада: оба — внутри клетки у этой стороны, у краёв рамы (на полу котов).</summary>
        private static bool WallStands(CCHouseBuild site, CCHouseBuild.Piece p, float floor, out Vector3 a, out Vector3 b)
        {
            a = b = p.Bounds.center;
            if (p.Stage != CCPieceStage.Walls || p.Side < 0 || p.Side > 3) return false;
            float half = site.HalfPitch;
            Vector3 cc = site.CellFloor(p.Cell);
            Vector3 dir = site.SideDir(p.Side), along = site.SideDir(p.Side < 2 ? 2 : 0);
            Vector3 edge = cc + dir * (half - 0.9f);
            a = AtY(edge + along * half * 0.45f, floor);
            b = AtY(edge - along * half * 0.45f, floor);
            return true;
        }
    }
}
