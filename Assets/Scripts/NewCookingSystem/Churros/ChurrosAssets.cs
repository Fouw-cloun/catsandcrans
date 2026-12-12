using UnityEngine;

namespace CatCooks.Food
{
    public sealed class ChurrosAssets : ScriptableObject
    {
        public ProductDef Dough;
        public ProductDef LumpyDough;
        public ProductDef Churro;
        public ChurroPieceLook PiecePrefab;
        public Mesh[] Shapes;
        public Material Raw;
        public Material Golden;
        public Material Burnt;
        public const int ShapeCount = 4;

        private static ChurrosAssets _assets;
        private static bool _loaded;

        internal static ChurrosAssets Get
        {
            get
            {
                if (!_loaded)
                {
                    _loaded = true;
                    _assets = Resources.Load<ChurrosAssets>("Churros/ChurrosAssets");
                }
                return _assets;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache() { _loaded = false; _assets = null; }

        internal static bool IsDough(ushort id)
        {
            ChurrosAssets a = Get;
            return id != 0 && a != null && (a.Dough?.Id == id || a.LumpyDough?.Id == id);
        }

        internal Mesh MeshFor(byte shape) => Shapes != null && shape < Shapes.Length ? Shapes[shape] : null;
        internal Material Paint(FoodState state) => state == FoodState.Burnt ? Burnt : state == FoodState.Fried ? Golden : Raw;
        internal static float LengthScale(byte length) => Mathf.Lerp(.70f, 1.08f, length / 255f);
    }
}
