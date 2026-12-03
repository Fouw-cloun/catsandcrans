using System.Collections.Generic;
using UnityEngine;

namespace CatCooks.Crews
{
    /// <summary>
    /// v150. БЕТОНЩИКИ (6 котов). Зоны заливки — точки бригады (по порядку). Цикл на каждую зону:
    ///  1) опалубка: двое носят щиты со штабеля и ставят по краям, вибровщик забивает колья, мастер размечает углы и сверяет с чертежом;
    ///  2) заливка: мастер (если есть бетоновоз — сперва машет ему и открывает лоток) включает насос, шлангист тянет рукав и льёт полосами,
    ///     за ним разравниватель с лопатой и вибровщик; замесчик подносит вёдра бетона из корыта в углы;
    ///  3) затирка: затирщик гладилкой проходит полосы, мастер меряет уровень; рукав сматывают к насосу;
    ///  4) плита сохнет (CureSeconds), щиты снимают ломом и несут обратно в штабель;
    ///  5) старые плиты (больше KeepSlabs) вибровщик долбит отбойником → обломки → мешки → контейнер (вывозят, когда полный).
    /// Замесчик всё время: песок лопатой из кучи → корыто, вода из бочки, мешает (кучу песка подсыпают, когда кончается).
    /// Бетононасос — объект сцены (Pump): рукав идёт от него. Нет насоса — бадья с рукавом.
    /// </summary>
    public sealed class CCConcreteCrew : CCCrewTeam
    {
        [Header("Бетонщики")]
        [Tooltip("Бетононасос (объект сцены «Concrete pump»): от него идёт рукав. Пусто — бадья")]
        public Transform Pump;
        [Tooltip("Бетоновоз (необязательно): мастер перед заливкой машет ему и открывает лоток")]
        public Transform Truck;
        [Tooltip("Где корыто для замеса (локально)")] public Vector3 MixAt = new Vector3(-6f, 0f, -5f);
        [Tooltip("Куча песка")] public Vector3 SandAt = new Vector3(-9f, 0f, -6.5f);
        [Tooltip("Бочка с водой")] public Vector3 WaterAt = new Vector3(-4f, 0f, -7.5f);
        [Tooltip("Штабель щитов опалубки")] public Vector3 BoardsAt = new Vector3(-9.5f, 0f, 0f);
        [Tooltip("Контейнер для мусора")] public Vector3 BinAt = new Vector3(-9.5f, 0f, 6f);
        [Tooltip("Бадья с рукавом (если насоса нет)")] public Vector3 TubAt = new Vector3(-4f, 0f, -2f);
        [Tooltip("Место отдыха")] public Vector3 RestAt = new Vector3(-6.5f, 0f, 2.5f);
        [Tooltip("Размер плиты (поперёк, вдоль), м")] public Vector2 SlabSize = new Vector2(4f, 3f);
        [Tooltip("Сколько секунд плита сохнет")] [Min(5f)] public float CureSeconds = 25f;
        [Tooltip("Сколько готовых плит держать: лишние (самую старую) ломают отбойником — работа не кончается")]
        [Min(1)] public int KeepSlabs = 2;
        [Tooltip("Щитов опалубки в штабеле")] [Min(4)] public int Boards = 12;

        private enum ZS : byte { Empty, Forming, Pouring, Finishing, Curing, Cured, Breaking }

        private sealed class Pad
        {
            public int Index;
            public Vector3 C;
            public float Yaw;
            public ZS S;
            public int Slab = -1, Order, Hits;
            public readonly int[] Board = { -1, -1, -1, -1 };
            public float Until;
        }

        private readonly List<Pad> _z = new List<Pad>();
        private int _cur = -1, _break = -1, _stripe, _fpass, _order, _stackN;
        private readonly int[] _bState = new int[4];                     // щиты текущей зоны: 0 — нужен, 1 — несут, 2 — лежит, 3 — стоит
        private readonly CCRoutine[] _bBy = new CCRoutine[4];
        private readonly int[] _bCat = new int[4];
        private int _sand = -1, _mixer = -1, _water = -1, _stack = -1, _bin = -1, _hose = -1;
        private float _sandA = 1f, _mixA, _binA, _sandBack, _binOut;
        private bool _pumpOn, _truckCalled;
        private Vector3 _outlet, _pumpSpot, _coil;
        private readonly List<int> _rubble = new List<int>();
        private readonly Dictionary<int, int> _rubbleZone = new Dictionary<int, int>();
        private readonly Dictionary<int, KeyValuePair<int, CCRoutine>> _claims = new Dictionary<int, KeyValuePair<int, CCRoutine>>();

        // ───────── геометрия зоны ─────────

        private static Vector3 Rgt(Pad z) => Quaternion.Euler(0f, z.Yaw, 0f) * Vector3.right;
        private static Vector3 Fwd(Pad z) => Quaternion.Euler(0f, z.Yaw, 0f) * Vector3.forward;

        private float StripeZ(int s) => -SlabSize.y * 0.5f + SlabSize.y * (Mathf.Clamp(s, 0, 3) + 0.5f) / 4f;

        /// <summary>Место у полосы s снаружи плиты: side −1 — слева, +1 — справа.</summary>
        private Vector3 Stripe(Pad z, int s, float side) => z.C + Fwd(z) * StripeZ(s) + Rgt(z) * side * (SlabSize.x * 0.5f + 0.7f);
        private Vector3 Inside(Pad z, int s, float x) => z.C + Fwd(z) * StripeZ(s) + Rgt(z) * x + Vector3.up * 0.1f;

        private Vector3 BoardPos(Pad z, int k)
        {
            switch (k)
            {
                case 0: return z.C - Fwd(z) * SlabSize.y * 0.5f;
                case 1: return z.C + Fwd(z) * SlabSize.y * 0.5f;
                case 2: return z.C - Rgt(z) * SlabSize.x * 0.5f;
                default: return z.C + Rgt(z) * SlabSize.x * 0.5f;
            }
        }

        private Vector3 BoardOut(Pad z, int k) => k == 0 ? -Fwd(z) : k == 1 ? Fwd(z) : k == 2 ? -Rgt(z) : Rgt(z);
        private Vector3 BoardStand(Pad z, int k) => BoardPos(z, k) + BoardOut(z, k) * 0.8f;
        private float BoardYaw(Pad z, int k) => z.Yaw + (k < 2 ? 0f : 90f);
        private float BoardLen(int k) => k < 2 ? SlabSize.x + 0.1f : SlabSize.y + 0.1f;
        private Vector3 Spot(Pad z, int j) => z.C + Rgt(z) * ((j & 1) == 0 ? -0.25f : 0.25f) * SlabSize.x + Fwd(z) * ((j & 2) == 0 ? -0.25f : 0.25f) * SlabSize.y;

        private Pad Cur() => _cur >= 0 && _cur < _z.Count ? _z[_cur] : null;
        private Vector3 RestPoint(int i) => Around(W(RestAt), i, 1.4f);
        protected override Vector3 Home(int i) => RestPoint(i);

        // ───────── брони (щит, обломок — один кот) ─────────

        private bool Claimed(int key)
        {
            if (!_claims.TryGetValue(key, out KeyValuePair<int, CCRoutine> kv)) return false;
            if (RoutineOf(kv.Key) == kv.Value && kv.Value != null && !kv.Value.Empty) return true;
            _claims.Remove(key);                                                            // сценарий сменился (сброс) — бронь снять
            return false;
        }

        private void Claim(int key, int cat, CCRoutine r) { _claims[key] = new KeyValuePair<int, CCRoutine>(cat, r); }

        // ───────── старт ─────────

        protected override void OnBegin()
        {
            _z.Clear();
            float yaw = transform.eulerAngles.y;
            if (Points.Count == 0) Points.Add(Vector3.zero);
            for (int k = 0; k < Points.Count; k++) _z.Add(new Pad { Index = k, C = Ground(WP(k)), Yaw = yaw });
            _sand = AddProp(CCTeamProp.SandPile, Ground(W(SandAt)), yaw, 1f);
            _mixer = AddProp(CCTeamProp.Mixer, Ground(W(MixAt)), yaw, 0f, 0f);
            _water = AddProp(CCTeamProp.Tub, Ground(W(WaterAt)), yaw, 0.9f, 1f);
            _stackN = Boards;
            _stack = AddProp(CCTeamProp.Stack, Ground(W(BoardsAt)), yaw, Mathf.Min(16, _stackN), 0f);
            _bin = AddProp(CCTeamProp.Container, Ground(W(BinAt)), yaw + 90f, 0f);
            foreach (Pad z in _z)
            {
                AddProp(CCTeamProp.Cone, z.C + Rgt(z) * (SlabSize.x * 0.5f + 1.3f) + Fwd(z) * (SlabSize.y * 0.5f + 1.3f), 0f);
                AddProp(CCTeamProp.Cone, z.C - Rgt(z) * (SlabSize.x * 0.5f + 1.3f) - Fwd(z) * (SlabSize.y * 0.5f + 1.3f), 0f);
            }
            FindOutlet(yaw);
            _hose = AddProp(CCTeamProp.Hose, _outlet, 0f, 0f);
            PropQ(_hose, _coil);
            if (Pump == null) Say("бетононасос не задан — рукав от бадьи (поле Pump у бригады)");
        }

        private void FindOutlet(float yaw)
        {
            Vector3 center = W(Vector3.zero);
            if (Pump != null)
            {
                bool any = false; Bounds b = default;
                foreach (Renderer r in Pump.GetComponentsInChildren<Renderer>())
                {
                    if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
                }
                if (any)
                {
                    Vector3 cp = b.ClosestPoint(new Vector3(center.x, b.min.y + 1f, center.z));
                    _outlet = new Vector3(cp.x, b.min.y + 1f, cp.z);
                    Vector3 to = Flat(center - _outlet);
                    to = to.sqrMagnitude > 0.01f ? to.normalized : Vector3.forward;
                    _pumpSpot = Ground(_outlet + to * 1.3f);
                    _coil = Ground(_outlet + to * 1.8f + Vector3.Cross(Vector3.up, to) * 0.8f) + Vector3.up * 0.1f;
                    return;
                }
            }
            Vector3 tub = Ground(W(TubAt));
            AddProp(CCTeamProp.Tub, tub, yaw, 0.85f, 0f);
            _outlet = tub + Vector3.up * 0.65f;
            Vector3 d = Flat(center - tub);
            d = d.sqrMagnitude > 0.01f ? d.normalized : Vector3.forward;
            _pumpSpot = Ground(tub + d * 1.2f);
            _coil = Ground(tub + d * 1.6f + Vector3.Cross(Vector3.up, d) * 0.7f) + Vector3.up * 0.1f;
        }

        // ───────── общая логика ─────────

        protected override void TeamTick(float now)
        {
            if (_z.Count == 0) return;
            // песок кончился — подсыпают; контейнер полный — вывозят
            if (_sandA < 0.15f)
            {
                if (_sandBack <= 0f) _sandBack = now + Sec(20f);
                else if (now >= _sandBack) { _sandA = 1f; _sandBack = 0f; PropA(_sand, 1f); Say("самосвал подсыпал песок"); }
            }
            if (_binA >= 0.99f)
            {
                if (_binOut <= 0f) _binOut = now + 15f;
                else if (now >= _binOut) { _binA = 0f; _binOut = 0f; PropA(_bin, 0f); Say("контейнер с мусором вывезли"); }
            }
            int cured = 0;
            foreach (Pad z in _z)
            {
                if (z.S == ZS.Curing && now >= z.Until) { z.S = ZS.Cured; PropB(z.Slab, 1f); Progress(); Say($"плита {z.Index + 1} застыла"); }
                if (z.S == ZS.Cured) cured++;
            }
            // брони щитов текущей зоны: кот бросил сценарий — щит снова нужен (лежит — считать поставленным)
            Pad c = Cur();
            if (c != null && c.S == ZS.Forming)
                for (int k = 0; k < 4; k++)
                {
                    if (_bState[k] != 1 && _bState[k] != 2) continue;
                    CCRoutine r = RoutineOf(_bCat[k]);
                    if (r == _bBy[k] && r != null && !r.Empty) continue;
                    if (_bState[k] == 2) { PropB(c.Board[k], 1f); _bState[k] = 3; }
                    else _bState[k] = 0;
                }
            // следующая зона
            if (c == null)
            {
                Pad next = null;
                foreach (Pad z in _z)
                    if (z.S == ZS.Empty && !RubbleIn(z.Index)) { next = z; break; }
                if (next != null && _stackN >= 4)
                {
                    _cur = next.Index; c = next;
                    c.S = ZS.Forming; c.Order = ++_order;
                    _stripe = 0; _fpass = 0; _truckCalled = false;
                    for (int k = 0; k < 4; k++) { _bState[k] = 0; _bBy[k] = null; }
                    c.Slab = AddProp(CCTeamProp.Slab, c.C, c.Yaw, 0f, 0f);
                    PropQ(c.Slab, new Vector3(SlabSize.x, 0.15f, SlabSize.y));
                    Say($"зона {c.Index + 1}: опалубка");
                    Progress();
                }
            }
            else if (c.S == ZS.Forming && _bState[0] == 3 && _bState[1] == 3 && _bState[2] == 3 && _bState[3] == 3)
            { c.S = ZS.Pouring; Say($"зона {c.Index + 1}: заливка"); Progress(); }
            else if (c.S == ZS.Pouring && _stripe >= 4)
            { c.S = ZS.Finishing; _pumpOn = false; PropA(_hose, 0f); Say($"зона {c.Index + 1}: затирка"); Progress(); }
            else if (c.S == ZS.Finishing && _fpass >= 4)
            { c.S = ZS.Curing; c.Until = now + CureSeconds; _cur = -1; Say($"зона {c.Index + 1}: сохнет {CureSeconds:0} с"); Progress(); }

            // ломать старую плиту: лишние готовые или все зоны заняты
            if (_break < 0)
            {
                bool anyEmpty = false;
                foreach (Pad z in _z) if (z.S == ZS.Empty) anyEmpty = true;
                if (cured > KeepSlabs || (!anyEmpty && Cur() == null && cured > 0))
                {
                    Pad old = null;
                    foreach (Pad z in _z)
                        if (z.S == ZS.Cured && BoardsGone(z) && (old == null || z.Order < old.Order)) old = z;
                    if (old != null) { old.S = ZS.Breaking; old.Hits = 0; _break = old.Index; Say($"плита {old.Index + 1}: ломают (освобождают место)"); Progress(); }
                }
            }
            if (!PhaseDue(now)) return;
            Pad cz = Cur();
            string zone = cz == null ? "ждёт" : $"зона {cz.Index + 1}: " +
                (cz.S == ZS.Forming ? $"опалубка {Count(3)}/4" : cz.S == ZS.Pouring ? $"заливка {_stripe}/4" + (_pumpOn ? " (насос работает)" : "") : $"затирка {_fpass}/4");
            Phase($"{zone} · сохнет/готово: {CountS(ZS.Curing)}/{cured}" + (_break >= 0 ? $" · ломают {_break + 1}" : "") +
                  $" · замес {Mathf.RoundToInt(_mixA * 100f)}% · песок {Mathf.RoundToInt(_sandA * 100f)}% · щитов {_stackN} · мусор {_rubble.Count}");
        }

        private int Count(int st) { int n = 0; for (int k = 0; k < 4; k++) if (_bState[k] == st) n++; return n; }
        private int CountS(ZS s) { int n = 0; foreach (Pad z in _z) if (z.S == s) n++; return n; }
        private bool BoardsGone(Pad z) { for (int k = 0; k < 4; k++) if (z.Board[k] >= 0) return false; return true; }

        private bool RubbleIn(int zone)
        {
            foreach (int r in _rubble) if (_rubbleZone.TryGetValue(r, out int zi) && zi == zone) return true;
            return false;
        }

        public override bool TryFocus(out Vector3 p)
        {
            Pad z = Cur();
            if (z == null && _break >= 0) z = _z[_break];
            p = z != null ? z.C : W(Vector3.zero);
            return z != null;
        }

        // ───────── кто что делает ─────────

        protected override CCRoutine NextFor(int i, CCCrewCat c, float now)
        {
            switch (i)
            {
                case 0: return Master(c);
                case 1: return HoseMan(c);
                case 2:
                case 4: return Former(i, c);
                case 3: return Vibro(c);
                case 5: return Mixer(c);
                default: return Free(i, c);
            }
        }

        private CCRoutine Master(CCCrewCat c)
        {
            var r = new CCRoutine();
            Pad z = Cur();
            if (z != null && z.S == ZS.Forming)
            {
                for (int k = 0; k < 4; k++)
                {
                    Vector3 corner = z.C + Rgt(z) * ((k & 1) == 0 ? -1f : 1f) * (SlabSize.x * 0.5f + 0.5f) + Fwd(z) * ((k & 2) == 0 ? -1f : 1f) * (SlabSize.y * 0.5f + 0.5f);
                    r.Go(corner, "размечает угол опалубки");
                    r.Act(CCCrewActivity.Measure, CCTool.Tape, 1.6f, z.C, "меряет рулеткой");
                }
                r.Act(CCCrewActivity.Plan, CCTool.None, 2.5f, z.C, "сверяет с чертежом");
                r.Wait(() => Cur() != z || z.S != ZS.Forming, 12f, CCCrewActivity.Idle, z.C, "ждёт опалубку");
                return r;
            }
            if (z != null && z.S == ZS.Pouring)
            {
                if (Truck != null && !_truckCalled)
                {
                    Vector3 back = Truck.position - Truck.forward * 4.5f;
                    r.Go(back, "идёт к бетоновозу");
                    r.Act(CCCrewActivity.Signal, CCTool.None, 2f, Truck.position, "машет водителю бетоновоза");
                    r.Act(CCCrewActivity.Pull, CCTool.None, 1.5f, Truck.position, "открывает лоток миксера");
                    r.Do(() => _truckCalled = true);
                }
                r.Go(_pumpSpot, "к пульту насоса");
                if (!_pumpOn)
                {
                    r.Act(CCCrewActivity.Pull, CCTool.None, 1.6f, _outlet, "включает насос");
                    r.Do(() => { if (Cur() == z && z.S == ZS.Pouring) { _pumpOn = true; PropA(_hose, 1f); Progress(); } });
                }
                r.Act(CCCrewActivity.Signal, CCTool.None, 1.5f, z.C, "показывает шлангисту, куда лить");
                r.Wait(() => z.S != ZS.Pouring, 8f, CCCrewActivity.Inspect, z.C, "следит за насосом");
                return r;
            }
            if (z != null && z.S == ZS.Finishing)
            {
                r.Go(z.C + Fwd(z) * (SlabSize.y * 0.5f + 1.1f), "к плите");
                r.Act(CCCrewActivity.Measure, CCTool.Tape, 2f, z.C, "проверяет уровень");
                r.Act(CCCrewActivity.Point, CCTool.None, 1.5f, z.C, "показывает, где подтереть");
                return r;
            }
            if (_break >= 0)
            {
                Pad b = _z[_break];
                r.Go(b.C + Fwd(b) * (SlabSize.y * 0.5f + 1.4f), "к старой плите");
                r.Act(CCCrewActivity.Point, CCTool.None, 2f, b.C, "показывает, где долбить");
                r.Act(CCCrewActivity.Talk, CCTool.None, 2.5f, b.C, "ругается на трещины");
                return r;
            }
            r.Go(RestPoint(0), "к вагончику");
            r.Act(Random.value < 0.5f ? CCCrewActivity.Plan : CCCrewActivity.Smoke, CCTool.None, 5f, W(Vector3.zero), "планирует следующую заливку");
            return r;
        }

        private CCRoutine HoseMan(CCCrewCat c)
        {
            var r = new CCRoutine();
            Pad z = Cur();
            bool attached = GetProp(_hose).Cat == 1;
            if (z != null && (z.S == ZS.Forming || z.S == ZS.Pouring))
            {
                if (!attached)
                {
                    r.Go(_coil, "к рукаву насоса");
                    r.Act(CCCrewActivity.PickUp, CCTool.None, 1f, _coil, "берёт рукав");
                    r.Do(() => PropCat(_hose, 1));
                    r.Go(Stripe(z, 0, -1f), "тянет рукав к опалубке", CCCrewActivity.Pull);
                    r.Act(CCCrewActivity.Pull, CCTool.Hose, 1.5f, z.C, "подтягивает рукав");
                    return r;
                }
                if (z.S == ZS.Forming)
                {
                    r.Wait(() => z.S != ZS.Forming, 10f, CCCrewActivity.WaitPartner, z.C, "держит рукав, ждёт опалубку");
                    return r;
                }
                int s = _stripe;
                r.Go(Stripe(z, s, -1f), "к полосе " + (s + 1), CCCrewActivity.Pull);
                r.Wait(() => _pumpOn, 20f, CCCrewActivity.Signal, _pumpSpot, "машет: давай бетон!");
                r.Act(CCCrewActivity.Pour, CCTool.Hose, 4.5f, Inside(z, s, 0f), "заливает бетон из рукава");
                r.Do(() =>
                {
                    if (Cur() == z && z.S == ZS.Pouring && _stripe == s) { _stripe++; PropA(z.Slab, _stripe / 4f); Progress(); }
                });
                return r;
            }
            if (attached)
            {
                r.Go(_coil, "сматывает рукав к насосу", CCCrewActivity.Pull);
                r.Act(CCCrewActivity.PutDown, CCTool.None, 1f, _coil, "кладёт рукав у насоса");
                r.Do(() => { PropCat(_hose, -1); PropQ(_hose, _coil); });
                return r;
            }
            return Free(1, c);
        }

        private CCRoutine Former(int i, CCCrewCat c)
        {
            var r = new CCRoutine();
            Pad z = Cur();
            if (z != null && z.S == ZS.Forming)
            {
                for (int k = 0; k < 4; k++)
                {
                    if (_bState[k] != 0) continue;
                    if (_stackN <= 0) break;
                    int kk = k;
                    _bState[k] = 1; _bBy[k] = r; _bCat[k] = i;
                    Vector3 stack = GetProp(_stack).P;
                    r.Go(stack, "к штабелю щитов");
                    r.Act(CCCrewActivity.PickUp, CCTool.None, 1f, stack, "берёт щит опалубки");
                    r.Do(() => { _stackN = Mathf.Max(0, _stackN - 1); PropA(_stack, Mathf.Min(16, _stackN)); c.ServerSetCargo(CCCargo.Board, false); });
                    r.Go(BoardStand(z, kk), "несёт щит", CCCrewActivity.Carry);
                    r.Act(CCCrewActivity.PutDown, CCTool.None, 1f, BoardPos(z, kk), "кладёт щит");
                    r.Do(() =>
                    {
                        c.ServerSetCargo(CCCargo.None, false);
                        if (z.Board[kk] < 0) { z.Board[kk] = AddProp(CCTeamProp.FormBoard, BoardPos(z, kk), BoardYaw(z, kk), BoardLen(kk), 0f); }
                        _bState[kk] = 2;
                    });
                    r.Act(CCCrewActivity.Hammer, CCTool.Hammer, 2.2f, BoardPos(z, kk), "ставит щит, прибивает");
                    r.Do(() => { PropB(z.Board[kk], 1f); _bState[kk] = 3; Progress(); });
                    return r;
                }
                int any = PlacedBoard(z, i);
                if (any >= 0)
                {
                    r.Go(BoardStand(z, any), "к щиту");
                    r.Act(CCCrewActivity.Hammer, CCTool.Hammer, 2f, BoardPos(z, any), "подбивает распорки");
                    return r;
                }
                r.Wait(() => z.S != ZS.Forming, 5f, CCCrewActivity.Idle, z.C, "ждёт щиты");
                return r;
            }
            if (z != null && z.S == ZS.Pouring)
            {
                if (i == 2)
                {
                    int s = Mathf.Max(0, _stripe - 1);
                    r.Go(Stripe(z, s, 1f), "за шлангистом");
                    r.Act(CCCrewActivity.Shovel, CCTool.Shovel, 3f, Inside(z, s, 0f), "разравнивает бетон лопатой");
                    return r;
                }
                r.Go(z.C + Fwd(z) * (SlabSize.y * 0.5f + 1f) + Rgt(z) * 0.8f, "к торцу плиты");
                r.Act(CCCrewActivity.Measure, CCTool.Tape, 2f, z.C, "следит за отметкой");
                r.Act(CCCrewActivity.Point, CCTool.None, 1.2f, z.C, "подсказывает: «тут добавь»");
                return r;
            }
            if (z != null && z.S == ZS.Finishing)
            {
                if (i == 4)
                {
                    int p = _fpass;
                    r.Go(Stripe(z, p, 1f), "к полосе " + (p + 1));
                    r.Act(CCCrewActivity.Float, CCTool.Float, 4f, Inside(z, p, 0f), "затирает бетон гладилкой");
                    r.Do(() => { if (Cur() == z && z.S == ZS.Finishing && _fpass == p) { _fpass++; Progress(); } });
                    return r;
                }
                int q = 3 - Mathf.Min(_fpass, 3);
                r.Go(Stripe(z, q, -1f), "к краю плиты");
                r.Act(CCCrewActivity.Shovel, CCTool.Shovel, 2.5f, Inside(z, q, 0f), "подправляет край");
                return r;
            }
            return Free(i, c);
        }

        private int PlacedBoard(Pad z, int i)
        {
            int n = 0;
            for (int k = 0; k < 4; k++) if (_bState[k] == 3) n++;
            if (n == 0) return -1;
            int pick = (i + Mathf.FloorToInt(Time.time)) % n;
            for (int k = 0; k < 4; k++) if (_bState[k] == 3 && pick-- == 0) return k;
            return -1;
        }

        private CCRoutine Vibro(CCCrewCat c)
        {
            var r = new CCRoutine();
            Pad z = Cur();
            if (z != null && z.S == ZS.Pouring)
            {
                int s = Mathf.Max(0, _stripe - 2);
                r.Go(Stripe(z, s, 1f) + Fwd(z) * 0.4f, "за разравнивателем");
                r.Act(CCCrewActivity.Vibrate, CCTool.Vibrator, 3.5f, Inside(z, s, 0f), "вибрирует бетон (пузыри выходят)");
                return r;
            }
            if (_break >= 0)
            {
                Pad b = _z[_break];
                int j = b.Hits % 4;
                Vector3 p = Spot(b, j);
                r.Go(p, "к старой плите с отбойником");
                r.Act(CCCrewActivity.Jackhammer, CCTool.Jackhammer, 4f, p + Fwd(b) * 0.6f, "долбит плиту отбойником");
                r.Do(() =>
                {
                    if (_break != b.Index || b.S != ZS.Breaking) return;
                    b.Hits++;
                    if (b.Hits == 4) PropB(b.Slab, 2f);
                    if (b.Hits >= 6) BreakDone(b);
                    Progress();
                });
                return r;
            }
            if (z != null && z.S == ZS.Forming)
            {
                int k = PlacedBoard(z, 3);
                if (k >= 0)
                {
                    r.Go(BoardStand(z, k) + Rgt(z) * 0.5f, "к щиту");
                    r.Act(CCCrewActivity.Sledge, CCTool.Sledge, 2.2f, BoardPos(z, k), "забивает колья кувалдой");
                    return r;
                }
            }
            return Free(3, c);
        }

        private void BreakDone(Pad b)
        {
            RemoveProp(b.Slab);
            b.Slab = -1;
            for (int j = 0; j < 3; j++)
            {
                int idx = AddProp(CCTeamProp.Rubble, Spot(b, j), Random.Range(0f, 360f), 0.8f + Random.value * 0.4f);
                _rubble.Add(idx);
                _rubbleZone[idx] = b.Index;
            }
            b.S = ZS.Empty; b.Hits = 0;
            _break = -1;
            Say($"плита {b.Index + 1} разбита — обломки в мешки");
        }

        private CCRoutine Mixer(CCCrewCat c)
        {
            var r = new CCRoutine();
            Vector3 mix = GetProp(_mixer).P, sand = GetProp(_sand).P, water = GetProp(_water).P;
            Pad z = Cur();
            if (_mixA >= 0.3f && z != null && z.S == ZS.Pouring)
            {
                int k = Random.Range(0, 4);
                Vector3 corner = z.C + Rgt(z) * ((k & 1) == 0 ? -1f : 1f) * (SlabSize.x * 0.5f + 0.6f) + Fwd(z) * ((k & 2) == 0 ? -1f : 1f) * (SlabSize.y * 0.5f + 0.6f);
                r.Go(mix, "к корыту");
                r.Act(CCCrewActivity.Shovel, CCTool.Shovel, 1.5f, mix, "набирает бетон в ведро");
                r.Do(() => { _mixA = Mathf.Max(0f, _mixA - 0.3f); PropA(_mixer, _mixA); c.ServerSetTool(CCTool.None); c.ServerSetCargo(CCCargo.Concrete, false); });
                r.Go(corner, "несёт ведро бетона в угол", CCCrewActivity.Carry);
                r.Act(CCCrewActivity.Pour, CCTool.None, 1.6f, z.C, "выливает ведро в угол опалубки");
                r.Do(() => c.ServerSetCargo(CCCargo.None, false));
                return r;
            }
            if (_mixA >= 0.99f)
            {
                r.Go(mix, "у корыта");
                r.Do(() => PropB(_mixer, 1f));
                r.Act(CCCrewActivity.Stir, CCTool.Shovel, 3f, mix, "перемешивает, чтобы не схватился");
                r.Do(() => PropB(_mixer, 0f));
                r.Act(CCCrewActivity.Smoke, CCTool.None, 3f, mix, "перекур у корыта");
                return r;
            }
            if (_sandA < 0.15f)
            {
                r.Go(sand, "к куче песка");
                r.Act(CCCrewActivity.Lost, CCTool.Shovel, 3f, sand, "песок кончился — ждёт самосвал");
                return r;
            }
            for (int k = 0; k < 2; k++)
            {
                r.Go(sand, "к куче песка");
                r.Act(CCCrewActivity.Shovel, CCTool.Shovel, 2.2f, sand, "набирает песок лопатой");
                r.Do(() => { _sandA = Mathf.Max(0f, _sandA - 0.05f); PropA(_sand, _sandA); c.ServerSetCargo(CCCargo.Sand, false); });
                r.Go(mix, "несёт песок к корыту", CCCrewActivity.Carry);
                r.Do(() => c.ServerSetCargo(CCCargo.None, false));
                r.Act(CCCrewActivity.Shovel, CCTool.Shovel, 1.4f, mix, "бросает песок в корыто");
            }
            r.Go(water, "к бочке");
            r.Act(CCCrewActivity.PickUp, CCTool.None, 1f, water, "черпает воду ведром");
            r.Do(() => c.ServerSetCargo(CCCargo.Water, false));
            r.Go(mix, "несёт воду", CCCrewActivity.Carry);
            r.Act(CCCrewActivity.Pour, CCTool.None, 1.5f, mix, "льёт воду в корыто");
            r.Do(() => { c.ServerSetCargo(CCCargo.None, false); PropB(_mixer, 1f); });
            r.Act(CCCrewActivity.Stir, CCTool.Shovel, 3.5f, mix, "замешивает бетон");
            r.Do(() => { PropB(_mixer, 0f); _mixA = Mathf.Min(1f, _mixA + 0.35f); PropA(_mixer, _mixA); Progress(); });
            return r;
        }

        /// <summary>Свободная работа: снять щиты с готовой плиты, убрать обломки, отдых.</summary>
        private CCRoutine Free(int i, CCCrewCat c)
        {
            var r = new CCRoutine();
            // щиты с застывшей плиты — обратно в штабель
            foreach (Pad z in _z)
            {
                if (z.S != ZS.Cured && z.S != ZS.Breaking) continue;
                for (int k = 0; k < 4; k++)
                {
                    if (z.Board[k] < 0) continue;
                    int key = 1000 + z.Index * 10 + k;
                    if (Claimed(key)) continue;
                    Claim(key, i, r);
                    Pad zz = z; int kk = k;
                    Vector3 stack = GetProp(_stack).P;
                    r.Go(BoardStand(zz, kk), "снимает опалубку");
                    r.Act(CCCrewActivity.Dock, CCTool.Crowbar, 2f, BoardPos(zz, kk), "отрывает щит ломом");
                    r.Do(() => PropB(zz.Board[kk], 0f));
                    r.Act(CCCrewActivity.PickUp, CCTool.None, 1f, BoardPos(zz, kk), "поднимает щит");
                    r.Do(() => { RemoveProp(zz.Board[kk]); zz.Board[kk] = -1; c.ServerSetCargo(CCCargo.Board, false); });
                    r.Go(stack, "несёт щит в штабель", CCCrewActivity.Carry);
                    r.Act(CCCrewActivity.PutDown, CCTool.None, 1f, stack, "кладёт щит в штабель");
                    r.Do(() => { c.ServerSetCargo(CCCargo.None, false); _stackN++; PropA(_stack, Mathf.Min(16, _stackN)); Progress(); });
                    return r;
                }
            }
            // обломки — в мешок и в контейнер
            foreach (int rb in _rubble)
            {
                int key = 2000 + rb;
                if (Claimed(key)) continue;
                Claim(key, i, r);
                int idx = rb;
                Vector3 at = GetProp(idx).P, bin = GetProp(_bin).P;
                r.Go(at, "к обломкам");
                r.Act(CCCrewActivity.Shovel, CCTool.Shovel, 2.5f, at, "грузит обломки в мешок");
                r.Do(() => { RemoveProp(idx); _rubble.Remove(idx); _rubbleZone.Remove(idx); c.ServerSetTool(CCTool.None); c.ServerSetCargo(CCCargo.Bag, false); });
                r.Go(bin, "несёт мешок к контейнеру", CCCrewActivity.Carry);
                r.Act(CCCrewActivity.PutDown, CCTool.None, 1f, bin, "бросает мешок в контейнер");
                r.Do(() => { c.ServerSetCargo(CCCargo.None, false); _binA = Mathf.Min(1f, _binA + 0.12f); PropA(_bin, _binA); Progress(); });
                return r;
            }
            r.Go(RestPoint(i), "отдыхает");
            r.Act(i % 2 == 0 ? CCCrewActivity.Smoke : CCCrewActivity.Rest, CCTool.None, 4f + i, W(Vector3.zero), "перекур");
            return r;
        }

        protected override void OnReset()
        {
            _claims.Clear();
            _pumpOn = false;
            PropA(_hose, 0f); PropCat(_hose, -1); PropQ(_hose, _coil);
            Pad z = Cur();
            for (int k = 0; k < 4; k++)
            {
                if (_bState[k] == 1) _bState[k] = 0;
                if (_bState[k] == 2 && z != null && z.Board[k] >= 0) { PropB(z.Board[k], 1f); _bState[k] = 3; }
                _bBy[k] = null;
            }
            int placed = 0;
            foreach (Pad zz in _z) for (int k = 0; k < 4; k++) if (zz.Board[k] >= 0) placed++;
            _stackN = Mathf.Max(0, Boards - placed);
            PropA(_stack, Mathf.Min(16, _stackN));
            PropB(_mixer, 0f);
        }

        protected override string PhaseText() => CurrentPhase;
    }
}
