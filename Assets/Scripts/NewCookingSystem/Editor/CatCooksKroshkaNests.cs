#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using FishNet.Object;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using DS = CatCooks.Food.CatCooksDessertSetup;
using KR = CatCooks.Food.CookRecipeBook.Kroshka;

namespace CatCooks.Food
{
    /// <summary>
    /// КРОШКА-КАРТОШКА → 3. Места для гнёзд на решётке духовки-бочки + проверка рулона пенофола.
    ///
    /// v178: никаких противней. Решётку духовки ЛОГИЧЕСКИ делит на 2 места (3 — если полость длиннее 2.4 м) вдоль
    /// длинной стороны. На месте ничего нет, пока игрок не сделает гнездо пенофолом (ЛКМ держать) — тогда там
    /// появляется лодочка из пенофола; ещё ЛКМ — закрыта сверху. Сколько картошин влезет — пишет в отчёт.
    /// Объект «Гнёзда крошки-картошки» — дочерний у духовки: Network Object + Kroshka Oven Nests, места — пустышки.
    /// Повторный запуск — пересобирает (старые гнёзда v177 с противнями удаляются).
    ///
    /// РУЛОН ПЕНОФОЛА: проверяет каждый Foil Roll Item в сцене (сетевой ID, Rigidbody, коллайдер, слой, Can Pickup)
    /// и чинит, что можно, — чтобы его можно было взять в руки (F).
    /// </summary>
    public static class CatCooksKroshkaNests
    {
        private const string RootName = "Гнёзда крошки-картошки";
        private const string MatDir = "Assets/CatCooks/Supply/Materials";
        private const float Gap = 0.06f, Margin = 0.06f;

        [MenuItem("CatCooks/Блюда/Основные/Крошка-картошка/3. Места для гнёзд на решётке духовки + рулон пенофола", priority = 362)]
        public static void Make()
        {
            var log = new StringBuilder("КРОШКА-КАРТОШКА → 3. Места для гнёзд на решётке\n");
            const string title = "Крошка-картошка — гнёзда";
            var ovens = new List<BakeOven>();
            if (Selection.activeGameObject != null)
            {
                BakeOven sel = Selection.activeGameObject.GetComponentInParent<BakeOven>();
                if (sel != null) ovens.Add(sel);
            }
            if (ovens.Count == 0) ovens.AddRange(Object.FindObjectsByType<BakeOven>(FindObjectsInactive.Include, FindObjectsSortMode.None));
            if (ovens.Count == 0) log.AppendLine("✖ в сцене нет духовки-бочки (Bake Oven)");

            Material foil = Mat("M_Penofol_Cover", new Color(0.66f, 0.68f, 0.72f), log);
            int total = 0;
            foreach (BakeOven oven in ovens) total += BuildFor(oven, foil, log);

            log.AppendLine("\nРУЛОН ПЕНОФОЛА:");
            CheckRolls(log);

            log.AppendLine("\nСЕТЬ:");
            CatCooks.SiteTools.CCFixSceneNetworkIds.Fix();
            log.AppendLine("✔ сетевые ID сцены розданы (подробно — отдельным сообщением «[Сеть] Scene Id»)");
            AssetDatabase.SaveAssets();

            log.AppendLine($"\nИТОГО картошин за одну закладку: {total} (на 12 котов нужно 12, на 40 — 40: печь партиями или ещё духовку)");
            log.AppendLine("\nКАК ИГРАТЬ (хост):");
            log.AppendLine("  1. Раскочегарить духовку на костре (≥120 °C).");
            log.AppendLine("  2. Пенофол в руку (F) → навести на решётку в духовке → ЛКМ держать ~1.5 с: на этом месте гнездо-лодочка из пенофола.");
            log.AppendLine("  3. Мытые картофелины бросать в гнездо — встают рядами. F — забрать.");
            log.AppendLine("  4. Пенофолом ЛКМ по гнезду ещё раз — закрыто сверху.");
            log.AppendLine($"  5. Ждать ~{KR.BakeSeconds:0} с при полном жаре (1 игровой час) → ПКМ пенофолом — открыть, картошка «Запечённое».");
            log.AppendLine("     Без пенофола сверху (открытая лодочка, голая решётка) картошка печётся в 2.5 раза быстрее и уходит в уголь.");
            log.AppendLine("  ПКМ по открытому гнезду — снять его. Взгляд на решётку — подсказка.");
            log.AppendLine("\nСОХРАНИ СЦЕНУ.");
            DS.Done(title, log);
        }

        private static int BuildFor(BakeOven oven, Material foil, StringBuilder log)
        {
            log.AppendLine($"\nДУХОВКА «{oven.name}»:");
            var oso = new SerializedObject(oven);
            SerializedProperty chP = oso.FindProperty("_chamber");
            Collider chamber = chP != null ? chP.objectReferenceValue as Collider : null;
            if (chamber == null) { log.AppendLine("  ✖ у духовки нет полости (Chamber) — нечем мерить, пропускаю"); return 0; }

            Transform old = oven.transform.Find(RootName);
            if (old != null) { Undo.DestroyObjectImmediate(old.gameObject); log.AppendLine("  − старые гнёзда (v177, противни) удалены"); }

            Vector3 op = oven.transform.position;
            Quaternion or = oven.transform.rotation, inv = Quaternion.Inverse(or);
            Vector3 mn = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue), mx = -mn;
            foreach (Vector3 w in Corners(chamber))
            {
                Vector3 l = inv * (w - op);
                mn = Vector3.Min(mn, l); mx = Vector3.Max(mx, l);
            }
            Vector3 size = mx - mn;
            bool longX = size.x >= size.z;
            float lenLong = (longX ? size.x : size.z) - Margin * 2f, lenShort = (longX ? size.z : size.x) - Margin * 2f;
            int count = lenLong >= 2.4f ? 3 : 2;
            log.AppendLine($"  полость {size.x:0.00}×{size.y:0.00}×{size.z:0.00} м → решётка делится на {count} места вдоль {(longX ? "X" : "Z")}");

            var root = new GameObject(RootName);
            Undo.RegisterCreatedObjectUndo(root, RootName);
            root.transform.SetParent(oven.transform, false);
            root.transform.SetPositionAndRotation(op, or);
            Vector3 ls = oven.transform.lossyScale;
            root.transform.localScale = new Vector3(1f / Mathf.Max(1e-4f, ls.x), 1f / Mathf.Max(1e-4f, ls.y), 1f / Mathf.Max(1e-4f, ls.z));
            root.layer = oven.gameObject.layer;
            DS.AddByName(root, "NetworkObject", log);
            KroshkaOvenNests nests = root.AddComponent<KroshkaOvenNests>();

            var zones = new Transform[count];
            var sizes = new Vector3[count];
            float seg = (lenLong - Gap * (count - 1)) / count;
            Vector3 center = (mn + mx) * 0.5f;
            Physics.SyncTransforms();
            for (int i = 0; i < count; i++)
            {
                float along = -lenLong * 0.5f + seg * (i + 0.5f) + Gap * i;
                Vector3 c = longX ? new Vector3(center.x + along, 0f, center.z) : new Vector3(center.x, 0f, center.z + along);
                c.y = FloorY(oven, chamber, op, or, c, mn.y, mx.y, out bool grate);
                float w = longX ? seg : lenShort, d = longX ? lenShort : seg;
                float h = Mathf.Clamp(mx.y - c.y - 0.05f, 0.25f, 0.5f);
                var z = new GameObject($"Место гнезда {i + 1}");
                z.layer = oven.gameObject.layer;
                z.transform.SetParent(root.transform, false);
                z.transform.localPosition = c;
                z.transform.localRotation = Quaternion.identity;
                zones[i] = z.transform;
                sizes[i] = new Vector3(w, h, d);
                if (!grate) log.AppendLine($"  ⚠ место {i + 1}: решётку лучом не нашёл — гнездо на дне полости");
            }
            nests.EditorSetup(zones, sizes, chamber, foil);
            int cap = 0;
            for (int i = 0; i < count; i++)
            {
                int ci = nests.EditorCapacity(i);
                cap += ci;
                log.AppendLine($"  ＋ место {i + 1}: {sizes[i].x:0.00}×{sizes[i].z:0.00} м — до {ci} картошин");
            }
            EditorSceneManager.MarkSceneDirty(oven.gameObject.scene);
            log.AppendLine($"  ✔ в духовке «{oven.name}» за одну закладку: {cap} картошин");
            return cap;
        }

        /// <summary>Верх решётки: луч сверху полости вниз — первая деталь самой духовки; нет — низ полости.</summary>
        private static float FloorY(BakeOven oven, Collider chamber, Vector3 op, Quaternion or, Vector3 local, float minY, float maxY, out bool grate)
        {
            Vector3 start = op + or * new Vector3(local.x, maxY - 0.02f, local.z);
            Vector3 down = or * Vector3.down;
            float best = float.MaxValue;
            foreach (RaycastHit h in Physics.RaycastAll(start, down, maxY - minY + 0.1f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (h.collider == null || h.collider == chamber || !h.collider.transform.IsChildOf(oven.transform)) continue;
                if (h.collider.GetComponentInParent<KroshkaOvenNests>() != null) continue;
                if (h.distance < best) best = h.distance;
            }
            grate = best < float.MaxValue;
            return grate ? maxY - 0.02f - best + 0.003f : minY + 0.02f;
        }

        private static IEnumerable<Vector3> Corners(Collider c)
        {
            if (c is BoxCollider b)
            {
                Vector3 h = b.size * 0.5f;
                for (int i = 0; i < 8; i++)
                    yield return b.transform.TransformPoint(b.center + new Vector3((i & 1) == 0 ? -h.x : h.x, (i & 2) == 0 ? -h.y : h.y, (i & 4) == 0 ? -h.z : h.z));
                yield break;
            }
            Bounds bb = c.bounds;
            for (int i = 0; i < 8; i++)
                yield return bb.center + Vector3.Scale(bb.extents, new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
        }

        // ───────────────────────── рулон пенофола ─────────────────────────

        /// <summary>Почему рулон не берётся в руки: проверить и починить, что можно.</summary>
        private static void CheckRolls(StringBuilder log)
        {
            FoilRollItem[] rolls = Object.FindObjectsByType<FoilRollItem>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (rolls.Length == 0) { log.AppendLine("  ✖ рулона пенофола в сцене нет → CatCooks → Брискет → 3 (сделает рулон)"); return; }

            // слой обычных инструментов (самый частый у берущихся предметов сцены)
            var layers = new Dictionary<int, int>();
            foreach (InteractableItem it in Object.FindObjectsByType<InteractableItem>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (it == null || it is FoilRollItem || !it.CanPickup) continue;
                int l = it.gameObject.layer;
                layers[l] = layers.TryGetValue(l, out int n) ? n + 1 : 1;
            }
            int toolLayer = -1, best = 0;
            foreach (KeyValuePair<int, int> kv in layers) if (kv.Value > best) { best = kv.Value; toolLayer = kv.Key; }

            foreach (FoilRollItem fr in rolls)
            {
                GameObject go = fr.gameObject;
                log.AppendLine($"  «{Path(go.transform)}»:");
                int fixes = 0;
                if (!go.activeInHierarchy) log.AppendLine("    ⚠ объект выключен (или выключен родитель) — включи");
                var so = new SerializedObject(fr);
                SerializedProperty cp = so.FindProperty("_canPickup");
                if (cp != null && !cp.boolValue) { cp.boolValue = true; so.ApplyModifiedPropertiesWithoutUndo(); fixes++; log.AppendLine("    ＋ Can Pickup включён"); }

                NetworkObject no = go.GetComponent<NetworkObject>();
                if (no == null) { DS.AddByName(go, "NetworkObject", log); fixes++; no = go.GetComponent<NetworkObject>(); }
                if (go.GetComponent("NetworkTransform") == null) { DS.AddByName(go, "NetworkTransform", log); fixes++; }
                if (no != null && !no.IsSceneObject) log.AppendLine("    ✖ у рулона НЕ БЫЛО сетевого ID сцены — сеть его не создавала, поэтому F не работал. ID раздаётся ниже (СЕТЬ)");
                NetworkObject parentNo = go.transform.parent != null ? go.transform.parent.GetComponentInParent<NetworkObject>() : null;
                if (parentNo != null) log.AppendLine($"    ⚠ рулон лежит ВНУТРИ сетевого объекта «{parentNo.name}» — вытащи его в корень сцены (иначе брать нельзя)");

                Rigidbody rb = go.GetComponent<Rigidbody>();
                if (rb == null) { rb = go.AddComponent<Rigidbody>(); rb.mass = 1f; rb.interpolation = RigidbodyInterpolation.Interpolate; fixes++; log.AppendLine("    ＋ Rigidbody"); }
                if (rb.isKinematic) { rb.isKinematic = false; fixes++; log.AppendLine("    ＋ Rigidbody: Is Kinematic выключен"); }

                bool col = false;
                foreach (Collider c in go.GetComponentsInChildren<Collider>(true))
                    if (c != null && c.enabled && !c.isTrigger) { col = true; break; }
                if (!col)
                {
                    BoxCollider bc = go.GetComponent<BoxCollider>();
                    if (bc == null) bc = go.AddComponent<BoxCollider>();
                    bc.enabled = true; bc.isTrigger = false;
                    bc.center = Vector3.zero; bc.size = new Vector3(0.46f, 0.15f, 0.15f);
                    fixes++; log.AppendLine("    ＋ Box Collider (твёрдый) — луч F должен попадать в рулон");
                }

                if (toolLayer >= 0 && go.layer != toolLayer)
                {
                    string was = LayerMask.LayerToName(go.layer);
                    foreach (Transform t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = toolLayer;
                    fixes++;
                    log.AppendLine($"    ＋ слой «{was}» → «{LayerMask.LayerToName(toolLayer)}» (как у остальных инструментов, {best} шт.)");
                }

                int pickups = go.GetComponents<InteractableItem>().Length;
                if (pickups > 1) log.AppendLine($"    ⚠ на рулоне {pickups} компонента-предмета (Pickup Item / Interactable) — оставь один Foil Roll Item");

                if (fixes > 0) { EditorUtility.SetDirty(go); EditorSceneManager.MarkSceneDirty(go.scene); }
                log.AppendLine(fixes == 0 && no != null && no.IsSceneObject && parentNo == null
                    ? "    ✔ настроен правильно. Если всё равно не берётся — пришли строки Console при нажатии F"
                    : "    ✔ починено — сохрани сцену и попробуй F");
            }
        }

        private static string Path(Transform t)
        {
            string p = t.name;
            for (Transform x = t.parent; x != null && p.Length < 160; x = x.parent) p = x.name + "/" + p;
            return p;
        }

        private static Material Mat(string name, Color c, StringBuilder log)
        {
            string path = MatDir + "/" + name + ".mat";
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m != null)
            {
                // v179: пенофол — серебро потемнее (белым листом не смотрится)
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
                if (m.HasProperty("_Color")) m.SetColor("_Color", c);
                EditorUtility.SetDirty(m);
                return m;
            }
            if (!AssetDatabase.IsValidFolder(MatDir)) DS.EnsureDir(MatDir);
            Shader sh = Shader.Find("CatCooks/Toon Props");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Lit");
            m = new Material(sh) { name = name };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            if (m.HasProperty("_SpecIntensity")) m.SetFloat("_SpecIntensity", 1.2f);
            if (m.HasProperty("_SpecSize")) m.SetFloat("_SpecSize", 0.25f);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.75f);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0.6f);
            AssetDatabase.CreateAsset(m, path);
            log.AppendLine($"＋ материал {path}");
            return m;
        }
    }
}
#endif
