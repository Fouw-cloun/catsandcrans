using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace CatCooks.Crews
{
    /// <summary>
    /// v113. ПРОРАБ: бригады при кранах, места монтажа (плита соседа, по балке), подсобка — чтобы никто не стоял.
    ///  • Каждая бригада строителей — при своём кране (CCBrigade.Crane или поровну по ближайшим). Монтирует только с ним,
    ///    берёт детали рядом с тем, что кран ставил последним (кран не мотается по всей стройке, коты рядом).
    ///  • Балка по краю: если плита соседней клетки уже стоит — двое встают на неё у концов балки (залезают у края, со стремянки).
    ///  • Средняя балка: один — на плите соседа у своего конца, второй — заходит на боковую балку и идёт по ней к другому концу,
    ///    принимает там, крепит и уходит обратно по балке. Нет плиты рядом — со стремянок снизу (как раньше).
    ///  • Плита: если рядом готовая плита — с неё, иначе со стремянок снизу.
    ///  • Свободные коты крана: сигнальщик (показывает крановщику, пока деталь едет), доварить/подбить/проверить уже
    ///    поставленные детали, держаться рядом с местом работы. Перекур — только по счёту заданий.
    /// </summary>
    public sealed partial class CCCrewBoss
    {
        private enum Sup : byte { None, Signal, Finish, Hang }

        private struct SpotPlan
        {
            public bool Top, Rope;
            public bool Direct;                                  // v132: идти прямо в эту точку навмеша (проверено — дойдёт), без пересчёта
            public Vector3 Alt;                                  // v118: запасное место (снизу, как без плиты соседа)
            public Vector3 Spot, Base;
            public Vector3[] Beam;
            public string Note;
        }

        private readonly Dictionary<CCBrigade, CCWorkCrane> _bCrane = new Dictionary<CCBrigade, CCWorkCrane>();
        private readonly Dictionary<CCWorkCrane, Vector3> _focus = new Dictionary<CCWorkCrane, Vector3>();
        private readonly Dictionary<CCWorkCrane, CCCrewCat> _signal = new Dictionary<CCWorkCrane, CCCrewCat>();
        private readonly HashSet<(CCHouseBuild, int)> _recent = new HashSet<(CCHouseBuild, int)>();
        private readonly Dictionary<(CCHouseBuild, int), int> _passes = new Dictionary<(CCHouseBuild, int), int>();
        private float _nextCranes;
        private string _craneLog;
        private NavMeshPath _np;                                  // создаётся в первом вызове (в конструкторе Unity не даёт)

        // ───────── бригады при кранах ─────────

        private CCWorkCrane CraneOf(CCBrigade b)
        {
            if (b.Crane != null) return b.Crane;
            return _bCrane.TryGetValue(b, out CCWorkCrane c) && c != null ? c : null;
        }

        private Vector3 BrigadeHome(CCBrigade b)
        {
            if (b.RestPoint != null) return b.RestPoint.position;
            foreach (CCCrewCat c in b.Cats) if (c != null) return c.Position;
            return b.Site != null ? b.Site.transform.position : transform.position;
        }

        /// <summary>Раздать бригады строителей по кранам: поровну, каждой — ближайший из тех, где ещё есть место.</summary>
        private void AssignCranes()
        {
            _bCrane.Clear();
            var cranes = new List<CCWorkCrane>();
            foreach (CCWorkCrane c in CCWorkCrane.All) if (c != null && c.isActiveAndEnabled) cranes.Add(c);
            if (cranes.Count == 0) return;
            var load = new Dictionary<CCWorkCrane, int>();
            foreach (CCWorkCrane c in cranes) load[c] = 0;
            var todo = new List<CCBrigade>();
            foreach (CCBrigade b in Brigades)
            {
                if (b == null || b.Role != CCCrewRole.Builders) continue;
                if (b.Crane != null) { if (load.ContainsKey(b.Crane)) load[b.Crane]++; continue; }
                todo.Add(b);
            }
            int total = todo.Count;
            foreach (var kv in load) total += kv.Value;
            int cap = Mathf.Max(1, Mathf.CeilToInt(total / (float)cranes.Count));
            var pairs = new List<(float d, CCBrigade b, CCWorkCrane c)>();
            foreach (CCBrigade b in todo)
            {
                Vector3 h = BrigadeHome(b);
                foreach (CCWorkCrane c in cranes)
                {
                    Vector3 t = c.Tower; t.y = h.y;
                    pairs.Add(((t - h).sqrMagnitude, b, c));
                }
            }
            pairs.Sort((x, y) => x.d.CompareTo(y.d));
            foreach (var pr in pairs)
            {
                if (_bCrane.ContainsKey(pr.b) || load[pr.c] >= cap) continue;
                _bCrane[pr.b] = pr.c; load[pr.c]++;
            }
            var sb = new System.Text.StringBuilder();
            foreach (CCBrigade b in Brigades)
            {
                if (b == null || b.Role != CCCrewRole.Builders) continue;
                CCWorkCrane c = CraneOf(b);
                sb.Append(b.Name).Append(" → ").Append(c != null ? c.name : "—").Append("; ");
            }
            string line = sb.ToString();
            if (line != _craneLog) { _craneLog = line; Debug.Log("[Прораб] бригады при кранах: " + line, this); }
        }

        /// <summary>Где сейчас работает кран (последняя поставленная деталь, на полу) — следующую берём рядом.</summary>
        private Vector3 Focus(CCWorkCrane crane)
        {
            if (_focus.TryGetValue(crane, out Vector3 f)) return f;
            return crane.Tower;
        }

        private Job ActiveInstall(CCWorkCrane crane)
        {
            foreach (Job q in _jobs) if (q.Kind == Kind.Install && q.Crane == crane && q.Begun && !q.Released && q.Piece >= 0) return q;
            return null;
        }

        private Job ActiveInstallFor(CCWorkCrane crane, CCBrigade b)
        {
            foreach (Job q in _jobs) if (q.Kind == Kind.Install && q.Crane == crane && q.B == b && q.Begun && !q.Released && q.Piece >= 0) return q;
            if (b != null && b.PreferredFloor >= 0) return null;
            return ActiveInstall(crane);
        }

        private bool BrigadeHasJob(CCBrigade b)
        {
            foreach (Job q in _jobs) if (q.B == b) return true;
            return false;
        }

        private int HookPendingOn(CCWorkCrane cr)
        {
            int n = 0;
            foreach (Job q in _jobs) if (q.Kind == Kind.Install && q.Crane == cr && !q.Released) n++;
            return n;
        }

        private int BrigadesOnCrane(CCWorkCrane cr)
        {
            int n = 0;
            foreach (CCBrigade b in Brigades)
                if (b != null && b.Role == CCCrewRole.Builders && CraneOf(b) == cr) n++;
            return n;
        }

        /// <summary>v174/v176: строгое разделение зон между башенными кранами — уступаем деталь другому крану, если он ближе И у него есть свои бригады.</summary>
        private bool InCraneZone(CCWorkCrane crane, CCHouseBuild.Piece p)
        {
            if (crane == null) return false;
            Vector3 c = p.Bounds.center;
            Vector3 t0 = crane.Tower;
            float d0 = (t0.x - c.x) * (t0.x - c.x) + (t0.z - c.z) * (t0.z - c.z);
            foreach (CCWorkCrane other in CCWorkCrane.All)
            {
                if (other == null || other == crane || !other.isActiveAndEnabled) continue;
                if (BrigadesOnCrane(other) == 0) continue;
                if (!other.Reaches(Top(p)) || !other.HasPallet(p.Cargo)) continue;
                Vector3 to = other.Tower;
                float do2 = (to.x - c.x) * (to.x - c.x) + (to.z - c.z) * (to.z - c.z);
                if (do2 + 4f < d0) return false;
            }
            return true;
        }

        private static bool InBrigadeZone(CCBrigade b, CCHouseBuild.Piece p)
        {
            if (b == null) return true;
            Vector3 c = p.Bounds.center;
            if (b.ZoneMaxX > b.ZoneMinX && (c.x < b.ZoneMinX || c.x > b.ZoneMaxX)) return false;
            if (b.ZoneMaxZ > b.ZoneMinZ && (c.z < b.ZoneMinZ || c.z > b.ZoneMaxZ)) return false;
            return true;
        }

        private bool TooCloseToOtherJob(CCHouseBuild site, CCHouseBuild.Piece p, CCBrigade self)
        {
            Vector3 pc = p.Bounds.center;
            foreach (Job q in _jobs)
            {
                if (q.Site != site || q.Piece < 0 || q.B == self) continue;
                Vector3 qc = site.Pieces[q.Piece].Bounds.center;
                float dx = pc.x - qc.x, dz = pc.z - qc.z;
                if (dx * dx + dz * dz < 4.8f * 4.8f && Mathf.Abs(pc.y - qc.y) < 3.5f) return true;
            }
            return false;
        }

        // ───────── v114: кран опускает деталь только туда, где над ней открытое небо ─────────

        private readonly Dictionary<(CCWorkCrane, CCHouseBuild, int), (float until, bool ok)> _sky = new Dictionary<(CCWorkCrane, CCHouseBuild, int), (float, bool)>();
        private static readonly RaycastHit[] s_hits = new RaycastHit[32];
        private static readonly Collider[] s_footOver = new Collider[32];

        /// <summary>Достаёт ли кран (вылет, поддон с таким грузом), входит ли деталь в зону этого крана, открыто ли небо И свободен ли контур детали от техники.</summary>
        private bool CraneGets(CCWorkCrane crane, CCHouseBuild site, CCHouseBuild.Piece p) =>
            crane.Reaches(Top(p)) && crane.HasPallet(p.Cargo) && InCraneZone(crane, p) && SkyClear(crane, site, p);

        /// <summary>v172: проверяет, что на месте будущей колонны/балки/плиты НЕ припаркована машина (самосвал, автокран, бульдозер и т.п.).</summary>
        private static bool FootprintClear(CCHouseBuild.Piece p)
        {
            Vector3 half = p.Bounds.extents * 0.88f;
            half.x = Mathf.Max(0.35f, half.x);
            half.y = Mathf.Max(0.35f, half.y);
            half.z = Mathf.Max(0.35f, half.z);
            int n = Physics.OverlapBoxNonAlloc(p.Bounds.center, half, s_footOver, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Collider c = s_footOver[i];
                if (c == null || !c.enabled) continue;
                if (c.GetComponentInParent<NetworkVehicle>() != null) return false;
                if (c.GetComponentInParent<CCLiftGear>() != null) return false;
                if (c.GetComponentInParent<ConcreteMixer>() != null) return false;
            }
            return true;
        }

        /// <summary>Над деталью до крюка ничего нет (кроме самого крана, котов и недостроенного-призрачного). Кэш на 3 с.</summary>
        private bool SkyClear(CCWorkCrane crane, CCHouseBuild site, CCHouseBuild.Piece p)
        {
            var key = (crane, site, p.Index);
            float now = Time.time;
            if (_sky.TryGetValue(key, out var v) && now < v.until) return v.ok;
            bool ok = FootprintClear(p);
            // своя клетка не мешает (средняя балка над полом и т.п.) — луч от верха клетки
            float cellTop = site.CellFloor(p.Cell).y + (site.House != null ? site.House.Height * Mathf.Abs(site.House.transform.lossyScale.y) : 3f);
            float from = Mathf.Max(p.Bounds.max.y, cellTop) + 0.25f;
            float to = crane.HookTopY - 0.5f;
            if (ok && to > from)
            {
                foreach (Vector3 o in new[] { Vector3.zero, new Vector3(0.6f, 0f, 0f), new Vector3(-0.6f, 0f, 0f), new Vector3(0f, 0f, 0.6f), new Vector3(0f, 0f, -0.6f) })
                {
                    Vector3 start = new Vector3(p.Bounds.center.x, from, p.Bounds.center.z) + o;
                    int n = Physics.RaycastNonAlloc(start, Vector3.up, s_hits, to - from, ~0, QueryTriggerInteraction.Ignore);
                    for (int i = 0; i < n; i++)
                    {
                        Collider c = s_hits[i].collider;
                        if (c == null || !c.enabled || c is CharacterController) continue;
                        if (c.GetComponentInParent<CCWorkCrane>() != null || c.GetComponentInParent<CCCrewCat>() != null) continue;
                        Rigidbody rb = c.attachedRigidbody;
                        if (rb != null && !rb.isKinematic) continue;                                   // предметы, игроки — не крыша
                        ok = false; break;
                    }
                    if (!ok) break;
                }
            }
            _sky[key] = (now + 3f, ok);
            return ok;
        }

        // ───────── v115: стеклянный фасад краном, альпинист снаружи ─────────

        /// <summary>Деталь, которую ставит кран: каркас (колонны, балки, пол, плиты) и стеклянные панели фасада (наружная сторона).</summary>
        private static bool Craneable(CCHouseBuild site, CCHouseBuild.Piece p) => Structural(p) || FacadeGlass(site, p);

        private static bool FacadeGlass(CCHouseBuild site, CCHouseBuild.Piece p) =>
            p.Stage == CCPieceStage.Walls && p.Cargo == CCCargo.Glass && p.Side >= 0 && p.Side <= 3 && site.Exterior(p.Cell, p.Side);

        /// <summary>Стеклянная панель фасада: один — внутри, со стремянки у верха панели; второй — альпинист:
        /// залезает на плиту своей клетки у края, пристёгивается и спускается снаружи к низу панели (не ниже своего этажа).</summary>
        private static void FacadeGlassSpots(CCHouseBuild site, CCHouseBuild.Piece p, float floor, ref SpotPlan a, ref SpotPlan b)
        {
            if (!FacadeGlass(site, p) || !site.SlabStands(p.Cell)) return;
            int s = p.Side;
            float half = site.HalfPitch;
            float H = site.House != null ? site.House.Height * Mathf.Abs(site.House.transform.lossyScale.y) : 3f;
            Vector3 cc = site.CellFloor(p.Cell);
            float rf = cc.y;                                                                  // v120: настоящий пол клетки (floor — пол котов, может быть выше)
            Vector3 dir = site.SideDir(s);
            Vector3 wall = AtY(p.Bounds.center, floor);
            // точка на центре стены (по длине), у края клетки
            Vector3 edge = cc + dir * half;
            Vector3 along = Vector3.ProjectOnPlane(wall - cc, dir);
            Vector3 mid = edge + along;
            if (!TopPoint(mid - dir * 0.55f, rf + H, out Vector3 anchor)) return;
            if (!BasePoint(mid - dir * 0.9f + Vector3.Cross(Vector3.up, dir) * 0.5f, floor, out Vector3 climb)) return;
            Vector3 over = AtY(mid + dir * 0.3f, anchor.y);
            Vector3 down = AtY(mid + dir * 0.4f, Mathf.Max(rf + 0.3f, p.Bounds.min.y + 0.3f));          // низ панели, не ниже своего этажа
            b = new SpotPlan { Top = true, Rope = true, Spot = anchor, Base = climb, Beam = new[] { over, down }, Note = " (альпинист, снаружи)" };
            // внутри — у верха панели со стремянки (стремянку прораб найдёт сам)
            a = new SpotPlan { Spot = AtY(mid - dir * 0.7f - Vector3.Cross(Vector3.up, dir) * 0.4f, Mathf.Max(floor, p.Bounds.max.y - CatReach - 0.3f)), Note = " (внутри, верх панели)" };
        }

        // ───────── v117: порядок работ — снизу вверх, этаж за этажом; стекло — когда каркас этажа готов ─────────

        private sealed class LevelInfo { public int Y = int.MaxValue; public bool FrameDone; public int Left; public float Since; }
        private readonly Dictionary<CCHouseBuild, HashSet<int>> _stuckLevels = new Dictionary<CCHouseBuild, HashSet<int>>();
        private readonly Dictionary<CCHouseBuild, LevelInfo> _level = new Dictionary<CCHouseBuild, LevelInfo>();
        private readonly Dictionary<CCCrewCat, int> _hang = new Dictionary<CCCrewCat, int>();
        private readonly Dictionary<CCWorkCrane, int> _hangNext = new Dictionary<CCWorkCrane, int>();
        private float _nextWhy;
        private string _idleReason = "";

        /// <summary>Текущий этаж стройки: самый нижний, где осталось что-то, что кран может поставить. Каркас этажа готов — можно стекло.</summary>
        /// <summary>v126: коты, которые не могут дойти до точки сбора на крыше (стоят на «островке» навмеша) — для панели F9.</summary>
        internal string CutOff = "";

        private void CheckIslands()
        {
            if (_np == null) _np = new NavMeshPath();
            var sb = new System.Text.StringBuilder();
            int n = 0;
            foreach (CCBrigade b in Brigades)
            {
                if (b == null || b.Site == null) continue;
                // v132: связь с точкой сбора СВОЕЙ бригады (если есть), иначе с центром крыши
                Vector3 home = b.RestPoint != null ? b.RestPoint.position : b.Site.Arena.Ok ? b.Site.Arena.Rest : b.Site.transform.position;
                if (!NavMesh.SamplePosition(home, out NavMeshHit rh, 2f, NavMesh.AllAreas)) { sb.Append("   ⚠ у точки сбора «").Append(b.Name).Append("» нет навмеша\n"); continue; }
                foreach (CCCrewCat c in b.Cats)
                {
                    if (c == null || !c.OnMesh) continue;
                    if (NavMesh.CalculatePath(c.Position, rh.position, NavMesh.AllAreas, _np) && _np.status == NavMeshPathStatus.PathComplete) continue;
                    n++;
                    // v129: свободный кот на «островке» — перебраться к ближайшей точке большой крыши (путь ОТ точки сбора к коту — его конец)
                    CatState cst = S(c);
                    if (cst.Job == null && !c.Busy && Time.time >= cst.HopAt && NavMesh.CalculatePath(rh.position, c.Position, NavMesh.AllAreas, _np) && _np.corners.Length > 0)
                    {
                        cst.HopAt = Time.time + 12f;                                                // v133: не чаще раза в 12 с (раньше «шатались» каждые 2 с)
                        Vector3 exit = _np.corners[_np.corners.Length - 1];
                        float d = Vector3.Distance(exit, c.Position);
                        Vector3 side = Quaternion.Euler(0f, (c.GetInstanceID() & 7) * 45f, 0f) * Vector3.forward * 0.7f;   // v130: не все в одну точку
                        if (NavMesh.SamplePosition(exit + side, out NavMeshHit eh, 0.8f, NavMesh.AllAreas) && Mathf.Abs(eh.position.y - exit.y) < 0.4f) exit = eh.position;
                        if (d > 0.3f && d < 8f && Mathf.Abs(exit.y - c.Position.y) < 1.5f && !Occupied(exit, c)) { c.ServerHopTo(exit); cst.Sup = Sup.None; cst.SupUntil = 0f; }
                        else
                        {
                            // v133: перебраться некуда — поставить у точки сбора (на её кусок навмеша)
                            c.ServerPlace(CCArena.CatSpot(rh.position, Mathf.Max(0, b.Cats.IndexOf(c)), Mathf.Max(1, b.Cats.Count)));
                            cst.Sup = Sup.None; cst.SupUntil = 0f;
                            Debug.Log($"[Прораб] {c.name} отрезан от точки сбора — переставлен к ней", this);
                        }
                    }
                    if (sb.Length < 600) sb.Append("   ⚠ ").Append(c.name).Append(" отрезан от точки сбора (островок навмеша) ").Append(c.Position.ToString("F1")).Append('\n');
                }
            }
            CutOff = n > 0 ? $"Отрезаны от крыши: {n}\n{sb}" : sb.ToString();
        }

        private void UpdateLevels()
        {
            CheckIslands();
            var sites = new HashSet<CCHouseBuild>();
            foreach (CCBrigade b in Brigades) if (b.Site != null && b.Site.IsServerInitialized) sites.Add(b.Site);
            foreach (CCHouseBuild site in sites)
            {
                var lv = new LevelInfo();
                // v119: пол, на котором стоят коты (крыша-арена). Всё, что целиком ниже него, котам сверху не достать:
                // в режиме «только монтаж» это «достраивается изнутри» само, по порядку (иначе этаж выше ждал бы вечно).
                // Плита нижнего этажа — это и есть пол котов: её ставит кран, коты — на соседних плитах.
                site.EnsureArena();
                if (ModuleOnly && site.Arena.Ok && AutoBelow)
                {
                    // v133: «ниже пола котов» — по номеру этажа (BelowCats), а не по высоте детали.
                    // Каркас и плиту дыры в полу котов ставит кран; само достраивается только то, что под готовой крышей.
                    int auto = 0;
                    for (int i = 0; i < site.Pieces.Count; i++)
                    {
                        CCHouseBuild.Piece p = site.Pieces[i];
                        if (p.Built || !BelowCats(site, p) || site.Claimed(i) || !site.Ready(i)) continue;
                        if (p.Stage == CCPieceStage.Walls || p.Stage == CCPieceStage.Services) continue;   // v135: рамы и стены сами не появляются
                        if (site.ServerComplete(i, null)) auto++;
                    }
                    if (auto > 0 && Log) Debug.Log($"[Прораб] «{site.name}»: ниже пола котов достроено изнутри: {auto}", site);
                }
                // 1) нижний этаж, где есть деталь, которую кран может поставить ПРЯМО СЕЙЧАС (v133: готова по порядку)
                if (!_stuckLevels.TryGetValue(site, out HashSet<int> stuck)) _stuckLevels[site] = stuck = new HashSet<int>();
                for (int i = 0; i < site.Pieces.Count; i++)
                {
                    CCHouseBuild.Piece p = site.Pieces[i];
                    if (StrictFloors)
                    {
                        // v139: строго по этажам — пока на нижнем этаже есть хоть одна деталь, которую кран может поставить, выше не идём
                        if (p.Built || BelowCats(site, p) || p.Cell.y >= lv.Y || !Craneable(site, p) || !AnyCraneGets(site, p)) continue;
                    }
                    else if (p.Built || BelowCats(site, p) || p.Cell.y >= lv.Y || stuck.Contains(p.Cell.y) || !Craneable(site, p) || Skipped(site, i) || !site.Ready(i) || !AnyCraneGets(site, p)) continue;
                    lv.Y = p.Cell.y;
                }
                // v120: этаж «застрял» (45 с ничего не ставят и никто на нём не работает) — пропустить его, работать выше
                for (int i = 0; i < site.Pieces.Count; i++) if (!site.Pieces[i].Built && site.Pieces[i].Cell.y == lv.Y) lv.Left++;
                bool working = false;
                foreach (Job q in _jobs) if (q.Kind == Kind.Install && q.Site == site && q.Piece >= 0 && site.Pieces[q.Piece].Cell.y == lv.Y) { working = true; break; }
                if (_level.TryGetValue(site, out LevelInfo old) && old.Y == lv.Y && old.Left == lv.Left) lv.Since = old.Since;   // v121: считаем только реально поставленное
                else lv.Since = Time.time;
                if (StrictFloors)
                {
                    // v139: этаж не пропускаем; долго нет движения — только сказать, что мешает
                    if (lv.Y != int.MaxValue && Time.time - lv.Since > 120f && Time.time >= _nextStall)
                    {
                        _nextStall = Time.time + 60f;
                        int ready = 0, skipped = 0;
                        for (int i = 0; i < site.Pieces.Count; i++)
                        {
                            CCHouseBuild.Piece p = site.Pieces[i];
                            if (p.Built || p.Cell.y != lv.Y || !Craneable(site, p) || BelowCats(site, p)) continue;
                            if (site.Ready(i)) ready++;
                            if (Skipped(site, i) || NoStand(site, i)) skipped++;
                        }
                        Debug.LogWarning($"[Прораб] «{site.name}»: этаж {lv.Y} — 2 мин без новой детали (осталось {lv.Left}, готовы к монтажу {ready}, временно отложены {skipped}: коты не смогли встать). Выше не иду, пока этот этаж не готов", site);
                    }
                }
                else if (lv.Y != int.MaxValue && Time.time - lv.Since > (working ? 90f : 45f))
                {
                    stuck.Add(lv.Y);
                    Debug.LogWarning($"[Прораб] «{site.name}»: этаж {lv.Y} — 45 с без движения (осталось {lv.Left}, коты не могут подойти). Иду выше; оставшееся там — руками/потом", site);
                }
                // 2) каркас этого этажа готов?
                lv.FrameDone = true;
                for (int i = 0; i < site.Pieces.Count; i++)
                {
                    CCHouseBuild.Piece p = site.Pieces[i];
                    if (p.Built || p.Cell.y != lv.Y || !Structural(p) || BelowCats(site, p) || Skipped(site, i) || !AnyCraneGets(site, p)) continue;
                    lv.FrameDone = false; break;
                }
                _level[site] = lv;
            }
        }

        private bool AnyCraneGets(CCHouseBuild site, CCHouseBuild.Piece p)
        {
            foreach (CCWorkCrane cr in CCWorkCrane.All)
                if (cr != null && cr.IsServerInitialized && CraneGets(cr, site, p)) return true;
            return false;
        }

        /// <summary>v169/v176: рабочий этаж конкретно для ЭТОГО крана и ЭТОЙ бригады (с учётом её зоны X/Z).</summary>
        private int CraneFloorY(CCWorkCrane cr, CCHouseBuild site, CCBrigade b = null)
        {
            int minY = int.MaxValue;
            for (int i = 0; i < site.Pieces.Count; i++)
            {
                CCHouseBuild.Piece p = site.Pieces[i];
                if (p.Built || BelowCats(site, p) || !Structural(p) || Skipped(site, i) || NoStand(site, i) || !site.Ready(i)) continue;
                if (!InBrigadeZone(b, p)) continue;
                if (!CraneGets(cr, site, p)) continue;
                if (p.Cell.y < minY) minY = p.Cell.y;
            }
            return minY;
        }

        private bool CraneLevelOk(CCWorkCrane cr, CCHouseBuild site, CCHouseBuild.Piece p, CCBrigade b = null)
        {
            if (BelowCats(site, p)) return false;
            if (!InBrigadeZone(b, p)) return false;
            if (b != null && b.PreferredFloor >= 0)
            {
                // v175: высотная бригада работает строго на своём ярусе уголков (например Y=2 на высоте +10.4 м, затем Y=3), не спускаясь вниз!
                if (p.Cell.y == b.PreferredFloor) return !FacadeGlass(site, p);
                // если на PreferredFloor в зоне этой бригады не осталось готовых деталей — переходим на этаж выше
                bool anyOnPref = false;
                for (int i = 0; i < site.Pieces.Count; i++)
                {
                    CCHouseBuild.Piece q = site.Pieces[i];
                    if (q.Built || q.Cell.y != b.PreferredFloor || !Structural(q) || Skipped(site, i) || NoStand(site, i) || !site.Ready(i)) continue;
                    if (InBrigadeZone(b, q) && CraneGets(cr, site, q)) { anyOnPref = true; break; }
                }
                if (anyOnPref) return false;
                if (p.Cell.y == b.PreferredFloor + 1) return !FacadeGlass(site, p);
                return false;
            }
            int minY = CraneFloorY(cr, site, b);
            if (minY == int.MaxValue) return LevelOk(site, p);
            if (p.Cell.y != minY) return false;
            return !FacadeGlass(site, p);
        }

        /// <summary>Можно ли сейчас за эту деталь: её этаж — текущий; стекло — только когда каркас этажа готов.</summary>
        private bool LevelOk(CCHouseBuild site, CCHouseBuild.Piece p)
        {
            if (!_level.TryGetValue(site, out LevelInfo lv)) return true;
            if (p.Cell.y != lv.Y) return false;
            if (BelowCats(site, p)) return false;
            return !FacadeGlass(site, p) || lv.FrameDone;
        }

        // ───────── v133: пол котов — по номеру этажа ─────────

        /// <summary>Этаж под полом котов: F − 1, где F — этаж арены (коты стоят на его крыше = плите этажа F − 1).</summary>
        private static bool AtCatLevel(CCHouseBuild site, CCHouseBuild.Piece p) =>
            site != null && site.Arena.Ok && p.Cell.y == site.Arena.Floor - 1;

        /// <summary>В клетке ещё нет плиты (она в чертеже и не положена) — это дыра в полу котов.</summary>
        private static bool SlabMissing(CCHouseBuild site, Vector3Int c)
        {
            foreach (CCHouseBuild.Piece q in site.CellPieces(c)) if (q.Stage == CCPieceStage.Slab && !q.Built) return true;
            return false;
        }

        /// <summary>v133: деталь ниже пола котов — краном её не поставить, «достраивается изнутри» сама.
        /// Исключение: каркас (колонны, балки) и плита клетки-дыры в полу котов — над ними открытое небо, их ставит кран
        /// (средняя балка под плитой — тоже краном, потом плита).</summary>
        private static bool BelowCats(CCHouseBuild site, CCHouseBuild.Piece p)
        {
            if (site == null || !site.Arena.Ok) return false;
            int F = site.Arena.Floor;
            if (p.Cell.y >= F) return false;
            if (p.Cell.y == F - 1 && (p.Stage == CCPieceStage.Columns || p.Stage == CCPieceStage.Beams || p.Stage == CCPieceStage.Slab) && SlabMissing(site, p.Cell))
                return false;
            if (p.Cell.y == F - 1 && FacadeGlass(site, p)) return false;                           // v135: рама фасада под краем крыши — тоже краном
            return true;
        }

        /// <summary>v133: на какой высоте стоят коты у клетки: её пол, но не ниже пола котов (под ними — внутренности дома).</summary>
        private static float StandFloor(CCHouseBuild site, Vector3Int cell)
        {
            float f = site.CellFloor(cell).y;
            if (site.Arena.Ok && f < site.Arena.Rest.y - 0.5f) f = site.Arena.Rest.y;
            return f;
        }

        /// <summary>Куда стянуться ждущим: следующая деталь крана на текущем этаже (её пол), иначе последняя поставленная, иначе точка сбора.</summary>
        private Vector3 NextWorkPoint(CCBrigade b, CCWorkCrane crane, out float clear)
        {
            clear = 2.6f;
            CCHouseBuild site = b.Site;
            if (site != null && site.IsServerInitialized)
            {
                Vector3 from = (b.PreferredFloor >= 0 || !_focus.TryGetValue(crane, out Vector3 ff)) ? BrigadeHome(b) : ff;
                int i = site.ServerPickNearest(from, p => Craneable(site, p) && CraneLevelOk(crane, site, p, b) && CraneGets(crane, site, p));
                if (i >= 0)
                {
                    CCHouseBuild.Piece p = site.Pieces[i];
                    if (AtCatLevel(site, p)) clear = site.HalfPitch + 1.2f;                 // v133: деталь — в дыре пола: ждать за её краем
                    return AtY(p.Bounds.center, StandFloor(site, p.Cell));                  // v133: не внутри дома под крышей
                }
                if (b.PreferredFloor < 0 && _focus.TryGetValue(crane, out ff)) return ff;
            }
            return BrigadeHome(b);
        }

        /// <summary>Своё место ожидания у крана (номер), чтобы не стояли кучей.</summary>
        private int HangSlot(CCWorkCrane crane, CCCrewCat c)
        {
            if (_hang.TryGetValue(c, out int s)) return s;
            _hangNext.TryGetValue(crane, out int n);
            _hang[c] = n; _hangNext[crane] = n + 1;
            return n;
        }

        /// <summary>Раз в 5 с: кран без дела при свободных котах — почему (в F9 и раз в 20 с в консоль).</summary>
        private float _nextWhyLog;
        private void WhyIdle(float now)
        {
            if (now < _nextWhy) return;
            _nextWhy = now + 5f;
            if (_jobs.Count > 0) { _idleReason = ""; return; }
            var summary = new System.Text.StringBuilder();
            bool doLog = now >= _nextWhyLog;
            if (doLog) _nextWhyLog = now + 20f;
            foreach (CCWorkCrane cr in CCWorkCrane.All)
            {
                if (cr == null || !cr.IsServerInitialized || ActiveInstall(cr) != null) continue;
                bool anyJob = false;
                foreach (Job q in _jobs) if (q.Crane == cr) { anyJob = true; break; }
                if (anyJob) continue;
                CCHouseBuild site = cr.Site;
                if (site == null) foreach (CCBrigade b in Brigades) if (b != null && b.Site != null) { site = b.Site; break; }
                if (site == null || !site.IsServerInitialized) continue;
                int ready = 0, level = 0, reach = 0, pallet = 0, sky = 0, blocked = 0, noStand = 0;
                _level.TryGetValue(site, out LevelInfo lv);
                for (int i = 0; i < site.Pieces.Count; i++)
                {
                    CCHouseBuild.Piece p = site.Pieces[i];
                    if (p.Built || !Craneable(site, p) || !site.Ready(i)) continue;
                    ready++;
                    if (!LevelOk(site, p)) { level++; continue; }
                    if (!cr.Reaches(Top(p))) { reach++; continue; }
                    if (!cr.HasPallet(p.Cargo)) { pallet++; continue; }
                    if (!SkyClear(cr, site, p)) { sky++; continue; }
                    if (NoStand(site, i)) { noStand++; continue; }
                    if (site.Claimed(i)) { blocked++; continue; }
                }
                string msg = $"«{cr.name}»: готовых {ready} (не этаж {level}, вне вылета {reach}, нет поддона {pallet}, перекрыто {sky}, нет места {noStand}) · этаж {(lv != null && lv.Y != int.MaxValue ? lv.Y.ToString() : "—")} / арена {(site.Arena.Ok ? site.Arena.Floor.ToString() : "—")}";
                if (summary.Length > 0) summary.Append(" | ");
                summary.Append(msg);
                if (doLog) Debug.Log("[Прораб] простой — " + msg, cr);
            }
            _idleReason = summary.ToString();
        }

        // ───────── v121: коты-универсалы — общий пул на все краны ─────────

        /// <summary>Ближайшая к want точка, до которой кот ТОЧНО дойдёт: целиком путь — сама точка, иначе — конец неполного пути.</summary>
        private Vector3 ClosestReach(Vector3 from, Vector3 want, float floorY)
        {
            if (_np == null) _np = new NavMeshPath();
            if (!NavMesh.SamplePosition(from, out NavMeshHit fh, 2f, NavMesh.AllAreas)) return new Vector3(want.x, floorY, want.z);
            Vector3 tgt = want; bool have = false;
            foreach (float r in new[] { 0.6f, 1.5f, 3f, 6f })
            {
                if (!NavMesh.SamplePosition(new Vector3(want.x, floorY + 0.1f, want.z), out NavMeshHit h, r, NavMesh.AllAreas)) continue;
                if (Mathf.Abs(h.position.y - floorY) > 1.2f) continue;
                tgt = h.position; have = true; break;
            }
            if (!have) tgt = new Vector3(want.x, floorY, want.z);
            if (NavMesh.CalculatePath(fh.position, tgt, NavMesh.AllAreas, _np) && _np.corners.Length > 0)
                return _np.status == NavMeshPathStatus.PathComplete ? tgt : _np.corners[_np.corners.Length - 1];
            return fh.position;
        }

        private int JobsOn(CCWorkCrane cr)
        {
            int n = 0;
            foreach (Job q in _jobs) if (q.Kind == Kind.Install && q.Crane == cr) n++;
            return n;
        }

        /// <summary>Все строители — один пул. Каждому крану — по очереди пара ближайших свободных котов (один ставит, одна пара ждёт),
        /// остальные — подсобка у ближайшего работающего крана. Инструменты под деталь берут в ящике сами (роль меняется по ходу).</summary>
        private readonly HashSet<CCWorkCrane> _sped = new HashSet<CCWorkCrane>();

        /// <summary>Общее для обоих режимов: краны быстрее, аппарат/инструмент не тянется через стройку.</summary>
        private void AssignFixedPre()
        {
            foreach (CCWorkCrane cr in CCWorkCrane.All)
                if (cr != null && CraneSpeed > 1.01f && _sped.Add(cr))
                { cr.SlewSpeed *= CraneSpeed; cr.TrolleySpeed *= CraneSpeed; cr.HoistSpeed *= CraneSpeed; cr.WaitCat = Mathf.Min(cr.WaitCat, 4f); }
            foreach (var kv in _cats)
            {
                CCCrewCat c = kv.Key;
                if (c == null) continue;
                // v165: не телепортируем сварочник в лапу, пока кот держит болгарку/молоток или варит с балки в 6 м от аппарата!
                if (c.BoxPlaced && c.Tool == CCTool.Welder && (c.BoxAt - c.Position).sqrMagnitude > 14f * 14f) c.ServerBoxUp();
                if (c.ToolLying != CCTool.None && (c.ToolLyingAt - c.Position).sqrMagnitude > 10f * 10f) c.ServerToolUp();
            }
        }

        private void AssignAll(float now)
        {
            if (FixedCrews) { AssignFixedPre(); AssignFixed(now); return; }
            foreach (var kv in _cats)                                                       // v128: аппарат/инструмент дальше 4.5 м — забрать (кабель не тянется через стройку)
            {
                CCCrewCat c = kv.Key;
                if (c == null) continue;
                if (c.BoxPlaced && (c.BoxAt - c.Position).sqrMagnitude > 4.5f * 4.5f) c.ServerBoxUp();
                if (c.ToolLying != CCTool.None && (c.ToolLyingAt - c.Position).sqrMagnitude > 6f * 6f) c.ServerToolUp();
            }
            foreach (CCWorkCrane cr in CCWorkCrane.All)                                   // v124: краны побыстрее (один раз)
                if (cr != null && CraneSpeed > 1.01f && _sped.Add(cr))
                { cr.SlewSpeed *= CraneSpeed; cr.TrolleySpeed *= CraneSpeed; cr.HoistSpeed *= CraneSpeed; cr.WaitCat = Mathf.Min(cr.WaitCat, 4f); }
            var free = new List<CCCrewCat>();
            var brOf = new Dictionary<CCCrewCat, CCBrigade>();
            foreach (CCBrigade b in Brigades)
            {
                if (b == null) continue;
                if (b.Role == CCCrewRole.Masons) { AssignMasons(b, now); continue; }            // v140
                if (b.Role != CCCrewRole.Builders) { Assign(b, now); continue; }                // подносчики — перекур
                foreach (CCCrewCat c in b.Cats)
                {
                    if (c == null || !c.IsServerInitialized) continue;
                    CatState s = S(c);
                    if (s.Job != null) continue;
                    if (c.Attached) { c.Status = "спускается на подъёмнике"; continue; }
                    if (now < s.RestUntil) { c.ServerSetActivity(CCCrewActivity.Rest); c.Status = "перекур"; continue; }
                    free.Add(c); brOf[c] = b;
                }
            }
            var cranes = new List<CCWorkCrane>();
            foreach (CCWorkCrane cr in CCWorkCrane.All) if (cr != null && cr.IsServerInitialized) cranes.Add(cr);
            bool made = true;
            while (made && free.Count >= 2 && cranes.Count > 0)
            {
                made = false;
                cranes.Sort((x, y) => JobsOn(x).CompareTo(JobsOn(y)));                        // сперва краны, где меньше работы
                foreach (CCWorkCrane cr in cranes)
                {
                    if (JobsOn(cr) >= 2) continue;
                    Job j = InstallFor(cr, free, brOf);
                    if (j == null) continue;
                    free.Remove(j.Lead); free.Remove(j.Help);
                    BeginJob(j, now);
                    made = true; break;
                }
            }
            foreach (CCCrewCat c in free)
            {
                CCWorkCrane sc = SupportCrane(c, cranes, brOf[c]);
                if (sc != null) Support(brOf[c], c, sc, now);
                else Idle(brOf[c], c, now);
            }
        }

        private readonly Dictionary<(CCHouseBuild, int), float> _noStand = new Dictionary<(CCHouseBuild, int), float>();
        private readonly Dictionary<CCBrigade, float> _nextTry = new Dictionary<CCBrigade, float>();

        private bool NoStand(CCHouseBuild site, int i) => _noStand.TryGetValue((site, i), out float t) && Time.time < t;

        /// <summary>v128/v174: деталь + пара, которая ТОЧНО может встать по местам (путь до мест проверен). При 2 бригадах на одном кране — разносим их на разные пролёты (>= 4.8 м), чтобы не мешали друг другу!</summary>
        private Job InstallFor(CCWorkCrane crane, List<CCCrewCat> free, Dictionary<CCCrewCat, CCBrigade> brOf)
        {
            CCHouseBuild site = null;
            foreach (CCCrewCat c in free) if (brOf[c].Site != null) { site = brOf[c].Site; break; }
            if (site == null || !site.IsServerInitialized || site.Finished) return null;
            if (_pre.ContainsKey(crane)) return AdoptPrefetch(crane, free, brOf);                    // v139: кран уже привёз следующую
            if (!FixedCrews && JobsOn(crane) == 0 && !crane.InstallFree) { crane.ServerHold(4f); return null; }   // v140: бригада с ролями — кран занят? заказ встанет в очередь
            CCBrigade anyB = brOf[free[0]];
            if (_nextTry.TryGetValue(anyB, out float nt) && Time.time < nt) return null;    // не чаще раза в секунду на бригаду
            _nextTry[anyB] = Time.time + 0.85f;
            // при нескольких бригадах на одном кране каждая бригада тяготеет к своей зоне (RestPoint), чтобы не толкаться!
            Vector3 from = (BrigadesOnCrane(crane) >= 2 && anyB.RestPoint != null) ? anyB.RestPoint.position : Focus(crane);
            var tried = new HashSet<int>();
            for (int pass = 0; pass < 2; pass++)
            {
                bool requireSpread = pass == 0 && BrigadesOnCrane(crane) >= 2;
                for (int attempt = 0; attempt < 4; attempt++)
                {
                    int piece = site.ServerPickNearest(from, p => !tried.Contains(p.Index) && Craneable(site, p) && !Skipped(site, p.Index) && !NoStand(site, p.Index) &&
                                                                CraneLevelOk(crane, site, p, anyB) && !Blocked(anyB, site, p.Index) && CraneGets(crane, site, p) &&
                                                                (!requireSpread || !TooCloseToOtherJob(site, p, anyB)));
                    if (piece < 0) break;
                    tried.Add(piece);
                    CCHouseBuild.Piece pc = site.Pieces[piece];
                    var cand = new List<CCCrewCat>(free);
                    cand.Sort((x, y) => (x.Position - pc.Bounds.center).sqrMagnitude.CompareTo((y.Position - pc.Bounds.center).sqrMagnitude));
                    if (cand.Count > 3) cand.RemoveRange(3, cand.Count - 3);
                    Job job = null;
                    foreach (CCCrewCat lead in cand)
                    {
                        foreach (CCCrewCat help in cand)
                        {
                            if (help == lead) continue;
                            var t = new Job { Kind = Kind.Install, B = brOf[lead], Site = site, Piece = piece, Lead = lead, Help = help, Crane = crane, Cargo = pc.Cargo };
                            if (!PlanStands(t, out SpotPlan a, out SpotPlan b)) continue;
                            t.HasPlan = true; t.PA = a; t.PB = b;
                            job = t; break;
                        }
                        if (job != null) break;
                    }
                    if (job == null)
                    {
                        _noStand[(site, piece)] = Time.time + 8f;
                        if (Log) Debug.Log($"[Прораб] {pc.Label}: ни одна пара рядом не может встать к ней — пропускаю на 8 с", this);
                        continue;
                    }
                    if (!site.ServerClaim(piece, job)) continue;
                    if (!FixedCrews && JobsOn(crane) == 0 && crane.InstallFree && crane.ServerBeginInstall(site, piece)) job.Begun = true;
                    crane.ServerHold(6f);
                    return job;
                }
            }
            return null;
        }

        // ───────── v128: места — только достижимые ─────────

        private bool PathOK(CCCrewCat c, Vector3 p)
        {
            if (_np == null) _np = new NavMeshPath();
            // v171: если кот сейчас не на навмеше (сходит с балки/лестницы) — сначала берём его точку схода ClimbBase!
            NavMeshHit fh;
            bool hasStart = c.OnMesh
                ? (NavMesh.SamplePosition(c.Position, out fh, 1.5f, NavMesh.AllAreas) || NavMesh.SamplePosition(c.ClimbBase, out fh, 2.5f, NavMesh.AllAreas))
                : (NavMesh.SamplePosition(c.ClimbBase, out fh, 2.5f, NavMesh.AllAreas) || NavMesh.SamplePosition(c.Position, out fh, 2.5f, NavMesh.AllAreas));
            if (!hasStart && !NavMesh.SamplePosition(c.Position, out fh, 8f, NavMesh.AllAreas))
                return false;
            return NavMesh.CalculatePath(fh.position, p, NavMesh.AllAreas, _np) && _np.status == NavMeshPathStatus.PathComplete;
        }

        /// <summary>v138: точка уже занята местом другого кота в задании (монтажники, сварщик) — ближе 0.9 м.</summary>
        private bool SpotTaken(Vector3 p, CCCrewCat self)
        {
            foreach (Job q in _jobs)
                foreach (Reach r in new[] { q.RL, q.RH })
                {
                    if (r == null || r.Cat == null || r.Cat == self) continue;
                    Vector3 d = r.Spot - p; d.y = 0f;
                    if (d.sqrMagnitude < 0.9f * 0.9f && Mathf.Abs(r.Spot.y - p.y) < 1f) return true;
                }
            return false;
        }

        /// <summary>Где встать у конца детали: на верху соседней плиты или на полу, не дальше 5.5 м, куда кот точно дойдёт, не в точку напарника.</summary>
        private bool FindStand(CCCrewCat c, Vector3 end, float[] heights, Vector3 avoid, out Vector3 stand)
        {
            stand = end;
            float[] rr = { 0f, 0.7f, 1.4f, 2.2f, 3.2f };
            foreach (float hy in heights)
                foreach (float r in rr)
                {
                    int n = r <= 0f ? 1 : 8;
                    for (int i = 0; i < n; i++)
                    {
                        Vector3 pt = end + Quaternion.Euler(0f, i * 45f, 0f) * Vector3.forward * r;
                        pt.y = hy;
                        if (!NavMesh.SamplePosition(pt, out NavMeshHit h, 0.7f, NavMesh.AllAreas)) continue;
                        if (Mathf.Abs(h.position.y - hy) > 1.0f) continue;
                        if ((h.position - avoid).sqrMagnitude < 1.1f * 1.1f) continue;
                        if (SpotTaken(h.position, c)) continue;                                   // v138: место уже чьё-то
                        if (!PathOK(c, h.position)) continue;
                        stand = h.position; return true;
                    }
                }
            return false;
        }

        /// <summary>Места пары: особые (плита соседа, по балке, верёвка) — если до их основания есть путь; иначе — ближайшая достижимая
        /// точка у конца детали (высоко — со стремянки прямо над ней). false — кому-то из пары встать некуда.</summary>
        private bool PlanStands(Job j, out SpotPlan a, out SpotPlan b)
        {
            PlanSpots(j, out a, out b);
            if (FixedCrews && ModuleOnly)                                                    // v131: простые коты — только места по навмешу
            { a.Top = false; a.Rope = false; a.Beam = null; b.Top = false; b.Rope = false; b.Beam = null; }
            CCHouseBuild.Piece p = j.Site.Pieces[j.Piece];
            float floor = FloorY(j);
            float[] hs = StandHeights(p, floor);
            bool okA = FixStand(j.Lead, ref a, p, hs, new Vector3(1e6f, 1e6f, 1e6f));
            bool okB = j.Help == null || FixStand(j.Help, ref b, p, hs, okA ? (a.Top ? a.Base : a.Spot) : new Vector3(1e6f, 1e6f, 1e6f));
            return okA && okB;
        }

        private bool FixStand(CCCrewCat c, ref SpotPlan sp, CCHouseBuild.Piece p, float[] hs, Vector3 avoid)
        {
            if (sp.Top)
            {
                if (PathOK(c, sp.Base)) return true;
                sp.Top = false; sp.Rope = false; sp.Beam = null; sp.Note = "";
            }
            Vector3 end = sp.Alt;
            if (!FindStand(c, end, hs, avoid, out Vector3 st)) return false;
            if (FixedCrews && ModuleOnly) { sp.Spot = st; sp.Direct = true; return true; } // v132: простые коты — прямо в эту точку
            float need = p.Bounds.min.y - CatReach;                                        // откуда руки достают низ детали
            sp.Spot = st.y < need - 0.45f ? new Vector3(st.x, need, st.z) : st;            // высоко — стремянка над этой точкой
            return true;
        }

        /// <summary>Кот на своём месте: дошёл и стоит не дальше 2 м от точки (или на стремянке/наверху/на балке).</summary>
        private bool AtPlace(CCCrewCat c, Reach r)
        {
            if (c == null) return false;
            if (r == null) return true;
            if (!r.Done) return false;
            if (r.Top || r.Gear != null || c.OnBeam || c.OnRope || c.Attached) return true;
            Vector3 d = c.Position - r.Spot; d.y = 0f;
            float tol = FixedCrews ? 1.6f : 2f;                                                   // v135: у стыка, а не «где-то рядом»
            return d.sqrMagnitude < tol * tol;
        }

        /// <summary>Кот пары не на месте — поменять на ближайшего свободного, который туда точно дойдёт (не больше 3 замен на деталь).</summary>
        private void TrySwap(Job j, bool lead, float now)
        {
            if (j.Swaps >= 3 || (now - j.WaitFrom) < 6f) return;                            // сперва дать дойти
            CCCrewCat old = lead ? j.Lead : j.Help;
            Reach r = lead ? j.RL : j.RH;
            if (r != null && !r.Done) return;
            CCHouseBuild.Piece p = j.Site.Pieces[j.Piece];
            float floor = FloorY(j);
            float[] hs = StandHeights(p, floor);
            Vector3 end = r != null ? r.Spot : p.Bounds.center;
            Vector3 avoid = lead ? (j.RH != null ? j.RH.Spot : new Vector3(1e6f, 1e6f, 1e6f)) : (j.RL != null ? j.RL.Spot : new Vector3(1e6f, 1e6f, 1e6f));
            if (FixedCrews && ModuleOnly && old != null)
            {
                // v133: в бригаде с ролями не меняем кота на сигнальщика/сварщика — тот же кот идёт в проверенную точку рядом с местом
                if (!FindStand(old, end, hs, avoid, out Vector3 again)) return;
                j.Swaps++;
                if (r != null) EndReach(r);
                Reach rr = new Reach { Cat = old, Spot = again, Base = again, Face = p.Bounds.center, Step = 10, FloorY = floor };
                if (lead) j.RL = rr; else j.RH = rr;
                j.P = Phase.InstSpots; j.HasJ = false; j.RA = j.RB = null;
                old.Status = "переходит на место";
                if (Log) Debug.Log($"[Прораб] {p.Label}: {old.name} не на месте ({Vector3.Distance(old.Position, end):0.0} м) — идёт в {again}", this);
                return;
            }
            CCCrewCat best = null; Vector3 bestStand = end; float bd = 40f * 40f;
            foreach (var kv in _cats)
            {
                CCCrewCat c = kv.Key;
                if (c == null || kv.Value.Job != null || Time.time < kv.Value.RestUntil || c.Attached || !c.OnMesh) continue;
                bool builder = false;
                foreach (CCBrigade b in Brigades) if (b.Role == CCCrewRole.Builders && b.Cats.Contains(c)) { builder = true; break; }
                if (!builder) continue;
                if (FixedCrews && (j.B == null || !j.B.Cats.Contains(c))) continue;                 // v130: подменяет только своя бригада
                float d = (c.Position - end).sqrMagnitude;
                if (d >= bd) continue;
                if (!FindStand(c, end, hs, avoid, out Vector3 st)) continue;
                best = c; bestStand = st; bd = d;
            }
            if (best == null) return;
            j.Swaps++;
            if (r != null) EndReach(r);
            CatState os = S(old);
            os.Job = null; old.Status = "сменили — свободен"; PutToolsAway(old); old.ServerSetActivity(CCCrewActivity.Idle);
            CatState ns = S(best);
            ns.Job = j; ns.Sup = Sup.None; ns.SupUntil = 0f;
            Reach nr = FixedCrews && ModuleOnly
                ? new Reach { Cat = best, Spot = bestStand, Base = bestStand, Face = p.Bounds.center, Step = 10, FloorY = floor }
                : MakeReach(best, bestStand.y < p.Bounds.min.y - CatReach - 0.45f ? new Vector3(bestStand.x, p.Bounds.min.y - CatReach, bestStand.z) : bestStand,
                            p.Bounds.center, floor, NeedsBox(p));
            if (lead) { j.Lead = best; j.RL = nr; } else { j.Help = best; j.RH = nr; }
            j.P = Phase.InstSpots;
            best.Status = "подменяет " + old.name;
            if (Log) Debug.Log($"[Прораб] {p.Label}: {old.name} не на месте — подменяет {best.name}", this);
        }

        /// <summary>Чей кран подсобить: ближайший, где идёт работа; нет — ближайший вообще.</summary>
        private CCWorkCrane SupportCrane(CCCrewCat c, List<CCWorkCrane> cranes, CCBrigade b)
        {
            CCWorkCrane best = null, any = null; float bd = float.MaxValue, ad = float.MaxValue;
            foreach (CCWorkCrane cr in cranes)
            {
                float d = (Focus(cr) - c.Position).sqrMagnitude;
                if (d < ad) { ad = d; any = cr; }
                if (JobsOn(cr) > 0 && d < bd) { bd = d; best = cr; }
            }
            CatState s = S(c);
            // v122: пока подсобное дело не кончилось — тот же кран (раньше коты метались между кранами каждые 0.25 с)
            if (s.Sup != Sup.None && s.SupCrane != null && cranes.Contains(s.SupCrane) && Time.time < s.SupUntil) return s.SupCrane;
            if (s.Sup != Sup.None && s.SupCrane != null && cranes.Contains(s.SupCrane) && (JobsOn(s.SupCrane) > 0 || best == null))
                return s.SupCrane;
            return best != null ? best : any != null ? any : CraneOf(b);
        }

        // ───────── v130: не стоять друг в друге ─────────

        /// <summary>Занята ли точка: другой кот стоит там или идёт туда (ближе 1 м).</summary>
        private bool Occupied(Vector3 p, CCCrewCat self)
        {
            foreach (var kv in _cats)
            {
                CCCrewCat o = kv.Key;
                if (o == null || o == self) continue;
                Vector3 d = o.Position - p; d.y = 0f;
                if (d.sqrMagnitude < 1f && Mathf.Abs(o.Position.y - p.y) < 1f) return true;
                CatState os = kv.Value;
                if (os.Sup != Sup.None) { Vector3 e = os.SupSpot - p; e.y = 0f; if (e.sqrMagnitude < 1f) return true; }
                if (os.Job != null)
                {
                    Reach r = os.Job.Lead == o ? os.Job.RL : os.Job.RH;
                    if (r != null) { Vector3 e = r.Spot - p; e.y = 0f; if (e.sqrMagnitude < 1f) return true; }
                }
            }
            return false;
        }

        /// <summary>Достижимая и свободная точка рядом с want (по кругу, пока не найдётся свободная).</summary>
        private Vector3 FreeSpot(Vector3 want, float floorY, CCCrewCat c, Vector3 face)
        {
            Vector3 first = SnapFloor(want, floorY, c.Position, face);
            if (!Occupied(first, c)) return first;
            for (int k = 1; k <= 8; k++)
            {
                Vector3 w = want + Quaternion.Euler(0f, k * 45f, 0f) * Vector3.forward * (1.1f + 0.3f * (k / 3));
                Vector3 p = SnapFloor(w, floorY, c.Position, face);
                if (!Occupied(p, c)) return p;
            }
            return first;
        }

        // ───────── v130: своя бригада у каждого крана — 4 кота с ролями ─────────
        // [0] монтажник А, [1] монтажник Б — принимают и стыкуют деталь (кувалда, лом, дрель, гвоздепистолет);
        // [2] сигнальщик — ведёт кран, пока деталь едет; [3] сварщик — приходит к поставленной детали и проваривает (аппарат рядом).
        // Остальные (если больше 4) — подсобка. Одна деталь на кран за раз, без очередей и подмен из чужих бригад.

        private CCBrigade CrewOf(CCWorkCrane cr)
        {
            foreach (CCBrigade b in Brigades) if (b != null && b.Role == CCCrewRole.Builders && b.Crane == cr) return b;
            foreach (CCBrigade b in Brigades) if (b != null && b.Role == CCCrewRole.Builders && CraneOf(b) == cr) return b;
            return null;
        }

        private bool FreeCat(CCCrewCat c, float now)
        {
            if (c == null || !c.IsServerInitialized) return false;
            CatState s = S(c);
            if (s.Job != null || c.Attached) return false;
            if (now < s.RestUntil) { c.ServerSetActivity(CCCrewActivity.Rest); c.Status = "перекур"; return false; }
            return true;
        }

        /// <summary>Набор инструментов по роли (с начала игры).</summary>
        internal static int RoleKit(int index)
        {
            switch (index)
            {
                // [0] Монтажник А: кувалда + молоток + болгарка + лом + дрель
                case 0: return (1 << (int)CCTool.Sledge) | (1 << (int)CCTool.Hammer) | (1 << (int)CCTool.Grinder) | (1 << (int)CCTool.Crowbar) | (1 << (int)CCTool.Drill);
                // [1] Монтажник Б: молоток + кувалда + болгарка + лом + гвоздемёт
                case 1: return (1 << (int)CCTool.Hammer) | (1 << (int)CCTool.Sledge) | (1 << (int)CCTool.Grinder) | (1 << (int)CCTool.Crowbar) | (1 << (int)CCTool.NailGun);
                // [3] Сварщик-зачистник: сварочный аппарат + болгарка
                case 3: return (1 << (int)CCTool.Welder) | (1 << (int)CCTool.Grinder);
                // [2] Сигнальщик: рулетка (на поясе) и команды крану
                default: return 0;
            }
        }

        internal static CCTool RoleTool(int index) => index == 0 ? CCTool.Sledge : index == 1 ? CCTool.Hammer : index == 3 ? CCTool.Welder : CCTool.None;

        // ───────── v139: кран заранее едет за следующей деталью ─────────

        private sealed class PreFetch { public CCHouseBuild Site; public int Piece; public object Token; public float At; }
        private readonly Dictionary<CCWorkCrane, PreFetch> _pre = new Dictionary<CCWorkCrane, PreFetch>();

        /// <summary>Все задания этого крана уже отцеплены (бригада крепит/варит, крюк свободен).</summary>
        private bool AllReleased(CCWorkCrane cr)
        {
            bool any = false;
            foreach (Job q in _jobs)
            {
                if (q.Kind != Kind.Install || q.Crane != cr) continue;
                any = true;
                if (!q.Released) return false;
            }
            return any;
        }

        private void DropPrefetch(CCWorkCrane cr, string why)
        {
            if (!_pre.TryGetValue(cr, out PreFetch pf)) return;
            _pre.Remove(cr);
            if (pf.Site != null && pf.Piece >= 0) pf.Site.ServerRelease(pf.Piece, pf.Token);
            if (cr != null && cr.InstallPiece == pf.Piece && cr.InstallSite == pf.Site) cr.ServerInstallAbort();
            if (Log) Debug.Log($"[Прораб] кран «{(cr != null ? cr.name : "—")}»: заранее взятая деталь отменена — {why}", this);
        }

        /// <summary>Бригада ещё крепит прошлую деталь — кран уже везёт следующую (по порядку, на текущем этаже) и ждёт над местом.</summary>
        private void StartPrefetch(CCWorkCrane cr, CCBrigade b)
        {
            CCHouseBuild site = b.Site;
            if (site == null || !site.IsServerInitialized || site.Finished) return;
            Vector3 from = Focus(cr);
            int piece = site.ServerPickNearest(from, p => Craneable(site, p) && !Skipped(site, p.Index) && !NoStand(site, p.Index) &&
                                                       CraneLevelOk(cr, site, p) && !Blocked(b, site, p.Index) && CraneGets(cr, site, p));
            if (piece < 0) return;
            object token = cr;
            if (!site.ServerClaim(piece, token)) return;
            if (!cr.ServerBeginInstall(site, piece)) { site.ServerRelease(piece, token); return; }
            _pre[cr] = new PreFetch { Site = site, Piece = piece, Token = token, At = Time.time };
            Debug.Log($"[Прораб] кран «{cr.name}»: бригада ещё крепит — заранее везу {site.Pieces[piece].Label}", this);
        }

        /// <summary>Пара освободилась: забрать заранее привезённую деталь (кран уже над местом). null — не вышло.</summary>
        private Job AdoptPrefetch(CCWorkCrane crane, List<CCCrewCat> free, Dictionary<CCCrewCat, CCBrigade> brOf)
        {
            if (!_pre.TryGetValue(crane, out PreFetch pf)) return null;
            if (pf.Site == null || crane.InstallPiece != pf.Piece || crane.InstallSite != pf.Site) { DropPrefetch(crane, "кран уже не держит её"); return null; }
            CCHouseBuild.Piece pc = pf.Site.Pieces[pf.Piece];
            for (int a = 0; a < free.Count; a++)
                for (int h = 0; h < free.Count; h++)
                {
                    if (a == h) continue;
                    var t = new Job { Kind = Kind.Install, B = brOf[free[a]], Site = pf.Site, Piece = pf.Piece, Lead = free[a], Help = free[h], Crane = crane, Cargo = pc.Cargo };
                    if (!PlanStands(t, out SpotPlan sa, out SpotPlan sb)) continue;
                    t.HasPlan = true; t.PA = sa; t.PB = sb;
                    pf.Site.ServerRelease(pf.Piece, pf.Token);
                    if (!pf.Site.ServerClaim(pf.Piece, t)) { DropPrefetch(crane, "деталь занята"); return null; }
                    _pre.Remove(crane);
                    t.Begun = true;                                                                   // кран уже везёт / ждёт над местом
                    return t;
                }
            _noStand[(pf.Site, pf.Piece)] = Time.time + 8f;
            DropPrefetch(crane, "пара не может встать к ней");
            return null;
        }

        private void AssignFixed(float now)
        {
            foreach (CCBrigade b in Brigades)
            {
                if (b == null || b.Role == CCCrewRole.Builders) continue;
                if (b.Role == CCCrewRole.Masons) AssignMasons(b, now); else Assign(b, now);   // v140: каменщики
            }
            // v174: строгая привязка бригад к своему башенному крану (на дальний участок другого крана не бегают!).
            // Две бригады на одном кране работают параллельно через очередь крана (CCCrewBoss.Queue): пока первая крепит/варит,
            // кран сразу подаёт следующую деталь второй бригаде на соседний пролёт!
            foreach (CCBrigade b in Brigades)
            {
                if (b == null || b.Role != CCCrewRole.Builders) continue;
                CCWorkCrane ownCr = CraneOf(b);
                if (ownCr == null) continue;

                CCCrewCat A = b.Cats.Count > 0 ? b.Cats[0] : null, B = b.Cats.Count > 1 ? b.Cats[1] : null;
                CCCrewCat sig = b.Cats.Count > 2 ? b.Cats[2] : null, wel = b.Cats.Count > 3 ? b.Cats[3] : null;
                bool fa = FreeCat(A, now), fb = FreeCat(B, now);
                if (fa && fb && !BrigadeHasJob(b) && ownCr.IsServerInitialized)
                {
                    int maxPending = Mathf.Max(1, BrigadesOnCrane(ownCr));
                    if (HookPendingOn(ownCr) < maxPending)
                    {
                        var free = new List<CCCrewCat> { A, B };
                        var brOf = new Dictionary<CCCrewCat, CCBrigade> { { A, b }, { B, b } };
                        if (_pre.TryGetValue(ownCr, out PreFetch old) && (ownCr.InstallPiece != old.Piece || ownCr.InstallSite != old.Site))
                            DropPrefetch(ownCr, "кран её больше не держит");
                        Job j = InstallFor(ownCr, free, brOf);
                        if (j != null) { BeginJob(j, now); fa = fb = false; }
                    }
                }
                if (fa) Support(b, A, ownCr, now, Sup.Hang);
                if (fb) Support(b, B, ownCr, now, Sup.Hang);
                if (FreeCat(sig, now)) Support(b, sig, ownCr, now, Sup.Signal);
                if (FreeCat(wel, now)) Support(b, wel, ownCr, now, Sup.Hang);
                for (int i = 4; i < b.Cats.Count; i++) if (FreeCat(b.Cats[i], now)) Support(b, b.Cats[i], ownCr, now, Sup.Hang);
            }
        }

        // ───────── места монтажа ─────────

        private void PlanSpots(Job j, out SpotPlan a, out SpotPlan b)
        {
            InstallSpots(j, out Vector3 da, out Vector3 db);                                // как раньше: снизу / на полу
            a = new SpotPlan { Spot = da, Alt = da, Note = "" };
            b = new SpotPlan { Spot = db, Alt = db, Note = "" };
            CCHouseBuild site = j.Site;
            CCHouseBuild.Piece p = site.Pieces[j.Piece];
            float floor = FloorY(j);
            if (p.Stage == CCPieceStage.Beams && p.Elem >= 0 && p.Elem <= 3) SideBeamTop(site, p, floor, ref a, ref b);
            // (Alt выставляется ниже — после всех вариантов)
            else if (p.Stage == CCPieceStage.Beams && p.Elem == 4) MiddleBeamTop(site, p, floor, ref a, ref b);
            else if (p.Stage == CCPieceStage.Slab) SlabTop(site, p, floor, ref a, ref b);
            else if (p.Stage == CCPieceStage.Walls) FacadeGlassSpots(site, p, floor, ref a, ref b);
            a.Alt = da; b.Alt = db;
            if (!a.Top) a.Spot = Mathf.Abs(a.Spot.y - floor) <= GearFrom ? SnapFloor(a.Spot, floor, j.Lead.Position, p.Bounds.center) : a.Spot;
            if (!b.Top && j.Help != null) b.Spot = Mathf.Abs(b.Spot.y - floor) <= GearFrom ? SnapFloor(b.Spot, floor, j.Help.Position, p.Bounds.center) : b.Spot;
        }

        /// <summary>Точка на верху соседней готовой плиты (или балки) рядом с want: на навмеше, на высоте около topY.</summary>
        private static bool TopPoint(Vector3 want, float topY, out Vector3 at)
        {
            at = want;
            if (!NavMesh.SamplePosition(new Vector3(want.x, topY + 0.3f, want.z), out NavMeshHit h, 0.9f, NavMesh.AllAreas)) return false;
            if (h.position.y < topY - 0.5f || h.position.y > topY + 0.9f) return false;
            if (Vector3.ProjectOnPlane(h.position - want, Vector3.up).sqrMagnitude > 0.8f * 0.8f) return false;
            at = h.position; return true;
        }

        /// <summary>Точка на полу клетки (где залезать) рядом с want.</summary>
        private static bool BasePoint(Vector3 want, float floor, out Vector3 at)
        {
            at = new Vector3(want.x, floor, want.z);
            if (!NavMesh.SamplePosition(new Vector3(want.x, floor + 0.1f, want.z), out NavMeshHit h, 0.8f, NavMesh.AllAreas)) return false;
            if (Mathf.Abs(h.position.y - floor) > 0.6f) return false;
            at = h.position; return true;
        }

        private static Vector3 AtY(Vector3 p, float y) => new Vector3(p.x, y, p.z);

        /// <summary>Балка по краю клетки: плита соседа за этой балкой стоит — оба на ней у концов балки.</summary>
        private static void SideBeamTop(CCHouseBuild site, CCHouseBuild.Piece p, float floor, ref SpotPlan a, ref SpotPlan b)
        {
            int s = p.Elem;
            if (!site.SlabStands(CCHouseBuild.NextCell(p.Cell, s))) return;
            float half = site.HalfPitch, topY = p.Bounds.max.y;
            Vector3 cc = site.CellFloor(p.Cell);
            Vector3 dir = site.SideDir(s), perp = site.SideDir(s < 2 ? 2 : 0);
            Vector3 edge = cc + dir * half;
            Vector3 e1 = edge + perp * half * 0.75f, e2 = edge - perp * half * 0.75f;
            if (!TopPoint(e1 + dir * 0.6f, topY, out Vector3 t1) || !TopPoint(e2 + dir * 0.6f, topY, out Vector3 t2)) return;
            if (!BasePoint(e1 - dir * 0.45f, floor, out Vector3 b1) || !BasePoint(e2 - dir * 0.45f, floor, out Vector3 b2)) return;
            a = new SpotPlan { Top = true, Spot = t1, Base = b1, Note = " (на плите соседа)" };
            b = new SpotPlan { Top = true, Spot = t2, Base = b2, Note = " (на плите соседа)" };
        }

        /// <summary>Средняя балка: один — на плите соседа у своего конца, второй — по боковым балкам к другому концу.</summary>
        private static void MiddleBeamTop(CCHouseBuild site, CCHouseBuild.Piece p, float floor, ref SpotPlan a, ref SpotPlan b)
        {
            Bounds B = p.Bounds;
            Vector3 dx = site.SideDir(0), dz = site.SideDir(2);
            float lx = Mathf.Abs(dx.x) * B.size.x + Mathf.Abs(dx.z) * B.size.z;
            float lz = Mathf.Abs(dz.x) * B.size.x + Mathf.Abs(dz.z) * B.size.z;
            bool alongX = lx >= lz;
            int[] ends = alongX ? new[] { 0, 1 } : new[] { 2, 3 };
            int[] perps = alongX ? new[] { 2, 3 } : new[] { 0, 1 };
            float half = site.HalfPitch, topY = B.max.y;
            Vector3 cc = site.CellFloor(p.Cell);
            for (int k = 0; k < 2; k++)
            {
                int s1 = ends[k], s2 = ends[1 - k];
                if (!site.SlabStands(CCHouseBuild.NextCell(p.Cell, s1))) continue;
                Vector3 d1 = site.SideDir(s1);
                foreach (int ps in perps)
                {
                    if (!site.BeamStands(p.Cell, ps) || !site.BeamStands(p.Cell, s2)) continue;
                    Vector3 dp = site.SideDir(ps);
                    Vector3 A = cc + d1 * half, K1 = cc + d1 * half + dp * half, K3 = cc - d1 * half + dp * half, Bend = cc - d1 * half + dp * 0.35f;
                    if (!TopPoint(A + d1 * 0.6f - dp * 0.35f, topY, out Vector3 tL)) continue;
                    if (!BasePoint(A - d1 * 0.45f - dp * 0.35f, floor, out Vector3 bL)) continue;
                    if (!TopPoint(K1 + d1 * 0.6f, topY, out Vector3 S)) continue;
                    if (!BasePoint(K1 - d1 * 0.45f - dp * 0.45f, floor, out Vector3 bH)) continue;
                    a = new SpotPlan { Top = true, Spot = tL, Base = bL, Note = " (на плите соседа)" };
                    b = new SpotPlan
                    {
                        Top = true, Spot = S, Base = bH, Note = " (по балке)",
                        Beam = new[] { AtY(K1, topY), AtY(K3, topY), AtY(Bend, topY) }
                    };
                    return;
                }
            }
        }

        /// <summary>Плита: рядом стоит готовая плита — оба на ней у общего края.</summary>
        private static void SlabTop(CCHouseBuild site, CCHouseBuild.Piece p, float floor, ref SpotPlan a, ref SpotPlan b)
        {
            float half = site.HalfPitch, topY = p.Bounds.max.y;
            Vector3 cc = site.CellFloor(p.Cell);
            for (int s = 0; s < 4; s++)
            {
                if (!site.SlabStands(CCHouseBuild.NextCell(p.Cell, s))) continue;
                Vector3 dir = site.SideDir(s), perp = site.SideDir(s < 2 ? 2 : 0);
                Vector3 edge = cc + dir * half;
                Vector3 e1 = edge + perp * half * 0.45f, e2 = edge - perp * half * 0.45f;
                if (!TopPoint(e1 + dir * 0.6f, topY, out Vector3 t1) || !TopPoint(e2 + dir * 0.6f, topY, out Vector3 t2)) continue;
                if (!BasePoint(e1 - dir * 0.45f, floor, out Vector3 b1) || !BasePoint(e2 - dir * 0.45f, floor, out Vector3 b2)) continue;
                a = new SpotPlan { Top = true, Spot = t1, Base = b1, Note = " (на плите соседа)" };
                b = new SpotPlan { Top = true, Spot = t2, Base = b2, Note = " (на плите соседа)" };
                return;
            }
        }

        /// <summary>Точка на полу рядом с want, до которой кот точно дойдёт (навмеш + путь). Нет — ближайшая на навмеше.</summary>
        private Vector3 SnapFloor(Vector3 want, float floorY, Vector3 from, Vector3 face)
        {
            if (_np == null) _np = new NavMeshPath();
            bool haveFrom = NavMesh.SamplePosition(from, out NavMeshHit fh, 1.5f, NavMesh.AllAreas);
            Vector3 first = want; bool any = false;
            float[] rr = { 0f, 0.6f, 1.0f, 1.5f, 2.2f };
            Vector3 toFace = Vector3.ProjectOnPlane(face - want, Vector3.up);
            float a0 = toFace.sqrMagnitude > 0.01f ? Mathf.Atan2(toFace.x, toFace.z) * Mathf.Rad2Deg + 180f : 0f;
            foreach (float r in rr)
            {
                int n = r <= 0f ? 1 : 8;
                for (int i = 0; i < n; i++)
                {
                    float ang = a0 + i * 45f * (i % 2 == 0 ? 1 : -1) * ((i + 1) / 2);
                    Vector3 pt = want + Quaternion.Euler(0f, ang, 0f) * Vector3.forward * r;
                    pt.y = floorY + 0.1f;
                    if (!NavMesh.SamplePosition(pt, out NavMeshHit h, 0.6f, NavMesh.AllAreas)) continue;
                    if (Mathf.Abs(h.position.y - floorY) > 0.6f) continue;
                    if (!any) { first = h.position; any = true; }
                    if (!haveFrom) return h.position;
                    if (NavMesh.CalculatePath(fh.position, h.position, NavMesh.AllAreas, _np) && _np.status == NavMeshPathStatus.PathComplete) return h.position;
                }
            }
            return ClosestReach(from, want, floorY);                                            // v121: ни одной «хорошей» — ближайшая, куда точно дойдёт
        }

        /// <summary>v132: на какой высоте искать место. Колонны и пол — на полу; балки и плиты — сперва на соседней плите (на их уровне), потом на полу.</summary>
        private static float[] StandHeights(CCHouseBuild.Piece p, float floor)
        {
            if (p.Stage == CCPieceStage.Beams || p.Stage == CCPieceStage.Slab) return new[] { p.Bounds.max.y + 0.3f, floor + 0.1f };
            return new[] { floor + 0.1f };
        }

        /// <summary>v170: сместить базу подъёмника/лестницы вбок от оси высокой балки на открытый навмеш, чтобы площадка и лестница не врезались в сталь!</summary>
        private static Vector3 SideClearBase(Vector3 underBeam, Vector3 beamCenter, float floorY, float offset)
        {
            Vector3 along = Vector3.ProjectOnPlane(underBeam - beamCenter, Vector3.up);
            Vector3 perp = along.sqrMagnitude > 0.04f ? Vector3.Cross(Vector3.up, along.normalized) : Vector3.right;
            // пробуем обе стороны от балки (сначала ближайшую к центру крыши/коту, где обычно открытый настил)
            for (int sign = 1; sign >= -1; sign -= 2)
            {
                Vector3 cand = new Vector3(underBeam.x, floorY, underBeam.z) + perp * (sign * offset);
                if (NavMesh.SamplePosition(cand + Vector3.up * 0.2f, out NavMeshHit nh, 0.85f, NavMesh.AllAreas) &&
                    Mathf.Abs(nh.position.y - floorY) < 0.65f)
                {
                    // убедимся, что точка реально сбоку от оси балки (не отскочила обратно под балку)
                    float sideDist = Mathf.Abs(Vector3.Dot(Vector3.ProjectOnPlane(nh.position - underBeam, Vector3.up), perp));
                    if (sideDist >= offset * 0.55f) return nh.position;
                }
            }
            return new Vector3(underBeam.x, floorY, underBeam.z);
        }

        private Reach ReachFor(CCCrewCat c, SpotPlan sp, Vector3 face, float floorY, bool box, float pieceMinY = -9999f)
        {
            if (sp.Direct)                                                                  // v132/v170: место на полу, но если деталь высоко — берём стремянку или ножничный подъёмник с боковым отступом!
            {
                float needElev = pieceMinY > -9000f ? (pieceMinY - floorY - 0.55f) : 0f;
                if (UseGear && needElev > GearFrom)
                {
                    CCLiftGear g = CCLiftGear.Nearest(Mathf.Max(0f, needElev - 0.5f), sp.Spot);
                    if (g != null && g.ServerReserve(c))
                    {
                        float sideOff = g.Kind == CCLiftGear.GearKind.Scissor ? 1.45f : 1.85f;
                        Vector3 clearBase = SideClearBase(sp.Spot, face, floorY, sideOff);
                        Vector3 beamTarget = new Vector3(sp.Spot.x, pieceMinY + 0.15f, sp.Spot.z);
                        return new Reach { Cat = c, Spot = new Vector3(clearBase.x, floorY + needElev, clearBase.z), Base = clearBase, Face = beamTarget, Elev = needElev, Gear = g, Step = 1, FloorY = floorY, Box = box && c.BoxTool != CCTool.None };
                    }
                }
                return new Reach { Cat = c, Spot = sp.Spot, Base = sp.Spot, Face = face, Step = 10, FloorY = floorY, Box = box && c.BoxTool != CCTool.None };
            }
            if (!sp.Top) return MakeReach(c, sp.Spot, face, floorY, box);
            var r = new Reach { Cat = c, Spot = sp.Spot, Base = sp.Base, Face = face, Top = true, Beam = sp.Beam, Rope = sp.Rope, Box = box && c.BoxTool != CCTool.None,
                                HasAlt = true, Alt = sp.Alt, FloorY = floorY };
            r.Elev = sp.Spot.y - sp.Base.y;
            if (UseGear)
            {
                // v171: берём технику ТОЛЬКО если она реально достаёт по высоте (RealMaxReach); короткую лестницу насильно не суём!
                CCLiftGear g = CCLiftGear.Nearest(Mathf.Max(0f, r.Elev - 0.5f), r.Base);
                if (g != null && g.ServerReserve(c)) { r.Gear = g; r.Step = 1; return r; }
            }
            r.Step = 40;                                                                    // стремянки/подъёмника нет — залезет у края сам
            return r;
        }

        private static CCLiftGear NearestLadder(Vector3 p)
        {
            CCLiftGear best = null; float bd = 35f * 35f;
            foreach (CCLiftGear g in CCLiftGear.All)
            {
                if (g == null || !g.IsServerInitialized || !g.Free || g.Kind != CCLiftGear.GearKind.Ladder) continue;
                float d = (g.transform.position - p).sqrMagnitude;
                if (d < bd) { bd = d; best = g; }
            }
            return best;
        }

        // ───────── подсобка у своего крана ─────────

        private void Support(CCBrigade b, CCCrewCat c, CCWorkCrane crane, float now, Sup prefer = Sup.None)
        {
            CatState s = S(c);
            Job act = ActiveInstallFor(crane, b);
            bool keep = prefer == Sup.None || s.Sup == prefer || (prefer == Sup.Signal && act == null) || (prefer == Sup.Finish && s.Sup == Sup.Hang && now - s.SupFrom < 4f);
            if (s.Sup != Sup.None && s.SupCrane == crane && now < s.SupUntil && keep) { KeepSupport(c, s, crane, now); return; }
            if (s.Sup == Sup.Signal && _signal.TryGetValue(crane, out CCCrewCat was) && was == c) _signal.Remove(crane);
            s.Sup = Sup.None; s.SupPiece = -1;
            if (now < s.RestUntil) return;
            if (c.BoxPlaced && (c.BoxAt - c.Position).sqrMagnitude < 2.5f * 2.5f) c.ServerBoxUp();   // v130: аппарат — с собой

            // 1) сигнальщик: кран несёт деталь — один кот бригады показывает крановщику
            if (act != null && (prefer == Sup.Signal || (prefer == Sup.None && !SignalBusy(crane, c))))
            {
                CCHouseBuild.Piece ap = act.Site.Pieces[act.Piece];
                float fl = StandFloor(act.Site, ap.Cell);                                       // v133: на полу котов, не внутри дома
                Vector3 away = Vector3.ProjectOnPlane(ap.Bounds.center - crane.Tower, Vector3.up);
                away = away.sqrMagnitude > 0.01f ? away.normalized : Vector3.forward;
                float back = AtCatLevel(act.Site, ap) ? act.Site.HalfPitch + 1.5f : 3.2f;      // v133: деталь в дыре — встать за её краем
                Vector3 want = AtY(ap.Bounds.center, fl) - away * back;                         // между краном и деталью — крановщику видно
                Vector3 spot = FreeSpot(want, fl, c, ap.Bounds.center);
                StartSup(c, s, Sup.Signal, crane, spot, ap.Bounds.center, now, 6f);
                _signal[crane] = c;
                c.Status = "сигнальщик у крана";
                return;
            }
            // 2) v165: халтурную «доработку» (варка/болгарка в пустой бетон уже готовых деталей) убрали!
            // 3) у следующего места работы крана — широко по разным точкам, НЕ кучкой!
            Vector3 f = NextWorkPoint(b, crane, out float clear);
            int slot = HangSlot(crane, c);
            float ang = slot * 85f + (crane.GetInstanceID() & 63);
            float rad = Mathf.Max(2.8f, clear) + (slot % 4) * 1.6f;
            Vector3 w = f + Quaternion.Euler(0f, ang, 0f) * Vector3.forward * rad;
            Vector3 hs = FreeSpot(w, f.y, c, f);
            StartSup(c, s, Sup.Hang, crane, hs, f + Vector3.up, now, UnityEngine.Random.Range(6f, 10f));
            c.Status = "у места работы — ждёт деталь";
        }

        private bool SignalBusy(CCWorkCrane crane, CCCrewCat me)
        {
            if (!_signal.TryGetValue(crane, out CCCrewCat cur) || cur == null || cur == me) return false;
            CatState cs = S(cur);
            return cs.Job == null && cs.Sup == Sup.Signal && cs.SupCrane == crane;
        }

        private void StartSup(CCCrewCat c, CatState s, Sup kind, CCWorkCrane crane, Vector3 spot, Vector3 face, float now, float stay)
        {
            c.ServerSetRank(kind == Sup.Hang ? 2 : 1);                                              // v137: ждущие уступают всем
            s.Sup = kind; s.SupCrane = crane; s.SupSpot = spot; s.SupFace = face; s.SupFrom = now;
            float walk = Vector3.Distance(c.Position, spot) / Mathf.Max(0.5f, c.WalkSpeed);
            s.SupUntil = now + walk * 1.5f + 2f + stay;
            if ((c.Position - spot).sqrMagnitude > 0.3f) { c.GoTo(spot); c.ServerSetActivity(CCCrewActivity.Walk); }
        }

        private void KeepSupport(CCCrewCat c, CatState s, CCWorkCrane crane, float now)
        {
            if (c.Busy) return;
            if (!c.Arrived)
            {
                if (c.LostPath) s.SupUntil = 0f;                                             // не дойти — выбрать другое
                return;
            }
            c.FaceTo(s.SupFace);
            switch (s.Sup)
            {
                case Sup.Signal:
                {
                    Job act = ActiveInstall(crane);
                    if (act == null) { s.SupUntil = 0f; c.ServerSetActivity(CCCrewActivity.Idle); return; }
                    s.SupUntil = now + 2f;                                                    // стоит, пока деталь не поставили
                    s.SupFace = act.Site.Pieces[act.Piece].Bounds.center;
                    CCWorkCrane.InstallState st = crane.Install;
                    bool guide = st == CCWorkCrane.InstallState.Coming || st == CCWorkCrane.InstallState.Hover || st == CCWorkCrane.InstallState.Lowering;
                    c.ServerSetActivity(guide ? CCCrewActivity.Guide : st == CCWorkCrane.InstallState.Docked ? CCCrewActivity.Inspect : CCCrewActivity.Signal);
                    c.Status = st == CCWorkCrane.InstallState.Fetching ? "сигнальщик: вира с поддона" :
                               st == CCWorkCrane.InstallState.Coming ? "сигнальщик: веди сюда" :
                               st == CCWorkCrane.InstallState.Hover ? "сигнальщик: стоп, ждём" :
                               st == CCWorkCrane.InstallState.Lowering ? "сигнальщик: майна помалу" : "сигнальщик: стыкуют";
                    break;
                }
                case Sup.Finish:
                {
                    if (c.BoxTool == CCTool.Welder && !c.BoxPlaced && c.HasTool(CCTool.Welder))
                    { Vector3 bx = c.Position - c.transform.right * 0.5f; c.ServerBoxDown(bx); }      // v130: аппарат рядом, в лапе ручка
                    CCWorkMove[] moves = FinishMoves(c, s);
                    int i = Mathf.Min(moves.Length - 1, (int)((now - s.SupFrom) / 2.5f) % moves.Length);
                    CCTool t = CCCrew.ToolFor(moves[i]);
                    if (t != CCTool.None && !c.HasTool(t)) t = CCTool.None;
                    c.ServerSetTool(t != CCTool.None ? t : c.BigTool);
                    c.ServerSetActivity(moves[i] == CCWorkMove.None ? CCCrewActivity.Inspect : CCCrew.Activity(moves[i]));
                    break;
                }
                default:
                {
                    // v160: естественное, рандомное ожидание (индивидуальный таймер у каждого кота, без синхронного нагибания!)
                    if (now >= s.HangNextAt)
                    {
                        s.HangNextAt = now + UnityEngine.Random.Range(4.5f, 10.5f);
                        CCCrewActivity[] pool =
                        {
                            CCCrewActivity.Idle, CCCrewActivity.Inspect, CCCrewActivity.Smoke,
                            CCCrewActivity.Talk, CCCrewActivity.Point, CCCrewActivity.WaitPartner
                        };
                        s.HangAct = pool[UnityEngine.Random.Range(0, pool.Length)];
                        if (s.HangAct == CCCrewActivity.Talk)
                        {
                            // повернуться к ближайшему свободному напарнику — «обсуждают план»
                            CCCrewCat mate = null; float bestD = 9f * 9f;
                            foreach (var kv in _cats)
                            {
                                CCCrewCat o = kv.Key;
                                if (o == null || o == c || kv.Value.Job != null) continue;
                                float d = (o.Position - c.Position).sqrMagnitude;
                                if (d < bestD) { bestD = d; mate = o; }
                            }
                            if (mate != null) s.SupFace = mate.Position;
                            else s.HangAct = CCCrewActivity.Inspect;
                        }
                        else if (s.HangAct == CCCrewActivity.Point)
                        {
                            s.SupFace = crane != null ? crane.Tower : s.SupFace;
                        }
                    }
                    // изредка кот сам неспешно переходит на 2–4 м в случайную соседнюю точку, чтобы не стояли статуями
                    if (s.HangRoamAt <= 0f) s.HangRoamAt = now + UnityEngine.Random.Range(6f, 16f);
                    else if (now >= s.HangRoamAt)
                    {
                        s.HangRoamAt = now + UnityEngine.Random.Range(12f, 24f);
                        float ang = UnityEngine.Random.Range(0f, 360f);
                        float dist = UnityEngine.Random.Range(1.8f, 4.2f);
                        Vector3 roam = c.Position + Quaternion.Euler(0f, ang, 0f) * Vector3.forward * dist;
                        if (NavMesh.SamplePosition(roam, out NavMeshHit rh, 1.5f, NavMesh.AllAreas) &&
                            Mathf.Abs(rh.position.y - c.Position.y) <= 0.6f && !Occupied(rh.position, c))
                        {
                            s.SupSpot = rh.position;
                            c.GoTo(rh.position);
                            c.ServerSetActivity(CCCrewActivity.Walk);
                            c.Status = "осматривает участок";
                            break;
                        }
                    }
                    if (c.Tool != CCTool.None) c.ServerSetTool(CCTool.None);
                    if (c.BoxTool != CCTool.None && !c.BoxPlaced) c.ServerSetBox(CCTool.None);
                    c.ServerSetActivity(s.HangAct);
                    c.Status = s.HangAct == CCCrewActivity.Smoke ? "перекур" :
                               s.HangAct == CCCrewActivity.Talk ? "обсуждает план" :
                               s.HangAct == CCCrewActivity.Point ? "смотрит на кран" : "осматривает участок";
                    break;
                }
            }
        }

        /// <summary>Чем дорабатывать: только реальные инструменты бригады (сварка+болгарка, кувалда, молоток, гвоздемёт).</summary>
        private CCWorkMove[] FinishMoves(CCCrewCat c, CatState s)
        {
            if (c.HasTool(CCTool.Welder)) return new[] { CCWorkMove.Weld, CCWorkMove.Grind };
            if (c.HasTool(CCTool.Sledge)) return new[] { CCWorkMove.Sledge, CCWorkMove.Hammer };
            if (c.HasTool(CCTool.NailGun)) return new[] { CCWorkMove.NailGun, CCWorkMove.Hammer };
            return new[] { CCWorkMove.Hammer, CCWorkMove.None };
        }

        /// <summary>Поставленная деталь у своего крана, которую ещё не дорабатывали дважды (и никто сейчас не у неё).</summary>
        private bool PickFinish(CCBrigade b, CCWorkCrane crane, CCCrewCat c, out CCHouseBuild site, out int piece, out Vector3 spot, out Vector3 face)
        {
            site = b.Site; piece = -1; spot = face = c.Position;
            if (site == null || !site.IsServerInitialized) return false;
            float best = 30f * 30f; int bestPasses = 99;
            for (int i = 0; i < site.Pieces.Count; i++)
            {
                CCHouseBuild.Piece p = site.Pieces[i];
                if (!p.Built || !Structural(p) || !crane.Reaches(Top(p))) continue;
                // v124: поставленное краном, либо готовое на этаже работ (не ниже пола котов)
                bool here = _level.TryGetValue(site, out LevelInfo lvi) && p.Cell.y == lvi.Y && !BelowCats(site, p);
                if (!_recent.Contains((site, i)) && !here) continue;
                _passes.TryGetValue((site, i), out int passes);
                if (passes >= 2) continue;
                bool taken = false;
                foreach (var kv in _cats) if (kv.Key != c && kv.Value.Sup == Sup.Finish && kv.Value.SupPiece == i) { taken = true; break; }
                if (taken) continue;
                float d = (p.Bounds.center - c.Position).sqrMagnitude;
                if (_recent.Contains((site, i))) d *= 0.5f;
                if (passes < bestPasses || (passes == bestPasses && d < best)) { best = d; bestPasses = passes; piece = i; }
            }
            if (piece < 0) return false;
            CCHouseBuild.Piece q = site.Pieces[piece];
            float fl = StandFloor(site, q.Cell);                                                // v133: на полу котов, не внутри дома
            Vector3 cc = site.CellFloor(q.Cell);
            Vector3 inward = Vector3.ProjectOnPlane(cc - q.Bounds.center, Vector3.up);
            inward = inward.sqrMagnitude > 0.01f ? inward.normalized : Vector3.forward;
            Vector3 want = q.Stage == CCPieceStage.Columns ? AtY(q.Bounds.center, fl) + inward * 0.75f : AtY(q.Bounds.center, fl) + inward * 0.4f;
            spot = FreeSpot(want, fl, c, q.Bounds.center);
            face = q.Stage == CCPieceStage.Columns ? AtY(q.Bounds.center, fl + 0.5f) : q.Bounds.center;
            _passes[(site, piece)] = bestPasses + 1;
            return true;
        }
    }
}
