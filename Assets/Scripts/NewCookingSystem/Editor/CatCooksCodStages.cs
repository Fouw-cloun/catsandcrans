#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using CatCooks.Food.Supply;
using FishNet.Component.Transforming;
using FishNet.Object;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using DS = CatCooks.Food.CatCooksDessertSetup;
using Object = UnityEngine.Object;

namespace CatCooks.Food
{
    public static class CatCooksCodStages
    {
        private const string Menu = "CatCooks/Фиш энд чипс/";
        private const string Root = "Assets/CatCooks/Food/Resources/Cod";
        private const string CatalogPath = "Assets/CatCooks/Supply/Resources/SupplyCatalog.asset";
        private const string PresetDir = "Assets/CatCooks/Supply/Presets";
        private const string CodPresetPath = PresetDir + "/Preset_Set2_Friture_Cod.asset";

        [MenuItem("CatCooks/Блюда/Фиш энд чипс/1. Треска, разделка и доставка", false, 10)]
        private static void Whole() => Run(log =>
        {
            FoodDatabase db = Object.FindFirstObjectByType<FoodDatabase>(FindObjectsInactive.Include);
            SupplyDelivery delivery = FindSceneDelivery();
            SupplyCatalog catalog = ResolveCatalog(delivery);
            if (db == null || catalog == null)
                throw new InvalidOperationException("Открой кухонную сцену с FoodDatabase и каталогом доставки.");
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(Root + "/CodFood.shader");
            Texture2D batterMap = AssetDatabase.LoadAssetAtPath<Texture2D>(Root + "/CodBatter_2K.png");
            Texture2D crustMap = AssetDatabase.LoadAssetAtPath<Texture2D>(Root + "/CodCrust_2K.png");
            if (shader == null || batterMap == null || crustMap == null)
                throw new InvalidOperationException("Распакуй папку Assets из патча целиком.");
            ConfigureTile(batterMap);
            ConfigureTile(crustMap);
            CodAssets a = GetAssets(true);
            a.Flour = Required("Мука пшеничная", "Пшеничная мука", "Мука");
            a.Water = Required("Вода");
            a.Salt = Required("Соль", "Соль морская");
            a.Oil = Required("Масло подсолнечное", "Подсолнечное масло", "Масло растительное", "Растительное масло");
            a.Sauce = Required("Вустерский соус");
            var fishGroup = (DS.Find("Треска") ?? DS.Find("Корейка") ?? DS.Find("Говядина") ?? DS.Find("Свиная шея"))?.Group ?? a.Flour.Group;
            ushort next = (ushort)(DS.MaxId() + 1);
            string products = DS.ProductsDir();
            a.WholeProduct = DS.Ensure("Треска целая", fishGroup, new Color(.37f,.52f,.42f), .38f, false, products, ref next, log);
            a.FilletProduct = DS.Ensure("Треска в кляре", fishGroup, new Color(.96f,.71f,.38f), .40f, true, products, ref next, log);
            a.Batter = DS.Ensure("Рыбный кляр", a.Water.Group, new Color(.99f,.85f,.55f), .34f, true, products, ref next, log);
            a.ToughBatter = DS.Ensure("Рыбный кляр тягучий", a.Water.Group, new Color(.90f,.71f,.43f), .34f, true, products, ref next, log);
            a.BatterSurface = Look("M_CodBatterVat", 7, shader, batterMap);
            a.FilletLooks = new[]
            {
                Look("M_CodRaw", 0, shader), Look("M_CodFlour", 1, shader), Look("M_CodCoated", 2, shader, batterMap),
                Look("M_CodGolden", 3, shader, crustMap), Look("M_CodBurnt", 4, shader, crustMap)
            };

            a.FilletPrefab = Prefab<CodFillet>("Cod_Fillet", SaveMesh("Cod_FilletMesh", CodMeshAuthoring.Fillet()),
                a.FilletLooks[0], log, a.FilletProduct);
            a.WholePrefab = Prefab<CodWhole>("Cod_Whole", SaveMesh("Cod_WholeMesh", CodMeshAuthoring.Whole()),
                Look("M_CodSkin", 5, shader), log);
            a.FramePrefab = Prefab<CodWhole>("Cod_Frame", SaveMesh("Cod_FrameMesh", CodMeshAuthoring.Frame()),
                Look("M_CodBones", 6, shader), log, frame: true);
            RegisterFish(a, catalog);
            ConfigureDinnerDelivery(a, delivery, catalog, log);
            EditorUtility.SetDirty(a);
            AssetDatabase.SaveAssets();
            db.CollectFromProject();
            MarkScene(db);
            CookRecipeBook.Reload();
            CatCooksShashlikMeat.RefreshNetworkPrefabs(log);
            log.AppendLine("После доставки рыба распрыгивается. Наведи лопату на живую треску и нажми ЛКМ. Пила даёт два филе и остов.");
        });

        [MenuItem("CatCooks/Блюда/Фиш энд чипс/1б. Доставка набора Фритюр", false, 15)]
        private static void DinnerDelivery() => Run(log =>
        {
            SupplyDelivery delivery = FindSceneDelivery();
            if (delivery == null)
                throw new InvalidOperationException("Открой кухонную сцену с SupplyDelivery или выдели этот объект.");
            var a = GetAssets();
            SupplyCatalog catalog = ResolveCatalog(delivery);
            if (catalog == null) throw new InvalidOperationException("Не найден каталог доставки.");
            RegisterFish(a, catalog);
            ConfigureDinnerDelivery(a, delivery, catalog, log);
            AssetDatabase.SaveAssets();
        });

        [MenuItem("CatCooks/Блюда/Фиш энд чипс/2. Кляр и обмакивание клещами", false, 20)]
        private static void Batter() => Run(log =>
        {
            GetAssets();
            Cookware vessel = SelectedVessel();
            if (vessel.GetComponent<CookwareLiquidVisual>() == null && vessel.GetComponentInChildren<CookwareLiquidVisual>(true) == null)
                throw new InvalidOperationException("Выдели широкую тару с визуалом жидкости, например корыто.");
            if (vessel.GetComponent<CodOilPan>() != null)
                throw new InvalidOperationException("Для кляра выбери отдельную тару.");
            MarkScene(vessel.GetComponent<CodBatterVat>() ?? Undo.AddComponent<CodBatterVat>(vessel.gameObject));
            log.AppendLine($"Кляр настроен на «{vessel.name}».");
            log.AppendLine($"Кляр: {CodBatterVat.BaseFlour} порц. муки, {CodBatterVat.WaterFor(CodBatterVat.BaseFlour)} порц. обычной воды и 1–2 дозы соли. Мешай около 4,5 с.");
            log.AppendLine($"Для обвалки насыпь отдельно чистую муку: {CodBatterVat.FlourPerFillet} порц. на филе.");
            int withTip = 0;
            foreach (TongsItem tongs in Object.FindObjectsByType<TongsItem>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (tongs.gameObject.scene != vessel.gameObject.scene) continue;
                var tip = new SerializedObject(tongs).FindProperty("_tip").objectReferenceValue as Transform;
                if (tip != null || tongs.transform.Find("Tip") != null) withTip++;
            }
            log.AppendLine(withTip > 0 ? $"Клещи с Tip в этой сцене: {withTip}. Подойдут уже установленные." :
                "У клещей в этой сцене проверь TongsItem и ссылку Tip.");
            log.AppendLine("Сырое филе можно взять руками через F. Для обработки возьми его ПКМ клещами.");
            log.AppendLine("ЛКМ по муке, ЛКМ по кляру, поводить клещами и ЛКМ поднять.");
        });

        [MenuItem("CatCooks/Блюда/Фиш энд чипс/3. Жарка на сковороде", false, 30)]
        private static void Pan() => Run(log =>
        {
            GetAssets();
            Cookware pan = SelectedVessel();
            if (pan.Def.HeatProcess != FoodProcess.Fry && !pan.Def.Title.ToLowerInvariant().Contains("сковород"))
                throw new InvalidOperationException("Выдели большую сковороду с Cookware.");
            if (pan.GetComponent<CodBatterVat>() != null)
                throw new InvalidOperationException("Освободи эту тару или выбери другую сковороду.");
            if (pan.GetComponentInChildren<CookwareLiquidVisual>(true) == null)
                throw new InvalidOperationException("Для уровня масла нужен CookwareLiquidVisual на сковороде.");
            if (pan.GetComponent<CookwareHeat>() == null) Undo.AddComponent<CookwareHeat>(pan.gameObject);
            MarkScene(pan.GetComponent<CodOilPan>() ?? Undo.AddComponent<CodOilPan>(pan.gameObject));
            int minimum = CodOilPan.MinimumOilFor(pan.Def.Capacity);
            log.AppendLine($"Масло на «{pan.name}»: минимум {FoodUnits.Describe(minimum, CookUnit.Bucket)}. Бутылка масла даёт до ведра за ПКМ.");
            log.AppendLine($"На 12 филе доставка рассчитает {CodOilPan.DeliveryBuckets(minimum, 12)} вед. с запасом на брызги.");
            log.AppendLine($"Цель {CodOilPan.TargetFrom:0}–{CodOilPan.TargetTo:0} °C, около 15 с. ЛКМ клещами опустить. ПКМ по филе вынуть.");
        });

        [MenuItem("CatCooks/Блюда/Фиш энд чипс/4. Подача и оценка", false, 40)]
        private static void Serving() => Run(log =>
        {
            CodAssets a = GetAssets();
            a.ServingEnabled = true;
            EditorUtility.SetDirty(a);
            AssetDatabase.SaveAssets();
            log.AppendLine("ЛКМ клещами по пустой обеденной тарелке — выложить. ПКМ бутылкой вустерского соуса — добавить дозу. Коты оценивают треску отдельно.");
        });

        private static CodAssets GetAssets(bool create = false)
        {
            const string path = Root + "/CodAssets.asset";
            CodAssets a = AssetDatabase.LoadAssetAtPath<CodAssets>(path);
            if (a != null && (create || a.WholePrefab != null && a.FilletPrefab != null)) return a;
            if (!create) throw new InvalidOperationException("Сначала выполни этап 1.");
            a = ScriptableObject.CreateInstance<CodAssets>();
            AssetDatabase.CreateAsset(a, path);
            return a;
        }

        private static Cookware SelectedVessel()
        {
            var vessel = Selection.activeGameObject != null ? Selection.activeGameObject.GetComponentInParent<Cookware>() : null;
            if (vessel == null || vessel.Def == null) throw new InvalidOperationException("Выдели нужную тару в Hierarchy.");
            return vessel;
        }

        private static ProductDef Required(params string[] names)
        {
            foreach (string name in names)
            {
                ProductDef product = DS.Find(name);
                if (product != null) return product;
            }
            throw new InvalidOperationException("В базе нет продукта «" + names[0] + "».");
        }

        private static void ConfigureTile(Texture2D tile)
        {
            var importer = (TextureImporter)AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(tile));
            if (importer.wrapMode == TextureWrapMode.Repeat && importer.mipmapEnabled &&
                importer.maxTextureSize == 2048 && importer.filterMode == FilterMode.Trilinear) return;
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.mipmapEnabled = true;
            importer.maxTextureSize = 2048;
            importer.filterMode = FilterMode.Trilinear;
            importer.SaveAndReimport();
        }

        private static Material Look(string name, int style, Shader shader, Texture2D texture = null)
        {
            string path = Root + "/" + name + ".mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, path);
            }
            material.shader = shader;
            material.SetFloat("_FishStyle", style);
            if (texture != null) material.SetTexture("_FishTex", texture);
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Mesh SaveMesh(string name, Mesh mesh)
        {
            string path = Root + "/" + name + ".asset";
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing == null) { AssetDatabase.CreateAsset(mesh, path); return mesh; }
            EditorUtility.CopySerialized(mesh, existing);
            Object.DestroyImmediate(mesh);
            return existing;
        }

        private static T Prefab<T>(string name, Mesh mesh, Material material, StringBuilder log,
            ProductDef product = null, bool frame = false) where T : NetworkBehaviour
        {
            string path = Root + "/" + name + ".prefab";
            T existing = AssetDatabase.LoadAssetAtPath<GameObject>(path)?.GetComponent<T>();
            if (existing != null)
            {
                CatCooksShashlikMeat.SetHash(existing.gameObject, log);
                return existing;
            }
            var root = new GameObject(name);
            try
            {
                int foodLayer = LayerMask.NameToLayer("Food");
                if (foodLayer >= 0) root.layer = foodLayer;
                var visual = new GameObject("Model");
                visual.transform.SetParent(root.transform, false);
                visual.AddComponent<MeshFilter>().sharedMesh = mesh;
                visual.AddComponent<MeshRenderer>().sharedMaterial = material;
                BoxCollider collider = root.AddComponent<BoxCollider>();
                collider.center = mesh.bounds.center;
                collider.size = mesh.bounds.size;
                Rigidbody body = root.AddComponent<Rigidbody>();
                body.mass = product != null ? 3f : frame ? 1f : 7f;
                body.interpolation = RigidbodyInterpolation.Interpolate;
                body.angularDamping = 2.8f;
                body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
                root.AddComponent<NetworkObject>();
                root.AddComponent<NetworkTransform>();
                if (product != null)
                {
                    var food = new SerializedObject(root.AddComponent<FoodPiece>());
                    DS.SetObj(food, "_product", product);
                    DS.SetInt(food, "_count", 1);
                    DS.SetInt(food, "_startState", (int)FoodState.Raw);
                    food.FindProperty("_canPickup").boolValue = true;
                    food.ApplyModifiedPropertiesWithoutUndo();
                }
                var component = root.AddComponent<T>();
                if (frame)
                {
                    var so = new SerializedObject(component);
                    so.FindProperty("_frame").boolValue = true;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
                GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
                if (prefab == null) throw new InvalidOperationException("Не удалось создать префаб " + name);
                CatCooksShashlikMeat.SetHash(prefab, log);
                return prefab.GetComponent<T>();
            }
            finally { Object.DestroyImmediate(root); }
        }

        private static void RegisterFish(CodAssets a, SupplyCatalog catalog)
        {
            NetworkObject prefab = a.WholePrefab.GetComponent<NetworkObject>();
            Undo.RecordObject(catalog, "Треска в доставке");
            catalog.Entries.RemoveAll(e => e != null && e.Prefab == prefab);
            catalog.Entries.Insert(0, new SupplyCatalog.Entry
            {
                Product = a.WholeProduct, Prefab = prefab, PortionsPerItem = 2,
                Category = SupplyCategory.Seafood, OverrideCategory = true,
                Size = SupplyDelivery.MeasurePrefab(prefab.gameObject)
            });
            EditorUtility.SetDirty(catalog);
        }

        private static void ConfigureDinnerDelivery(CodAssets a, SupplyDelivery delivery, SupplyCatalog catalog, StringBuilder log)
        {
            if (!AssetDatabase.IsValidFolder(PresetDir)) AssetDatabase.CreateFolder("Assets/CatCooks/Supply", "Presets");
            const int batch = CodBatterVat.BaseFlour;
            var hot = SetPreset(CodPresetPath, "Треска в кляре", batch,
                new SupplyPreset.Line { Product = a.WholeProduct, Amount = batch / 2, Unit = SupplyUnit.Pieces, Note = "Два филе из одной рыбы." },
                new SupplyPreset.Line { Product = a.Flour, Amount = batch + batch * CodBatterVat.FlourPerFillet, Unit = SupplyUnit.Portions, Note = "Поровну в кляр и на обвалку." },
                new SupplyPreset.Line { Product = a.Water, Amount = CodBatterVat.WaterFor(batch), Unit = SupplyUnit.Portions, Note = "Обычная вода в кляр." },
                new SupplyPreset.Line { Product = a.Salt, Amount = CodBatterVat.SaltFor(batch), Unit = SupplyUnit.Portions },
                new SupplyPreset.Line { Product = a.Sauce, Amount = batch, Unit = SupplyUnit.Portions, Note = "По желанию при подаче." });

            var oil = SetPreset(PresetDir + "/Preset_Set2_Friture_Oil.asset", "Масло на сковороду", 1,
                new SupplyPreset.Line { Product = a.Oil, Amount = FoodUnits.Bucket, Unit = SupplyUnit.Portions,
                    Note = "Доставка считает запас по вместимости сковороды и числу филе." });

            if (delivery != null)
            {
                var set = delivery.GetComponent<CodDinnerDelivery>() ?? Undo.AddComponent<CodDinnerDelivery>(delivery.gameObject);
                var fields = new SerializedObject(set);
                fields.FindProperty("_useForNormalDelivery").boolValue = true;
                fields.FindProperty("_hot").objectReferenceValue = hot;
                fields.FindProperty("_oil").objectReferenceValue = oil;
                fields.ApplyModifiedProperties();
                MarkScene(set);
                log.AppendLine($"«{delivery.name}»: треска приезжает при старте и по Home. Ctrl+Home — прежнее меню. Page Down — отдельно «Фритюр».");
                if (!delivery.isActiveAndEnabled)
                    log.AppendLine("Объект доставки выключен. Для проверки включи его в сцене.");

                var regular = new SerializedObject(delivery);
                var test = regular.FindProperty("_testPreset");
                var legacy = AssetDatabase.LoadAssetAtPath<SupplyPreset>(Root + "/Preset_CodTest.asset");
                if (legacy != null && test.objectReferenceValue == legacy)
                    log.AppendLine("В v210 End был назначен на треску. При необходимости верни прежний пресет в SupplyDelivery → Test Preset. Старые ассеты сохранены.");
            }
            else log.AppendLine("Пресеты созданы. Открой кухонную сцену с SupplyDelivery и повтори пункт 1б.");

            int minimum = 0;
            foreach (CodOilPan pan in Object.FindObjectsByType<CodOilPan>(FindObjectsSortMode.None))
            {
                if (!pan.isActiveAndEnabled || (delivery != null && pan.gameObject.scene != delivery.gameObject.scene)) continue;
                var cookware = pan.GetComponent<Cookware>();
                if (cookware != null && cookware.Def != null)
                    minimum = Mathf.Max(minimum, CodOilPan.MinimumOilFor(cookware.Def.Capacity));
            }
            if (minimum == 0) minimum = CodOilPan.DefaultLargePanOilMinimum;
            log.AppendLine(SupplyPlanner.Plan(new[] { (hot, batch), (oil, CodOilPan.DeliveryBuckets(minimum, batch)) }, catalog).Report());
        }

        internal static void ConfigureChipsDelivery(ProductDef potato, StringBuilder log)
        {
            SupplyDelivery delivery = FindSceneDelivery();
            SupplyCatalog catalog = ResolveCatalog(delivery);
            var assets = AssetDatabase.LoadAssetAtPath<CodAssets>(Root + "/CodAssets.asset");
            if (delivery == null || catalog == null || assets == null || assets.WholeProduct == null ||
                assets.Water == null || assets.Salt == null || assets.Oil == null)
            {
                log.AppendLine("Для поставки картошки нужна кухня с SupplyDelivery и настроенным первым этапом Фиш энд чипс.");
                return;
            }
            if (!EnsurePotatoCrateEntry(catalog, potato, log)) return;

            var hot = AssetDatabase.LoadAssetAtPath<SupplyPreset>(CodPresetPath);
            var set = delivery.GetComponent<CodDinnerDelivery>();
            if (hot == null || set == null ||
                new SerializedObject(set).FindProperty("_hot").objectReferenceValue != hot)
            {
                ConfigureDinnerDelivery(assets, delivery, catalog, log);
                hot = AssetDatabase.LoadAssetAtPath<SupplyPreset>(CodPresetPath);
            }

            const int batch = FriesRecipe.BaseCats;
            var chips = SetPreset(PresetDir + "/Preset_Set2_Friture_Chips.asset", "Картофель фри", batch,
                new SupplyPreset.Line { Product = potato, Amount = batch * FriesRecipe.PotatoesPerCat,
                    Unit = SupplyUnit.Pieces, Note = "По две целые картофелины на каждого кота." },
                new SupplyPreset.Line { Product = assets.Salt, Amount = batch * FriesRecipe.SaltPerServing,
                    Unit = SupplyUnit.Portions, Note = "По одной дозе на тарелку." },
                new SupplyPreset.Line { Product = assets.Oil, Amount = 2 * FoodUnits.Bucket,
                    Unit = SupplyUnit.Portions, Note = "Два дополнительных ведра к маслу для трески." });
            Undo.RecordObject(hot, "Подключить картофель к поставке Фритюр");
            hot.Sides ??= new List<SupplyPreset>();
            if (!hot.Sides.Contains(chips)) hot.Sides.Add(chips);
            EditorUtility.SetDirty(hot);
            log.AppendLine("Картофель фри подключён к поставке «Фритюр» по Home и Page Down.");
            log.AppendLine(SupplyPlanner.Plan(new[] { (chips, batch) }, catalog).Report());
        }

        private static bool EnsurePotatoCrateEntry(SupplyCatalog catalog, ProductDef potato, StringBuilder log)
        {
            var entry = catalog.For(potato).Find(e => !e.Source);
            if (entry != null && !entry.OnPallet && SupplyCrate.FitsEmpty(entry.Size, catalog.CrateInner) &&
                HasPotato(entry.Prefab))
            {
                log.AppendLine($"Картофель в ящиках · {entry.Prefab.name} из каталога.");
                return true;
            }

            const string path = "Assets/Scripts/NewCookingSystem/baseproductprefabs/Kartoshka.prefab";
            NetworkObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path)?.GetComponent<NetworkObject>();
            if (!HasPotato(prefab))
            {
                log.AppendLine("Для картофельной поставки нужен сетевой префаб целого картофеля · Kartoshka.prefab.");
                return false;
            }
            Vector3 size = SupplyDelivery.MeasurePrefab(prefab.gameObject);
            if (!SupplyCrate.FitsEmpty(size, catalog.CrateInner))
            {
                log.AppendLine("Картофель не помещается ни в один ящик текущего каталога доставки.");
                return false;
            }
            Undo.RecordObject(catalog, "Картофель в овощном ящике");
            catalog.Entries.Insert(0, new SupplyCatalog.Entry
            {
                Product = potato, Prefab = prefab, Size = size,
                OverrideCategory = true, Category = SupplyCategory.Vegetables
            });
            EditorUtility.SetDirty(catalog);
            CatCooksShashlikMeat.SetHash(prefab.gameObject, log);
            return true;

            bool HasPotato(NetworkObject source) =>
                source != null && source.TryGetComponent(out FoodPiece piece) &&
                new SerializedObject(piece).FindProperty("_product").objectReferenceValue == potato;
        }

        private static SupplyDelivery FindSceneDelivery()
        {
            SupplyDelivery selected = Selection.activeGameObject != null ?
                Selection.activeGameObject.GetComponentInParent<SupplyDelivery>() : null;
            if (selected != null && selected.gameObject.scene.IsValid()) return selected;

            var scene = SceneManager.GetActiveScene();
            SupplyDelivery fallback = null;
            foreach (var delivery in Object.FindObjectsByType<SupplyDelivery>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (delivery.gameObject.scene != scene) continue;
                if (delivery.isActiveAndEnabled) return delivery;
                fallback ??= delivery;
            }
            return fallback;
        }

        private static SupplyCatalog ResolveCatalog(SupplyDelivery delivery)
        {
            SupplyCatalog assigned = delivery != null
                ? new SerializedObject(delivery).FindProperty("_catalog").objectReferenceValue as SupplyCatalog
                : null;
            return assigned != null ? assigned : AssetDatabase.LoadAssetAtPath<SupplyCatalog>(CatalogPath);
        }

        private static SupplyPreset SetPreset(string path, string title, int servings, params SupplyPreset.Line[] lines)
        {
            var preset = AssetDatabase.LoadAssetAtPath<SupplyPreset>(path);
            if (preset == null)
            {
                preset = ScriptableObject.CreateInstance<SupplyPreset>();
                AssetDatabase.CreateAsset(preset, path);
            }
            preset.Title = title;
            preset.Course = SupplyCourse.Hot;
            preset.Portions = preset.BaseServings = servings;
            preset.LimitedStock = true;
            preset.ScaleTestByPlayers = false;
            preset.InMenu = false;
            preset.ReservePercent = 0;
            preset.Lines = new List<SupplyPreset.Line>(lines);
            EditorUtility.SetDirty(preset);
            return preset;
        }

        private static void Run(Action<StringBuilder> action)
        {
            var log = new StringBuilder("[CatCooks · Треска в кляре]\n");
            try { action(log); Debug.Log(log.AppendLine("Сохрани сцену.").ToString()); }
            catch (Exception ex) { Debug.LogError(log.AppendLine(ex.Message).ToString()); }
        }

        private static void MarkScene(Component component)
        {
            EditorUtility.SetDirty(component);
            if (PrefabUtility.IsPartOfPrefabInstance(component))
                PrefabUtility.RecordPrefabInstancePropertyModifications(component);
            EditorSceneManager.MarkSceneDirty(component.gameObject.scene);
        }
    }
}
#endif
