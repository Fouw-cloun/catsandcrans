#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using CatCooks.Food.Supply;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CatCooks.Food
{
    public static class CatCooksChurrosStages
    {
        private const string Root = "Assets/CatCooks/Food/Churros";
        private const string Menu = "CatCooks/Чуррос/1. Заварное тесто в кастрюле";
        private const string SupplyRoot = "Assets/CatCooks/Supply";
        private const string PresetDir = SupplyRoot + "/Presets";
        internal const string PresetPath = PresetDir + "/Preset_Set2_Friture_ChurrosDough.asset";
        private const int TestBatches = 3;

        [MenuItem("CatCooks/Блюда/Чуррос/1б. Поставка для теста", false, 11)]
        private static void InstallDoughSupply()
        {
            try
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode)
                    throw new InvalidOperationException("Останови Play Mode.");
                var log = new StringBuilder("[Чуррос] Продукты для заварного теста");
                var selected = Selection.activeGameObject;
                Scene scene = selected != null && selected.scene.IsValid() ? selected.scene : SceneManager.GetActiveScene();
                SupplyPreset preset = ConfigureSupply(scene, Required("Вода"),
                    Required("Сливочное масло", "Масло сливочное"),
                    Required("Мука пшеничная", "Пшеничная мука", "Мука"), Required("Соль", "Соль морская"), log);
                AssetDatabase.SaveAssets();
                EditorGUIUtility.PingObject(preset);
                Debug.Log(log.ToString(), preset);
            }
            catch (Exception error)
            {
                Debug.LogError("[Чуррос] " + error.Message);
            }
        }

        [MenuItem("CatCooks/Блюда/Чуррос/1. Заварное тесто в кастрюле", false, 10)]
        private static void InstallDough()
        {
            try
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode)
                    throw new InvalidOperationException("Останови Play Mode.");
                Cookware pot = Selection.activeGameObject != null ?
                    Selection.activeGameObject.GetComponentInParent<Cookware>() : null;
                if (pot == null || pot.Def == null || !pot.gameObject.scene.IsValid() ||
                    pot.Def.Kind == CookwareKind.Flat || pot.GetComponent<CodOilPan>() != null ||
                    pot.GetComponent<CodBatterVat>() != null)
                    throw new InvalidOperationException("Выдели обычную кастрюлю с Cookware в Hierarchy.");
                if (pot.GetComponentInChildren<CookwareLiquidVisual>(true) == null)
                    throw new InvalidOperationException("У выбранной кастрюли нужен CookwareLiquidVisual.");
                var db = UnityEngine.Object.FindFirstObjectByType<FoodDatabase>(FindObjectsInactive.Include);
                if (db == null) throw new InvalidOperationException("Открой кухонную сцену с FoodDatabase.");

                ProductDef water = Required("Вода");
                ProductDef butter = Required("Сливочное масло", "Масло сливочное");
                ProductDef flour = Required("Мука пшеничная", "Пшеничная мука", "Мука");
                ProductDef salt = Required("Соль", "Соль морская");
                if (!AssetDatabase.IsValidFolder(Root)) AssetDatabase.CreateFolder("Assets/CatCooks/Food", "Churros");

                var log = new StringBuilder("[Чуррос] Этап 1 · заварное тесто");
                int id = CatCooksDessertSetup.MaxId() + 1;
                if (id > ushort.MaxValue - 1) throw new InvalidOperationException("Нет свободных Id продуктов.");
                ushort next = (ushort)id;
                FoodGroupDef group = CatCooksDessertSetup.Find("Песочное тесто")?.Group ?? flour.Group;
                string dir = CatCooksDessertSetup.ProductsDir();
                ProductDef dough = CatCooksDessertSetup.Ensure(ChurrosDoughPot.DoughTitle, group,
                    new Color(.94f, .72f, .39f), .32f, true, dir, ref next, log);
                ProductDef lumpy = CatCooksDessertSetup.Ensure(ChurrosDoughPot.LumpyTitle, group,
                    new Color(.78f, .58f, .31f), .32f, true, dir, ref next, log);
                if (dough == null || lumpy == null) throw new InvalidOperationException(log.ToString());

                Material golden = MakeMaterial("ChouxDough", new Color(1f, .94f, .79f),
                    new Color(.87f, .72f, .50f), false);
                Material rough = MakeMaterial("ChouxLumpy", new Color(.98f, .90f, .72f),
                    new Color(.80f, .64f, .43f), true);
                SetDoughLook(dough, golden);
                SetDoughLook(lumpy, rough);

                if (pot.GetComponent<CookwareHeat>() == null) Undo.AddComponent<CookwareHeat>(pot.gameObject);
                ChurrosDoughPot cooker = pot.GetComponent<ChurrosDoughPot>();
                if (cooker == null) cooker = Undo.AddComponent<ChurrosDoughPot>(pot.gameObject);
                Undo.RecordObject(cooker, "Подключить заварное тесто");
                var props = new SerializedObject(cooker);
                props.FindProperty("_water").objectReferenceValue = water;
                props.FindProperty("_butter").objectReferenceValue = butter;
                props.FindProperty("_flour").objectReferenceValue = flour;
                props.FindProperty("_salt").objectReferenceValue = salt;
                props.FindProperty("_dough").objectReferenceValue = dough;
                props.FindProperty("_lumpy").objectReferenceValue = lumpy;
                props.FindProperty("_doughMaterial").objectReferenceValue = golden;
                props.FindProperty("_lumpyMaterial").objectReferenceValue = rough;
                props.ApplyModifiedProperties();
                PrefabUtility.RecordPrefabInstancePropertyModifications(cooker);

                AssetDatabase.SaveAssets();
                db.CollectFromProject();
                EditorUtility.SetDirty(db);
                EditorSceneManager.MarkSceneDirty(db.gameObject.scene);
                EditorSceneManager.MarkSceneDirty(pot.gameObject.scene);
                CookRecipeBook.Reload();
                EditorGUIUtility.PingObject(cooker);

                ConfigureSupply(pot.gameObject.scene, water, butter, flour, salt, log);
                AssetDatabase.SaveAssets();
                int units = ChurrosDoughPot.StandardWater;
                Debug.Log($"{log}\n[{pot.name}] Проба: вода {units} порц., сливочное масло {ChurrosDoughPot.ButterFor(units)}, соль {FoodUnits.Dose}. " +
                    $"Прогрей основу до {ChurrosDoughPot.BaseTemperature:0} °C, всыпь {units} порц. муки за один приём " +
                    "и мешай на огне. Сохрани сцену.", pot);
            }
            catch (Exception error)
            {
                Debug.LogError("[Чуррос] " + error.Message);
            }
        }

        private static SupplyPreset ConfigureSupply(Scene scene, ProductDef water, ProductDef butter,
            ProductDef flour, ProductDef salt, StringBuilder log)
        {
            if (!AssetDatabase.IsValidFolder(SupplyRoot)) AssetDatabase.CreateFolder("Assets/CatCooks", "Supply");
            if (!AssetDatabase.IsValidFolder(PresetDir)) AssetDatabase.CreateFolder(SupplyRoot, "Presets");
            SupplyPreset preset = AssetDatabase.LoadAssetAtPath<SupplyPreset>(PresetPath);
            if (preset == null)
            {
                preset = ScriptableObject.CreateInstance<SupplyPreset>();
                AssetDatabase.CreateAsset(preset, PresetPath);
            }

            int waterPerBatch = ChurrosDoughPot.StandardWater;
            Undo.RecordObject(preset, "Обновить поставку для чуррос");
            preset.Title = ChurrosDoughPot.DoughTitle;
            preset.Course = SupplyCourse.Dessert;
            preset.InMenu = false;
            preset.BaseServings = waterPerBatch;
            preset.Portions = waterPerBatch * TestBatches;
            preset.ScaleTestByPlayers = false;
            preset.LimitedStock = true;
            preset.ReservePercent = 0;
            preset.Lines = new List<SupplyPreset.Line>
            {
                new() { Product = water, Amount = waterPerBatch, Unit = SupplyUnit.Portions,
                    Note = "Налить в открытую кастрюлю первым." },
                new() { Product = butter, Amount = ChurrosDoughPot.ButterFor(waterPerBatch), Unit = SupplyUnit.Portions,
                    Note = "Сливочное масло, половина от количества воды." },
                new() { Product = salt, Amount = FoodUnits.Dose, Unit = SupplyUnit.Portions,
                    Note = "Доза на замес. Добавить к воде и маслу перед нагревом." },
                new() { Product = flour, Amount = waterPerBatch, Unit = SupplyUnit.Portions,
                    Note = $"Столько же, сколько воды. Всыпать разом при {ChurrosDoughPot.BaseTemperature:0} °C." }
            };
            EditorUtility.SetDirty(preset);

            SupplyDelivery delivery = FindDelivery(scene);
            var cod = delivery != null ? delivery.GetComponent<CodDinnerDelivery>() : null;
            var hot = cod != null ? new SerializedObject(cod).FindProperty("_hot").objectReferenceValue as SupplyPreset : null;
            var activeDessert = cod != null ? new SerializedObject(cod).FindProperty("_dessert").objectReferenceValue as SupplyPreset : null;
            if (activeDessert != null && activeDessert.Title == ChurrosFinishAssets.DessertTitle)
            {
                if (hot != null && hot.Sides != null && hot.Sides.Contains(preset))
                {
                    Undo.RecordObject(hot, "Убрать повторную поставку теста");
                    hot.Sides.RemoveAll(side => side == preset);
                    EditorUtility.SetDirty(hot);
                }
                log.AppendLine("Полная поставка чуррос уже подключена как десерт. Этот пресет годится для отдельной пробы.");
            }
            else if (hot != null)
            {
                if (hot.Sides == null || !hot.Sides.Contains(preset))
                {
                    Undo.RecordObject(hot, "Добавить чуррос к поставке Фритюр");
                    hot.Sides ??= new List<SupplyPreset>();
                    hot.Sides.Add(preset);
                    EditorUtility.SetDirty(hot);
                }
                log.AppendLine("Заварное тесто добавлено к продуктам набора «Фритюр» по Home и Page Down.");
            }
            else
            {
                log.AppendLine("Пресет чуррос создан. Для Home и Page Down сначала настрой поставку «Фритюр» на этой сцене, затем повтори пункт 1б.");
            }
            log.AppendLine($"Для отдельной пробы выбери пресет и нажми «Привезти сейчас» в Play Mode. Запас на {TestBatches} замеса.");

            var catalog = delivery != null
                ? new SerializedObject(delivery).FindProperty("_catalog").objectReferenceValue as SupplyCatalog
                : null;
            if (catalog == null)
                catalog = AssetDatabase.LoadAssetAtPath<SupplyCatalog>(SupplyRoot + "/Resources/SupplyCatalog.asset");
            if (catalog != null)
                log.AppendLine(SupplyPlanner.Plan(new[] { (preset, preset.Portions) }, catalog).Report());
            return preset;
        }

        internal static SupplyDelivery FindDelivery(Scene scene)
        {
            SupplyDelivery fallback = null;
            foreach (var delivery in UnityEngine.Object.FindObjectsByType<SupplyDelivery>(
                FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (delivery.gameObject.scene != scene) continue;
                if (delivery.isActiveAndEnabled) return delivery;
                fallback ??= delivery;
            }
            return fallback;
        }

        internal static ProductDef Required(params string[] names)
        {
            foreach (string name in names)
            {
                ProductDef product = CatCooksDessertSetup.Find(name);
                if (product != null) return product;
            }
            throw new InvalidOperationException("В базе нет продукта «" + names[0] + "».");
        }

        private static void SetDoughLook(ProductDef product, Material material)
        {
            product.Solid = true;
            var look = new StateLook { State = FoodState.Kneaded, Material = material, Slot = -1 };
            int index = product.Looks.FindIndex(item => item.State == look.State);
            if (index < 0) product.Looks.Add(look);
            else product.Looks[index] = look;
            EditorUtility.SetDirty(product);
        }

        private static Material MakeMaterial(string name, Color light, Color dark, bool rough)
        {
            string path = Root + "/" + name + ".mat";
            const int size = 256;
            string texturePath = Root + "/" + name + "_Color.asset";
            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
            bool newTexture = tex == null;
            if (newTexture) tex = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = name + " Color" };
            tex.filterMode = FilterMode.Trilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = x / (float)(size - 1);
                float v = y / (float)(size - 1);
                float broad = Mathf.PerlinNoise(u * 6f + 4.8f, v * 6f + 7.1f);
                float fine = Mathf.PerlinNoise(u * 46f + 27f, v * 57f + 11f);
                float folds = Mathf.Sin((u * 2.7f + v * 3.8f + broad * .65f) * Mathf.PI * 2f) * .5f + .5f;
                float tint = Mathf.Clamp01(broad * .38f + fine * (rough ? .18f : .07f) + folds * .13f);
                pixels[y * size + x] = Color.Lerp(light, dark, tint);
            }
            tex.SetPixels32(pixels);
            tex.Apply(true);
            if (newTexture) AssetDatabase.CreateAsset(tex, texturePath);
            else EditorUtility.SetDirty(tex);

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                Shader lit = Shader.Find("Universal Render Pipeline/Lit");
                if (lit == null) throw new InvalidOperationException("Не найден материал URP Lit.");
                mat = new Material(lit) { name = name };
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetTexture("_BaseMap", tex);
            mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_Smoothness", rough ? .22f : .36f);
            EditorUtility.SetDirty(mat);
            return mat;
        }
    }
}
#endif
