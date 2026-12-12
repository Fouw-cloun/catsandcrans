using FishNet.Object;
using UnityEngine;

namespace CatCooks.Food
{
    public sealed class CodAssets : ScriptableObject
    {
        public ProductDef WholeProduct, FilletProduct, Batter, ToughBatter, Flour, Water, Salt, Oil, Sauce;
        public CodWhole WholePrefab, FramePrefab;
        public CodFillet FilletPrefab;
        public Material BatterSurface;
        public Material[] FilletLooks;
        public bool ServingEnabled;

        private static CodAssets _instance;
        private static bool _loaded;
        private static Material _vegetableOilSurface;
        private static bool _loadedOilSurface;
        private static readonly RaycastHit[] Hits = new RaycastHit[48];
        public static CodAssets Get
        {
            get
            {
                if (!_loaded) { _loaded = true; _instance = Resources.Load<CodAssets>("Cod/CodAssets"); }
                return _instance;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache()
        {
            _instance = null;
            _loaded = false;
            _vegetableOilSurface = null;
            _loadedOilSurface = false;
        }

        internal static Material VegetableOilSurface
        {
            get
            {
                if (!_loadedOilSurface)
                {
                    _loadedOilSurface = true;
                    _vegetableOilSurface = Resources.Load<Material>("Cod/M_SunflowerOil");
                }
                return _vegetableOilSurface;
            }
        }

        internal static bool IsVegetableOil(ProductDef product)
        {
            if (product == null) return false;
            return product == Get?.Oil || System.String.Equals(product.Title, "Масло подсолнечное", System.StringComparison.OrdinalIgnoreCase) ||
                System.String.Equals(product.Title, "Подсолнечное масло", System.StringComparison.OrdinalIgnoreCase) ||
                System.String.Equals(product.Title, "Масло растительное", System.StringComparison.OrdinalIgnoreCase) ||
                System.String.Equals(product.Title, "Растительное масло", System.StringComparison.OrdinalIgnoreCase);
        }

        internal static bool Aim(UseContext ctx, Transform ignore, float reach, out RaycastHit hit)
        {
            hit = default;
            if (ctx.Hand == null || (ctx.Origin - ctx.Hand.transform.position).sqrMagnitude > 16f) return false;
            return Aim(new Ray(ctx.Origin, ctx.Direction), ignore, reach, out hit);
        }

        internal static bool Aim(Ray ray, Transform ignore, float reach, out RaycastHit hit)
        {
            hit = default;
            if (ray.direction.sqrMagnitude < .99f) return false;
            int count = Physics.RaycastNonAlloc(ray, Hits, reach, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                RaycastHit candidate = Hits[i];
                if (candidate.collider == null || candidate.distance >= reach || candidate.transform.IsChildOf(ignore) ||
                    candidate.collider.GetComponentInParent<PlayerInteractor>() != null) continue;
                hit = candidate;
                reach = candidate.distance;
            }
            return hit.collider != null;
        }

        internal static int Count(Cookware vessel, ProductDef product) =>
            vessel != null && product != null ? vessel.CountOf(product.Id) : 0;

        internal static Vector3 Surface(Cookware vessel, CookwareLiquidVisual surface, Vector3 at, float fallbackInset)
        {
            at.y = surface != null && surface.TryGetSurfaceY(at, out float y) ? y : vessel.MouthPoint.y - fallbackInset;
            return at;
        }
    }
}
