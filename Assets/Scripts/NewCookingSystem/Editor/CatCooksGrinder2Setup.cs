#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using CatCooks.Food.Tools;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace CatCooks.Food
{
    /// <summary>
    /// v29.1: CatCooks → Измельчитель 2.
    ///   1. Станция: НОВЫЙ измельчитель (своя модель из деталей) + бочка-корыто сзади.
    ///      Пульт спереди: ВКЛ (зелёная), ВЫКЛ (красная) и 4 кнопки режимов — ПЮРЕ, КУСОЧКИ, КУБИКИ, ТЁРТОЕ (подписаны).
    ///      Сверху воронка, сзади жёлоб — смолотое падает прямо в бочку-корыто за станком.
    ///   2. Только бочка-корыто: половина бочки, разрезанной вдоль, со стенками чуть выше половины, на ножках с ложементами.
    /// Обе — свои меши (сохраняются в Assets/CatCooks/Food/Grinder2), размер — от старого станка (×1.25).
    /// </summary>
    public static class CatCooksGrinder2Setup
    {
        const string Root = "CatCooks/Измельчитель 2/";
        const string DefDir = "Assets/CatCooks/Food/Cookware";
        const string Dir = "Assets/CatCooks/Food/Grinder2";

        // ───────────────────────── 1. СТАНЦИЯ ─────────────────────────

        [MenuItem("CatCooks/Кухня/Оборудование/Измельчитель/1. Станция: новый измельчитель + бочка-корыто сзади", priority = 1)]
        public static void BuildStation()
        {
            if (EditorApplication.isPlaying) { Dialog("Выйди из Play Mode."); return; }
            var log = new StringBuilder("ИЗМЕЛЬЧИТЕЛЬ 2 — СТАНЦИЯ\n");
            EnsureDir();

            // прошлые попытки — убрать
            foreach (string n in new[] { "Shredder2" })
                foreach (Transform t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (t != null && t.parent == null && t.name == n) { Undo.DestroyObjectImmediate(t.gameObject); log.AppendLine($"  убрал прошлый «{n}»"); }

            ShredderStation old = null;
            foreach (ShredderStation s in Object.FindObjectsByType<ShredderStation>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (s != null && s.name != "Shredder2") { old = s; break; }

            float U = 2f;
            Vector3 pos; Quaternion rot;
            if (old != null)
            {
                bool was = old.gameObject.activeSelf;
                if (!was) old.gameObject.SetActive(true);
                Physics.SyncTransforms();
                float oldH = WorldBounds(old.gameObject).size.y;
                if (!was) old.gameObject.SetActive(false);
                if (oldH > 0.05f) U = 1.25f * oldH / 3f;
                pos = old.transform.position; rot = Quaternion.Euler(0f, old.transform.eulerAngles.y, 0f);
                log.AppendLine($"  старый станок «{old.name}» {oldH:0.00} м → новый ×1.25 ({3f * U:0.00} м), на его месте");
            }
            else
            {
                pos = PlacePoint(); rot = Quaternion.identity;
                log.AppendLine($"  старого станка нет — размер {3f * U:0.0} м, у камеры сцены");
            }

            GameObject sh = BuildShredder(pos, rot, U, old, log);
            Transform outlet = sh.transform.Find("Outlet");
            // бочка-корыто сзади: длинной стороной поперёк, выход над серединой
            Vector3 tz = sh.transform.TransformPoint(new Vector3(0f, 0f, 1.62f * U));
            tz.y = pos.y;
            GameObject tr = FindRoot("BarrelTrough");
            if (tr == null) tr = BuildTrough(tz, rot, U, log);
            else log.AppendLine("  бочка-корыто уже есть — оставил её (с твоим размером)");

            if (old != null && old.gameObject.activeSelf)
            {
                Undo.RecordObject(old.gameObject, "Выключить старый измельчитель");
                old.gameObject.name += " (СТАРЫЙ — выключен)";
                old.gameObject.SetActive(false);
                log.AppendLine($"  старый станок выключен (не удалён)");
            }
            Upgrade(sh, tr, log);
            Selection.activeGameObject = sh;
            EditorSceneManager.MarkSceneDirty(sh.scene);
            log.AppendLine("\nГотово. Сохрани сцену (Ctrl+S).\nВ игре (F по кнопке): ВКЛ / ВЫКЛ, режимы ПЮРЕ · КУСОЧКИ · КУБИКИ · ТЁРТОЕ. " +
                           "Кидай продукт в воронку сверху — смолотое по жёлобу сзади падает в бочку.");
            Debug.Log(log.ToString(), sh);
            Dialog("Станция собрана. Подробно — в консоли. Сохрани сцену.");
        }

        [MenuItem("CatCooks/Кухня/Оборудование/Измельчитель/2. Только бочка-корыто (у камеры сцены)", priority = 2)]
        public static void BuildTroughOnly()
        {
            if (EditorApplication.isPlaying) { Dialog("Выйди из Play Mode."); return; }
            var log = new StringBuilder("БОЧКА-КОРЫТО\n");
            EnsureDir();
            float U = 2f;
            ShredderStation s = Object.FindFirstObjectByType<ShredderStation>();
            if (s != null && s.name == "Shredder2") { var g = s.transform.Find("Model/Body"); if (g != null) U = g.lossyScale.y / 0.9f; }
            GameObject tr = BuildTrough(PlacePoint(), Quaternion.identity, U, log);
            UpgradeTrough(tr, log);
            Selection.activeGameObject = tr;
            EditorSceneManager.MarkSceneDirty(tr.scene);
            Debug.Log(log.ToString(), tr);
        }

        // ───────────────────────── 3. ФИЗИКА + ТОЧКА ДЛЯ ТАРЫ ─────────────────────────

        [MenuItem("CatCooks/Кухня/Оборудование/Измельчитель/3. Сделать физичными + точка для тары (обновить, не пересобирая)", priority = 3)]
        public static void UpgradeMenu()
        {
            if (EditorApplication.isPlaying) { Dialog("Выйди из Play Mode."); return; }
            var log = new StringBuilder("ИЗМЕЛЬЧИТЕЛЬ 2 — ФИЗИКА И ТОЧКА ДЛЯ ТАРЫ\n");
            GameObject sh = FindRoot("Shredder2"), tr = FindRoot("BarrelTrough");
            if (sh == null && tr == null) { Dialog("В сцене нет Shredder2 и BarrelTrough — сначала меню 1."); return; }
            Upgrade(sh, tr, log);
            Debug.Log(log.ToString(), sh != null ? sh : tr);
            Dialog("Готово. Подробно — в консоли. Сохрани сцену.");
        }

        private static GameObject FindRoot(string name)
        {
            foreach (Transform t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (t != null && t.parent == null && t.name == name) return t.gameObject;
            return null;
        }

        /// <summary>Станок и бочка — физичные (падают, толкаются, кран/вилы), у станка точка для тары: бочка встаёт сама, фарш — прямо в неё.</summary>
        private static void Upgrade(GameObject sh, GameObject tr, StringBuilder log)
        {
            if (tr != null) { Undo.RegisterFullObjectHierarchyUndo(tr, "Бочка физичная"); UpgradeTrough(tr, log); }
            if (sh != null) { Undo.RegisterFullObjectHierarchyUndo(sh, "Станок физичный"); UpgradeShredder(sh, tr, log); }
            if (sh != null) EditorSceneManager.MarkSceneDirty(sh.scene); else if (tr != null) EditorSceneManager.MarkSceneDirty(tr.scene);
        }

        private static void UpgradeTrough(GameObject root, StringBuilder log)
        {
            Transform body = root.transform.Find("Trough");
            MeshFilter mf = body != null ? body.GetComponent<MeshFilter>() : null;
            if (mf == null || mf.sharedMesh == null) { log.AppendLine("  ⚠ у BarrelTrough нет меша «Trough»"); return; }

            // 1) тара — на КОРЕНЬ (точка стыковки двигает тело тары; тело — корень)
            foreach (string n in new[] { "AutoColliders", "Receive", "Mouth", "HeapAnchor", "LiquidAnchor" })
            { Transform c = body.Find(n); if (c != null) Object.DestroyImmediate(c.gameObject); }
            CookwareDef def = null;
            for (int pass = 0; pass < 3; pass++)
                foreach (Component c in body.GetComponents<Component>())
                {
                    if (c == null || c is Transform || c is MeshFilter || c is MeshRenderer) continue;
                    if (c is Cookware cw0 && cw0.Def != null) def = cw0.Def;
                    try { Object.DestroyImmediate(c); } catch { }
                }
            if (def == null) def = EnsureDef("Cookware_BarrelTrough", "Бочка-корыто", 400, log);
            body.gameObject.layer = 0;

            // 2) выпуклые коллайдеры по форме корыта (невыпуклый меш у падающего тела нельзя)
            Bounds mb = mf.sharedMesh.bounds;
            float halfL = mb.extents.x, Rt = mb.extents.z, R = Rt / (1f + TT / TR), t = Rt - R, ext = mb.max.y;
            Transform cols = body.Find("ShellColliders");
            if (cols != null) Object.DestroyImmediate(cols.gameObject);
            cols = new GameObject("ShellColliders").transform;
            cols.SetParent(body, false);
            float th = Mathf.Max(t * 2f, R * 0.12f);
            const int seg = 10;
            for (int i = 0; i < seg; i++)
            {
                float a = Mathf.PI + Mathf.PI * (i + 0.5f) / seg;
                Vector3 dir = new Vector3(0f, Mathf.Sin(a), Mathf.Cos(a));
                var g = new GameObject("Bottom" + i);
                g.transform.SetParent(cols, false);
                g.transform.localPosition = dir * (Rt + th * 0.5f - t);
                g.transform.localRotation = Quaternion.LookRotation(Vector3.right, -dir);
                var bc = g.AddComponent<BoxCollider>();
                bc.size = new Vector3(Rt * Mathf.PI / seg * 1.08f + th * 0.3f, th, halfL * 2f);
            }
            for (int s = -1; s <= 1; s += 2)
            {
                var w = new GameObject(s < 0 ? "WallL" : "WallR").AddComponent<BoxCollider>();
                w.transform.SetParent(cols, false);
                w.transform.localPosition = new Vector3(0f, ext * 0.5f, s * (Rt + th * 0.5f - t));
                w.size = new Vector3(halfL * 2f, ext + th * 0.5f, th);
                for (int k = 0; k < 5; k++)
                {
                    float y0 = k == 0 ? 0f : -R * k / 4f, y1 = k == 0 ? ext : -R * (k - 1) / 4f;
                    float ym = Mathf.Min(Mathf.Abs(y0), Mathf.Abs(y1));
                    float wz = 2f * Mathf.Sqrt(Mathf.Max(0f, Rt * Rt - ym * ym));
                    var e = new GameObject($"End{(s < 0 ? "A" : "B")}{k}").AddComponent<BoxCollider>();
                    e.transform.SetParent(cols, false);
                    e.transform.localPosition = new Vector3(s * (halfL - th * 0.5f), (y0 + y1) * 0.5f, 0f);
                    e.size = new Vector3(th, Mathf.Abs(y1 - y0), wz);
                }
            }
            foreach (MeshCollider old in root.GetComponentsInChildren<MeshCollider>(true))
                if (!old.convex) { Object.DestroyImmediate(old); }
            log.AppendLine("  бочка: коллайдеры — выпуклые плиты по форме (дно, борта, торцы)");

            // 3) тело — падает
            Rigidbody rb = Need<Rigidbody>(root.gameObject);
            rb.isKinematic = false; rb.useGravity = true;
            float vol = halfL * 2f * Rt * 2f * (Rt + ext) * Mathf.Pow(root.transform.lossyScale.x, 3f);
            rb.mass = Mathf.Clamp(vol * 120f, 600f, 6000f);
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            // v29.4: не катается — стоит ровно (не кренится и не крутится), тяжёлая, шершавая
            rb.constraints = RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;
            rb.linearDamping = 1.5f; rb.angularDamping = 8f;
            Grip(root);
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rb.centerOfMass = root.transform.InverseTransformPoint(body.position + Vector3.down * R * 0.6f * root.transform.lossyScale.y);
            AddByName(root, "NetworkTransform", log);

            // 4) тара на корне + полость по мешу
            var cw = Need<Cookware>(root.gameObject);
            var cso = new SerializedObject(cw);
            cso.FindProperty("Def").objectReferenceValue = def;
            cso.ApplyModifiedPropertiesWithoutUndo();
            Need<CookwareKeepWhole>(root.gameObject);                             // v29.5: мясо лежит куском, мелется мульчером
            var cav = Need<CookwareCavity>(root.gameObject);
            var vso = new SerializedObject(cav);
            SerializedProperty br = vso.FindProperty("_bodyRenderers");
            br.arraySize = 1; br.GetArrayElementAtIndex(0).objectReferenceValue = body.GetComponent<MeshRenderer>();
            vso.FindProperty("_shape").enumValueIndex = 0;
            vso.FindProperty("_up").enumValueIndex = 1;
            vso.FindProperty("_makeColliders").boolValue = false;
            vso.ApplyModifiedPropertiesWithoutUndo();
            cav.EditorScan();
            cav.EditorBuild();
            log.AppendLine($"  бочка: физичная ({rb.mass:0} кг, стоит ровно — не катается и не кренится), тара «{def.Title}» на корне — точка стыковки её подхватит");
        }

        private static void UpgradeShredder(GameObject root, GameObject trough, StringBuilder log)
        {
            Transform model = root.transform.Find("Model"), body = model != null ? model.Find("Body") : null;
            ShredderStation st = root.GetComponent<ShredderStation>();
            if (model == null || body == null || st == null) { log.AppendLine("  ⚠ Shredder2 собран не меню 1 — пропускаю"); return; }
            float U = body.lossyScale.y / 0.9f;

            // 1) воронка: невыпуклый меш → кольцо плит (у падающего тела нельзя невыпуклые)
            Transform funnel = model.Find("Funnel");
            if (funnel != null)
            {
                MeshCollider fmc = funnel.GetComponent<MeshCollider>();
                MeshFilter fmf = funnel.GetComponent<MeshFilter>();
                Mesh fm = fmf != null ? fmf.sharedMesh : null;
                if (fmc != null) Object.DestroyImmediate(fmc);
                Transform ring = funnel.Find("FunnelColliders");
                if (ring != null) Object.DestroyImmediate(ring.gameObject);
                if (fm != null)
                {
                    float h = fm.bounds.size.y, r0 = float.MaxValue, r1 = 0f;
                    foreach (Vector3 v in fm.vertices)
                    {
                        float r = new Vector2(v.x, v.z).magnitude;
                        if (v.y < h * 0.02f) r0 = Mathf.Min(r0, r);
                        if (v.y > h * 0.98f) r1 = Mathf.Max(r1, r);
                    }
                    ring = new GameObject("FunnelColliders").transform;
                    ring.SetParent(funnel, false);
                    const int n = 14;
                    float rm = (r0 + r1) * 0.5f, slant = Mathf.Sqrt(h * h + (r1 - r0) * (r1 - r0));
                    for (int i = 0; i < n; i++)
                    {
                        float a = i * Mathf.PI * 2f / n;
                        Vector3 d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                        Vector3 up = (d * (r1 - r0) + Vector3.up * h).normalized;
                        Vector3 outN = (d * h - Vector3.up * (r1 - r0)).normalized;
                        var g = new GameObject("Wall" + i).AddComponent<BoxCollider>();
                        g.transform.SetParent(ring, false);
                        g.transform.localPosition = d * rm + Vector3.up * h * 0.5f + outN * 0.03f * U;
                        g.transform.localRotation = Quaternion.LookRotation(outN, up);
                        g.size = new Vector3(2f * Mathf.PI * Mathf.Max(r0, r1) / n * 1.05f, slant, 0.06f * U);
                    }
                }
            }
            foreach (MeshCollider mc in root.GetComponentsInChildren<MeshCollider>(true)) if (!mc.convex) mc.convex = true;

            // 2) точка для тары сзади: под жёлоб, по ширине бочки (бочка шире — точка дальше)
            float halfW = 0.85f * U, rim = TroughRim(U);
            if (trough != null)
            {
                Transform tb = trough.transform.Find("Trough");
                Mesh tm = tb != null ? (tb.GetComponent<MeshFilter>() != null ? tb.GetComponent<MeshFilter>().sharedMesh : null) : null;
                if (tm != null)
                {
                    halfW = tm.bounds.extents.z * Mathf.Abs(tb.lossyScale.z);
                    rim = (tb.position.y - trough.transform.position.y) + tm.bounds.max.y * Mathf.Abs(tb.lossyScale.y);
                }
            }
            Transform dockT = root.transform.Find("Dock");
            if (dockT == null) { dockT = new GameObject("Dock").transform; dockT.SetParent(root.transform, false); }
            dockT.localPosition = new Vector3(0f, 0f, 0.64f * U + halfW + 0.08f * U);
            dockT.localRotation = Quaternion.identity;                               // бочка — длинной стороной поперёк станка (её X = X станка)
            var dock = Need<CookwareDock>(dockT.gameObject);
            var dso = new SerializedObject(dock);
            dso.FindProperty("_radius").floatValue = Mathf.Max(0.6f * U, halfW * 0.9f);
            dso.FindProperty("_magnetRadius").floatValue = Mathf.Max(1.0f * U, halfW * 1.6f);
            dso.FindProperty("_heightAbove").floatValue = 1.5f * U;
            dso.FindProperty("_heightBelow").floatValue = 0.6f * U;
            dso.FindProperty("_instantSnap").boolValue = true;
            dso.FindProperty("_noseForward").boolValue = true;
            dso.FindProperty("_noseBack").boolValue = true;
            dso.FindProperty("_noseRight").boolValue = false;                      // боком — упрётся в станок
            dso.FindProperty("_noseLeft").boolValue = false;
            dso.ApplyModifiedPropertiesWithoutUndo();

            // 3) станок выше края бочки: жёлоб должен быть над краем
            Transform outlet = root.transform.Find("Outlet");
            if (outlet != null)
            {
                float outY = outlet.position.y - root.transform.position.y;
                float need = rim + 0.18f * U - outY;
                if (need > 0.01f)
                {
                    foreach (Transform c in new[] { model, root.transform.Find("Hopper"), outlet }) if (c != null) c.position += Vector3.up * need;
                    foreach (Transform leg in model)
                    {
                        if (leg.name.StartsWith("Leg"))
                        {
                            Vector3 s = leg.localScale; s.y += need; leg.localScale = s;
                            leg.position += Vector3.down * need * 0.5f;
                        }
                        else if (leg.name.StartsWith("Frame")) leg.position += Vector3.down * need;
                    }
                    log.AppendLine($"  станок поднят на {need:0.00} м (длиннее ноги): жёлоб над краем бочки");
                }
            }
            var sso = new SerializedObject(st);
            sso.FindProperty("_dock").objectReferenceValue = dock;
            sso.ApplyModifiedPropertiesWithoutUndo();

            // 4) тело — падает
            Rigidbody rb = Need<Rigidbody>(root.gameObject);
            rb.isKinematic = false; rb.useGravity = true;
            rb.mass = 8000f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.centerOfMass = new Vector3(0f, 1.2f * U, 0f);
            // v29.4: МОНОЛИТ — падает вниз, но тачка, игроки, техника его не сдвинут и не опрокинут
            rb.constraints = RigidbodyConstraints.FreezePositionX | RigidbodyConstraints.FreezePositionZ | RigidbodyConstraints.FreezeRotation;
            rb.linearDamping = 0.5f; rb.angularDamping = 10f;
            Grip(root);
            AddByName(root, "NetworkTransform", log);
            log.AppendLine($"  станок: монолит ({rb.mass:0} кг, падает только вниз, не сдвигается и не опрокидывается); точка для тары сзади, {dockT.localPosition.z:0.00} м за станком");

            // 5) бочку — сразу в точку
            if (trough != null)
            {
                trough.transform.SetPositionAndRotation(dockT.position, dockT.rotation);
                log.AppendLine("  бочка поставлена в точку. В игре: отодвинь (кран, вилы, толкни) и поставь рядом — магнит сам вернёт на место");
            }
        }

        /// <summary>Шершавый материал на все твёрдые коллайдеры: не скользит и не скачет.</summary>
        private static void Grip(GameObject root)
        {
            string path = $"{Dir}/Grinder2_Grip.asset";
            PhysicsMaterial pm = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(path);
            if (pm == null)
            {
                pm = new PhysicsMaterial("Grinder2_Grip")
                {
                    dynamicFriction = 1f, staticFriction = 1.3f, bounciness = 0f,
                    frictionCombine = PhysicsMaterialCombine.Maximum, bounceCombine = PhysicsMaterialCombine.Minimum,
                };
                AssetDatabase.CreateAsset(pm, path);
            }
            foreach (Collider c in root.GetComponentsInChildren<Collider>(true))
                if (!c.isTrigger) c.sharedMaterial = pm;
        }

        private static T Need<T>(GameObject go) where T : Component
        {
            T c = go.GetComponent<T>();
            return c != null ? c : go.AddComponent<T>();
        }

        private static void AddByName(GameObject go, string typeName, StringBuilder log)
        {
            foreach (Component c in go.GetComponents<Component>()) if (c != null && c.GetType().Name == typeName) return;
            System.Type t = null;
            foreach (var asm in System.AppDomain.CurrentDomain.GetAssemblies())
            {
                System.Type[] types;
                try { types = asm.GetTypes(); } catch (System.Reflection.ReflectionTypeLoadException e) { types = e.Types; }
                foreach (System.Type x in types)
                    if (x != null && x.Name == typeName && typeof(Component).IsAssignableFrom(x) && !x.IsAbstract && x.Namespace != null && x.Namespace.StartsWith("FishNet")) { t = x; break; }
                if (t != null) break;
            }
            if (t == null) { log.AppendLine($"  ⚠ не нашёл {typeName} — добавь руками на «{go.name}»"); return; }
            go.AddComponent(t);
        }

        // ───────────────────────── 4. БОЛЬШИЕ ВЕСЫ ─────────────────────────

        [MenuItem("CatCooks/Кухня/Оборудование/Измельчитель/4. Большие весы (под бочку-корыто, у камеры сцены)", priority = 4)]
        public static void BuildScale()
        {
            if (EditorApplication.isPlaying) { Dialog("Выйди из Play Mode."); return; }
            var log = new StringBuilder("БОЛЬШИЕ ВЕСЫ\n");
            EnsureDir();
            GameObject prev = FindRoot("FoodScale");
            Vector3 pos = PlacePoint(); Quaternion rot = Quaternion.identity;
            if (prev != null) { pos = prev.transform.position; rot = prev.transform.rotation; Undo.DestroyObjectImmediate(prev); log.AppendLine("  прошлые весы заменены (на том же месте)"); }

            float W = 4.5f, D = 2.6f, H = 2.4f;
            GameObject tr = FindRoot("BarrelTrough");
            if (tr != null)
            {
                Bounds b = WorldBounds(tr);
                W = Mathf.Max(b.size.x, b.size.z) * 1.12f; D = Mathf.Min(b.size.x, b.size.z) * 1.25f; H = b.size.y + 1.0f;
                log.AppendLine($"  под бочку-корыто: платформа {W:0.0} × {D:0.0} м");
            }
            float Rd = Mathf.Clamp(H * 0.2f, 0.4f, 1.2f);

            var root = new GameObject("FoodScale");
            Undo.RegisterCreatedObjectUndo(root, "Весы");
            root.transform.SetPositionAndRotation(pos, rot);
            Material steel = Mat("Steel", new Color(0.55f, 0.58f, 0.62f), 0.7f, 0.55f);
            Material dark = Mat("DarkSteel", new Color(0.22f, 0.24f, 0.27f), 0.6f, 0.45f);
            Material face = Mat("ScaleFace", new Color(0.95f, 0.93f, 0.86f), 0f, 0.3f);
            Material red = Mat("ScaleNeedle", new Color(0.85f, 0.12f, 0.1f), 0f, 0.5f);
            Material yellow = Mat("Btn_Tare", new Color(1f, 0.8f, 0.15f), 0f, 0.6f);
            Material gray = Mat("Btn_Reset", new Color(0.6f, 0.62f, 0.66f), 0f, 0.6f);

            Box(root.transform, "Base", new Vector3(0f, 0.05f, 0f), new Vector3(W + 0.2f, 0.1f, D + 0.2f), Quaternion.identity, dark, true);
            Transform plat = Box(root.transform, "Platform", new Vector3(0f, 0.15f, 0f), new Vector3(W, 0.1f, D), Quaternion.identity, steel, true);
            for (int i = -2; i <= 2; i++)
                Box(root.transform, "Rib" + i, new Vector3(i * W * 0.2f, 0.205f, 0f), new Vector3(0.04f, 0.012f, D * 0.96f), Quaternion.identity, dark, false);
            // стойка с циферблатом за платформой
            float zb = D * 0.5f + 0.25f;
            Box(root.transform, "Pillar", new Vector3(0f, H * 0.5f, zb), new Vector3(0.22f, H, 0.22f), Quaternion.identity, dark, true);
            var dial = new GameObject("Dial").transform;
            dial.SetParent(root.transform, false);
            dial.localPosition = new Vector3(0f, H + Rd * 0.6f, zb - 0.14f);
            Prim(PrimitiveType.Cylinder, dial, "Rim", new Vector3(0f, 0f, 0.03f), Quaternion.Euler(90f, 0f, 0f), new Vector3(Rd * 2.15f, 0.04f, Rd * 2.15f), dark, true);
            Prim(PrimitiveType.Cylinder, dial, "Face", new Vector3(0f, 0f, -0.015f), Quaternion.Euler(90f, 0f, 0f), new Vector3(Rd * 2f, 0.01f, Rd * 2f), face, false);
            for (int i = 0; i <= 10; i++)
            {
                float a = Mathf.Lerp(-135f, 135f, i / 10f);
                Quaternion q = Quaternion.AngleAxis(-a, Vector3.forward);
                Box(dial, "Tick" + i, q * new Vector3(0f, Rd * 0.88f, -0.03f), new Vector3(0.025f, Rd * (i % 5 == 0 ? 0.16f : 0.09f), 0.01f), q, dark, false);
            }
            var needle = new GameObject("Needle").transform;
            needle.SetParent(dial, false);
            needle.localPosition = new Vector3(0f, 0f, -0.045f);
            Box(needle, "Bar", new Vector3(0f, Rd * 0.42f, 0f), new Vector3(0.035f, Rd * 0.84f, 0.012f), Quaternion.identity, red, false);
            Prim(PrimitiveType.Cylinder, dial, "Hub", new Vector3(0f, 0f, -0.06f), Quaternion.Euler(90f, 0f, 0f), new Vector3(0.09f, 0.02f, 0.09f), dark, false);
            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            // v29.7: окошко с цифрами под стрелкой — тёмное табло, яркие крупные цифры
            Material win = Mat("ScaleWindow", new Color(0.05f, 0.07f, 0.06f), 0f, 0.8f);
            Box(dial, "Window", new Vector3(0f, -Rd * 0.5f, -0.035f), new Vector3(Rd * 1.15f, Rd * 0.42f, 0.012f), Quaternion.identity, win, false);
            Box(dial, "WindowFrame", new Vector3(0f, -Rd * 0.5f, -0.03f), new Vector3(Rd * 1.25f, Rd * 0.5f, 0.01f), Quaternion.identity, dark, false);
            TextMesh readout = LabelUp(dial, "Readout", new Vector3(0f, -Rd * 0.5f, -0.045f), "0 лап.", Rd * 0.016f, new Color(0.45f, 1f, 0.55f), font);
            LabelUp(dial, "Zero", Quaternion.AngleAxis(135f, Vector3.forward) * new Vector3(0f, Rd * 0.68f, 0f) + new Vector3(0f, 0f, -0.05f), "0", Rd * 0.008f, new Color(0.2f, 0.2f, 0.2f), font);
            TextMesh rangeL = LabelUp(dial, "Range", Quaternion.AngleAxis(-135f, Vector3.forward) * new Vector3(0f, Rd * 0.68f, 0f) + new Vector3(0f, 0f, -0.05f), "20", Rd * 0.008f, new Color(0.2f, 0.2f, 0.2f), font);
            LabelUp(dial, "Title", new Vector3(0f, Rd * 0.3f, -0.05f), "ВЕСЫ", Rd * 0.007f, new Color(0.35f, 0.35f, 0.4f), font);

            // кнопки на стойке, лицом вперёд
            int il = LayerMask.NameToLayer("Interactable");
            ScaleButton(root.transform, "BtnTare", new Vector3(-0.32f, H * 0.62f, zb - 0.16f), yellow, "ОБНУЛИТЬ", FoodScaleButton.Action.Tare, 0, il, font);
            ScaleButton(root.transform, "BtnReset", new Vector3(0.32f, H * 0.62f, zb - 0.16f), gray, "СБРОС", FoodScaleButton.Action.Reset, 1, il, font);
            Box(root.transform, "Console", new Vector3(0f, H * 0.62f, zb - 0.08f), new Vector3(1.0f, 0.36f, 0.12f), Quaternion.identity, dark, true);

            var sc = root.AddComponent<FoodScale>();
            var so = new SerializedObject(sc);
            so.FindProperty("_platform").objectReferenceValue = plat.GetComponent<BoxCollider>();
            so.FindProperty("_zoneHeight").floatValue = Mathf.Max(2f, H);
            so.FindProperty("_needle").objectReferenceValue = needle;
            so.FindProperty("_readout").objectReferenceValue = readout;
            so.FindProperty("_rangeLabel").objectReferenceValue = rangeL;
            so.ApplyModifiedPropertiesWithoutUndo();
            if (root.GetComponent<FishNet.Object.NetworkObject>() == null) root.AddComponent<FishNet.Object.NetworkObject>();
            Selection.activeGameObject = root;
            EditorSceneManager.MarkSceneDirty(root.scene);
            log.AppendLine("  платформа, стойка с циферблатом (стрелка, табло «N лап.», предел шкалы), кнопки ОБНУЛИТЬ / СБРОС");
            log.AppendLine("\nСохрани сцену. В игре: бочку на платформу → F «ОБНУЛИТЬ» (тара в ноль) → сыпь свинину → «ОБНУЛИТЬ» (бледная отметка) → " +
                           "говядину до той же отметки. Риски ½ и ×2 — для «в 2 раза меньше / больше».");
            Debug.Log(log.ToString(), root);
            Dialog("Весы поставлены. Подробно — в консоли. Сохрани сцену.");
        }

        private static void ScaleButton(Transform parent, string name, Vector3 local, Material m, string text, FoodScaleButton.Action act, int id, int layer, Font font)
        {
            Transform b = Box(parent, name, local, new Vector3(0.24f, 0.24f, 0.08f), Quaternion.identity, m, true);
            if (layer >= 0) b.gameObject.layer = layer;
            var bp = b.gameObject.AddComponent<FoodScaleButton>();
            var so = new SerializedObject(bp);
            so.FindProperty("_action").enumValueIndex = (int)act;
            so.FindProperty("_partId").intValue = id;
            so.ApplyModifiedPropertiesWithoutUndo();
            LabelUp(parent, name + "Text", local + new Vector3(0f, 0.22f, -0.05f), text, 0.006f, Color.white, font);
        }

        private static TextMesh LabelUp(Transform parent, string name, Vector3 local, string text, float size, Color col, Font font)
        {
            var g = new GameObject(name);
            g.transform.SetParent(parent, false);
            g.transform.localPosition = local;
            g.transform.localRotation = Quaternion.identity;                       // лицом вперёд (−Z)
            var tm = g.AddComponent<TextMesh>();
            tm.font = font;
            if (font != null) g.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            tm.fontSize = 64; tm.characterSize = size; tm.anchor = TextAnchor.MiddleCenter; tm.alignment = TextAlignment.Center;
            tm.text = text; tm.color = col;
            return tm;
        }

        // ───────────────────────── 5. ПОСТАВКА: ЛУКА К МЯСУ ─────────────────────────

        private static ProductDef FindProduct(string title)
        {
            foreach (string g in AssetDatabase.FindAssets("t:ProductDef"))
            {
                var d = AssetDatabase.LoadAssetAtPath<ProductDef>(AssetDatabase.GUIDToAssetPath(g));
                if (d != null && d.Title == title) return d;
            }
            return null;
        }

        [MenuItem("CatCooks/Кухня/Оборудование/Измельчитель/5. Поставка: лук и хлеб к мясу по весу (все пресеты)", priority = 5)]
        public static void OnionSupply()
        {
            var log = new StringBuilder("ПОСТАВКА: ЛУК К МЯСУ\n");
            int changed = 0;
            changed += CarcassCatalog(log);
            foreach (string g in AssetDatabase.FindAssets("t:SupplyPreset"))
            {
                string path = AssetDatabase.GUIDToAssetPath(g);
                var pr = AssetDatabase.LoadAssetAtPath<Supply.SupplyPreset>(path);
                if (pr == null || pr.Lines == null) continue;
                if (pr.Title != null && pr.Title.ToLowerInvariant().Contains("котлет")) { changed += CutletsPreset(pr, log); continue; }
                float meat = 0f;                                                          // мясо в порциях
                foreach (var l in pr.Lines)
                {
                    string t = l.Product != null && l.Product.Title != null ? l.Product.Title.ToLowerInvariant() : "";
                    if (!(t.StartsWith("говяд") || t.StartsWith("свин") || t.Contains("фарш") || t.Contains("туш"))) continue;
                    float mul = l.Unit == Supply.SupplyUnit.Pieces ? 6f : l.Unit == Supply.SupplyUnit.Trowels ? 2f
                              : l.Unit == Supply.SupplyUnit.Shovels ? 4f : l.Unit == Supply.SupplyUnit.Buckets ? 20f : 1f;
                    meat += l.Amount * mul;
                }
                if (meat <= 0f) continue;                                                 // без мяса лук не трогаем
                foreach (var l in pr.Lines)
                {
                    if (l.Product == null || l.Product.Title != "Лук репчатый") continue;
                    float want = Mathf.Ceil((meat * 0.125f / 6f * 1.5f + 2f) * 0.5f) * 2f;               // v30: лук 12% мяса (луковица = 6 порц.), с запасом ×1.5
                    float now = l.Unit == Supply.SupplyUnit.Pieces ? l.Amount : l.Amount / 6f;
                    if (Mathf.Abs(now - want) < 0.5f) continue;
                    Undo.RecordObject(pr, "Лук к мясу");
                    log.AppendLine($"  «{pr.Title}»: лук {now:0.#} → {want:0} шт.");
                    l.Unit = Supply.SupplyUnit.Pieces; l.Amount = want;
                    EditorUtility.SetDirty(pr);
                    changed++;
                }
                // v30: хлеб для хлебной массы (котлеты): 1 буханка (4 порц. мякиша) на одну порцию рецепта фарша (8 порц. мяса)
                string ptl = pr.Title != null ? pr.Title.ToLowerInvariant() : "";
                if (!ptl.Contains("котлет")) continue;
                float loaves = Mathf.Ceil((meat * 0.125f / 1.35f / 8f * 1.5f + 1f) * 0.5f) * 2f;     // v30: хлебная масса 15% мяса, буханка ≈ 9 порц. мякиша, запас ×1.5
                ProductDef loaf = FindProduct("Буханка");
                Supply.SupplyPreset.Line bl = null;
                foreach (var l in pr.Lines)
                    if (l.Product != null && (l.Product.Title == "Буханка" || l.Product.Title == "Батон" || l.Product.Title == "Багет")) { bl = l; break; }
                if (bl == null && loaf != null)
                {
                    Undo.RecordObject(pr, "Хлеб к мясу");
                    bl = new Supply.SupplyPreset.Line { Product = loaf, Amount = 0f, Unit = Supply.SupplyUnit.Pieces, Note = "мякиш — хлебная масса" };
                    pr.Lines.Add(bl);
                }
                if (bl == null) log.AppendLine("  ✖ нет продукта «Буханка» — CatCooks → Хлеб → 1");
                else
                {
                    float now = bl.Unit == Supply.SupplyUnit.Pieces ? bl.Amount : 0f;
                    if (Mathf.Abs(now - loaves) >= 0.5f)
                    {
                        Undo.RecordObject(pr, "Хлеб к мясу");
                        log.AppendLine($"  «{pr.Title}»: {bl.Product.Title} {now:0.#} → {loaves:0} шт.");
                        bl.Unit = Supply.SupplyUnit.Pieces; bl.Amount = loaves;
                        EditorUtility.SetDirty(pr); changed++;
                    }
                }
                // молоко: замочить мякиш — от 1 мастерка (2 порц.) на буханку; считаем все строки молока вместе
                float milk = 0f; Supply.SupplyPreset.Line ml = null;
                foreach (var l in pr.Lines)
                {
                    if (l.Product == null || l.Product.Title != "Молоко") continue;
                    float mul = l.Unit == Supply.SupplyUnit.Buckets ? 20f : l.Unit == Supply.SupplyUnit.Shovels ? 4f : l.Unit == Supply.SupplyUnit.Trowels ? 2f : 1f;
                    milk += l.Amount * mul; if (ml == null) ml = l;
                }
                float needMilk = loaves * 4f;                                           // буханка ≈ 9 мякиша — пьёт ≈ 4.5 молока
                if (ml != null && milk < needMilk && ml.Unit == Supply.SupplyUnit.Portions)
                {
                    Undo.RecordObject(pr, "Молоко к хлебу");
                    ml.Amount += needMilk - milk;
                    log.AppendLine($"  «{pr.Title}»: молоко +{needMilk - milk:0} порц.");
                    EditorUtility.SetDirty(pr); changed++;
                }
            }
            AssetDatabase.SaveAssets();
            log.AppendLine(changed == 0 ? "  нечего менять (лука уже хватает)" : $"\nИзменено строк: {changed}. Лук и буханки приедут штуками в ящиках.");
            Debug.Log(log.ToString());
            Dialog(changed == 0 ? "Лука уже хватает." : $"Лука больше в {changed} пресетах. Подробно — в консоли.");
        }

        // ───────────────────────── v31: КОТЛЕТЫ — ПОЛСВИНЬИ + ГОВЯЖИЙ ОКОРОК ─────────────────────────

        /// <summary>Фарша (порций) с каждого вида мяса на Base Servings котлет: свинина и говядина поровну.</summary>
        public const int CutletsMeatEach = 300;

        /// <summary>Каталог доставки: туша «весит» столько, сколько из неё выйдет фарша (единая мерка), а не 48.</summary>
        private static int CarcassCatalog(StringBuilder log)
        {
            var cat = Resources.Load<Supply.SupplyCatalog>("SupplyCatalog");
            if (cat == null) { log.AppendLine("  ⚠ нет каталога доставки (Resources/SupplyCatalog)"); return 0; }
            int n = 0;
            var entries = new SerializedObject(cat).FindProperty("Entries");
            if (entries == null) { log.AppendLine("  ⚠ в каталоге нет списка Entries"); return 0; }
            for (int i = 0; i < entries.arraySize; i++)
            {
                var e = entries.GetArrayElementAtIndex(i);
                var pf = e.FindPropertyRelative("Prefab").objectReferenceValue as FishNet.Object.NetworkObject;
                FoodCarcass fc = pf != null ? pf.GetComponent<FoodCarcass>() : null;
                if (fc == null) continue;
                int per = Mathf.Max(2, Mathf.RoundToInt(fc.MinceablePortions() * 0.5f) * 2);
                var pp = e.FindPropertyRelative("PortionsPerItem");
                if (pp.intValue == per) continue;
                log.AppendLine($"  каталог: «{pf.name}» — {pp.intValue} → {per} порц. фарша с туши");
                pp.intValue = per;
                pp.serializedObject.ApplyModifiedProperties();
                n++;
            }
            if (n > 0) EditorUtility.SetDirty(cat);
            return n;
        }

        private static int SetLine(Supply.SupplyPreset pr, string title, float amount, Supply.SupplyUnit unit, string note, StringBuilder log)
        {
            Supply.SupplyPreset.Line line = null;
            foreach (var l in pr.Lines) if (l.Product != null && l.Product.Title == title) { line = l; break; }
            if (line == null)
            {
                ProductDef d = FindProduct(title);
                if (d == null) { log.AppendLine($"  ✖ нет продукта «{title}»"); return 0; }
                Undo.RecordObject(pr, "Котлеты: поставка");
                line = new Supply.SupplyPreset.Line { Product = d, Amount = 0f, Unit = unit, Note = note };
                pr.Lines.Add(line);
            }
            if (Mathf.Abs(line.Amount - amount) < 0.01f && line.Unit == unit) return 0;
            Undo.RecordObject(pr, "Котлеты: поставка");
            log.AppendLine($"  «{pr.Title}»: {title} {line.Amount:0.#} {line.Unit} → {amount:0.#} {unit}");
            line.Amount = amount; line.Unit = unit;
            EditorUtility.SetDirty(pr);
            return 1;
        }

        /// <summary>
        /// Пресет котлет под рецепт v31 (на Base Servings): свинина и говядина по 300 порц. фарша (полсвиньи и говяжий окорок —
        /// туши приедут ЧАСТЬЮ), лук 12% мяса (луковица = 6), хлебная масса 12% (буханка ≈ 8 мякиша, масса из мякиша ×1.35),
        /// молоко — мякишу напиться (½), соль и перец — по банке. Всё чётное.
        /// </summary>
        private static int CutletsPreset(Supply.SupplyPreset pr, StringBuilder log)
        {
            int n = 0;
            float meat = CutletsMeatEach * 2f;
            // v33d: БАЛАНС ПО ФАКТУ. На ужин из 12 туши едут частью: свиные окорока (≈148) + говяжья корейка (≈102) ≈ 250 порц.
            // фарша → рецепт ×31: мякиша и лука по 31 порц. (допуск 23–39). Всё, что приехало, в фарш — ≈103%, в допуске:
            //   4 буханки × 8 = 32 мякиша, 8 луковиц × 4 = 32 лука, молока — мякишу напиться (16).
            // На 40 порций (Base Servings) — втрое больше: доставка делит на заказ.
            float onions = 24f, loaves = 12f, milk = 48f;
            n += SetLine(pr, "Говядина", CutletsMeatEach, Supply.SupplyUnit.Portions, "фарш — говяжий окорок", log);
            n += SetLine(pr, "Свинина", CutletsMeatEach, Supply.SupplyUnit.Portions, "фарш — полсвиньи", log);
            n += SetLine(pr, "Лук репчатый", onions, Supply.SupplyUnit.Pieces, "тёртый в фарш", log);
            n += SetLine(pr, "Буханка", loaves, Supply.SupplyUnit.Pieces, "мякиш — хлебная масса", log);
            // молоко: всех строк молока вместе — не меньше нужного
            float have = 0f; Supply.SupplyPreset.Line ml = null;
            foreach (var l in pr.Lines)
                if (l.Product != null && l.Product.Title == "Молоко") { have += l.Amount * Supply.SupplyPreset.PortionsPer(l.Unit); if (ml == null) ml = l; }
            if (ml == null) n += SetLine(pr, "Молоко", milk, Supply.SupplyUnit.Portions, "замочить мякиш", log);
            else if (have < milk && ml.Unit == Supply.SupplyUnit.Portions) n += SetLine(pr, "Молоко", ml.Amount + (milk - have), Supply.SupplyUnit.Portions, ml.Note, log);
            log.AppendLine($"  «{pr.Title}» на {pr.BaseServings} порц.: мясо {meat:0}, лук {onions:0} шт., буханок {loaves:0}, молока ≥ {milk:0} порц. (на ужин из 12: 8 луковиц, 4 буханки — всё в фарш в допуске)");
            return n;
        }

        // ───────────────────────── 6. ЕДИНАЯ МЕРКА: ВМЕСТИМОСТЬ БОЧКИ-КОРЫТА ─────────────────────────

        [MenuItem("CatCooks/Кухня/Оборудование/Измельчитель/6. Бочка-корыто: вместимость по объёму (единая мерка)", priority = 6)]
        public static void TroughCapacity()
        {
            var log = new StringBuilder("ВМЕСТИМОСТЬ ПО ОБЪЁМУ\n");
            int n = 0;
            foreach (Cookware c in Object.FindObjectsByType<Cookware>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (c.Def == null || c.Def.Title == null || !c.Def.Title.ToLowerInvariant().Contains("бочка")) continue;
                Bounds b = new Bounds(c.transform.position, Vector3.zero); bool any = false;
                foreach (Renderer r in c.GetComponentsInChildren<Renderer>(true))
                {
                    if (r is ParticleSystemRenderer || r.GetComponentInParent<FoodHeapRenderer>() != null) continue;
                    if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
                }
                if (!any) continue;
                // внутри — около 45% габарита (стенки, полукруглое дно)
                int cap = Mathf.Clamp(Mathf.RoundToInt(b.size.x * b.size.y * b.size.z * 0.45f / FoodMeasure.PortionM3 / 40f) * 40, 120, 4000);   // чётное число вёдер
                if (c.Def.Capacity == cap) { log.AppendLine($"  «{c.Def.Title}»: уже {cap}"); continue; }
                Undo.RecordObject(c.Def, "Вместимость");
                log.AppendLine($"  «{c.Def.Title}»: {c.Def.Capacity} → {cap} порц. ({cap / 20} вёдер)");
                c.Def.Capacity = cap;
                EditorUtility.SetDirty(c.Def);
                n++;
            }
            AssetDatabase.SaveAssets();
            Debug.Log(log.ToString());
            Dialog(n == 0 ? "Нечего менять (бочки-корыта нет в сцене или уже так)." : $"Готово: {n}. Подробно — в консоли.");
        }

        // ───────────────────────── 7. ЕДИНАЯ МЕРКА: ВМЕСТИМОСТЬ ВСЕЙ ТАРЫ ─────────────────────────

        [MenuItem("CatCooks/Кухня/Оборудование/Измельчитель/7. Вся тара: вместимость по объёму (единая мерка)", priority = 7)]
        public static void AllCapacity()
        {
            var log = new StringBuilder("ВМЕСТИМОСТЬ ВСЕЙ ТАРЫ ПО ОБЪЁМУ (чётное число вёдер)\n");
            var best = new Dictionary<CookwareDef, int>();
            foreach (Cookware c in Object.FindObjectsByType<Cookware>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (c.Def == null || c.Def.Capacity < 40) continue;                           // мелочь (вёдра, кастрюльки) не трогаем
                if (c.GetComponent<CookwareHeat>() != null) { log.AppendLine($"  — «{c.name}» ({c.Def.Title}): греется на огне — рецепты подобраны под вместимость, не трогаю"); continue; }
                Bounds b = new Bounds(c.transform.position, Vector3.zero); bool any = false;
                foreach (Renderer r in c.GetComponentsInChildren<Renderer>(true))
                {
                    if (r is ParticleSystemRenderer || r.GetComponentInParent<FoodHeapRenderer>() != null) continue;
                    if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
                }
                if (!any || b.size.x * b.size.y * b.size.z < 1e-3f) { log.AppendLine($"  — «{c.name}» ({c.Def.Title}): нет габарита (содержимое без модели) — пропуск"); continue; }
                int cap = Mathf.Max(40, Mathf.RoundToInt(b.size.x * b.size.y * b.size.z * 0.45f / FoodMeasure.PortionM3 / 40f) * 40);
                float ratio = cap / (float)c.Def.Capacity;
                if (ratio > 6f || ratio < 1f / 6f) { log.AppendLine($"  ⚠ «{c.name}» ({c.Def.Title}): по габариту {cap}, сейчас {c.Def.Capacity} — слишком разные (в габарит попало лишнее?), пропуск"); continue; }
                if (!best.TryGetValue(c.Def, out int was) || cap < was) best[c.Def] = cap;   // одна тара в нескольких местах — по самой маленькой
            }
            int n = 0;
            foreach (var kv in best)
            {
                if (kv.Key.Capacity == kv.Value) { log.AppendLine($"  «{kv.Key.Title}»: уже {kv.Value}"); continue; }
                Undo.RecordObject(kv.Key, "Вместимость");
                log.AppendLine($"  «{kv.Key.Title}»: {kv.Key.Capacity} → {kv.Value} порц. ({kv.Value / 20} вёдер)");
                kv.Key.Capacity = kv.Value;
                EditorUtility.SetDirty(kv.Key);
                n++;
            }
            AssetDatabase.SaveAssets();
            Debug.Log(log.ToString());
            Dialog(n == 0 ? "Нечего менять. Подробно — в консоли." : $"Готово: {n} видов тары. Подробно — в консоли.");
        }

        // ───────────────────────── ИЗМЕЛЬЧИТЕЛЬ ─────────────────────────
        // Оси станка: Y вверх, −Z — перед (пульт), +Z — зад (жёлоб). Размеры в U (весь станок ~3U).

        private static GameObject BuildShredder(Vector3 pos, Quaternion rot, float U, ShredderStation old, StringBuilder log)
        {
            var root = new GameObject("Shredder2");
            Undo.RegisterCreatedObjectUndo(root, "Измельчитель 2");
            root.transform.SetPositionAndRotation(pos, rot);
            var model = new GameObject("Model").transform;
            model.SetParent(root.transform, false);

            Material steel = Mat("Steel", new Color(0.55f, 0.58f, 0.62f), 0.7f, 0.55f);
            Material dark = Mat("DarkSteel", new Color(0.22f, 0.24f, 0.27f), 0.6f, 0.45f);
            Material paint = Mat("Paint", new Color(0.93f, 0.55f, 0.16f), 0.1f, 0.5f);
            Material panelM = Mat("Panel", new Color(0.16f, 0.17f, 0.19f), 0.2f, 0.4f);

            // рама: 4 ноги + обвязка
            for (int i = 0; i < 4; i++)
            {
                float x = (i & 1) == 0 ? -0.72f : 0.72f, z = (i & 2) == 0 ? -0.58f : 0.58f;
                Box(model, "Leg" + i, new Vector3(x, 0.95f, z) * U, new Vector3(0.12f, 1.9f, 0.12f) * U, Quaternion.identity, dark, true);
            }
            Box(model, "FrameF", new Vector3(0f, 0.45f, -0.58f) * U, new Vector3(1.44f, 0.08f, 0.08f) * U, Quaternion.identity, dark, true);
            Box(model, "FrameB", new Vector3(0f, 0.45f, 0.58f) * U, new Vector3(1.44f, 0.08f, 0.08f) * U, Quaternion.identity, dark, true);
            // корпус
            Transform body = Box(model, "Body", new Vector3(0f, 2.35f, 0f) * U, new Vector3(1.6f, 0.9f, 1.4f) * U, Quaternion.identity, paint, true);
            Box(model, "BodyBand", new Vector3(0f, 2.05f, 0f) * U, new Vector3(1.64f, 0.08f, 1.44f) * U, Quaternion.identity, dark, false);
            // мотор сбоку
            Transform motor = Prim(PrimitiveType.Cylinder, model, "Motor", new Vector3(1.02f, 2.3f, 0.05f) * U, Quaternion.Euler(0f, 0f, 90f),
                                   new Vector3(0.5f, 0.24f, 0.5f) * U, dark, true);
            Prim(PrimitiveType.Cylinder, model, "MotorCap", new Vector3(1.28f, 2.3f, 0.05f) * U, Quaternion.Euler(0f, 0f, 90f),
                 new Vector3(0.36f, 0.03f, 0.36f) * U, steel, false);
            // воронка (полый конус, в неё проваливается)
            var funnel = new GameObject("Funnel").transform;
            funnel.SetParent(model, false);
            funnel.localPosition = new Vector3(0f, 2.8f, 0f) * U;
            Mesh fm = SaveMesh(Frustum(0.52f * U, 0.95f * U, 0.85f * U, 0.035f * U, 28), "Grinder2_Funnel");
            funnel.gameObject.AddComponent<MeshFilter>().sharedMesh = fm;
            funnel.gameObject.AddComponent<MeshRenderer>().sharedMaterial = steel;
            funnel.gameObject.AddComponent<MeshCollider>().sharedMesh = fm;
            // ножи на дне воронки
            var rotor = new GameObject("Rotor").transform;
            rotor.SetParent(model, false);
            rotor.localPosition = new Vector3(0f, 2.83f, 0f) * U;
            Prim(PrimitiveType.Cylinder, rotor, "Hub", Vector3.zero, Quaternion.identity, new Vector3(0.16f, 0.03f, 0.16f) * U, dark, false);
            for (int i = 0; i < 4; i++)
                Box(rotor, "Blade" + i, Quaternion.Euler(0f, i * 90f, 0f) * new Vector3(0.22f, 0.02f, 0f) * U, new Vector3(0.38f, 0.02f, 0.07f) * U,
                    Quaternion.Euler(0f, i * 90f, 18f), steel, false);
            // жёлоб сзади: дно + 2 борта, с наклоном вниз-назад
            var chute = new GameObject("Chute").transform;
            chute.SetParent(model, false);
            Vector3 cA = new Vector3(0f, 2.15f, 0.62f) * U, cB = new Vector3(0f, 1.86f, 1.46f) * U;
            chute.localPosition = (cA + cB) * 0.5f;
            chute.localRotation = Quaternion.LookRotation(cB - cA, Vector3.up);
            float cl = (cB - cA).magnitude;
            Box(chute, "ChuteFloor", new Vector3(0f, -0.1f, 0f) * U, new Vector3(0.62f * U, 0.04f * U, cl), Quaternion.identity, steel, true);
            Box(chute, "ChuteL", new Vector3(-0.31f, 0.02f, 0f) * U, new Vector3(0.04f * U, 0.26f * U, cl), Quaternion.identity, steel, true);
            Box(chute, "ChuteR", new Vector3(0.31f, 0.02f, 0f) * U, new Vector3(0.04f * U, 0.26f * U, cl), Quaternion.identity, steel, true);

            // ── пульт спереди ──
            var panel = new GameObject("Panel").transform;
            panel.SetParent(model, false);
            panel.localPosition = new Vector3(0f, 2.3f, -0.74f) * U;
            panel.localRotation = Quaternion.Euler(-55f, 0f, 0f);                  // лицом вперёд-вверх
            Box(panel, "PanelPlate", new Vector3(0f, -0.025f, 0f) * U, new Vector3(1.4f, 0.05f, 0.62f) * U, Quaternion.identity, panelM, true);
            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            int il = LayerMask.NameToLayer("Interactable");
            int id = 0;
            Button(panel, "BtnOn", new Vector3(-0.5f, 0f, 0.16f) * U, new Color(0.25f, 0.85f, 0.3f), "ВКЛ", ShredderButtonPart.Action.On, 0, id++, il, U, font);
            Button(panel, "BtnOff", new Vector3(-0.2f, 0f, 0.16f) * U, new Color(0.9f, 0.2f, 0.18f), "ВЫКЛ", ShredderButtonPart.Action.Off, 0, id++, il, U, font);
            var modes = new[] { ShredderStation.GrindMode.Puree, ShredderStation.GrindMode.Sticks, ShredderStation.GrindMode.Cubes, ShredderStation.GrindMode.Grated };
            var names = new[] { "ПЮРЕ", "КУСОЧКИ", "КУБИКИ", "ТЁРТОЕ" };
            var cols = new[] { new Color(1f, 0.5f, 0.6f), new Color(1f, 0.82f, 0.25f), new Color(0.35f, 0.75f, 1f), new Color(0.6f, 0.95f, 0.45f) };
            for (int i = 0; i < 4; i++)
                Button(panel, "BtnMode" + i, new Vector3(-0.5f + i * 0.33f, 0f, -0.12f) * U, cols[i], names[i], ShredderButtonPart.Action.SetMode, (int)modes[i], id++, il, U, font);
            // табло режима
            TextMesh board = Label(panel, "ModeLabel", new Vector3(0.38f, 0.004f, 0.17f) * U, "ПЮРЕ / ФАРШ", 0.0075f * U, Color.white, font);
            log.AppendLine("  пульт: ВКЛ, ВЫКЛ, ПЮРЕ, КУСОЧКИ, КУБИКИ, ТЁРТОЕ + табло режима");

            // ── станок ──
            var st = root.AddComponent<ShredderStation>();
            var hop = new GameObject("Hopper");
            hop.transform.SetParent(root.transform, false);
            hop.transform.localPosition = new Vector3(0f, 3.15f, 0f) * U;
            var hb = hop.AddComponent<BoxCollider>();
            hb.isTrigger = true; hb.size = new Vector3(1.05f, 0.65f, 1.05f) * U;
            hop.AddComponent<ShredderHopper>();
            var outlet = new GameObject("Outlet");
            outlet.transform.SetParent(root.transform, false);
            outlet.transform.localPosition = cB + new Vector3(0f, -0.04f, 0.06f) * U;
            outlet.transform.localRotation = Quaternion.LookRotation(new Vector3(0f, -0.6f, 0.8f), Vector3.up);

            var so = new SerializedObject(st);
            if (old != null) CopyFields(old, so, log); else AutoHeaps(so, log);
            so.FindProperty("_outlet").objectReferenceValue = outlet.transform;
            so.FindProperty("_rotor").objectReferenceValue = rotor;
            so.FindProperty("_rotorAxis").vector3Value = Vector3.up;
            so.FindProperty("_modeLabel").objectReferenceValue = board;
            so.FindProperty("_dock").objectReferenceValue = null;
            SerializedProperty shk = so.FindProperty("_shakeTargets");
            shk.arraySize = 2;
            shk.GetArrayElementAtIndex(0).objectReferenceValue = motor;
            shk.GetArrayElementAtIndex(1).objectReferenceValue = funnel;
            so.FindProperty("_ejectSpeed").floatValue = 0.4f * Mathf.Sqrt(U);
            SerializedProperty om = so.FindProperty("_outputMode");
            if (om != null) om.enumValueIndex = 0;                                    // рассчитать падение
            so.FindProperty("_mode").enumValueIndex = (int)ShredderStation.GrindMode.Puree;
            so.ApplyModifiedPropertiesWithoutUndo();
            if (root.GetComponent<FishNet.Object.NetworkObject>() == null) root.AddComponent<FishNet.Object.NetworkObject>();
            log.AppendLine($"  станок: воронка сверху, ножи, жёлоб сзади; высота {3.6f * U:0.00} м");
            return root;
        }

        private static void Button(Transform panel, string name, Vector3 local, Color col, string text, ShredderButtonPart.Action act, int mode,
                                   int id, int layer, float U, Font font)
        {
            Prim(PrimitiveType.Cylinder, panel, name + "Ring", local + new Vector3(0f, 0.004f, 0f) * U, Quaternion.identity,
                 new Vector3(0.2f, 0.006f, 0.2f) * U, Mat("Ring", new Color(0.08f, 0.08f, 0.09f), 0.3f, 0.3f), false);
            Transform b = Prim(PrimitiveType.Cylinder, panel, name, local + new Vector3(0f, 0.03f, 0f) * U, Quaternion.identity,
                               new Vector3(0.15f, 0.028f, 0.15f) * U, Mat("Btn_" + name, col, 0f, 0.6f), true);
            if (layer >= 0) b.gameObject.layer = layer;
            var bp = b.gameObject.AddComponent<ShredderButtonPart>();
            var so = new SerializedObject(bp);
            so.FindProperty("_action").enumValueIndex = (int)act;
            so.FindProperty("_modeValue").enumValueIndex = mode;
            so.FindProperty("_partId").intValue = id;
            so.FindProperty("_pressDirection").vector3Value = Vector3.down;
            so.FindProperty("_pressDepth").floatValue = 0.03f * U;
            so.ApplyModifiedPropertiesWithoutUndo();
            Label(panel, name + "Text", local + new Vector3(0f, 0.004f, -0.13f) * U, text, 0.0042f * U, Color.white, font);
        }

        private static TextMesh Label(Transform parent, string name, Vector3 local, string text, float size, Color col, Font font)
        {
            var g = new GameObject(name);
            g.transform.SetParent(parent, false);
            g.transform.localPosition = local;
            g.transform.localRotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);   // лежит на пульте, читается снаружи
            var tm = g.AddComponent<TextMesh>();
            tm.font = font;
            if (font != null) g.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            tm.fontSize = 64; tm.characterSize = size; tm.anchor = TextAnchor.MiddleCenter; tm.alignment = TextAlignment.Center;
            tm.text = text; tm.color = col;
            return tm;
        }

        // ───────────────────────── БОЧКА-КОРЫТО ─────────────────────────

        private const float TR = 0.8f, TExt = 0.3f, TT = 0.05f, TLen = 4.2f, TLegs = 0.22f;
        private static float TroughRim(float U) => (TLegs + TT + TR + TR * TExt) * U;

        private static GameObject BuildTrough(Vector3 pos, Quaternion rot, float U, StringBuilder log)
        {
            var root = new GameObject("BarrelTrough");
            Undo.RegisterCreatedObjectUndo(root, "Бочка-корыто");
            root.transform.SetPositionAndRotation(pos, rot);
            float R = TR * U, ext = TR * TExt * U, t = TT * U, L = TLen * U, legH = TLegs * U;
            Material shell = Mat("TroughShell", new Color(0.5f, 0.42f, 0.34f), 0.5f, 0.45f);
            Material dark = Mat("DarkSteel", new Color(0.22f, 0.24f, 0.27f), 0.6f, 0.45f);

            // корыто: половина бочки, разрезанной вдоль, стенки выше половины на ext
            var body = new GameObject("Trough").transform;
            body.SetParent(root.transform, false);
            body.localPosition = new Vector3(0f, legH + t + R, 0f);                  // ось бочки
            Mesh m = SaveMesh(TroughMesh(R, ext, t, L, 28), "Grinder2_Trough");
            body.gameObject.AddComponent<MeshFilter>().sharedMesh = m;
            body.gameObject.AddComponent<MeshRenderer>().sharedMaterial = shell;
            body.gameObject.AddComponent<MeshCollider>().sharedMesh = m;
            // обручи
            for (int i = -1; i <= 1; i++)
            {
                var hoop = new GameObject("Hoop" + (i + 1)).transform;
                hoop.SetParent(body, false);
                hoop.localPosition = new Vector3(i * L * 0.33f, 0f, 0f);
                Mesh hm = SaveMesh(HoopMesh(R + t, ext, 0.025f * U, 0.07f * U, 24), "Grinder2_Hoop");
                hoop.gameObject.AddComponent<MeshFilter>().sharedMesh = hm;
                hoop.gameObject.AddComponent<MeshRenderer>().sharedMaterial = dark;
            }
            // ложементы и ножки
            for (int i = 0; i < 2; i++)
            {
                float x = (i == 0 ? -1f : 1f) * L * 0.3f;
                Box(root.transform, "Saddle" + i, new Vector3(x, legH * 0.5f, 0f), new Vector3(0.14f * U, legH, 1.5f * R), Quaternion.identity, dark, true);
                for (int j = 0; j < 2; j++)
                {
                    float z = (j == 0 ? -1f : 1f) * R * 0.75f;
                    // до внешней стенки (в корыто не торчит)
                    float h = legH + t + R - Mathf.Sqrt((R + t) * (R + t) - z * z) + 0.01f * U;
                    Box(root.transform, $"Leg{i}{j}", new Vector3(x, h * 0.5f, z), new Vector3(0.12f * U, h, 0.12f * U), Quaternion.identity, dark, true);
                }
            }
            var rb = root.AddComponent<Rigidbody>();
            rb.isKinematic = true; rb.mass = 1500f;

            // тара
            int cwl = LayerMask.NameToLayer("Cookware");
            if (cwl >= 0) body.gameObject.layer = cwl;
            var cw = body.gameObject.AddComponent<Cookware>();
            CookwareDef def = EnsureDef("Cookware_BarrelTrough", "Бочка-корыто", 400, log);
            var cso = new SerializedObject(cw);
            cso.FindProperty("Def").objectReferenceValue = def;
            cso.ApplyModifiedPropertiesWithoutUndo();
            var cav = body.gameObject.AddComponent<CookwareCavity>();
            var vso = new SerializedObject(cav);
            SerializedProperty br = vso.FindProperty("_bodyRenderers");
            br.arraySize = 1; br.GetArrayElementAtIndex(0).objectReferenceValue = body.GetComponent<MeshRenderer>();
            vso.FindProperty("_shape").enumValueIndex = 0;
            vso.FindProperty("_up").enumValueIndex = 1;
            vso.FindProperty("_makeColliders").boolValue = false;                  // свой точный коллайдер уже есть
            vso.ApplyModifiedPropertiesWithoutUndo();
            cav.EditorScan();
            cav.EditorBuild();
            if (root.GetComponent<FishNet.Object.NetworkObject>() == null) root.AddComponent<FishNet.Object.NetworkObject>();
            log.AppendLine($"  бочка-корыто {L:0.0} × {2f * (R + t):0.0} м, глубина {R + ext:0.00} м, край {TroughRim(U):0.00} м над полом; тара на {def.Capacity} порц.");
            return root;
        }

        // ───────────────────────── МЕШИ ─────────────────────────

        /// <summary>Корыто: U-профиль (полукруг + прямые стенки ext) толщиной t, длиной L вдоль X; торцы глухие. Ось бочки — в 0.</summary>
        private static Mesh TroughMesh(float R, float ext, float t, float L, int seg)
        {
            var V = new List<Vector3>(); var N = new List<Vector3>(); var T = new List<int>();
            List<Vector2> Prof(float r)
            {
                var p = new List<Vector2> { new Vector2(-r, ext) };
                for (int i = 0; i <= seg; i++) { float a = Mathf.PI + Mathf.PI * i / seg; p.Add(new Vector2(Mathf.Cos(a) * r, Mathf.Sin(a) * r)); }
                p.Add(new Vector2(r, ext));
                return p;
            }
            List<Vector2> pin = Prof(R), pout = Prof(R + t);
            float a0 = L * 0.5f - t, a1 = L * 0.5f;
            // кожа: внутри (нормали к оси/вверх), снаружи (наружу)
            void Skin(List<Vector2> p, float half, bool inner)
            {
                int b = V.Count;
                for (int i = 0; i < p.Count; i++)
                {
                    Vector2 q = p[i];
                    Vector3 n;
                    if (i == 0) n = new Vector3(0f, 0f, 1f); else if (i == p.Count - 1) n = new Vector3(0f, 0f, -1f);
                    else n = -new Vector3(0f, q.y, q.x).normalized;
                    if (!inner) n = -n;
                    V.Add(new Vector3(-half, q.y, q.x)); N.Add(n);
                    V.Add(new Vector3(half, q.y, q.x)); N.Add(n);
                }
                for (int i = 0; i < p.Count - 1; i++)
                {
                    int k = b + i * 2;
                    if (inner) { T.Add(k); T.Add(k + 2); T.Add(k + 1); T.Add(k + 1); T.Add(k + 2); T.Add(k + 3); }
                    else { T.Add(k); T.Add(k + 1); T.Add(k + 2); T.Add(k + 1); T.Add(k + 3); T.Add(k + 2); }
                }
            }
            Skin(pin, a0, true);
            Skin(pout, a1, false);
            void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n)
            {
                int k = V.Count;
                V.Add(a); V.Add(b); V.Add(c); V.Add(d); for (int i = 0; i < 4; i++) N.Add(n);
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), n) > 0f) { T.Add(k); T.Add(k + 1); T.Add(k + 2); T.Add(k); T.Add(k + 2); T.Add(k + 3); }
                else { T.Add(k); T.Add(k + 2); T.Add(k + 1); T.Add(k); T.Add(k + 3); T.Add(k + 2); }
            }
            // верх бортов
            Quad(new Vector3(-a1, ext, -R - t), new Vector3(a1, ext, -R - t), new Vector3(a1, ext, -R), new Vector3(-a1, ext, -R), Vector3.up);
            Quad(new Vector3(-a1, ext, R), new Vector3(a1, ext, R), new Vector3(a1, ext, R + t), new Vector3(-a1, ext, R + t), Vector3.up);
            // торцы: снаружи (x = ±a1) — по внешнему профилю, внутри (x = ±a0) — по внутреннему; верх торцов
            void Cap(List<Vector2> p, float x, Vector3 n)
            {
                int c = V.Count;
                V.Add(new Vector3(x, (ext - Mathf.Abs(p[1].x)) * 0.5f, 0f)); N.Add(n);          // внутри U (выпуклая фигура — веер)
                int b = V.Count;
                foreach (Vector2 q in p) { V.Add(new Vector3(x, q.y, q.x)); N.Add(n); }
                for (int i = 0; i < p.Count; i++)
                {
                    int i0 = b + i, i1 = b + (i + 1) % p.Count;
                    Vector3 cr = Vector3.Cross(V[i0] - V[c], V[i1] - V[c]);
                    if (Vector3.Dot(cr, n) > 0f) { T.Add(c); T.Add(i0); T.Add(i1); } else { T.Add(c); T.Add(i1); T.Add(i0); }
                }
            }
            Cap(pout, a1, Vector3.right); Cap(pout, -a1, Vector3.left);
            Cap(pin, a0, Vector3.left); Cap(pin, -a0, Vector3.right);
            Quad(new Vector3(a0, ext, -R - t), new Vector3(a1, ext, -R - t), new Vector3(a1, ext, R + t), new Vector3(a0, ext, R + t), Vector3.up);
            Quad(new Vector3(-a1, ext, -R - t), new Vector3(-a0, ext, -R - t), new Vector3(-a0, ext, R + t), new Vector3(-a1, ext, R + t), Vector3.up);
            FixWinding(V, N, T);
            var mesh = new Mesh { name = "Grinder2_Trough" };
            mesh.SetVertices(V); mesh.SetNormals(N); mesh.SetTriangles(T, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>Обруч по внешней стороне корыта (U-полоса).</summary>
        private static Mesh HoopMesh(float r, float ext, float th, float w, int seg)
        {
            var V = new List<Vector3>(); var N = new List<Vector3>(); var T = new List<int>();
            var p = new List<Vector2> { new Vector2(-r, ext) };
            for (int i = 0; i <= seg; i++) { float a = Mathf.PI + Mathf.PI * i / seg; p.Add(new Vector2(Mathf.Cos(a) * r, Mathf.Sin(a) * r)); }
            p.Add(new Vector2(r, ext));
            for (int i = 0; i < p.Count; i++)
            {
                Vector2 q = p[i];
                Vector3 n = i == 0 ? Vector3.back : i == p.Count - 1 ? Vector3.forward : new Vector3(0f, q.y, q.x).normalized;
                Vector3 o = new Vector3(0f, q.y, q.x) + n * th;
                V.Add(o + Vector3.left * w * 0.5f); N.Add(n);
                V.Add(o + Vector3.right * w * 0.5f); N.Add(n);
            }
            for (int i = 0; i < p.Count - 1; i++)
            {
                int k = i * 2;
                T.Add(k); T.Add(k + 1); T.Add(k + 2); T.Add(k + 1); T.Add(k + 3); T.Add(k + 2);
            }
            FixWinding(V, N, T);
            var mesh = new Mesh { name = "Grinder2_Hoop" };
            mesh.SetVertices(V); mesh.SetNormals(N); mesh.SetTriangles(T, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>Полая воронка: низ r0, верх r1, высота h, толщина стенки t (видна снаружи и изнутри).</summary>
        private static Mesh Frustum(float r0, float r1, float h, float t, int seg)
        {
            var V = new List<Vector3>(); var N = new List<Vector3>(); var T = new List<int>();
            void Ring(float ra, float rb, bool outside)
            {
                int b = V.Count;
                for (int i = 0; i <= seg; i++)
                {
                    float a = i * Mathf.PI * 2f / seg;
                    Vector3 d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    Vector3 n = (d * h + Vector3.down * (rb - ra)).normalized;
                    if (!outside) n = -n;
                    V.Add(d * ra); N.Add(n);
                    V.Add(d * rb + Vector3.up * h); N.Add(n);
                }
                for (int i = 0; i < seg; i++)
                {
                    int k = b + i * 2;
                    if (outside) { T.Add(k); T.Add(k + 1); T.Add(k + 2); T.Add(k + 1); T.Add(k + 3); T.Add(k + 2); }
                    else { T.Add(k); T.Add(k + 2); T.Add(k + 1); T.Add(k + 1); T.Add(k + 2); T.Add(k + 3); }
                }
            }
            Ring(r0 + t, r1 + t, true);
            Ring(r0, r1, false);
            // кромка сверху
            int bb = V.Count;
            for (int i = 0; i <= seg; i++)
            {
                float a = i * Mathf.PI * 2f / seg;
                Vector3 d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                V.Add(d * r1 + Vector3.up * h); N.Add(Vector3.up);
                V.Add(d * (r1 + t) + Vector3.up * h); N.Add(Vector3.up);
            }
            for (int i = 0; i < seg; i++)
            {
                int k = bb + i * 2;
                T.Add(k); T.Add(k + 2); T.Add(k + 1); T.Add(k + 1); T.Add(k + 2); T.Add(k + 3);
            }
            FixWinding(V, N, T);
            var mesh = new Mesh { name = "Grinder2_Funnel" };
            mesh.SetVertices(V); mesh.SetNormals(N); mesh.SetTriangles(T, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>Лицо каждого треугольника — туда же, куда нормали его вершин (Unity: лицевая сторона по часовой).</summary>
        private static void FixWinding(List<Vector3> V, List<Vector3> N, List<int> T)
        {
            for (int i = 0; i + 2 < T.Count; i += 3)
            {
                int a = T[i], b = T[i + 1], c = T[i + 2];
                Vector3 n = N[a] + N[b] + N[c];
                if (Vector3.Dot(Vector3.Cross(V[b] - V[a], V[c] - V[a]), n) < 0f) { T[i + 1] = c; T[i + 2] = b; }
            }
        }

        // ───────────────────────── помощники ─────────────────────────

        private static void EnsureDir()
        {
            string cur = "Assets";
            foreach (string p in Dir.Substring(7).Split('/'))
            {
                string nx = cur + "/" + p;
                if (!AssetDatabase.IsValidFolder(nx)) AssetDatabase.CreateFolder(cur, p);
                cur = nx;
            }
        }

        private static Mesh SaveMesh(Mesh m, string name)
        {
            string path = $"{Dir}/{name}.asset";
            Mesh have = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (have == null) { m.name = name; AssetDatabase.CreateAsset(m, path); return m; }
            have.Clear();
            have.vertices = m.vertices; have.normals = m.normals; have.triangles = m.triangles;
            have.RecalculateBounds();
            EditorUtility.SetDirty(have);
            Object.DestroyImmediate(m);
            return have;
        }

        private static Material Mat(string name, Color c, float metal, float smooth)
        {
            string path = $"{Dir}/Mat_{name}.mat";
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m != null) return m;
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Standard");
            m = new Material(sh) { name = "Mat_" + name };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            m.color = c;
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metal);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        private static Transform Box(Transform parent, string name, Vector3 local, Vector3 size, Quaternion rot, Material mat, bool collider) =>
            Prim(PrimitiveType.Cube, parent, name, local, rot, size, mat, collider);

        private static Transform Prim(PrimitiveType type, Transform parent, string name, Vector3 local, Quaternion rot, Vector3 scale, Material mat, bool collider)
        {
            GameObject g = GameObject.CreatePrimitive(type);
            g.name = name;
            if (!collider) Object.DestroyImmediate(g.GetComponent<Collider>());
            g.transform.SetParent(parent, false);
            g.transform.localPosition = local;
            g.transform.localRotation = rot;
            g.transform.localScale = scale;
            if (mat != null) g.GetComponent<MeshRenderer>().sharedMaterial = mat;
            return g.transform;
        }

        private static readonly string[] CopyNames =
        {
            "_process", "_allowMince", "_secondsPerPortion", "_portionsPerLump", "_hopperCapacity", "_sticksPrefab", "_cubesPrefab",
            "_gratedPrefab", "_pureePrefab", "_ejectSpread", "_landMask", "_heapMask", "_mergeSlack",
            "_rejectSpeed", "_rotorSpeed", "_shake", "_shakeAngle", "_rattleIndependently", "_chipsPerSecond", "_fxScale",
            "_strandsPerSecond", "_dustPerSecond", "_canJam", "_jamOverload", "_jamChance", "_sprayInterval", "_spraySpeed", "_fixHits", "_log",
        };

        private static void CopyFields(ShredderStation from, SerializedObject to, StringBuilder log)
        {
            var src = new SerializedObject(from);
            int n = 0;
            foreach (string f in CopyNames)
            {
                SerializedProperty p = src.FindProperty(f);
                if (p == null || to.FindProperty(f) == null) continue;
                to.CopyFromSerializedProperty(p);
                n++;
            }
            log.AppendLine($"  настройки старого станка перенесены: {n} (кучки, скорость, заклинивание, эффекты)");
        }

        private static void AutoHeaps(SerializedObject so, StringBuilder log)
        {
            foreach (string g in AssetDatabase.FindAssets("t:Prefab"))
            {
                string path = AssetDatabase.GUIDToAssetPath(g);
                string file = System.IO.Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
                string prop = file == "cubes" ? "_cubesPrefab" : file == "pure" ? "_pureePrefab" : file == "truha" ? "_gratedPrefab" : null;
                if (prop == null) continue;
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                var heap = go != null ? go.GetComponent<FoodHeap>() : null;
                if (heap == null || so.FindProperty(prop).objectReferenceValue != null) continue;
                so.FindProperty(prop).objectReferenceValue = heap;
                log.AppendLine($"  кучка {prop} = {path}");
            }
        }

        private static CookwareDef EnsureDef(string file, string title, int capacity, StringBuilder log)
        {
            string path = $"{DefDir}/{file}.asset";
            CookwareDef d = AssetDatabase.LoadAssetAtPath<CookwareDef>(path);
            if (d != null) return d;
            string[] parts = DefDir.Split('/');
            string cur = parts[0];
            for (int i = 1; i < parts.Length; i++) { string nx = cur + "/" + parts[i]; if (!AssetDatabase.IsValidFolder(nx)) AssetDatabase.CreateFolder(cur, parts[i]); cur = nx; }
            d = ScriptableObject.CreateInstance<CookwareDef>();
            d.Title = title; d.Capacity = capacity; d.Absorbs = true; d.HeatProcess = FoodProcess.None; d.NeedsHeatSource = false;
            AssetDatabase.CreateAsset(d, path);
            AssetDatabase.SaveAssets();
            log.AppendLine($"  ＋ тара {path} («{title}», {capacity} порц.)");
            return d;
        }

        private static Vector3 PlacePoint()
        {
            Vector3 p = SceneView.lastActiveSceneView != null ? SceneView.lastActiveSceneView.pivot : Vector3.zero;
            if (Physics.Raycast(p + Vector3.up * 20f, Vector3.down, out RaycastHit h, 60f, ~0, QueryTriggerInteraction.Ignore)) p = h.point;
            return p;
        }

        private static Bounds WorldBounds(GameObject go)
        {
            Bounds b = default; bool any = false;
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
            { if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds); }
            return b;
        }

        private static void Dialog(string t) => EditorUtility.DisplayDialog("Измельчитель 2", t, "Ок");
    }
}
#endif
