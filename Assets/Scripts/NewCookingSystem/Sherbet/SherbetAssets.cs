using System;
using UnityEngine;

namespace CatCooks.Food
{
    public sealed class SherbetAssets : ScriptableObject
    {
        public const string FruitTitle = "Гранат";
        public const string JuiceTitle = "Сок гранатовый";
        public const string PomaceTitle = "Жмых гранатовый";
        public const string DrinkTitle = "Гранатовый шербет";
        public const int FruitHits = 3;
        public const int JuicePerFruit = 3;

        public ProductDef Fruit, Juice, Pomace, Drink, Honey, GroundCinnamon, DrinkSpices;
        public Material JuiceSurface, DrinkSurface, HoneySurface, PomaceMaterial;
        public Mesh PomaceMesh;

        private static SherbetAssets _instance;
        private static bool _loaded;

        public static SherbetAssets Get
        {
            get
            {
                if (!_loaded)
                {
                    _loaded = true;
                    _instance = Resources.Load<SherbetAssets>("Sherbet/SherbetAssets");
                }
                return _instance;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache()
        {
            _instance = null;
            _loaded = false;
        }

        internal Material SurfaceFor(Cookware vessel, out Color tint, out bool fruit)
        {
            tint = Color.clear;
            fruit = false;
            int juice = 0, drink = 0, honey = 0;
            for (int i = 0; i < vessel.ViewCount; i++)
            {
                BagView view = vessel.GetView(i);
                if (view.Count <= 0 || view.State == FoodState.Frozen || FoodStateInfo.IsSpoiled(view.State)) continue;
                if (Drink != null && view.Product == Drink.Id) drink += view.Count;
                else if (Juice != null && view.Product == Juice.Id) juice += view.Count;
                else if (Honey != null && view.Product == Honey.Id) honey += view.Count;
            }
            if (drink > 0 || juice > 0)
            {
                fruit = true;
                tint = drink > 0 ? new Color(.69f,.10f,.20f) : new Color(.54f,.055f,.14f);
                return (drink > 0 ? DrinkSurface : JuiceSurface) ?? JuiceSurface ?? DrinkSurface;
            }
            if (honey > 0 && honey == vessel.TotalCount)
            {
                tint = new Color(.86f,.49f,.12f);
                return HoneySurface;
            }
            return null;
        }

        internal bool BindCinnamon(ContentBag bag, FoodDatabase db)
        {
            if (Juice == null || DrinkSpices == null || bag.CountOf(Juice.Id, FoodState.None) <= 0) return false;
            bool changed = false;
            for (int i = 0; i < bag.Entries.Count; i++)
            {
                BagEntry entry = bag.Entries[i];
                if (entry.Count <= 0 || entry.Product == DrinkSpices.Id || entry.State == FoodState.Frozen ||
                    FoodStateInfo.IsSpoiled(entry.State)) continue;
                bool ground = GroundCinnamon != null && entry.Product == GroundCinnamon.Id;
                if (!ground)
                {
                    if (entry.State != FoodState.Dust && entry.State != FoodState.Scooped &&
                        entry.State != FoodState.PileDry && entry.State != FoodState.Dissolved) continue;
                    string name = db?.Get(entry.Product)?.Title?.Trim().ToLowerInvariant().Replace('ё', 'е');
                    ground = !string.IsNullOrEmpty(name) && name.Contains("кориц") && !name.Contains("сахар") &&
                        (name.Contains("молот") || name.Contains("порош") || name.Contains("пыл") ||
                         name.Contains("терт") || name.Contains("дроб") || name.Contains("измельч"));
                }
                if (!ground) continue;
                entry.Product = DrinkSpices.Id;
                bag.Entries[i] = entry;
                changed = true;
            }
            return changed;
        }

        internal static bool IsIce(ProductDef product)
        {
            string name = product?.Title?.Trim().ToLowerInvariant().Replace('ё', 'е');
            return name == "лед" || name?.StartsWith("лед ", StringComparison.Ordinal) == true ||
                name?.EndsWith(" лед", StringComparison.Ordinal) == true ||
                name?.EndsWith(" льда", StringComparison.Ordinal) == true;
        }
    }
}
