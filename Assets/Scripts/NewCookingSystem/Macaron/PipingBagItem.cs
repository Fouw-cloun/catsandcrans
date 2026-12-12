using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// ШПРИЦ — строительный мешок для затирки швов со стальным носиком. Кондитерский мешок по-нашему.
    ///
    ///   ЛКМ (держать) по таре с массой — НАБРАТЬ (тесто для макарон, ганаш, крем…): мешок раздувается.
    ///   ЛКМ (держать) по кольцу противня — ДАВИТЬ тесто в кольцо: над кольцом % — попади в 85–112%.
    ///   ЛКМ (держать) по скорлупке — ДАВИТЬ начинку: скорлупка переворачивается, растёт шапочка ганаша.
    ///   ПКМ по таре — выдавить всё обратно.
    ///   v23.48: ЛКМ (держать) по гладкому куполу меренги на тарелке Аляски — ХВОСТИКИ: водишь прицелом,
    ///   где целишься — вырастает стоячий хвостик (в шприце должна быть «Меренга»).
    /// Носик сам смотрит туда, куда давишь; струйка видна всем.
    ///
    /// ═══ НА КОРНЕ ═══ NetworkObject · NetworkTransform · Rigidbody · Box Collider · этот компонент.
    /// Дети (делает меню «Макарон → 4»): Body — мешок (раздувается), Nozzle — кончик носика,
    /// Stream — струйка (цилиндр от носика вдоль +Z, длина 1), сначала скрыт.
    /// </summary>
    public sealed partial class PipingBagItem : PickupItem
    {
        [Header("Мешок")]
        [Tooltip("Сколько порций влезает")]
        [SerializeField] private float _capacity = 10f;
        [Tooltip("Набирает, порций в секунду")]
        [SerializeField] private float _fillRate = 4f;
        [Tooltip("Давит, порций в секунду (одно кольцо = 1 порция)")]
        [SerializeField] private float _pipeRate = 0.8f;
        [Tooltip("Дальность от камеры, м")]
        [SerializeField] private float _reach = 3f;
        [Tooltip("v23.48: Аляска — сколько хвостиков меренги из одной порции")]
        [Range(1, 80)][SerializeField] private int _tailsPerPortion = 24;

        [Header("Вид")]
        [SerializeField] private Transform _body;
        [SerializeField] private Transform _nozzle;
        [SerializeField] private Transform _stream;
        [Tooltip("Насколько худеет пустой мешок")]
        [Range(0.2f, 1f)][SerializeField] private float _emptyThin = 0.5f;
        [SerializeField] private bool _log = true;

        // ── сеть ──
        private readonly SyncVar<ushort> _product = new SyncVar<ushort>(0);
        private readonly SyncVar<ushort> _amount = new SyncVar<ushort>(0);          // сотые порции
        private readonly SyncVar<bool> _piping = new SyncVar<bool>(false);
        private readonly SyncVar<Vector3> _pipeAt = new SyncVar<Vector3>(Vector3.zero);

        /// <summary>Куда смотрит локальный игрок со шприцем (для подсказки над кольцом).</summary>
        public static MacaronTray LocalAimTray;
        public static int LocalAimRing = -1;
        /// <summary>Скорлупка, на которую смотрит локальный игрок со шприцем (подсказка «ганаш N%»).</summary>
        public static MacaronShell LocalAimShell;

        private readonly HeldToolLook _look = new HeldToolLook();
        private Vector3 _bodyScale;
        private float _sendAt, _sendDt, _hintAt;
        private bool _lmbWas;
        private Vector3 _aimPoint;
        private MaterialPropertyBlock _mpb;
        private Renderer _streamR;
        private readonly RaycastHit[] _hits = new RaycastHit[16];

        public float Amount => _amount.Value / 100f;
        public bool IsEmpty => _amount.Value == 0;

        protected override void Awake()
        {
            base.Awake();
            _canPickup = true;
            if (_body == null) _body = transform.Find("Body");
            if (_nozzle == null) _nozzle = transform.Find("Nozzle");
            if (_stream == null) _stream = transform.Find("Stream");
            if (_body != null) _bodyScale = _body.localScale;
            if (_stream != null) { _streamR = _stream.GetComponentInChildren<Renderer>(true); _stream.gameObject.SetActive(false); }
        }

        public override void OnStartNetwork()
        {
            base.OnStartNetwork();
            _amount.OnChange += OnAmount;
            _churroNotice.OnChange += OnChurroNotice;
            RefreshBody();
        }

        public override void OnStopNetwork()
        {
            DisposeChurrosPreview();
            base.OnStopNetwork();
            _amount.OnChange -= OnAmount;
            _churroNotice.OnChange -= OnChurroNotice;
            if (LocalAimTray != null && base.IsOwner) { LocalAimTray = null; LocalAimRing = -1; }
            if (LocalAimShell != null && base.IsOwner) LocalAimShell = null;
        }

        private void OnAmount(ushort a, ushort b, bool asServer) => RefreshBody();

        // ───────────────────────── ВЛАДЕЛЕЦ ─────────────────────────

        private enum Aim { None, Fill, Ring, Shell, Dessert, Churros }

        private void Update()
        {
            if (IsServerInitialized && _churroPan != null &&
                (ServerHolder == null || Time.time - _churroPulse > ChurroStrokeTimeout)) ResetChurroStroke();
            if (!base.IsOwner || !_look.Held)
            {
                if (base.IsOwner && _lmbWas)
                {
                    _lmbWas = false;
                    if (_churroPressed) CmdCancelChurro();
                    else CmdStop();
                }
                _churroPressed = false;
                _localChurroPan = null;
                if (base.IsOwner && LocalAimTray != null) { LocalAimTray = null; LocalAimRing = -1; }
                if (base.IsOwner && LocalAimShell != null) LocalAimShell = null;
                return;
            }
            Camera cam = _look.Camera != null ? _look.Camera.GetComponent<Camera>() : null;
            if (cam == null || !cam.isActiveAndEnabled) cam = Camera.main;
            if (cam == null) return;
            Ray ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            bool lmb = Input.GetMouseButton(0);
            if (_churroPressed)
            {
                UpdateChurroPress(ray, lmb);
                return;
            }
            Aim kind = Target(ray, out NetworkObject target, out int ring, out Vector3 point);
            LocalAimTray = kind == Aim.Ring && target != null ? target.GetComponent<MacaronTray>() : null;
            LocalAimRing = kind == Aim.Ring ? ring : -1;
            LocalAimShell = kind == Aim.Shell && target != null ? target.GetComponent<MacaronShell>() : null;
            _aimPoint = point;

            if (kind == Aim.Churros && lmb && !_lmbWas && _aimChurroPan != null)
            {
                _localChurroPan = _aimChurroPan;
                _localChurroPoint = point;
                _localChurroAimAt = Time.time;
                _sendAt = 0f;
                _churroPressed = true;
                _lmbWas = true;
                UpdateChurroPress(ray, true);
                return;
            }
            if (lmb)
            {
                _sendDt += Time.deltaTime;
                if (Time.time >= _sendAt && kind != Aim.None && target != null)
                {
                    _sendAt = Time.time + 0.1f;
                    float dt = Mathf.Min(_sendDt, 0.25f);
                    _sendDt = 0f;
                    if (kind == Aim.Fill) CmdFill(target, dt);
                    else if (kind == Aim.Ring) CmdPipeRing(target, ring, dt, point);
                    else if (kind == Aim.Shell) CmdPipeShell(target, dt, point);
                    else if (kind == Aim.Dessert) CmdPipeDessert(target, point);
                }
                else if (kind == Aim.None && Time.time >= _sendAt) { _sendAt = Time.time + 0.5f; _sendDt = 0f; if (_lmbWas) CmdStop(); }
            }
            else if (_lmbWas) { _sendDt = 0f; _churroPressed = false; CmdStop(); }
            _lmbWas = lmb;

            if (Input.GetMouseButtonDown(1) && !IsEmpty && kind == Aim.Fill && target != null) CmdDump(target);
        }

        /// <summary>Что под прицелом: кольцо противня, скорлупка, тара с массой.</summary>
        private Aim Target(Ray ray, out NetworkObject target, out int ring, out Vector3 point)
        {
            target = null; ring = -1; point = ray.origin + ray.direction * _reach;
            float best = float.MaxValue;
            Aim kind = Aim.None;
            // v23.48: купол меренги на тарелке Аляски (у купола нет коллайдера — ищем по лучу среди тарелок рядом)
            Vector3 tail = default;
            DessertPlate plate = ChouxLoaded ? null : AimPlate(ray, out tail);
            if (plate != null)
            {
                best = Vector3.Dot(tail - ray.origin, ray.direction);
                point = tail; kind = Aim.Dessert; target = plate.NetworkObject;
            }
            int n = Physics.RaycastNonAlloc(ray, _hits, _reach, ~0, QueryTriggerInteraction.Collide);
            for (int i = 0; i < n; i++)
            {
                RaycastHit h = _hits[i];
                if (h.collider == null || h.collider.transform.IsChildOf(transform) || h.distance >= best) continue;
                if (h.collider.GetComponentInParent<PlayerInteractor>() != null) continue;
                if (h.collider.GetComponentInParent<DessertPlate>() != null) continue;   // v23.48: из тарелки Аляски не набираем
                MacaronTray tray = h.collider.GetComponentInParent<MacaronTray>();
                if (tray != null && !h.collider.isTrigger)
                {
                    int r = tray.RingAt(h.point);
                    best = h.distance; point = h.point;
                    if (r >= 0) { kind = Aim.Ring; target = tray.NetworkObject; ring = r; } else kind = Aim.None;
                    continue;
                }
                MacaronShell sh = h.collider.GetComponentInParent<MacaronShell>();
                if (sh != null && !h.collider.isTrigger)
                {
                    best = h.distance; point = h.point; kind = Aim.Shell; target = sh.NetworkObject;
                    continue;
                }
                Cookware cw = h.collider.GetComponentInParent<Cookware>();
                if (cw != null)
                {
                    if (ChouxLoaded && cw.TryGetComponent(out CodOilPan pan))
                    {
                        float limit = h.collider.isTrigger ? best : Mathf.Min(best, h.distance + .04f);
                        if (pan.TryAimChurros(ray, Mathf.Min(_reach + .8f, limit), out float depth))
                        {
                            kind = Aim.Churros;
                            best = depth;
                            point = ray.GetPoint(depth);
                            target = pan.NetworkObject;
                        }
                        else if (!h.collider.isTrigger) { best = h.distance; kind = Aim.None; target = null; }
                        continue;
                    }
                    best = h.distance; point = h.point; kind = Aim.Fill; target = cw.NetworkObject;
                    continue;
                }
                if (!h.collider.isTrigger) { best = h.distance; point = h.point; kind = Aim.None; target = null; }
            }
            if (ChouxLoaded && kind != Aim.Churros)
            {
                float reach = Mathf.Min(best + .03f, _reach + .8f);
                foreach (Cookware vessel in Cookware.All)
                {
                    if (vessel == null || !vessel.TryGetComponent(out CodOilPan pan) ||
                        !pan.TryAimChurros(ray, reach, out float depth)) continue;
                    reach = depth;
                    point = ray.GetPoint(depth);
                    kind = Aim.Churros;
                    target = pan.NetworkObject;
                }
            }
            _aimChurroPan = kind == Aim.Churros && target != null ? target.GetComponent<CodOilPan>() : null;
            if (ChouxLoaded && kind != Aim.Churros && kind != Aim.Fill) return Aim.None;
            return kind;
        }

        private static DessertPlate[] _plates;
        private static float _platesAt = -10f;

        /// <summary>v23.48: тарелка Аляски, по куполу которой сейчас можно отсаживать хвостики, и точка на куполе.</summary>
        private DessertPlate AimPlate(Ray ray, out Vector3 at)
        {
            at = Vector3.zero;
            if (_plates == null || Time.time - _platesAt > 2f)
            {
                _plates = Object.FindObjectsByType<DessertPlate>(FindObjectsSortMode.None);
                _platesAt = Time.time;
            }
            DessertPlate found = null;
            float best = float.MaxValue;
            foreach (DessertPlate p in _plates)
            {
                if (p == null || !p.CanPipe) continue;
                if ((p.transform.position - ray.origin).magnitude > _reach + 2f) continue;
                if (!p.PickPipePoint(ray, out Vector3 w)) continue;
                float d = Vector3.Dot(w - ray.origin, ray.direction);
                if (d > 0f && d < best) { best = d; found = p; at = w; }
            }
            return found;
        }

        private void LateUpdate()
        {
            _look.Late(false, false);
            UpdateStream();
            DrawChurrosPreview();
        }

        public override void UpdateHeldPose(Transform handAnchor)
        {
            _look.Pose(handAnchor);
            base.UpdateHeldPose(handAnchor);
            if (!base.IsOwner || !_lmbWas || _nozzle == null || ChouxLoaded || _churroPressed) return;
            // носиком к цели: мешок наклоняется туда, куда давишь
            Vector3 down = (_nozzle.position - transform.position);
            Vector3 to = _aimPoint - _nozzle.position;
            if (down.sqrMagnitude < 1e-6f || to.sqrMagnitude < 1e-6f) return;
            Quaternion turn = Quaternion.FromToRotation(down.normalized, to.normalized);
            transform.rotation = Quaternion.Slerp(Quaternion.identity, turn, 0.6f) * transform.rotation;
        }

        public override void ServerOnDrop(PlayerHand hand, Vector3 tossDirection, float force = 0f)
        {
            ResetChurroStroke();
            _look.Release();
            base.ServerOnDrop(hand, tossDirection, force);
        }

        // ───────────────────────── СЕРВЕР ─────────────────────────

        private bool Near(NetworkObject t) =>
            t != null && (t.transform.position - transform.position).sqrMagnitude < Mathf.Pow(_reach * 2f + 2f, 2f);

        [ServerRpc(RequireOwnership = true)]
        private void CmdFill(NetworkObject target, float dt)
        {
            if (!Near(target)) return;
            Cookware cw = target.GetComponent<Cookware>();
            if (cw == null) cw = target.GetComponentInChildren<Cookware>();
            if (cw == null || cw.IsEmpty) { Hint("тара пустая"); return; }
            var doughPot = cw.GetComponent<ChurrosDoughPot>();
            if (ChouxLoaded && (doughPot == null || !doughPot.OwnsDough(_product.Value))) return;
            if (doughPot != null && cw.TryGetComponent(out PotLidSocket lid) && lid.HasLid) return;
            float room = _capacity - Amount;
            if (room < 0.01f) { Hint(ChouxLoaded ? "шприц полный — дави над маслом" : "шприц полный — дави в кольца или на скорлупки"); return; }
            int want = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(room, _fillRate * dt + _fillCarry)), 0, 99);
            _fillCarry += _fillRate * dt;
            if (want <= 0) return;
            _fillCarry = 0f;
            int took = cw.ServerTakeTop(want, out ushort p, out FoodState st, out byte cook);
            if (took <= 0) return;
            FoodDatabase db = FoodDatabase.Instance;
            ProductDef d = db != null ? db.Get(p) : null;
            bool chouxProduct = ChurrosAssets.IsDough(p);
            bool choux = chouxProduct && st == FoodState.Kneaded && ServerHolder != null &&
                doughPot != null && doughPot.OwnsDough(p);
            if ((chouxProduct && !choux) || (d != null && !choux && (d.Solid || FoodUnits.IsAdditive(d, st))) ||
                (!IsEmpty && p != _product.Value))
            {
                cw.ServerAddPinch(p, st, took, cook, false);
                Hint(!IsEmpty && p != _product.Value ? $"в шприце уже «{Title(_product.Value)}» — сначала выдави (ПКМ по таре)" : $"«{(d != null ? d.Title : "это")}» шприцем не набрать");
                return;
            }
            if (choux) _churroDoughGrade = IsEmpty ? cook : (byte)Mathf.Min(_churroDoughGrade, cook);
            _product.Value = p;
            _amount.Value = (ushort)Mathf.Clamp(Mathf.RoundToInt((Amount + took) * 100f), 0, 65000);
            if (_log && (Amount >= _capacity - 0.01f || took >= 2)) Debug.Log($"[Шприц] набрал «{Title(p)}»: {Amount:0.#}/{_capacity:0}", this);
        }
        private float _fillCarry;

        [ServerRpc(RequireOwnership = true)]
        private void CmdPipeRing(NetworkObject target, int ring, float dt, Vector3 at)
        {
            if (!Near(target) || IsEmpty) { if (IsEmpty) Hint("шприц пустой — набери тесто (ЛКМ по ведру)"); StopVisual(); return; }
            MacaronTray tray = target.GetComponent<MacaronTray>();
            if (tray == null) return;
            float used = tray.ServerPipe(ring, _product.Value, Mathf.Min(Amount, _pipeRate * dt));
            Spend(used, tray.RingWorld(ring));
        }

        [ServerRpc(RequireOwnership = true)]
        private void CmdPipeShell(NetworkObject target, float dt, Vector3 at)
        {
            if (!Near(target) || IsEmpty) { if (IsEmpty) Hint("шприц пустой — набери ганаш"); StopVisual(); return; }
            MacaronShell sh = target.GetComponent<MacaronShell>();
            if (sh == null) return;
            float used = sh.ServerAddFilling(_product.Value, Mathf.Min(Amount, _pipeRate * 1.2f * dt), out string why);
            if (used <= 0f && why != null) Hint(why);
            Spend(used, sh.transform.position + Vector3.up * sh.Radius * 0.6f);
        }

        private float _dessertNext;

        /// <summary>v23.48: хвостик меренги на куполе Аляски. Тратит 1/Tails Per Portion порции за хвостик.</summary>
        [ServerRpc(RequireOwnership = true)]
        private void CmdPipeDessert(NetworkObject target, Vector3 at)
        {
            if (!Near(target) || IsEmpty) { if (IsEmpty) Hint("шприц пустой — набери меренгу (ЛКМ по ведру)"); StopVisual(); return; }
            if (Time.time < _dessertNext) return;
            _dessertNext = Time.time + 0.08f;
            if (Title(_product.Value) != CookRecipeBook.Dessert.Meringue) { Hint($"в шприце «{Title(_product.Value)}» — для хвостиков нужна меренга (ПКМ по таре — выдавить)"); StopVisual(); return; }
            DessertPlate plate = target.GetComponent<DessertPlate>();
            if (plate == null || !plate.ServerPipe(at)) { StopVisual(); return; }
            Spend(Mathf.Min(Amount, 1f / Mathf.Max(1, _tailsPerPortion)), at);
        }

        private void Spend(float used, Vector3 at)
        {
            if (used <= 0f) { StopVisual(); return; }
            _amount.Value = (ushort)Mathf.Clamp(Mathf.RoundToInt((Amount - used) * 100f), 0, 65000);
            if (_amount.Value < 2) { _amount.Value = 0; _product.Value = 0; if (_log) Debug.Log("[Шприц] пустой", this); }
            if (!_piping.Value) _piping.Value = true;
            if ((_pipeAt.Value - at).sqrMagnitude > 1e-4f) _pipeAt.Value = at;
        }

        private void StopVisual() { if (_piping.Value) _piping.Value = false; }

        [ServerRpc(RequireOwnership = true)]
        private void CmdStop()
        {
            if (_churroPan != null) FinishChurro();
            StopVisual();
        }

        [ServerRpc(RequireOwnership = true)]
        private void CmdDump(NetworkObject target)
        {
            if (!Near(target) || IsEmpty) return;
            Cookware cw = target.GetComponent<Cookware>();
            if (cw == null) cw = target.GetComponentInChildren<Cookware>();
            if (cw == null) return;
            int n = Mathf.FloorToInt(Amount + 0.01f);
            if (ChouxLoaded)
            {
                if (ServerHolder == null || !cw.TryGetComponent(out ChurrosDoughPot pot) || !pot.OwnsDough(_product.Value) ||
                    (cw.TryGetComponent(out PotLidSocket lid) && lid.HasLid) ||
                    (!cw.IsEmpty && cw.TotalCount != cw.CountOf(_product.Value))) return;
                int returned = cw.ServerAddContent(_product.Value, FoodState.Kneaded, n, _churroDoughGrade);
                ConsumeChurroDough(returned);
                return;
            }
            if (n > 0) cw.ServerAddContent(_product.Value, StartStateOf(_product.Value), n, 0);
            if (_log) Debug.Log($"[Шприц] выдавил обратно {n} порц. «{Title(_product.Value)}»", this);
            _amount.Value = 0; _product.Value = 0;
        }

        private static FoodState StartStateOf(ushort p)
        {
            FoodDatabase db = FoodDatabase.Instance;
            ProductDef d = db != null ? db.Get(p) : null;
            return d != null ? d.StartState : FoodState.Raw;
        }

        private static string Title(ushort p)
        {
            FoodDatabase db = FoodDatabase.Instance;
            ProductDef d = db != null ? db.Get(p) : null;
            return d != null ? d.Title : "?";
        }

        private void Hint(string text)
        {
            if (!_log || Time.time < _hintAt) return;
            _hintAt = Time.time + 3f;
            Debug.Log($"[Шприц] {text}", this);
        }

        // ───────────────────────── ВИД ─────────────────────────

        private void RefreshBody()
        {
            if (_body == null) return;
            float k = Mathf.Clamp01(Amount / Mathf.Max(0.1f, _capacity));
            float thin = Mathf.Lerp(_emptyThin, 1f, Mathf.Sqrt(k));
            _body.localScale = new Vector3(_bodyScale.x * thin, _bodyScale.y, _bodyScale.z * thin);
        }

        private void UpdateStream()
        {
            if (_stream == null || _nozzle == null) return;
            bool on = _piping.Value && !IsEmpty && !ChouxLoaded;
            if (_stream.gameObject.activeSelf != on) _stream.gameObject.SetActive(on);
            if (!on) return;
            Vector3 a = _nozzle.position, b = _pipeAt.Value;
            Vector3 d = b - a;
            float len = d.magnitude;
            if (len < 1e-4f) return;
            _stream.position = a;
            _stream.rotation = Quaternion.LookRotation(d / len);
            Vector3 ps = _stream.parent != null ? _stream.parent.lossyScale : Vector3.one;
            float w = Mathf.Max(0.004f, _stream.localScale.x);
            _stream.localScale = new Vector3(w, w, len / Mathf.Max(1e-4f, Mathf.Abs(ps.z)));
            if (_streamR != null)
            {
                if (_mpb == null) _mpb = new MaterialPropertyBlock();
                FoodDatabase db = FoodDatabase.Instance;
                ProductDef pd = db != null ? db.Get(_product.Value) : null;
                _streamR.GetPropertyBlock(_mpb);
                Color c = pd != null ? pd.BaseColor : new Color(0.8f, 0.6f, 0.45f);
                if (pd != null && (pd.Title == CookRecipeBook.Macaron.Batter || pd.Title == CookRecipeBook.Macaron.BatterOver)) c = MacaronTray.RawChoc;   // v23.61: как капли в кольцах
                c.a = 1f;
                _mpb.SetColor("_BaseColor", c);
                _streamR.SetPropertyBlock(_mpb);
            }
        }

        private void OnGUI()
        {
            if (!base.IsOwner || !_look.Held) return;
            if (ChouxLoaded)
            {
                DrawChurrosHint();
                return;
            }
            string s = IsEmpty ? "шприц пустой — ЛКМ по ведру: набрать" : $"шприц: {Title(_product.Value)} {Amount:0.#}/{_capacity:0} · ЛКМ — давить (по куполу Аляски — хвостики) · ПКМ по таре — выдавить";
            GUI.Label(new Rect(Screen.width * 0.5f - 220f, Screen.height * 0.66f, 440f, 24f), s);
        }

#if UNITY_EDITOR
        public void EditorSetup(Transform body, Transform nozzle, Transform stream)
        {
            _body = body; _nozzle = nozzle; _stream = stream;
            UnityEditor.EditorUtility.SetDirty(this);
        }
#endif
    }
}
