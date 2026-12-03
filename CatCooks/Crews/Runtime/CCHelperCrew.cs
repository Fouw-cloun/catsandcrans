using System.Collections.Generic;
using UnityEngine;

namespace CatCooks.Crews
{
    /// <summary>
    /// v150. ПОДСОБНИКИ И УБОРЩИКИ (4 кота). Там, где работают другие коты, со временем появляется мусор (обрезки, пыль, щепа):
    ///  • двое с мётлами подметают, собирают в мешок и носят мешки в контейнер (полный — вывозят);
    ///  • подносчик таскает ящики со склада к работающим и потом уносит обратно;
    ///  • водонос носит ведро воды работающим котам («попейте!»).
    /// Всем уступают дорогу, к занятым местам не лезут (держат дистанцию).
    /// </summary>
    public sealed class CCHelperCrew : CCCrewTeam
    {
        [Header("Подсобники")]
        [Tooltip("Контейнер для мусора (локально)")] public Vector3 ContainerAt = new Vector3(-5f, 0f, -4f);
        [Tooltip("Склад ящиков")] public Vector3 BoxesAt = new Vector3(-5f, 0f, 2f);
        [Tooltip("Бочка с водой")] public Vector3 WaterAt = new Vector3(-3f, 0f, -6f);
        [Tooltip("Сколько куч мусора может лежать сразу")] [Range(1, 12)] public int MaxDirt = 6;
        [Tooltip("Раз в сколько секунд появляется мусор у работающих")] [Min(2f)] public float DirtEvery = 8f;
        [Tooltip("Ящиков на складе")] [Range(2, 12)] public int Boxes = 8;

        private int _bin = -1, _boxStack = -1, _water = -1, _boxesN;
        private float _binA, _nextDirt, _binOut, _scanAt;
        private readonly List<int> _dirt = new List<int>();
        private readonly List<int> _bags = new List<int>();
        private readonly List<int> _boxOut = new List<int>();
        private readonly Dictionary<int, int> _claim = new Dictionary<int, int>();                 // предмет → кот
        private readonly List<CCCrewCat> _others = new List<CCCrewCat>();

        protected override int RankOf(int i) => 2;
        protected override Vector3 Home(int i) => Around(W(BoxesAt) + transform.right * 2f, i, 1.3f);

        protected override void OnBegin()
        {
            float yaw = transform.eulerAngles.y;
            _bin = AddProp(CCTeamProp.Container, Ground(W(ContainerAt)), yaw, 0f);
            _boxesN = Boxes;
            _boxStack = AddProp(CCTeamProp.Stack, Ground(W(BoxesAt)), yaw, _boxesN, 4f);
            _water = AddProp(CCTeamProp.Tub, Ground(W(WaterAt)), yaw, 0.9f, 1f);
            for (int i = 0; i < 3; i++) AddProp(CCTeamProp.Cone, Ground(Around(W(Vector3.zero), i + 5, 4.5f)), 0f);
            _nextDirt = Time.time + 3f;
        }

        /// <summary>Чужие коты на нашем уровне (для мусора и воды). Обновляется раз в 10 с.</summary>
        private void Scan(float now)
        {
            if (now < _scanAt) return;
            _scanAt = now + 10f;
            _others.Clear();
            foreach (CCCrewCat c in FindObjectsByType<CCCrewCat>(FindObjectsSortMode.None))
            {
                if (c == null || !c.IsServerInitialized || Cats.Contains(c)) continue;
                _others.Add(c);
            }
        }

        private CCCrewCat BusyCat()
        {
            int n = _others.Count;
            if (n == 0) return null;
            int start = Random.Range(0, n);
            for (int k = 0; k < n; k++)
            {
                CCCrewCat o = _others[(start + k) % n];
                if (o == null || !o.OnMesh) continue;
                if (Mathf.Abs(o.Position.y - FloorY) > 1.2f && OnRoof) continue;
                if (!OnRoof && Flat(o.Position - transform.position).sqrMagnitude > ZoneSize.x * ZoneSize.x * 0.25f) continue;
                CCCrewActivity a = o.Activity;
                if (a == CCCrewActivity.Idle || a == CCCrewActivity.Walk || a == CCCrewActivity.Rest || a == CCCrewActivity.Smoke) continue;
                return o;
            }
            return null;
        }

        protected override void TeamTick(float now)
        {
            Scan(now);
            // мусор появляется у работающих (или у точек бригады)
            if (now >= _nextDirt)
            {
                _nextDirt = now + Sec(DirtEvery) * Random.Range(0.7f, 1.3f);
                if (_dirt.Count < MaxDirt)
                {
                    Vector3 p;
                    CCCrewCat busy = BusyCat();
                    if (busy != null) p = busy.Position + Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Vector3.forward * Random.Range(1.6f, 2.6f);
                    else if (Points.Count > 0) p = WP(Random.Range(0, Points.Count)) + new Vector3(Random.Range(-2f, 2f), 0f, Random.Range(-2f, 2f));
                    else p = Around(W(Vector3.zero), Random.Range(0, 20), Random.Range(2f, ZoneSize.x * 0.35f));
                    if (OnLevel(p, 1.2f, out Vector3 at)) { _dirt.Add(AddProp(CCTeamProp.Dirt, at + Vector3.up * 0.01f, Random.Range(0f, 360f), 1f)); Progress(); }
                }
            }
            if (_binA >= 0.99f)
            {
                if (_binOut <= 0f) _binOut = now + 15f;
                else if (now >= _binOut) { _binOut = 0f; _binA = 0f; PropA(_bin, 0f); Say("контейнер мусора вывезли"); Progress(); }
            }
            if (PhaseDue(now))
                Phase($"мусора {_dirt.Count}, мешков {_bags.Count} · контейнер {Mathf.RoundToInt(_binA * 100f)}% · ящиков у работающих {_boxOut.Count}, на складе {_boxesN}");
        }

        private bool Free(int prop, int cat)
        {
            if (_claim.TryGetValue(prop, out int who) && who != cat)
            {
                CCRoutine r = RoutineOf(who);
                if (r != null && !r.Empty) return false;
                _claim.Remove(prop);
            }
            return true;
        }

        protected override CCRoutine NextFor(int i, CCCrewCat c, float now)
        {
            switch (i)
            {
                case 0:
                case 1: return Sweeper(i, c);
                case 2: return Porter(c);
                case 3: return WaterBoy(c);
                default: return Sweeper(i, c);
            }
        }

        private CCRoutine Sweeper(int i, CCCrewCat c)
        {
            var r = new CCRoutine();
            Vector3 bin = GetProp(_bin).P;
            // мешок лежит — отнести
            foreach (int bg in _bags)
            {
                if (!Free(bg, i)) continue;
                _claim[bg] = i;
                int b = bg;
                Vector3 at = GetProp(b).P;
                r.Go(at, "к мешку с мусором");
                r.Act(CCCrewActivity.PickUp, CCTool.None, 0.8f, at, "поднимает мешок");
                r.Do(() => { RemoveProp(b); _bags.Remove(b); _claim.Remove(b); c.ServerSetCargo(CCCargo.Bag, false); });
                r.Go(bin, "несёт мешок в контейнер", CCCrewActivity.Carry);
                r.Act(CCCrewActivity.PutDown, CCTool.None, 1f, bin, "закидывает мешок в контейнер");
                r.Do(() => { c.ServerSetCargo(CCCargo.None, false); _binA = Mathf.Min(1f, _binA + 0.1f); PropA(_bin, _binA); Progress(); });
                return r;
            }
            // ближайший мусор
            int best = -1; float bd = float.MaxValue;
            foreach (int d in _dirt)
            {
                if (!Free(d, i)) continue;
                float dd = (GetProp(d).P - c.Position).sqrMagnitude;
                if (dd < bd) { bd = dd; best = d; }
            }
            if (best >= 0)
            {
                _claim[best] = i;
                int d = best;
                Vector3 at = GetProp(d).P;
                r.Go(at + Flat(c.Position - at).normalized * 0.8f, "к мусору с метлой");
                r.Act(CCCrewActivity.Sweep, CCTool.Broom, 2.5f, at, "подметает");
                r.Do(() => PropA(d, 0.55f));
                r.Act(CCCrewActivity.Sweep, CCTool.Broom, 2.5f, at, "сметает в кучку");
                r.Do(() => PropA(d, 0.2f));
                r.Act(CCCrewActivity.PickUp, CCTool.None, 1f, at, "собирает в мешок");
                r.Do(() =>
                {
                    RemoveProp(d); _dirt.Remove(d); _claim.Remove(d);
                    int bag = AddProp(CCTeamProp.Bag, at, Random.Range(0f, 360f), 0f);
                    if (Random.value < 0.5f) { RemoveProp(bag); c.ServerSetCargo(CCCargo.Bag, false); }   // сам и отнесёт
                    else _bags.Add(bag);
                    Progress();
                });
                r.Go(bin, "несёт мешок в контейнер", CCCrewActivity.Carry);
                r.Do(() =>
                {
                    if (c.Cargo != CCCargo.Bag) return;
                    c.ServerSetCargo(CCCargo.None, false); _binA = Mathf.Min(1f, _binA + 0.1f); PropA(_bin, _binA);
                });
                r.Act(CCCrewActivity.Sweep, CCTool.Broom, 1.5f, bin, "подметает у контейнера");
                return r;
            }
            r.Go(Home(i), "ищет, где грязно");
            r.Act(i == 0 ? CCCrewActivity.Sweep : CCCrewActivity.Smoke, i == 0 ? CCTool.Broom : CCTool.None, 3f, W(Vector3.zero), i == 0 ? "метёт у вагончика" : "перекур с метлой");
            return r;
        }

        private CCRoutine Porter(CCCrewCat c)
        {
            var r = new CCRoutine();
            Vector3 stack = GetProp(_boxStack).P;
            // ящики, которые уже «отработали», — обратно на склад
            if (_boxOut.Count >= 3 || (_boxesN == 0 && _boxOut.Count > 0))
            {
                int b = _boxOut[0];
                Vector3 at = GetProp(b).P;
                r.Go(at, "к ящику у работающих");
                r.Act(CCCrewActivity.PickUp, CCTool.None, 1f, at, "забирает пустой ящик");
                r.Do(() => { RemoveProp(b); _boxOut.Remove(b); c.ServerSetCargo(CCCargo.Box, false); });
                r.Go(stack, "несёт ящик на склад", CCCrewActivity.Carry);
                r.Act(CCCrewActivity.PutDown, CCTool.None, 1f, stack, "ставит ящик на склад");
                r.Do(() => { c.ServerSetCargo(CCCargo.None, false); _boxesN++; PropA(_boxStack, _boxesN); Progress(); });
                return r;
            }
            CCCrewCat busy = BusyCat();
            Vector3 to = busy != null ? busy.Position : Points.Count > 0 ? WP(Random.Range(0, Points.Count)) : Around(W(Vector3.zero), Random.Range(0, 9), 5f);
            if (_boxesN > 0 && FreeSpot(to + Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Vector3.forward * 2f, c, 1.5f, out Vector3 drop))
            {
                r.Go(stack, "к складу ящиков");
                r.Act(CCCrewActivity.PickUp, CCTool.None, 1f, stack, "берёт ящик с крепежом");
                r.Do(() => { _boxesN = Mathf.Max(0, _boxesN - 1); PropA(_boxStack, _boxesN); c.ServerSetCargo(CCCargo.Box, false); });
                r.Go(drop, busy != null ? "несёт ящик к «" + busy.name + "»" : "несёт ящик", CCCrewActivity.Carry);
                r.Act(CCCrewActivity.PutDown, CCTool.None, 1f, to, "ставит ящик рядом");
                r.Do(() => { c.ServerSetCargo(CCCargo.None, false); _boxOut.Add(AddProp(CCTeamProp.Box, c.Position + c.transform.forward * 0.6f, c.transform.eulerAngles.y, 0f)); Progress(); });
                r.Act(CCCrewActivity.Talk, CCTool.None, 1.5f, to, "«крепёж привёз!»");
                return r;
            }
            r.Go(Home(2), "у склада");
            r.Act(CCCrewActivity.Inspect, CCTool.None, 3f, stack, "пересчитывает ящики");
            return r;
        }

        private CCRoutine WaterBoy(CCCrewCat c)
        {
            var r = new CCRoutine();
            Vector3 water = GetProp(_water).P;
            CCCrewCat busy = BusyCat();
            if (busy != null && FreeSpot(busy.Position + Flat(c.Position - busy.Position).normalized * 1.6f, c, 1.2f, out Vector3 near))
            {
                r.Go(water, "к бочке с водой");
                r.Act(CCCrewActivity.PickUp, CCTool.None, 1f, water, "набирает ведро воды");
                r.Do(() => c.ServerSetCargo(CCCargo.Water, false));
                r.Go(near, "несёт воду «" + busy.name + "»", CCCrewActivity.Carry);
                r.Act(CCCrewActivity.Talk, CCTool.None, 1.5f, busy.Position, "«попей водички!»");
                r.Act(CCCrewActivity.Pour, CCTool.None, 1.5f, busy.Position, "наливает в кружку");
                r.Do(() => c.ServerSetCargo(CCCargo.None, false));
                return r;
            }
            r.Go(water + transform.right * 1.2f, "у бочки");
            r.Act(CCCrewActivity.Rest, CCTool.None, 3f, water, "ждёт, кому дать воды");
            return r;
        }

        protected override void OnReset() { _claim.Clear(); }
    }
}
