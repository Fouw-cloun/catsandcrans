#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace CatCooks.Crews
{
    /// <summary>
    /// ДИАГНОСТИКА «НЕВИДИМОГО СЛОЯ»: всё летает над полом, коты ходят по воздуху — где-то есть твёрдый коллайдер без видимой модели.
    ///
    ///   1. «Невидимые коллайдеры» — все НЕ-триггерные коллайдеры, у которых нет включённой модели (Renderer) ни на себе, ни внутри,
    ///      или коробка коллайдера намного больше модели. Сортировка — по площади сверху (самый большой слой — первым).
    ///      Работает и в Play (видны объекты, созданные в игре). Первые 10 выделяются в иерархии.
    ///   2. «Что под камерой» — луч из камеры сцены (в Play — из игровой камеры) вперёд и вниз: все коллайдеры по пути.
    /// Ничего не меняет — только лог и выделение. Найденное пришли — уберём причину в коде.
    /// </summary>
    public static class CCColliderProbe
    {
        [MenuItem("CatCooks/Бригады/Диагностика: невидимые коллайдеры (слой над полом)", priority = 900)]
        public static void FindInvisible()
        {
            var rows = new List<(float area, Collider c, string why)>();
            foreach (Collider c in Object.FindObjectsByType<Collider>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (c == null || !c.enabled || c.isTrigger) continue;
                if (c is CharacterController) continue;                                  // игроки и коты — свои капсулы
                Bounds cb = c.bounds;
                float area = cb.size.x * cb.size.z;
                if (area < 0.25f) continue;                                               // мелочь (предметы, инструменты)
                string why = null;
                Renderer[] rs = c.GetComponentsInChildren<Renderer>(false);
                bool anyOn = false;
                Bounds rb = default; bool has = false;
                foreach (Renderer r in rs)
                {
                    if (r == null || !r.enabled || r is ParticleSystemRenderer) continue;
                    anyOn = true;
                    if (!has) { rb = r.bounds; has = true; } else rb.Encapsulate(r.bounds);
                }
                if (!anyOn)
                {
                    Renderer up = c.GetComponentInParent<Renderer>();
                    why = up != null && up.enabled && up.bounds.Intersects(cb) ? null : "нет видимой модели";
                }
                else if (has)
                {
                    float va = Mathf.Max(0.01f, rb.size.x * rb.size.z);
                    if (area > va * 3f && area > 2f) why = $"коллайдер в {area / va:0.#} раза шире модели";
                    else if (cb.max.y > rb.max.y + 0.25f && area > 2f) why = $"коллайдер выше модели на {cb.max.y - rb.max.y:0.00} м";
                }
                if (why != null) rows.Add((area, c, why));
            }
            rows.Sort((x, y) => y.area.CompareTo(x.area));
            var sb = new StringBuilder($"[Диагностика] НЕВИДИМЫЕ/РАЗДУТЫЕ КОЛЛАЙДЕРЫ: {rows.Count} (сверху — самые большие)\n");
            var sel = new List<Object>();
            for (int i = 0; i < rows.Count && i < 40; i++)
            {
                (float area, Collider c, string why) = rows[i];
                Bounds b = c.bounds;
                sb.AppendLine($"{i + 1}. {Path(c.transform)} · {c.GetType().Name} · слой «{LayerMask.LayerToName(c.gameObject.layer)}» · " +
                              $"верх Y={b.max.y:0.00} · {b.size.x:0.0}×{b.size.y:0.00}×{b.size.z:0.0} м · {why}" +
                              (c.gameObject.scene.name == "DontDestroyOnLoad" ? " · создан в игре" : "") +
                              (c.attachedRigidbody != null ? " · Rigidbody" : ""));
                if (i < 10) sel.Add(c.gameObject);
            }
            if (rows.Count == 0) sb.AppendLine("ничего подозрительного — запусти в Play, встань на «слой» и нажми «Что под камерой»");
            Debug.Log(sb.ToString());
            if (sel.Count > 0) Selection.objects = sel.ToArray();
            EditorUtility.DisplayDialog("Невидимые коллайдеры", rows.Count == 0 ? "Не найдено. Подробно — в Console." :
                $"Найдено {rows.Count}. Первые 10 выделены в иерархии, список — в Console.\n\n1. {Path(rows[0].c.transform)}\n{rows[0].why}", "OK");
        }

        [MenuItem("CatCooks/Бригады/Диагностика: что под камерой (луч вперёд и вниз)", priority = 901)]
        public static void UnderCamera()
        {
            Camera cam = Application.isPlaying && Camera.main != null ? Camera.main : SceneView.lastActiveSceneView != null ? SceneView.lastActiveSceneView.camera : null;
            if (cam == null) { Debug.LogWarning("[Диагностика] нет камеры"); return; }
            var sb = new StringBuilder($"[Диагностика] ЛУЧИ из камеры «{cam.name}» {cam.transform.position}\n");
            var sel = new List<Object>();
            Ray(sb, sel, "вперёд", new Ray(cam.transform.position, cam.transform.forward), 120f);
            Ray(sb, sel, "вниз", new Ray(cam.transform.position, Vector3.down), 60f);
            Debug.Log(sb.ToString());
            if (sel.Count > 0) Selection.objects = sel.ToArray();
        }

        private static void Ray(StringBuilder sb, List<Object> sel, string name, Ray r, float dist)
        {
            RaycastHit[] hits = Physics.RaycastAll(r, dist, ~0, QueryTriggerInteraction.Collide);
            System.Array.Sort(hits, (x, y) => x.distance.CompareTo(y.distance));
            sb.AppendLine($"── {name}: {hits.Length} попаданий");
            for (int i = 0; i < hits.Length && i < 12; i++)
            {
                Collider c = hits[i].collider;
                Renderer rr = c.GetComponentInChildren<Renderer>();
                bool vis = rr != null && rr.enabled;
                sb.AppendLine($"  {hits[i].distance:0.00} м · Y={hits[i].point.y:0.00} · {Path(c.transform)} · {c.GetType().Name}{(c.isTrigger ? " (триггер)" : "")} · " +
                              $"слой «{LayerMask.LayerToName(c.gameObject.layer)}»{(vis ? "" : " · НЕВИДИМЫЙ")}");
                if (!c.isTrigger && sel.Count < 6) sel.Add(c.gameObject);
            }
        }

        private static string Path(Transform t)
        {
            var parts = new List<string>();
            for (Transform x = t; x != null && parts.Count < 7; x = x.parent) parts.Insert(0, x.name);
            return string.Join("/", parts);
        }
    }
}
#endif
