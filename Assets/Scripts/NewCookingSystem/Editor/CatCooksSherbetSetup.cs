#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using CatCooks.Food.Supply;
using FishNet.Component.Transforming;
using FishNet.Managing;
using FishNet.Managing.Object;
using FishNet.Object;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;
using DS = CatCooks.Food.CatCooksDessertSetup;

namespace CatCooks.Food
{
    public static class CatCooksSherbetSetup
    {
        private const string Root = "Assets/CatCooks/Food/Resources/Sherbet";
        private const string Supplies = "Assets/CatCooks/Supply";
        private const string RecipeFolder = "Assets/CatCooks/Food/Recipes/Resources/CookRecipes";
        private const string InstallMenu = "CatCooks/Шербет/Установить гранат, рецепт и доставку";

        [MenuItem("CatCooks/Блюда/Шербет/Установить гранат, рецепт и доставку")]
        public static void Install() => Install(false);

        [MenuItem("CatCooks/Блюда/Шербет/Добавить шербет к поставке плова")]
        public static void InstallForLevel() => Install(true);

        private static void Install(bool selectForLevel)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Шербет] Останови Play Mode перед установкой.");
                return;
            }

            try
            {
                var log = new StringBuilder("[Шербет] Установка\n");
                ProductDef water = DS.Find("Вода") ??
                    throw new InvalidOperationException("В базе отсутствует продукт «Вода» для рецепта.");
                SupplyDelivery[] deliveries = Object.FindObjectsByType<SupplyDelivery>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                List<SupplyCatalog> catalogs = SherbetDeliverySetup.Catalogs(deliveries);
                if (catalogs.Count == 0) throw new InvalidOperationException("В проекте нужен SupplyCatalog для поставки.");
                FoodGroupDef fruitGroup = DS.GroupOf("Клюква") ?? DS.GroupOf("Морковь") ??
                    throw new InvalidOperationException("В проекте нужна группа фруктов или овощей.");
                Mesh whole = Model("Pomegranate");
                Mesh cracked = Model("PomegranateCracked");
                Mesh pulp = Model("PomegranatePomace");
                Shader liquidShader = Shader.Find("CatCooks/Food/SherbetLiquid");
                Shader lit = Shader.Find("Universal Render Pipeline/Lit");
                if (liquidShader == null || lit == null) throw new InvalidOperationException("Unity не импортировала шейдер шербета или URP/Lit.");

                string products = DS.ProductsDir();
                DS.EnsureDir(RecipeFolder);
                DS.EnsureDir(Supplies + "/Presets");
                DS.EnsureDir(Supplies + "/Products");
                FoodGroupDef liquid = Group("Group_SherbetLiquid", "Сок и шербет", FoodState.Poured);
                FoodGroupDef residue = Group("Group_PomegranatePomace", "Гранатовые корки", FoodState.Pieces);
                ushort id = checked((ushort)(DS.MaxId() + 1));
                ProductDef honey = SherbetDeliverySetup.FindStock("мед") ??
                    DS.Ensure("Мёд", liquid, new Color(.95f,.64f,.16f), .06f, false, products, ref id, log);
                SherbetCinnamonStock cinnamon = SherbetCinnamonStock.Find(catalogs);
                ProductDef ground = cinnamon?.Ground ?? SherbetDeliverySetup.FindStock("корица молотая");
                if (cinnamon != null)
                {
                    ProductDef stick = cinnamon.Stick ??
                        DS.Ensure("Палочка корицы", Group("Group_SherbetCinnamonStick", "Корица", FoodState.Raw),
                            new Color(.47f,.24f,.12f), .07f, false, products, ref id, log);
                    cinnamon.EnsureProduct(stick);
                }
                var art = Asset<SherbetAssets>(Root + "/SherbetAssets.asset");
                art.Fruit = DS.Ensure(SherbetAssets.FruitTitle, fruitGroup, new Color(.71f,.13f,.19f), .56f, false, products, ref id, log);
                art.Juice = DS.Ensure(SherbetAssets.JuiceTitle, liquid, new Color(.65f,.057f,.13f), .05f, true, products, ref id, log);
                art.Pomace = DS.Ensure(SherbetAssets.PomaceTitle, residue, new Color(.47f,.11f,.15f), .16f, true, products, ref id, log);
                art.Drink = DS.Ensure(SherbetAssets.DrinkTitle, liquid, new Color(.73f,.078f,.16f), .05f, true, products, ref id, log);
                art.Honey = honey;
                art.GroundCinnamon = ground;
                art.DrinkSpices = DS.Ensure("Специи для шербета", Group("Group_SherbetSpices", "Специи для шербета", FoodState.Dust),
                    new Color(.51f,.27f,.15f), .035f, true, products, ref id, log);
                art.JuiceSurface = Paint("JuiceSurface", "PomegranateJuice", liquidShader, 0f, .7f);
                art.DrinkSurface = Paint("SherbetSurface", "SpicedSherbet", liquidShader, 1f, .76f);
                art.HoneySurface = Paint("HoneySurface", "AmberHoney", liquidShader, 2f, .85f);
                art.PomaceMaterial = Paint("PomaceMaterial", "PomegranatePomace", lit, 0f, .29f);
                art.PomaceMesh = pulp;
                EditorUtility.SetDirty(art);
                Material fruitPaint = Paint("PomegranateMaterial", "PomegranateAtlas", lit, 0f, .44f);
                art.Fruit.SolidMesh = whole;
                art.Pomace.PieceMeshes = new[] { pulp };
                EditorUtility.SetDirty(art.Fruit);
                EditorUtility.SetDirty(art.Pomace);

                string folder = (catalogs[0].BaseFolder ?? "").TrimEnd('/');
                if (!AssetDatabase.IsValidFolder(folder)) folder = Supplies + "/Products";
                var firstHalf = FruitPrefab(folder, "Pomegranate_Sherbet_HalfA", art.Fruit, cracked, fruitPaint, 2, 2);
                var secondHalf = FruitPrefab(folder, "Pomegranate_Sherbet_HalfB", art.Fruit, cracked, fruitPaint, 1, 1);
                GameObject prefab = FruitPrefab(folder, "Pomegranate_Sherbet", art.Fruit, whole, fruitPaint,
                    SherbetAssets.FruitHits, SherbetAssets.JuicePerFruit, cracked,
                    firstHalf.GetComponent<PomegranateFruit>(), secondHalf.GetComponent<PomegranateFruit>());
                NetworkObject networkFruit = prefab.GetComponent<NetworkObject>();
                SaveRecipe(art, water);
                if (ground == null) log.AppendLine("Продукт молотой корицы будет распознан по названию порошка.");
                SupplyPreset preset = SavePreset(art, cinnamon);
                HashSet<NetworkObject> stockPrefabs = SherbetDeliverySetup.RegisterCatalogs(catalogs, preset, art.Fruit, networkFruit, cinnamon);
                stockPrefabs.Add(firstHalf.GetComponent<NetworkObject>());
                stockPrefabs.Add(secondHalf.GetComponent<NetworkObject>());
                if (cinnamon == null)
                    Debug.LogError("[Шербет] Не найден сетевой префаб палочки. Запусти установку палочек для чурросов и повтори команду. Гранат и поставка остальных продуктов обновлены.");
                else log.AppendLine(cinnamon.PowderYieldKnown
                    ? $"Палочка даёт {cinnamon.PowderPerStick} порц. молотой корицы."
                    : "Выход порошка в префабе не указан. В расчёте заложена одна порция с палочки.");
                RegisterNetworkStock(stockPrefabs, log);
                SherbetPomacePrefabSetup.Install(log);
                List<SupplyPreset> orders = SherbetDeliverySetup.RegisterScenes(deliveries, preset, selectForLevel, log);
                SherbetDeliverySetup.Report(catalogs, orders, preset, log);
                AssetDatabase.SaveAssets();
                CookRecipeBook.Reload();
                Selection.activeObject = orders.Count > 0 ? orders[0] : preset;
                Debug.Log(log.AppendLine("Сохрани сцену. Выделен пресет для проверки состава поставки.").ToString());
            }
            catch (Exception e)
            {
                Debug.LogError("[Шербет] " + e.Message);
            }
        }

        private static T Asset<T>(string path) where T : ScriptableObject
        {
            T asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset != null) return asset;
            asset = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(asset, path);
            return asset;
        }

        private static FoodGroupDef Group(string name, string title, FoodState state)
        {
            FoodGroupDef group = Asset<FoodGroupDef>(Root + "/" + name + ".asset");
            group.Title = title;
            group.StartState = state;
            EditorUtility.SetDirty(group);
            return group;
        }

        private static Mesh Model(string name)
        {
            string path = Root + "/Models/" + name + ".obj";
            foreach (Object asset in AssetDatabase.LoadAllAssetsAtPath(path))
                if (asset is Mesh mesh) return mesh;
            throw new InvalidOperationException("Не импортирована модель " + path);
        }

        private static Material Paint(string name, string texture, Shader shader, float style, float gloss)
        {
            string path = Root + "/" + name + ".mat";
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(Root + "/Textures/" + texture + ".png");
            if (tex == null) throw new InvalidOperationException("Не импортирована текстура " + texture);
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, path);
            }
            material.shader = shader;
            material.SetTexture("_BaseMap", tex);
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", Color.white);
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", gloss);
            if (material.HasProperty("_Style")) material.SetFloat("_Style", style);
            EditorUtility.SetDirty(material);
            return material;
        }

        private static GameObject FruitPrefab(string folder, string name, ProductDef product, Mesh mesh,
            Material paint, int hits, int juice, Mesh cracked = null, PomegranateFruit first = null, PomegranateFruit second = null)
        {
            string path = folder + "/" + name + ".prefab";
            bool editing = AssetDatabase.LoadAssetAtPath<GameObject>(path) != null;
            GameObject go = editing ? PrefabUtility.LoadPrefabContents(path) : new GameObject(name);
            try
            {
                ComponentFor<MeshFilter>(go).sharedMesh = mesh;
                ComponentFor<MeshRenderer>(go).sharedMaterial = paint;
                bool whole = first != null && second != null;
                if (go.GetComponent<Collider>() == null)
                {
                    if (whole) go.AddComponent<SphereCollider>().radius = .265f;
                    else
                    {
                        var collider = go.AddComponent<BoxCollider>();
                        collider.center = mesh.bounds.center;
                        collider.size = mesh.bounds.size * .94f;
                    }
                }
                if (!editing)
                {
                    int layer = LayerMask.NameToLayer("Food");
                    if (layer >= 0) go.layer = layer;
                    Rigidbody body = ComponentFor<Rigidbody>(go);
                    body.mass = whole ? .72f : .36f;
                    body.linearDamping = .28f;
                    body.angularDamping = .64f;
                }
                ComponentFor<NetworkObject>(go);
                ComponentFor<NetworkTransform>(go);

                var fruit = ComponentFor<PomegranateFruit>(go);
                fruit.ConfigureSplit(cracked, first, second, juice);
                var serialized = new SerializedObject(fruit);
                serialized.FindProperty("_product").objectReferenceValue = product;
                serialized.FindProperty("_count").intValue = hits;
                serialized.FindProperty("_startState").intValue = (int)(whole ? FoodState.Raw : FoodState.Pieces);
                serialized.ApplyModifiedPropertiesWithoutUndo();
                GameObject prefab = PrefabUtility.SaveAsPrefabAsset(go, path, out bool ok);
                if (!ok || prefab == null) throw new InvalidOperationException("Не удалось сохранить " + path);
                return prefab;
            }
            finally
            {
                if (editing) PrefabUtility.UnloadPrefabContents(go);
                else Object.DestroyImmediate(go);
            }
        }

        private static T ComponentFor<T>(GameObject target) where T : Component =>
            target.TryGetComponent(out T existing) ? existing : target.AddComponent<T>();

        private static void SaveRecipe(SherbetAssets art, ProductDef water)
        {
            var recipe = Asset<CookRecipeDef>(RecipeFolder + "/Recipe_PomegranateSherbet.asset");
            recipe.Title = SherbetAssets.DrinkTitle;
            recipe.Driver = CookDriver.Book;
            recipe.Base = art.Juice;
            recipe.BaseAmount = SherbetAssets.JuicePerFruit;
            recipe.BaseUnit = CookUnit.Portion;
            recipe.BaseFillsContainer = false;
            recipe.PerContainer = false;
            recipe.Tolerance = .28f;
            recipe.OnlyThese = true;
            recipe.OrderMatters = false;
            recipe.FailsToSlop = false;
            recipe.MeasureVersion = FoodUnits.Version;
            recipe.Ingredients = new List<CookRecipeDef.Ingredient>
            {
                Ingredient(water), Ingredient(art.Honey), Ingredient(art.DrinkSpices)
            };
            recipe.Steps = new List<CookRecipeDef.Step>
            {
                new() { Kind = CookStepKind.Mix, Seconds = 4f, VolumeK = 1f }
            };
            recipe.Result = art.Drink;
            EditorUtility.SetDirty(recipe);
        }

        private static CookRecipeDef.Ingredient Ingredient(ProductDef p) => new()
        {
            Product = p, Amount = 1f, Unit = CookUnit.Portion, MinPortions = 1, OwnTolerance = .5f
        };

        private static SupplyPreset SavePreset(SherbetAssets art, SherbetCinnamonStock cinnamon)
        {
            var preset = Asset<SupplyPreset>(Supplies + "/Presets/Preset_Day_PomegranateSherbet.asset");
            preset.Title = SherbetAssets.DrinkTitle;
            preset.Course = SupplyCourse.Drink;
            preset.InMenu = true;
            preset.BaseServings = 3;
            preset.Portions = 12;
            preset.ReservePercent = 0;
            preset.LimitedStock = true;
            preset.Lines = new List<SupplyPreset.Line>
            {
                new() { Product = art.Fruit, Amount = 2, Unit = SupplyUnit.Pieces, Note = "Распилить пополам и давить в рюмке" },
                new() { Product = art.Honey, Amount = 2, Unit = SupplyUnit.Portions, Note = "В гранатовый сок" }
            };
            if (cinnamon != null)
                preset.Lines.Add(new SupplyPreset.Line
                {
                    Product = cinnamon.Stick, Amount = 2f / cinnamon.PowderPerStick, Unit = SupplyUnit.Pieces,
                    Note = "Разбить палочки в порошок, добавлять по рецепту"
                });
            EditorUtility.SetDirty(preset);
            return preset;
        }

        private static void RegisterNetworkStock(HashSet<NetworkObject> stockPrefabs, StringBuilder log)
        {
            foreach (FoodDatabase db in Object.FindObjectsByType<FoodDatabase>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                Undo.RecordObject(db, "Добавить продукты шербета");
                db.CollectFromProject();
                EditorSceneManager.MarkSceneDirty(db.gameObject.scene);
            }
            foreach (NetworkManager manager in Object.FindObjectsByType<NetworkManager>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (manager.SpawnablePrefabs is not SinglePrefabObjects prefabs) continue;
                foreach (NetworkObject prefab in stockPrefabs)
                    prefabs.AddObject(prefab, checkForDuplicates: true, initializeAdded: false);
                EditorUtility.SetDirty(prefabs);
            }
            EditorApplication.ExecuteMenuItem("Tools/Fish-Networking/Utility/Refresh Default Prefabs");
            bool ready = false;
            foreach (RyumkaGate gate in Object.FindObjectsByType<RyumkaGate>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (gate.GetComponent<CookwareStomp>() != null) { ready = true; break; }
            if (!ready) log.AppendLine("В открытой сцене нужна рюмка с RyumkaGate и CookwareStomp. Её настраивает «CatCooks → Морс → 0».");
        }
    }
}
#endif
