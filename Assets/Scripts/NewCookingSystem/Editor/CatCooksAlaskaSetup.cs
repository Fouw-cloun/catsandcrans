#if UNITY_EDITOR
using System.Text;
using UnityEditor;
using UnityEngine;
using A = CatCooks.Food.CookRecipeBook.Alaska;
using DS = CatCooks.Food.CatCooksDessertSetup;

namespace CatCooks.Food
{
    /// <summary>
    /// v82. АЛЯСКА НА ГЛАЗ. Сохранённые рецепты-ассеты Аляски (меню Десерты → 1, Шоколад → 1, Срез 10) были в мастерках
    /// на фиксированную партию. Это меню переписывает их по соотношениям (CookRecipeBook.Alaska): сыплешь сколько хочешь,
    /// главное — пропорция. Новые рецепты («Бисквитное тесто (всё сразу)») книга добавляет сама.
    /// </summary>
    public static class CatCooksAlaskaSetup
    {
        [MenuItem("CatCooks/Архив/Аляска/0. Аляска на глаз — переписать рецепты по соотношениям", priority = 99)]
        public static void Rewrite()
        {
            var log = new StringBuilder();
            ProductDef egg = DS.Find("Яйцо"), yolk = DS.Find("Яичный желток"), white = DS.Find("Яичный белок"), sugar = DS.Find("Сахар");
            ProductDef flour = DS.Find("Мука пшеничная"), foam = DS.Find("Яичная масса"), mass = DS.Find("Шоколадная масса");
            ProductDef paste = DS.Find("Шоколадная паста"), batter = DS.Find("Бисквитное тесто"), mer = DS.Find("Меренга");
            ProductDef cream = DS.Find("Сливки"), milk = DS.Find("Молоко"), ice = DS.Find("Мороженое"), iceMix = DS.Find("Смесь для мороженого");
            ProductDef roasted = DS.Find("Обжаренные какао-зёрна") ?? DS.Find("Обжаренные какао-зерна");
            ProductDef ground = DS.Find("Тёртое какао") ?? DS.Find("Тертое какао");
            ProductDef whiteI = white, vanilla = DS.Find("Ваниль");

            int done = 0, skipped = 0;
            foreach (string guid in AssetDatabase.FindAssets("t:CookRecipeDef"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                CookRecipeDef r = AssetDatabase.LoadAssetAtPath<CookRecipeDef>(path);
                if (r == null) continue;
                bool ok = true;
                switch (r.Title)
                {
                    case "Яичная масса":
                        if (egg != null && sugar != null && foam != null) CookRecipeBook.EggFoam(r, egg, sugar, foam); else ok = false; break;
                    case "Яичная масса из белков и желтков":
                        if (yolk != null && white != null && sugar != null && foam != null) CookRecipeBook.EggFoamSplit(r, yolk, white, sugar, foam); else ok = false; break;
                    case "Бисквитное тесто":
                        if (foam != null && (mass != null || paste != null) && flour != null && batter != null) CookRecipeBook.SpongeBatter(r, foam, mass, flour, batter, paste); else ok = false; break;
                    case "Бисквитное тесто (классика)":
                        if (foam != null && flour != null && batter != null) CookRecipeBook.SpongeBatterPlain(r, foam, flour, batter); else ok = false; break;
                    case A.BatterAllIn:
                        if (yolk != null && white != null && sugar != null && flour != null && batter != null && (ground != null || paste != null))
                            CookRecipeBook.SpongeBatterAllIn(r, yolk, white, sugar, flour, ground, paste, batter); else ok = false; break;
                    case "Меренга":
                        if (white != null && sugar != null && mer != null) CookRecipeBook.Meringue(r, white, sugar, mer); else ok = false; break;
                    case "Мороженое":
                        if (cream != null && sugar != null && (yolk != null || egg != null) && ice != null)
                            CookRecipeBook.IceCream(r, cream, sugar, yolk, egg, ice, iceMix, whiteI, milk, vanilla); else ok = false; break;
                    case "Мороженое на молоке":
                        if (milk != null && sugar != null && (yolk != null || egg != null) && ice != null)
                        { CookRecipeBook.IceCream(r, milk, sugar, yolk, egg, ice, iceMix, whiteI, milk, vanilla); r.Title = "Мороженое на молоке"; }
                        else ok = false; break;
                    case "Тёртое какао":
                        if (roasted != null && ground != null) CookRecipeBook.CocoaGround(r, roasted, ground); else ok = false; break;
                    default: continue;
                }
                if (ok) { EditorUtility.SetDirty(r); done++; log.AppendLine($"✔ «{r.Title}» — по соотношениям ({path})"); }
                else { skipped++; log.AppendLine($"⚠ «{r.Title}»: нет нужного продукта — не трогал ({path})"); }
            }
            AssetDatabase.SaveAssets();
            CookRecipeBook.Reload();
            log.AppendLine(done == 0 && skipped == 0 ? "Сохранённых рецептов Аляски нет — книга сама соберёт их по соотношениям." : $"\nПереписано: {done}.");
            log.AppendLine("\nНА ГЛАЗ (±30 %):");
            log.AppendLine($"  • Бисквит «всё сразу»: на яйцо — сахар {A.BatterSugarPerEgg:0.#}, мука {A.BatterFlourPerEgg:0.#}, какао {A.BatterCocoaPerEgg:0.#} → взбить → {A.BatterPerEgg:0.#} порц. теста на яйцо (опалубка ≈ {Mathf.CeilToInt(A.BatterPerTray / A.BatterPerEgg)} яиц)");
            log.AppendLine($"  • Меренга: белок 1 : сахар {A.MeringueSugarPerWhite:0.#} → {A.MeringuePerWhite:0.#} порц. на белок");
            log.AppendLine($"  • Мороженое: сливки 1 : сахар {A.IceSugarPerCream:0.#} : желток {A.IceYolkPerCream:0.#} → {A.IcePerCream:0.#} порц. на порцию сливок");
            log.AppendLine("  • Какао: обжаренные зёрна → смолоть 1:1");
            log.AppendLine("\nДЕТАЛИ С ЧЕРТЕЖА (в подсказке над тарой их нет, без них рецепт идёт, с ними — идеально):");
            log.AppendLine("  • Меренга — щепотка соли · Бисквит — щепотка соли · Мороженое — стручок ванили (если есть продукт «Ваниль»)");
            Debug.Log("[Аляска на глаз]\n" + log);
            EditorUtility.DisplayDialog("Аляска на глаз", log.ToString(), "Ок");
        }
    }
}
#endif
