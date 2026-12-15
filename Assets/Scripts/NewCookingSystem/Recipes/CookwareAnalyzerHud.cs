// CatCooks 243.4 FiloTray
using System.Text;
using CatCooks.Food.Tools;
using UnityEngine;
using Kvass = CatCooks.Food.CookRecipeBook.Kvass;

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

        private string _text;
        private int _kvassProgress;
        private string _kvassColor;
        private float _t;
        private GUIStyle _style;
        private RaycastHit[] _hits = new RaycastHit[48];
        private PlayerInteractor _localPlayer;
        private float _nextPlayerLookup;
        private const float AimReach = 7f;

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
            if (_flashT > 0f) _flashT -= Time.unscaledDeltaTime;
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
            _t -= Time.unscaledDeltaTime;
            if (_t > 0f) return;
            _t = .12f;
            _kvassProgress = -1;
            Cookware target = ReadAim(out RaycastHit hit, out InteractableItem held, out Transform aimOrigin);
            _text = HudHint(target, hit, held, aimOrigin);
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

        private Cookware Aim() => ReadAim(out _, out _, out _);

        private PlayerInteractor LocalPlayer(Camera camera)
        {
            var parent = camera.GetComponentInParent<PlayerInteractor>();
            if (parent != null && parent.IsOwner) return _localPlayer = parent;
            if (_localPlayer != null && _localPlayer.IsOwner && _localPlayer.isActiveAndEnabled) return _localPlayer;
            _localPlayer = null;
            if (Time.unscaledTime < _nextPlayerLookup) return null;
            _nextPlayerLookup = Time.unscaledTime + .5f;
            foreach (PlayerInteractor player in FindObjectsByType<PlayerInteractor>(FindObjectsSortMode.None))
                if (player.IsOwner) return _localPlayer = player;
            return null;
        }

        private Cookware ReadAim(out RaycastHit item, out InteractableItem held, out Transform aimOrigin)
        {
            item = default;
            held = null;
            aimOrigin = null;
            Camera cam = Camera.main;
            if (cam == null) return null;
            PlayerInteractor player = LocalPlayer(cam);
            aimOrigin = player != null ? player.AimOrigin : cam.transform;
            held = player != null ? player.Hand?.HeldItem : null;

            Ray ray = cam.ViewportPointToRay(new Vector3(.5f, .5f));
            if ((held is ScoopItem spiceScoop && spiceScoop.HasChurrosCondiment) ||
                (held is FoodPiece handFood && handFood.TryGetComponent<ChurroPieceLook>(out _)))
            {
                Cookware dessert = FishServingPlate.Aim(ray, AimReach, held.transform, forChurros: true);
                if (dessert != null) return dessert;
            }
            if (held is ScoopItem scoop && (scoop.HasFriesLoad || scoop.HasServingSalt))
            {
                Cookware plate = FishServingPlate.Aim(ray, AimReach, held.transform);
                if (plate != null) return plate;
            }
            int count = Physics.RaycastNonAlloc(ray, _hits, AimReach, ~0, QueryTriggerInteraction.Collide);
            while (count == _hits.Length && _hits.Length < 192)
            {
                System.Array.Resize(ref _hits, _hits.Length * 2);
                count = Physics.RaycastNonAlloc(ray, _hits, AimReach, ~0, QueryTriggerInteraction.Collide);
            }

            float solidDistance = float.PositiveInfinity, vesselDistance = float.PositiveInfinity;
            float triggerDistance = float.PositiveInfinity;
            RaycastHit trigger = default;
            Cookware vessel = null;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = _hits[i];
                Collider collider = hit.collider;
                if (collider == null || collider.transform.IsChildOf(cam.transform) ||
                    (held != null && collider.transform.IsChildOf(held.transform)) ||
                    (player != null && collider.transform.IsChildOf(player.transform))) continue;
                if (!collider.isTrigger && hit.distance < solidDistance)
                {
                    solidDistance = hit.distance;
                    item = hit;
                }
                else if (collider.isTrigger && hit.distance < triggerDistance)
                {
                    triggerDistance = hit.distance;
                    trigger = hit;
                }

                if (hit.distance >= vesselDistance) continue;
                Cookware candidate = CookwareUnder(collider);
                if (candidate == null || !candidate.isActiveAndEnabled) continue;
                vesselDistance = hit.distance;
                vessel = candidate;
            }

            Collider front = item.collider;
            if (front == null)
            {
                if (vessel == null) item = trigger;
                return vessel;
            }
            Cookware frontVessel = CookwareUnder(front);
            if (front.GetComponentInParent<CinnamonStick>() != null) return vessel;
            if (vesselDistance < solidDistance - .02f && vessel != frontVessel)
            {
                // A trigger volume in front of the solid mesh is the cookware under the crosshair.
                item = default;
                return vessel;
            }
            if (frontVessel != null && frontVessel.isActiveAndEnabled) return frontVessel;
            if (front.GetComponentInParent<PotatoChipPiece>() is PotatoChipPiece stick)
            {
                // Raw sticks are moved as independent pieces, so their colliders are outside the bucket hierarchy.
                Vector3 position = stick.transform.position;
                if (vessel != null && vessel.IsInside(position)) return vessel;
                foreach (Cookware bucket in Cookware.All)
                    if (bucket != null && bucket.RawFries > 0 && bucket.IsInside(position)) return bucket;
            }
            return vesselDistance <= solidDistance + .05f ? vessel : null;
        }

        private static Cookware CookwareUnder(Collider hit)
        {
            Cookware vessel = hit.GetComponentInParent<Cookware>();
            if (vessel != null) return vessel;
            if (hit.GetComponentInParent<CodFillet>() is CodFillet cod) return cod.HudCookware;
            if (hit.GetComponentInParent<FriesServingPortion>() is FriesServingPortion fries && fries.Plate != null)
                return CookwareLookup.Of(fries.Plate, hit.transform.position);
            if (hit.GetComponentInParent<ChurroPieceLook>() is ChurroPieceLook churro && churro.Plate != null)
                return CookwareLookup.Of(churro.Plate, hit.transform.position);
            if (hit.GetComponentInParent<CCConcreteTruckVehicle>() is CCConcreteTruckVehicle truck) return truck.cookware;
            return null;
        }

        private string HudHint(Cookware target, RaycastHit hit, InteractableItem held, Transform aimOrigin)
        {
            if (held is FoodPiece handFood && handFood.TryGetComponent<ChurroPieceLook>(out _) && ChurrosFinishAssets.Get != null)
                return ChurrosServing.Hint(target) ?? "Чуррос · ПКМ положить на десертную или обеденную тарелку.";
            if (held is ScoopItem spiceScoop && spiceScoop.HasChurrosCondiment && ChurrosServing.IsPlate(target))
            {
                string hint = ChurrosServing.Hint(target) ?? "Сначала положи три чурроса на тарелку.";
                if (!string.IsNullOrEmpty(spiceScoop.ServingNotice)) hint += "\n" + spiceScoop.ServingNotice;
                return hint;
            }
            if (held is CarriedContainer carrier && carrier.GetComponent<Cookware>() is Cookware bucket && bucket.RawFries > 0)
            {
                int raw = bucket.RawFries;
                string contents = $"В ведре · {raw} сырых брусков.";
                string destination = raw >= FriesRecipe.SticksPerShovel ?
                    "Наведи на сковороду с маслом · удерживай ЛКМ." :
                    $"Добавь ещё {FriesRecipe.SticksPerShovel - raw} брусков для жарки.";
                if (target != null && target.TryGetComponent(out CodOilPan pan) &&
                    pan.Hint(forFries: true, showPour: raw >= FriesRecipe.SticksPerShovel) is string panHint)
                    return raw >= FriesRecipe.SticksPerShovel ? contents + "\n" + panHint :
                        contents + "\n" + destination + "\n" + panHint;
                return contents + "\n" + destination;
            }

            if (held is ScoopItem scoop && (scoop.HasFriesLoad || scoop.HasServingSalt))
            {
                string notice = string.IsNullOrEmpty(scoop.ServingNotice) ? "" : "\n" + scoop.ServingNotice;
                if (scoop.HasFriesLoad)
                {
                    string contents = $"Лопата · {scoop.LoadCount} брусков.";
                    if (target == null) return contents + "\nПКМ по чистой таре или тарелке." + notice;
                    if (CodFillet.IsServingPlate(target))
                        return contents + "\n" + Build(target, forFriesPlate: true) + notice;
                    if (target.TryGetComponent(out CodOilPan _))
                        return contents + "\nПереложи картофель в чистую тару или на тарелку." + notice;
                    return contents + "\n" + Build(target, forFriesStorage: true) + notice;
                }
                if (target != null && CodFillet.IsServingPlate(target))
                    return Build(target, forFriesPlate: false, forSalt: true) + notice;
            }

            // Active cookware keeps its own status when individual food colliders are in front.
            bool friesTarget = target != null && (target.RawFries > 0 || target.HasCookedFries ||
                FriesServingPortion.On(target) != null || CodFillet.On(target) != null || (target.TryGetComponent(out CodOilPan oil) && oil.HasFriesInPan));
            if(target && CoffeePrep.Hint(target) is string coffeeStatus)return coffeeStatus;
            string action = ItemHint(hit, held, aimOrigin);
            if (friesTarget && (action == null || hit.collider == null ||
                hit.collider.GetComponentInParent<PotatoChipPress>() == null))
            {
                string status = Build(target);
                return held is TongsItem && action != null ? action + "\n" + status : status;
            }
            return action ?? (target != null ? Build(target) : null);
        }

        private static string ItemHint(RaycastHit hit, InteractableItem held, Transform aimOrigin)
        {
            if (held is TatinTart tartInHand) return tartInHand.Hint();
            if (held is TongsItem tongs && tongs.CodHint() is string holdingFish) return holdingFish;
            if (held is ScoopItem shovel && aimOrigin != null && shovel.CanAimFishStrike(aimOrigin))
                return "Живая треска\nЛКМ лопатой · оглушить";
            if (held is FoodPiece pieceInHand && pieceInHand.TryGetComponent(out CodFillet _))
                return "Сырое филе в лапах · G положить · ЛКМ бросить\nДля обвалки и кляра возьми клещи";
            if (held is FoodPiece heldSpice && heldSpice.TryGetComponent(out CinnamonStick inHand))
                return inHand.Hint(true);
            Collider collider = hit.collider;
            if (collider == null) return null;
            if (collider.GetComponentInParent<CinnamonStick>() is CinnamonStick cinnamon)
                return cinnamon.Hint(false);
            if (collider.GetComponentInParent<FoodHeap>() is FoodHeap spice && spice.Def?.Title == CinnamonStick.PowderTitle)
                return $"Молотая корица · {spice.Count} доз.\nЛКМ пустым мастерком или лопатой · зачерпнуть.";
            PotatoChipPress press = collider.GetComponentInParent<PotatoChipPress>();
            if (press == null && collider.GetComponentInParent<FoodPiece>() is FoodPiece potato)
                press = PotatoChipPress.AtInput(potato, hit.point);
            if (press != null) return press.Hint();
            if (collider.GetComponentInParent<TatinTart>() is TatinTart tartOnSurface) return tartOnSurface.Hint();
            if (collider.GetComponentInParent<CodWhole>() is CodWhole cod) return cod.Hint();
            if (collider.GetComponentInParent<CodFillet>() is CodFillet fillet) return fillet.Hint();
            if (collider.GetComponentInParent<TatinPan>() != null && held is TatinDough carried) return carried.Hint();
            var sheet = collider.GetComponentInParent<TatinDough>();
            if (sheet != null) return sheet.Hint();
            var piece = collider.GetComponentInParent<TatinPortion>();
            if (piece == null || piece.Piece == null) return null;
            return $"Тарт Татен · {FoodStateInfo.NameOf(piece.Piece.State)} · {piece.Stars}★";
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
            if (FiloFinish.OnPlate(cw)) return "";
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
            if(FiloFinish.OnPlate(cw))return;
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

        private string Build(Cookware cw, bool forFriesPlate = false, bool forFriesStorage = false, bool forSalt = false)
        {
            var sb = new StringBuilder();
            string title = cw.Def != null ? cw.Def.Title : cw.name;
            if (cw.TryGetComponent<BakeTray>(out var filoPan) && filoPan.Layers247!=0)
            {
                if (FiloFinish.Active(filoPan.Layers247)) return FiloFinish.Describe(filoPan.Layers247);
                var sheet=new FiloStack(filoPan.Layers247);
                string stage=sheet.edges!=15 ? $"Обрезано {FiloLayers.FiloCount(filoPan.FiloPaint)}/48" :
                    sheet.offcuts>0 ? $"Обрезки · {sheet.offcuts} порц." :
                    sheet.layer==4 ? $"Пропилы · {FiloLayers.FiloCount(filoPan.FiloPaint)}/6" : $"Паста · {FiloLayers.FiloCount(filoPan.FiloPaint)*100/64}%";
                return $"<b>Пахлава · лист {sheet.layer}/4</b>\n{stage}\n{sheet.Hint}";
            }
            if(FiloFinish.OnPlate(cw))return "<b>Пахлава · подано</b>\n1 порция · F взять тарелку";
            var coffeeHint=CoffeePrep.Hint(cw);
            if(coffeeHint!=null)return coffeeHint;
            var asianHint=AsianPrep.Hint(cw);
            if(asianHint!=null)return asianHint;
            if(cw.HasRamenBatch)return cw.RamenTimer();
            if(cw.Dish() is RamenBowl ramenBowl)return ramenBowl.Hint();
            if(RamenPrep.Active && RamenPrep.Tray(cw) && cw.CountOf(Chashu.Get.Soy.Id)>0)
                return $"Адзитама · соевый соус на {cw.CountOf(Chashu.Get.Soy.Id)} яиц\nОчищенные яйца · 60 с на маринование";
            string noodleHint=RamenPrep.Hint(cw);
            if(noodleHint!=null)return noodleHint;
            string porkHint=Chashu.Hint(cw);
            if(porkHint!=null)return porkHint;
            string ramenHint=Tonkotsu.Hint(cw);
            if(ramenHint!=null)return ramenHint;
            var glaze=new FiloFinish.Glaze();
            if(glaze.Read(cw))
            {
                if(glaze.Ready)return glaze.Hint(0);
                if(cw.TryGetComponent<CookwareHeat>(out var glazeHeat))return glaze.Hint(glazeHeat.TemperatureC);
            }
            var nuts=new FiloLayers.Nuts();
            if(cw.IsBankaTray && nuts.Read(cw))
            {
                string next=nuts.Batches>0 ? $"Води отбойником с ЛКМ · получится доз {nuts.Batches}" :
                    nuts.m>0 ? "ЛКМ пустым мастерком · взять дозу" : "На дозу нужно 3 + 3 + 1";
                return $"<b>Ореховая паста · готово {nuts.m}</b>\nГрецкие {nuts.w} · фисташки {nuts.p} · масло {nuts.b}\n{next}";
            }
            int raw = cw.RawFries;
            int cooked = cw.CookedFriesCount;
            var friesServing = FriesServingPortion.On(cw);
            CodFillet platedFish = CodFillet.On(cw);
            int cap = Mathf.RoundToInt(FoodUnits.BucketsIn(cw) * FoodUnits.Bucket);
            string volume = raw > 0 ? $"{raw} сырых брусков" : cooked > 0 ? $"{cooked} готовых брусков" :
                friesServing != null || platedFish != null || forFriesPlate || forSalt ? "" :
                $"{FoodUnits.Describe(cw.TotalCount, CookUnit.Bucket)} из {FoodUnits.Describe(cap, CookUnit.Bucket)}";
            sb.AppendLine($"<size=17><b>{title}</b></size>  {C(Dim, volume)}");
            string plovTip = cw.TryGetComponent(out PlovPot kazan) ? kazan.Hint :
                cw.TryGetComponent(out PlovRiceRinser riceWash) ? riceWash.Hint() : null;
            if (!string.IsNullOrEmpty(plovTip))
            {
                sb.AppendLine(plovTip);
                return sb.ToString();
            }
            int platedPlov = PlovKitchenAssets.OnPlate(cw);
            if (platedPlov > 0)
            {
                int stars = PlovKitchenAssets.Stars(cw);
                sb.AppendLine(stars > 0 ? $"Плов · {stars}★ · подай коту." : "Плов · добавь полную порцию.");
                return sb.ToString();
            }
            string lemonade = cw.TryGetComponent(out SuissaMixer suissa) ? suissa.Hint : SuissaAssets.ServingHint(cw);
            if (!string.IsNullOrEmpty(lemonade))
            {
                sb.AppendLine(lemonade);
                return sb.ToString();
            }
            int frozenWater = SuissaIce.FrozenWater(cw);
            if (frozenWater > 0)
            {
                sb.AppendLine($"Ледяная плита · {frozenWater} порц.\nЛКМ кувалдой по таре · раздробить лёд.");
                return sb.ToString();
            }
            CCConcreteTruckVehicle truck = cw.GetComponentInParent<CCConcreteTruckVehicle>();
            bool kvass = truck != null && truck.cookware == cw &&
                (truck.KvassStage != Kvass.Stage.None || !string.IsNullOrEmpty(truck.KvassHint));
            CookwareHeat heat = cw.GetComponent<CookwareHeat>();
            string chouxHint = cw.TryGetComponent(out ChurrosDoughPot churros) ? churros.Hint() : null;
            string churrosPlate = ChurrosServing.Hint(cw);
            string finishHint = cw.TryGetComponent(out ChurrosFinishVat finish) ? finish.Hint() : null;
            string codPanHint = cw.TryGetComponent(out CodOilPan oilPan) && oilPan.isActiveAndEnabled ? oilPan.Hint() : null;
            ushort duxId=WellingtonCut.DuxIn(cw,out bool hasChampignon);
            if(duxId!=0)codPanHint="Дюксель готов · ЛКМ мастерком по сковороде · ПКМ по мясу с горчицей";
            else if(hasChampignon && oilPan && !oilPan.HasFriesInPan)codPanHint=null;
            if (heat != null && !kvass && codPanHint == null && chouxHint == null && finishHint == null)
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
                if (v.Count == 0 || FriesRecipe.IsCookedProduct(v.Product)) continue;
                ProductDef d = db != null ? db.Get(v.Product) : null;
                string st = v.State != FoodState.None && v.State != FoodState.Raw && d != null && v.State != d.StartState ? " " + FoodStateInfo.NameOf(v.State) : "";
                int stars = Kvass.DrinkStars(v);
                string rating = stars > 0 ? " " + C(Acc, new string('★', stars) + new string('☆', 5 - stars)) : "";
                have.Add($"{(d != null ? d.Title : "#" + v.Product)}{st} {FoodUnits.Describe(v.Count, FoodUnits.NaturalUnit(d, v.State))}{rating}");
            }
            string loose = LooseLine(cw);
            if (have.Count == 0 && loose == null && raw == 0 && cooked == 0 && friesServing == null && platedFish == null && !forFriesPlate && !forSalt &&
                (oilPan == null || !oilPan.HasFriesInPan))
                sb.AppendLine(C(Dim, "пусто"));
            else
            {
                if (have.Count > 0) sb.AppendLine(C(Dim, "В таре: ") + string.Join(" · ", have));
                if (loose != null) sb.AppendLine(C(Dim, loose));
            }

            if (friesServing != null || platedFish != null || forFriesPlate || forSalt)
            {
                string issue = FishServingPlate.PlacementIssue(cw);
                if (friesServing != null)
                    sb.AppendLine(friesServing.Hint(forFriesPlate && issue == null));
                else if (forFriesPlate && issue == null)
                    sb.AppendLine($"Фри · 0/{FriesRecipe.SticksPerServing} брусков · ПКМ лопатой выложить.");
                if (platedFish != null) sb.AppendLine(platedFish.Hint());
                if ((forFriesPlate || forSalt) && issue != null) sb.AppendLine(issue);
                else if (forSalt && friesServing == null) sb.AppendLine("Сначала положи фри на тарелку.");
                if (platedFish != null && friesServing != null &&
                    FriesServingPortion.CountOn(cw) >= FriesRecipe.SticksPerServing)
                {
                    int stars = Mathf.RoundToInt((platedFish.Stars + friesServing.Stars(cw)) * .5f);
                    sb.AppendLine($"Фиш энд чипс · оценка {stars}★");
                    if (platedFish.HasSauce && FriesServingPortion.SaltOn(cw) > 0)
                        sb.AppendLine("Порция готова · отнеси коту.");
                }
                return sb.ToString();
            }
            if (oilPan != null && oilPan.HasFriesInPan && codPanHint != null)
            {
                sb.AppendLine(codPanHint);
                return sb.ToString();
            }

            if (raw > 0)
                sb.AppendLine("F взять тару · ЛКМ высыпать в масло.");
            if (cooked > 0)
                sb.AppendLine($"ЛКМ пустой лопатой · зачерпнуть {FriesRecipe.SticksPerShovel} брусков.");
            if (forFriesStorage)
            {
                bool space = cw.TotalCount == cooked && !cw.HasLoosePieces && raw == 0 &&
                    cw.FreeSpace >= FriesRecipe.SticksPerShovel && !(cw.TryGetComponent(out PotLidSocket lid) && lid.HasLid);
                sb.AppendLine(space ? "ПКМ лопатой · переложить 6 брусков." : "Нужна открытая чистая тара с местом для шести брусков.");
            }
            if (raw > 0 || cooked > 0 || forFriesStorage) return sb.ToString();

            if (churrosPlate != null || finishHint != null)
            {
                sb.AppendLine(churrosPlate ?? finishHint);
                return sb.ToString();
            }
            if (chouxHint != null)
            {
                sb.AppendLine(chouxHint);
                return sb.ToString();
            }
            if (cw.TryGetComponent(out CodBatterVat batter) && batter.Hint() is string codBatter)
            {
                sb.AppendLine(codBatter);
                return sb.ToString();
            }

            if (TatinRules.TryReadMix(cw, out var mix))
            {
                sb.AppendLine(TatinRules.MixHint(cw, mix));
                return sb.ToString();
            }

            if (kvass)
            {
                AppendKvass(sb, truck);
                return sb.ToString();
            }

            if (codPanHint != null)
            {
                sb.AppendLine(codPanHint);
                return sb.ToString();
            }
            if (cw.TryGetComponent(out TatinPan pan) && pan.Hint() is string tart)
            {
                sb.AppendLine(tart);
                return sb.ToString();
            }
            foreach (TatinPortion serving in TatinPortion.All)
            {
                if (serving == null || serving.Plate != cw.NetworkObject || serving.Plate == null || serving.Piece == null) continue;
                sb.AppendLine($"Тарт Татен · {FoodStateInfo.NameOf(serving.Piece.State)} · {serving.Stars}★");
                break;
            }
            string filo243 = CookRecipeBook.FiloTray243(cw);
            if (!string.IsNullOrEmpty(filo243)) return sb.AppendLine(filo243).ToString();
            CookwareJournal j = cw.IsBankaTray ? CookwareJournal.Of(cw) : CookwareJournal.Peek(cw);
            if(cw.IsBankaTray && j != null) j.Sync();
            if (j == null && (truck == null || truck.cookware != cw)) return sb.ToString();
            if (j == null) j = CookwareJournal.Of(cw);
            if (j == null) return sb.ToString();
            j.Sync();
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

        private void AppendKvass(StringBuilder sb, CCConcreteTruckVehicle truck)
        {
            Kvass.Stage stage = truck.KvassStage;
            int temp = truck.KvassTemperature;
            string title = "Квас";
            string limit = null;
            _kvassColor = string.IsNullOrEmpty(truck.KvassHint) ? Ok : Low;
            switch (stage)
            {
                case Kvass.Stage.Wort:
                    title = temp >= 0 && temp < Kvass.FermentMinC && truck.KvassProgress == 0 ? "Сусло · нагрев" : "Сусло · брожение";
                    limit = $"{Kvass.FermentMinC}–{Kvass.FermentMaxC} °C";
                    _kvassProgress = truck.KvassProgress;
                    break;
                case Kvass.Stage.Rest:
                    title = temp > Kvass.RestMaxC && truck.KvassProgress == 0 ? "Сброжено · остывание" : "Сброжено · выдержка";
                    limit = $"до {Kvass.RestMaxC} °C";
                    _kvassProgress = truck.KvassProgress;
                    break;
                case Kvass.Stage.Ready:
                    title = "Квас готов";
                    _kvassColor = Ok;
                    if (truck.KvassProgress < 100) _kvassProgress = truck.KvassProgress;
                    break;
                case Kvass.Stage.Overfermented:
                    title = "Квас перебродил · сбрось давление";
                    _kvassColor = Low;
                    _kvassProgress = truck.KvassProgress;
                    break;
                case Kvass.Stage.Critical:
                    title = "Критическое давление";
                    _kvassColor = High;
                    _kvassProgress = truck.KvassProgress;
                    break;
                case Kvass.Stage.OpenHeating:
                    title = "Партия портится";
                    _kvassProgress = truck.KvassProgress;
                    _kvassColor = High;
                    break;
                case Kvass.Stage.Spoiled:
                    title = CookRecipeBook.LiquidSlop;
                    _kvassColor = High;
                    break;
            }
            sb.AppendLine();
            sb.AppendLine($"<b>{title}</b>" + (_kvassProgress >= 0 ? C(_kvassColor, $"  {_kvassProgress}%") : ""));
            if (temp >= 0)
                sb.AppendLine($"Содержимое {temp} °C" + (limit != null ? C(Dim, $"  ·  норма {limit}") : ""));
            if (!string.IsNullOrEmpty(truck.KvassHint)) sb.AppendLine(C(_kvassColor, truck.KvassHint));
        }

        /// <summary>Куски, что плавают/лежат в таре собой (кастрюля-суп, сковорода) — их тоже видно в списке.</summary>
        private static string LooseLine(Cookware cw)
        {
            if (!cw.HasLoosePieces) return null;
            var counts = new System.Collections.Generic.Dictionary<string, int>();
            foreach (FoodPiece p in cw.Loose)
            {
                if (p == null || p.IsConsumed || p.IsHeld || PotatoChipPiece.IsRawStick(p)) continue;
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
            if (Event.current.type != EventType.Repaint) return;
            if (_flashT > 0f && !string.IsNullOrEmpty(_flash))
            {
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
            float textHeight = _style.CalcHeight(new GUIContent(_text), w);
            float h = textHeight + (_kvassProgress >= 0 ? 13f : 0f);
            // справа, на уровне прицела — не закрывает тару и подсказки снизу
            float topLimit = Mathf.Max(8f, Screen.height - h - 20f);
            float y = Mathf.Clamp(Screen.height * 0.5f - h * 0.35f, Mathf.Min(60f, topLimit), topLimit);
            float x = Screen.width - w - 18f;
            GUI.Box(new Rect(x, y, w, h), _text, _style);
            if (_kvassProgress >= 0)
            {
                var track = new Rect(x + 12f, y + textHeight - 4f, w - 24f, 6f);
                Color saved = GUI.color;
                GUI.color = new Color(.32f, .29f, .25f);
                GUI.DrawTexture(track, Texture2D.whiteTexture);
                track.width *= _kvassProgress / 100f;
                if (ColorUtility.TryParseHtmlString(_kvassColor, out Color fill)) GUI.color = fill;
                if (track.width > 0f) GUI.DrawTexture(track, Texture2D.whiteTexture);
                GUI.color = saved;
            }
        }
    }
}
