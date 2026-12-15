#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// v48. ПРОПОРЦИИ ТАРЫ — ниже / шире (кастрюля: −30% по высоте, +30% в ширину) со всем, что на ней.
    ///
    /// Что делает (выдели тару в сцене или её префаб в Project):
    ///   • корень тары: высота ×(1−H%), ширина и глубина ×(1+W%) — по НАСТОЯЩЕЙ вертикали тары (FBX бывает повёрнут);
    ///     вместе с ним сами растягиваются полость (Inside Volume), коллайдеры, горловина, точки крана/подвеса, якоря горки;
    ///   • ручки, крышка, кольца и прочие навесные детали (всё с мешем, кроме самого корпуса) — НЕ искажаются:
    ///     встают на новые места, а их размер остаётся прежним;
    ///   • Cookware Fill Tuner (горка и жидкость): радиусы ×ширина, высоты ×высота;
    ///   • Cookware Heat: глубина дна ×высота; Rigidbody: масса ×объём.
    /// Вместимость (Capacity) у типа тары — общая для всех таких тар: пересчитай «Измельчитель 2 → 7. Вся тара: вместимость по объёму».
    /// </summary>
    public sealed class CatCooksReshapeCookware : EditorWindow
    {
        private float _heightPct = -30f, _widthPct = 30f;

        [MenuItem("CatCooks/Кухня/Тара/Пропорции: ниже и шире (выдели тару)", priority = 50)]
        private static void Open()
        {
            var w = GetWindow<CatCooksReshapeCookware>(true, "Пропорции тары", true);
            w.minSize = new Vector2(380f, 170f);
        }

        private void OnGUI()
        {
            GUILayout.Label("Выдели тару (кастрюлю) в сцене или её префаб в Project.", EditorStyles.wordWrappedLabel);
            _heightPct = EditorGUILayout.Slider("Высота, %", _heightPct, -80f, 200f);
            _widthPct = EditorGUILayout.Slider("Ширина, %", _widthPct, -80f, 200f);
            float vol = (1f + _heightPct / 100f) * (1f + _widthPct / 100f) * (1f + _widthPct / 100f);
            GUILayout.Label($"Объём: ×{vol:0.00}  ({(vol - 1f) * 100f:+0;-0}%)");
            GameObject sel = Selection.activeGameObject;
            Cookware cw = sel != null ? sel.GetComponentInParent<Cookware>() : null;
            if (cw == null && sel != null) cw = sel.GetComponentInChildren<Cookware>();
            GUI.enabled = cw != null;
            if (GUILayout.Button(cw != null ? $"Применить к «{cw.name}»" : "Выдели тару", GUILayout.Height(30f)))
                Apply(cw.gameObject, 1f + _heightPct / 100f, 1f + _widthPct / 100f);
            GUI.enabled = true;
        }

        private static void Apply(GameObject sel, float kh, float kw)
        {
            var log = new StringBuilder($"ПРОПОРЦИИ «{sel.name}»: высота ×{kh:0.00}, ширина ×{kw:0.00}\n");
            string path = AssetDatabase.Contains(sel) ? AssetDatabase.GetAssetPath(sel) : null;
            if (path != null)
            {
                GameObject root = PrefabUtility.LoadPrefabContents(path);
                try { Reshape(root, kh, kw, log); PrefabUtility.SaveAsPrefabAsset(root, path); log.AppendLine($"✔ префаб сохранён: {path}"); }
                finally { PrefabUtility.UnloadPrefabContents(root); }
            }
            else
            {
                GameObject root = sel.GetComponent<Cookware>() != null ? sel : sel.GetComponentInParent<Cookware>().gameObject;
                Undo.RegisterFullObjectHierarchyUndo(root, "Пропорции тары");
                Reshape(root, kh, kw, log);
                EditorSceneManager.MarkSceneDirty(root.scene);
                if (PrefabUtility.IsPartOfPrefabInstance(root)) log.AppendLine("⚠ это экземпляр префаба — чтобы так стало у всех: Overrides → Apply All");
                log.AppendLine("✔ сохрани сцену");
            }
            log.AppendLine("\nДальше: «Измельчитель 2 → 7. Вся тара: вместимость по объёму» (Capacity по новому объёму),");
            log.AppendLine("потом посмотри горку и жидкость (Cookware Fill Tuner — оранжевая и голубая трапеции в сцене).");
            Debug.Log(log.ToString());
            EditorUtility.DisplayDialog("Пропорции тары", log.ToString(), "OK");
        }

        private static void Reshape(GameObject root, float kh, float kw, StringBuilder log)
        {
            Transform rt = root.transform;
            // какая ось корня смотрит вверх (FBX часто повёрнут)
            Vector3[] axes = { Vector3.right, Vector3.up, Vector3.forward };
            int up = 1; float best = -1f;
            for (int i = 0; i < 3; i++) { float d = Mathf.Abs(Vector3.Dot(rt.TransformDirection(axes[i]), Vector3.up)); if (d > best) { best = d; up = i; } }
            Vector3 k = new Vector3(kw, kw, kw); k[up] = kh;

            // корпус — самый большой меш; его ветка растягивается вместе с корнем
            Renderer body = null; float bv = -1f;
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer || IsAuto(r.transform, rt)) continue;
                Vector3 s = r.bounds.size; float v = s.x * s.y * s.z;
                if (v > bv) { bv = v; body = r; }
            }
            Transform bodyBranch = body != null ? TopChild(body.transform, rt) : null;

            // навесные детали (ветки с мешем, кроме корпуса) — запомнить мировой размер, потом вернуть
            var keep = new List<Transform>();
            foreach (Transform c in rt)
            {
                if (c == bodyBranch || IsAuto(c, rt)) continue;
                bool mesh = false;
                foreach (Renderer r in c.GetComponentsInChildren<Renderer>(true)) if (!(r is ParticleSystemRenderer)) { mesh = true; break; }
                if (mesh) keep.Add(c);
            }

            rt.localScale = Vector3.Scale(rt.localScale, k);
            log.AppendLine($"  корень: масштаб ×({k.x:0.00}, {k.y:0.00}, {k.z:0.00}) — вертикаль тары = ось {"XYZ"[up]}");

            foreach (Transform c in keep)
            {
                // в осях детали: какой множитель корня на неё пришёлся — убрать
                Vector3 comp = Vector3.one;
                for (int i = 0; i < 3; i++)
                {
                    Vector3 d = c.localRotation * axes[i];
                    float f = Vector3.Scale(d, k).magnitude;
                    comp[i] = f > 1e-4f ? 1f / f : 1f;
                }
                c.localScale = Vector3.Scale(c.localScale, comp);
                log.AppendLine($"  ✔ «{c.name}» — на новом месте, размер прежний");
            }
            if (body != null) log.AppendLine($"  корпус: «{body.name}» — растянут");

            // горка и жидкость: радиусы ×ширина, высоты ×высота (они в метрах мира)
            CookwareFillTuner tuner = root.GetComponent<CookwareFillTuner>();
            if (tuner != null)
            {
                var so = new SerializedObject(tuner);
                Mul(so, "_heapBottomR", kw); Mul(so, "_heapTopR", kw); Mul(so, "_heapHeight", kh);
                Mul(so, "_liquidBottomR", kw); Mul(so, "_liquidTopR", kw); Mul(so, "_liquidHeight", kh);
                so.ApplyModifiedProperties();
                EditorUtility.SetDirty(tuner);
                log.AppendLine("  ✔ Cookware Fill Tuner: горка и жидкость пересчитаны");
            }
            CookwareHeat heat = root.GetComponent<CookwareHeat>();
            if (heat != null) { var so = new SerializedObject(heat); Mul(so, "_bottomDepth", kh); so.ApplyModifiedProperties(); }
            Rigidbody rb = root.GetComponent<Rigidbody>();
            if (rb != null) { float was = rb.mass; rb.mass = was * kh * kw * kw; log.AppendLine($"  Rigidbody: масса {was:0.#} → {rb.mass:0.#}"); }
            // v49e: полость, дно-коллайдеры, горловина, горка и жидкость — заново по новой модели
            Cookware cw = root.GetComponent<Cookware>();
            if (cw != null) CatCooksBorschSetup.RefitBowl(root, cw, log);
        }

        /// <summary>v49e: перемерить полость выделенной тары по её модели (после ручного растяжения корпуса).</summary>
        [MenuItem("CatCooks/Кухня/Тара/Перемерить полость: вода, горка, дно, коллайдеры (выдели кастрюлю)", priority = 51)]
        private static void Refit()
        {
            GameObject sel = Selection.activeGameObject;
            Cookware cw = sel != null ? sel.GetComponentInParent<Cookware>() : null;
            if (cw == null) { EditorUtility.DisplayDialog("Полость тары", "Выдели кастрюлю (тару) в сцене или её префаб.", "OK"); return; }
            var log = new StringBuilder($"ПОЛОСТЬ «{cw.name}»\n");
            string path = AssetDatabase.Contains(cw.gameObject) ? AssetDatabase.GetAssetPath(cw.gameObject) : null;
            if (path != null)
            {
                GameObject root = PrefabUtility.LoadPrefabContents(path);
                try { Cookware c = root.GetComponent<Cookware>(); if (c != null && CatCooksBorschSetup.RefitBowl(root, c, log)) PrefabUtility.SaveAsPrefabAsset(root, path); }
                finally { PrefabUtility.UnloadPrefabContents(root); }
            }
            else
            {
                Undo.RegisterFullObjectHierarchyUndo(cw.gameObject, "Полость тары");
                CatCooksBorschSetup.RefitBowl(cw.gameObject, cw, log);
                EditorSceneManager.MarkSceneDirty(cw.gameObject.scene);
                if (PrefabUtility.IsPartOfPrefabInstance(cw.gameObject)) log.AppendLine("⚠ экземпляр префаба — Overrides → Apply All");
            }
            log.AppendLine("\nДальше: «Измельчитель 2 → 7» (вместимость по объёму), сохрани сцену.");
            Debug.Log(log.ToString());
            EditorUtility.DisplayDialog("Полость тары", log.ToString(), "OK");
        }

        private static void Mul(SerializedObject so, string name, float k)
        {
            SerializedProperty p = so.FindProperty(name);
            if (p != null && p.propertyType == SerializedPropertyType.Float) p.floatValue *= k;
        }

        private static Transform TopChild(Transform t, Transform root)
        {
            if (t == root) return null;
            while (t.parent != null && t.parent != root) t = t.parent;
            return t.parent == root ? t : null;
        }

        private static bool IsAuto(Transform t, Transform root)
        {
            for (Transform p = t; p != null && p != root; p = p.parent)
            {
                string n = p.name;
                if (n == "AutoColliders" || n == "Receive" || n == "Mouth" || n == "HeapAnchor" || n == "LiquidAnchor" || n.Contains("(auto)")) return true;
                if (p.GetComponent<FoodHeapRenderer>() != null || p.GetComponent<CookwareLiquidVisual>() != null) return true;   // горка и жидкость — не детали посуды
            }
            return false;
        }
    }
}
#endif
