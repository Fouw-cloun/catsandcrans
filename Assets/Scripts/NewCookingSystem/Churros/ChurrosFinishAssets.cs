using UnityEngine;

namespace CatCooks.Food
{
    public sealed class ChurrosFinishAssets : ScriptableObject
    {
        public const string SugarTitle = "Сахар с корицей";
        public const string DipTitle = "Густой шоколад";
        public const string LumpyTitle = "Густой шоколад с комками";
        public const string DessertTitle = "Чуррос с шоколадом";

        public ProductDef Sugar, Cinnamon, CinnamonSugar, ChocolateMass, Milk, Starch, Dip, LumpyDip;
        public Material SugarCrust, DipMaterial, LumpyMaterial;
        public Mesh DipMesh;

        private static ChurrosFinishAssets _instance;
        private static bool _loaded;

        internal static ChurrosFinishAssets Get
        {
            get
            {
                if (!_loaded)
                {
                    _loaded = true;
                    _instance = Resources.Load<ChurrosFinishAssets>("Churros/ChurrosFinishAssets");
                    if (_instance != null && !_instance.Configured) _instance = null;
                }
                return _instance;
            }
        }

        private bool Configured => Sugar != null && Cinnamon != null && CinnamonSugar != null &&
            ChocolateMass != null && Milk != null && Starch != null && Dip != null && LumpyDip != null &&
            SugarCrust != null && DipMaterial != null && LumpyMaterial != null && DipMesh != null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache() { _loaded = false; _instance = null; }

        internal bool OwnsDip(ushort id) => id != 0 && (Dip?.Id == id || LumpyDip?.Id == id);
        internal bool IsCondiment(ushort id) => id != 0 && (CinnamonSugar?.Id == id || OwnsDip(id));
    }
}
