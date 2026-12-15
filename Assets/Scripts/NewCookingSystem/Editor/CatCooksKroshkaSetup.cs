#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using CatCooks.Food.Supply;
using FishNet.Object;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using DS = CatCooks.Food.CatCooksDessertSetup;
using KR = CatCooks.Food.CookRecipeBook.Kroshka;

namespace CatCooks.Food
{
    /// <summary>
    /// КРОШКА-КАРТОШКА — шаг 2: продукты. Меню CatCooks → Крошка-картошка → 2.
    ///
    ///   • «Картофель» целиком проходит СОСТОЯНИЯ (не продукты): Грязное → мыть → Мытое → запекать (духовка-бочка)
    ///     → Запечённое; окно ±35 % вокруг 1 игрового часа: вынул рано — НЕДОготовлено, передержал — Сгорело (уголь).
    ///     Вид: печёная кожура — золотисто-коричневая, уголь — чёрная (Looks продукта, слот кожуры).
    ///     Немытую тоже можно запечь — останется «с песком» (чистота куска), это ошибка повара для оценки.
    ///   • «Крошка-картошка» — продукт готового гарнира (картофелина после начинки, шаг 6).
    ///   • «Сливочное масло» — СВОЁ, из сливок: сливки в ведро → взбить вибратором 30 с (рецепт книги, как в пюре).
    ///     v176: брусок масла v175 был ошибкой — меню его удаляет (префабы, меши, материал, запись каталога, правила резки).
    ///   • Сыр: проверка — головка в каталоге, у неё есть префаб дольки, долька трётся в измельчителе (правило «тереть»).
    /// В конце сам пересчитывает доставку (меню 1) — там вместо масла едут сливки.
    /// </summary>
    public static class CatCooksKroshkaSetup
    {
        private const string SupplyRoot = "Assets/CatCooks/Supply";
        private const string CatalogPath = SupplyRoot + "/Resources/SupplyCatalog.asset";
        private const string ModelDir = SupplyRoot + "/Models", MatDir = SupplyRoot + "/Materials", ProductDir = SupplyRoot + "/Products";
        private const string ButterSlicePath = ProductDir + "/Maslo_Kusok.prefab";

        // v175 (брусок масла) — пути для уборки

        private static string ButterPrefabPath
        {
            get
            {
                SupplyCatalog c = AssetDatabase.LoadAssetAtPath<SupplyCatalog>(CatalogPath);
                string f = c != null && !string.IsNullOrEmpty(c.BaseFolder) && AssetDatabase.IsValidFolder(c.BaseFolder.TrimEnd('/')) ? c.BaseFolder.TrimEnd('/') : ProductDir;
                return f + "/Maslo_Brusok.prefab";
            }
        }

        [MenuItem("CatCooks/Блюда/Основные/Крошка-картошка/2. Продукты: печёная картошка, масло из сливок, тёртый сыр", priority = 361)]
        public static void MakeStep2()
        {
            var log = new StringBuilder("КРОШКА-КАРТОШКА → 2. Продукты\n");
            const string title = "Крошка-картошка — шаг 2";
            Dir(ModelDir); Dir(MatDir); Dir(ProductDir);
            string dir = DS.ProductsDir();
            ushort next = (ushort)(DS.MaxId() + 1);

            ProductDef potato = DS.Find(KR.Potato);
            ProductDef butter = DS.Find(KR.Butter);
            ProductDef cheese = DS.Find(KR.Cheese);
            if (cheese == null) cheese = DS.Find("Сыр твердый");
            if (potato == null) { log.AppendLine($"✖ нет «{KR.Potato}» в базе — без картошки нечего делать"); DS.Done(title, log); return; }

            // ── 1. картофель: мыть и запекать ──
            log.AppendLine("\nКАРТОФЕЛЬ (состояния целой картофелины):");
            DS.Rule(potato, FoodState.Dirty, FoodProcess.Wash, FoodState.Washed, 1.5f, log);
            DS.Rule(potato, FoodState.Raw, FoodProcess.Wash, FoodState.Washed, 1.5f, log);
            foreach (FoodState from in new[] { FoodState.Washed, FoodState.Dirty, FoodState.Raw })
                BakeRule(potato, from, log);
            log.AppendLine($"  ✔ запекать: мытая (и немытая) → Запечённое за {KR.BakeSeconds:0} с при полном жаре (1 игровой час), " +
                           $"окно ±{KR.BakeWindow * 100f:0} %: раньше {KR.BakeSeconds * (1f - KR.BakeWindow):0} с — НЕДОготовлено, позже {KR.BakeSeconds * (1f + KR.BakeWindow):0} с — уголь");
            if (potato.BurntColor.r > 0.3f) { potato.BurntColor = new Color(0.10f, 0.08f, 0.07f); EditorUtility.SetDirty(potato); }
            PotatoLooks(potato, log);

            // ── 2. продукт результата ──
            log.AppendLine("\nПРОДУКТ РЕЗУЛЬТАТА:");
            FoodGroupDef g = potato.Group;
            if (g == null) g = DS.GroupOf(KR.Potato);
            ProductDef done = DS.Ensure(KR.Done, g, new Color(0.95f, 0.82f, 0.46f), potato.Size, true, dir, ref next, log);
            if (done != null)
            {
                if (done.DebrisColor.a < 0.01f) done.DebrisColor = new Color(0.95f, 0.82f, 0.46f, 1f);
                if (done.Solid) done.Solid = false;
                done.BurntColor = new Color(0.25f, 0.17f, 0.10f);
                EditorUtility.SetDirty(done);
            }

            // ── 3. масло — из сливок ──
            log.AppendLine("\nСЛИВОЧНОЕ МАСЛО — ИЗ СЛИВОК:");
            ProductDef cream = DS.Find(KR.Cream);
            if (butter == null || cream == null) log.AppendLine($"✖ нет «{(butter == null ? KR.Butter : KR.Cream)}» в базе — масла не будет");
            else
            {
                log.AppendLine($"  ✔ «{cream.Title}» → ведро → взбить вибратором 30 с → «{butter.Title}» ({KR.CreamPerButter:0.#} порц. сливок на порцию масла)");
                log.AppendLine(CookRecipeBook.HasBookRecipe(KR.Butter) ? "  ✔ рецепт «Сливочное масло» в книге есть"
                                                                     : "  ⚠ рецепта «Сливочное масло» сейчас не видно (нет Food Database в сцене?) — в игре книга соберёт сам");
            }
            CleanupButterBrick(AssetDatabase.LoadAssetAtPath<SupplyCatalog>(CatalogPath), butter, log);

            // ── 4. сыр ──
            log.AppendLine("\nСЫР (тёртый — из головки):");
            CheckCheese(cheese, log);

            // ── 5. база ──
            AssetDatabase.SaveAssets();
            FoodDatabase db = Object.FindFirstObjectByType<FoodDatabase>();
            if (db != null) { db.CollectFromProject(); EditorUtility.SetDirty(db); EditorSceneManager.MarkSceneDirty(db.gameObject.scene); log.AppendLine("\n✔ FoodDatabase пересобран — СОХРАНИ СЦЕНУ"); }
            else log.AppendLine("\n⚠ в сцене нет FoodDatabase — открой игровую сцену и повтори");
            CookRecipeBook.Reload();

            log.AppendLine("\nСЕТЬ:");
            CatCooksShashlikMeat.RefreshNetworkPrefabs(log);

            log.AppendLine("\nКАК ПРОВЕРИТЬ (хост):");
            log.AppendLine("  • картофелину помыть брандспойтом/в ведре — кожура светлеет (Мытое);");
            log.AppendLine("  • положить в горячую духовку-бочку — через ~1 игровой час кожура золотистая (Запечённое), ещё дольше — чёрная (уголь);");
            log.AppendLine("    пенофол, проверка прутом и «уголь без пенофола» — шаг 3;");
            log.AppendLine("  • сливки из бидона в ведро, вибратором 30 с — «Сливочное масло» (как для пюре);");
            log.AppendLine("  • головку сыра пилой на дольки, дольку в измельчитель — тёртый сыр.");
            log.AppendLine("\nДоставка пересчитывается следующим отчётом (меню 1) — вместо масла едут сливки.");
            DS.Done(title, log);

            CatCooksKroshkaSupply.MakeSupply();
        }

        // ───────────────────────── картофель ─────────────────────────

        /// <summary>Правило «запекать» с окном: Seconds — идеал, ±Window; раньше — НЕДОготовлено, позже — Сгорело.</summary>
        private static void BakeRule(ProductDef p, FoodState from, StringBuilder log)
        {
            var rule = new FoodRule
            {
                From = from, Process = FoodProcess.Bake, To = FoodState.Baked,
                Seconds = KR.BakeSeconds, Window = KR.BakeWindow,
                TooEarly = FoodState.Undercooked, TooLate = FoodState.Burnt,
            };
            for (int i = 0; i < p.Overrides.Count; i++)
            {
                FoodRule r = p.Overrides[i];
                if (r.From != from || r.Process != FoodProcess.Bake) continue;
                if (r.To == rule.To && Mathf.Approximately(r.Seconds, rule.Seconds) && Mathf.Approximately(r.Window, rule.Window) &&
                    r.TooEarly == rule.TooEarly && r.TooLate == rule.TooLate) return;
                p.Overrides[i] = rule;
                EditorUtility.SetDirty(p);
                log.AppendLine($"  ✔ правило «{p.Title}»: {FoodStateInfo.NameOf(from)} → запекать → Запечённое (обновлено)");
                return;
            }
            p.Overrides.Add(rule);
            EditorUtility.SetDirty(p);
            log.AppendLine($"  ＋ правило «{p.Title}»: {FoodStateInfo.NameOf(from)} → запекать → Запечённое");
        }

        /// <summary>Вид кожуры: Запечённое — золотисто-коричневая, Сгорело — уголь. Слот — как у «Мытого» (кожура).</summary>
        private static void PotatoLooks(ProductDef potato, StringBuilder log)
        {
            var so = new SerializedObject(potato);
            SerializedProperty looks = so.FindProperty("Looks");
            if (looks == null) { log.AppendLine("  ⚠ у продукта нет списка Looks — вид кожуры не поменять"); return; }
            int slot = 0;
            Material skin = null;
            for (int i = 0; i < looks.arraySize; i++)
            {
                SerializedProperty e = looks.GetArrayElementAtIndex(i);
                int st = e.FindPropertyRelative("State").intValue;
                if (st == (int)FoodState.Washed || (skin == null && st == (int)FoodState.Dirty))
                {
                    skin = e.FindPropertyRelative("Material").objectReferenceValue as Material;
                    slot = e.FindPropertyRelative("Slot").intValue;
                }
            }
            Material baked = TintedMat("M_Potato_Baked", skin, new Color(0.72f, 0.48f, 0.24f), log);
            Material coal = TintedMat("M_Potato_Coal", skin, new Color(0.12f, 0.09f, 0.08f), log);
            SetLook(looks, FoodState.Baked, baked, slot, log);
            SetLook(looks, FoodState.Burnt, coal, slot, log);
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(potato);
        }

        private static void SetLook(SerializedProperty looks, FoodState state, Material m, int slot, StringBuilder log)
        {
            for (int i = 0; i < looks.arraySize; i++)
            {
                SerializedProperty e = looks.GetArrayElementAtIndex(i);
                if (e.FindPropertyRelative("State").intValue != (int)state) continue;
                e.FindPropertyRelative("Material").objectReferenceValue = m;
                e.FindPropertyRelative("Slot").intValue = slot;
                log.AppendLine($"  ✔ вид «{FoodStateInfo.NameOf(state)}»: {m.name} (слот {slot})");
                return;
            }
            looks.arraySize++;
            SerializedProperty n = looks.GetArrayElementAtIndex(looks.arraySize - 1);
            n.FindPropertyRelative("State").intValue = (int)state;
            n.FindPropertyRelative("Material").objectReferenceValue = m;
            n.FindPropertyRelative("Slot").intValue = slot;
            SerializedProperty mesh = n.FindPropertyRelative("Mesh");
            if (mesh != null) mesh.objectReferenceValue = null;
            log.AppendLine($"  ＋ вид «{FoodStateInfo.NameOf(state)}»: {m.name} (слот {slot})");
        }

        /// <summary>Материал-копия кожуры (с её текстурой) другого цвета; кожуры нет — простой материал.</summary>
        private static Material TintedMat(string name, Material from, Color c, StringBuilder log)
        {
            string path = MatDir + "/" + name + ".mat";
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m != null) return m;
            if (from != null) m = new Material(from) { name = name };
            else
            {
                Shader sh = Shader.Find("CatCooks/Toon Props");
                if (sh == null) sh = Shader.Find("Universal Render Pipeline/Lit");
                m = new Material(sh) { name = name };
            }
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            AssetDatabase.CreateAsset(m, path);
            log.AppendLine($"  ＋ материал {path}");
            return m;
        }

        // ───────────────────────── v176: уборка бруска масла v175 ─────────────────────────

        /// <summary>
        /// v175 по ошибке сделал брусок масла (масло в игре — из сливок вибратором). Убирает всё, что тот шаг создал:
        /// запись каталога с бруском, префабы бруска и кусочка, меши, материал и правила «резать» у масла. Нечего убирать — молчит.
        /// </summary>
        public static void CleanupButterBrick(SupplyCatalog cat, ProductDef butter, StringBuilder log)
        {
            int n = 0;
            if (cat != null)
            {
                int removed = cat.Entries.RemoveAll(e => e != null && e.Prefab != null && AssetDatabase.GetAssetPath(e.Prefab).EndsWith("/Maslo_Brusok.prefab"));
                if (removed > 0) { EditorUtility.SetDirty(cat); n += removed; log.AppendLine("  − брусок масла убран из каталога доставки (масло больше не едет — едут сливки)"); }
            }
            var paths = new List<string> { ButterPrefabPath, ProductDir + "/Maslo_Brusok.prefab", ButterSlicePath,
                                            ModelDir + "/Butter_Brick.asset", ModelDir + "/Butter_Slice.asset", MatDir + "/M_Butter.mat" };
            foreach (string path in paths)
            {
                if (AssetDatabase.LoadMainAssetAtPath(path) == null) continue;
                if (AssetDatabase.DeleteAsset(path)) { n++; log.AppendLine($"  − удалён {path}"); }
            }
            if (butter != null && butter.Overrides != null)
            {
                int r = butter.Overrides.RemoveAll(x => x.Process == FoodProcess.Cut && x.To == FoodState.Pieces &&
                                                        (x.From == FoodState.Raw || x.From == FoodState.Chilled) && Mathf.Approximately(x.Seconds, 0.4f));
                if (r > 0) { EditorUtility.SetDirty(butter); n += r; log.AppendLine($"  − у «{butter.Title}» убраны правила «резать → кусочки» ({r})"); }
            }
            if (n > 0) { AssetDatabase.SaveAssets(); log.AppendLine("  ✔ брусок масла v175 убран целиком"); }
        }

        // ───────────────────────── сыр ─────────────────────────

        private static void CheckCheese(ProductDef cheese, StringBuilder log)
        {
            if (cheese == null) { log.AppendLine($"✖ нет «{KR.Cheese}» в базе"); return; }
            bool grate = false;
            foreach (FoodRule r in cheese.Overrides)
                if (r.Process == FoodProcess.Grate && r.To == FoodState.Grated) { grate = true; break; }
            log.AppendLine(grate ? "  ✔ сыр трётся: долька → «тереть» → Тёртое" : "  ✖ у сыра нет правила «тереть → Тёртое» — измельчитель не потрёт");
            SupplyCatalog cat = AssetDatabase.LoadAssetAtPath<SupplyCatalog>(CatalogPath);
            CheeseWheel wheel = null;
            if (cat != null)
                foreach (SupplyCatalog.Entry e in cat.For(cheese))
                    if (e != null && e.Prefab != null && e.Prefab.GetComponent<CheeseWheel>() != null) { wheel = e.Prefab.GetComponent<CheeseWheel>(); break; }
            if (wheel == null) { log.AppendLine("  ✖ головки сыра нет в каталоге доставки → Крошка-картошка → 1"); return; }
            var so = new SerializedObject(wheel);
            SerializedProperty wp = so.FindProperty("_wedgePrefab");
            GameObject wedge = wp != null ? wp.objectReferenceValue as GameObject : null;
            log.AppendLine(wedge != null ? $"  ✔ головка «{wheel.name}» пилится на дольки → {wedge.name}" : "  ✖ у головки нет префаба дольки — пилить нечего (меню Ньокки → 10б/10д)");
            bool shredder = false;
            foreach (MonoBehaviour mb in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (mb != null && mb.GetType().Name == "ShredderStation") { shredder = true; break; }
            log.AppendLine(shredder ? "  ✔ измельчитель в сцене — дольку туда, выйдет тёртый сыр" : "  ⚠ в открытой сцене нет измельчителя (ShredderStation) — тереть сыр будет негде");
        }

        // ───────────────────────── помощники ─────────────────────────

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
