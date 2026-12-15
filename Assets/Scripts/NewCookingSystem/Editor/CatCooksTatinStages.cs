#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using FishNet.Component.Transforming;
using FishNet.Object;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using DS = CatCooks.Food.CatCooksDessertSetup;
using Object = UnityEngine.Object;

namespace CatCooks.Food
{
    internal static class CatCooksTatinStages
    {
        private const string Root = "Assets/CatCooks/Food/Resources/Tatin";
        private const string AssetsPath = Root + "/TatinAssets.asset";

        [MenuItem("CatCooks/Блюда/Тарт Татен/2. Карамель и яблочный веер", false, 20)]
        private static void Filling() => Run("Карамель и яблочный веер", log =>
        {
            var a = AssetDatabase.LoadAssetAtPath<TatinAssets>(AssetsPath);
            ProductDef apple = DS.Find("Яблочный слайс");
            ProductDef caramel = DS.Find("Карамель"), burnt = DS.Find("Карамель горелая");
            if (apple == null) throw new InvalidOperationException("Сначала выполни этап 1 с яблоками.");
            if (caramel == null || burnt == null)
                throw new InvalidOperationException("Нужны продукты существующего рецепта «Карамель» и «Карамель горелая».");
            var slices = new GameObject[6];
            Material surface = AssetDatabase.LoadAssetAtPath<Material>("Assets/CatCooks/Food/Tatin/M_Apple_Surface.mat");
            for (int i = 0; i < slices.Length; i++)
            {
                slices[i] = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/CatCooks/Food/Tatin/Prefabs/Apple_Slice_{i + 1}.prefab");
                var filter = slices[i] != null ? slices[i].GetComponentInChildren<MeshFilter>() : null;
                var renderer = slices[i] != null ? slices[i].GetComponentInChildren<MeshRenderer>() : null;
                if (surface == null || filter == null || renderer == null || renderer.sharedMaterials.Length != 1 ||
                    renderer.sharedMaterial != surface)
                    throw new InvalidOperationException("Сначала пересобери яблоки пунктом 1.");
                CatCooksTatinAppleArt.ValidateCutFaces(filter.sharedMesh, i < slices.Length - 1, i > 0);
            }
            Material fan = CatCooksTatinAppleArt.FanMaterial(Root, surface.GetTexture("_BaseMap"));
            List<Cookware> pans = FindPans(true);
            if (a == null)
            {
                a = ScriptableObject.CreateInstance<TatinAssets>();
                AssetDatabase.CreateAsset(a, AssetsPath);
            }
            a.Apple = apple; a.Caramel = caramel; a.BurntCaramel = burnt; a.Slices = slices; a.AppleFan = fan;
            EditorUtility.SetDirty(a);
            foreach (Cookware cw in pans)
            {
                TatinPan pan = cw.GetComponent<TatinPan>();
                if (pan == null) pan = Undo.AddComponent<TatinPan>(cw.gameObject);
                if (cw.GetComponent<CookwareHeat>() == null)
                {
                    if (cw.GetComponent("PotThermal") != null)
                    {
                        log.AppendLine($"⚠ «{cw.name}» использует PotThermal. Для карамели нужен CookwareHeat.");
                    }
                    else Undo.AddComponent<CookwareHeat>(cw.gameObject);
                }
                Collider inside = cw.InsideVolume;
                CookwareLiquidVisual liquid = cw.GetComponentInChildren<CookwareLiquidVisual>(true);
                Bounds bounds = inside != null ? inside.bounds : default;
                bool measured = TryMeasurePan(cw, out Vector3 rim, out float r, out float depth);
                if (!measured)
                {
                    rim = cw.MouthPoint;
                    Vector2 bottom = liquid != null ? liquid.BottomHalfSizeWorld : Vector2.zero;
                    r = Mathf.Min(bottom.x, bottom.y);
                    if (r < .15f) r = Mathf.Min(bounds.extents.x, bounds.extents.z);
                    if (r < .15f) r = .61f;
                    depth = bounds.size.y > .035f ? bounds.size.y : liquid != null ? liquid.RimHeightWorld : .12f;
                }
                var so = new SerializedObject(pan);
                so.FindProperty("_center").vector3Value = cw.transform.InverseTransformPoint(rim);
                so.FindProperty("_localUp").vector3Value = cw.transform.InverseTransformDirection(Vector3.up);
                so.FindProperty("_radius").floatValue = Mathf.Max(.15f, r);
                so.FindProperty("_depth").floatValue = Mathf.Max(.035f, depth);
                so.ApplyModifiedProperties();
                SceneDirty(cw);
                log.AppendLine($"✔ «{cw.name}» · Ø дна {r * 200f:0} см · {(measured ? "по модели сковороды" : "по профилю тары")}");
            }
            log.AppendLine("✔ Веер использует один меш и один материал. Цвет слайсов и оседание при тушении рассчитывает шейдер.");
            log.AppendLine("Сохрани сцену. Вари карамель с 160 °C. Яблочный слой тушится примерно 30 с.");
        });

        private static bool TryMeasurePan(Cookware cookware, out Vector3 rim, out float radius, out float depth)
        {
            rim = default;
            radius = depth = 0f;
            foreach (MeshFilter filter in cookware.GetComponentsInChildren<MeshFilter>(true))
            {
                Mesh mesh = filter.sharedMesh;
                if (mesh == null || (!string.Equals(mesh.name, "pan", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(filter.name, "pan", StringComparison.OrdinalIgnoreCase))) continue;

                Transform frame = filter.transform;
                Bounds bounds = mesh.bounds;
                Vector3 localUp = frame.InverseTransformDirection(Vector3.up);
                int vertical = 0;
                for (int i = 1; i < 3; i++)
                    if (Mathf.Abs(localUp[i]) > Mathf.Abs(localUp[vertical])) vertical = i;
                Vector3 sizes = Vector3.zero;
                for (int i = 0; i < 3; i++)
                {
                    Vector3 axis = Vector3.zero;
                    axis[i] = bounds.size[i];
                    sizes[i] = frame.TransformVector(axis).magnitude;
                }
                float across = Mathf.Min(sizes[(vertical + 1) % 3], sizes[(vertical + 2) % 3]);
                depth = sizes[vertical];
                if (across < .05f || depth <= .005f || depth > across * .36f) continue;

                // У сетки pan из FBX внутреннее дно R 0,110 м, наружная кромка R 0,140706 м.
                // Размер модели в мире уже содержит масштаб всей иерархии сковороды.
                radius = across * .5f * (.110f / .140706f);
                rim = frame.TransformPoint(bounds.center) + Vector3.up * depth * .5f;
                return true;
            }
            return false;
        }

        [MenuItem("CatCooks/Блюда/Тарт Татен/3. Замес песочного теста", false, 30)]
        private static void Mixing() => Run("Замес песочного теста", log => ConfigureMix(RequireAssets(),log));
        internal static TatinDough WellingtonDough(StringBuilder log)
        {
            DS.EnsureDir(Root);
            var a=AssetDatabase.LoadAssetAtPath<TatinAssets>(AssetsPath);
            if(!a){a=ScriptableObject.CreateInstance<TatinAssets>();AssetDatabase.CreateAsset(a,AssetsPath);}
            if(!a.DoughPrefab || !a.Dough || !a.Flour || !a.Butter || !a.Water || !a.Salt)ConfigureMix(a,log);
            a.RollingEnabled=true;
            EditorUtility.SetDirty(a);
            return a.DoughPrefab;
        }
        static void ConfigureMix(TatinAssets a,StringBuilder log)
        {
            ProductDef flour = DS.Find("Мука пшеничная") ?? DS.Find("Пшеничная мука") ?? DS.Find("Мука");
            ProductDef butter = DS.Find("Сливочное масло") ?? DS.Find("Масло сливочное");
            ProductDef water = DS.Find("Вода"), salt = DS.Find("Соль") ?? DS.Find("Соль морская");
            if (flour == null || butter == null || water == null || salt == null)
                throw new InvalidOperationException("Нужны пшеничная мука, обычное сливочное масло, вода и соль.");
            string dir = DS.ProductsDir();
            ushort next = (ushort)(DS.MaxId() + 1);
            FoodGroupDef group = (DS.Find("Тесто для пельменей") ?? DS.Find("Тесто дрожжевое"))?.Group ?? flour.Group;
            if (group == null) throw new InvalidOperationException("Не найдена группа теста.");
            a.Flour = flour; a.Butter = butter; a.Water = water; a.Salt = salt;
            a.Dough = DS.Ensure("Песочное тесто", group, new Color(.86f, .69f, .43f), .38f, true, dir, ref next, log);
            a.Slop = DS.Find(CookRecipeBook.Slop) ??
                     DS.Ensure(CookRecipeBook.Slop, group, new Color(.46f, .34f, .17f), .14f, true, dir, ref next, log);
            a.Pastry = PastryMaterial();
            a.DoughPrefab = MakePrefab<TatinDough>("Tatin_Dough", a, log);
            SaveProducts(a, log);
            CatCooksShashlikMeat.RefreshNetworkPrefabs(log);
            log.AppendLine("На 12 порц. муки для 5★ подходят 5–7 порц. масла, 2–4 порц. воды и 1–2 дозы соли.");
            log.AppendLine("На другой объём допуски покажет подсказка тары. Замес 8 с, затем останови.");
            log.AppendLine("Включи барабан или миксер в большой таре. Останови замес. ЛКМ пустой лапой по тесту — отломить и взять крупный кусок.");
            log.AppendLine("Бетоновоз также выдаёт весь ком через слив после остановки барабана.");
        }

        [MenuItem("CatCooks/Блюда/Тарт Татен/4. Каток и укладка", false, 40)]
        private static void Rolling() => Run("Каток и укладка", log =>
        {
            var a = RequireAssets();
            if (a.DoughPrefab == null) throw new InvalidOperationException("Сначала выполни этап 3.");
            SetOnPans("_canCover");
            a.RollingEnabled = true;
            EditorUtility.SetDirty(a);
            var roller = Object.FindFirstObjectByType<RoadRollerVehicle>(FindObjectsInactive.Include);
            var sheet = Object.FindFirstObjectByType<WaterproofRollItem>(FindObjectsInactive.Include);
            if (roller == null || sheet == null)
                log.AppendLine("⚠ В открытой сцене проверь каток и WaterproofRollItem.");
            log.AppendLine("G — опустить тесто, ЛКМ — бросить. Следующие шары соединяются с тестом при падении на него. Голый пол снимает одну звезду.");
            log.AppendLine("Раскатай тесто катком примерно до диаметра сковороды.");
            log.AppendLine("Возьми лист (F) и уложи на сковороду (ЛКМ). Заправь выступы пустой лопатой или мастерком (ЛКМ).");
            log.AppendLine("Сохрани сцену.");
        });

        [MenuItem("CatCooks/Блюда/Тарт Татен/5. Выпечка в открытой сковороде", false, 50)]
        private static void Baking() => Run("Выпечка в открытой сковороде", log =>
        {
            RequireAssets();
            SetOnPans("_canBake", "_canCover");
            log.AppendLine($"Выпекай без крышки при {TatinRules.BakeMinC:0}–{TatinRules.BakeMaxC:0} °C, ориентир {TatinRules.BakeSeconds:0} с.");
            log.AppendLine("Снимай с огня в зелёном окне. Оценка учитывает яблоки, карамель, замес и время выпечки. Сохрани сцену.");
        });

        [MenuItem("CatCooks/Блюда/Тарт Татен/6. Снятие, нарезка и подача", false, 60)]
        private static void Serving() => Run("Снятие, нарезка и подача", log =>
        {
            var a = RequireAssets();
            if (a.Dough == null || a.Pastry == null) throw new InvalidOperationException("Сначала выполни этап 3.");
            if (FindPans(false).TrueForAll(c => !HasFlag(c, "_canBake")))
                throw new InvalidOperationException("Сначала включи выпечку через этап 5.");
            ushort next = (ushort)(DS.MaxId() + 1);
            a.Portion = DS.Ensure("Тарт Татен", a.Dough.Group, new Color(.73f, .40f, .14f), .25f,
                true, DS.ProductsDir(), ref next, log);
            a.PortionPrefab = MakePrefab<TatinPortion>("Tatin_Portion", a, log);
            a.TartPrefab = MakePrefab<TatinTart>("Tatin_Whole", a, log);
            SaveProducts(a, log);
            SetOnPans("_canServe", "_canBake");
            CatCooksShashlikMeat.RefreshNetworkPrefabs(log);
            log.AppendLine("ЛКМ пустой лапой по сковороде — снять тарт. ЛКМ по ровной поверхности — поставить его яблоками вверх.");
            log.AppendLine("Поставленный тарт режется ручной пилой или бензопилой по одной порции на кота.");
            log.AppendLine("ЛКМ порцией на тарелку для десерта. Сохрани сцену.");
        });

        private static Material PastryMaterial()
        {
            const string path = Root + "/M_Shortcrust.mat";
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m != null) return m;
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(Root + "/Shortcrust.shader");
            if (shader == null) throw new InvalidOperationException("Не найден шейдер Shortcrust.");
            m = new Material(shader);
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        private static T MakePrefab<T>(string name, TatinAssets assets, StringBuilder log) where T : NetworkBehaviour
        {
            string path = $"{Root}/{name}.prefab";
            GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (existing != null && existing.TryGetComponent(out T component)) return component;
            var obj = new GameObject(name);
            try
            {
                int layer = LayerMask.NameToLayer("Food");
                if (layer >= 0) obj.layer = layer;
                obj.AddComponent<MeshFilter>();
                obj.AddComponent<MeshRenderer>().sharedMaterial = assets.Pastry;
                obj.AddComponent<BoxCollider>().size = Vector3.one * .25f;
                var rb = obj.AddComponent<Rigidbody>();
                rb.mass = typeof(T) == typeof(TatinTart) ? 8f : typeof(T) == typeof(TatinDough) ? 2f : .22f;
                rb.interpolation = RigidbodyInterpolation.Interpolate;
                rb.angularDamping = 3f;
                obj.AddComponent<NetworkObject>();
                obj.AddComponent<NetworkTransform>();
                if (typeof(T) == typeof(TatinPortion))
                {
                    var food = new SerializedObject(obj.AddComponent<FoodPiece>());
                    DS.SetObj(food, "_product", assets.Portion);
                    DS.SetInt(food, "_count", 1);
                    DS.SetInt(food, "_startState", (int)FoodState.Baked);
                    food.ApplyModifiedPropertiesWithoutUndo();
                }
                obj.AddComponent<T>();
                GameObject prefab = PrefabUtility.SaveAsPrefabAsset(obj, path);
                if (prefab == null) throw new InvalidOperationException($"Не удалось сохранить «{name}».");
                CatCooksShashlikMeat.SetHash(prefab, log);
                return prefab.GetComponent<T>();
            }
            finally { Object.DestroyImmediate(obj); }
        }

        private static TatinAssets RequireAssets()
        {
            var assets = AssetDatabase.LoadAssetAtPath<TatinAssets>(AssetsPath);
            if (assets == null) throw new InvalidOperationException("Сначала настрой сковороду в этапе 2.");
            return assets;
        }

        private static void SaveProducts(TatinAssets assets, StringBuilder log)
        {
            EditorUtility.SetDirty(assets);
            AssetDatabase.SaveAssets();
            var db = Object.FindFirstObjectByType<FoodDatabase>(FindObjectsInactive.Include);
            if (db == null) { log.AppendLine("⚠ Открой кухонную сцену с FoodDatabase и повтори этап."); return; }
            db.CollectFromProject();
            SceneDirty(db);
            CookRecipeBook.Reload();
        }

        private static List<Cookware> FindPans(bool add)
        {
            var selected = Selection.activeGameObject != null ? Selection.activeGameObject.GetComponentInParent<Cookware>() : null;
            if (selected != null && IsPan(selected) && (add || selected.GetComponent<TatinPan>() != null))
                return new List<Cookware> { selected };

            var pans = new List<Cookware>();
            var standard = new List<Cookware>();
            foreach (Cookware cw in Object.FindObjectsByType<Cookware>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (!IsPan(cw) || (!add && cw.GetComponent<TatinPan>() == null)) continue;
                pans.Add(cw);
                if (cw.Def.name == "Cookware_Pan") standard.Add(cw);
            }
            if (pans.Count == 0) throw new InvalidOperationException("Открой кухонную сцену и выдели сковороду. Сначала выполни этап 2.");
            return add && standard.Count > 0 ? standard : pans;
        }

        private static bool IsPan(Cookware cw)
            => cw.Def != null && (cw.Def.HeatProcess == FoodProcess.Fry || cw.Def.Title.ToLowerInvariant().Contains("сковород"));

        private static bool HasFlag(Cookware cw, string name) =>
            new SerializedObject(cw.GetComponent<TatinPan>()).FindProperty(name).boolValue;

        private static void SetOnPans(string flag, string prerequisite = null)
        {
            var pans = FindPans(false);
            if (prerequisite != null && pans.TrueForAll(cw => !HasFlag(cw, prerequisite)))
                throw new InvalidOperationException("Сначала выполни предыдущий этап на этой сковороде.");
            foreach (Cookware cw in pans)
            {
                if (prerequisite != null && !HasFlag(cw, prerequisite)) continue;
                var pan = cw.GetComponent<TatinPan>();
                var so = new SerializedObject(pan);
                so.FindProperty(flag).boolValue = true;
                so.ApplyModifiedProperties();
                SceneDirty(pan);
            }
        }

        private static void SceneDirty(Component component)
        {
            EditorUtility.SetDirty(component);
            if (PrefabUtility.IsPartOfPrefabInstance(component))
                PrefabUtility.RecordPrefabInstancePropertyModifications(component);
            EditorSceneManager.MarkSceneDirty(component.gameObject.scene);
        }

        private static void Run(string title, Action<StringBuilder> action)
        {
            var log = new StringBuilder();
            try
            {
                action(log);
                AssetDatabase.SaveAssets();
            }
            catch (Exception exception)
            {
                log.AppendLine("✖ " + exception.Message);
                Debug.LogException(exception);
            }
            DS.Done("Тарт Татен · " + title, log);
        }
    }
}
#endif
