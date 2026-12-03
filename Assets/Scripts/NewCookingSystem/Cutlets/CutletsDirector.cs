using System.Collections.Generic;
using FishNet;
using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// КОТЛЕТЫ — общие мелочи, ставить в сцену не нужно (создаётся сам):
    ///   • Хлеб (Буханка / Багет / Хлеб), очищенный ШЛИФМАШИНКОЙ («Чистить» → «Чищеное»), становится продуктом «Мякиш» (сервер);
    ///     у всех — светлый, без корки (подкраска батона цветом мякиша).
    ///   • Кучка «Фарш отбитый» на столе/полу (бросок мастерком) становится КОМКОМ — котлетой для формовки (префаб — CutletSettings).
    ///   • Рецепты, которые начинаются с «Выдержать» (хлебная масса: мякиш размокает в молоке), идут сами в любой таре,
    ///     даже без нагрева (ведро). Где есть Cookware Heat и рецепт уже идёт — его ведёт нагрев.
    /// </summary>
    public sealed class CutletsDirector : MonoBehaviour
    {
        private static CutletsDirector _inst;
        private float _scanAt, _restAt, _heapAt, _warnAt, _drainAt;
        private ProductDef _water;
        private readonly List<FoodPiece> _containTmp = new List<FoodPiece>();
        private readonly Dictionary<FoodPiece, float> _pieceR = new Dictionary<FoodPiece, float>();

        /// <summary>
        /// v49j: КУСКИ НЕ ВЫЛЕЗАЮТ ИЗ ТАРЫ. Всё, что лежит в таре куском (картошка в кастрюле, овощи, котлеты), сервер каждый
        /// физический шаг держит внутри полости: не дальше стенки (радиус полости − размер куска), не ниже дна; толчок наружу
        /// гасится, скорость внутри ограничена — куски не бьются о корпус, не проваливаются сквозь него и не пропадают.
        /// Выше кромки не держит — вынуть/выкинуть можно.
        /// </summary>
        private void FixedUpdate()
        {
            if (!InstanceFinder.IsServerStarted) return;
            foreach (Cookware cw in Cookware.All)
            {
                if (cw == null || !cw.IsServerInitialized) continue;
                Collider iv = cw.InsideVolume;
                if (iv == null) continue;
                if (cw.GetComponent<CookwareStomp>() != null) continue;              // v64: рюмка — у неё настоящие стенки, а приём начинается выше дна: не подбрасывать ягоды
                Bounds ib = iv.bounds;
                float R = Mathf.Min(ib.extents.x, ib.extents.z);
                if (R < 0.05f) continue;
                _containTmp.Clear();
                foreach (FoodPiece p in cw.Loose) if (p != null) _containTmp.Add(p);
                foreach (FoodPiece p in _containTmp)
                {
                    if (p.IsConsumed || p.IsHeld) continue;
                    Rigidbody rb = p.GetComponent<Rigidbody>();
                    if (rb == null || rb.isKinematic) continue;
                    Vector3 pos = rb.position;
                    if (pos.y > ib.max.y) continue;                                        // над кромкой — уже вынимают
                    if (!_pieceR.TryGetValue(p, out float pr))
                    {
                        Bounds pb = new Bounds(pos, Vector3.zero); bool any = false;
                        foreach (Collider c in p.GetComponentsInChildren<Collider>())
                        {
                            if (c.isTrigger) continue;
                            if (!any) { pb = c.bounds; any = true; } else pb.Encapsulate(c.bounds);
                        }
                        pr = any ? Mathf.Max(pb.extents.x, pb.extents.z) : 0.1f;
                        _pieceR[p] = pr;
                    }
                    Vector3 v = rb.linearVelocity;
                    bool fix = false;
                    Vector2 d = new Vector2(pos.x - ib.center.x, pos.z - ib.center.z);
                    float maxR = Mathf.Max(0.02f, R - pr * 0.9f);
                    if (d.magnitude > maxR)
                    {
                        Vector2 n = d.normalized;
                        pos.x = ib.center.x + n.x * maxR; pos.z = ib.center.z + n.y * maxR;
                        float outV = v.x * n.x + v.z * n.y;
                        if (outV > 0f) { v.x -= n.x * outV; v.z -= n.y * outV; }
                        fix = true;
                    }
                    float floor = ib.min.y + pr * 0.5f;
                    if (pos.y < floor - 0.02f) { pos.y = floor; if (v.y < 0f) v.y = 0f; fix = true; }
                    if (v.sqrMagnitude > 4f) { v = v.normalized * 2f; fix = true; }              // не бьются и не разлетаются
                    if (!fix) continue;
                    rb.position = pos;
                    rb.linearVelocity = v;
                    rb.angularVelocity *= 0.8f;
                }
            }
            if (_pieceR.Count > 512) _pieceR.Clear();
        }
        private readonly HashSet<FoodPiece> _drained = new HashSet<FoodPiece>();
        private ProductDef _patty;
        private ProductDef _crumb;
        private readonly List<FoodPiece> _pieces = new List<FoodPiece>();
        private MaterialPropertyBlock _mpb;
        private static readonly Color CrumbColor = new Color(0.97f, 0.93f, 0.82f);
        private static readonly Color WetCrumbColor = new Color(0.86f, 0.79f, 0.64f);

        // ── v30: мякиш впитывает молоко ──
        /// <summary>Молока на порцию мякиша, чтобы размок (мякиш 2 : молоко 1).</summary>
        public const float MilkPerCrumb = 0.5f;
        /// <summary>Порций молока в секунду впитывает один батон.</summary>
        public const float SoakRate = 0.8f;
        /// <summary>Батон набухает до ×(1+Swell).</summary>
        public const float Swell = 0.15f;
        private readonly Dictionary<FoodPiece, float> _soaked = new Dictionary<FoodPiece, float>();
        private readonly Dictionary<FoodPiece, float> _soakAcc = new Dictionary<FoodPiece, float>();
        private readonly Dictionary<FoodPiece, Vector3> _baseScale = new Dictionary<FoodPiece, Vector3>();
        private readonly Dictionary<Cookware, float> _hintAt = new Dictionary<Cookware, float>();
        private readonly List<FoodPiece> _soakTmp = new List<FoodPiece>();
        private readonly Dictionary<FoodPiece, float> _melt = new Dictionary<FoodPiece, float>();
        private ProductDef _milk;
        private float _soakAt;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (_inst != null) return;
            var go = new GameObject("CutletsDirector (auto)") { hideFlags = HideFlags.DontSave };
            DontDestroyOnLoad(go);
            _inst = go.AddComponent<CutletsDirector>();
        }

        private static bool IsBread(ProductDef d)
        {
            if (d == null || string.IsNullOrEmpty(d.Title)) return false;
            string t = d.Title.Trim().ToLowerInvariant();
            return t == "буханка" || t == "багет" || t == "хлеб" || t == "батон";
        }

        private ProductDef Crumb()
        {
            if (_crumb != null) return _crumb;
            FoodDatabase db = FoodDatabase.Instance;
            if (db == null) return null;
            for (int id = 1; id < 4096; id++)
            {
                ProductDef p = db.Get((ushort)id);
                if (p != null && p.Title == CookRecipeBook.Cutlets.Crumb) { _crumb = p; return p; }
            }
            return null;
        }

        private void Update()
        {
            if (Time.time >= _scanAt)
            {
                _scanAt = Time.time + 0.5f;
                _pieces.Clear();
                _pieces.AddRange(Object.FindObjectsByType<FoodPiece>(FindObjectsSortMode.None));
                bool server = InstanceFinder.IsServerStarted;
                ProductDef crumb = Crumb();
                foreach (FoodPiece p in _pieces)
                {
                    if (p == null || p.IsConsumed) continue;
                    ProductDef d = p.Def;
                    if (server && crumb != null && IsBread(d) && p.State == FoodState.Peeled)
                    {
                        // v30: мякиша в батоне — несколько порций (буханка 4, багет 3), а не одна: на корыто фарша хватает разумного числа батонов
                        // v30: единая мерка — мякиша по объёму батона (без корки ~60%): буханка ≈ 9, багет ≈ 6
                        string bt = d.Title != null ? d.Title.ToLowerInvariant() : "";
                        int byTitle = bt.Contains("багет") || bt.Contains("батон") ? 6 : 8;                 // v33: не меньше — модель могла оказаться мельче
                        int crumbPortions = byTitle == 6 ? FoodMeasure.BaguetteCrumb : FoodMeasure.LoafCrumb;        // v33e: ровно, без «по размеру модели»
                        Debug.Log($"[Котлеты] «{d.Title}» без корки → мякиш {crumbPortions} порц. ({crumbPortions / 2} мастерка)", p);
                        p.ServerSetCount(crumbPortions);
                        p.ServerSetProductState(crumb, FoodState.Peeled);
                        Debug.Log($"[Котлеты] «{p.name}»: корку сняли — «Мякиш». Целиком в ведро с молоком", p);
                    }
                    if (d != null && d.Title == CookRecipeBook.Cutlets.Crumb) Tint(p);
                    // v50: картошка при варке не переваривается — «Переготовлено» сразу обратно «Варёное»
                    if (server && p.State == FoodState.Overcooked && d != null && d.Title != null && d.Title.ToLowerInvariant().StartsWith("картоф"))
                        p.ServerSetProductState(null, FoodState.Boiled);
                    // v46: целая картофелина — ровно 6 порций (как луковица 4, буханка 8): пюре считается по штукам
                    if (server && p.Count != FoodMeasure.PotatoPortions && !p.IsHeld && FoodMeasure.IsWholePotato(p))
                        p.ServerSetCount(FoodMeasure.PotatoPortions);
                }
            }
            if (InstanceFinder.IsServerStarted && Time.time >= _heapAt) { _heapAt = Time.time + 0.3f; ServerHeapsToPatties(); }
            if (InstanceFinder.IsServerStarted && Time.time >= _drainAt) { _drainAt = Time.time + 0.5f; ServerDrainBoiledPotatoes(); ServerNoOvercookPotato(); }
            if (InstanceFinder.IsServerStarted && Time.time >= _soakAt) { _soakAt = Time.time + 0.2f; ServerSoak(0.2f); }
            if (InstanceFinder.IsServerStarted && Time.time >= _restAt)
            {
                float dt = 0.2f;
                _restAt = Time.time + dt;
                foreach (Cookware cw in Cookware.All)
                {
                    if (cw == null || !cw.IsServerInitialized) continue;
                    if (!CookRecipeBook.Wants(cw, CookStepKind.Rest)) continue;
                    CookwareJournal j = CookwareJournal.Peek(cw);
                    bool running = j != null && j.Recipe != null;
                    if (running && cw.GetComponent<CookwareHeat>() != null) continue;      // идёт — ведёт нагрев
                    CookRecipeBook.ServerProcess(cw, CookStepKind.Rest, dt);
                }
            }
        }

        private ProductDef Milk()
        {
            if (_milk != null) return _milk;
            FoodDatabase db = FoodDatabase.Instance;
            if (db == null) return null;
            for (int id = 1; id < 4096; id++)
            {
                ProductDef p = db.Get((ushort)id);
                if (p != null && p.Title != null && p.Title.Trim().ToLowerInvariant() == "молоко") { _milk = p; return p; }
            }
            return null;
        }

        /// <summary>
        /// v30: МЯКИШ В МОЛОКЕ. Батон мякиша лежит в таре целым и пьёт молоко из неё (по чуть-чуть),
        /// набухает (растёт, темнеет). Напился (молока на порцию мякиша — 0.5) — расползается кучкой
        /// «Мякиш · набухший» в содержимом. Молока мало — батоны недомокли (видно: не расползлись).
        /// Перелил — когда весь хлеб расползся, остаток молока стоит лужей: чуть-чуть набухший мякиш
        /// ещё допьёт, а много — «перелито», рецепт хлебной массы не пойдёт, пока не сольёшь.
        /// </summary>
        private void ServerSoak(float dt)
        {
            ProductDef crumb = Crumb(), milk = Milk();
            if (crumb == null || milk == null) return;
            foreach (Cookware cw in Cookware.All)
            {
                if (cw == null || !cw.IsServerInitialized) continue;
                int milkHave = cw.CountOf(milk.Id);
                int whole = 0;
                _soakTmp.Clear();
                foreach (FoodPiece p in cw.Loose)
                    if (p != null && !p.IsConsumed && !p.IsHeld && CookwareKeepWhole.IsWholeCrumb(p)) _soakTmp.Add(p);
                foreach (FoodPiece p in _soakTmp)
                {
                    whole++;
                    if (!_baseScale.ContainsKey(p)) _baseScale[p] = p.transform.localScale;
                    if (milkHave <= 0) continue;
                    _soakAcc.TryGetValue(p, out float acc);
                    _soaked.TryGetValue(p, out float got);
                    acc += dt * SoakRate;
                    while (acc >= 1f && milkHave > 0)
                    {
                        if (cw.ServerTake(milk.Id, 1) <= 0) { milkHave = 0; break; }
                        acc -= 1f; got += 1f; milkHave--;
                    }
                    _soakAcc[p] = acc; _soaked[p] = got;
                    float need = Mathf.Max(1f, p.Count * MilkPerCrumb);
                    float k = Mathf.Clamp01(got / need);
                    p.transform.localScale = _baseScale[p] * (1f + Swell * k);          // набухает (NetworkTransform раздаст)
                    if (k < 1f) continue;
                    // напился — расползается кашей: уходит в содержимое тары набухшим мякишем
                    int n = p.Count; byte cook = p.Cook;
                    _soaked.Remove(p); _soakAcc.Remove(p); _baseScale.Remove(p);
                    if (!p.ServerTryConsume()) continue;
                    cw.ServerAddContent(crumb.Id, FoodState.PileSwollen, n, cook, false);
                    p.NetworkObject.Despawn();
                    whole--;
                    Debug.Log($"[Котлеты] мякиш размок и расползся кашей в «{cw.Def?.Title}» (+{n} порц.)", cw);
                }

                // все батоны напитались — остатки молока: чуть-чуть допьёт, много — перелито
                if (whole > 0 || milkHave <= 0) continue;
                int swollen = cw.CountOf(crumb.Id);
                foreach (FoodPiece p in cw.Loose) if (p != null && !p.IsConsumed && p.Def == crumb) swollen += p.Count;
                if (swollen <= 0) continue;
                int allowance = Mathf.Max(1, Mathf.RoundToInt(swollen * MilkPerCrumb * 0.25f));
                if (milkHave <= allowance)
                {
                    cw.ServerTake(milk.Id, milkHave);
                    Debug.Log($"[Котлеты] «{cw.Def?.Title}»: набухший мякиш допил остатки молока ({milkHave} порц.) — масса чуть мокрее, но годится", cw);
                }
                else if (!_hintAt.TryGetValue(cw, out float at) || Time.time >= at)
                {
                    _hintAt[cw] = Time.time + 6f;
                    Debug.Log($"[Котлеты] «{cw.Def?.Title}»: ПЕРЕЛИТО — лишнего молока {milkHave - allowance} порц. Слей (наклони тару) или докинь мякиша", cw);
                }
            }
        }

        /// <summary>v50: картофель в таре (содержимым) «Переготовлено» → «Варёное»: при варке картошка не портится.</summary>
        private void ServerNoOvercookPotato()
        {
            FoodDatabase db = FoodDatabase.Instance;
            if (db == null) return;
            foreach (Cookware cw in Cookware.All)
            {
                if (cw == null || !cw.IsServerInitialized) continue;
                for (int i = 0; i < cw.ViewCount; i++)
                {
                    BagView v = cw.GetView(i);
                    if (v.Count <= 0 || v.State != FoodState.Overcooked) continue;
                    ProductDef d = db.Get(v.Product);
                    if (d == null || d.Title == null || !d.Title.ToLowerInvariant().StartsWith("картоф")) continue;
                    cw.ServerRestate(v.Product, FoodState.Overcooked, FoodState.Boiled);
                    break;                                                         // виды пересоберутся — до следующего раза
                }
            }
        }

        /// <summary>
        /// v45: ПОКА БЕЗ СЛИВА. Картошка сварилась (все картофелины в кастрюле — «Сварено»/«Переварено») — вода из кастрюли
        /// исчезает сама (выкипела / слили), картошка остаётся. Только «Вода»: бульон, молоко и прочее не трогаем.
        /// </summary>
        private void ServerDrainBoiledPotatoes()
        {
            FoodDatabase db = FoodDatabase.Instance;
            if (db == null) return;
            if (_water == null)
            {
                for (int id = 1; id < 4096 && _water == null; id++) { ProductDef d = db.Get((ushort)id); if (d != null && d.Title != null && d.Title.Trim().ToLowerInvariant() == "вода") _water = d; }
                if (_water == null) return;
            }
            foreach (Cookware cw in Cookware.All)
            {
                if (cw == null || !cw.IsServerInitialized) continue;
                int water = cw.CountOf(_water.Id);
                if (water <= 0) continue;
                int potatoes = 0, fresh = 0; bool allDone = true;
                foreach (FoodPiece p in cw.Loose)
                {
                    if (p == null || p.IsConsumed || p.IsHeld) continue;
                    ProductDef d = p.Def;
                    if (d == null || d.Title == null || !d.Title.ToLowerInvariant().StartsWith("картоф")) continue;
                    potatoes++;
                    if (p.State != FoodState.Boiled && p.State != FoodState.Overcooked && p.State != FoodState.Burnt) { allDone = false; break; }
                    if (!_drained.Contains(p)) fresh++;
                }
                // v49b: сливаем ОДИН раз — когда доварилась новая картошка. Уже варёная в кастрюле не мешает налить воду заново.
                if (potatoes == 0 || !allDone || fresh == 0) continue;
                foreach (FoodPiece p in cw.Loose) if (p != null) _drained.Add(p);
                _drained.RemoveWhere(x => x == null);
                int took = cw.ServerTake(_water.Id, water);
                if (took > 0) Debug.Log($"[Пюре] «{(cw.Def != null ? cw.Def.Title : cw.name)}»: картошка сварилась ({potatoes} шт.) — воду слили ({took} порц.). Картошку — в тару под пюре", cw);
            }
        }

        /// <summary>Кучка отбитого фарша (легла на стол/пол) → комок-котлета. Рядом уже есть комок, который ещё не формуют, — досыпать в него.</summary>
        private void ServerHeapsToPatties()
        {
            FoodDatabase db = FoodDatabase.Instance;
            if (db == null) return;
            FoodHeap[] heaps = Object.FindObjectsByType<FoodHeap>(FindObjectsSortMode.None);
            if (heaps.Length == 0) return;
            CutletSettings st = CutletSettings.Instance;
            foreach (FoodHeap h in heaps)
            {
                if (h == null || !h.IsSettled || h.Count <= 0 || !h.IsServerInitialized) continue;
                ProductDef d = h.Def;
                bool badHeap = d != null && d.Title == CookRecipeBook.Cutlets.BadPounded;   // v36: и плохой отбитый
                if (d == null || (d.Title != CookRecipeBook.Cutlets.Pounded && !badHeap)) continue;
                // досыпать в комок рядом
                CutletPatty near = null; float bd = 1.2f;
                foreach (CutletPatty p in Object.FindObjectsByType<CutletPatty>(FindObjectsSortMode.None))
                {
                    if (p == null || p.Shape01 > 0.15f) continue;
                    float dd = Vector3.Distance(p.transform.position, h.transform.position);
                    if (dd < bd) { bd = dd; near = p; }
                }
                if (near != null)
                {
                    int got = near.ServerReceiveScoop(h.ProductId, h.State, h.Count, h.transform.position, Vector3.up, out string why);
                    if (got > 0) h.ServerTake(got);
                    continue;
                }
                if (st == null || st.PattyPrefab == null)
                {
                    if (Time.time >= _warnAt) { _warnAt = Time.time + 8f; Debug.LogWarning("[Котлеты] кучка отбитого фарша не стала комком: нет CutletSettings с префабом котлеты — меню Котлеты → 4, сохранить префаб, Котлеты → 5", h); }
                    continue;
                }
                if (h.Count < st.MinHeapPortions) continue;
                ProductDef patty = Patty(db);
                int n = Mathf.Min(h.Count, st.MaxPortions);
                GameObject go = Object.Instantiate(st.PattyPrefab, h.transform.position + Vector3.up * 0.02f, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
                FoodPiece fp = go.GetComponent<FoodPiece>();
                if (fp == null) { Debug.LogError("[Котлеты] на префабе котлеты нет FoodPiece", st.PattyPrefab); Object.Destroy(go); return; }
                fp.ServerPreset(patty, FoodState.Raw, h.Clean, 0, 100);
                InstanceFinder.ServerManager.Spawn(go);
                fp.ServerSetCount(n);
                h.ServerTake(n);
                if (badHeap) { CutletPatty cp = go.GetComponent<CutletPatty>(); if (cp != null) cp.ServerMarkBad(); }
                Debug.Log($"[Котлеты] кучка отбитого фарша → комок ({n} порц.). Ещё мастерок на комок — больше; мастерком ЛКМ зажать и водить по кругу — формовать", go);
            }
        }

        private ProductDef Patty(FoodDatabase db)
        {
            if (_patty != null) return _patty;
            for (int id = 1; id < 4096; id++)
            {
                ProductDef p = db.Get((ushort)id);
                if (p != null && p.Title == CookRecipeBook.Cutlets.Patty) { _patty = p; return p; }
            }
            return null;
        }

        /// <summary>Батон без корки: светлый (подкраска всех мешей куска).</summary>
        private readonly Dictionary<FoodPiece, Vector3> _tintBase = new Dictionary<FoodPiece, Vector3>();

        private void Tint(FoodPiece p)
        {
            // v30: набух в молоке (стал больше) — темнее, мокрый
            if (!_tintBase.TryGetValue(p, out Vector3 b0)) { b0 = p.transform.localScale; _tintBase[p] = b0; }
            float wet = p.State == FoodState.PileSwollen ? 1f : b0.x > 1e-4f ? Mathf.Clamp01((p.transform.localScale.x / b0.x - 1f) / Swell) : 0f;
            if (wet > .001f && !FoodStateInfo.IsSpoiled(p.State) && p.State != FoodState.Frozen)
            {
                if (!p.TryGetComponent(out CutletSoakLook look)) look = p.gameObject.AddComponent<CutletSoakLook>();
                look.SetWet(p,wet);
            }
            Color col = Color.Lerp(CrumbColor, WetCrumbColor, wet);
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            foreach (Renderer r in p.GetComponentsInChildren<Renderer>())
            {
                if (r == null || r is ParticleSystemRenderer) continue;
                r.GetPropertyBlock(_mpb);
                _mpb.SetColor("_BaseColor", col);
                _mpb.SetColor("_Color", col);
                r.SetPropertyBlock(_mpb);
            }
        }
    }
}
