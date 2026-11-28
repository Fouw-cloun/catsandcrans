using System;
using System.Collections.Generic;
using FishNet;
using UnityEngine;

namespace CatCooks.Crews
{
    [Serializable]
    public sealed class CCBrigade
    {
        public string Name = "Бригада";
        public CCCrewRole Role = CCCrewRole.Builders;
        [Tooltip("Строители: что строят. Носильщики: склады какой стройки пополняют (пусто — любые)")]
        public CCHouseBuild Site;
        public List<CCCrewCat> Cats = new List<CCCrewCat>();
        [Tooltip("Где стоят без работы и отдыхают")]
        public Transform RestPoint;
    }

    /// <summary>
    /// ПРОРАБ (шаг 1 бригад): раздаёт работу котам. Только сервер, без своей сети (коты и склады синхронизируются сами).
    ///
    /// Строители: берут ближайшую деталь чертежа, которую уже можно ставить → идут к штабелю нужного материала
    ///   (сперва склад у дома, нет — склад доставки) → несут (тяжёлое — вдвоём) → кладут → стучат N секунд → деталь готова.
    ///   Кирпича на стену — две ходки.
    /// Носильщики: возят с склада доставки на склады у дома, пока там есть место.
    /// Без работы — стоят у точки отдыха; после нескольких заданий — короткий перекур.
    /// </summary>
    public sealed class CCCrewBoss : MonoBehaviour
    {
        public List<CCBrigade> Brigades = new List<CCBrigade>();
        [Tooltip("Материал котов бригад: перетащи сюда — ляжет на всех котов (в редакторе сразу, в игре — у всех игроков)")]
        public Material CatMaterial;
        [Range(0.1f, 1f)] public float ThinkInterval = 0.25f;
        [Tooltip("После стольких заданий — перекур")]
        [Min(1)] public int JobsBeforeRest = 4;
        [Min(0)] public float RestSeconds = 8f;
        [Tooltip("Подписи над котами (хост) — что делают")]
        public bool Labels = true;
        public bool Log = false;

        private enum Phase { ToPickup, Pickup, Carry, PutDown, Work, Cheer }
        private enum Kind { Build, Haul }

        private sealed class Job
        {
            public Kind Kind;
            public CCBrigade B;
            public CCCrewCat Lead, Help;
            public CCCargo Cargo;
            public CCMaterialStock From, To;
            public CCHouseBuild Site;
            public int Piece = -1, Trips;
            public bool Carrying, TookReserve, PutReserve, HadHelp;
            public Phase P;
            public float Until, Deadline, WorkFrom;
        }

        private sealed class CatState { public Job Job; public int Done; public float RestUntil, IdleAt; public float NextIdleMove; }

        private readonly List<Job> _jobs = new List<Job>();
        private readonly Dictionary<CCCrewCat, CatState> _cats = new Dictionary<CCCrewCat, CatState>();
        private readonly Dictionary<long, float> _blocked = new Dictionary<long, float>();
        private float _next;
        private bool _started;

        private static bool Server => InstanceFinder.IsServerStarted;

        private void Awake() { ApplySkins(); }

        /// <summary>Материал котов — на всех котов всех бригад.</summary>
        public void ApplySkins()
        {
            if (CatMaterial == null) return;
            foreach (CCBrigade b in Brigades)
                foreach (CCCrewCat c in b.Cats)
                    if (c != null) c.ApplySkin(CatMaterial);
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            if (Application.isPlaying || CatMaterial == null) return;
            UnityEditor.EditorApplication.delayCall += () =>
            {
                if (this == null) return;
                foreach (CCBrigade b in Brigades)
                    foreach (CCCrewCat c in b.Cats)
                    {
                        if (c == null) continue;
                        Transform root = c.Visual != null ? c.Visual : c.transform;
                        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
                        {
                            Material[] arr = r.sharedMaterials;
                            bool diff = false;
                            for (int i = 0; i < arr.Length; i++) if (arr[i] != CatMaterial) { arr[i] = CatMaterial; diff = true; }
                            if (!diff) continue;
                            UnityEditor.Undo.RecordObject(r, "Материал котов");
                            r.sharedMaterials = arr;
                        }
                    }
            };
        }
#endif

        private void Update()
        {
            if (!Server) { _started = false; return; }
            if (!_started) Begin();
            float now = Time.time;
            foreach (Job j in _jobs.ToArray()) Step(j, now);
            if (now < _next) return;
            _next = now + ThinkInterval;
            for (int b = 0; b < Brigades.Count; b++) Assign(Brigades[b], now);
        }

        private void Begin()
        {
            _started = true;
            _jobs.Clear(); _cats.Clear();
            for (int b = 0; b < Brigades.Count; b++)
                foreach (CCCrewCat c in Brigades[b].Cats)
                    if (c != null && c.IsServerInitialized) { _cats[c] = new CatState(); c.ServerSetBrigade(b); }

            // v101: крыша-арена — склады и бытовка уже переставлены стройкой, котов ставим к бытовке
            var placed = new HashSet<CCCrewCat>();
            int total = 0;
            foreach (CCBrigade br in Brigades) total += br.Cats.Count;
            int k = 0;
            foreach (CCBrigade br in Brigades)
            {
                if (br.Site == null || !br.Site.AutoArena) continue;
                br.Site.EnsureArena();
                if (!br.Site.Arena.Ok) continue;
                Vector3 rest = br.RestPoint != null ? br.RestPoint.position : br.Site.Arena.Rest;
                foreach (CCCrewCat c in br.Cats)
                    if (c != null && c.IsServerInitialized && placed.Add(c)) c.ServerPlace(CCArena.CatSpot(rest, k++, total));
            }
        }

        private CatState S(CCCrewCat c)
        {
            if (!_cats.TryGetValue(c, out CatState s)) { s = new CatState(); _cats[c] = s; }
            return s;
        }

        // ───────── раздача работы ─────────

        private void Assign(CCBrigade b, float now)
        {
            var free = new List<CCCrewCat>();
            foreach (CCCrewCat c in b.Cats)
            {
                if (c == null || !c.IsServerInitialized) continue;
                CatState s = S(c);
                if (s.Job != null) continue;
                if (now < s.RestUntil) { c.ServerSetActivity(CCCrewActivity.Rest); c.Status = "перекур"; continue; }
                free.Add(c);
            }
            if (free.Count == 0) return;

            while (free.Count > 0)
            {
                Job j = b.Role == CCCrewRole.Builders ? MakeBuild(b, free) : MakeHaul(b, free);
                if (j == null) break;
                free.Remove(j.Lead); if (j.Help != null) free.Remove(j.Help);
                BeginJob(j, now);
            }
            foreach (CCCrewCat c in free) Idle(b, c, now);
        }

        private Job MakeBuild(CCBrigade b, List<CCCrewCat> free)
        {
            CCHouseBuild site = b.Site;
            if (site == null || !site.IsServerInitialized || site.Finished) return null;
            CCCrewCat lead = free[0];
            bool pairOk = free.Count >= 2;
            int piece = site.ServerPickNearest(lead.Position, p =>
                (pairOk || !p.Pair) && !Blocked(b, site, p.Index) && FindSource(p.Cargo, lead.Position) != null);
            if (piece < 0)
            {
                // тяжёлое есть, а напарника нет — кот ждёт, пока кто-то освободится
                if (!pairOk && site.ServerPickNearest(lead.Position, p => p.Pair && FindSource(p.Cargo, lead.Position) != null) >= 0)
                { lead.ServerSetActivity(CCCrewActivity.WaitPartner); lead.Status = "ждёт напарника"; }
                return null;
            }
            var job = new Job { Kind = Kind.Build, B = b, Site = site, Piece = piece, Lead = lead };
            CCHouseBuild.Piece pc = site.Pieces[piece];
            job.Cargo = pc.Cargo; job.Trips = Mathf.Max(1, pc.Units);
            if (pc.Pair) job.Help = Nearest(free, lead.Position, lead);
            if (!site.ServerClaim(piece, job)) return null;
            return job;
        }

        private Job MakeHaul(CCBrigade b, List<CCCrewCat> free)
        {
            CCCrewCat lead = free[0];
            bool pairOk = free.Count >= 2;
            CCMaterialStock bestTo = null; float bestFill = 2f;
            foreach (CCMaterialStock to in CCMaterialStock.All)
            {
                if (to == null || !to.IsServerInitialized || to.Role != CCStockRole.Site || to.Room <= 0) continue;
                if (CCCrew.Heavy(to.Cargo) && !pairOk) continue;
                if (b.Site != null && Vector3.Distance(to.transform.position, b.Site.transform.position) > 200f) continue;
                if (FindDelivery(to.Cargo, to.transform.position) == null) continue;
                float fill = to.Count / (float)Mathf.Max(1, to.Max);
                if (fill < bestFill) { bestFill = fill; bestTo = to; }
            }
            if (bestTo == null) return null;
            CCMaterialStock from = FindDelivery(bestTo.Cargo, bestTo.transform.position);
            var job = new Job { Kind = Kind.Haul, B = b, Lead = lead, Cargo = bestTo.Cargo, From = from, To = bestTo, Trips = 1 };
            if (CCCrew.Heavy(job.Cargo)) job.Help = Nearest(free, lead.Position, lead);
            if (!bestTo.ServerReservePut()) return null;
            job.PutReserve = true;
            return job;
        }

        private static CCCrewCat Nearest(List<CCCrewCat> list, Vector3 p, CCCrewCat except)
        {
            CCCrewCat best = null; float d = float.MaxValue;
            foreach (CCCrewCat c in list) { if (c == except) continue; float x = (c.Position - p).sqrMagnitude; if (x < d) { d = x; best = c; } }
            return best;
        }

        /// <summary>Откуда брать: склад у дома (ближайший), нет — склад доставки.</summary>
        private static CCMaterialStock FindSource(CCCargo c, Vector3 near)
        {
            CCMaterialStock best = null; float d = float.MaxValue; bool bestSite = false;
            foreach (CCMaterialStock s in CCMaterialStock.All)
            {
                if (s == null || !s.IsServerInitialized || s.Cargo != c || s.Available <= 0 || s.Role == CCStockRole.Ground) continue;
                bool site = s.Role == CCStockRole.Site;
                float x = (s.transform.position - near).sqrMagnitude;
                if (best == null || (site && !bestSite) || (site == bestSite && x < d)) { best = s; d = x; bestSite = site; }
            }
            return best;
        }

        private static CCMaterialStock FindDelivery(CCCargo c, Vector3 near)
        {
            CCMaterialStock best = null; float d = float.MaxValue;
            foreach (CCMaterialStock s in CCMaterialStock.All)
            {
                if (s == null || !s.IsServerInitialized || s.Cargo != c || s.Role != CCStockRole.Delivery || s.Available <= 0) continue;
                float x = (s.transform.position - near).sqrMagnitude;
                if (x < d) { d = x; best = s; }
            }
            return best;
        }

        private bool Blocked(CCBrigade b, CCHouseBuild site, int piece) =>
            _blocked.TryGetValue(((long)site.GetInstanceID() << 20) ^ piece, out float until) && Time.time < until;

        private void Block(CCHouseBuild site, int piece) => _blocked[((long)site.GetInstanceID() << 20) ^ piece] = Time.time + 25f;

        // ───────── ход задания ─────────

        private void BeginJob(Job j, float now)
        {
            _jobs.Add(j);
            j.HadHelp = j.Help != null;
            S(j.Lead).Job = j; if (j.Help != null) S(j.Help).Job = j;
            if (Log) Debug.Log($"[Прораб] {j.B.Name}: {(j.Kind == Kind.Build ? "строить " + j.Site.Pieces[j.Piece].Label : "везти " + CCCrew.Name(j.Cargo))} — {j.Lead.name}{(j.Help != null ? " + " + j.Help.name : "")}", this);
            GoPickup(j, now);
        }

        private void GoPickup(Job j, float now)
        {
            if (j.From == null || j.From.Available <= 0) j.From = j.Kind == Kind.Build ? FindSource(j.Cargo, j.Lead.Position) : FindDelivery(j.Cargo, j.Lead.Position);
            if (j.From == null || !j.From.ServerReserveTake()) { Abort(j, "нет материала: " + CCCrew.Name(j.Cargo)); return; }
            j.TookReserve = true;
            j.P = Phase.ToPickup; j.Deadline = now + 120f;
            j.Lead.GoTo(j.From.ApproachPoint(j.Lead.Position, 0));
            j.Lead.ServerSetActivity(CCCrewActivity.Walk); j.Lead.Status = "за материалом: " + CCCrew.Name(j.Cargo);
            if (j.Help != null)
            {
                j.Help.StopFollow();
                j.Help.GoTo(j.From.ApproachPoint(j.Lead.Position, 2));
                j.Help.ServerSetActivity(CCCrewActivity.Walk); j.Help.Status = "помогает нести";
            }
        }

        private Vector3 WorkPoint(Job j)
        {
            if (j.Kind == Kind.Haul) return j.To.ApproachPoint(j.Lead.Position, 0);
            return j.Site.WorkPoint(j.Site.Pieces[j.Piece]);
        }

        private void Step(Job j, float now)
        {
            if (j.Lead == null || (j.HadHelp && j.Help == null)) { Abort(j, "кот пропал"); return; }
            if (now > j.Deadline) { Abort(j, "слишком долго"); return; }
            if (j.Lead.LostPath || (j.Help != null && j.Help.LostPath && !j.Carrying && j.P != Phase.Work)) { Abort(j, "не дойти"); return; }
            switch (j.P)
            {
                case Phase.ToPickup:
                    if (!j.Lead.Arrived || (j.Help != null && !j.Help.Arrived)) return;
                    j.P = Phase.Pickup; j.Until = now + 1.0f;
                    j.Lead.FaceTo(j.From.transform.position); j.Lead.ServerSetActivity(CCCrewActivity.PickUp); j.Lead.Status = "берёт";
                    if (j.Help != null) { j.Help.FaceTo(j.From.transform.position); j.Help.ServerSetActivity(CCCrewActivity.PickUp); }
                    break;
                case Phase.Pickup:
                    if (now < j.Until) return;
                    if (!j.From.ServerTake()) { j.TookReserve = false; GoPickup(j, now); return; }
                    j.TookReserve = false; j.Carrying = true;
                    j.Lead.ServerSetCargo(j.Cargo, j.Help != null);
                    if (j.Help != null) { j.Help.Follow(j.Lead, new Vector3(0f, 0f, -CCCrew.PairGap(j.Cargo))); j.Help.ServerSetActivity(CCCrewActivity.CarryPair); j.Help.Status = "несёт вдвоём"; }
                    j.Lead.ServerSetActivity(j.Help != null ? CCCrewActivity.CarryPair : CCCrewActivity.Carry);
                    j.Lead.Status = "несёт " + CCCrew.Name(j.Cargo);
                    j.Lead.GoTo(WorkPoint(j));
                    j.P = Phase.Carry;
                    break;
                case Phase.Carry:
                    j.Lead.ServerSetActivity(j.Lead.Climbing ? CCCrewActivity.Climb : j.Help != null ? CCCrewActivity.CarryPair : CCCrewActivity.Carry);
                    if (!j.Lead.Arrived) return;
                    j.P = Phase.PutDown; j.Until = now + 0.8f;
                    j.Lead.ServerSetActivity(CCCrewActivity.PutDown); j.Lead.Status = "кладёт";
                    if (j.Help != null) j.Help.ServerSetActivity(CCCrewActivity.PutDown);
                    break;
                case Phase.PutDown:
                    if (now < j.Until) return;
                    j.Lead.ServerSetCargo(CCCargo.None, false); j.Carrying = false;
                    if (j.Help != null) j.Help.StopFollow();
                    if (j.Kind == Kind.Haul)
                    {
                        j.To.ServerPut(); j.PutReserve = false;
                        Finish(j, now, false); return;
                    }
                    j.Trips--;
                    if (j.Trips > 0) { j.From = null; GoPickup(j, now); return; }
                    CCHouseBuild.Piece p = j.Site.Pieces[j.Piece];
                    j.P = Phase.Work; j.WorkFrom = now; j.Until = now + p.Seconds; j.Deadline = now + p.Seconds + 30f;
                    j.Lead.FaceTo(p.Bounds.center); j.Lead.Status = "строит: " + p.Label;
                    if (j.Help != null)
                    {
                        // напарник — с другой стороны детали, но рядом (не дальше 1.2 м от главного)
                        Vector3 lp = j.Lead.Position, c = p.Bounds.center; c.y = lp.y;
                        Vector3 mirror = c + (c - lp);
                        Vector3 hp = lp + Vector3.ClampMagnitude(mirror - lp, 1.2f);
                        if ((hp - lp).sqrMagnitude < 0.36f) hp = lp + j.Lead.transform.right * 0.9f;
                        j.Help.GoTo(hp);
                        j.Help.FaceTo(p.Bounds.center); j.Help.Status = "помогает: " + p.Label;
                    }
                    WorkMoves(j, p, now);
                    break;
                case Phase.Work:
                    WorkMoves(j, j.Site.Pieces[j.Piece], now);
                    if (now < j.Until) return;
                    if (!j.Site.ServerComplete(j.Piece, j)) { Abort(j, "деталь уже не наша"); return; }
                    j.Piece = -1;
                    j.P = Phase.Cheer; j.Until = now + 1.2f;
                    j.Lead.ServerSetActivity(CCCrewActivity.Cheer); j.Lead.Status = "готово!";
                    if (j.Help != null) j.Help.ServerSetActivity(CCCrewActivity.Cheer);
                    break;
                case Phase.Cheer:
                    if (now < j.Until) return;
                    Finish(j, now, false);
                    break;
            }
        }

        /// <summary>Работа над деталью: движения по очереди (время поровну), напарник — своё или то же.</summary>
        private static void WorkMoves(Job j, CCHouseBuild.Piece p, float now)
        {
            CCWorkMove[] moves = p.Moves;
            int n = moves != null ? moves.Length : 0;
            float k = p.Seconds > 0.01f ? Mathf.Clamp01((now - j.WorkFrom) / p.Seconds) : 1f;
            CCWorkMove m = n > 0 ? moves[Mathf.Min(n - 1, (int)(k * n))] : CCWorkMove.Hammer;
            j.Lead.ServerSetActivity(CCCrew.Activity(m));
            j.Lead.FaceTo(p.Bounds.center);
            if (j.Help != null)
            {
                bool here = j.Help.Arrived || j.Help.LostPath;
                if (here) j.Help.FaceTo(p.Bounds.center);
                j.Help.ServerSetActivity(here ? CCCrew.Activity(p.HelperMove != CCWorkMove.None ? p.HelperMove : m) : CCCrewActivity.Walk);
            }
        }

        private void Finish(Job j, float now, bool failed)
        {
            _jobs.Remove(j);
            foreach (CCCrewCat c in new[] { j.Lead, j.Help })
            {
                if (c == null) continue;
                CatState s = S(c);
                s.Job = null;
                c.StopFollow();
                if (!failed && ++s.Done % JobsBeforeRest == 0) s.RestUntil = now + RestSeconds;
                c.ServerSetActivity(failed ? CCCrewActivity.Lost : CCCrewActivity.Idle);
                if (failed) s.RestUntil = now + 2f;
            }
        }

        private void Abort(Job j, string why)
        {
            if (Log || j.Kind == Kind.Build) Debug.Log($"[Прораб] {j.B.Name}: задание сорвалось — {why}", this);
            if (j.TookReserve && j.From != null) j.From.ServerCancelTake();
            if (j.Carrying && j.From != null) j.From.ServerPut();            // груз «вернулся» на склад
            if (j.PutReserve && j.To != null) j.To.ServerCancelPut();
            if (j.Piece >= 0 && j.Site != null) { j.Site.ServerRelease(j.Piece, j); Block(j.Site, j.Piece); }
            if (j.Lead != null) { j.Lead.ServerSetCargo(CCCargo.None, false); j.Lead.Status = "сорвалось: " + why; j.Lead.Stop(); }
            if (j.Help != null) { j.Help.Status = "сорвалось: " + why; j.Help.Stop(); }
            Finish(j, Time.time, true);
        }

        private void Idle(CCBrigade b, CCCrewCat c, float now)
        {
            CatState s = S(c);
            if (c.Activity != CCCrewActivity.WaitPartner) c.Status = b.Role == CCCrewRole.Builders ? "ждёт работу" : "ждёт груз";
            if (b.RestPoint == null || now < s.NextIdleMove) { if (c.Arrived && c.Activity != CCCrewActivity.WaitPartner) c.ServerSetActivity(CCCrewActivity.Idle); return; }
            s.NextIdleMove = now + 6f;
            int i = b.Cats.IndexOf(c);
            Vector3 p = b.RestPoint.position + Quaternion.Euler(0f, i * 47f, 0f) * Vector3.forward * (1.2f + (i % 3) * 0.6f);
            if ((c.Position - p).sqrMagnitude > 1.5f) { c.GoTo(p); c.ServerSetActivity(CCCrewActivity.Walk); }
            else c.ServerSetActivity(c.Activity == CCCrewActivity.WaitPartner ? CCCrewActivity.WaitPartner : CCCrewActivity.Idle);
        }

        // ───────── подписи ─────────

        private void OnGUI()
        {
            if (!Labels || !Server) return;
            Camera cam = Camera.main;
            if (cam == null) return;
            var style = new GUIStyle(GUI.skin.label) { fontSize = 12, alignment = TextAnchor.MiddleCenter };
            foreach (var kv in _cats)
            {
                CCCrewCat c = kv.Key;
                if (c == null) continue;
                Vector3 w = c.transform.position + Vector3.up * 1.6f;
                Vector3 sp = cam.WorldToScreenPoint(w);
                if (sp.z <= 0f || sp.z > 60f) continue;
                var r = new Rect(sp.x - 110f, Screen.height - sp.y - 10f, 220f, 20f);
                GUI.color = new Color(0f, 0f, 0f, 0.6f); GUI.Label(new Rect(r.x + 1, r.y + 1, r.width, r.height), c.name + ": " + c.Status, style);
                GUI.color = CCCrewCat.BrigadeColors[c.Brigade % CCCrewCat.BrigadeColors.Length];
                GUI.Label(r, c.name + ": " + c.Status, style);
            }
            GUI.color = Color.white;
        }
    }
}
