using UnityEngine;

namespace CatCooks.Food
{
    public static class FriesRecipe
    {
        public const int PotatoesPerCat = 2;
        public const int BaseCats = 12;
        public const int SticksPerShovel = FoodMeasure.PotatoPortions;
        public const int SticksPerServing = PotatoesPerCat * SticksPerShovel;
        public static int SaltPerServing => FoodUnits.Dose;
        internal const float FryMin = 155f;
        internal const float IdealFrom = 175f;
        internal const float IdealTo = 190f;

        public const string Workflow = "Фри · 6 брусков с картофелины = 1 лопата · 2 лопаты на тарелку\n" +
            "Решётка → ведро → ЛКМ в масло → ЛКМ лопатой выловить → ПКМ в тару или на тарелку";

        internal static bool IsCookedProduct(ushort product) => FriesAssets.Get?.Product?.Id == product;

        internal static Cookware AimedVessel(Collider hit) => FishServingPlate.OnCollider(hit);
    }
}
