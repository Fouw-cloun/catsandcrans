using System.Collections.Generic;
using UnityEngine;

namespace CatCooks.Food
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(FoodHeap))]
    public sealed class SherbetPomaceHeapLook : MonoBehaviour
    {
        private FoodHeap _heap;
        private FoodHeapRenderer _generic;
        private Transform _shells;
        private readonly List<Renderer> _hidden = new();
        private int _drawnCount;
        private bool _restoredRenderer;
        private bool _usingShells;

        private void Awake()
        {
            _heap = GetComponent<FoodHeap>();
            _generic = GetComponentInChildren<FoodHeapRenderer>(true);
        }

        private void LateUpdate()
        {
            SherbetAssets art = SherbetAssets.Get;
            if (!_heap.IsClientInitialized || Application.isBatchMode || art == null || art.Pomace == null ||
                art.Pomace.Id != _heap.ProductId || _heap.Count <= 0 ||
                art.PomaceMesh == null || art.PomaceMaterial == null)
            {
                Restore();
                return;
            }

            if (!_usingShells || _drawnCount != _heap.Count)
            {
                if (!_usingShells && _generic != null)
                {
                    _restoredRenderer = _generic.enabled;
                    _generic.enabled = false;
                }
                HideDefaultMesh();
                _usingShells = true;
                _drawnCount = _heap.Count;
            }
            if (_shells == null)
            {
                var obj = new GameObject("Корки граната");
                _shells = obj.transform;
                _shells.SetParent(transform, false);
                obj.layer = gameObject.layer;
                obj.AddComponent<MeshFilter>().sharedMesh = art.PomaceMesh;
                obj.AddComponent<MeshRenderer>().sharedMaterial = art.PomaceMaterial;
            }
            _shells.gameObject.SetActive(true);
            float width = Mathf.Clamp(.78f + .29f * Mathf.Sqrt(_drawnCount), 1f, 2.45f);
            Vector3 scale = transform.lossyScale;
            _shells.localScale = new Vector3(width / Mathf.Max(.002f, Mathf.Abs(scale.x)),
                Mathf.Sqrt(width) / Mathf.Max(.002f, Mathf.Abs(scale.y)), width / Mathf.Max(.002f, Mathf.Abs(scale.z)));
            _shells.localPosition = _generic != null ? transform.InverseTransformPoint(_generic.transform.position) : Vector3.zero;
        }

        private void HideDefaultMesh()
        {
            if (_generic == null) return;
            foreach (Renderer renderer in _generic.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer.forceRenderingOff || (_shells != null && renderer.transform.IsChildOf(_shells))) continue;
                renderer.forceRenderingOff = true;
                _hidden.Add(renderer);
            }
        }

        private void Restore()
        {
            if (!_usingShells) return;
            if (_shells != null) _shells.gameObject.SetActive(false);
            foreach (Renderer renderer in _hidden)
                if (renderer != null) renderer.forceRenderingOff = false;
            _hidden.Clear();
            if (_generic != null) _generic.enabled = _restoredRenderer;
            _usingShells = false;
            _drawnCount = 0;
        }

        private void OnDisable() => Restore();
    }
}
