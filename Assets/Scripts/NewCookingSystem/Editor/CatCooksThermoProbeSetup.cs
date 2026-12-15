#if UNITY_EDITOR
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using CatCooks.Food.Tools;

namespace CatCooks.Food
{
    /// <summary>
    /// v38. CatCooks → Котлеты → 9. ТЕРМОЩУП в сцену (и префаб Assets/CatCooks/Tools/ThermoProbe.prefab).
    /// Модель из простых форм: оранжевая коробочка с экраном и двумя кнопками (левая лапа), щуп — оранжевая ручка,
    /// тёмное кольцо и стальная игла (правая лапа), между ними провод (рисуется сам). Размер — по масштабу мира.
    /// Повторный запуск пересобирает модель (старый «ThermoProbe» в сцене заменяется).
    /// </summary>
    public static class CatCooksThermoProbeSetup
    {
        private const string Dir = "Assets/CatCooks/Tools";
        private const string PrefabPath = Dir + "/ThermoProbe.prefab";

        [MenuItem("CatCooks/Блюда/Основные/Котлеты/9. Термощуп — в сцену (и префаб)", priority = 308)]
        private static void Make()
        {
            var log = new StringBuilder("ТЕРМОЩУП\n");
            float S = Mathf.Max(0.25f, MeatCutSettings.WorldScale) / 4f;
            Vector3 at = SceneView.lastActiveSceneView != null ? SceneView.lastActiveSceneView.pivot + Vector3.up * 1f : Vector3.up;

            foreach (Transform t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (t != null && t.parent == null && t.name == "ThermoProbe" && t.gameObject.scene.IsValid()) { at = t.position; Undo.DestroyObjectImmediate(t.gameObject); break; }

            EnsureDir();
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Standard");
            Material body = Mat("Thermo_Body", sh, new Color(1f, 0.42f, 0.08f), 0.45f, 0f);
            Material dark = Mat("Thermo_Dark", sh, new Color(0.09f, 0.09f, 0.1f), 0.35f, 0f);
            Material steel = Mat("Thermo_Steel", sh, new Color(0.82f, 0.84f, 0.86f), 0.85f, 0.9f);
            Material screen = Mat("Thermo_Screen", sh, new Color(0.62f, 0.74f, 0.62f), 0.2f, 0f);

            var root = new GameObject("ThermoProbe");
            Undo.RegisterCreatedObjectUndo(root, "Термощуп");
            root.transform.position = at;

            // ── щуп (правая лапа): ручка, кольцо, игла, кончик ──
            Transform probe = Child(root.transform, "Probe", new Vector3(0.06f, -0.02f, 0.02f) * S, Quaternion.Euler(25f, 0f, 0f));
            Prim(PrimitiveType.Cylinder, probe, "Handle", new Vector3(0f, 0f, 0.08f) * S, Quaternion.Euler(90f, 0f, 0f), new Vector3(0.05f, 0.08f, 0.05f) * S, body);
            Prim(PrimitiveType.Cylinder, probe, "Collar", new Vector3(0f, 0f, 0.165f) * S, Quaternion.Euler(90f, 0f, 0f), new Vector3(0.036f, 0.008f, 0.036f) * S, dark);
            Prim(PrimitiveType.Cylinder, probe, "Needle", new Vector3(0f, 0f, 0.32f) * S, Quaternion.Euler(90f, 0f, 0f), new Vector3(0.012f, 0.15f, 0.012f) * S, steel);
            Prim(PrimitiveType.Sphere, probe, "NeedleEnd", new Vector3(0f, 0f, 0.47f) * S, Quaternion.identity, Vector3.one * 0.012f * S, steel);
            Transform tip = Child(probe, "Tip", new Vector3(0f, 0f, 0.475f) * S, Quaternion.identity);

            // ── коробочка с цифрами (левая лапа) ──
            Transform display = Child(root.transform, "Display", new Vector3(-0.42f, -0.06f, 0.22f) * S, Quaternion.Euler(-30f, 20f, 0f));
            Prim(PrimitiveType.Cube, display, "Body", Vector3.zero, Quaternion.identity, new Vector3(0.17f, 0.27f, 0.05f) * S, body);
            Prim(PrimitiveType.Cube, display, "Bezel", new Vector3(0f, 0.055f, -0.026f) * S, Quaternion.identity, new Vector3(0.15f, 0.12f, 0.004f) * S, dark);
            GameObject scr = Prim(PrimitiveType.Quad, display, "Screen", new Vector3(0f, 0.055f, -0.0285f) * S, Quaternion.identity, new Vector3(0.13f, 0.1f, 1f) * S, screen);
            Prim(PrimitiveType.Cylinder, display, "ButtonA", new Vector3(-0.035f, -0.07f, -0.027f) * S, Quaternion.Euler(90f, 0f, 0f), new Vector3(0.032f, 0.005f, 0.032f) * S, dark);
            Prim(PrimitiveType.Cylinder, display, "ButtonB", new Vector3(0.035f, -0.07f, -0.027f) * S, Quaternion.Euler(90f, 0f, 0f), new Vector3(0.032f, 0.005f, 0.032f) * S, dark);

            var dg = new GameObject("Digits");
            dg.transform.SetParent(display, false);
            dg.transform.localPosition = new Vector3(0f, 0.058f, -0.03f) * S;
            TextMesh tm = dg.AddComponent<TextMesh>();
            Font font = null;
            try { font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); } catch { }
            if (font == null) try { font = Resources.GetBuiltinResource<Font>("Arial.ttf"); } catch { }
            tm.font = font;
            tm.text = "20.0°\n ";
            tm.fontSize = 64;
            tm.characterSize = 0.0055f * S;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.lineSpacing = 0.85f;
            tm.color = new Color(0.05f, 0.08f, 0.05f);
            MeshRenderer tr = dg.GetComponent<MeshRenderer>();
            if (font != null) tr.sharedMaterial = font.material;
            else log.AppendLine("⚠ не нашёл встроенный шрифт — у Digits назначь шрифт руками");

            // ── сеть и физика ──
            Rigidbody rb = root.AddComponent<Rigidbody>();
            rb.mass = 0.5f; rb.interpolation = RigidbodyInterpolation.Interpolate; rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            BoxCollider bc = root.AddComponent<BoxCollider>();
            Bounds lb = new Bounds(Vector3.zero, Vector3.zero); bool any = false;
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>())
            {
                if (r.GetComponent<TextMesh>() != null) continue;
                Bounds b = r.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 c = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 l = root.transform.InverseTransformPoint(c);
                    if (!any) { lb = new Bounds(l, Vector3.zero); any = true; } else lb.Encapsulate(l);
                }
            }
            bc.center = lb.center; bc.size = lb.size;
            root.AddComponent<FishNet.Object.NetworkObject>();
            CatCooksDessertSetup.AddByName(root, "NetworkTransform", log);
            foreach (Component c in root.GetComponents<Component>())
            {
                if (c == null || c.GetType().Name != "NetworkTransform") continue;
                var so = new SerializedObject(c);
                SerializedProperty a = so.FindProperty("_clientAuthoritative"); if (a != null) a.boolValue = true;
                SerializedProperty sd = so.FindProperty("_sendToOwner"); if (sd != null) sd.boolValue = true;
                so.ApplyModifiedProperties();
            }
            ThermoProbeItem item = root.AddComponent<ThermoProbeItem>();
            item.EditorBind(probe, tip, display, tm, scr.GetComponent<Renderer>(), dark);

            // слой — тот, что видит луч F
            int mask = CatCooksSackFix.PlayerMask(out string from);
            if (mask != 0 && (mask & (1 << root.layer)) == 0)
            {
                int layer = 0;
                for (int i = 0; i < 32; i++) if ((mask & (1 << i)) != 0) { layer = i; break; }
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
                log.AppendLine($"  слой «{LayerMask.LayerToName(layer)}» (его видит луч F)");
            }

            PrefabUtility.SaveAsPrefabAssetAndConnect(root, PrefabPath, InteractionMode.UserAction);
            Selection.activeGameObject = root;
            EditorSceneManager.MarkSceneDirty(root.scene);
            log.AppendLine($"✔ «ThermoProbe» в сцене + префаб {PrefabPath}");
            log.AppendLine("  коробочка с экраном (левая лапа) · щуп с иглой (правая) · провод рисуется сам");
            log.AppendLine("\nВ игре: F — взять, ЛКМ зажать — воткнуть в котлету/сковороду, G — положить.");
            log.AppendLine("Размер не тот — меняй Scale у корня «ThermoProbe». Положение в лапах — Probe и Display (их локальные позиции — поза в руке).");
            log.AppendLine("СОХРАНИ СЦЕНУ.");
            Debug.Log(log.ToString(), root);
            EditorUtility.DisplayDialog("Термощуп", log.ToString(), "OK");
        }

        private static Transform Child(Transform parent, string name, Vector3 pos, Quaternion rot)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos; go.transform.localRotation = rot;
            return go.transform;
        }

        private static GameObject Prim(PrimitiveType type, Transform parent, string name, Vector3 pos, Quaternion rot, Vector3 scale, Material m)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            Collider c = go.GetComponent<Collider>();
            if (c != null) Object.DestroyImmediate(c);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos; go.transform.localRotation = rot; go.transform.localScale = scale;
            go.GetComponent<MeshRenderer>().sharedMaterial = m;
            return go;
        }

        private static void EnsureDir()
        {
            if (!AssetDatabase.IsValidFolder("Assets/CatCooks")) AssetDatabase.CreateFolder("Assets", "CatCooks");
            if (!AssetDatabase.IsValidFolder(Dir)) AssetDatabase.CreateFolder("Assets/CatCooks", "Tools");
        }

        private static Material Mat(string name, Shader sh, Color col, float smooth, float metal)
        {
            string path = Dir + "/" + name + ".mat";
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", col);
            if (m.HasProperty("_Color")) m.SetColor("_Color", col);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smooth);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metal);
            EditorUtility.SetDirty(m);
            return m;
        }
    }
}
#endif
