using System.Text;
using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// АНАЛИТИК ТАРЫ — подсказка на экране: смотришь на тару — видно, что в ней
    /// (в вёдрах, мастерках, штуках), в каком порядке клали, какие были обработки,
    /// какой рецепт идёт, на каком шаге, оценка и что не так.
    /// F4 — показать/скрыть. Полный журнал видит хост (журнал ведёт сервер),
    /// у второго игрока — только содержимое.
    /// </summary>
    public sealed class CookwareAnalyzerHud : MonoBehaviour
    {
        public static bool Visible = true;
        /// <summary>v33: старая отладочная панель «Тест кухни» (клавиши) — скрыта; Shift+F4 — показать.</summary>
        public static bool TestPanel = false;
        public static KeyCode Toggle = KeyCode.F4;
        /// <summary>Отладка (только хост), смотришь на тару: J — +1 ведро воды, Shift+J — до полной, K — опустошить.</summary>
        public static KeyCode FillKey = KeyCode.J;
        public static KeyCode EmptyKey = KeyCode.K;
        /// <summary>Отладка (хост): N — положить в тару под прицелом всё для выбранного рецепта (одна порция рецепта),
        /// Ctrl+N / Ctrl+Shift+N — следующий / предыдущий рецепт.
        /// v23.49: Shift+N — «новинки»: тара — заменить содержимое на следующее (шоколадная масса, тесто, мороженое, меренга…);
        /// опалубка — сразу испечённый бисквит; тарелка Аляски — собрать / отсадить хвостики.
        /// v23.66: в начале списка — всё для макарон «Солёная каска» (ингредиенты и смеси по порядку готовки); Alt+Shift+N — на шаг назад.</summary>
        public static KeyCode RecipeFillKey = KeyCode.N;
        /// <summary>Отладка (хост): X — положить в тару под прицелом сразу ГОТОВЫЙ продукт выбранного рецепта
        /// (тесто, ганаш, карамель…), столько, сколько дал бы рецепт. Ctrl+N — предыдущий рецепт.</summary>
        public static KeyCode ReadyFillKey = KeyCode.X;
        private static int _testRecipe;
        private ProductDef _water;
        private string _flash;
        private float _flashT;

        private Cookware _target;
        private string _text;
        private float _t;
        private GUIStyle _style;
        private readonly RaycastHit[] _hits = new RaycastHit[16];

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (FindAnyObjectByType<CookwareAnalyzerHud>() != null) return;
            var go = new GameObject("CookwareAnalyzerHud (auto)");
            DontDestroyOnLoad(go);
            go.AddComponent<CookwareAnalyzerHud>();
        }

        private float _journalT;

        private void Update()
        {
            // Сервер: журнал на каждой таре с самого начала (порядок добавления пишется сразу).
            _journalT -= Time.deltaTime;
            if (_journalT <= 0f)
            {
                _journalT = 1f;
                foreach (Cookware c in Cookware.All)
                    if (c != null && c.IsServerInitialized) CookwareJournal.Of(c);
            }
            if (Input.GetKeyDown(Toggle))
            {
                if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) TestPanel = !TestPanel;
                else Visible = !Visible;
            }
            if (Input.GetKeyDown(FillKey))
            {
                bool shiftJ = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                bool altJ = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
                if (altJ && !(Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))) DebugMors();   // v54: Alt+J — морс по этапам
                else if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))     // v34: Ctrl+J — фарш, Ctrl+Shift+J — отбитый; с Alt — плохой
                    DebugFillMince(altJ ? (shiftJ ? CookRecipeBook.Cutlets.BadPounded : CookRecipeBook.Cutlets.Bad)
                                        : (shiftJ ? CookRecipeBook.Cutlets.Pounded : CookRecipeBook.Cutlets.Mince));
                else DebugFillWater(shiftJ);
            }
            if (Input.GetKeyDown(EmptyKey))
            {
                // v49h: Alt+K — вся картошка в кастрюлю (Ctrl+K занят Unity, Alt+K — пробивка кастрюли у PotDamage)
                if (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)) DebugPotatoes();
                else DebugEmpty();
            }
            if (Input.GetKeyDown(RecipeFillKey))
            {
                bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
                if (ctrl) NextTestRecipe(shift ? -1 : 1);                  // v23.49: рецепты — Ctrl+N (вперёд) / Ctrl+Shift+N (назад)
                else if (shift) DebugShowcase(Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt) ? -1 : 1);   // v23.49: Shift+N — новинки; v23.66: Alt+Shift+N — назад
                else DebugFillRecipe();
            }
            if (Input.GetKeyDown(ReadyFillKey)) DebugFillReady();
            if (!Visible) return;
            _t -= Time.deltaTime;
            if (_t > 0f) return;
            _t = 0.2f;
            _target = Aim();
            _text = _target != null ? Build(_target) : null;
        }

        /// <summary>
        /// v49f. ОТЛАДКА (хост): Alt+K — ВСЯ сырая картошка на уровне: помыть, почистить и сложить в кастрюлю под прицелом
        /// (не смотришь на тару — в самую большую тару с нагревом). Варёную не трогает. Сколько влезет по месту.
        /// </summary>
        private void DebugPotatoes()
        {
            Cookware cw = Aim();
            if (cw == null)
            {
                int bestCap = -1;
                foreach (Cookware c in Cookware.All)
                {
                    if (c == null || c.GetComponent<CookwareHeat>() == null || c.Def == null) continue;
                    if (c.Def.Capacity > bestCap) { bestCap = c.Def.Capacity; cw = c; }
                }
            }
            if (cw == null) { Flash("Alt+K: нет кастрюли — наведись на тару"); return; }
            if (!cw.IsServerInitialized) { Flash("Alt+K работает у хоста"); return; }
            Collider iv = cw.InsideVolume;
            Bounds ib = iv != null ? iv.bounds : new Bounds(cw.MouthPoint, Vector3.one);
            float r = Mathf.Max(0.1f, Mathf.Min(ib.extents.x, ib.extents.z) * 0.6f);
            int room = Mathf.Max(0, cw.FreeSpace) / FoodMeasure.PotatoPortions;
            int moved = 0, skipped = 0;
            foreach (FoodPiece p in Object.FindObjectsByType<FoodPiece>(FindObjectsSortMode.None))
            {
                if (p == null || p.IsConsumed || p.IsHeld || !p.IsServerInitialized) continue;
                ProductDef d = p.Def;
                if (d == null || d.Title == null || !d.Title.ToLowerInvariant().StartsWith("картоф")) continue;
                FoodState st = p.State;
                if (st != FoodState.Raw && st != FoodState.Dirty && st != FoodState.Washed && st != FoodState.Peeled) continue;
                bool inPot = false;
                foreach (FoodPiece lp in cw.Loose) if (lp == p) { inPot = true; break; }
                if (inPot) { p.ServerWash(); if (st != FoodState.Peeled) p.ServerSetProductState(null, FoodState.Peeled); continue; }
                if (moved >= room) { skipped++; continue; }
                p.ServerWash();
                p.ServerSetProductState(null, FoodState.Peeled);
                // раскладка кольцами над водой — падают внутрь, не друг в друга
                float ang = moved * 2.399f, rr = r * Mathf.Sqrt((moved % 12 + 0.5f) / 12f);
                Vector3 at = new Vector3(ib.center.x + Mathf.Cos(ang) * rr, ib.max.y + 0.3f + (moved / 12) * 0.35f, ib.center.z + Mathf.Sin(ang) * rr);
                Rigidbody rb = p.GetComponent<Rigidbody>();
                if (rb != null) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; rb.position = at; }
                p.transform.position = at;
                moved++;
            }
            // v49i: и из ЗАКРЫТЫХ ящиков доставки — картошка появляется сразу в кастрюле, мытая и чищеная
            int fromCrates = 0;
            var taken = new System.Collections.Generic.List<Supply.SupplyItem>();
            foreach (Supply.SupplyCrate crate in Object.FindObjectsByType<Supply.SupplyCrate>(FindObjectsSortMode.None))
            {
                if (crate == null || !crate.IsServerInitialized) continue;
                taken.Clear();
                int left = room - moved;
                crate.ServerTakeOut(it => it.Product != null && it.Product.Title != null && it.Product.Title.ToLowerInvariant().StartsWith("картоф") && !it.Bucket,
                                    Mathf.Max(0, left), taken);
                foreach (Supply.SupplyItem it in taken)
                {
                    float ang = moved * 2.399f, rr = r * Mathf.Sqrt((moved % 12 + 0.5f) / 12f);
                    Vector3 at = new Vector3(ib.center.x + Mathf.Cos(ang) * rr, ib.max.y + 0.3f + (moved / 12) * 0.35f, ib.center.z + Mathf.Sin(ang) * rr);
                    FishNet.Object.NetworkObject nob = Supply.SupplyDelivery.ServerSpawnItem(crate, it, at, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
                    FoodPiece fp = nob != null ? nob.GetComponent<FoodPiece>() : null;
                    if (fp != null) { fp.ServerWash(); fp.ServerSetProductState(null, FoodState.Peeled); }
                    moved++; fromCrates++;
                }
                if (moved >= room) break;
            }
            string msg = $"Alt+K: картошка помыта, почищена — в «{(cw.Def != null ? cw.Def.Title : cw.name)}» {moved} шт." + (fromCrates > 0 ? $" (из ящиков {fromCrates})" : "") + (skipped > 0 ? $" (не влезло {skipped})" : "");
            if (moved == 0) msg = "Alt+K: картошки нет — ни на уровне, ни в закрытых ящиках (или кастрюля полная)";
            Flash(msg);
            Debug.Log("[Отладка Alt+K] " + msg, cw);
            _t = 0f;
        }

        private Cookware Aim()
        {
            Camera cam = Camera.main;
            if (cam == null) return null;
            int n = Physics.RaycastNonAlloc(cam.transform.position, cam.transform.forward, _hits, 7f, ~0, QueryTriggerInteraction.Collide);   // v33: большое корыто — издалека
            float best = float.MaxValue;
            Cookware res = null;
            for (int i = 0; i < n; i++)
            {
                Cookware c = _hits[i].collider.GetComponentInParent<Cookware>();
                if (c == null || _hits[i].distance >= best) continue;
                best = _hits[i].distance; res = c;
            }
            return res;
        }

        /// <summary>J: долить воды до полной в тару под прицелом. Хост (сервер) — сразу; у клиента — подсказка.</summary>
        /// <summary>K: вылить из тары под прицелом всё (отладка, хост).</summary>
        private void DebugEmpty()
        {
            Cookware cw = Aim();
            if (cw == null) { Flash("K: наведись на тару"); return; }
            if (!cw.IsServerInitialized) { Flash("K (опустошить) работает у хоста"); return; }
            int was = 0;
            for (int i = 0; i < cw.ViewCount; i++) was += cw.GetView(i).Count;
            cw.ServerClear();
            string title = cw.Def != null ? cw.Def.Title : cw.name;
            Flash($"K: «{title}» опустошена ({was} порц.)");
            Debug.Log($"[Отладка K] «{cw.name}» опустошена — было {was} порц.", cw);
            _t = 0f;
        }

        /// <summary>v34 (отладка, хост): Ctrl+J — в тару под прицелом 2 ведра «Фарш для котлет» (бить кувалдой);
        /// Ctrl+Shift+J — сразу «Фарш отбитый» (лепить котлеты). Чтобы не готовить фарш каждый раз.</summary>
        private void DebugFillMince(string want)
        {
            bool pounded = want == CookRecipeBook.Cutlets.Pounded || want == CookRecipeBook.Cutlets.BadPounded;
            Cookware cw = Aim();
            if (cw == null) { Flash("Ctrl+J: наведись на тару"); return; }
            if (!cw.IsServerInitialized) { Flash("Ctrl+J работает у хоста"); return; }
            FoodDatabase db = FoodDatabase.Instance;
            ProductDef p = null;
            if (db != null)
                for (int id = 1; id < 4096 && p == null; id++) { ProductDef d = db.Get((ushort)id); if (d != null && d.Title == want) p = d; }
            if (p == null) { Flash($"нет продукта «{want}» — CatCooks → Котлеты → 1"); return; }
            int n = Mathf.Min(2 * FoodUnits.Bucket, Mathf.Max(0, cw.FreeSpace));
            int put = cw.ServerAddContent(p.Id, p.StartState, n, 0, false);
            Flash($"Ctrl+J: «{want}» +{FoodUnits.Describe(put, CookUnit.Bucket)} в «{(cw.Def != null ? cw.Def.Title : cw.name)}»" + (pounded ? "" : " — теперь бей кувалдой"));
            Debug.Log($"[Отладка Ctrl+J] «{cw.name}»: +{put} порц. «{want}»", cw);
            _t = 0f;
        }

        /// <summary>
        /// v54 (отладка, хост): Alt+J — МОРС по этапам, в тару под прицелом (каждое нажатие — следующий):
        /// клюква 12 (давить отбойником) → жмых 6 + вода 36 (варить) → сок 6 + сахар 6 (в кипящий отвар) → готовый морс 48.
        /// </summary>
        private static int _morsStage;
        private void DebugMors()
        {
            Cookware cw = Aim();
            if (cw == null) { Flash("Alt+J: наведись на тару"); return; }
            if (!cw.IsServerInitialized) { Flash("Alt+J (морс) работает у хоста"); return; }
            var M = CookRecipeBook.Mors.Title;
            string[][] stages =
            {
                new[] { CookRecipeBook.Mors.Berry, "12" },
                new[] { CookRecipeBook.Mors.Pulp, "6", CookRecipeBook.Mors.Water, "36" },
                new[] { CookRecipeBook.Mors.Juice, "6", CookRecipeBook.Mors.Sugar, "6" },
                new[] { M, "48" },
            };
            string[] what = { "теперь прыгай в рюмке или отбойником", "теперь на огонь, варить 20 с", "в кипящий отвар — кипятить 8 с и снять", "готово — разливать" };
            int k = ((_morsStage % stages.Length) + stages.Length) % stages.Length;
            _morsStage++;
            if (k == 0) { DebugBerries(cw, 12); return; }      // v55: клюква — горстями (ягодами), а не в содержимое
            var sb = new StringBuilder();
            for (int i = 0; i + 1 < stages[k].Length; i += 2)
            {
                ProductDef p = FindTitle(stages[k][i]);
                if (p == null) { Flash($"Alt+J: нет «{stages[k][i]}» — CatCooks → Морс → 1"); return; }
                int n = Mathf.Min(int.Parse(stages[k][i + 1]), Mathf.Max(0, cw.FreeSpace));
                int put = cw.ServerAddContent(p.Id, TestState(p, FoodState.None, false), n, 0, false);
                sb.Append($"{p.Title} +{put}; ");
            }
            cw.ServerAgitate(0.4f);
            Flash($"Alt+J [{k + 1}/{stages.Length}]: {sb}— {what[k]}");
            Debug.Log($"[Отладка Alt+J] «{cw.name}»: морс, этап {k + 1}: {sb}", cw);
            _t = 0f;
        }

        /// <summary>v55: горсти клюквы (с уровня, потом из закрытых ящиков) — над тарой под прицелом, падают ягодами. Хост.</summary>
        private void DebugBerries(Cookware cw, int portions)
        {
            Collider iv = cw.InsideVolume;
            Bounds ib = iv != null ? iv.bounds : new Bounds(cw.MouthPoint, Vector3.one);
            float r = Mathf.Max(0.1f, Mathf.Min(ib.extents.x, ib.extents.z) * 0.5f);
            int got = 0, n = 0, fromCrates = 0;
            System.Func<int, Vector3> slot = i =>
            {
                float ang = i * 2.399f, rr = r * Mathf.Sqrt((i % 6 + 0.5f) / 6f);
                return new Vector3(ib.center.x + Mathf.Cos(ang) * rr, ib.max.y + 0.4f + (i / 6) * 0.5f, ib.center.z + Mathf.Sin(ang) * rr);
            };
            foreach (FoodPiece p in Object.FindObjectsByType<FoodPiece>(FindObjectsSortMode.None))
            {
                if (got >= portions) break;
                if (p == null || p.IsConsumed || p.IsHeld || !p.IsServerInitialized || !CookwareKeepWhole.IsWholeBerry(p)) continue;
                bool inPot = false;
                foreach (FoodPiece lp in cw.Loose) if (lp == p) { inPot = true; break; }
                if (inPot) continue;
                Vector3 at = slot(n++);
                Rigidbody rb = p.GetComponent<Rigidbody>();
                if (rb != null) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; rb.position = at; }
                p.transform.position = at;
                got += Mathf.Max(1, p.Count);
            }
            var taken = new System.Collections.Generic.List<Supply.SupplyItem>();
            foreach (Supply.SupplyCrate crate in Object.FindObjectsByType<Supply.SupplyCrate>(FindObjectsSortMode.None))
            {
                if (got >= portions) break;
                if (crate == null || !crate.IsServerInitialized) continue;
                taken.Clear();
                crate.ServerTakeOut(it => it.Product != null && it.Product.Title == CookRecipeBook.Mors.Berry && !it.Bucket, Mathf.Max(1, (portions - got + 4) / 5), taken);
                foreach (Supply.SupplyItem it in taken)
                {
                    FishNet.Object.NetworkObject nob = Supply.SupplyDelivery.ServerSpawnItem(crate, it, slot(n++), Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
                    FoodPiece fp = nob != null ? nob.GetComponent<FoodPiece>() : null;
                    got += fp != null ? Mathf.Max(1, fp.Count) : 5;
                    fromCrates++;
                }
            }
            string msg = got > 0 ? $"Alt+J [1/4]: клюква {got} порц. ({n} горстей{(fromCrates > 0 ? $", из ящиков {fromCrates}" : "")}) → «{(cw.Def != null ? cw.Def.Title : cw.name)}» — прыгай в рюмке или отбойником"
                                 : "Alt+J: клюквы нет — ни на уровне, ни в закрытых ящиках (Home — доставка)";
            Flash(msg);
            Debug.Log("[Отладка Alt+J] " + msg, cw);
            _t = 0f;
        }

        private static ProductDef FindTitle(string title)
        {
            FoodDatabase db = FoodDatabase.Instance;
            if (db == null) return null;
            for (int id = 1; id < 4096; id++) { ProductDef d = db.Get((ushort)id); if (d != null && d.Title == title) return d; }
            return null;
        }

        private void DebugFillWater(bool toFull)
        {
            Cookware cw = Aim();
            if (cw == null) { Flash("J: наведись на тару (кастрюлю, ведро)"); return; }
            if (!cw.IsServerInitialized) { Flash("J (налить воды) работает у хоста"); return; }
            if (_water == null)
            {
                FoodDatabase db = CookRecipeBook.Db();                 // v23.2 (FPS): из кэша
                if (db != null && db.Table != null)
                    for (int id = 1; id < 2048 && _water == null; id++)
                    {
                        ProductDef p = db.Table.GetProduct((ushort)id);
                        if (p != null && p.Title == "Вода") _water = p;
                    }
            }
            if (_water == null) { Flash("нет продукта «Вода»"); return; }
            int total = 0;
            for (int i = 0; i < cw.ViewCount; i++) total += cw.GetView(i).Count;
            int full = cw.Def != null ? cw.Def.Capacity : 30;
            // J — ровно 1 ведро (рецепты пишутся на ведро), Shift+J — до полной
            int need = toFull ? full - total : Mathf.Min(FoodUnits.Bucket, full - total);
            if (need <= 0) { Flash($"«{(cw.Def != null ? cw.Def.Title : cw.name)}» уже полная — K, чтобы опустошить"); return; }
            int put = cw.ServerAddContent(_water.Id, _water.StartState, need, 0, false);
            cw.ServerAgitate(0.6f);
            Flash($"J: +{FoodUnits.Describe(put, CookUnit.Bucket)} воды в «{(cw.Def != null ? cw.Def.Title : cw.name)}»");
            Debug.Log($"[Отладка J] +{put} порц. воды в «{cw.name}»", cw);
            _t = 0f;
        }

        // ───────────────────────── N: наполнить по рецепту ─────────────────────────

        private static System.Collections.Generic.List<CookRecipeDef> TestRecipes()
        {
            var list = new System.Collections.Generic.List<CookRecipeDef>();
            foreach (CookRecipeDef r in CookRecipeBook.Recipes)
                if (r != null && r.Driver == CookDriver.Book && r.Result != null && r.Steps.Count > 0 && !r.IsMistake) list.Add(r);   // «пригоревшее» — не для теста
            return list;
        }

        /// <summary>Выбранный для теста рецепт (имя — для подсказки).</summary>
        public static string TestRecipeTitle
        {
            get
            {
                var list = TestRecipes();
                return list.Count > 0 ? list[Mathf.Abs(_testRecipe) % list.Count].Title : "—";
            }
        }

        private void NextTestRecipe(int dir)
        {
            var list = TestRecipes();
            if (list.Count == 0) { Flash("N: в книге нет рецептов"); return; }
            _testRecipe = ((_testRecipe + dir) % list.Count + list.Count) % list.Count;
            CookRecipeDef r = list[_testRecipe];
            Flash($"«{r.Title}» ({_testRecipe + 1}/{list.Count}): N — ингредиенты, X — готовое «{r.Result.Title}» · Ctrl+N / Ctrl+Shift+N — другой");
            _t = 0f;
        }

        /// <summary>
        /// X: в тару под прицелом — сразу ГОТОВЫЙ результат выбранного рецепта, столько порций, сколько дал бы
        /// рецепт (все ингредиенты × объём шагов). Чтобы проверять этапы по отдельности: тесто, начинку, карамель…
        /// </summary>
        private void DebugFillReady()
        {
            Cookware cw = Aim();
            if (cw == null) { Flash("X: наведись на тару"); return; }
            if (!cw.IsServerInitialized) { Flash("X (готовый продукт) работает у хоста"); return; }
            var list = TestRecipes();
            if (list.Count == 0) { Flash("X: в книге нет рецептов"); return; }
            CookRecipeDef r = list[Mathf.Abs(_testRecipe) % list.Count];
            ProductDef into = r.Result;
            if (into == null) { Flash($"X: у рецепта «{r.Title}» нет результата"); return; }
            int full = cw.Def != null ? cw.Def.Capacity : FoodUnits.Bucket;
            int total = 0;
            foreach (CookRecipeDef.Ingredient ing in r.Ingredients)
                if (ing.Product != null) total += Mathf.Max(0, ing.ToPortions(ing.Amount));
            if (r.Base != null)
                total += r.BaseFillsContainer ? Mathf.CeilToInt(full * Mathf.Max(r.BaseMinFill, 0.98f)) : FoodUnits.ToPortions(r.BaseAmount, r.BaseUnit);
            float vk = 1f;
            foreach (CookRecipeDef.Step st in r.Steps) if (st.VolumeK > 0.01f) vk *= st.VolumeK;
            int n = Mathf.Max(1, Mathf.RoundToInt(total * vk));
            int room = full - cw.TotalCount;
            if (room <= 0) { Flash($"X: «{(cw.Def != null ? cw.Def.Title : cw.name)}» полная — K, чтобы опустошить"); return; }
            n = Mathf.Min(n, room);
            cw.ServerAddPinch(into.Id, into.StartState, n, 0, false);
            cw.ServerAgitate(0.4f);
            string where = cw.Def != null ? cw.Def.Title : cw.name;
            Flash($"X: готовое «{into.Title}» {FoodUnits.Describe(n, FoodUnits.NaturalUnit(into, into.StartState))} → «{where}»");
            Debug.Log($"[Отладка X] «{cw.name}»: положено готовое «{into.Title}» ×{n} порц. (как дал бы рецепт «{r.Title}»)", cw);
            _t = 0f;
        }

        /// <summary>
        /// N: в тару под прицелом — основа и ингредиенты выбранного рецепта ровно на одну порцию рецепта
        /// (если основа «заполняет тару» — до полной). Обработку (взбить, растопить…) делаешь сам.
        /// </summary>
        private void DebugFillRecipe()
        {
            Cookware cw = Aim();
            if (cw == null) { Flash("N: наведись на тару"); return; }
            if (!cw.IsServerInitialized) { Flash("N (наполнить по рецепту) работает у хоста"); return; }
            var list = TestRecipes();
            if (list.Count == 0) { Flash("N: в книге нет рецептов"); return; }
            CookRecipeDef r = list[Mathf.Abs(_testRecipe) % list.Count];
            int full = cw.Def != null ? cw.Def.Capacity : FoodUnits.Bucket;
            var sb = new StringBuilder();
            int batches = 1;
            foreach (CookRecipeDef.Ingredient ing in r.Ingredients)
            {
                if (ing.Product == null) continue;
                int n = ing.ToPortions(ing.Amount * batches);
                if (n <= 0) continue;
                FoodState st = TestState(ing.Product, ing.State, ing.CleanOnly);
                cw.ServerAddContent(ing.Product.Id, st, n, 0, false);
                sb.Append($"{ing.Product.Title} {ing.Describe(n)} ({FoodStateInfo.NameOf(st)}); ");
            }
            if (r.Base != null)
            {
                int n;
                if (r.BaseFillsContainer) n = Mathf.Max(0, Mathf.CeilToInt(full * Mathf.Max(r.BaseMinFill, 0.98f)) - (r.PerContainer ? cw.TotalCount : 0));
                else n = FoodUnits.ToPortions(r.BaseAmount, r.BaseUnit);
                if (n > 0)
                {
                    // у рецепта задано состояние основы (тесто ньокки — картофель ПЮРЕ) — кладём сразу в нём, а не сырым
                    FoodState bs = TestState(r.Base, r.BaseState, false);
                    int put = cw.ServerAddContent(r.Base.Id, bs, n, 0, false);
                    sb.Insert(0, $"{r.Base.Title} {FoodUnits.Describe(put, r.BaseUnit)}; ");
                }
            }
            cw.ServerAgitate(0.5f);
            string what = r.Steps.Count > 0 ? CookRecipeBook.StepTool(r.Steps[0].Kind, r.Driver) : "";
            Flash($"N: «{r.Title}» — положено. Теперь: {what}");
            Debug.Log($"[Отладка N] «{cw.name}»: под рецепт «{r.Title}» положено: {sb}→ {what}", cw);
            _t = 0f;
        }

        /// <summary>
        /// В каком состоянии класть ингредиент для теста (N), чтобы рецепт его засчитал:
        /// задано рецептом (лук — тёртый) → оно; «только чистое» → опалённое (если продукт опаляется: бульон) или чищеное;
        /// мясо (стартовое «туша целиком») → разделанное; иначе — стартовое продукта.
        /// </summary>
        private static FoodState TestState(ProductDef p, FoodState want, bool cleanOnly)
        {
            if (want != FoodState.None) return want;
            FoodState s = p.StartState;
            if (s == FoodState.Carcass) s = FoodState.Butchered;
            if (cleanOnly && p.Overrides != null)
                foreach (FoodRule r in p.Overrides)
                    if (r.Process == FoodProcess.Torch && r.To == FoodState.Torched) return FoodState.Torched;
            if (cleanOnly && (s == FoodState.Dirty || s == FoodState.Raw)) return FoodState.Peeled;
            return s;
        }

        // ───────────────────────── v23.49: Shift+N — НОВИНКИ ─────────────────────────

        /// <summary>Что Shift+N по очереди кладёт в тару (то, что перестроили: вид, рельеф, пар). Нет продукта — пропуск.</summary>
        private static readonly string[] Showcase =
        {
            // v23.66: МАКАРОН «Солёная каска» — тесто: ингредиенты → смеси (и ошибки повара)
            "Яичный белок", "Сахар", "Меренга", "Меренга перебитая", "Мука миндальная", "Миндальная смесь",
            "Тёртое какао", "Шоколадная паста", "Тесто для макарон", "Тесто для макарон перемешанное",
            // v23.66: МАКАРОН — начинка: карамель → солёная карамель → шоколадная масса → ганаш
            "Карамель", "Карамель горелая", "Сливочное масло", "Соль", "Солёная карамель", "Шоколадная масса", "Карамельный ганаш",
            // прочие новинки
            "Бисквитное тесто", "Мороженое", "Яичная масса", "Яичный желток",
            "Сливки", "Молоко", "Сметана", "Мёд", "Вода"
        };
        private static int _showcase = -1;

        private static string ShowcaseHint(Cookware cw)
        {
            if (cw != null && FindOn<BakeTray>(cw) != null) return "<size=11>Shift+N — сразу ИСПЕЧЁННЫЙ бисквит в опалубке (режь пилой прямо в ней)</size>";
            if (cw != null && cw.GetComponent<DessertPlate>() != null) return "<size=11>Shift+N — собрать Аляску (бисквит, мороженое, меренга); ещё раз — отсадить все хвостики</size>";
            string next = Showcase[(_showcase + 1 + Showcase.Length) % Showcase.Length];
            string prev = Showcase[((_showcase < 0 ? 0 : _showcase) - 1 + Showcase.Length * 2) % Showcase.Length];
            return $"<size=11>Shift+N — заменить содержимое на новинку (следующая: «{next}») · Alt+Shift+N — назад («{prev}»)</size>";
        }

        private static T FindOn<T>(Cookware cw) where T : Component
        {
            T t = cw.GetComponent<T>();
            if (t == null) t = cw.GetComponentInParent<T>();
            if (t == null) t = cw.GetComponentInChildren<T>();
            return t;
        }

        private void DebugShowcase(int dir = 1)
        {
            dir = dir < 0 ? -1 : 1;
            if (_showcase < 0 && dir < 0) _showcase = 0;                        // назад с самого начала — на последнюю
            Cookware cw = Aim();
            if (cw == null) { Flash("Shift+N: наведись на тару, опалубку или тарелку Аляски"); return; }
            if (!cw.IsServerInitialized) { Flash("Shift+N работает у хоста"); return; }
            string where = cw.Def != null ? cw.Def.Title : cw.name;

            // опалубка — сразу испечённый бисквит
            BakeTray tray = FindOn<BakeTray>(cw);
            if (tray != null)
            {
                string r = tray.DebugBakeNow();
                Flash("Shift+N: " + r);
                _t = 0f;
                return;
            }
            // тарелка Аляски — собрать, потом хвостики
            DessertPlate plate = cw.GetComponent<DessertPlate>();
            if (plate != null)
            {
                Flash("Shift+N: " + plate.DebugNextStage());
                _t = 0f;
                return;
            }

            FoodDatabase db = CookRecipeBook.Db();
            if (db == null || db.Table == null) { Flash("Shift+N: нет базы продуктов"); return; }
            for (int tries = 0; tries < Showcase.Length; tries++)
            {
                _showcase = (_showcase + dir + Showcase.Length * 2) % Showcase.Length;
                ProductDef p = null;
                for (int id = 1; id < 2048 && p == null; id++)
                {
                    ProductDef q = db.Table.GetProduct((ushort)id);
                    if (q != null && q.Title == Showcase[_showcase]) p = q;
                }
                if (p == null) continue;
                cw.ServerClear();
                int full = cw.Def != null ? cw.Def.Capacity : FoodUnits.Bucket;
                int n = Mathf.Clamp(Mathf.Max(FoodUnits.Bucket, Mathf.RoundToInt(full * 0.6f)), 1, full);
                int put = cw.ServerAddContent(p.Id, p.StartState, n, 0, false);
                cw.ServerAgitate(0.3f);
                Flash($"Shift+N: «{p.Title}» {FoodUnits.Describe(put, FoodUnits.NaturalUnit(p, p.StartState))} → «{where}» ({_showcase + 1}/{Showcase.Length})");
                Debug.Log($"[Отладка Shift+N] «{cw.name}»: содержимое заменено на «{p.Title}» ×{put} порц.", cw);
                _t = 0f;
                return;
            }
            Flash("Shift+N: ни одного продукта из списка новинок нет в базе");
        }

        /// <summary>Панель теста кухни сейчас на экране.</summary>
        private static bool PanelShown => Time.frameCount - Tools.BonfireTestKeys.ReservedFrame <= 2;

        private void Flash(string text) { _flash = text; _flashT = 2.5f; }

        // ═══════════════════ v33: НОВАЯ ПОДСКАЗКА ТАРЫ ═══════════════════
        // Смотришь на тару — справа карточка: что в ней, какой рецепт выходит, каждого ингредиента
        // «есть / надо» с допуском и значком (✔ в норме, ▼ мало, ▲ перебор), что лишнее, что делать дальше
        // и что ещё можно приготовить. F4 — скрыть. Shift+F4 — старая отладочная панель кухни.

        private const string Ok = "#7CE07C", Low = "#FFB84D", High = "#FF6B6B", Dim = "#A0A0A0", Acc = "#FFE066";

        private static string C(string col, string t) => $"<color={col}>{t}</color>";

        private static string Build(Cookware cw)
        {
            var sb = new StringBuilder();
            string title = cw.Def != null ? cw.Def.Title : cw.name;
            int cap = Mathf.RoundToInt(FoodUnits.BucketsIn(cw) * FoodUnits.Bucket);
            sb.AppendLine($"<size=17><b>{title}</b></size>  {C(Dim, $"{FoodUnits.Describe(cw.TotalCount, CookUnit.Bucket)} из {FoodUnits.Describe(cap, CookUnit.Bucket)}")}");
            CookwareHeat heat = cw.GetComponent<CookwareHeat>();
            if (heat != null)
            {
                float tc = heat.TemperatureC;
                if (tc > 30f) sb.AppendLine(C(tc >= 95f ? High : Low, $"{tc:0} °C" + (heat.IsBoiling ? " — кипит" : " — греется")));
                string car = heat.CaramelStatus();
                if (!string.IsNullOrEmpty(car)) sb.AppendLine("<b>" + car + "</b>");
            }

            // что лежит (кратко)
            FoodDatabase db = CookRecipeBook.Db();
            var have = new System.Collections.Generic.List<string>();
            for (int i = 0; i < cw.ViewCount; i++)
            {
                BagView v = cw.GetView(i);
                if (v.Count == 0) continue;
                ProductDef d = db != null ? db.Get(v.Product) : null;
                string st = v.State != FoodState.None && v.State != FoodState.Raw && d != null && v.State != d.StartState ? " " + FoodStateInfo.NameOf(v.State) : "";
                have.Add($"{(d != null ? d.Title : "#" + v.Product)}{st} {FoodUnits.Describe(v.Count, FoodUnits.NaturalUnit(d, v.State))}");
            }
            string loose = LooseLine(cw);
            if (have.Count == 0 && loose == null) sb.AppendLine(C(Dim, "пусто"));
            else
            {
                if (have.Count > 0) sb.AppendLine(C(Dim, "В таре: ") + string.Join(" · ", have));
                if (loose != null) sb.AppendLine(C(Dim, loose));
            }

            CookwareJournal j = CookwareJournal.Peek(cw);
            if (j == null) return sb.ToString();                                // клиент: рецепты считает хост
            if (!string.IsNullOrEmpty(j.LastResult) && j.Recipe == null) sb.AppendLine(C(Ok, "✔ " + j.LastResult));

            var tips = CookRecipeBook.Analyze(cw, j, 3);
            if (tips.Count == 0) return sb.ToString();
            CookRecipeBook.TipView t0 = tips[0];
            sb.AppendLine();
            string head = t0.Running ? "ГОТОВИТСЯ" : t0.Ready ? "ГОТОВО К ОБРАБОТКЕ" : "СОБИРАЕТСЯ";
            sb.AppendLine($"<size=15><b>{t0.Recipe.Title}</b></size> ×{t0.Batches}  {C(t0.Running || t0.Ready ? Ok : Acc, head)}" +
                          (t0.Ready || t0.Running ? C(Dim, $"  оценка ≈{t0.Score:0}") : ""));
            foreach (CookRecipeBook.TipRow r in t0.Rows)
            {
                string mark, col;
                switch (r.Status)
                {
                    case 3: mark = "●"; col = Acc; break;
                    case 0: mark = "✔"; col = Ok; break;
                    case 1: mark = "▲"; col = High; break;
                    case 2: mark = "✖"; col = High; break;
                    default: mark = r.Have > 0 || r.Pending > 0 ? "▼" : "○"; col = Low; break;
                }
                string pend = r.Pending > 0 ? C(Dim, $" (+{r.Pending} порц. кусками)") : "";
                if (r.Status == 3 || (r.Status == -1 && r.Min == 0 && r.Max == 0))
                    sb.AppendLine($"{C(col, mark)} {r.Title}: {r.HaveText}{pend} {C(Dim, "— " + r.RangeText)}");
                else
                    sb.AppendLine($"{C(col, mark)} {r.Title}: {C(col, r.HaveText)}{pend} {C(Dim, $"/ надо {r.NeedText} ({r.RangeText})")}");
            }
            foreach (string e in t0.Allowed) sb.AppendLine(C(Ok, "✔ ") + C(Dim, e));
            foreach (string e in t0.Extras) sb.AppendLine(C(High, "✖ лишнее: ") + e);
            if (!string.IsNullOrEmpty(t0.NextAction)) sb.AppendLine(C(Acc, "➜ ") + "<b>" + t0.NextAction + "</b>");
            if (tips.Count > 1)
            {
                var alt = new System.Collections.Generic.List<string>();
                for (int i = 1; i < tips.Count; i++) alt.Add(tips[i].Recipe.Title + (tips[i].Ready ? " (всё есть)" : ""));
                sb.AppendLine(C(Dim, "Ещё можно: " + string.Join(" · ", alt)));
            }
            return sb.ToString();
        }

        /// <summary>Куски, что плавают/лежат в таре собой (кастрюля-суп, сковорода) — их тоже видно в списке.</summary>
        private static string LooseLine(Cookware cw)
        {
            var counts = new System.Collections.Generic.Dictionary<string, int>();
            foreach (FoodPiece p in cw.Loose)
            {
                if (p == null || p.IsConsumed || p.IsHeld) continue;
                string k = (p.Def != null ? p.Def.Title : p.name) + " (" + FoodStateInfo.NameOf(p.State) + ")";
                counts.TryGetValue(k, out int n);
                counts[k] = n + 1;
            }
            if (counts.Count == 0) return null;
            var parts = new System.Collections.Generic.List<string>();
            foreach (var kv in counts) parts.Add($"{kv.Key} ×{kv.Value}");
            return "Целиком: " + string.Join(", ", parts);
        }

        private void OnGUI()
        {
            if (_flashT > 0f && !string.IsNullOrEmpty(_flash))
            {
                _flashT -= Time.unscaledDeltaTime;
                var fs = new GUIStyle(GUI.skin.box) { fontSize = 15 };
                Vector2 sz = fs.CalcSize(new GUIContent(_flash));
                GUI.Box(new Rect(Screen.width * 0.5f - sz.x * 0.5f - 6f, Screen.height * 0.5f + 70f, sz.x + 12f, 26f), _flash, fs);
            }
            if (!Visible || string.IsNullOrEmpty(_text)) return;
            if (_style == null)
            {
                _style = new GUIStyle(GUI.skin.box) { fontSize = 14, alignment = TextAnchor.UpperLeft, richText = true, wordWrap = true, padding = new RectOffset(12, 12, 10, 10) };
                var bg = new Texture2D(1, 1); bg.SetPixel(0, 0, new Color(0.08f, 0.07f, 0.06f, 0.82f)); bg.Apply();
                _style.normal.background = bg; _style.normal.textColor = new Color(0.95f, 0.93f, 0.88f);
            }
            float w = Mathf.Min(460f, Screen.width * 0.34f);
            float h = _style.CalcHeight(new GUIContent(_text), w);
            // справа, на уровне прицела — не закрывает тару и подсказки снизу
            float y = Mathf.Clamp(Screen.height * 0.5f - h * 0.35f, 60f, Screen.height - h - 20f);
            GUI.Box(new Rect(Screen.width - w - 18f, y, w, h), _text, _style);
        }
    }
}
