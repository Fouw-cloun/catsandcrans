using UnityEngine;

namespace CatCooks.Food
{
    internal sealed class PattySampleMesh : MonoBehaviour
    {
        internal Mesh Mesh;
        private void OnDestroy() { if (Mesh != null) Destroy(Mesh); }
    }
}
