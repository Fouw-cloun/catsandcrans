using System.Collections.Generic;
using CatCooks.Food.Supply;
using UnityEngine;

namespace CatCooks.Food
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(SupplyDelivery))]
    public sealed class CodDinnerDelivery : MonoBehaviour
    {
        [SerializeField] private bool _useForNormalDelivery = true;
        [SerializeField] private KeyCode _key = KeyCode.PageDown;
        [SerializeField] private SupplyPreset _hot, _dessert, _drink, _oil;
        private SupplyDelivery _delivery;

        private void Awake() => _delivery = GetComponent<SupplyDelivery>();

        internal bool UseForNormalDelivery => isActiveAndEnabled && _useForNormalDelivery;

        internal bool TrySetMenu()
        {
            if (_delivery == null || !_delivery.IsServerInitialized || !isActiveAndEnabled ||
                _hot == null || _hot.Lines == null || _hot.Lines.Count == 0) return false;

            _delivery.ServerSetMenu(_hot, _dessert, _drink, _delivery.CatsToFeed());
            return true;
        }

        internal int PortionsToDeliver(SupplyPreset preset, int cats)
        {
            if (preset != null && preset == _drink && preset.Title == SuissaAssets.Title)
                return Mathf.CeilToInt(Mathf.Max(1, cats) / (float)SuissaAssets.CupsPerLime) * SuissaAssets.CupsPerLime;
            // A whole fish always yields two fillets. Stock the flour for both.
            if (preset != null && preset == _dessert && preset.Title == ChurrosFinishAssets.DessertTitle)
            {
                int batch = Mathf.Max(1, preset.BaseServings);
                return Mathf.Max(batch, Mathf.CeilToInt(cats / (float)batch) * batch);
            }
            return preset != null && preset == _hot ? cats + cats % 2 : cats;
        }

        internal void AddPanOil(SupplyPreset activeHot, int cats, List<(SupplyPreset, int)> order)
        {
            if (activeHot == null || activeHot != _hot || _oil == null || _oil.Lines == null) return;
            SupplyPreset.Line line = _oil.Lines.Find(x => x != null && x.Amount > 0 && CodAssets.IsVegetableOil(x.Product));
            if (line == null) return;

            int minimum = 0;
            foreach (CodOilPan pan in FindObjectsByType<CodOilPan>(FindObjectsSortMode.None))
                if (pan.isActiveAndEnabled) minimum = Mathf.Max(minimum, pan.MinimumForDelivery);
            if (minimum == 0) minimum = CodOilPan.DefaultLargePanOilMinimum;

            int stock = CodOilPan.DeliveryBuckets(minimum, PortionsToDeliver(activeHot, cats)) * FoodUnits.Bucket;
            float portionsInBatch = line.Amount * SupplyPreset.PortionsPer(line.Unit);
            // Older scene presets represent five buckets per batch. Round up until they are refreshed.
            int batches = Mathf.CeilToInt(stock * (float)Mathf.Max(1, _oil.BaseServings) / portionsInBatch);
            order.Add((_oil, batches));
        }

        private void Update()
        {
            if (_delivery == null || !_delivery.IsServerInitialized || !_delivery.IsClientInitialized ||
                UiModal.AnyOpen || !SupplyDelivery.ReadKey(_key)) return;
            PlayerInteractor player = SupplyDelivery.LocalPlayer();
            if (player != null && TrySetMenu()) _delivery.ServerDeliverNear(player);
        }
    }
}
