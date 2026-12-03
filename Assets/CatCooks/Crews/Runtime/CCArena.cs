using System.Collections.Generic;
using CatCooks.Level;
using UnityEngine;

namespace CatCooks.Crews
{
    /// <summary>
    /// КРЫША-АРЕНА (v101): где стоят склады, бытовка и коты. Ищется по данным дома, одинаково в редакторе, на сервере и у клиентов,
    /// поэтому при каждом запуске уровня (дом подрос, чертёж сдвинулся выше) всё само встаёт на нужный этаж.
    ///
    /// Этаж арены F — тот, где больше всего «свободной крыши»: клетка этажом ниже готова и с плитой (колонны/балки/плита не призрак),
    /// а на F над ней пусто. Этажи, где идёт стройка (есть призраки на F или F+1), в полтора раза привлекательнее. При равенстве — выше.
    /// </summary>
    public static class CCArena
    {
        public struct Spots
        {
            public bool Ok;
            public int Floor, Free;
            public Vector3 Site, Deliv, Rest;
            public float Spacing;
            public Vector2Int SiteCell, DelivCell, RestCell;
        }

        private const int Structural = 1 | 2 | 8;     // колонны, балки, плита

        public static Spots Find(CityModuleHouse h)
        {
            var r = new Spots { Spacing = h != null ? Mathf.Clamp(h.Pitch * 0.45f, 1.2f, 3.5f) : 2f };
            if (h == null) return r;
            h.Reindex();
            h.FloorRange(out int lo, out int hi);
            var ghostsAt = new Dictionary<int, int>();
            foreach (var c in h.Cells) if (c != null && c.IsGhost) ghostsAt[c.Y] = (ghostsAt.TryGetValue(c.Y, out int g) ? g : 0) + 1;

            int bestF = int.MinValue; float bestScore = 0f;
            var free = new List<Vector2Int>();
            for (int F = lo + 1; F <= hi + 1; F++)
            {
                int n = 0;
                foreach (var c in h.Cells)
                    if (c != null && c.Y == F - 1 && Solid(c) && h.Find(c.X, F, c.Z) == null) n++;
                if (n == 0) continue;
                bool building = ghostsAt.ContainsKey(F) || ghostsAt.ContainsKey(F + 1);
                float score = n * (building ? 1.5f : 1f);
                if (score >= bestScore) { bestScore = score; bestF = F; }
            }
            if (bestF == int.MinValue) return r;

            int minX = int.MaxValue, maxX = int.MinValue, minZ = int.MaxValue, maxZ = int.MinValue;
            foreach (var c in h.Cells)
            {
                if (c == null || c.Y != bestF - 1 || !Solid(c)) continue;
                minX = Mathf.Min(minX, c.X); maxX = Mathf.Max(maxX, c.X); minZ = Mathf.Min(minZ, c.Z); maxZ = Mathf.Max(maxZ, c.Z);
                if (h.Find(c.X, bestF, c.Z) == null) free.Add(new Vector2Int(c.X, c.Z));
            }
            Vector2 mid = new Vector2((minX + maxX) * 0.5f, (minZ + maxZ) * 0.5f);
            free.Sort((a, b) => ((Vector2)a - mid).sqrMagnitude.CompareTo(((Vector2)b - mid).sqrMagnitude));
            Vector2Int s0 = free[0], d0 = s0, r0 = s0;
            float best = float.MinValue;
            foreach (var f in free)                                       // доставка — в 2–3 клетках от складов
            {
                float dd = ((Vector2)(f - s0)).magnitude;
                float score = dd >= 2f && dd <= 3.5f ? 10f - Mathf.Abs(dd - 2.5f) : dd < 2f ? dd : 4f - dd * 0.1f;
                if (score > best) { best = score; d0 = f; }
            }
            best = float.MinValue;
            foreach (var f in free)                                       // бытовка — в стороне от обоих, но не на самом краю
            {
                if (f == s0 || f == d0) continue;
                float score = Mathf.Min(((Vector2)(f - s0)).magnitude, ((Vector2)(f - d0)).magnitude) - ((Vector2)f - mid).magnitude * 0.3f;
                if (score > best) { best = score; r0 = f; }
            }
            r.Ok = true; r.Floor = bestF; r.Free = free.Count;
            r.SiteCell = s0; r.DelivCell = d0; r.RestCell = r0;
            r.Site = World(h, s0, bestF); r.Deliv = World(h, d0, bestF); r.Rest = World(h, r0, bestF);
            return r;
        }

        /// <summary>Клетка — готовая опора с плитой (на ней можно стоять).</summary>
        private static bool Solid(CityModuleHouse.Cell c) =>
            CityModuleHouse.HasSlab(c.Kind) && (c.GhostParts & Structural) == 0;

        private static Vector3 World(CityModuleHouse h, Vector2Int cell, int floor) =>
            SnapDown(h.transform.TransformPoint(h.LocalPos(cell.x, floor, cell.y)) + Vector3.up * 0.05f);

        /// <summary>Опустить точку на поверхность под ней (крыша), не дальше 6 м.</summary>
        public static Vector3 SnapDown(Vector3 p)
        {
            Physics.SyncTransforms();
            return Physics.Raycast(p + Vector3.up * 1.5f, Vector3.down, out RaycastHit hit, 7.5f, ~0, QueryTriggerInteraction.Ignore) ? hit.point : p;
        }

        /// <summary>v133: клетка сетки под точкой мира (x, z) — по осям дома.</summary>
        private static Vector2Int CellAt(CityModuleHouse h, Vector3 world)
        {
            Vector3 l = h.transform.InverseTransformPoint(world);
            float P = Mathf.Max(0.01f, h.Pitch);
            return new Vector2Int(Mathf.RoundToInt(l.x / P), Mathf.RoundToInt(l.z / P));
        }

        /// <summary>v133: открытая крыша: под точкой готовая плита этажа floor − 1, а на этаже floor клетки нет (ни комнаты, ни каркаса над головой).</summary>
        public static bool OpenRoof(CityModuleHouse h, int floor, Vector3 world)
        {
            if (h == null) return false;
            Vector2Int c = CellAt(h, world);
            return OpenCell(h, floor, c.x, c.y);
        }

        private static bool OpenCell(CityModuleHouse h, int floor, int x, int z)
        {
            var below = h.Find(x, floor - 1, z);
            return below != null && Solid(below) && h.Find(x, floor, z) == null;
        }

        /// <summary>v133: точка на открытой крыше, ближайшая к near (лучше — клетка, у которой и соседи открыты: не у края дыры).</summary>
        public static bool NearestOpenRoof(CityModuleHouse h, int floor, Vector3 near, out Vector3 at)
        {
            at = near;
            if (h == null) return false;
            h.Reindex();
            float best = float.MaxValue; bool found = false;
            foreach (var c in h.Cells)
            {
                if (c == null || c.Y != floor - 1 || !OpenCell(h, floor, c.X, c.Z)) continue;
                Vector3 w = World(h, new Vector2Int(c.X, c.Z), floor);
                Vector3 d = w - near; d.y = 0f;
                float score = d.magnitude;
                int open = 0;
                if (OpenCell(h, floor, c.X + 1, c.Z)) open++;
                if (OpenCell(h, floor, c.X - 1, c.Z)) open++;
                if (OpenCell(h, floor, c.X, c.Z + 1)) open++;
                if (OpenCell(h, floor, c.X, c.Z - 1)) open++;
                score += (4 - open) * h.Pitch * 0.6f;                         // у края дыры / под стеной соседней комнаты — хуже
                if (score < best) { best = score; at = w; found = true; }
            }
            return found;
        }

        /// <summary>Место кота по кругу у бытовки.</summary>
        public static Vector3 CatSpot(Vector3 center, int i, int n)
        {
            float a = (n > 0 ? i / (float)n : 0f) * Mathf.PI * 2f;
            // v132: не проваливаться в дыру в крыше (клетка без плиты) — только на высоте точки сбора
            foreach (float r in new[] { 1.6f, 1.0f, 0.5f })
            {
                Vector3 p = SnapDown(center + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r);
                if (p.y > center.y - 0.5f && p.y < center.y + 0.8f) return p;
            }
            return center;
        }

        /// <summary>Поставить группу складов в точку и разложить штабели в ряд.</summary>
        public static void Layout(Transform root, Vector3 at, float spacing)
        {
            if (root == null) return;
            root.position = at;
            var stocks = new List<Transform>();
            foreach (Transform ch in root) if (ch.GetComponent<CCMaterialStock>() != null) stocks.Add(ch);
            for (int i = 0; i < stocks.Count; i++)
            {
                stocks[i].localPosition = new Vector3((i - (stocks.Count - 1) * 0.5f) * spacing, 0f, 0f);
                stocks[i].position = SnapDown(stocks[i].position);
            }
        }
    }
}
