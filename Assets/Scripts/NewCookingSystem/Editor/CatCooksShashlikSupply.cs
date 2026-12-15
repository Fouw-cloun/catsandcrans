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
    ///   • v151: «Свиная шея» приезжает ДЛИННЫМ КУСКОМ мяса (CatCooksShashlikMeat): пилой поперёк — 8 ровных кусков под шампур.
    ///   • Пресет «Шашлык на арматуре» (горячее) — сырьё ровно по рецепту маринада (CookRecipeBook.Shashlik.For):
    ///       1 порция ужина = 1 шампур = 3 куска = 3 порции шеи; лук ½ на порцию мяса (кольцами), лимон 1 долька на 10 мяса,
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

        [MenuItem("CatCooks/Блюда/Гриль/Шашлык/2. Доставка: шея куском свиньи, пресет «Шашлык», ужин дня", priority = 341)]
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
            log.AppendLine("\nСВИНАЯ ШЕЯ — ДЛИННЫЙ КУСОК (пилой поперёк на куски):");
            int perPiece = CatCooksShashlikMeat.Ensure(neck, cat, log);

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
            // v152: уксус — по рецепту можно вместо лимона (или вместе): банкой, столько же доз, сколько долек лимона
            ProductDef vinegar = DS.Find("Уксус");
            if (vinegar == null) vinegar = DS.Find("Уксус столовый");
            if (vinegar == null) vinegar = DS.Find("Яблочный уксус");
            if (vinegar != null) Add(vinegar, p40.LemonSlices / res, SupplyUnit.Portions, "маринад: доза на 10 мяса — вместо лимона (деталь та же)");
            else log.AppendLine("  ⚠ нет продукта «Уксус» — в доставке только лимон");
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
                if (perPiece > 0) log.AppendLine($"  шеи: {pl.Meat} порц. ≈ {Mathf.CeilToInt(pl.Meat * res / perPiece)} длинных кусков шеи по {perPiece} кусков (= порц.)");
                foreach (SupplyPlanLine l in plan.Lines)
                    log.AppendLine($"  {(l.Problem == null ? "✔" : "✖")} {(l.Product != null ? l.Product.Title : "?")}: {l.NeedRounded} {(l.Pieces ? "шт." : "порц.")} → {(l.Problem ?? l.Via)}");
                log.AppendLine("  " + CratesLine(plan, cat));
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
            log.AppendLine();
            CatCooksShashlikMeat.RefreshNetworkPrefabs(log);
            Selection.activeObject = pr;
            DS.Done("Шашлык — доставка", log);
        }

        /// <summary>v154: как разложится по ящикам: «ящики: SupplyCrate_S ×2, SupplyCrate_Myaso_Sheya ×6 · на площадке 0».</summary>
        private static string CratesLine(SupplyPlan plan, SupplyCatalog cat)
        {
            var pallet = new List<SupplyItem>();
            List<SupplyDelivery.CratePack> packs = SupplyDelivery.PackCrates(plan.Items, 120, pallet, cat.CrateKinds());
            var names = new List<string>();
            var counts = new List<int>();
            foreach (SupplyDelivery.CratePack pk in packs)
            {
                string n = pk.kind.Prefab != null ? pk.kind.Prefab.name : "ящик";
                int i = names.IndexOf(n);
                if (i < 0) { names.Add(n); counts.Add(1); } else counts[i]++;
            }
            var parts = new List<string>();
            for (int i = 0; i < names.Count; i++) parts.Add($"{names[i]} ×{counts[i]}");
            var loose = new List<string>();
            foreach (SupplyItem it in pallet) { string t = it.Product != null ? it.Product.Title : "?"; if (!loose.Contains(t)) loose.Add(t); }
            return $"ящики: {(parts.Count > 0 ? string.Join(", ", parts) : "—")} · на площадке без ящика: {pallet.Count}" +
                   (loose.Count > 0 ? $" ({string.Join(", ", loose)})" : "");
        }

        // ───────────────────────── 4. проверка ─────────────────────────

        /// <summary>
        /// v154: ВСЁ ЛИ ЕСТЬ ДЛЯ ШАШЛЫКА — продукты, правила резки, префабы (шея, кусок, лимон, долька), ящик «МЯСО»,
        /// каталог доставки, сетевые хеши, пресет, ужин дня в сцене, карточки рецепта и расчёт на 40 котов.
        /// Ничего не меняет — только пишет отчёт. Красное (✖) — чинится «Шашлык → 1» и «Шашлык → 2».
        /// </summary>
        [MenuItem("CatCooks/Блюда/Гриль/Шашлык/4. Проверка: всё ли есть для шашлыка", priority = 343)]
        public static void Check()
        {
            var log = new StringBuilder("ШАШЛЫК → 4. Проверка\n");
            int bad = 0, warn = 0;
            void Ok(bool cond, string good, string fail) { if (cond) log.AppendLine("  ✔ " + good); else { log.AppendLine("  ✖ " + fail); bad++; } }
            void Soft(bool cond, string good, string fail) { if (cond) log.AppendLine("  ✔ " + good); else { log.AppendLine("  ⚠ " + fail); warn++; } }

            // ── продукты ──
            log.AppendLine("\nПРОДУКТЫ (база):");
            ProductDef neck = DS.Find(SH.Neck), lemon = DS.Find(SH.Lemon), onion = DS.Find("Лук репчатый");
            ProductDef salt = DS.Find("Соль"), pepper = DS.Find("Перец чёрный");
            if (pepper == null) pepper = DS.Find("Перец черный");
            ProductDef vinegar = DS.Find("Уксус");
            if (vinegar == null) vinegar = DS.Find("Уксус столовый");
            if (vinegar == null) vinegar = DS.Find("Яблочный уксус");
            ProductDef inMar = DS.Find(SH.InMarinade), mar = DS.Find(SH.Marinated), over = DS.Find(SH.Over);
            Ok(neck != null, $"«{SH.Neck}» — основа", $"нет «{SH.Neck}» → Шашлык → 1");
            Ok(onion != null, "«Лук репчатый» — кольцами ½ на порцию мяса", "нет «Лук репчатый»");
            Ok(salt != null, "«Соль» — доза на 10 мяса", "нет «Соль»");
            Ok(pepper != null, $"«{(pepper != null ? pepper.Title : "Перец чёрный")}» — доза на 20 мяса", "нет «Перец чёрный»");
            Ok(lemon != null, $"«{SH.Lemon}» — долька на 10 мяса (деталь с чертежа)", $"нет «{SH.Lemon}» → Шашлык → 1");
            Soft(vinegar != null, $"«{(vinegar != null ? vinegar.Title : "Уксус")}» — можно вместо лимона", "нет уксуса — едет только лимон");
            Ok(inMar != null, $"«{SH.InMarinade}» — после перемешивания", $"нет «{SH.InMarinade}» → Шашлык → 1");
            Ok(mar != null, $"«{SH.Marinated}» — результат (после 2 игровых часов)", $"нет «{SH.Marinated}» → Шашлык → 1");
            Soft(over != null, $"«{SH.Over}» — ошибка (забыл ещё на 8 ч)", $"нет «{SH.Over}» — перемаринования не будет");

            // ── правила ──
            log.AppendLine("\nОБРАБОТКА:");
            if (neck != null) Ok(HasRule(neck, FoodState.Raw, FoodProcess.Cut, FoodState.Pieces), "шея: сырая → резать (пила) → кусочки", "шея: нет правила «сырая → резать → кусочки» → Шашлык → 2");
            if (lemon != null)
            {
                Ok(HasRule(lemon, FoodState.Raw, FoodProcess.Cut, FoodState.Pieces), "лимон: резать → дольки", "лимон: нет правила «резать → кусочки» → Шашлык → 1");
                Soft(HasRule(lemon, FoodState.Dirty, FoodProcess.Wash, FoodState.Washed) || HasRule(lemon, FoodState.Raw, FoodProcess.Wash, FoodState.Washed), "лимон: мыть", "лимон: нет правила «мыть» (не страшно)");
            }

            // ── префабы и каталог ──
            log.AppendLine("\nПРЕФАБЫ И ДОСТАВКА:");
            SupplyCatalog cat = AssetDatabase.LoadAssetAtPath<SupplyCatalog>(CatalogPath);
            Ok(cat != null, "каталог доставки", "нет каталога — Доставка → 1 и → 3");
            if (cat != null)
            {
                NetworkObject logPf = null;
                if (neck != null) foreach (SupplyCatalog.Entry e in cat.For(neck)) if (!e.Source && e.Prefab != null) { logPf = e.Prefab; break; }
                Ok(logPf != null, $"шея в каталоге: {(logPf != null ? AssetDatabase.GetAssetPath(logPf) : "")}", "шеи нет в каталоге → Шашлык → 2");
                if (logPf != null)
                {
                    Transform model = logPf.transform.Find("Model");
                    Ok(model != null && (model.localScale - Vector3.one).sqrMagnitude < 1e-3f && (logPf.transform.localScale - Vector3.one).sqrMagnitude < 1e-3f,
                       $"шея: масштаб ×{CatCooksShashlikMeat.MeatScale:0.##} запечён в меш (Scale у объектов = 1)",
                       "у шеи стоит Scale на объекте (старая сборка или правили руками) — Шашлык → 3; размер меняй меню «Масштаб мяса»");
                    FoodWholeSlicer ws = logPf.GetComponent<FoodWholeSlicer>();
                    GameObject chunk = null;
                    if (ws != null)
                    {
                        var wso = new SerializedObject(ws);
                        SerializedProperty arr = wso.FindProperty("_slicePrefabs");
                        if (arr != null && arr.arraySize > 0) chunk = arr.GetArrayElementAtIndex(0).objectReferenceValue as GameObject;
                    }
                    Ok(ws != null && chunk != null, $"шея режется пилой на {SH.NeckLogPieces} кусков → {(chunk != null ? chunk.name : "")}", "у шеи нет Food Whole Slicer с куском → Шашлык → 2");
                    if (chunk != null)
                    {
                        Transform cm = chunk.transform.Find("Model");
                        Vector3 cs = SupplyDelivery.MeasurePrefab(chunk);
                        Ok(chunk.GetComponent<FoodPiece>() != null, $"кусок под шампур: {cs.x:0.00}×{cs.y:0.00}×{cs.z:0.00} м{(cm != null && (cm.localScale - Vector3.one).sqrMagnitude > 1e-3f ? " ⚠ Scale у Model не 1 — Шашлык → 3" : "")}", "у куска нет Food Piece");
                        Ok(Hash(chunk.GetComponent<NetworkObject>()), "кусок: сетевой хеш есть", "кусок: AssetPathHash 0 → Шашлык → Починить сетевые префабы");
                    }
                    Ok(Hash(logPf), "шея: сетевой хеш есть", "шея: AssetPathHash 0 → Шашлык → Починить сетевые префабы");
                    Vector3 ls = SupplyDelivery.MeasurePrefab(logPf.gameObject);
                    if (SupplyOwnCrate.Of(logPf, out SupplyCatalog.CrateKind kind, out _))
                    {
                        Ok(SupplyCrate.FitsEmpty(ls, kind.Inner), $"ящик «МЯСО» {kind.Prefab.name}: снаружи {kind.Outer.x:0.0}×{kind.Outer.y:0.0}×{kind.Outer.z:0.0} м — кусок {ls.x:0.0}×{ls.y:0.00}×{ls.z:0.00} влезает",
                           $"кусок {ls.x:0.0}×{ls.y:0.00}×{ls.z:0.00} не влезает в {kind.Prefab.name} → Шашлык → 3 (ящик подгонится)");
                        Ok(Hash(kind.Prefab), "ящик «МЯСО»: сетевой хеш есть", "ящик «МЯСО»: AssetPathHash 0 → Шашлык → Починить сетевые префабы");
                        // v155: ящик по размеру куска (не больше чем на ~25 % длиннее и не шире 2 кусков + запас)
                        bool snug = kind.Inner.x <= ls.x * 1.25f + 0.3f && kind.Inner.z <= CatCooksShashlikMeat.LogsPerRow * (ls.z + 0.02f) * 1.3f + 0.3f;
                        Ok(snug, $"ящик по размеру куска ({CatCooksShashlikMeat.LogsPerRow} в ряд × {CatCooksShashlikMeat.LogLayers} слоя)",
                           $"ящик «МЯСО» великоват для куска ({kind.Inner.x:0.0} м против {ls.x:0.0} м) — Шашлык → 3 подгонит ящик под мясо");
                    }
                    else { log.AppendLine("  ✖ у шеи нет своего ящика (Supply Own Crate) — поедет россыпью на площадке → Шашлык → 3"); bad++; }
                }
                foreach (ProductDef pd in new[] { onion, lemon, salt, pepper, vinegar })
                {
                    if (pd == null) continue;
                    NetworkObject pf = null;
                    bool src = false;
                    foreach (SupplyCatalog.Entry e in cat.For(pd)) if (e.Prefab != null) { pf = e.Prefab; src = e.Source; break; }
                    if (pf == null) { log.AppendLine($"  ⚠ «{pd.Title}»: нет в каталоге — приедет в ведре (если есть ведро)"); warn++; continue; }
                    Ok(Hash(pf), $"«{pd.Title}» → {pf.name}{(src ? " (источник)" : "")}", $"«{pd.Title}» → {pf.name}: AssetPathHash 0 → Шашлык → Починить сетевые префабы");
                }
                Soft(AssetDatabase.LoadAssetAtPath<GameObject>(SupplyRoot + "/Products/Limon_Dolka.prefab") != null, "долька лимона (Limon_Dolka)", "нет префаба дольки лимона → Шашлык → 1");
            }

            // ── шаг 2: шампуры ──
            log.AppendLine("\nШАМПУРЫ (шаг 2):");
            GameObject skPf = AssetDatabase.LoadAssetAtPath<GameObject>(CatCooksShashlikSkewers.SkewerPath);
            ShashlikSkewer sk = skPf != null ? skPf.GetComponent<ShashlikSkewer>() : null;
            Ok(sk != null, $"шампур-арматура {CatCooksShashlikSkewers.SkewerPath} — на {(sk != null ? sk.MaxPieces : 0)} куска", "нет шампура → Шашлык → 5");
            if (skPf != null) Ok(Hash(skPf.GetComponent<NetworkObject>()), "шампур: сетевой хеш есть", "шампур: AssetPathHash 0 → Шашлык → Починить сетевые префабы");
            ShashlikSkewerRack rk = Object.FindFirstObjectByType<ShashlikSkewerRack>(FindObjectsInactive.Include);
            Ok(rk != null, $"стойка с арматурой в сцене: «{(rk != null ? rk.name : "")}», за день до {(rk != null ? rk.MaxTotal : 0)} шампуров", "в сцене нет стойки с шампурами → Шашлык → 5");

            // ── пресет ──
            log.AppendLine("\nПРЕСЕТ:");
            SupplyPreset pr = AssetDatabase.LoadAssetAtPath<SupplyPreset>($"{PresetDir}/{PresetFile}.asset");
            Ok(pr != null, $"«{PresetTitle}» ({PresetDir}/{PresetFile}.asset)", "нет пресета → Шашлык → 2");
            if (pr != null)
                foreach (ProductDef pd in new[] { neck, onion, lemon, salt, pepper, vinegar })
                {
                    if (pd == null) continue;
                    SupplyPreset.Line l = pr.Lines != null ? pr.Lines.Find(x => x != null && x.Product == pd) : null;
                    if (pd == vinegar) Soft(l != null, $"строка «{pd.Title}»: {(l != null ? l.Amount : 0f):0.##} {(l != null ? UnitName(l.Unit) : "")}", $"нет строки «{pd.Title}» → Шашлык → 2");
                    else Ok(l != null, $"строка «{pd.Title}»: {(l != null ? l.Amount : 0f):0.##} {(l != null ? UnitName(l.Unit) : "")}", $"нет строки «{pd.Title}» → Шашлык → 2");
                }

            // ── сцена ──
            log.AppendLine("\nСЦЕНА:");
            SupplyDelivery sd = Object.FindFirstObjectByType<SupplyDelivery>(FindObjectsInactive.Include);
            Ok(sd != null, "Supply Delivery в сцене", "нет Supply Delivery → Доставка → 4");
            if (sd != null && pr != null)
            {
                var so = new SerializedObject(sd);
                SerializedProperty ps = so.FindProperty("_presets"), only = so.FindProperty("_onlyDishes"), fh = so.FindProperty("_forceHot");
                bool inList = false, inOnly = false;
                if (ps != null) for (int i = 0; i < ps.arraySize; i++) if (ps.GetArrayElementAtIndex(i).objectReferenceValue == pr) inList = true;
                if (only != null) for (int i = 0; i < only.arraySize; i++) if (only.GetArrayElementAtIndex(i).stringValue == pr.Title) inOnly = true;
                Ok(inList, "пресет в меню доставки", "пресета нет в Supply Delivery → Шашлык → 2 и сохранить сцену");
                Ok(fh != null && fh.stringValue == pr.Title, "горячее ужина дня — шашлык (Force Hot)", "Force Hot не шашлык → Шашлык → 2");
                Soft(inOnly, "Only Dishes — набор 1 (старые продукты не едут)", "Only Dishes без шашлыка — приедут продукты старых блюд");
            }
            bool bucket = false;
            foreach (Cookware cw in Object.FindObjectsByType<Cookware>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (cw != null && cw.Def != null && cw.Def.Title != null && cw.Def.Title.ToLowerInvariant().Contains("ведро")) { bucket = true; break; }
            Soft(bucket, "ведро в сцене (маринад — в ведре по 10 кусков)", "в сцене нет ведра (Cookware «Ведро») — мариновать не в чем");

            // ── рецепт ──
            log.AppendLine("\nРЕЦЕПТ:");
            bool db = Object.FindAnyObjectByType<FoodDatabase>() != null;
            if (!db) { log.AppendLine("  ⚠ в открытой сцене нет Food Database — карточки рецепта не проверить (в игре соберутся сами)"); warn++; }
            else
            {
                Ok(CookRecipeBook.HasBookRecipe(SH.Marinated), $"карточка «{SH.Marinated}»: шея + лук + соль + перец (+ лимон/уксус) → мешать {SH.MixSeconds:0} с → выдержать", $"карточки «{SH.Marinated}» нет в книге — нет продуктов шага 1 или «Лук репчатый»");
                Soft(CookRecipeBook.HasBookRecipe(SH.Over), $"карточка-ошибка «{SH.Over}»", $"карточки «{SH.Over}» нет");
            }

            // ── расчёт ──
            if (cat != null && pr != null)
            {
                log.AppendLine("\nРАСЧЁТ НА 40 КОТОВ (как привезёт доставка):");
                SupplyPlan plan = SupplyPlanner.Plan(new List<(SupplyPreset, int)> { (pr, Base) }, cat);
                foreach (SupplyPlanLine l in plan.Lines)
                {
                    bool fine = l.Problem == null;
                    if (!fine) bad++;
                    log.AppendLine($"  {(fine ? "✔" : "✖")} {(l.Product != null ? l.Product.Title : "?")}: {l.NeedRounded} {(l.Pieces ? "шт." : "порц.")} → {(l.Problem ?? l.Via)}");
                }
                log.AppendLine("  " + CratesLine(plan, cat));
            }

            log.AppendLine(bad == 0 ? $"\n✔ ВСЁ НА МЕСТЕ{(warn > 0 ? $" (предупреждений: {warn})" : "")}" : $"\n✖ ПРОБЛЕМ: {bad}{(warn > 0 ? $", предупреждений: {warn}" : "")} — см. ✖ выше");
            DS.Done("Шашлык — проверка", log);
        }

        private static bool HasRule(ProductDef p, FoodState from, FoodProcess proc, FoodState to)
        {
            if (p == null || p.Overrides == null) return false;
            foreach (FoodRule r in p.Overrides) if (r.From == from && r.Process == proc && r.To == to) return true;
            return false;
        }

        private static bool Hash(NetworkObject no) => no != null && no.AssetPathHash != 0;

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
