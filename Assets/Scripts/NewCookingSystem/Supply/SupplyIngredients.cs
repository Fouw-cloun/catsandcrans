namespace CatCooks.Food.Supply
{
    internal static class SupplyIngredients
    {
        // The vibrator takes two portions for each step, milk -> cream -> butter.
        private const int MilkPerCream = 2;
        private const int CreamPerButter = 2;

        internal static bool IsTapWater(ProductDef product) => HasTitle(product, "Вода");
        internal static bool IsMilk(ProductDef product) => HasTitle(product, "Молоко");
        internal static bool IsButter(ProductDef product) =>
            HasTitle(product, "Сливочное масло") || HasTitle(product, "Масло сливочное");

        internal static int MilkPerPortion(ProductDef product)
        {
            if (IsButter(product) || CodAssets.IsVegetableOil(product)) return MilkPerCream * CreamPerButter;
            return HasTitle(product, "Сливки") ? MilkPerCream : 0;
        }

        internal static ProductDef FindMilk(FoodDatabase db, SupplyCatalog catalog)
        {
            ProductDef milk = catalog?.Entries?.Find(row => row != null && IsMilk(row.Product))?.Product;
            if (milk != null) return milk;
            if (db == null) db = CookRecipeBook.Db();
            milk = db != null ? MacaronTitles.Find(db, "Молоко") : null;
            return IsMilk(milk) ? milk : null;
        }

        private static bool HasTitle(ProductDef product, string title) =>
            product != null && string.Equals(product.Title?.Trim(), title, System.StringComparison.OrdinalIgnoreCase);
    }
}
