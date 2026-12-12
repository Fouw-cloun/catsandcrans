using UnityEngine;

namespace CatCooks.Food
{
    public sealed class FriesAssets : ScriptableObject
    {
        public ProductDef Product;
        public FriesServingPortion Serving;
        public Mesh LotMesh;
        public Material Raw, Pale, Gold, Burnt;

        private Mesh _floatingStick;

        internal Mesh FloatingStick
        {
            get
            {
                if (_floatingStick != null) return _floatingStick;
                // The existing pile mesh is six disconnected copies of the four-ring potato mesh.
                const int verticesPerStick = 32;
                if (LotMesh == null || !LotMesh.isReadable || LotMesh.vertexCount < verticesPerStick) return null;
                var points = new Vector3[verticesPerStick];
                Vector3[] source = LotMesh.vertices;
                System.Array.Copy(source, points, points.Length);
                var triangles = new System.Collections.Generic.List<int>();
                int[] indices = LotMesh.GetTriangles(0);
                for (int i = 0; i < indices.Length; i += 3)
                {
                    if (indices[i] >= points.Length || indices[i + 1] >= points.Length || indices[i + 2] >= points.Length) continue;
                    triangles.Add(indices[i]);
                    triangles.Add(indices[i + 1]);
                    triangles.Add(indices[i + 2]);
                }
                if (triangles.Count == 0) return null;
                var local = new Bounds(points[0], Vector3.zero);
                foreach (Vector3 point in points) local.Encapsulate(point);
                for (int i = 0; i < points.Length; i++) points[i] -= local.center;
                _floatingStick = new Mesh { name = "Брусок фри в масле", hideFlags = HideFlags.DontSave };
                _floatingStick.vertices = points;
                _floatingStick.SetTriangles(triangles, 0);
                _floatingStick.RecalculateBounds();
                _floatingStick.RecalculateNormals();
                return _floatingStick;
            }
        }

        private void OnDisable()
        {
            if (_floatingStick == null) return;
            if (Application.isPlaying) Destroy(_floatingStick);
            else DestroyImmediate(_floatingStick);
            _floatingStick = null;
        }

        private static bool _loaded;
        private static FriesAssets _assets;
        internal static FriesAssets Get
        {
            get
            {
                if (!_loaded)
                {
                    _loaded = true;
                    _assets = Resources.Load<FriesAssets>("Cod/FriesAssets");
                }
                return _assets;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache()
        {
            _loaded = false;
            _assets = null;
        }
    }
}
