#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using CatCooks.Food.Supply;
using CatCooks.Food.SupplyEditor;
using FishNet.Object;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using DS = CatCooks.Food.CatCooksDessertSetup;
using SH = CatCooks.Food.CookRecipeBook.Shashlik;

namespace CatCooks.Food
{
    /// <summary>
    /// ШАШЛЫК — ДОСТАВКА (набор 1 «Шашлычная смена»). Меню CatCooks → Шашлык → 2.
    ///
    ///   • «Свиная шея» приезжает КУСКОМ СВИНЬИ — передней частью туши (лопатка с шеей), отдельным куском мяса.
    ///     Префаб — копия куска туши (Meat Cut Settings → Cut Prefab) с видом «свинья», частью «перед», масштабом как у свиной туши.
    ///     Порций в куске — по объёму части (как считает туша) → в каталог (PortionsPerItem), доставка делит нужное на куски.
    ///   • Пресет «Шашлык на арматуре» (горячее) — сырьё ровно по рецепту маринада (CookRecipeBook.Shashlik.For):
    ///       1 порция ужина = 1 шампур = 4 куска = 2 порции шеи; лук ½ на порцию мяса (кольцами), лимон 1 долька на 10 мяса,
    ///       соль 1 доза на 10, перец 1 на 20; соль, перец и лимон — не меньше 1 на ведро маринада (10 мяса в ведро).
    ///     Записан на 40 порций; доставка сама масштабирует 12 / 20 / 30 / 40 котов (по числу игроков) + запас 10 %.
    ///   • Ставит пресет в Supply Delivery и делает его горячим «ужина дня» (Force Hot). Десерт и напиток набора
    ///     (тарт татен, квас) добавятся следующими шагами — пока остаются те, что были.
    /// Нужен шаг 1 (CatCooks → Шашлык → 1): продукты «Свиная шея», «Лимон» и префаб лимона.
    /// </summary>
    public static class CatCooksShashlikSupply
    {
        private const string SupplyRoot = "Assets/CatCooks/Supply";
        private const string CatalogPath = SupplyRoot + "/Resources/SupplyCatalog.asset";
        private const string PresetDir = SupplyRoot + "/Presets";
        public const string PresetTitle = "Шашлык на арматуре";
        private const string PresetFile = "Preset_Set1_Shashlik";
        private const int Base = 40;
        private const int Reserve = 10;
        /// <summary>Блюда набора 1 (названия пресетов): тарт и квас — следующими шагами.</summary>
        public static readonly string[] Set1Dishes = { PresetTitle, "Тарт татен", "Квас" };

        [MenuItem("CatCooks/Шашлык/2. Доставка: шея куском свиньи, пресет «Шашлык», ужин дня", priority = 341)]
        public static void MakeSupply()
        {
            var log = new StringBuilder("ШАШЛЫК → 2. Доставка\n");
            ProductDef neck = DS.Find(SH.Neck), lemon = DS.Find(SH.Lemon), onion = DS.Find("Лук репчатый");
            ProductDef salt = DS.Find("Соль"), pepper = DS.Find("Перец чёрный");
            if (pepper == null) pepper = DS.Find("Перец черный");
            if (neck == null || lemon == null) { log.AppendLine("✖ нет «Свиная шея» / «Лимон» — сначала CatCooks → Шашлык → 1"); DS.Done("Шашлык — доставка", log); return; }
            SupplyCatalog cat = AssetDatabase.LoadAssetAtPath<SupplyCatalog>(CatalogPath);
            if (cat == null) { log.AppendLine("✖ нет каталога доставки — CatCooks → Доставка → 1 и → 3"); DS.Done("Шашлык — доставка", log); return; }

            // ── 1. шея куском свиньи ──
            log.AppendLine("\nСВИНАЯ ШЕЯ — КУСОК СВИНЬИ:");
            int perPiece = NeckPiece(neck, cat, log);

            // ── 2. сколько колец в луковице ──
            int rings = OnionRings(onion, cat, log);

            // ── 3. пресет ──
            log.AppendLine("\nПРЕСЕТ:");
            SH.Plan p40 = SH.For(Base, rings);
            float res = 1f + Reserve / 100f;
            var lines = new List<SupplyPreset.Line>();
            void Add(ProductDef pd, float amount, SupplyUnit u, string note)
            {
                if (pd == null) { log.AppendLine($"  ⚠ строка «{note}» пропущена — нет продукта"); return; }
                lines.Add(new SupplyPreset.Line { Product = pd, Amount = amount, Unit = u, Note = note });
            }
            // мясо и лук — с запасом пресета (обрезь, кривые кольца); лимон, соль и перец — ровно (запас снят делением)
            Add(neck, p40.Meat, SupplyUnit.Portions, $"маринад: {SH.MeatPerServing:0.#} порц. шеи на шампур ({SH.SkewerPieces} куска)");
            Add(onion, p40.Onions, SupplyUnit.Pieces, $"маринад: кольца ½ на порцию мяса ({rings} колец из луковицы)");
            Add(lemon, p40.LemonSlices / (float)SH.LemonSlices / res, SupplyUnit.Pieces, "маринад: долька на 10 мяса, не меньше 1 на ведро (деталь с чертежа)");
            Add(salt, p40.Salt / res, SupplyUnit.Portions, "маринад: доза на 10 мяса, не меньше 1 на ведро");
            Add(pepper, p40.Pepper / res, SupplyUnit.Portions, "маринад: доза на 20 мяса, не меньше 1 на ведро");
            SupplyPreset pr = MakePreset(lines, log);
            if (pr == null) { DS.Done("Шашлык — доставка", log); return; }

            // ── 4. расчёт на 12 / 20 / 30 / 40 ──
            log.AppendLine("\nРАСЧЁТ (как привезёт доставка, по числу игроков):");
            foreach (int cats in new[] { 12, 20, 30, 40 })
            {
                SH.Plan pl = SH.For(cats, rings);
                SupplyPlan plan = SupplyPlanner.Plan(new List<(SupplyPreset, int)> { (pr, cats) }, cat);
                log.AppendLine($"── {cats} котов ({(cats == 12 ? "1 игрок" : cats == 20 ? "2 игрока" : cats == 30 ? "3 игрока" : "4 игрока")}) ──");
                log.AppendLine($"  нужно по рецепту: {pl}");
                if (perPiece > 0) log.AppendLine($"  шеи: {pl.Meat} порц. ≈ {Mathf.CeilToInt(pl.Meat * res / perPiece)} кусков свиньи по {perPiece} порц.");
                foreach (SupplyPlanLine l in plan.Lines)
                    log.AppendLine($"  {(l.Problem == null ? "✔" : "✖")} {(l.Product != null ? l.Product.Title : "?")}: {l.NeedRounded} {(l.Pieces ? "шт." : "порц.")} → {(l.Problem ?? l.Via)}");
            }

            // ── 5. в сцену: меню уровня + горячее ужина дня ──
            log.AppendLine("\nДОСТАВКА В СЦЕНЕ:");
            SupplyDelivery sd = Object.FindFirstObjectByType<SupplyDelivery>(FindObjectsInactive.Include);
            if (sd != null)
            {
                SupplyPresetEditor.SetOnDelivery(sd, "_presets", pr, true);
                var so = new SerializedObject(sd);
                SerializedProperty fh = so.FindProperty("_forceHot");
                if (fh != null) fh.stringValue = pr.Title;
                // ужин дня = ТОЛЬКО блюда набора 1 (старые яйца, клюква, сливки и т.п. больше не едут).
                // Тарт и квас допишутся сюда своими шагами; вернуть всё меню — очистить Only Dishes в Supply Delivery.
                SerializedProperty fd = so.FindProperty("_forceDessert"), fk = so.FindProperty("_forceDrink");
                if (fd != null) fd.stringValue = "";
                if (fk != null) fk.stringValue = "";
                SerializedProperty only = so.FindProperty("_onlyDishes");
                if (only != null)
                {
                    var keep = new List<string> { pr.Title };
                    for (int i = 0; i < only.arraySize; i++)
                    {
                        string t = only.GetArrayElementAtIndex(i).stringValue;
                        if (!string.IsNullOrEmpty(t) && System.Array.IndexOf(Set1Dishes, t) >= 0 && !keep.Contains(t)) keep.Add(t);
                    }
                    only.arraySize = keep.Count;
                    for (int i = 0; i < keep.Count; i++) only.GetArrayElementAtIndex(i).stringValue = keep[i];
                }
                SerializedProperty test = so.FindProperty("_testPreset");
                if (test != null) test.objectReferenceValue = pr;
                so.ApplyModifiedProperties();
                EditorSceneManager.MarkSceneDirty(sd.gameObject.scene);
                log.AppendLine($"✔ ужин дня — только набор 1: «{pr.Title}» (Only Dishes). Яйца, клюква и прочее от котлет/Аляски/морса больше не едут.");
                log.AppendLine("  Тарт татен и квас добавятся в Only Dishes своими шагами. Вернуть старое меню — очистить Only Dishes в Supply Delivery.");
                log.AppendLine("  End — привезти только шашлык (тестовый пресет).");
                log.AppendLine("  СОХРАНИ СЦЕНУ. Хост: Home — новая доставка; End — привезти тестовый пресет.");
            }
            else log.AppendLine("⚠ в сцене нет Supply Delivery — CatCooks → Доставка → 4, потом это меню ещё раз");
            log.AppendLine("\nНовые префабы (кусок шеи, лимон, долька) — в Spawnable Prefabs: Fish-Networking → Refresh Default Prefabs.");
            Selection.activeObject = pr;
            DS.Done("Шашлык — доставка", log);
        }

        // ───────────────────────── кусок шеи ─────────────────────────

        /// <summary>Префаб «Свиная шея» = передняя часть свиньи отдельным куском; запись в каталоге. Возвращает порций в куске.</summary>
        private static int NeckPiece(ProductDef neck, SupplyCatalog cat, StringBuilder log)
        {
            MeatCutSettings st = null;
            foreach (string g in AssetDatabase.FindAssets("t:MeatCutSettings"))
            {
                st = AssetDatabase.LoadAssetAtPath<MeatCutSettings>(AssetDatabase.GUIDToAssetPath(g));
                if (st != null) break;
            }
            if (st == null || st.CutPrefab == null) { log.AppendLine("✖ нет MeatCutSettings / Cut Prefab — CatCooks → Мясо → Новые туши (меню 4 и 6)"); return 0; }

            // свиная туша: масштаб и объём передней части
            Transform front = PorkFront(cat, out GameObject carcassPf);
            if (front == null) { log.AppendLine("✖ не нашёл свиную тушу с частью «лопатка с шеей» (Meat Part Tag) — CatCooks → Мясо → Новые туши"); return 0; }
            float scale = Mathf.Abs(front.lossyScale.x);
            float portionsF = FoodMeasure.MeshVolume(front, false) * 0.6f / FoodMeasure.PortionM3;
            int per = Mathf.Max(2, Mathf.RoundToInt(portionsF));
            log.AppendLine($"  туша «{carcassPf.name}»: перед (лопатка с шеей) — масштаб ×{scale:0.##}, ≈ {portionsF:0.#} порц. мяса");

            string folder = cat != null && !string.IsNullOrEmpty(cat.BaseFolder) && AssetDatabase.IsValidFolder(cat.BaseFolder.TrimEnd('/')) ? cat.BaseFolder.TrimEnd('/') : SupplyRoot + "/Products";
            string path = folder + "/Svinaya_Sheya.prefab";
            string src = AssetDatabase.GetAssetPath(st.CutPrefab);
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null && !AssetDatabase.CopyAsset(src, path)) { log.AppendLine($"✖ не скопировался {src} → {path}"); return 0; }
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                root.name = "Svinaya_Sheya";
                root.transform.localScale = Vector3.one * scale;
                MeatCut mc = root.GetComponent<MeatCut>();
                if (mc == null) { log.AppendLine($"✖ {path}: нет Meat Cut"); return 0; }
                var so = new SerializedObject(mc);
                SerializedProperty sp = so.FindProperty("_species"), pt = so.FindProperty("_part"), prod = so.FindProperty("_product");
                if (sp != null) sp.intValue = (int)MeatSpecies.Pork;
                if (pt != null) pt.intValue = (int)MeatPart.FrontL;
                if (prod != null) prod.objectReferenceValue = neck;
                DS.SetInt(so, "_count", 1);
                DS.SetInt(so, "_startState", (int)FoodState.Raw);
                so.ApplyModifiedPropertiesWithoutUndo();
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            GameObject pf = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (pf == null) return 0;
            NetworkObject no = pf.GetComponent<NetworkObject>();
            if (no == null) { log.AppendLine($"✖ {path}: нет NetworkObject у куска туши"); return 0; }
            Vector3 size = SupplyDelivery.MeasurePrefab(pf);
            if (size.sqrMagnitude < 1e-6f) size = front.GetComponentInChildren<MeshFilter>() != null ? Vector3.Scale(front.GetComponentInChildren<MeshFilter>().sharedMesh.bounds.size, front.lossyScale) : Vector3.one * 0.6f;
            cat.Entries.RemoveAll(e => e == null || e.Prefab == null || e.Product == neck);
            cat.Entries.Add(new SupplyCatalog.Entry { Product = neck, Prefab = no, Source = false, OnPallet = false, Size = size, PortionsPerItem = per });
            EditorUtility.SetDirty(cat);
            AssetDatabase.SaveAssets();
            log.AppendLine($"✔ {path} — кусок свиньи «Свиная шея», {per} порц. (в каталоге, ящик «мясо»)");
            log.AppendLine("  Пилой на ломти → ломти тоже «Свиная шея», порции по объёму (2–12).");
            return per;
        }

        /// <summary>Передняя часть (лопатка с шеей) свиной туши — в префабе туши из каталога или любом префабе с Food Carcass.</summary>
        private static Transform PorkFront(SupplyCatalog cat, out GameObject carcass)
        {
            carcass = null;
            var tried = new HashSet<GameObject>();
            if (cat != null)
                foreach (SupplyCatalog.Entry e in cat.Entries)
                {
                    if (e == null || e.Prefab == null || !tried.Add(e.Prefab.gameObject)) continue;
                    Transform t = FrontIn(e.Prefab.gameObject);
                    if (t != null) { carcass = e.Prefab.gameObject; return t; }
                }
            foreach (string g in AssetDatabase.FindAssets("t:Prefab"))
            {
                GameObject go = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(g));
                if (go == null || !tried.Add(go) || go.GetComponentInChildren<FoodCarcass>(true) == null) continue;
                Transform t = FrontIn(go);
                if (t != null) { carcass = go; return t; }
            }
            return null;
        }

        private static Transform FrontIn(GameObject go)
        {
            if (go.GetComponentInChildren<FoodCarcass>(true) == null) return null;
            foreach (MeatPartTag tag in go.GetComponentsInChildren<MeatPartTag>(true))
                if (tag != null && tag.Species == MeatSpecies.Pork && (tag.Part == MeatPart.FrontL || tag.Part == MeatPart.FrontR)) return tag.transform;
            return null;
        }

        // ───────────────────────── лук ─────────────────────────

        /// <summary>Колец (порций) из одной луковицы — по префабу лука (Food Whole Slicer × порций в кольце).</summary>
        private static int OnionRings(ProductDef onion, SupplyCatalog cat, StringBuilder log)
        {
            int rings = SH.OnionRingsDefault;
            if (onion == null) { log.AppendLine("⚠ нет «Лук репчатый» — лук в пресет не попадёт"); return rings; }
            NetworkObject pf = null;
            foreach (SupplyCatalog.Entry e in cat.For(onion)) if (e != null && !e.Source && e.Prefab != null) { pf = e.Prefab; break; }
            if (pf == null) pf = SupplyCatalog.FindPiecePrefab(onion);
            FoodWholeSlicer ws = pf != null ? pf.GetComponent<FoodWholeSlicer>() : null;
            if (ws != null)
            {
                var so = new SerializedObject(ws);
                SerializedProperty n = so.FindProperty("_sliceCount"), arr = so.FindProperty("_slicePrefabs");
                int count = n != null ? n.intValue : 0, perRing = 1;
                if (arr != null && arr.arraySize > 0 && arr.GetArrayElementAtIndex(0).objectReferenceValue is GameObject sl)
                {
                    FoodPiece fp = sl.GetComponent<FoodPiece>();
                    if (fp != null) { var fso = new SerializedObject(fp); SerializedProperty c = fso.FindProperty("_count"); if (c != null) perRing = Mathf.Max(1, c.intValue); }
                }
                if (count > 0) rings = count * perRing;
            }
            log.AppendLine($"\nЛУК: из луковицы {rings} порц. колец{(ws == null ? " (по умолчанию — у префаба лука нет Food Whole Slicer)" : "")}");
            return rings;
        }

        // ───────────────────────── пресет ─────────────────────────

        private static SupplyPreset MakePreset(List<SupplyPreset.Line> lines, StringBuilder log)
        {
            Dir(PresetDir);
            string path = $"{PresetDir}/{PresetFile}.asset";
            SupplyPreset pr = AssetDatabase.LoadAssetAtPath<SupplyPreset>(path);
            bool fresh = pr == null;
            if (fresh) pr = ScriptableObject.CreateInstance<SupplyPreset>();
            pr.Title = PresetTitle; pr.Course = SupplyCourse.Hot; pr.IsDessert = false; pr.InMenu = true;
            pr.Portions = Base; pr.BaseServings = Base; pr.ReservePercent = Reserve; pr.LimitedStock = true;
            pr.Lines = lines;
            if (fresh) AssetDatabase.CreateAsset(pr, path); else EditorUtility.SetDirty(pr);
            AssetDatabase.SaveAssets();
            log.AppendLine($"{(fresh ? "＋" : "✔")} {path}: «{pr.Title}», горячее, записан на {Base} порц., запас {Reserve} % ({lines.Count} строк)");
            foreach (SupplyPreset.Line l in lines) log.AppendLine($"    {l.Product.Title}: {l.Amount:0.##} {UnitName(l.Unit)} — {l.Note}");
            return pr;
        }

        private static string UnitName(SupplyUnit u) => u == SupplyUnit.Pieces ? "шт." : u == SupplyUnit.Trowels ? "маст." : u == SupplyUnit.Shovels ? "лоп." : u == SupplyUnit.Buckets ? "вёд." : "порц.";

        private static void Dir(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            Dir(parent);
            AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
        }
    }
}
#endif
