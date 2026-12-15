#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using CatCooks.Food.Tools;

namespace CatCooks.Food
{
    /// <summary>
    /// v34. Новая модель кувалды (sledgehummer.fbx) на старую систему SledgehammerItem.
    ///
    /// Что делает меню:
    ///   1. берёт кувалду (выделенную в сцене, иначе первую найденную);
    ///   2. ставит модель дочерней и подгоняет: боёк — туда, где был старый боёк, рукоять — вдоль старой,
    ///      ударные грани — по направлению удара, длина — как у старой;
    ///   3. старые меши выключает (коллайдеры остаются — на них всё уже настроено);
    ///   4. Head и «Head Visual» (то, что слетает) — новый боёк;
    ///   5. красит: рукоять — дерево, боёк — тёмный металл (в FBX материалов нет).
    /// Повторный запуск пересобирает модель (старая копия удаляется).
    /// </summary>
    public static class CatCooksSledgeModelSetup
    {
        private const string ModelName = "SledgeModel_v34";
        private const string MatDir = "Assets/CatCooks/Tools";

        [MenuItem("CatCooks/Блюда/Основные/Котлеты/8. Кувалда: новая модель (выдели кувалду в сцене; модель sledgehummer.fbx в проекте)", priority = 307)]
        private static void Setup()
        {
            SledgehammerItem hammer = null;
            if (Selection.activeGameObject != null) hammer = Selection.activeGameObject.GetComponentInParent<SledgehammerItem>();
            if (hammer == null) hammer = Object.FindFirstObjectByType<SledgehammerItem>(FindObjectsInactive.Include);
            if (hammer == null) { EditorUtility.DisplayDialog("Кувалда", "В сцене нет SledgehammerItem.", "OK"); return; }

            GameObject model = FindModel();
            if (model == null)
            {
                EditorUtility.DisplayDialog("Кувалда",
                    "Не нашёл модель sledgehummer в проекте.\nПеретащи sledgehummer.fbx в Assets (например Assets/CatCooks/Tools/) и запусти меню ещё раз.", "OK");
                return;
            }

            Transform ht = hammer.transform;
            Undo.RegisterFullObjectHierarchyUndo(hammer.gameObject, "Кувалда: новая модель");

            // повторный запуск — старую копию модели долой, старые меши — обратно включить для замера
            Transform prev = ht.Find(ModelName);
            if (prev != null) Undo.DestroyObjectImmediate(prev.gameObject);
            var oldRenderers = new List<Renderer>();
            foreach (Renderer r in hammer.GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer) continue;
                oldRenderers.Add(r);
                r.enabled = true;
            }
            if (oldRenderers.Count == 0) { EditorUtility.DisplayDialog("Кувалда", "У кувалды нет старых мешей — не к чему подгонять.", "OK"); return; }

            SerializedObject so = new SerializedObject(hammer);
            Transform oldHead = so.FindProperty("_head").objectReferenceValue as Transform;

            // ── старая геометрия (в осях кувалды), как считает InitHead ──
            Bounds lb = LocalBounds(ht, oldRenderers);
            Vector3 ext = lb.extents;
            int ax = ext.x >= ext.y && ext.x >= ext.z ? 0 : ext.y >= ext.z ? 1 : 2;
            Vector3 dir = ax == 0 ? Vector3.right : ax == 1 ? Vector3.up : Vector3.forward;
            float extA = Mathf.Abs(Vector3.Dot(ext, dir));
            float sign = Vector3.Dot(lb.center, dir) >= 0f ? 1f : -1f;
            Vector3 headO;
            if (oldHead != null && oldHead.IsChildOf(ht))                             // при повторном запуске старый Head уже удалён — берём по мешу
            {
                headO = ht.InverseTransformPoint(oldHead.position);
                sign = Vector3.Dot(headO - lb.center, dir) >= 0f ? 1f : -1f;
            }
            else headO = lb.center + dir * (sign * extA * 0.85f);
            Vector3 gripO = lb.center - dir * (sign * extA);                      // самый конец ручки
            Vector3 hdO = (headO - gripO).normalized;
            Vector3 sl = Mathf.Abs(hdO.x) < 0.9f ? Vector3.right : Vector3.up;     // ось «вбок» — как в ShoulderPoseAt
            sl = Vector3.ProjectOnPlane(sl, hdO).normalized;
            Vector3 strikeO = Vector3.Cross(sl, hdO).normalized;                   // куда смотрят ударные грани

            // ── новая модель ──
            GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(model, ht);
            Undo.RegisterCreatedObjectUndo(inst, "Кувалда: новая модель");
            inst.name = ModelName;
            inst.transform.localPosition = Vector3.zero;
            inst.transform.localRotation = Quaternion.identity;
            Vector3 scale0 = inst.transform.localScale;
            inst.layer = hammer.gameObject.layer;
            foreach (Transform t in inst.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = hammer.gameObject.layer;

            Transform head = null, handle = null;
            foreach (Transform t in inst.GetComponentsInChildren<Transform>(true))
            {
                string n = t.name.ToLowerInvariant();
                if (t.GetComponent<Renderer>() == null) continue;
                if (n.Contains("head")) { if (head == null) head = t; }
                else if (handle == null || n.Contains("handle")) handle = t;   // v35: у FBX с одним корнем рукоять — сам корень «sledgehummer»
            }
            if (head == null || handle == null)
            {
                Undo.DestroyObjectImmediate(inst);
                EditorUtility.DisplayDialog("Кувалда", "В модели нужны два меша: боёк (в имени «head») и рукоять (любой другой). Не нашёл.", "OK");
                return;
            }

            Renderer headR = head.GetComponent<Renderer>(), handleR = handle.GetComponent<Renderer>();
            Vector3 headN = ht.InverseTransformPoint(headR.bounds.center);
            Vector3 handleC = ht.InverseTransformPoint(handleR.bounds.center);
            Vector3 vN = (headN - handleC).normalized;
            float minP = 0f;
            foreach (Vector3 c in Corners(handleR.bounds)) minP = Mathf.Min(minP, Vector3.Dot(ht.InverseTransformPoint(c) - handleC, vN));
            Vector3 bottomN = handleC + vN * minP;
            vN = (headN - bottomN).normalized;

            // длинная ось бойка — ударное направление
            Mesh hm = head.GetComponent<MeshFilter>() != null ? head.GetComponent<MeshFilter>().sharedMesh : null;
            Vector3 he = hm != null ? hm.bounds.extents : Vector3.one;
            Vector3 hAxis = LongAxis(head, he);
            Vector3 strikeN = Vector3.ProjectOnPlane(ht.InverseTransformDirection(hAxis), vN).normalized;
            if (strikeN.sqrMagnitude < 1e-6f) strikeN = Vector3.ProjectOnPlane(Vector3.up, vN).normalized;

            float s = (headO - gripO).magnitude / Mathf.Max(1e-4f, (headN - bottomN).magnitude);
            Quaternion R = Quaternion.LookRotation(hdO, strikeO) * Quaternion.Inverse(Quaternion.LookRotation(vN, strikeN));

            inst.transform.localRotation = R;
            inst.transform.localScale = scale0 * s;
            inst.transform.localPosition = R * (-headN * s) + headO;

            // ── старые меши — выключить (коллайдеры не трогаем) ──
            foreach (Renderer r in oldRenderers) { Undo.RecordObject(r, "Кувалда"); r.enabled = false; }

            // ── материалы ──
            Shader sh = oldRenderers[0].sharedMaterial != null ? oldRenderers[0].sharedMaterial.shader : Shader.Find("Universal Render Pipeline/Lit");
            handleR.sharedMaterial = Mat("Sledge_Handle_Wood", sh, new Color(0.55f, 0.36f, 0.2f), 0.25f, 0f);
            headR.sharedMaterial = Mat("Sledge_Head_Metal", sh, new Color(0.22f, 0.23f, 0.25f), 0.55f, 0.85f);

            // ── ссылки ──
            so.FindProperty("_head").objectReferenceValue = head;
            SerializedProperty hv = so.FindProperty("_headVisual");
            if (hv != null) hv.objectReferenceValue = head;
            so.ApplyModifiedProperties();

            EditorSceneManager.MarkSceneDirty(hammer.gameObject.scene);
            Selection.activeGameObject = hammer.gameObject;
            Debug.Log($"[Кувалда] новая модель «{model.name}» поставлена на «{hammer.name}»: масштаб ×{s:0.###}, длина {(headO - gripO).magnitude:0.00} (в осях кувалды). " +
                      "Старые меши выключены, коллайдеры оставлены. Head и Head Visual → «" + head.name + "». Сохрани сцену.", hammer);
        }

        private static GameObject FindModel()
        {
            if (Selection.activeObject is GameObject g && AssetDatabase.Contains(g) && g.name.ToLowerInvariant().Contains("sledge")) return g;
            foreach (string guid in AssetDatabase.FindAssets("sledgehummer t:Model"))
            {
                GameObject m = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                if (m != null) return m;
            }
            return null;
        }

        private static Vector3 LongAxis(Transform t, Vector3 meshExt)
        {
            Vector3 w = Vector3.Scale(meshExt, t.lossyScale);
            w = new Vector3(Mathf.Abs(w.x), Mathf.Abs(w.y), Mathf.Abs(w.z));
            Vector3 a = w.x >= w.y && w.x >= w.z ? Vector3.right : w.y >= w.z ? Vector3.up : Vector3.forward;
            return t.TransformDirection(a);
        }

        private static Bounds LocalBounds(Transform root, List<Renderer> rs)
        {
            bool any = false;
            Bounds lb = default;
            foreach (Renderer r in rs)
                foreach (Vector3 c in Corners(r.bounds))
                {
                    Vector3 l = root.InverseTransformPoint(c);
                    if (!any) { lb = new Bounds(l, Vector3.zero); any = true; } else lb.Encapsulate(l);
                }
            return lb;
        }

        private static IEnumerable<Vector3> Corners(Bounds b)
        {
            Vector3 c = b.center, e = b.extents;
            for (int i = 0; i < 8; i++)
                yield return c + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z);
        }

        private static Material Mat(string name, Shader sh, Color col, float smooth, float metal)
        {
            if (!AssetDatabase.IsValidFolder("Assets/CatCooks")) AssetDatabase.CreateFolder("Assets", "CatCooks");
            if (!AssetDatabase.IsValidFolder(MatDir)) AssetDatabase.CreateFolder("Assets/CatCooks", "Tools");
            string path = MatDir + "/" + name + ".mat";
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(sh != null ? sh : Shader.Find("Standard")); AssetDatabase.CreateAsset(m, path); }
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
