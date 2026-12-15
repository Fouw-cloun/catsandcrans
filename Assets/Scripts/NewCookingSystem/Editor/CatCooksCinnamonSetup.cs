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
using Object = UnityEngine.Object;

namespace CatCooks.Food
{
    internal static class CatCooksCinnamonSetup
    {
        private const string Root = "Assets/CatCooks/Food/Churros";
        private const string Art = Root + "/Cinnamon";
        private const string SpicePresetPath = "Assets/CatCooks/Supply/Presets/Preset_Set2_Friture_Cinnamon.asset";

        [MenuItem("CatCooks/Блюда/Чуррос/3. Корица", false, 30)]
        private static void Install()
        {
            try
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode)
                    throw new InvalidOperationException("Останови Play Mode.");
                FoodDatabase db = Object.FindFirstObjectByType<FoodDatabase>(FindObjectsInactive.Include);
                if (db == null) throw new InvalidOperationException("Открой кухонную сцену с FoodDatabase.");
                SupplyPreset dough = AssetDatabase.LoadAssetAtPath<SupplyPreset>(CatCooksChurrosStages.PresetPath);
                if (dough == null) throw new InvalidOperationException("Сначала выполни «Чуррос → 1б. Поставка для теста».");
                SupplyDelivery delivery = CatCooksChurrosStages.FindDelivery(db.gameObject.scene);
                var catalog = delivery != null ? new SerializedObject(delivery).FindProperty("_catalog").objectReferenceValue as SupplyCatalog : null;
                if (catalog == null) catalog = SupplyCatalog.Instance;
                if (catalog == null) throw new InvalidOperationException("Не найден каталог доставки.");
                FoodSubstanceTable substances = FoodSubstanceTable.Instance;
                if (substances == null) throw new InvalidOperationException("Не найдена таблица веществ FoodSubstances.");
                FoodHeap heap = substances.FloorHeapPrefab;
                if (heap == null)
                    heap = AssetDatabase.LoadAssetAtPath<GameObject>(
                        "Assets/Scripts/instruments/Измельчительикучки/truha.prefab")?.GetComponent<FoodHeap>();
                if (heap == null) throw new InvalidOperationException("Не найден префаб кучки FoodHeap.");

                ProductDef spice = CatCooksDessertSetup.Find("Перец чёрный");
                if (spice == null) spice = CatCooksDessertSetup.Find("Паприка");
                if (spice == null) spice = CatCooksDessertSetup.Find("Соль");
                FoodGroupDef spiceGroup = spice != null ? spice.Group : null;
                if (spiceGroup == null) throw new InvalidOperationException("Добавь базовые специи в базу продуктов.");
                int freeId = CatCooksDessertSetup.MaxId() + 1;
                if (freeId >= ushort.MaxValue) throw new InvalidOperationException("Нет свободных Id продуктов.");
                ushort next = (ushort)freeId;
                var log = new StringBuilder("[Чуррос] Корица");
                if (!AssetDatabase.IsValidFolder(Art)) AssetDatabase.CreateFolder(Root, "Cinnamon");
                string productDir = CatCooksDessertSetup.ProductsDir();
                ProductDef stick = CatCooksDessertSetup.Ensure(CinnamonStick.StickTitle, spiceGroup,
                    new Color(.52f, .25f, .12f), .55f, false, productDir, ref next, log);
                ProductDef powder = CatCooksDessertSetup.Ensure(CinnamonStick.PowderTitle, spiceGroup,
                    new Color(.60f, .31f, .15f), .16f, true, productDir, ref next, log);
                stick.Solid = true;
                powder.Solid = false;
                EditorUtility.SetDirty(stick);
                EditorUtility.SetDirty(powder);
                ConfigurePowder(substances, powder);

                var mesh = SaveBarkMesh();
                Material bark = BarkMaterial("M_CinnamonBark", new Color(.72f, .40f, .22f),
                    new Color(.27f, .098f, .037f), false);
                Material cut = BarkMaterial("M_CinnamonEnds", new Color(.90f, .61f, .34f),
                    new Color(.37f, .16f, .061f), true);
                GameObject prefab = MakePrefab(stick, powder, heap, mesh, bark, cut, log);
                ConfigureSupply(catalog, dough, stick, prefab.GetComponent<NetworkObject>());
                AssetDatabase.SaveAssets();
                db.CollectFromProject();
                EditorUtility.SetDirty(db);
                EditorSceneManager.MarkSceneDirty(db.gameObject.scene);
                FoodSubstanceTable.Reload();
                CatCooksShashlikMeat.RefreshNetworkPrefabs(log);
                EditorGUIUtility.PingObject(prefab);
                log.AppendLine("\nПалочки добавлены в ящик специй набора «Фритюр» по Home и Page Down.");
                log.AppendLine($"Положи палочку на стол или в сухую тару и ударь кувалдой. Выход · {CinnamonStick.DosesPerStick} дозы.");
                Debug.Log(log.ToString(), prefab);
            }
            catch (Exception error)
            {
                Debug.LogError("[Чуррос] " + error);
            }
        }

        private static void ConfigurePowder(FoodSubstanceTable table, ProductDef powder)
        {
            const string path = Art + "/Substance_CinnamonPowder.asset";
            FoodSubstance substance = AssetDatabase.LoadAssetAtPath<FoodSubstance>(path);
            if (substance == null)
            {
                substance = ScriptableObject.CreateInstance<FoodSubstance>();
                AssetDatabase.CreateAsset(substance, path);
            }
            substance.Title = CinnamonStick.PowderTitle;
            substance.Look = SubstanceLook.Powder;
            substance.Flow = SubstanceFlow.Spills;
            substance.FallbackPreset = FoodHeapRenderer.HeapPreset.Powder;
            substance.UseProductColor = true;
            substance.DustOnScoop = true;
            substance.DustAmount = .72f;
            substance.FloorSlope = .52f;
            substance.Wonky = .34f;
            EditorUtility.SetDirty(substance);

            Undo.RecordObject(table, "Добавить вид молотой корицы");
            table.Products.RemoveAll(row => row.Product == powder);
            table.Products.Insert(0, new FoodSubstanceTable.ByProduct
            {
                Product = powder, State = FoodState.None, Substance = substance
            });
            EditorUtility.SetDirty(table);
        }

        private static void ConfigureSupply(SupplyCatalog catalog, SupplyPreset dough, ProductDef stick, NetworkObject prefab)
        {
            Undo.RecordObject(catalog, "Добавить палочки корицы в каталог");
            catalog.Entries.RemoveAll(row => row != null && row.Product == stick && row.Prefab == prefab);
            catalog.Entries.Insert(0, new SupplyCatalog.Entry
            {
                Product = stick,
                Prefab = prefab,
                Source = false,
                OnPallet = false,
                PortionsPerItem = 1,
                OverrideCategory = true,
                Category = SupplyCategory.Spices,
                Size = SupplyDelivery.MeasurePrefab(prefab.gameObject)
            });
            EditorUtility.SetDirty(catalog);

            SupplyPreset supply = AssetDatabase.LoadAssetAtPath<SupplyPreset>(SpicePresetPath);
            if (supply == null)
            {
                supply = ScriptableObject.CreateInstance<SupplyPreset>();
                AssetDatabase.CreateAsset(supply, SpicePresetPath);
            }
            Undo.RecordObject(supply, "Обновить поставку корицы");
            supply.Title = "Корица для чуррос";
            supply.Course = SupplyCourse.Dessert;
            supply.InMenu = false;
            supply.Portions = dough.Portions;
            supply.BaseServings = dough.BaseServings;
            supply.ReservePercent = 0;
            supply.LimitedStock = true;
            supply.ScaleTestByPlayers = false;
            supply.Lines = new List<SupplyPreset.Line>
            {
                new() { Product = stick, Amount = 1f, Unit = SupplyUnit.Pieces,
                    Note = $"Одна палочка на замес, после дробления · {CinnamonStick.DosesPerStick} дозы." }
            };
            EditorUtility.SetDirty(supply);

            Undo.RecordObject(dough, "Добавить корицу к поставке теста");
            dough.Sides ??= new List<SupplyPreset>();
            if (!dough.Sides.Contains(supply)) dough.Sides.Add(supply);
            EditorUtility.SetDirty(dough);
        }

        private static GameObject MakePrefab(ProductDef stick, ProductDef powder, FoodHeap heap, Mesh mesh,
            Material bark, Material cut, StringBuilder log)
        {
            const string path = Art + "/CinnamonStick.prefab";
            GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            GameObject root = existing != null ? PrefabUtility.LoadPrefabContents(path) : new GameObject("CinnamonStick");
            try
            {
                int foodLayer = LayerMask.NameToLayer("Food");
                if (foodLayer >= 0) root.layer = foodLayer;
                if (!root.TryGetComponent(out MeshFilter filter)) filter = root.AddComponent<MeshFilter>();
                filter.sharedMesh = mesh;
                if (!root.TryGetComponent(out MeshRenderer renderer)) renderer = root.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = new[] { bark, cut };

                if (!root.TryGetComponent(out BoxCollider box)) box = root.AddComponent<BoxCollider>();
                box.center = mesh.bounds.center;
                box.size = mesh.bounds.size;
                if (!root.TryGetComponent(out Rigidbody body)) body = root.AddComponent<Rigidbody>();
                body.mass = .62f;
                body.angularDamping = 2.1f;
                body.interpolation = RigidbodyInterpolation.Interpolate;
                body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;

                if (root.GetComponent<NetworkObject>() == null) root.AddComponent<NetworkObject>();
                if (root.GetComponent<NetworkTransform>() == null) root.AddComponent<NetworkTransform>();
                if (!root.TryGetComponent(out FoodPiece piece)) piece = root.AddComponent<FoodPiece>();
                var food = new SerializedObject(piece);
                CatCooksDessertSetup.SetObj(food, "_product", stick);
                CatCooksDessertSetup.SetInt(food, "_count", 1);
                CatCooksDessertSetup.SetInt(food, "_startState", (int)FoodState.Raw);
                food.FindProperty("_canPickup").boolValue = true;
                food.ApplyModifiedPropertiesWithoutUndo();
                if (!root.TryGetComponent(out CinnamonStick cinnamon)) cinnamon = root.AddComponent<CinnamonStick>();
                var component = new SerializedObject(cinnamon);
                component.FindProperty("_powder").objectReferenceValue = powder;
                component.FindProperty("_heapPrefab").objectReferenceValue = heap;
                component.ApplyModifiedPropertiesWithoutUndo();

                GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
                if (prefab == null) throw new InvalidOperationException("Не удалось сохранить префаб корицы.");
                CatCooksShashlikMeat.SetHash(prefab, log);
                return prefab;
            }
            finally
            {
                if (existing != null) PrefabUtility.UnloadPrefabContents(root);
                else Object.DestroyImmediate(root);
            }
        }

        private static Mesh SaveBarkMesh()
        {
            const string path = Art + "/CinnamonBark.asset";
            Mesh mesh = CinnamonBarkMesh.Build();
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing == null) { AssetDatabase.CreateAsset(mesh, path); return mesh; }
            EditorUtility.CopySerialized(mesh, existing);
            Object.DestroyImmediate(mesh);
            return existing;
        }

        private static Material BarkMaterial(string name, Color light, Color dark, bool ends)
        {
            string path = Art + "/" + name + ".mat";
            Material old = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (old != null) return old;
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            if (lit == null) throw new InvalidOperationException("Не найден URP Lit.");

            const int width = 256, height = 128;
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, true)
            {
                name = name + " Color", filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp
            };
            var pixels = new Color32[width * height];
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                float u = x / (float)(width - 1), v = y / (float)(height - 1);
                float vein = Mathf.PerlinNoise(u * (ends ? 27f : 5f) + 17f, v * 34f + 8.9f);
                float grain = Mathf.PerlinNoise(u * 62f + 43f, v * 73f + 4.3f);
                float fiber = Mathf.Pow(.5f + .5f * Mathf.Sin(v * 106f + vein * 2.7f + u * 9f), 3f);
                float tint = vein * .5f + grain * .12f + fiber * (ends ? .23f : .31f);
                pixels[y * width + x] = Color.Lerp(light, dark, tint);
            }
            texture.SetPixels32(pixels);
            texture.Apply(true);
            AssetDatabase.CreateAsset(texture, Art + "/" + name + "_Color.asset");

            var mat = new Material(lit) { name = name };
            mat.SetTexture("_BaseMap", texture);
            mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_Smoothness", ends ? .20f : .24f);
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }
    }
}
#endif
