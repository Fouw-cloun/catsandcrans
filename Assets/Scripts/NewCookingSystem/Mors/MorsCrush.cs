using System.Collections.Generic;
using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// v55. ДАВИТЬ КЛЮКВУ. Горсти клюквы лежат в таре ягодами (CookwareKeepWhole.IsWholeBerry) —
    /// каждый прыжок кота в рюмке (CookwareStomp) или отбойник (JackhammerGrinder) давит из ближайшей горсти порции:
    /// горсть сплющивается (BerryHandfulLook), а в таре прибывает «Клюква давленая». Сервер.
    /// </summary>
    public static class MorsCrush
    {
        /// <summary>Отбойником: порций в секунду (12 порций ≈ 6 с).</summary>
        public const float JackhammerRate = 2f;

        private static ProductDef _crushed;
        private static readonly Dictionary<Cookware, float> _acc = new Dictionary<Cookware, float>();

        public static ProductDef Crushed
        {
            get
            {
                if (_crushed != null) return _crushed;
                FoodDatabase db = FoodDatabase.Instance;
                if (db == null) return null;
                for (int id = 1; id < 4096; id++)
                {
                    ProductDef d = db.Get((ushort)id);
                    if (d != null && d.Title == CookRecipeBook.Mors.Crushed) { _crushed = d; break; }
                }
                return _crushed;
            }
        }

        /// <summary>Есть ли в таре целые ягоды (горсти).</summary>
        public static bool HasBerries(Cookware cw)
        {
            if (cw == null) return false;
            foreach (FoodPiece p in cw.Loose)
                if (p != null && !p.IsConsumed && !p.IsHeld && CookwareKeepWhole.IsWholeBerry(p)) return true;
            return false;
        }

        /// <summary>Ближайшая к точке горсть в таре (по горизонтали).</summary>
        public static FoodPiece Nearest(Cookware cw, Vector3 at)
        {
            FoodPiece best = null;
            float bd = float.MaxValue;
            if (cw == null) return null;
            foreach (FoodPiece p in cw.Loose)
            {
                if (p == null || p.IsConsumed || p.IsHeld || !CookwareKeepWhole.IsWholeBerry(p)) continue;
                Vector3 d = p.transform.position - at; d.y *= 0.3f;
                float dd = d.sqrMagnitude;
                if (dd < bd) { bd = dd; best = p; }
            }
            return best;
        }

        /// <summary>Раздавить из горсти portions порций: в таре прибывает «Клюква давленая». Пустая горсть исчезает. Сколько раздавили.</summary>
        public static int ServerCrushPiece(Cookware cw, FoodPiece p, int portions)
        {
            ProductDef crushed = Crushed;
            if (cw == null || p == null || crushed == null || portions <= 0 || p.IsConsumed) return 0;
            int count = Mathf.Max(1, p.Count);
            int k = Mathf.Min(portions, count);
            if (k >= count)
            {
                cw.ServerDropLoose(p);
                if (!p.ServerTryConsume()) return 0;
                if (p.NetworkObject != null && p.NetworkObject.IsSpawned) p.NetworkObject.Despawn();
            }
            else p.ServerSetCount(count - k);
            cw.ServerAddContent(crushed.Id, crushed.StartState, k, 0, false);
            cw.ServerAgitate(0.6f);
            return k;
        }

        /// <summary>Отбойником в таре: давит ягоды по JackhammerRate. true — ягоды были (отбойник занят ими).</summary>
        public static bool ServerCrushIn(Cookware cw, float seconds, Vector3 tip)
        {
            if (!HasBerries(cw)) { _acc.Remove(cw); return false; }
            _acc.TryGetValue(cw, out float a);
            a += seconds * JackhammerRate;
            while (a >= 1f)
            {
                FoodPiece p = Nearest(cw, tip);
                if (p == null) break;
                Vector3 at = p.transform.position;
                if (ServerCrushPiece(cw, p, 1) <= 0) break;
                a -= 1f;
                CookwareStomp st = cw.GetComponent<CookwareStomp>();
                if (st != null) st.ServerSplash(at, 1, 0);
            }
            _acc[cw] = a;
            return true;
        }
    }
}
