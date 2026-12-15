#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using CatCooks.Food.Supply;
using CatCooks.Food.SupplyEditor;
using FishNet.Component.Transforming;
using FishNet.Object;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using DS = CatCooks.Food.CatCooksDessertSetup;
using K = CatCooks.Food.CookRecipeBook.Kvass;
using Object = UnityEngine.Object;

namespace CatCooks.Food
{
    public static class CatCooksKvassSetup
    {
        private const string Root = "Assets/CatCooks/Food/Kvass";
        private const string BaseFoods = "Assets/Scripts/NewCookingSystem/baseproductprefabs";
        private const string LoafPath = BaseFoods + "/Bread_Loaf.prefab";
        private const string BaguettePath = BaseFoods + "/Bread_Baguette.prefab";
        private const string CatalogPath = "Assets/CatCooks/Supply/Resources/SupplyCatalog.asset";
        private const string PresetPath = "Assets/CatCooks/Supply/Presets/Preset_Set1_Kvass.asset";
        private const string ShashlikPresetPath = "Assets/CatCooks/Supply/Presets/Preset_Set1_Shashlik.asset";
        private const int BaseCats = 40, Reserve = 10;

        [MenuItem("CatCooks/Блюда/Напитки/Квас/1. Ломти хлеба и сухари", priority = 376)]
        public static void SetupBread()
        {
            var log = new StringBuilder();
            ProductDef loaf = DS.Find(K.Loaf), baguette = DS.Find(K.Baguette);
            GameObject loafPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(LoafPath);
            GameObject baguettePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(BaguettePath);
            if (loaf == null || baguette == null || loafPrefab == null || baguettePrefab == null ||
                loafPrefab.GetComponent<FoodPiece>() == null || baguettePrefab.GetComponent<FoodPiece>() == null)
            {
                DS.Done("Квас — хлеб", log.AppendLine("✖ Нужны существующие продукты и префабы «Буханка» и «Багет»."));
                return;
            }

            try
            {
                EnsureFolder(Root);
                EnableSourceMeshes(loafPrefab);
                EnableSourceMeshes(baguettePrefab);
                CatCooksKvassBreadArt.Materials art = CatCooksKvassBreadArt.CreateMaterials(Root);
                ConfigureBread(LoafPath, loaf, false, art, log);
                ConfigureBread(BaguettePath, baguette, true, art, log);
                AssetDatabase.SaveAssets();
                RefreshDatabase(log);
                CatCooksShashlikMeat.RefreshNetworkPrefabs(log);
                log.AppendLine($"При рабочем жаре: {K.DrySeconds:0} с до сухарей, ещё {K.BurnSeconds:0} с до сгорания.");
                log.AppendLine("Оба крайних ломтя с внешней стороны покрыты коркой. Срез и мякиш остаются видны после выпечки.");
                log.AppendLine($"Одна буханка или багет = {K.BreadPortions} порций сухарей, один ломоть = одна порция.");
            }
            catch (Exception error)
            {
                log.AppendLine("✖ " + error.Message);
                Debug.LogException(error);
            }
            DS.Done("Квас — хлеб", log);
        }

        [MenuItem("CatCooks/Блюда/Напитки/Квас/2. Замес, подсказки и доставка (End)", priority = 377)]
        public static void SetupMixAndDelivery()
        {
            var log = new StringBuilder();
            ProductDef water = DS.Find("Вода"), sugar = DS.Find("Сахар"), yeast = DS.Find(K.Yeast);
            ProductDef loaf = DS.Find(K.Loaf), baguette = DS.Find(K.Baguette);
            GameObject loafPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(LoafPath);
            GameObject baguettePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(BaguettePath);
            SupplyCatalog catalog = AssetDatabase.LoadAssetAtPath<SupplyCatalog>(CatalogPath);
            if (water == null || sugar == null || yeast == null || loaf == null || baguette == null || catalog == null ||
                loaf.Group == null || water.Group == null || loafPrefab == null || baguettePrefab == null ||
                loafPrefab.GetComponent<FoodWholeSlicer>() == null || baguettePrefab.GetComponent<FoodWholeSlicer>() == null)
            {
                DS.Done("Квас — замес и доставка", log.AppendLine("✖ Проверь этап 1, каталог доставки и продукты: вода, сахар, дрожжи."));
                return;
            }
            string productDir = DS.ProductsDir();
            ushort next = (ushort)(DS.MaxId() + 1);
            DS.Ensure(K.Rusks, loaf.Group, new Color(0.64f, 0.35f, 0.14f), 0.08f, true, productDir, ref next, log);
            ProductDef wort = DS.Ensure(K.Wort, water.Group, new Color(0.56f, 0.25f, 0.07f), 0.05f, true, productDir, ref next, log);
            ProductDef bad = DS.Ensure(K.BadWort, water.Group, new Color(0.36f, 0.20f, 0.09f), 0.05f, true, productDir, ref next, log);
            EnsureLiquidSlop(water, productDir, ref next, log);
            foreach (ProductDef liquid in new[] { wort, bad })
            {
                liquid.Solid = false;
                EditorUtility.SetDirty(liquid);
            }
            RegisterBread(catalog, loaf, loafPrefab);
            RegisterBread(catalog, baguette, baguettePrefab);
            EditorUtility.SetDirty(catalog);
            SupplyPreset preset = MakePreset(loaf, sugar, yeast);
            SupplyPreset shashlik = AssetDatabase.LoadAssetAtPath<SupplyPreset>(ShashlikPresetPath);
            if (shashlik == null)
                log.AppendLine("⚠ Пресет шашлыка не найден. Для поставки вместе с шашлыком сначала запусти «Шашлык → 2», затем это меню.");
            else
            {
                // Пока квас на этапе сусла, его продукты приезжают вместе с горячим.
                if (shashlik.Sides == null) shashlik.Sides = new List<SupplyPreset>();
                if (!shashlik.Sides.Contains(preset))
                {
                    shashlik.Sides.Add(preset);
                    EditorUtility.SetDirty(shashlik);
                }
                log.AppendLine("✔ Home и автоматическая поставка шашлычной смены включают продукты кваса.");
            }
            AssetDatabase.SaveAssets();
            RefreshDatabase(log);

            SupplyDelivery delivery = Object.FindFirstObjectByType<SupplyDelivery>(FindObjectsInactive.Include);
            if (delivery == null) log.AppendLine("⚠ В сцене нет Supply Delivery. Пресет создан, назначь его в Test Preset кухонной сцены.");
            else
            {
                SupplyPresetEditor.SetOnDelivery(delivery, "_presets", preset, true);
                SupplyPresetEditor.SetOnDelivery(delivery, "_testPreset", preset, false);
                log.AppendLine("✔ End у хоста привозит набор кваса по числу игроков. Сохрани сцену.");
            }
            foreach (int cats in new[] { 12, 20, 30, 40 })
            {
                log.AppendLine($"\nНа {cats} котов:");
                SupplyPlan plan = SupplyPlanner.Plan(new List<(SupplyPreset, int)> { (preset, cats) }, catalog);
                foreach (SupplyPlanLine line in plan.Lines)
                    log.AppendLine($"  {line.Product.Title}: {line.NeedRounded} {(line.Pieces ? "шт." : "порц.")} — {line.Problem ?? line.Via}");
                if (shashlik != null)
                {
                    SupplyPlan dinner = SupplyPlanner.Plan(new List<(SupplyPreset, int)> { (shashlik, cats) }, catalog);
                    SupplyPlanLine bread = dinner.Lines.Find(line => line.Product == loaf && line.Pieces && line.Dishes.Contains(preset.Title));
                    log.AppendLine(bread != null && bread.Problem == null
                        ? $"  ✔ В общей поставке (Home): {loaf.Title} ×{bread.NeedRounded} — {bread.Via}"
                        : "  ✖ В общей поставке (Home) нет префаба буханки для кваса.");
                }
            }
            log.AppendLine("\nВоду для кваса набери из шланга. Пробный замес: 1 ведро воды, 4 порции сухарей, 1 мастерок сахара, 1 доза дрожжей.");
            log.AppendLine("Сравнение целой буханки с шестью ломтями: на 6 порций сухарей нужно 30 порций воды, 3 сахара и 2 дозы дрожжей.");
            log.AppendLine($"Сухари + вода дадут облачко рецепта. Включи барабан на {K.MixSeconds:0} с — получится сусло.");
            DS.Done("Квас — замес и доставка", log);
        }

        [MenuItem("CatCooks/Блюда/Напитки/Квас/3. Брожение и выдержка", priority = 378)]
        public static void SetupFermentation()
        {
            var log = new StringBuilder();
            ProductDef loaf = DS.Find(K.Loaf), baguette = DS.Find(K.Baguette), wort = DS.Find(K.Wort);
            if (loaf == null || baguette == null || wort == null || wort.Group == null || DS.Find(K.BadWort) == null)
            {
                DS.Done("Квас — брожение", log.AppendLine("✖ Сначала настрой хлеб и замес (этапы 1 и 2)."));
                return;
            }

            string dir = DS.ProductsDir();
            ushort next = (ushort)(DS.MaxId() + 1);
            foreach (var (title, color) in new[]
            {
                (K.Fermented, new Color(.53f, .25f, .095f)),
                (K.BadFermented, new Color(.36f, .20f, .105f)),
                (K.Title, new Color(.145f, .061f, .029f)),
                (K.BadDrink, new Color(.135f, .069f, .044f)),
            })
            {
                ProductDef liquid = DS.Ensure(title, wort.Group, color, 0.05f, true, dir, ref next, log);
                liquid.Solid = false;
                liquid.BaseColor = color;
                EditorUtility.SetDirty(liquid);
            }

            ConfigureBreadTiming(loaf, log);
            ConfigureBreadTiming(baguette, log);
            AssetDatabase.SaveAssets();
            RefreshDatabase(log);

            foreach (CCConcreteTruckVehicle truck in Object.FindObjectsByType<CCConcreteTruckVehicle>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (truck.cookware == null || !truck.cookware.TryGetComponent<MixerFoam>(out _) ||
                    !truck.cookware.TryGetComponent<CookwareHeat>(out _))
                    log.AppendLine($"⚠ «{truck.name}»: настроить крышку и нагрев через меню «Морс → 4».");
            }
            log.AppendLine($"✔ Хлеб: {K.DrySeconds:0} с до сухарей и ещё {K.BurnSeconds:0} с до сгорания.");
            log.AppendLine($"Сусло: закрыть крышку (F), крутить и подогреть до {K.FermentMinC:0}–{K.FermentMaxC:0} °C на {K.FermentSeconds:0} с.");
            log.AppendLine($"Остановить барабан, убрать горелку, дать остыть до {K.RestMaxC:0} °C и выдержать {K.RestSeconds:0} с. Готовый квас разлить через жёлоб.");
            DS.Done("Квас — брожение", log);
        }

        [MenuItem("CatCooks/Блюда/Напитки/Квас/4. Жидкая бурда и цвет кваса", priority = 379)]
        public static void SetupLiquidSlop()
        {
            var log = new StringBuilder();
            ProductDef water = DS.Find("Вода");
            if (water == null || water.Group == null)
            {
                DS.Done("Жидкая бурда", log.AppendLine("✖ В базе нет воды с группой жидкостей."));
                return;
            }

            ushort next = (ushort)(DS.MaxId() + 1);
            EnsureLiquidSlop(water, DS.ProductsDir(), ref next, log);
            foreach (var (title, tint) in new[]
            {
                (K.Title, new Color(.145f, .061f, .029f)),
                (K.BadDrink, new Color(.135f, .069f, .044f)),
            })
            {
                ProductDef drink = DS.Find(title);
                if (drink == null) continue;
                drink.BaseColor = tint;
                EditorUtility.SetDirty(drink);
            }
            AssetDatabase.SaveAssets();
            RefreshDatabase(log);
            log.AppendLine("Сохрани сцену. Испорченный напиток можно слить через жёлоб в тару или на пол.");
            DS.Done("Жидкая бурда", log);
        }

        private static void EnsureLiquidSlop(ProductDef water, string dir, ref ushort next, StringBuilder log)
        {
            var tint = new Color(.27f, .205f, .098f);
            ProductDef slop = DS.Ensure(CookRecipeBook.LiquidSlop, water.Group, tint, .05f, true, dir, ref next, log);
            slop.Group = water.Group;
            slop.BaseColor = tint;
            slop.Solid = false;
            EditorUtility.SetDirty(slop);
        }

        private static void ConfigureBread(string prefabPath, ProductDef product, bool round, CatCooksKvassBreadArt.Materials art, StringBuilder log)
        {
            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                string stem = round ? "Baguette" : "Loaf";
                MeshFilter filter = root.GetComponent<MeshFilter>();
                MeshRenderer renderer = root.GetComponent<MeshRenderer>();
                Mesh full = filter != null ? filter.sharedMesh : null;
                if (full == null || renderer == null)
                {
                    var combine = new List<CombineInstance>();
                    var sources = new List<MeshRenderer>();
                    foreach (MeshFilter child in root.GetComponentsInChildren<MeshFilter>())
                    {
                        MeshRenderer part = child.GetComponent<MeshRenderer>();
                        Mesh model = child.sharedMesh;
                        if (child.transform == root.transform || part == null || !part.enabled || model == null) continue;
                        if (!model.isReadable) throw new InvalidOperationException($"У меша «{model.name}» выключен Read/Write.");
                        for (int i = 0; i < model.subMeshCount; i++)
                            combine.Add(new CombineInstance { mesh = model, subMeshIndex = i, transform = root.transform.worldToLocalMatrix * child.transform.localToWorldMatrix });
                        sources.Add(part);
                    }
                    if (combine.Count == 0) throw new InvalidOperationException($"У префаба «{root.name}» нет меша хлеба.");
                    var merged = new Mesh { name = stem + "ForSlicing", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                    merged.CombineMeshes(combine.ToArray(), false, true);
                    merged.RecalculateBounds();
                    full = StoreMesh(merged, $"{Root}/{stem}ForSlicing.asset");
                    filter = DS.Need<MeshFilter>(root);
                    renderer = DS.Need<MeshRenderer>(root);
                    filter.sharedMesh = full;
                    foreach (MeshRenderer part in sources) part.enabled = false;
                }
                if (full.isReadable)
                {
                    full.RecalculateTangents();
                    EditorUtility.SetDirty(full);
                }
                Bounds bounds = full.bounds;
                Vector3 axis = bounds.size.x >= bounds.size.z ? Vector3.right : Vector3.forward;
                GameObject slice = MakeSlice(root, product, stem + "Slice", bounds, axis, round, 0, art, log);
                GameObject first = MakeSlice(root, product, stem + "HeelFirst", bounds, axis, round, 1, art, log);
                GameObject last = MakeSlice(root, product, stem + "HeelLast", bounds, axis, round, -1, art, log);
                FoodWholeSlicer slicer = DS.Need<FoodWholeSlicer>(root);
                slicer.EditorSetup(new[] { slice }, root.transform, K.BreadPortions);
                var serialized = new SerializedObject(slicer);
                serialized.FindProperty("_onlyPeeled").boolValue = false;
                serialized.FindProperty("_keepWholeCount").boolValue = true;
                serialized.FindProperty("_axis").vector3Value = axis;
                serialized.FindProperty("_firstSlicePrefab").objectReferenceValue = first;
                serialized.FindProperty("_lastSlicePrefab").objectReferenceValue = last;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                SetBreadLook(root, filter, renderer, full.subMeshCount, art);

                GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                if (saved == null) throw new InvalidOperationException($"Не сохранился префаб {prefabPath}.");
                CatCooksShashlikMeat.SetHash(saved, log);
                DS.Rule(product, FoodState.Baked, FoodProcess.Cut, FoodState.Pieces, 0f, log);
                DS.Rule(product, FoodState.Dried, FoodProcess.Cut, FoodState.Dried, 0f, log);
                DS.Rule(product, FoodState.Burnt, FoodProcess.Cut, FoodState.Burnt, 0f, log);
                ConfigureBreadTiming(product, log);
                log.AppendLine($"✔ «{product.Title}»: {K.BreadPortions} {(round ? "круглых" : "квадратных")} ломтей, подпекание в любом виде.");
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        private static void ConfigureBreadTiming(ProductDef product, StringBuilder log)
        {
            SetBakeRule(product, FoodState.Baked, FoodState.Dried, K.DrySeconds, log);
            SetBakeRule(product, FoodState.Pieces, FoodState.Dried, K.DrySeconds, log);
            SetBakeRule(product, FoodState.Dried, FoodState.Burnt, K.BurnSeconds, log);
        }

        private static void SetBakeRule(ProductDef product, FoodState from, FoodState to, float seconds, StringBuilder log)
        {
            DS.Rule(product, from, FoodProcess.Bake, to, seconds, log);
            int i = product.Overrides.FindIndex(rule => rule.From == from && rule.Process == FoodProcess.Bake);
            FoodRule bake = product.Overrides[i];
            if (Mathf.Approximately(bake.Seconds, seconds)) return;
            bake.Seconds = seconds;
            product.Overrides[i] = bake;
            EditorUtility.SetDirty(product);
        }

        private static GameObject MakeSlice(GameObject parentBread, ProductDef product, string name, Bounds bounds, Vector3 axis,
            bool round, int heel, CatCooksKvassBreadArt.Materials art, StringBuilder log)
        {
            Mesh mesh = StoreMesh(CatCooksKvassBreadArt.SliceMesh(bounds, axis, round, name, heel), $"{Root}/{name}.asset");
            var go = new GameObject(name) { layer = parentBread.layer };
            try
            {
                go.transform.localScale = parentBread.transform.localScale;
                var filter = go.AddComponent<MeshFilter>(); filter.sharedMesh = mesh;
                var renderer = go.AddComponent<MeshRenderer>();
                var collider = go.AddComponent<BoxCollider>(); collider.center = mesh.bounds.center; collider.size = mesh.bounds.size;
                Rigidbody body = go.AddComponent<Rigidbody>();
                Rigidbody wholeBody = parentBread.GetComponent<Rigidbody>();
                body.mass = wholeBody != null ? Mathf.Max(0.06f, wholeBody.mass / K.BreadPortions) : 0.12f;
                go.AddComponent<NetworkObject>();
                go.AddComponent<NetworkTransform>();
                var piece = new SerializedObject(go.AddComponent<FoodPiece>());
                piece.FindProperty("_product").objectReferenceValue = product;
                piece.FindProperty("_count").intValue = 1;
                piece.FindProperty("_startState").intValue = (int)FoodState.Pieces;
                piece.ApplyModifiedPropertiesWithoutUndo();
                SetBreadLook(go, filter, renderer, 0, art);
                GameObject saved = PrefabUtility.SaveAsPrefabAsset(go, $"{Root}/{name}.prefab");
                if (saved == null) throw new InvalidOperationException($"Не сохранился префаб ломтя {name}.");
                CatCooksShashlikMeat.SetHash(saved, log);
                return saved;
            }
            finally { Object.DestroyImmediate(go); }
        }

        private static void SetBreadLook(GameObject go, MeshFilter filter, MeshRenderer renderer,
            int wholeCrustSlots, CatCooksKvassBreadArt.Materials art)
        {
            FoodStateVisual previous = go.GetComponent<FoodStateVisual>();
            if (previous != null) previous.enabled = false;
            KvassBreadLook look = DS.Need<KvassBreadLook>(go);
            look.EditorSetup(filter, renderer, wholeCrustSlots, art.Fresh, art.Toasted, art.Burnt);
            EditorUtility.SetDirty(look);
        }

        private static void RegisterBread(SupplyCatalog catalog, ProductDef product, GameObject prefab)
        {
            NetworkObject net = prefab.GetComponent<NetworkObject>();
            if (net == null) throw new InvalidOperationException($"У «{prefab.name}» нет NetworkObject.");
            SupplyCatalog.Entry entry = catalog.Entries.Find(e => e != null && e.Product == product && e.Prefab == net && !e.Source);
            if (entry == null)
            {
                entry = new SupplyCatalog.Entry { Product = product, Prefab = net };
                catalog.Entries.Insert(0, entry);
            }
            else
            {
                catalog.Entries.Remove(entry);
                catalog.Entries.Insert(0, entry);
            }
            entry.Size = SupplyDelivery.MeasurePrefab(prefab);
            entry.PortionsPerItem = 1;
        }

        private static SupplyPreset MakePreset(ProductDef loaf, ProductDef sugar, ProductDef yeast)
        {
            SupplyPreset preset = AssetDatabase.LoadAssetAtPath<SupplyPreset>(PresetPath);
            bool fresh = preset == null;
            if (fresh) preset = ScriptableObject.CreateInstance<SupplyPreset>();
            float waterPortions = BaseCats * K.MugPortions;
            preset.Title = K.Title;
            preset.Course = SupplyCourse.Drink;
            preset.IsDessert = false;
            preset.InMenu = false;
            preset.Portions = BaseCats;
            preset.BaseServings = BaseCats;
            preset.ReservePercent = Reserve;
            preset.LimitedStock = true;
            preset.ScaleTestByPlayers = true;
            preset.Lines = new List<SupplyPreset.Line>
            {
                new SupplyPreset.Line { Product = loaf, Amount = waterPortions * K.RusksPerWater / K.BreadPortions, Unit = SupplyUnit.Pieces, Note = "Одна буханка даёт шесть порций сухарей." },
                new SupplyPreset.Line { Product = sugar, Amount = waterPortions * K.SugarPerWater, Unit = SupplyUnit.Portions, Note = "Один мастерок на ведро воды." },
                new SupplyPreset.Line { Product = yeast, Amount = waterPortions * K.YeastPerWater, Unit = SupplyUnit.Portions, Note = "Одна доза на ведро воды." },
            };
            if (fresh) AssetDatabase.CreateAsset(preset, PresetPath);
            else EditorUtility.SetDirty(preset);
            return preset;
        }

        private static void RefreshDatabase(StringBuilder log)
        {
            FoodDatabase db = Object.FindFirstObjectByType<FoodDatabase>(FindObjectsInactive.Include);
            if (db == null) { log.AppendLine("⚠ Открой кухонную сцену с FoodDatabase, чтобы собрать базу продуктов."); return; }
            db.CollectFromProject();
            EditorUtility.SetDirty(db);
            EditorSceneManager.MarkSceneDirty(db.gameObject.scene);
            CookRecipeBook.Reload();
        }

        private static void EnableSourceMeshes(GameObject prefab)
        {
            var paths = new HashSet<string>();
            foreach (MeshFilter filter in prefab.GetComponentsInChildren<MeshFilter>(true))
                if (filter.sharedMesh != null && !filter.sharedMesh.isReadable) paths.Add(AssetDatabase.GetAssetPath(filter.sharedMesh));
            foreach (string path in paths)
                if (AssetImporter.GetAtPath(path) is ModelImporter importer) { importer.isReadable = true; importer.SaveAndReimport(); }
        }

        private static Mesh StoreMesh(Mesh mesh, string path)
        {
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing == null) { AssetDatabase.CreateAsset(mesh, path); return mesh; }
            EditorUtility.CopySerialized(mesh, existing);
            EditorUtility.SetDirty(existing);
            Object.DestroyImmediate(mesh);
            return existing;
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            int split = path.LastIndexOf('/');
            string parent = path.Substring(0, split);
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, path.Substring(split + 1));
        }
    }
}
#endif
