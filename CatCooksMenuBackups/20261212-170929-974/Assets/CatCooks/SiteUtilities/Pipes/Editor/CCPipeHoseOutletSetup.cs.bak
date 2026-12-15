using FishNet.Object;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CatCooks.SiteTools
{
    /// <summary>
    /// v29.7: ВЫХОД ДЛЯ ШЛАНГА НА ТРУБЕ. Выдели торец трубы (заглушку на конце магистрали) → меню.
    /// На торце появляется выход (как боковой у гидранта, но сразу без крышки): F с кольцом шланга в руке — кольцо
    /// прикручивается. Напор — от вентиля этой трубы (жёлтое колесо): открыл вентиль — брандспойт льёт.
    /// </summary>
    public static class CCPipeHoseOutletSetup
    {
        [MenuItem("CatCooks/Строительные сети/Выход для шланга на торце трубы (выдели торец)")]
        static void Make()
        {
            GameObject sel = Selection.activeGameObject;
            if (Application.isPlaying || sel == null) { EditorUtility.DisplayDialog("Шланг", "Выдели в сцене торец трубы (заглушку на конце) и нажми ещё раз.", "Ок"); return; }
            NetworkObject nob = sel.GetComponentInParent<NetworkObject>();
            if (nob == null) { EditorUtility.DisplayDialog("Шланг", "Над торцом нет NetworkObject (у магистрали он есть) — выдели торец ВНУТРИ трубы.", "Ок"); return; }

            // вентиль этой трубы (напор)
            HydrantNut top = null; float best = float.MaxValue;
            CCPipeRun run = sel.GetComponentInParent<CCPipeRun>();
            foreach (CCColdPipeValve v in Object.FindObjectsByType<CCColdPipeValve>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (v.nut == null) continue;
                if (run != null && v.GetComponentInParent<CCPipeRun>() != run) continue;
                float d = (v.transform.position - sel.transform.position).sqrMagnitude;
                if (d < best) { best = d; top = v.nut; }
            }
            if (top == null)
                foreach (HydrantNut n in Object.FindObjectsByType<HydrantNut>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    if (n.Kind != HydrantNut.NutKind.TopValve || !n.transform.IsChildOf(nob.transform)) continue;
                    float d = (n.transform.position - sel.transform.position).sqrMagnitude;
                    if (d < best) { best = d; top = n; }
                }
            if (top == null) { EditorUtility.DisplayDialog("Шланг", "У этой трубы не нашёл вентиль (колесо с HydrantNut). Сначала «Обновить струи трёх труб».", "Ок"); return; }

            // где торец и куда он смотрит: от середины трубы к торцу
            Bounds sb = Bounds(sel);
            Bounds pb = Bounds(run != null ? run.gameObject : (sel.transform.parent != null ? sel.transform.parent.gameObject : sel));
            Vector3 outDir = sb.center - pb.center;
            Vector3 a = new Vector3(Mathf.Abs(outDir.x), Mathf.Abs(outDir.y), Mathf.Abs(outDir.z));
            outDir = a.x >= a.y && a.x >= a.z ? new Vector3(Mathf.Sign(outDir.x), 0, 0) : a.z >= a.y ? new Vector3(0, 0, Mathf.Sign(outDir.z)) : new Vector3(0, Mathf.Sign(outDir.y), 0);
            float ext = Vector3.Dot(sb.extents, new Vector3(Mathf.Abs(outDir.x), Mathf.Abs(outDir.y), Mathf.Abs(outDir.z)));

            Undo.IncrementCurrentGroup();
            Transform old = sel.transform.Find("Выход для шланга");                 // v29.8: повторный запуск — пересобрать
            if (old != null) Undo.DestroyObjectImmediate(old.gameObject);
            var outlet = new GameObject("Выход для шланга");
            Undo.RegisterCreatedObjectUndo(outlet, "Выход для шланга");
            outlet.transform.SetParent(sel.transform, true);
            outlet.transform.position = sb.center + outDir * ext;
            outlet.transform.rotation = Quaternion.LookRotation(outDir, Mathf.Abs(outDir.y) > 0.9f ? Vector3.forward : Vector3.up);
            var pivot = new GameObject("NutPivot").transform; pivot.SetParent(outlet.transform, false);
            var seat = new GameObject("RingSeat").transform; seat.SetParent(outlet.transform, false);
            seat.localPosition = Vector3.forward * 0.02f;

            var nut = outlet.AddComponent<HydrantNut>();
            var so = new SerializedObject(nut);
            so.FindProperty("_kind").enumValueIndex = (int)HydrantNut.NutKind.SideOutlet;
            so.FindProperty("_nutPivot").objectReferenceValue = pivot;
            so.FindProperty("_wrenchSeat").objectReferenceValue = seat;
            so.FindProperty("_ringSeat").objectReferenceValue = seat;
            so.FindProperty("_topValve").objectReferenceValue = top;
            so.FindProperty("_startCapOff").boolValue = true;
            so.FindProperty("_popDirection").vector3Value = Vector3.forward;
            so.ApplyModifiedPropertiesWithoutUndo();

            // цель для F
            var grab = new GameObject("Цель F (кольцо шланга)");
            grab.transform.SetParent(outlet.transform, false);
            int il = LayerMask.NameToLayer("Interactable");
            if (il >= 0) grab.layer = il;
            var bc = grab.AddComponent<BoxCollider>();
            float r = Mathf.Max(0.35f, Mathf.Min(sb.extents.x, Mathf.Min(sb.extents.y, sb.extents.z)) * 2.6f);
            bc.size = new Vector3(r, r, Mathf.Max(0.3f, r * 0.8f));
            bc.center = Vector3.forward * (bc.size.z * 0.45f);                    // торчит наружу из торца — луч F попадает в неё, а не в трубу
            var part = grab.AddComponent<HydrantNutPart>();
            var pso = new SerializedObject(part);
            int id = 700;
            foreach (HydrantNutPart other in nob.GetComponentsInChildren<HydrantNutPart>(true)) if (other != part) id = Mathf.Max(id, other.PartId + 1);
            pso.FindProperty("_partId").intValue = id;
            pso.FindProperty("_nut").objectReferenceValue = nut;
            pso.ApplyModifiedPropertiesWithoutUndo();

            Selection.activeGameObject = outlet;
            EditorSceneManager.MarkSceneDirty(sel.scene);
            Debug.Log($"[Шланг] выход на «{sel.name}»: смотрит {outDir}, напор от вентиля «{top.name}». В игре: кольцо шланга в руку → F по торцу. " +
                      "Открой вентиль (колесо) — брандспойт (ЛКМ) льёт. Кольцо село криво — подвинь RingSeat внутри «Выход для шланга».", outlet);
        }

        static Bounds Bounds(GameObject go)
        {
            Bounds b = new Bounds(go.transform.position, Vector3.zero); bool any = false;
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
            { if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds); }
            return b;
        }
    }
}
