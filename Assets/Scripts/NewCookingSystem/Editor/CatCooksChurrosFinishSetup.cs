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
    internal static class CatCooksChurrosFinishSetup
    {
        private const string Root = "Assets/CatCooks/Food/Churros";
        private const string Art = Root + "/Serving";
        private const string Data = Root + "/Resources/Churros";
        internal const string PresetPath = "Assets/CatCooks/Supply/Presets/Preset_Set2_Friture_Churros.asset";

        [MenuItem("CatCooks/Блюда/Чуррос/4. Посыпка, шоколад и подача", false, 40)]
        private static void Install()
        {
            try
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode)
                    throw new InvalidOperationException("Останови Play Mode.");
                FoodDatabase db = Object.FindFirstObjectByType<FoodDatabase>(FindObjectsInactive.Include);
                if (db == null) throw new InvalidOperationException("Открой кухонную сцену с FoodDatabase.");
                var original = AssetDatabase.LoadAssetAtPath<ChurrosAssets>(Data + "/ChurrosAssets.asset");
                if (original == null || original.PiecePrefab == null)
                    throw new InvalidOperationException("Сначала выполни «Чуррос → 2. Шприц и жарка».");
                var dough = AssetDatabase.LoadAssetAtPath<SupplyPreset>(CatCooksChurrosStages.PresetPath);
                if (dough == null)
                    throw new InvalidOperationException("Обнови «Чуррос → 1б. Поставка для теста».");
                SupplyDelivery delivery = CatCooksChurrosStages.FindDelivery(db.gameObject.scene);
                CodDinnerDelivery profile = delivery != null ? delivery.GetComponent<CodDinnerDelivery>() : null;
                if (profile == null) throw new InvalidOperationException("Настрой поставку «Фиш энд чипс → 1б. Доставка набора Фритюр».");
                var menu = new SerializedObject(profile);
                var hot = menu.FindProperty("_hot").objectReferenceValue as SupplyPreset;
                if (hot == null) throw new InvalidOperationException("У поставки «Фритюр» не назначено горячее.");
                var catalog = new SerializedObject(delivery).FindProperty("_catalog").objectReferenceValue as SupplyCatalog;
                if (catalog == null) catalog = SupplyCatalog.Instance;
                var substances = FoodSubstanceTable.Instance;
                if (catalog == null || substances == null) throw new InvalidOperationException("Нужны каталог доставки и таблица веществ.");

                var pots = FindChocolateVessels(db.gameObject.scene);
                if (pots.Count == 0)
                    throw new InvalidOperationException("Выдели кастрюлю, корыто или ковш для шоколада.");
                ProductDef cocoa = Required("Какао-боб");
                var log = new StringBuilder("[Чуррос] Посыпка, шоколад и подача");
                if (!AssetDatabase.IsValidFolder(Art)) AssetDatabase.CreateFolder(Root, "Serving");
                NetworkObject cocoaPrefab = FindCocoaPrefab(catalog, cocoa, db.gameObject.scene, log);
                ChurrosFinishAssets assets = MakeAssets(substances, original, log);
                NetworkObject starchPacket = MakeStarchPacket(assets.Starch, log);
                RegisterProduct(catalog, assets.Starch, starchPacket, true, SupplyCategory.Grocery);
                RegisterProduct(catalog, cocoa, cocoaPrefab, false, catalog.CategoryOf(cocoa));

                SupplyPreset dessert = MakePreset(assets, cocoa);
                SupplyPlan plan = SupplyPlanner.Plan(new[] { (dessert, dessert.Portions) }, catalog);
                var missing = new List<string>();
                foreach (SupplyPlanLine line in plan.Lines)
                    if (line.Problem != null) missing.Add(line.Product?.Title + " — " + line.Problem);
                if (missing.Count > 0)
                    throw new InvalidOperationException("Поставка десерта не собрана. " + string.Join(" · ", missing));
                if (!plan.Items.Exists(item => item.Product == cocoa && item.Prefab == cocoaPrefab) ||
                    !plan.Items.Exists(item => item.Product == assets.Starch && item.Prefab == starchPacket))
                    throw new InvalidOperationException("Проверь префабы какао-бобов и пакета крахмала в каталоге доставки.");

                foreach (Cookware pot in pots)
                {
                    if (pot.GetComponent<CookwareHeat>() == null) Undo.AddComponent<CookwareHeat>(pot.gameObject);
                    AddFinishVat(pot);
                    log.AppendLine($"\nТара для густого шоколада · {pot.name}.");
                }
                int bowls = ConfigureSeasoningVessels(db.gameObject.scene, catalog);
                log.AppendLine($"Посыпка подключена к обычной таре в сцене · {bowls} шт. и ведро из доставки (если назначено).");

                if (hot.Sides != null && hot.Sides.Contains(dough))
                {
                    Undo.RecordObject(hot, "Перенести тесто в поставку десерта");
                    hot.Sides.RemoveAll(side => side == dough);
                    EditorUtility.SetDirty(hot);
                }
                menu.FindProperty("_dessert").objectReferenceValue = dessert;
                menu.ApplyModifiedProperties();
                PrefabUtility.RecordPrefabInstancePropertyModifications(profile);
                EditorSceneManager.MarkSceneDirty(profile.gameObject.scene);

                AssetDatabase.SaveAssets();
                db.CollectFromProject();
                EditorUtility.SetDirty(db);
                EditorSceneManager.MarkSceneDirty(db.gameObject.scene);
                FoodSubstanceTable.Reload();
                CatCooksShashlikMeat.RefreshNetworkPrefabs(log);
                EditorGUIUtility.PingObject(dessert);

                log.AppendLine(plan.Report());
                log.AppendLine("Посыпка · 16 порц. сахара и 2 дозы из одной дроблёной палочки корицы, перемешать в сухом ведре.");
                log.AppendLine("Какао-боб · раскрыть, обжарить зёрна, смолоть и приготовить шоколадную массу.");
                log.AppendLine("Крахмал · F взять пакет, G поставить, ЛКМ мастерком по пакету набрать.");
                log.AppendLine("Шоколад · 4 порц. массы, 8 молока, 1 крахмала в холодную смесь. Нагреть до 72 °C и мешать.");
                log.AppendLine("ПКМ с каждой палочкой по тарелке, затем ПКМ мастерком с посыпкой и мастерком с шоколадом.");
                Debug.Log(log.ToString(), dessert);
            }
            catch (Exception error) { Debug.LogError("[Чуррос] " + error); }
        }

        private static List<Cookware> FindChocolateVessels(UnityEngine.SceneManagement.Scene scene)
        {
            var vessels = new List<Cookware>();
            foreach (GameObject selected in Selection.gameObjects)
            {
                var vessel = selected.GetComponentInParent<Cookware>();
                if (vessel == null || vessel.gameObject.scene != scene || !CanUseVessel(vessel) || vessels.Contains(vessel)) continue;
                if (!SupportsChocolateHeating(vessel) && (vessel.Def.Kind != CookwareKind.Pot || !vessel.Def.Absorbs ||
                    vessel.GetComponent<CodBatterVat>() != null)) continue;
                vessels.Add(vessel);
            }
            if (vessels.Count == 0)
            {
                foreach (ChurrosDoughPot pot in Object.FindObjectsByType<ChurrosDoughPot>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                    if (pot.gameObject.scene == scene && pot.TryGetComponent(out Cookware vessel) && CanUseVessel(vessel))
                    {
                        vessels.Add(vessel);
                        break;
                    }
            }
            foreach (Cookware vessel in Object.FindObjectsByType<Cookware>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (vessel.gameObject.scene == scene && CanUseVessel(vessel) && SupportsChocolateHeating(vessel) && !vessels.Contains(vessel))
                    vessels.Add(vessel);
            return vessels;
        }

        private static bool SupportsChocolateHeating(Cookware vessel)
        {
            string title = vessel.Def.Title ?? string.Empty;
            if (title.IndexOf("корыто", StringComparison.OrdinalIgnoreCase) >= 0 ||
                title.IndexOf("ковш", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (vessel.Def.Kind == CookwareKind.Flat || vessel.Def.Kind == CookwareKind.Oven ||
                vessel.Def.Kind == CookwareKind.Holder) return false;
            return vessel.GetComponent<CookwareHeat>() != null;
        }

        private static bool CanUseVessel(Cookware vessel) => vessel.Def != null &&
            vessel.GetComponentInParent<NetworkObject>() != null && !ChurrosServing.IsPlate(vessel) &&
            vessel.GetComponent<CookwareStomp>() == null && vessel.GetComponent<CodOilPan>() == null;

        private static void AddFinishVat(Cookware vessel)
        {
            if (vessel.GetComponent<ChurrosFinishVat>() != null) return;
            Undo.AddComponent<ChurrosFinishVat>(vessel.gameObject);
            EditorSceneManager.MarkSceneDirty(vessel.gameObject.scene);
        }

        private static int ConfigureSeasoningVessels(UnityEngine.SceneManagement.Scene scene, SupplyCatalog catalog)
        {
            int count = 0;
            foreach (Cookware vessel in Object.FindObjectsByType<Cookware>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (vessel.gameObject.scene != scene || !CanUseVessel(vessel) ||
                    vessel.GetComponent<CodBatterVat>() != null) continue;
                string title = vessel.Def.Title ?? string.Empty;
                bool smallStorage = vessel.Def.Kind == CookwareKind.Storage && vessel.Def.Capacity <= FoodUnits.Bucket;
                if (!smallStorage &&
                    title.IndexOf("ведро", StringComparison.OrdinalIgnoreCase) < 0 &&
                    title.IndexOf("миска", StringComparison.OrdinalIgnoreCase) < 0) continue;
                AddFinishVat(vessel);
                count++;
            }

            NetworkObject bucket = catalog.BucketPrefab;
            if (bucket == null || bucket.GetComponentInChildren<ChurrosFinishVat>(true) != null) return count;
            string path = AssetDatabase.GetAssetPath(bucket);
            if (string.IsNullOrEmpty(path)) return count;
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                Cookware vessel = root.GetComponentInChildren<Cookware>(true);
                if (vessel == null) throw new InvalidOperationException("В префабе ведра доставки нет Cookware.");
                vessel.gameObject.AddComponent<ChurrosFinishVat>();
                if (PrefabUtility.SaveAsPrefabAsset(root, path) == null)
                    throw new InvalidOperationException("Не удалось обновить ведро доставки для посыпки.");
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            return count;
        }

        private static ProductDef Required(string title)
        {
            ProductDef product = CatCooksDessertSetup.Find(title);
            if (product == null) throw new InvalidOperationException("В базе нет продукта «" + title + "».");
            return product;
        }

        private static ChurrosFinishAssets MakeAssets(FoodSubstanceTable table, ChurrosAssets churros, StringBuilder log)
        {
            const string path = Data + "/ChurrosFinishAssets.asset";
            var assets = AssetDatabase.LoadAssetAtPath<ChurrosFinishAssets>(path);
            if (assets == null)
            {
                assets = ScriptableObject.CreateInstance<ChurrosFinishAssets>();
                AssetDatabase.CreateAsset(assets, path);
            }
            assets.Sugar = Required("Сахар");
            assets.Cinnamon = Required(CinnamonStick.PowderTitle);
            assets.ChocolateMass = Required("Шоколадная масса");
            assets.Milk = Required("Молоко");
            int freeId = CatCooksDessertSetup.MaxId() + 1;
            if (freeId > ushort.MaxValue - 4) throw new InvalidOperationException("Нет свободных Id продуктов.");
            ushort next = (ushort)freeId;
            string productDir = CatCooksDessertSetup.ProductsDir();
            assets.Starch = CatCooksDessertSetup.Ensure("Крахмал", assets.Sugar.Group,
                new Color(.93f, .92f, .85f), .12f, false, productDir, ref next, log);
            Color sugarColor = new(.96f, .94f, .89f);
            assets.CinnamonSugar = CatCooksDessertSetup.Ensure(ChurrosFinishAssets.SugarTitle, assets.Sugar.Group,
                sugarColor, .16f, true, productDir, ref next, log);
            assets.Dip = CatCooksDessertSetup.Ensure(ChurrosFinishAssets.DipTitle, assets.ChocolateMass.Group,
                new Color(.33f, .145f, .088f), .23f, true, productDir, ref next, log);
            assets.LumpyDip = CatCooksDessertSetup.Ensure(ChurrosFinishAssets.LumpyTitle, assets.ChocolateMass.Group,
                new Color(.36f, .18f, .108f), .23f, true, productDir, ref next, log);
            assets.SugarCrust = ServingMaterial("ChurroSugarCrust", "CatCooks/Food/Churro Garnish");
            if (churros.Golden != null) assets.SugarCrust.SetTexture("_BaseMap", churros.Golden.GetTexture("_BaseMap"));
            assets.SugarCrust.SetColor("_BaseColor", Color.white);
            assets.DipMaterial = ChocolateMaterial("ChurrosDip", new Color(.43f, .22f, .13f), .78f, 0f);
            assets.LumpyMaterial = ChocolateMaterial("ChurrosLumpyDip", new Color(.43f, .24f, .155f), .59f, 1f);
            assets.DipMesh = MakeDipMesh();

            RegisterSubstance(table, assets.Starch, "Starch", SubstanceLook.Powder, SubstanceFlow.Spills);
            FoodSubstance seasoning = RegisterSubstance(table, assets.CinnamonSugar, "CinnamonSugar", SubstanceLook.Crystals, SubstanceFlow.Spills);
            assets.CinnamonSugar.BaseColor = sugarColor;
            EditorUtility.SetDirty(assets.CinnamonSugar);
            seasoning.Color = sugarColor;
            seasoning.UseProductColor = false;
            seasoning.CrystalSize = .032f;
            seasoning.CrystalDensity = .8f;
            seasoning.FloorSlope = .46f;
            seasoning.Curl = 0f;
            seasoning.Jiggle = .05f;
            seasoning.DustOnScoop = true;
            seasoning.Material = MakeSeasoningMaterial();
            EditorUtility.SetDirty(seasoning);
            FoodSubstance dip = RegisterSubstance(table, assets.Dip, "Dip", SubstanceLook.Spread, SubstanceFlow.HoldsLump);
            FoodSubstance lumps = RegisterSubstance(table, assets.LumpyDip, "LumpyDip", SubstanceLook.Spread, SubstanceFlow.HoldsLump);
            dip.CookwareRelief = .22f;
            lumps.CookwareRelief = .40f;
            EditorUtility.SetDirty(assets);
            return assets;
        }

        private static Material ServingMaterial(string name, string shaderName)
        {
            Shader shader = Shader.Find(shaderName);
            if (shader == null) throw new InvalidOperationException("Не найден шейдер «" + shaderName + "».");
            string path = Art + "/M_" + name + ".mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(material, path);
            }
            else material.shader = shader;
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Material ChocolateMaterial(string name, Color color, float smoothness, float lumps)
        {
            Material material = ServingMaterial(name, "CatCooks/Food/Churros Chocolate");
            material.SetColor("_ChocolateColor", color);
            material.SetFloat("_Smoothness", smoothness);
            material.SetFloat("_Lumpy", lumps);
            return material;
        }

        private static FoodSubstance RegisterSubstance(FoodSubstanceTable table, ProductDef product, string name, SubstanceLook look, SubstanceFlow flow)
        {
            if (product == null) throw new InvalidOperationException("Не удалось создать продукт для чуррос.");
            product.Solid = false;
            EditorUtility.SetDirty(product);
            string path = Art + "/Substance_" + name + ".asset";
            var sub = AssetDatabase.LoadAssetAtPath<FoodSubstance>(path);
            if (sub == null)
            {
                sub = ScriptableObject.CreateInstance<FoodSubstance>();
                AssetDatabase.CreateAsset(sub, path);
            }
            bool powder = look == SubstanceLook.Powder;
            sub.Title = product.Title;
            sub.Look = look;
            sub.Flow = flow;
            sub.FallbackPreset = powder || look == SubstanceLook.Crystals ? FoodHeapRenderer.HeapPreset.Powder : FoodHeapRenderer.HeapPreset.Dollop;
            sub.UseProductColor = true;
            sub.InCookware = true;
            sub.DustOnScoop = powder;
            sub.Jiggle = powder ? .08f : .43f;
            sub.Curl = powder ? 0f : .38f;
            EditorUtility.SetDirty(sub);
            table.Products.RemoveAll(item => item.Product == product);
            table.Products.Insert(0, new FoodSubstanceTable.ByProduct
            {
                Product = product, State = FoodState.None, Substance = sub
            });
            EditorUtility.SetDirty(table);
            return sub;
        }

        private static Material MakeSeasoningMaterial()
        {
            const string path = Art + "/M_CinnamonSugar.mat";
            Shader shader = Shader.Find(FoodSubstance.AnimeShader);
            if (shader == null) throw new InvalidOperationException("Не найден шейдер «CatCooks/Anime Heap».");
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            bool create = material == null;
            if (create) material = new Material(shader) { name = "CinnamonSugar" };
            else material.shader = shader;
            FoodSubstance.AnimePreset(material, SubstanceLook.Crystals);
            material.SetFloat("_HCinnamonCoverage", 1f / (ChurrosFinishVat.SugarPerCinnamon + 1));
            material.SetColor("_HCinnamonColor", new Color(.49f, .28f, .17f));
            material.SetColor("_HShadeCool", new Color(.85f, .84f, .81f));
            material.SetColor("_HShadeWarm", new Color(.86f, .80f, .73f));
            material.SetFloat("_HShadeDepth", .88f);
            material.SetFloat("_HDeep", .69f);
            material.SetFloat("_HBounceAmt", .05f);
            material.SetFloat("_HSat", 1f);
            material.SetFloat("_HOutline", 1f);
            material.SetFloat("_HSparkle", .38f);
            if (create) AssetDatabase.CreateAsset(material, path);
            else EditorUtility.SetDirty(material);
            return material;
        }

        private static NetworkObject FindCocoaPrefab(SupplyCatalog catalog, ProductDef cocoa,
            UnityEngine.SceneManagement.Scene scene, StringBuilder log)
        {
            bool IsUsable(NetworkObject item)
            {
                if (item == null || !item.TryGetComponent(out CocoaPod pod) ||
                    !item.TryGetComponent(out FoodPiece piece) || piece.Def == null || piece.Def.Title != cocoa.Title)
                    return false;
                var config = new SerializedObject(pod);
                return config.FindProperty("_pulpPrefab")?.objectReferenceValue is GameObject pulp &&
                    EditorUtility.IsPersistent(pulp) && pulp.GetComponent<NetworkObject>() != null &&
                    pulp.GetComponent<FoodPiece>() != null;
            }

            SupplyCatalog.Entry existing = catalog.For(cocoa).Find(row => !row.Source && IsUsable(row.Prefab));
            if (existing != null) return existing.Prefab;

            const string path = "Assets/CatCooks/Supply/Products/Kakao_bob_FoodPiece.prefab";
            NetworkObject standard = AssetDatabase.LoadAssetAtPath<GameObject>(path)?.GetComponent<NetworkObject>();
            if (IsUsable(standard)) return standard;

            NetworkObject scenePod = null;
            foreach (CocoaPod pod in Object.FindObjectsByType<CocoaPod>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (pod.gameObject.scene != scene || !pod.TryGetComponent(out NetworkObject item)) continue;
                NetworkObject prefab = PrefabUtility.GetCorrespondingObjectFromSource(item);
                if (IsUsable(prefab)) return prefab;
                if (scenePod == null && IsUsable(item)) scenePod = item;
            }
            if (scenePod != null)
            {
                GameObject copy = Object.Instantiate(scenePod.gameObject);
                try
                {
                    copy.name = "CocoaPodDelivery";
                    copy.SetActive(true);
                    GameObject saved = PrefabUtility.SaveAsPrefabAsset(copy, Art + "/CocoaPodDelivery.prefab");
                    if (saved != null && saved.TryGetComponent(out NetworkObject prefab) && IsUsable(prefab))
                    {
                        CatCooksShashlikMeat.SetHash(saved, log);
                        return prefab;
                    }
                }
                finally { Object.DestroyImmediate(copy); }
            }
            throw new InvalidOperationException("Не найден сетевой какао-боб с настроенной гроздью зёрен (CocoaPod → Pulp Prefab).");
        }

        private static NetworkObject MakeStarchPacket(ProductDef starch, StringBuilder log)
        {
            const string destination = Art + "/StarchPacket.prefab";
            const string template = "Assets/CatCooks/Supply/Products/Muka_pshenichnaya_BulkSack.prefab";
            GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(destination);
            GameObject source = PrefabUtility.LoadPrefabContents(existing != null ? destination : template);
            try
            {
                source.name = "StarchPacket";
                source.SetActive(true);
                if (!source.TryGetComponent(out BulkSack sack))
                    throw new InvalidOperationException("У шаблона для крахмала нет компонента BulkSack.");
                var config = new SerializedObject(sack);
                config.FindProperty("_product").objectReferenceValue = starch;
                config.FindProperty("_infinite").boolValue = false;
                config.FindProperty("_supply").intValue = FoodUnits.Bucket;
                config.FindProperty("_state").intValue = (int)FoodState.Scooped;
                config.FindProperty("_showHeap").boolValue = false;
                config.ApplyModifiedPropertiesWithoutUndo();
                if (existing == null) source.transform.localScale *= .64f;
                ConfigurePacketPickup(source);

                Material tint = MakeMaterial("StarchPaper", new Color(.88f, .95f, 1f), new Color(.46f, .66f, .82f), .18f);
                foreach (MeshRenderer renderer in source.GetComponentsInChildren<MeshRenderer>(true))
                {
                    var slots = renderer.sharedMaterials;
                    for (int i = 0; i < slots.Length; i++) slots[i] = tint;
                    renderer.sharedMaterials = slots;
                }
                GameObject prefab = PrefabUtility.SaveAsPrefabAsset(source, destination);
                if (prefab == null || !prefab.TryGetComponent(out NetworkObject net))
                    throw new InvalidOperationException("Не удалось сохранить сетевой префаб пакета крахмала.");
                CatCooksShashlikMeat.SetHash(prefab, log);
                return net;
            }
            finally { PrefabUtility.UnloadPrefabContents(source); }
        }

        private static void ConfigurePacketPickup(GameObject packet)
        {
            int interactable = LayerMask.NameToLayer("Interactable");
            if (interactable >= 0) packet.layer = interactable;
            bool hasSolid = false;
            foreach (Collider collider in packet.GetComponentsInChildren<Collider>(false))
            {
                if (collider is MeshCollider mesh && !mesh.convex) collider.enabled = false;
                if (!collider.enabled || collider.isTrigger) continue;
                hasSolid = true;
                if (interactable >= 0) collider.gameObject.layer = interactable;
            }
            if (!hasSolid)
            {
                var box = packet.AddComponent<BoxCollider>();
                foreach (MeshFilter model in packet.GetComponentsInChildren<MeshFilter>(false))
                {
                    if (model.sharedMesh == null) continue;
                    Bounds bounds = model.sharedMesh.bounds;
                    Matrix4x4 toPacket = packet.transform.worldToLocalMatrix * model.transform.localToWorldMatrix;
                    box.center = toPacket.MultiplyPoint3x4(bounds.center);
                    Vector3 size = bounds.size;
                    Vector3 x = toPacket.MultiplyVector(new Vector3(size.x, 0f, 0f));
                    Vector3 y = toPacket.MultiplyVector(new Vector3(0f, size.y, 0f));
                    Vector3 z = toPacket.MultiplyVector(new Vector3(0f, 0f, size.z));
                    box.size = new Vector3(Mathf.Abs(x.x) + Mathf.Abs(y.x) + Mathf.Abs(z.x),
                        Mathf.Abs(x.y) + Mathf.Abs(y.y) + Mathf.Abs(z.y), Mathf.Abs(x.z) + Mathf.Abs(y.z) + Mathf.Abs(z.z));
                    break;
                }
            }

            if (!packet.TryGetComponent(out Rigidbody body)) body = packet.AddComponent<Rigidbody>();
            body.isKinematic = false;
            body.useGravity = true;
            body.constraints = RigidbodyConstraints.None;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            if (!packet.TryGetComponent(out NetworkTransform transformSync)) transformSync = packet.AddComponent<NetworkTransform>();
            var network = new SerializedObject(transformSync);
            if (network.FindProperty("_clientAuthoritative") is SerializedProperty authority)
            {
                authority.boolValue = true;
                network.ApplyModifiedPropertiesWithoutUndo();
            }
            if (!packet.TryGetComponent(out InteractableItem pickup)) pickup = packet.AddComponent<PickupItem>();
            var item = new SerializedObject(pickup);
            item.FindProperty("_canPickup").boolValue = true;
            item.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void RegisterProduct(SupplyCatalog catalog, ProductDef product, NetworkObject prefab,
            bool source, SupplyCategory category)
        {
            Undo.RecordObject(catalog, "Зарегистрировать продукты для чуррос");
            catalog.Entries.RemoveAll(row => row != null && row.Product == product && row.Prefab == prefab);
            catalog.Entries.Insert(0, new SupplyCatalog.Entry
            {
                Product = product, Prefab = prefab, Source = source, Category = category, OverrideCategory = true,
                Size = SupplyDelivery.MeasurePrefab(prefab.gameObject)
            });
            EditorUtility.SetDirty(catalog);
        }

        private static SupplyPreset MakePreset(ChurrosFinishAssets assets, ProductDef cocoa)
        {
            SupplyPreset dessert = AssetDatabase.LoadAssetAtPath<SupplyPreset>(PresetPath);
            if (dessert == null)
            {
                dessert = ScriptableObject.CreateInstance<SupplyPreset>();
                AssetDatabase.CreateAsset(dessert, PresetPath);
            }
            const int servings = 4;
            int flour = servings * ChurrosServing.SticksPerServing;
            int batches = Mathf.CeilToInt(flour / (float)ChurrosDoughPot.StandardWater);
            int doughWater = batches * ChurrosDoughPot.StandardWater;
            int doughButter = batches * ChurrosDoughPot.ButterFor(ChurrosDoughPot.StandardWater);
            int baseChocolate = ChurrosFinishVat.BaseChocolate;
            ProductDef cinnamonStick = Required(CinnamonStick.StickTitle);
            Undo.RecordObject(dessert, "Обновить поставку десерта");
            dessert.Title = ChurrosFinishAssets.DessertTitle;
            dessert.Course = SupplyCourse.Dessert;
            dessert.BaseServings = servings;
            dessert.Portions = 12;
            dessert.ScaleTestByPlayers = false;
            dessert.InMenu = false;
            dessert.ReservePercent = 0;
            dessert.LimitedStock = true;
            dessert.Lines = new List<SupplyPreset.Line>
            {
                Line(Required("Вода"), doughWater, "Вода для теста."),
                Line(CatCooksChurrosStages.Required("Сливочное масло", "Масло сливочное"), doughButter + 2 * FoodUnits.Trowel,
                    "Сливочное масло для теста, шоколадной пасты и шоколадной массы."),
                Line(CatCooksChurrosStages.Required("Соль", "Соль морская"), batches * FoodUnits.Dose, "Соль для теста."),
                Line(CatCooksChurrosStages.Required("Мука пшеничная", "Пшеничная мука", "Мука"), doughWater,
                    "Пшеничная мука, по 3 чурроса на каждого кота."),
                new() { Product = cinnamonStick, Amount = 1, Unit = SupplyUnit.Pieces, Note = "Дробится кувалдой на две дозы." },
                Line(assets.Sugar, ChurrosFinishVat.SugarPerCinnamon * CinnamonStick.DosesPerStick + FoodUnits.Trowel,
                    "Сахар для посыпки и шоколадной пасты."),
                new() { Product = cocoa, Amount = 1, Unit = SupplyUnit.Pieces, Note = "Какао-боб для шоколадной пасты и массы." },
                Line(assets.Milk, ChurrosFinishVat.MilkFor(baseChocolate), "Молоко для густого шоколада."),
                Line(assets.Starch, ChurrosFinishVat.StarchFor(baseChocolate), "Крахмал в холодную смесь.")
            };
            EditorUtility.SetDirty(dessert);
            return dessert;
        }

        private static SupplyPreset.Line Line(ProductDef product, int amount, string note) =>
            new() { Product = product, Amount = amount, Unit = SupplyUnit.Portions, Note = note };

        private static Material MakeMaterial(string name, Color light, Color dark, float gloss)
        {
            string path = Art + "/M_" + name + ".mat";
            Material current = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (current != null) return current;
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            if (lit == null) throw new InvalidOperationException("Не найден URP Lit.");
            const int w = 256, h = 128;
            var texture = new Texture2D(w, h, TextureFormat.RGBA32, true)
            {
                name = name + " Color", filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Repeat
            };
            var pixels = new Color32[w * h];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float u = x / (float)(w - 1);
                float v = y / (float)(h - 1);
                float tint = Mathf.PerlinNoise(17f + u * 9f, 13f + v * 13f) * .58f;
                Color color = Color.Lerp(light, dark, tint);
                pixels[y * w + x] = color;
            }
            texture.SetPixels32(pixels);
            texture.Apply(true);
            AssetDatabase.CreateAsset(texture, Art + "/" + name + "_Color.asset");
            var mat = new Material(lit) { name = name };
            mat.SetTexture("_BaseMap", texture);
            mat.SetFloat("_Smoothness", gloss);
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        private static Mesh MakeDipMesh()
        {
            const string path = Art + "/ChurrosDipOnPlate.asset";
            Mesh old = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            const int sides = 36, rings = 9;
            var vertices = new Vector3[1 + sides * rings];
            var uv = new Vector2[vertices.Length];
            var indices = new List<int>();
            vertices[0] = Vector3.up * .23f;
            uv[0] = Vector2.one * .5f;
            for (int band = 0; band < rings; band++)
            for (int side = 0; side < sides; side++)
            {
                float angle = side * 2f * Mathf.PI / sides;
                float r = (band + 1f) / rings;
                float edge = 1f + .055f * Mathf.Sin(angle * 3f) + .025f * Mathf.Sin(angle * 5f);
                float x = Mathf.Cos(angle) * edge * r;
                float z = Mathf.Sin(angle) * edge * r * .89f;
                float y = (1f - r * r) * (.23f + .046f * r * Mathf.Sin(angle - r * 17f));
                int a = 1 + band * sides + side, b = 1 + band * sides + (side + 1) % sides;
                vertices[a] = new Vector3(x, y, z);
                uv[a] = new Vector2(x * .45f + .5f, z * .45f + .5f);
                if (band == 0) { indices.Add(0); indices.Add(b); indices.Add(a); }
                else
                {
                    indices.Add(a - sides); indices.Add(b); indices.Add(a);
                    indices.Add(a - sides); indices.Add(b - sides); indices.Add(b);
                }
            }
            var mesh = new Mesh { name = "Густой шоколад на тарелке" };
            mesh.vertices = vertices;
            mesh.uv = uv;
            mesh.SetTriangles(indices, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            if (old == null) { AssetDatabase.CreateAsset(mesh, path); return mesh; }
            EditorUtility.CopySerialized(mesh, old);
            EditorUtility.SetDirty(old);
            Object.DestroyImmediate(mesh);
            return old;
        }
    }
}
#endif
