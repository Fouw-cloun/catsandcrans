using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace CatCooks.Food.EditorTools
{
    /// <summary>
    /// v30: «CatCooks → Проверка → Размеры и порции еды». Ничего не меняет — только отчёт в консоль:
    /// сколько «весит» (по объёму на экране) каждая туша, каждый её кусок, луковица, буханка, и сколько
    /// порций игра за них сейчас даёт. По нему подгоняем все числа к одной мерке «что видишь — то и получаешь».
    /// </summary>
    public static class CatCooksSizeAudit
    {
        private static readonly string[] Words = { "лук", "буханк", "батон", "багет", "хлеб", "картоф", "морков", "свёкл", "свекл", "чеснок", "капуст" };

        [MenuItem("CatCooks/Диагностика/Размеры и порции еды (отчёт)")]
        private static void Run()
        {
            float S = Mathf.Max(0.25f, MeatCutSettings.WorldScale) / 4f;
            float portionL = FoodMeasure.PortionM3 * 1000f;           // литров в порции (единая мерка)
            var log = new StringBuilder($"РАЗМЕРЫ И ПОРЦИИ · масштаб мира {MeatCutSettings.WorldScale:0.##} · 1 порция = {portionL:0.#} л объёма на экране\n");
            log.AppendLine("Порции «по объёму» = объём габарита × 0.6 / порция. «Сейчас» — сколько игра даёт на деле.\n");

            // ── туши ──
            log.AppendLine("ТУШИ (куски — до распила, в позе туши):");
            foreach (string g in AssetDatabase.FindAssets("t:Prefab"))
            {
                string path = AssetDatabase.GUIDToAssetPath(g);
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (go == null || go.GetComponent<FoodCarcass>() == null) continue;
                Bounds all = WorldBounds(go.transform, out _);
                log.AppendLine($"  «{go.name}» ({path}) · масштаб префаба {go.transform.localScale.x:0.##} · габарит {all.size.x:0.00}×{all.size.y:0.00}×{all.size.z:0.00} м");
                float total = 0f; int clamped = 0;
                var rows = new List<string>();
                foreach (MeatPartTag tag in go.GetComponentsInChildren<MeatPartTag>(true))
                {
                    float vol = Volume(tag.transform);
                    float p = vol * 0.6f / FoodMeasure.PortionM3;
                    int now = Mathf.Clamp(Mathf.RoundToInt(p * 0.5f) * 2, 2, 998);
                    
                    total += p;
                    rows.Add($"      {tag.Species} {tag.Part,-10} объём {vol * 1000f,7:0} л → по объёму {p,6:0} порц. · мясорубка даст {now}");
                }
                foreach (string r in rows) log.AppendLine(r);
                log.AppendLine($"    ИТОГО туша: {total:0} порц. ({total / 20f:0.#} вёдер){(clamped > 0 ? $" · {clamped} кусков упёрлись в потолок 160" : "")}");
            }

            // ── овощи и хлеб ──
            log.AppendLine("\nОВОЩИ И ХЛЕБ (целая штука):");
            foreach (string g in AssetDatabase.FindAssets("t:Prefab"))
            {
                string path = AssetDatabase.GUIDToAssetPath(g);
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                var fp = go != null ? go.GetComponent<FoodPiece>() : null;
                if (fp == null || go.GetComponent<FoodCarcass>() != null) continue;
                var so = new SerializedObject(fp);
                var pd = so.FindProperty("_product");
                var def = pd != null ? pd.objectReferenceValue as ProductDef : null;
                string title = def != null ? def.Title : go.name;
                string t = (title ?? "").ToLowerInvariant();
                bool want = false;
                foreach (string w in Words) if (t.Contains(w)) { want = true; break; }
                if (!want) continue;
                var cp = so.FindProperty("_count");
                int count = cp != null ? cp.intValue : 1;
                float vol = Volume(go.transform);
                float p = vol * 0.6f / FoodMeasure.PortionM3;
                Bounds b = WorldBounds(go.transform, out _);
                string extra = t.Contains("буханк") || t.Contains("батон") || t.Contains("багет") ? $" (мякиш: {Mathf.Clamp(Mathf.RoundToInt(p * 0.3f) * 2, 2, 60)})" : "";
                log.AppendLine($"  «{title}» {b.size.x:0.00}×{b.size.y:0.00}×{b.size.z:0.00} м · объём {vol * 1000f:0} л → по объёму {p:0.#} порц. · сейчас {count}{extra}  [{path}]");
            }

            // ── тара ──
            log.AppendLine("\nТАРА (вместимость в порциях; ведро = 20):");
            foreach (string g in AssetDatabase.FindAssets("t:CookwareDef"))
            {
                var d = AssetDatabase.LoadAssetAtPath<CookwareDef>(AssetDatabase.GUIDToAssetPath(g));
                if (d != null && d.Capacity >= 40) log.AppendLine($"  «{d.Title}»: {d.Capacity} порц. ({d.Capacity / 20f:0.#} вёдер)");
            }
            foreach (Cookware c in Object.FindObjectsByType<Cookware>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (c.Def == null || c.Def.Capacity < 60) continue;
                Bounds b = WorldBounds(c.transform, out _);
                float l = b.size.x * b.size.y * b.size.z * 0.6f * 1000f;
                log.AppendLine($"  в сцене «{c.name}» ({c.Def.Title}): габарит {b.size.x:0.0}×{b.size.y:0.0}×{b.size.z:0.0} м ≈ {l:0} л → по объёму влезло бы {l / portionL:0} порц., а вместимость {c.Def.Capacity}");
            }

            Debug.Log(log.ToString());
            EditorUtility.DisplayDialog("Размеры еды", "Отчёт — в консоли. Скопируй его целиком и пришли.", "Ок");
        }

        /// <summary>Объём габаритов мешей (м³) в осях каждого меша — как считает мясорубка.</summary>
        private static float Volume(Transform root)
        {
            float vol = 0f;
            foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                var r = mf.GetComponent<Renderer>();
                if (r == null || !r.enabled) continue;
                Vector3 sz = mf.sharedMesh.bounds.size, ls = mf.transform.lossyScale;
                vol += Mathf.Abs(sz.x * ls.x * sz.y * ls.y * sz.z * ls.z);
            }
            return vol;
        }

        private static Bounds WorldBounds(Transform root, out bool any)
        {
            Bounds b = new Bounds(root.position, Vector3.zero); any = false;
            foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                Bounds lb = mf.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 c = lb.center + Vector3.Scale(lb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 w = mf.transform.TransformPoint(c);
                    if (!any) { b = new Bounds(w, Vector3.zero); any = true; } else b.Encapsulate(w);
                }
            }
            return b;
        }
    }
}
