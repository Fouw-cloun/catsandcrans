using CatCooks.Food.Tools;
using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// v29.5: ТАРА НЕ «ГЛОТАЕТ» КУСКИ МЯСА. Кинул кусок туши в бочку-корыто — он лежит куском, как на полу
    /// (а не превращается в россыпь кубиков содержимого). Потом его мелют мульчером экскаватора прямо в таре.
    /// Жидкое, сыпучее, фарш — как обычно уходят в содержимое.
    /// Вешается на тару (рядом с Cookware). Сам Cookware спрашивает его при каждом «положить».
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CookwareKeepWhole : MonoBehaviour
    {
        [Tooltip("Целыми лежат куски, которые можно смолоть в фарш (мясо). Выкл — правило ниже")]
        [SerializeField] private bool _meatForMince = true;
        [Tooltip("Ещё целыми: продукты, в названии которых есть эти слова (кость, сало…)")]
        [SerializeField] private string[] _alsoWords = { "кост", "сало", "туш" };

        [Tooltip("v29.7: целые овощи (лук, картофель, морковь, свёкла…) — лежат штуками, пока не нарезаны / не протёрты")]
        [SerializeField] private bool _wholeVeg = true;

        private static readonly string[] VegWords = { "лук", "картоф", "морков", "свёкл", "свекл", "чеснок", "капуст", "помидор", "яблок" };

        public bool Keeps(FoodPiece item)
        {
            if (item == null || item.Def == null) return false;
            if (_meatForMince && ShredderStation.MinceOf(item, out _, out _, out _)) return true;
            string t = item.Def.Title != null ? item.Def.Title.ToLowerInvariant() : "";
            if (_alsoWords != null) foreach (string w in _alsoWords) if (!string.IsNullOrEmpty(w) && t.Contains(w)) return true;
            if (_wholeVeg && IsWholeVeg(item)) return true;
            if (IsWholeBread(item)) return true;
            return false;
        }

        /// <summary>v55: горсть клюквы (ещё не давленая) — лежит ягодами в любой таре, пока не раздавят.</summary>
        public static bool IsWholeBerry(FoodPiece item)
        {
            if (item == null || item.Def == null || item.Def.Title == null) return false;
            if (item.Def.Title.Trim().ToLowerInvariant() != "клюква") return false;
            FoodState s = item.State;
            return s == FoodState.Raw || s == FoodState.Dirty || s == FoodState.Washed;
        }

        /// <summary>v30: мякиш целым батоном (ещё не размок в молоке) — лежит штукой, впитывает молоко из тары.</summary>
        public static bool IsWholeCrumb(FoodPiece item)
        {
            if (item == null || item.Def == null || item.Def.Title == null) return false;
            return item.Def.Title.Trim().ToLowerInvariant() == "мякиш" && item.State != FoodState.PileSwollen;
        }

        /// <summary>v30: мякиш, напитавшийся молоком (осел кучкой) — лежит штукой, пока тару не мешают.</summary>
        public static bool IsSwollenCrumb(FoodPiece item)
        {
            if (item == null || item.Def == null || item.Def.Title == null) return false;
            return item.Def.Title.Trim().ToLowerInvariant() == "мякиш" && item.State == FoodState.PileSwollen;
        }

        private static readonly string[] BreadWords = { "буханк", "батон", "багет", "хлеб" };

        /// <summary>v29.9: батон С КОРКОЙ лежит целым (корку снимают миксером экскаватора / шлифмашинкой).
        /// Без корки он становится «Мякиш» — и тара его глотает в содержимое (для хлебной массы).</summary>
        public static bool IsWholeBread(FoodPiece item)
        {
            if (item == null || item.Def == null || item.Def.Title == null) return false;
            if (item.State == FoodState.Peeled) return false;
            string t = item.Def.Title.ToLowerInvariant();
            if (t.Contains("мякиш") || t.Contains("масс") || t.Contains("сухар")) return false;
            foreach (string w in BreadWords) if (t.Contains(w)) return true;
            return false;
        }

        /// <summary>Целый овощ: по названию, и ещё не нарезан / не протёрт (грязный, мытый, чищеный).</summary>
        public static bool IsWholeVeg(FoodPiece item)
        {
            if (item == null || item.Def == null || item.Def.Title == null) return false;
            FoodState s = item.State;
            string t = item.Def.Title.ToLowerInvariant();
            // v50: варёная картошка целиком — тоже штукой (не «камнями» в куче)
            if (t.StartsWith("картоф") && (s == FoodState.Boiled || s == FoodState.Overcooked) && FoodMeasure.IsWholePotato(item)) return true;
            if (s != FoodState.Raw && s != FoodState.Dirty && s != FoodState.Washed && s != FoodState.Peeled) return false;
            foreach (string w in VegWords) if (t.Contains(w)) return true;
            return false;
        }

        /// <summary>v29.7: правило БОЛЬШОЙ тары без своего компонента (бочка, банка, ковш): мясо куском и целые овощи — штуками.</summary>
        public static bool DefaultKeeps(FoodPiece item) =>
            item != null && (IsWholeVeg(item) || IsWholeBread(item) || ShredderStation.MinceOf(item, out _, out _, out _));
    }
}
