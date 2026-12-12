using UnityEngine;

namespace CatCooks.Food
{
    public sealed class TatinAssets : ScriptableObject
    {
        public ProductDef Apple, Flour, Butter, Water, Salt, Dough, Scrap, Portion, Slop, Caramel, BurntCaramel;
        public GameObject[] Slices;
        public TatinDough DoughPrefab;
        public TatinTart TartPrefab;
        public TatinPortion PortionPrefab;
        public Material Pastry, AppleFan;
        public bool RollingEnabled;

        private static TatinAssets _instance;
        private static bool _loaded;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache()
        {
            _instance = null;
            _loaded = false;
        }

        public static TatinAssets Get
        {
            get
            {
                if (!_loaded)
                {
                    _loaded = true;
                    _instance = Resources.Load<TatinAssets>("Tatin/TatinAssets");
                }
                return _instance;
            }
        }
    }
}
