#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using DS = CatCooks.Food.CatCooksDessertSetup;
using SH = CatCooks.Food.CookRecipeBook.Shashlik;

namespace CatCooks.Food
{
    /// <summary>
    /// ШАШЛЫК → 3. РЕШЁТКА-ВРЕЗКА: префаб кубика мяса + решётка в сцене (над ведром).
    /// Решётка ставится в точку выделенного объекта (выдели ведро — встанет над ним) или перед камерой сцены.
    /// </summary>
    public static class CatCooksShashlikGrid
    {
        private const string SupplyRoot = "Assets/CatCooks/Supply";
        private const string ModelDir = SupplyRoot + "/Models", MatDir = SupplyRoot + "/Materials", ProductDir = SupplyRoot + "/Products";
        private const string ChunkPath = ProductDir + "/Shashlik_Kubik.prefab";
        private const float Chunk = 0.15f;                    // ребро кубика (мир крупный ×4)
        private const float Top = 0.95f, Half = 0.5f;         // высота решётки и половина ширины — под ведро

        [MenuItem("CatCooks/Шашлык/3. Решётка-врезка: резать мясо кубиками (поставить в сцену)", priority = 342)]
        public static void MakeGrid()
        {
            var log = new StringBuilder("ШАШЛЫК → 3. Решётка-врезка\n");
            Dir(ModelDir); Dir(MatDir); Dir(ProductDir);
            ProductDef neck = DS.Find(SH.Neck);
            if (neck == null) log.AppendLine("⚠ нет «Свиная шея» — сначала Шашлык → 1 (кубики берут продукт куска, так что решётка всё равно режет любое сырое мясо)");

            GameObject chunk = ChunkPrefab(neck, log);
            if (chunk == null) { DS.Done("Шашлык — врезка", log); return; }

            // место: над выделенным объектом (ведро) или перед камерой сцены
            Vector3 pos; Quaternion rot = Quaternion.identity;
            GameObject sel = Selection.activeGameObject;
            if (sel != null && sel.scene.IsValid())
            {
                Bounds b = BoundsOf(sel);
                pos = new Vector3(b.center.x, b.min.y, b.center.z);
                log.AppendLine($"  ставлю над «{sel.name}»");
            }
            else
            {
                SceneView sv = SceneView.lastActiveSceneView;
                pos = sv != null ? sv.pivot : Vector3.zero;
                if (Physics.Raycast(pos + Vector3.up * 3f, Vector3.down, out RaycastHit hit, 20f, ~0, QueryTriggerInteraction.Ignore)) pos = hit.point;
                log.AppendLine("  ничего не выделено — ставлю в центр окна сцены (выдели ведро и повтори, чтобы встала над ним)");
            }

            GameObject root = new GameObject("Решётка-врезка (шашлык)");
            Undo.RegisterCreatedObjectUndo(root, "Решётка-врезка");
            root.transform.SetPositionAndRotation(pos, rot);
            Material steel = Mat("M_Grid_Steel", new Color(0.42f, 0.43f, 0.46f), log);
            Material rust = Mat("M_Grid_Rebar", new Color(0.55f, 0.30f, 0.18f), log);

            // ножки (без коллайдеров — ведро встаёт под решётку свободно)
            for (int i = 0; i < 4; i++)
            {
                float sx = (i & 1) == 0 ? -1f : 1f, sz = (i & 2) == 0 ? -1f : 1f;
                Part(root.transform, PrimitiveType.Cylinder, new Vector3(sx * Half, Top * 0.5f, sz * Half), new Vector3(0.05f, Top * 0.5f, 0.05f), steel, false);
            }
            // рама
            Part(root.transform, PrimitiveType.Cube, new Vector3(0f, Top, -Half), new Vector3(Half * 2f + 0.06f, 0.06f, 0.06f), steel, false);
            Part(root.transform, PrimitiveType.Cube, new Vector3(0f, Top, Half), new Vector3(Half * 2f + 0.06f, 0.06f, 0.06f), steel, false);
            Part(root.transform, PrimitiveType.Cube, new Vector3(-Half, Top, 0f), new Vector3(0.06f, 0.06f, Half * 2f), steel, false);
            Part(root.transform, PrimitiveType.Cube, new Vector3(Half, Top, 0f), new Vector3(0.06f, 0.06f, Half * 2f), steel, false);
            // ножи-арматура крест-накрест (ребром вверх)
            for (int i = -3; i <= 3; i++)
            {
                float t = i * (Half * 2f / 7f);
                Part(root.transform, PrimitiveType.Cube, new Vector3(t, Top + 0.01f, 0f), new Vector3(0.025f, 0.07f, Half * 2f), rust, false);
                Part(root.transform, PrimitiveType.Cube, new Vector3(0f, Top + 0.005f, t), new Vector3(Half * 2f, 0.06f, 0.025f), rust, false);
            }
            // коллайдер решётки: кусок лежит на ней, кубики (меньше ячейки) — проваливаются
            BoxCollider bc = root.AddComponent<BoxCollider>();
            bc.center = new Vector3(0f, Top, 0f);
            bc.size = new Vector3(Half * 2f, 0.08f, Half * 2f);
            Transform drop = new GameObject("Кубики падают отсюда").transform;
            drop.SetParent(root.transform, false);
            drop.localPosition = new Vector3(0f, Top - 0.22f, 0f);

            ShashlikCutGrid g = root.AddComponent<ShashlikCutGrid>();
            g.EditorSetup(chunk, drop);
            EditorUtility.SetDirty(g);
            EditorSceneManager.MarkSceneDirty(root.scene);
            Selection.activeGameObject = root;
            log.AppendLine($"✔ «{root.name}» в сцене: решётка {Half * 2f:0.0}×{Half * 2f:0.0} м на высоте {Top:0.00} м, под неё — ведро.");
            log.AppendLine("  Брось сверху кусок свиньи или ломоть — упадёт кубиками в ведро (порций сколько было в куске).");
            log.AppendLine("  Fish-Networking → Refresh Default Prefabs (кубик Shashlik_Kubik). СОХРАНИ СЦЕНУ.");
            DS.Done("Шашлык — врезка", log);
        }

        // ───────────────────────── кубик ─────────────────────────

        private static GameObject ChunkPrefab(ProductDef neck, StringBuilder log)
        {
            Mesh m = SaveMesh(ChunkMesh(), "Shashlik_Kubik", log);
            Material meat = Mat("M_Shashlik_Meat", new Color(0.84f, 0.42f, 0.40f), log);
            Material fat = Mat("M_Shashlik_Fat", new Color(0.97f, 0.90f, 0.84f), log);
            var go = new GameObject("Shashlik_Kubik");
            try
            {
                int foodLayer = LayerMask.NameToLayer("Food");
                if (foodLayer >= 0) go.layer = foodLayer;
                go.AddComponent<MeshFilter>().sharedMesh = m;
                go.AddComponent<MeshRenderer>().sharedMaterials = new[] { meat, fat };
                BoxCollider col = go.AddComponent<BoxCollider>();
                col.center = m.bounds.center; col.size = m.bounds.size;
                Rigidbody rb = go.AddComponent<Rigidbody>();
                rb.mass = 0.3f; rb.interpolation = RigidbodyInterpolation.Interpolate;
                rb.linearDamping = 0.8f; rb.angularDamping = 2f;
                rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                DS.AddByName(go, "NetworkObject", log);
                DS.AddByName(go, "NetworkTransform", log);
                FoodPiece fp = go.AddComponent<FoodPiece>();
                var so = new SerializedObject(fp);
                DS.SetObj(so, "_product", neck);
                DS.SetInt(so, "_count", 1);
                DS.SetInt(so, "_startState", (int)FoodState.Pieces);
                so.ApplyModifiedPropertiesWithoutUndo();
                GameObject saved = PrefabUtility.SaveAsPrefabAsset(go, ChunkPath, out bool ok);
                if (!ok || saved == null) { log.AppendLine($"✖ кубик не сохранился: {ChunkPath}"); return null; }
                log.AppendLine($"✔ префаб кубика {ChunkPath} — ребро {Chunk * 100f:0} см, 1 порция «Кусочки» (продукт — как у разрезанного куска)");
                return saved;
            }
            finally { Object.DestroyImmediate(go); }
        }

        /// <summary>Кубик мяса чуть неровный; сабмеш 1 — полоска жира сверху.</summary>
        private static Mesh ChunkMesh()
        {
            float h = Chunk * 0.5f;
            var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>();
            var meatT = new List<int>(); var fatT = new List<int>();
            Vector3[] dirs = { Vector3.up, Vector3.down, Vector3.right, Vector3.left, Vector3.forward, Vector3.back };
            for (int f = 0; f < 6; f++)
            {
                Vector3 d = dirs[f];
                Vector3 a = Vector3.Cross(d, Mathf.Abs(d.y) > 0.5f ? Vector3.right : Vector3.up).normalized, b = Vector3.Cross(d, a);
                int i0 = v.Count;
                for (int k = 0; k < 4; k++)
                {
                    float sa = (k == 0 || k == 3) ? -1f : 1f, sb = k < 2 ? -1f : 1f;
                    Vector3 p = d * h + a * h * sa + b * h * sb;
                    p += new Vector3(Mathf.Sin(p.y * 41f), Mathf.Sin(p.z * 37f), Mathf.Sin(p.x * 43f)) * h * 0.08f;   // неровный
                    v.Add(p); n.Add(d); uv.Add(new Vector2((sa + 1f) * 0.5f, (sb + 1f) * 0.5f));
                }
                var list = f == 0 ? fatT : meatT;
                list.AddRange(new[] { i0, i0 + 1, i0 + 2, i0, i0 + 2, i0 + 3 });
            }
            var m = new Mesh { name = "Shashlik_Kubik" };
            m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv);
            m.subMeshCount = 2;
            m.SetTriangles(meatT, 0); m.SetTriangles(fatT, 1);
            FixWinding(m);
            m.RecalculateBounds();
            return m;
        }

        /// <summary>Треугольники наружу (по нормали) — чтобы не гадать с порядком обхода.</summary>
        private static void FixWinding(Mesh m)
        {
            Vector3[] v = m.vertices, n = m.normals;
            for (int s = 0; s < m.subMeshCount; s++)
            {
                int[] t = m.GetTriangles(s);
                for (int i = 0; i < t.Length; i += 3)
                {
                    Vector3 c = Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]);
                    if (Vector3.Dot(c, n[t[i]]) < 0f) { int x = t[i + 1]; t[i + 1] = t[i + 2]; t[i + 2] = x; }
                }
                m.SetTriangles(t, s);
            }
        }

        // ───────────────────────── помощники ─────────────────────────

        private static Transform Part(Transform parent, PrimitiveType type, Vector3 pos, Vector3 size, Material mat, bool collider)
        {
            GameObject g = GameObject.CreatePrimitive(type);
            if (!collider) Object.DestroyImmediate(g.GetComponent<Collider>());
            g.transform.SetParent(parent, false);
            g.transform.localPosition = pos;
            g.transform.localScale = size;
            g.GetComponent<MeshRenderer>().sharedMaterial = mat;
            return g.transform;
        }

        private static Bounds BoundsOf(GameObject go)
        {
            Renderer[] rs = go.GetComponentsInChildren<Renderer>();
            if (rs.Length == 0) return new Bounds(go.transform.position, Vector3.zero);
            Bounds b = rs[0].bounds;
            for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
            return b;
        }

        private static Mesh SaveMesh(Mesh m, string name, StringBuilder log)
        {
            string path = ModelDir + "/" + name + ".asset";
            Mesh have = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (have != null) { EditorUtility.CopySerialized(m, have); Object.DestroyImmediate(m); EditorUtility.SetDirty(have); return have; }
            AssetDatabase.CreateAsset(m, path);
            log.AppendLine($"＋ меш {path}");
            return m;
        }

        private static Material Mat(string name, Color c, StringBuilder log)
        {
            string path = MatDir + "/" + name + ".mat";
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m != null) return m;
            Shader sh = Shader.Find("CatCooks/Toon Props");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Lit");
            m = new Material(sh) { name = name };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            AssetDatabase.CreateAsset(m, path);
            log.AppendLine($"＋ материал {path}");
            return m;
        }

        private static void Dir(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            Dir(parent);
            AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
        }
    }
}
#endif
