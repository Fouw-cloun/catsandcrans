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
using Object = UnityEngine.Object;

namespace CatCooks.Food
{
    internal static partial class CatCooksPlovSupplySetup
    {
        private const string Root = "Assets/CatCooks/Food/Plov";
        private const string PresetDir = "Assets/CatCooks/Supply/Presets";
        private const string BasePrefabs = "Assets/Scripts/NewCookingSystem/baseproductprefabs/";
        private const string SupplyPrefabs = "Assets/CatCooks/Supply/Products/";
        private const int Servings = 12;
        private const int RiceStock = 16;
        private const int ZiraStock = 4;
        private const int FatPerPiece = 6;

        [MenuItem("CatCooks/Блюда/Плов/1. Продукты и доставка набора Казан", false, 111)]
        private static void Install()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogError("[Плов] Останови Play Mode перед установкой.");
                return;
            }

            try
            {
                FoodDatabase db = FindDatabase();
                if (db == null) throw new InvalidOperationException("Открой сцену кухни с FoodDatabase.");
                SupplyDelivery delivery = CatCooksChurrosStages.FindDelivery(db.gameObject.scene);
                if (delivery == null || !delivery.isActiveAndEnabled)
                    throw new InvalidOperationException("В кухонной сцене нужен активный объект SupplyDelivery.");
                SupplyCatalog catalog = new SerializedObject(delivery).FindProperty("_catalog").objectReferenceValue as SupplyCatalog
                    ?? SupplyCatalog.Instance;
                if (catalog == null || catalog.CrateKinds().TrueForAll(crate => crate.Prefab == null))
                    throw new InvalidOperationException("В каталоге доставки нужен сетевой префаб ящика.");
                FoodSubstanceTable substances = FoodSubstanceTable.Instance;
                if (substances == null) throw new InvalidOperationException("Не найдена таблица веществ FoodSubstances.");

                ProductDef beef = RequireProduct("Говядина");
                ProductDef carrots = RequireProduct("Морковь");
                ProductDef onion = RequireProduct("Лук репчатый");
                ProductDef garlic = RequireProduct("Чеснок");
                ProductDef salt = RequireProduct("Соль", "Соль морская");
                var grainGroup = RequireProduct("Мука пшеничная", "Пшеничная мука", "Мука").Group;
                var fatGroup = CatCooksDessertSetup.Find("Сало")?.Group ?? beef.Group;
                var spiceGroup = salt.Group;
                if (grainGroup == null || fatGroup == null || spiceGroup == null)
                    throw new InvalidOperationException("Проверь группы муки, мяса и специй.");

                EnsureFolder("Assets/CatCooks/Food", "Plov");
                EnsureFolder("Assets/CatCooks/Supply", "Presets");
                var log = new StringBuilder("[Плов] Продукты и доставка");
                var productsDir = CatCooksDessertSetup.ProductsDir();
                int first = CatCooksDessertSetup.MaxId() + 1;
                if (first > ushort.MaxValue - 4) throw new InvalidOperationException("Не хватает Id продуктов.");
                ushort next = (ushort)first;
                ProductDef rice = CatCooksDessertSetup.Ensure("Рис", grainGroup,
                    new Color(.93f, .85f, .65f), .19f, false, productsDir, ref next, log);
                ProductDef fat = CatCooksDessertSetup.Ensure("Курдюк", fatGroup,
                    new Color(.98f, .84f, .66f), .46f, false, productsDir, ref next, log);
                ProductDef zira = CatCooksDessertSetup.Ensure("Зира", spiceGroup,
                    new Color(.63f, .41f, .22f), .11f, false, productsDir, ref next, log);
                ProductDef barberry = CatCooksDessertSetup.Ensure("Барбарис сушёный", spiceGroup,
                    new Color(.60f, .15f, .19f), .20f, false, productsDir, ref next, log);
                RegisterGrains(substances, rice, "Rice", .047f, .72f);
                RegisterGrains(substances, zira, "Zira", .033f, .68f);
                RegisterGrains(substances, barberry, "Barberry", .074f, .48f);

                Undo.RecordObject(catalog, "Добавить продукты для плова");
                NetworkObject riceBag = MakeRiceBag(rice, log);
                NetworkObject fatPiece = MakeTailFat(fat, log);
                NetworkObject ziraJar = MakeZiraJar(zira, log);
                NetworkObject berries = MakeFoodPiece("PlovDriedBarberries", barberry, 1, FoodState.Dried, BarberryArt(), log);
                Register(catalog, rice, riceBag, SupplyCategory.Grocery, source: true);
                Register(catalog, fat, fatPiece, SupplyCategory.Meat);
                Register(catalog, zira, ziraJar, SupplyCategory.Spices, source: true);
                Register(catalog, barberry, berries, SupplyCategory.Spices);

                EnsureDeliveryItem(catalog, beef, false, SupplyCategory.Meat, BasePrefabs + "Carcass_Beef.prefab");
                EnsureDeliveryItem(catalog, carrots, false, SupplyCategory.Vegetables, BasePrefabs + "Morkovka.prefab");
                EnsureDeliveryItem(catalog, onion, false, SupplyCategory.Vegetables, BasePrefabs + "Luk_bez_strelki.prefab", BasePrefabs + "Luk_so_strelkoy.prefab");
                EnsureDeliveryItem(catalog, garlic, false, SupplyCategory.Vegetables, SupplyPrefabs + "Chesnok_FoodPiece.prefab", BasePrefabs + "Chesnok.prefab");
                EnsureDeliveryItem(catalog, salt, true, SupplyCategory.Spices, SupplyPrefabs + "Sol_BulkSack.prefab", BasePrefabs + "Sol_1.prefab");
                EditorUtility.SetDirty(catalog);

                SupplyPreset preset = MakePreset(
                    Line(rice, RiceStock, SupplyUnit.Portions, "12 порций для пробы и 4 на запас. Набирается лопатой или мастерком."),
                    Line(beef, 12, SupplyUnit.Portions, "Говядина для зирвака, в существующем мясном префабе."),
                    Line(carrots, 2, SupplyUnit.Pieces, "Две моркови, нарезать кружками."),
                    Line(onion, 1, SupplyUnit.Pieces, "Одна головка репчатого лука, нарезать кольцами."),
                    Line(garlic, 2, SupplyUnit.Pieces, "Целые головки чеснока."),
                    Line(fat, 1, SupplyUnit.Pieces, "Отдельный кусок курдюка."),
                    Line(zira, ZiraStock, SupplyUnit.Portions, "Одна доза по ПКМ, в баночке 4 дозы."),
                    Line(barberry, 3, SupplyUnit.Pieces, "Одна подборка сушёных ягод на дозу."),
                    Line(salt, 2, SupplyUnit.Portions, "Соль для зирвака с небольшим запасом."));

                SupplyPlan plan = SupplyPlanner.Plan(new[] { (preset, Servings) }, catalog);
                ValidatePlan(plan, preset, riceBag, fatPiece, ziraJar, berries);

                var runner = delivery.GetComponent<PlovDelivery>() ?? Undo.AddComponent<PlovDelivery>(delivery.gameObject);
                Undo.RecordObject(runner, "Подключить набор Казан");
                runner.enabled = true;
                var fields = new SerializedObject(runner);
                fields.FindProperty("_preset").objectReferenceValue = preset;
                fields.FindProperty("_useForNormalDelivery").boolValue = true;
                var testKey = fields.FindProperty("_key");
                if ((KeyCode)testKey.intValue == KeyCode.None) testKey.intValue = (int)KeyCode.PageUp;
                fields.ApplyModifiedProperties();
                PrefabUtility.RecordPrefabInstancePropertyModifications(runner);
                db.CollectFromProject();
                EditorUtility.SetDirty(db);
                EditorSceneManager.MarkSceneDirty(db.gameObject.scene);
                FoodSubstanceTable.Reload();
                CatCooksShashlikMeat.RefreshNetworkPrefabs(log);
                AssetDatabase.SaveAssets();
                EditorGUIUtility.PingObject(preset);
                log.AppendLine(plan.Report());
                log.AppendLine($"«Казан» подключён к «{delivery.name}» в сцене «{delivery.gameObject.scene.name}». Сохрани сцену.");
                log.AppendLine($"Home / {(KeyCode)testKey.intValue} — «Казан», Page Down — «Фритюр», Ctrl+Home — классический набор.");
                log.AppendLine("Запас рассчитан на 12 порций плова. Вода для готовки и промывки берётся из труб.");
                Debug.Log(log.ToString(), runner);
            }
            catch (Exception error) { Debug.LogError("[Плов] " + error); }
        }

        private static FoodDatabase FindDatabase()
        {
            var scene = Selection.activeGameObject != null && Selection.activeGameObject.scene.IsValid()
                ? Selection.activeGameObject.scene : UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            FoodDatabase[] databases = Object.FindObjectsByType<FoodDatabase>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            return Array.Find(databases, db => db.gameObject.scene == scene) ?? (databases.Length == 1 ? databases[0] : null);
        }

        private static ProductDef RequireProduct(params string[] titles)
        {
            foreach (string title in titles)
            {
                ProductDef product = CatCooksDessertSetup.Find(title);
                if (product != null) return product;
            }
            throw new InvalidOperationException("В базе нет продукта «" + titles[0] + "».");
        }

        private static void RegisterGrains(FoodSubstanceTable table, ProductDef product, string key, float size, float density)
        {
            product.Solid = false;
            EditorUtility.SetDirty(product);
            string path = Root + "/Substance_" + key + ".asset";
            var substance = AssetDatabase.LoadAssetAtPath<FoodSubstance>(path);
            if (substance == null)
            {
                substance = ScriptableObject.CreateInstance<FoodSubstance>();
                AssetDatabase.CreateAsset(substance, path);
            }
            substance.Title = product.Title;
            substance.Look = SubstanceLook.Crystals;
            substance.Flow = SubstanceFlow.Spills;
            substance.FallbackPreset = FoodHeapRenderer.HeapPreset.Powder;
            substance.InCookware = true;
            substance.UseProductColor = true;
            substance.CrystalSize = size;
            substance.CrystalDensity = density;
            substance.Jiggle = .05f;
            substance.FloorSlope = .56f;
            Undo.RecordObject(table, "Вид риса и специй");
            table.Products.RemoveAll(entry => entry.Product == product && entry.State == FoodState.None);
            table.Products.Insert(0, new FoodSubstanceTable.ByProduct
                { Product = product, State = FoodState.None, Substance = substance });
            EditorUtility.SetDirty(table);
            EditorUtility.SetDirty(substance);
        }

        private static NetworkObject MakeRiceBag(ProductDef rice, StringBuilder log)
        {
            Model art = RiceBagArt();
            GameObject root = MakePickable("PlovRiceBag", art.Mesh.bounds, "Interactable", .9f);
            try
            {
                AddModel(root.transform, "Мешок", art);
                GameObject grains = AddModel(root.transform, "Рис в горловине", RiceFillArt());
                var scoop = new SerializedObject(root.AddComponent<BulkSack>());
                scoop.FindProperty("_product").objectReferenceValue = rice;
                scoop.FindProperty("_state").intValue = (int)FoodState.Scooped;
                scoop.FindProperty("_supply").intValue = RiceStock;
                scoop.FindProperty("_infinite").boolValue = false;
                scoop.FindProperty("_showHeap").boolValue = false;
                scoop.FindProperty("_log").boolValue = false;
                scoop.ApplyModifiedPropertiesWithoutUndo();
                root.AddComponent<PickupItem>();
                var look = new SerializedObject(root.AddComponent<PlovRiceBagContents>());
                look.FindProperty("_grains").objectReferenceValue = grains;
                look.ApplyModifiedPropertiesWithoutUndo();
                return SavePrefab(root, log);
            }
            finally { Object.DestroyImmediate(root); }
        }

        private static NetworkObject MakeZiraJar(ProductDef zira, StringBuilder log)
        {
            Model art = ZiraJarArt();
            Bounds bounds = art.Mesh.bounds;
            Model lid = ZiraLidArt();
            bounds.Encapsulate(lid.Mesh.bounds);
            GameObject root = MakePickable("PlovZiraJar", bounds, "Interactable", .28f);
            try
            {
                AddModel(root.transform, "Банка", art);
                AddModel(root.transform, "Дозатор", lid);
                var mouth = new GameObject("Mouth").transform;
                mouth.SetParent(root.transform, false);
                mouth.localPosition = new Vector3(0f, .33f, 0f);
                mouth.localRotation = Quaternion.LookRotation(Vector3.up, Vector3.back);
                var shaker = new SerializedObject(root.AddComponent<PowderShakerItem>());
                shaker.FindProperty("_product").objectReferenceValue = zira;
                shaker.FindProperty("_capacity").intValue = ZiraStock;
                shaker.FindProperty("_portionsPerDose").intValue = 1;
                shaker.FindProperty("_infinite").boolValue = false;
                shaker.FindProperty("_manualShake").boolValue = false;
                shaker.FindProperty("_mouth").objectReferenceValue = mouth;
                shaker.FindProperty("_reach").floatValue = 4f;
                shaker.FindProperty("_log").boolValue = false;
                shaker.ApplyModifiedPropertiesWithoutUndo();
                return SavePrefab(root, log);
            }
            finally { Object.DestroyImmediate(root); }
        }

        private static NetworkObject MakeTailFat(ProductDef fat, StringBuilder log)
        {
            Model model = TailFatArt();
            NetworkObject slice = MakeFoodPiece("PlovTailFatSlice", fat, FatPerPiece / 3, FoodState.Pieces, model, log,
                root => root.transform.localScale = Vector3.one * .59f);
            return MakeFoodPiece("PlovTailFat", fat, FatPerPiece, FoodState.Raw, model, log, root =>
            {
                var cut = new SerializedObject(root.AddComponent<PlovFatCutter>());
                cut.FindProperty("_slice").objectReferenceValue = slice.GetComponent<FoodPiece>();
                cut.ApplyModifiedPropertiesWithoutUndo();
            });
        }

        private static NetworkObject MakeFoodPiece(string name, ProductDef product, int count,
            FoodState state, Model model, StringBuilder log, Action<GameObject> configure = null)
        {
            GameObject root = MakePickable(name, model.Mesh.bounds, "Food", count > 1 ? .55f : .22f);
            try
            {
                AddModel(root.transform, product.Title, model);
                var piece = new SerializedObject(root.AddComponent<FoodPiece>());
                piece.FindProperty("_product").objectReferenceValue = product;
                piece.FindProperty("_count").intValue = count;
                piece.FindProperty("_startState").intValue = (int)state;
                piece.FindProperty("_canPickup").boolValue = true;
                piece.ApplyModifiedPropertiesWithoutUndo();
                configure?.Invoke(root);
                return SavePrefab(root, log);
            }
            finally { Object.DestroyImmediate(root); }
        }

        private static GameObject MakePickable(string name, Bounds bounds, string layerName, float mass)
        {
            var root = new GameObject(name);
            int layer = LayerMask.NameToLayer(layerName);
            if (layer >= 0) root.layer = layer;
            var box = root.AddComponent<BoxCollider>();
            box.center = bounds.center;
            box.size = bounds.size;
            var body = root.AddComponent<Rigidbody>();
            body.mass = mass;
            body.angularDamping = 2.4f;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            root.AddComponent<NetworkObject>();
            var sync = new SerializedObject(root.AddComponent<NetworkTransform>());
            if (sync.FindProperty("_clientAuthoritative") is SerializedProperty mode)
            {
                mode.boolValue = true;
                sync.ApplyModifiedPropertiesWithoutUndo();
            }
            return root;
        }

        private static GameObject AddModel(Transform parent, string name, Model model)
        {
            var child = new GameObject(name) { layer = parent.gameObject.layer };
            child.transform.SetParent(parent, false);
            child.AddComponent<MeshFilter>().sharedMesh = model.Mesh;
            child.AddComponent<MeshRenderer>().sharedMaterials = model.Materials;
            return child;
        }

        private static NetworkObject SavePrefab(GameObject root, StringBuilder log)
        {
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, Root + "/" + root.name + ".prefab");
            if (prefab == null || !prefab.TryGetComponent(out NetworkObject net))
                throw new InvalidOperationException("Не сохранился сетевой префаб «" + root.name + "».");
            CatCooksShashlikMeat.SetHash(prefab, log);
            return net;
        }

        private static void EnsureDeliveryItem(SupplyCatalog catalog, ProductDef product, bool source,
            SupplyCategory category, params string[] fallbackPaths)
        {
            if (catalog.For(product).Exists(entry => entry.Source == source)) return;
            foreach (string path in fallbackPaths)
            {
                GameObject template = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (template == null || !template.TryGetComponent(out NetworkObject net)) continue;
                if (source)
                {
                    if (!template.TryGetComponent<BulkSack>(out _) && !template.TryGetComponent<PowderShakerItem>(out _)) continue;
                }
                else if (!template.TryGetComponent(out FoodPiece piece) || piece.Def == null || piece.Def.Id != product.Id) continue;
                Register(catalog, product, net, category, source);
                return;
            }
            if (!source && SupplyCatalog.FindPiecePrefab(product) is NetworkObject piecePrefab)
            {
                Register(catalog, product, piecePrefab, category);
                return;
            }
            throw new InvalidOperationException("В каталоге доставки нет рабочего префаба «" + product.Title + "».");
        }

        private static void Register(SupplyCatalog catalog, ProductDef product, NetworkObject prefab,
            SupplyCategory category, bool source = false)
        {
            catalog.Entries.RemoveAll(row => row != null && row.Product == product && row.Prefab == prefab);
            catalog.Entries.Insert(0, new SupplyCatalog.Entry
            {
                Product = product, Prefab = prefab, Source = source, Size = SupplyDelivery.MeasurePrefab(prefab.gameObject),
                Category = category, OverrideCategory = true
            });
        }

        private static SupplyPreset MakePreset(params SupplyPreset.Line[] lines)
        {
            const string path = PresetDir + "/Preset_Set3_Kazan_Plov.asset";
            var preset = AssetDatabase.LoadAssetAtPath<SupplyPreset>(path);
            if (preset == null)
            {
                preset = ScriptableObject.CreateInstance<SupplyPreset>();
                AssetDatabase.CreateAsset(preset, path);
            }
            Undo.RecordObject(preset, "Поставка плова");
            preset.Title = "Плов в казане";
            preset.Course = SupplyCourse.Hot;
            preset.BaseServings = Servings;
            preset.Portions = Servings;
            preset.InMenu = false;
            preset.ScaleTestByPlayers = false;
            preset.LimitedStock = true;
            preset.ReservePercent = 0;
            preset.Lines = new List<SupplyPreset.Line>(lines);
            EditorUtility.SetDirty(preset);
            return preset;
        }

        private static SupplyPreset.Line Line(ProductDef product, int amount, SupplyUnit unit, string note) =>
            new() { Product = product, Amount = amount, Unit = unit, Note = note };

        private static void ValidatePlan(SupplyPlan plan, SupplyPreset preset, NetworkObject riceBag,
            NetworkObject fatPiece, NetworkObject ziraJar, NetworkObject berries)
        {
            foreach (SupplyPreset.Line line in preset.Lines)
                if (!plan.Items.Exists(item => item.Product == line.Product && item.Prefab != null && !item.Bucket))
                    throw new InvalidOperationException("Проверь поставку «" + line.Product.Title + "».\n" + plan.Report());
            foreach (NetworkObject prefab in new[] { riceBag, fatPiece, ziraJar, berries })
                if (!plan.Items.Exists(item => item.Prefab == prefab))
                    throw new InvalidOperationException("В поставку не попал префаб «" + prefab.name + "».");
            if (!plan.Items.Exists(item => item.Prefab == riceBag && item.Stock == RiceStock) ||
                !plan.Items.Exists(item => item.Prefab == ziraJar && item.Stock == ZiraStock))
                throw new InvalidOperationException("Проверь конечный запас мешка риса и банки зиры.");
        }

        private static void EnsureFolder(string parent, string name)
        {
            if (!AssetDatabase.IsValidFolder(parent + "/" + name)) AssetDatabase.CreateFolder(parent, name);
        }
    }
}
#endif
