#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using CatCooks.Food.Supply;
using FishNet.Object;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CatCooks.Food
{
    internal static class SherbetDeliverySetup
    {
        private const string PresetPath = "Assets/CatCooks/Supply/Presets/Preset_Day_PomegranateSherbet.asset";
        private const string SupplyBucketPath = "Assets/CatCooks/Supply/Products/SupplyBucket.prefab";
        private const string HoneyJarPath = "Assets/CatCooks/Supply/Products/Med_LiquidDoseJarItem.prefab";

        [InitializeOnLoadMethod]
        private static void SchedulePreparedBundle() => EditorApplication.delayCall += LinkPreparedBundle;

        private static void LinkPreparedBundle()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            SupplyPreset sherbet = AssetDatabase.LoadAssetAtPath<SupplyPreset>(PresetPath);
            if (!HasCurrentIngredients(sherbet) || !sherbet.InMenu) return;

            SupplyDelivery[] deliveries = UnityEngine.Object.FindObjectsByType<SupplyDelivery>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (deliveries.Length == 0) return;
            List<SupplyCatalog> catalogs = Catalogs(deliveries);
            if (catalogs.Count == 0) return;
            var request = new List<(SupplyPreset preset, int portions)> { (sherbet, sherbet.Portions) };
            foreach (SupplyCatalog catalog in catalogs)
            {
                SupplyPlan plan = SupplyPlanner.Plan(request, catalog);
                if (plan.Lines.Count != sherbet.Lines.Count || plan.Lines.Exists(line => line.Problem != null || line.Items <= 0)) return;
            }
            var log = new StringBuilder("[Шербет] Обновление поставки плова\n");
            List<SupplyPreset> orders = RegisterScenes(deliveries, sherbet, false, log);
            if (orders.Count == 0) return;
            Report(catalogs, orders, sherbet, log);
            AssetDatabase.SaveAssets();
            Debug.Log(log.AppendLine("Сохрани игровую сцену, если она помечена изменённой.").ToString());
        }

        [MenuItem("CatCooks/Блюда/Шербет/Привезти плов и шербет сейчас")]
        private static void DeliverNow()
        {
            SupplyDelivery delivery = SupplyDelivery.Instance;
            SupplyPreset sherbet = AssetDatabase.LoadAssetAtPath<SupplyPreset>(PresetPath);
            if (!EditorApplication.isPlaying || delivery == null || !delivery.IsServerInitialized || !HasCurrentIngredients(sherbet))
            {
                Debug.LogWarning("[Шербет] Сначала настрой поставку в игровой сцене, затем запусти хост.");
                return;
            }

            SupplyPreset order = HasSherbet(delivery.Hot, sherbet) ? delivery.Hot : FindPlov(new SerializedObject(delivery), false);
            if (!HasSherbet(order, sherbet))
            {
                Debug.LogWarning("[Шербет] Выйди из Play Mode и запусти «Добавить шербет к поставке плова».");
                return;
            }

            int servings = Mathf.Max(1, delivery.Cats > 0 ? delivery.Cats : delivery.CatsToFeed());
            delivery.ServerDeliverPresets(new List<(SupplyPreset preset, int portions)> { (order, servings) },
                SupplyDelivery.LocalPlayer());
        }

        private static string Key(string title) => (title ?? "").Trim().ToLowerInvariant().Replace('ё', 'е');

        private static bool HasCurrentIngredients(SupplyPreset sherbet) =>
            sherbet != null && sherbet.Lines != null && sherbet.Lines.Count == 3 &&
            !sherbet.Lines.Exists(line => line == null || line.Product == null) &&
            sherbet.Lines.Exists(line => line.Unit == SupplyUnit.Pieces && Key(line.Product.Title).Contains("кориц"));

        internal static ProductDef FindStock(string kind)
        {
            ProductDef fallback = null;
            foreach (string guid in AssetDatabase.FindAssets("t:ProductDef"))
            {
                ProductDef product = AssetDatabase.LoadAssetAtPath<ProductDef>(AssetDatabase.GUIDToAssetPath(guid));
                if (product == null || product.Id == 0) continue;
                string name = Key(product.Title);
                if (name == kind) return product;
                if (kind == "корица молотая" && name.Contains("кориц") &&
                    (name.Contains("молот") || name.Contains("порош") || name.Contains("пыл") ||
                     name.Contains("терт") || name.Contains("дроб")))
                    fallback ??= product;
            }
            return fallback;
        }

        internal static List<SupplyCatalog> Catalogs(IEnumerable<SupplyDelivery> deliveries)
        {
            var catalogs = new List<SupplyCatalog>();
            SupplyCatalog shared = SupplyCatalog.Instance;
            if (shared != null) catalogs.Add(shared);
            foreach (SupplyDelivery delivery in deliveries)
            {
                SerializedProperty field = new SerializedObject(delivery).FindProperty("_catalog");
                if (field?.objectReferenceValue is SupplyCatalog catalog && !catalogs.Contains(catalog))
                    catalogs.Add(catalog);
            }
            return catalogs;
        }

        internal static HashSet<NetworkObject> RegisterCatalogs(List<SupplyCatalog> catalogs, SupplyPreset preset,
            ProductDef fruit, NetworkObject fruitPrefab, SherbetCinnamonStock cinnamon)
        {
            var stockPrefabs = new HashSet<NetworkObject> { fruitPrefab };
            if (cinnamon != null) stockPrefabs.Add(cinnamon.Prefab);
            NetworkObject bucket = catalogs.Find(c => c.BucketPrefab != null)?.BucketPrefab ??
                AssetDatabase.LoadAssetAtPath<GameObject>(SupplyBucketPath)?.GetComponent<NetworkObject>();
            NetworkObject honeyJar = AssetDatabase.LoadAssetAtPath<GameObject>(HoneyJarPath)?.GetComponent<NetworkObject>();
            Vector3 fruitSize = SupplyDelivery.MeasurePrefab(fruitPrefab.gameObject);
            Vector3 stickSize = cinnamon != null ? SupplyDelivery.MeasurePrefab(cinnamon.Prefab.gameObject) : Vector3.zero;
            foreach (SupplyCatalog catalog in catalogs)
            {
                catalog.Entries.RemoveAll(e => e != null && e.Product != null && Key(e.Product.Title) == Key(fruit.Title));
                catalog.Entries.Add(new SupplyCatalog.Entry
                {
                    Product = fruit, Prefab = fruitPrefab, Size = fruitSize,
                    OverrideCategory = true, Category = SupplyCategory.Fruits
                });
                if (cinnamon != null)
                {
                    catalog.Entries.RemoveAll(e => e != null && e.Prefab == cinnamon.Prefab);
                    catalog.Entries.Insert(0, new SupplyCatalog.Entry
                    {
                        Product = cinnamon.Stick, Prefab = cinnamon.Prefab, Source = false, Size = stickSize,
                        OverrideCategory = true, Category = SupplyCategory.Spices
                    });
                }

                bool needsBucket = false;
                foreach (SupplyPreset.Line line in preset.Lines)
                {
                    ProductDef product = line.Product;
                    if (product == fruit || product == cinnamon?.Stick) continue;
                    List<SupplyCatalog.Entry> existing = catalog.For(product);
                    if (existing.Count > 0)
                    {
                        foreach (SupplyCatalog.Entry entry in existing) stockPrefabs.Add(entry.Prefab);
                        continue;
                    }

                    SupplyCatalog.Entry stock = null;
                    foreach (SupplyCatalog other in catalogs)
                    {
                        if (other == catalog) continue;
                        List<SupplyCatalog.Entry> matches = other.For(product);
                        if (matches.Count == 0) continue;
                        stock = matches.Find(entry => entry.Source) ?? matches[0];
                        break;
                    }
                    if (stock != null)
                    {
                        catalog.Entries.Add(new SupplyCatalog.Entry
                        {
                            Product = product, Prefab = stock.Prefab, Size = stock.Size,
                            Source = stock.Source, OnPallet = stock.OnPallet, PortionsPerItem = stock.PortionsPerItem,
                            OverrideCategory = stock.OverrideCategory, Category = stock.Category
                        });
                        stockPrefabs.Add(stock.Prefab);
                    }
                    else if (Key(product.Title) == "мед" && honeyJar != null && JarContains(honeyJar, product))
                    {
                        catalog.Entries.Add(new SupplyCatalog.Entry
                        {
                            Product = product, Prefab = honeyJar, Source = true,
                            Size = SupplyDelivery.MeasurePrefab(honeyJar.gameObject)
                        });
                        stockPrefabs.Add(honeyJar);
                    }
                    else needsBucket = true;
                }
                if (needsBucket)
                {
                    if (catalog.BucketPrefab == null && bucket != null) catalog.BucketPrefab = bucket;
                    if (catalog.BucketPrefab != null) stockPrefabs.Add(catalog.BucketPrefab);
                }
                EditorUtility.SetDirty(catalog);
            }
            return stockPrefabs;
        }

        private static bool JarContains(NetworkObject prefab, ProductDef product)
        {
            foreach (MonoBehaviour component in prefab.GetComponents<MonoBehaviour>())
            {
                if (component == null || component.GetType().Name != "LiquidDoseJarItem") continue;
                SerializedProperty contents = new SerializedObject(component).FindProperty("_product");
                return contents?.objectReferenceValue is ProductDef definition && definition.Id == product.Id;
            }
            return false;
        }

        private static bool IsPlov(SupplyPreset preset)
        {
            if (preset == null || preset.Course != SupplyCourse.Hot ||
                preset.Lines == null || preset.Lines.Count == 0) return false;
            string title = Key(preset.Title);
            return title.StartsWith("плов", StringComparison.Ordinal) ||
                Key(preset.name).Contains("plov") || Key(preset.name).Contains("плов");
        }

        private static bool HasSherbet(SupplyPreset plov, SupplyPreset sherbet) =>
            IsPlov(plov) && plov.Sides != null && plov.Sides.Contains(sherbet);

        private static SupplyPreset ReadPreset(SerializedObject delivery, string field) =>
            delivery.FindProperty(field)?.objectReferenceValue as SupplyPreset;

        private static List<SupplyPreset> PlovPresets(SerializedObject delivery)
        {
            var orders = new List<SupplyPreset>();
            SupplyPreset test = ReadPreset(delivery, "_testPreset");
            if (IsPlov(test)) orders.Add(test);
            SerializedProperty presets = delivery.FindProperty("_presets");
            if (presets != null && presets.isArray)
            {
                for (int i = 0; i < presets.arraySize; i++)
                {
                    var candidate = presets.GetArrayElementAtIndex(i).objectReferenceValue as SupplyPreset;
                    if (IsPlov(candidate) && !orders.Contains(candidate)) orders.Add(candidate);
                }
            }
            return orders;
        }

        private static SupplyPreset FindPlov(SerializedObject delivery, bool searchProject)
        {
            if (searchProject && Selection.activeObject is SupplyPreset selected && IsPlov(selected)) return selected;

            List<SupplyPreset> configured = PlovPresets(delivery);
            string forced = delivery.FindProperty("_forceHot")?.stringValue;
            SupplyPreset active = configured.Find(p => p.Title == forced);
            if (active != null) return active;
            if (configured.Count > 0) return configured[0];
            if (!searchProject) return null;

            return FindProjectPlov(forced);
        }

        private static SupplyPreset FindProjectPlov(string forced)
        {
            SupplyPreset fallback = null, named = null;
            int hits = 0;
            foreach (string guid in AssetDatabase.FindAssets("t:SupplyPreset"))
            {
                var candidate = AssetDatabase.LoadAssetAtPath<SupplyPreset>(AssetDatabase.GUIDToAssetPath(guid));
                if (!IsPlov(candidate)) continue;
                if (candidate.Title == forced || Key(candidate.name) == "preset_day_plov") return candidate;
                if (candidate.Title == PlovKitchenAssets.Dish || Key(candidate.Title) == "плов") named ??= candidate;
                fallback = candidate;
                hits++;
            }
            return named ?? (hits == 1 ? fallback : null);
        }

        private static void Attach(SupplyPreset plov, SupplyPreset sherbet)
        {
            if (plov.Sides != null && plov.Sides.Contains(sherbet) &&
                plov.Sides.FindAll(p => p != null && Key(p.Title) == Key(sherbet.Title)).Count == 1) return;
            Undo.RecordObject(plov, "Добавить шербет в поставку плова");
            plov.Sides ??= new List<SupplyPreset>();
            plov.Sides.RemoveAll(p => p != null && Key(p.Title) == Key(sherbet.Title));
            plov.Sides.Add(sherbet);
            EditorUtility.SetDirty(plov);
        }

        private static void AddPreset(SerializedProperty list, SupplyPreset preset)
        {
            if (list == null || !list.isArray) return;
            for (int i = 0; i < list.arraySize; i++)
                if (list.GetArrayElementAtIndex(i).objectReferenceValue == preset) return;
            int index = list.arraySize;
            list.InsertArrayElementAtIndex(index);
            list.GetArrayElementAtIndex(index).objectReferenceValue = preset;
        }

        private static void AllowTitle(SerializedProperty list, string title)
        {
            if (list == null || !list.isArray || list.arraySize == 0) return;
            for (int i = 0; i < list.arraySize; i++)
                if (list.GetArrayElementAtIndex(i).stringValue == title) return;
            int index = list.arraySize;
            list.InsertArrayElementAtIndex(index);
            list.GetArrayElementAtIndex(index).stringValue = title;
        }

        internal static List<SupplyPreset> RegisterScenes(SupplyDelivery[] deliveries, SupplyPreset sherbet,
            bool selectForLevel, StringBuilder log)
        {
            var orders = new List<SupplyPreset>();
            foreach (SupplyDelivery delivery in deliveries)
            {
                var serialized = new SerializedObject(delivery);
                SupplyPreset plov = FindPlov(serialized, selectForLevel);
                if (plov == null) continue;

                List<SupplyPreset> configured = PlovPresets(serialized);
                if (!configured.Contains(plov)) configured.Add(plov);
                foreach (SupplyPreset order in configured)
                {
                    if (orders.Contains(order)) continue;
                    Attach(order, sherbet);
                    orders.Add(order);
                    log.AppendLine($"В пресет «{order.Title}» добавлен шербет на то же число котов.");
                }

                if (selectForLevel && !plov.InMenu)
                {
                    Undo.RecordObject(plov, "Включить плов в меню уровня");
                    plov.InMenu = true;
                    EditorUtility.SetDirty(plov);
                }
                AddPreset(serialized.FindProperty("_presets"), plov);
                AllowTitle(serialized.FindProperty("_onlyDishes"), plov.Title);

                SerializedProperty forcedDrink = serialized.FindProperty("_forceDrink");
                if (forcedDrink != null && Key(forcedDrink.stringValue) == Key(sherbet.Title))
                    forcedDrink.stringValue = "";

                SerializedProperty forcedHot = serialized.FindProperty("_forceHot");
                if (selectForLevel && forcedHot != null) forcedHot.stringValue = plov.Title;

                SerializedProperty test = serialized.FindProperty("_testPreset");
                if (test != null && (selectForLevel || test.objectReferenceValue == sherbet))
                    test.objectReferenceValue = plov;

                if (serialized.ApplyModifiedProperties()) EditorSceneManager.MarkSceneDirty(delivery.gameObject.scene);
            }

            if (orders.Count == 0 && selectForLevel)
            {
                SupplyPreset selected = Selection.activeObject as SupplyPreset;
                SupplyPreset plov = IsPlov(selected) ? selected : FindProjectPlov(null);
                if (plov != null)
                {
                    Attach(plov, sherbet);
                    orders.Add(plov);
                    log.AppendLine($"«{plov.Title}» обновлён. Открытая сцена не содержит SupplyDelivery.");
                }
            }
            if (orders.Count > 0)
            {
                // Зависимый пресет планировщик уже включит через Sides.
                sherbet.InMenu = false;
                EditorUtility.SetDirty(sherbet);
            }
            else
            {
                log.AppendLine("Набор плова в открытой сцене не найден. Открой игровую сцену, выбери пресет плова и повтори команду.");
            }
            return orders;
        }

        internal static void Report(List<SupplyCatalog> catalogs, List<SupplyPreset> orders, SupplyPreset sherbet, StringBuilder log)
        {
            foreach (SupplyCatalog catalog in catalogs)
            foreach (SupplyPreset order in orders)
            {
                int servings = Mathf.Max(1, order.Portions);
                var request = new List<(SupplyPreset preset, int portions)> { (order, servings) };
                var expanded = SupplyPlanner.WithSides(request);
                if (expanded.FindAll(x => x.preset == sherbet && x.portions == servings).Count != 1)
                    Debug.LogError($"[Шербет] «{order.Title}»: в расчёт должно попасть ровно одно дополнение на {servings} котов.", order);

                SupplyPlan plan = SupplyPlanner.Plan(request, catalog);
                log.AppendLine(catalog.name + " · " + plan.Report());
                foreach (SupplyPreset.Line ingredient in sherbet.Lines)
                {
                    SupplyPlanLine line = plan.Lines.Find(x => x.Product == ingredient.Product && x.Dishes.Contains(sherbet.Title));
                    if (line == null || line.Items <= 0 || line.Problem != null)
                        Debug.LogError($"[Шербет] «{order.Title}» / «{catalog.name}» · не приедет {ingredient.Product.Title} · {line?.Problem}", order);
                }
            }
        }
    }
}
#endif
