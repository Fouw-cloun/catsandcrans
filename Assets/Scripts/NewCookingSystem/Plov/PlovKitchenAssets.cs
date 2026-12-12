using System;
using UnityEngine;

namespace CatCooks.Food
{
    public sealed class PlovKitchenAssets : ScriptableObject
    {
        public const string Dish = "Плов в казане";
        public const int PlatePortions = 4;
        public ProductDef Rice, CleanRice, Water, DirtyWater, Fat, Oil, Butter, Beef, BeefStrips, Onion, Carrot, Garlic, Zira, Barberry, Salt, Plov;
        private static PlovKitchenAssets _instance;
        private static bool _loaded;

        internal static PlovKitchenAssets Get
        {
            get
            {
                if (!_loaded)
                {
                    _loaded = true;
                    _instance = Resources.Load<PlovKitchenAssets>("Plov/PlovKitchenAssets");
                    if (_instance != null && !_instance.Configured) _instance = null;
                }
                return _instance;
            }
        }

        private bool Configured => Rice != null && CleanRice != null && Water != null && DirtyWater != null &&
            Fat != null && Oil != null && Beef != null && Onion != null && Carrot != null &&
            Garlic != null && Zira != null && Barberry != null && Salt != null && Plov != null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache()
        {
            _loaded = false;
            _instance = null;
        }

        internal bool IsIngredientPiece(ushort id) =>
            id == Beef.Id || BeefStrips != null && id == BeefStrips.Id ||
            id == Onion.Id || id == Carrot.Id || id == Fat.Id || id == Garlic.Id || id == Barberry.Id;

        internal bool IsOnion(ProductDef product)
        {
            if (product == null) return false;
            string title = product.Title?.Trim();
            return product.Id == Onion.Id ||
                string.Equals(title, "Лук репчатый", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(title, "Лук красный", StringComparison.OrdinalIgnoreCase);
        }

        internal int OnionIn(Cookware vessel)
        {
            FoodDatabase db = FoodDatabase.Instance;
            if (db == null) return Count(vessel, Onion);
            bool Matches(ushort id) => id == Onion.Id || IsOnion(db.Get(id));
            int count = 0;
            if (vessel.IsServerInitialized)
            {
                foreach (BagEntry entry in vessel.Bag.Entries)
                    if (Matches(entry.Product)) count += entry.Count;
                return count;
            }
            for (int i = 0; i < vessel.ViewCount; i++)
            {
                BagView view = vessel.GetView(i);
                if (Matches(view.Product)) count += view.Count;
            }
            return count;
        }

        internal static int Count(Cookware vessel, ProductDef product) =>
            vessel != null && product != null ? vessel.CountOf(product.Id) : 0;

        internal static bool IsPlate(Cookware vessel) =>
            vessel != null && vessel.Def != null && vessel.GetComponent<PlovPot>() == null &&
            vessel.Def.Capacity >= PlatePortions &&
            (vessel.Def.Title ?? "").IndexOf("тарел", System.StringComparison.OrdinalIgnoreCase) >= 0;

        internal static int OnPlate(Cookware vessel)
        {
            PlovKitchenAssets a = Get;
            return a != null && IsPlate(vessel) ? Count(vessel, a.Plov) : 0;
        }

        internal static int Stars(Cookware vessel)
        {
            if (OnPlate(vessel) < PlatePortions) return 0;
            ushort dish = Get.Plov.Id;
            int quality = 0, portions = 0;
            for (int i = 0; i < vessel.ViewCount; i++)
            {
                BagView view = vessel.GetView(i);
                if (view.Product != dish) continue;
                quality += view.Cook * view.Count;
                portions += view.Count;
            }
            return portions > 0 ? Mathf.Clamp(Mathf.RoundToInt(quality * (5f / 255f) / portions), 1, 5) : 0;
        }
    }

    public static class PlovWorkArea
    {
        public static Vector3 Point(Cookware vessel, Vector2 p, float depth)
        {
            if (vessel.TryGetComponent(out CookwareCavity cavity))
            {
                Vector2 radius = cavity.HalfAt(depth);
                return cavity.PointAt(depth, p.x * radius.x, p.y * radius.y);
            }
            Bounds b = vessel.InsideVolume != null ? vessel.InsideVolume.bounds : new Bounds(vessel.MouthPoint, Vector3.one);
            return new Vector3(b.center.x + p.x * b.extents.x, Mathf.Lerp(b.min.y, b.max.y, depth),
                b.center.z + p.y * b.extents.z);
        }

        internal static Vector2 Coordinates(Cookware vessel, Vector3 world, float limit = .88f)
        {
            Vector3 center = Point(vessel, Vector2.zero, .46f);
            Vector3 x = Point(vessel, Vector2.right, .46f) - center;
            Vector3 y = Point(vessel, Vector2.up, .46f) - center;
            Vector3 offset = world - center;
            return Vector2.ClampMagnitude(new Vector2(Vector3.Dot(offset, x) / Mathf.Max(.001f, x.sqrMagnitude),
                Vector3.Dot(offset, y) / Mathf.Max(.001f, y.sqrMagnitude)), limit);
        }
    }
}
