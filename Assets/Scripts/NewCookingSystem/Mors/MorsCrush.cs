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
            if (PomegranateFruit.NearestIn(cw, cw.MouthPoint) != null) return true;
            foreach (FoodPiece p in cw.Loose)
                if (IsBerry(p)) return true;
            return false;
        }

        private static bool IsBerry(FoodPiece piece) => piece != null && !piece.IsConsumed && !piece.IsHeld &&
            piece is not PomegranateFruit && CookwareKeepWhole.IsWholeBerry(piece);

        /// <summary>Ближайшая к точке горсть в таре (по горизонтали).</summary>
        public static FoodPiece Nearest(Cookware cw, Vector3 at)
        {
            if (cw == null) return null;
            PomegranateFruit fruit = PomegranateFruit.NearestIn(cw, at);
            FoodPiece best = fruit;
            float bd = fruit != null ? DistanceSq(fruit.PressCenter, at) : float.PositiveInfinity;
            foreach (FoodPiece p in cw.Loose)
            {
                if (!IsBerry(p)) continue;
                float dd = DistanceSq(p.transform.position, at);
                if (dd < bd) { bd = dd; best = p; }
            }
            return best;
        }

        private static float DistanceSq(Vector3 piece, Vector3 at)
        {
            Vector3 delta = piece - at;
            delta.y *= .3f;
            return delta.sqrMagnitude;
        }

        /// <summary>Раздавить из горсти portions порций: в таре прибывает «Клюква давленая». Пустая горсть исчезает. Сколько раздавили.</summary>
        public static int ServerCrushPiece(Cookware cw, FoodPiece p, int portions)
        {
            if (p is PomegranateFruit fruit)
            {
                if (cw == null) return 0;
                return cw.TryGetComponent(out SherbetPress press) ? press.ServerCrush(fruit, portions) : fruit.ServerPressInto(cw, portions);
            }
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
        public static bool ServerCrushIn(Cookware cw, float seconds, Vector3 tip) => ServerCrushIn(cw, seconds, tip, null);

        internal static bool ServerCrushIn(Cookware cw, float seconds, Vector3 tip, PomegranateFruit aimed)
        {
            if (cw == null || !cw.IsServerInitialized) return false;
            FoodPiece p = aimed != null && aimed.IsInVessel(cw) ? aimed : Nearest(cw, tip);
            if (p == null) { _acc.Remove(cw); return false; }
            _acc.TryGetValue(cw, out float a);
            a += seconds * JackhammerRate;
            while (a >= 1f)
            {
                if (p == null) { a = 0f; break; }
                Vector3 at = p is PomegranateFruit fruit ? fruit.PressCenter : p.transform.position;
                if (ServerCrushPiece(cw, p, 1) <= 0) { a = 0f; break; }
                a -= 1f;
                CookwareStomp st = cw.GetComponent<CookwareStomp>();
                if (st != null) st.ServerSplash(at, 1, 0);
                if (a >= 1f) p = aimed != null && aimed.IsInVessel(cw) ? aimed : Nearest(cw, tip);
            }
            _acc[cw] = a;
            return true;
        }
    }
}
