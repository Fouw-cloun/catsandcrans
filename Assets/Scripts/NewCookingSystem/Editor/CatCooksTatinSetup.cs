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
using Object = UnityEngine.Object;

namespace CatCooks.Food
{
    public static class CatCooksTatinSetup
    {
        private const string Title = "Тарт Татен";
        private const string Dir = "Assets/CatCooks/Food/Tatin";
        private const string Prefabs = Dir + "/Prefabs";
        private const string CatalogPath = "Assets/CatCooks/Supply/Resources/SupplyCatalog.asset";
        private const string PresetPath = "Assets/CatCooks/Supply/Presets/Preset_Set1_Tatin.asset";
        private const int Slices = 6, BaseCats = 40, Reserve = 10;
        private const float FlourPerCat = 1f, SugarPerCat = .5f, DoughButterPerFlour = .5f;
        private const float WaterPerFlour = .25f, CatsPerSaltDose = 12f;

        [MenuItem("CatCooks/Блюда/Тарт Татен/1. Яблоки, слайсы и доставка", false, 10)]
        public static void Setup()
        {
            var log = new StringBuilder();
            try
            {
                Build(log);
            }
            catch (Exception error)
            {
                log.AppendLine("✖ " + error.Message);
                Debug.LogException(error);
            }
            DS.Done("Тарт Татен — яблоки и доставка", log);
        }

        private static void Build(StringBuilder log)
        {
            ProductDef sugar = DS.Find("Сахар");
            ProductDef flour = DS.Find("Мука пшеничная") ?? DS.Find("Пшеничная мука") ?? DS.Find("Мука");
            ProductDef butter = DS.Find("Сливочное масло") ?? DS.Find("Масло сливочное");
            ProductDef salt = DS.Find("Соль") ?? DS.Find("Соль морская");
            ProductDef water = DS.Find("Вода");
            if (sugar == null || flour == null || butter == null || salt == null || water == null)
                throw new InvalidOperationException("В базе нужны сахар, пшеничная мука, сливочное масло, соль и вода.");

            SupplyCatalog catalog = AssetDatabase.LoadAssetAtPath<SupplyCatalog>(CatalogPath);
            FoodDatabase db = Object.FindFirstObjectByType<FoodDatabase>(FindObjectsInactive.Include);
            if (catalog == null || db == null)
                throw new InvalidOperationException("Открой кухонную сцену с FoodDatabase и настроенным каталогом доставки.");

            ProductDef apple = DS.Find("Яблоко") ?? DS.Find("Яблоки");
            FoodGroupDef group = apple != null ? apple.Group : null;
            if (group == null)
                group = (DS.Find("Груша") ?? DS.Find("Помидор") ?? DS.Find("Лук репчатый"))?.Group;
            if (group == null) throw new InvalidOperationException("В базе не найдена группа яблок или других овощей и фруктов.");

            EnsureFolder(Prefabs);
            string products = DS.ProductsDir();
            ushort next = (ushort)(DS.MaxId() + 1);
            if (apple == null) apple = DS.Ensure("Яблоко", group, new Color(.83f, .22f, .095f), .38f, false, products, ref next, log);
            if (apple.Group == null)
            {
                apple.Group = group;
                EditorUtility.SetDirty(apple);
            }
            ProductDef slice = DS.Ensure("Яблочный слайс", group, new Color(.97f, .85f, .57f), .32f, true, products, ref next, log);
            apple.Size = .38f * CatCooksTatinAppleArt.ModelScale;
            slice.Size = .32f * CatCooksTatinAppleArt.ModelScale;
            EditorUtility.SetDirty(apple);
            EditorUtility.SetDirty(slice);
            foreach (FoodState state in new[] { FoodState.Raw, FoodState.Washed, FoodState.Peeled, apple.StartState })
                DS.Rule(apple, state, FoodProcess.Cut, FoodState.Pieces, .42f, log);

            Material material = CatCooksTatinAppleArt.SurfaceMaterial(Dir);
            var remaining = new Mesh[Slices];
            var remainingColliders = new Mesh[Slices];
            var origins = new Vector3[Slices];
            var slices = new GameObject[Slices];
            for (int i = 0; i < Slices; i++)
            {
                float from = (Slices - i - 1) / (float)Slices;
                float to = (Slices - i) / (float)Slices;
                string sliceName = $"Apple_Slice_{i + 1}";
                Mesh cut = SaveMesh(sliceName + "_Surface", CatCooksTatinAppleArt.Build(from, to, true, out origins[i]));
                CatCooksTatinAppleArt.ValidateCutFaces(cut, from > 0f, to < 1f);
                Mesh hull = SaveMesh(sliceName + "_Collider", CatCooksTatinAppleArt.Collision(from, to, origins[i]));
                slices[i] = SavePrefab(sliceName, slice, FoodState.Pieces, cut, hull, material, log);

                float fraction = (i + 1) / (float)Slices;
                string remainingName = $"Apple_Remaining_{i + 1}";
                remaining[i] = SaveMesh(remainingName + "_Surface", CatCooksTatinAppleArt.Build(0f, fraction, false, out _));
                CatCooksTatinAppleArt.ValidateCutFaces(remaining[i], false, fraction < 1f);
                remainingColliders[i] = SaveMesh(remainingName + "_Collider",
                    CatCooksTatinAppleArt.Collision(0f, fraction, Vector3.zero));
            }

            GameObject whole = SavePrefab("Apple_Whole", apple, FoodState.Raw, remaining[Slices - 1],
                remainingColliders[Slices - 1], material, log, remaining, remainingColliders, origins, slices, slice);
            NetworkObject net = whole.GetComponent<NetworkObject>();
            Undo.RecordObject(catalog, "Add apples to delivery");
            // В ящик едет целое яблоко, слайсы появляются только при резке.
            catalog.Entries.RemoveAll(e => e != null && e.Prefab == net);
            catalog.Entries.Insert(0, new SupplyCatalog.Entry
            {
                Product = apple, Prefab = net, PortionsPerItem = Slices, Size = SupplyDelivery.MeasurePrefab(whole),
                Category = SupplyCategory.Fruits, OverrideCategory = true
            });
            EditorUtility.SetDirty(catalog);
            SupplyPreset preset = MakePreset(apple, sugar, flour, butter, salt);
            AssetDatabase.SaveAssets();
            db.CollectFromProject();
            EditorUtility.SetDirty(db);
            EditorSceneManager.MarkSceneDirty(db.gameObject.scene);
            CookRecipeBook.Reload();
            CatCooksShashlikMeat.RefreshNetworkPrefabs(log);

            foreach (int cats in new[] { 12, 20, 30, 40 })
            {
                SupplyPlan plan = SupplyPlanner.Plan(new[] { (preset, cats) }, catalog);
                log.AppendLine($"{cats} котов · {cats * TatinRules.ApplesPerCat} яблочных слайсов без запаса · {Mathf.CeilToInt(cats * FlourPerCat * WaterPerFlour)} порц. воды из шланга");
                log.AppendLine(plan.Report());
            }
            ConfigureScene(preset, log);
            log.AppendLine($"✔ Одно яблоко даёт {Slices} слайсов. Режь обычной пилой; последний слайс отделяется сам.");
            log.AppendLine($"✔ Яблоко {SupplyDelivery.MeasurePrefab(whole):F2} м · модель и округлый коллайдер увеличены в 1,5 раза.");
            log.AppendLine("✔ Проверены шесть ломтиков и остатки яблока: мякоть на срезах, одна текстура и один материал.");
            log.AppendLine("Доставка теста включает обычное сливочное масло. Замес песочного теста и выпечка будут на следующих этапах.");
            Selection.activeObject = preset;
        }

        private static GameObject SavePrefab(string name, ProductDef product, FoodState state, Mesh mesh, Mesh hull,
            Material material, StringBuilder log, Mesh[] remaining = null, Mesh[] remainingColliders = null,
            Vector3[] origins = null, GameObject[] slices = null, ProductDef sliceProduct = null)
        {
            var go = new GameObject(name);
            try
            {
                int layer = LayerMask.NameToLayer("Food");
                if (layer >= 0) go.layer = layer;
                var model = new GameObject("Apple Model");
                model.transform.SetParent(go.transform, false);
                model.transform.localScale = Vector3.one * CatCooksTatinAppleArt.ModelScale;
                model.layer = go.layer;
                model.AddComponent<MeshFilter>().sharedMesh = mesh;
                model.AddComponent<MeshRenderer>().sharedMaterials = new[] { material };
                MeshCollider collider = model.AddComponent<MeshCollider>();
                collider.convex = true;
                collider.sharedMesh = hull;
                collider.contactOffset = .006f;
                Rigidbody body = go.AddComponent<Rigidbody>();
                body.mass = remaining != null ? .67f : .11f;
                body.interpolation = RigidbodyInterpolation.Interpolate;
                body.linearDamping = .28f;
                body.angularDamping = 2.6f;
                body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
                go.AddComponent<NetworkObject>();
                go.AddComponent<NetworkTransform>();

                var food = new SerializedObject(go.AddComponent<FoodPiece>());
                DS.SetObj(food, "_product", product);
                DS.SetInt(food, "_count", remaining != null ? Slices : 1);
                DS.SetInt(food, "_startState", (int)state);
                food.ApplyModifiedPropertiesWithoutUndo();
                if (remaining != null)
                {
                    var slicer = new SerializedObject(go.AddComponent<FoodWholeSlicer>());
                    DS.SetObj(slicer, "_sliceProduct", sliceProduct);
                    DS.SetObj(slicer, "_model", model.transform);
                    DS.SetInt(slicer, "_sliceCount", Slices);
                    DS.SetF(slicer, "_secondsPerSlice", .42f);
                    DS.SetF(slicer, "_sliceImpulse", .14f);
                    slicer.FindProperty("_axis").vector3Value = Vector3.up;
                    slicer.FindProperty("_onlyPeeled").boolValue = false;
                    slicer.FindProperty("_orderedSlices").boolValue = true;
                    FillArray(slicer.FindProperty("_slicePrefabs"), slices);
                    FillArray(slicer.FindProperty("_lengthMeshes"), remaining);
                    FillArray(slicer.FindProperty("_lengthColliders"), remainingColliders);
                    SerializedProperty cutOrigins = slicer.FindProperty("_sliceOrigins");
                    cutOrigins.arraySize = origins.Length;
                    for (int i = 0; i < origins.Length; i++)
                        cutOrigins.GetArrayElementAtIndex(i).vector3Value = origins[i];
                    slicer.ApplyModifiedPropertiesWithoutUndo();
                }

                GameObject prefab = PrefabUtility.SaveAsPrefabAsset(go, $"{Prefabs}/{name}.prefab", out bool saved);
                if (!saved || prefab == null) throw new InvalidOperationException($"Не сохранился префаб «{name}».");
                var savedRenderer = prefab.GetComponentInChildren<MeshRenderer>();
                if (prefab.GetComponentInChildren<MeshFilter>()?.sharedMesh != mesh ||
                    savedRenderer == null || savedRenderer.sharedMaterials.Length != 1 || savedRenderer.sharedMaterial != material ||
                    prefab.GetComponentInChildren<MeshCollider>()?.sharedMesh != hull)
                    throw new InvalidOperationException($"Не обновилась модель или коллайдер в префабе «{name}».");
                CatCooksShashlikMeat.SetHash(prefab, log);
                return prefab;
            }
            finally { Object.DestroyImmediate(go); }

            static void FillArray(SerializedProperty target, Object[] items)
            {
                target.arraySize = items.Length;
                for (int i = 0; i < items.Length; i++)
                    target.GetArrayElementAtIndex(i).objectReferenceValue = items[i];
            }
        }

        private static SupplyPreset MakePreset(ProductDef apple, ProductDef sugar, ProductDef flour, ProductDef butter, ProductDef salt)
        {
            SupplyPreset preset = AssetDatabase.LoadAssetAtPath<SupplyPreset>(PresetPath);
            bool fresh = preset == null;
            if (fresh) preset = ScriptableObject.CreateInstance<SupplyPreset>();
            preset.Title = Title;
            preset.Course = SupplyCourse.Dessert;
            preset.IsDessert = true;
            preset.InMenu = true;
            preset.Portions = preset.BaseServings = BaseCats;
            preset.ReservePercent = Reserve;
            preset.LimitedStock = preset.ScaleTestByPlayers = true;
            float caramelButter = BaseCats * SugarPerCat * 2f * FoodUnits.Trowel / FoodUnits.Bucket;
            preset.Lines = new List<SupplyPreset.Line>
            {
                Line(apple, BaseCats * TatinRules.ApplesPerCat / (float)Slices, SupplyUnit.Pieces,
                    "Четыре слайса начинки на кота, шесть слайсов из яблока."),
                Line(sugar, BaseCats * SugarPerCat, SupplyUnit.Portions, "В карамель."),
                Line(flour, BaseCats * FlourPerCat, SupplyUnit.Portions, "Основа песочного теста."),
                Line(butter, caramelButter + BaseCats * FlourPerCat * DoughButterPerFlour,
                    SupplyUnit.Portions, "Для карамели и теста. Обычное масло."),
                Line(salt, BaseCats / CatsPerSaltDose, SupplyUnit.Portions, "Щепотка для песочного теста.")
            };
            if (fresh) AssetDatabase.CreateAsset(preset, PresetPath);
            else EditorUtility.SetDirty(preset);
            return preset;

            static SupplyPreset.Line Line(ProductDef product, float amount, SupplyUnit unit, string note) =>
                new SupplyPreset.Line { Product = product, Amount = amount, Unit = unit, Note = note };
        }

        private static void ConfigureScene(SupplyPreset preset, StringBuilder log)
        {
            SupplyDelivery delivery = Object.FindFirstObjectByType<SupplyDelivery>(FindObjectsInactive.Include);
            if (delivery == null)
            {
                log.AppendLine("⚠ В текущей сцене нет Supply Delivery. Пресет Тарта Татена создан.");
                return;
            }

            SupplyPresetEditor.SetOnDelivery(delivery, "_presets", preset, true);
            SupplyPresetEditor.SetOnDelivery(delivery, "_testPreset", preset, false);
            var so = new SerializedObject(delivery);
            so.FindProperty("_forceDessert").stringValue = Title;
            SerializedProperty only = so.FindProperty("_onlyDishes");
            bool listed = false;
            for (int i = 0; i < only.arraySize; i++)
                if (only.GetArrayElementAtIndex(i).stringValue == Title) listed = true;
            if (only.arraySize > 0 && !listed)
            {
                int i = only.arraySize;
                only.arraySize++;
                only.GetArrayElementAtIndex(i).stringValue = Title;
            }
            so.ApplyModifiedProperties();
            EditorSceneManager.MarkSceneDirty(delivery.gameObject.scene);
            log.AppendLine("✔ Home добавляет продукты тарта к ужину. End у хоста привозит только набор тарта по числу котов. Сохрани сцену.");
        }

        private static Mesh SaveMesh(string name, Mesh mesh)
        {
            mesh.name = name;
            string path = $"{Dir}/{name}.asset";
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(mesh, path);
                return mesh;
            }
            // Перезаписываем слоты геометрии в существующем ассете, сохраняя ссылки из префабов.
            existing.Clear(false);
            existing.indexFormat = mesh.indexFormat;
            existing.vertices = mesh.vertices;
            Vector3[] normals = mesh.normals;
            Vector2[] uv = mesh.uv;
            if (normals.Length > 0) existing.normals = normals;
            if (uv.Length > 0) existing.uv = uv;
            existing.subMeshCount = mesh.subMeshCount;
            for (int i = 0; i < mesh.subMeshCount; i++)
                existing.SetTriangles(mesh.GetTriangles(i), i, false);
            existing.bounds = mesh.bounds;
            EditorUtility.SetDirty(existing);
            Object.DestroyImmediate(mesh);
            return existing;
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            int slash = path.LastIndexOf('/');
            string parent = path.Substring(0, slash);
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, path.Substring(slash + 1));
        }
    }
}
#endif
