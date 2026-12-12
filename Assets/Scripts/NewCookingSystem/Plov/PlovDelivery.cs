using CatCooks.Food.Supply;
using UnityEngine;

namespace CatCooks.Food
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(SupplyDelivery))]
    public sealed class PlovDelivery : MonoBehaviour
    {
        [SerializeField] private SupplyPreset _preset;
        [SerializeField] private SupplyPreset _dessert, _drink;
        [Tooltip("Набор «Казан» при старте и по Home. Отдельный вызов по Page Up.")]
        [SerializeField] private bool _useForNormalDelivery = true;
        [SerializeField] private KeyCode _key = KeyCode.PageUp;

        internal bool UseForNormalDelivery => isActiveAndEnabled && _useForNormalDelivery;
        internal KeyCode TestKey => isActiveAndEnabled ? _key : KeyCode.None;

        internal bool TrySetMenu(SupplyDelivery delivery)
        {
            if (!isActiveAndEnabled || !HasCourse(_preset, SupplyCourse.Hot)) return false;

            int cats = _preset.ScaleTestByPlayers ? delivery.CatsToFeed() : _preset.Portions;
            SupplyPreset dessert = HasCourse(_dessert, SupplyCourse.Dessert) ? _dessert : null;
            SupplyPreset drink = HasCourse(_drink, SupplyCourse.Drink) ? _drink : null;
            delivery.ServerSetMenu(_preset, dessert, drink, cats);
            return true;
        }

        private static bool HasCourse(SupplyPreset preset, SupplyCourse course) =>
            preset != null && preset.Course == course && preset.Lines != null &&
            preset.Lines.Exists(line => line != null && line.Product != null && line.Amount > 0);
    }
}
