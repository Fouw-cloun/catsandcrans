using System.Collections.Generic;
using System.Text;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// v68. КОТ-ЕДОК. Стоит, дышит, машет хвостом, поводит ушами и смотрит на ближайшего повара.
    /// ДАТЬ ЕДУ: поставь/брось тарелку с едой ему в лапы (перед котом, ~1 м) — кот берёт её, ест (~7 с),
    /// потом ОЦЕНИВАЕТ: звёзды за готовку + соль/перец, говорит, что думает, и ставит пустую тарелку перед собой.
    ///
    /// ОЦЕНКА (0–5 ★):
    ///   • тарелка котлет (CutletPlate) — звёзды тарелки (жарка, панировка, прожарка внутри, пюре);
    ///   • иначе по содержимому: готовое блюдо по рецепту — 5, ошибка повара (варёный/кислый морс, пюре с комочками…) — 2–3,
    ///     сырое — 1, «Бурда» — 0 (среднее по порциям);
    ///   • специи: пересол −1 (море −2) — «дайте воды!»; пресно −1; переперчено −1 (огонь −2) — живот урчит.
    /// Общий счёт смены (все коты) — в углу экрана. Анимация процедурная (у модели нет своих клипов): кости DEF-* .
    /// Вешается меню CatCooks → Коты-едоки → 1 (выдели модель кота).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CatEater : NetworkBehaviour
    {
        public enum Phase : byte { Idle = 0, Eating = 1, React = 2 }
        public enum Mood : byte { Neutral = 0, Happy = 1, Meh = 2, Disgust = 3, Thirsty = 4, Belly = 5 }

        [Header("Модель")]
        [Tooltip("Модель смотрит назад (−Z) — включи, если кот ест спиной")]
        [SerializeField] private bool _facesBack = false;
        [Tooltip("Рост кота (0 — по модели)")]
        [SerializeField] private float _height = 0f;

        [Header("Еда")]
        [SerializeField] private float _eatSeconds = 7f;
        [SerializeField] private float _reactSeconds = 4.5f;
        [Tooltip("Насколько далеко перед котом засчитывать поставленную тарелку (доля роста)")]
        [SerializeField] private float _giveRadiusK = 0.6f;
        [SerializeField] private bool _hud = true;
        [SerializeField] private bool _log = true;

        // ── сеть
        private readonly SyncVar<byte> _phase = new SyncVar<byte>();
        private readonly SyncVar<byte> _mood = new SyncVar<byte>();
        private readonly SyncVar<string> _say = new SyncVar<string>("");
        private readonly SyncVar<float> _phaseAt = new SyncVar<float>();

        // ── кости
        private Transform _head, _neck, _chest, _spine, _earL, _earR, _armL, _armR, _foreL, _foreR;
        private readonly List<Transform> _tail = new List<Transform>();
        private readonly Dictionary<Transform, Quaternion> _rest = new Dictionary<Transform, Quaternion>();
        private Transform _modelRoot;
        private float _localAt;                                                  // когда сменилась фаза — по своим часам (у клиентов Time.time свой)
        private Vector3 _modelRootRest;
        private float _h = 1f;

        // ── сервер
        private Cookware _plate;
        private Rigidbody _plateRb;
        private bool _plateWasKinematic;
        private readonly List<FoodPiece> _bits = new List<FoodPiece>();
        private readonly List<Vector3> _bitOffsets = new List<Vector3>();
        private int _startPortions;
        private Cookware _lastPlate;
        private float _scanAt, _earFlickAt, _earFlickT = -10f;
        private int _earSide;

        // ── счёт смены (у всех, по Rpc)
        public static int Served { get; private set; }
        public static int StarsSum { get; private set; }
        private static int _hudFrame = -1;
        private static GUIStyle _bubble, _corner;

        private Vector3 Fwd => _facesBack ? -transform.forward : transform.forward;
        private Vector3 Right => _facesBack ? -transform.right : transform.right;
        public Phase State => _net ? (Phase)_phase.Value : Phase.Idle;

        // ───────────────────────── ПОДГОТОВКА ─────────────────────────

        private void Awake()
        {
            _phase.OnChange += (prev, next, asServer) => _localAt = Time.time;
            _head = Bone("DEF-spine.006"); _neck = Bone("DEF-spine.004"); _chest = Bone("DEF-spine.003"); _spine = Bone("DEF-spine.001");
            _earL = Bone("DEF-ear.L"); _earR = Bone("DEF-ear.R");
            _armL = Bone("DEF-upper_arm.L"); _armR = Bone("DEF-upper_arm.R");
            _foreL = Bone("DEF-forearm.L"); _foreR = Bone("DEF-forearm.R");
            foreach (string n in new[] { "DEF-tail", "DEF-tail.001", "DEF-tail.002", "DEF-tail.003", "DEF-tail.004", "DEF-tail.005" })
            { Transform t = Bone(n); if (t != null) _tail.Add(t); }
            foreach (Transform t in new[] { _head, _neck, _chest, _spine, _earL, _earR, _armL, _armR, _foreL, _foreR })
                if (t != null && !_rest.ContainsKey(t)) _rest[t] = t.localRotation;
            foreach (Transform t in _tail) if (!_rest.ContainsKey(t)) _rest[t] = t.localRotation;
            Transform rig = Bone("gamerig");
            _modelRoot = rig != null ? rig : null;
            if (_modelRoot != null) _modelRootRest = _modelRoot.localPosition;
            Bounds b = ModelBounds();
            _h = _height > 0f ? _height : Mathf.Max(0.3f, b.size.y);
            Animator an = GetComponentInChildren<Animator>();
            if (an != null && an.runtimeAnimatorController == null) an.enabled = false;   // нет клипов — не мешать костям
            if (_log && _head == null) Debug.LogWarning($"[Кот-едок] «{name}»: не нашёл кость головы DEF-spine.006 — анимация частичная", this);
        }

        private Transform Bone(string n)
        {
            foreach (Transform t in GetComponentsInChildren<Transform>(true)) if (t.name == n) return t;
            return null;
        }

        private Bounds ModelBounds()
        {
            Bounds b = new Bounds(transform.position, Vector3.zero);
            bool any = false;
            foreach (Renderer r in GetComponentsInChildren<Renderer>())
            {
                if (r is ParticleSystemRenderer) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            return b;
        }

        private Vector3 HoldPoint => transform.position + Vector3.up * (_h * 0.42f) + Fwd * (_h * 0.28f);
        private Vector3 GivePoint => transform.position + Fwd * (_h * 0.35f);
        private Vector3 PutDownPoint => transform.position + Fwd * (_h * 0.55f) + Vector3.up * 0.15f;

        // ───────────────────────── СЕРВЕР: ВЗЯТЬ ТАРЕЛКУ ─────────────────────────

        private bool _net;
        public override void OnStartNetwork() { base.OnStartNetwork(); _net = true; }
        public override void OnStopNetwork() { base.OnStopNetwork(); _net = false; }
        private bool Server => _net && IsServerInitialized;

        private void Update()
        {
            if (!Server) return;
            float now = Time.time;
            switch (State)
            {
                case Phase.Idle:
                    if (now >= _scanAt) { _scanAt = now + 0.25f; TryTakePlate(); }
                    break;
                case Phase.Eating:
                    ServerEat();
                    break;
                case Phase.React:
                    if (now - _phaseAt.Value >= _reactSeconds) { _phase.Value = (byte)Phase.Idle; _mood.Value = 0; _say.Value = ""; }
                    break;
            }
        }

        private void LateUpdate()
        {
            if (Server && State == Phase.Eating) CarryPlate();
            Animate();
        }

        private static bool IsServingWare(Cookware c)
        {
            if (c == null || c.Def == null) return false;
            if (c.GetComponent<CookwareStomp>() != null) return false;
            if (c.GetComponent<CutletPlate>() != null) return true;
            string t = (c.Def.Title ?? "").ToLowerInvariant();
            return (t.Contains("тарел") || t.Contains("миск") || t.Contains("кружк") || t.Contains("стакан") || t.Contains("пиал")) && c.Def.Capacity <= 40;
        }

        private static bool IsHeldByPlayer(Cookware c)
        {
            InteractableItem it = c.GetComponent<InteractableItem>();
            if (it == null) return false;
            foreach (PlayerHand h in Object.FindObjectsByType<PlayerHand>(FindObjectsSortMode.None))
                if (h != null && h.HeldItem == it) return true;
            return false;
        }

        private void TryTakePlate()
        {
            Vector3 g = GivePoint;
            float rad = Mathf.Max(0.6f, _h * _giveRadiusK);
            foreach (Cookware c in Cookware.All)
            {
                if (!IsServingWare(c)) continue;
                Vector3 d = c.transform.position - g;
                if (new Vector2(d.x, d.z).magnitude > rad || d.y > _h || d.y < -0.6f) continue;
                if (c == _lastPlate && c.TotalCount <= 0) continue;               // свою пустую не берёт
                List<FoodPiece> bits = PattiesOn(c);
                if (c.TotalCount <= 0 && bits.Count == 0) continue;
                if (IsHeldByPlayer(c)) continue;
                Take(c, bits);
                return;
            }
        }

        private static List<FoodPiece> PattiesOn(Cookware c)
        {
            var list = new List<FoodPiece>();
            Bounds pb = WareBounds(c);
            float rad = Mathf.Max(pb.extents.x, pb.extents.z) * 1.05f;
            foreach (CutletPatty p in Object.FindObjectsByType<CutletPatty>(FindObjectsSortMode.None))
            {
                FoodPiece fp = p != null ? p.GetComponent<FoodPiece>() : null;
                if (fp == null || fp.IsHeld || fp.IsConsumed) continue;
                Vector3 d = p.transform.position - pb.center;
                if (new Vector2(d.x, d.z).magnitude > rad || p.transform.position.y < pb.min.y - 0.1f || p.transform.position.y > pb.max.y + 0.6f) continue;
                list.Add(fp);
            }
            return list;
        }

        private static Bounds WareBounds(Cookware c)
        {
            Bounds b = new Bounds(c.transform.position, Vector3.zero);
            bool any = false;
            foreach (Renderer r in c.GetComponentsInChildren<Renderer>())
            {
                if (r == null || r is ParticleSystemRenderer || r is LineRenderer || (r.gameObject.hideFlags & HideFlags.DontSave) != 0) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            return b;
        }

        private string _verdictText;
        private int _verdictStars;
        private Mood _verdictMood;

        private void Take(Cookware c, List<FoodPiece> bits)
        {
            // оценить СРАЗУ (что дали — то и оцениваем)
            Judge(c, bits, out _verdictStars, out _verdictMood, out _verdictText);
            _plate = c;
            _plateRb = c.GetComponent<Rigidbody>();
            if (c.NetworkObject != null) c.NetworkObject.RemoveOwnership();
            if (_plateRb != null) { _plateWasKinematic = _plateRb.isKinematic; _plateRb.isKinematic = true; _plateRb.linearVelocity = Vector3.zero; }
            _bits.Clear(); _bitOffsets.Clear();
            foreach (FoodPiece fp in bits)
            {
                Rigidbody rb = fp.GetComponent<Rigidbody>();
                if (rb != null) rb.isKinematic = true;
                if (fp.NetworkObject != null) fp.NetworkObject.RemoveOwnership();
                _bits.Add(fp);
                _bitOffsets.Add(c.transform.InverseTransformPoint(fp.transform.position));
            }
            _startPortions = c.TotalCount;
            _phase.Value = (byte)Phase.Eating;
            _phaseAt.Value = Time.time;
            _say.Value = "Ням-ням…";
            if (_log) Debug.Log($"[Кот-едок] «{name}» взял «{c.Def?.Title ?? c.name}» ({_startPortions} порц.{(bits.Count > 0 ? $", котлет {bits.Count}" : "")}) — ест", this);
        }

        private void CarryPlate()
        {
            if (_plate == null) return;
            Vector3 hp = HoldPoint;
            Bounds pb = WareBounds(_plate);
            Vector3 lift = new Vector3(0f, _plate.transform.position.y - pb.min.y, 0f);
            _plate.transform.SetPositionAndRotation(hp + lift, Quaternion.LookRotation(Fwd, Vector3.up));
            if (_plateRb != null) { _plateRb.position = _plate.transform.position; _plateRb.rotation = _plate.transform.rotation; }
            for (int i = 0; i < _bits.Count; i++)
                if (_bits[i] != null && !_bits[i].IsConsumed) _bits[i].transform.position = _plate.transform.TransformPoint(_bitOffsets[i]);
        }

        private void ServerEat()
        {
            if (_plate == null || IsHeldByPlayer(_plate)) { Abort("отобрали!"); return; }
            float k = Mathf.Clamp01((Time.time - _phaseAt.Value) / Mathf.Max(0.5f, _eatSeconds));
            // съедаем порции по ходу
            int left = Mathf.CeilToInt(_startPortions * (1f - k));
            int guard = 64;
            while (_plate.TotalCount > left && _plate.ViewCount > 0 && guard-- > 0)
            {
                BagView v = _plate.GetView(0);
                if (v.Count <= 0) break;
                _plate.ServerTake(v.Product, Mathf.Min(v.Count, _plate.TotalCount - left));
            }
            if (k < 1f) return;
            // доели
            while (_plate.ViewCount > 0 && guard-- > 0) { BagView v = _plate.GetView(0); if (v.Count <= 0) break; _plate.ServerTake(v.Product, v.Count); }
            foreach (FoodPiece fp in _bits)
                if (fp != null && !fp.IsConsumed && fp.ServerTryConsume() && fp.NetworkObject != null && fp.NetworkObject.IsSpawned) fp.NetworkObject.Despawn();
            _bits.Clear(); _bitOffsets.Clear();
            PutPlateDown();
            _phase.Value = (byte)Phase.React;
            _phaseAt.Value = Time.time;
            _mood.Value = (byte)_verdictMood;
            _say.Value = new string('★', _verdictStars) + new string('☆', 5 - _verdictStars) + "  " + _verdictText;
            RpcServed((byte)_verdictStars);
            if (_log) Debug.Log($"[Кот-едок] «{name}»: {_verdictStars}★ — {_verdictText}", this);
        }

        private void Abort(string why)
        {
            _bits.Clear(); _bitOffsets.Clear();
            if (_plate != null && _plateRb != null) _plateRb.isKinematic = _plateWasKinematic;
            _plate = null;
            _phase.Value = (byte)Phase.React; _phaseAt.Value = Time.time;
            _mood.Value = (byte)Mood.Disgust; _say.Value = "Эй! " + why;
        }

        private void PutPlateDown()
        {
            if (_plate == null) return;
            _plate.transform.position = PutDownPoint;
            if (_plateRb != null) { _plateRb.position = PutDownPoint; _plateRb.isKinematic = _plateWasKinematic; _plateRb.linearVelocity = Vector3.zero; }
            _lastPlate = _plate;
            _plate = null;
        }

        [ObserversRpc(RunLocally = false)]
        private void RpcServed(byte stars)
        {
            Served++;
            StarsSum += stars;
        }

        // ───────────────────────── ОЦЕНКА ─────────────────────────

        private static Dictionary<ProductDef, int> _quality;

        /// <summary>Качество продукта по книге рецептов: 5 — готовое блюдо, 3 — полуфабрикат/с огрехом, 2 — ошибка повара, 0 — бурда.</summary>
        private static int Quality(ProductDef d, FoodState st)
        {
            if (d == null) return 3;
            string t = (d.Title ?? "").Trim();
            if (t == CookRecipeBook.Slop) return 0;
            if (_quality == null)
            {
                _quality = new Dictionary<ProductDef, int>();
                foreach (CookRecipeDef r in CookRecipeBook.Recipes)
                {
                    if (r == null) continue;
                    if (r.Result != null)
                    {
                        int q = r.IsMistake ? 2 : 5;
                        if (!_quality.TryGetValue(r.Result, out int was) || q > was) _quality[r.Result] = q;
                    }
                    foreach (CookRecipeDef.Step s in r.Steps)
                        if (s.Intermediate != null && !_quality.ContainsKey(s.Intermediate)) _quality[s.Intermediate] = 3;
                }
            }
            if (_quality.TryGetValue(d, out int qq)) return qq;
            if (st == FoodState.Raw || st == FoodState.Dirty) return 1;
            return 3;
        }

        private static void Judge(Cookware c, List<FoodPiece> bits, out int stars, out Mood mood, out string text)
        {
            var sb = new StringBuilder();
            float cook;
            float salt = 1f, pepper = 1f;
            bool haveTaste = false;
            CutletPlate cp = c.GetComponent<CutletPlate>();
            if (bits.Count > 0 && cp != null)
            {
                cook = cp.Stars;
                CutletPatty best = null;
                foreach (FoodPiece fp in bits) { CutletPatty p = fp.GetComponent<CutletPatty>(); if (p != null && (best == null || p.FriedBoth)) best = p; }
                if (best != null)
                {
                    if (!best.FriedBoth) sb.Append("котлета сырая");
                    else if (best.Burnt) sb.Append("горелая котлета");
                    else if (!best.CoreDone) sb.Append("внутри сыровато");
                    else if (best.CoreC >= CutletPatty.CoreDryC) sb.Append("пересушено");
                    else if (best.InGoldBoth && best.Breaded) sb.Append("хрустящая, сочная");
                    else sb.Append("котлета ничего");
                    if (best.FromBadMince) { cook -= 1f; sb.Append(", фарш так себе"); }
                    salt = best.ServerSalt; pepper = best.ServerPepper; haveTaste = true;
                }
            }
            else
            {
                float sum = 0f; int n = 0;
                FoodDatabase db = FoodDatabase.Instance;
                ProductDef main = null; int mainN = 0;
                for (int i = 0; i < c.ViewCount; i++)
                {
                    BagView v = c.GetView(i);
                    if (v.Count <= 0 || db == null) continue;
                    ProductDef d = db.Get(v.Product);
                    sum += Quality(d, v.State) * v.Count; n += v.Count;
                    if (v.Count > mainN) { mainN = v.Count; main = d; }
                }
                foreach (FoodPiece fp in bits) { sum += fp.GetComponent<CutletPatty>() != null && fp.GetComponent<CutletPatty>().FriedBoth ? 3 : 1; n++; }
                cook = n > 0 ? sum / n : 0f;
                if (main != null)
                {
                    sb.Append(main.Title);
                    if (CookwareTaste.TryGet(c, main.Id, out float s, out float p)) { salt = s; pepper = p; haveTaste = true; }
                }
            }

            int st = Mathf.Clamp(Mathf.RoundToInt(cook), 0, 5);
            string verdict = st >= 5 ? "Шедевр!" : st == 4 ? "Очень вкусно!" : st == 3 ? "Неплохо." : st == 2 ? "Так себе…" : st == 1 ? "Фу, невкусно." : "БУРДА! Тьфу!";
            mood = st >= 4 ? Mood.Happy : st >= 2 ? Mood.Meh : Mood.Disgust;
            string spice = "";
            if (haveTaste && st > 0)
            {
                if (salt >= CookwareTaste.VerySaltyFrom) { st -= 2; spice += " Солёное как море — ВОДЫ!"; mood = Mood.Thirsty; }
                else if (CookwareTaste.IsSalty(salt)) { st -= 1; spice += " Пересолено — дайте попить!"; mood = Mood.Thirsty; }
                else if (CookwareTaste.IsBland(salt)) { st -= 1; spice += " Пресно."; if (mood == Mood.Happy) mood = Mood.Meh; }
                if (pepper >= CookwareTaste.VeryPepperyFrom) { st -= 2; spice += " ОГОНЬ! Живот!"; mood = Mood.Belly; }
                else if (CookwareTaste.IsPeppery(pepper)) { st -= 1; spice += " Остро, живот урчит."; if (mood != Mood.Thirsty) mood = Mood.Belly; }
            }
            stars = Mathf.Clamp(st, 0, 5);
            if (stars <= 1 && mood != Mood.Thirsty && mood != Mood.Belly) mood = Mood.Disgust;
            text = verdict + (sb.Length > 0 ? " (" + sb + ")" : "") + spice;
        }

        // ───────────────────────── АНИМАЦИЯ (процедурная, у всех) ─────────────────────────

        private void Animate()
        {
            foreach (KeyValuePair<Transform, Quaternion> kv in _rest) if (kv.Key != null) kv.Key.localRotation = kv.Value;
            if (_modelRoot != null) _modelRoot.localPosition = _modelRootRest;

            float t = Time.time;
            Phase ph = State;
            Mood md = _net ? (Mood)_mood.Value : Mood.Neutral;
            float since = Time.time - _localAt;
            Vector3 up = transform.up, right = Right, fwd = Fwd;

            // дыхание
            Rot(_chest, right, Mathf.Sin(t * 1.7f) * 2.5f);
            // хвост
            bool wag = ph == Phase.React && md == Mood.Happy;
            float amp = wag ? 22f : ph == Phase.Eating ? 12f : 7f, spd = wag ? 9f : ph == Phase.Eating ? 3.5f : 1.6f;
            for (int i = 0; i < _tail.Count; i++) Rot(_tail[i], up, Mathf.Sin(t * spd - i * 0.7f) * amp * (0.5f + i * 0.15f));

            // уши: подёргивание, прижаты при недовольстве
            if (Time.time >= _earFlickAt) { _earFlickAt = Time.time + Random.Range(2.5f, 6f); _earFlickT = Time.time; _earSide = Random.value < 0.5f ? 0 : 1; }
            float flick = Mathf.Max(0f, 1f - (Time.time - _earFlickT) / 0.25f) * 18f;
            bool earsBack = ph == Phase.React && (md == Mood.Disgust || md == Mood.Meh || md == Mood.Belly);
            float back = earsBack ? -35f : 0f;
            Rot(_earL, right, back); Rot(_earR, right, back);
            Rot(_earL, fwd, _earSide == 0 ? flick : 0f); Rot(_earR, fwd, _earSide == 1 ? -flick : 0f);

            Transform look = ph == Phase.Idle ? NearestCook() : null;
            switch (ph)
            {
                case Phase.Idle:
                    if (look != null && _head != null)
                    {
                        Vector3 to = look.position + Vector3.up * 0.5f - _head.position;
                        Vector3 flat = Vector3.ProjectOnPlane(to, up);
                        float yaw = Mathf.Clamp(Vector3.SignedAngle(fwd, flat, up), -55f, 55f);
                        float pitch = Mathf.Clamp(-Vector3.SignedAngle(flat, to, Vector3.Cross(up, flat).normalized) * 0.6f, -20f, 20f);
                        Rot(_neck, up, yaw * 0.4f);
                        Rot(_head, up, yaw * 0.6f);
                        Rot(_head, right, pitch);
                    }
                    break;
                case Phase.Eating:
                    // лапы вперёд — держат тарелку; голова клюёт и жуёт
                    Rot(_armL, right, -55f); Rot(_armR, right, -55f);
                    Rot(_foreL, right, -35f); Rot(_foreR, right, -35f);
                    Rot(_neck, right, 18f);
                    Rot(_head, right, 14f + Mathf.Abs(Mathf.Sin(t * 7f)) * 10f);
                    break;
                case Phase.React:
                    switch (md)
                    {
                        case Mood.Happy:
                            if (_modelRoot != null) _modelRoot.position += up * Mathf.Abs(Mathf.Sin(since * 8f)) * _h * 0.05f * Mathf.Clamp01(2f - since);
                            Rot(_head, fwd, Mathf.Sin(t * 3f) * 8f);
                            Rot(_armL, right, -70f * Mathf.Clamp01(1.5f - since)); Rot(_armR, right, -70f * Mathf.Clamp01(1.5f - since));
                            break;
                        case Mood.Disgust:
                            Rot(_head, up, Mathf.Sin(t * 14f) * 25f * Mathf.Clamp01(2.5f - since));
                            Rot(_head, right, -10f);
                            break;
                        case Mood.Thirsty:
                            Rot(_head, right, -20f + Mathf.Sin(t * 10f) * 6f);         // задрал голову, высунул язык
                            Rot(_armR, right, -40f);
                            break;
                        case Mood.Belly:
                            Rot(_chest, right, 14f + Mathf.Sin(t * 20f) * 3f);          // согнулся, держится за живот
                            Rot(_armL, right, -30f); Rot(_armR, right, -30f);
                            Rot(_foreL, right, -60f); Rot(_foreR, right, -60f);
                            break;
                        default:
                            Rot(_head, fwd, 12f);
                            break;
                    }
                    break;
            }
        }

        private static void Rot(Transform b, Vector3 axisWorld, float deg)
        {
            if (b == null || Mathf.Abs(deg) < 0.01f) return;
            b.rotation = Quaternion.AngleAxis(deg, axisWorld) * b.rotation;
        }

        private float _lookFindAt;
        private Transform _lookCache;
        private Transform NearestCook()
        {
            if (Time.time < _lookFindAt) return _lookCache;
            _lookFindAt = Time.time + 0.5f;
            _lookCache = null;
            float best = 6f * 6f;
            foreach (FirstPersonController f in Object.FindObjectsByType<FirstPersonController>(FindObjectsSortMode.None))
            {
                if (f == null) continue;
                float d = (f.transform.position - transform.position).sqrMagnitude;
                if (d < best) { best = d; _lookCache = f.transform; }
            }
            return _lookCache;
        }

        // ───────────────────────── ПОДСКАЗКИ ─────────────────────────

        private void OnGUI()
        {
            if (!_hud || Event.current.type != EventType.Repaint) return;
            if (_bubble == null)
            {
                _bubble = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.MiddleCenter, fontSize = 14, wordWrap = false, richText = true };
                _corner = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.MiddleRight, fontSize = 13, richText = true };
            }
            // счёт смены — один раз за кадр
            if (_hudFrame != Time.frameCount && Served > 0)
            {
                _hudFrame = Time.frameCount;
                float avg = StarsSum / (float)Served;
                string s = $"Гости накормлены: {Served}   средняя оценка {avg:0.0} ★";
                Vector2 cs = _corner.CalcSize(new GUIContent(s));
                GUI.Box(new Rect(Screen.width - cs.x - 18f, 46f, cs.x + 8f, cs.y + 4f), s, _corner);
            }
            Camera cam = Camera.main;
            if (cam == null) return;
            Vector3 w = transform.position + Vector3.up * (_h * 1.15f);
            if ((w - cam.transform.position).sqrMagnitude > 12f * 12f) return;
            Vector3 sp = cam.WorldToScreenPoint(w);
            if (sp.z <= 0f) return;
            string text;
            switch (State)
            {
                case Phase.Eating:
                    float k = Mathf.Clamp01((Time.time - _localAt) / Mathf.Max(0.5f, _eatSeconds));
                    int f = Mathf.RoundToInt(k * 10f);
                    text = "Ест… " + new string('▓', f) + new string('░', 10 - f);
                    break;
                case Phase.React:
                    text = _net ? _say.Value : "";
                    break;
                default:
                    text = _net ? "Голоден — поставь тарелку с едой мне в лапы" : "(кот не в сети — сохрани сцену с ним и перезапусти)";
                    break;
            }
            if (string.IsNullOrEmpty(text)) return;
            Vector2 size = _bubble.CalcSize(new GUIContent(text));
            GUI.Box(new Rect(sp.x - size.x * 0.5f - 4f, Screen.height - sp.y - size.y, size.x + 8f, size.y + 4f), text, _bubble);
        }

        private void OnDrawGizmosSelected()
        {
            Bounds b = ModelBounds();
            float h = _height > 0f ? _height : Mathf.Max(0.3f, b.size.y);
            Vector3 fwd = _facesBack ? -transform.forward : transform.forward;
            Gizmos.color = new Color(1f, 0.8f, 0.2f, 0.9f);
            Gizmos.DrawWireSphere(transform.position + fwd * (h * 0.35f), Mathf.Max(0.6f, h * _giveRadiusK));
            Gizmos.color = Color.cyan;
            Gizmos.DrawWireCube(transform.position + Vector3.up * (h * 0.42f) + fwd * (h * 0.28f), Vector3.one * 0.15f);
        }
    }
}
