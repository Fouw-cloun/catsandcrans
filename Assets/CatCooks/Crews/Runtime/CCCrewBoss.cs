using System;
using System.Collections.Generic;
using FishNet;
using UnityEngine;
using UnityEngine.AI;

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
        [Tooltip("Где стоят без работы и отдыхают; строят — ближе к этой точке (своя зона)")]
        public Transform RestPoint;
        [Tooltip("Большой инструмент бригады с начала (сварщики — сварка, монтажники — кувалда…). Остальное берут в ящиках")]
        public CCTool StartTool = CCTool.None;
        [Tooltip("Брать работу ближе к своей точке (разные бригады — по разным краям)")]
        public bool StayInZone = true;
        [Tooltip("v113: свой кран (пусто — прораб сам раздаст бригады по ближайшим кранам поровну)")]
        public CCWorkCrane Crane;
        [Tooltip("v175: разделение высот — свой рабочий этаж (-1 = авто снизу вверх; 2 = верхний ярус уголков +10.4 м; 3 = башни +20.8 м)")]
        public int PreferredFloor = -1;
        [Tooltip("v176: своя прямоугольная зона по X и Z (если Max > Min — бригада берёт детали строго внутри зоны, не бегая на другой край крыши)")]
        public float ZoneMinX = 0f, ZoneMaxX = 0f, ZoneMinZ = 0f, ZoneMaxZ = 0f;
        [Tooltip("v140: каменщики — куча кирпича у стены (кран привозит, подсобник подаёт)")]
        public CCMaterialStock BrickPile;
        [Tooltip("v140: каменщики — банка раствора у стены (кран привозит, подсобник носит вёдрами)")]
        public CCMaterialStock MortarPile;
    }

    /// <summary>
    /// ПРОРАБ: раздаёт работу котам. Только сервер, без своей сети (коты, краны, склады синхронизируются сами).
    ///
    /// Строители:
    ///   • колонны, балки, пол, плиты в зоне крана — МОНТАЖ КРАНОМ (v110): двое встают у места (высоко — со стремянки или
    ///     на подъёмнике), кран приносит деталь, коты показывают «майна», кран медленно опускает, коты стыкуют (лом/кувалда),
    ///     отцепляют и крепят (сварка, болты…);
    ///   • остальное — как раньше: склад → несут (тяжёлое вдвоём) → кладут → работают инструментами.
    ///   Нужен большой инструмент (кувалда, сварка, пистолет, дрель, лом) — сперва к ящику с инструментами. Обе лапы заняты
    ///   (держать, стыковать) — инструмент кладут рядом и потом поднимают.
    /// Подносчики (v110): лёгкое (кирпич, трубы) держат небольшими кучами у мест работы — прораб ставит кучу, где скоро понадобится,
    ///   подносчики носят со складов; пустую и ненужную кучу убирает.
    /// Без работы — суета: проверяют построенное, ходят к ящику, переговариваются, перекур.
    /// </summary>
    public sealed partial class CCCrewBoss : MonoBehaviour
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

        [Header("v110: монтаж краном, кучи, инструменты, высота")]
        [Tooltip("Колонны, балки, пол, плиты в зоне крана — подаёт кран, коты стыкуют")]
        public bool CraneInstall = true;
        [Tooltip("Лёгкое: держать кучами у мест работы")]
        public CCCargo[] LightCargo = { CCCargo.Brick, CCCargo.Pipes };
        [Min(1)] public int PileSize = 5;
        [Tooltip("Куча нужна, если ближе этого (м) к месту работы нет кучи того же материала")]
        [Min(1f)] public float PileRadius = 6f;
        [Tooltip("Стремянки и подъёмники для работы на высоте")]
        public bool UseGear = true;
        [Tooltip("Выше этого (м над полом) — нужна стремянка/подъёмник")]
        [Min(0.1f)] public float GearFrom = 0.45f;
        [Tooltip("Без работы — суета (проверяют, ходят к ящику, переговариваются)")]
        public bool Bustle = true;

        [Header("v112: только монтаж каркаса")]
        [Tooltip("Только детали модуля краном: колонны, балки, пол, плиты. Кран берёт с поддонов внизу и несёт прямо к месту, " +
                 "склады на этаже пустые, подносчики курят, стены и трубы пока не строят")]
        public bool ModuleOnly = true;
        [Tooltip("Монтаж: сколько секунд крепят деталь после того, как отцепили (не меньше)")]
        [Min(1f)] public float InstallWorkMin = 6f;
        [Tooltip("v134: бригады с ролями — сколько секунд монтажники крепят деталь (кувалда, сверло, болты), пока сварщик проваривает стыки")]
        [Min(3f)] public float MountWorkMin = 14f;
        [Tooltip("v136: детали ниже пола котов (под готовой крышей) достраивать «изнутри» сами, без крана. Выключено — без крана не появляется ничего")]
        public bool AutoBelow = false;
        [Tooltip("v139: строго по этажам: пока на нижнем этаже есть деталь, которую может поставить кран, выше не работают (этаж не пропускается)")]
        public bool StrictFloors = true;
        [Tooltip("v139: пока бригада крепит и варит деталь, кран уже везёт следующую и ждёт над местом")]
        public bool Prefetch = true;
        private float _nextStall;
        [Tooltip("v124: во сколько раз быстрее краны поворачивают, катят тележку и поднимают крюк (1 — как настроено у крана)")]
        [Range(1f, 4f)] public float CraneSpeed = 2.2f;
        [Tooltip("v130: у каждого крана своя бригада из 4 с ролями: монтажники А и Б (принимают и стыкуют), сигнальщик, сварщик. " +
                 "Выкл — общий пул котов-универсалов (v121)")]
        public bool FixedCrews = true;

        private const float CatReach = 0.9f;            // руки кота над полом, м (стоя под деталью)

        private enum Phase { ToPickup, Pickup, Carry, PutDown, Work, Cheer, GetTool, Climb, InstSpots, InstWait, InstGuide, InstDock, InstUnhook, Pack }
        private enum Kind { Build, Haul, Install }

        /// <summary>Кот лезет на высоту: со стремянки, на подъёмнике или по-старому (сам).</summary>
        private sealed class Reach
        {
            public CCCrewCat Cat;
            public Vector3 Spot, Base, Face;
            public float Elev, Until;
            public CCLiftGear Gear;
            public int Step;
            public bool Done;
            public bool Box;                                    // v112: коробку (сварочный аппарат) поставить внизу, у основания
            public bool Top;                                    // v113: точка наверху (плита соседа / балка): залезть у основания и шагнуть
            public Vector3[] Beam;                              // v113: дальше пройти по балкам через эти точки (v115: у верёвки — край и низ)
            public bool Rope;                                   // v115: альпинист — спуск по верёвке с края
            public int Tries;                                   // v116: сколько раз перекладывали место (не дошёл)
            public bool HasAlt; public Vector3 Alt; public float FloorY;   // v118: не залезть наверх — запасное место снизу (со стремянки)
            public bool Failed;                                 // v116: так и не дошёл — задание отменить, не работать одному
            public float WaitUntil;
        }

        /// <summary>v112: собрать за собой — слезть, дойти до положенного инструмента и коробки, забрать.</summary>
        private sealed class Pack { public int St; public float Until; public bool Box; public Vector3 At; }

        private sealed class Job
        {
            public Kind Kind;
            public CCBrigade B;
            public CCCrewCat Lead, Help;
            public CCCargo Cargo;
            public CCMaterialStock From, To;
            public CCHouseBuild Site;
            public int Piece = -1, Trips;
            public bool Carrying, TookReserve, PutReserve, HadHelp, Installed, Released;
            public Phase P;
            public float Until, Deadline, WorkFrom, WorkLen;
            public CCWorkCrane Crane;
            public Reach RL, RH;
            public CCToolBox Box;
            public CCTool NeedTool;
            public int NeedMask;                                // v112: какие большие инструменты взять в ящике (биты CCTool)
            public Vector3 SpotL, SpotH;
            public bool Begun;                                  // v112: кран уже несёт деталь (иначе — бригада в очереди у крана)
            public bool HasPlan; public SpotPlan PA, PB;        // v128: места пары, проверенные при выдаче задания
            public int Swaps; public float WaitFrom;            // v128: сколько раз меняли кота; с какого времени ждут на месте
            public Pack PL, PH;
            // v134/v160: сварщик [3] и сигнальщик-командир [2] участвуют в 3-этапном монтаже каждой детали
            public CCCrewCat Weld, Sig;
            // v135/v160: сценарии монтажа (монтажник А, Б, сварщик, сигнальщик) и стадии работы (0 осадка → 1 сварка → 2 болгарки)
            public Routine RA, RB, RW, RS; public bool HasJ; public Vector3 JA, JB, WA, WB;
            public int WorkStage; public bool HighWork, GlassWork, StayA, StayB;
            public Vector3 TA, TB; public bool SteppedIn;      // v136: точки у самого стыка; пара уже шагнула к детали
            public float T0;                                    // v137: когда выдано задание
            public bool BeamA, BeamB; public Vector3 SA, SA2, SB, SB2;   // v138: монтажник работает с балки (точки на балке у стыка)
            public CraneReq Req; public float ReqAt, HoverAt;  // v140: заказ крану «подай деталь» (в очереди крана); кран завис над местом
        }

        private sealed class CatState
        {
            public Job Job; public int Done; public float RestUntil, IdleAt, NextIdleMove;
            public float IdleUntil; public CCCrewActivity IdleAct; public Vector3 IdleFace; public bool HasFace;
            // v113: подсобная работа у своего крана (сигнальщик, доварить/проверить, рядом с точкой)
            public Sup Sup; public float SupUntil, SupFrom; public Vector3 SupSpot, SupFace; public int SupPiece = -1; public CCWorkCrane SupCrane;
            // v160: индивидуальное рандомное поведение при ожидании (без синхронного нагибания!)
            public CCCrewActivity HangAct; public float HangNextAt, HangRoamAt;
            public float HopAt;                                 // v133: когда можно снова перебрасывать с «островка»
        }

        private readonly List<Job> _jobs = new List<Job>();
        private readonly Dictionary<CCCrewCat, CatState> _cats = new Dictionary<CCCrewCat, CatState>();
        private readonly Dictionary<long, float> _blocked = new Dictionary<long, float>();
        private float _next, _nextPiles;
        private bool _started;

        private static bool Server => InstanceFinder.IsServerStarted;

        private void Awake() { Instance = this; ApplySkins(); }
        private void OnDestroy() { if (Instance == this) Instance = null; }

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
                            if (r.name == "Каска бригады") continue;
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
            if (Input.GetKeyDown(DebugPanelKey)) _panel = !_panel;
            if (now >= _nextCranes) { _nextCranes = now + 10f; AssignCranes(); }
            foreach (Job j in _jobs.ToArray()) Step(j, now);
            if (now >= _nextPiles) { _nextPiles = now + 2f; UpdateLevels(); WhyIdle(now); if (ModuleOnly) EnforceModuleOnly(now); else ManagePiles(now); }
            if (now < _next) return;
            _next = now + ThinkInterval;
            if (ModuleOnly && CraneInstall) { PumpCranes(now); AssignAll(now); return; }          // v140: сперва очередь кранов                  // v121: все строители — универсалы, общий пул на все краны
            for (int b = 0; b < Brigades.Count; b++) Assign(Brigades[b], now);
        }

        private void Begin()
        {
            _started = true;
            _jobs.Clear(); _cats.Clear();
            for (int b = 0; b < Brigades.Count; b++)
                foreach (CCCrewCat c in Brigades[b].Cats)
                    if (c != null && c.IsServerInitialized)
                    {
                        _cats[c] = new CatState { IdleUntil = Time.time + UnityEngine.Random.Range(0.5f, 4f) };
                        c.ServerSetBrigade(b);
                        c.BigTool = Brigades[b].StartTool;
                        c.Kit = Brigades[b].StartTool != CCTool.None ? 1 << (int)Brigades[b].StartTool : 0;
                        // v122: универсалы — весь монтажный набор с собой с начала (не бегают к ящику перед каждой деталью)
                        if (ModuleOnly && FixedCrews && Brigades[b].Role == CCCrewRole.Builders)
                        {
                            int idx = Brigades[b].Cats.IndexOf(c);                                   // v130: инструменты по роли
                            c.Kit = RoleKit(idx); c.BigTool = RoleTool(idx);
                        }
                        else if (ModuleOnly && Brigades[b].Role == CCCrewRole.Builders)
                            foreach (CCTool t in new[] { CCTool.Sledge, CCTool.Welder, CCTool.NailGun, CCTool.Drill, CCTool.Crowbar, CCTool.Grinder })
                                c.Kit |= 1 << (int)t;
                        c.ServerSetTool(c.BigTool);
                        SyncBox(c);
                        c.SimpleMove = ModuleOnly && FixedCrews && (Brigades[b].Role == CCCrewRole.Builders || Brigades[b].Role == CCCrewRole.Masons);   // v131 (v140: и каменщики)
                        c.HopItems = true;                                                                 // v158: перепрыгивают/обходят бидоны и кастрюли, отталкивают мелочь лапой
                        c.ServerSetRank(2);
                    }

            // v101: крыша-арена — склады и бытовка уже переставлены стройкой, котов ставим к бытовке своей бригады
            var placed = new HashSet<CCCrewCat>();
            var ordered = new HashSet<CCHouseBuild>();
            foreach (CCBrigade br in Brigades)
            {
                if (br.Site == null || !br.Site.AutoArena) continue;
                br.Site.EnsureArena();
                if (!br.Site.Arena.Ok) continue;
                // v133: «только монтаж» — всегда «клетка за клеткой» снизу вверх (кубик «волной/вразнобой» запирал этажи)
                if (ModuleOnly && ordered.Add(br.Site)) br.Site.ServerSetOrder(CCBuildStyle.Order.ByCell);
                // v133/v175: точку сбора высотной бригады (PreferredFloor >= 0) НЕ спускаем на нижнюю крышу!
                if (br.PreferredFloor < 0 && br.RestPoint != null && br.Site.House != null && !CCArena.OpenRoof(br.Site.House, br.Site.Arena.Floor, br.RestPoint.position))
                {
                    Vector3 toward = br.Crane != null ? br.Crane.Tower : br.RestPoint.position;
                    if (CCArena.NearestOpenRoof(br.Site.House, br.Site.Arena.Floor, toward, out Vector3 np))
                    {
                        Debug.Log($"[Прораб] {br.Name}: точка сбора {br.RestPoint.position} — под крышей/над дырой, переношу на открытую крышу {np}", this);
                        br.RestPoint.position = np;
                    }
                }
                Vector3 rest = br.RestPoint != null ? br.RestPoint.position : br.Site.Arena.Rest;
                int k = 0;
                foreach (CCCrewCat c in br.Cats)
                    if (c != null && c.IsServerInitialized && placed.Add(c)) c.ServerPlace(CCArena.CatSpot(rest, k++, Mathf.Max(1, br.Cats.Count)));
            }
        }

        private CatState S(CCCrewCat c)
        {
            if (!_cats.TryGetValue(c, out CatState s)) { s = new CatState(); _cats[c] = s; }
            return s;
        }

        private static Vector3 Zone(CCBrigade b, CCCrewCat lead) =>
            b.StayInZone && b.RestPoint != null ? b.RestPoint.position : lead.Position;

        // ───────── раздача работы ─────────

        private void Assign(CCBrigade b, float now)
        {
            var free = new List<CCCrewCat>();
            foreach (CCCrewCat c in b.Cats)
            {
                if (c == null || !c.IsServerInitialized) continue;
                CatState s = S(c);
                if (s.Job != null) continue;
                if (c.Attached) { c.Status = "спускается на подъёмнике"; continue; }   // ещё на подъёмнике — ждёт, пока опустится
                if (now < s.RestUntil) { c.ServerSetActivity(CCCrewActivity.Rest); c.Status = "перекур"; continue; }
                free.Add(c);
            }
            if (free.Count == 0) return;

            while (free.Count > 0)
            {
                Job j = null;
                if (b.Role == CCCrewRole.Builders)
                {
                    j = MakeInstall(b, free);
                    if (j == null && !ModuleOnly) j = MakeBuild(b, free);
                }
                else if (!ModuleOnly) j = MakeHaul(b, free);
                else { foreach (CCCrewCat c in free) Smoke(b, c, now); return; }     // v112: подносчики пока курят
                if (j == null) break;
                free.Remove(j.Lead); if (j.Help != null) free.Remove(j.Help);
                BeginJob(j, now);
            }
            CCWorkCrane mine = b.Role == CCCrewRole.Builders && ModuleOnly ? CraneOf(b) : null;
            foreach (CCCrewCat c in free)
            {
                if (mine != null) Support(b, c, mine, now);                                  // v113: никто не стоит — подсобка у своего крана
                else Idle(b, c, now);
            }
        }

        private static bool Structural(CCHouseBuild.Piece p) =>
            (p.Stage == CCPieceStage.Columns || p.Stage == CCPieceStage.Beams || p.Stage == CCPieceStage.Floor || p.Stage == CCPieceStage.Slab) &&
            (p.Cargo == CCCargo.Steel || p.Cargo == CCCargo.Slab);

        private static Vector3 Top(CCHouseBuild.Piece p) => p.Bounds.center + Vector3.up * p.Bounds.extents.y;

        /// <summary>Эту деталь подаст кран (в зоне какого-нибудь крана и на поддонах есть такой груз).</summary>
        private bool CraneCanDo(CCHouseBuild site, CCHouseBuild.Piece p)
        {
            if (!CraneInstall || !Craneable(site, p)) return false;
            foreach (CCWorkCrane c in CCWorkCrane.All)
                if (c != null && c.IsServerInitialized && CraneGets(c, site, p)) return true;
            return false;
        }

        private Job MakeInstall(CCBrigade b, List<CCCrewCat> free)
        {
            if (!CraneInstall || free.Count < 2 || CCWorkCrane.All.Count == 0) return null;
            CCHouseBuild site = b.Site;
            if (site == null || !site.IsServerInitialized || site.Finished) return null;
            Vector3 zone = Zone(b, free[0]);
            CCWorkCrane own = CraneOf(b);
            foreach (CCWorkCrane crane in CCWorkCrane.All)
            {
                if (crane == null || !crane.IsServerInitialized) continue;
                if (own != null && crane != own) continue;                                    // v113: бригада работает только со своим краном
                if (own != null) zone = Focus(crane);
                int queued = 0; bool busy = false;
                foreach (Job q in _jobs) if (q.Kind == Kind.Install && q.Crane == crane) { queued++; if (q.Begun) busy = true; }
                if (queued >= 2) continue;                                                     // v112: один монтирует, одна бригада ждёт следующую
                if (queued == 0 && !crane.InstallFree) { crane.ServerHold(4f); continue; }      // кран занят материалом — пусть потом не берёт новый
                int piece = site.ServerPickNearest(zone, p => Craneable(site, p) && !Skipped(site, p.Index) && LevelOk(site, p) && !Blocked(b, site, p.Index) && CraneGets(crane, site, p));
                if (piece < 0) continue;
                CCHouseBuild.Piece pc = site.Pieces[piece];
                CCCrewCat lead = Nearest(free, pc.Bounds.center, null);
                CCCrewCat help = Nearest(free, pc.Bounds.center, lead);
                if (lead == null || help == null) return null;
                var job = new Job { Kind = Kind.Install, B = b, Site = site, Piece = piece, Lead = lead, Help = help, Crane = crane, Cargo = pc.Cargo };
                if (!site.ServerClaim(piece, job)) continue;
                crane.ServerHold(6f);                                                          // v117: кран поедет, только когда коты встанут по местам
                return job;
            }
            return null;
        }

        private Job MakeBuild(CCBrigade b, List<CCCrewCat> free)
        {
            CCHouseBuild site = b.Site;
            if (site == null || !site.IsServerInitialized || site.Finished) return null;
            CCCrewCat lead = free[0];
            bool pairOk = free.Count >= 2;
            Vector3 zone = Zone(b, lead);
            int piece = site.ServerPickNearest(zone, p =>
                (pairOk || !p.Pair) && !Blocked(b, site, p.Index) && !CraneCanDo(site, p) && FindSource(p.Cargo, lead.Position) != null);
            if (piece < 0)
            {
                // тяжёлое есть, а напарника нет — кот ждёт, пока кто-то освободится
                if (!pairOk && site.ServerPickNearest(zone, p => p.Pair && !CraneCanDo(site, p) && FindSource(p.Cargo, lead.Position) != null) >= 0)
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
                if (to == null || !to.IsServerInitialized || to.Room <= 0) continue;
                float fill;
                if (to.Role == CCStockRole.Pile)                                       // v110: куча у места работы
                {
                    if (!to.Placed || to.Count + to.Incoming >= to.Want) continue;
                    fill = (to.Count + to.Incoming) / (float)Mathf.Max(1, to.Want) - 0.5f;   // кучи — раньше складов
                    if (FindHaulSource(to.Cargo, to.transform.position, to) == null) continue;
                }
                else if (to.Role == CCStockRole.Site)
                {
                    if (FindDelivery(to.Cargo, to.transform.position) == null) continue;
                    fill = to.Count / (float)Mathf.Max(1, to.Max);
                }
                else continue;
                if (CCCrew.Heavy(to.Cargo) && !pairOk) continue;
                if (b.Site != null && Vector3.Distance(to.transform.position, b.Site.transform.position) > 200f) continue;
                if (fill < bestFill) { bestFill = fill; bestTo = to; }
            }
            if (bestTo == null) return null;
            CCMaterialStock from = bestTo.Role == CCStockRole.Pile ? FindHaulSource(bestTo.Cargo, bestTo.transform.position, bestTo) : FindDelivery(bestTo.Cargo, bestTo.transform.position);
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

        /// <summary>Откуда брать строителю: куча или склад у дома (ближайшие), нет — склад доставки.</summary>
        private static CCMaterialStock FindSource(CCCargo c, Vector3 near)
        {
            CCMaterialStock best = null; float d = float.MaxValue; bool bestSite = false;
            foreach (CCMaterialStock s in CCMaterialStock.All)
            {
                if (s == null || !s.IsServerInitialized || s.Cargo != c || s.Available <= 0 || s.Role == CCStockRole.Ground) continue;
                bool site = s.Role == CCStockRole.Site || s.Role == CCStockRole.Pile;
                float x = (s.transform.position - near).sqrMagnitude;
                if (best == null || (site && !bestSite) || (site == bestSite && x < d)) { best = s; d = x; bestSite = site; }
            }
            return best;
        }

        /// <summary>Откуда подносчику нести в кучу: склад у дома / у крана / доставки (не другая куча и не поддон на земле).</summary>
        private static CCMaterialStock FindHaulSource(CCCargo c, Vector3 near, CCMaterialStock except)
        {
            CCMaterialStock best = null; float d = float.MaxValue;
            foreach (CCMaterialStock s in CCMaterialStock.All)
            {
                if (s == null || s == except || !s.IsServerInitialized || s.Cargo != c || s.Available <= 0) continue;
                if (s.Role == CCStockRole.Ground || s.Role == CCStockRole.Pile) continue;
                float x = (s.transform.position - near).sqrMagnitude;
                if (x < d) { d = x; best = s; }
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

        private void Block(CCHouseBuild site, int piece)
        {
            _blocked[((long)site.GetInstanceID() << 20) ^ piece] = Time.time + 25f;
            // v118: трижды сорвалось — коты туда не попадают: пропустить совсем, чтобы этаж не стоял из-за одной детали
            var key = (site, piece);
            _fails.TryGetValue(key, out int n);
            _fails[key] = ++n;
            if (n == 3)
            {
                _skipUntil[key] = Time.time + 90f; _fails[key] = 0;                                    // v139: отложить на 90 с, потом снова пробовать (не навсегда)
                Debug.LogWarning($"[Прораб] «{site.name}»: {site.Pieces[piece].Label} — трижды не вышло (коты не могут подойти). Откладываю на 90 с", site);
            }
        }
        private readonly Dictionary<(CCHouseBuild, int), float> _skipUntil = new Dictionary<(CCHouseBuild, int), float>();

        private readonly Dictionary<(CCHouseBuild, int), int> _fails = new Dictionary<(CCHouseBuild, int), int>();
        private bool Skipped(CCHouseBuild site, int piece) => _skipUntil.TryGetValue((site, piece), out float t) && Time.time < t;

        // ───────── кучи лёгкого материала (v110) ─────────

        private bool IsLight(CCCargo c)
        {
            if (LightCargo == null) return false;
            foreach (CCCargo x in LightCargo) if (x == c) return true;
            return false;
        }

        private void ManagePiles(float now)
        {
            var piles = new List<CCMaterialStock>();
            foreach (CCMaterialStock s in CCMaterialStock.All)
                if (s != null && s.IsServerInitialized && s.Role == CCStockRole.Pile) piles.Add(s);
            if (piles.Count == 0) return;
            var demand = new Dictionary<CCMaterialStock, int>();
            var sites = new HashSet<CCHouseBuild>();
            foreach (CCBrigade b in Brigades) if (b.Site != null && b.Site.IsServerInitialized) sites.Add(b.Site);
            float r2 = PileRadius * PileRadius;
            foreach (CCHouseBuild site in sites)
            {
                for (int i = 0; i < site.Pieces.Count; i++)
                {
                    CCHouseBuild.Piece p = site.Pieces[i];
                    if (p.Built || !IsLight(p.Cargo) || !site.Ready(i)) continue;
                    Vector3 at = FloorUnder(site.WorkPoint(p), site.CellFloor(p.Cell).y);
                    CCMaterialStock near = null; float nd = r2;
                    foreach (CCMaterialStock pl in piles)
                    {
                        if (!pl.Placed || pl.Cargo != p.Cargo) continue;
                        float d = (pl.transform.position - at).sqrMagnitude;
                        if (d < nd) { nd = d; near = pl; }
                    }
                    if (near == null)
                    {
                        foreach (CCMaterialStock pl in piles)
                        {
                            if (pl.Placed || !pl.Idle) continue;
                            Vector3 spot = PileSpot(site, p, at);
                            if (pl.ServerPlace(spot, p.Cargo, PileSize)) { near = pl; if (Log) Debug.Log($"[Прораб] куча {CCCrew.Name(p.Cargo)} у {p.Label}", this); }
                            break;
                        }
                    }
                    if (near == null) continue;
                    near.NeededAt = now;
                    demand[near] = (demand.TryGetValue(near, out int n) ? n : 0) + Mathf.Max(1, p.Units);
                }
            }
            foreach (CCMaterialStock pl in piles)
            {
                if (!pl.Placed) continue;
                if (demand.TryGetValue(pl, out int n)) pl.Want = Mathf.Clamp(n, 1, Mathf.Min(PileSize, pl.Max));
                else pl.Want = 0;
                if (pl.Idle && now - pl.NeededAt > 25f) pl.ServerPark();
            }
        }

        /// <summary>Место для кучи: рядом с местом работы, на полу, чуть в стороне от детали.</summary>
        private static Vector3 PileSpot(CCHouseBuild site, CCHouseBuild.Piece p, Vector3 at)
        {
            Vector3 cell = site.CellFloor(p.Cell);
            Vector3 away = Vector3.ProjectOnPlane(at - cell, Vector3.up);
            if (away.sqrMagnitude < 0.01f) away = Vector3.right;
            Vector3 want = at + away.normalized * 1.2f + Vector3.Cross(Vector3.up, away.normalized) * 0.8f;
            if (NavMesh.SamplePosition(want, out NavMeshHit h, 2.5f, NavMesh.AllAreas)) return h.position;
            if (NavMesh.SamplePosition(at, out h, 3f, NavMesh.AllAreas)) return h.position;
            return at;
        }

        private static Vector3 FloorUnder(Vector3 p, float floorY) => new Vector3(p.x, Mathf.Min(p.y, floorY + 0.05f), p.z);

        // ───────── высота: стремянка / подъёмник (v110) ─────────

        private Reach MakeReach(CCCrewCat c, Vector3 spot, Vector3 face, float floorY, bool box = false)
        {
            var r = new Reach { Cat = c, Spot = spot, Face = face, Box = box && c.BoxTool != CCTool.None, FloorY = floorY };
            Vector3 b = new Vector3(spot.x, floorY, spot.z);
            r.Base = SnapFloor(b, floorY, c.Position, face);                                  // v113: только на навмеш и достижимо
            r.Elev = spot.y - r.Base.y;
            if (r.Elev <= GearFrom) { r.Step = 10; r.Spot = r.Base; return r; }
            if (UseGear)
            {
                CCLiftGear g = CCLiftGear.Nearest(Mathf.Max(0f, r.Elev - 0.6f), r.Base);     // с верхней ступеньки достаёт ещё ~0.6 м
                if (g != null && g.ServerReserve(c)) { r.Gear = g; r.Step = 1; return r; }
                r.Step = 12; r.WaitUntil = Time.time + 60f;                                  // v113: все стремянки заняты — подождать
                return r;
            }
            r.Step = 10; r.Spot = r.Base; r.Elev = 0f;                                       // v116: без стремянок — работает снизу, по воздуху не лезет
            return r;
        }

        /// <summary>Шаг подъёма на высоту. true — кот на месте.</summary>
        private bool StepReach(Reach r, float now)
        {
            if (r == null || r.Done) return true;
            CCCrewCat c = r.Cat;
            if (c == null) return true;
            switch (r.Step)
            {
                case 10: c.GoTo(r.Spot); c.ServerSetActivity(CCCrewActivity.Walk); r.Step = 11; return false;
                case 12:                                                                    // v113: ждёт свободную стремянку у места
                {
                    CCLiftGear g = CCLiftGear.Nearest(Mathf.Max(0f, r.Elev - 0.6f), r.Base);
                    if (g != null && g.ServerReserve(c)) { r.Gear = g; r.Step = 1; return false; }
                    if (now > r.WaitUntil) { r.Spot = r.Base; r.Elev = 0f; r.Step = 10; return false; }   // v116: долго нет — снизу, не по воздуху
                    if ((c.Position - r.Base).sqrMagnitude > 4f && c.Arrived) { c.GoTo(r.Base); c.ServerSetActivity(CCCrewActivity.Walk); }
                    else if (c.Arrived) { c.ServerSetActivity(CCCrewActivity.WaitPartner); c.FaceTo(r.Face); }
                    c.Status = "ждёт стремянку";
                    return false;
                }
                case 40: c.GoTo(r.Base); c.ServerSetActivity(CCCrewActivity.Walk); c.Status = "к месту подъёма"; r.Step = 41; return false;
                case 41:
                    if (c.LostPath && Retry(r)) return false;
                    if (c.LostPath) { r.Done = true; c.FaceTo(r.Face); return true; }        // v121: не залезть — работает снизу, где стоит
                    if (!c.Arrived) return false;
                    if (r.Box) BoxAtBase(c, r);
                    c.ServerClimbTo(r.Spot, r.Base); c.Status = "лезет наверх"; r.Step = 42; return false;
                case 42:
                    if (!c.Arrived && !c.LostPath) return false;
                    if (r.Rope && r.Beam != null && r.Beam.Length >= 2)                          // v115: альпинист — через край и вниз по верёвке
                    { c.ServerRappel(r.Spot, r.Beam[0], r.Beam[1]); c.Status = "спускается на верёвке"; r.Step = 43; return false; }
                    if (r.Beam != null && r.Beam.Length > 0) { c.ServerWalkBeam(r.Beam); c.Status = "идёт по балке"; r.Step = 43; return false; }
                    r.Done = true; c.FaceTo(r.Face); return true;
                case 43:
                    if (!c.Arrived && !c.LostPath) return false;
                    r.Done = true; c.FaceTo(r.Face); return true;
                case 11:
                    if (c.LostPath && Retry(r)) return false;
                    if (c.Arrived && !r.Top && r.Gear == null && r.Tries < 3)                    // v133: «пришёл», но не туда (конец неполного пути) — ещё раз
                    {
                        Vector3 dd = c.Position - r.Spot; dd.y = 0f;
                        float tol = FixedCrews ? 1.0f : 2f;
                        if (dd.sqrMagnitude > tol * tol) { r.Tries++; c.GoTo(r.Spot); return false; }
                    }
                    if (c.LostPath) { r.Failed = true; r.Done = true; return true; }          // v168: не дошёл — честно ставим Failed, не висим 75 с в InstWait!
                    if (c.Arrived) { r.Done = true; c.FaceTo(r.Face); if (r.Box && r.Elev <= GearFrom) BoxAtBase(c, r); }
                    return r.Done;
                case 1:
                    c.GoTo(r.Gear.GrabPoint(c.Position));
                    c.ServerSetActivity(CCCrewActivity.Walk);
                    c.Status = r.Gear.Kind == CCLiftGear.GearKind.Ladder ? "идёт за стремянкой" : "идёт к подъёмнику";
                    r.Step = 2; return false;
                case 2:
                    if (!c.Arrived) { if (c.LostPath) { r.Gear.ServerRelease(c); r.Gear = null; r.Spot = r.Top ? r.Spot : r.Base; r.Step = r.Top ? 40 : 10; } return false; }
                    c.FaceTo(r.Gear.transform.position); c.ServerSetActivity(CCCrewActivity.PickUp);
                    r.Until = now + 0.7f; r.Step = 3; return false;
                case 3:
                {
                    if (now < r.Until) return false;
                    bool ladder = r.Gear.Kind == CCLiftGear.GearKind.Ladder;
                    if (ladder)
                    {
                        r.Gear.ServerCarry(c);
                        Vector3 dir = Vector3.ProjectOnPlane((r.Top ? r.Spot : r.Face) - r.Base, Vector3.up);
                        dir = dir.sqrMagnitude > 0.01f ? dir.normalized : Vector3.forward;
                        c.GoTo(r.Base - dir * 0.45f);
                        c.ServerSetActivity(CCCrewActivity.LadderCarry);
                        c.Status = "несёт сложенную лестницу";
                    }
                    else
                    {
                        // v170: кот ЗАХОДИТ НА ПЛОЩАДКУ подъёмника к пульту и САМ ведёт его по крыше (как игрок!)
                        c.ServerAttach(r.Gear.PlatformT, r.Gear.DriverLocalOffset, r.Base);
                        r.Gear.ServerRide(c);
                        r.Gear.ServerDriveTo(c, r.Base, r.Top ? r.Spot : r.Face);
                        c.ServerSetActivity(CCCrewActivity.LiftDrive);
                        c.Status = "едет на подъёмнике к месту";
                    }
                    r.Step = 4; return false;
                }
                case 4:
                {
                    bool ladder = r.Gear.Kind == CCLiftGear.GearKind.Ladder;
                    if (ladder)
                    {
                        if (!c.Arrived)
                        {
                            c.ServerSetActivity(CCCrewActivity.LadderCarry);
                            if (c.LostPath) { r.Gear.ServerRelease(c); r.Gear = null; r.Spot = r.Top ? r.Spot : r.Base; r.Step = r.Top ? 40 : 10; }
                            return false;
                        }
                        r.Gear.ServerSetDown(r.Base, r.Top ? r.Spot : r.Face);
                        if (r.Box) BoxAtBase(c, r);
                        if (r.Top) { c.ServerClimbTo(r.Spot, r.Base); r.Step = 42; c.Status = "лезет по лестнице наверх"; }
                        else
                        {
                            // v170: раскладываем реальный шарнир 2-секционной лестницы (без растягивания по Y!)
                            float hh = Mathf.Clamp(r.Elev - 0.85f, 0.4f, Mathf.Max(0.5f, r.Gear.UnfoldedLength * 0.88f));
                            r.Gear.ServerRaise(hh);
                            c.FaceTo(r.Face);
                            c.ServerSetActivity(CCCrewActivity.Inspect);
                            r.Step = 7; c.Status = "раскладывает лестницу";
                        }
                        return false;
                    }
                    else
                    {
                        if (r.Gear == null) { r.Done = true; return true; }
                        if (r.Gear.Driving)
                        {
                            c.FaceTo(r.Gear.transform.position + r.Gear.transform.forward * 5f);
                            c.ServerSetActivity(CCCrewActivity.LiftDrive);
                            return false;
                        }
                        if (r.Gear.DriveFailed)
                        {
                            c.ServerDetach();
                            r.Gear.ServerRelease(c); r.Gear = null;
                            r.Spot = r.Top ? r.Spot : r.Base; r.Step = r.Top ? 40 : 10;
                            return false;
                        }
                        // доехали — поднимаем площадку ровно сбоку от балки (каска ниже нижней полки, руки на шве!)
                        if (r.Box) BoxAtBase(c, r);
                        float liftNeed = Mathf.Max(0f, r.Elev - 1.60f);
                        r.Gear.ServerRaise(liftNeed);
                        c.FaceTo(r.Face);
                        c.ServerSetActivity(CCCrewActivity.LiftDrive);
                        c.Status = "поднимается на подъёмнике";
                        r.Step = 6;
                        return false;
                    }
                }
                case 7:
                {
                    if (r.Gear == null) { r.Done = true; return true; }
                    c.FaceTo(r.Face);
                    if (!r.Gear.AtTarget) return false;
                    float hh = Mathf.Clamp(r.Elev - 0.90f, 0.4f, Mathf.Max(0.5f, r.Gear.UnfoldedLength * 0.86f));
                    Vector3 topPt = r.Gear.LadderClimbPoint(hh);
                    Vector3 baseClimb = r.Gear.LadderClimbPoint(0.2f);
                    c.ServerClimbTo(topPt, baseClimb, true);
                    r.Step = 5; c.Status = "лезет по разложенной лестнице";
                    return false;
                }
                case 5: if (c.Arrived || c.LostPath) { r.Done = true; c.FaceTo(r.Face); } return r.Done;
                case 6:
                    c.FaceTo(r.Face);
                    if (r.Gear == null) { r.Done = true; return true; }
                    if (r.Gear.AtTarget)
                    {
                        if (r.Top && (r.Spot - c.Position).sqrMagnitude < 4.5f * 4.5f)
                        {
                            // доехали подъёмником до соседней плиты/этажа — шагаем на плиту
                            c.ServerDetach();
                            c.ServerStepTo(r.Spot);
                            r.Step = 42;
                            c.Status = "выходит с подъёмника на этаж";
                            return false;
                        }
                        r.Done = true;
                        c.ServerSetActivity(CCCrewActivity.Idle);
                    }
                    return r.Done;
            }
            return r.Done;
        }

        /// <summary>v116: не дошёл до места — один раз переложить точку рядом (куда точно есть путь), второй раз — провал.</summary>
        private bool Retry(Reach r)
        {
            if (r.Top && r.HasAlt)                                                          // v118: наверх не попасть — работать снизу
            {
                CCCrewCat cc = r.Cat;
                if (r.Gear != null) { r.Gear.ServerRelease(cc); r.Gear = null; }
                r.Top = false; r.Rope = false; r.Beam = null; r.HasAlt = false; r.Tries = 0;
                r.Spot = r.Alt;
                r.Base = SnapFloor(new Vector3(r.Alt.x, r.FloorY, r.Alt.z), r.FloorY, cc.Position, r.Face);
                r.Elev = r.Alt.y - r.Base.y;
                if (r.Elev <= GearFrom) { r.Spot = r.Base; r.Step = 10; }
                else { r.Step = 12; r.WaitUntil = Time.time + 60f; }
                cc.Stop();
                return true;
            }
            if (r.Tries >= 2) return false;                                                  // v121: дважды не вышло — работает оттуда, где стоит (без отмены)
            r.Tries++;
            CCCrewCat c = r.Cat;
            float fy = r.FloorY != 0f ? r.FloorY : r.Base.y;
            if (r.Top) { r.Base = ClosestReach(c.Position, r.Base, fy); r.Step = 40; }
            else { r.Spot = ClosestReach(c.Position, r.Spot, fy); r.Base = r.Spot; r.Step = 10; }
            c.Stop();
            return true;
        }

        /// <summary>Работа на высоте окончена: стремянка остаётся стоять, подъёмник едет вниз (кот сходит на следующем шаге).</summary>
        private static void EndReach(Reach r)
        {
            if (r == null || r.Gear == null || r.Cat == null) return;
            r.Gear.ServerRelease(r.Cat);
            r.Gear = null;
        }

        // ───────── инструменты (v110) ─────────

        /// <summary>Первый большой инструмент из движений, которого у кота нет (None — всё есть).</summary>
        private static CCTool MissingTool(CCCrewCat c, CCWorkMove[] moves)
        {
            if (moves == null) return CCTool.None;
            foreach (CCWorkMove m in moves)
            {
                CCTool t = CCCrew.ToolFor(m);
                if (t != CCTool.None && !c.HasTool(t)) return t;
            }
            return CCTool.None;
        }

        /// <summary>Инструмент под движение: None — убрать; иначе — точно нужный инструмент.
        /// v165: НИКОГДА не держит болгарку и сварочник одновременно — при смене инструмента со сварки аппарат в руке убирается!</summary>
        private static void UseTool(CCCrewCat c, CCTool t, float floorY, bool placeBox = true)
        {
            if (t == CCTool.None)
            {
                if (c.Tool != CCTool.None) c.ServerSetTool(CCTool.None);
                if (c.BoxTool != CCTool.None && !c.BoxPlaced) c.ServerSetBox(CCTool.None);
                return;
            }
            if (c.ToolLying == t) { c.ServerToolUp(); return; }
            if (!c.HasTool(t)) c.Kit |= 1 << (int)t;
            // v165: берём НЕ сварку (например, болгарку/молоток) — если сварочник всё ещё в лапе, сразу убираем (стоящий на плите остаётся стоять!)
            if (t != CCTool.Welder && c.BoxTool != CCTool.None && !c.BoxPlaced)
                c.ServerSetBox(CCTool.None);
            c.ServerSetTool(t);
            // v112/v165: сварка — выдаём сварочный аппарат в левую лапу; при работе ставим на реальную поверхность (плиту или балку, не в воздух!)
            if (t == CCTool.Welder)
            {
                if (c.BoxTool != CCTool.Welder) c.ServerSetBox(CCTool.Welder);
                if (placeBox && !c.BoxPlaced && !c.Attached && !c.OnBeam)
                {
                    if (FindSolidBoxSpot(c, floorY, out Vector3 at))
                        c.ServerBoxDown(at);
                }
            }
        }

        /// <summary>v164: найти твёрдую точку (плита или балка) рядом с котом для установки сварочного аппарата — никогда не вешать в воздухе!</summary>
        private static bool FindSolidBoxSpot(CCCrewCat c, float floorY, out Vector3 at)
        {
            Vector3 p = c.Position;
            Vector3 fwd = c.transform.forward; fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
            fwd.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            Vector3[] cands =
            {
                p - fwd * 0.42f - right * 0.45f,
                p - fwd * 0.45f + right * 0.45f,
                p - right * 0.42f,
                p + right * 0.42f,
                p - fwd * 0.35f,
            };
            for (int i = 0; i < cands.Length; i++)
            {
                Vector3 q = cands[i];
                if (Physics.Raycast(new Vector3(q.x, p.y + 0.5f, q.z), Vector3.down, out RaycastHit hit, 1.1f, ~0, QueryTriggerInteraction.Ignore))
                {
                    if (hit.collider != null && hit.collider.GetComponentInParent<CCCrewCat>() == null && Mathf.Abs(hit.point.y - p.y) < 0.45f)
                    {
                        at = hit.point;
                        return true;
                    }
                }
            }
            if (Mathf.Abs(p.y - floorY) < 0.35f && NavMesh.SamplePosition(new Vector3(p.x, floorY + 0.1f, p.z), out NavMeshHit nh, 0.7f, NavMesh.AllAreas))
            {
                at = nh.position;
                return true;
            }
            at = p;
            return false;
        }

        private static void PutToolsAway(CCCrewCat c)
        {
            if (c == null) return;
            if (c.ToolLying != CCTool.None) c.ServerToolUp();
            c.ServerBoxUp();
            c.ServerSetBox(CCTool.None);
            c.ServerSetTool(CCTool.None);
        }

        // ───────── v112: набор инструментов, коробка, уборка, только монтаж ─────────

        /// <summary>Каких больших инструментов не хватает коту на эту деталь (биты CCTool). Монтаж — ещё кувалда/лом для стыковки.</summary>
        private static int NeedMask(CCCrewCat c, CCHouseBuild.Piece p, bool install)
        {
            int m = 0;
            void Want(CCTool t) { if (t != CCTool.None && !CCCrew.Belt(t) && !c.HasTool(t)) m |= 1 << (int)t; }
            if (p.Moves != null) foreach (CCWorkMove mv in p.Moves) Want(CCCrew.ToolFor(mv));
            if (install && p.Stage != CCPieceStage.Walls) Want(p.Stage == CCPieceStage.Columns ? CCTool.Sledge : CCTool.Crowbar);
            return m;
        }

        private static CCTool FirstTool(int mask)
        {
            for (int i = 1; i < 16; i++) if ((mask & (1 << i)) != 0) return (CCTool)i;
            return CCTool.None;
        }

        private static string ToolList(int mask)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 1; i < 16; i++)
                if ((mask & (1 << i)) != 0) { if (sb.Length > 0) sb.Append(", "); sb.Append(CCCrew.ToolName((CCTool)i)); }
            return sb.ToString();
        }

        private static int Bits(int m) { int n = 0; while (m != 0) { n += m & 1; m >>= 1; } return n; }

        private static bool NeedsBox(CCHouseBuild.Piece p)
        {
            if (p.Moves != null) foreach (CCWorkMove mv in p.Moves) if (CCCrew.HasBox(CCCrew.ToolFor(mv))) return true;
            return p.HelperMove != CCWorkMove.None && CCCrew.HasBox(CCCrew.ToolFor(p.HelperMove));
        }

        /// <summary>Коробка кота — по его инструментам: сварка → аппарат, иначе пистолет → коробка гвоздей.</summary>
        private static void SyncBox(CCCrewCat c)
        {
            if (c == null || c.BoxPlaced) return;
            bool weld = c.BigTool == CCTool.Welder || (c.Kit & (1 << (int)CCTool.Welder)) != 0;
            bool nail = c.BigTool == CCTool.NailGun || (c.Kit & (1 << (int)CCTool.NailGun)) != 0;
            c.ServerSetBox(weld ? CCTool.Welder : nail ? CCTool.NailGun : CCTool.None);
        }

        /// <summary>Перед подъёмом — аппарат на пол у основания стремянки/подъёмника, сбоку (кабель тянется наверх).</summary>
        private static void BoxAtBase(CCCrewCat c, Reach r)
        {
            if (c.BoxTool == CCTool.None || c.BoxPlaced) return;
            Vector3 f = Vector3.ProjectOnPlane(r.Face - r.Base, Vector3.up);
            f = f.sqrMagnitude > 0.01f ? f.normalized : Vector3.forward;
            Vector3 side = Vector3.Cross(Vector3.up, f);
            c.ServerBoxDown(r.Base + side * 0.6f - f * 0.2f);
        }

        /// <summary>Уборка за собой: слезть (подъёмник — дождаться спуска), дойти до инструмента и коробки, забрать. true — всё.</summary>
        private static bool StepPack(CCCrewCat c, Pack k, float now)
        {
            if (c == null || k == null) return true;
            if (c.Attached) { c.Status = "спускается на подъёмнике"; return false; }
            switch (k.St)
            {
                case 0:
                {
                    bool tool = c.ToolLying != CCTool.None, box = c.BoxPlaced;
                    if (!tool && !box) return true;
                    k.Box = box && (!tool || (c.BoxAt - c.Position).sqrMagnitude <= (c.ToolLyingAt - c.Position).sqrMagnitude);
                    k.At = k.Box ? c.BoxAt : c.ToolLyingAt;
                    Vector3 d = Vector3.ProjectOnPlane(c.Position - k.At, Vector3.up);
                    Vector3 stand = k.At + (d.sqrMagnitude > 0.01f ? d.normalized : Vector3.forward) * 0.55f;
                    if ((c.Position - stand).sqrMagnitude > 0.4f)
                    {
                        c.GoTo(stand); c.ServerSetActivity(CCCrewActivity.Walk);
                        c.Status = k.Box ? "идёт за: " + CCCrew.BoxName(c.BoxTool) : "идёт за инструментом";
                    }
                    k.St = 1; return false;
                }
                case 1:
                    if (!c.Arrived && !c.LostPath) return false;
                    c.FaceTo(k.At);
                    c.ServerSetActivity(k.Box ? CCCrewActivity.BoxUp : CCCrewActivity.ToolUp);
                    c.Status = k.Box ? "берёт " + CCCrew.BoxName(c.BoxTool) : "поднимает инструмент";
                    k.Until = now + 0.8f; k.St = 2; return false;
                case 2:
                    if (now < k.Until) return false;
                    bool near(Vector3 p) => c.LostPath || (Vector3.ProjectOnPlane(p - c.Position, Vector3.up)).sqrMagnitude < 1.6f * 1.6f;
                    if (c.BoxPlaced && near(c.BoxAt)) c.ServerBoxUp();
                    if (c.ToolLying != CCTool.None && near(c.ToolLyingAt)) c.ServerToolUp();
                    if (c.LostPath) { c.ServerBoxUp(); if (c.ToolLying != CCTool.None) c.ServerToolUp(); }
                    k.St = 0; return false;
            }
            return true;
        }

        /// <summary>Бригада в очереди у крана: кран освободился — пусть несёт нашу деталь.</summary>
        /// <summary>v133: оба кота пары не дальше dist от своих мест (кран не едет «сам по себе», пока коты стоят далеко).</summary>
        private static bool PairNear(Job j, float dist)
        {
            foreach (Reach r in new[] { j.RL, j.RH })
            {
                if (r == null || r.Cat == null) continue;
                Vector3 d = r.Cat.Position - r.Spot; d.y = 0f;
                if (d.sqrMagnitude > dist * dist) return false;
            }
            return true;
        }

        private void TryBegin(Job j, float now)
        {
            foreach (Job q in _jobs) if (q != j && q.Kind == Kind.Install && q.Crane == j.Crane && q.Begun) { j.Crane.ServerHold(4f); return; }
            if (!j.Crane.InstallFree) { j.Crane.ServerHold(4f); return; }
            if (j.Crane.ServerBeginInstall(j.Site, j.Piece)) j.Begun = true;
        }

        private readonly HashSet<CCMaterialStock> _emptied = new HashSet<CCMaterialStock>();
        private float _nextReport;

        /// <summary>Только монтаж: краны не возят на этаж, склады на этаже пустые, на поддонах — только металл и плиты. Раз в 30 с — что вне кранов.</summary>
        private void EnforceModuleOnly(float now)
        {
            foreach (CCWorkCrane cr in CCWorkCrane.All)
            {
                if (cr == null || !cr.IsServerInitialized) continue;
                cr.FeedPads = false;
                foreach (CCMaterialStock pad in cr.Pads) Empty(pad);
                foreach (CCMaterialStock pal in cr.Pallets)
                    if (pal != null && pal.Cargo != CCCargo.Steel && pal.Cargo != CCCargo.Slab && pal.Cargo != CCCargo.Glass &&
                        !(HasMasons && (pal.Cargo == CCCargo.Brick || pal.Cargo == CCCargo.Mortar)) && !KeepCargo.Contains(pal.Cargo)) Empty(pal);   // v150: и то, что возят другим бригадам   // v115: стекло — фасад краном (v140: кирпич и раствор — каменщикам)
            }
            foreach (CCMaterialStock st in CCMaterialStock.All)
                if (st != null && !st.Keep && (st.Role == CCStockRole.Site || st.Role == CCStockRole.Delivery || st.Role == CCStockRole.Pile)) Empty(st);

            if (now < _nextReport) return;
            _nextReport = now + 30f;
            var sites = new HashSet<CCHouseBuild>();
            foreach (CCBrigade b in Brigades) if (b.Site != null && b.Site.IsServerInitialized) sites.Add(b.Site);
            foreach (CCHouseBuild site in sites)
            {
                int far = 0, other = 0, under = 0;
                for (int i = 0; i < site.Pieces.Count; i++)
                {
                    CCHouseBuild.Piece p = site.Pieces[i];
                    if (p.Built) continue;
                    if (!Craneable(site, p)) { other++; continue; }
                    if (!site.Ready(i)) continue;
                    bool any = false;
                    bool reach = false;
                    foreach (CCWorkCrane cr in CCWorkCrane.All)
                    {
                        if (cr == null || !cr.IsServerInitialized || !cr.Reaches(Top(p)) || !cr.HasPallet(p.Cargo)) continue;
                        reach = true;
                        if (SkyClear(cr, site, p)) { any = true; break; }
                    }
                    if (!any) { if (reach) under++; else far++; }
                }
                if (far > 0) Debug.LogWarning($"[Прораб] «{site.name}»: {far} деталей каркаса готовы к монтажу, но ни один кран до них не достаёт (или нет поддона с таким грузом) — подвинь кран / поставь ещё", site);
                if (under > 0) Debug.LogWarning($"[Прораб] «{site.name}»: {under} деталей каркаса под готовыми этажами (сверху перекрыто) — кран туда не опустит, их пока не ставим", site);
                if (other > 0 && Log) Debug.Log($"[Прораб] «{site.name}»: стены и трубы ({other}) пока не строим — режим «только монтаж»", site);
            }
        }

        private void Empty(CCMaterialStock st)
        {
            if (st == null || !st.IsServerInitialized || _emptied.Contains(st)) return;
            _emptied.Add(st);
            st.ServerEmpty();
        }

        /// <summary>Подносчики в режиме «только монтаж» — перекур у своей точки.</summary>
        private void Smoke(CCBrigade b, CCCrewCat c, float now)
        {
            CatState s = S(c);
            c.Status = "перекур (пока только монтаж)";
            if (b.RestPoint != null && now >= s.NextIdleMove)
            {
                s.NextIdleMove = now + 20f;
                int i = b.Cats.IndexOf(c);
                Vector3 p = CCArena.CatSpot(b.RestPoint.position, Mathf.Max(0, i), Mathf.Max(1, b.Cats.Count));
                if ((c.Position - p).sqrMagnitude > 1.5f) { c.GoTo(p); c.ServerSetActivity(CCCrewActivity.Walk); return; }
            }
            if (c.Arrived || c.LostPath) { c.ServerSetActivity(CCCrewActivity.Smoke); if (b.RestPoint != null) c.FaceTo(b.RestPoint.position); }
        }

        // ───────── ход задания ─────────

        private void BeginJob(Job j, float now)
        {
            _jobs.Add(j);
            j.HadHelp = j.Help != null;
            j.T0 = now;
            j.Lead.ServerSetRank(0); if (j.Help != null) j.Help.ServerSetRank(0);              // v137: монтажникам уступают дорогу
            S(j.Lead).Job = j; if (j.Help != null) S(j.Help).Job = j;
            foreach (CCCrewCat c in new[] { j.Lead, j.Help }) if (c != null) { CatState cs = S(c); cs.IdleUntil = 0f; cs.Sup = Sup.None; cs.SupUntil = 0f; }
            if (Log) Debug.Log($"[Прораб] {j.B.Name}: {(j.Kind == Kind.Haul ? "везти " + CCCrew.Name(j.Cargo) : (j.Kind == Kind.Install ? "монтаж краном " : "строить ") + j.Site.Pieces[j.Piece].Label)} — {j.Lead.name}{(j.Help != null ? " + " + j.Help.name : "")}", this);

            // нужен большой инструмент — сперва к ящику
            if (j.Kind != Kind.Haul)
            {
                CCHouseBuild.Piece p = j.Site.Pieces[j.Piece];
                int needMask = FixedCrews && ModuleOnly ? 0 : NeedMask(j.Lead, p, j.Kind == Kind.Install);   // v130: бригада с ролями — к ящику не ходят
                CCTool need = FirstTool(needMask);
                if (need != CCTool.None)
                {
                    CCToolBox box = CCToolBox.Nearest(need, j.Lead.Position);
                    if (box != null)
                    {
                        j.Box = box; j.NeedTool = need; j.NeedMask = needMask; j.P = Phase.GetTool; j.Deadline = now + 90f;
                        j.Lead.GoTo(SnapFloor(box.ApproachPoint(j.Lead.Position), box.transform.position.y, j.Lead.Position, box.transform.position));   // v118: точно дойти
                        j.Lead.ServerSetActivity(CCCrewActivity.Walk); j.Lead.Status = "к ящику: " + ToolList(needMask);
                        if (j.Kind == Kind.Install) StartInstallSpots(j, now, true);          // напарник уже идёт к месту
                        return;
                    }
                }
            }
            if (j.Kind == Kind.Install) StartInstallSpots(j, now, false);
            else GoPickup(j, now);
        }

        private void GoPickup(Job j, float now)
        {
            if (j.From == null || j.From.Available <= 0)
                j.From = j.Kind == Kind.Build ? FindSource(j.Cargo, j.Lead.Position) :
                         j.To != null && j.To.Role == CCStockRole.Pile ? FindHaulSource(j.Cargo, j.To.transform.position, j.To) : FindDelivery(j.Cargo, j.Lead.Position);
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

        /// <summary>Пол, на котором стоят коты у этой детали. v120: клетка ниже пола котов (дыра в крыше, этаж под ними) — работают с пола котов.</summary>
        private float FloorY(Job j)
        {
            if (j.Site == null || j.Piece < 0) return j.Lead.Position.y;
            float f = j.Site.CellFloor(j.Site.Pieces[j.Piece].Cell).y;
            if (j.Site.Arena.Ok && f < j.Site.Arena.Rest.y - 0.5f) f = j.Site.Arena.Rest.y;
            // v159: на уровне текущей крыши используем фактическую физическую высоту пола (v157), чтобы коты и инструменты не тонули в настиле
            if (CCCrewNavMesh.HasRoofFloorY && j.Site.Arena.Ok && Mathf.Abs(f - j.Site.Arena.Rest.y) < 0.9f)
                f = CCCrewNavMesh.LastRoofFloorY;
            return f;
        }

        /// <summary>Работа высоко — несут на пол под ней, потом лезут (стремянка/подъёмник).</summary>
        private bool Elevated(Job j, out Vector3 wp)
        {
            wp = WorkPoint(j);
            return j.Kind == Kind.Build && wp.y - FloorY(j) > GearFrom;
        }

        // ───────── монтаж краном (v110) ─────────

        /// <summary>Где встают двое при монтаже: колонна — по бокам у низа; балка и плита сверху — под концами (высоко);
        /// пол — у краёв. Мир.</summary>
        private void InstallSpots(Job j, out Vector3 a, out Vector3 b)
        {
            CCHouseBuild.Piece p = j.Site.Pieces[j.Piece];
            // v133: деталь в дыре пола котов (средняя балка под плитой, сама плита) — коты на соседних плитах за краем дыры
            if (p.Stage == CCPieceStage.Walls && WallStands(j.Site, p, FloorY(j), out a, out b)) return;   // v135: рама фасада — изнутри у её краёв
            if (AtCatLevel(j.Site, p) && EdgeStands(j.Site, p, out a, out b)) return;
            Bounds B = p.Bounds;
            Vector3 c = B.center;
            float floor = FloorY(j);
            bool alongX = B.size.x >= B.size.z;
            Vector3 lng = alongX ? Vector3.right : Vector3.forward, side = alongX ? Vector3.forward : Vector3.right;
            float half = (alongX ? B.extents.x : B.extents.z);
            switch (p.Stage)
            {
                case CCPieceStage.Columns:
                    a = new Vector3(c.x, floor, c.z) + side * 0.9f + lng * 0.25f;
                    b = new Vector3(c.x, floor, c.z) - side * 0.9f - lng * 0.25f; break;
                case CCPieceStage.Floor:
                    a = new Vector3(c.x, floor, c.z) + lng * (half + 0.6f);
                    b = new Vector3(c.x, floor, c.z) - lng * (half + 0.6f); break;
                default:                                                                   // балка, плита — под концами, руки у низа детали
                {
                    float y = Mathf.Max(floor, B.min.y - CatReach);
                    a = new Vector3(c.x, y, c.z) + lng * half * 0.75f + side * 0.2f;
                    b = new Vector3(c.x, y, c.z) - lng * half * 0.75f - side * 0.2f; break;
                }
            }
        }

        private void StartInstallSpots(Job j, float now, bool helperOnly)
        {
            SpotPlan a, b;
            if (j.HasPlan) { a = j.PA; b = j.PB; j.HasPlan = false; }                       // v128: проверено при выдаче — коты туда дойдут
            else PlanStands(j, out a, out b);
            j.SpotL = a.Spot; j.SpotH = b.Spot;
            float floor = FloorY(j);
            CCHouseBuild.Piece p = j.Site.Pieces[j.Piece];
            Vector3 face = p.Bounds.center;
            float pieceMinY = p.Stage == CCPieceStage.Walls ? floor : p.Bounds.min.y;
            bool box = NeedsBox(p);
            if (!helperOnly && j.RL == null) { j.RL = ReachFor(j.Lead, a, face, floor, box, pieceMinY); j.Lead.Status = "к месту монтажа" + a.Note; }
            if (j.Help != null && j.RH == null) { j.RH = ReachFor(j.Help, b, face, floor, box, pieceMinY); j.Help.Status = "к месту монтажа" + b.Note; }
            if (!helperOnly) { j.P = Phase.InstSpots; j.Deadline = now + 150f; }
        }

        private void Step(Job j, float now)
        {
            if (j.Lead == null || (j.HadHelp && j.Help == null)) { Abort(j, "кот пропал"); return; }
            if (now > j.Deadline) { Abort(j, "слишком долго"); return; }
            if (j.P == Phase.GetTool && j.Lead.LostPath)                                     // v118: до ящика не дойти — работать тем, что есть
            {
                j.Until = 0f;
                if (j.Kind == Kind.Install) StartInstallSpots(j, now, false); else GoPickup(j, now);
                return;
            }
            bool walking = j.P == Phase.ToPickup || j.P == Phase.Carry;
            if (walking && j.Lead.LostPath) { Abort(j, "не дойти"); return; }
            if (walking && j.Help != null && j.Help.LostPath && !j.Carrying && j.P != Phase.GetTool) { Abort(j, "не дойти"); return; }
            if (j.Kind == Kind.Install && j.Begun && !j.Installed && j.P != Phase.GetTool && j.P != Phase.Work && j.P != Phase.Cheer && j.P != Phase.Pack && !j.Released &&
                (j.Crane == null || j.Crane.Install == CCWorkCrane.InstallState.None)) { Abort(j, "кран бросил деталь"); return; }
            if (j.Kind == Kind.Install && j.Crane == null) { Abort(j, "нет крана"); return; }
            if (j.Kind == Kind.Install && !j.Begun && j.P != Phase.GetTool)
            {
                // v161: заказываем кран СРАЗУ, как только коты пошли к месту (не ждём 15–20 с на месте, пока кран только поедет за деталью!)
                if (FixedCrews) { if (!Pending(j.Req) && now >= j.ReqAt + 2f) j.Req = Enqueue(j.Crane, new CraneReq { Kind = ReqKind.Install, Job = j, Who = j.B.Name + ": подай " + j.Site.Pieces[j.Piece].Label }); }
                else TryBegin(j, now);
            }
            if (j.Kind == Kind.Install && j.RH != null && j.P == Phase.GetTool) StepReach(j.RH, now);

            switch (j.P)
            {
                case Phase.GetTool:
                    if (!j.Lead.Arrived) return;
                    if (j.Until <= 0f)
                    {
                        j.Until = now + 0.8f + 0.5f * Mathf.Max(1, Bits(j.NeedMask));
                        j.Lead.FaceTo(j.Box.transform.position); j.Lead.ServerSetActivity(CCCrewActivity.ToolUp);
                        j.Lead.Status = "берёт: " + (j.NeedMask != 0 ? ToolList(j.NeedMask) : CCCrew.ToolName(j.NeedTool));
                        return;
                    }
                    if (now < j.Until) return;
                    j.Until = 0f;
                    j.Lead.Kit |= j.NeedMask != 0 ? j.NeedMask : 1 << (int)j.NeedTool;
                    j.Lead.ServerSetTool(j.NeedTool);
                    SyncBox(j.Lead);
                    if (j.Kind == Kind.Install) StartInstallSpots(j, now, false);
                    else GoPickup(j, now);
                    break;

                // ── монтаж краном ──
                case Phase.InstSpots:
                {
                    bool l = StepReach(j.RL, now), h = StepReach(j.RH, now);
                    if ((j.RL != null && j.RL.Step == 12) || (j.RH != null && j.RH.Step == 12)) j.Deadline = Mathf.Max(j.Deadline, now + 30f);
                    if (!l || !h) return;
                    if ((j.RL != null && j.RL.Failed) || (j.RH != null && j.RH.Failed)) { Abort(j, "кот не может дойти до места — меняем"); return; }
                    j.P = Phase.InstWait;
                    break;
                }
                case Phase.InstWait:
                {
                    Vector3 face = j.Site.Pieces[j.Piece].Bounds.center;
                    // v127: пока кран везёт — готовят место: меряют, размечают, проверяют; кран рядом — машут ему
                    bool near = j.Begun && (j.Crane.Install == CCWorkCrane.InstallState.Coming || j.Crane.Install == CCWorkCrane.InstallState.Hover);
                    CCCrewActivity[] prep = { CCCrewActivity.Measure, CCCrewActivity.Kneel, CCCrewActivity.Inspect, CCCrewActivity.Measure };
                    int pk = (int)(now / 2.2f);
                    if (FixedCrews)
                    {
                        // v135: крану машет только сигнальщик. Пока кран везёт — монтажники готовят стык (разметка, обход, опора);
                        // кран над местом — встают и принимают руками
                        EnsureJoints(j);
                        float fl0 = FloorY(j);
                        bool hover = j.Begun && j.Crane.Install == CCWorkCrane.InstallState.Hover;
                        if (hover)
                        {
                            // v136/v159: деталь над местом — шагнуть вплотную к своему стыку (если кот на полу, а не на подъёмнике/лестнице)
                            CCHouseBuild.Piece hp = j.Site.Pieces[j.Piece];
                            if (!j.SteppedIn && hp.Bounds.min.y - fl0 < 2.2f)
                            {
                                j.SteppedIn = true;
                                if (!j.Lead.Attached && (j.RL == null || j.RL.Gear == null))
                                {
                                    Vector3 ta = new Vector3(j.TA.x, fl0, j.TA.z);
                                    if (j.BeamA && BeamPathSolid(j.Lead.Position, j.SA) && !CCCrewCat.AnyNear(j.SA, 0.7f, j.Lead)) { j.Lead.ServerDescendTo(j.SA); j.Lead.Status = "спускается на балку у стыка"; }
                                    else if (NearOk(j.TA, fl0) && HasSolidFloor(ta) && !CCCrewCat.AnyNear(ta, 0.75f, j.Lead)) j.Lead.ServerStepTo(ta);
                                }
                                if (j.Help != null && !j.Help.Attached && (j.RH == null || j.RH.Gear == null))
                                {
                                    Vector3 tb = new Vector3(j.TB.x, fl0, j.TB.z);
                                    if (j.BeamB && BeamPathSolid(j.Help.Position, j.SB) && !CCCrewCat.AnyNear(j.SB, 0.7f, j.Help)) { j.Help.ServerDescendTo(j.SB); j.Help.Status = "спускается на балку у стыка"; }
                                    else if (NearOk(j.TB, fl0) && HasSolidFloor(tb) && !CCCrewCat.AnyNear(tb, 0.75f, j.Help)) j.Help.ServerStepTo(tb);
                                }
                            }
                            if (j.Lead.Arrived) { j.Lead.FaceTo(face); j.Lead.ServerSetActivity(CCCrewActivity.HoldUp); j.Lead.Status = "готов принять деталь"; }
                            if (j.Help != null && j.Help.Arrived) { j.Help.FaceTo(face); j.Help.ServerSetActivity(CCCrewActivity.HoldUp); j.Help.Status = "готов принять деталь"; }
                        }
                        else
                        {
                            // если кот стоит на подъёмнике/стремянке — не гоняем его по полу PrepRoutine, ждёт на высоте
                            bool lElevated = j.Lead.Attached || (j.RL != null && j.RL.Gear != null);
                            bool hElevated = j.Help != null && (j.Help.Attached || (j.RH != null && j.RH.Gear != null));
                            if (j.RA == null)
                            {
                                j.RA = lElevated ? null : PrepRoutine(j.JA, j.WA, false, fl0);
                                j.RB = hElevated ? null : PrepRoutine(j.JB, j.WB, true, fl0);
                            }
                            if (j.RA == null || RunRoutine(j.Lead, j.RA, fl0, now)) { j.Lead.FaceTo(FaceAt(j.JA, j.Lead.Position.y + 0.3f)); j.Lead.ServerSetActivity(near ? CCCrewActivity.HoldUp : CCCrewActivity.WaitPartner); }
                            if (j.Help != null && (j.RB == null || RunRoutine(j.Help, j.RB, fl0, now))) { j.Help.FaceTo(FaceAt(j.JB, j.Help.Position.y + 0.3f)); j.Help.ServerSetActivity(near ? CCCrewActivity.HoldUp : CCCrewActivity.WaitPartner); }
                        }
                    }
                    else
                    {
                        j.Lead.FaceTo(near ? j.Crane.Tower : face); j.Help.FaceTo(face);
                        j.Lead.ServerSetActivity(near ? CCCrewActivity.Guide : prep[pk % prep.Length]);
                        j.Help.ServerSetActivity(prep[(pk + 1) % prep.Length]);
                        if (!near) { j.Lead.ServerSetTool(CCTool.Tape); j.Help.ServerSetTool(CCTool.Tape); }
                    }
                    if (!FixedCrews) j.Lead.Status = (j.Begun ? "ждёт деталь: " : "в очереди у крана: ") + j.Site.Pieces[j.Piece].Label;
                    j.Deadline = Mathf.Max(j.Deadline, now + 60f);                          // ждут кран сколько надо (сбой крана ловится выше)
                    if (j.WaitFrom <= 0f) j.WaitFrom = now;
                    // v128: «майна» — только когда оба реально на своих местах; кто не там — заменить свободным котом
                    bool lOk = AtPlace(j.Lead, j.RL), hOk = AtPlace(j.Help, j.RH);
                    if (!lOk) { TrySwap(j, true, now); if (!FixedCrews) j.Lead.Status = "не на месте — замена"; }
                    if (!hOk) { TrySwap(j, false, now); }
                    if (!j.Begun)
                    {
                        if (!Pending(j.Req) && now - j.WaitFrom > 75f) { Abort(j, "пара так и не подошла к местам"); return; }   // v133 (v140: в очереди крана — ждут)
                        if (Pending(j.Req)) { j.Lead.Status = "ждёт кран (очередь): " + j.Site.Pieces[j.Piece].Label; j.WaitFrom = now; }
                        return;
                    }
                    if (j.Crane.Install != CCWorkCrane.InstallState.Hover) return;
                    if (j.HoverAt <= 0f) j.HoverAt = now;                                              // v140: ждать пару — от момента, как кран завис над местом
                    if (!AtPlace(j.Lead, j.RL) || !AtPlace(j.Help, j.RH))
                    {
                        if (now - j.HoverAt > 18f) { Abort(j, "пара так и не встала по местам"); return; }
                        j.Lead.Status = "кран ждёт: напарник не на месте";
                        return;
                    }
                    j.Crane.ServerInstallGo();
                    j.P = Phase.InstGuide;
                    break;
                }
                case Phase.InstGuide:
                    if (j.Lead.Tool != CCTool.None) UseTool(j.Lead, CCTool.None, FloorY(j));
                    if (j.Help != null && j.Help.Tool != CCTool.None) UseTool(j.Help, CCTool.None, FloorY(j));
                    if (FixedCrews)
                    {
                        Vector3 pf = j.Site.Pieces[j.Piece].Bounds.center;
                        j.Lead.FaceTo(pf); j.Help.FaceTo(pf);
                        j.Lead.ServerSetActivity(CCCrewActivity.HoldUp); j.Help.ServerSetActivity(CCCrewActivity.HoldUp);   // v134: принимают с двух сторон
                        j.Lead.Status = "принимает деталь"; j.Help.Status = "принимает деталь с другой стороны";
                    }
                    else
                    {
                        j.Lead.ServerSetActivity(CCCrewActivity.Guide); j.Help.ServerSetActivity(CCCrewActivity.Guide);
                        j.Lead.Status = "показывает: майна помалу"; j.Help.Status = "придерживает";
                    }
                    if (j.Crane.Install != CCWorkCrane.InstallState.Docked) return;
                    j.P = Phase.InstDock; j.Until = now + (FixedCrews ? 3.5f : 1.8f);   // v134: стыкуют дольше, с двух сторон
                    break;
                case Phase.InstDock:
                {
                    CCHouseBuild.Piece p = j.Site.Pieces[j.Piece];
                    bool glass = p.Stage == CCPieceStage.Walls;
                    // v169: бьём кувалдой/молотком ТОЛЬКО когда кот уже дошёл до стыка (на бегу молотком не машем!)
                    if (j.Lead.Arrived || j.Lead.Attached)
                    {
                        UseTool(j.Lead, glass ? CCTool.None : CCTool.Sledge, FloorY(j));
                        j.Lead.ServerSetActivity(glass ? CCCrewActivity.Glaze : CCCrewActivity.Sledge);
                        j.Lead.FaceTo(p.Bounds.center);
                        j.Lead.Status = "стыкует кувалдой: " + p.Label;
                    }
                    if (j.Help != null && (j.Help.Arrived || j.Help.Attached))
                    {
                        UseTool(j.Help, glass ? CCTool.None : CCTool.Hammer, FloorY(j));
                        j.Help.ServerSetActivity(glass ? CCCrewActivity.Glaze : CCCrewActivity.Hammer);
                        j.Help.FaceTo(p.Bounds.center);
                        j.Help.Status = "стыкует молотком: " + p.Label;
                    }
                    if (now < j.Until) return;
                    // v139: деталь появляется ТОЛЬКО если кран сейчас держит именно её и опустил на место
                    if (j.Crane == null || j.Crane.InstallSite != j.Site || j.Crane.InstallPiece != j.Piece || j.Crane.Install != CCWorkCrane.InstallState.Docked)
                    { Abort(j, "кран не держит эту деталь — без крана не ставим"); return; }
                    if (!j.Site.ServerComplete(j.Piece, j)) { Abort(j, "деталь уже не наша"); return; }
                    j.Installed = true;
                    j.P = Phase.InstUnhook; j.Until = now + 1.1f;
                    UseTool(j.Lead, CCTool.None, FloorY(j));
                    j.Lead.ServerSetActivity(CCCrewActivity.CraneUnhook); j.Lead.Status = "отцепляет";
                    break;
                }
                case Phase.InstUnhook:
                {
                    if (now < j.Until) return;
                    j.Crane.ServerInstallRelease(); j.Released = true;
                    j.Help.ServerSetActivity(FixedCrews ? CCCrewActivity.HoldUp : CCCrewActivity.Signal);   // v134: крану машет только сигнальщик
                    CCHouseBuild.Piece p = j.Site.Pieces[j.Piece];
                    j.P = Phase.Work; j.WorkFrom = now; j.WorkLen = Mathf.Max(InstallWorkMin, p.Seconds);
                    if (FixedCrews) j.WorkLen = Mathf.Max(j.WorkLen, MountWorkMin);
                    j.Until = now + j.WorkLen; j.Deadline = now + j.WorkLen + 30f;
                    j.Lead.Status = "крепит: " + p.Label;
                    if (FixedCrews)
                    {
                        // v161: полный 3-этапный цикл на ВСЕХ балках, колоннах и плитах (не пропускаем верхние балки из-за HighWork!)
                        EnsureJoints(j);
                        float fl1 = FloorY(j);
                        j.GlassWork = p.Stage == CCPieceStage.Walls;
                        j.StayA = j.Lead.Attached || (j.RL != null && j.RL.Gear != null);
                        j.StayB = j.Help != null && (j.Help.Attached || (j.RH != null && j.RH.Gear != null));
                        j.HighWork = false;
                        j.WorkStage = 0;

                        j.RA = j.BeamA ? BeamMountRoutine(j.JA, j.SA, j.SA2, false)
                                       : Stage0MountRoutine(j.JA, j.WA, false, j.StayA ? j.Lead.Position.y : fl1, false, j.GlassWork, j.StayA);
                        j.RB = j.Help == null ? null
                                              : (j.BeamB ? BeamMountRoutine(j.JB, j.SB, j.SB2, true)
                                                         : Stage0MountRoutine(j.JB, j.WB, true, j.StayB ? j.Help.Position.y : fl1, false, j.GlassWork, j.StayB));
                        j.RW = null; j.RS = null;
                        CallCommander(j);
                        if (j.Sig != null) j.RS = CommanderRoutine(j.JA, j.JB, j.WA, fl1, 0);
                        if (!j.GlassWork)
                        {
                            CallWelder(j);
                            if (j.Weld != null) j.RW = Stage0WelderPrepRoutine(j.JA, j.WA, fl1);
                        }
                        j.Deadline = now + 180f;
                    }
                    else WorkMoves(j, p, now);
                    break;
                }

                // ── перенос и стройка ──
                case Phase.ToPickup:
                    if (!j.Lead.Arrived || (j.Help != null && !j.Help.Arrived)) return;
                    j.P = Phase.Pickup; j.Until = now + 1.0f;
                    j.Lead.FaceTo(j.From.transform.position); j.Lead.ServerSetActivity(CCCrewActivity.PickUp); j.Lead.Status = "берёт";
                    if (j.Help != null) { j.Help.FaceTo(j.From.transform.position); j.Help.ServerSetActivity(CCCrewActivity.PickUp); }
                    break;
                case Phase.Pickup:
                {
                    if (now < j.Until) return;
                    if (!j.From.ServerTake()) { j.TookReserve = false; GoPickup(j, now); return; }
                    j.TookReserve = false; j.Carrying = true;
                    j.Lead.ServerSetCargo(j.Cargo, j.Help != null);
                    if (j.Help != null) { j.Help.Follow(j.Lead, new Vector3(0f, 0f, -CCCrew.PairGap(j.Cargo))); j.Help.ServerSetActivity(CCCrewActivity.CarryPair); j.Help.Status = "несёт вдвоём"; }
                    j.Lead.ServerSetActivity(j.Help != null ? CCCrewActivity.CarryPair : CCCrewActivity.Carry);
                    j.Lead.Status = "несёт " + CCCrew.Name(j.Cargo);
                    j.Lead.GoTo(Elevated(j, out Vector3 wp) ? FloorUnder(wp, FloorY(j)) : wp);
                    j.P = Phase.Carry;
                    break;
                }
                case Phase.Carry:
                    j.Lead.ServerSetActivity(j.Lead.Climbing ? CCCrewActivity.Climb : j.Help != null ? CCCrewActivity.CarryPair : CCCrewActivity.Carry);
                    if (!j.Lead.Arrived) return;
                    j.P = Phase.PutDown; j.Until = now + 0.8f;
                    j.Lead.ServerSetActivity(CCCrewActivity.PutDown); j.Lead.Status = "кладёт";
                    if (j.Help != null) j.Help.ServerSetActivity(CCCrewActivity.PutDown);
                    break;
                case Phase.PutDown:
                {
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
                    if (Elevated(j, out Vector3 wp))                                         // v110: наверх — со стремянки / подъёмника
                    {
                        Vector3 face = j.Site.Pieces[j.Piece].Bounds.center;
                        j.RL = MakeReach(j.Lead, wp, face, FloorY(j), NeedsBox(j.Site.Pieces[j.Piece]));
                        if (j.Help != null) j.RH = MakeReach(j.Help, wp + j.Lead.transform.right * 1.0f, face, FloorY(j));
                        j.P = Phase.Climb; j.Deadline = now + 120f;
                        return;
                    }
                    StartWork(j, now);
                    break;
                }
                case Phase.Climb:
                {
                    bool l = StepReach(j.RL, now), h = j.RH == null || StepReach(j.RH, now);
                    if (!l || !h) return;
                    StartWork(j, now);
                    break;
                }
                case Phase.Work:
                {
                    if (FixedCrews && j.Kind == Kind.Install)
                    {
                        // v161: плотные переходы без пустых пауз между стадиями!
                        // Стадия 0 → 1 сразу как монтажники добили (da && db); Стадия 1 → 2 сразу как сварщик проварил оба края (dw); Стадия 2 → готово сразу как обе болгарки закончили (da && dw)
                        float flw = FloorY(j);
                        bool da = RunRoutine(j.Lead, j.RA, j.StayA ? j.Lead.Position.y : flw, now);
                        bool db = j.Help == null || RunRoutine(j.Help, j.RB, j.StayB ? j.Help.Position.y : flw, now);
                        bool dw = j.Weld == null || RunRoutine(j.Weld, j.RW, flw, now);
                        bool ds = j.Sig == null || RunRoutine(j.Sig, j.RS, flw, now);

                        if (ds && j.Sig != null) { j.Sig.FaceTo(FaceAt((j.JA + j.JB) * 0.5f, flw + 0.3f)); j.Sig.ServerSetActivity(CCCrewActivity.Point); }

                        // v169/v174: предзаказ — только если на этом кране одна бригада (при 2+ бригадах кран и так загружен их реальной очередью!)
                        if (j.Released && j.WorkStage == 2 && BrigadesOnCrane(j.Crane) < 2)
                        {
                            if (j.Crane != null && j.Crane.InstallFree && !_pre.ContainsKey(j.Crane))
                                StartPrefetch(j.Crane, j.B);
                        }

                        bool timeout = now >= j.WorkFrom + 165f;
                        if (j.WorkStage == 0)
                        {
                            if (da && !db) { j.Lead.FaceTo(FaceAt(j.JA, j.Lead.Position.y + 0.3f)); j.Lead.ServerSetActivity(CCCrewActivity.Inspect); }
                            if (db && !da && j.Help != null) { j.Help.FaceTo(FaceAt(j.JB, j.Help.Position.y + 0.3f)); j.Help.ServerSetActivity(CCCrewActivity.Inspect); }
                            if (dw && j.Weld != null) { j.Weld.FaceTo(FaceAt(j.JA, flw + 0.15f)); UseTool(j.Weld, CCTool.Welder, flw, true); j.Weld.ServerSetActivity(CCCrewActivity.Inspect); }
                            if (!(da && db) && !timeout) return;
                            if (!j.GlassWork && j.Weld != null && !timeout)
                            {
                                j.WorkStage = 1;
                                if (j.StayA || j.StayB)
                                {
                                    // v169: верхняя горизонтальная балка на 2 колоннах — монтажники наверху (на подъёмнике и выдвижной лестнице) варят прямо наверху!
                                    j.RA = Stage1HighWeldRoutine(j.JA, j.Lead.Position.y, "А");
                                    j.RB = j.Help != null ? Stage1HighWeldRoutine(j.JB, j.Help.Position.y, "Б") : null;
                                    j.RW = Stage1GroundAssistRoutine(j.JA, j.WA, flw);
                                }
                                else
                                {
                                    j.RW = Stage1WeldBothRoutine(j.JA, j.WA, j.BeamA, j.SA, j.SA2, j.JB, j.WB, j.BeamB, j.SB, j.SB2, flw);
                                    j.RA = Stage1HelpARoutine(j.JA, j.WA, j.BeamA, j.SA, j.SA2, flw);
                                    j.RB = j.Help != null ? Stage1HelpBRoutine(j.JB, j.WB, j.BeamB, j.SB, flw) : null;
                                }
                                j.RS = j.Sig != null ? CommanderRoutine(j.JA, j.JB, j.WA, flw, 1) : null;
                                return;
                            }
                        }
                        else if (j.WorkStage == 1)
                        {
                            // на высокой балке (StayA/StayB) ждём верхних сварщиков (da && db); на обычной — сварщика (dw)
                            bool stage1Done = (j.StayA || j.StayB) ? (da && db) : dw;
                            if (!stage1Done && !timeout) return;
                            if (!j.GlassWork && !timeout)
                            {
                                j.WorkStage = 2;
                                if (j.StayA || j.StayB)
                                {
                                    j.RA = Stage2GrindRoutine(j.JA, j.WA, false, j.SA, j.SA2, 1f, j.Lead.Position.y, true, false, "А");
                                    j.RB = j.Help != null ? Stage2GrindRoutine(j.JB, j.WB, false, j.SB, j.SB2, -1f, j.Help.Position.y, true, false, "Б") : null;
                                    j.RW = j.Weld != null ? Stage2GroundPackRoutine(j.JA, j.WA, flw) : null;
                                }
                                else
                                {
                                    j.RA = Stage2GrindRoutine(j.JA, j.WA, j.BeamA, j.SA, j.SA2, 1f, flw, false, false, "А");
                                    j.RW = j.Weld != null ? Stage2GrindRoutine(j.JB, j.WB, j.BeamB, j.SB, j.SB2, 1f, flw, false, true, "Б") : null;
                                    j.RB = j.Help != null ? Stage2FastenRoutine(j.JA, j.WA, j.JB, j.WB, flw, false) : null;
                                }
                                j.RS = j.Sig != null ? CommanderRoutine(j.JA, j.JB, j.WA, flw, 2) : null;
                                return;
                            }
                        }
                        else
                        {
                            // Стадия 2: обе болгарки закончили — переходим дальше!
                            bool stage2Done = (j.StayA || j.StayB) ? (da && db) : (da && dw);
                            if (!stage2Done && !timeout) return;
                        }
                    }
                    else
                    {
                        WorkMoves(j, j.Site.Pieces[j.Piece], now);
                        if (now < j.Until) return;
                    }
                }
                    if (j.Kind == Kind.Install && !j.Installed) { Abort(j, "деталь не стыковали с крана"); return; }   // v139: без крана не ставим
                    if (!j.Installed && !j.Site.ServerComplete(j.Piece, j)) { Abort(j, "деталь уже не наша"); return; }
                    if (j.Kind == Kind.Install && j.Crane != null) { _focus[j.Crane] = j.Site.Pieces[j.Piece].Bounds.center; _recent.Add((j.Site, j.Piece)); }
                    j.Piece = -1;
                    j.P = Phase.Cheer; j.Until = now + 0.45f;
                    CCCrewActivity done = FixedCrews ? CCCrewActivity.Inspect : CCCrewActivity.Cheer;   // v134: не прыгают — осматривают работу
                    j.Lead.ServerSetActivity(done); j.Lead.Status = "готово!";
                    if (j.Help != null) j.Help.ServerSetActivity(done);
                    break;
                case Phase.Cheer:
                    if (now < j.Until) return;
                    EndReach(j.RL); EndReach(j.RH);                                         // стремянка остаётся, подъёмник едет вниз
                    j.P = Phase.Pack; j.Deadline = now + 45f;
                    j.PL = new Pack(); j.PH = j.Help != null ? new Pack() : null;
                    break;
                case Phase.Pack:
                {
                    bool l = StepPack(j.Lead, j.PL, now), h = j.Help == null || StepPack(j.Help, j.PH, now);
                    if (!l || !h) return;
                    Finish(j, now, false);
                    break;
                }
            }
        }

        private void StartWork(Job j, float now)
        {
            CCHouseBuild.Piece p = j.Site.Pieces[j.Piece];
            j.P = Phase.Work; j.WorkFrom = now; j.WorkLen = p.Seconds; j.Until = now + p.Seconds; j.Deadline = now + p.Seconds + 30f;
            j.Lead.FaceTo(p.Bounds.center); j.Lead.Status = "строит: " + p.Label;
            if (j.Help != null && j.RH == null)
            {
                // напарник — с другой стороны детали, но рядом (не дальше 1.2 м от главного)
                Vector3 lp = j.Lead.Position, c = p.Bounds.center; c.y = lp.y;
                Vector3 mirror = c + (c - lp);
                Vector3 hp = lp + Vector3.ClampMagnitude(mirror - lp, 1.2f);
                if ((hp - lp).sqrMagnitude < 0.36f) hp = lp + j.Lead.transform.right * 0.9f;
                j.Help.GoTo(hp);
            }
            if (j.Help != null) { j.Help.FaceTo(p.Bounds.center); j.Help.Status = "помогает: " + p.Label; }
            WorkMoves(j, p, now);
        }

        /// <summary>Работа над деталью: движения по очереди (время поровну), у каждого — свой инструмент; напарник — своё или то же.</summary>
        private void WorkMoves(Job j, CCHouseBuild.Piece p, float now)
        {
            CCWorkMove[] moves = p.Moves;
            int n = moves != null ? moves.Length : 0;
            float len = j.WorkLen > 0.01f ? j.WorkLen : p.Seconds;
            float k = len > 0.01f ? Mathf.Clamp01((now - j.WorkFrom) / len) : 1f;
            CCWorkMove m = n > 0 ? moves[Mathf.Min(n - 1, (int)(k * n))] : CCWorkMove.Hammer;
            if (!j.Lead.HasTool(CCCrew.ToolFor(m))) m = CCWorkMove.Bolt;                        // v130: варит сварщик потом — монтажник крутит болты
            float floor = FloorY(j);
            UseTool(j.Lead, CCCrew.ToolFor(m), floor);
            j.Lead.ServerSetActivity(CCCrew.Activity(m));
            j.Lead.FaceTo(p.Bounds.center);
            if (j.Help != null)
            {
                bool here = j.Help.Arrived || j.Help.LostPath || j.Help.Attached;
                if (here) j.Help.FaceTo(p.Bounds.center);
                CCWorkMove hm = p.HelperMove != CCWorkMove.None ? p.HelperMove : m;
                if (!j.Help.HasTool(CCCrew.ToolFor(hm))) hm = CCWorkMove.HoldUp;
                if (here) UseTool(j.Help, CCCrew.ToolFor(hm), floor);
                j.Help.ServerSetActivity(here ? CCCrew.Activity(hm) : CCCrewActivity.Walk);
            }
        }

        /// <summary>v160: позвать сигнальщика-командира бригады (кот №3) руководить монтажом.</summary>
        private void CallCommander(Job j)
        {
            j.Sig = null;
            if (j.B == null || j.B.Cats.Count < 3) return;
            CCCrewCat s = j.B.Cats[2];
            if (s == null || !s.IsServerInitialized || s == j.Lead || s == j.Help || s.Attached) return;
            CatState ss = S(s);
            if (ss.Job != null) return;
            ss.Job = j; ss.Sup = Sup.None; ss.SupUntil = 0f;
            j.Sig = s; s.ServerSetRank(1);
            s.Status = "командует монтажом: " + j.Site.Pieces[j.Piece].Label;
        }

        /// <summary>v134: позвать сварщика бригады (кот №4) к поставленной детали.</summary>
        private void CallWelder(Job j)
        {
            j.Weld = null;
            if (j.B == null || j.B.Cats.Count < 4) return;
            CCCrewCat w = j.B.Cats[3];
            if (w == null || !w.IsServerInitialized || w == j.Lead || w == j.Help || w.Attached) return;
            CatState ws = S(w);
            if (ws.Job != null) return;
            ws.Job = j; ws.Sup = Sup.None; ws.SupUntil = 0f;
            j.Weld = w; w.ServerSetRank(0);
            w.Status = "идёт со сваркой: " + j.Site.Pieces[j.Piece].Label;
        }

        private void Finish(Job j, float now, bool failed)
        {
            _jobs.Remove(j);
            CancelReq(j.Req); j.Req = null;                                                          // v140: снять заказ из очереди крана
            EndReach(j.RL); EndReach(j.RH);
            if (j.Sig != null)
            {
                CatState ssd = S(j.Sig);
                if (ssd.Job == j) ssd.Job = null;
                PutToolsAway(j.Sig); j.Sig.ServerSetActivity(CCCrewActivity.Idle); j.Sig.ServerSetRank(2);
                ssd.IdleUntil = 0f;
                j.Sig = null;
            }
            if (j.Weld != null)                                                                    // v134/v165: сварщик свободен, убирает аппарат и сходит с балки на плиту
            {
                CatState wsd = S(j.Weld);
                if (wsd.Job == j) wsd.Job = null;
                PutToolsAway(j.Weld);
                if (!j.Weld.OnMesh && !j.Weld.Attached) j.Weld.GoTo(j.Weld.ClimbBase);
                j.Weld.ServerSetActivity(CCCrewActivity.Idle); j.Weld.ServerSetRank(2);
                wsd.IdleUntil = 0f;
                j.Weld = null;
            }
            foreach (CCCrewCat c in new[] { j.Lead, j.Help })
            {
                if (c == null) continue;
                c.ServerSetRank(2);                                                                    // v137
                CatState s = S(c);
                s.Job = null;
                c.StopFollow();
                PutToolsAway(c);
                if (!c.OnMesh && !c.Attached) c.GoTo(c.ClimbBase);                                     // v165: сходим с балки обратно на плиту, чтобы не блокировать следующий монтаж!
                if (!ModuleOnly && Bits(c.Kit) > 3) { c.Kit = c.BigTool != CCTool.None ? 1 << (int)c.BigTool : 0; SyncBox(c); }
                if (!failed && !FixedCrews && ++s.Done % JobsBeforeRest == 0) s.RestUntil = now + RestSeconds;
                c.ServerSetActivity(failed ? CCCrewActivity.Lost : CCCrewActivity.Idle);
                if (failed) s.RestUntil = now + 2f;
                s.IdleUntil = 0f;
            }
        }

        private void Abort(Job j, string why)
        {
            if (Log || j.Kind != Kind.Haul) Debug.Log($"[Прораб] {j.B.Name}: задание сорвалось — {why}", this);
            if (j.TookReserve && j.From != null) j.From.ServerCancelTake();
            if (j.Carrying && j.From != null) j.From.ServerPut();            // груз «вернулся» на склад
            if (j.PutReserve && j.To != null) j.To.ServerCancelPut();
            if (j.Kind == Kind.Install && j.Crane != null && j.Begun && !j.Released)          // в очереди — кран не наш, не трогать
            {
                if (j.Installed) j.Crane.ServerInstallRelease();                      // деталь уже стоит — просто отцепить
                else j.Crane.ServerInstallAbort();
            }
            if (j.Piece >= 0 && j.Site != null && !j.Installed) { j.Site.ServerRelease(j.Piece, j); Block(j.Site, j.Piece); }
            if (j.Lead != null) { j.Lead.ServerSetCargo(CCCargo.None, false); j.Lead.Status = "сорвалось: " + why; j.Lead.Stop(); }
            if (j.Help != null) { j.Help.Status = "сорвалось: " + why; j.Help.Stop(); }
            Finish(j, Time.time, true);
        }

        // ───────── без работы: суета ─────────

        private void Idle(CCBrigade b, CCCrewCat c, float now)
        {
            CatState s = S(c);
            if (c.Activity == CCCrewActivity.WaitPartner) return;
            if (!Bustle || b.RestPoint == null) { OldIdle(b, c, s, now); return; }
            if (now < s.IdleUntil)
            {
                if (c.Arrived && !c.Busy)
                {
                    c.ServerSetActivity(s.IdleAct);
                    if (s.HasFace) c.FaceTo(s.IdleFace);
                }
                return;
            }
            Vector3 zone = b.RestPoint.position;
            float r = UnityEngine.Random.value;
            s.HasFace = false;
            Vector3 go = zone;
            float stay = UnityEngine.Random.Range(2.5f, 5f);
            if (r < 0.35f && b.Site != null && TryBuiltNear(b.Site, zone, out Vector3 piece))
            {
                go = piece; s.IdleAct = UnityEngine.Random.value < 0.5f ? CCCrewActivity.Inspect : CCCrewActivity.Measure;
                s.IdleFace = piece + Vector3.up; s.HasFace = true; c.Status = "проверяет построенное";
                if (s.IdleAct == CCCrewActivity.Measure) c.ServerSetTool(CCTool.Tape);
            }
            else if (r < 0.55f && CCToolBox.Nearest(CCTool.Sledge, zone, 30f) is CCToolBox box)
            {
                go = box.ApproachPoint(c.Position); s.IdleAct = CCCrewActivity.ToolUp;
                s.IdleFace = box.transform.position; s.HasFace = true; c.Status = "копается в ящике";
                c.Kit = c.BigTool != CCTool.None ? 1 << (int)c.BigTool : 0;             // v112: лишнее — обратно в ящик, своё — при себе
                c.ServerSetTool(c.BigTool);
                SyncBox(c);
                stay = 1.6f;
            }
            else if (r < 0.75f && Buddy(b, c) is CCCrewCat buddy)
            {
                go = buddy.Position + (c.Position - buddy.Position).normalized * 1.1f;
                s.IdleAct = CCCrewActivity.Signal; s.IdleFace = buddy.Position; s.HasFace = true; c.Status = "обсуждает с " + buddy.name;
            }
            else
            {
                go = zone + Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f) * Vector3.forward * UnityEngine.Random.Range(1f, 4f);
                s.IdleAct = CCCrewActivity.Idle; c.Status = b.Role == CCCrewRole.Builders ? "ждёт работу" : "ждёт груз";
            }
            if (NavMesh.SamplePosition(go, out NavMeshHit h, 2f, NavMesh.AllAreas)) go = h.position;
            float walk = Vector3.Distance(c.Position, go) / Mathf.Max(0.5f, c.WalkSpeed);
            s.IdleUntil = now + walk + stay + 0.5f;
            if ((c.Position - go).sqrMagnitude > 0.5f) { c.GoTo(go); c.ServerSetActivity(CCCrewActivity.Walk); }
        }

        private void OldIdle(CCBrigade b, CCCrewCat c, CatState s, float now)
        {
            c.Status = b.Role == CCCrewRole.Builders ? "ждёт работу" : "ждёт груз";
            if (b.RestPoint == null || now < s.NextIdleMove) { if (c.Arrived) c.ServerSetActivity(CCCrewActivity.Idle); return; }
            s.NextIdleMove = now + 6f;
            int i = b.Cats.IndexOf(c);
            Vector3 p = b.RestPoint.position + Quaternion.Euler(0f, i * 47f, 0f) * Vector3.forward * (1.2f + (i % 3) * 0.6f);
            if ((c.Position - p).sqrMagnitude > 1.5f) { c.GoTo(p); c.ServerSetActivity(CCCrewActivity.Walk); }
            else c.ServerSetActivity(CCCrewActivity.Idle);
        }

        private static bool TryBuiltNear(CCHouseBuild site, Vector3 zone, out Vector3 at)
        {
            at = zone;
            int n = site.Pieces.Count;
            if (n == 0) return false;
            for (int t = 0; t < 12; t++)
            {
                CCHouseBuild.Piece p = site.Pieces[UnityEngine.Random.Range(0, n)];
                if (!p.Built) continue;
                Vector3 c = p.Bounds.center;
                if ((c - zone).sqrMagnitude > 15f * 15f) continue;
                Vector3 floor = site.CellFloor(p.Cell);
                Vector3 want = new Vector3(c.x, floor.y, c.z) + Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f) * Vector3.forward * 1.2f;
                if (!NavMesh.SamplePosition(want, out NavMeshHit h, 1.5f, NavMesh.AllAreas)) continue;
                at = h.position;
                return true;
            }
            return false;
        }

        private CCCrewCat Buddy(CCBrigade b, CCCrewCat me)
        {
            for (int t = 0; t < 4; t++)
            {
                CCCrewCat c = b.Cats[UnityEngine.Random.Range(0, b.Cats.Count)];
                if (c == null || c == me || !c.IsServerInitialized) continue;
                if (S(c).Job != null || c.Busy) continue;
                return c;
            }
            return null;
        }

        // ───────── v123: панель монтажа (F9) ─────────

        private static string ReachInfo(Reach r)
        {
            if (r == null) return "—";
            string mode = r.Rope ? "верёвка" : r.Beam != null ? "балка" : r.Top ? "наверх" : r.Gear != null ? (r.Gear.Kind == CCLiftGear.GearKind.Ladder ? "стремянка" : "подъёмник") : r.Elev > 0.45f ? "высоко" : "пол";
            // v133: «✓» — только если кот реально у места (не дальше 2 м); иначе видно, сколько не дошёл
            float dist = -1f;
            if (r.Cat != null) { Vector3 dd = r.Cat.Position - r.Spot; dd.y = 0f; dist = dd.magnitude; }
            string mark = r.Done ? (dist >= 0f && dist > 2f && !r.Top && r.Gear == null ? $" ✗ не дошёл {dist:0.0} м" : " ✓") : (dist >= 0f ? $" ещё {dist:0.0} м" : "");
            return $"{mode} шаг {r.Step}{mark}{(r.Tries > 0 ? " попыток " + r.Tries : "")}";
        }

        private void DrawPanel()
        {
            var lines = new System.Text.StringBuilder("МОНТАЖ (F9)\n");
            foreach (CCWorkCrane cr in CCWorkCrane.All)
            {
                if (cr == null) continue;
                lines.Append("■ ").Append(cr.name).Append(" — кран: ").Append(cr.Install).Append(cr.InstallFree ? " (свободен)" : "").Append('\n');
                lines.Append(QueueText(cr));                                                          // v140: очередь заказов
                foreach (Job j in _jobs)
                {
                    if (j.Crane != cr) continue;
                    string piece = j.Piece >= 0 && j.Site != null ? j.Site.Pieces[j.Piece].Label : "готово";
                    string stg = j.P == Phase.Work ? (j.WorkStage == 0 ? " [1/3 осадка]" : j.WorkStage == 1 ? " [2/3 сварка]" : " [3/3 болгарки]") : "";
                    lines.Append("   ").Append(j.Begun ? "▶ " : "… ").Append(piece).Append(" | ").Append(j.P).Append(stg).Append('\n');
                    lines.Append("      ").Append(j.Lead != null ? j.Lead.name + ": " + j.Lead.Status : "—").Append("  [").Append(ReachInfo(j.RL)).Append("]\n");
                    lines.Append("      ").Append(j.Help != null ? j.Help.name + ": " + j.Help.Status : "—").Append("  [").Append(ReachInfo(j.RH)).Append("]\n");
                    if (j.Weld != null) lines.Append("      ").Append(j.Weld.name).Append(": ").Append(j.Weld.Status).Append('\n');
                    if (j.Sig != null) lines.Append("      ").Append(j.Sig.name).Append(": ").Append(j.Sig.Status).Append('\n');
                }
            }
            if (_jobs.Count == 0 && !string.IsNullOrEmpty(_idleReason))
                lines.Append("⚠ Причина простоя: ").Append(_idleReason).Append('\n');
            foreach (var mk in _mw)                                                                    // v140: каменщики
            {
                MasonWork mw = mk.Value;
                if (mw.Piece < 0 || mw.Site == null) continue;
                lines.Append("Каменщики «").Append(mk.Key.Name).Append("»: ").Append(mw.Site.Pieces[mw.Piece].Label).Append(" — ").Append(mw.Laid).Append('/').Append(BricksPerWall)
                     .Append(" · у кладущих кирпич ").Append(mw.Bricks[0] + mw.Bricks[1]).Append(", раствор ").Append(mw.Mortar[0] + mw.Mortar[1]).Append('\n');
            }
            foreach (var kv in _level) lines.Append("Этаж работ «").Append(kv.Key.name).Append("»: ").Append(kv.Value.Y == int.MaxValue ? "—" : kv.Value.Y.ToString()).Append(kv.Value.FrameDone ? " (каркас готов)" : "").Append('\n');
            int free = 0, off = 0, lost = 0;
            var bad = new System.Text.StringBuilder();
            foreach (var kv in _cats)
            {
                CCCrewCat c = kv.Key;
                if (c == null) continue;
                if (kv.Value.Job == null) free++;
                bool o = !c.OnMesh && !c.HeldOffMesh && !c.OnBeam && !c.Attached;
                if (o) off++;
                if (c.LostPath) lost++;
                if ((o || c.LostPath) && bad.Length < 900)
                    bad.Append("   ⚠ ").Append(c.name).Append(o ? " — не на навмеше" : "").Append(c.LostPath ? " — не может дойти" : "")
                       .Append(" (").Append(c.Status).Append(") ").Append(c.Position.ToString("F1")).Append('\n');
            }
            lines.Append("Свободных котов: ").Append(free).Append(" из ").Append(_cats.Count)
                 .Append(" · не на навмеше: ").Append(off).Append(" · не могут дойти: ").Append(lost).Append('\n').Append(bad).Append(CutOff);
            lines.Append(CCCrewTeam.PanelText());                                                     // v150: остальные бригады
            var st = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, fontSize = 12, wordWrap = true };
            st.normal.textColor = Color.white;
            string text = lines.ToString();
            float h = Mathf.Min(Screen.height - 20f, st.CalcHeight(new GUIContent(text), 620f) + 10f);
            GUI.Box(new Rect(10f, 10f, 620f, h), text, st);
        }

        // ───────── подписи ─────────

        [Tooltip("v123: F9 в игре (хост) — панель монтажа: что делает каждая пара, на каком шаге, что с краном")]
        public KeyCode DebugPanelKey = KeyCode.F9;
        private bool _panel;

        private void OnGUI()
        {
            if (Server && _panel) DrawPanel();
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
