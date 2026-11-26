using System.Collections.Generic;
using FishNet;
using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// v89–v92. СПОКОЙНЫЕ ЦЕЛЫЕ КУСКИ В ТАРЕ (картошка в кастрюле, мясо в корыте, батоны, лук…).
    /// Вешается сам на каждую тару (без правки Cookware.cs), работает на сервере.
    ///
    /// Почему тряслись и «взрывались»:
    ///   • тару несут / везут — её двигают рукой или машиной «телепортом», стенки въезжают в куски, физика их выстреливает;
    ///   • куски тесно лежат друг на друге в узкой таре — решатель дёргает их туда-сюда и не даёт уснуть;
    ///   • в супе их каждый кадр будили и крутили случайным моментом.
    ///
    /// Что делаем:
    ///   1. Пока кусок в таре — «спокойная» физика (гашение, больше итераций, мягкое выталкивание).
    ///   2. v92 УЛЁГСЯ — ЗАМЕР: кусок полсекунды почти не сдвинулся (дрожит на месте) — он становится кинематическим
    ///      и «приклеен» к своему месту в таре. Дрожь пропадает совсем.
    ///   3. ЕДУТ ВМЕСТЕ С ТАРОЙ: тару несут / везут — все куски замирают на своих местах и едут с ней.
    ///      Улёгшиеся так и остаются лежать; те, что ещё падали, — отпускаются, когда тара встала.
    ///   Кого будим (снова живая физика): тару наклонили больше SpillTilt (вываливают), в тару мешают инструментом
    ///   (миксер, отбойник, мульчер), в супе кипит, в тару прилетел новый кусок (все ложатся заново), в супе налили жидкость.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(1000)]                     // после руки/машины: позиция тары в этом кадре уже итоговая
    public sealed class CookwareLooseCalm : MonoBehaviour
    {
        public static bool Enabled = true;
        public static bool Log = false;

        /// <summary>Гашение скорости куска в таре (не меньше).</summary>
        public static float LinearDamping = 0.8f;
        /// <summary>Гашение вращения куска в таре (не меньше).</summary>
        public static float AngularDamping = 2.5f;
        /// <summary>Скорость выталкивания из соседа, м/с (тесно лежат — расходятся медленно, а не выстреливают).</summary>
        public static float Depenetration = 0.6f;
        /// <summary>Тара едет быстрее — куски замирают, м/с.</summary>
        public static float RideSpeed = 0.25f;
        /// <summary>Тара почти стоит (медленнее) — м/с.</summary>
        public static float CalmSpeed = 0.08f;
        /// <summary>Сколько тара должна простоять, чтобы падавшие куски отпустить, с.</summary>
        public static float CalmTime = 0.3f;
        /// <summary>Наклон тары, после которого куски не держим (вываливают), градусы.</summary>
        public static float SpillTilt = 55f;
        /// <summary>Улёгся: за столько секунд сдвинулся не больше RestMove — замираем.</summary>
        public static float RestTime = 0.5f;
        /// <summary>«Почти не сдвинулся», м (дрожь на месте).</summary>
        public static float RestMove = 0.025f;
        /// <summary>«Почти не повернулся», градусы.</summary>
        public static float RestTurn = 12f;
        /// <summary>Мешают инструментом сильнее (Agitation 0..1) — будим всех. Налив жидкости ≈ 0.4–0.6, миксер/отбойник ≈ 0.8–0.9.</summary>
        public static float StirAgitation = 0.7f;

        private struct Saved
        {
            public float LinDamp, AngDamp, Sleep, Depen;
            public int Iter, VelIter;
            public bool Frozen, Settled;
            public Vector3 LocalPos;
            public Quaternion LocalRot;
            public Vector3 RestPos;
            public Quaternion RestRot;
            public float RestT;
        }

        private Cookware _cw;
        private InteractableItem _carrier;
        private CookwareSoupFloat _soup;
        private CookwareLiquidVisual _lv;
        private readonly Dictionary<FoodPiece, Saved> _pieces = new Dictionary<FoodPiece, Saved>();
        private readonly List<FoodPiece> _tmp = new List<FoodPiece>();
        private readonly HashSet<FoodPiece> _now = new HashSet<FoodPiece>();
        private readonly HashSet<FoodPiece> _skip = new HashSet<FoodPiece>();
        private Vector3 _lastPos, _localUp = Vector3.up, _followPos;
        private Quaternion _followRot;
        private bool _hasLast, _moving;
        private float _calmT, _speed, _level = -1f;

        // v90: вешается САМ на каждую тару (Cookware.cs не трогаем) — раз в секунду обходит Cookware.All
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            var go = new GameObject("CatCooks Loose Calm (auto)") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(go);
            go.AddComponent<Attacher>();
        }

        private sealed class Attacher : MonoBehaviour
        {
            private float _next;
            private void Update()
            {
                if (Time.unscaledTime < _next) return;
                _next = Time.unscaledTime + 1f;
                if (!Enabled) return;
                for (int i = 0; i < Cookware.All.Count; i++)
                {
                    Cookware c = Cookware.All[i];
                    if (c != null && c.GetComponent<CookwareLooseCalm>() == null) c.gameObject.AddComponent<CookwareLooseCalm>();
                }
            }
        }

        private void Awake()
        {
            _cw = GetComponent<Cookware>();
            _carrier = GetComponentInParent<InteractableItem>();
            _soup = GetComponent<CookwareSoupFloat>();
            _localUp = Quaternion.Inverse(transform.rotation) * Vector3.up;   // «верх» тары, как она стоит при появлении
        }

        private static bool Server => InstanceFinder.IsServerStarted;

        private void FixedUpdate()
        {
            if (!Enabled || _cw == null || !Server) { if (_pieces.Count > 0) ReleaseAll(); return; }
            float dt = Mathf.Max(1e-4f, Time.fixedDeltaTime);
            Vector3 pos = transform.position; Quaternion rot = transform.rotation;
            _speed = _hasLast ? (pos - _lastPos).magnitude / dt : 0f;
            _lastPos = pos; _hasLast = true;

            bool added = Sync();
            if (_pieces.Count == 0) { _moving = false; return; }

            bool held = _carrier != null && _carrier.ServerHolder != null;     // в руке у игрока (машины и тачки — по скорости)
            bool upright = Vector3.Angle(rot * _localUp, Vector3.up) < SpillTilt;
            bool move = held || _speed > RideSpeed;
            if (move) _calmT = 0f; else if (_speed < CalmSpeed) _calmT += dt;

            // будим всех: вываливают, мешают инструментом, суп кипит, в суп налили
            float ag = _cw.Agitation01;
            bool boil = _soup != null && HasLiquid() && ag * 2.5f > 0.3f;
            bool poured = LevelChanged();
            if (!upright || ag > StirAgitation || boil || poured || (added && !move))
            {
                WakeAll();
                _moving = move && upright;
                if (_moving) FreezeAll();                // тара едет — и новые, и старые едут с ней
                return;
            }

            if (move) { if (!_moving) { _moving = true; FreezeAll(); } }
            else if (_moving && _calmT >= CalmTime) { _moving = false; ReleaseUnsettled(); }

            if (!_moving) RestCheck(dt);
            Follow(false);
        }

        private void LateUpdate()
        {
            if (Server && _pieces.Count > 0) Follow(true);   // рука/машина подвинули тару в Update — куски сразу за ней
        }

        private bool HasLiquid()
        {
            if (_lv == null) _lv = GetComponentInChildren<CookwareLiquidVisual>(true);
            return _lv != null && _lv.HasLiquid;
        }

        /// <summary>Только у супа (там жидкость поднимает куски): уровень заметно сменился — будим.</summary>
        private bool LevelChanged()
        {
            if (_soup == null) return false;
            if (_lv == null) _lv = GetComponentInChildren<CookwareLiquidVisual>(true);
            float l = _lv != null && _lv.HasLiquid ? _lv.LevelFraction : 0f;
            bool ch = _level >= 0f && Mathf.Abs(l - _level) > 0.04f;
            if (ch || _level < 0f) _level = l;
            return ch;
        }

        /// <summary>Список кусков тары → наши: новым — спокойная физика, ушедшим — вернуть как было. Вернёт «прилетел новый».</summary>
        private bool Sync()
        {
            if (_skip.Count > 64) _skip.Clear();
            _now.Clear();
            foreach (FoodPiece p in _cw.Loose) if (p != null && !p.IsConsumed) _now.Add(p);
            _tmp.Clear();
            foreach (KeyValuePair<FoodPiece, Saved> kv in _pieces)
            {
                FoodPiece p = kv.Key;
                if (p == null || p.IsConsumed || p.IsHeld) { _tmp.Add(p); continue; }
                if (_now.Contains(p)) continue;
                // тара в руке выключает свой коллайдер — тара на миг «теряет» куски; замерший рядом кусок не бросаем
                if (kv.Value.Frozen && (p.transform.position - transform.position).sqrMagnitude < 4f) continue;
                _tmp.Add(p);
            }
            foreach (FoodPiece p in _tmp) Release(p);
            bool added = false;
            foreach (FoodPiece p in _now)
            {
                if (p.IsHeld || _pieces.ContainsKey(p) || _skip.Contains(p)) continue;
                if (OwnPhysics(p)) { _skip.Add(p); continue; }
                Rigidbody rb = p.GetComponent<Rigidbody>();
                if (rb == null) continue;
                var s = new Saved
                {
                    LinDamp = rb.linearDamping, AngDamp = rb.angularDamping, Sleep = rb.sleepThreshold, Depen = rb.maxDepenetrationVelocity,
                    Iter = rb.solverIterations, VelIter = rb.solverVelocityIterations
                };
                rb.linearDamping = Mathf.Max(s.LinDamp, LinearDamping);
                rb.angularDamping = Mathf.Max(s.AngDamp, AngularDamping);
                rb.solverIterations = Mathf.Max(s.Iter, 12);
                rb.solverVelocityIterations = Mathf.Max(s.VelIter, 4);
                rb.sleepThreshold = Mathf.Max(s.Sleep, 0.02f);
                rb.maxDepenetrationVelocity = Mathf.Min(s.Depen, Depenetration);
                ToLocal(rb, out s.RestPos, out s.RestRot);
                if (_moving && !rb.isKinematic) Freeze(rb, ref s, false);   // кинули в едущую тару — сразу едет со всеми
                _pieces[p] = s;
                added = true;
            }
            return added;
        }

        /// <summary>Куски, которые сами ведут свою физику (котлета на сковороде подлетает при перевороте, рулет в зажиме…) — не трогаем.</summary>
        private static readonly string[] OwnPhysicsTypes = { "CutletPatty", "OrloffLoaf", "RibsRack", "CheeseWheel", "DoughSheet" };
        private static readonly Dictionary<System.Type, bool> _ownCache = new Dictionary<System.Type, bool>();

        private static bool OwnPhysics(FoodPiece p)
        {
            foreach (MonoBehaviour mb in p.GetComponents<MonoBehaviour>())
            {
                if (mb == null) continue;
                System.Type t = mb.GetType();
                if (!_ownCache.TryGetValue(t, out bool own)) _ownCache[t] = own = System.Array.IndexOf(OwnPhysicsTypes, t.Name) >= 0;
                if (own) return true;
            }
            return false;
        }

        private void ToLocal(Rigidbody rb, out Vector3 lp, out Quaternion lr)
        {
            Quaternion inv = Quaternion.Inverse(transform.rotation);
            lp = inv * (rb.position - transform.position);
            lr = inv * rb.rotation;
        }

        /// <summary>Улёгся (полсекунды дрожит на месте) — замирает.</summary>
        private void RestCheck(float dt)
        {
            _tmp.Clear(); _tmp.AddRange(_pieces.Keys);
            foreach (FoodPiece p in _tmp)
            {
                if (p == null) continue;
                Saved s = _pieces[p];
                if (s.Frozen) continue;
                Rigidbody rb = p.GetComponent<Rigidbody>();
                if (rb == null || rb.isKinematic) continue;
                ToLocal(rb, out Vector3 lp, out Quaternion lr);
                if ((lp - s.RestPos).sqrMagnitude < RestMove * RestMove && Quaternion.Angle(lr, s.RestRot) < RestTurn)
                {
                    s.RestT += dt;
                    if (s.RestT >= RestTime) Freeze(rb, ref s, true);
                }
                else { s.RestPos = lp; s.RestRot = lr; s.RestT = 0f; }
                _pieces[p] = s;
            }
        }

        private void FreezeAll()
        {
            _tmp.Clear(); _tmp.AddRange(_pieces.Keys);
            foreach (FoodPiece p in _tmp)
            {
                if (p == null || p.IsHeld) continue;
                Rigidbody rb = p.GetComponent<Rigidbody>();
                if (rb == null) continue;
                Saved s = _pieces[p];
                if (!s.Frozen && !rb.isKinematic) Freeze(rb, ref s, false);
                _pieces[p] = s;
            }
            if (Log) Debug.Log($"[Тара] «{name}»: куски едут вместе с тарой ({_pieces.Count} шт.)", this);
        }

        /// <summary>Тара встала: отпустить тех, кто замер на лету (ещё не улёгся). Улёгшиеся лежат дальше.</summary>
        private void ReleaseUnsettled()
        {
            _tmp.Clear(); _tmp.AddRange(_pieces.Keys);
            foreach (FoodPiece p in _tmp)
            {
                if (p == null) continue;
                Saved s = _pieces[p];
                if (!s.Frozen || s.Settled) continue;
                Rigidbody rb = p.GetComponent<Rigidbody>();
                if (rb != null) Unfreeze(p, rb, ref s);
                _pieces[p] = s;
            }
        }

        private void WakeAll()
        {
            _tmp.Clear(); _tmp.AddRange(_pieces.Keys);
            foreach (FoodPiece p in _tmp)
            {
                if (p == null) continue;
                Saved s = _pieces[p];
                Rigidbody rb = p.GetComponent<Rigidbody>();
                if (rb != null && s.Frozen) Unfreeze(p, rb, ref s);
                if (rb != null) ToLocal(rb, out s.RestPos, out s.RestRot);
                s.RestT = 0f;
                _pieces[p] = s;
            }
        }

        private void Freeze(Rigidbody rb, ref Saved s, bool settled)
        {
            ToLocal(rb, out s.LocalPos, out s.LocalRot);
            rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero;
            rb.isKinematic = true;
            s.Frozen = true; s.Settled = settled;
            _followPos = new Vector3(float.NaN, 0f, 0f);   // поставить на место в ближайший Follow
        }

        private static void Unfreeze(FoodPiece p, Rigidbody rb, ref Saved s)
        {
            if (!s.Frozen) return;
            s.Frozen = false; s.Settled = false; s.RestT = 0f;
            if (p.IsHeld) return;                         // взяли в руку — рука сама решает, кинематический он или нет
            rb.isKinematic = false;
            rb.useGravity = true;
            rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero;
            rb.WakeUp();
        }

        private void Follow(bool viaTransform)
        {
            Vector3 tp = transform.position; Quaternion tr = transform.rotation;
            // тара не шевелилась — замершие и так на месте (не дёргаем Network Transform зря)
            if (!float.IsNaN(_followPos.x) && (tp - _followPos).sqrMagnitude < 1e-8f && Quaternion.Angle(tr, _followRot) < 0.01f) return;
            _followPos = tp; _followRot = tr;
            foreach (KeyValuePair<FoodPiece, Saved> kv in _pieces)
            {
                if (!kv.Value.Frozen || kv.Key == null || kv.Key.IsHeld) continue;
                Rigidbody rb = kv.Key.GetComponent<Rigidbody>();
                if (rb == null || !rb.isKinematic) continue;
                Vector3 p = tp + tr * kv.Value.LocalPos;
                Quaternion r = tr * kv.Value.LocalRot;
                if (viaTransform) kv.Key.transform.SetPositionAndRotation(p, r);
                else { rb.position = p; rb.rotation = r; }
            }
        }

        private void Release(FoodPiece p)
        {
            if (!_pieces.TryGetValue(p, out Saved s)) return;
            _pieces.Remove(p);
            if (p == null) return;
            Rigidbody rb = p.GetComponent<Rigidbody>();
            if (rb == null) return;
            Unfreeze(p, rb, ref s);
            rb.linearDamping = s.LinDamp; rb.angularDamping = s.AngDamp;
            rb.solverIterations = s.Iter; rb.solverVelocityIterations = s.VelIter;
            rb.sleepThreshold = s.Sleep; rb.maxDepenetrationVelocity = s.Depen;
        }

        private void ReleaseAll()
        {
            _tmp.Clear(); _tmp.AddRange(_pieces.Keys);
            foreach (FoodPiece p in _tmp) Release(p);
            _moving = false;
        }

        private void OnDisable() { if (_pieces.Count > 0) ReleaseAll(); }

        /// <summary>Кусок сейчас замер (улёгся или едет вместе с тарой).</summary>
        public bool IsFrozen(FoodPiece p) => p != null && _pieces.TryGetValue(p, out Saved s) && s.Frozen;
    }
}
