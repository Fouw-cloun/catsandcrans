using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// v190: «CatCooks → Живность → 3. Рой строительных ос — поставить бумажное гнездо под балкой и рой».
/// Собирает WaspNest.prefab (бумажный кокон-улей под балкой) и WaspSwarm.prefab (живой рой
/// из 10 полосатых ос с машущими крыльями), находит действующие горизонтальные балки с открытым
/// пространством снизу и ставит связку на сцену с валидными FishNet SceneId.
/// </summary>
public static class CCWaspSetup
{
    private const string Folder = "Assets/CatCooks/Mobs";
    private const string NestPrefabPath = Folder + "/WaspNest.prefab";
    private const string SwarmPrefabPath = Folder + "/WaspSwarm.prefab";
    private const string RootName = "Живность — Рой строительных ос и гнездо";

    [MenuItem("CatCooks/Живность/3. Рой строительных ос — поставить бумажное гнездо под балкой и рой", priority = 12)]
    public static void SetupWaspsAndNest()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[Живность] выйди из Play Mode"); return; }

        var scene = EditorSceneManager.GetActiveScene();
        var log = new StringBuilder("ЖИВНОСТЬ v190 → Рой строительных ос + бумажное гнездо под случайной балкой\n");

        if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/CatCooks", "Mobs");

        GameObject nestPrefab = BuildAndSaveNestPrefab(NestPrefabPath, log);
        GameObject swarmPrefab = BuildAndSaveSwarmPrefab(SwarmPrefabPath, log);

        var bonfire = Object.FindFirstObjectByType<CatCooks.Food.Tools.BonfirePit>(FindObjectsInactive.Include);
        Vector3 bfPos = bonfire != null ? bonfire.transform.position : new Vector3(2616.76f, 165.91f, 2080.41f);

        Vector3[] spots = DiscoverUnderBeamSpots(bfPos, log);

        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Поставить ос и бумажное гнездо под балкой");
        try
        {
            foreach (GameObject r in scene.GetRootGameObjects())
                if (r != null && r.name == RootName)
                    Undo.DestroyObjectImmediate(r);

            var root = new GameObject(RootName);
            Undo.RegisterCreatedObjectUndo(root, RootName);
            root.transform.position = spots[0];

            // 1) Бумажное гнездо под балкой
            GameObject nestGo = (GameObject)PrefabUtility.InstantiatePrefab(nestPrefab, scene);
            Undo.RegisterCreatedObjectUndo(nestGo, "Гнездо ос");
            nestGo.name = "Гнездо строительных ос (случайная балка)";
            nestGo.transform.SetParent(root.transform, true);
            nestGo.transform.position = spots[0];
            CCWaspNest nest = nestGo.GetComponent<CCWaspNest>();
            nest.pickRandomOnServerStart = true;
            nest.candidateSpots = spots;
            nest.waterSecondsToKnock = 0.9f;
            nest.nailsToKnock = 3;
            nest.regrowSeconds = 45f;
            nest.frozenSeconds = 22f;
            nest.log = true;
            EditorUtility.SetDirty(nest);

            // 2) Рой из 10 ос
            GameObject swarmGo = (GameObject)PrefabUtility.InstantiatePrefab(swarmPrefab, scene);
            Undo.RegisterCreatedObjectUndo(swarmGo, "Рой ос");
            swarmGo.name = "Рой строительных ос (10 ос)";
            swarmGo.transform.SetParent(root.transform, true);
            swarmGo.transform.position = nest.SwarmHomePoint;
            CCWaspSwarm swarm = swarmGo.GetComponent<CCWaspSwarm>();
            swarm.decorativeOnly = true;
            swarm.nest = nest;
            swarm.kitchenCenter = bonfire != null ? bonfire.transform : null;
            swarm.log = true;
            EditorUtility.SetDirty(swarm);

            // Раздаём валидные FishNet Scene Id
            var createId = typeof(FishNet.Object.NetworkObject).GetMethod(
                "CreateSceneId",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static,
                null,
                new[] { typeof(UnityEngine.SceneManagement.Scene), typeof(bool), typeof(int).MakeByRefType() },
                null);
            if (createId != null)
            {
                object[] args = { scene, false, 0 };
                createId.Invoke(null, args);
                log.AppendLine($"  ✔ FishNet CreateSceneId: обновлено {(int)args[2]} сетевых ID");
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveOpenScenes();
            AssetDatabase.SaveAssets();
            Undo.CollapseUndoOperations(group);
            Debug.Log(log.ToString(), root);
        }
        catch (Exception e)
        {
            Undo.RevertAllDownToGroup(group);
            Debug.LogError("[Живность] ✖ " + e.Message + "\n" + e.StackTrace);
        }
    }

    private static Vector3[] DiscoverUnderBeamSpots(Vector3 center, StringBuilder log)
    {
        var spots = new List<Vector3>();
        foreach (Collider col in Object.FindObjectsByType<Collider>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (col == null || col.isTrigger || col.attachedRigidbody != null) continue;
            string nm = col.gameObject.name.ToLowerInvariant();
            if (!nm.Contains("horizontal bulk") && !nm.Contains("beam") && !nm.Contains("balka")) continue;

            MeshRenderer mr = col.GetComponent<MeshRenderer>();
            if (mr == null) mr = col.GetComponentInChildren<MeshRenderer>();
            if (mr == null || !mr.enabled) continue;

            Bounds b = col.bounds;
            if (b.min.y < 171.0f || b.min.y > 179.0f) continue;

            Vector3 p = new Vector3(b.center.x, b.min.y, b.center.z);
            Vector3 d = p - center; d.y = 0f;
            if (d.magnitude < 6.0f || d.magnitude > 36f) continue;

            // Луч ВВЕРХ в нижнюю грань балки + проверка свободного воздуха под балкой
            if (!Physics.Raycast(p + Vector3.down * 0.45f, Vector3.up, out RaycastHit hit, 1.35f, ~0, QueryTriggerInteraction.Ignore))
                continue;
            if (hit.collider == null || hit.normal.y > -0.75f) continue;

            Collider[] under = Physics.OverlapSphere(hit.point + Vector3.down * 0.55f, 0.42f, ~0, QueryTriggerInteraction.Ignore);
            bool blocked = false;
            for (int k = 0; k < under.Length; k++)
                if (under[k] != null && under[k] != hit.collider) { blocked = true; break; }
            if (blocked) continue;

            p = hit.point;
            bool tooClose = false;
            for (int i = 0; i < spots.Count; i++)
                if ((spots[i] - p).sqrMagnitude < 4.0f * 4.0f) { tooClose = true; break; }
            if (tooClose) continue;

            spots.Add(p);
            if (spots.Count >= 12) break;
        }

        if (spots.Count == 0)
        {
            spots.Add(new Vector3(2626.1f, 174.82f, 2091.2f));
            spots.Add(new Vector3(2631.3f, 174.82f, 2086.0f));
            spots.Add(new Vector3(2631.3f, 174.95f, 2091.2f));
        }

        log.AppendLine($"  ✔ найдено {spots.Count} действующих балок для подвеса гнезда ос:");
        for (int i = 0; i < Mathf.Min(spots.Count, 8); i++)
            log.AppendLine($"     • #{i + 1}: {spots[i]:F1}");
        return spots.ToArray();
    }

    private static GameObject BuildAndSaveNestPrefab(string prefabPath, StringBuilder log)
    {
        Material paper = Mat("WaspNest_Paper", new Color(.64f, .59f, .50f), .06f);
        Material paperDark = Mat("WaspNest_PaperDark", new Color(.48f, .43f, .35f), .06f);
        Material holeMat = Mat("WaspNest_Hole", new Color(.08f, .06f, .05f), .02f);

        var root = new GameObject("WaspNest");
        Transform vis = Node(root.transform, "Visual", Vector3.zero);

        // Ребристый бумажный кокон-капля, подвешенный сверху за (0, 0, 0) вниз до y = -0.82
        Part(vis, "Ножка", PrimitiveType.Cylinder, new Vector3(0f, -0.06f, 0f), new Vector3(0.22f, 0.08f, 0.22f), paperDark);
        Part(vis, "Ярус 1", PrimitiveType.Sphere, new Vector3(0f, -0.22f, 0f), new Vector3(0.56f, 0.28f, 0.56f), paper);
        Part(vis, "Ярус 2", PrimitiveType.Sphere, new Vector3(0f, -0.39f, 0f), new Vector3(0.74f, 0.32f, 0.74f), paperDark);
        Part(vis, "Ярус 3", PrimitiveType.Sphere, new Vector3(0f, -0.56f, 0f), new Vector3(0.64f, 0.28f, 0.64f), paper);
        Part(vis, "Ярус 4", PrimitiveType.Sphere, new Vector3(0f, -0.71f, 0f), new Vector3(0.42f, 0.24f, 0.42f), paperDark);
        Part(vis, "Леток", PrimitiveType.Sphere, new Vector3(0f, -0.81f, 0.04f), new Vector3(0.18f, 0.12f, 0.18f), holeMat);

        // Щедрый коллайдер для попадания гвоздями и струёй воды
        SphereCollider col = root.AddComponent<SphereCollider>();
        col.isTrigger = true;
        col.center = new Vector3(0f, -0.45f, 0f);
        col.radius = 0.55f;

        AddByName(root, "NetworkObject", log);
        AddByName(root, "NetworkTransform", log);
        root.AddComponent<CCWaspNest>();

        GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        Object.DestroyImmediate(root);
        log.AppendLine("  ✔ создан/обновлён префаб гнезда ос: " + prefabPath);
        return saved;
    }

    private static GameObject BuildAndSaveSwarmPrefab(string prefabPath, StringBuilder log)
    {
        Material yellow = Mat("Wasp_Yellow", new Color(1.0f, .82f, .08f), .35f, true);
        Material black = Mat("Wasp_Black", new Color(.06f, .06f, .08f), .5f);
        Material wing = Mat("Wasp_Wing", new Color(.86f, .94f, 1.0f), .85f);

        var root = new GameObject("WaspSwarm");
        Transform cloud = Node(root.transform, "SwarmCloud", Vector3.zero);

        // 10 отдельных полосатых ос с машущими крылышками
        for (int i = 0; i < 10; i++)
        {
            Transform w = Node(cloud, "Wasp" + i, Vector3.zero);
            // Тело (~24 см, чтобы рой хорошо и весело читался в игре!)
            Part(w, "Брюшко", PrimitiveType.Sphere, new Vector3(0f, 0f, -0.05f), new Vector3(0.085f, 0.08f, 0.16f), yellow);
            Part(w, "Полоса1", PrimitiveType.Sphere, new Vector3(0f, 0f, -0.02f), new Vector3(0.09f, 0.084f, 0.045f), black);
            Part(w, "Полоса2", PrimitiveType.Sphere, new Vector3(0f, 0f, -0.085f), new Vector3(0.075f, 0.07f, 0.04f), black);
            Part(w, "Жало", PrimitiveType.Cylinder, new Vector3(0f, 0f, -0.145f), new Vector3(0.014f, 0.03f, 0.014f), black).localRotation = Quaternion.Euler(90f, 0f, 0f);
            Part(w, "Грудь", PrimitiveType.Sphere, new Vector3(0f, 0.005f, 0.045f), new Vector3(0.075f, 0.075f, 0.08f), black);
            Part(w, "Голова", PrimitiveType.Sphere, new Vector3(0f, 0.005f, 0.105f), new Vector3(0.065f, 0.065f, 0.065f), yellow);

            Transform wl = Node(w, "WingL", new Vector3(-0.035f, 0.04f, 0.03f));
            Part(wl, "Крыло L", PrimitiveType.Cube, new Vector3(-0.075f, 0f, -0.01f), new Vector3(0.15f, 0.008f, 0.07f), wing);
            Transform wr = Node(w, "WingR", new Vector3(0.035f, 0.04f, 0.03f));
            Part(wr, "Крыло R", PrimitiveType.Cube, new Vector3(0.075f, 0f, -0.01f), new Vector3(0.15f, 0.008f, 0.07f), wing);
        }

        AddByName(root, "NetworkObject", log);
        AddByName(root, "NetworkTransform", log);
        root.AddComponent<CCWaspSwarm>();

        GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        Object.DestroyImmediate(root);
        log.AppendLine("  ✔ создан/обновлён префаб роя из 10 ос: " + prefabPath);
        return saved;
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
            m.SetColor("_EmissionColor", c * 0.45f);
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
