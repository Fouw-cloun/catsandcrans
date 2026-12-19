using UnityEngine;

namespace CatCooks.Food
{
    internal sealed class PattySampleMesh : MonoBehaviour
    {
        internal Mesh Mesh;
        internal Material PreviewMaterial;
        private void OnDestroy()
        {
            if (Mesh != null) Destroy(Mesh);
            if (PreviewMaterial != null) Destroy(PreviewMaterial);
        }
    }
}
