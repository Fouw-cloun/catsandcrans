#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using CatCooks.Food.Supply;
using CatCooks.Food.Tools;
using FishNet.Component.Transforming;
using FishNet.Object;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace CatCooks.Food
{
    internal static partial class CatCooksSuissaSetup
    {
        private const string Root = "Assets/CatCooks/Food/Suissa";
        private const string ResourceDir = Root + "/Resources/Suissa";
        private const string PresetPath = "Assets/CatCooks/Supply/Presets/Preset_Set2_Friture_Suissa.asset";

        [MenuItem("CatCooks/Блюда/Лимонада суиса/Установить рецепт и доставку", false, 111)]
        private static void Install()
        {
            try
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Останови Play Mode.");
                FoodDatabase db = Object.FindFirstObjectByType<FoodDatabase>(FindObjectsInactive.Include);
                if (db == null) throw new InvalidOperationException("Открой кухонную сцену с FoodDatabase.");
                Scene scene = db.gameObject.scene;
                CCConcreteTruckVehicle truck = Selection.activeGameObject != null
                    ? Selection.activeGameObject.GetComponentInParent<CCConcreteTruckVehicle>() : null;
                if (truck == null || truck.gameObject.scene != scene || truck.cookware == null)
                    truck = Array.Find(Object.FindObjectsByType<CCConcreteTruckVehicle>(FindObjectsInactive.Exclude, FindObjectsSortMode.None),
                        item => item.gameObject.scene == scene && item.cookware != null);
                if (truck == null) throw new InvalidOperationException("Не найден бетоновоз с тарой Cookware.");
                SupplyDelivery delivery = CatCooksChurrosStages.FindDelivery(scene);
                CodDinnerDelivery profile = delivery != null ? delivery.GetComponent<CodDinnerDelivery>() : null;
                if (profile == null) throw new InvalidOperationException("Сначала установи доставку набора «Фритюр».");
                var config = new SerializedObject(profile);
                if (config.FindProperty("_hot").objectReferenceValue == null)
                    throw new InvalidOperationException("В профиле доставки «Фритюр» нужно назначить горячее.");
                var catalog = new SerializedObject(delivery).FindProperty("_catalog").objectReferenceValue as SupplyCatalog;
                if (catalog == null) catalog = SupplyCatalog.Instance;
                FoodSubstanceTable table = FoodSubstanceTable.Instance;
                if (catalog == null || table == null) throw new InvalidOperationException("Не найдены каталог доставки или таблица веществ.");

                EnsureFolder("Assets/CatCooks/Food", "Suissa");
                EnsureFolder(Root, "Resources");
                EnsureFolder(Root + "/Resources", "Suissa");
                var log = new StringBuilder("[Лимонада суиса]");
                SuissaAssets assets = PrepareProducts(table, log);
                NetworkObject lime = MakeFruit(assets, log);
                NetworkObject tin = MakeTin(assets, log);
                Register(catalog, assets.Lime, lime, SupplyCategory.Fruits);
                Register(catalog, assets.Milk, tin, SupplyCategory.Grocery);
                SupplyPreset preset = MakePreset(assets);
                SupplyPlan plan = SupplyPlanner.Plan(new[] { (preset, preset.Portions) }, catalog);
                SupplyPlanLine missing = plan.Lines.Find(line => line.Problem != null);
                if (missing != null) throw new InvalidOperationException(missing.Product?.Title + " · " + missing.Problem);
                if (!plan.Items.Exists(item => item.Product == assets.Lime && item.Prefab == lime) ||
                    !plan.Items.Exists(item => item.Product == assets.Milk && item.Prefab == tin))
                    throw new InvalidOperationException("Проверь регистрацию лайма и банки в каталоге доставки.");

                if (truck.cookware.GetComponent<SuissaMixer>() == null) Undo.AddComponent<SuissaMixer>(truck.cookware.gameObject);
                config.FindProperty("_drink").objectReferenceValue = preset;
                config.ApplyModifiedProperties();
                PrefabUtility.RecordPrefabInstancePropertyModifications(profile);
                EnsureMugs(truck, scene);
                AssetDatabase.SaveAssets();
                db.CollectFromProject();
                EditorUtility.SetDirty(db);
                EditorSceneManager.MarkSceneDirty(scene);
                FoodSubstanceTable.Reload();
                CatCooksShashlikMeat.RefreshNetworkPrefabs(log);
                EditorGUIUtility.PingObject(preset);
                log.AppendLine(plan.Report());
                log.AppendLine("На лайм: 2 половинки, 8 воды, 2 сахара, 2 сгущёнки и минимум 1 дроблёного льда в барабан.");
                log.AppendLine("Воду для барабана и льда набирай из трубы.");
                log.AppendLine("Воду заморозь азотным пистолетом, лёд разбей кувалдой. Банку пробей молотком, лопатой или мастерком.");
                log.AppendLine("Барабан 8–12 с. Останови или открой слив. 4 порции и лёд в стакан, затем подай коту.");
                Debug.Log(log.ToString(), truck);
            }
            catch (Exception error) { Debug.LogError("[Лимонада суиса] " + error); }
        }

        private static SuissaAssets PrepareProducts(FoodSubstanceTable table, StringBuilder log)
        {
            const string path = ResourceDir + "/SuissaAssets.asset";
            var a = AssetDatabase.LoadAssetAtPath<SuissaAssets>(path);
            if (a == null)
            {
                a = ScriptableObject.CreateInstance<SuissaAssets>();
                AssetDatabase.CreateAsset(a, path);
            }
            a.Water = CatCooksDessertSetup.Find("Вода");
            a.Sugar = CatCooksDessertSetup.Find("Сахар");
            ProductDef lemon = CatCooksDessertSetup.Find("Лимон");
            if (a.Water == null || a.Water.Group == null || a.Sugar == null || a.Sugar.Group == null)
                throw new InvalidOperationException("Нужны продукты «Вода» и «Сахар».");
            FoodGroupDef fruit = lemon != null && lemon.Group != null ? lemon.Group : a.Sugar.Group;
            string dir = CatCooksDessertSetup.ProductsDir();
            int free = CatCooksDessertSetup.MaxId() + 1;
            if (free > ushort.MaxValue - 7) throw new InvalidOperationException("Не хватает Id продуктов.");
            ushort id = (ushort)free;
            a.Lime = CatCooksDessertSetup.Ensure("Лайм", fruit, new Color(.37f,.59f,.14f), .38f, false, dir, ref id, log);
            a.Half = CatCooksDessertSetup.Ensure("Половинка лайма", fruit, new Color(.75f,.83f,.34f), .30f, true, dir, ref id, log);
            a.Milk = CatCooksDessertSetup.Ensure("Сгущённое молоко", a.Water.Group, new Color(.95f,.84f,.62f), .18f, false, dir, ref id, log);
            a.Ice = CatCooksDessertSetup.Ensure("Дроблёный лёд", a.Water.Group, new Color(.64f,.88f,.98f), .18f, true, dir, ref id, log);
            a.Drink = CatCooksDessertSetup.Ensure(SuissaAssets.Title, a.Water.Group, new Color(.86f,.91f,.65f), .10f, true, dir, ref id, log);
            a.Bitter = CatCooksDessertSetup.Ensure(SuissaAssets.BitterTitle, a.Water.Group, new Color(.59f,.68f,.27f), .10f, true, dir, ref id, log);
            a.Stale = CatCooksDessertSetup.Ensure(SuissaAssets.StaleTitle, a.Water.Group, new Color(.72f,.73f,.39f), .10f, true, dir, ref id, log);
            RegisterSubstance(table, a.Milk, "Milk", false);
            RegisterSubstance(table, a.Ice, "Ice", true);
            RegisterSubstance(table, a.Drink, "Drink", false);
            RegisterSubstance(table, a.Bitter, "Bitter", false);
            RegisterSubstance(table, a.Stale, "Stale", false);
            EditorUtility.SetDirty(a);
            return a;
        }

        private static void RegisterSubstance(FoodSubstanceTable table, ProductDef product, string key, bool ice)
        {
            if (product == null) throw new InvalidOperationException("Не удалось создать продукт лимонады.");
            string path = Root + "/Substance_" + key + ".asset";
            FoodSubstance sub = AssetDatabase.LoadAssetAtPath<FoodSubstance>(path);
            if (sub == null)
            {
                sub = ScriptableObject.CreateInstance<FoodSubstance>();
                AssetDatabase.CreateAsset(sub, path);
            }
            product.Solid = false;
            sub.Title = product.Title;
            sub.Look = ice ? SubstanceLook.Crystals : SubstanceLook.Renderer;
            sub.Flow = ice ? SubstanceFlow.Spills : SubstanceFlow.Pours;
            sub.UseProductColor = true;
            sub.InCookware = true;
            if (ice)
            {
                sub.CrystalSize = .114f;
                sub.CrystalDensity = .25f;
                sub.BladeVolume = 3.5f;
                sub.FloorSlope = .52f;
                sub.Jiggle = .04f;
            }
            table.Products.RemoveAll(entry => entry.Product == product);
            table.Products.Insert(0, new FoodSubstanceTable.ByProduct { Product = product, State = FoodState.None, Substance = sub });
            EditorUtility.SetDirty(product);
            EditorUtility.SetDirty(sub);
            EditorUtility.SetDirty(table);
        }

        private static NetworkObject MakeFruit(SuissaAssets a, StringBuilder log)
        {
            var mats = new[] { Paint("LimePeel", new Color(.34f,.58f,.10f), .44f), Paint("LimePith", new Color(.82f,.91f,.46f), .30f),
                Paint("LimeFlesh", new Color(.64f,.82f,.23f), .60f), Paint("LimeFleshLight", new Color(.76f,.88f,.34f), .59f) };
            NetworkObject half = SavePrefab(CreateFruit("LimeHalf", SaveMesh("LimeHalf", BuildLime(true)), mats, a.Half), log);
            GameObject whole = CreateFruit("LimeWhole", SaveMesh("LimeWhole", BuildLime(false)), mats, a.Lime);
            var slice = new SerializedObject(whole.AddComponent<LimeCutter>());
            slice.FindProperty("_half").objectReferenceValue = half.GetComponent<FoodPiece>();
            slice.ApplyModifiedPropertiesWithoutUndo();
            return SavePrefab(whole, log);
        }

        private static GameObject CreateFruit(string name, Mesh mesh, Material[] mats, ProductDef product)
        {
            GameObject root = NewPickable(name, mesh.bounds, "Food");
            NewModel(root.transform, "Fruit", mesh, mats);
            var piece = new SerializedObject(root.AddComponent<FoodPiece>());
            piece.FindProperty("_product").objectReferenceValue = product;
            piece.FindProperty("_count").intValue = 1;
            piece.FindProperty("_startState").intValue = (int)FoodState.Raw;
            piece.FindProperty("_canPickup").boolValue = true;
            piece.ApplyModifiedPropertiesWithoutUndo();
            return root;
        }

        private static NetworkObject MakeTin(SuissaAssets a, StringBuilder log)
        {
            Mesh tin = SaveMesh("CondensedCan", BuildTin());
            Mesh hole = SaveMesh("CondensedPuncture", BuildDisk(.043f));
            var mats = new[] { Paint("TinMetal", new Color(.63f,.69f,.72f), .74f, .52f), Paint("TinLabel", new Color(.16f,.56f,.66f), .32f),
                Paint("TinCreamStripe", new Color(.98f,.88f,.59f), .38f) };
            GameObject root = NewPickable("CondensedMilkCan", tin.bounds, "Interactable");
            Transform body = NewModel(root.transform, "Tin", tin, mats);
            Transform puncture = NewModel(body, "Puncture", hole, new[] { Paint("TinPuncture", new Color(.085f,.073f,.048f), .16f) });
            puncture.localPosition = new Vector3(.085f, .252f, 0f);
            puncture.gameObject.SetActive(false);
            var outlet = new GameObject("Spout").transform;
            outlet.SetParent(body, false);
            outlet.localPosition = new Vector3(.085f, .27f, 0f);
            outlet.localRotation = Quaternion.LookRotation(Vector3.up, Vector3.back);
            var jar = new SerializedObject(root.AddComponent<LiquidDoseJarItem>());
            jar.FindProperty("_product").objectReferenceValue = a.Milk;
            jar.FindProperty("_capacity").intValue = 2;
            jar.FindProperty("_portionsPerDose").intValue = 2;
            jar.FindProperty("_infinite").boolValue = false;
            jar.FindProperty("_reach").floatValue = 5f;
            jar.FindProperty("_spout").objectReferenceValue = outlet;
            jar.FindProperty("_color").colorValue = a.Milk.BaseColor;
            jar.ApplyModifiedPropertiesWithoutUndo();
            var can = new SerializedObject(root.AddComponent<CondensedMilkCan>());
            can.FindProperty("_body").objectReferenceValue = body;
            can.FindProperty("_puncture").objectReferenceValue = puncture.gameObject;
            can.FindProperty("_outlet").objectReferenceValue = outlet;
            can.ApplyModifiedPropertiesWithoutUndo();
            return SavePrefab(root, log);
        }

        private static GameObject NewPickable(string name, Bounds bounds, string layerName)
        {
            var root = new GameObject(name);
            int layer = LayerMask.NameToLayer(layerName);
            if (layer >= 0) root.layer = layer;
            var box = root.AddComponent<BoxCollider>();
            box.center = bounds.center;
            box.size = bounds.size;
            Rigidbody body = root.AddComponent<Rigidbody>();
            body.mass = .7f;
            body.angularDamping = 2.4f;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            root.AddComponent<NetworkObject>();
            root.AddComponent<NetworkTransform>();
            return root;
        }

        private static Transform NewModel(Transform parent, string name, Mesh mesh, Material[] mats)
        {
            var child = new GameObject(name) { layer = parent.gameObject.layer };
            child.transform.SetParent(parent, false);
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            child.AddComponent<MeshRenderer>().sharedMaterials = mats;
            return child.transform;
        }

        private static NetworkObject SavePrefab(GameObject root, StringBuilder log)
        {
            try
            {
                GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, Root + "/" + root.name + ".prefab");
                if (prefab == null || !prefab.TryGetComponent(out NetworkObject net))
                    throw new InvalidOperationException("Не удалось сохранить префаб «" + root.name + "».");
                CatCooksShashlikMeat.SetHash(prefab, log);
                return net;
            }
            finally { Object.DestroyImmediate(root); }
        }

        private static void Register(SupplyCatalog catalog, ProductDef product, NetworkObject prefab, SupplyCategory category)
        {
            Undo.RecordObject(catalog, "Поставка лимонады");
            catalog.Entries.RemoveAll(row => row != null && row.Product == product && row.Prefab == prefab);
            catalog.Entries.Insert(0, new SupplyCatalog.Entry
            {
                Product = product, Prefab = prefab, Source = false, OverrideCategory = true, Category = category,
                Size = SupplyDelivery.MeasurePrefab(prefab.gameObject)
            });
            EditorUtility.SetDirty(catalog);
        }

        private static SupplyPreset MakePreset(SuissaAssets a)
        {
            SupplyPreset preset = AssetDatabase.LoadAssetAtPath<SupplyPreset>(PresetPath);
            if (preset == null)
            {
                preset = ScriptableObject.CreateInstance<SupplyPreset>();
                AssetDatabase.CreateAsset(preset, PresetPath);
            }
            Undo.RecordObject(preset, "Обновить поставку лимонады");
            preset.Title = SuissaAssets.Title;
            preset.Course = SupplyCourse.Drink;
            preset.BaseServings = SuissaAssets.CupsPerLime;
            preset.Portions = 12;
            preset.ScaleTestByPlayers = false;
            preset.InMenu = false;
            preset.ReservePercent = 0;
            preset.LimitedStock = true;
            preset.Lines = new List<SupplyPreset.Line>
            {
                new() { Product = a.Lime, Amount = 1, Unit = SupplyUnit.Pieces, Note = "Один лайм на три стакана." },
                new() { Product = a.Milk, Amount = 2, Unit = SupplyUnit.Pieces, Note = "Одна банка в замес, вторая на случай брызг." },
                new() { Product = a.Sugar, Amount = 2, Unit = SupplyUnit.Portions, Note = "Сахар в барабан." },
            };
            EditorUtility.SetDirty(preset);
            return preset;
        }

        private static void EnsureMugs(CCConcreteTruckVehicle truck, Scene scene)
        {
            if (Array.Exists(Object.FindObjectsByType<Cookware>(FindObjectsInactive.Exclude, FindObjectsSortMode.None),
                vessel => vessel.gameObject.scene == scene && SuissaAssets.IsCup(vessel))) return;
            Object[] previous = Selection.objects;
            Scene previousScene = SceneManager.GetActiveScene();
            var anchor = new GameObject("Точка раздачи лимонады (auto)");
            try
            {
                if (previousScene != scene)
                {
                    SceneManager.MoveGameObjectToScene(anchor, scene);
                    SceneManager.SetActiveScene(scene);
                }
                Vector3 p = truck.transform.position + truck.transform.right * 3.5f;
                if (Physics.Raycast(p + Vector3.up * 2f, Vector3.down, out RaycastHit hit, 12f, ~0, QueryTriggerInteraction.Ignore)) p = hit.point;
                anchor.transform.position = p;
                Selection.activeGameObject = anchor;
                CatCooksMorsServeSetup.MakeMugs();
            }
            finally
            {
                Selection.objects = previous;
                Object.DestroyImmediate(anchor);
                if (previousScene != scene) SceneManager.SetActiveScene(previousScene);
            }
        }

        private static void EnsureFolder(string parent, string name)
        {
            if (!AssetDatabase.IsValidFolder(parent + "/" + name)) AssetDatabase.CreateFolder(parent, name);
        }

        private static Material Paint(string name, Color color, float shine, float metal = 0f)
        {
            string path = Root + "/M_" + name + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Lit");
                if (shader == null) throw new InvalidOperationException("Не найден URP Lit.");
                material = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(material, path);
            }
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Smoothness", shine);
            material.SetFloat("_Metallic", metal);
            EditorUtility.SetDirty(material);
            return material;
        }
    }
}
#endif
