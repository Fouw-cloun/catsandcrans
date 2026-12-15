#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using FishNet.Component.Transforming;
using FishNet.Object;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// v96. СБОРКА БАШЕННОГО КРАНА ИЗ МОДЕЛИ (временная модель «кран башенный сборка на тест»).
///
/// Выдели модель крана — FBX в Project или уже поставленную в сцену — и нажми
/// CatCooks → Техника → Башенный кран: собрать из модели.
///
/// Что делает (всё через Undo):
///   • корень «Башенный кран» — NetworkObject + CCTowerCrane, масштаб 6×6×6 (модель внутри — 1);
///   • части по именам модели: всё выше опорно-поворотного круга («static part of rotation») — в «Поворотная часть»;
///     «sliding platform», «moving roller», «main roller» — в «Каретка»; башня, лестницы, фундамент — неподвижны;
///   • блок троса под кареткой, сиденье и камера кабины, точка выхода и круг входа у фундамента;
///   • коллайдеры по мешам (поворотная часть и каретка — с кинематическим Rigidbody, тросы стрелы без коллайдеров);
///   • ход каретки — по длине стрелы, длина троса — до земли под краном (луч вниз), скорости — от размеров;
///   • крюк — отдельный сетевой объект (как у автокрана): CraneHook + CCMobileHookGuide (V — взять рукой, ПКМ — стропы),
///     модель «крюк башенного крана.fbx», плетёный трос CraneCableVisual.
/// Повторный запуск по уже собранному крану ничего не ломает — скажет, что собран.
/// </summary>
public static class CCTowerCraneSetup
{
    private const float RootScale = 6f;
    /// <summary>Высота крюковой подвески в метрах при масштабе 6 (модель временная — поправишь масштабом объекта «Модель крюка»).</summary>
    private const float HookHeight = 3f;

    [MenuItem("CatCooks/Техника/Башенный кран/Башенный кран: собрать из модели", priority = 40)]
    public static void Build()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[Башенный кран] выйди из Play Mode."); return; }
        var log = new StringBuilder("ТЕХНИКА → Башенный кран\n");
        GameObject model = PickModel(log);
        if (model == null) { Debug.LogError(log.Append("✖ Выдели модель башенного крана (FBX в Project или объект в сцене).").ToString()); return; }
        if (model.GetComponentInParent<CCTowerCrane>() != null) { Debug.Log(log.Append("✔ этот кран уже собран (CCTowerCrane на корне).").ToString(), model); return; }

        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Собрать башенный кран");
        try
        {
            GameObject root = Assemble(model, log);
            Undo.CollapseUndoOperations(group);
            FixSceneIds(root.scene, log);
            EditorSceneManager.MarkSceneDirty(root.scene);
            Selection.activeGameObject = root;
            log.AppendLine("\nГотово. Сохрани сцену. В игре: подойди к основанию башни — F.");
            Debug.Log(log.ToString(), root);
        }
        catch (Exception e)
        {
            Undo.RevertAllDownToGroup(group);
            Debug.LogError(log.Append("✖ ").Append(e.Message).ToString());
        }
    }

    /// <summary>
    /// v96c: FishNet раздаёт SceneId сетевым объектам сцены не чаще раза в 0.25 с — кран и крюк создаются в один миг,
    /// и крюку id не доставался: в игре он не спавнился, CraneHook падал (NullReference) на каждом шаге физики.
    /// </summary>
    [MenuItem("CatCooks/Техника/Башенный кран/Башенный кран: починить сетевые id", priority = 41)]
    public static void FixIdsMenu()
    {
        var log = new StringBuilder("ТЕХНИКА → сетевые id сцены\n");
        for (int i = 0; i < EditorSceneManager.sceneCount; i++)
        {
            var sc = EditorSceneManager.GetSceneAt(i);
            if (!sc.isLoaded) continue;
            FixSceneIds(sc, log);
            EditorSceneManager.MarkSceneDirty(sc);
        }
        Debug.Log(log.Append("Сохрани сцену.").ToString());
    }

    private static void FixSceneIds(UnityEngine.SceneManagement.Scene scene, StringBuilder log)
    {
        var m = typeof(NetworkObject).GetMethod("CreateSceneId", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public,
            null, new[] { typeof(UnityEngine.SceneManagement.Scene), typeof(bool), typeof(int).MakeByRefType() }, null);
        if (m == null) { log.AppendLine("  ⚠ не нашёл в FishNet раздачу SceneId — Tools → Fish-Networking → Utility → Reserialize NetworkObjects → Scenes"); return; }
        object[] args = { scene, false, 0 };
        m.Invoke(null, args);
        log.AppendLine($"  ✔ сетевые id сцены «{scene.name}»: новых {args[2]}");
    }

    // ───────────────────────── модель ─────────────────────────

    private static GameObject PickModel(StringBuilder log)
    {
        GameObject sel = Selection.activeGameObject;
        if (sel != null && !EditorUtility.IsPersistent(sel))
        {
            GameObject top = PrefabUtility.GetOutermostPrefabInstanceRoot(sel);
            if (top == null) top = sel;
            if (top.GetComponentInParent<CCTowerCrane>() != null) return top;
            log.AppendLine($"  модель из сцены: «{top.name}»");
            return top;
        }
        GameObject asset = sel;
        if (asset == null || !EditorUtility.IsPersistent(asset))
        {
            foreach (string g in AssetDatabase.FindAssets("кран башенный t:Model"))
            {
                asset = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(g));
                if (asset != null) break;
            }
        }
        if (asset == null) return null;
        log.AppendLine($"  модель из Project: {AssetDatabase.GetAssetPath(asset)}");
        var inst = (GameObject)PrefabUtility.InstantiatePrefab(asset);
        Undo.RegisterCreatedObjectUndo(inst, "Модель крана");
        inst.transform.position = GroundUnderView();
        return inst;
    }

    private static Vector3 GroundUnderView()
    {
        SceneView sv = SceneView.lastActiveSceneView;
        Vector3 p = sv != null ? sv.pivot : Vector3.zero;
        if (Physics.Raycast(p + Vector3.up * 500f, Vector3.down, out RaycastHit h, 2000f, ~0, QueryTriggerInteraction.Ignore)) p = h.point;
        return p;
    }

    // ───────────────────────── сборка ─────────────────────────

    private static GameObject Assemble(GameObject model, StringBuilder log)
    {
        if (PrefabUtility.IsPartOfPrefabInstance(model))
            PrefabUtility.UnpackPrefabInstance(model, PrefabUnpackMode.Completely, InteractionMode.UserAction);

        var root = new GameObject("Башенный кран");
        Undo.RegisterCreatedObjectUndo(root, "Башенный кран");
        if (root.scene != model.scene) UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, model.scene);
        Vector3 fwd = Vector3.ProjectOnPlane(model.transform.forward, Vector3.up);
        root.transform.SetPositionAndRotation(model.transform.position, fwd.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(fwd) : Quaternion.identity);
        root.transform.localScale = Vector3.one * RootScale;
        int layer = LayerMask.NameToLayer("Interactable");
        if (layer >= 0) root.layer = layer;

        Undo.SetTransformParent(model.transform, root.transform, "Модель в кран");
        Undo.RecordObject(model.transform, "Модель");
        model.transform.localPosition = Vector3.zero;
        model.transform.localRotation = Quaternion.identity;
        model.transform.localScale = Vector3.one;
        model.name = "Модель (временная)";
        Physics.SyncTransforms();

        // ── части по именам ──
        var parts = new List<Transform>();
        foreach (Transform t in model.transform) parts.Add(t);
        Transform ring = Find(parts, "static part of rotation") ?? Find(parts, "rotating part of rotation");
        if (ring == null) throw new InvalidOperationException("в модели нет «static part of rotation» — не понять, где поворотный круг");
        Bounds ringB = BoundsOf(ring);
        float ringTop = Find(parts, "static part of rotation") != null ? ringB.max.y : ringB.min.y;
        Vector3 axis = new Vector3(ringB.center.x, ringTop, ringB.center.z);

        var trolleyParts = new List<Transform>();
        var slewParts = new List<Transform>();
        foreach (Transform t in parts)
        {
            string n = t.name.ToLowerInvariant();
            if (n.Contains("sliding platform") || n.Contains("moving roller") || n.Contains("main roller")) { trolleyParts.Add(t); continue; }
            if (n.Contains("static part of rotation")) continue;
            if (n.Contains("rotating part of rotation")) { slewParts.Add(t); continue; }
            if (!HasMesh(t)) continue;
            if (BoundsOf(t).center.y > ringTop) slewParts.Add(t);
        }
        if (trolleyParts.Count == 0) throw new InvalidOperationException("в модели нет каретки («sliding platform»)");
        log.AppendLine($"  поворотная часть: {slewParts.Count} деталей, каретка: {trolleyParts.Count}, неподвижно: {parts.Count - slewParts.Count - trolleyParts.Count}");

        Transform slew = Node(root.transform, "Поворотная часть", axis, root.transform.rotation);
        foreach (Transform t in slewParts) Undo.SetTransformParent(t, slew, "Поворотная часть");
        Bounds trolleyB = BoundsOf(trolleyParts);
        Transform trolley = Node(slew, "Каретка", trolleyB.center, slew.rotation);
        foreach (Transform t in trolleyParts) Undo.SetTransformParent(t, trolley, "Каретка");

        // ── стрела: направление и ход каретки ──
        Vector3 d = Vector3.ProjectOnPlane(trolleyB.center - axis, Vector3.up);
        if (d.sqrMagnitude < 0.01f) throw new InvalidOperationException("каретка стоит на оси башни — не понять, куда стрела");
        d.Normalize();
        float t0 = Vector3.Dot(trolleyB.center - axis, d);
        float trolleyHalf = HalfAlong(trolleyB, d);
        Transform jib = Find(slewParts, "crane boom forward");
        float tipAlong = jib != null ? MaxAlong(BoundsOf(jib), axis, d) : t0 * 2.5f;
        float towerHalf = HalfAlong(ringB, d);
        var range = new Vector2(Mathf.Max(towerHalf + trolleyHalf + 1f, 2f), Mathf.Max(t0 + 1f, tipAlong - trolleyHalf - 0.5f));
        log.AppendLine($"  стрела: каретка на {t0:0.#} м от оси, ход {range.x:0.#}…{range.y:0.#} м");

        // ── блок троса: низ главных роликов ──
        var sheaves = trolleyParts.FindAll(x => x.name.ToLowerInvariant().Contains("main roller"));
        Bounds sb = sheaves.Count > 0 ? BoundsOf(sheaves) : trolleyB;
        Transform ropeTop = Node(trolley, "Блок троса", new Vector3(sb.center.x, sb.min.y, sb.center.z), trolley.rotation);

        // ── земля под краном ──
        float groundY = Ground(axis + Vector3.up * 2f, root.transform, root.transform.position.y);
        float ropeMax = Mathf.Max(5f, ropeTop.position.y - groundY - HookHeight * 0.3f);
        float ropeStart = Mathf.Max(3f, ropeMax * 0.5f);
        log.AppendLine($"  высота блока над землёй {ropeTop.position.y - groundY:0} м → трос до {ropeMax:0} м");

        // ── кабина: сиденье, камера ──
        Transform seat1 = Find(slewParts, "seat1") ?? Find(slewParts, "seat2");
        Transform cabin = Find(slewParts, "cabin");
        Bounds cabB = cabin != null ? BoundsOf(cabin) : new Bounds(axis + Vector3.up * 3f, Vector3.one * 3f);
        Bounds seatB = seat1 != null ? BoundsOf(seat1) : cabB;
        Quaternion faceJib = Quaternion.LookRotation(d, Vector3.up);
        Transform seat = Node(slew, "Сиденье оператора", seatB.center + Vector3.up * seatB.extents.y * 0.6f, faceJib);
        Vector3 eye = new Vector3(cabB.center.x, cabB.center.y + cabB.extents.y * 0.25f, cabB.center.z) + d * HalfAlong(cabB, d) * 0.55f;
        Transform camT = Node(slew, "Камера кабины", eye, faceJib * Quaternion.Euler(28f, 0f, 0f));
        var cam = Undo.AddComponent<Camera>(camT.gameObject);
        cam.nearClipPlane = 0.1f; cam.farClipPlane = 3000f; cam.fieldOfView = 65f;
        camT.gameObject.SetActive(false);                                    // включает кабина при посадке

        // ── основание: круг входа и выход ──
        Transform foundation = Find(parts, "foundation");
        Bounds fb = foundation != null ? BoundsOf(foundation) : ringB;
        float baseR = Mathf.Max(fb.extents.x, fb.extents.z);
        Transform baseCenter = Node(root.transform, "Основание (вход F)", new Vector3(axis.x, groundY, axis.z), root.transform.rotation);
        Vector3 side = Vector3.Cross(Vector3.up, d).normalized;
        Vector3 exitXZ = new Vector3(axis.x, 0f, axis.z) + side * (baseR + 3f);
        float exitY = Ground(new Vector3(exitXZ.x, groundY + 30f, exitXZ.z), root.transform, groundY);
        Transform exit = Node(root.transform, "Выход (у основания)", new Vector3(exitXZ.x, exitY + 1.1f, exitXZ.z), root.transform.rotation);

        // ── коллайдеры ──
        int cols = 0;
        foreach (MeshFilter mf in model.GetComponentsInChildren<MeshFilter>(true)) cols += AddCollider(mf);
        foreach (MeshFilter mf in slew.GetComponentsInChildren<MeshFilter>(true)) cols += AddCollider(mf);
        Kinematic(slew.gameObject); Kinematic(trolley.gameObject);
        log.AppendLine($"  коллайдеров по мешам: {cols}");

        // ── сеть и кран ──
        Undo.AddComponent<NetworkObject>(root);
        var crane = Undo.AddComponent<CCTowerCrane>(root);

        // ── крюк и трос ──
        CraneHook hook = BuildHook(root, ropeTop, ropeStart, d, log);
        CraneCableVisual cable = BuildCable(root, ropeTop, hook);

        float trolleyLen = range.y - range.x;
        var so = new SerializedObject(crane);
        so.FindProperty("_seatPoint").objectReferenceValue = seat;
        so.FindProperty("_exitPoint").objectReferenceValue = exit;
        so.FindProperty("_vehicleCamera").objectReferenceValue = camT.gameObject;
        so.FindProperty("_slew").objectReferenceValue = slew;
        so.FindProperty("_trolley").objectReferenceValue = trolley;
        so.FindProperty("_ropeTop").objectReferenceValue = ropeTop;
        so.FindProperty("_baseCenter").objectReferenceValue = baseCenter;
        so.FindProperty("_hook").objectReferenceValue = hook;
        so.FindProperty("_cable").objectReferenceValue = cable;
        so.FindProperty("_trolleyStart").floatValue = t0;
        so.FindProperty("_trolleyRange").vector2Value = range;
        so.FindProperty("_jibLocalDir").vector3Value = slew.InverseTransformDirection(d).normalized;
        so.FindProperty("_ropeStart").floatValue = ropeStart;
        so.FindProperty("_ropeRange").vector2Value = new Vector2(HookHeight * 0.6f, ropeMax);
        so.FindProperty("_slewSpeed").floatValue = 10f;
        so.FindProperty("_trolleySpeed").floatValue = Mathf.Clamp(trolleyLen / 22f, 2f, 15f);
        so.FindProperty("_hookSpeed").floatValue = Mathf.Clamp(ropeMax / 30f, 2f, 12f);
        so.FindProperty("_enterRadius").floatValue = baseR + 5f;
        so.FindProperty("_enterHeight").floatValue = 6f;
        so.FindProperty("_hookCamDistance").floatValue = HookHeight * 6f;
        so.FindProperty("_hookCamDistanceRange").vector2Value = new Vector2(HookHeight * 1.5f, Mathf.Max(HookHeight * 10f, ropeMax));
        so.ApplyModifiedPropertiesWithoutUndo();

        log.AppendLine($"  скорости: поворот 10°/с, каретка {Mathf.Clamp(trolleyLen / 22f, 2f, 15f):0.#} м/с, крюк {Mathf.Clamp(ropeMax / 30f, 2f, 12f):0.#} м/с (Shift ×2.5)");
        log.AppendLine($"  круг входа у основания: радиус {baseR + 5f:0.#} м; выход — «{exit.name}»");
        return root;
    }

    // ───────────────────────── крюк ─────────────────────────

    private static CraneHook BuildHook(GameObject crane, Transform ropeTop, float rope, Vector3 jibDir, StringBuilder log)
    {
        var go = new GameObject("Крюк башенного крана");
        Undo.RegisterCreatedObjectUndo(go, "Крюк");
        if (go.scene != crane.scene) UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, crane.scene);
        go.transform.SetPositionAndRotation(ropeTop.position + Vector3.down * rope, Quaternion.LookRotation(jibDir, Vector3.up));

        // модель крюка: «крюк башенного крана.fbx» (временная), масштаб — под HookHeight, верх модели — точка троса
        GameObject asset = null;
        foreach (string g in AssetDatabase.FindAssets("крюк башенного t:Model"))
        {
            asset = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(g));
            if (asset != null) break;
        }
        GameObject look;
        if (asset != null)
        {
            look = (GameObject)PrefabUtility.InstantiatePrefab(asset);
            Undo.RegisterCreatedObjectUndo(look, "Модель крюка");
            PrefabUtility.UnpackPrefabInstance(look, PrefabUnpackMode.Completely, InteractionMode.UserAction);
            log.AppendLine($"  крюк: модель {AssetDatabase.GetAssetPath(asset)}");
        }
        else
        {
            look = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            UnityEngine.Object.DestroyImmediate(look.GetComponent<Collider>());
            Undo.RegisterCreatedObjectUndo(look, "Модель крюка");
            log.AppendLine("  ⚠ модели «крюк башенного крана» нет — временная капсула");
        }
        look.name = "Модель крюка";
        Undo.SetTransformParent(look.transform, go.transform, "Модель крюка");
        look.transform.localRotation = Quaternion.identity;
        look.transform.localPosition = Vector3.zero;
        look.transform.localScale = Vector3.one;
        foreach (Collider c in look.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.DestroyImmediate(c);
        Bounds lb = BoundsOf(look.transform);
        float s = HookHeight / Mathf.Max(0.01f, lb.size.y);
        look.transform.localScale = Vector3.one * s;
        lb = BoundsOf(look.transform);
        look.transform.position += go.transform.position - new Vector3(lb.center.x, lb.max.y, lb.center.z);   // верх модели — в точку троса
        lb = BoundsOf(look.transform);

        var body = Undo.AddComponent<Rigidbody>(go);
        body.mass = 300f;
        body.useGravity = true;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        var shape = Undo.AddComponent<CapsuleCollider>(go);
        shape.direction = 1;
        shape.center = go.transform.InverseTransformPoint(lb.center);
        shape.height = lb.size.y;
        shape.radius = Mathf.Max(0.15f, Mathf.Min(lb.extents.x, lb.extents.z) * 0.8f);
        Undo.AddComponent<NetworkObject>(go);
        var nt = Undo.AddComponent<NetworkTransform>(go);
        var ns = new SerializedObject(nt);
        ns.FindProperty("_clientAuthoritative").boolValue = false;
        ns.FindProperty("_synchronizePosition").boolValue = true;
        ns.FindProperty("_synchronizeRotation").boolValue = true;
        ns.FindProperty("_sendToOwner").boolValue = true;
        var conf = ns.FindProperty("_componentConfiguration");
        conf.enumValueIndex = Array.IndexOf(conf.enumNames, "Disabled");
        ns.ApplyModifiedPropertiesWithoutUndo();
        var joint = Undo.AddComponent<ConfigurableJoint>(go);
        joint.xMotion = joint.yMotion = joint.zMotion = ConfigurableJointMotion.Free;
        var hook = Undo.AddComponent<CraneHook>(go);
        Transform mouth = Node(go.transform, "Зев крюка", new Vector3(lb.center.x, lb.min.y + lb.size.y * 0.15f, lb.center.z), go.transform.rotation);
        Transform grip = Node(go.transform, "Хват за корпус", lb.center, go.transform.rotation);
        var hs = new SerializedObject(hook);
        hs.FindProperty("_ropeAnchor").objectReferenceValue = go.transform;
        hs.FindProperty("_latchPoint").objectReferenceValue = mouth;
        hs.FindProperty("_maxLoadMass").floatValue = 20000f;
        hs.FindProperty("_maxCaptureSpeed").floatValue = 4f;
        hs.FindProperty("_riderReach").floatValue = Mathf.Max(2f, HookHeight * 0.8f);
        hs.FindProperty("_autoAttach").boolValue = false;
        hs.FindProperty("_linearDamping").floatValue = 0.12f;
        hs.FindProperty("_angularDamping").floatValue = 1.2f;
        hs.ApplyModifiedPropertiesWithoutUndo();
        var guide = Undo.AddComponent<CCMobileHookGuide>(go);
        guide.hook = hook; guide.grip = grip; guide.rigSource = crane.GetComponent<CCTowerCrane>();
        EditorUtility.SetDirty(guide);
        log.AppendLine($"  крюк: {HookHeight:0.#} м, 300 кг, груз до 20 т; трос {rope:0} м");
        return hook;
    }

    private static CraneCableVisual BuildCable(GameObject crane, Transform top, CraneHook hook)
    {
        var go = new GameObject("Трос башенного крана");
        Undo.RegisterCreatedObjectUndo(go, "Трос");
        if (go.scene != crane.scene) UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, crane.scene);
        go.transform.position = top.position;
        Undo.AddComponent<MeshFilter>(go);
        Undo.AddComponent<MeshRenderer>(go);
        var cable = Undo.AddComponent<CraneCableVisual>(go);
        var cs = new SerializedObject(cable);
        cs.FindProperty("_top").objectReferenceValue = top;
        cs.FindProperty("_hook").objectReferenceValue = hook;
        cs.FindProperty("_radius").floatValue = 0.06f * RootScale / 6f + 0.02f;
        cs.FindProperty("_twistPitch").floatValue = 0.9f;
        cs.ApplyModifiedPropertiesWithoutUndo();
        return cable;
    }

    // ───────────────────────── мелочи ─────────────────────────

    private static Transform Find(List<Transform> list, string word)
    {
        foreach (Transform t in list) if (t != null && t.name.ToLowerInvariant().Contains(word)) return t;
        return null;
    }

    private static bool HasMesh(Transform t) => t.GetComponentInChildren<Renderer>(true) != null;

    private static Bounds BoundsOf(Transform t)
    {
        bool has = false; Bounds b = new Bounds(t.position, Vector3.zero);
        foreach (Renderer r in t.GetComponentsInChildren<Renderer>(true))
        {
            if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
            if (!has) { b = r.bounds; has = true; } else b.Encapsulate(r.bounds);
        }
        return b;
    }

    private static Bounds BoundsOf(List<Transform> list)
    {
        bool has = false; Bounds b = default;
        foreach (Transform t in list)
        {
            Bounds x = BoundsOf(t);
            if (!has) { b = x; has = true; } else b.Encapsulate(x);
        }
        return b;
    }

    private static float HalfAlong(Bounds b, Vector3 d) => Mathf.Abs(d.x) * b.extents.x + Mathf.Abs(d.y) * b.extents.y + Mathf.Abs(d.z) * b.extents.z;

    private static float MaxAlong(Bounds b, Vector3 origin, Vector3 d) => Vector3.Dot(b.center - origin, d) + HalfAlong(b, d);

    private static Transform Node(Transform parent, string name, Vector3 world, Quaternion rot)
    {
        var go = new GameObject(name);
        Undo.RegisterCreatedObjectUndo(go, name);
        if (go.scene != parent.gameObject.scene) UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, parent.gameObject.scene);
        go.layer = parent.gameObject.layer;
        Undo.SetTransformParent(go.transform, parent, name);
        go.transform.localScale = Vector3.one;
        go.transform.SetPositionAndRotation(world, rot);
        return go.transform;
    }

    private static float Ground(Vector3 from, Transform ignore, float fallback)
    {
        Physics.SyncTransforms();
        RaycastHit[] hits = Physics.RaycastAll(from + Vector3.up * 5f, Vector3.down, 3000f, ~0, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue, y = fallback;
        foreach (RaycastHit h in hits)
        {
            if (h.collider.transform.IsChildOf(ignore) || h.distance >= best) continue;
            best = h.distance; y = h.point.y;
        }
        return y;
    }

    private static int AddCollider(MeshFilter mf)
    {
        if (mf == null || mf.sharedMesh == null || mf.GetComponent<Collider>() != null) return 0;
        string n = mf.name.ToLowerInvariant();
        if (n.Contains("cable")) return 0;                                  // тросы стрелы — тонкие, без столкновений
        var mc = Undo.AddComponent<MeshCollider>(mf.gameObject);
        mc.sharedMesh = mf.sharedMesh;
        mc.convex = false;
        return 1;
    }

    private static void Kinematic(GameObject go)
    {
        // v96b: не «??» — у Unity «пустой» компонент не равен C#-null, и ?? его не заменяет
        Rigidbody rb = go.GetComponent<Rigidbody>();
        if (rb == null) rb = Undo.AddComponent<Rigidbody>(go);
        rb.isKinematic = true;
        rb.useGravity = false;
        rb.interpolation = RigidbodyInterpolation.None;
    }
}
#endif
