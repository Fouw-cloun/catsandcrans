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

    private const string RatsRootName = "Живность — Крысы у костра и кухни (2 шт.)";
    private const string DeadRatPrefabPath = Folder + "/DeadRatItem.prefab";

    [MenuItem("CatCooks/Живность/1. Крысы — поставить 2 крысы у костра и кухни игрока", priority = 10)]
    public static void SetupTwoKitchenRats()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[Живность] выйди из Play Mode"); return; }

        var scene = EditorSceneManager.GetActiveScene();
        var log = new StringBuilder("ЖИВНОСТЬ v187 → 2 крысы у зоны костра и кухни (система безопасности + дохлая крыса лапами вверх как предмет)\n");

        if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/CatCooks", "Mobs");

        // 1) Всегда собираем/обновляем префаб дохлой крысы лапами вверх (PickupItem + FishNet)
        GameObject deadPrefabGo = BuildAndSaveDeadRatPrefab(DeadRatPrefabPath, log);
        CCDeadRatItem deadRatComp = deadPrefabGo != null ? deadPrefabGo.GetComponent<CCDeadRatItem>() : null;
        RegisterInFishNetDefaultPrefabs(deadPrefabGo, log);

        // 2) Префаб живой крысы (+ привязываем deadRatPrefab)
        string prefabPath = Folder + "/Rat.prefab";
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (prefab == null)
            prefab = BuildAndSaveRatPrefab(prefabPath, log);
        if (prefab != null && deadRatComp != null)
        {
            CCRatMob prefabMob = prefab.GetComponent<CCRatMob>();
            if (prefabMob != null)
            {
                prefabMob.deadRatPrefab = deadRatComp;
                prefabMob.stuckRespawnSeconds = 7.5f;
                prefabMob.turnIntoItemOnFire = true;
                prefabMob.hotFaintDelay = 1.2f;
                EditorUtility.SetDirty(prefabMob);
                PrefabUtility.SavePrefabAsset(prefab);
            }
        }

        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Поставить 2 крысы у костра");
        try
        {
            foreach (GameObject r in scene.GetRootGameObjects())
                if (r != null && r.name == RatsRootName)
                    Undo.DestroyObjectImmediate(r);

            var bonfire = Object.FindFirstObjectByType<CatCooks.Food.Tools.BonfirePit>(FindObjectsInactive.Include);
            Vector3 bfPos = bonfire != null ? bonfire.transform.position : new Vector3(2616.76f, 165.91f, 2080.41f);

            var root = new GameObject(RatsRootName);
            Undo.RegisterCreatedObjectUndo(root, RatsRootName);
            root.transform.position = bfPos;

            SpawnRatInstance(prefab, scene, root.transform, "Крыса #1 (зона костра)", new Vector3(2617.0f, 165.91f, 2074.5f), bonfire != null ? bonfire.transform : null, deadRatComp, 14f, 9f, 0.70f, log);
            SpawnRatInstance(prefab, scene, root.transform, "Крыса #2 (кухня и казан)", new Vector3(2604.2f, 165.91f, 2067.5f), bonfire != null ? bonfire.transform : null, deadRatComp, 16f, 11f, 0.60f, log);

            // Раздаём валидные FishNet Scene Id через штатный NetworkObject.CreateSceneId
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

    private static void SpawnRatInstance(GameObject prefab, UnityEngine.SceneManagement.Scene scene, Transform parent,
        string ratName, Vector3 pos, Transform bonfire, CCDeadRatItem deadRatPrefab, float wanderR, float bfR, float bfBias, StringBuilder log)
    {
        GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
        Undo.RegisterCreatedObjectUndo(go, ratName);
        go.name = ratName;
        go.transform.SetParent(parent, true);
        go.transform.position = pos;
        go.transform.rotation = Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f);
        CCRatMob mob = go.GetComponent<CCRatMob>();
        if (mob == null) mob = Undo.AddComponent<CCRatMob>(go);
        mob.decorativeOnly = true;
        mob.allowEmptyHotCookwareForTests = true;
        mob.bonfireAnchor = bonfire;
        mob.wanderRadius = wanderR;
        mob.bonfireRadius = bfR;
        mob.bonfireBias = bfBias;
        mob.smellRadius = 28f;
        mob.mischiefEvery = 4.5f;
        mob.shovelKnockSpeed = 22f;
        mob.shovelKnockUp = 11.5f;
        mob.shovelFlyDuration = 4.2f;
        mob.stuckRespawnSeconds = 7.5f;
        mob.deadRatPrefab = deadRatPrefab;
        mob.turnIntoItemOnFire = true;
        mob.hotFaintDelay = 1.2f;
        mob.log = true;
        EditorUtility.SetDirty(mob);
        log.AppendLine($"  ✔ поставлена {ratName} на {pos:F1} (deadRat={(deadRatPrefab != null ? deadRatPrefab.name : "NONE")}, watchdog={mob.stuckRespawnSeconds:0.0}с)");
    }

    private static GameObject BuildAndSaveDeadRatPrefab(string prefabPath, StringBuilder log)
    {
        Material fur = Mat("Rat_Fur", new Color(.42f, .38f, .36f));
        Material belly = Mat("Rat_Belly", new Color(.62f, .57f, .53f));
        Material pink = Mat("Rat_Pink", new Color(.93f, .62f, .62f));
        Material eye = Mat("Rat_Eye", new Color(.05f, .04f, .05f), .9f);

        var root = new GameObject("DeadRatItem");

        // Корень стоит ровно (спинкой вниз), чтобы плоский BoxCollider стабильно держал крысу лапами вверх!
        Transform model = Node(root.transform, "Model", new Vector3(0f, 0.21f, 0f));
        model.localRotation = Quaternion.Euler(0f, 0f, 180f); // вверх брюшком!

        Transform body = Node(model, "Body", new Vector3(0f, .11f, 0f));
        Part(body, "Туловище", PrimitiveType.Sphere, Vector3.zero, new Vector3(.22f, .19f, .42f), fur);
        Part(body, "Брюшко", PrimitiveType.Sphere, new Vector3(0f, -.045f, .01f), new Vector3(.185f, .135f, .35f), belly);
        Part(body, "Загривок", PrimitiveType.Sphere, new Vector3(0f, .03f, .12f), new Vector3(.17f, .15f, .2f), fur);

        Transform head = Node(body, "Head", new Vector3(0f, .03f, .19f));
        head.localRotation = Quaternion.Euler(-12f, 18f, 10f); // голова чуть набок
        Part(head, "Голова", PrimitiveType.Sphere, new Vector3(0f, 0f, .07f), new Vector3(.15f, .13f, .19f), fur);
        Part(head, "Морда", PrimitiveType.Sphere, new Vector3(0f, -.015f, .16f), new Vector3(.08f, .07f, .1f), belly);
        Part(head, "Нос", PrimitiveType.Sphere, new Vector3(0f, -.005f, .215f), new Vector3(.03f, .025f, .025f), pink);
        // Высунутый розовый язычок набок
        Transform tongue = Part(head, "Язык", PrimitiveType.Sphere, new Vector3(.035f, -.042f, .175f), new Vector3(.035f, .018f, .065f), pink);
        tongue.localRotation = Quaternion.Euler(15f, 38f, -15f);

        // Мультяшные глазки-крестики «Х Х»
        for (int s = -1; s <= 1; s += 2)
        {
            Vector3 ep = new Vector3(s * .05f, .032f, .125f);
            Transform x1 = Part(head, s < 0 ? "ГлазX1 L" : "ГлазX1 R", PrimitiveType.Cube, ep, new Vector3(.008f, .038f, .01f), eye);
            x1.localRotation = Quaternion.Euler(0f, s * 22f, 45f);
            Transform x2 = Part(head, s < 0 ? "ГлазX2 L" : "ГлазX2 R", PrimitiveType.Cube, ep, new Vector3(.008f, .038f, .01f), eye);
            x2.localRotation = Quaternion.Euler(0f, s * 22f, -45f);
        }
        for (int s = -1; s <= 1; s += 2)
            for (int i = 0; i < 3; i++)
            {
                Transform w = Part(head, "Ус", PrimitiveType.Cylinder, new Vector3(s * .07f, -.01f + i * .008f, .17f),
                    new Vector3(.003f, .045f, .003f), eye);
                w.localRotation = Quaternion.Euler(0f, 0f, s * (80f + i * 8f));
            }
        Transform earL = Node(head, "EarL", new Vector3(-.055f, .06f, .04f));
        earL.localRotation = Quaternion.Euler(0f, 0f, 22f);
        Part(earL, "Ухо L", PrimitiveType.Sphere, new Vector3(-.02f, .03f, 0f), new Vector3(.07f, .075f, .02f), pink);
        Transform earR = Node(head, "EarR", new Vector3(.055f, .06f, .04f));
        earR.localRotation = Quaternion.Euler(0f, 0f, -22f);
        Part(earR, "Ухо R", PrimitiveType.Sphere, new Vector3(.02f, .03f, 0f), new Vector3(.07f, .075f, .02f), pink);

        // 4 лапки торчат строго ВВЕРХ (в системе перевёрнутого Model вниз = -Y, а в мире это +Y!)
        Leg(body, "LegFL", new Vector3(-.075f, -.05f, .13f), .115f, fur, pink, false);
        Leg(body, "LegFR", new Vector3(.075f, -.05f, .13f), .115f, fur, pink, false);
        Leg(body, "LegBL", new Vector3(-.085f, -.045f, -.11f), .125f, fur, pink, true);
        Leg(body, "LegBR", new Vector3(.085f, -.045f, -.11f), .125f, fur, pink, true);

        Transform fl = body.Find("LegFL"); if (fl != null) fl.localRotation = Quaternion.Euler(-12f, 0f, -18f);
        Transform fr = body.Find("LegFR"); if (fr != null) fr.localRotation = Quaternion.Euler(-10f, 0f, 20f);
        Transform bl = body.Find("LegBL"); if (bl != null) bl.localRotation = Quaternion.Euler(14f, 0f, -22f);
        Transform br = body.Find("LegBR"); if (br != null) br.localRotation = Quaternion.Euler(12f, 0f, 18f);

        // Хвост мягко загнут дугой в сторону, лежит на дне сковороды
        Transform parent = Node(body, "Tail0", new Vector3(0f, .02f, -.2f));
        for (int i = 0; i < 8; i++)
        {
            parent.localRotation = Quaternion.Euler(i == 0 ? 10f : 0f, 14f, 0f);
            float w = Mathf.Lerp(.03f, .008f, i / 7f);
            Transform seg = Part(parent, "Хвост", PrimitiveType.Cylinder, new Vector3(0f, 0f, -.035f), new Vector3(w, .035f, w), pink);
            seg.localRotation = Quaternion.Euler(90f, 0f, 0f);
            if (i < 7) parent = Node(parent, "Tail" + (i + 1), new Vector3(0f, 0f, -.07f));
        }

        // Физика и сеть для полноценного PickupItem
        BoxCollider box = root.AddComponent<BoxCollider>();
        box.center = new Vector3(0f, 0.11f, 0.02f);
        box.size = new Vector3(0.28f, 0.20f, 0.48f);

        Rigidbody rb = root.AddComponent<Rigidbody>();
        rb.mass = 0.6f;
        rb.linearDamping = 0.8f;
        rb.angularDamping = 2.0f;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

        AddByName(root, "NetworkObject", log);
        AddByName(root, "NetworkTransform", log);

        CCDeadRatItem item = root.AddComponent<CCDeadRatItem>();
        item.lifetimeSeconds = 90f;
        item.maxInstancesInScene = 6;
        item.shovelLaunchSpeed = 20f;
        item.shovelLaunchUp = 10f;

        GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        Object.DestroyImmediate(root);
        log.AppendLine("  ✔ создан/обновлён префаб дохлой крысы (лапами вверх, PickupItem): " + prefabPath);
        return saved;
    }

    private static void RegisterInFishNetDefaultPrefabs(GameObject prefabGo, StringBuilder log)
    {
        if (prefabGo == null) return;
        var nob = prefabGo.GetComponent<FishNet.Object.NetworkObject>();
        if (nob == null) return;
        string[] guids = AssetDatabase.FindAssets("t:DefaultPrefabObjects");
        for (int i = 0; i < guids.Length; i++)
        {
            string p = AssetDatabase.GUIDToAssetPath(guids[i]);
            var dpo = AssetDatabase.LoadAssetAtPath<FishNet.Managing.Object.DefaultPrefabObjects>(p);
            if (dpo == null) continue;
            bool exists = false;
            int count = dpo.GetObjectCount();
            for (int k = 0; k < count; k++)
            {
                if (dpo.GetObject(false, k) == nob) { exists = true; break; }
            }
            if (!exists)
            {
                dpo.AddObject(nob, true);
                EditorUtility.SetDirty(dpo);
                log.AppendLine($"  ✔ зарегистрирован {prefabGo.name} в FishNet DefaultPrefabObjects ({p})");
            }
        }
    }

    private static GameObject BuildAndSaveRatPrefab(string prefabPath, StringBuilder log)
    {
        Material fur = Mat("Rat_Fur", new Color(.42f, .38f, .36f));
        Material belly = Mat("Rat_Belly", new Color(.62f, .57f, .53f));
        Material pink = Mat("Rat_Pink", new Color(.93f, .62f, .62f));
        Material eye = Mat("Rat_Eye", new Color(.05f, .04f, .05f), .9f);
        Material star = Mat("Rat_Star", new Color(1f, .86f, .2f), .3f, true);

        var root = new GameObject("Rat");
        Transform model = Node(root.transform, "Model", Vector3.zero);
        Transform body = Node(model, "Body", new Vector3(0f, .13f, 0f));
        Part(body, "Туловище", PrimitiveType.Sphere, Vector3.zero, new Vector3(.22f, .19f, .42f), fur);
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

        AddByName(root, "NetworkObject", log);
        AddByName(root, "NetworkTransform", log);
        root.AddComponent<CCRatMob>();

        GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        Object.DestroyImmediate(root);
        log.AppendLine("  ✔ создан префаб крысы: " + prefabPath);
        return saved;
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
