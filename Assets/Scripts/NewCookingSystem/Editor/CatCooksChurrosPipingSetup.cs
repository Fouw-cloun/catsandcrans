#if UNITY_EDITOR
using System;
using System.Text;
using FishNet.Component.Transforming;
using FishNet.Object;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace CatCooks.Food
{
    internal static class CatCooksChurrosPipingSetup
    {
        private const string Root = "Assets/CatCooks/Food/Churros";
        private const string Art = Root + "/Piping";
        private const string Data = Root + "/Resources/Churros";
        private static readonly string[] ShapeNames = { "Straight", "Arc", "Wave", "Curl" };

        [MenuItem("CatCooks/Блюда/Чуррос/2. Шприц и жарка", false, 20)]
        private static void Install()
        {
            try
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode)
                    throw new InvalidOperationException("Останови Play Mode.");
                ProductDef dough = CatCooksDessertSetup.Find(ChurrosDoughPot.DoughTitle);
                ProductDef lumpy = CatCooksDessertSetup.Find(ChurrosDoughPot.LumpyTitle);
                if (dough == null || lumpy == null)
                    throw new InvalidOperationException("Выполни этап 1 на кастрюле с тестом.");
                if (CodAssets.Get?.Oil == null)
                    throw new InvalidOperationException("Сначала настрой продукты «Фиш энд чипс» с подсолнечным маслом.");

                Cookware pan = FindPan();
                if (pan == null || pan.Def == null || !pan.gameObject.scene.IsValid() ||
                    pan.GetComponentInChildren<CookwareLiquidVisual>(true) == null)
                    throw new InvalidOperationException("Выдели сковороду с CookwareLiquidVisual в Hierarchy.");
                FoodDatabase db = Object.FindFirstObjectByType<FoodDatabase>(FindObjectsInactive.Include);
                if (db == null) throw new InvalidOperationException("Открой кухонную сцену с FoodDatabase.");

                MakeFolder(Root, "Piping");
                MakeFolder(Root, "Resources");
                MakeFolder(Root + "/Resources", "Churros");
                var log = new StringBuilder("[Чуррос] Шприц и жарка");
                int freeId = CatCooksDessertSetup.MaxId() + 1;
                if (freeId > ushort.MaxValue - 1) throw new InvalidOperationException("Нет свободного Id продукта.");
                ushort next = (ushort)freeId;
                ProductDef churro = CatCooksDessertSetup.Ensure("Чуррос", dough.Group,
                    new Color(.88f, .49f, .16f), .35f, true, CatCooksDessertSetup.ProductsDir(), ref next, log);
                if (churro == null) throw new InvalidOperationException("Не создан продукт «Чуррос».");
                churro.Solid = true;
                EditorUtility.SetDirty(churro);

                const string dataPath = Data + "/ChurrosAssets.asset";
                ChurrosAssets assets = AssetDatabase.LoadAssetAtPath<ChurrosAssets>(dataPath);
                if (assets == null)
                {
                    assets = ScriptableObject.CreateInstance<ChurrosAssets>();
                    AssetDatabase.CreateAsset(assets, dataPath);
                }
                assets.Dough = dough;
                assets.LumpyDough = lumpy;
                assets.Churro = churro;
                assets.Shapes = new Mesh[ChurrosAssets.ShapeCount];
                for (int shape = 0; shape < assets.Shapes.Length; shape++)
                    assets.Shapes[shape] = SaveShape(shape);
                assets.Raw = Paint("ChurroRaw", new Color(1f, .89f, .63f), new Color(.91f, .72f, .43f), .36f, .10f);
                assets.Golden = Paint("ChurroGolden", new Color(1f, .76f, .36f), new Color(.69f, .30f, .075f), .30f, .47f);
                assets.Burnt = Paint("ChurroBurnt", new Color(.44f, .23f, .105f), new Color(.16f, .076f, .035f), .20f, .58f);
                assets.PiecePrefab = MakePiece(assets, log);
                EditorUtility.SetDirty(assets);

                if (pan.GetComponent<CookwareHeat>() == null) Undo.AddComponent<CookwareHeat>(pan.gameObject);
                if (pan.GetComponent<CodOilPan>() == null) Undo.AddComponent<CodOilPan>(pan.gameObject);
                EditorSceneManager.MarkSceneDirty(pan.gameObject.scene);
                AssetDatabase.SaveAssets();
                db.CollectFromProject();
                EditorUtility.SetDirty(db);
                EditorSceneManager.MarkSceneDirty(db.gameObject.scene);
                CatCooksShashlikMeat.RefreshNetworkPrefabs(log);
                EditorGUIUtility.PingObject(pan);
                log.AppendLine($"\nСковорода «{pan.name}» · {FoodUnits.Describe(CodOilPan.MinimumOilFor(pan.Def.Capacity), CookUnit.Bucket)} масла.");
                log.AppendLine("Возьми существующий PipingBag. ЛКМ по тесту, затем зажми ЛКМ над маслом, веди носик и отпусти.");
                log.AppendLine("Золотистую палочку вынь ЛКМ пустой лопатой. Сохрани сцену.");
                if (Object.FindFirstObjectByType<PipingBagItem>(FindObjectsInactive.Include) == null)
                    log.AppendLine("В открытой сцене не найден PipingBagItem. Добавь свой готовый шприц.");
                Debug.Log(log.ToString(), pan);
            }
            catch (Exception error)
            {
                Debug.LogError("[Чуррос] " + error.Message);
            }
        }

        private static Cookware FindPan()
        {
            GameObject selected = Selection.activeGameObject;
            Cookware pan = selected != null ? selected.GetComponentInParent<Cookware>() : null;
            if (pan != null && pan.Def != null &&
                (pan.Def.Kind == CookwareKind.Flat || pan.Def.HeatProcess == FoodProcess.Fry))
                return pan;
            foreach (CodOilPan existing in Object.FindObjectsByType<CodOilPan>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (existing.gameObject.scene == UnityEngine.SceneManagement.SceneManager.GetActiveScene())
                    return existing.GetComponent<Cookware>();
            return null;
        }

        private static void MakeFolder(string parent, string name)
        {
            if (!AssetDatabase.IsValidFolder(parent + "/" + name)) AssetDatabase.CreateFolder(parent, name);
        }

        private static ChurroPieceLook MakePiece(ChurrosAssets assets, StringBuilder log)
        {
            const string path = Art + "/Churro.prefab";
            GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (existing != null && existing.TryGetComponent(out ChurroPieceLook saved))
            {
                CatCooksShashlikMeat.SetHash(existing, log);
                return saved;
            }
            var root = new GameObject("Churro");
            try
            {
                int layer = LayerMask.NameToLayer("Food");
                if (layer >= 0) root.layer = layer;
                var model = new GameObject("Model") { layer = root.layer };
                model.transform.SetParent(root.transform, false);
                MeshFilter filter = model.AddComponent<MeshFilter>();
                filter.sharedMesh = assets.Shapes[0];
                MeshRenderer renderer = model.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = assets.Golden;

                BoxCollider box = root.AddComponent<BoxCollider>();
                box.center = filter.sharedMesh.bounds.center;
                box.size = filter.sharedMesh.bounds.size;
                Rigidbody body = root.AddComponent<Rigidbody>();
                body.mass = .6f;
                body.angularDamping = 2.4f;
                body.interpolation = RigidbodyInterpolation.Interpolate;
                body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;

                root.AddComponent<NetworkObject>();
                root.AddComponent<NetworkTransform>();
                var food = new SerializedObject(root.AddComponent<FoodPiece>());
                CatCooksDessertSetup.SetObj(food, "_product", assets.Churro);
                CatCooksDessertSetup.SetInt(food, "_count", 1);
                CatCooksDessertSetup.SetInt(food, "_startState", (int)FoodState.Fried);
                food.FindProperty("_canPickup").boolValue = true;
                food.ApplyModifiedPropertiesWithoutUndo();

                var view = new SerializedObject(root.AddComponent<ChurroPieceLook>());
                view.FindProperty("_model").objectReferenceValue = filter;
                view.FindProperty("_renderer").objectReferenceValue = renderer;
                view.ApplyModifiedPropertiesWithoutUndo();
                GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
                if (prefab == null) throw new InvalidOperationException("Не удалось сохранить префаб чуррос.");
                CatCooksShashlikMeat.SetHash(prefab, log);
                return prefab.GetComponent<ChurroPieceLook>();
            }
            finally { Object.DestroyImmediate(root); }
        }

        private static Material Paint(string name, Color light, Color dark, float gloss, float speckles)
        {
            string path = Art + "/" + name + ".mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat != null) return mat;
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            if (lit == null) throw new InvalidOperationException("Не найден URP Lit.");

            const int w = 256, h = 128;
            var texture = new Texture2D(w, h, TextureFormat.RGBA32, true)
            {
                name = name + " Color",
                filterMode = FilterMode.Trilinear,
                wrapMode = TextureWrapMode.Repeat
            };
            var pixels = new Color32[w * h];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float u = x / (float)(w - 1);
                float ring = y * (2f * Mathf.PI / (h - 1));
                float p = Mathf.Cos(ring), q = Mathf.Sin(ring);
                float broad = Mathf.PerlinNoise(u * 7f + 6f + p * 1.5f, q * 1.5f + 10f);
                float crumb = Mathf.PerlinNoise(u * 65f + 57f + p * 5f, q * 5f + 20f);
                float fleck = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.51f, .82f, crumb));
                float grooves = .5f - .5f * Mathf.Cos(ring * 8f);
                pixels[y * w + x] = Color.Lerp(light, dark,
                    Mathf.Clamp01(.22f * grooves + .35f * broad + speckles * fleck));
            }
            texture.SetPixels32(pixels);
            texture.Apply(true);
            AssetDatabase.CreateAsset(texture, Art + "/" + name + "_Color.asset");
            mat = new Material(lit) { name = name };
            mat.SetTexture("_BaseMap", texture);
            mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_Smoothness", gloss);
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        private static Mesh SaveShape(int shape)
        {
            Mesh mesh = MakeShape(shape);
            string path = Art + "/Churro_" + ShapeNames[shape] + ".asset";
            Mesh previous = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (previous == null) { AssetDatabase.CreateAsset(mesh, path); return mesh; }
            EditorUtility.CopySerialized(mesh, previous);
            Object.DestroyImmediate(mesh);
            return previous;
        }

        private static Vector2 Spine(int shape, float t)
        {
            float x = (t - .5f) * .76f;
            switch (shape)
            {
                case 1: return new Vector2(x, .24f * Mathf.Sin(Mathf.PI * t) - .11f);
                case 2: return new Vector2(x, .11f * Mathf.Sin(2f * Mathf.PI * t));
                case 3:
                    float angle = t * (2f * Mathf.PI * 1.14f) + .28f;
                    return new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * Mathf.Lerp(.105f, .35f, t);
                default: return new Vector2(x, .021f * Mathf.Sin(t * 7f));
            }
        }

        private static Mesh MakeShape(int shape)
        {
            const int sides = 32, bands = 22;
            const int stride = sides + 1;
            int front = (bands + 1) * stride;
            int back = front + 1;
            var vertices = new Vector3[back + 1];
            var uv = new Vector2[vertices.Length];
            var triangles = new int[(bands + 1) * sides * 6];
            int index = 0;
            for (int band = 0; band <= bands; band++)
            {
                float t = band / (float)bands;
                Vector2 p = Spine(shape, t);
                Vector2 along = (Spine(shape, Mathf.Min(1f, t + .01f)) - Spine(shape, Mathf.Max(0f, t - .01f))).normalized;
                Vector3 side = new Vector3(-along.y, 0f, along.x);
                float end = Mathf.SmoothStep(.055f, 1f, Mathf.Clamp01(Mathf.Min(t, 1f - t) / .085f));
                for (int i = 0; i <= sides; i++)
                {
                    float a = i * (2f * Mathf.PI / sides);
                    Vector3 radial = side * Mathf.Cos(a) + Vector3.up * Mathf.Sin(a);
                    float ribs = 1f + .155f * Mathf.Cos(a * 8f);
                    float rough = 1f + .022f * Mathf.Sin(t * 23f + a * 3f + shape);
                    int v = band * stride + i;
                    Vector3 core = new Vector3(p.x, .045f + .012f * Mathf.Sin(t * 7f + shape), p.y);
                    vertices[v] = core + radial * (.076f * ribs * end * rough);
                    uv[v] = new Vector2(t, i / (float)sides);
                    if (band == bands || i == sides) continue;
                    triangles[index++] = v;
                    triangles[index++] = v + stride;
                    triangles[index++] = v + 1;
                    triangles[index++] = v + 1;
                    triangles[index++] = v + stride;
                    triangles[index++] = v + stride + 1;
                }
            }
            vertices[front] = (vertices[0] + vertices[sides / 2]) * .5f;
            vertices[back] = (vertices[bands * stride] + vertices[bands * stride + sides / 2]) * .5f;
            uv[front] = new Vector2(0f, .5f);
            uv[back] = new Vector2(1f, .5f);
            for (int side = 0; side < sides; side++)
            {
                triangles[index++] = front;
                triangles[index++] = side;
                triangles[index++] = side + 1;
                triangles[index++] = back;
                triangles[index++] = bands * stride + side + 1;
                triangles[index++] = bands * stride + side;
            }
            Mesh mesh = new Mesh { name = "Чуррос " + ShapeNames[shape] };
            mesh.vertices = vertices;
            mesh.uv = uv;
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
            mesh.normals = BlendSeams(mesh.normals, bands, stride);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Vector3[] BlendSeams(Vector3[] normals, int bands, int stride)
        {
            for (int band = 0; band <= bands; band++)
            {
                int left = band * stride, right = left + stride - 1;
                normals[left] = normals[right] = (normals[left] + normals[right]).normalized;
            }
            return normals;
        }
    }
}
#endif
