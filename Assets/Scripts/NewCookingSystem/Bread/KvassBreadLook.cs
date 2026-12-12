using System;
using UnityEngine;

namespace CatCooks.Food
{
    [RequireComponent(typeof(FoodPiece))]
    [DisallowMultipleComponent]
    public sealed class KvassBreadLook : MonoBehaviour
    {
        public const float CrumbInset = 0.79f;

        [Serializable]
        public struct Palette
        {
            public Material Crumb;
            public Material Crust;
        }

        [SerializeField] private MeshFilter _mesh;
        [SerializeField] private MeshRenderer _renderer;
        // 0 — ломоть: сначала мякиш, затем корка. У целого хлеба после
        // слотов исходной корки на срезе появляются мякиш и ободок.
        [SerializeField] private int _wholeCrustSlots;
        [SerializeField] private Palette _fresh, _toasted, _burnt;

        private FoodPiece _food;

        private void Awake() => _food = GetComponent<FoodPiece>();
        private void OnEnable() { if (_food != null) _food.StateChanged += OnStateChanged; }
        private void OnDisable() { if (_food != null) _food.StateChanged -= OnStateChanged; }
        private void Start() => Refresh();
        private void OnStateChanged(FoodState previous, FoodState current) => Apply(current);

        internal void Refresh()
        {
            if (_food != null) Apply(_food.State);
        }

        private void Apply(FoodState state)
        {
            if (_renderer == null || _mesh == null || _mesh.sharedMesh == null) return;
            Palette palette = state == FoodState.Burnt ? _burnt : state == FoodState.Dried ? _toasted : _fresh;
            var materials = new Material[_mesh.sharedMesh.subMeshCount];
            for (int i = 0; i < materials.Length; i++)
                materials[i] = i == _wholeCrustSlots ? palette.Crumb : palette.Crust;
            _renderer.sharedMaterials = materials;
        }

#if UNITY_EDITOR
        public void EditorSetup(MeshFilter mesh, MeshRenderer renderer, int wholeCrustSlots, Palette fresh, Palette toasted, Palette burnt)
        {
            _mesh = mesh;
            _renderer = renderer;
            _wholeCrustSlots = wholeCrustSlots;
            _fresh = fresh;
            _toasted = toasted;
            _burnt = burnt;
            Apply(FoodState.Baked);
        }
#endif
    }
}
