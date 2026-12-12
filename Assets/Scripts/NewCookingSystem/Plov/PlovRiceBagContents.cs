using CatCooks.Food.Tools;
using UnityEngine;

namespace CatCooks.Food
{
    [RequireComponent(typeof(BulkSack))]
    public sealed class PlovRiceBagContents : MonoBehaviour
    {
        [SerializeField] private GameObject _grains;
        private BulkSack _sack;

        private void Awake() => _sack = GetComponent<BulkSack>();

        private void LateUpdate()
        {
            if (_grains == null) return;
            bool visible = _sack.PeekScoop(out _, out _);
            if (_grains.activeSelf != visible) _grains.SetActive(visible);
        }
    }
}
