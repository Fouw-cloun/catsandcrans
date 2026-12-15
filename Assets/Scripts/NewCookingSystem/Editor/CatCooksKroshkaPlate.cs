#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using FishNet.Object;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using DS = CatCooks.Food.CatCooksDessertSetup;

namespace CatCooks.Food
{
    /// <summary>
    /// КРОШКА-КАРТОШКА → 5. Тарелка: подача и звёзды. Добавляет Kroshka Plate на тарелку (Cookware).
    /// Выделена тарелка (в сцене или префаб в Project) — ей. Ничего не выделено — всем тарелкам сцены
    /// (на которых уже есть Cutlet / Dessert / Gnocchi / Stroganoff Plate). Тарелку не создаёт.
    /// </summary>
    public static class CatCooksKroshkaPlate
    {
        [MenuItem("CatCooks/Блюда/Основные/Крошка-картошка/5. Тарелка: подача и звёзды (выдели тарелку или все в сцене)", priority = 364)]
        public static void Make()
        {
            var log = new StringBuilder("КРОШКА-КАРТОШКА → 5. Тарелка\n");
            const string title = "Крошка-картошка — тарелка";
            var targets = new List<Cookware>();
            foreach (GameObject sel in Selection.gameObjects)
            {
                Cookware cw = sel != null ? sel.GetComponentInParent<Cookware>() : null;
                if (cw == null && sel != null) cw = sel.GetComponentInChildren<Cookware>(true);
                if (cw != null && !targets.Contains(cw)) targets.Add(cw);
            }
            if (targets.Count == 0)
            {
                foreach (Cookware cw in Object.FindObjectsByType<Cookware>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (cw != null && IsPlate(cw) && !targets.Contains(cw)) targets.Add(cw);
                log.AppendLine(targets.Count > 0 ? $"ничего не выделено — тарелки сцены: {targets.Count}" : "");
            }
            if (targets.Count == 0)
            {
                EditorUtility.DisplayDialog(title, "Выдели тарелку (в сцене или префаб в Project) — ту, куда кладут котлеты / Аляску / ньокки (на ней Cookware). " +
                                                   "Или открой сцену, где такие тарелки стоят, и запусти без выделения.", "Ок");
                return;
            }

            foreach (Cookware cw in targets)
            {
                if (EditorUtility.IsPersistent(cw)) Prefab(cw, log);
                else Scene(cw, log);
            }
            log.AppendLine("\nПОДАЧА: готовую «Крошку-картошку» отпусти (G) возле тарелки — ляжет на неё надрезом вверх и поедет с ней.");
            log.AppendLine("Над тарелкой — что удалось и звёзды ★ (1–5). Тарелка в порции её не глотает.");
            DS.Done(title, log);
        }

        private static bool IsPlate(Cookware cw)
        {
            GameObject g = cw.gameObject;
            return g.GetComponent<CutletPlate>() != null || g.GetComponent<DessertPlate>() != null || g.GetComponent<GnocchiPlate>() != null ||
                   g.GetComponent<StroganoffPlate>() != null || g.GetComponent<KroshkaPlate>() != null;
        }

        private static void Scene(Cookware cw, StringBuilder log)
        {
            GameObject go = cw.gameObject;
            bool had = go.GetComponent<KroshkaPlate>() != null;
            KroshkaPlate kp = DS.Need<KroshkaPlate>(go);
            kp.EditorSetup(Anchor(go, log));
            EditorUtility.SetDirty(kp);
            if (go.scene.IsValid()) EditorSceneManager.MarkSceneDirty(go.scene);
            Report(go, had, log);
            if (PrefabUtility.IsPartOfPrefabInstance(go)) log.AppendLine("    это экземпляр префаба — Overrides → Apply All, чтобы было на всех тарелках");
        }

        private static void Prefab(Cookware cw, StringBuilder log)
        {
            string path = AssetDatabase.GetAssetPath(cw);
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                Cookware c = root.GetComponentInChildren<Cookware>(true);
                if (c == null) { log.AppendLine($"✖ «{path}»: нет Cookware"); return; }
                bool had = c.GetComponent<KroshkaPlate>() != null;
                KroshkaPlate kp = DS.Need<KroshkaPlate>(c.gameObject);
                kp.EditorSetup(Anchor(c.gameObject, log));
                PrefabUtility.SaveAsPrefabAsset(root, path);
                Report(c.gameObject, had, log);
                log.AppendLine($"    префаб «{path}» сохранён");
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        private static Transform Anchor(GameObject go, StringBuilder log)
        {
            Transform a = go.transform.Find("FoodAnchor");
            if (a == null) a = go.transform.Find("DessertAnchor");
            if (a != null) return a;
            a = DS.FindOrCreate(go.transform, "FoodAnchor");
            Bounds b = PlateBox(go);
            a.position = new Vector3(b.center.x, b.min.y + b.size.y * 0.3f, b.center.z);
            log.AppendLine("  ＋ FoodAnchor — центр на дне (подвинь, если картошка висит или тонет)");
            return a;
        }

        private static Bounds PlateBox(GameObject go)
        {
            bool any = false; Bounds b = new Bounds(go.transform.position, Vector3.zero);
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer || r.name.Contains("(auto)") || (r.transform.parent != null && r.transform.parent.name.Contains("(auto)"))) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            return b;
        }

        private static void Report(GameObject go, bool had, StringBuilder log)
        {
            bool net = go.GetComponentInParent<NetworkObject>() != null;
            bool pick = go.GetComponentInParent<InteractableItem>() != null;
            log.AppendLine($"{(had ? "~" : "＋")} Kroshka Plate на «{go.name}»{(net ? "" : " — ⚠ нет NetworkObject: картошка не сможет лечь (нужна сетевая тарелка)")}" +
                           $"{(pick ? "" : " · ⚠ тарелку не взять в руку (нет PickupItem) — нести не получится")}");
        }
    }
}
#endif
