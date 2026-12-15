#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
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
        private const string KazanBodyName = "Чаша казана";

        [MenuItem("CatCooks/Блюда/Плов/2а. Настроить казан", false, 120)]
        private static void InstallKazan()
        {
            GameObject selected = Selection.activeGameObject;
            if (EditorApplication.isPlayingOrWillChangePlaymode || !IsKazanSelection(selected))
            {
                Debug.LogWarning("[Плов] Выдели казан в сцене вне Play Mode.");
                return;
            }
            Undo.IncrementCurrentGroup();
            int undo = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Настроить казан как обычную посуду");
            try
            {
                var log = new StringBuilder("[Плов] Казан\n");
                Cookware vessel = RebuildKazanBody(selected, log);
                ConfigureKazanTest(vessel, log);
                Selection.activeGameObject = vessel.gameObject;
                EditorSceneManager.MarkSceneDirty(vessel.gameObject.scene);
                FoodDatabase db = FindDatabase();
                if (db != null && db.gameObject.scene == vessel.gameObject.scene)
                {
                    try
                    {
                        PlovKitchenAssets assets = PrepareKitchenProducts(log);
                        MakeTailFat(assets.Fat, log);
                        CatCooksShashlikMeat.RefreshNetworkPrefabs(log);
                        db.CollectFromProject();
                        EditorUtility.SetDirty(db);
                        FoodSubstanceTable.Reload();
                    }
                    catch (InvalidOperationException error)
                    {
                        log.AppendLine("Казан настроен. Подготовка продуктов: " + error.Message);
                    }
                }
                AssetDatabase.SaveAssets();
                Undo.CollapseUndoOperations(undo);
                Debug.Log(log.ToString(), vessel);
            }
            catch (Exception error)
            {
                Undo.RevertAllDownToGroup(undo);
                Debug.LogException(error, selected);
            }
        }

        private static Cookware RebuildKazanBody(GameObject selected, StringBuilder log)
        {
            GameObject model = KazanRoot(selected);
            MeshRenderer bowl = FindKazanMesh(model, "cauldron");
            if (selected.TryGetComponent(out MeshRenderer selectedRenderer) && IsKazanPart(selectedRenderer, "cauldron"))
                bowl = selectedRenderer;
            if (bowl == null)
                throw new InvalidOperationException("Выдели в Scene видимую чашу казана с мешем cauldron.");
            MeshRenderer cap = FindKazanMesh(model, "cap");
            Cookware previous = bowl.GetComponentInParent<Cookware>();
            Cookware stale = FindStaleKazanController(selected, previous);
            PotLidSocket oldSocket = previous != null ? previous.GetComponent<PotLidSocket>() : null;
            if ((oldSocket == null || oldSocket.AssignedLid == null) && stale != null)
                oldSocket = stale.GetComponent<PotLidSocket>() ?? oldSocket;
            PotLidItem lid = oldSocket != null ? oldSocket.AssignedLid : null;
            bool closeAtStart = oldSocket != null &&
                new SerializedObject(oldSocket).FindProperty("_attachOnStart").boolValue;
            if (bowl.name == KazanBodyName && previous != null && previous.TryGetComponent<PlovPot>(out _) &&
                previous.transform.parent == null && previous.transform.localScale == Vector3.one)
                return SetupKazanHardware(model, log, lid, closeAtStart);
            if (lid != null && oldSocket != null && lid.transform.IsChildOf(oldSocket.transform))
            {
                if (PrefabUtility.IsPartOfPrefabInstance(lid) &&
                    PrefabUtility.GetNearestPrefabInstanceRoot(lid.gameObject) != lid.gameObject)
                    lid = null;
                else
                    Undo.SetTransformParent(lid.transform, null, "Оставить крышку отдельным предметом");
            }

            Quaternion frame = KazanBowlFrame(bowl, cap);
            Bounds bounds = KazanMeshBounds(bowl, frame);
            Vector3 bottom = bowl.transform.position + frame * new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
            Quaternion level = Quaternion.FromToRotation(frame * Vector3.up, Vector3.up);
            var root = new GameObject("Казан");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, selected.scene);
            root.transform.position = bottom;
            Undo.RegisterCreatedObjectUndo(root, "Создать подвижный казан");
            CopyKazanArt(bowl, root.transform, KazanBodyName, level);
            if (cap != null && lid == null) CopyKazanArt(cap, root.transform, "cap", level);

            if (previous != null && (previous.TryGetComponent<PlovPot>(out _) ||
                (previous.gameObject == model && previous.Def != null &&
                 string.Equals(previous.Def.Title, "Казан", StringComparison.OrdinalIgnoreCase))))
                RetireKazanObject(previous.gameObject);
            else if (model.GetComponentsInChildren<MeshRenderer>(true).Length == (cap == null ? 1 : 2) &&
                     model.GetComponentInChildren<NetworkObject>(true) == null)
                RetireKazanObject(model);
            else
            {
                HideKazanArt(bowl);
                if (cap != null) HideKazanArt(cap);
            }

            if (stale != null) RetireKazanObject(stale.gameObject);

            log.AppendLine("Из выбранного FBX собран отдельный подвижный корпус. Исходная геометрия сохранена в сцене.");
            return SetupKazanHardware(root, log, lid, closeAtStart);
        }

        private static Cookware FindStaleKazanController(GameObject selected, Cookware previous)
        {
            BonfireTestKeys keys = FindKazanTestKeys(selected.scene);
            if (keys == null || new SerializedObject(keys).FindProperty("_kazan").objectReferenceValue is not Cookware candidate ||
                candidate == previous || candidate.gameObject.scene != selected.scene ||
                !candidate.TryGetComponent<PlovPot>(out _) || selected.transform.IsChildOf(candidate.transform)) return null;
            MeshRenderer bowl = FindKazanMesh(candidate.gameObject, "cauldron");
            return bowl == null || !bowl.enabled || !bowl.gameObject.activeInHierarchy ? candidate : null;
        }

        private static void CopyKazanArt(MeshRenderer source, Transform root, string partName, Quaternion level)
        {
            var part = new GameObject(partName);
            part.transform.SetParent(root, false);
            part.transform.localPosition = level * (source.transform.position - root.position);
            part.transform.localRotation = level * source.transform.rotation;
            part.transform.localScale = source.transform.lossyScale;
            part.AddComponent<MeshFilter>().sharedMesh = source.GetComponent<MeshFilter>().sharedMesh;
            var renderer = part.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = source.sharedMaterials;
            renderer.shadowCastingMode = source.shadowCastingMode;
            renderer.receiveShadows = source.receiveShadows;
            Undo.RegisterCreatedObjectUndo(part, "Привязать меш к корпусу казана");
        }

        private static void RetireKazanObject(GameObject original)
        {
            Undo.RecordObject(original, "Выключить исходник казана");
            original.SetActive(false);
            PrefabUtility.RecordPrefabInstancePropertyModifications(original);
        }

        private static void HideKazanArt(MeshRenderer original)
        {
            Undo.RecordObject(original, "Скрыть исходный меш казана");
            original.enabled = false;
            PrefabUtility.RecordPrefabInstancePropertyModifications(original);
            foreach (Collider collider in original.GetComponents<Collider>())
            {
                Undo.RecordObject(collider, "Выключить исходный коллайдер казана");
                collider.enabled = false;
                PrefabUtility.RecordPrefabInstancePropertyModifications(collider);
            }
        }

        private static Cookware SetupKazanHardware(GameObject selected, StringBuilder log,
            PotLidItem existingLid = null, bool closeAtStart = false)
        {
            GameObject model = KazanRoot(selected);
            MeshRenderer bowl = FindKazanMesh(model, "cauldron");
            MeshRenderer cap = FindKazanMesh(model, "cap");
            Cookware vessel = bowl != null ? bowl.GetComponentInParent<Cookware>() :
                selected.GetComponentInParent<Cookware>() ?? model.GetComponentInChildren<Cookware>(true);
            GameObject root = vessel != null ? vessel.gameObject : model;
            if (root.GetComponent<PlovRiceRinser>() != null || root.GetComponent<RyumkaGate>() != null)
                throw new InvalidOperationException("Для этого шага выдели казан.");
            Undo.RegisterFullObjectHierarchyUndo(root, "Настроить казан");
            int cookwareLayer = LayerMask.NameToLayer("Cookware");
            if (cookwareLayer >= 0 && (root.layer == 0 || root.layer == 2))
            {
                root.layer = cookwareLayer;
                PrefabUtility.RecordPrefabInstancePropertyModifications(root);
            }

            if (root.GetComponent<NetworkObject>() == null) Undo.AddComponent<NetworkObject>(root);
            NetworkTransform netTransform = root.GetComponent<NetworkTransform>() ?? Undo.AddComponent<NetworkTransform>(root);
            var transport = new SerializedObject(netTransform);
            transport.FindProperty("_clientAuthoritative").boolValue = true;
            transport.FindProperty("_synchronizePosition").boolValue = true;
            transport.FindProperty("_synchronizeRotation").boolValue = true;
            // CarriedContainer and CookwareDock switch the Rigidbody as ownership changes, just like Pot_new.
            transport.FindProperty("_componentConfiguration").intValue = 0;
            transport.ApplyModifiedProperties();
            PrefabUtility.RecordPrefabInstancePropertyModifications(netTransform);
            if (root.GetComponent<Rigidbody>() == null) Undo.AddComponent<Rigidbody>(root).mass = 18f;
            if (vessel == null) vessel = Undo.AddComponent<Cookware>(root);
            CookwareDef previous = vessel.Def != null ? vessel.Def :
                AssetDatabase.LoadAssetAtPath<CookwareDef>("Assets/CatCooks/Food/Vessels/Cookware_Kazan.asset");
            EnsurePotDef(vessel);
            CarryOverDocks(vessel, previous);
            var cookware = new SerializedObject(vessel);
            if (cookware.FindProperty("_cooksRecipes") is SerializedProperty oldRecipes) oldRecipes.boolValue = false;
            cookware.ApplyModifiedProperties();

            if (bowl != null || vessel.InsideVolume == null || root.GetComponentInChildren<CookwareLiquidVisual>(true) == null)
                BuildKazanCavity(root, bowl);
            if (vessel.InsideVolume == null)
                throw new InvalidOperationException("У казана нет полости для продуктов. Проверь меш его чаши.");
            if (bowl != null) SetKazanRestPose(vessel, log);
            SetDockCentre(vessel);
            ConfigureKazanCarry(vessel);
            if (root.GetComponent<CookwareSpill>() == null) Undo.AddComponent<CookwareSpill>(root);
            CookwareHeat heat = root.GetComponent<CookwareHeat>() ?? Undo.AddComponent<CookwareHeat>(root);
            var heating = new SerializedObject(heat);
            if (heating.FindProperty("_recipeStep") is SerializedProperty otherRecipes) otherRecipes.boolValue = false;
            heating.ApplyModifiedProperties();
            PotLidSocket socket = root.GetComponent<PotLidSocket>() ?? Undo.AddComponent<PotLidSocket>(root);
            if (existingLid != null)
            {
                var socketFields = new SerializedObject(socket);
                socketFields.FindProperty("_assignedLid").objectReferenceValue = existingLid;
                socketFields.ApplyModifiedProperties();
            }
            FitLid(vessel, socket, cap, bowl != null, log, repositionExisting: existingLid == null || closeAtStart);
            if (existingLid != null)
            {
                var socketFields = new SerializedObject(socket);
                socketFields.FindProperty("_attachOnStart").boolValue = closeAtStart;
                socketFields.ApplyModifiedProperties();
            }
            foreach (BonfirePit pit in Object.FindObjectsByType<BonfirePit>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (pit.gameObject.scene == root.scene && pit.PotDock != null) AllowCookware(pit.PotDock, vessel.Def);
            PlovPot plov = root.GetComponent<PlovPot>() ?? Undo.AddComponent<PlovPot>(root);
            if (bowl != null)
            {
                var plovFields = new SerializedObject(plov);
                plovFields.FindProperty("_bowl").objectReferenceValue = bowl;
                plovFields.ApplyModifiedProperties();
                PrefabUtility.RecordPrefabInstancePropertyModifications(plov);
                log.AppendLine($"Чаша «{bowl.name}» привязана к корню посуды «{root.name}».");
            }
            if (root.GetComponent<PlovPotLook>() == null) Undo.AddComponent<PlovPotLook>(root);
            EnsureKazanSceneObjects(vessel, socket.AssignedLid, log);
            log.AppendLine("Переноска настроена через CarriedContainer. F — взять, ЛКМ рядом с подставкой — поставить.");
            return vessel;
        }

        private static void ConfigureKazanCarry(Cookware vessel)
        {
            GameObject root = vessel.gameObject;
            foreach (InteractableItem old in root.GetComponents<InteractableItem>())
                if (old is not CarriedContainer) Undo.DestroyObjectImmediate(old);
            CarriedContainer carried = root.GetComponent<CarriedContainer>() ?? Undo.AddComponent<CarriedContainer>(root);
            var settings = new SerializedObject(carried);
            BonfireTestKeys keys = FindKazanTestKeys(root.scene);
            Cookware template = keys != null
                ? new SerializedObject(keys).FindProperty("_pot").objectReferenceValue as Cookware : null;
            CarriedContainer source = template != null && template != vessel ? template.GetComponent<CarriedContainer>() : null;
            var sourceFields = source != null ? new SerializedObject(source) : null;
            Vector3 offset = sourceFields != null ? sourceFields.FindProperty("_carryOffset").vector3Value : new Vector3(.35f, .85f, .45f);
            float reach = sourceFields != null ? sourceFields.FindProperty("_placeReach").floatValue : 3f;
            if (vessel.TryGetComponent(out CookwareCavity cavity))
            {
                Vector3 localUp = Quaternion.Inverse(root.transform.rotation) * (cavity.FrameWorld * Vector3.up);
                Quaternion rotation = Quaternion.FromToRotation(localUp, Vector3.up);
                float radius = cavity.HalfAt(1f).x;
                offset.z = Mathf.Max(offset.z, radius + .35f);
                offset -= rotation * Vector3.Scale(root.transform.InverseTransformPoint(cavity.BottomWorld), root.transform.lossyScale);
                settings.FindProperty("_carryEuler").vector3Value = rotation.eulerAngles;
                reach = Mathf.Max(reach, Mathf.Min(6f, radius + 1.75f));
            }
            settings.FindProperty("_carryOffset").vector3Value = offset;
            settings.FindProperty("_canPickup").boolValue = true;
            settings.FindProperty("_preserveDisabledColliders").boolValue = true;
            settings.FindProperty("_placeOnDock").boolValue = true;
            settings.FindProperty("_showPlaceHint").boolValue = true;
            settings.FindProperty("_lmbPour").boolValue = true;
            settings.FindProperty("_placeReach").floatValue = reach;
            int cookwareLayer = LayerMask.NameToLayer("Cookware");
            if (cookwareLayer >= 0) settings.FindProperty("_cookwareMask").intValue = 1 << cookwareLayer;
            settings.ApplyModifiedProperties();
            PrefabUtility.RecordPrefabInstancePropertyModifications(carried);
        }

        private static void EnsureKazanSceneObjects(Cookware vessel, PotLidItem lid, StringBuilder log)
        {
            var ids = new HashSet<ulong>();
            NetworkObject potObject = vessel.GetComponent<NetworkObject>();
            NetworkObject lidObject = lid != null ? lid.GetComponent<NetworkObject>() : null;
            foreach (NetworkObject obj in Object.FindObjectsByType<NetworkObject>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (obj.gameObject.scene == vessel.gameObject.scene && obj != potObject && obj != lidObject)
                    ids.Add(SceneObjectId(obj));

            foreach (NetworkObject obj in new[] { potObject, lidObject })
            {
                if (obj == null) continue;
                ulong id = SceneObjectId(obj);
                Undo.RecordObject(obj, "Регистрация казана в сети");
                if (id == 0 || !ids.Add(id))
                {
                    do { id = BitConverter.ToUInt32(Guid.NewGuid().ToByteArray(), 0); }
                    while (id == 0 || !ids.Add(id));
                    obj.SetSceneId(id);
                }
                obj.SetIsNetworked(true);
                var sceneFields = new SerializedObject(obj);
                if (sceneFields.FindProperty("WasActiveDuringEdit") is SerializedProperty active)
                    active.boolValue = obj.gameObject.activeInHierarchy;
                if (sceneFields.FindProperty("WasActiveDuringEdit_Set1") is SerializedProperty initialized)
                    initialized.boolValue = true;
                sceneFields.ApplyModifiedProperties();
                EditorUtility.SetDirty(obj);
                PrefabUtility.RecordPrefabInstancePropertyModifications(obj);
                log.AppendLine($"Сетевой объект «{obj.name}» зарегистрирован в сцене · SceneId {id}.");
            }
        }

        private static ulong SceneObjectId(NetworkObject obj) =>
            new SerializedObject(obj).FindProperty("SceneId").ulongValue;

        [MenuItem("CatCooks/Блюда/Плов/2б. Настроить промывку риса в рюмке", false, 121)]
        private static void InstallRiceWash() => EditPlovKitchen((selected, assets, log) =>
        {
            RyumkaGate gate = selected.GetComponentInParent<RyumkaGate>() ?? selected.GetComponentInChildren<RyumkaGate>(true);
            if (gate == null || !gate.TryGetComponent(out Cookware vessel))
                throw new InvalidOperationException("Выдели рюмку с рабочим нижним затвором (RyumkaGate и Cookware).");
            if (vessel.InsideVolume == null) throw new InvalidOperationException("У рюмки нужна настроенная полость CookwareCavity.");
            if (vessel.GetComponent<PlovRiceRinser>() == null) Undo.AddComponent<PlovRiceRinser>(vessel.gameObject);
            log.AppendLine("Засыпь рис, залей водой до нормы, мешай лопатой с зажатой ЛКМ. F по рычагу сливает воду. Сделай три цикла.");
        });

        private static void EditPlovKitchen(Action<GameObject, PlovKitchenAssets, StringBuilder> install)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogError("[Плов] Останови Play Mode перед установкой.");
                return;
            }
            try
            {
                GameObject selected = Selection.activeGameObject;
                FoodDatabase db = FindDatabase();
                if (selected == null || db == null || selected.scene != db.gameObject.scene)
                    throw new InvalidOperationException("Выдели нужную тару в кухонной сцене с FoodDatabase.");
                var log = new StringBuilder("[Плов] Настройка кухни\n");
                PlovKitchenAssets assets = PrepareKitchenProducts(log);
                install(selected, assets, log);
                db.CollectFromProject();
                EditorUtility.SetDirty(db);
                EditorSceneManager.MarkSceneDirty(selected.scene);
                FoodSubstanceTable.Reload();
                AssetDatabase.SaveAssets();
                Debug.Log(log.ToString(), selected);
            }
            catch (Exception error) { Debug.LogError("[Плов] " + error); }
        }

        private static PlovKitchenAssets PrepareKitchenProducts(StringBuilder log)
        {
            ProductDef rice = RequireProduct("Рис");
            ProductDef fat = RequireProduct("Курдюк");
            ProductDef water = RequireProduct("Вода");
            ProductDef beef = RequireProduct("Говядина");
            ProductDef butter = RequireProduct("Сливочное масло", "Масло сливочное");
            FoodSubstanceTable substanceTable = FoodSubstanceTable.Instance;
            if (substanceTable == null) throw new InvalidOperationException("Не найдена таблица веществ FoodSubstances.");
            EnsureFolder("Assets/CatCooks/Food", "Plov");
            EnsureFolder(Root, "Resources");
            EnsureFolder(Root + "/Resources", "Plov");
            const string assetPath = Root + "/Resources/Plov/PlovKitchenAssets.asset";
            var a = AssetDatabase.LoadAssetAtPath<PlovKitchenAssets>(assetPath);
            if (a == null)
            {
                a = ScriptableObject.CreateInstance<PlovKitchenAssets>();
                AssetDatabase.CreateAsset(a, assetPath);
            }
            string products = CatCooksDessertSetup.ProductsDir();
            int next = CatCooksDessertSetup.MaxId() + 1;
            if (next > ushort.MaxValue - 4) throw new InvalidOperationException("Не хватает Id продуктов.");
            ushort id = (ushort)next;
            a.Rice = rice;
            a.Fat = fat;
            a.Water = water;
            a.Beef = beef;
            a.Butter = butter;
            a.BeefStrips = CatCooksDessertSetup.Find("Говядина соломкой");
            a.Onion = RequireProduct("Лук репчатый");
            a.Carrot = RequireProduct("Морковь");
            a.Garlic = RequireProduct("Чеснок");
            a.Zira = RequireProduct("Зира");
            a.Barberry = RequireProduct("Барбарис сушёный");
            a.Salt = RequireProduct("Соль", "Соль морская");
            a.CleanRice = CatCooksDessertSetup.Ensure("Рис промытый", rice.Group, new Color(.97f,.92f,.77f), .19f, true, products, ref id, log);
            a.DirtyWater = CatCooksDessertSetup.Ensure("Мутная рисовая вода", water.Group, new Color(.79f,.75f,.63f), .15f, true, products, ref id, log);
            a.Oil = CatCooksDessertSetup.Ensure("Масло из курдюка", water.Group, new Color(.91f,.64f,.24f), .14f, true, products, ref id, log);
            a.Plov = CatCooksDessertSetup.Ensure(PlovKitchenAssets.Dish, rice.Group, new Color(.91f,.72f,.42f), .29f, true, products, ref id, log);
            if (a.Plov == null || a.CleanRice == null || a.Oil == null || a.DirtyWater == null)
                throw new InvalidOperationException("Не удалось создать продукты готовки.");
            RegisterGrains(substanceTable, a.CleanRice, "WashedRice", .048f, .8f);
            RegisterGrains(substanceTable, a.Plov, "CookedPlov", .061f, .82f);
            RegisterLiquid(substanceTable, a.DirtyWater, "RiceWater");
            RegisterLiquid(substanceTable, a.Oil, "RenderedFat");
            EditorUtility.SetDirty(a);
            return a;
        }

        private static void RegisterLiquid(FoodSubstanceTable table, ProductDef product, string key)
        {
            string path = Root + "/Substance_" + key + ".asset";
            var substance = AssetDatabase.LoadAssetAtPath<FoodSubstance>(path);
            if (substance == null)
            {
                substance = ScriptableObject.CreateInstance<FoodSubstance>();
                AssetDatabase.CreateAsset(substance, path);
            }
            substance.Title = product.Title;
            substance.Look = SubstanceLook.Renderer;
            substance.Flow = SubstanceFlow.Pours;
            substance.InCookware = true;
            substance.UseProductColor = true;
            Undo.RecordObject(table, "Жидкости для плова");
            table.Products.RemoveAll(entry => entry.Product == product && entry.State == FoodState.None);
            table.Products.Insert(0, new FoodSubstanceTable.ByProduct
                { Product = product, State = FoodState.None, Substance = substance });
            EditorUtility.SetDirty(table);
            EditorUtility.SetDirty(substance);
        }

        private static GameObject KazanRoot(GameObject selected)
        {
            // Inside an FBX instance, use the common parent even if a mesh is selected.
            MeshRenderer part = selected.GetComponent<MeshRenderer>();
            bool isCap = IsKazanPart(part, "cap");
            if (isCap || IsKazanPart(part, "cauldron"))
            {
                string other = isCap ? "cauldron" : "cap";
                GameObject prefab = PrefabUtility.GetNearestPrefabInstanceRoot(selected);
                if (prefab != null && FindKazanMesh(prefab, other) != null) return prefab;
                if (FindKazanMesh(selected, other) != null) return selected;
                Transform parent = selected.transform.parent;
                if (!isCap && parent != null && parent.TryGetComponent<PlovPot>(out _)) return parent.gameObject;
                if (parent != null && FindKazanMesh(parent.gameObject, other) != null) return parent.gameObject;
                if (other == "cauldron")
                    throw new InvalidOperationException("Выдели корень FBX казана или меш cauldron.");
                return selected;
            }
            for (Transform node = selected.transform; node != null; node = node.parent)
                if (node.GetComponent<Cookware>() != null ||
                    node.name.IndexOf("казан", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    node.name.IndexOf("kazan", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    FindKazanMesh(node.gameObject, "cauldron") != null) return node.gameObject;
            if (selected.GetComponentInChildren<MeshRenderer>() != null) return selected;
            throw new InvalidOperationException("Выдели корень модели казана с MeshRenderer.");
        }

        private static MeshRenderer FindKazanMesh(GameObject root, string name)
        {
            MeshRenderer inactive = null;
            foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!IsKazanPart(renderer, name)) continue;
                if (renderer.enabled && renderer.gameObject.activeInHierarchy) return renderer;
                if (inactive == null) inactive = renderer;
            }
            return inactive;
        }

        private static bool IsKazanPart(MeshRenderer renderer, string name)
        {
            if (renderer == null || !renderer.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null) return false;
            bool Matches(string value) => string.Equals(value, name, StringComparison.OrdinalIgnoreCase) ||
                value.StartsWith(name + ".", StringComparison.OrdinalIgnoreCase);
            return (name == "cauldron" && renderer.name == KazanBodyName) || Matches(renderer.name) ||
                Matches(filter.sharedMesh.name);
        }

        private static void EnsurePotDef(Cookware vessel)
        {
            string path = Root + "/Cookware_PlovKazan.asset";
            var def = AssetDatabase.LoadAssetAtPath<CookwareDef>(path);
            if (def == null)
            {
                EnsureFolder("Assets/CatCooks/Food", "Plov");
                CookwareDef original = vessel.Def != null ? vessel.Def :
                    AssetDatabase.LoadAssetAtPath<CookwareDef>("Assets/CatCooks/Food/Vessels/Cookware_Kazan.asset");
                def = original != null ? Object.Instantiate(original) : ScriptableObject.CreateInstance<CookwareDef>();
                def.name = "Cookware_PlovKazan";
                AssetDatabase.CreateAsset(def, path);
            }
            def.Title = "Казан";
            def.Capacity = Mathf.Max(def.Capacity, 5 * FoodUnits.Bucket);
            def.HeatProcess = FoodProcess.None;
            def.NeedsHeatSource = true;
            def.Kind = CookwareKind.Pot;
            def.Absorbs = true;
            def.BlendsColor = false;
            Undo.RecordObject(vessel, "Тара казана");
            vessel.Def = def;
            PrefabUtility.RecordPrefabInstancePropertyModifications(vessel);
            EditorUtility.SetDirty(def);
            EditorUtility.SetDirty(vessel);
        }

        private static void BuildKazanCavity(GameObject root, MeshRenderer bowl)
        {
            var cavity = root.GetComponent<CookwareCavity>() ?? Undo.AddComponent<CookwareCavity>(root);
            var fields = new SerializedObject(cavity);
            fields.FindProperty("_shape").enumValueIndex = (int)CookwareCavity.Shape.Cone;
            fields.FindProperty("_up").enumValueIndex = (int)CookwareCavity.Up.Auto;
            fields.FindProperty("_makeColliders").boolValue = true;
            fields.FindProperty("_disableRootColliders").boolValue = true;
            fields.FindProperty("_makeLiquid").boolValue = true;
            fields.FindProperty("_makeHeap").boolValue = false;
            fields.FindProperty("_floorAtHole").boolValue = false;
            if (bowl != null)
            {
                Transform mesh = bowl.transform;
                Quaternion frame = KazanBowlFrame(bowl);
                Bounds bounds = KazanMeshBounds(bowl, frame);
                float outside = Mathf.Min(bounds.extents.x, bounds.extents.z);
                float depth = bounds.size.y;
                if (!(outside > 0f && depth > 0f))
                    throw new InvalidOperationException("У меша cauldron нулевой размер. Проверь масштаб модели.");
                // In this FBX the handles give a wider silhouette than the inner rim.
                Vector3 floor = bounds.center;
                floor.y = bounds.min.y + depth * .021f;
                fields.FindProperty("_frameLocal").quaternionValue = Quaternion.Inverse(root.transform.rotation) * frame;
                fields.FindProperty("_bottomLocal").vector3Value = root.transform.InverseTransformPoint(mesh.position + frame * floor);
                fields.FindProperty("_depth").floatValue = depth * .979f;
                fields.FindProperty("_bottomHalf").vector2Value = Vector2.one * (outside * .22f);
                fields.FindProperty("_topHalf").vector2Value = Vector2.one * (outside * .83f);
                fields.FindProperty("_topShift").vector2Value = Vector2.zero;
                fields.FindProperty("_curve").floatValue = .58f;
                fields.FindProperty("_wall").floatValue = outside * .04f;
                fields.FindProperty("_minWallRuntime").floatValue = 0f;
                SerializedProperty renderers = fields.FindProperty("_bodyRenderers");
                renderers.arraySize = 1;
                renderers.GetArrayElementAtIndex(0).objectReferenceValue = bowl;
            }
            fields.ApplyModifiedProperties();
            if (bowl == null) cavity.EditorScan();
            cavity.EditorBuild();
            if (bowl != null && bowl.name == KazanBodyName) BuildKazanHandles(root, cavity, bowl);
            if (bowl != null && bowl.gameObject != root)
                foreach (Collider collider in bowl.GetComponents<Collider>())
                {
                    if (!collider.enabled || collider.isTrigger) continue;
                    Undo.RecordObject(collider, "Заменить коллайдер чаши казана");
                    collider.enabled = false;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(collider);
                }
        }

        private static Quaternion KazanBowlFrame(MeshRenderer bowl, MeshRenderer cap = null)
        {
            Transform mesh = bowl.transform;
            Bounds local = bowl.GetComponent<MeshFilter>().sharedMesh.bounds;
            Vector3 size = local.size;
            Vector3 up = size.x <= size.y && size.x <= size.z ? mesh.right :
                size.z < size.y ? mesh.forward : mesh.up;
            Vector3 opening = cap != null
                ? cap.transform.TransformPoint(cap.localBounds.center) - mesh.TransformPoint(local.center)
                : Vector3.up;
            if (Vector3.Dot(up, opening) < 0f) up = -up;
            Vector3 forward = Vector3.ProjectOnPlane(mesh.forward, up);
            if (forward.sqrMagnitude < .01f) forward = Vector3.ProjectOnPlane(mesh.up, up);
            return Quaternion.LookRotation(forward, up);
        }

        private static void BuildKazanHandles(GameObject root, CookwareCavity cavity, MeshRenderer bowl)
        {
            Transform solids = root.transform.Find("AutoColliders");
            Quaternion frame = cavity.FrameWorld;
            Bounds bounds = KazanMeshBounds(bowl, frame);
            Vector3 centre = bowl.transform.position + frame * new Vector3(bounds.center.x,
                bounds.min.y + bounds.size.y * .95f, bounds.center.z);
            for (int i = 0; i < 4; i++)
            {
                Quaternion direction = frame * Quaternion.Euler(0f, i * 90f, 0f);
                float radius = i % 2 == 0 ? bounds.extents.z : bounds.extents.x;
                float width = i % 2 == 0 ? bounds.extents.x : bounds.extents.z;
                var handle = new GameObject($"Ручка {i + 1}") { layer = root.layer };
                handle.transform.SetParent(solids, false);
                handle.transform.SetPositionAndRotation(centre + direction * Vector3.forward * (radius * .91f), direction);
                Vector3 scale = handle.transform.lossyScale;
                handle.AddComponent<BoxCollider>().size = new Vector3(
                    width * .22f / Mathf.Max(.0001f, Mathf.Abs(scale.x)),
                    bounds.size.y * .15f / Mathf.Max(.0001f, Mathf.Abs(scale.y)),
                    radius * .18f / Mathf.Max(.0001f, Mathf.Abs(scale.z)));
                Undo.RegisterCreatedObjectUndo(handle, "Коллайдер ручки казана");
            }
        }

        private static Bounds KazanMeshBounds(MeshRenderer renderer, Quaternion frame)
        {
            Transform mesh = renderer.transform;
            Bounds local = renderer.GetComponent<MeshFilter>().sharedMesh.bounds;
            Quaternion toFrame = Quaternion.Inverse(frame);
            var measured = new Bounds(toFrame * mesh.TransformVector(local.center), Vector3.zero);
            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 point = new Vector3(
                    (corner & 1) == 0 ? local.min.x : local.max.x,
                    (corner & 2) == 0 ? local.min.y : local.max.y,
                    (corner & 4) == 0 ? local.min.z : local.max.z);
                measured.Encapsulate(toFrame * mesh.TransformVector(point));
            }
            return measured;
        }

        private static void SetKazanRestPose(Cookware vessel, StringBuilder log)
        {
            Transform root = vessel.transform;
            var cavity = root.GetComponent<CookwareCavity>();
            var body = root.GetComponent<Rigidbody>();
            Undo.RecordObject(root, "Поставить казан на опору");
            Undo.RecordObject(body, "Физика казана");
            root.rotation = Quaternion.FromToRotation(cavity.FrameWorld * Vector3.up, Vector3.up) * root.rotation;
            body.useGravity = true;
            body.isKinematic = false;
            body.constraints = RigidbodyConstraints.None;
            body.detectCollisions = true;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            body.angularDamping = Mathf.Max(body.angularDamping, 2f);
            body.maxDepenetrationVelocity = Mathf.Min(body.maxDepenetrationVelocity, 2.5f);
            Physics.SyncTransforms();

            Vector3 bottom = cavity.BottomWorld;
            Transform solids = root.Find("AutoColliders");
            if (solids != null)
                foreach (Collider col in solids.GetComponentsInChildren<Collider>())
                    if (col.enabled && !col.isTrigger) bottom.y = Mathf.Min(bottom.y, col.bounds.min.y);
            float highest = float.NegativeInfinity;
            foreach (RaycastHit hit in Physics.RaycastAll(bottom + Vector3.up * .35f, Vector3.down, 50f,
                         ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.transform.IsChildOf(root) || hit.rigidbody != null ||
                    hit.collider.gameObject.scene != root.gameObject.scene || hit.normal.y < .75f) continue;
                highest = Mathf.Max(highest, hit.point.y);
            }
            if (!float.IsNegativeInfinity(highest))
            {
                root.position += Vector3.up * (highest + .012f - bottom.y);
                Physics.SyncTransforms();
            }
            else log.AppendLine("Под казаном не найдена поверхность в сцене. Используй клавишу установки казана (Bonfire Test Keys).");

            var fields = new SerializedObject(vessel);
            fields.FindProperty("_uprightRot").quaternionValue = root.rotation;
            fields.FindProperty("_hasUpright").boolValue = true;
            fields.ApplyModifiedProperties();
            PrefabUtility.RecordPrefabInstancePropertyModifications(root);
            PrefabUtility.RecordPrefabInstancePropertyModifications(body);
            PrefabUtility.RecordPrefabInstancePropertyModifications(vessel);
        }

        private static void CarryOverDocks(Cookware vessel, CookwareDef previous)
        {
            if (previous == null || previous == vessel.Def) return;
            foreach (CookwareDock dock in Object.FindObjectsByType<CookwareDock>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (dock.gameObject.scene != vessel.gameObject.scene) continue;
                var list = new SerializedObject(dock).FindProperty("_accept");
                if (list == null) continue;
                for (int i = 0; i < list.arraySize; i++)
                    if (list.GetArrayElementAtIndex(i).objectReferenceValue == previous)
                    {
                        AllowCookware(dock, vessel.Def);
                        break;
                    }
            }
        }

        private static void AllowCookware(CookwareDock dock, CookwareDef def)
        {
            if (dock == null) return;
            var fields = new SerializedObject(dock);
            SerializedProperty list = fields.FindProperty("_accept");
            if (list == null || list.arraySize == 0) return;
            for (int i = 0; i < list.arraySize; i++)
                if (list.GetArrayElementAtIndex(i).objectReferenceValue == def) return;
            int index = list.arraySize;
            list.InsertArrayElementAtIndex(index);
            list.GetArrayElementAtIndex(index).objectReferenceValue = def;
            fields.ApplyModifiedProperties();
            PrefabUtility.RecordPrefabInstancePropertyModifications(dock);
        }

        private static BonfireTestKeys FindKazanTestKeys(UnityEngine.SceneManagement.Scene scene)
        {
            BonfireTestKeys fallback = null;
            foreach (BonfireTestKeys keys in Object.FindObjectsByType<BonfireTestKeys>(FindObjectsSortMode.None))
            {
                if (scene.IsValid() && keys.gameObject.scene != scene) continue;
                if (keys.name == "Testobj") return keys;
                if (fallback == null || (!fallback.enabled && keys.enabled)) fallback = keys;
            }
            return fallback;
        }

        private static void ConfigureKazanTest(Cookware vessel, StringBuilder log, CookwareDock selectedDock = null)
        {
            var scene = vessel.gameObject.scene;
            BonfireTestKeys keys = FindKazanTestKeys(scene);
            SerializedObject config = keys != null ? new SerializedObject(keys) : null;
            BonfirePit pit = config?.FindProperty("_bonfire").objectReferenceValue as BonfirePit;
            CookwareDock dock = selectedDock != null ? selectedDock : config?.FindProperty("_dock").objectReferenceValue as CookwareDock;
            if (pit == null || !pit.isActiveAndEnabled || pit.gameObject.scene != scene ||
                (selectedDock != null && FireDock(pit) != selectedDock))
            {
                pit = null;
                float nearest = float.PositiveInfinity;
                foreach (BonfirePit candidate in Object.FindObjectsByType<BonfirePit>(FindObjectsSortMode.None))
                {
                    if (!candidate.isActiveAndEnabled || candidate.gameObject.scene != scene) continue;
                    CookwareDock candidateDock = FireDock(candidate);
                    if (candidateDock == null || (selectedDock != null && candidateDock != selectedDock)) continue;
                    float distance = (candidate.transform.position - vessel.transform.position).sqrMagnitude;
                    if (distance >= nearest) continue;
                    pit = candidate;
                    nearest = distance;
                }
            }
            if (selectedDock == null && pit != null)
                dock = FireDock(pit);
            else if (dock == null || !dock.isActiveAndEnabled || dock.gameObject.scene != scene)
                dock = pit != null ? FireDock(pit) : null;
            if (keys == null && pit != null)
            {
                keys = Undo.AddComponent<BonfireTestKeys>(pit.gameObject);
                config = new SerializedObject(keys);
            }
            if (keys == null || dock == null)
            {
                log.AppendLine("Для клавиш теста не найден активный костёр с точкой Pot Dock в этой сцене.");
                return;
            }
            Undo.RecordObject(keys, "Привязать казан к тесту костра");
            keys.enabled = true;
            config.FindProperty("_bonfire").objectReferenceValue = pit;
            config.FindProperty("_dock").objectReferenceValue = dock;
            config.FindProperty("_kazan").objectReferenceValue = vessel;
            SerializedProperty key = config.FindProperty("_kazanSetupKey");
            KeyCode keyValue = (KeyCode)key.intValue;
            key.intValue = (int)BonfireTestKeys.EffectiveKazanKey(keyValue == KeyCode.None ? BonfireTestKeys.DefaultKazanKey : keyValue);
            config.ApplyModifiedProperties();
            PrefabUtility.RecordPrefabInstancePropertyModifications(keys);
            AllowCookware(dock, vessel.Def);
            log.AppendLine($"Тест костра «{keys.name}» · Ctrl+{(KeyCode)key.intValue} поставить/снять · U крышка · казан «{vessel.name}» · точка «{dock.name}».");
        }

        private static CookwareDock FireDock(BonfirePit pit)
        {
            if (pit.PotDock != null && pit.PotDock.isActiveAndEnabled) return pit.PotDock;
            foreach (CookwareDock candidate in pit.GetComponentsInChildren<CookwareDock>())
                if (candidate.isActiveAndEnabled) return candidate;
            return null;
        }

        private static void FitLid(Cookware vessel, PotLidSocket socket, MeshRenderer cap, bool rebuild, StringBuilder log,
            bool repositionExisting = true)
        {
            var fields = new SerializedObject(socket);
            bool hasLid = socket.AssignedLid != null || fields.FindProperty("_startingLidPrefab").objectReferenceValue != null;
            if (hasLid && cap == null && !rebuild) return;
            Transform root = vessel.transform;
            var cavity = root.GetComponent<CookwareCavity>();
            Quaternion frame = cavity != null ? cavity.FrameWorld : root.rotation;
            Vector3 center = cavity != null ? cavity.PointAt(1f, 0f, 0f) : vessel.MouthPoint;
            float radius = cavity != null ? cavity.HalfAt(1f).x :
                Mathf.Min(vessel.InsideVolume.bounds.extents.x, vessel.InsideVolume.bounds.extents.z);
            if (!(radius > 0f)) throw new InvalidOperationException("Горловина казана имеет нулевой размер. Проверь масштаб cauldron.");

            SerializedProperty seatField = fields.FindProperty("_socket");
            const string seatName = "Край казана · гнездо крышки";
            Transform seat = seatField.objectReferenceValue as Transform;
            if (seat == null || seat == root)
            {
                seat = root.Find(seatName);
                if (seat == null)
                {
                    seat = new GameObject(seatName).transform;
                    seat.SetParent(root, false);
                    Undo.RegisterCreatedObjectUndo(seat.gameObject, "Гнездо крышки казана");
                }
            }
            Undo.RecordObject(seat, "Посадка крышки казана");
            seat.SetPositionAndRotation(center, frame);
            PrefabUtility.RecordPrefabInstancePropertyModifications(seat);
            seatField.objectReferenceValue = seat;
            PotLidItem lid = socket.AssignedLid;
            if (!hasLid)
            {
                lid = CreateKazanLid(root, cap, center, frame, radius);
                fields.FindProperty("_assignedLid").objectReferenceValue = lid;
                fields.FindProperty("_attachOnStart").boolValue = false;
            }
            if (rebuild && lid != null && (!hasLid || (repositionExisting && lid.name == "Крышка казана")))
            {
                var lidFields = new SerializedObject(lid);
                lidFields.FindProperty("_dynamicWhenDetached").boolValue = true;
                lidFields.FindProperty("_seatLift").floatValue = radius * .025f;
                lidFields.ApplyModifiedProperties();
                Rigidbody lidBody = lid.GetComponent<Rigidbody>();
                Undo.RecordObject(lid.transform, "Поставить крышку на казан");
                lid.transform.SetPositionAndRotation(center + frame * Vector3.up * (radius * .025f), frame);
                if (lidBody != null)
                {
                    Undo.RecordObject(lidBody, "Закрепить крышку на старте");
                    lidBody.isKinematic = true;
                    lidBody.useGravity = true;
                    lidBody.maxDepenetrationVelocity = Mathf.Min(lidBody.maxDepenetrationVelocity, 2.5f);
                }
                fields.FindProperty("_attachOnStart").boolValue = true;
                log.AppendLine("Крышка закреплена на казане при старте. F снять, ЛКМ вернуть.");
            }
            fields.ApplyModifiedProperties();
            PrefabUtility.RecordPrefabInstancePropertyModifications(socket);
            if (cap != null && cap.gameObject.activeSelf && cap.transform != root &&
                (socket.AssignedLid == null || !cap.transform.IsChildOf(socket.AssignedLid.transform)))
            {
                Undo.RecordObject(cap.gameObject, "Скрыть неподвижную крышку FBX");
                cap.gameObject.SetActive(false);
                PrefabUtility.RecordPrefabInstancePropertyModifications(cap.gameObject);
            }
        }

        private static PotLidItem CreateKazanLid(Transform pot, MeshRenderer cap, Vector3 center, Quaternion frame, float radius)
        {
            Model model;
            Bounds bounds;
            Vector3 rim = Vector3.zero;
            if (cap != null)
            {
                Material[] materials = cap.sharedMaterials;
                if (materials.Length == 0 || Array.TrueForAll(materials, material => material == null))
                    materials = new[] { Paint("KazanLidCastIron", new(.30f,.29f,.265f), .31f, .42f) };
                model = new Model(cap.GetComponent<MeshFilter>().sharedMesh, materials);
                bounds = KazanMeshBounds(cap, frame);
                rim = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
                bounds.center -= rim;
            }
            else
            {
                var geometry = new IngredientMesh(2);
                geometry.Lathe(Vector3.zero, Quaternion.identity, 32, 1f, 0f, new Ring[]
                {
                    new(0f,radius*.02f,radius*.02f), new(0f,radius*1.04f,radius*1.04f),
                    new(radius*.045f,radius*1.045f,radius*1.045f), new(radius*.095f,radius*.84f,radius*.84f),
                    new(radius*.16f,radius*.30f,radius*.30f), new(radius*.165f,radius*.02f,radius*.02f)
                }, 1, 0, 0, 0, 0);
                geometry.Lathe(Vector3.zero, Quaternion.identity, 12, 1f, 0f, new Ring[]
                {
                    new(radius*.15f,radius*.11f,radius*.11f), new(radius*.25f,radius*.095f,radius*.095f),
                    new(radius*.28f,radius*.14f,radius*.14f), new(radius*.29f,radius*.003f,radius*.003f)
                }, 1, 1, 1);
                string meshName = "KazanLidFit_" + Mathf.RoundToInt(radius * 1000f);
                model = ModelOf(meshName, geometry, Paint("KazanLidCastIron", new(.30f,.29f,.265f), .31f, .42f),
                    Paint("KazanLidHandle", new(.22f,.17f,.11f), .22f));
                bounds = model.Mesh.bounds;
            }

            GameObject lidRoot = MakePickable("Крышка казана", bounds, "Interactable", Mathf.Max(.12f, radius * 2f));
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(lidRoot, pot.gameObject.scene);
            Vector3 side = frame * Vector3.right;
            float clearance = radius * 1.4f + bounds.extents.x + .05f;
            Vector3 point = center + side * clearance;
            if (Physics.Raycast(point + Vector3.up * 2f, Vector3.down, out RaycastHit ground, 14f, ~0, QueryTriggerInteraction.Ignore))
                point.y = ground.point.y + .02f;
            lidRoot.transform.SetPositionAndRotation(point, frame);
            Transform art = AddModel(lidRoot.transform, "Крышка", model).transform;
            if (cap != null)
            {
                art.localPosition = -rim;
                art.localRotation = Quaternion.Inverse(frame) * cap.transform.rotation;
                art.localScale = cap.transform.lossyScale;
            }
            PotLidItem lid = lidRoot.AddComponent<PotLidItem>();
            var lidFields = new SerializedObject(lid);
            lidFields.FindProperty("_canPickup").boolValue = true;
            lidFields.FindProperty("_autoUpright").boolValue = false;
            lidFields.FindProperty("_autoSeat").boolValue = false;
            lidFields.ApplyModifiedPropertiesWithoutUndo();
            Undo.RegisterCreatedObjectUndo(lidRoot, "Крышка казана");
            return lid;
        }
    }
}
#endif
