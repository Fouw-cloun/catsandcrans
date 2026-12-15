#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// v87. КАРТИНКИ ДЛЯ ОБЛАЧКОВ — список для художника/нейросети и временные заготовки.
    /// Меню «Облачка → 1»: собирает из книги рецептов все продукты (по блюдам: котлеты, пюре, морс, Аляска, прочее)
    /// и все действия; кладёт в Assets/RecipeIcons_ToDraw/ список СПИСОК.txt и временные картинки того же имени.
    /// Готовая картинка кладётся в Assets/Resources/RecipeIcons/Продукты/&lt;Название&gt;.png или …/Действия/&lt;Действие&gt;.png —
    /// облачко подхватит её само (подпись под картинкой тогда пропадёт).
    /// </summary>
    public static class CatCooksBubbleIconsSetup
    {
        private const string ToDraw = "Assets/RecipeIcons_ToDraw";
        private const string Final = "Assets/Resources/RecipeIcons";

        [MenuItem("CatCooks/Игра/Облачка/1. Список картинок + временные заготовки", priority = 400)]
        public static void Export()
        {
            var groups = new SortedDictionary<string, SortedSet<string>>();
            var products = new Dictionary<string, ProductDef>();
            void Add(string dish, ProductDef p)
            {
                if (p == null || string.IsNullOrEmpty(p.Title)) return;
                if (!groups.TryGetValue(dish, out var set)) { set = new SortedSet<string>(); groups[dish] = set; }
                set.Add(p.Title);
                products[p.Title] = p;
            }
            foreach (CookRecipeDef r in CookRecipeBook.Recipes)
            {
                if (r == null || r.IsMistake) continue;
                string dish = DishOf(r.Title + " " + (r.Result != null ? r.Result.Title : ""));
                Add(dish, r.Base); Add(dish, r.BaseAlt); Add(dish, r.Result);
                foreach (CookRecipeDef.Ingredient ing in r.Ingredients)
                {
                    if (CookRecipeBook.IsHidden(ing)) continue;                     // детали с чертежа в облачке не показываются
                    Add(dish, ing.Product); Add(dish, ing.Alt);
                }
            }

            Directory.CreateDirectory(ToDraw + "/Продукты");
            Directory.CreateDirectory(ToDraw + "/Действия");
            Directory.CreateDirectory(Final + "/Продукты");
            Directory.CreateDirectory(Final + "/Действия");

            var sb = new StringBuilder();
            sb.AppendLine("КАРТИНКИ ДЛЯ ОБЛАЧКОВ-ПОДСКАЗОК (CatCooks, v87)");
            sb.AppendLine("Формат: PNG 256×256 (или 512), прозрачный фон, предмет по центру с отступом ~10 %, толстый мягкий контур, без текста.");
            sb.AppendLine("Стиль: минималистичный мультяшный значок, 2–4 цвета, читается с 5 метров.");
            sb.AppendLine($"Готовое класть: {Final}/Продукты/<имя>.png и {Final}/Действия/<имя>.png — имя файла как в списке.");
            sb.AppendLine("Временные заготовки с теми же именами лежат рядом с этим списком.\n");
            string[] order = { "Котлеты", "Пюре", "Морс", "Аляска", "Прочее" };
            int n = 0;
            foreach (string dish in order)
            {
                if (!groups.TryGetValue(dish, out var set) || set.Count == 0) continue;
                sb.AppendLine($"── {dish.ToUpperInvariant()} ──");
                foreach (string t in set)
                {
                    bool done = File.Exists($"{Final}/Продукты/{t}.png");
                    sb.AppendLine($"  [{(done ? "готово" : "  нет ")}] Продукты/{t}.png");
                    if (!done) WritePng($"{ToDraw}/Продукты/{t}.png", BubbleIconArt.Product(products[t], out _));
                    n++;
                }
                sb.AppendLine();
            }
            sb.AppendLine("── ДЕЙСТВИЯ (что сделать с тарой) ──");
            foreach (string a in BubbleIconArt.Actions)
            {
                bool done = File.Exists($"{Final}/Действия/{a}.png");
                sb.AppendLine($"  [{(done ? "готово" : "  нет ")}] Действия/{a}.png   — {Hint(a)}");
                if (!done) WritePng($"{ToDraw}/Действия/{a}.png", BubbleIconArt.Action(a, out _));
                n++;
            }
            File.WriteAllText($"{ToDraw}/СПИСОК.txt", sb.ToString(), Encoding.UTF8);
            AssetDatabase.Refresh();
            Debug.Log("[Облачка]\n" + sb);
            EditorUtility.DisplayDialog("Картинки для облачков", $"Список ({n} картинок) и временные заготовки: {ToDraw}\nГотовые класть в {Final}/Продукты и /Действия.", "Ок");
            EditorUtility.RevealInFinder($"{ToDraw}/СПИСОК.txt");
        }

        private static string DishOf(string t)
        {
            t = t.ToLowerInvariant();
            if (t.Contains("котлет") || t.Contains("фарш") || t.Contains("мякиш")) return "Котлеты";
            if (t.Contains("пюре") || t.Contains("картоф")) return "Пюре";
            if (t.Contains("морс") || t.Contains("клюкв") || t.Contains("отвар") || t.Contains("жмых") || t.Contains("сок")) return "Морс";
            if (t.Contains("меренг") || t.Contains("бисквит") || t.Contains("яичн") || t.Contains("морожен") || t.Contains("какао") || t.Contains("аляск"))
                return "Аляска";
            return "Прочее";
        }

        private static string Hint(string a)
        {
            switch (a)
            {
                case "Взбить": return "венчик / миксер";
                case "Перемешать": return "лопатка, круговая стрелка";
                case "Измельчить": return "отбойный молоток";
                case "Топтать": return "кошачья лапа";
                case "Нагреть": return "язык пламени";
                case "Обжарить": return "пламя + зёрна";
                case "Растопить": return "пламя + капля";
                case "Жарить": return "сковорода на огне";
                case "Заморозить": return "снежинка / баллон азота";
                case "Подождать": return "часы";
                case "Отбить": return "кувалда";
                case "Снять с огня": return "перечёркнутое пламя";
                case "Мешать на огне": return "лопатка над пламенем";
                case "Помыть": return "капля воды с пузырями";
                default: return "";
            }
        }

        private static void WritePng(string path, Texture2D t)
        {
            if (t == null) return;
            try { File.WriteAllBytes(path, t.EncodeToPNG()); }
            catch (System.Exception e) { Debug.LogWarning($"[Облачка] не записал {path}: {e.Message}"); }
        }
    }
}
#endif
