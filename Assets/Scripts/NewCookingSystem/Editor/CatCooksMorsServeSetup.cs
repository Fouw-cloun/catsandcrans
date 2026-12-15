#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using DS = CatCooks.Food.CatCooksDessertSetup;

namespace CatCooks.Food
{
    /// <summary>
    /// v77. МОРС: горловина бетономешалки (точка заливки по верху трубы «base»), крышка, кружки.
    /// Зовётся из меню Морс → 4 (горловина + крышка) и Морс → 7 (кружки).
    /// </summary>
    public static class CatCooksMorsServeSetup
    {
        private const string Dir = "Assets/CatCooks/Food/Cookware";
        private const string OpeningName = "MixerOpening";

        // ───────────────────────── ГОРЛОВИНА ─────────────────────────

        /// <summary>Верх трубы-воронки (меш «base»): центр и радиус дыры (мир). false — не нашёл.</summary>
        public static bool FindFunnelTop(Transform truck, out Vector3 center, out float radius, StringBuilder log)
        {
            center = Vector3.zero; radius = 0.35f;
            Transform b = null;
            foreach (Transform t in truck.GetComponentsInChildren<Transform>(true)) if (t.name == "base") { b = t; break; }
            MeshFilter mf = b != null ? b.GetComponent<MeshFilter>() : null;
            if (mf == null || mf.sharedMesh == null) { log.AppendLine("⚠ нет меша «base» — горловину не нашёл, ставлю по старой воронке"); return false; }
            Vector3[] v = mf.sharedMesh.vertices;
            if (v.Length == 0) return false;
            Vector3 up = truck.up;
            float hi = float.MinValue, lo = float.MaxValue;
            var w = new Vector3[v.Length];
            for (int i = 0; i < v.Length; i++) { w[i] = b.TransformPoint(v[i]); float h = Vector3.Dot(w[i], up); hi = Mathf.Max(hi, h); lo = Mathf.Min(lo, h); }
            float band = Mathf.Max(0.03f, (hi - lo) * 0.05f);
            Vector3 sum = Vector3.zero; int n = 0;
            foreach (Vector3 p in w) if (Vector3.Dot(p, up) >= hi - band) { sum += p; n++; }
            if (n < 3) return false;
            center = sum / n;
            float r = 0f;
            foreach (Vector3 p in w) if (Vector3.Dot(p, up) >= hi - band) r = Mathf.Max(r, Vector3.ProjectOnPlane(p - center, up).magnitude);
            radius = Mathf.Clamp(r * 0.9f, 0.15f, 1.2f);
            return true;
        }

        /// <summary>Горловина: точка «MixerOpening» на верху трубы, зона засыпки вокруг неё, горловина Cookware туда же.</summary>
        public static Transform SetupOpening(CCConcreteTruckVehicle truck, Cookware cw, StringBuilder log, out float radius)
        {
            radius = 0.35f;
            Vector3 up = truck.transform.up;
            Vector3 c;
            if (!FindFunnelTop(truck.transform, out c, out radius, log))
                c = cw.MouthPoint;
            Transform op = cw.transform.Find(OpeningName);
            if (op == null)
            {
                var g = new GameObject(OpeningName);
                Undo.RegisterCreatedObjectUndo(g, "Горловина");
                g.transform.SetParent(cw.transform, false);
                op = g.transform;
            }
            op.SetPositionAndRotation(c, Quaternion.LookRotation(Vector3.ProjectOnPlane(truck.transform.forward, up), up));
            log.AppendLine($"✔ горловина — верх трубы «base»: радиус {radius:0.00} м (жёлтое кольцо в игре: сюда лить и кидать). Сдвинуть — объект «{OpeningName}»");

            var so = new SerializedObject(cw);
            // зона засыпки — цилиндр-коробка вокруг трубы: от чуть выше дыры до низа трубы
            if (cw.InsideVolume is BoxCollider ib)
            {
                Undo.RecordObject(ib.transform, "Зона засыпки");
                Undo.RecordObject(ib, "Зона засыпки");
                ib.transform.SetPositionAndRotation(c - up * 0.45f, op.rotation);
                Vector3 ls = ib.transform.lossyScale;
                float wd = radius * 2f + 0.5f;
                ib.size = new Vector3(wd / Mathf.Max(1e-4f, Mathf.Abs(ls.x)), 1.5f / Mathf.Max(1e-4f, Mathf.Abs(ls.y)), wd / Mathf.Max(1e-4f, Mathf.Abs(ls.z)));
                ib.center = Vector3.zero;
                ib.isTrigger = true; ib.enabled = true;
                log.AppendLine($"✔ зона засыпки: {wd:0.0} × 1.5 × {wd:0.0} м вокруг трубы (наводишься на трубу — попадаешь)");
            }
            // горловина тары (струи, лопата, эффекты) — сюда
            SerializedProperty mouth = so.FindProperty("_mouth");
            Transform mt = mouth != null ? mouth.objectReferenceValue as Transform : null;
            if (mt != null) { Undo.RecordObject(mt, "Горловина"); mt.position = c + up * 0.05f; }
            return op;
        }

        // ───────────────────────── КРЫШКА ─────────────────────────

        /// <summary>v78: крышка на петле — часть бетономешалки. F по трубе — открыть/закрыть. Старую крышку-предмет удаляет.</summary>
        public static void EnsureLid(CCConcreteTruckVehicle truck, MixerFoam foam, Cookware cw, float radius, StringBuilder log)
        {
            foreach (MixerLid old in Object.FindObjectsByType<MixerLid>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                log.AppendLine($"－ удалена старая крышка-предмет «{old.name}» (теперь крышка на петле)");
                Undo.DestroyObjectImmediate(old.gameObject);
            }
            EnsureFolder();
            Mesh mesh = SaveMesh(LidMesh(radius + 0.07f), Dir + "/MixerLid_Mesh.asset");
            Material mat = SaveMat(Dir + "/MixerLid_Mat.mat", new Color(0.45f, 0.47f, 0.5f), 0.55f);
            foam.EditorSetLid(mesh, mat);

            int parts = 0;
            void Put(GameObject go)
            {
                if (go == null || go.GetComponent<MixerLidPart>() != null) { if (go != null) parts++; return; }
                Undo.AddComponent<MixerLidPart>(go).EditorSet(foam);
                parts++;
            }
            if (cw.InsideVolume != null) Put(cw.InsideVolume.gameObject);
            foreach (Transform t in truck.GetComponentsInChildren<Transform>(true))
                if (t.name == "base" && t.GetComponent<Collider>() != null) Put(t.gameObject);
            log.AppendLine($"✔ крышка на петле у горловины (открыта). F по трубе — закрыть/открыть ({parts} зон). В машину по трубе больше не садит — садись через кабину");
        }

        // ───────────────────────── НОСИК ЖЁЛОБА ─────────────────────────

        [MenuItem("CatCooks/Блюда/Напитки/Морс/8. Носик жёлоба — точка струи по модели (выдели бетоновоз)", priority = 327)]
        public static void FixChuteMenu()
        {
            GameObject sel = Selection.activeGameObject;
            CCConcreteTruckVehicle truck = sel != null ? sel.GetComponentInParent<CCConcreteTruckVehicle>() : null;
            if (truck == null) { EditorUtility.DisplayDialog("Носик жёлоба", "Выдели бетоновоз в сцене.", "Ок"); return; }
            var log = new StringBuilder();
            FixChuteOutlet(truck, log);
            EditorSceneManager.MarkSceneDirty(truck.gameObject.scene);
            Debug.Log("[Носик жёлоба]\n" + log);
            EditorUtility.DisplayDialog("Носик жёлоба", log + "\nСохрани сцену.", "Ок");
        }

        /// <summary>
        /// v80: точка струи — по вершинам самого жёлоба: дальний край от поворота, по центру жёлоба, на дне;
        /// направление — вдоль дна жёлоба (уклон), а не по старым замерам из Blender.
        /// </summary>
        public static bool FixChuteOutlet(CCConcreteTruckVehicle truck, StringBuilder log)
        {
            Transform pivot = truck.chutePivot, outlet = truck.chuteOutlet;
            if (pivot == null || outlet == null) { log.AppendLine("⚠ у бетоновоза нет жёлоба (ChuteSwivel/ChuteOutlet) — сначала настройка бетоновоза"); return false; }
            Vector3 up = truck.transform.up, P = pivot.position;
            var pts = new List<Vector3>();
            foreach (MeshFilter mf in pivot.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null || mf.transform.IsChildOf(outlet)) continue;
                if (mf.name.Contains("(auto)")) continue;
                foreach (Vector3 v in mf.sharedMesh.vertices) pts.Add(mf.transform.TransformPoint(v));
            }
            if (pts.Count < 10) { log.AppendLine("⚠ не нашёл меш жёлоба под ChuteSwivel"); return false; }

            // ось жёлоба: куда смотрят самые дальние (по горизонтали) вершины
            float far = 0f;
            foreach (Vector3 p in pts) far = Mathf.Max(far, Vector3.ProjectOnPlane(p - P, up).magnitude);
            Vector3 axis = Vector3.zero;
            foreach (Vector3 p in pts) { Vector3 h = Vector3.ProjectOnPlane(p - P, up); if (h.magnitude >= far * 0.9f) axis += h.normalized; }
            if (axis.sqrMagnitude < 1e-6f) { log.AppendLine("⚠ жёлоб: не понял, куда он смотрит"); return false; }
            axis.Normalize();
            Vector3 side = Vector3.Cross(up, axis).normalized;

            float L = float.MinValue;
            foreach (Vector3 p in pts) L = Mathf.Max(L, Vector3.Dot(p - P, axis));
            float band = Mathf.Max(0.05f, L * 0.06f);

            Vector3 Bottom(float from, float to)
            {
                float lo = float.MaxValue, sMin = float.MaxValue, sMax = float.MinValue, aSum = 0f; int n = 0;
                foreach (Vector3 p in pts)
                {
                    float a = Vector3.Dot(p - P, axis);
                    if (a < from || a > to) continue;
                    lo = Mathf.Min(lo, Vector3.Dot(p - P, up));
                    float s = Vector3.Dot(p - P, side); sMin = Mathf.Min(sMin, s); sMax = Mathf.Max(sMax, s);
                    aSum += a; n++;
                }
                if (n == 0) return P + axis * ((from + to) * 0.5f);
                return P + axis * (aSum / n) + side * ((sMin + sMax) * 0.5f) + up * lo;
            }

            Vector3 tip = Bottom(L - band, L) + up * 0.04f;
            Vector3 mid = Bottom(L * 0.45f, L * 0.6f) + up * 0.04f;
            Vector3 dir = tip - mid;
            if (dir.sqrMagnitude < 1e-6f) dir = axis;
            dir.Normalize();
            float down = Vector3.Dot(dir, up);
            if (down > -0.15f) dir = (Vector3.ProjectOnPlane(dir, up).normalized - up * 0.15f).normalized;   // всегда чуть вниз

            Undo.RecordObject(outlet, "Носик жёлоба");
            outlet.SetPositionAndRotation(tip + axis * 0.02f, Quaternion.LookRotation(dir, up));
            EditorUtility.SetDirty(outlet);
            log.AppendLine($"✔ носик жёлоба: край {L:0.00} м от поворота, по центру жёлоба, на дне; струя вдоль уклона ({Mathf.Asin(Mathf.Clamp(-Vector3.Dot(dir, up), -1f, 1f)) * Mathf.Rad2Deg:0}° вниз).");
            log.AppendLine("  Подправить руками — объект «ChuteOutlet»: синяя стрелка = куда льётся.");
            return true;
        }

        // ───────────────────────── КРУЖКИ ─────────────────────────

        [MenuItem("CatCooks/Блюда/Напитки/Морс/7. Кружки ×12 (рядом с выделенным)", priority = 326)]
        public static void MakeMugs()
        {
            var log = new StringBuilder();
            EnsureFolder();
            CookwareDef def = AssetDatabase.LoadAssetAtPath<CookwareDef>(Dir + "/Cookware_Mug.asset");
            if (def == null)
            {
                def = ScriptableObject.CreateInstance<CookwareDef>();
                def.Title = "Кружка"; def.Kind = CookwareKind.Storage; def.Capacity = CookRecipeBook.Mors.MugPortions;
                def.HeatProcess = FoodProcess.None; def.NeedsHeatSource = true; def.Absorbs = true; def.BlendsColor = true;
                AssetDatabase.CreateAsset(def, Dir + "/Cookware_Mug.asset");
                log.AppendLine($"＋ тара «Кружка» — {def.Capacity} порц. (одна подача = один черпак)");
            }
            const float R = 0.14f, H = 0.3f, Wall = 0.018f, Bot = 0.025f;
            Mesh mesh = SaveMesh(MugMesh(R, H, Wall, Bot), Dir + "/Mug_Mesh.asset");
            Material mat = SaveMat(Dir + "/Mug_Mat.mat", new Color(0.93f, 0.92f, 0.88f), 0.7f);

            GameObject sel = Selection.activeGameObject;
            Vector3 origin = sel != null ? sel.transform.position : (SceneView.lastActiveSceneView != null ? SceneView.lastActiveSceneView.pivot : Vector3.zero);
            Vector3 right = sel != null ? Vector3.ProjectOnPlane(sel.transform.right, Vector3.up).normalized : Vector3.right;
            if (right.sqrMagnitude < 0.01f) right = Vector3.right;
            Vector3 fwd = Vector3.Cross(right, Vector3.up);
            var parent = new GameObject("Кружки морса");
            Undo.RegisterCreatedObjectUndo(parent, "Кружки");
            parent.transform.position = origin;
            for (int i = 0; i < 12; i++)
            {
                Vector3 p = origin + right * ((i % 4) - 1.5f) * 0.45f + fwd * (1.2f + (i / 4) * 0.45f);
                if (Physics.Raycast(p + Vector3.up * 2f, Vector3.down, out RaycastHit hit, 8f, ~0, QueryTriggerInteraction.Ignore)) p = hit.point + Vector3.up * 0.02f;
                GameObject go = Pickable("Кружка " + (i + 1), mesh, mat, p, 0.5f);
                go.transform.SetParent(parent.transform, true);
                go.AddComponent<PickupItem>();
                Cookware cw = go.AddComponent<Cookware>();
                cw.Def = def;
                CookwareCavity cav = go.AddComponent<CookwareCavity>();
                var so = new SerializedObject(cav);
                so.FindProperty("_shape").enumValueIndex = (int)CookwareCavity.Shape.Cone;
                so.FindProperty("_up").enumValueIndex = (int)CookwareCavity.Up.PlusY;
                SerializedProperty br = so.FindProperty("_bodyRenderers"); br.arraySize = 1; br.GetArrayElementAtIndex(0).objectReferenceValue = go.GetComponent<Renderer>();
                so.FindProperty("_frameLocal").quaternionValue = Quaternion.identity;
                so.FindProperty("_bottomLocal").vector3Value = new Vector3(0f, Bot, 0f);
                so.FindProperty("_depth").floatValue = H - Bot - 0.01f;
                float ri = R - Wall - 0.005f;
                so.FindProperty("_bottomHalf").vector2Value = new Vector2(ri * 0.94f, ri * 0.94f);
                so.FindProperty("_topHalf").vector2Value = new Vector2(ri, ri);
                so.FindProperty("_topShift").vector2Value = Vector2.zero;
                so.FindProperty("_curve").floatValue = 1f;
                so.FindProperty("_makeColliders").boolValue = false;
                so.FindProperty("_makeHeap").boolValue = true;
                so.FindProperty("_makeLiquid").boolValue = true;
                so.FindProperty("_disableRootColliders").boolValue = false;
                so.ApplyModifiedPropertiesWithoutUndo();
                cav.EditorBuild();
                if (go.GetComponent<CookwareSpill>() == null) go.AddComponent<CookwareSpill>();
                Undo.RegisterCreatedObjectUndo(go, "Кружка");
            }
            EditorSceneManager.MarkSceneDirty(parent.scene);
            log.AppendLine("＋ 12 кружек (группа «Кружки морса»): берутся F, наливаются черпаком (ведро-черпак = 4 порц. = 1 кружка),");
            log.AppendLine("   струёй из жёлоба/банки; наклон — проливается. Кот-едок принимает кружку как тарелку и ставит ★.");
            log.AppendLine("ПОДАЧА: жёлоб → банка/ведро → черпаком по кружкам. Сохрани сцену.");
            DS.Done("Кружки морса", log);
            Selection.activeGameObject = parent;
        }

        // ───────────────────────── ОБЩЕЕ ─────────────────────────

        /// <summary>Сетевой предмет «в руку»: меш, Rigidbody, коллайдер, NetworkObject, NetworkTransform (как у банки), PickupItem.</summary>
        private static GameObject Pickable(string name, Mesh mesh, Material mat, Vector3 pos, float mass)
        {
            var go = new GameObject(name);
            go.transform.position = pos;
            int il = LayerMask.NameToLayer("Interactable");
            if (il >= 0) go.layer = il;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            Rigidbody rb = go.AddComponent<Rigidbody>();
            rb.mass = mass; rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            BoxCollider bc = go.AddComponent<BoxCollider>();
            bc.center = mesh.bounds.center; bc.size = mesh.bounds.size;
            go.AddComponent<FishNet.Object.NetworkObject>();
            go.AddComponent<FishNet.Component.Transforming.NetworkTransform>();       // по умолчанию: у кого в руке — тот и двигает, иначе сервер
            return go;
        }

        private static void EnsureFolder()
        {
            string[] parts = Dir.Split('/');
            string cur = parts[0];
            for (int i = 1; i < parts.Length; i++) { if (!AssetDatabase.IsValidFolder(cur + "/" + parts[i])) AssetDatabase.CreateFolder(cur, parts[i]); cur += "/" + parts[i]; }
        }

        private static Mesh SaveMesh(Mesh m, string path)
        {
            Mesh had = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (had != null) { had.Clear(); EditorUtility.CopySerialized(m, had); AssetDatabase.SaveAssets(); return had; }
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        private static Material SaveMat(string path, Color c, float smooth)
        {
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m != null) return m;
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Standard");
            m = new Material(sh);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            m.color = c;
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        // ── меши ──

        private sealed class MB
        {
            public readonly List<Vector3> V = new List<Vector3>();
            public readonly List<int> T = new List<int>();
            /// <summary>Кольцевая лента от (r0,y0) до (r1,y1). outward — нормалью наружу.</summary>
            public void Band(float r0, float y0, float r1, float y1, int seg, bool outward)
            {
                int s = V.Count;
                for (int i = 0; i <= seg; i++)
                {
                    float a = i / (float)seg * Mathf.PI * 2f;
                    float cx = Mathf.Cos(a), cz = Mathf.Sin(a);
                    V.Add(new Vector3(cx * r0, y0, cz * r0));
                    V.Add(new Vector3(cx * r1, y1, cz * r1));
                }
                for (int i = 0; i < seg; i++)
                {
                    int a0 = s + i * 2, a1 = a0 + 1, b0 = a0 + 2, b1 = a0 + 3;
                    if (outward) { T.Add(a0); T.Add(a1); T.Add(b0); T.Add(b0); T.Add(a1); T.Add(b1); }
                    else { T.Add(a0); T.Add(b0); T.Add(a1); T.Add(b0); T.Add(b1); T.Add(a1); }
                }
            }
            public void Disc(float r, float y, int seg, bool upFace)
            {
                int c = V.Count;
                V.Add(new Vector3(0f, y, 0f));
                for (int i = 0; i <= seg; i++) { float a = i / (float)seg * Mathf.PI * 2f; V.Add(new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r)); }
                for (int i = 0; i < seg; i++)
                {
                    if (upFace) { T.Add(c); T.Add(c + i + 2); T.Add(c + i + 1); }
                    else { T.Add(c); T.Add(c + i + 1); T.Add(c + i + 2); }
                }
            }
            public Mesh Build(string name)
            {
                var m = new Mesh { name = name };
                m.SetVertices(V); m.SetTriangles(T, 0);
                m.RecalculateNormals(); m.RecalculateBounds();
                return m;
            }
        }

        private static Mesh MugMesh(float R, float H, float wall, float bot)
        {
            var b = new MB();
            const int S = 28;
            b.Band(R, 0f, R, H, S, true);                       // снаружи
            b.Band(R - wall, bot, R - wall, H, S, false);       // внутри
            b.Band(R - wall, H, R, H, S, true);                 // ободок (кольцо)
            b.Disc(R, 0f, S, false);                            // дно снизу
            b.Disc(R - wall, bot, S, true);                     // дно внутри
            // ручка — дуга из коротких колец сбоку (+X)
            const int Arc = 10; const float tube = 0.022f, arcR = 0.085f;
            Vector3 c0 = new Vector3(R - 0.01f, H * 0.5f, 0f);
            for (int k = 0; k < Arc; k++)
            {
                float a0 = Mathf.Lerp(-80f, 80f, k / (float)Arc) * Mathf.Deg2Rad, a1 = Mathf.Lerp(-80f, 80f, (k + 1) / (float)Arc) * Mathf.Deg2Rad;
                Vector3 p0 = c0 + new Vector3(Mathf.Cos(a0) * arcR, Mathf.Sin(a0) * arcR, 0f);
                Vector3 p1 = c0 + new Vector3(Mathf.Cos(a1) * arcR, Mathf.Sin(a1) * arcR, 0f);
                Tube(b, p0, p1, tube, 8);
            }
            return b.Build("Mug");
        }

        private static void Tube(MB b, Vector3 p0, Vector3 p1, float r, int seg)
        {
            Vector3 d = (p1 - p0).normalized;
            Vector3 n1 = Vector3.Cross(d, Vector3.forward).normalized;
            if (n1.sqrMagnitude < 0.01f) n1 = Vector3.Cross(d, Vector3.up).normalized;
            Vector3 n2 = Vector3.Cross(d, n1);
            int s = b.V.Count;
            for (int i = 0; i <= seg; i++)
            {
                float a = i / (float)seg * Mathf.PI * 2f;
                Vector3 o = (n1 * Mathf.Cos(a) + n2 * Mathf.Sin(a)) * r;
                b.V.Add(p0 + o); b.V.Add(p1 + o);
            }
            for (int i = 0; i < seg; i++)
            {
                int a0 = s + i * 2, a1 = a0 + 1, b0 = a0 + 2, b1 = a0 + 3;
                b.T.Add(a0); b.T.Add(b0); b.T.Add(a1); b.T.Add(b0); b.T.Add(b1); b.T.Add(a1);
            }
        }

        private static Mesh LidMesh(float R)
        {
            var b = new MB();
            const int S = 32; const float t = 0.05f;
            b.Band(R, 0f, R, t, S, true);
            b.Disc(R, t, S, true);
            b.Disc(R, 0f, S, false);
            b.Band(R * 0.8f, -0.12f, R * 0.8f, 0f, S, true);   // пробка — входит в трубу
            b.Disc(R * 0.8f, -0.12f, S, false);
            b.Band(0.05f, t, 0.05f, t + 0.1f, 12, true);       // ручка
            b.Disc(0.07f, t + 0.1f, 12, true);
            b.Band(0.07f, t + 0.1f, 0.05f, t + 0.1f, 12, false);
            return b.Build("MixerLid");
        }
    }
}
#endif
