#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using FishNet.Object;
using UnityEditor;
using UnityEngine;
using DS = CatCooks.Food.CatCooksDessertSetup;
using KR = CatCooks.Food.CookRecipeBook.Kroshka;

namespace CatCooks.Food
{
    /// <summary>
    /// КРОШКА-КАРТОШКА → 4. Надрез сверху: компонент Kroshka Potato на префабы целой картошки.
    ///
    /// Ищет префабы с Food Sliceable и Food Piece «Картофель» (папка базовых префабов, NewCookingSystem, Supply),
    /// добавляет Kroshka Potato (если нет), обновляет сетевые префабы FishNet. Сырую картошку пила режет как раньше —
    /// кружками; ПЕЧЁНУЮ — надрезает сверху (шкала глубины, зелёная зона 50–80 %, глубже — насквозь).
    /// Картошка, которая уже лежит в сцене, — старая: проверять на новой доставке (Home).
    /// </summary>
    public static class CatCooksKroshkaNotch
    {
        private static readonly string[] Dirs = { "Assets/Scripts/NewCookingSystem", "Assets/CatCooks/Supply" };

        [MenuItem("CatCooks/Блюда/Основные/Крошка-картошка/4. Надрез сверху: печёную картошку пила надрезает (шкала глубины)", priority = 363)]
        public static void Make()
        {
            var log = new StringBuilder("КРОШКА-КАРТОШКА → 4. Надрез сверху\n");
            const string title = "Крошка-картошка — надрез";
            ProductDef potato = DS.Find(KR.Potato);
            if (potato == null) { log.AppendLine($"✖ нет «{KR.Potato}» в базе"); DS.Done(title, log); return; }

            log.AppendLine("\nПРЕФАБЫ ЦЕЛОЙ КАРТОШКИ:");
            int found = 0, added = 0;
            var seen = new HashSet<string>();
            foreach (string g in AssetDatabase.FindAssets("t:Prefab", Dirs))
            {
                string path = AssetDatabase.GUIDToAssetPath(g);
                if (!seen.Add(path)) continue;
                GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (asset == null || asset.GetComponent<FoodSliceable>() == null || asset.GetComponent<NetworkObject>() == null) continue;
                FoodPiece fp = asset.GetComponent<FoodPiece>();
                if (fp == null) continue;
                SerializedProperty pr = new SerializedObject(fp).FindProperty("_product");
                if (pr == null || pr.objectReferenceValue != potato) continue;
                found++;
                if (asset.GetComponent<KroshkaPotato>() != null) { log.AppendLine($"  ✔ {path} — надрез уже есть"); continue; }
                GameObject root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    root.AddComponent<KroshkaPotato>();
                    PrefabUtility.SaveAsPrefabAsset(root, path, out bool ok);
                    if (ok) { added++; log.AppendLine($"  ＋ {path} — Kroshka Potato (надрез)"); }
                    else log.AppendLine($"  ✖ {path} — не сохранился");
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }
            }
            if (found == 0) log.AppendLine("  ✖ не нашёл префаб целой картошки (Food Sliceable + Food Piece «Картофель») — пришли, где лежит Kartoshka.prefab");

            log.AppendLine("\nСЕТЬ:");
            CatCooksShashlikMeat.RefreshNetworkPrefabs(log);

            log.AppendLine("\nКАК ПРОВЕРИТЬ (хост, НОВАЯ доставка — Home):");
            log.AppendLine("  1. Запечь картошку в гнезде под пенофолом до зелёной шкалы, открыть гнездо.");
            log.AppendLine("  2. Взять ножовку, навести на картошку — шкала надреза. Пилить штрихами:");
            log.AppendLine($"     каждый штрих +{KR.NotchStep * 100f:0}% глубины; {KR.CutMin * 100f:0}–{KR.CutMax * 100f:0}% — «надрезана» (зелёное, отпусти); глубже — насквозь, «{KR.Broken}».");
            log.AppendLine("  3. Сырую картошку пила режет как раньше — кружками.");
            log.AppendLine($"\nГотово {added} из {found}. СОХРАНИ ПРОЕКТ.");
            DS.Done(title, log);
        }
    }
}
#endif
