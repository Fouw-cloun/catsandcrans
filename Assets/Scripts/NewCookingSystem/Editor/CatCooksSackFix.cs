#if UNITY_EDITOR
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using CatCooks.Food.Tools;
using CatCooks.Food.Supply;
using DS = CatCooks.Food.CatCooksDessertSetup;

namespace CatCooks.Food
{
    /// <summary>
    /// v37b. Мешок сухарей не берётся / не сыплет — проверить и починить: выдели мешок в сцене ИЛИ его префаб в Project.
    /// Ставит недостающее: Network Object, Rigidbody, Network Transform (Client Authoritative), Bulk Sack (сухари),
    /// Supply Sack Throw (F — взять, ПКМ — сыпать, ЛКМ — кинуть), твёрдый коллайдер; слой — тот, что видит луч F игрока.
    /// </summary>
    public static class CatCooksSackFix
    {
        [MenuItem("CatCooks/Блюда/Основные/Котлеты/6б. Мешок сухарей: проверить и починить (выдели мешок в сцене или префаб)", priority = 306)]
        private static void Fix()
        {
            var log = new StringBuilder("МЕШОК СУХАРЕЙ — проверка\n");
            GameObject sel = Selection.activeGameObject;
            if (sel == null)
            {
                foreach (BulkSack b in Object.FindObjectsByType<BulkSack>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (b != null && b.name.ToLowerInvariant().Contains("bread") || b != null && b.name.ToLowerInvariant().Contains("сухар")) { sel = b.gameObject; break; }
            }
            if (sel == null) { EditorUtility.DisplayDialog("Мешок сухарей", "Выдели мешок в сцене или его префаб в Project.", "OK"); return; }

            string path = AssetDatabase.Contains(sel) ? AssetDatabase.GetAssetPath(sel) : null;
            if (path != null)
            {
                GameObject root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    Repair(root, log);
                    PrefabUtility.SaveAsPrefabAsset(root, path);
                    log.AppendLine($"\n✔ префаб сохранён: {path}. Мешки этого префаба в сцене обновятся сами (если там нет своих правок).");
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }
            }
            else
            {
                GameObject root = sel.transform.root.gameObject;
                if (root.GetComponent<BulkSack>() == null && sel.GetComponentInParent<BulkSack>() != null) root = sel.GetComponentInParent<BulkSack>().gameObject;
                Undo.RegisterFullObjectHierarchyUndo(root, "Мешок сухарей — починить");
                Repair(root, log);
                EditorSceneManager.MarkSceneDirty(root.scene);
                if (PrefabUtility.IsPartOfPrefabInstance(root))
                    log.AppendLine("\n⚠ это экземпляр префаба — чтобы правки ушли в префаб: в инспекторе Overrides → Apply All.");
                log.AppendLine("✔ сохрани сцену.");
            }
            Debug.Log(log.ToString());
            EditorUtility.DisplayDialog("Мешок сухарей", log.ToString(), "OK");
        }

        private static void Repair(GameObject go, StringBuilder log)
        {
            // сетевой объект
            if (go.GetComponent<FishNet.Object.NetworkObject>() == null) { go.AddComponent<FishNet.Object.NetworkObject>(); log.AppendLine("＋ Network Object"); }
            else log.AppendLine("✔ Network Object");

            // физика
            Rigidbody rb = go.GetComponent<Rigidbody>();
            if (rb == null) { rb = go.AddComponent<Rigidbody>(); rb.mass = 10f; log.AppendLine("＋ Rigidbody (10 кг)"); }
            else log.AppendLine($"✔ Rigidbody ({rb.mass:0.#} кг)");
            if (rb.isKinematic) { rb.isKinematic = false; log.AppendLine("  ✎ был Is Kinematic — снял (иначе не падает и не кидается)"); }
            rb.interpolation = RigidbodyInterpolation.Interpolate;

            // твёрдый коллайдер
            bool solid = false;
            foreach (Collider c in go.GetComponentsInChildren<Collider>(true)) if (c != null && !c.isTrigger && c.enabled) { solid = true; break; }
            if (!solid)
            {
                Bounds lb = new Bounds(Vector3.zero, Vector3.zero); bool any = false;
                foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
                {
                    if (r is ParticleSystemRenderer) continue;
                    Bounds b = r.bounds;
                    Vector3 lc = go.transform.InverseTransformPoint(b.center);
                    Vector3 ls = go.transform.InverseTransformVector(b.size);
                    ls = new Vector3(Mathf.Abs(ls.x), Mathf.Abs(ls.y), Mathf.Abs(ls.z));
                    if (!any) { lb = new Bounds(lc, ls); any = true; } else lb.Encapsulate(new Bounds(lc, ls));
                }
                BoxCollider bc = go.AddComponent<BoxCollider>();
                if (any) { bc.center = lb.center; bc.size = Vector3.Max(lb.size, Vector3.one * 0.05f); }
                log.AppendLine("＋ Box Collider по модели (не было твёрдого коллайдера — луч F его не видел)");
            }
            else log.AppendLine("✔ твёрдый коллайдер");

            // Network Transform — владелец (кто держит) двигает сам
            Component nt = null;
            foreach (Component c in go.GetComponents<Component>()) if (c != null && c.GetType().Name == "NetworkTransform") { nt = c; break; }
            if (nt == null) { DS.AddByName(go, "NetworkTransform", log); foreach (Component c in go.GetComponents<Component>()) if (c != null && c.GetType().Name == "NetworkTransform") { nt = c; break; } }
            else log.AppendLine("✔ Network Transform");
            if (nt != null)
            {
                var so = new SerializedObject(nt);
                SerializedProperty a = so.FindProperty("_clientAuthoritative");
                if (a != null && !a.boolValue) { a.boolValue = true; log.AppendLine("  ✎ Client Authoritative — включил"); }
                SerializedProperty sd = so.FindProperty("_sendToOwner"); if (sd != null) sd.boolValue = true;
                so.ApplyModifiedProperties();
            }

            // мешок: продукт — сухари
            BulkSack sack = go.GetComponent<BulkSack>();
            if (sack == null) { sack = go.AddComponent<BulkSack>(); log.AppendLine("＋ Bulk Sack"); }
            var sso = new SerializedObject(sack);
            SerializedProperty pr = sso.FindProperty("_product");
            ProductDef crumbs = DS.Find(CookRecipeBook.Cutlets.Crumbs);
            if (pr != null && pr.objectReferenceValue == null)
            {
                if (crumbs != null) { pr.objectReferenceValue = crumbs; log.AppendLine("  ✎ продукт мешка был пустой — поставил «Панировочные сухари»"); }
                else log.AppendLine("  ✖ продукт мешка пустой, а «Панировочные сухари» не найдены — Котлеты → 1");
            }
            else if (pr != null) { ProductDef pd = pr.objectReferenceValue as ProductDef; log.AppendLine($"✔ в мешке: «{(pd != null ? pd.Title : "?")}»"); }
            sso.ApplyModifiedProperties();

            // взять / сыпать / кинуть
            if (go.GetComponent<SupplySackThrow>() == null)
            {
                InteractableItem other = go.GetComponent<InteractableItem>();
                if (other != null) log.AppendLine($"  ✖ на мешке уже есть свой предмет-в-руку «{other.GetType().Name}» — убери его, потом запусти ещё раз");
                else { go.AddComponent<SupplySackThrow>(); log.AppendLine("＋ Supply Sack Throw (F — взять, ПКМ — сыпать, ЛКМ — кинуть)"); }
            }
            else log.AppendLine("✔ Supply Sack Throw");

            // слой: луч F игрока должен его видеть
            int mask = PlayerMask(out string from);
            if (mask == 0) log.AppendLine("  ? не нашёл префаб игрока (PlayerInteractor) — слой не проверял");
            else if ((mask & (1 << go.layer)) == 0)
            {
                int layer = 0;
                for (int i = 0; i < 32; i++) if ((mask & (1 << i)) != 0) { layer = i; break; }
                foreach (PickupItem p in Object.FindObjectsByType<PickupItem>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                    if (p != null && (mask & (1 << p.gameObject.layer)) != 0) { layer = p.gameObject.layer; break; }
                string was = LayerMask.LayerToName(go.layer);
                foreach (Transform t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
                log.AppendLine($"  ✎ слой «{was}» луч F не видит ({from}) — поставил «{LayerMask.LayerToName(layer)}»");
            }
            else log.AppendLine($"✔ слой «{LayerMask.LayerToName(go.layer)}» — луч F видит");
        }

        /// <summary>Маска луча F у игрока: из префаба с PlayerInteractor.</summary>
        internal static int PlayerMask(out string from)
        {
            from = null;
            PlayerInteractor inScene = Object.FindFirstObjectByType<PlayerInteractor>(FindObjectsInactive.Include);
            if (inScene != null) { from = inScene.name; return inScene.InteractMask.value; }
            foreach (string g in AssetDatabase.FindAssets("t:Prefab"))
            {
                GameObject pf = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(g));
                PlayerInteractor pi = pf != null ? pf.GetComponentInChildren<PlayerInteractor>(true) : null;
                if (pi == null) continue;
                from = pf.name;
                return pi.InteractMask.value;
            }
            return 0;
        }
    }
}
#endif
