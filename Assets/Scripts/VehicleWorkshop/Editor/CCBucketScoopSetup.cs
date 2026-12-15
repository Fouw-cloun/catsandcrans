using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// v29.8: меню «CatCooks → Техника → Ковши черпают пюре и фарш». Ставит CCBucketScoop на все экскаваторы
/// (большой и мини) и бульдозеры в открытой сцене. Повторный запуск — только обновит точки.
/// </summary>
public static class CCBucketScoopSetup
{
    [MenuItem("CatCooks/Техника/Ковши/Ковши черпают пюре и фарш (экскаваторы, бульдозер)")]
    private static void Run()
    {
        if (EditorApplication.isPlaying) { EditorUtility.DisplayDialog("Ковши", "Выйди из Play Mode.", "Ок"); return; }
        var log = new StringBuilder("КОВШИ ЧЕРПАЮТ\n");
        int n = 0;

        foreach (ExcavatorVehicle ex in Object.FindObjectsByType<ExcavatorVehicle>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (EditorUtility.IsPersistent(ex)) continue;
            var mini = ex as CCMiniExcavatorVehicle;
            Transform bucket = mini != null && mini.attachments != null && mini.attachments.Length > 0 && mini.attachments[0] != null
                ? mini.attachments[0].transform : ex.BucketPart;
            if (bucket == null) { log.AppendLine($"  ✖ «{ex.name}»: нет ковша (Bucket)"); continue; }
            var s = Get(ex.gameObject);
            s.bucket = bucket;
            s.dumpBy = CCScoopDump.ExcavatorBucket;
            s.dumpAbove = true;
            s.dumpAngle = Mathf.Max(30f, ex.BucketLimit.y * .5f);
            if (mini != null)
            {
                s.store = mini.bucket;
                s.mouth = null;
                s.pickRadius = .45f * Mathf.Max(1f, ex.transform.lossyScale.x);
            }
            else
            {
                s.store = null;
                s.mouth = Mouth(bucket, "ScoopMouth", 0f);
                s.pickRadius = Mathf.Max(.5f, Size(bucket) * .6f);
                s.capacity = 80;
            }
            EditorUtility.SetDirty(s);
            log.AppendLine($"  ✔ «{ex.name}» ({(mini != null ? "мини, тара ковша" : "свой груз")}): ковш «{bucket.name}», высыпает при угле ≥ {s.dumpAngle:0}° (T), радиус {s.pickRadius:0.00} м");
            n++;
        }

        foreach (CCBulldozerBlade blade in Object.FindObjectsByType<CCBulldozerBlade>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (EditorUtility.IsPersistent(blade)) continue;
            GameObject root = blade.vehicle != null ? blade.vehicle.gameObject : blade.gameObject;
            Transform b = blade.tiltPivot != null ? blade.tiltPivot : blade.transform;
            var s = Get(root);
            s.bucket = b;
            s.store = null;
            s.wholeFallThrough = false;                                         // отвал целые толкает (не берёт)
            s.mouth = Mouth(b, "ScoopMouth", .35f);
            s.pickRadius = Mathf.Max(.6f, Size(b) * .45f);
            s.capacity = 120;
            s.dumpBy = CCScoopDump.BulldozerTilt;
            s.dumpAbove = false;
            s.dumpAngle = blade.tiltLimits.x + 4f;
            EditorUtility.SetDirty(s);
            log.AppendLine($"  ✔ бульдозер «{root.name}»: отвал «{b.name}», высыпает при наклоне ≤ {s.dumpAngle:0} (T до упора), радиус {s.pickRadius:0.00} м");
            n++;
        }

        EditorSceneManager.MarkAllScenesDirty();
        log.AppendLine(n == 0 ? "  в сцене нет экскаваторов / бульдозеров" : $"\nГотово: {n}. Сохрани сцену. Не высыпает / высыпает рано — подправь Dump Angle в CCBucketScoop.");
        Debug.Log(log.ToString());
        EditorUtility.DisplayDialog("Ковши", n == 0 ? "В сцене нет техники." : $"Готово: {n} машин. Подробно — в консоли. Сохрани сцену.", "Ок");
    }

    private static CCBucketScoop Get(GameObject go)
    {
        var s = go.GetComponent<CCBucketScoop>();
        if (s == null) s = Undo.AddComponent<CCBucketScoop>(go);
        else Undo.RecordObject(s, "Ковш черпает");
        return s;
    }

    private static Bounds Bounds(Transform t)
    {
        Bounds b = new Bounds(t.position, Vector3.zero); bool any = false;
        foreach (Renderer r in t.GetComponentsInChildren<Renderer>(true))
        {
            if (r is ParticleSystemRenderer) continue;
            if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
        }
        return b;
    }

    private static float Size(Transform t) { Bounds b = Bounds(t); return Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z)); }

    /// <summary>Точка груза: центр ковша (+ вперёд от машины на долю размера — для отвала).</summary>
    private static Transform Mouth(Transform bucket, string name, float forward)
    {
        Transform m = bucket.Find(name);
        if (m == null)
        {
            m = new GameObject(name).transform;
            Undo.RegisterCreatedObjectUndo(m.gameObject, "Ковш черпает");
            m.SetParent(bucket, false);
        }
        Bounds b = Bounds(bucket);
        Transform root = bucket.root;
        Vector3 fwd = Vector3.ProjectOnPlane(root.forward, Vector3.up).normalized;
        m.position = b.center + fwd * (b.extents.magnitude * forward) - Vector3.up * b.extents.y * .3f;
        return m;
    }
}
