using UnityEngine;

namespace CatCooks.Food
{
    // v88: четыре вида, но «замес» — только отображение содержимого, без нового ProductDef.
    internal enum PotatoStage { None, Crushed, Mixing, Lumpy, Smooth }

    internal struct PotatoSurface
    {
        internal PotatoStage Stage;
        internal float Work, Butter, Cream, Salt;
        internal int ButterCount; // v89: новая порция различима даже после долива сливок.

        internal bool Same(PotatoSurface b) =>
            Stage == b.Stage && Work == b.Work && Butter == b.Butter && Cream == b.Cream && Salt == b.Salt && ButterCount == b.ButterCount;

        internal static PotatoSurface Single(ProductDef def, FoodState state)
        {
            if (def == null || FoodStateInfo.IsSpoiled(state)) return default;
            switch (def.Title)
            {
                case "Картофель" when state == FoodState.Puree: return new PotatoSurface { Stage = PotatoStage.Crushed };
                case CookRecipeBook.Puree.Lumpy: return new PotatoSurface { Stage = PotatoStage.Lumpy };
                case CookRecipeBook.Puree.Title: return new PotatoSurface { Stage = PotatoStage.Smooth };
                default: return default;
            }
        }

        internal static bool FromContents(Cookware pot, FoodDatabase db, ProductDef[] ignored,
                                          out PotatoSurface view, out float portions)
        {
            view = default;
            portions = 0;
            int mash = 0, boiled = 0, lumpy = 0, smooth = 0, butter = 0, cream = 0, salt = 0;
            for (int i = 0; i < pot.ViewCount; i++)
            {
                BagView row = pot.GetView(i);
                if (row.Count <= 0) continue;
                ProductDef def = db.Get(row.Product);
                if (def == null || FoodStateInfo.IsSpoiled(row.State) ||
                    (ignored != null && System.Array.IndexOf(ignored, def) >= 0)) return false;
                switch (def.Title)
                {
                    case "Картофель" when row.State == FoodState.Puree: mash += row.Count; break;
                    case "Картофель" when row.State == FoodState.Boiled || row.State == FoodState.Overcooked: boiled += row.Count; break;
                    case CookRecipeBook.Puree.Lumpy: lumpy += row.Count; break;
                    case CookRecipeBook.Puree.Title: smooth += row.Count; break;
                    case "Сливочное масло": butter += row.Count; break;
                    case "Сливки": cream += row.Count; break;
                    case "Соль": salt += row.Count; break;
                    default: return false;
                }
                portions += row.Count;
            }
            int phase = pot.PotatoVisualPhase;
            bool firstStep = phase >= 1 && phase <= 17;
            if (lumpy > 0 || smooth > 0)
            {
                if (portions != lumpy + smooth) return false;
                view.Stage = lumpy > 0 ? PotatoStage.Lumpy : PotatoStage.Smooth;
                float progress = phase >= 18 ? Mathf.Clamp01((phase - 18) / 16f) : 0f;
                view.Work = (smooth + lumpy * progress) / portions;
                return true;
            }
            if (mash + boiled <= 0 || (boiled > 0 && !firstStep)) return false;
            view.Stage = butter + cream + salt > 0 || firstStep ? PotatoStage.Mixing : PotatoStage.Crushed;
            view.Work = firstStep ? (phase - 1) / 16f : 0f;
            view.ButterCount = butter;
            view.Butter = butter / portions;
            view.Cream = cream / portions;
            view.Salt = salt / portions;
            // Масса оседает по мере работы; конечный объём задаёт сам рецепт (с округлением).
            if (firstStep) portions = Mathf.Lerp(portions, Mathf.Max(1f, Mathf.Round(portions * CookRecipeBook.Puree.Yield)), view.Work);
            return true;
        }
    }
}
