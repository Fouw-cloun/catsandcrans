using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CatCooks.Food
{
    internal static class CookingHealthCheck
    {
        private static readonly string[] Prefabs =
        {
            "Assets/CatCooks/Supply/Products/SupplyBucket.prefab",
            "Assets/Scripts/NewCookingSystem/BakeTray.prefab",
            "Assets/VehicleWorkshop/Generated/ConcreteTruck_Workshop.prefab",
            "Assets/VehicleWorkshop/Generated/DumpTruck_Workshop_Clean.prefab",
            "Assets/VehicleWorkshop/Generated/MiniExcavator_Workshop.prefab"
        };

        [MenuItem("CatCooks/Диагностика/Проверить кухню и посуду")]
        public static void Check()
        {
            var scene = SceneManager.GetSceneByPath("Assets/Scenes/02_Game.unity");
            if (!scene.isLoaded)
            {
                Debug.LogError("[Кухня] Открой 02_Game и запусти проверку снова.");
                return;
            }
            int failures = 0, count = 0, pots = 0, rinsers = 0, docks = 0;
            void Fail(string message, Object context)
            {
                failures++;
                Debug.LogError("[Кухня] " + message, context);
            }
            void Inspect(GameObject root, bool prefab)
            {
                Cookware[] items = root.GetComponentsInChildren<Cookware>(true);
                if (prefab && items.Length == 0) Fail(root.name + " — нет Cookware", root);
                foreach (Cookware c in items)
                {
                    if (!prefab) count++;
                    if (c.GetComponents<Cookware>().Length != 1) Fail(c.name + " — повтор Cookware", c);
                    if (c.Def == null || c.Capacity <= 0) Fail(c.name + " — нет Def или вместимости", c);
                    if (c.InsideVolume == null || !c.InsideVolume.isTrigger)
                        Fail(c.name + " — проверь Inside Volume и Is Trigger", c);
                    if (c.GetComponents<CookwareSpill>().Length > 1) Fail(c.name + " — двойной слив", c);
                    if (c.GetComponent<CookwareSpill>() != null && c.GetComponentInChildren<CookwareLiquidVisual>(true) == null)
                        Fail(c.name + " — для слива нет CookwareLiquidVisual", c);
                    if (c.TryGetComponent(out PlovPot pot))
                    {
                        if (c.gameObject.activeInHierarchy && pot.enabled) pots++;
                        if (c.Def == null || c.Def.name != "Cookware_PlovKazan" ||
                            c.GetComponent<CookwareHeat>() == null || c.GetComponent<PotLidSocket>() == null)
                            Fail(c.name + " — проверь казан, крышку и нагрев", c);
                    }
                    if (c.TryGetComponent(out PlovRiceRinser rinse) && rinse.isActiveAndEnabled &&
                        c.TryGetComponent(out RyumkaGate gate) && gate.isActiveAndEnabled) rinsers++;
                }
                if (!prefab) docks += root.GetComponentsInChildren<CookwareDock>(false).Length;
            }

            foreach (GameObject root in scene.GetRootGameObjects()) Inspect(root, false);
            foreach (string path in Prefabs)
            {
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null) Fail("Не найден " + path, null);
                else Inspect(prefab, true);
            }
            if (pots == 0 || rinsers == 0 || docks == 0) Fail("Нет активного казана, рюмки с затвором или подставки", null);
            var results = new HashSet<string>();
            foreach (CookRecipeDef recipe in Resources.LoadAll<CookRecipeDef>("CookRecipes"))
            {
                if (recipe.Driver != CookDriver.Book) continue;
                if (recipe.Result == null || recipe.Steps == null || recipe.Steps.Count == 0)
                    Fail(recipe.name + " — нет результата или шагов", recipe);
                else results.Add(recipe.name);
            }
            if (!results.Contains("Recipe_BaklavaFilo") || !results.Contains("Recipe_PomegranateSherbet"))
                Fail("Проверь рецепты фило и гранатового шербета в Resources/CookRecipes", null);
            Debug.Log($"[Кухня] Посуда {count}, активные казаны {pots}, промывка {rinsers}, подставки {docks}, " +
                      $"префабы {Prefabs.Length}, рецепты из ресурсов {results.Count}, ошибок {failures}.");
        }
    }
}
