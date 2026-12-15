using System;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// v29.9: «CatCooks → Мобы → Крыса: поставить на стройку». Собирает модель крысы из простых форм
/// (тело, голова, уши, глаза, 4 лапы, хвост из 8 звеньев, звёздочки оглушения) и ставит её в сцену
/// перед камерой сцены: NetworkObject + NetworkTransform + CCRatMob. Ещё крыс — Ctrl+D.
/// Префаб-копия сохраняется в Assets/CatCooks/Mobs/Rat.prefab.
/// </summary>
public static class CCRatSetup
{
    private const string Folder = "Assets/CatCooks/Mobs";

    [MenuItem("CatCooks/Игра/Персонажи/Крыса: поставить на стройку (перед камерой сцены)")]
    private static void Make()
    {
        if (EditorApplication.isPlaying) { EditorUtility.DisplayDialog("Крыса", "Выйди из Play Mode.", "Ок"); return; }
        var log = new StringBuilder("КРЫСА\n");
        if (!AssetDatabase.IsValidFolder(Folder)) { AssetDatabase.CreateFolder("Assets/CatCooks", "Mobs"); }

        Material fur = Mat("Rat_Fur", new Color(.42f, .38f, .36f));
        Material belly = Mat("Rat_Belly", new Color(.62f, .57f, .53f));
        Material pink = Mat("Rat_Pink", new Color(.93f, .62f, .62f));
        Material eye = Mat("Rat_Eye", new Color(.05f, .04f, .05f), .9f);
        Material star = Mat("Rat_Star", new Color(1f, .86f, .2f), .3f, true);

        var root = new GameObject("Крыса");
        Undo.RegisterCreatedObjectUndo(root, "Крыса");
        Vector3 at = Vector3.zero;
        SceneView sv = SceneView.lastActiveSceneView;
        if (sv != null)
        {
            Ray r = new Ray(sv.camera.transform.position, sv.camera.transform.forward);
            at = Physics.Raycast(r, out RaycastHit h, 200f) ? h.point : r.GetPoint(8f);
        }
        root.transform.position = at;

        Transform model = Node(root.transform, "Model", Vector3.zero);
        Transform body = Node(model, "Body", new Vector3(0f, .13f, 0f));
        Part(body, "Туловище", PrimitiveType.Sphere, new Vector3(0f, 0f, 0f), new Vector3(.22f, .19f, .42f), fur);
        Part(body, "Брюшко", PrimitiveType.Sphere, new Vector3(0f, -.04f, .01f), new Vector3(.18f, .13f, .34f), belly);
        Part(body, "Загривок", PrimitiveType.Sphere, new Vector3(0f, .03f, .12f), new Vector3(.17f, .15f, .2f), fur);

        Transform head = Node(body, "Head", new Vector3(0f, .04f, .19f));
        Part(head, "Голова", PrimitiveType.Sphere, new Vector3(0f, 0f, .07f), new Vector3(.15f, .13f, .19f), fur);
        Part(head, "Морда", PrimitiveType.Sphere, new Vector3(0f, -.015f, .16f), new Vector3(.08f, .07f, .1f), belly);
        Part(head, "Нос", PrimitiveType.Sphere, new Vector3(0f, -.005f, .215f), new Vector3(.03f, .025f, .025f), pink);
        Part(head, "Глаз L", PrimitiveType.Sphere, new Vector3(-.045f, .03f, .12f), Vector3.one * .03f, eye);
        Part(head, "Глаз R", PrimitiveType.Sphere, new Vector3(.045f, .03f, .12f), Vector3.one * .03f, eye);
        for (int s = -1; s <= 1; s += 2)
            for (int i = 0; i < 3; i++)
            {
                Transform w = Part(head, "Ус", PrimitiveType.Cylinder, new Vector3(s * .07f, -.01f + i * .008f, .17f),
                    new Vector3(.003f, .045f, .003f), eye);
                w.localRotation = Quaternion.Euler(0f, 0f, s * (80f + i * 8f));
            }
        Transform earL = Node(head, "EarL", new Vector3(-.055f, .06f, .04f));
        Part(earL, "Ухо L", PrimitiveType.Sphere, new Vector3(-.02f, .03f, 0f), new Vector3(.07f, .075f, .02f), pink);
        Transform earR = Node(head, "EarR", new Vector3(.055f, .06f, .04f));
        Part(earR, "Ухо R", PrimitiveType.Sphere, new Vector3(.02f, .03f, 0f), new Vector3(.07f, .075f, .02f), pink);

        Leg(body, "LegFL", new Vector3(-.07f, -.04f, .13f), .09f, fur, pink, false);
        Leg(body, "LegFR", new Vector3(.07f, -.04f, .13f), .09f, fur, pink, false);
        Leg(body, "LegBL", new Vector3(-.08f, -.03f, -.11f), .1f, fur, pink, true);
        Leg(body, "LegBR", new Vector3(.08f, -.03f, -.11f), .1f, fur, pink, true);

        Transform parent = Node(body, "Tail0", new Vector3(0f, -.01f, -.2f));
        for (int i = 0; i < 8; i++)
        {
            float w = Mathf.Lerp(.03f, .008f, i / 7f);
            Transform seg = Part(parent, "Хвост", PrimitiveType.Cylinder, new Vector3(0f, 0f, -.035f), new Vector3(w, .035f, w), pink);
            seg.localRotation = Quaternion.Euler(90f, 0f, 0f);
            if (i < 7) parent = Node(parent, "Tail" + (i + 1), new Vector3(0f, i == 0 ? .005f : 0f, -.07f));
        }

        Transform stars = Node(model, "Stars", new Vector3(0f, .36f, .15f));
        for (int i = 0; i < 4; i++)
        {
            float a = i * Mathf.PI * .5f;
            Transform st = Part(stars, "Звезда", PrimitiveType.Sphere, new Vector3(Mathf.Cos(a) * .1f, Mathf.Sin(a * 2f) * .015f, Mathf.Sin(a) * .1f), Vector3.one * .035f, star);
            st.localRotation = Quaternion.Euler(45f, 45f, 0f);
        }
        stars.gameObject.SetActive(false);

        // сеть и мозг (NetworkObject — первым, как у остальных сетевых предметов проекта)
        AddByName(root, "NetworkObject", log);
        AddByName(root, "NetworkTransform", log);
        Undo.AddComponent<CCRatMob>(root);
        log.AppendLine("  ＋ CCRatMob");

        Selection.activeGameObject = root;
        EditorSceneManager.MarkSceneDirty(root.scene);

        string prefabPath = Folder + "/Rat.prefab";
        if (AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath) == null)
        {
            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            log.AppendLine($"  префаб-копия: {prefabPath}");
        }
        log.AppendLine($"Крыса стоит в {at}. Бегает в радиусе Wander Radius (14 м) от этой точки. Ещё крыс — Ctrl+D. Сохрани сцену.\n" +
                       "В игре: крыса лезет в кипящую тару и в тару с фаршем / пюре / тёртым / кусочками и портит порции. " +
                       "Пустая лапа + ЛКМ рядом с крысой — шлепок: отлетает и исчезает, возвращается через 25 с.");
        Debug.Log(log.ToString(), root);
        EditorUtility.DisplayDialog("Крыса", "Крыса поставлена (выделена). Сохрани сцену. Подробно — в консоли.", "Ок");
    }

    private static void Leg(Transform body, string name, Vector3 at, float len, Material fur, Material pink, bool back)
    {
        Transform pivot = Node(body, name, at);
        Part(pivot, "Бедро", PrimitiveType.Sphere, new Vector3(0f, -len * .2f, back ? -.01f : 0f),
            back ? new Vector3(.07f, .09f, .1f) : new Vector3(.045f, .07f, .05f), fur);
        Part(pivot, "Голень", PrimitiveType.Cylinder, new Vector3(0f, -len * .6f, 0f), new Vector3(.022f, len * .3f, .022f), pink);
        Part(pivot, "Лапка", PrimitiveType.Sphere, new Vector3(0f, -len, .015f), new Vector3(.04f, .02f, back ? .07f : .05f), pink);
    }

    private static Transform Node(Transform parent, string name, Vector3 local)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = local;
        return go.transform;
    }

    private static Transform Part(Transform parent, string name, PrimitiveType type, Vector3 local, Vector3 scale, Material m)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        go.name = name;
        Object.DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = local;
        go.transform.localScale = scale;
        var r = go.GetComponent<MeshRenderer>();
        r.sharedMaterial = m;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
        return go.transform;
    }

    private static Material Mat(string name, Color c, float smooth = .15f, bool glow = false)
    {
        string path = $"{Folder}/{name}.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m != null) return m;
        Shader sh = Shader.Find("Universal Render Pipeline/Lit");
        if (sh == null) sh = Shader.Find("Standard");
        m = new Material(sh) { name = name };
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        if (m.HasProperty("_Color")) m.SetColor("_Color", c);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
        if (glow && m.HasProperty("_EmissionColor"))
        {
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", c * 1.5f);
        }
        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    private static void AddByName(GameObject go, string typeName, StringBuilder log)
    {
        foreach (Component c in go.GetComponents<Component>()) if (c != null && c.GetType().Name == typeName) return;
        Type t = null;
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type[] types;
            try { types = asm.GetTypes(); } catch (System.Reflection.ReflectionTypeLoadException e) { types = e.Types; }
            foreach (Type x in types)
                if (x != null && x.Name == typeName && typeof(Component).IsAssignableFrom(x) && !x.IsAbstract && x.Namespace != null && x.Namespace.StartsWith("FishNet")) { t = x; break; }
            if (t != null) break;
        }
        if (t == null) { log.AppendLine($"  ⚠ не нашёл {typeName} — добавь руками"); return; }
        Undo.AddComponent(go, t);
        log.AppendLine($"  ＋ {typeName}");
    }
}
