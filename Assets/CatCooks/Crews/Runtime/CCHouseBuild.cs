using System;
using System.Collections;
using System.Collections.Generic;
using CatCooks.Level;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;
using UnityEngine.Rendering;

namespace CatCooks.Crews
{
    /// <summary>
    /// СТРОЙКА ДОМА ИЗ МОДУЛЕЙ ПО ЧЕРТЕЖУ (бригады, v98).
    ///
    /// Чертёж рисуется прямо в карте дома (CityModuleHouse → «Призрачный режим»): клетки/части-призраки собираются
    /// сразу полупрозрачными (CCGhostCell), коты-строители ставят их ПО ОДНОЙ детали:
    ///   в клетке — колонны → балки → пол → плита → стены (каждая сторона отдельно) → трубы;
    ///   клетка этажом выше начинается, только когда у клетки под ней готова плита.
    /// Как строят каждую деталь (груз, ходки, вдвоём/один, чем работают, где стоят, на какой высоте) — Style (CCBuildStyle).
    /// На старте сервер бросает кубик (Seed, 0 — каждый раз новый): темп, порядок, места работы — уровень чуть уникальный.
    ///
    /// Сеть: сервер хранит, что построено (SyncList), клиенты и зашедшие позже видят то же. Порядок деталей у всех одинаковый.
    /// Тест без котов: хост, Num + — построить следующую деталь, Num − — разобрать всё обратно в чертёж.
    /// </summary>
    [DisallowMultipleComponent, RequireComponent(typeof(NetworkObject))]
    public sealed class CCHouseBuild : NetworkBehaviour
    {
        [Tooltip("Дом из модулей, который строим (чертёж — призраки в его карте)")]
        public CityModuleHouse House;
        [Tooltip("Характер стройки: правила для колонн, балок, плит, стен, труб. Пусто — встроенные")]
        public CCBuildStyle Style;
        [Tooltip("Кубик уровня: 0 — каждый запуск новый, другое число — всегда одинаково")]
        public int Seed = 0;
        [Tooltip("Показывать чертёж синим призраком и в игре (для отладки). Выключено — в игре недостроенного не видно, " +
                 "его видят только коты; синий чертёж — только в редакторе")]
        public bool ShowGhostInGame = false;
        public Material GhostMaterial;
        public bool LogBuild = true;
        public KeyCode DebugBuildKey = KeyCode.KeypadPlus;
        public KeyCode DebugResetKey = KeyCode.KeypadMinus;
        [Header("Арена: склады, бытовка, коты")]
        [Tooltip("При каждом запуске ставить склады, бытовку и котов на крышу-арену (этаж ищется по дому — дом подрос, всё переедет выше)")]
        public bool AutoArena = true;
        [Tooltip("v116: у деталей модулей без коллайдера (колонны, балки, плиты, пол, стены) — добавить коробку по мешу, " +
                 "чтобы игроки и коты в них упирались. Недостроенные — без коллайдера, пока их не поставят")]
        public bool AutoColliders = true;
        [Tooltip("v151: коробки деталей не выше пола (верх плиты клетки). Выключить — как было (габарит меша балок торчал над плитой: всё «летало»)")]
        public bool ClampToFloor = true;
        [Tooltip("v152: коллайдеры каркаса — точно по форме модели (Mesh Collider), а не коробкой по габариту. Выключить — коробки (v151)")]
        public bool ExactColliders = true;
        [Tooltip("v136: деталь «падает» на место с 0.8 м, когда её построили. Выключено — встаёт ровно туда, где её держал кран (без эффекта «появилась сама»)")]
        public bool PopAnimation = false;
        public Transform SiteStocks;
        public Transform DeliveryStocks;
        [Tooltip("Прораб с бытовкой (точка отдыха — его дочерний объект)")]
        public Transform Camp;
        /// <summary>Что нашлось на этом запуске (Ok = false — не искали или не нашли).</summary>
        public CCArena.Spots Arena { get; private set; }
        private bool _arenaDone;

        [HideInInspector, Tooltip("Старый чертёж v97 (список клеток). Перенести в призраки дома — кнопкой в инспекторе")]
        public List<Vector3Int> Planned = new List<Vector3Int>();

        public sealed class Piece
        {
            public int Index;
            public Vector3Int Cell;
            public CCPieceStage Stage;
            public CCPartKind Part;
            public int Side = -1;
            /// <summary>Отдельный элемент: колонна-угол 5–8, балка 0–4, стена 9–12; −1 — вся стадия клетки.</summary>
            public int Elem = -1;
            public CCCargo Cargo;
            public int Units;
            public float Seconds;
            public bool Pair;
            public CCWorkMove[] Moves = { CCWorkMove.Hammer };
            public CCWorkMove HelperMove;
            public CCWorkSpot Spot;
            public float Lift;
            public Bounds Bounds;
            public bool Built;
            public string Label;
            internal readonly List<Renderer> Renderers = new List<Renderer>();
            internal readonly List<Collider> Colliders = new List<Collider>();
            internal readonly List<bool> ColliderOn = new List<bool>();
            internal readonly List<Material[]> MatList = new List<Material[]>();
            internal readonly List<ShadowCastingMode> ShadowList = new List<ShadowCastingMode>();
        }

        private readonly SyncList<byte> _done = new SyncList<byte>();
        private readonly List<Piece> _pieces = new List<Piece>();
        private readonly Dictionary<Vector3Int, List<Piece>> _byCell = new Dictionary<Vector3Int, List<Piece>>();
        private readonly HashSet<Vector3Int> _planned = new HashSet<Vector3Int>();
        private readonly Dictionary<int, object> _claims = new Dictionary<int, object>();
        private readonly Dictionary<int, int[]> _left = new Dictionary<int, int[]>();     // этаж → сколько не построено по стадиям
        private bool _collected;
        private int _built;
        private CCBuildStyle.Order _order = CCBuildStyle.Order.ByCell;
        private System.Random _scatter = new System.Random(1);

        public IReadOnlyList<Piece> Pieces => _pieces;
        /// <summary>Детали чертежа, собрав их при необходимости (для шаблонов деталей до старта сети).</summary>
        public IReadOnlyList<Piece> PiecesNow { get { Collect(); return _pieces; } }
        internal static Renderer[] RenderersOf(Piece p) => p.Renderers.ToArray();
        internal static Material[] MaterialsOf(Piece p, int i) => i < p.MatList.Count ? p.MatList[i] : null;
        public int Total => _pieces.Count;
        public int BuiltCount => _built;
        public bool Finished => _collected && _built >= _pieces.Count;
        public CCBuildStyle.Order CurrentOrder => _order;
        /// <summary>Деталь построена (на сервере и у всех клиентов).</summary>
        public event Action<Piece> PieceBuilt;

        public static readonly List<CCHouseBuild> All = new List<CCHouseBuild>();
        private void OnEnable() { if (!All.Contains(this)) All.Add(this); }
        private void OnDisable() { All.Remove(this); }

        // ───────── сбор деталей ─────────

        public override void OnStartNetwork()
        {
            base.OnStartNetwork();
            Collect();
            EnsureArena();
            _done.OnChange += OnDoneChanged;
        }

        public override void OnStopNetwork()
        {
            _done.OnChange -= OnDoneChanged;
            base.OnStopNetwork();
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            Collect();
            _done.Clear();
            for (int i = 0; i < _pieces.Count; i++) _done.Add(0);
            _claims.Clear();
            RollLevel();
            if (LogBuild) Debug.Log($"[Стройка] «{name}»: деталей по чертежу {_pieces.Count} в {_planned.Count} клетках", this);
        }

        public override void OnStartClient()
        {
            base.OnStartClient();
            if (IsServerInitialized) return;
            for (int i = 0; i < _done.Count && i < _pieces.Count; i++) SetBuilt(_pieces[i], _done[i] != 0, false);
        }

        private void Collect()
        {
            if (_collected) return;
            _collected = true;
            _pieces.Clear(); _byCell.Clear(); _planned.Clear(); _left.Clear(); _built = 0;
            if (House == null) { Debug.LogError("[Стройка] не назначен дом (House)", this); return; }
            Transform root = House.transform.Find(CityModuleHouse.BuiltName);
            if (root == null) { Debug.LogError($"[Стройка] у дома «{House.name}» нет {CityModuleHouse.BuiltName} — пересобери дом", this); return; }
            House.Reindex();
            var legacy = new HashSet<Vector3Int>(Planned ?? new List<Vector3Int>());

            var temp = new List<Piece>();
            var parts = new List<CCGhostCell.Part>();
            var cols = new List<CCGhostCell.Col>();
            foreach (Transform cg in root)
            {
                if (!TryCell(cg.name, out Vector3Int c)) continue;
                CCGhostCell gc = cg.GetComponent<CCGhostCell>();
                if (gc != null && gc.Parts.Count > 0) { parts.Clear(); parts.AddRange(gc.Parts); cols.Clear(); cols.AddRange(gc.Colliders); }
                else if (legacy.Contains(c)) CCBuildParts.Capture(cg, CityModuleHouse.GhostAll, 0, House.Pitch * 0.5f, parts, cols);   // старый список v97
                else continue;
                _planned.Add(c);

                var groups = new Dictionary<int, Piece>();
                Piece Get(CCPieceStage st, int side, int elem)
                {
                    int key = (int)st * 100 + elem + 1;
                    if (!groups.TryGetValue(key, out Piece p)) groups[key] = p = new Piece { Cell = c, Stage = st, Side = side, Elem = elem };
                    return p;
                }
                foreach (CCGhostCell.Part gp in parts)
                {
                    if (gp.Renderer == null) continue;
                    Piece p = Get(gp.Stage, gp.Side, gp.Elem);
                    p.Renderers.Add(gp.Renderer);
                    p.MatList.Add(gp.Materials != null && gp.Materials.Length > 0 ? gp.Materials : gp.Renderer.sharedMaterials);
                    p.ShadowList.Add(gp.Shadow);
                }
                foreach (CCGhostCell.Col gcol in cols)
                {
                    if (gcol.Collider == null) continue;
                    int key = (int)gcol.Stage * 100 + gcol.Elem + 1;
                    if (!groups.TryGetValue(key, out Piece p)) continue;
                    p.Colliders.Add(gcol.Collider); p.ColliderOn.Add(gcol.Enabled);
                }
                foreach (Piece p in groups.Values)
                {
                    if (p.Renderers.Count == 0) continue;
                    p.Part = PartFor(p);
                    if (AutoColliders) AddBoxes(cg, p);                           // v116: физичные детали
                    Bounds b = p.Renderers[0].bounds;
                    foreach (Renderer r in p.Renderers) b.Encapsulate(r.bounds);
                    p.Bounds = b;
                    ApplyRule(p, Rule(p.Part), 1f, null);
                    temp.Add(p);
                }
            }
            temp.Sort((a, b) =>
                a.Cell.y != b.Cell.y ? a.Cell.y.CompareTo(b.Cell.y) :
                a.Stage != b.Stage ? a.Stage.CompareTo(b.Stage) :
                a.Cell.x != b.Cell.x ? a.Cell.x.CompareTo(b.Cell.x) :
                a.Cell.z != b.Cell.z ? a.Cell.z.CompareTo(b.Cell.z) : a.Elem.CompareTo(b.Elem));
            for (int i = 0; i < temp.Count; i++)
            {
                Piece p = temp[i];
                p.Index = i;
                p.Label = $"{CCCrew.PartName(p.Part)}{ElemName(p)} [{p.Cell.x},{p.Cell.y},{p.Cell.z}]";
                _pieces.Add(p);
                if (!_byCell.TryGetValue(p.Cell, out List<Piece> list)) _byCell[p.Cell] = list = new List<Piece>();
                list.Add(p);
                p.Built = true; _built++;                                     // SetBuilt ниже посчитает как снятую
                SetBuilt(p, false, false);                                     // пока сервер не сказал — чертёж
            }
            if (AutoColliders) HouseBoxes(root);                              // v116: и у готовых клеток дома
            if (_pieces.Count == 0)
                Debug.LogWarning($"[Стройка] в доме «{House.name}» нет призраков: включи «Призрачный режим» в карте дома и отметь, что строят коты", this);
        }

        private static string ElemName(Piece p)
        {
            if (p.Side >= 0) return " " + "→←↑↓"[p.Side];
            if (p.Elem >= 5 && p.Elem <= 8) return " " + new[] { "↗", "↖", "↘", "↙" }[p.Elem - 5];
            if (p.Elem >= 0 && p.Elem <= 3) return " " + "→←↑↓"[p.Elem];
            if (p.Elem == 4) return " ·середина";
            return "";
        }

        /// <summary>Найти крышу-арену и переставить туда склады и бытовку (один раз за запуск; сервер и клиенты считают одинаково).
        /// Котов переставляет прораб на сервере.</summary>
        public void EnsureArena()
        {
            if (_arenaDone || !AutoArena || House == null) return;
            _arenaDone = true;
            Collect();                                                    // призраки без коллайдеров — луч не цепляется за чертёж
            CCArena.Spots a = CCArena.Find(House);
            Arena = a;
            if (!a.Ok) { Debug.LogWarning($"[Стройка] «{name}»: не нашёл свободной крыши для складов — стоят, где поставлены", this); return; }
            CCArena.Layout(SiteStocks, a.Site, a.Spacing);
            CCArena.Layout(DeliveryStocks, a.Deliv, a.Spacing);
            if (Camp != null) Camp.position = a.Rest;
            if (LogBuild) Debug.Log($"[Стройка] «{name}»: арена — этаж {a.Floor} (свободных клеток {a.Free}); склады [{a.SiteCell.x},{a.SiteCell.y}], доставка [{a.DelivCell.x},{a.DelivCell.y}], бытовка [{a.RestCell.x},{a.RestCell.y}]", this);
        }

        private static bool TryCell(string n, out Vector3Int c)
        {
            c = default;
            if (!n.StartsWith("C_")) return false;
            string[] p = n.Substring(2).Split('_');
            if (p.Length != 3 || !int.TryParse(p[0], out int x) || !int.TryParse(p[1], out int y) || !int.TryParse(p[2], out int z)) return false;
            c = new Vector3Int(x, y, z);
            return true;
        }

        private int[] Left(int floor)
        {
            if (!_left.TryGetValue(floor, out int[] a)) _left[floor] = a = new int[6];
            return a;
        }

        private CCPartKind PartFor(Piece p)
        {
            switch (p.Stage)
            {
                case CCPieceStage.Columns: return CCPartKind.Columns;
                case CCPieceStage.Beams: return CCPartKind.Beams;
                case CCPieceStage.Floor: return CCPartKind.Floor;
                case CCPieceStage.Slab: return CCPartKind.Slab;
                case CCPieceStage.Walls:
                    CityModuleHouse.Cell cell = House.Find(p.Cell.x, p.Cell.y, p.Cell.z);
                    return cell != null && p.Side >= 0 && House.ResolveWall(cell, p.Side) == CityModuleHouse.WallKind.Glass ? CCPartKind.WallGlass : CCPartKind.WallBrick;
                default: return CCPartKind.Services;
            }
        }

        private static CCCargo DefaultCargo(CCPartKind k)
        {
            switch (k)
            {
                case CCPartKind.Columns:
                case CCPartKind.Beams: return CCCargo.Steel;
                case CCPartKind.Floor:
                case CCPartKind.Slab: return CCCargo.Slab;
                case CCPartKind.WallBrick: return CCCargo.Brick;
                case CCPartKind.WallGlass: return CCCargo.Glass;
                default: return CCCargo.Pipes;
            }
        }

        private CCPartRule Rule(CCPartKind k) => Style != null ? Style.Rule(k) : CCBuildStyle.Default(k);

        /// <summary>Правило → деталь. rolled — что выпало на уровне (null — средние значения).</summary>
        private void ApplyRule(Piece p, CCPartRule r, float tempo, LevelRoll rolled)
        {
            p.Cargo = r.Cargo != CCCargo.None ? r.Cargo : DefaultCargo(p.Part);
            p.Units = Mathf.Max(1, r.Trips);
            float t = rolled != null ? rolled.Rnd(p.Index) : 0.5f;
            p.Seconds = Mathf.Max(0.5f, Mathf.Lerp(r.Seconds.x, Mathf.Max(r.Seconds.x, r.Seconds.y), t) * tempo);
            p.Pair = rolled != null ? rolled.Pair[(int)p.Part] : r.Crew == CCCrewSize.Pair || (r.Crew == CCCrewSize.Random && CCCrew.Heavy(p.Cargo));
            p.Moves = r.Moves != null && r.Moves.Length > 0 ? r.Moves : new[] { CCWorkMove.Hammer };
            p.HelperMove = r.HelperMove;
            p.Spot = rolled != null ? rolled.Spot[(int)p.Part] : r.Spot;
            p.Lift = rolled != null ? rolled.Lift[(int)p.Part] : 0f;
        }

        // ───────── кубик уровня ─────────

        private sealed class LevelRoll
        {
            public int Seed;
            public readonly bool[] Pair = new bool[7];
            public readonly CCWorkSpot[] Spot = new CCWorkSpot[7];
            public readonly float[] Lift = new float[7];
            public float Rnd(int i) { unchecked { uint h = (uint)(Seed * 73856093 ^ i * 19349663); h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15; return (h & 0xFFFFFF) / (float)0x1000000; } }
        }

        private void RollLevel()
        {
            int seed = Seed != 0 ? Seed : UnityEngine.Random.Range(1, int.MaxValue);
            var rnd = new System.Random(seed);
            var roll = new LevelRoll { Seed = seed };
            Vector2 tr = Style != null ? Style.Tempo : new Vector2(0.85f, 1.2f);
            float tempo = Mathf.Max(0.1f, Mathf.Lerp(tr.x, Mathf.Max(tr.x, tr.y), (float)rnd.NextDouble()));
            CCBuildStyle.Order ord = Style != null ? Style.BuildOrder : CCBuildStyle.Order.Auto;
            if (ord == CCBuildStyle.Order.Auto) ord = (CCBuildStyle.Order)(1 + rnd.Next(3));
            _order = ord;
            _scatter = new System.Random(seed ^ 0x5a5a);
            var sb = new System.Text.StringBuilder();
            sb.Append($"[Стройка] «{name}» характер уровня (кубик {seed}): порядок — {OrderName(ord)}, темп ×{tempo:0.00}");
            foreach (CCPartKind k in Enum.GetValues(typeof(CCPartKind)))
            {
                CCPartRule r = Rule(k);
                int i = (int)k;
                roll.Pair[i] = r.Crew == CCCrewSize.Pair || (r.Crew == CCCrewSize.Random && rnd.NextDouble() < 0.5);
                roll.Spot[i] = r.AltChance > 0f && rnd.NextDouble() < r.AltChance ? r.AltSpot : r.Spot;
                float lift = Mathf.Lerp(r.Lift.x, Mathf.Max(r.Lift.x, r.Lift.y), (float)rnd.NextDouble());
                roll.Lift[i] = lift < 0.3f ? 0f : lift;
                sb.Append($"\n  {CCCrew.PartName(k)}: {(roll.Pair[i] ? "вдвоём" : "один")}, {CCCrew.SpotName(roll.Spot[i])}{(roll.Lift[i] > 0f ? $", леса {roll.Lift[i]:0.0} м" : "")}");
            }
            foreach (Piece p in _pieces) ApplyRule(p, Rule(p.Part), tempo, roll);
            if (LogBuild) Debug.Log(sb.ToString(), this);
        }

        /// <summary>v133: сервер — задать порядок стройки (прораб в режиме «только монтаж» ставит «клетка за клеткой»).</summary>
        public void ServerSetOrder(CCBuildStyle.Order o)
        {
            if (!IsServerInitialized || o == CCBuildStyle.Order.Auto || _order == o) return;
            _order = o;
            if (LogBuild) Debug.Log($"[Стройка] «{name}»: порядок — {OrderName(o)} (задал прораб)", this);
        }

        public static string OrderName(CCBuildStyle.Order o)
        {
            switch (o)
            {
                case CCBuildStyle.Order.FloorWave: return "волной по этажу";
                case CCBuildStyle.Order.Scatter: return "вразнобой";
                default: return "клетка за клеткой";
            }
        }

        // ───────── вид детали ─────────

        private Material _ghostRuntime;
        private Material GhostMat()
        {
            if (GhostMaterial != null) return GhostMaterial;
            if (_ghostRuntime != null) return _ghostRuntime;
            GhostMaterial = Resources.Load<Material>("CatCooksCrew/CrewGhost");
            if (GhostMaterial != null) return GhostMaterial;
            Shader sh = Shader.Find("CatCooks/Crew Ghost");
            if (sh != null) _ghostRuntime = new Material(sh);
            return _ghostRuntime;
        }

        // ───────── v140: стена растёт по рядам, пока её кладут (у всех) ─────────

        private readonly Dictionary<Transform, Vector3> _homeScale = new Dictionary<Transform, Vector3>();

        /// <summary>Сервер: какая доля стены уже выложена (0…1). Видно всем; когда деталь построят — встанет целиком.</summary>
        public void ServerWallProgress(int piece, float k)
        {
            if (!IsServerInitialized || piece < 0 || piece >= _pieces.Count) return;
            RpcWallProgress(piece, Mathf.Clamp01(k));
        }

        [ObserversRpc(BufferLast = true)]
        private void RpcWallProgress(int piece, float k) => ApplyProgress(piece, k);

        private void ApplyProgress(int i, float k)
        {
            if (i < 0 || i >= _pieces.Count) return;
            Piece p = _pieces[i];
            if (p.Built) return;
            // v141: стена «Кладка» (ряды «Кирпичи»/«Раствор») — показывать ряды снизу вверх, а не растягивать
            bool rows = false;
            foreach (Renderer r0 in p.Renderers) if (r0 != null && (r0.name == "Кирпичи" || r0.name == "Раствор")) { rows = true; break; }
            if (rows)
            {
                float y0 = p.Bounds.min.y, hgt = Mathf.Max(0.01f, p.Bounds.size.y);
                for (int n = 0; n < p.Renderers.Count; n++)
                {
                    Renderer r = p.Renderers[n];
                    if (r == null) continue;
                    Transform row = r.transform.parent != null ? r.transform.parent : r.transform;
                    bool show = k > 0.001f && (row.position.y - y0) / hgt < k;
                    if (show)
                    {
                        if (n < p.MatList.Count && p.MatList[n] != null) r.sharedMaterials = p.MatList[n];
                        r.shadowCastingMode = n < p.ShadowList.Count ? p.ShadowList[n] : ShadowCastingMode.On;
                    }
                    r.enabled = show;
                }
                return;
            }
            for (int n = 0; n < p.Renderers.Count; n++)
            {
                Renderer r = p.Renderers[n];
                if (r == null) continue;
                Transform t = r.transform;
                if (!_homeScale.ContainsKey(t)) _homeScale[t] = t.localScale;
                Vector3 home = _homeScale[t];
                if (k <= 0.001f) { t.localScale = home; r.enabled = false; continue; }
                // растёт вверх (по мировой вертикали): найти локальную ось, которая смотрит вверх
                Vector3 up = t.InverseTransformDirection(Vector3.up);
                Vector3 s = home;
                float ax = Mathf.Abs(up.x), ay = Mathf.Abs(up.y), az = Mathf.Abs(up.z);
                if (ay >= ax && ay >= az) s.y = home.y * k; else if (ax >= az) s.x = home.x * k; else s.z = home.z * k;
                t.localScale = s;
                if (n < p.MatList.Count && p.MatList[n] != null) r.sharedMaterials = p.MatList[n];
                r.shadowCastingMode = n < p.ShadowList.Count ? p.ShadowList[n] : ShadowCastingMode.On;
                r.enabled = true;
            }
        }

        private void RestoreScale(Piece p)
        {
            foreach (Renderer r in p.Renderers)
                if (r != null && _homeScale.TryGetValue(r.transform, out Vector3 home)) r.transform.localScale = home;
        }

        private void SetBuilt(Piece p, bool built, bool animate)
        {
            RestoreScale(p);                                                    // v140: недоложенная стена — в полный размер
            bool was = p.Built;
            p.Built = built;
            if (was != built) { _built += built ? 1 : -1; Left(p.Cell.y)[(int)p.Stage] += built ? -1 : 1; }
            Material ghost = ShowGhostInGame ? GhostMat() : null;
            for (int i = 0; i < p.Renderers.Count; i++)
            {
                Renderer r = p.Renderers[i];
                if (r == null) continue;
                Material[] mats = p.MatList[i];
                if (built) { r.enabled = true; r.sharedMaterials = mats; r.shadowCastingMode = p.ShadowList[i]; }
                else if (ghost != null)
                {
                    var arr = new Material[Mathf.Max(1, mats.Length)];
                    for (int k = 0; k < arr.Length; k++) arr[k] = ghost;
                    r.sharedMaterials = arr; r.shadowCastingMode = ShadowCastingMode.Off; r.enabled = true;
                }
                else r.enabled = false;
            }
            for (int i = 0; i < p.Colliders.Count; i++) if (p.Colliders[i] != null) p.Colliders[i].enabled = built && p.ColliderOn[i];
            if (built && !was && animate && PopAnimation) StartCoroutine(Pop(p));
        }

        /// <summary>Деталь «опускается на место» сверху с лёгким пружинящим дожимом.</summary>
        private IEnumerator Pop(Piece p)
        {
            var ts = new List<Transform>(); var home = new List<Vector3>(); var off = new List<Vector3>();
            foreach (Renderer r in p.Renderers)
            {
                if (r == null) continue;
                Transform t = r.transform;
                ts.Add(t); home.Add(t.localPosition);
                off.Add(t.parent != null ? t.parent.InverseTransformVector(Vector3.up * 0.8f) : Vector3.up * 0.8f);
            }
            const float dur = 0.45f;
            for (float t = 0f; t < dur; t += Time.deltaTime)
            {
                float k = t / dur;
                float e = 1f - (1f - k) * (1f - k);                     // быстро вниз
                float bounce = Mathf.Sin(k * Mathf.PI) * 0.08f * (1f - k);
                for (int i = 0; i < ts.Count; i++) if (ts[i] != null) ts[i].localPosition = home[i] + off[i] * (1f - e - bounce);
                yield return null;
            }
            for (int i = 0; i < ts.Count; i++) if (ts[i] != null) ts[i].localPosition = home[i];
        }

        private void OnDoneChanged(SyncListOperation op, int index, byte oldItem, byte newItem, bool asServer)
        {
            if (op == SyncListOperation.Clear || op == SyncListOperation.Complete) return;
            if (index < 0 || index >= _pieces.Count) return;
            Piece p = _pieces[index];
            bool built = newItem != 0;
            if (p.Built == built) return;                               // хост: второй вызов (сервер + клиент)
            SetBuilt(p, built, true);
            if (built)
            {
                PieceBuilt?.Invoke(p);
                if (LogBuild && asServer) Debug.Log($"[Стройка] построено: {p.Label} ({_built}/{_pieces.Count})", this);
            }
        }

        // ───────── сервер: что можно строить ─────────

        /// <summary>Можно ставить: не построена, в клетке готовы все стадии раньше, под клеткой (если она тоже в чертеже) готова плита.
        /// «Волной по этажу» — ещё и все более ранние стадии на всём этаже.</summary>
        public bool Ready(int i)
        {
            if (i < 0 || i >= _pieces.Count) return false;
            Piece p = _pieces[i];
            if (p.Built) return false;
            foreach (Piece q in _byCell[p.Cell]) if (q.Stage < p.Stage && !q.Built) return false;
            if (p.Stage == CCPieceStage.Beams)                                    // балке нужны колонны и у соседей (углы общие)
                for (int dx = -1; dx <= 1; dx++)
                    for (int dz = -1; dz <= 1; dz++)
                        if ((dx != 0 || dz != 0) && _byCell.TryGetValue(new Vector3Int(p.Cell.x + dx, p.Cell.y, p.Cell.z + dz), out List<Piece> nb))
                            foreach (Piece q in nb) if (q.Stage == CCPieceStage.Columns && !q.Built) return false;
            if (p.Stage == CCPieceStage.Beams && p.Elem == 4)                     // v113: средняя — после боковых (по ним ходят и на них она ложится)
                foreach (Piece q in _byCell[p.Cell]) if (q.Stage == CCPieceStage.Beams && q.Elem >= 0 && q.Elem <= 3 && !q.Built) return false;
            var below = new Vector3Int(p.Cell.x, p.Cell.y - 1, p.Cell.z);
            if (_byCell.TryGetValue(below, out List<Piece> under))
                foreach (Piece q in under) if (q.Stage <= CCPieceStage.Slab && !q.Built) return false;
            if (_order == CCBuildStyle.Order.FloorWave && p.Stage <= CCPieceStage.Slab)
            {
                int[] left = Left(p.Cell.y);
                for (int s = 0; s < (int)p.Stage; s++) if (left[s] > 0) return false;
            }
            return true;
        }

        public bool Claimed(int i) => _claims.TryGetValue(i, out object w) && w != null && !(w is UnityEngine.Object uo && uo == null);

        /// <summary>Сервер: ближайшая свободная деталь, которую уже можно ставить (−1 — нет).</summary>
        public int ServerPickNearest(Vector3 from, Func<Piece, bool> filter = null)
        {
            if (!IsServerInitialized) return -1;
            int best = -1; float bestD = float.MaxValue;
            for (int i = 0; i < _pieces.Count; i++)
            {
                if (!Ready(i) || Claimed(i)) continue;
                Piece p = _pieces[i];
                if (filter != null && !filter(p)) continue;
                // ниже — раньше: сперва нижние этажи; внутри этажа — если в клетке уже готовы колонны, СРАЗУ ставим горизонтальные балки и плиту (не строим 25 пустых колонн подряд!)
                float near = _order == CCBuildStyle.Order.Scatter ? (float)_scatter.NextDouble() * 1e4f : (p.Bounds.center - from).sqrMagnitude;
                float stageBonus = p.Stage == CCPieceStage.Slab ? -900f : (p.Stage == CCPieceStage.Beams ? -600f : 0f);
                float d = near + stageBonus + p.Cell.y * 1e6f;
                if (d < bestD) { bestD = d; best = i; }
            }
            return best;
        }

        public bool ServerClaim(int i, object worker)
        {
            if (!IsServerInitialized || !Ready(i) || Claimed(i)) return false;
            _claims[i] = worker; return true;
        }

        public void ServerRelease(int i, object worker)
        {
            if (_claims.TryGetValue(i, out object w) && w == worker) _claims.Remove(i);
        }

        public bool ServerComplete(int i, object worker)
        {
            if (!IsServerInitialized || i < 0 || i >= _pieces.Count || _pieces[i].Built) return false;
            if (_claims.TryGetValue(i, out object w) && w != worker) return false;
            _claims.Remove(i);
            _done[i] = 1;
            // v136: кто поставил — чтобы было видно, если что-то «появилось само»
            if (LogBuild) Debug.Log($"[Стройка] {(worker == null ? "САМО (ниже пола котов, без крана)" : "краном, бригада")}: {_pieces[i].Label}", this);
            return true;
        }

        /// <summary>Центр пола клетки (там стоит рабочий), мир. LocalPos дома — центр низа клетки.</summary>
        public Vector3 CellFloor(Vector3Int c) => House.transform.TransformPoint(House.LocalPos(c.x, c.y, c.z));

        public bool IsPlanned(Vector3Int c) => _planned.Contains(c);

        // ───────── v116: коллайдеры деталей ─────────

        /// <summary>Коробка по мешу рендера (локальные границы меша — читаются и без Read/Write).</summary>
        /// <summary>v151: наши коробки (их не считать «плитой» при поиске пола клетки).</summary>
        private readonly HashSet<Collider> _autoBoxes = new HashSet<Collider>();
        private int _clamped, _dropped, _exact;

        /// <summary>
        /// Коробка по мешу детали. v151: НЕ ВЫШЕ ПОЛА — габарит меша балок («main horizontal bulk» и т.п.) торчал на ~1.5 м над плитой,
        /// и коробка давала невидимый слой над полом: игрок, продукты и инструменты «летали» над крышей. Теперь верх коробки
        /// режется по верху плиты этой клетки (свой коллайдер плиты во всю клетку), а без плиты — по полу этажа выше по чертежу.
        /// Целиком выше пола — коробки нет.
        /// </summary>
        private Collider Box(Renderer r, Transform cellRoot, bool clamp, Vector3Int cell)
        {
            MeshFilter mf = r.GetComponent<MeshFilter>();
            // v152: ТОЧНО ПО ФОРМЕ МОДЕЛИ — коллайдер-меш (не выпуклый, статичный). Коробка по габариту «заливала» пустоту между
            // балками и торчала над плитой: игрок и предметы стояли на невидимом слое. Для сборки игры у моделей дома нужен
            // Read/Write — меню CatCooks → Бригады → Дом: точные коллайдеры (Read/Write моделей).
            if (ExactColliders && mf != null && mf.sharedMesh != null)
            {
                MeshCollider mc = r.gameObject.AddComponent<MeshCollider>();
                mc.convex = false;
                mc.sharedMesh = mf.sharedMesh;
                _autoBoxes.Add(mc);
                _exact++;
                return mc;
            }
            // объёмная коробка во всю клетку (общий меш каркаса) закрыла бы клетку целиком — такую не ставим
            Bounds wb = r.bounds;
            float P = House != null ? House.Pitch * Mathf.Abs(House.transform.lossyScale.x) : 4f;
            if (wb.size.x > P * 0.6f && wb.size.z > P * 0.6f && wb.size.y > 0.6f) return null;
            Bounds lb;
            if (mf != null && mf.sharedMesh != null) lb = mf.sharedMesh.bounds;
            else if (r is SkinnedMeshRenderer sk && sk.sharedMesh != null) lb = sk.sharedMesh.bounds;
            else return null;
            if (lb.size.sqrMagnitude < 1e-6f) return null;
            Vector3 center = lb.center, size = lb.size;
            if (clamp && ClampToFloor && House != null)
            {
                float limit = FloorTop(cell, cellRoot);
                Transform t = r.transform;
                Vector3 upL = t.InverseTransformDirection(Vector3.up);
                int k = Mathf.Abs(upL.x) >= Mathf.Abs(upL.y) && Mathf.Abs(upL.x) >= Mathf.Abs(upL.z) ? 0 : Mathf.Abs(upL.y) >= Mathf.Abs(upL.z) ? 1 : 2;
                Vector3 ax = Vector3.zero; ax[k] = upL[k] >= 0f ? 1f : -1f;
                float ext = size[k] * 0.5f;
                float topW = t.TransformPoint(center + ax * ext).y, botW = t.TransformPoint(center - ax * ext).y;
                if (topW > limit + 0.08f)
                {
                    if (botW >= limit - 0.03f) { _dropped++; return null; }               // вся деталь выше пола — без коробки
                    float keep = Mathf.Clamp01((limit - botW) / Mathf.Max(1e-4f, topW - botW));
                    float newLen = size[k] * keep;
                    center = center - ax * ext + ax * (newLen * 0.5f);
                    size[k] = newLen;
                    _clamped++;
                }
            }
            BoxCollider bc = r.gameObject.AddComponent<BoxCollider>();
            bc.center = center;
            bc.size = new Vector3(Mathf.Max(size.x, 0.02f), Mathf.Max(size.y, 0.02f), Mathf.Max(size.z, 0.02f));
            _autoBoxes.Add(bc);
            return bc;
        }

        /// <summary>v151: верх пола клетки: самая высокая «плита» клетки (свой коллайдер шире 0.6 клетки по X и Z, не наша коробка),
        /// не выше пола этажа выше по чертежу + 0.6 м; нет такой — пол этажа выше по чертежу.</summary>
        private float FloorTop(Vector3Int c, Transform cellRoot)
        {
            float plan = House.transform.TransformPoint(House.LocalPos(c.x, c.y + 1, c.z)).y;
            if (cellRoot == null) return plan;
            float P = House.Pitch * Mathf.Abs(House.transform.lossyScale.x);
            float best = float.MinValue;
            foreach (Collider col in cellRoot.GetComponentsInChildren<Collider>(true))
            {
                if (col == null || col.isTrigger || _autoBoxes.Contains(col)) continue;
                if (!WorldBox(col, out Vector3 mn, out Vector3 mx)) continue;
                if (mx.x - mn.x < P * 0.6f || mx.z - mn.z < P * 0.6f) continue;
                if (mx.y > plan + 0.6f || mx.y < plan - 2.5f) continue;
                if (mx.y > best) best = mx.y;
            }
            return best > float.MinValue ? best : plan;
        }

        /// <summary>Мировая коробка коллайдера по его данным (работает и у выключенного — у недостроенной плиты bounds пустые).</summary>
        private static bool WorldBox(Collider col, out Vector3 mn, out Vector3 mx)
        {
            mn = mx = Vector3.zero;
            Vector3 c, s;
            if (col is BoxCollider b) { c = b.center; s = b.size; }
            else if (col is MeshCollider m && m.sharedMesh != null) { c = m.sharedMesh.bounds.center; s = m.sharedMesh.bounds.size; }
            else return false;
            Transform t = col.transform;
            mn = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue); mx = -mn;
            for (int i = 0; i < 8; i++)
            {
                Vector3 p = c + Vector3.Scale(s * 0.5f, new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                Vector3 w = t.TransformPoint(p);
                mn = Vector3.Min(mn, w); mx = Vector3.Max(mx, w);
            }
            return true;
        }

        /// <summary>Есть ли у рендера свой коллайдер или общий на родителе внутри клетки.</summary>
        private static bool HasCollider(Renderer r, Transform cell)
        {
            for (Transform t = r.transform; t != null && t != cell.parent; t = t.parent)
                if (t.GetComponent<Collider>() != null) return true;
            return false;
        }

        /// <summary>Детали по чертежу: коробки для частей без коллайдера — в список детали (включатся, когда её поставят).</summary>
        private void AddBoxes(Transform cell, Piece p)
        {
            // стены с проёмами (кирпич: двери, окна) коробкой закрыли бы проход — только стекло; трубы — нет
            // v126: только каркас (колонны, балки) и стекло. Пол и плиты НЕ трогаем: коробка по мешу плиты/пола (бортики, выступы)
            // поднимала «пол» навмеша и резала крышу на островки — коты не могли никуда дойти
            if (!(p.Stage == CCPieceStage.Columns || p.Stage == CCPieceStage.Beams || (p.Stage == CCPieceStage.Walls && p.Part == CCPartKind.WallGlass))) return;
            foreach (Renderer r in p.Renderers)
            {
                if (r == null || HasCollider(r, cell)) continue;
                Collider bc = Box(r, cell, true, p.Cell);
                if (bc == null) continue;
                p.Colliders.Add(bc); p.ColliderOn.Add(true);
            }
        }

        /// <summary>Готовые части дома (и уже стоящие части клеток чертежа): каркас, пол, плиты, стены без коллайдеров — коробки.</summary>
        private void HouseBoxes(Transform root)
        {
            Physics.SyncTransforms();
            float half = House.Pitch * 0.5f;
            int n = 0;
            var mine = new HashSet<Renderer>();                                   // детали чертежа — свои коробки уже есть (AddBoxes)
            foreach (Piece p in _pieces) foreach (Renderer r in p.Renderers) if (r != null) mine.Add(r);
            foreach (Transform cg in root)
            {
                if (!TryCell(cg.name, out Vector3Int c)) continue;
                foreach (Renderer r in cg.GetComponentsInChildren<Renderer>(true))
                {
                    if (mine.Contains(r)) continue;
                    if (!CCBuildParts.Classify(cg, r.transform, r, half, out CCPieceStage st, out _, out _)) continue;
                    if ((st != CCPieceStage.Columns && st != CCPieceStage.Beams) || HasCollider(r, cg)) continue;   // v126: только каркас
                    if (Box(r, cg, true, c) != null) n++;
                }
            }
            if (n > 0 && LogBuild) Debug.Log($"[Стройка] «{name}»: коробки-коллайдеры у готовых деталей дома: {n}" +
                                             (_exact > 0 ? $" · v152: точных по форме модели {_exact}" : "") +
                                             (_clamped + _dropped > 0 ? $" · v151: срезано по полу {_clamped}, выше пола убрано {_dropped}" : ""), this);
        }

        // ───────── v113: геометрия клеток для монтажников ─────────

        private static readonly List<Piece> s_none = new List<Piece>();
        public IReadOnlyList<Piece> CellPieces(Vector3Int c) => _byCell.TryGetValue(c, out List<Piece> l) ? l : s_none;

        /// <summary>Полшага клетки в мире, м.</summary>
        public float HalfPitch => House != null ? House.Pitch * 0.5f * Mathf.Abs(House.transform.lossyScale.x) : 2f;

        /// <summary>Направление стороны клетки в мире: 0 +X, 1 −X, 2 +Z, 3 −Z.</summary>
        public Vector3 SideDir(int side)
        {
            Vector3 l = side == 0 ? Vector3.right : side == 1 ? Vector3.left : side == 2 ? Vector3.forward : Vector3.back;
            return House != null ? House.transform.TransformDirection(l).normalized : l;
        }

        public static Vector3Int NextCell(Vector3Int c, int side) =>
            c + (side == 0 ? new Vector3Int(1, 0, 0) : side == 1 ? new Vector3Int(-1, 0, 0) : side == 2 ? new Vector3Int(0, 0, 1) : new Vector3Int(0, 0, -1));

        /// <summary>v115: сторона клетки — наружу (за ней нет клетки дома: фасад).</summary>
        public bool Exterior(Vector3Int c, int side)
        {
            Vector3Int n = NextCell(c, side);
            return House != null && House.Find(n.x, n.y, n.z) == null;
        }

        /// <summary>Плита клетки стоит (готовая в доме или уже положена котами) — по ней можно ходить.</summary>
        public bool SlabStands(Vector3Int c)
        {
            CityModuleHouse.Cell hc = House != null ? House.Find(c.x, c.y, c.z) : null;
            if (hc == null || !CityModuleHouse.HasSlab(hc.Kind)) return false;
            if (_byCell.TryGetValue(c, out List<Piece> l)) foreach (Piece q in l) if (q.Stage <= CCPieceStage.Slab && !q.Built) return false;
            return true;
        }

        /// <summary>Боковая балка клетки на стороне side стоит (своя или общая с соседом).</summary>
        public bool BeamStands(Vector3Int c, int side)
        {
            int opp = side == 0 ? 1 : side == 1 ? 0 : side == 2 ? 3 : 2;
            return OneBeam(c, side) || OneBeam(NextCell(c, side), opp);
        }

        private bool OneBeam(Vector3Int c, int side)
        {
            CityModuleHouse.Cell hc = House != null ? House.Find(c.x, c.y, c.z) : null;
            if (hc == null || !CityModuleHouse.HasBeams(hc.Kind) || hc.BeamRemoved(side)) return false;
            if (_byCell.TryGetValue(c, out List<Piece> l))
                foreach (Piece q in l) if (q.Stage == CCPieceStage.Beams && (q.Elem == side || q.Elem < 0) && !q.Built) return false;
            return true;
        }

        /// <summary>Точка, где кот работает над деталью (мир): по правилу «где стоят» + высота лесов.</summary>
        public Vector3 WorkPoint(Piece p)
        {
            Vector3 floor = CellFloor(p.Cell);
            Vector3 to = Vector3.ProjectOnPlane(p.Bounds.center - floor, Vector3.up);
            Vector3 up = House.transform.up;
            float H = House.Height;
            Vector3 w;
            switch (p.Spot)
            {
                case CCWorkSpot.Inside:
                    w = floor + to * 0.2f; break;
                case CCWorkSpot.Outside:
                {
                    Vector3 dir = p.Side >= 0
                        ? House.transform.TransformDirection(new Vector3(p.Side == 0 ? 1 : p.Side == 1 ? -1 : 0, 0, p.Side == 2 ? 1 : p.Side == 3 ? -1 : 0))
                        : (to.sqrMagnitude > 0.01f ? to.normalized : Vector3.ProjectOnPlane(floor - House.transform.position, Vector3.up).normalized);
                    w = floor + dir * (House.Pitch * 0.5f + 0.9f);
                    break;
                }
                case CCWorkSpot.OnTop:
                    w = floor + up * H + to * 0.25f; break;
                default:
                    w = floor + to * (p.Stage == CCPieceStage.Walls ? 0.55f : p.Elem >= 0 ? 0.6f : 0.2f); break;
            }
            return w + up * p.Lift;
        }

        // ───────── тест без котов ─────────

        private void Update()
        {
            if (!IsServerInitialized || !Application.isEditor && !Debug.isDebugBuild) return;
            if (Input.GetKeyDown(DebugBuildKey))
            {
                int i = ServerPickNearest(transform.position);
                if (i >= 0) { _claims.Remove(i); _done[i] = 1; Debug.LogWarning($"[Стройка] Num+ (отладка): поставлено без котов — {_pieces[i].Label}", this); } else Debug.Log("[Стройка] нечего строить: всё готово или ждёт стадий ниже", this);
            }
            if (Input.GetKeyDown(DebugResetKey))
            {
                for (int i = 0; i < _done.Count; i++) if (_done[i] != 0) _done[i] = 0;
                _claims.Clear();
            }
        }

        private void OnDrawGizmosSelected()
        {
            if (House == null) return;
            Gizmos.matrix = House.transform.localToWorldMatrix;
            float P = House.Pitch, H = House.Height;
            Gizmos.color = new Color(0.3f, 0.6f, 1f, 0.8f);
            foreach (CityModuleHouse.Cell c in House.Cells)
                if (c != null && c.IsGhost)
                    Gizmos.DrawWireCube(House.LocalPos(c.X, c.Y, c.Z) + Vector3.up * H * 0.5f, new Vector3(P, H, P) * 0.96f);
            Gizmos.matrix = Matrix4x4.identity;
        }
    }
}
