#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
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
    public static class CatCooksPotatoPressSetup
    {
        private const string Menu = "CatCooks/Фиш энд чипс/5. Картофельная решётка";
        private const string Root = "Assets/CatCooks/Food/Chips";

        [MenuItem("CatCooks/Блюда/Фиш энд чипс/5. Картофельная решётка", true)]
        private static bool CanInstall() => !EditorApplication.isPlayingOrWillChangePlaymode;

        [MenuItem("CatCooks/Блюда/Фиш энд чипс/5. Картофельная решётка", false, 50)]
        private static void Install()
        {
            try
            {
                Scene scene = SceneManager.GetActiveScene();
                FoodDatabase db = FindInScene<FoodDatabase>(scene);
                if (db == null) throw new InvalidOperationException("Открой сцену кухни с FoodDatabase.");
                ProductDef potato = DS.Find("Картофель");
                if (potato == null) throw new InvalidOperationException("В проекте нет продукта «Картофель».");
                if (!AssetDatabase.IsValidFolder(Root)) AssetDatabase.CreateFolder("Assets/CatCooks/Food", "Chips");

                var log = new StringBuilder("[CatCooks · Картофельная решётка]\n");
                ushort next = (ushort)(DS.MaxId() + 1);
                ProductDef chips = DS.Ensure("Картофельные бруски", potato.Group, new Color(.96f, .82f, .52f),
                    .14f, true, DS.ProductsDir(), ref next, log);
                if (chips == null) throw new InvalidOperationException("У картофеля не назначена группа продуктов.");
                FoodPiece chipPrefab = CreateChip(chips, log);
                GameObject prefab = CreateStation(potato, chipPrefab, log);

                PotatoChipPress installed = FindInScene<PotatoChipPress>(scene);
                if (installed == null)
                {
                    var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                    Undo.RegisterCreatedObjectUndo(go, "Поставить картофельную решётку");
                    go.name = "Картофельная решётка";
                    go.transform.position = PlacementPoint(db.transform.position);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(go.transform);
                    installed = go.GetComponent<PotatoChipPress>();
                }
                if (!HasDock(installed)) ConfigureDock(installed, true);
                CatCooksCodStages.ConfigureChipsDelivery(potato, log);
                Undo.RecordObject(db, "Добавить картофельные бруски в базу");
                AssetDatabase.SaveAssets();
                db.CollectFromProject();
                EditorUtility.SetDirty(db);
                EditorSceneManager.MarkSceneDirty(scene);
                CatCooksShashlikMeat.RefreshNetworkPrefabs(log);
                Selection.activeGameObject = installed.gameObject;
                log.AppendLine("До трёх картофелин сверху. Поднеси открытое ведро под жёлоб и отпусти через G.");
                log.AppendLine("ЛКМ кувалдой по оранжевому бойку или по картошке. С одной картофелины падает шесть брусков.");
                log.AppendLine("Сохрани сцену.");
                Debug.Log(log.ToString(), installed);
            }
            catch (Exception ex) { Debug.LogError("[CatCooks · Картофельная решётка] " + ex.Message); }
        }

        private const string FinishMenu = "CatCooks/Фиш энд чипс/6. Картофель фри до подачи";

        [MenuItem("CatCooks/Блюда/Фиш энд чипс/6. Картофель фри до подачи", true)]
        private static bool CanInstallFries() => CanInstall();

        [MenuItem("CatCooks/Блюда/Фиш энд чипс/6. Картофель фри до подачи", false, 60)]
        private static void InstallFries()
        {
            try
            {
                Scene scene = SceneManager.GetActiveScene();
                FoodDatabase db = FindInScene<FoodDatabase>(scene);
                PotatoChipPress press = FindInScene<PotatoChipPress>(scene);
                if (db == null || press == null)
                    throw new InvalidOperationException("Открой сцену кухни и сначала выполни пункт 5 «Картофельная решётка».");
                if (FindInScene<CodOilPan>(scene) == null)
                    throw new InvalidOperationException("Сначала выполни пункт 3, чтобы подключить сковороду с маслом.");

                ProductDef potato = DS.Find("Картофель");
                if (potato == null) throw new InvalidOperationException("В проекте нет продукта «Картофель».");
                if (!AssetDatabase.IsValidFolder(Root)) AssetDatabase.CreateFolder("Assets/CatCooks/Food", "Chips");
                var log = new StringBuilder("[CatCooks · Картофель фри до подачи]\n");
                ushort next = (ushort)(DS.MaxId() + 1);
                var product = DS.Ensure("Картофель фри", potato.Group, new Color(.97f, .64f, .21f),
                    .14f, true, DS.ProductsDir(), ref next, log);
                if (product == null) throw new InvalidOperationException("У картофеля не назначена группа продуктов.");
                Material pale = Paint("BlanchedPotato", new Color(.95f, .73f, .34f), .02f, .28f);
                Material gold = Paint("FriesGold", new Color(1f, .66f, .21f), .03f, .29f);
                Material toasted = Paint("FriesToasted", new Color(.77f, .39f, .095f), .02f, .25f);
                Material burnt = Paint("FriesBurnt", new Color(.25f, .10f, .045f), 0f, .17f);
                var raw = Paint("RawPotato", new Color(.95f, .79f, .49f), 0f, .21f);
                FriesServingPortion portion = CreateFriesPortion(product, pale, gold, toasted, burnt, log);
                const string configPath = "Assets/CatCooks/Food/Resources/Cod/FriesAssets.asset";
                var settings = AssetDatabase.LoadAssetAtPath<FriesAssets>(configPath);
                if (settings == null)
                {
                    settings = ScriptableObject.CreateInstance<FriesAssets>();
                    AssetDatabase.CreateAsset(settings, configPath);
                }
                settings.Product = product;
                settings.Serving = portion;
                settings.Raw = raw;
                settings.Pale = pale;
                settings.Gold = gold;
                settings.Burnt = burnt;
                settings.LotMesh = SaveMesh("FriesShovelLoad", Pile(1).Build("FriesShovelLoad"));
                EditorUtility.SetDirty(settings);

                foreach (FriesBasket old in Object.FindObjectsByType<FriesBasket>(
                    FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    if (old.gameObject.scene != scene) continue;
                    Undo.DestroyObjectImmediate(old.gameObject);
                }
                CatCooksCodStages.ConfigureChipsDelivery(potato, log);
                Undo.RecordObject(db, "Добавить картофель фри в базу");
                db.CollectFromProject();
                EditorUtility.SetDirty(db);
                AssetDatabase.SaveAssets();
                CatCooksShashlikMeat.RefreshNetworkPrefabs(log);
                EditorSceneManager.MarkSceneDirty(scene);
                Selection.activeGameObject = press.gameObject;
                log.AppendLine(FriesRecipe.Workflow);
                log.AppendLine("Возьми ведро с брусками, наведи на открытую сковороду с маслом и удерживай ЛКМ.");
                log.AppendLine("Две лопаты на тарелку · 1 доза соли коротким ПКМ мастерком.");
                log.AppendLine("Сохрани сцену. Обновлённая поставка приедет по Home или Page Down.");
                Debug.Log(log.ToString(), press);
            }
            catch (Exception ex) { Debug.LogError("[CatCooks · Картофель фри] " + ex.Message); }
        }

        private static FriesServingPortion CreateFriesPortion(ProductDef product, Material pale, Material gold,
            Material toasted, Material burnt, StringBuilder log)
        {
            const string path = Root + "/FriesShovelPortion.prefab";
            GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (existing != null)
            {
                CatCooksShashlikMeat.SetHash(existing, log);
                return existing.GetComponent<FriesServingPortion>();
            }
            var root = new GameObject("FriesShovelPortion");
            try
            {
                root.AddComponent<NetworkObject>();
                // PickupItem expects a collider at Awake. The serving turns it off at spawn while following the plate.
                AddBox(root, Vector3.up * .03f, new Vector3(.3f, .05f, .25f)).enabled = false;
                var food = new SerializedObject(root.AddComponent<FoodPiece>());
                food.FindProperty("_product").objectReferenceValue = product;
                food.FindProperty("_count").intValue = FriesRecipe.SticksPerShovel;
                food.FindProperty("_startState").intValue = (int)FoodState.Fried;
                food.FindProperty("_canPickup").boolValue = false;
                food.ApplyModifiedPropertiesWithoutUndo();
                AttachModel(root.transform, "Бруски с одной картофелины", Pile(2), "FriesShovelPortionMesh", new[] { gold, toasted });
                var portion = new SerializedObject(root.AddComponent<FriesServingPortion>());
                portion.FindProperty("_mound").objectReferenceValue = root.GetComponentInChildren<MeshRenderer>();
                portion.FindProperty("_pale").objectReferenceValue = pale;
                portion.FindProperty("_burnt").objectReferenceValue = burnt;
                portion.ApplyModifiedPropertiesWithoutUndo();
                return SavePrefab(root, path, log).GetComponent<FriesServingPortion>();
            }
            finally { Object.DestroyImmediate(root); }
        }

        private static Model Pile(int materials)
        {
            var model = new Model(materials);
            var random = new System.Random(218);
            for (int i = 0; i < FriesRecipe.SticksPerShovel; i++)
            {
                int row = i / 3;
                float z = (i % 3 - 1f) * .064f;
                float offset = ((float)random.NextDouble() - .5f) * .10f;
                float y = .034f + row * .04f;
                Vector3 position = row == 0 ? new Vector3(offset, y, z) : new Vector3(z, y, offset);
                float spin = row * 84f + ((float)random.NextDouble() - .5f) * 32f;
                var rotation = Quaternion.Euler(0f, spin, ((float)random.NextDouble() - .5f) * 12f);
                float size = .64f + (float)random.NextDouble() * .28f;
                model.Chip(materials == 2 && i % 4 == 0 ? 1 : 0, position, rotation, size);
            }
            return model;
        }

        private static T FindInScene<T>(Scene scene) where T : Component
        {
            foreach (T item in Object.FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (item.gameObject.scene == scene) return item;
            return null;
        }

        private static Vector3 PlacementPoint(Vector3 fallback)
        {
            SceneView view = SceneView.lastActiveSceneView;
            Vector3 at = view != null ? view.pivot : fallback;
            if (Physics.Raycast(at + Vector3.up * 1.4f, Vector3.down, out RaycastHit floor,
                    35f, ~0, QueryTriggerInteraction.Ignore) && floor.normal.y >= .8f)
                return floor.point + Vector3.up * .01f;
            return at;
        }

        private static FoodPiece CreateChip(ProductDef product, StringBuilder log)
        {
            const string path = Root + "/PotatoChip.prefab";
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(path)?.GetComponent<FoodPiece>();
            if (existing != null) { CatCooksShashlikMeat.SetHash(existing.gameObject, log); return existing; }
            Material pale = Paint("RawPotato", new Color(.95f, .79f, .49f), 0f, .21f);
            var root = new GameObject("PotatoChip");
            try
            {
                SetLayer(root, "Food");
                var potato = new Model(1);
                potato.Chip();
                AttachModel(root.transform, "Cut potato", potato, "PotatoChipMesh", new[] { pale });
                BoxCollider collider = root.AddComponent<BoxCollider>();
                collider.size = new Vector3(.397f, .084f, .090f);
                Rigidbody body = root.AddComponent<Rigidbody>();
                body.mass = .38f;
                body.interpolation = RigidbodyInterpolation.Interpolate;
                body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
                root.AddComponent<NetworkObject>();
                root.AddComponent<NetworkTransform>();
                var fields = new SerializedObject(root.AddComponent<FoodPiece>());
                fields.FindProperty("_product").objectReferenceValue = product;
                fields.FindProperty("_count").intValue = 1;
                fields.FindProperty("_startState").intValue = (int)FoodState.Pieces;
                fields.FindProperty("_canPickup").boolValue = true;
                fields.ApplyModifiedPropertiesWithoutUndo();
                root.AddComponent<PotatoChipPiece>();
                return SavePrefab(root, path, log).GetComponent<FoodPiece>();
            }
            finally { Object.DestroyImmediate(root); }
        }

        private static GameObject CreateStation(ProductDef potato, FoodPiece prefab, StringBuilder log)
        {
            const string path = Root + "/PotatoChipPress.prefab";
            GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (existing != null)
            {
                PotatoChipPress press = existing.GetComponent<PotatoChipPress>();
                if (press == null) throw new InvalidOperationException("В префабе решётки потерян PotatoChipPress.");
                if (HasDock(press)) { CatCooksShashlikMeat.SetHash(existing, log); return existing; }
                GameObject contents = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    ConfigureDock(contents.GetComponent<PotatoChipPress>(), false);
                    return SavePrefab(contents, path, log);
                }
                finally { PrefabUtility.UnloadPrefabContents(contents); }
            }
            Material[] palette =
            {
                Paint("PressYellow", new Color(.94f, .57f, .10f), .22f, .29f),
                Paint("PressDark", new Color(.11f, .146f, .17f), .44f, .29f),
                Paint("PressSteel", new Color(.42f, .52f, .55f), .58f, .32f),
                Paint("PressOrange", new Color(.84f, .20f, .055f), .18f, .26f),
                Paint("PressBolt", new Color(.64f, .69f, .66f), .62f, .34f)
            };
            var root = new GameObject("PotatoChipPress");
            try
            {
                SetLayer(root, "Interactable");
                Rigidbody body = root.AddComponent<Rigidbody>();
                body.isKinematic = true;
                body.useGravity = false;
                root.AddComponent<NetworkObject>();
                root.AddComponent<FoodCleanSurface>().Title = "картофельная решётка";

                var stand = new Model(palette.Length);
                Stand(stand);
                AttachModel(root.transform, "Рама и арматура", stand, "PotatoPressFrame", palette);

                Transform striker = Anchor(root.transform, "Боёк", new Vector3(0f, 1.60f, .52f));
                var pad = new Model(palette.Length);
                pad.Box(Vector3.zero, new Vector3(.70f, .20f, .38f), 1);
                pad.Box(Vector3.up * .108f, new Vector3(.62f, .145f, .34f), 3);
                pad.Box(Vector3.up * .189f, new Vector3(.43f, .025f, .23f), 4);
                AttachModel(striker, "Ударная пята", pad, "PotatoPressHead", palette);
                AddBox(root, striker.localPosition + Vector3.up * .053f, new Vector3(.71f, .36f, .38f));
                AddBox(root, new Vector3(0, 1.45f, 0), new Vector3(2.84f, .135f, 1.26f));
                AddBox(root, new Vector3(0, 1.78f, 0), new Vector3(2.68f, .64f, 1.10f)).isTrigger = true;
                for (int x = -1; x <= 1; x += 2)
                    for (int z = -1; z <= 1; z += 2)
                        AddBox(root, new Vector3(x * 1.34f, .69f, z * .50f), new Vector3(.20f, 1.38f, .20f));

                var lens = new Model(palette.Length);
                lens.Bolt(Vector3.zero, Vector3.back, .062f, .038f, 2, 8);
                Mesh lensMesh = SaveMesh("PotatoPressLens", lens.Build("PotatoPressLens"));
                var slots = new Transform[3];
                var lights = new Renderer[3];
                for (int i = 0; i < slots.Length; i++)
                {
                    float x = (i - 1) * .87f;
                    slots[i] = Anchor(root.transform, "Картофелина " + (i + 1), new Vector3(x, 1.529f, -.06f));
                    Transform light = Anchor(root.transform, "Лампа " + (i + 1), new Vector3(x, 1.43f, -.681f));
                    lights[i] = AttachMesh(light.gameObject, lensMesh, palette);
                }
                Transform outlet = Anchor(root.transform, "Выход брусков", new Vector3(0f, .884f, -.03f));
                var station = root.AddComponent<PotatoChipPress>();
                var data = new SerializedObject(station);
                data.FindProperty("_potato").objectReferenceValue = potato;
                data.FindProperty("_chipPrefab").objectReferenceValue = prefab;
                data.FindProperty("_striker").objectReferenceValue = striker;
                data.FindProperty("_outlet").objectReferenceValue = outlet;
                SetArray(data.FindProperty("_slots"), slots);
                SetArray(data.FindProperty("_slotLights"), lights);
                data.ApplyModifiedPropertiesWithoutUndo();
                ConfigureDock(station, false);
                return SavePrefab(root, path, log);
            }
            finally { Object.DestroyImmediate(root); }
        }

        private static bool HasDock(PotatoChipPress station) =>
            new SerializedObject(station).FindProperty("_receiverDock").objectReferenceValue != null;

        private static void ConfigureDock(PotatoChipPress station, bool sceneInstance)
        {
            var press = new SerializedObject(station);
            var outlet = press.FindProperty("_outlet").objectReferenceValue as Transform;
            if (outlet == null) throw new InvalidOperationException("У решётки потеряна точка «Выход брусков».");
            Vector3 local = station.transform.InverseTransformPoint(outlet.position);
            Transform anchor = FindOrCreateAnchor("Магнит ведра", new Vector3(local.x, 0f, local.z));
            Transform limit = FindOrCreateAnchor("Верх ведра", local - Vector3.up * .085f);

            var dock = anchor.GetComponent<CookwareDock>();
            if (dock == null)
                dock = sceneInstance ? Undo.AddComponent<CookwareDock>(anchor.gameObject) : anchor.gameObject.AddComponent<CookwareDock>();
            var fields = new SerializedObject(dock);
            fields.FindProperty("_radius").floatValue = .38f;
            fields.FindProperty("_magnetRadius").floatValue = .76f;
            fields.FindProperty("_heightAbove").floatValue = .91f;
            fields.FindProperty("_heightBelow").floatValue = .42f;
            fields.FindProperty("_magnet").boolValue = true;
            fields.FindProperty("_instantSnap").boolValue = true;
            fields.FindProperty("_snapToFloor").boolValue = false;
            fields.FindProperty("_centerMouth").boolValue = true;
            fields.FindProperty("_mouthHeightLimit").objectReferenceValue = limit;
            fields.FindProperty("_log").boolValue = false;
            fields.ApplyModifiedProperties();
            press.FindProperty("_receiverDock").objectReferenceValue = dock;
            press.ApplyModifiedProperties();

            Transform FindOrCreateAnchor(string name, Vector3 position)
            {
                Transform node = station.transform.Find(name);
                if (node != null) return node;
                node = Anchor(station.transform, name, position);
                if (sceneInstance) Undo.RegisterCreatedObjectUndo(node.gameObject, "Магнит ведра");
                return node;
            }
        }

        private static void Stand(Model m)
        {
            for (int x = -1; x <= 1; x += 2)
            {
                for (int z = -1; z <= 1; z += 2)
                {
                    Vector3 foot = new(x * 1.38f, .07f, z * .52f);
                    m.Box(foot, new Vector3(.38f, .14f, .34f), 1);
                    m.Beam(foot + Vector3.up * .08f, new Vector3(x * 1.29f, 1.45f, z * .48f), .19f, .18f, 0);
                    m.Bolt(foot + new Vector3(x * .117f, .082f, z * .103f), Vector3.up, .038f, .05f, 4);
                    m.Bolt(new Vector3(x * 1.377f, 1.30f, z * .507f), Vector3.right * x, .054f, .055f, 4);
                }
                m.Beam(new Vector3(x * 1.34f, .50f, .51f), new Vector3(x * 1.34f, 1.31f, -.48f), .094f, .089f, 1);
                m.Box(new Vector3(x * 1.405f, 1.45f, 0), new Vector3(.18f, .25f, 1.36f), 0);
                Vector3 p = new(x * 1.21f, 1.37f, -.04f), q = new(x * .29f, 1.004f, -.04f);
                Vector3 d = Vector3.forward * .46f;
                m.Panel(p - d, p + d, q + d, q - d, 2);
            }
            for (int z = -1; z <= 1; z += 2)
            {
                m.Box(new Vector3(0, 1.445f, z * .626f), new Vector3(2.77f, .21f, .13f), 0);
                Vector3 p = new(0, 1.38f, z * .55f), q = new(0, 1.004f, z * .22f);
                m.Panel(p + Vector3.left * 1.21f, q + Vector3.left * .29f,
                    q + Vector3.right * .29f, p + Vector3.right * 1.21f, 2);
            }
            m.Box(new Vector3(0f, 1.086f, .46f), new Vector3(2.63f, .12f, .13f), 1);
            m.Box(new Vector3(0f, .96f, -.272f), new Vector3(.56f, .14f, .076f), 0);
            m.Box(new Vector3(0f, 1.432f, -.704f), new Vector3(1.13f, .137f, .026f), 1);
            for (int i = -3; i <= 3; i++)
            {
                float x = i * .145f;
                m.Panel(new Vector3(x - .050f, 1.372f, -.720f), new Vector3(x + .012f, 1.372f, -.720f),
                    new Vector3(x + .105f, 1.490f, -.720f), new Vector3(x + .043f, 1.490f, -.720f), 0);
            }
            for (int slot = -1; slot <= 1; slot++)
            {
                float x = slot * .87f;
                m.Box(new Vector3(x, 1.511f, .353f), new Vector3(.81f, .081f, .069f), 1);
                m.Box(new Vector3(x, 1.511f, -.451f), new Vector3(.81f, .081f, .069f), 1);
                for (int side = -1; side <= 1; side += 2)
                    m.Box(new Vector3(x + side * .386f, 1.511f, -.049f), new Vector3(.065f, .082f, .86f), 1);
                for (int bar = -2; bar <= 2; bar++)
                {
                    float dx = bar * .146f;
                    m.Rebar(new Vector3(x + dx, 1.501f, -.425f), new Vector3(x + dx, 1.501f, .339f));
                    m.Rebar(new Vector3(x - .365f, 1.516f, -.048f + dx),
                        new Vector3(x + .365f, 1.516f, -.048f + dx));
                }
            }
        }

        private static void SetArray(SerializedProperty property, Object[] items)
        {
            property.arraySize = items.Length;
            for (int i = 0; i < items.Length; i++) property.GetArrayElementAtIndex(i).objectReferenceValue = items[i];
        }

        private static Material Paint(string name, Color color, float metal, float smooth)
        {
            string path = Root + "/" + name + ".mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null) return material;
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) throw new InvalidOperationException("Для модели нужен шейдер Universal Render Pipeline/Lit.");
            material = new Material(shader);
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Metallic", metal);
            material.SetFloat("_Smoothness", smooth);
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        private static GameObject SavePrefab(GameObject root, string path, StringBuilder log)
        {
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, path);
            if (saved == null) throw new InvalidOperationException("Не удалось сохранить " + path);
            CatCooksShashlikMeat.SetHash(saved, log);
            return saved;
        }

        private static void SetLayer(GameObject root, string name)
        {
            int layer = LayerMask.NameToLayer(name);
            if (layer >= 0) root.layer = layer;
        }

        private static BoxCollider AddBox(GameObject root, Vector3 center, Vector3 size)
        {
            BoxCollider collider = root.AddComponent<BoxCollider>();
            collider.center = center;
            collider.size = size;
            return collider;
        }

        private static Transform Anchor(Transform parent, string name, Vector3 position)
        {
            var go = new GameObject(name) { layer = parent.gameObject.layer };
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            return go.transform;
        }

        private static void AttachModel(Transform parent, string name, Model model, string asset, Material[] palette)
        {
            Transform child = Anchor(parent, name, Vector3.zero);
            AttachMesh(child.gameObject, SaveMesh(asset, model.Build(asset)), palette);
        }

        private static MeshRenderer AttachMesh(GameObject go, Mesh mesh, Material[] palette)
        {
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = palette;
            return renderer;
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

        private sealed class Model
        {
            private readonly List<Vector3> _points = new();
            private readonly List<int>[] _faces;

            internal Model(int materials)
            {
                _faces = new List<int>[materials];
                for (int i = 0; i < materials; i++) _faces[i] = new List<int>();
            }

            internal Mesh Build(string name)
            {
                var mesh = new Mesh { name = name };
                mesh.SetVertices(_points);
                mesh.subMeshCount = _faces.Length;
                for (int i = 0; i < _faces.Length; i++) mesh.SetTriangles(_faces[i], i);
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                return mesh;
            }

            private void Add(params Vector3[] vertices) => _points.AddRange(vertices);

            private void Tri(int mat, int a, int b, int c)
            {
                _faces[mat].Add(a);
                _faces[mat].Add(b);
                _faces[mat].Add(c);
            }

            private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, int mat)
            {
                int n = _points.Count;
                Add(a, b, c, d);
                Tri(mat, n, n + 1, n + 2);
                Tri(mat, n, n + 2, n + 3);
            }

            internal void Panel(Vector3 a, Vector3 b, Vector3 c, Vector3 d, int mat)
            {
                Quad(a, b, c, d, mat);
                Quad(d, c, b, a, mat);
            }

            private void Side(Vector3 center, Vector3 u, Vector3 v, int mat) =>
                Quad(center - u - v, center + u - v, center + u + v, center - u + v, mat);

            internal void Box(Vector3 center, Vector3 size, int mat, Quaternion? rotation = null)
            {
                Quaternion axes = rotation ?? Quaternion.identity;
                Vector3 x = axes * Vector3.right * (size.x * .5f);
                Vector3 y = axes * Vector3.up * (size.y * .5f);
                Vector3 z = axes * Vector3.forward * (size.z * .5f);
                Side(center + x, y, z, mat);
                Side(center - x, y, -z, mat);
                Side(center + y, z, x, mat);
                Side(center - y, z, -x, mat);
                Side(center + z, x, y, mat);
                Side(center - z, x, -y, mat);
            }

            internal void Beam(Vector3 a, Vector3 b, float width, float depth, int mat)
            {
                Vector3 dir = b - a;
                Box((a + b) * .5f, new Vector3(width, dir.magnitude, depth), mat,
                    Quaternion.FromToRotation(Vector3.up, dir.normalized));
            }

            internal void Bolt(Vector3 a, Vector3 axis, float radius, float length, int mat, int sides = 6)
            {
                Vector3 refAxis = Mathf.Abs(axis.y) > .9f ? Vector3.forward : Vector3.up;
                Vector3 u = Vector3.Cross(refAxis, axis).normalized;
                Vector3 v = Vector3.Cross(axis, u);
                Vector3 b = a + axis * length;
                for (int i = 0; i < sides; i++)
                {
                    float p = 2f * Mathf.PI * i / sides, q = 2f * Mathf.PI * (i + 1) / sides;
                    Vector3 p0 = radius * (u * Mathf.Cos(p) + v * Mathf.Sin(p));
                    Vector3 p1 = radius * (u * Mathf.Cos(q) + v * Mathf.Sin(q));
                    Quad(a + p0, a + p1, b + p1, b + p0, mat);
                    int n = _points.Count;
                    Add(b, b + p0, b + p1);
                    Tri(mat, n, n + 1, n + 2);
                }
            }

            internal void Rebar(Vector3 a, Vector3 b)
            {
                Vector3 axis = (b - a).normalized;
                Bolt(a, axis, .021f, (b - a).magnitude, 2);
                for (int i = 1; i <= 5; i++)
                    Bolt(Vector3.Lerp(a, b, i / 6f), axis, .025f, .013f, 1);
            }

            internal void Chip(int mat = 0, Vector3 offset = default, Quaternion? rotation = null, float scale = 1f)
            {
                Vector2[] rim =
                {
                    new(0.027f, .046f), new(.043f, .029f), new(.044f, -.026f), new(.027f, -.043f),
                    new(-.027f, -.046f), new(-.041f, -.028f), new(-.044f, .025f), new(-.030f, .045f)
                };
                float[] xs = { -.205f, -.165f, .167f, .201f };
                float[] taper = { .73f, .99f, .94f, .72f };
                int start = _points.Count;
                Quaternion axes = rotation ?? Quaternion.identity;
                for (int ring = 0; ring < xs.Length; ring++)
                    foreach (Vector2 p in rim)
                    {
                        Vector3 point = new Vector3(xs[ring], p.x * taper[ring] + ring * .003f, p.y * taper[ring]);
                        Add(offset + axes * (point * scale));
                    }
                for (int ring = 0; ring < xs.Length - 1; ring++)
                for (int i = 0; i < rim.Length; i++)
                {
                    int a = start + ring * rim.Length + i, b = start + ring * rim.Length + (i + 1) % rim.Length;
                    Tri(mat, a, a + rim.Length, b);
                    Tri(mat, b, a + rim.Length, b + rim.Length);
                }
                int last = start + (xs.Length - 1) * rim.Length;
                for (int i = 1; i < rim.Length - 1; i++)
                {
                    Tri(mat, start, start + i, start + i + 1);
                    Tri(mat, last, last + i + 1, last + i);
                }
            }
        }
    }
}
#endif
