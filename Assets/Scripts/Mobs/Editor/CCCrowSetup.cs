using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// v188: «CatCooks → Живность → 2. Ворона-клептоманка — поставить ворону и случайное гнездо на балках».
/// Собирает префабы CrowNest.prefab (физичная чаша из веток) и Crow.prefab (ворона с крыльями,
/// клювом и эффектом вылетающих перьев), находит открытые верхние балки сцены для случайного
/// появления гнезда и расставляет пару «Гнездо + Ворона» с валидными FishNet SceneId.
/// </summary>
public static class CCCrowSetup
{
    private const string Folder = "Assets/CatCooks/Mobs";
    private const string CrowPrefabPath = Folder + "/Crow.prefab";
    private const string NestPrefabPath = Folder + "/CrowNest.prefab";
    private const string RootName = "Живность — Ворона-клептоманка и гнездо";

    [MenuItem("CatCooks/Живность/2. Ворона-клептоманка — поставить ворону и случайное гнездо на балках", priority = 11)]
    public static void SetupCrowAndNest()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[Живность] выйди из Play Mode"); return; }

        var scene = EditorSceneManager.GetActiveScene();
        var log = new StringBuilder("ЖИВНОСТЬ v188 → Ворона-клептоманка + случайное гнездо на верхних балках\n");

        if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/CatCooks", "Mobs");

        GameObject nestPrefab = BuildAndSaveNestPrefab(NestPrefabPath, log);
        GameObject crowPrefab = BuildAndSaveCrowPrefab(CrowPrefabPath, log);

        var bonfire = Object.FindFirstObjectByType<CatCooks.Food.Tools.BonfirePit>(FindObjectsInactive.Include);
        Vector3 bfPos = bonfire != null ? bonfire.transform.position : new Vector3(2616.76f, 165.91f, 2080.41f);

        Vector3[] spots = DiscoverHighBeamSpots(bfPos, log);

        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Поставить ворону и гнездо на балках");
        try
        {
            foreach (GameObject r in scene.GetRootGameObjects())
                if (r != null && r.name == RootName)
                    Undo.DestroyObjectImmediate(r);

            var root = new GameObject(RootName);
            Undo.RegisterCreatedObjectUndo(root, RootName);
            root.transform.position = spots[0];

            // 1) Гнездо
            GameObject nestGo = (GameObject)PrefabUtility.InstantiatePrefab(nestPrefab, scene);
            Undo.RegisterCreatedObjectUndo(nestGo, "Гнездо вороны");
            nestGo.name = "Гнездо вороны (случайная балка)";
            nestGo.transform.SetParent(root.transform, true);
            nestGo.transform.position = spots[0];
            CCCrowNest nest = nestGo.GetComponent<CCCrowNest>();
            nest.pickRandomOnServerStart = true;
            nest.candidateSpots = spots;
            nest.log = true;
            EditorUtility.SetDirty(nest);

            // 2) Ворона
            GameObject crowGo = (GameObject)PrefabUtility.InstantiatePrefab(crowPrefab, scene);
            Undo.RegisterCreatedObjectUndo(crowGo, "Ворона-клептоманка");
            crowGo.name = "Ворона-клептоманка";
            crowGo.transform.SetParent(root.transform, true);
            crowGo.transform.position = nest.PerchPoint;
            CCCrowMob crow = crowGo.GetComponent<CCCrowMob>();
            crow.nest = nest;
            crow.huntCenter = bonfire != null ? bonfire.transform : null;
            crow.stealRadius = 34f;
            crow.stealInterval = 20f;
            crow.firstStealDelay = 7f;
            crow.maxItemsInNest = 5;
            crow.log = true;
            EditorUtility.SetDirty(crow);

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

    /// <summary>Находит РЕАЛЬНО действующие колонны и построенные верхние балки с активными коллайдерами (Y ~ 175.5..176.5).</summary>
    private static Vector3[] DiscoverHighBeamSpots(Vector3 center, StringBuilder log)
    {
        var spots = new List<Vector3>();
        foreach (Collider col in Object.FindObjectsByType<Collider>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (col == null || col.isTrigger || col.attachedRigidbody != null) continue;
            string nm = col.gameObject.name.ToLowerInvariant();
            if (!nm.Contains("vertical bulk") && !nm.Contains("horizontal bulk") && !nm.Contains("balka") && !nm.Contains("beam"))
                continue;

            MeshRenderer mr = col.GetComponent<MeshRenderer>();
            if (mr == null) mr = col.GetComponentInChildren<MeshRenderer>();
            if (mr == null || !mr.enabled) continue;

            Bounds b = col.bounds;
            if (b.max.y < 171.0f || b.max.y > 180.0f) continue;

            Vector3 p = new Vector3(b.center.x, b.max.y, b.center.z);
            Vector3 d = p - center; d.y = 0f;
            if (d.magnitude < 5.0f || d.magnitude > 42f) continue;

            // Сверху и в радиусе 1.05 м вокруг гнезда не должно быть перекрывающей бетонной плиты/стены!
            if (Physics.Raycast(p + Vector3.up * 0.16f, Vector3.up, 1.6f, ~0, QueryTriggerInteraction.Ignore)) continue;
            if (!Physics.Raycast(p + Vector3.up * 0.4f, Vector3.down, out RaycastHit hit, 1.0f, ~0, QueryTriggerInteraction.Ignore)) continue;
            if (hit.collider == null || hit.normal.y < 0.80f) continue;

            Collider[] nearCols = Physics.OverlapCapsule(
                hit.point + Vector3.up * 0.14f,
                hit.point + Vector3.up * 1.10f,
                1.05f, ~0, QueryTriggerInteraction.Ignore);
            bool clipped = false;
            for (int k = 0; k < nearCols.Length; k++)
            {
                Collider other = nearCols[k];
                if (other == null || other == hit.collider) continue;
                if (other.bounds.max.y > hit.point.y + 0.06f) { clipped = true; break; }
            }
            if (clipped) continue;
            p = hit.point + Vector3.up * 0.02f;

            bool tooClose = false;
            for (int i = 0; i < spots.Count; i++)
                if ((spots[i] - p).sqrMagnitude < 4.2f * 4.2f) { tooClose = true; break; }
            if (tooClose) continue;

            spots.Add(p);
            if (spots.Count >= 16) break;
        }

        if (spots.Count == 0)
        {
            spots.Add(new Vector3(2626.1f, 176.28f, 2086.0f));
            spots.Add(new Vector3(2626.1f, 175.62f, 2091.2f));
            spots.Add(new Vector3(2631.3f, 175.62f, 2086.0f));
            spots.Add(new Vector3(2620.9f, 175.62f, 2096.4f));
        }

        log.AppendLine($"  ✔ найдено {spots.Count} действующих колонн и построенных балок (с активными коллайдерами):");
        for (int i = 0; i < Mathf.Min(spots.Count, 10); i++)
            log.AppendLine($"     • #{i + 1}: {spots[i]:F1}");
        return spots.ToArray();
    }

    private static GameObject BuildAndSaveNestPrefab(string prefabPath, StringBuilder log)
    {
        Material twigDark = Mat("CrowNest_Twig", new Color(.30f, .20f, .12f), .08f);
        Material twigLight = Mat("CrowNest_Straw", new Color(.54f, .42f, .22f), .05f);

        var root = new GameObject("CrowNest");
        Transform visual = Node(root.transform, "Visual", Vector3.zero);
        visual.localScale = Vector3.one * 1.5f; // +50% размер гнезда!

        // Дно гнезда из соломы
        Part(visual, "Дно", PrimitiveType.Cylinder, new Vector3(0f, 0.05f, 0f), new Vector3(1.15f, 0.05f, 1.15f), twigLight);

        // Два яруса переплетённых веток по кругу
        int segs = 14;
        for (int ring = 0; ring < 2; ring++)
        {
            float rad = ring == 0 ? 0.56f : 0.62f;
            float y = ring == 0 ? 0.12f : 0.23f;
            for (int i = 0; i < segs; i++)
            {
                float a = (i + ring * 0.5f) / segs * Mathf.PI * 2f;
                Vector3 pos = new Vector3(Mathf.Cos(a) * rad, y + (i % 2 == 0 ? 0.02f : -0.015f), Mathf.Sin(a) * rad);
                Transform twig = Part(visual, "Ветка", PrimitiveType.Cylinder, pos,
                    new Vector3(0.065f, 0.24f, 0.065f), (i + ring) % 2 == 0 ? twigDark : twigLight);
                twig.localRotation = Quaternion.Euler(90f + (i % 3 - 1) * 9f, -a * Mathf.Rad2Deg, (ring == 0 ? 8f : -10f));
            }
        }

        // Пара торчащих наружу веточек для узнаваемого силуэта снизу
        for (int i = 0; i < 6; i++)
        {
            float a = i * 60f * Mathf.Deg2Rad;
            Transform stray = Part(visual, "Веточка", PrimitiveType.Cylinder,
                new Vector3(Mathf.Cos(a) * 0.72f, 0.17f, Mathf.Sin(a) * 0.72f),
                new Vector3(0.03f, 0.22f, 0.03f), twigDark);
            stray.localRotation = Quaternion.Euler(72f, -a * Mathf.Rad2Deg + 90f, 14f);
        }

        // Физичная чаша коллайдеров (дно + 8 стенок, масштаб 1.5x!), чтобы украденные вещи не вываливались с опоры!
        Transform cols = Node(root.transform, "BowlColliders", Vector3.zero);
        cols.localScale = Vector3.one * 1.5f;
        var bottom = cols.gameObject.AddComponent<BoxCollider>();
        bottom.center = new Vector3(0f, 0.05f, 0f);
        bottom.size = new Vector3(1.16f, 0.10f, 1.16f);

        for (int i = 0; i < 8; i++)
        {
            float a = i * 45f * Mathf.Deg2Rad;
            GameObject w = new GameObject("Wall" + i);
            w.transform.SetParent(cols, false);
            w.transform.localPosition = new Vector3(Mathf.Cos(a) * 0.57f, 0.21f, Mathf.Sin(a) * 0.57f);
            w.transform.localRotation = Quaternion.Euler(0f, -a * Mathf.Rad2Deg, 0f);
            var bc = w.AddComponent<BoxCollider>();
            bc.size = new Vector3(0.12f, 0.30f, 0.52f);
        }

        AddByName(root, "NetworkObject", log);
        AddByName(root, "NetworkTransform", log);
        root.AddComponent<CCCrowNest>();

        GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        Object.DestroyImmediate(root);
        log.AppendLine("  ✔ создан/обновлён префаб гнезда: " + prefabPath);
        return saved;
    }

    private static GameObject BuildAndSaveCrowPrefab(string prefabPath, StringBuilder log)
    {
        Material black = Mat("Crow_Black", new Color(.08f, .09f, .12f), .45f);
        Material wingMat = Mat("Crow_Wing", new Color(.14f, .15f, .19f), .32f);
        Material beakMat = Mat("Crow_Beak", new Color(.92f, .68f, .14f), .35f);
        Material eyeMat = Mat("Crow_Eye", new Color(.98f, .86f, .16f), .8f, true);
        Material pupilMat = Mat("Crow_Pupil", new Color(.02f, .02f, .03f), .95f);
        Material footMat = Mat("Crow_Foot", new Color(.78f, .46f, .12f), .2f);

        var root = new GameObject("Crow");
        Transform model = Node(root.transform, "Model", Vector3.zero);
        model.localScale = Vector3.one * 1.5f; // +50% размер вороны!
        Transform body = Node(model, "Body", new Vector3(0f, 0.24f, 0f));

        // Туловище и грудка
        Part(body, "Туловище", PrimitiveType.Sphere, Vector3.zero, new Vector3(.28f, .24f, .52f), black);
        Part(body, "Грудка", PrimitiveType.Sphere, new Vector3(0f, -.03f, .14f), new Vector3(.23f, .20f, .26f), wingMat);

        // Голова, глаза, клюв (верхний + подвижный нижний для карканья)
        Transform head = Node(body, "Head", new Vector3(0f, .12f, .22f));
        Part(head, "Голова", PrimitiveType.Sphere, new Vector3(0f, .02f, .04f), new Vector3(.19f, .18f, .22f), black);
        Part(head, "Глаз L", PrimitiveType.Sphere, new Vector3(-.075f, .05f, .10f), Vector3.one * .045f, eyeMat);
        Part(head, "Глаз R", PrimitiveType.Sphere, new Vector3(.075f, .05f, .10f), Vector3.one * .045f, eyeMat);
        Part(head, "Зрачок L", PrimitiveType.Sphere, new Vector3(-.085f, .05f, .12f), Vector3.one * .022f, pupilMat);
        Part(head, "Зрачок R", PrimitiveType.Sphere, new Vector3(.085f, .05f, .12f), Vector3.one * .022f, pupilMat);

        Transform upperBeak = Part(head, "Клюв верх", PrimitiveType.Cylinder, new Vector3(0f, .015f, .19f), new Vector3(.065f, .095f, .05f), beakMat);
        upperBeak.localRotation = Quaternion.Euler(94f, 0f, 0f);
        Transform beakLower = Node(head, "BeakLower", new Vector3(0f, -.01f, .13f));
        Transform lb = Part(beakLower, "Клюв низ", PrimitiveType.Cylinder, new Vector3(0f, -.005f, .06f), new Vector3(.05f, .075f, .035f), beakMat);
        lb.localRotation = Quaternion.Euler(88f, 0f, 0f);

        // Крылья (большой размах ~1.25 м, хорошо читаются в небе!)
        Transform wingL = Node(body, "WingL", new Vector3(-.12f, .04f, .03f));
        Part(wingL, "Крыло L внутр", PrimitiveType.Cube, new Vector3(-.22f, 0f, -.02f), new Vector3(.44f, .035f, .26f), black);
        Part(wingL, "Крыло L кончик", PrimitiveType.Cube, new Vector3(-.50f, 0f, -.06f), new Vector3(.26f, .025f, .19f), wingMat);

        Transform wingR = Node(body, "WingR", new Vector3(.12f, .04f, .03f));
        Part(wingR, "Крыло R внутр", PrimitiveType.Cube, new Vector3(.22f, 0f, -.02f), new Vector3(.44f, .035f, .26f), black);
        Part(wingR, "Крыло R кончик", PrimitiveType.Cube, new Vector3(.50f, 0f, -.06f), new Vector3(.26f, .025f, .19f), wingMat);

        // Хвост веером
        Transform tail = Node(body, "Tail", new Vector3(0f, .01f, -.25f));
        Part(tail, "Хвост центр", PrimitiveType.Cube, new Vector3(0f, 0f, -.13f), new Vector3(.16f, .025f, .26f), black);
        Transform tl = Part(tail, "Хвост L", PrimitiveType.Cube, new Vector3(-.08f, 0f, -.12f), new Vector3(.08f, .022f, .24f), wingMat);
        tl.localRotation = Quaternion.Euler(0f, 16f, 0f);
        Transform tr = Part(tail, "Хвост R", PrimitiveType.Cube, new Vector3(.08f, 0f, -.12f), new Vector3(.08f, .022f, .24f), wingMat);
        tr.localRotation = Quaternion.Euler(0f, -16f, 0f);

        // Лапки
        Part(body, "Лапа L", PrimitiveType.Cylinder, new Vector3(-.07f, -.16f, .02f), new Vector3(.025f, .08f, .025f), footMat);
        Part(body, "Лапа R", PrimitiveType.Cylinder, new Vector3(.07f, -.16f, .02f), new Vector3(.025f, .08f, .025f), footMat);
        Part(body, "Когти L", PrimitiveType.Cube, new Vector3(-.07f, -.23f, .04f), new Vector3(.07f, .02f, .10f), footMat);
        Part(body, "Когти R", PrimitiveType.Cube, new Vector3(.07f, -.23f, .04f), new Vector3(.07f, .02f, .10f), footMat);

        // Щедрый триггер-хитбокс под масштаб 1.5x для комфортного попадания гвоздемётом в воздухе
        SphereCollider hit = root.AddComponent<SphereCollider>();
        hit.isTrigger = true;
        hit.center = new Vector3(0f, 0.36f, 0.03f);
        hit.radius = 1.15f;

        // Эффект вылетающих чёрных перьев при выстреле (0 GC, Emit по RpcFeatherBurst)
        GameObject psGo = new GameObject("Feathers");
        psGo.transform.SetParent(root.transform, false);
        psGo.transform.localPosition = new Vector3(0f, 0.36f, 0f);
        ParticleSystem ps = psGo.AddComponent<ParticleSystem>();
        var main = ps.main;
        main.playOnAwake = false;
        main.loop = false;
        main.duration = 2f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.2f, 2.4f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(2.2f, 6.0f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.12f, 0.24f);
        main.startRotation3D = true;
        main.startRotationX = new ParticleSystem.MinMaxCurve(0f, 6.28f);
        main.startRotationY = new ParticleSystem.MinMaxCurve(0f, 6.28f);
        main.startRotationZ = new ParticleSystem.MinMaxCurve(0f, 6.28f);
        main.gravityModifier = 0.35f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 80;
        var em = ps.emission;
        em.enabled = false;
        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.22f;
        var rotLife = ps.rotationOverLifetime;
        rotLife.enabled = true;
        rotLife.z = new ParticleSystem.MinMaxCurve(-5f, 5f);
        var psr = psGo.GetComponent<ParticleSystemRenderer>();
        psr.renderMode = ParticleSystemRenderMode.Mesh;
        GameObject tmpQuad = GameObject.CreatePrimitive(PrimitiveType.Cube);
        psr.mesh = tmpQuad.GetComponent<MeshFilter>().sharedMesh;
        Object.DestroyImmediate(tmpQuad);
        psr.sharedMaterial = black;

        AddByName(root, "NetworkObject", log);
        AddByName(root, "NetworkTransform", log);
        root.AddComponent<CCCrowMob>();

        GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        Object.DestroyImmediate(root);
        log.AppendLine("  ✔ создан/обновлён префаб вороны (+ перья + хитбокс): " + prefabPath);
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
