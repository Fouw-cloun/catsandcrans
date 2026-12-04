using FishNet.Object;
using UnityEngine;

namespace CatCooks.Food.Supply
{
    /// <summary>
    /// v154: СВОЙ ЯЩИК ПРОДУКТА. Вешается на корень префаба продукта (например, длинный кусок свиной шеи):
    /// доставка кладёт такие предметы ТОЛЬКО в этот ящик (сколько влезет, дальше — ещё такой же ящик),
    /// а не на площадку и не в общие ящики S/M/L. Общие ящики этот ящик не используют.
    ///
    /// Живёт на префабе, а не в каталоге — поэтому «Доставка → 3» (каталог из папки) его не стирает.
    /// Ставит меню CatCooks → Шашлык → 3 (ящик «МЯСО — шея» под размер куска).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SupplyOwnCrate : MonoBehaviour
    {
        [Tooltip("Префаб ящика (Supply Crate) — только под этот продукт")]
        public NetworkObject Crate;
        [Tooltip("Знак на ящике (тип)")]
        public SupplyCategory Category = SupplyCategory.Meat;

        /// <summary>Свой ящик у префаба продукта: вид ящика и знак. false — нет (обычные ящики).</summary>
        public static bool Of(NetworkObject prefab, out SupplyCatalog.CrateKind kind, out SupplyCategory category)
        {
            kind = default;
            category = SupplyCategory.Meat;
            if (prefab == null) return false;
            SupplyOwnCrate own = prefab.GetComponent<SupplyOwnCrate>();
            if (own == null || own.Crate == null) return false;
            SupplyCrate c = own.Crate.GetComponent<SupplyCrate>();
            if (c == null) return false;
            kind = new SupplyCatalog.CrateKind { Prefab = own.Crate, Inner = c.InnerSize, Outer = c.Outer };
            category = own.Category;
            return true;
        }

        /// <summary>Внутренний размер ящика для проверки «влезет ли»: свой ящик — его размер, иначе fallback.</summary>
        public static Vector3 InnerOr(NetworkObject prefab, Vector3 fallback)
        {
            return Of(prefab, out SupplyCatalog.CrateKind k, out _) ? k.Inner : fallback;
        }
    }
}
