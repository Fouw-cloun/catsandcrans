using UnityEngine;

namespace CatCooks.Food
{
    public sealed class SuissaAssets : ScriptableObject
    {
        public const string Title = "Лимонада суиса";
        public const string BitterTitle = "Горькая лимонада суиса";
        public const string StaleTitle = "Лимонада суиса постояла";
        public const int CupPortions = 4;
        public const int CupsPerLime = 3;
        public ProductDef Lime, Half, Sugar, Water, Milk, Ice, Drink, Bitter, Stale;
        private static SuissaAssets _instance;
        private static bool _loaded;
        private static Material _surface;
        private static bool _lookLoaded;

        internal static SuissaAssets Get
        {
            get
            {
                if (!_loaded)
                {
                    _loaded = true;
                    _instance = Resources.Load<SuissaAssets>("Suissa/SuissaAssets");
                    if (_instance != null && !_instance.Configured) _instance = null;
                }
                return _instance;
            }
        }

        private bool Configured => Lime != null && Half != null && Sugar != null && Water != null && Milk != null &&
            Ice != null && Drink != null && Bitter != null && Stale != null;

        internal static Material Surface
        {
            get
            {
                if (!_lookLoaded)
                {
                    _lookLoaded = true;
                    Shader shader = Resources.Load<Shader>("Suissa/SuissaSurface");
                    if (shader != null && shader.isSupported)
                        _surface = new Material(shader) { name = "Лимонада суиса", hideFlags = HideFlags.HideAndDontSave };
                }
                return _surface;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache()
        {
            _loaded = false;
            _instance = null;
            if (_surface != null) Destroy(_surface);
            _surface = null;
            _lookLoaded = false;
        }

        internal bool IsDrink(ushort id) => id == Drink.Id || id == Bitter.Id || id == Stale.Id;
        internal int In(Cookware vessel) => vessel.CountOf(Drink.Id) + vessel.CountOf(Bitter.Id) + vessel.CountOf(Stale.Id);
        public static bool IsCup(Cookware vessel) => vessel != null && vessel.Def != null &&
            vessel.Def.Capacity >= CupPortions && vessel.Def.Capacity <= FoodUnits.Bucket &&
            ((vessel.Def.Title ?? "").IndexOf("кружк", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
             (vessel.Def.Title ?? "").IndexOf("стакан", System.StringComparison.OrdinalIgnoreCase) >= 0);

        internal static bool NeedsIceOrDrink(Cookware vessel)
        {
            SuissaAssets a = Get;
            if (a == null || !IsCup(vessel)) return false;
            int drink = a.In(vessel), ice = vessel.CountOf(a.Ice.Id);
            return (drink > 0 || ice > 0) && (drink < CupPortions || ice == 0 || vessel.TotalCount != drink + ice);
        }

        internal static int Rating(Cookware vessel)
        {
            SuissaAssets a = Get;
            if (a == null || !IsCup(vessel)) return 0;
            int drink = a.In(vessel), ice = vessel.CountOf(a.Ice.Id);
            if (drink < CupPortions || ice == 0 || vessel.TotalCount != drink + ice) return 0;
            if (vessel.CountOf(a.Bitter.Id) > 0) return 2;
            if (vessel.CountOf(a.Stale.Id) > 0) return 3;
            return 5;
        }

        internal static string ServingHint(Cookware vessel)
        {
            SuissaAssets a = Get;
            if (a == null) return null;
            int drink = a.In(vessel), ice = vessel.CountOf(a.Ice.Id);
            if (!IsCup(vessel))
            {
                if (drink > 0) return $"{Title} · {drink} порц.\nЛКМ мастерком · набери лимонад. В стакан долей до {CupPortions} порций и добавь лёд.";
                if (ice > 0 && ice == vessel.TotalCount) return $"Дроблёный лёд · {ice} порц.\nЛКМ мастерком · набери лёд для барабана или стаканов.";
                return null;
            }
            if (drink + ice == 0) return null;
            string stages = $"{Title} · {drink}/{CupPortions} порц. · лёд {ice}\n";
            if (vessel.TotalCount != drink + ice) return stages + "Нужен чистый стакан.";
            if (drink < CupPortions) return stages + "ПКМ мастерком · долей лимонад.";
            if (ice == 0) return stages + "ПКМ мастерком со льдом · охлади.";
            return stages + $"Готово · {Rating(vessel)}★ · подай коту.";
        }
    }
}
