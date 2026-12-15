#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using CatCooks.Food.Supply;
using FishNet.Object;
using UnityEditor;
using UnityEngine;
using DS = CatCooks.Food.CatCooksDessertSetup;
using KR = CatCooks.Food.CookRecipeBook.Kroshka;

namespace CatCooks.Food
{
    /// <summary>
    /// КРОШКА-КАРТОШКА — ДОСТАВКА (набор 1, гарнир к шашлыку). Меню CatCooks → Крошка-картошка → 1.
    ///
    ///   • Пресет «Крошка-картошка» (горячее, сам в случайное меню НЕ входит) — сырьё по рецепту (CookRecipeBook.Kroshka.For):
    ///       v185: 2 картофелины на порцию ужина. В каждую — 1 порция масла и 1 порция тёртого сыра.
    ///       v176: масло НЕ везём — везём СЛИВКИ (бидон), масло повар взбивает сам: сливки в ведро → вибратор 30 с.
    ///       соль и укроп — доза на 10 картофелин (укроп — деталь с чертежа).
    ///     Записан на 40 порций, запас 10 % (развалилась, уголь); доставка масштабирует 12 / 20 / 30 / 40 котов.
    ///   • Пресет становится ГАРНИРОМ шашлыка (SupplyPreset.Sides): едет вместе с ним на те же порции.
    ///   • Каталог: головка сыра (CheeseWheel, порций = долек × порций в дольке) — иначе приехала бы вёдрами.
    ///   • v176: убирает брусок масла v175 (префабы, меши, материал, запись каталога, правила резки) — если меню 2 v175 нажимали.
    ///   • v174: убирает пресет «Картошка-гармошка» (v173, первый вариант рецепта) из гарниров шашлыка и удаляет его.
    /// Нужен шаг шашлыка «Шашлык → 2» (пресет шашлыка), иначе гарнир не к чему привязать.
    /// </summary>
    public static class CatCooksKroshkaSupply
    {
        private const string SupplyRoot = "Assets/CatCooks/Supply";
        private const string CatalogPath = SupplyRoot + "/Resources/SupplyCatalog.asset";
        private const string PresetDir = SupplyRoot + "/Presets";
        public const string PresetTitle = "Крошка-картошка";
        private const string PresetFile = "Preset_Set1_Kroshka";
        private const string OldPresetPath = PresetDir + "/Preset_Set1_Garmoshka.asset";
        private const string OldPresetTitle = "Картошка-гармошка";
        private const string ShashlikPresetPath = PresetDir + "/Preset_Set1_Shashlik.asset";
        private const string BaseFolder = "Assets/Scripts/NewCookingSystem/baseproductprefabs";
        private const string CheeseWheelPath = BaseFolder + "/CheeseWheel.prefab";
        private const int Base = 40;
        private const int Reserve = 10;

        [MenuItem("CatCooks/Блюда/Основные/Крошка-картошка/1. Доставка: картофель, сливки (на масло), сыр, соль, укроп — гарнир к шашлыку", priority = 360)]
        public static void MakeSupply()
        {
            var log = new StringBuilder("КРОШКА-КАРТОШКА → 1. Доставка\n");
            const string title = "Крошка-картошка — доставка";

            // ── 1. продукты ──
            log.AppendLine("\nПРОДУКТЫ:");
            ProductDef potato = DS.Find(KR.Potato);
            ProductDef butter = DS.Find(KR.Butter);
            ProductDef cream = DS.Find(KR.Cream);
            ProductDef cheese = DS.Find(KR.Cheese);
            if (cheese == null) cheese = DS.Find("Сыр твердый");
            ProductDef salt = DS.Find(KR.Salt);
            ProductDef dill = DS.Find(KR.Dill);
            if (potato == null || butter == null || cream == null || cheese == null)
            {
                log.AppendLine($"✖ нет «{(potato == null ? KR.Potato : butter == null ? KR.Butter : cream == null ? KR.Cream : KR.Cheese)}» в базе продуктов — без него крошки-картошки нет");
                DS.Done(title, log);
                return;
            }
            log.AppendLine($"  ✔ «{potato.Title}» — 1 крупная картофелина на порцию, штуками");
            log.AppendLine($"  ✔ «{butter.Title}» — {KR.ButterPerPotato:0.#} порц. в мякоть картофелины; делается из сливок вибратором (рецепт книги)");
            log.AppendLine($"  ✔ «{cream.Title}» — едут вместо масла: {KR.CreamPerButter:0.#} порц. на порцию масла");
            log.AppendLine(CookRecipeBook.HasBookRecipe(KR.Butter) ? "  ✔ рецепт «Сливочное масло» в книге: сливки → взбить вибратором → масло"
                                                                 : "  ⚠ рецепта «Сливочное масло» в книге сейчас не видно (в открытой сцене нет Food Database?) — в игре соберётся сам");
            log.AppendLine($"  ✔ «{cheese.Title}» — {KR.CheesePerPotato:0.#} порц. тёртого на картофелину (головка → дольки пилой → измельчитель)");
            log.AppendLine(salt != null ? $"  ✔ «{salt.Title}» — доза на 10 картофелин" : "  ⚠ нет «Соль» — без соли");
            log.AppendLine(dill != null ? $"  ✔ «{dill.Title}» — доза на 10 картофелин (деталь с чертежа)" : "  ⚠ нет «Укроп» — без зелени");

            SupplyCatalog cat = AssetDatabase.LoadAssetAtPath<SupplyCatalog>(CatalogPath);
            if (cat == null) { log.AppendLine("✖ нет каталога доставки — CatCooks → Доставка → 1 и → 3"); DS.Done(title, log); return; }

            // ── 2. каталог: чем приедет ──
            log.AppendLine("\nКАТАЛОГ (чем приедет):");
            EnsurePiece(cat, potato, BaseFolder + "/Kartoshka.prefab", 0, SupplyCategory.Vegetables, false, log);
            EnsureCheese(cat, cheese, log);
            CatCooksKroshkaSetup.CleanupButterBrick(cat, butter, log);
            foreach (ProductDef pd in new[] { cream, salt, dill })
            {
                if (pd == null) continue;
                SupplyCatalog.Entry e = First(cat, pd);
                log.AppendLine(e != null ? $"  ✔ «{pd.Title}» → {e.Prefab.name}{(e.Source ? $" (источник, {SupplyPlanner.CapacityOf(e.Prefab)} доз)" : "")}"
                                         : $"  ⚠ «{pd.Title}»: нет в каталоге — приедет ведром");
            }

            // ── 3. пресет ──
            log.AppendLine("\nПРЕСЕТ:");
            KR.Plan p40 = KR.For(Base);
            float res = 1f + Reserve / 100f;
            var lines = new List<SupplyPreset.Line>();
            void Add(ProductDef pd, float amount, SupplyUnit u, string note)
            {
                if (pd == null) return;
                lines.Add(new SupplyPreset.Line { Product = pd, Amount = amount, Unit = u, Note = note });
            }
            // картошка, сливки и сыр — с запасом пресета (развалилась, уголь); соль и укроп — ровно (запас снят делением)
            Add(potato, p40.Potatoes, SupplyUnit.Pieces, $"{KR.PotatoesPerServing} картофелины на порцию ужина");
            Add(cream, p40.Cream, SupplyUnit.Portions, "на масло: сливки в ведро → вибратор 30 с; 1 порция масла в мякоть картофелины");
            Add(cheese, p40.Cheese, SupplyUnit.Portions, "в мякоть: тёртый, 1 порция на картофелину");
            Add(salt, p40.Salt / res, SupplyUnit.Portions, "доза на 10 картофелин");
            Add(dill, p40.Dill / res, SupplyUnit.Portions, "доза на 10 картофелин (деталь с чертежа)");
            SupplyPreset pr = MakePreset(lines, log);
            if (pr == null) { DS.Done(title, log); return; }

            // ── 4. гарнир шашлыка ──
            log.AppendLine("\nГАРНИР:");
            SupplyPreset sh = AssetDatabase.LoadAssetAtPath<SupplyPreset>(ShashlikPresetPath);
            if (sh == null) log.AppendLine($"✖ нет пресета шашлыка ({ShashlikPresetPath}) — сначала CatCooks → Шашлык → 2, потом это меню ещё раз");
            else
            {
                if (sh.Sides == null) sh.Sides = new List<SupplyPreset>();
                int old = sh.Sides.RemoveAll(x => x == null || x.Title == OldPresetTitle);
                bool had = sh.Sides.Contains(pr);
                if (!had) sh.Sides.Add(pr);
                EditorUtility.SetDirty(sh);
                AssetDatabase.SaveAssets();
                if (old > 0) log.AppendLine($"  − «{OldPresetTitle}» (v173) убрана из гарниров шашлыка");
                log.AppendLine($"{(had ? "✔" : "＋")} «{pr.Title}» — гарнир «{sh.Title}»: едет вместе с шашлыком на те же порции (Sides у пресета шашлыка)");
                log.AppendLine("  Сама в случайное меню не входит (In Menu выкл.). End у хоста — шашлык + крошка-картошка вместе.");
            }
            if (AssetDatabase.LoadAssetAtPath<SupplyPreset>(OldPresetPath) != null && AssetDatabase.DeleteAsset(OldPresetPath))
                log.AppendLine($"  − удалён пресет v173 {OldPresetPath}");

            // ── 5. расчёт на 12 / 20 / 30 / 40 ──
            log.AppendLine("\nРАСЧЁТ (как привезёт доставка, по числу игроков):");
            foreach (int cats in new[] { 12, 20, 30, 40 })
            {
                KR.Plan pl = KR.For(cats);
                SupplyPlan plan = SupplyPlanner.Plan(new List<(SupplyPreset, int)> { (pr, cats) }, cat);
                log.AppendLine($"── {cats} котов ({(cats == 12 ? "1 игрок" : cats == 20 ? "2 игрока" : cats == 30 ? "3 игрока" : "4 игрока")}) ──");
                log.AppendLine($"  нужно по рецепту: {pl}");
                foreach (SupplyPlanLine l in plan.Lines)
                    log.AppendLine($"  {(l.Problem == null ? "✔" : "✖")} {(l.Product != null ? l.Product.Title : "?")}: {l.NeedRounded} {(l.Pieces ? "шт." : "порц.")} → {(l.Problem ?? l.Via)}");
                log.AppendLine("  крошка-картошка: " + CratesLine(plan, cat));
                if (sh != null)
                {
                    SupplyPlan both = SupplyPlanner.Plan(new List<(SupplyPreset, int)> { (sh, cats) }, cat);
                    log.AppendLine("  вместе с шашлыком: " + CratesLine(both, cat));
                }
            }

            // ── 6. сеть ──
            log.AppendLine("\nСЕТЬ:");
            CatCooksShashlikMeat.RefreshNetworkPrefabs(log);
            foreach (ProductDef pd in new[] { potato, cheese, cream })
            {
                SupplyCatalog.Entry e = First(cat, pd);
                if (e == null) continue;
                bool ok = e.Prefab.AssetPathHash != 0;
                log.AppendLine(ok ? $"  ✔ {e.Prefab.name}: сетевой хеш есть" : $"  ✖ {e.Prefab.name}: AssetPathHash 0 → CatCooks → Шашлык → Починить сетевые префабы");
            }

            log.AppendLine("\nСОХРАНИ ПРОЕКТ (File → Save Project). Хост: Home — новая доставка (шашлык + крошка-картошка); End — тестовый пресет.");
            Selection.activeObject = pr;
            DS.Done(title, log);
        }

        // ───────────────────────── каталог ─────────────────────────

        private static SupplyCatalog.Entry First(SupplyCatalog cat, ProductDef p)
        {
            foreach (SupplyCatalog.Entry e in cat.For(p)) if (e != null && e.Prefab != null) return e;
            return null;
        }

        /// <summary>Штучный продукт в каталоге: есть запись — проверить; нет — взять префаб по пути (или найти Food Piece продукта) и добавить.</summary>
        private static void EnsurePiece(SupplyCatalog cat, ProductDef p, string path, int portionsPerItem, SupplyCategory category, bool setPortions, StringBuilder log)
        {
            SupplyCatalog.Entry have = null;
            foreach (SupplyCatalog.Entry e in cat.For(p)) if (e != null && e.Prefab != null && !e.Source) { have = e; break; }
            if (have != null)
            {
                if (setPortions && portionsPerItem > 0 && have.PortionsPerItem != portionsPerItem && SupplyPlanner.PiecePortions(have.Prefab) <= 1)
                {
                    have.PortionsPerItem = portionsPerItem;
                    EditorUtility.SetDirty(cat);
                    AssetDatabase.SaveAssets();
                    log.AppendLine($"  ＋ «{p.Title}» → {have.Prefab.name}: {portionsPerItem} порц. в куске (пилой на кубики — шаг 2)");
                }
                else log.AppendLine($"  ✔ «{p.Title}» → {have.Prefab.name}{(have.PortionsPerItem > 0 ? $" ({have.PortionsPerItem} порц. в куске)" : "")}");
                return;
            }
            NetworkObject pf = !string.IsNullOrEmpty(path) ? AssetDatabase.LoadAssetAtPath<NetworkObject>(path) : null;
            if (pf != null && ProductOf(pf.gameObject) != p) pf = null;
            if (pf == null) pf = FindPieceFor(p);
            if (pf == null) { log.AppendLine($"  ✖ «{p.Title}»: нет префаба Food Piece — приедет ведром"); return; }
            cat.Entries.Add(new SupplyCatalog.Entry
            {
                Product = p, Prefab = pf, Source = false, OnPallet = false,
                Size = SupplyDelivery.MeasurePrefab(pf.gameObject),
                PortionsPerItem = setPortions ? portionsPerItem : 0,
                OverrideCategory = true, Category = category,
            });
            EditorUtility.SetDirty(cat);
            AssetDatabase.SaveAssets();
            log.AppendLine($"  ＋ «{p.Title}» → {AssetDatabase.GetAssetPath(pf)}{(setPortions && portionsPerItem > 0 ? $" ({portionsPerItem} порц. в куске — пилой на кубики, шаг 2)" : "")}");
        }

        /// <summary>Головка сыра: порций = долек × порций в дольке (CheeseWheel). Не Food Piece — каталог иначе посчитал бы её за 1 порцию.</summary>
        private static void EnsureCheese(SupplyCatalog cat, ProductDef cheese, StringBuilder log)
        {
            NetworkObject wheel = null;
            SupplyCatalog.Entry have = null;
            foreach (SupplyCatalog.Entry e in cat.For(cheese))
                if (e != null && e.Prefab != null && !e.Source) { have = e; break; }
            if (have != null && have.Prefab.GetComponent<CheeseWheel>() != null) wheel = have.Prefab;
            if (wheel == null)
            {
                NetworkObject pf = AssetDatabase.LoadAssetAtPath<NetworkObject>(CheeseWheelPath);
                if (pf != null && pf.GetComponent<CheeseWheel>() != null) wheel = pf;
            }
            if (wheel == null)
            {
                if (have != null) log.AppendLine($"  ✔ «{cheese.Title}» → {have.Prefab.name}{(have.PortionsPerItem > 0 ? $" ({have.PortionsPerItem} порц.)" : "")}");
                else log.AppendLine($"  ✖ «{cheese.Title}»: нет головки сыра ({CheeseWheelPath}) — приедет ведром (меню Ньокки → 10г делает головку)");
                return;
            }
            var so = new SerializedObject(wheel.GetComponent<CheeseWheel>());
            SerializedProperty sec = so.FindProperty("_sectors"), por = so.FindProperty("_portions"), wp = so.FindProperty("_wedgePrefab");
            int per = Mathf.Max(1, (sec != null ? sec.intValue : 6) * (por != null ? por.intValue : 3));
            bool wedge = wp != null && wp.objectReferenceValue != null;
            if (have == null || have.Prefab != wheel)
            {
                cat.Entries.RemoveAll(e => e != null && e.Product == cheese && !e.Source);
                have = new SupplyCatalog.Entry { Product = cheese, Prefab = wheel, Source = false, OverrideCategory = true, Category = SupplyCategory.Dairy };
                cat.Entries.Add(have);
            }
            have.Size = SupplyDelivery.MeasurePrefab(wheel.gameObject);
            have.PortionsPerItem = per;
            EditorUtility.SetDirty(cat);
            AssetDatabase.SaveAssets();
            log.AppendLine($"  ✔ «{cheese.Title}» → головка {wheel.name}: {sec?.intValue ?? 0} долек × {por?.intValue ?? 0} = {per} порц., " +
                           $"{have.Size.x:0.00}×{have.Size.y:0.00}×{have.Size.z:0.00} м, ящик МОЛОЧКА{(wedge ? "" : " ⚠ у головки нет префаба дольки — пилить нечего (меню Ньокки → 10д)")}");
        }

        private static ProductDef ProductOf(GameObject go)
        {
            FoodPiece fp = go != null ? go.GetComponent<FoodPiece>() : null;
            if (fp == null) return null;
            SerializedProperty p = new SerializedObject(fp).FindProperty("_product");
            return p != null ? p.objectReferenceValue as ProductDef : null;
        }

        /// <summary>Префаб Food Piece этого продукта в папках еды (без полного обхода проекта).</summary>
        private static NetworkObject FindPieceFor(ProductDef p)
        {
            string[] dirs = { BaseFolder, "Assets/Scripts/NewCookingSystem", "Assets/CatCooks/Supply" };
            var seen = new HashSet<string>();
            foreach (string g in AssetDatabase.FindAssets("t:Prefab", dirs))
            {
                if (!seen.Add(g)) continue;
                GameObject go = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(g));
                if (go == null || go.GetComponent<NetworkObject>() == null) continue;
                if (ProductOf(go) == p) return go.GetComponent<NetworkObject>();
            }
            return null;
        }

        /// <summary>«ящики: SupplyCrate_S ×2 · на площадке без ящика: 0».</summary>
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

        // ───────────────────────── пресет ─────────────────────────

        private static SupplyPreset MakePreset(List<SupplyPreset.Line> lines, StringBuilder log)
        {
            Dir(PresetDir);
            string path = $"{PresetDir}/{PresetFile}.asset";
            SupplyPreset pr = AssetDatabase.LoadAssetAtPath<SupplyPreset>(path);
            bool fresh = pr == null;
            if (fresh) pr = ScriptableObject.CreateInstance<SupplyPreset>();
            pr.Title = PresetTitle; pr.Course = SupplyCourse.Hot; pr.IsDessert = false;
            pr.InMenu = false;                                                          // только гарниром шашлыка
            pr.Portions = Base; pr.BaseServings = Base; pr.ReservePercent = Reserve; pr.LimitedStock = true;
            pr.Lines = lines;
            if (fresh) AssetDatabase.CreateAsset(pr, path); else EditorUtility.SetDirty(pr);
            AssetDatabase.SaveAssets();
            log.AppendLine($"{(fresh ? "＋" : "✔")} {path}: «{pr.Title}», гарнир шашлыка (в меню сама не входит), записан на {Base} порц., запас {Reserve} % ({lines.Count} строк)");
            foreach (SupplyPreset.Line l in lines) log.AppendLine($"    {l.Product.Title}: {l.Amount:0.##} {(l.Unit == SupplyUnit.Pieces ? "шт." : "порц.")} — {l.Note}");
            return pr;
        }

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
