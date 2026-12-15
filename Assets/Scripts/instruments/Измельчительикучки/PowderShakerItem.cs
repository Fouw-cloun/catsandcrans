using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food.Tools
{
    /// <summary>
    /// БАНОЧКА-ПОСЫПАЛКА — закваска (и любая сыпучая приправа: соль, перец, сахар).
    ///
    /// ОДНА ДОЗА НА НАЖАТИЕ: смотришь на тару и жмёшь ПКМ (один раз, не держать) —
    /// рука вытягивает баночку над горловиной, наклоняет её вбок и трижды
    /// встряхивает. Это ОДНА доза продукта. Сколько доз нужно таре — решает
    /// FoodCulture (ведру — одна; перебор — сметана перекиснет).
    /// Смотришь мимо тары — доза сыплется на пол.
    /// Это щепотка: места в таре не занимает — сыплется и в полное ведро.
    /// Закваска дальше работает сама (FoodCulture).
    ///
    /// Вид у всех игроков одинаковый: струйка порошка, облачка пыли у горлышка
    /// при каждом встряхивании и там, где порошок падает, круги на жидкости.
    ///
    /// ═══ ТРЕБУЕТ ═══
    /// NetworkObject, NetworkTransform (Client Authoritative), Rigidbody, Collider.
    /// Mouth — дочерний объект у горлышка, СИНЯЯ ось (Z) смотрит из горлышка наружу.
    /// Баночка в руке стоит горлышком вверх; наклон — вокруг Tilt Axis.
    /// </summary>
    public class PowderShakerItem : PickupItem
    {
        [Header("Что сыплет")]
        [Tooltip("Продукт: Food_Закваска (или соль, перец, сахар)")]
        [SerializeField] private ProductDef _product;
        [Min(1)][SerializeField] private int _capacity = 30;
        [Tooltip("Бесконечная — для тестов")]
        [SerializeField] private bool _infinite = true;
        [Tooltip("Порций продукта в одной дозе (одно нажатие ПКМ)")]
        [Min(1)][SerializeField] private int _portionsPerDose = 1;
        [Tooltip("Сколько длится доза целиком (вытянуть руку + встряхивания), с")]
        [Range(0.6f, 3f)][SerializeField] private float _doseSeconds = 1.5f;
        [Tooltip("Встряхиваний за одну дозу")]
        [Range(1, 6)][SerializeField] private int _shakesPerDose = 3;

        [Header("Прицел и рука")]
        [Tooltip("Докуда тянется рука с баночкой от камеры, м")]
        [SerializeField] private float _reach = 2.2f;
        [Tooltip("На какой высоте над горловиной тары держится горлышко, м")]
        [SerializeField] private float _aboveMouth = 0.18f;
        [Tooltip("Мимо тары: баночка перед камерой на таком расстоянии, м")]
        [SerializeField] private float _freeDistance = 0.75f;
        [Tooltip("Как быстро рука вытягивается, 1/с")]
        [SerializeField] private float _tiltSpeed = 5f;
        [Tooltip("Слои, где искать тару прицелом")]
        [SerializeField] private LayerMask _aimMask = ~0;
        [Tooltip("Размах тряски, градусы")]
        [Range(0f, 30f)][SerializeField] private float _shakeAngle = 14f;
        [Tooltip("В какую сторону наклонять баночку: −1 влево, +1 вправо")]
        [Range(-1f, 1f)][SerializeField] private float _tiltSide = -1f;
        [Tooltip("Насколько сильно вбок (0 — горлышком строго вниз)")]
        [Range(0f, 1.5f)][SerializeField] private float _sideAmount = 0.7f;

        [Header("Куда сыплется")]
        [Tooltip("Горлышко: СИНЯЯ ось (Z) смотрит наружу")]
        [SerializeField] private Transform _mouth;
        [Tooltip("Тара, горловина которой ближе этого к месту падения, ловит порошок, м")]
        [SerializeField] private float _captureRadius = 0.45f;
        [SerializeField] private LayerMask _surfaceMask = ~0;

        [Header("Вид")]
        [Tooltip("Цвет порошка. Прозрачный — Base Color продукта")]
        [SerializeField] private Color _powderColor = new Color(0f, 0f, 0f, 0f);
        [Tooltip("Крупинок в секунду в струйке")]
        [SerializeField] private float _grainsPerSecond = 90f;
        [Tooltip("Размер облачков пыли")]
        [Range(0.1f, 3f)][SerializeField] private float _puffScale = 0.6f;
        [Tooltip("Облачко там, куда падает порошок, раз в столько секунд")]
        [SerializeField] private float _landPuffEvery = 0.22f;

        [Header("v29.9: ТРЯСТИ МЫШЬЮ (держать ЛКМ) — как Реми рулит поваром")]
        [Tooltip("Держишь ЛКМ — банка открыта, камера стоит, мышь вбок (в сторону Tilt Side) наклоняет банку, обратно — выпрямляет; резкие рывки мышью трясут")]
        [SerializeField] private bool _manualShake = true;
        [Tooltip("Чувствительность наклона: градусов на единицу мыши")]
        [SerializeField] private float _tiltSensitivity = 6f;
        [Tooltip("С какого наклона начинает сыпаться (0 — горлышком вверх, 180 — вниз), градусы")]
        [Range(30f, 150f)][SerializeField] private float _flowFromDeg = 80f;
        [Tooltip("Наклон, при котором сыплется в полную силу, градусы")]
        [Range(60f, 180f)][SerializeField] private float _flowFullDeg = 135f;
        [Tooltip("Без тряски, просто наклонив — щепоток в секунду (сыплется еле-еле)")]
        [SerializeField] private float _trickle = 0.6f;
        [Tooltip("От тряски — до стольки щепоток в секунду (сильно трясёшь — много)")]
        [SerializeField] private float _shakeFlow = 7f;
        [Tooltip("Перевернул вверх дном (больше 155°) — вываливается само, щепоток в секунду")]
        [SerializeField] private float _dumpFlow = 10f;
        [Tooltip("Сильная тряска вниз горлышком — шанс в секунду, что вывалится комок")]
        [Range(0f, 3f)][SerializeField] private float _clumpChance = 0.7f;
        [Tooltip("Комок — до стольки щепоток разом")]
        [SerializeField] private int _clumpMax = 12;

        [Header("Отладка")]
        [SerializeField] private bool _log = true;

        private readonly SyncVar<ushort> _left = new SyncVar<ushort>(0);
        private readonly SyncVar<bool> _shaking = new SyncVar<bool>(false);
        /// <summary>Тара под прицелом (её выбирает владелец по камере).</summary>
        private readonly SyncVar<NetworkObject> _target = new SyncVar<NetworkObject>();
        private Cookware _aimCw;           // владелец: что под прицелом сейчас

        // ── ручная тряска ──
        private readonly SyncVar<bool> _mOn = new SyncVar<bool>(false);
        private readonly SyncVar<Vector3> _mPose = new SyncVar<Vector3>(Vector3.zero);   // x — к себе/от себя, y — вбок, z — тряска 0..1
        private readonly SyncVar<ushort> _mSession = new SyncVar<ushort>(0);              // сколько щепоток насыпал за этот раз
        private bool _mLocal;
        private float _pitch, _roll, _shake, _sendT, _mAcc, _jitterT;
        private Vector2 _prevMouse, _jitter;
        private FirstPersonController _fpc;
        private Transform _lid;
        private Quaternion _lidRest;
        private float _lidOpen;

        private float _tilt, _acc, _shakePhase, _puffT, _mouthPuffT, _doseT, _shakeStart;
        private bool _delivered, _shakingWas;
        private Cookware _doseCw;          // владелец: тара, в которую идёт текущая доза
        private ParticleSystem _grains;
        private readonly RaycastHit[] _hits = new RaycastHit[16];

        private const float PourFrom = 0.8f;   // с какой доли вытягивания сыплется

        protected override void Awake()
        {
            base.Awake();
            if(_product && _product.Title=="Тимьян")
            {
                int foodLayer=LayerMask.NameToLayer("Food");
                if(foodLayer>=0)
                    foreach(var node in GetComponentsInChildren<Transform>(true))node.gameObject.layer=foodLayer;
            }
            _canPickup = true;
            foreach (Transform t in GetComponentsInChildren<Transform>(true))
            {
                string n = t.name.ToLowerInvariant();
                if (t != transform && (n.Contains("lid") || n.Contains("крыш") || n.Contains("cap"))) { _lid = t; _lidRest = t.localRotation; break; }
            }
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            _left.Value = (ushort)Mathf.Clamp(_capacity, 0, ushort.MaxValue);
        }

        private bool HasPowder => _infinite || _left.Value > 0;
        private bool Pouring => ((_shaking.Value && _tilt >= PourFrom) || ManualFlow01 > 0.01f) && HasPowder && _product != null;

        /// <summary>Ручная тряска: насколько сейчас сыплется 0..1 (по наклону и тряске) — у всех одинаково.</summary>
        private float ManualFlow01
        {
            get
            {
                if (!_mOn.Value) return 0f;
                Vector3 p = MPose;
                float tilt = TiltDeg(p.x, p.y);
                float f = Mathf.InverseLerp(_flowFromDeg, _flowFullDeg, tilt);
                return f <= 0f ? 0f : Mathf.Clamp01(f * (0.15f + p.z) + (tilt > 155f ? 1f : 0f));
            }
        }

        private float SideSign => _tiltSide >= 0f ? 1f : -1f;

        private Vector3 MPose => base.IsOwner && _mLocal ? new Vector3(_pitch, _roll, _shake) : _mPose.Value;

        /// <summary>Угол горлышка от вертикали по наклону «от себя» и «вбок».</summary>
        private static float TiltDeg(float pitch, float roll)
            => Vector3.Angle(Vector3.up, Quaternion.Euler(pitch, 0f, -roll) * Vector3.up);
        private Transform Mouth => _mouth != null ? _mouth : transform;

        // v30: горлышко в осях банки (не доверяем криво поставленному Mouth): ось «из горлышка» и точка горлышка
        private Vector3 _localNeck = Vector3.up, _localMouth;
        private bool _neckReady;

        private void EnsureNeck()
        {
            if (_neckReady) return;
            _neckReady = true;
            bool useMouth = false;
            if (_mouth != null && _mouth != transform)
            {
                Vector3 n = transform.InverseTransformDirection(_mouth.forward).normalized;
                if (Vector3.Angle(n, Vector3.up) < 45f) { _localNeck = n; _localMouth = transform.InverseTransformPoint(_mouth.position); useMouth = true; }
            }
            if (useMouth) return;
            // горлышко — верх модели по своей оси Y
            _localNeck = Vector3.up;
            float top = float.MinValue; Vector3 sum = Vector3.zero; int cnt = 0;
            foreach (MeshFilter mf in GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                Bounds b = mf.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 c = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 l = transform.InverseTransformPoint(mf.transform.TransformPoint(c));
                    top = Mathf.Max(top, l.y); sum += l; cnt++;
                }
            }
            _localMouth = cnt > 0 ? new Vector3(sum.x / cnt, top, sum.z / cnt) : Vector3.up * 0.1f;
            if (_log && _mouth != null) Debug.Log($"[Посыпалка] «{name}»: Mouth смотрит не из горлышка — беру верх банки", this);
        }

        /// <summary>Горлышко в мире (точка).</summary>
        private Vector3 MouthPos { get { EnsureNeck(); return transform.TransformPoint(_localMouth); } }
        /// <summary>Куда смотрит горлышко (из банки наружу).</summary>
        private Vector3 MouthDir { get { EnsureNeck(); return transform.TransformDirection(_localNeck).normalized; } }
        private Color PowderColor
            => _powderColor.a > 0.01f ? _powderColor : (_product != null ? _product.BaseColor : new Color(0.95f, 0.93f, 0.88f));

        /// <summary>Доля дозы, отведённая на «вытянуть руку», остальное — встряхивания.</summary>
        private const float ReachPart = 0.3f;

        private void Update()
        {
            if (base.IsOwner) OwnerInput();
            bool sh = _shaking.Value;
            if (sh && !_shakingWas) _shakeStart = Time.time;
            _shakingWas = sh;
            _tilt = Mathf.MoveTowards(_tilt, sh ? 1f : 0f, Time.deltaTime * _tiltSpeed);
            // Фаза встряхиваний: ровно Shakes Per Dose раз после того, как рука вытянулась.
            float shakeTime = _doseSeconds * (1f - ReachPart);
            float tt = Time.time - _shakeStart - _doseSeconds * ReachPart;
            _shakePhase = sh && tt > 0f ? Mathf.Min(tt / shakeTime, 1f) * _shakesPerDose * Mathf.PI * 2f : 0f;
            if (base.IsServerInitialized) { ServerDose(Time.deltaTime); ServerManual(Time.deltaTime); }
            _lidOpen = Mathf.MoveTowards(_lidOpen, _mOn.Value || _shaking.Value ? 1f : 0f, Time.deltaTime * 4f);
            if (_lid != null) _lid.localRotation = _lidRest * Quaternion.Euler(-110f * Mathf.SmoothStep(0f, 1f, _lidOpen), 0f, 0f);
            UpdateVisual(Time.deltaTime);
        }

        [ServerRpc(RequireOwnership=true)]
        void CmdPepperBeef(Vector3 origin,Vector3 direction)
        {
            if(!ServerHolder || ServerHolder.HeldItem!=this || !HasPowder || !_product ||
               _shaking.Value || _mOn.Value || !((origin-ServerHolder.transform.position).sqrMagnitude<16f))return;
            if(CodAssets.Aim(new Ray(origin,direction),transform,ToolRay.Reach(_reach),out var hit) &&
               hit.collider.GetComponentInParent<WellingtonBeef>() is WellingtonBeef meat &&
               meat.Season(_product.Id) && !_infinite)_left.Value--;
        }
        private void OwnerInput()
        {
            if (_manualShake) ManualInput();
            if (_mLocal) return;
            if (!_shaking.Value) _aimCw = AimCookware();
            if (Input.GetMouseButtonDown(1) && !_shaking.Value)
            {
                var cam=Camera.main;
                if(cam && !UiModal.AnyOpen && ToolRay.Cast(cam,_reach,transform,out var hit) &&
                    hit.collider.GetComponentInParent<WellingtonBeef>())
                {
                    var ray=cam.ViewportPointToRay(new Vector3(.5f,.5f,0));
                    CmdPepperBeef(ray.origin,ray.direction);
                    return;
                }
                _doseCw = _aimCw;
                CmdDose(_doseCw != null ? _doseCw.NetworkObject : null);
            }
        }

        // ───────────────────────── РУЧНАЯ ТРЯСКА (владелец) ─────────────────────────

        private void ManualInput()
        {
            bool want = Input.GetMouseButton(0) && !_shaking.Value && !UiModal.AnyOpen && HasPowder && _product != null;
            if (want && !_mLocal)
            {
                _mLocal = true;
                _doseCw = AimCookware();
                _pitch = 0f; _roll = 0f; _shake = 0f; _jitter = Vector2.zero; _prevMouse = Vector2.zero;
                CmdManual(true, _doseCw != null ? _doseCw.NetworkObject : null);
            }
            else if (!want && _mLocal)
            {
                _mLocal = false;
                CmdManual(false, null);
            }
            if (!_mLocal) return;

            if (_fpc == null && Camera.main != null) _fpc = Camera.main.GetComponentInParent<FirstPersonController>();
            if (_fpc != null) _fpc.HoldLook();                                     // камера стоит — мышь в банке

            float dt = Mathf.Max(Time.deltaTime, 1e-4f);
            Vector2 m = new Vector2(Input.GetAxis("Mouse X"), Input.GetAxis("Mouse Y"));
            // v30: наклон в ОДНУ сторону (Tilt Side): мышь в эту сторону — наклоняешь, обратно — выпрямляешь
            _pitch = 0f;
            _roll = Mathf.Clamp(_roll + m.x * _tiltSensitivity * SideSign, 0f, 175f);
            // тряска — резкие рывки мышью (смена скорости), сама затухает
            float jerk = (m - _prevMouse).magnitude;
            _prevMouse = m;
            float target = Mathf.Clamp01(jerk * 0.45f);
            _shake = target > _shake ? Mathf.Lerp(_shake, target, 1f - Mathf.Exp(-25f * dt)) : Mathf.Lerp(_shake, target, 1f - Mathf.Exp(-4f * dt));
            _jitter = Vector2.Lerp(_jitter, m * 0.012f, 1f - Mathf.Exp(-30f * dt));

            _sendT -= dt;
            if (_sendT <= 0f)
            {
                _sendT = 1f / 15f;
                CmdManualPose(new Vector3(_pitch, _roll, _shake));
            }
        }

        [ServerRpc(RequireOwnership = true)]
        private void CmdManual(bool on, NetworkObject target)
        {
            if (on && (_shaking.Value || !HasPowder || _product == null)) return;
            _mOn.Value = on;
            if (on) { _target.Value = target; _mSession.Value = 0; _mAcc = 0f; _mPose.Value = Vector3.zero; }
            else if (_log && _mSession.Value > 0 && _product != null) Debug.Log($"[Посыпалка] {_product.Title}: насыпал {_mSession.Value} щеп.", this);
        }

        [ServerRpc(RequireOwnership = true)]
        private void CmdManualPose(Vector3 pose)
        {
            pose.x = Mathf.Clamp(pose.x, -20f, 175f);
            pose.y = Mathf.Clamp(pose.y, -175f, 175f);
            pose.z = Mathf.Clamp01(pose.z);
            _mPose.Value = pose;
        }

        /// <summary>Сервер: ручная тряска — сыплется по наклону и тряске, бывает комок.</summary>
        private void ServerManual(float dt)
        {
            if (!_mOn.Value) return;
            if (!HasPowder || _product == null) { _mOn.Value = false; return; }
            Vector3 p = _mPose.Value;
            float tilt = TiltDeg(p.x, p.y);
            float f = Mathf.InverseLerp(_flowFromDeg, _flowFullDeg, tilt);
            if (f <= 0f) { _mAcc = 0f; return; }
            float rate = f * (_trickle + _shakeFlow * Mathf.Pow(p.z, 1.4f));
            if (tilt > 155f) rate += _dumpFlow;                                       // вверх дном — вываливается
            _mAcc += rate * dt;

            // комок: сильно трясёшь горлышком вниз — бывает, что вываливается разом
            if (p.z > 0.7f && f > 0.5f && Random.value < _clumpChance * p.z * dt)
            {
                int clump = Random.Range(3, Mathf.Max(4, _clumpMax + 1));
                _mAcc += clump;
                if (_log) Debug.Log($"[Посыпалка] ой! {_product.Title} — комок {clump} щеп. разом", this);
            }

            int guard = 0;
            while (_mAcc >= 1f && HasPowder && guard++ < 40)
            {
                _mAcc -= 1f;
                Deliver();
                if (!_infinite && _left.Value > 0) _left.Value = (ushort)(_left.Value - 1);
                if (_mSession.Value < ushort.MaxValue) _mSession.Value = (ushort)(_mSession.Value + 1);
            }
        }

        /// <summary>Тара под прицелом камеры в пределах Reach.</summary>
        private Cookware AimCookware()
        {
            Camera cam = Camera.main;
            if (cam == null) return null;
            int n = Physics.RaycastNonAlloc(cam.transform.position, cam.transform.forward, _hits, _reach, _aimMask,
                                            QueryTriggerInteraction.Collide);
            float best = float.MaxValue;
            Cookware res = null;
            for (int i = 0; i < n; i++)
            {
                if (_hits[i].transform.IsChildOf(transform)) continue;
                if (_hits[i].collider.GetComponentInParent<PlayerInteractor>() != null) continue;
                Cookware cw = _hits[i].collider.GetComponentInParent<Cookware>();
                if (cw == null || _hits[i].distance >= best) continue;
                best = _hits[i].distance; res = cw;
            }
            return res;
        }

        [ServerRpc(RequireOwnership = true)]
        private void CmdDose(NetworkObject target)
        {
            if (_shaking.Value || !HasPowder || _product == null) return;
            _target.Value = target;
            _shaking.Value = true;
            _doseT = 0f;
            _delivered = false;
        }

        public override void OnOwnershipServer(FishNet.Connection.NetworkConnection prevOwner)
        {
            base.OnOwnershipServer(prevOwner);
            if (_shaking.Value) _shaking.Value = false;      // бросили — перестала сыпать
            if (_mOn.Value) _mOn.Value = false;
        }

        // ───────────────────────── СЕРВЕР ─────────────────────────

        /// <summary>Одна доза: после третьего встряхивания порции уходят в тару, баночка возвращается.</summary>
        private void ServerDose(float dt)
        {
            if (!_shaking.Value) return;
            _doseT += dt;
            if (!_delivered && _doseT >= _doseSeconds * 0.85f)
            {
                _delivered = true;
                for (int i = 0; i < _portionsPerDose && HasPowder; i++)
                {
                    Deliver();
                    if (!_infinite && _left.Value > 0) _left.Value = (ushort)(_left.Value - 1);
                }
            }
            if (_doseT >= _doseSeconds) _shaking.Value = false;
        }

        private void Deliver()
        {
            // Тара под прицелом — сыплем прямо в неё (рука над ней). Проверка: не дальше вытянутой руки.
            Cookware cw = null;
            if (_target.Value != null)
            {
                Cookware t = CookwareLookup.Of(_target.Value, MouthPos);
                if (t != null && Vector3.Distance(t.MouthPoint, MouthPos) < 1.2f) cw = t;
            }
            if (cw == null && Trace(out Vector3 point, out Cookware direct))
                cw = direct != null ? direct : NearestCookware(point);
            if (cw == null)
            {
                if (_log) Debug.Log($"[Посыпалка] {_product.Title} мимо тары — на пол", this);
                return;
            }
            // Щепотка: места не занимает — сыплется и в полное ведро.
            cw.ServerAddPinch(_product.Id, _product.StartState, 1, 0);
            if (_log && cw.Def != null) Debug.Log($"[Посыпалка] +1 {_product.Title} в «{cw.Def.Title}»", this);
        }

        // ───────────────────────── КУДА ПАДАЕТ ─────────────────────────

        /// <summary>Порошок вылетает из горлышка медленно и падает почти отвесно.</summary>
        private bool Trace(out Vector3 point, out Cookware direct)
        {
            direct = null;
            Vector3 pos = MouthPos;
            Vector3 vel = MouthDir * 0.5f;
            const float dt = 0.02f;
            for (int i = 0; i < 150; i++)
            {
                vel += Physics.gravity * dt;
                vel *= 1f - 1.2f * dt;                          // порошок тормозит воздух
                Vector3 next = pos + vel * dt;
                Vector3 seg = next - pos;
                float len = seg.magnitude;
                if (len > 1e-5f && NearestHit(pos, seg / len, len, out RaycastHit h))
                {
                    point = h.point;
                    direct = h.collider.GetComponentInParent<Cookware>();
                    return true;
                }
                pos = next;
            }
            point = pos;
            return false;
        }

        private bool NearestHit(Vector3 from, Vector3 dir, float len, out RaycastHit best)
        {
            int n = Physics.RaycastNonAlloc(from, dir, _hits, len, _surfaceMask, QueryTriggerInteraction.Collide);
            best = default;
            float bestD = float.MaxValue;
            bool found = false;
            for (int i = 0; i < n; i++)
            {
                RaycastHit h = _hits[i];
                if (h.transform.IsChildOf(transform)) continue;
                if (h.collider.GetComponentInParent<PlayerInteractor>() != null) continue;
                if (h.collider.isTrigger && h.collider.GetComponentInParent<Cookware>() == null) continue;
                if (h.distance >= bestD) continue;
                bestD = h.distance; best = h; found = true;
            }
            return found;
        }

        private Cookware NearestCookware(Vector3 point)
        {
            Cookware best = null;
            float bestD = _captureRadius;
            foreach (Cookware c in Cookware.All)
            {
                if (c == null) continue;
                Vector3 m = c.MouthPoint;
                if (point.y > m.y + 0.2f) continue;
                float d = new Vector2(m.x - point.x, m.z - point.z).magnitude;
                if (d < bestD) { bestD = d; best = c; }
            }
            return best;
        }

        // ───────────────────────── ВИД (у всех) ─────────────────────────

        private void UpdateVisual(float dt)
        {
            bool on = Pouring;
            if (on && _grains == null)
            {
                var look = new CCRuntimeParticles.Look
                {
                    Lifetime = new Vector2(0.45f, 0.9f), Speed = new Vector2(0.25f, 0.7f),
                    Size = new Vector2(0.004f, 0.009f), Gravity = 0.9f, ConeAngle = 14f,
                    Collide = true, Tumble = 120f, Drag = 1.2f,
                };
                _grains = CCRuntimeParticles.CreateStream(transform, look);
            }
            if (_grains == null) return;

            Vector3 mp = MouthPos, md = MouthDir;
            Color c = PowderColor;
            Color c2 = Color.Lerp(c, Color.white, 0.4f);
            // Тряска рывками: порошок высыпается толчками, а не ровной струёй.
            // три толчка за дозу: сыплется на каждом рывке вниз
            float pulse = _shakePhase > 0f ? Mathf.Pow(Mathf.Max(0f, Mathf.Sin(_shakePhase)), 2f) : 0f;
            if (_mOn.Value) pulse = Mathf.Clamp(ManualFlow01 * 1.5f, 0f, 2.5f);           // ручная тряска: струйка по наклону и тряске
            CCRuntimeParticles.SetStream(_grains, on, mp, md, c, c2, _grainsPerSecond * pulse);
            if (!on) return;

            // облачко у горлышка на каждом встряхивании
            _mouthPuffT -= dt;
            if (_mouthPuffT <= 0f && pulse > 0.9f)
            {
                _mouthPuffT = _doseSeconds * (1f - ReachPart) / Mathf.Max(1, _shakesPerDose) * 0.8f;   // одно облачко на встряхивание
                Puff(mp + md * 0.02f, md, 0.55f);
            }

            // там, куда падает
            _puffT -= dt;
            if (_puffT <= 0f)
            {
                _puffT = _landPuffEvery * Random.Range(0.8f, 1.25f);
                Cookware tcw = CookwareLookup.Of(_target.Value, transform.position);
                Vector3 p;
                Cookware direct = null;
                bool hitSomething;
                if (tcw != null)
                {
                    // сыплем в тару под прицелом — точка под горлышком на уровне горловины
                    p = new Vector3(MouthPos.x, tcw.MouthPoint.y, MouthPos.z);
                    hitSomething = true;
                }
                else hitSomething = Trace(out p, out direct);
                if (hitSomething)
                {
                    Cookware cw = tcw != null ? tcw : (direct != null ? direct : NearestCookware(p));
                    CookwareLiquidVisual lv = cw != null ? cw.GetComponentInChildren<CookwareLiquidVisual>() : null;
                    if (lv != null && lv.HasLiquid && lv.TryGetSurfaceY(p, out float sy))
                    {
                        Vector3 sp = new Vector3(p.x, sy, p.z);
                        lv.Ripple(sp);
                        Puff(sp + Vector3.up * 0.01f, Vector3.up, 0.45f);
                    }
                    else
                    {
                        CookwareHeapVisual hv = cw != null ? cw.GetComponentInChildren<CookwareHeapVisual>() : null;
                        if (hv != null) hv.SetPourPoint(p);
                        Puff(p + Vector3.up * 0.01f, Vector3.up, 0.8f);
                    }
                }
            }
        }

        /// <summary>Облачко пыли: мультяшные клубы, если в сцене есть Dust System, иначе мелкие частицы.</summary>
        private void Puff(Vector3 at, Vector3 dir, float k)
        {
            Color c = Color.Lerp(PowderColor, Color.white, 0.25f);
            CatCooksDustSystem ds = CatCooksDustSystem.Active;
            if (ds != null)
            {
                ds.Emit(CatCooksDustSystem.Effect.Burst, at, Vector3.up, dir * 0.25f,
                        0.35f * k, null, _puffScale * 0.35f, 0.5f * k, c);
                return;
            }
            CCRuntimeParticles.Burst(at, dir, c, Color.Lerp(c, Color.white, 0.5f),
                                     Mathf.RoundToInt(10 * k), CCRuntimeParticles.Look.Dust.Scaled(_puffScale));
        }

        private void OnDestroy()
        {
            if (_grains != null) Destroy(_grains.gameObject);
        }

        public override void UpdateHeldPose(Transform handAnchor)
        {
            base.UpdateHeldPose(handAnchor);
            if (_mOn.Value || _mLocal) { ManualPose(); return; }
            if (_tilt <= 0.001f) return;
            float k = Mathf.SmoothStep(0f, 1f, _tilt);

            // Куда вытянуть горлышко: над горловиной тары под прицелом или перед камерой.
            Camera cam = Camera.main;
            Vector3 aimPos;
            Vector3 camFwd = cam != null ? cam.transform.forward : transform.forward;
            Cookware aimCw = _shaking.Value ? _doseCw : _aimCw;
            if (aimCw != null) aimPos = aimCw.MouthPoint + Vector3.up * _aboveMouth;
            else if (cam != null) aimPos = cam.transform.position + camFwd * _freeDistance + Vector3.down * 0.15f;
            else aimPos = transform.position;

            // Горлышко вниз и ВБОК (как сыплют приправу с руки), чуть от себя.
            Vector3 flat = Vector3.ProjectOnPlane(camFwd, Vector3.up);
            if (flat.sqrMagnitude < 1e-4f) flat = Vector3.forward;
            flat.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, flat);
            Vector3 downDir = (Vector3.down + right * (_tiltSide * _sideAmount) + flat * 0.12f).normalized;
            // Встряхивание: короткий рывок наклона дальше вбок и обратно (вокруг взгляда).
            float shake = Mathf.Max(0f, Mathf.Sin(_shakePhase));
            downDir = Quaternion.AngleAxis(-_tiltSide * shake * _shakeAngle, flat) * downDir;

            Quaternion turn = Quaternion.FromToRotation(MouthDir, downDir);
            Quaternion rot = Quaternion.Slerp(transform.rotation, turn * transform.rotation, k);
            transform.rotation = rot;
            Vector3 offset = aimPos - MouthPos;
            transform.position += offset * k + Vector3.down * (shake * 0.02f * k);
        }

        /// <summary>Ручная тряска: банка перед камерой (над тарой под прицелом), горлышко — куда наклонил мышью, дрожит от тряски.</summary>
        private void ManualPose()
        {
            Camera cam = Camera.main;
            Vector3 camFwd = cam != null ? cam.transform.forward : transform.forward;
            Vector3 flat = Vector3.ProjectOnPlane(camFwd, Vector3.up);
            if (flat.sqrMagnitude < 1e-4f) flat = Vector3.forward;
            flat.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, flat);

            Cookware aimCw = base.IsOwner ? _doseCw : CookwareLookup.Of(_target.Value, transform.position);
            Vector3 aimPos;
            // над тарой: горлышко выше края и чуть в сторону наклона-наоборот (струйка летит вбок из горлышка и падает в центр),
            // банка — ближе к игроку, чтобы не залезала в тару и не закрывала её
            if (aimCw != null) aimPos = aimCw.MouthPoint + Vector3.up * (_aboveMouth + 0.3f) - right * (SideSign * 0.1f) - flat * 0.12f;
            else if (cam != null) aimPos = cam.transform.position + camFwd * (_freeDistance + JarSize()) + Vector3.down * 0.25f + right * (SideSign * 0.15f);
            else aimPos = transform.position;

            Vector3 pose = MPose;
            float t = Time.time;
            float sh = pose.z;
            // дрожь: у владельца — от самой мыши, у остальных — по силе тряски
            Vector2 j = base.IsOwner && _mLocal ? _jitter
                      : new Vector2(Mathf.Sin(t * 41f), Mathf.Sin(t * 37f + 1.3f)) * 0.02f * sh;
            Quaternion basis = Quaternion.LookRotation(flat, Vector3.up);
            // в одну сторону (вбок), чуть от себя — струйка видна, банка не закрывает обзор
            Vector3 neck = basis * (Quaternion.Euler(8f + j.y * 300f, 0f, -SideSign * pose.y - j.x * 300f) * Vector3.up);
            // АБСОЛЮТНЫЙ поворот: горлышко → куда наклонил, «лицо» банки → к камере. Ничего не копится и не крутится.
            EnsureNeck();
            Vector3 n = neck.normalized;
            Vector3 front = Vector3.ProjectOnPlane(-flat, n);
            if (front.sqrMagnitude < 1e-4f) front = Vector3.ProjectOnPlane(Vector3.up, n);
            Vector3 lf = Mathf.Abs(Vector3.Dot(_localNeck, Vector3.forward)) < 0.9f ? Vector3.forward : Vector3.right;
            lf = Vector3.ProjectOnPlane(lf, _localNeck).normalized;
            transform.rotation = Quaternion.LookRotation(front.normalized, n) * Quaternion.Inverse(Quaternion.LookRotation(lf, _localNeck));
            transform.position += (aimPos - MouthPos) + right * j.x + Vector3.up * j.y;
        }

        private float _jarSize = -1f;

        /// <summary>Размер банки (большую держим дальше от камеры, чтобы не закрывала обзор).</summary>
        private float JarSize()
        {
            if (_jarSize >= 0f) return _jarSize;
            Bounds b = new Bounds(transform.position, Vector3.zero); bool any = false;
            foreach (Renderer r in GetComponentsInChildren<Renderer>())
            {
                if (r is ParticleSystemRenderer) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            _jarSize = any ? Mathf.Clamp(b.size.magnitude, 0f, 2f) : 0f;
            return _jarSize;
        }

        private void OnGUI()
        {
            if (base.IsOwner && _manualShake && _product != null && (_mLocal || _mOn.Value))
            {
                float tilt = TiltDeg(_pitch, _roll);
                string state = tilt < _flowFromDeg ? (SideSign < 0f ? "наклони: мышь влево" : "наклони: мышь вправо") : tilt > 155f ? "ВВЕРХ ДНОМ — высыпается!" : _shake > 0.7f ? "трясёшь сильно — может вывалиться комок" : "сыплется";
                string mt = $"{_product.Title}: насыпал {_mSession.Value} щеп. · наклон {tilt:0}° · тряска {Mathf.RoundToInt(_shake * 100)}% — {state}" +
                            (_infinite ? "" : $" · в банке {_left.Value}");
                var ms = new GUIStyle(GUI.skin.box) { fontSize = 14 };
                Vector2 msz = ms.CalcSize(new GUIContent(mt));
                GUI.Box(new Rect(Screen.width * 0.5f - msz.x * 0.5f - 6f, Screen.height * 0.5f + 34f, msz.x + 12f, 24f), mt, ms);
                return;
            }
            if (!base.IsOwner || _product == null) return;
            Cookware cw = _aimCw;
            if (cw == null || _shaking.Value) return;
            FoodCulture fc = FoodCulture.Instance;
            string norm = fc != null && fc.Starter == _product ? $"  (норма: {fc.DosesFor(cw)} доз., в таре уже {cw.CountOf(_product.Id)})" : "";
            string t = $"ПКМ — доза: {_product.Title} → {(cw.Def != null ? cw.Def.Title : cw.name)}{norm}" +
                       (_manualShake ? " · ЛКМ держать — трясти мышью" : "");
            var st = new GUIStyle(GUI.skin.box) { fontSize = 14 };
            Vector2 size = st.CalcSize(new GUIContent(t));
            GUI.Box(new Rect(Screen.width * 0.5f - size.x * 0.5f - 6f, Screen.height * 0.5f + 34f, size.x + 12f, 24f), t, st);
        }
    }
}
