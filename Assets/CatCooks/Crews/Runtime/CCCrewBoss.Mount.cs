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
            /// <summary>v165: убрать сварочник в инвентарь/карман (чтобы не держать одновременно с болгаркой!).</summary>
            public Routine StowBox(string say = null) { Q.Enqueue(new RStep { K = 8, Say = say }); return this; }
            /// <summary>v163: мгновенно взять инструмент в лапу (и аппарат в левую, не ставя его на пол — чтобы идти с ним).</summary>
            public Routine Equip(CCTool t, string say = null) { Q.Enqueue(new RStep { K = 7, T = t, Say = say }); return this; }
            /// <summary>v136: шагнуть вплотную к детали (с края навмеша), чтобы работать руками у самого стыка.</summary>
            public Routine Near(Vector3 p, string say) { Q.Enqueue(new RStep { K = 4, P = p, Say = say }); return this; }
            /// <summary>v138: по балке к точке (на высоте балки).</summary>
            public Routine Beam(Vector3 p, string say) { Q.Enqueue(new RStep { K = 5, P = p, Say = say }); return this; }
            /// <summary>v150: залезть на леса: от basePt вверх, шагнуть на top.</summary>
            public Routine Climb(Vector3 top, Vector3 basePt, string say) { Q.Enqueue(new RStep { K = 6, P = top, Face = basePt, Say = say }); return this; }
        }

        private static bool HasSolidFloor(Vector3 p) =>
            Physics.Raycast(p + Vector3.up * 0.45f, Vector3.down, 0.9f, ~0, QueryTriggerInteraction.Ignore);

        /// <summary>v170: проверяет, что от края плиты W до точки на балке S есть реальная твёрдая сталь (без ложного отказа на узкой щели у бортика плиты!).</summary>
        private static bool BeamPathSolid(Vector3 fromSlab, Vector3 beamPoint)
        {
            Vector3 flat = new Vector3(beamPoint.x - fromSlab.x, 0f, beamPoint.z - fromSlab.z);
            float dist = flat.magnitude;
            if (dist > 6.5f) return false;
            if (!HasSolidFloor(beamPoint)) return false;
            // короткий спуск бочком с края плиты прямо на балку перед котом (1.0–2.95 м) — достаточно твёрдой стали под точкой на балке
            if (dist <= 2.95f) return true;
            // длинный проход вдоль боковой балки: проверяем точки вдоль балки (пропуская узкий вертикальный зазор у самого бортика плиты)
            bool alongZ = Mathf.Abs(flat.z) >= Mathf.Abs(flat.x);
            Vector3 entry = alongZ
                ? new Vector3(beamPoint.x, beamPoint.y, fromSlab.z + Mathf.Sign(flat.z) * 0.75f)
                : new Vector3(fromSlab.x + Mathf.Sign(flat.x) * 0.75f, beamPoint.y, beamPoint.z);
            for (int k = 1; k <= 3; k++)
            {
                Vector3 sample = Vector3.Lerp(entry, beamPoint, k / 3f);
                if (!HasSolidFloor(sample)) return false;
            }
            return true;
        }

        private static bool FindFreeNear(Vector3 want, float floor, CCCrewCat c, out Vector3 found)
        {
            found = want;
            if (NavMesh.SamplePosition(want + Vector3.up * 0.15f, out NavMeshHit h0, 0.7f, NavMesh.AllAreas) &&
                Mathf.Abs(h0.position.y - floor) <= 0.65f && HasSolidFloor(h0.position) && !CCCrewCat.AnyNear(h0.position, 0.80f, c))
            { found = h0.position; return true; }
            for (int ring = 0; ring < 2; ring++)
            {
                float rad = ring == 0 ? 0.9f : 1.45f;
                for (int i = 0; i < 8; i++)
                {
                    float ang = i * 45f * Mathf.Deg2Rad;
                    Vector3 cand = want + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * rad;
                    if (NavMesh.SamplePosition(cand + Vector3.up * 0.15f, out NavMeshHit h, 0.65f, NavMesh.AllAreas) &&
                        Mathf.Abs(h.position.y - floor) <= 0.65f && HasSolidFloor(h.position) && !CCCrewCat.AnyNear(h.position, 0.76f, c))
                    { found = h.position; return true; }
                }
            }
            return false;
        }

        /// <summary>Шаг сценария. true — сценарий кончился (или кота/сценария нет).</summary>
        private static bool RunRoutine(CCCrewCat c, Routine rt, float floor, float now)
        {
            if (c == null || rt == null) return true;
            // v159: пока кот уворачивается от техники (Busy), таймеры шага монтажа стоят на паузе — не срываем работу!
            if (c.Busy) { if (rt.Has) rt.Until += Time.deltaTime; return false; }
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
                        if (!FindFreeNear(st.P, floor, c, out Vector3 dst))
                        { rt.Has = false; return false; }
                        Vector3 d = c.Position - dst; d.y = 0f;
                        if (d.sqrMagnitude < 0.05f) { rt.Has = false; return false; }
                        c.GoTo(dst);
                        c.ServerSetActivity(CCCrewActivity.Walk);
                        rt.Until = now + 20f;
                        break;
                    }
                    case 1:
                        UseTool(c, st.T, floor, st.A == CCCrewActivity.Weld || st.A == CCCrewActivity.BoxDown);
                        c.FaceTo(st.Face);
                        c.ServerSetActivity(st.A);
                        rt.Until = now + st.Sec;
                        break;
                    case 7:
                        if (st.T == CCTool.Welder && c.BoxPlaced) c.ServerBoxUp();
                        UseTool(c, st.T, floor, false);
                        rt.Has = false;
                        return false;
                    case 8:
                        c.ServerBoxUp();
                        c.ServerSetBox(CCTool.None);
                        rt.Has = false;
                        return false;
                    case 3:
                        c.ServerBoxUp();
                        c.ServerSetActivity(CCCrewActivity.BoxUp);
                        rt.Until = now + 0.65f;
                        break;
                    case 4:
                    {
                        // v166: вплотную — только если под обеими лапами реальный твёрдый бетон (HasSolidFloor) и свободно от напарников!
                        Vector3 target = new Vector3(st.P.x, floor, st.P.z);
                        Vector3 d = target - c.Position; d.y = 0f;
                        if (d.sqrMagnitude < 0.03f && HasSolidFloor(target)) { rt.Has = false; return false; }
                        if (!NearOk(target, floor) || !HasSolidFloor(target) || CCCrewCat.AnyNear(target, 0.78f, c))
                        {
                            if (!FindFreeNear(target, floor, c, out target)) { rt.Has = false; return false; }
                            d = target - c.Position; d.y = 0f;
                        }
                        if (d.magnitude > 2.2f) { c.GoTo(target); rt.Cur = new RStep { K = 0, P = target, Say = st.Say }; rt.Until = now + 20f; c.ServerSetActivity(CCCrewActivity.Walk); break; }
                        c.ServerStepTo(target);
                        c.ServerSetActivity(CCCrewActivity.Walk);
                        rt.Until = now + 6f;
                        break;
                    }
                    case 5:
                    {
                        Vector3 d = st.P - c.Position; d.y = 0f;
                        if (d.sqrMagnitude < 0.02f && Mathf.Abs(st.P.y - c.Position.y) < 0.1f) { rt.Has = false; return false; }
                        // v169: не летим по пустоте; если точка на балке временно занята напарником — чуть смещаемся вдоль балки, а не пропускаем спуск!
                        if (!BeamPathSolid(c.Position, st.P)) { rt.Has = false; return false; }
                        Vector3 target = st.P;
                        if (CCCrewCat.AnyNear(target, 0.52f, c))
                        {
                            Vector3 shift = new Vector3(0f, 0f, 0.55f);
                            if (BeamPathSolid(c.Position, st.P + shift) && !CCCrewCat.AnyNear(st.P + shift, 0.45f, c)) target = st.P + shift;
                            else if (BeamPathSolid(c.Position, st.P - shift) && !CCCrewCat.AnyNear(st.P - shift, 0.45f, c)) target = st.P - shift;
                        }
                        c.ServerBeamTo(target);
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
                        rt.Until = now + 0.65f;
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
                    Vector3 sa1 = ea + perp * pa * 0.7f - axis * (aIs1 ? 0.12f : -0.12f);
                    Vector3 sa2 = ea - perp * pa * 0.7f - axis * (aIs1 ? 0.12f : -0.12f);
                    if (BeamPathSolid(j.WA, sa1) || BeamPathSolid(j.WA, sa2))
                    {
                        j.BeamA = true; j.SA = sa1; j.SA2 = sa2;
                        j.JA = ea;
                    }
                }
                if (j.Site.BeamStands(p.Cell, sb))
                {
                    Vector3 sb1 = eb + perp * pb * 0.7f + axis * (aIs1 ? 0.12f : -0.12f);
                    Vector3 sb2 = eb - perp * pb * 0.7f + axis * (aIs1 ? 0.12f : -0.12f);
                    if (BeamPathSolid(j.WB, sb1) || BeamPathSolid(j.WB, sb2))
                    {
                        j.BeamB = true; j.SB = sb1; j.SB2 = sb2;
                        j.JB = eb;
                    }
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

        private static float Jitter(float sec) => sec * UnityEngine.Random.Range(0.82f, 1.22f);

        /// <summary>Пока кран везёт деталь: подготовка места стыка (только реальные инструменты, без кубиков рулетки).</summary>
        private static Routine PrepRoutine(Vector3 J, Vector3 W, bool second, float fl)
        {
            Vector3 F = FaceAt(J, fl + 0.3f);
            Vector3 W2 = Around(J, W, second ? -1f : 1f, 0.85f, UnityEngine.Random.Range(0.75f, 1.15f));
            var r = new Routine();
            if (!second)
            {
                r.Act(CCCrewActivity.Inspect, CCTool.Sledge, Jitter(1.4f), F, "осматривает опору");
                r.Go(W2, "обходит стык");
                r.Act(CCCrewActivity.Hammer, CCTool.Hammer, Jitter(1.4f), F, "простукивает закладную молотком");
                r.Go(W, "встаёт на приём детали");
            }
            else
            {
                r.Act(CCCrewActivity.Inspect, CCTool.Hammer, Jitter(1.3f), F, "проверяет опору");
                r.Go(W2, "заходит сбоку");
                r.Act(CCCrewActivity.Inspect, CCTool.None, Jitter(1.2f), F, "готовится принять край");
                r.Go(W, "встаёт на приём детали");
            }
            return r;
        }

        /// <summary>v138/v161: монтажник на балке у торца средней балки: работает с балки реальными инструментами (кувалда, молоток, гвоздемёт).</summary>
        private static Routine BeamMountRoutine(Vector3 J, Vector3 S, Vector3 S2, bool second)
        {
            Vector3 F = J + Vector3.up * 0.15f;
            var r = new Routine();
            r.Beam(S, "стоит на балке у стыка");
            if (!second)
            {
                r.Act(CCCrewActivity.Sledge, CCTool.Sledge, Jitter(2.6f), F, "осаживает балку кувалдой");
                r.Beam(S2, "переходит по балке на другую сторону стыка");
                r.Act(CCCrewActivity.Hammer, CCTool.Hammer, Jitter(2.4f), F, "подбивает молотком");
                r.Beam(S, "возвращается по балке");
                r.Act(CCCrewActivity.Sledge, CCTool.Sledge, Jitter(2.0f), F, "добивает кувалдой до упора");
            }
            else
            {
                r.Act(CCCrewActivity.Hammer, CCTool.Hammer, Jitter(2.5f), F, "лупит молотком по стыку");
                r.Beam(S2, "переходит по балке");
                r.Act(CCCrewActivity.Sledge, CCTool.Sledge, Jitter(2.4f), F, "подбивает край кувалдой");
                r.Beam(S, "возвращается по балке");
                r.Act(CCCrewActivity.NailGun, CCTool.NailGun, Jitter(2.0f), F, "пристреливает крепёж гвоздемётом");
            }
            return r;
        }

        // ───────── v160: 3-этапный командный цикл монтажа для всех 4 котов ─────────
        // Стадия 0: двое по краям бьют кувалдой/молотком/ломом; сварщик несёт и ставит аппарат; сигнальщик командует и меряет.
        // Стадия 1: сварщик варит Край А, потом Край Б; ближайший монтажник отступает на шаг и «втыкает»/наблюдает рядом; сигнальщик контролирует.
        // Стадия 2: сварщик И монтажник А ОБА берут болгарки и одновременно зачищают швы с двух краёв; монтажник Б проверяет; сигнальщик принимает работу.

        /// <summary>Стадия 0 (монтажники А и Б): силовая осадка ЛЮБОЙ балки/колонны/плиты кувалдой, молотком и гвоздемётом (без ключей и муляжей).</summary>
        private static Routine Stage0MountRoutine(Vector3 J, Vector3 W, bool second, float fl, bool high, bool glass, bool stayPut = false)
        {
            Vector3 F = FaceAt(J, fl + 0.35f);
            Vector3 T = Touch(J, W), T2 = Around(J, W, second ? -1f : 1f, 0.48f, 0.75f);
            var r = new Routine();
            if (glass)
            {
                if (!stayPut) r.Near(T, "подходит к раме");
                r.Act(CCCrewActivity.HoldUp, CCTool.None, Jitter(2.2f), F, "придерживает раму");
                r.Act(CCCrewActivity.NailGun, CCTool.NailGun, Jitter(2.4f), F, "крепит раму гвоздемётом");
                if (!stayPut) r.Near(T2, "переходит к другому краю рамы");
                r.Act(CCCrewActivity.Glaze, CCTool.None, Jitter(2.4f), F, "выравнивает стекло");
                r.Act(CCCrewActivity.Inspect, CCTool.None, 1.1f, F, "проверяет раму");
                return r;
            }
            if (!second)
            {
                // Край А: кувалда → молоток → кувалда
                if (!stayPut) r.Near(T, "подходит к стыку А");
                r.Act(CCCrewActivity.Sledge, CCTool.Sledge, Jitter(2.8f), F, "осаживает балку кувалдой");
                r.Act(CCCrewActivity.Hammer, CCTool.Hammer, Jitter(2.4f), F, "подбивает стык молотком");
                if (!stayPut) r.Near(T2, "заходит с другой стороны стыка");
                r.Act(CCCrewActivity.Sledge, CCTool.Sledge, Jitter(2.0f), F, "добивает кувалдой до упора");
            }
            else
            {
                // Край Б: молоток → кувалда → гвоздемёт
                if (!stayPut) r.Near(T, "подходит к стыку Б");
                r.Act(CCCrewActivity.Hammer, CCTool.Hammer, Jitter(2.6f), F, "лупит молотком по стыку");
                if (!stayPut) r.Near(T2, "заходит с другой стороны стыка");
                r.Act(CCCrewActivity.Sledge, CCTool.Sledge, Jitter(2.5f), F, "осаживает свой край кувалдой");
                r.Act(CCCrewActivity.NailGun, CCTool.NailGun, Jitter(2.0f), F, "пристреливает крепёж гвоздемётом");
            }
            return r;
        }

        /// <summary>Стадия 0 (сварщик): берёт сварочный аппарат + держак в лапы, несёт к краю плиты у стыка А, ставит аппарат на твёрдую плиту и готовится варить.</summary>
        private static Routine Stage0WelderPrepRoutine(Vector3 JA, Vector3 WA, float fl)
        {
            Vector3 F = FaceAt(JA, fl + 0.15f);
            Vector3 w0 = NearOk(Around(JA, WA, -1f, 0.72f, 0.75f), fl) ? Around(JA, WA, -1f, 0.72f, 0.75f) : WA;
            var r = new Routine();
            r.Equip(CCTool.Welder, "берёт сварочный аппарат");
            r.Go(w0, "несёт сварочный аппарат к стыку А");
            r.Act(CCCrewActivity.BoxDown, CCTool.Welder, 0.65f, F, "ставит сварочный аппарат на плиту у шва А");
            r.Act(CCCrewActivity.Inspect, CCTool.Welder, 1.0f, F, "проверяет электрод у шва А");
            return r;
        }

        /// <summary>Стадия 1 (сварщик): СПУСКАЕТСЯ прямо на балку к шву А (приоритет onBeam!), варит шов А,
        /// затем возвращается на плиту, переносит аппарат к стыку Б, ставит на плиту и спускается на балку варить шов Б!</summary>
        private static Routine Stage1WeldBothRoutine(Vector3 JA, Vector3 WA, bool beamA, Vector3 SA, Vector3 SA2, Vector3 JB, Vector3 WB, bool beamB, Vector3 SB, Vector3 SB2, float fl)
        {
            var r = new Routine();
            for (int k = 0; k < 2; k++)
            {
                Vector3 J = k == 0 ? JA : JB, W = k == 0 ? WA : WB;
                bool onBeam = k == 0 ? beamA : beamB;
                Vector3 S1 = k == 0 ? SA : SB, S2 = k == 0 ? SA2 : SB2;
                float side = k == 0 ? -1f : 1f;
                Vector3 seam1 = Touch(J, W, 0.42f);
                Vector3 seam2 = Around(J, W, side, 0.44f, 0.50f);
                bool slabAtSeam = NearOk(seam1, fl);
                Vector3 F = FaceAt(J, (onBeam ? S1.y : fl) + 0.12f);
                string n = k == 0 ? "А" : "Б";
                if (k == 1)
                {
                    r.Equip(CCTool.Welder, "берёт сварочный аппарат ко второму краю");
                    r.Go(W, "несёт сварочный аппарат к стыку " + n);
                }
                // v169: ПРИОРИТЕТ — спуститься прямо на стальную балку (onBeam)!
                // На Крае А (k==0) сначала идём в S2 (противоположная от Монтажника А сторона — всегда свободна!), затем в S1!
                if (onBeam)
                {
                    Vector3 firstS = k == 0 ? S2 : S1;
                    Vector3 secondS = k == 0 ? S1 : S2;
                    r.Go(W, "подходит к краю плиты у шва " + n);
                    r.Act(CCCrewActivity.BoxDown, CCTool.Welder, 0.45f, F, "ставит аппарат на краю плиты у шва " + n);
                    r.Beam(firstS, "спускается на балку прямо к шву " + n);
                    r.Act(CCCrewActivity.Weld, CCTool.Welder, Jitter(3.2f), F, "варит шов " + n + " на балке");
                    r.Beam(secondS, "переходит по балке вдоль шва " + n);
                    r.Act(CCCrewActivity.Weld, CCTool.Welder, Jitter(2.6f), F, "проваривает край " + n);
                    r.Go(W, "поднимается с балки к аппарату");
                }
                else if (slabAtSeam)
                {
                    r.Near(seam1, "подходит вплотную к шву " + n);
                    r.Act(CCCrewActivity.BoxDown, CCTool.Welder, 0.45f, F, "ставит аппарат у шва " + n);
                    r.Act(CCCrewActivity.Weld, CCTool.Welder, Jitter(3.2f), F, "варит шов " + n);
                    if (NearOk(seam2, fl)) r.Near(seam2, "ведёт электрод вдоль шва " + n);
                    r.Act(CCCrewActivity.Weld, CCTool.Welder, Jitter(2.6f), F, "проваривает край " + n);
                }
                else
                {
                    r.Go(W, "подходит к стыку " + n);
                    r.Act(CCCrewActivity.BoxDown, CCTool.Welder, 0.45f, F, "ставит аппарат у шва " + n);
                    r.Act(CCCrewActivity.Weld, CCTool.Welder, Jitter(4.2f), F, "варит шов " + n);
                }
            }
            return r;
        }

        /// <summary>Стадия 1 (монтажник А): уступает балку А сварщику, страхует/следит за швом (БЕЗ битья в пустой бетон!), а как только сварщик ушёл к краю Б — сразу начинает зачистку реального шва А!</summary>
        private static Routine Stage1HelpARoutine(Vector3 JA, Vector3 WA, bool beamA, Vector3 SA, Vector3 SA2, float fl)
        {
            Vector3 F = FaceAt(JA, (beamA ? SA.y : fl) + 0.15f);
            Vector3 watch = NearOk(Around(JA, WA, 1f, 1.35f, 0.9f), fl) ? Around(JA, WA, 1f, 1.35f, 0.9f) : WA;
            var r = new Routine();
            r.Go(watch, "освобождает балку А сварщику");
            r.Act(CCCrewActivity.Inspect, CCTool.None, Jitter(7.5f), F, "следит за сваркой стыка А");
            return r;
        }

        /// <summary>Стадия 1 (монтажник Б): добивает РЕАЛЬНЫЙ стык Б прямо на балке Б пока сварщик на А, затем сходит на плиту (уступая балку Б) и страхует сварку без битья в пустоту.</summary>
        private static Routine Stage1HelpBRoutine(Vector3 JB, Vector3 WB, bool beamB, Vector3 SB, float fl)
        {
            Vector3 F = FaceAt(JB, (beamB ? SB.y : fl) + 0.15f);
            Vector3 watch = NearOk(Around(JB, WB, -1f, 1.35f, 0.9f), fl) ? Around(JB, WB, -1f, 1.35f, 0.9f) : WB;
            var r = new Routine();
            if (beamB)
            {
                r.Act(CCCrewActivity.Sledge, CCTool.Sledge, Jitter(2.4f), F, "подсаживает край Б кувалдой перед сваркой");
                r.Act(CCCrewActivity.Hammer, CCTool.Hammer, Jitter(2.0f), F, "подбивает стык Б молотком");
            }
            r.Go(watch, "сходит с балки Б, уступая место сварщику");
            r.Act(CCCrewActivity.Inspect, CCTool.None, Jitter(6.0f), F, "следит за сваркой стыка Б");
            return r;
        }

        /// <summary>Стадия 1 (высокая верхняя балка на подъёмнике/лестнице): кот наверху прямо на высоте проваривает стык балки с колонной!</summary>
        private static Routine Stage1HighWeldRoutine(Vector3 J, float catY, string tag)
        {
            Vector3 F = FaceAt(J, catY + 0.25f);
            var r = new Routine();
            r.Act(CCCrewActivity.Weld, CCTool.Welder, Jitter(5.2f), F, "варит верхний стык " + tag + " на высоте");
            r.StowBox();
            return r;
        }

        /// <summary>Стадия 1 (сварщик внизу при высотном монтаже): страхует подъёмник/лестницу и подаёт команды напарникам наверху.</summary>
        private static Routine Stage1GroundAssistRoutine(Vector3 JA, Vector3 WA, float fl)
        {
            Vector3 F = FaceAt(JA, fl + 3.5f);
            Vector3 spot = NearOk(Around(JA, WA, -1f, 1.8f, 1.0f), fl) ? Around(JA, WA, -1f, 1.8f, 1.0f) : WA;
            var r = new Routine();
            r.Go(spot, "страхует подъёмник снизу");
            r.Act(CCCrewActivity.Inspect, CCTool.None, Jitter(3.0f), F, "проверяет подъёмник и страховку");
            r.Act(CCCrewActivity.Point, CCTool.None, Jitter(2.5f), F, "показывает шов напарнику наверху");
            return r;
        }

        /// <summary>Стадия 2 (сварщик внизу при высотном монтаже): принимает зачистку сверху.</summary>
        private static Routine Stage2GroundPackRoutine(Vector3 JA, Vector3 WA, float fl)
        {
            Vector3 F = FaceAt(JA, fl + 3.5f);
            var r = new Routine();
            r.StowBox();
            r.Act(CCCrewActivity.Inspect, CCTool.None, Jitter(3.8f), F, "следит за зачисткой наверху");
            return r;
        }

        /// <summary>Стадия 2 (зачистка болгаркой): ОБА кота убирают лишнее (НИКАКОГО сварочника в руке с болгаркой!), спускаются на балку / вплотную к швам А и Б и зачищают их болгарками!</summary>
        private static Routine Stage2GrindRoutine(Vector3 J, Vector3 W, bool onBeam, Vector3 S1, Vector3 S2, float side, float fl, bool stayPut, bool stowBoxBefore, string tag)
        {
            Vector3 g1 = Touch(J, W, 0.42f);
            Vector3 g2 = Around(J, W, side, 0.44f, 0.50f);
            bool slabAtSeam = NearOk(g1, fl);
            Vector3 F = FaceAt(J, (onBeam && !stayPut ? S1.y : fl) + 0.12f);
            var r = new Routine();
            // v165: перед взятием болгарки всегда убираем сварочный аппарат (чтобы кот не держал в двух лапах одновременно болгарку и сварочник!)
            if (stowBoxBefore) r.StowBox("убирает сварочный аппарат");
            r.Equip(CCTool.Grinder, "берёт болгарку");
            if (stayPut)
            {
                r.Act(CCCrewActivity.Grind, CCTool.Grinder, Jitter(4.4f), F, "зачищает шов " + tag + " болгаркой");
            }
            else if (onBeam)
            {
                r.Go(W, "подходит с болгаркой к балке " + tag);
                r.Beam(S1, "спускается с болгаркой на балку к шву " + tag);
                r.Act(CCCrewActivity.Grind, CCTool.Grinder, Jitter(3.0f), F, "зачищает шов " + tag + " болгаркой");
                r.Beam(S2, "переходит по балке вдоль шва " + tag);
                r.Act(CCCrewActivity.Grind, CCTool.Grinder, Jitter(2.2f), F, "полирует край " + tag + " болгаркой");
                r.Go(W, "поднимается с балки на плиту");
            }
            else if (slabAtSeam)
            {
                r.Near(g1, "подходит с болгаркой к шву " + tag);
                r.Act(CCCrewActivity.Grind, CCTool.Grinder, Jitter(3.0f), F, "зачищает шов " + tag + " болгаркой");
                if (NearOk(g2, fl)) r.Near(g2, "ведёт болгарку вдоль шва " + tag);
                r.Act(CCCrewActivity.Grind, CCTool.Grinder, Jitter(2.2f), F, "полирует край " + tag + " болгаркой");
            }
            else
            {
                r.Go(W, "подходит с болгаркой к шву " + tag);
                r.Act(CCCrewActivity.Grind, CCTool.Grinder, Jitter(4.0f), F, "зачищает шов " + tag + " болгаркой");
            }
            return r;
        }

        /// <summary>Стадия 2 (монтажник Б): проверяет готовый шов и принимает работу (БЕЗ битья молотком/гвоздемётом по пустому бетону!).</summary>
        private static Routine Stage2FastenRoutine(Vector3 JA, Vector3 WA, Vector3 JB, Vector3 WB, float fl, bool stayPut)
        {
            Vector3 F = FaceAt(JB, fl + 0.15f);
            Vector3 workSpot = NearOk(Around(JB, WB, 1f, 1.15f, 0.9f), fl) ? Around(JB, WB, 1f, 1.15f, 0.9f) : WB;
            var r = new Routine();
            if (!stayPut) r.Go(workSpot, "осматривает шов сбоку");
            r.Act(CCCrewActivity.Inspect, CCTool.None, Jitter(3.2f), F, "проверяет качество шва");
            r.Act(CCCrewActivity.Signal, CCTool.None, 1.4f, F, "показывает: стык готов!");
            return r;
        }

        /// <summary>Сигнальщик-командир: обходит монтаж, машет, командует и помогает на всех 3 стадиях (без кубиков рулетки).</summary>
        private static Routine CommanderRoutine(Vector3 JA, Vector3 JB, Vector3 WA, float fl, int stage)
        {
            Vector3 mid = (JA + JB) * 0.5f;
            Vector3 F = FaceAt(mid, fl + 0.4f);
            Vector3 s1 = Around(mid, WA, -1f, 2.2f, UnityEngine.Random.Range(-0.9f, 0.9f));
            Vector3 s2 = Around(mid, WA, 1f, 2.3f, UnityEngine.Random.Range(-0.9f, 0.9f));
            var r = new Routine();
            if (stage == 0)
            {
                r.Go(s1, "командует осадкой балки");
                r.Act(CCCrewActivity.Point, CCTool.None, Jitter(2.4f), JA, "машет: бей край А!");
                r.Act(CCCrewActivity.Talk, CCTool.None, Jitter(2.2f), JB, "командует напарникам");
                r.Go(s2, "обходит посмотреть сбоку");
                r.Act(CCCrewActivity.Signal, CCTool.None, Jitter(2.0f), F, "показывает уровень");
            }
            else if (stage == 1)
            {
                r.Go(s2, "контролирует сварку");
                r.Act(CCCrewActivity.Point, CCTool.None, Jitter(3.2f), JA, "указывает на стык А");
                r.Act(CCCrewActivity.Talk, CCTool.None, Jitter(3.0f), JB, "командует: переходи на край Б!");
                r.Act(CCCrewActivity.Inspect, CCTool.None, Jitter(2.8f), F, "следит за сваркой");
            }
            else
            {
                r.Go(s1, "принимает зачистку швов");
                r.Act(CCCrewActivity.Inspect, CCTool.None, Jitter(2.4f), F, "проверяет зачистку болгаркой");
                r.Act(CCCrewActivity.Signal, CCTool.None, Jitter(1.8f), F, "машет: деталь готова!");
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
                for (int u = -2; u <= 2; u++) cand.Add(AtY(cc + dir * (half + 1.05f) + perp * (half * 0.4f * u), floor));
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
