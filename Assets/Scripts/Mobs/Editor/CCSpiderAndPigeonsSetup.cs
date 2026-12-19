using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// v191: «CatCooks → Живность → 4. Паук на электрощитке» и «5. Голубиная банда (4 шт.)».
/// Собирает префабы PanelSpider.prefab и Pigeon.prefab и ставит их на сцену с валидными FishNet SceneId.
/// </summary>
public static class CCSpiderAndPigeonsSetup
{
    private const string Folder = "Assets/CatCooks/Mobs";
    private const string SpiderPrefabPath = Folder + "/PanelSpider.prefab";
    private const string PigeonPrefabPath = Folder + "/Pigeon.prefab";
    private const string SpiderRootName = "Живность — Паук на электрощитке";
    private const string PigeonsRootName = "Живность — Голубиная банда (4 шт.)";

    [MenuItem("CatCooks/Живность/4. Паук на электрощитке — поставить на существующий щиток", priority = 13)]
    public static void SetupPanelSpider()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[Живность] выйди из Play Mode"); return; }

        var scene = EditorSceneManager.GetActiveScene();
        var log = new StringBuilder("ЖИВНОСТЬ v191 → Паук на существующем электрощитке (базовое ползание + спуск на паутинке)\n");
        if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/CatCooks", "Mobs");

        GameObject prefab = BuildAndSaveSpiderPrefab(SpiderPrefabPath, log);

        var pp = Object.FindFirstObjectByType<CatCooks.SiteTools.CCPowerPanel>(FindObjectsInactive.Include);
        Transform panelAnchor = null;
        if (pp != null)
        {
            Transform meter = pp.transform.Find("Панель приборов");
            panelAnchor = meter != null ? meter : pp.transform;
        }
        Vector3 anchorPos = panelAnchor != null ? panelAnchor.position : new Vector3(2585.40f, 167.61f, 2046.50f);

        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Поставить паука на электрощиток");
        try
        {
            foreach (GameObject r in scene.GetRootGameObjects())
                if (r != null && r.name == SpiderRootName)
                    Undo.DestroyObjectImmediate(r);

            var root = new GameObject(SpiderRootName);
            Undo.RegisterCreatedObjectUndo(root, SpiderRootName);
            root.transform.position = anchorPos;

            // Много уютной паутины по углам и сверху электрощитка!
            if (panelAnchor != null)
                BuildPanelWebs(root.transform, panelAnchor, log);

            GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            Undo.RegisterCreatedObjectUndo(go, "Паук щитка");
            go.name = "Паук электрощитка";
            go.transform.SetParent(root.transform, true);
            go.transform.position = anchorPos + (panelAnchor != null ? panelAnchor.forward * 0.08f : Vector3.left * 0.08f);
            CCPanelSpider sp = go.GetComponent<CCPanelSpider>();
            sp.panelAnchor = panelAnchor;
            sp.panelHalfSize = new Vector2(0.48f, 0.36f);
            sp.frontOffset = 0.09f;
            sp.crawlSpeed = 0.34f;
            sp.dangleLength = 0.62f;
            EditorUtility.SetDirty(sp);

            AssignSceneIds(scene, log);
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

    [MenuItem("CatCooks/Живность/5. Голубиная банда — поставить 4 голубя на балках и кухне", priority = 14)]
    public static void SetupPigeonBand()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[Живность] выйди из Play Mode"); return; }

        var scene = EditorSceneManager.GetActiveScene();
        var log = new StringBuilder("ЖИВНОСТЬ v191 → Голубиная банда (4 голубя на верхних балках и кухне)\n");
        if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/CatCooks", "Mobs");

        GameObject prefab = BuildAndSavePigeonPrefab(PigeonPrefabPath, log);
        var bonfire = Object.FindFirstObjectByType<CatCooks.Food.Tools.BonfirePit>(FindObjectsInactive.Include);
        Vector3 bfPos = bonfire != null ? bonfire.transform.position : new Vector3(2616.76f, 165.91f, 2080.41f);
        Vector3[] perches = DiscoverPigeonPerches(bfPos, log);

        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Поставить стаю из 4 голубей");
        try
        {
            foreach (GameObject r in scene.GetRootGameObjects())
                if (r != null && r.name == PigeonsRootName)
                    Undo.DestroyObjectImmediate(r);

            var root = new GameObject(PigeonsRootName);
            Undo.RegisterCreatedObjectUndo(root, PigeonsRootName);
            root.transform.position = perches[0];

            for (int i = 0; i < 4; i++)
            {
                Vector3 spot = perches[i % perches.Length];
                GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                Undo.RegisterCreatedObjectUndo(go, "Голубь #" + (i + 1));
                go.name = $"Голубь #{i + 1}";
                go.transform.SetParent(root.transform, true);
                go.transform.position = spot + new Vector3((i % 2 - 0.5f) * 0.35f, 0f, (i / 2 - 0.5f) * 0.35f);
                go.transform.rotation = Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f);
                CCPigeonMob p = go.GetComponent<CCPigeonMob>();
                p.decorativeOnly = true;
                p.kitchenCenter = bonfire != null ? bonfire.transform : null;
                p.perchSpots = perches;
                p.log = true;
                EditorUtility.SetDirty(p);
            }

            AssignSceneIds(scene, log);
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

    private static void BuildPanelWebs(Transform parent, Transform panel, StringBuilder log)
    {
        Material webMat = Mat("Spider_Web", new Color(.94f, .96f, .99f), .08f);
        Vector3 nrm = panel.forward.normalized;
        Vector3 right = Vector3.Cross(Vector3.up, nrm).normalized;
        if (right.sqrMagnitude < 0.01f) right = panel.right;

        Transform websRoot = Node(parent, "Паутина электрощитка", panel.position);

        // 3 радиальные паутинки (верхний правый угол, верхний левый угол, нижний правый угол)
        BuildRadialWeb(websRoot, panel.position + nrm * 0.068f + right * 0.52f + Vector3.up * 0.42f, -right, Vector3.down, 0.34f, webMat, "Паутина ВП");
        BuildRadialWeb(websRoot, panel.position + nrm * 0.068f - right * 0.52f + Vector3.up * 0.42f, right, Vector3.down, 0.28f, webMat, "Паутина ВЛ");
        BuildRadialWeb(websRoot, panel.position + nrm * 0.068f + right * 0.50f - Vector3.up * 0.38f, -right, Vector3.up, 0.22f, webMat, "Паутина НП");

        // Пара провисающих декоративных гирлянд паутины сверху щитка
        for (int g = 0; g < 2; g++)
        {
            float y = 0.40f - g * 0.09f;
            float span = 0.48f - g * 0.08f;
            Vector3 pA = panel.position + nrm * 0.072f - right * span + Vector3.up * y;
            Vector3 pB = panel.position + nrm * 0.072f + right * span + Vector3.up * y;
            int segs = 6;
            for (int s = 0; s < segs; s++)
            {
                float t0 = (float)s / segs;
                float t1 = (float)(s + 1) / segs;
                Vector3 a = Vector3.Lerp(pA, pB, t0) + Vector3.down * (0.09f * 4f * t0 * (1f - t0));
                Vector3 b = Vector3.Lerp(pA, pB, t1) + Vector3.down * (0.09f * 4f * t1 * (1f - t1));
                AddWorldSilkSegment(websRoot, a, b, 0.0045f, webMat, "Гирлянда");
            }
        }
        log.AppendLine("  ✔ добавлены 3 радиальные паутины и гирлянды паутины на " + panel.name);
    }

    private static void BuildRadialWeb(Transform parent, Vector3 corner, Vector3 dirA, Vector3 dirB, float radius, Material webMat, string name)
    {
        Transform grp = Node(parent, name, parent.InverseTransformPoint(corner));
        int spokes = 6;
        Vector3[] spokeDirs = new Vector3[spokes];
        for (int i = 0; i < spokes; i++)
        {
            float t = (float)i / (spokes - 1);
            Vector3 d = Vector3.Lerp(dirA, dirB, t).normalized;
            spokeDirs[i] = d;
            AddWorldSilkSegment(grp, corner, corner + d * radius, 0.0045f, webMat, "Луч" + i);
        }
        // 3 концентрических кольца паутины между лучами
        float[] ringFrac = { 0.34f, 0.62f, 0.88f };
        for (int r = 0; r < ringFrac.Length; r++)
        {
            float dist = radius * ringFrac[r];
            for (int i = 0; i < spokes - 1; i++)
                AddWorldSilkSegment(grp, corner + spokeDirs[i] * dist, corner + spokeDirs[i + 1] * dist, 0.0035f, webMat, "Кольцо");
        }
    }

    private static void AddWorldSilkSegment(Transform parent, Vector3 a, Vector3 b, float width, Material mat, string name)
    {
        Vector3 d = b - a;
        float len = d.magnitude;
        if (len < 0.005f) return;
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        go.name = name;
        Object.DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, true);
        go.transform.position = (a + b) * 0.5f;
        go.transform.rotation = Quaternion.FromToRotation(Vector3.up, d / len);
        go.transform.localScale = new Vector3(width, len * 0.5f, width);
        var mr = go.GetComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    private static GameObject BuildAndSaveSpiderPrefab(string prefabPath, StringBuilder log)
    {
        Material bodyMat = Mat("Spider_CuteBody", new Color(.22f, .20f, .28f), .25f);
        Material bellyMat = Mat("Spider_CuteBelly", new Color(.44f, .40f, .54f), .2f);
        Material cheekMat = Mat("Spider_CuteCheek", new Color(.96f, .58f, .64f), .2f);
        Material eyeBlack = Mat("Spider_CuteEye", new Color(.03f, .03f, .05f), .95f);
        Material eyeShine = Mat("Spider_EyeShine", new Color(1f, 1f, 1f), .95f, true);
        Material helmetMat = Mat("Spider_HardHat", new Color(.98f, .78f, .08f), .45f);
        Material helmetStripe = Mat("Spider_HatStripe", new Color(.14f, .54f, .96f), .4f);
        Material cigPaper = Mat("Spider_CigPaper", new Color(.96f, .95f, .92f), .1f);
        Material cigFilter = Mat("Spider_CigFilter", new Color(.84f, .58f, .24f), .15f);
        Material cigEmber = Mat("Spider_CigEmber", new Color(1.0f, .36f, .05f), .6f, true);
        Material smokeMat = Mat("Spider_Smoke", new Color(.85f, .88f, .92f), .05f);
        Material silkMat = Mat("Spider_Web", new Color(.94f, .96f, .99f), .08f);

        var root = new GameObject("PanelSpider");
        Transform model = Node(root.transform, "Model", Vector3.zero);
        Transform body = Node(model, "Body", new Vector3(0f, 0.042f, 0f));

        // Милое пухлое округлое тельце (в стиле милого паучка-скакунчика + каска электрика!)
        Part(body, "Брюшко", PrimitiveType.Sphere, new Vector3(0f, 0.015f, -0.068f), new Vector3(0.135f, 0.125f, 0.145f), bodyMat);
        Part(body, "Пятнышко", PrimitiveType.Sphere, new Vector3(0f, 0.055f, -0.072f), new Vector3(0.085f, 0.045f, 0.09f), bellyMat);
        Part(body, "Голова", PrimitiveType.Sphere, new Vector3(0f, 0.008f, 0.038f), new Vector3(0.108f, 0.098f, 0.105f), bodyMat);

        // Большие блестящие мультяшные глазки + белые блики + розовые щёчки!
        Part(body, "Глаз L", PrimitiveType.Sphere, new Vector3(-0.026f, 0.020f, 0.085f), Vector3.one * 0.036f, eyeBlack);
        Part(body, "Глаз R", PrimitiveType.Sphere, new Vector3(0.026f, 0.020f, 0.085f), Vector3.one * 0.036f, eyeBlack);
        Part(body, "Блик L", PrimitiveType.Sphere, new Vector3(-0.020f, 0.028f, 0.100f), Vector3.one * 0.012f, eyeShine);
        Part(body, "Блик R", PrimitiveType.Sphere, new Vector3(0.032f, 0.028f, 0.100f), Vector3.one * 0.012f, eyeShine);
        Part(body, "Глазок L", PrimitiveType.Sphere, new Vector3(-0.046f, 0.022f, 0.072f), Vector3.one * 0.018f, eyeBlack);
        Part(body, "Глазок R", PrimitiveType.Sphere, new Vector3(0.046f, 0.022f, 0.072f), Vector3.one * 0.018f, eyeBlack);
        Part(body, "Щёчка L", PrimitiveType.Sphere, new Vector3(-0.038f, -0.002f, 0.082f), new Vector3(0.024f, 0.016f, 0.014f), cheekMat);
        Part(body, "Щёчка R", PrimitiveType.Sphere, new Vector3(0.038f, -0.002f, 0.082f), new Vector3(0.024f, 0.016f, 0.014f), cheekMat);

        // Маленькая жёлтая КАСКА ЭЛЕКТРИКА на макушке с козырьком и синей полоской!
        Transform helmet = Node(body, "Helmet", new Vector3(0f, 0.056f, 0.036f));
        Part(helmet, "Купол каски", PrimitiveType.Sphere, new Vector3(0f, 0.012f, 0f), new Vector3(0.118f, 0.075f, 0.122f), helmetMat);
        Part(helmet, "Ободок", PrimitiveType.Cylinder, new Vector3(0f, 0.002f, 0f), new Vector3(0.128f, 0.008f, 0.130f), helmetMat);
        Part(helmet, "Козырёк", PrimitiveType.Cube, new Vector3(0f, 0.002f, 0.068f), new Vector3(0.085f, 0.010f, 0.042f), helmetMat);
        Part(helmet, "Гребень", PrimitiveType.Cube, new Vector3(0f, 0.046f, 0f), new Vector3(0.024f, 0.016f, 0.095f), helmetStripe);

        // 8 милых суставчатых лапок с мягкими кончиками
        float[] zOff = { 0.055f, 0.024f, -0.008f, -0.040f };
        float[] yaw = { 34f, 12f, -14f, -38f };
        for (int i = 0; i < 4; i++)
        {
            BuildSpiderLeg(body, "LegL" + i, new Vector3(-0.042f, 0f, zOff[i]), -1f, yaw[i], bodyMat, bellyMat);
            BuildSpiderLeg(body, "LegR" + i, new Vector3(0.042f, 0f, zOff[i]), 1f, -yaw[i], bodyMat, bellyMat);
        }

        // Маленькая сигаретка с тлеющим оранжевым кончиком в передней правой лапке (LegR0)!
        Transform legR0 = body.Find("LegR0");
        Transform cig = Node(legR0 != null ? legR0 : body, "Cigarette", new Vector3(0.115f, 0.005f, 0.025f));
        cig.localRotation = Quaternion.Euler(8f, -32f, 12f);
        Transform filter = Part(cig, "Фильтр", PrimitiveType.Cylinder, new Vector3(0f, 0f, 0.012f), new Vector3(0.012f, 0.012f, 0.012f), cigFilter);
        filter.localRotation = Quaternion.Euler(90f, 0f, 0f);
        Transform stick = Part(cig, "Сигарета", PrimitiveType.Cylinder, new Vector3(0f, 0f, 0.044f), new Vector3(0.0115f, 0.024f, 0.0115f), cigPaper);
        stick.localRotation = Quaternion.Euler(90f, 0f, 0f);
        Part(cig, "Огонёк", PrimitiveType.Sphere, new Vector3(0f, 0f, 0.068f), Vector3.one * 0.0135f, cigEmber);
        Node(cig, "CigTip", new Vector3(0f, 0f, 0.072f));
        cig.gameObject.SetActive(false);

        // Дымок от сигаретки (мягкие клубы вверх, 0 GC Emit)
        GameObject smokeGo = new GameObject("CigSmoke");
        smokeGo.transform.SetParent(root.transform, false);
        ParticleSystem ps = smokeGo.AddComponent<ParticleSystem>();
        var main = ps.main;
        main.playOnAwake = false;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.4f, 2.2f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.12f, 0.28f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.024f, 0.048f);
        main.gravityModifier = -0.06f; // плавно плывёт вверх!
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 40;
        var em = ps.emission; em.enabled = false;
        var shape = ps.shape; shape.shapeType = ParticleSystemShapeType.Cone; shape.angle = 22f; shape.radius = 0.01f;
        var sol = ps.sizeOverLifetime; sol.enabled = true;
        sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.45f), new Keyframe(0.5f, 1.25f), new Keyframe(1f, 0.05f)));
        var psr = smokeGo.GetComponent<ParticleSystemRenderer>();
        psr.renderMode = ParticleSystemRenderMode.Mesh;
        GameObject tmpSph = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        psr.mesh = tmpSph.GetComponent<MeshFilter>().sharedMesh;
        Object.DestroyImmediate(tmpSph);
        psr.sharedMaterial = smokeMat;

        // Нитка паутины для спуска (LineRenderer)
        GameObject silkGo = new GameObject("SilkThread");
        silkGo.transform.SetParent(root.transform, false);
        LineRenderer lr = silkGo.AddComponent<LineRenderer>();
        lr.useWorldSpace = true;
        lr.startWidth = 0.008f;
        lr.endWidth = 0.006f;
        lr.sharedMaterial = silkMat;
        lr.enabled = false;

        AddByName(root, "NetworkObject", log);
        AddByName(root, "NetworkTransform", log);
        root.AddComponent<CCPanelSpider>();

        GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        Object.DestroyImmediate(root);
        log.AppendLine("  ✔ создан/обновлён префаб милого паука-электрика (каска + сигарета + дымок): " + prefabPath);
        return saved;
    }

    private static void BuildSpiderLeg(Transform body, string name, Vector3 at, float side, float yawDeg, Material mat, Material pawMat)
    {
        Transform pivot = Node(body, name, at);
        pivot.localRotation = Quaternion.Euler(0f, yawDeg, 0f);
        Transform femur = Part(pivot, "Бедро", PrimitiveType.Cylinder, new Vector3(side * 0.045f, 0.025f, 0f), new Vector3(0.017f, 0.052f, 0.017f), mat);
        femur.localRotation = Quaternion.Euler(0f, 0f, -side * 58f);
        Transform tibia = Part(pivot, "Голень", PrimitiveType.Cylinder, new Vector3(side * 0.102f, 0.008f, 0f), new Vector3(0.013f, 0.060f, 0.013f), mat);
        tibia.localRotation = Quaternion.Euler(0f, 0f, side * 30f);
        Part(pivot, "Лапка", PrimitiveType.Sphere, new Vector3(side * 0.122f, -0.022f, 0f), Vector3.one * 0.020f, pawMat);
    }

    private static GameObject BuildAndSavePigeonPrefab(string prefabPath, StringBuilder log)
    {
        Material bodyMat = Mat("Pigeon_Gray", new Color(.58f, .63f, .70f), .2f);
        Material neckMat = Mat("Pigeon_Neck", new Color(.22f, .52f, .44f), .55f);
        Material wingMat = Mat("Pigeon_Wing", new Color(.40f, .44f, .52f), .2f);
        Material barMat = Mat("Pigeon_Bar", new Color(.14f, .15f, .18f), .25f);
        Material beakMat = Mat("Pigeon_Beak", new Color(.92f, .58f, .18f), .3f);
        Material eyeMat = Mat("Pigeon_Eye", new Color(.95f, .42f, .10f), .85f);

        var root = new GameObject("Pigeon");
        Transform model = Node(root.transform, "Model", Vector3.zero);
        Transform body = Node(model, "Body", new Vector3(0f, 0.16f, 0f));

        Part(body, "Туловище", PrimitiveType.Sphere, Vector3.zero, new Vector3(0.20f, 0.19f, 0.34f), bodyMat);
        Part(body, "Грудка", PrimitiveType.Sphere, new Vector3(0f, 0.03f, 0.11f), new Vector3(0.17f, 0.17f, 0.18f), neckMat);

        Transform head = Node(body, "Head", new Vector3(0f, 0.11f, 0.14f));
        Part(head, "Голова", PrimitiveType.Sphere, new Vector3(0f, 0.04f, 0.02f), new Vector3(0.12f, 0.12f, 0.13f), bodyMat);
        Transform beak = Part(head, "Клюв", PrimitiveType.Cylinder, new Vector3(0f, 0.03f, 0.10f), new Vector3(0.032f, 0.042f, 0.028f), beakMat);
        beak.localRotation = Quaternion.Euler(96f, 0f, 0f);
        Part(head, "Глаз L", PrimitiveType.Sphere, new Vector3(-0.052f, 0.055f, 0.055f), Vector3.one * 0.024f, eyeMat);
        Part(head, "Глаз R", PrimitiveType.Sphere, new Vector3(0.052f, 0.055f, 0.055f), Vector3.one * 0.024f, eyeMat);

        Transform wingL = Node(body, "WingL", new Vector3(-0.095f, 0.02f, 0f));
        Part(wingL, "Крыло L", PrimitiveType.Cube, new Vector3(-0.14f, 0f, -0.02f), new Vector3(0.28f, 0.025f, 0.18f), wingMat);
        Part(wingL, "Полоса L", PrimitiveType.Cube, new Vector3(-0.18f, 0.008f, -0.04f), new Vector3(0.14f, 0.015f, 0.045f), barMat);

        Transform wingR = Node(body, "WingR", new Vector3(0.095f, 0.02f, 0f));
        Part(wingR, "Крыло R", PrimitiveType.Cube, new Vector3(0.14f, 0f, -0.02f), new Vector3(0.28f, 0.025f, 0.18f), wingMat);
        Part(wingR, "Полоса R", PrimitiveType.Cube, new Vector3(0.18f, 0.008f, -0.04f), new Vector3(0.14f, 0.015f, 0.045f), barMat);

        Transform tail = Node(body, "Tail", new Vector3(0f, -0.01f, -0.17f));
        Part(tail, "Хвост", PrimitiveType.Cube, new Vector3(0f, 0f, -0.09f), new Vector3(0.12f, 0.018f, 0.18f), barMat);

        Transform legL = Node(body, "LegL", new Vector3(-0.045f, -0.08f, 0.01f));
        Part(legL, "Нога L", PrimitiveType.Cylinder, new Vector3(0f, -0.04f, 0f), new Vector3(0.018f, 0.045f, 0.018f), beakMat);
        Part(legL, "Лапа L", PrimitiveType.Cube, new Vector3(0f, -0.08f, 0.018f), new Vector3(0.045f, 0.014f, 0.065f), beakMat);

        Transform legR = Node(body, "LegR", new Vector3(0.045f, -0.08f, 0.01f));
        Part(legR, "Нога R", PrimitiveType.Cylinder, new Vector3(0f, -0.04f, 0f), new Vector3(0.018f, 0.045f, 0.018f), beakMat);
        Part(legR, "Лапа R", PrimitiveType.Cube, new Vector3(0f, -0.08f, 0.018f), new Vector3(0.045f, 0.014f, 0.065f), beakMat);

        AddByName(root, "NetworkObject", log);
        AddByName(root, "NetworkTransform", log);
        root.AddComponent<CCPigeonMob>();

        GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        Object.DestroyImmediate(root);
        log.AppendLine("  ✔ создан/обновлён префаб голубя: " + prefabPath);
        return saved;
    }

    private static Vector3[] DiscoverPigeonPerches(Vector3 center, StringBuilder log)
    {
        var spots = new List<Vector3>();
        foreach (Collider col in Object.FindObjectsByType<Collider>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (col == null || col.isTrigger || col.attachedRigidbody != null) continue;
            string nm = col.gameObject.name.ToLowerInvariant();
            if (!nm.Contains("vertical bulk") && !nm.Contains("horizontal bulk") && !nm.Contains("beam")) continue;

            MeshRenderer mr = col.GetComponent<MeshRenderer>();
            if (mr == null) mr = col.GetComponentInChildren<MeshRenderer>();
            if (mr == null || !mr.enabled) continue;

            Bounds b = col.bounds;
            if (b.max.y < 171f || b.max.y > 180f) continue;
            Vector3 p = new Vector3(b.center.x, b.max.y, b.center.z);
            Vector3 d = p - center; d.y = 0f;
            if (d.magnitude < 5f || d.magnitude > 36f) continue;

            if (Physics.Raycast(p + Vector3.up * 0.16f, Vector3.up, 1.4f, ~0, QueryTriggerInteraction.Ignore)) continue;
            if (!Physics.Raycast(p + Vector3.up * 0.4f, Vector3.down, out RaycastHit hit, 1.0f, ~0, QueryTriggerInteraction.Ignore)) continue;
            if (hit.collider == null || hit.normal.y < 0.8f) continue;
            p = hit.point;

            bool tooClose = false;
            for (int i = 0; i < spots.Count; i++)
                if ((spots[i] - p).sqrMagnitude < 4f * 4f) { tooClose = true; break; }
            if (tooClose) continue;

            spots.Add(p);
            if (spots.Count >= 10) break;
        }
        if (spots.Count == 0) spots.Add(new Vector3(2626.1f, 176.28f, 2086.0f));
        log.AppendLine($"  ✔ найдено {spots.Count} верхних насестов для голубей");
        return spots.ToArray();
    }

    private static void AssignSceneIds(UnityEngine.SceneManagement.Scene scene, StringBuilder log)
    {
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
            m.SetColor("_EmissionColor", c * 1.4f);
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
