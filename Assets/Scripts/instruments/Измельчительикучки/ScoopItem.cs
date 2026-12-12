using CatCooks.Food;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

// В пространстве имён НАМЕРЕННО: в проекте ещё живёт старая система со
// своими глобальными FoodState и FoodTransition. Из глобального
// пространства компилятор взял бы их вместо новых (CatCooks.Food).
namespace CatCooks.Food.Tools
{
    /// <summary>
    /// ЛОПАТА / МАСТЕРОК. Один скрипт, разница — в цифрах (вместимость, дальность).
    ///
    /// ═══ УПРАВЛЕНИЕ ═══
    ///
    ///   ЛКМ            — зачерпнуть. Навёл прицел на кучку на полу или на тару
    ///                    с содержимым — в лопату набирается до Capacity порций.
    ///                    Можно добирать к уже набранному, если это то же самое.
    ///   ПКМ коротко    — кинуть туда, куда смотришь. Кучка летит дугой ровно в
    ///                    точку прицела (не дальше Toss Max Distance).
    ///   ПКМ зажать     — РОГАТКА. Лопата оттягивается назад, копит силу. Отпустил —
    ///                    выстрел по прицелу с этой силой. Держишь до конца
    ///                    (Charge Time) — выстрелит сама на полную.
    ///
    /// Что летит — обычная кучка FoodHeap: попала в тару — высыпалась в неё,
    /// упала на пол — легла кучкой (и испачкалась).
    ///
    /// ═══ ТРЕБУЕТ ═══
    ///   NetworkObject, NetworkTransform (Client Authoritative), Rigidbody, Collider.
    ///   Blade — дочерний пустой объект на полотне лопаты (там рисуется набранное):
    ///     на нём FoodHeapRenderer (Shape = Fill, Footprint = полотно, Max Height ~0.1).
    ///   Heap Prefab — тот же префаб FoodHeap, что у измельчителя.
    /// </summary>
    public partial class ScoopItem : PickupItem, CatCooks.Food.IFiloLoad
    {
    // CatCooks filo 247
        public bool Fill247(ushort id)
        {
            if(!IsServerInitialized || !IsEmpty || id==0)return false;
            Load(id,CatCooks.Food.FiloFinish.State(id),1,0,100);return true;
        // CatCooks finish 249

        }
        public bool Spend247(ushort id)
        {
            if(!IsServerInitialized || _loadProduct.Value!=id || _loadCount.Value<1)return false;
            _loadCount.Value=(byte)(_loadCount.Value-1);return true;
        }

        internal bool CanLiftChurros => ServerHolder != null && IsEmpty && _capacity > FoodUnits.Trowel;
        /// <summary>v39: кто-то забирает ЛКМ лопаты (котлета: перевернуть / отскрести). true — не черпать.</summary>
        public static System.Func<Camera, bool> ClaimLmb;
        /// <summary>v42: кто-то забирает ПКМ лопаты (котлета: перевернуть по дуге). true — не кидать.</summary>
        public static System.Func<Camera, bool> ClaimRmb;

        [Header("Вместимость")]
        [Tooltip("Порций за раз. Лопата ~6, мастерок ~2.")]
        [Range(1, 40)][SerializeField] private int _capacity = 6;

        [Header("Зачерпнуть (ЛКМ)")]
        [Tooltip("Дальность от камеры, м")]
        [SerializeField] private float _range = 2.6f;
        [Tooltip("Слои кучек и тары (Food + Cookware)")]
        [SerializeField] private LayerMask _scoopMask = ~0;
        [SerializeField] private float _scoopCooldown = 0.35f;

        [Header("Кинуть (ПКМ коротко)")]
        [Tooltip("Дальше этого коротким броском не докинуть, м")]
        [SerializeField] private float _tossMaxDistance = 7f;
        [Tooltip("Время полёта на 1 м (дуга): больше — выше дуга")]
        [SerializeField] private float _tossTimePerMeter = 0.07f;
        [SerializeField] private float _tossTimeMin = 0.35f;
        [Tooltip("Что считается целью для броска (всё, кроме игроков)")]
        [SerializeField] private LayerMask _aimMask = ~0;

        [Header("Рогатка (ПКМ зажать)")]
        [Tooltip("Дольше этого — уже не короткий бросок, а натяжение, с")]
        [SerializeField] private float _tapTime = 0.2f;
        [Tooltip("Время натяжения до полной силы — дальше выстрел сам, с")]
        [SerializeField] private float _chargeTime = 1f;
        [Tooltip("Скорость выстрела: при минимальном и полном натяжении, м/с")]
        [SerializeField] private Vector2 _shotSpeed = new Vector2(6f, 18f);
        [Tooltip("На сколько лопата оттягивается назад при полном натяжении, м")]
        [SerializeField] private float _pullBack = 0.3f;

        [Header("Что вылетает")]
        [SerializeField] private FoodHeap _heapPrefab;

        [Header("Вид")]
        [Tooltip("Точка на полотне, где лежит набранное. FoodHeapRenderer на ней.")]
        [SerializeField] private Transform _blade;

        [Header("Отладка")]
        [SerializeField] private bool _debugRay;
        [SerializeField] private bool _log = true;

        // ───────── сеть: что в лопате ─────────
        private readonly SyncVar<ushort> _loadProduct = new SyncVar<ushort>(0);
        private readonly SyncVar<byte> _loadState = new SyncVar<byte>(0);
        private readonly SyncVar<byte> _loadCount = new SyncVar<byte>(0);
        private readonly SyncVar<byte> _loadCook = new SyncVar<byte>(0);
        private readonly SyncVar<byte> _loadClean = new SyncVar<byte>(100);
        /// <summary>Натяжение 0..255 — чтобы остальные видели оттянутую лопату.</summary>
        private readonly SyncVar<byte> _chargeNet = new SyncVar<byte>(0);

        // ───────── владелец ─────────
        private bool _rmbDown;
        private float _rmbTime;
        private bool _firedThisPress;
        private float _localCharge;
        private byte _sentCharge;
        private float _nextScoop;
        private float _nextFishStrike;

        // ───────── визуал ─────────
        private FoodHeapRenderer _bladeHeap;
        private float _shownCharge;
        private readonly RaycastHit[] _hits = new RaycastHit[48];

        // ── рёбра: растереть специи (ЛКМ зажать и водить мышью) ──
        private readonly HeldToolLook _look = new HeldToolLook();
        private readonly RackStroke _stroke = new RackStroke();
        private float _rubHintAt;

        public int LoadCount => _loadCount.Value;
        public bool IsEmpty => _loadCount.Value == 0;
        internal bool HasFriesLoad => !IsEmpty && FriesRecipe.IsCookedProduct(_loadProduct.Value);
        internal bool HasServingSalt => !IsEmpty && CodAssets.Get?.Salt?.Id == _loadProduct.Value;
        internal bool HasChurrosCondiment => !IsEmpty && ChurrosFinishAssets.Get != null &&
            ChurrosFinishAssets.Get.IsCondiment(_loadProduct.Value);
        private readonly SyncVar<string> _servingNotice = new("");
        internal string ServingNotice => _servingNotice.Value;
        private float FishStrikeReach => ToolRay.Reach(_range);

        internal bool CanAimFishStrike(Transform aim)
        {
            return aim != null &&
                CodAssets.Aim(new Ray(aim.position, aim.forward), transform, FishStrikeReach, out RaycastHit hit) &&
                hit.collider.GetComponentInParent<CodWhole>() is CodWhole fish && fish.CanBeStunned;
        }

        public override void ServerPrimaryUse(UseContext ctx)
        {
            if (ctx.Hand == null || ctx.Hand.HeldItem != this || Time.time < _nextFishStrike) return;
            if (!CodAssets.Aim(ctx, transform, FishStrikeReach, out RaycastHit hit) ||
                !(hit.collider.GetComponentInParent<CodWhole>() is CodWhole fish) || !fish.CanBeStunned) return;

            _nextFishStrike = Time.time + _scoopCooldown;
            fish.ServerHammerHit(hit.point, ctx.Direction);
        }

        protected override void Awake()
        {
            base.Awake();
            _canPickup = true;
            SetupBlade();
        }

        /// <summary>
        /// Полотно: точка Blade + FoodHeapRenderer на ней. Чего нет — создаётся само,
        /// чтобы набранное (сметана, сахар, нарезка) было видно на лопате сразу.
        /// </summary>
        private void SetupBlade()
        {
            if (_blade == null)
            {
                var b = new GameObject("Blade (auto)");
                b.transform.SetParent(transform, false);
                _blade = b.transform;
                Debug.LogWarning($"[Лопата] «{name}»: Blade не задан — горка будет над центром. " +
                                 "Создай пустой дочерний объект на полотне и укажи его в Blade.", this);
            }
            _bladeHeap = _blade.GetComponent<FoodHeapRenderer>();
            if (_bladeHeap == null)
            {
                _bladeHeap = _blade.gameObject.AddComponent<FoodHeapRenderer>();
                Vector2 fp = _capacity <= 2 ? new Vector2(0.06f, 0.045f) : new Vector2(0.11f, 0.09f);
                _bladeHeap.ConfigureAsToolBlade(fp, _capacity <= 2 ? 0.06f : 0.09f);
                if (_log) Debug.Log($"[Лопата] «{name}»: на Blade добавлен FoodHeapRenderer (полотно {fp.x * 2:0.##}×{fp.y * 2:0.##} м)", this);
            }
        }

        /// <summary>Префаб кучки: свой или взятый у любой тары (Spill Heap Prefab).</summary>
        private FoodHeap HeapPrefab
        {
            get
            {
                if (_heapPrefab != null) return _heapPrefab;
                foreach (Cookware c in Cookware.All)
                    if (c != null && c.SpillHeapPrefab != null) { _heapPrefab = c.SpillHeapPrefab; break; }
                return _heapPrefab;
            }
        }

        public override void OnStartNetwork()
        {
            base.OnStartNetwork();
            _loadCount.OnChange += OnLoadChanged;
            _loadState.OnChange += OnLoadStateChanged;
        }

        public override void OnStopNetwork()
        {
            base.OnStopNetwork();
            _loadCount.OnChange -= OnLoadChanged;
            _loadState.OnChange -= OnLoadStateChanged;
        }

        public override void OnStartClient()
        {
            base.OnStartClient();
            RefreshBlade();
        }

        private void OnLoadChanged(byte a, byte b, bool asServer)
        {
            RefreshBlade();
            // Зачерпнули — с края полотна срываются 1–2 капли. У каждого игрока
            // свои (визуал), поэтому на хосте — только клиентский вызов.
            if (b > a && !(asServer && base.IsClientInitialized)) DropFromEdge(Random.Range(1, 3));
        }

        [Header("Капли при зачерпывании")]
        [Tooltip("Откуда срываются капли: край полотна. Пусто — край считается от Blade.")]
        [SerializeField] private Transform _dripEdge;

        private void DropFromEdge(int count)
        {
            if (_bladeHeap == null || _blade == null) return;
            Vector3 edge = _dripEdge != null ? _dripEdge.position
                                             : _blade.position + _blade.forward * 0.12f;
            Vector3 outward = _dripEdge != null ? _dripEdge.forward : _blade.forward;
            _bladeHeap.SpawnDrops(edge, outward, count);
        }
        private void OnLoadStateChanged(byte a, byte b, bool asServer) => RefreshBlade();

        private void RefreshBlade()
        {
            if(_blade!=null && CatCooks.Food.FiloFinish.Blade(_blade,_loadProduct.Value,_loadCount.Value))
            {
                ShowBladePiece(null);
                if(_bladeHeap!=null)_bladeHeap.Show(0,Color.white,0);
                return;
            }
            if (_bladeHeap == null) return;
            FoodDatabase db = FoodDatabase.Instance;
            ProductDef d = db != null ? db.Get(_loadProduct.Value) : null;
            Color c = FoodColors.Of(d, (FoodState)_loadState.Value) * Mathf.Lerp(0.6f, 1f, _loadClean.Value / 100f);
            int seed = base.IsSpawned ? base.ObjectId * 31 + 5 : 3;
            // Кусок (кубик бисквита) лежит на полотне кубиком, а не кучкой
            GameObject piecePrefab = null;
            bool potatoServing = PotatoSurface.Single(d, (FoodState)_loadState.Value).Stage != PotatoStage.None;
            bool asPiece = _loadCount.Value > 0 && !potatoServing && SpongePiece.TryGetPrefab(_loadProduct.Value, out piecePrefab);
            ShowBladePiece(asPiece ? piecePrefab : null);
            if (ShowFriesOnBlade()) { _bladeHeap.Show(0, c, seed); return; }
            if (asPiece) { _bladeHeap.Show(0, c, seed); return; }
            if (_loadCount.Value > 0) FoodHeapLook.Apply(_bladeHeap, d, (FoodState)_loadState.Value);
            _bladeHeap.Show(_loadCount.Value, c, seed);
        }

        private MeshRenderer _friesOnBlade;

        private bool ShowFriesOnBlade()
        {
            var assets = HasFriesLoad ? FriesAssets.Get : null;
            if (assets == null || assets.LotMesh == null || _blade == null)
            {
                if (_friesOnBlade != null) _friesOnBlade.enabled = false;
                return false;
            }
            if (_friesOnBlade == null)
            {
                var bundle = new GameObject("Картофель на лопате");
                bundle.transform.SetParent(_blade, false);
                bundle.AddComponent<MeshFilter>().sharedMesh = assets.LotMesh;
                _friesOnBlade = bundle.AddComponent<MeshRenderer>();
                Vector3 scale = _blade.lossyScale;
                bundle.transform.localScale = new Vector3(
                    1f / Mathf.Max(.001f, Mathf.Abs(scale.x)), 1f / Mathf.Max(.001f, Mathf.Abs(scale.y)),
                    1f / Mathf.Max(.001f, Mathf.Abs(scale.z)));
            }
            _friesOnBlade.sharedMaterial = (FoodState)_loadState.Value == FoodState.Burnt ? assets.Burnt :
                _loadCook.Value <= 2 * 51 ? assets.Pale : assets.Gold;
            _friesOnBlade.enabled = true;
            return true;
        }

        private Transform _bladePiece;

        /// <summary>Кубик на полотне мастерка (вид). null — убрать.</summary>
        private void ShowBladePiece(GameObject prefab)
        {
            if (prefab == null) { if (_bladePiece != null) _bladePiece.gameObject.SetActive(false); return; }
            if (_bladePiece == null)
            {
                var go = new GameObject("BladePiece (auto)");
                go.transform.SetParent(_blade, false);
                go.AddComponent<MeshFilter>();
                go.AddComponent<MeshRenderer>();
                _bladePiece = go.transform;
            }
            SpongePiece sp = prefab.GetComponent<SpongePiece>();
            Vector3 size = sp != null ? sp.DefaultSize : prefab.transform.localScale;
            _bladePiece.GetComponent<MeshFilter>().sharedMesh = SpongeMesh.SharedPiece(size, SpongeMesh.XNeg | SpongeMesh.ZPos);
            MeshRenderer src = prefab.GetComponent<MeshRenderer>();
            if (src != null) _bladePiece.GetComponent<MeshRenderer>().sharedMaterial = src.sharedMaterial;
            Vector3 bs = _blade.lossyScale;
            _bladePiece.localScale = new Vector3(1f / Mathf.Max(1e-4f, Mathf.Abs(bs.x)), 1f / Mathf.Max(1e-4f, Mathf.Abs(bs.y)), 1f / Mathf.Max(1e-4f, Mathf.Abs(bs.z)));
            _bladePiece.localPosition = new Vector3(0f, size.y * 0.5f / Mathf.Max(1e-4f, Mathf.Abs(bs.y)), 0f);
            _bladePiece.localRotation = Quaternion.identity;
            _bladePiece.gameObject.SetActive(true);
        }

        // ───────────────────────── КАДР ─────────────────────────

        private void Update()
        {
            if (base.IsOwner) HandleOwnerInput();

            float target = base.IsOwner ? _localCharge : _chargeNet.Value / 255f;
            _shownCharge = Mathf.MoveTowards(_shownCharge, target, Time.deltaTime * 6f);
        }

        private void HandleOwnerInput()
        {
            Camera cam = Camera.main;
            if (cam == null) { EndPlovInput(true); return; }
            Ray ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            if (PlovInput(cam, ray)) return;
            bool primaryDown = Input.GetMouseButtonDown(0);
            if (primaryDown && Time.time >= _nextScoop && CondensedMilkCan.Aim(ray, _range, transform, out Vector3 canPoint) is CondensedMilkCan can)
            {
                _nextScoop = Time.time + _scoopCooldown;
                CmdPunctureMilk(can.NetworkObject, canPoint);
                return;
            }
            Transform aim = primaryDown ? cam.GetComponentInParent<PlayerInteractor>()?.AimOrigin : null;
            bool strikingFish = primaryDown && CanAimFishStrike(aim != null ? aim : cam.transform);
            bool scoopingFromOil = false;
            if (primaryDown && !strikingFish && IsEmpty && Time.time >= _nextScoop &&
                FindFryingPan(ray, out Vector3 oilPoint) is NetworkObject fryingPan)
            {
                _nextScoop = Time.time + _scoopCooldown;
                CmdScoop(fryingPan, oilPoint);
                scoopingFromOil = true;
            }

            // ── рёбра: ЛКМ зажал на рёбрах со специями — растирать (камера стоит, мышь водит по мясу) ──
            bool rubbing = !strikingFish && !scoopingFromOil && RubInput(cam);
            if (!strikingFish && !scoopingFromOil && !rubbing && ClaimLmb != null && ClaimLmb(cam)) rubbing = true;     // v39: целишься в котлету — ЛКМ у неё (перевернуть / отскрести)

            // ── ЛКМ: зачерпнуть ──
            if (!strikingFish && !scoopingFromOil && !rubbing && primaryDown && Time.time >= _nextScoop && _loadCount.Value < _capacity)
            {
                _nextScoop = Time.time + _scoopCooldown;
                NetworkObject target = FindScoopTarget(ray, out Vector3 hitPoint);
                if (target != null) CmdScoop(target, hitPoint);
                else if (_log) Debug.Log("[Лопата] " + WhyNothing(ray), this);
            }

            // ── ПКМ: бросок / рогатка ──  (v42: целишься в котлету — ПКМ переворачивает её, не кидает)
            bool serving = HasPlovLoad || HasFriesLoad || (HasServingSalt && (Input.GetMouseButtonDown(1) || _rmbDown) &&
                FishServingPlate.Aim(ray, _tossMaxDistance, transform) != null);
            if (!serving && !IsEmpty && SuissaAssets.Get is SuissaAssets drink)
                serving = drink.IsDrink(_loadProduct.Value) || _loadProduct.Value == drink.Ice.Id;
            if (!serving && HasChurrosCondiment && (Input.GetMouseButtonDown(1) || _rmbDown))
                serving = FishServingPlate.Aim(ray, _tossMaxDistance, transform, forChurros: true) != null;
            if (!serving && ClaimRmb != null && ClaimRmb(cam)) { _rmbDown = false; _localCharge = 0f; return; }
            if (Input.GetMouseButtonDown(1))
            {
                _rmbDown = true;
                _rmbTime = 0f;
                _firedThisPress = false;
            }

            if (_rmbDown && Input.GetMouseButton(1) && !_firedThisPress)
            {
                _rmbTime += Time.deltaTime;
                if (_rmbTime > _tapTime && !IsEmpty && !serving)
                {
                    _localCharge = Mathf.Clamp01((_rmbTime - _tapTime) / _chargeTime);
                    SendCharge(_localCharge);
                    if (_localCharge >= 1f)
                    {
                        // Дотянул до конца — выстрел сам.
                        CmdShoot(ray.direction, 1f);
                        _firedThisPress = true;
                        _localCharge = 0f;
                        SendCharge(0f);
                    }
                }
            }

            if (_rmbDown && Input.GetMouseButtonUp(1))
            {
                _rmbDown = false;
                if (!_firedThisPress && !IsEmpty)
                {
                    if (_rmbTime <= _tapTime || serving) CmdToss(ray.origin, ray.direction);
                    else CmdShoot(ray.direction, _localCharge);
                }
                _localCharge = 0f;
                SendCharge(0f);
            }

            if (_debugRay) Debug.DrawRay(ray.origin, ray.direction * _range, Color.yellow);
        }

        /// <summary>Растирание специй по рёбрам. true — ЛКМ занята рёбрами (не черпать).</summary>
        private bool RubInput(Camera cam)
        {
            if (_stroke.Active)
            {
                if (!Input.GetMouseButton(0)) { _stroke.End(); return true; }
                if (_stroke.Tick(cam, out float st) && _stroke.Rack != null)
                    CmdRub(_stroke.Rack.NetworkObject, _stroke.Local, (byte)_stroke.Side, st);
                return true;
            }
            if (!Input.GetMouseButtonDown(0)) return false;
            if (_stroke.TryBegin(cam, _range, r => r.Pending(r.UpSide) > 0.01f, out RibsRack aimed, transform))
            {
                if (_log) Debug.Log("[Лопата] растираю специи — держи ЛКМ и води мышью по рёбрам", this);
                return true;
            }
            if (aimed != null)
            {
                if (_log && Time.time >= _rubHintAt)
                {
                    _rubHintAt = Time.time + 2f;
                    Debug.Log("[Лопата] на этой стороне рёбер нет специй — набери «Сухой руб», брось на рёбра (ПКМ), потом ЛКМ — растирать", this);
                }
                return true;
            }
            return false;
        }

        [ServerRpc(RequireOwnership = true)]
        private void CmdRub(NetworkObject rack, Vector3 local, byte side, float stroke)
        {
            if (rack == null) return;
            RibsRack r = rack.GetComponent<RibsRack>();
            if (r == null || (r.transform.position - transform.position).sqrMagnitude > 36f) return;
            r.ServerRubAt(local, side, Mathf.Min(stroke, 0.5f));
        }

        private void LateUpdate()
        {
            if (base.IsOwner)
            {
                bool engaged = _stroke.Active || _plovLocalVessel != null;
                _look.Late(engaged, engaged);
            }
            else if (_plovLocalVessel != null)
            {
                EndPlovInput(false);
                _look.Release();
            }
        }

        /// <summary>Ближайшее под лучом — источник (IScoopSource), из которого можно взять?</summary>
        private NetworkObject FindSource(Ray ray, out Vector3 point)
        {
            point = default;
            // v33d: и зоны-триггеры источников (винт мульчера без коллайдера — у него зона «снять мастерком»)
            int n = Physics.RaycastNonAlloc(ray, _hits, _range, ~0, QueryTriggerInteraction.Collide);
            float best = float.MaxValue;
            RaycastHit nearest = default;
            bool any = false;
            for (int i = 0; i < n; i++)
            {
                RaycastHit h = _hits[i];
                if (h.transform.IsChildOf(transform)) continue;
                if (h.collider.isTrigger && h.collider.GetComponentInParent<IScoopSource>() == null) continue;
                if (h.collider.isTrigger && h.collider.gameObject.layer == 2) continue;                 // щупы руки экскаватора
                if (h.collider.GetComponentInParent<PlayerInteractor>() != null) continue;
                if (h.distance >= best) continue;
                best = h.distance; nearest = h; any = true;
            }
            if (IsEmpty)
            {
                float reach = any ? Mathf.Min(best + .055f, _range) : _range;
                TatinPan edge = TatinPan.AimedEdge(ray, reach, out Vector3 edgePoint);
                if (edge != null)
                {
                    point = edgePoint;
                    return edge.NetworkObject;
                }
            }
            if (!any) return null;
            Cookware vessel = nearest.collider.GetComponentInParent<Cookware>();
            if (vessel != null && IsEmpty &&
                (TatinDough.IsIn(vessel) || (vessel.TryGetComponent(out TatinPan pan) && pan.HasSheet) ||
                 (vessel.TryGetComponent(out ChurrosDoughPot dough) && dough.WantsStir) ||
                 (vessel.TryGetComponent(out ChurrosFinishVat finish) && finish.WantsStir()) ||
                 vessel.HasCookedFries || (vessel.TryGetComponent(out CodOilPan oil) && oil.CanScoopFries)))
            {
                point = nearest.point;
                return vessel.NetworkObject;
            }
            IScoopSource s = nearest.collider.GetComponentInParent<IScoopSource>();
            if (s == null || s.NetworkObject == null) return null;
            if (!s.PeekScoop(out ushort p, out FoodState st) || !CanTake(p, st)) return null;
            point = nearest.point;
            return s.NetworkObject;
        }

        /// <summary>Почему под прицелом нечего черпать — понятной фразой (смотрит лучом без маски).</summary>
        private string WhyNothing(Ray ray)
        {
            int n = Physics.RaycastNonAlloc(ray, _hits, _range, ~0, QueryTriggerInteraction.Collide);
            float best = float.MaxValue;
            string why = null;
            FoodDatabase db = FoodDatabase.Instance;
            for (int i = 0; i < n; i++)
            {
                RaycastHit h = _hits[i];
                if (h.transform.IsChildOf(transform) || h.distance >= best) continue;
                IScoopSource src = h.collider.GetComponentInParent<IScoopSource>();
                FoodHeap heap = h.collider.GetComponentInParent<FoodHeap>();
                Cookware cw = h.collider.GetComponentInParent<Cookware>();
                if (heap == null && cw == null && src == null) continue;
                best = h.distance;
                string layer = LayerMask.LayerToName(h.collider.gameObject.layer);
                bool inMask = (_scoopMask.value & (1 << h.collider.gameObject.layer)) != 0;
                if (src != null)
                {
                    if (!src.PeekScoop(out ushort sp, out FoodState sst)) why = "мешок пустой (или не задан Product у Bulk Sack)";
                    else
                    {
                        ProductDef have = db != null ? db.Get(_loadProduct.Value) : null;
                        why = $"на лопате уже «{(have != null ? have.Title : "другое")}» — сначала выбрось (ПКМ)";
                    }
                }
                else if (!inMask) why = $"«{h.collider.name}» на слое «{layer}» — его нет в Scoop Mask ({LayerMaskNames(_scoopMask)}). Добавь слой или поставь Everything";
                else if (heap != null && !heap.IsSettled) why = "кучка ещё летит/не легла";
                else if (heap != null && !CanTake(heap.ProductId, heap.State))
                {
                    ProductDef have = db != null ? db.Get(_loadProduct.Value) : null;
                    why = $"на лопате уже «{(have != null ? have.Title : "другое")}» — сначала выбрось (ПКМ)";
                }
                else if (cw != null && cw.IsEmpty) why = "тара пустая";
                else why = "цель есть, но не подходит";
            }
            return why ?? $"под прицелом нечего черпать (дальность {_range} м, маска {LayerMaskNames(_scoopMask)}). Наведись на кучку, мешок или тару с содержимым";
        }

        private static string LayerMaskNames(LayerMask m)
        {
            if (m.value == ~0) return "Everything";
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < 32; i++)
                if ((m.value & (1 << i)) != 0) { if (sb.Length > 0) sb.Append(", "); sb.Append(LayerMask.LayerToName(i)); }
            return sb.ToString();
        }

        private void SendCharge(float c)
        {
            byte b = (byte)Mathf.RoundToInt(Mathf.Clamp01(c) * 255f);
            if (Mathf.Abs(b - _sentCharge) < 20 && b != 0 && b != 255) return;
            _sentCharge = b;
            CmdSetCharge(b);
        }

        private NetworkObject FindFryingPan(Ray ray, out Vector3 point)
        {
            point = default;
            if (FriesAssets.Get?.Product == null && ChurrosAssets.Get?.PiecePrefab == null) return null;
            float reach = ToolRay.Reach(_range);
            int count = Physics.RaycastNonAlloc(ray, _hits, reach, ~0, QueryTriggerInteraction.Collide);
            CodOilPan pan = null;
            CodOilPan blockingPan = null;
            float best = float.PositiveInfinity;
            float blocker = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = _hits[i];
                Collider collider = hit.collider;
                if (collider == null || collider.transform.IsChildOf(transform) ||
                    collider.GetComponentInParent<PlayerInteractor>() != null) continue;
                CodOilPan hitPan = collider.GetComponentInParent<CodOilPan>();
                if (hitPan != null && (hitPan.CanScoopFries || hitPan.HasChurros) && hit.distance < best)
                {
                    pan = hitPan;
                    best = hit.distance;
                }
                if (!collider.isTrigger && hit.distance < blocker &&
                    !PotatoChipPiece.IsRawStick(collider.GetComponentInParent<FoodPiece>()))
                {
                    blocker = hit.distance;
                    blockingPan = hitPan;
                }
            }

            if (pan != null && (pan == blockingPan || best <= blocker + .07f))
            {
                point = pan.HasChurros && pan.TryAimChurros(ray, reach, out float oilDepth) ?
                    ray.GetPoint(oilDepth) : ray.GetPoint(best);
                return pan.NetworkObject;
            }

            // The oil mesh has no collider. Check its surface before the rim or floor.
            float surfaceReach = Mathf.Min(reach, blocker + .07f);
            pan = null;
            foreach (Cookware vessel in Cookware.All)
            {
                if (vessel == null || !vessel.TryGetComponent(out CodOilPan candidate)) continue;
                float distance;
                bool aimed = candidate.HasChurros ? candidate.TryAimChurros(ray, surfaceReach, out distance) :
                    candidate.TryAimFries(ray, surfaceReach, out distance);
                if (!aimed) continue;
                surfaceReach = distance;
                pan = candidate;
            }
            if (pan == null) return null;
            point = ray.GetPoint(surfaceReach);
            return pan.NetworkObject;
        }

        private NetworkObject FindScoopTarget(Ray ray, out Vector3 point)
        {
            point = ray.origin + ray.direction * _range;
            // 1) Источник (мешок сахара, муки): первое, во что упёрся луч, — на любом слое.
            NetworkObject src = FindSource(ray, out Vector3 sp);
            if (src != null) { point = sp; return src; }
            int n = Physics.RaycastNonAlloc(ray, _hits, _range, _scoopMask, QueryTriggerInteraction.Collide);
            float best = float.MaxValue;
            NetworkObject found = null;
            for (int i = 0; i < n; i++)
            {
                RaycastHit h = _hits[i];
                if (h.transform.IsChildOf(transform) || h.distance >= best) continue;

                FoodHeap heap = h.collider.GetComponentInParent<FoodHeap>();
                if (heap != null && heap.IsSettled && CanTake(heap.ProductId, heap.State))
                {
                    best = h.distance; found = heap.NetworkObject; point = h.point; continue;
                }
                Cookware cw = h.collider.GetComponentInParent<Cookware>();
                if (cw != null && (!cw.IsEmpty ||
                    (cw.TryGetComponent(out CodOilPan pan) && pan.CanScoopFries)))
                {
                    best = h.distance; found = cw.NetworkObject; point = h.point;
                    // Попали в стенку/коллайдер тары — ямку ставим на поверхность содержимого по лучу.
                    CookwareLiquidVisual lv = cw.GetComponentInChildren<CookwareLiquidVisual>();
                    if (lv != null && lv.TryGetSurfaceY(h.point, out float sy) && Mathf.Abs(ray.direction.y) > 0.05f)
                    {
                        float tt = (sy - ray.origin.y) / ray.direction.y;
                        if (tt > 0f && tt < _range * 1.5f) point = ray.origin + ray.direction * tt;
                    }
                }
            }
            return found;
        }

        private Vector3 AimPoint(Ray ray)
        {
            int n = Physics.RaycastNonAlloc(ray, _hits, _tossMaxDistance, _aimMask, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            Vector3 p = ray.origin + ray.direction * _tossMaxDistance;
            for (int i = 0; i < n; i++)
            {
                if (_hits[i].transform.IsChildOf(transform) || _hits[i].distance >= best) continue;
                best = _hits[i].distance;
                p = _hits[i].point;
            }
            return p;
        }

        private bool CanTake(ushort product, FoodState state) =>
            IsEmpty || (_loadProduct.Value == product && _loadState.Value == (byte)state);

        // ───────────────────────── СЕРВЕР ─────────────────────────

        [ServerRpc(RequireOwnership = true)]
        private void CmdSetCharge(byte c) => _chargeNet.Value = c;

        [ServerRpc(RequireOwnership = true)]
        private void CmdPunctureMilk(NetworkObject target, Vector3 contact)
        {
            if (ServerHolder == null || target == null || (contact - transform.position).sqrMagnitude > (_range + 1.2f) * (_range + 1.2f) ||
                !target.TryGetComponent(out CondensedMilkCan can)) return;
            if (can.ServerTap(contact, false)) RpcScoopMark(target, contact);
            _servingNotice.Value = can.Hint;
        }

        [ServerRpc(RequireOwnership = true)]
        private void CmdScoop(NetworkObject target, Vector3 hitPoint)
        {
            if (target == null) return;
            // Далеко ли: тара может сидеть на чужом корне (ковш экскаватора — корень сетевого объекта
            // у кабины, за метры). Поэтому меряем до горловины тары / точки прицела, а не до корня.
            float lim = _range + 2f;
            Vector3 refPos = target.transform.position;
            Cookware nearCw = CookwareLookup.Of(target, hitPoint);
            if (nearCw != null) refPos = nearCw.MouthPoint;
            Vector3 me = transform.position;
            if ((refPos - me).sqrMagnitude > lim * lim && (hitPoint - me).sqrMagnitude > lim * lim)
            {
                if (_log) Debug.Log($"[Лопата] «{target.name}» слишком далеко ({Vector3.Distance(refPos, me):0.0} м, можно до {lim:0.0}) — подойди ближе", this);
                return;
            }

            if (TryScoopPlov(nearCw)) return;
            if (nearCw != null && IsEmpty && nearCw.TryGetComponent(out ChurrosDoughPot dough) &&
                dough.WantsStir && dough.ServerStir(.35f))
            {
                RpcScoopMark(nearCw.NetworkObject, hitPoint);
                return;
            }
            if (nearCw != null && IsEmpty && nearCw.TryGetComponent(out ChurrosFinishVat finish) &&
                finish.WantsStir() && finish.ServerStir(.35f))
            {
                RpcScoopMark(nearCw.NetworkObject, hitPoint);
                return;
            }
            if (nearCw != null && IsEmpty && nearCw.TryGetComponent(out CodOilPan churrosPan) && churrosPan.HasChurros)
            {
                if (!CanLiftChurros) _servingNotice.Value = "Чуррос из масла вылавливают пустой лопатой.";
                else if (churrosPan.ServerLiftChurro(this, hitPoint, me)) _servingNotice.Value = "";
                return;
            }
            if (nearCw != null && TryScoopFries(nearCw, hitPoint)) return;
            if (nearCw != null && ChurrosServing.Count(nearCw) > 0) return;
            if (HasFriesLoad) return;
            int room = _capacity - _loadCount.Value;
            if (room <= 0) { if (_log) Debug.Log($"[Лопата] полная ({_loadCount.Value}/{_capacity}) — сначала выложи (ПКМ)", this); return; }

            if (nearCw != null && nearCw.TryGetComponent(out TatinPan tart) && tart.HasSheet)
            {
                if (IsEmpty) tart.ServerTuck(hitPoint);
                return;
            }
            if (nearCw != null && IsEmpty && TatinDough.IsIn(nearCw))
            {
                TatinDough.TryDraw(nearCw, nearCw.MouthPoint, transform.position - nearCw.MouthPoint);
                return;
            }

            // Источник (мешок): берём прямо из него, горка в горловине — только вид.
            IScoopSource src = target.GetComponent<IScoopSource>();
            // v25.6b: источник «не даёт» (мульчер без намотки, измельчитель не заклинен) — дальше как обычно (ковш экскаватора — тара)
            if (src != null && src.PeekScoop(out ushort sp, out FoodState sst) && CanTake(sp, sst))
            {
                int got = src.ServerScoop(room, out ushort product, out FoodState state, out byte cook, out byte clean);
                Load(product, state, got, cook, clean);
                return;
            }

            FoodHeap heap = target.GetComponent<FoodHeap>();
            if (heap != null)
            {
                if (!CanTake(heap.ProductId, heap.State)) return;
                ushort product = heap.ProductId;
                FoodState state = heap.State;
                byte cook = heap.Cook, clean = heap.Clean;
                int took = heap.ServerTake(room);
                Load(product, state, took, cook, clean);
                return;
            }

            Cookware cw = nearCw != null ? nearCw : CookwareLookup.Of(target, transform.position);
            if (cw != null)
            {
                SuissaAssets suissa = SuissaAssets.Get;
                if (suissa != null && suissa.In(cw) > 0)
                {
                    for (int i = 0; i < cw.ViewCount; i++)
                    {
                        BagView view = cw.GetView(i);
                        if (!suissa.IsDrink(view.Product) || !CanTake(view.Product, view.State)) continue;
                        int drink = cw.ServerTake(view.Product, room);
                        if (drink > 0)
                        {
                            Load(view.Product, view.State, drink, view.Cook, 100);
                            RpcScoopMark(cw.NetworkObject, hitPoint);
                            return;
                        }
                    }
                }
                // Из тары берём только то, что совпадает с уже набранным.
                int took = cw.ServerTakeTop(room, out ushort product, out FoodState state, out byte cook);
                if (took <= 0) { if (_log) Debug.Log($"[Лопата] в «{(cw.Def != null ? cw.Def.Title : cw.name)}» нечего взять сверху", this); return; }
                // Жидкость (молоко, вода, сливки) лопатой не черпается — вернуть. Сметана и масло — можно.
                FoodDatabase sdb = FoodDatabase.Instance;
                ProductDef took_d = sdb != null ? sdb.Get(product) : null;
                if (took_d != null && took_d.Solid)
                {
                    cw.ServerAddPinch(product, state, took, cook, false);
                    if (_log) Debug.Log($"[Лопата] «{took_d.Title}» застыло — мастерком не взять", this);
                    return;
                }
                if (FoodHeapLook.IsLiquid(sdb != null ? sdb.Get(product) : null, state))
                {
                    cw.ServerAddPinch(product, state, took, cook, false);
                    if (_log) Debug.Log("[Лопата] жидкость лопатой не черпается — возьми ведро или ковш", this);
                    return;
                }
                if (!CanTake(product, state))
                {
                    cw.ServerAddPinch(product, state, took, cook, false);   // не то — вернуть (не через перелив)
                    if (_log) Debug.Log("[Лопата] в лопате уже другое — сначала высыпь", this);
                    return;
                }
                Load(product, state, took, cook, 100);
                RpcScoopMark(target, hitPoint);
            }
        }

        /// <summary>След от мастерка в пасте (ямка с валиком) — у всех. Только вид.</summary>
        [ObserversRpc]
        private void RpcScoopMark(NetworkObject target, Vector3 point)
        {
            if (target == null) return;
            CookwareLiquidVisual lv = target.GetComponentInChildren<CookwareLiquidVisual>();
            if (lv != null) lv.Dent(point);
        }

        private bool TryScoopFries(Cookware vessel, Vector3 hitPoint)
        {
            bool fromOil = vessel.TryGetComponent(out CodOilPan pan) && pan.CanScoopFries;
            if (!fromOil && !vessel.HasCookedFries) return false;
            if (!IsEmpty) return true;
            ushort product;
            FoodState state;
            byte cook;
            bool taken = fromOil
                ? pan.ServerScoopFries(out product, out state, out cook)
                : vessel.ServerTakeFries(out product, out state, out cook);
            if (taken)
            {
                Load(product, state, FriesRecipe.SticksPerShovel, cook, 100);
                RpcScoopMark(vessel.NetworkObject, hitPoint);
            }
            return true;
        }

        private void Load(ushort product, FoodState state, int count, byte cook, byte clean)
        {
            if (count <= 0) return;
            _servingNotice.Value = "";
            int before = _loadCount.Value;
            int total = before + count;
            _loadProduct.Value = product;
            _loadState.Value = (byte)state;
            _loadCook.Value = (byte)((_loadCook.Value * before + cook * count) / total);
            _loadClean.Value = (byte)((_loadClean.Value * before + clean * count) / Mathf.Max(1, total));
            _loadCount.Value = (byte)Mathf.Min(255, total);
            if (_log) Debug.Log($"[Лопата] зачерпнула +{count} · в лопате {_loadCount.Value}/{_capacity}", this);
        }

        /// <summary>
        /// Короткий бросок — ПО ЛУЧУ ИЗ КАМЕРЫ, без летящей кучки: что под прицелом,
        /// туда и попало мгновенно.
        ///   • тара (ведро, банка, кастрюля — любой её коллайдер) — содержимое сыплется
        ///     прямо в неё, ничего не сбивая; не влезло — остаётся на лопате;
        ///   • пол или что угодно другое — ложится кучкой в точке (к соседней такой же
        ///     подсыпается), кучку на лету уже не толкнуть и не уронить на ведро.
        /// Рогатка (ПКМ удерживать) по-прежнему стреляет физической кучкой.
        /// </summary>
        [ServerRpc(RequireOwnership = true)]
        private void CmdToss(Vector3 origin, Vector3 dir)
        {
            if (IsEmpty || dir.sqrMagnitude < 1e-6f) return;
            dir.Normalize();
            Vector3 from = LaunchPoint();
            Ray ray = new Ray(origin, dir);
            if (TryTossChurros(ray, from) || TryTossOnServingPlate(ray, from)) return;
            int n = Physics.RaycastNonAlloc(ray, _hits, _tossMaxDistance, _aimMask, QueryTriggerInteraction.Collide);
            float best = float.MaxValue;
            RaycastHit hit = default;
            bool any = false;
            for (int i = 0; i < n; i++)
            {
                RaycastHit h = _hits[i];
                if (h.transform.IsChildOf(transform) || h.distance >= best) continue;
                if (h.collider.GetComponentInParent<PlayerInteractor>() != null) continue;
                // мелкие триггеры без смысла (зоны) пропускаем; триггер тары (Receive) — считаем
                if (h.collider.isTrigger && h.collider.GetComponentInParent<Cookware>() == null) continue;
                // кучки на полу — не преграда, бросок ложится рядом/в них
                best = h.distance; hit = h; any = true;
            }
            Vector3 point = any ? hit.point : origin + dir * _tossMaxDistance;
            Vector3 normal = any ? hit.normal : Vector3.up;

            ushort product = _loadProduct.Value;
            FoodState state = (FoodState)_loadState.Value;
            int count = _loadCount.Value;
            byte cook = _loadCook.Value, clean = _loadClean.Value;
            Color tint = FoodColors.Of(FoodDatabase.Instance != null ? FoodDatabase.Instance.Get(product) : null, state);
            if (HasPlovLoad)
            {
                Cookware plate = FishServingPlate.Aim(ray, _tossMaxDistance, transform);
                TryServePlov(plate != null ? plate : any ? hit.collider.GetComponentInParent<Cookware>() : null, from, tint);
                return;
            }

            if (HasFriesLoad)
            {
                Cookware tray = any ? FriesRecipe.AimedVessel(hit.collider) : null;
                TossFries(tray, from, tint);
                return;
            }

            // Рёбра (и всё, что принимает мастерок): специи — горкой на мясо
            IScoopReceiver rcv = any ? hit.collider.GetComponentInParent<IScoopReceiver>() : null;
            if (rcv != null)
            {
                int took = rcv.ServerReceiveScoop(product, state, count, point, normal, out string why);
                if (took <= 0)
                {
                    if (_log && !string.IsNullOrEmpty(why)) Debug.Log($"[Лопата] {why}", this);
                    return;
                }
                int left = Mathf.Max(0, count - took);
                if (left > 0 && HeapPrefab is FoodHeap excessPrefab)
                {
                    var excess = FoodHeap.ServerDropOnFloor(excessPrefab, product, state, left, cook, clean,
                        point + normal * 0.02f, 0.2f, ~0);
                    if (excess != null && excess.IsSpawned) left = 0;
                }
                _loadCount.Value = (byte)left;
                if (left <= 0) { _loadClean.Value = 100; _loadCook.Value = 0; }
                RpcTossFx(from, point, tint, false);
                if (_log) Debug.Log($"[Лопата] на рёбра: {took} порц.", this);
                return;
            }

            Cookware cw = any ? hit.collider.GetComponentInParent<Cookware>() : null;
            bool salt = CodAssets.Get?.Salt?.Id == product;
            SuissaAssets suissa = SuissaAssets.Get;
            bool servingSuissa = suissa != null && (suissa.IsDrink(product) || product == suissa.Ice.Id);
            if (cw == null && any && salt) cw = FriesRecipe.AimedVessel(hit.collider);
            if (cw == null && any && servingSuissa)
            {
                Cookware candidate = CookwareLookup.Of(hit.collider.GetComponentInParent<NetworkObject>(), point);
                if (candidate != null && (candidate.MouthPoint - point).sqrMagnitude <= 1f) cw = candidate;
            }
            if (cw != null)
            {
                if (servingSuissa && SuissaAssets.IsCup(cw))
                {
                    int drink = suissa.In(cw);
                    int ice = cw.CountOf(suissa.Ice.Id);
                    bool addingIce = product == suissa.Ice.Id;
                    if (cw.TotalCount != drink + ice)
                    {
                        _servingNotice.Value = "Нужен чистый стакан.";
                        return;
                    }
                    if (addingIce && drink < SuissaAssets.CupPortions)
                    {
                        _servingNotice.Value = "Сначала налей 4 порции лимонада.";
                        return;
                    }
                    int amount = Mathf.Min(count, addingIce ? Mathf.Max(0, 2 - ice) : SuissaAssets.CupPortions - drink);
                    if (amount <= 0)
                    {
                        _servingNotice.Value = addingIce ? "В стакане уже есть лёд." : "Стакан налит. Добавь лёд.";
                        return;
                    }
                    int served = cw.ServerAddPinch(product, state, amount, cook, false);
                    _loadCount.Value = (byte)(count - served);
                    if (IsEmpty) { _loadClean.Value = 100; _loadCook.Value = 0; }
                    _servingNotice.Value = "";
                    if (addingIce) RpcTossFx(from, cw.MouthPoint, tint, true);
                    else RpcSmallPour(from, cw.MouthPoint, tint);
                    return;
                }
                bool seasonFries = salt && FriesServingPortion.On(cw) != null;
                if (seasonFries && cw.TryGetComponent(out KroshkaPlate serving) && serving.InUse) return;
                int put = cw.ServerAddContent(product, state, count, cook, spillOverflow: true);
                if (put <= 0)
                {
                    if (_log) Debug.Log($"[Лопата] «{(cw.Def != null ? cw.Def.Title : cw.name)}» полная — не влезло", this);
                    return;
                }
                if (put < count) cw.ServerSpillOver(product, state, count - put, cook);
                _loadCount.Value = 0;
                _loadClean.Value = 100;
                _loadCook.Value = 0;
                cw.ServerAgitate(0.1f);
                if (suissa != null && suissa.IsDrink(product)) RpcSmallPour(from, cw.MouthPoint, tint);
                else RpcTossFx(from, cw.MouthPoint, tint, true);
                if (_log) Debug.Log($"[Лопата] бросок в «{(cw.Def != null ? cw.Def.Title : cw.name)}»: {put} порц.", this);
                return;
            }

            // Кубик бисквита — снова кубиком, а не кучкой крошек
            if (SpongePiece.ServerDropAsPiece(product, state, count, cook, clean, point + normal * 0.02f, this))
            {
                _loadCount.Value = 0; _loadClean.Value = 100; _loadCook.Value = 0;
                RpcTossFx(from, point, tint, false);
                if (_log) Debug.Log($"[Лопата] кубик положен: {count} шт.", this);
                return;
            }

            // На пол/в стену: кучка в точке попадания.
            FoodHeap prefab = HeapPrefab;
            if (prefab == null)
            {
                Debug.LogError("[Лопата] не назначен Heap Prefab (и ни у одной тары нет Spill Heap Prefab) — перетащи truha", this);
                return;
            }
            Vector3 drop = point + normal * 0.02f;
            FoodHeap.ServerDropOnFloor(prefab, product, state, count, cook, clean, drop, 0.2f, ~0);
            _loadCount.Value = 0; _loadClean.Value = 100; _loadCook.Value = 0;
            RpcTossFx(from, drop, tint, false);
            if (_log) Debug.Log($"[Лопата] бросок на пол: {count} порц.", this);
        }

        private bool TryTossChurros(Ray ray, Vector3 from)
        {
            if (!HasChurrosCondiment || ServerHolder == null ||
                !((ray.origin - ServerHolder.transform.position).sqrMagnitude <= 16f)) return false;
            Cookware plate = FishServingPlate.Aim(ray, _tossMaxDistance, transform, forChurros: true);
            if (plate == null) return false;
            int put = ChurrosServing.ServerTop(plate, _loadProduct.Value, _loadCount.Value, _loadCook.Value, out string issue);
            _servingNotice.Value = issue ?? "";
            if (put > 0)
            {
                _loadCount.Value -= (byte)put;
                FoodState state = (FoodState)_loadState.Value;
                ProductDef product = FoodDatabase.Instance != null ? FoodDatabase.Instance.Get(_loadProduct.Value) : null;
                if (ChurrosFinishAssets.Get?.OwnsDip(_loadProduct.Value) == true)
                    RpcSmallPour(from, plate.MouthPoint, new Color(.41f, .22f, .13f, 1f));
                else RpcTossFx(from, plate.MouthPoint, FoodColors.Of(product, state), true);
                if (IsEmpty) { _loadClean.Value = 100; _loadCook.Value = 0; }
            }
            return true;
        }

        [ObserversRpc]
        private void RpcSmallPour(Vector3 from, Vector3 to, Color color)
        {
            Vector3 direction = to - from;
            if (direction.sqrMagnitude < .0001f) return;
            direction.Normalize();
            for (int i = 1; i <= 4; i++)
                LiquidFx.Splash(Vector3.Lerp(from, to, i / 5f), direction, color, 2, .027f, 1.15f);
            LiquidFx.Splash(to + Vector3.up * .016f, Vector3.up, color, 4, .024f, .7f);
        }

        private bool TryTossOnServingPlate(Ray ray, Vector3 from)
        {
            if ((!HasFriesLoad && !HasServingSalt) || ServerHolder == null ||
                (ray.origin - ServerHolder.transform.position).sqrMagnitude > 16f) return false;
            Cookware plate = FishServingPlate.Aim(ray, _tossMaxDistance, transform);
            if (plate == null) return false;

            var db = FoodDatabase.Instance;
            ProductDef product = db != null ? db.Get(_loadProduct.Value) : null;
            Color tint = FoodColors.Of(product, (FoodState)_loadState.Value);
            if (HasFriesLoad) TossFries(plate, from, tint);
            else
            {
                string issue = FishServingPlate.PlacementIssue(plate);
                if (issue == null && FriesServingPortion.On(plate) == null) issue = "Сначала положи фри на тарелку.";
                if (issue == null)
                {
                    int put = plate.ServerAddPinch(_loadProduct.Value, (FoodState)_loadState.Value, _loadCount.Value, _loadCook.Value);
                    _loadCount.Value -= (byte)put;
                    if (IsEmpty) { _loadClean.Value = 100; _loadCook.Value = 0; }
                    RpcTossFx(from, plate.MouthPoint, tint, true);
                }
                _servingNotice.Value = issue ?? "";
            }
            return true;
        }

        private void TossFries(Cookware vessel, Vector3 from, Color color)
        {
            if (vessel == null || !vessel.IsServerInitialized || _loadCount.Value != FriesRecipe.SticksPerShovel)
            {
                _servingNotice.Value = "Наведи лопату на обеденную тарелку или чистую тару.";
                return;
            }
            if (vessel.TryGetComponent(out PotLidSocket lid) && lid.HasLid)
            {
                _servingNotice.Value = "Сначала сними крышку.";
                return;
            }

            FoodState state = (FoodState)_loadState.Value;
            if (CodFillet.IsServingPlate(vessel))
            {
                string issue = FriesServingPortion.TryServe(vessel, state, _loadCook.Value);
                if (issue != null)
                {
                    _servingNotice.Value = issue;
                    return;
                }
            }
            else
            {
                if (vessel.GetComponent<CodOilPan>() != null || vessel.FreeSpace < FriesRecipe.SticksPerShovel ||
                    vessel.HasLoosePieces || vessel.TotalCount != vessel.CountOf(_loadProduct.Value))
                {
                    _servingNotice.Value = "Нужна чистая тара с местом для шести брусков.";
                    return;
                }
                int put = vessel.ServerAddContent(_loadProduct.Value, state, _loadCount.Value, _loadCook.Value, false);
                if (put != FriesRecipe.SticksPerShovel) return;
            }

            _servingNotice.Value = "";
            _loadCount.Value = 0;
            _loadClean.Value = 100;
            _loadCook.Value = 0;
            RpcTossFx(from, vessel.MouthPoint, color, true);
        }

        /// <summary>Струйка или облачко от лопаты к точке.</summary>
        [ObserversRpc]
        private void RpcTossFx(Vector3 from, Vector3 to, Color color, bool intoCookware)
        {
            Vector3 d = to - from;
            float len = d.magnitude;
            if (len < 0.01f) return;
            Vector3 dir = d / len;
            Color c2 = Color.Lerp(color, Color.white, 0.35f);
            // горсть летит по лучу: несколько пачек крупинок вдоль линии, мгновенно
            int steps = Mathf.Clamp(Mathf.RoundToInt(len / 0.25f), 2, 10);
            for (int i = 0; i < steps; i++)
            {
                Vector3 at = from + dir * (len * (i + 0.5f) / steps);
                CCRuntimeParticles.Burst(at, dir, color, c2, 4, CCRuntimeParticles.Look.Dust.Scaled(0.3f));
            }
            Vector3 up = intoCookware ? Vector3.up : Vector3.up;
            CCRuntimeParticles.Burst(to, up, color, c2, 14, CCRuntimeParticles.Look.Dust.Scaled(0.55f));
            if (intoCookware)
                foreach (Cookware cw in Cookware.All)
                {
                    if (cw == null || Vector3.Distance(cw.MouthPoint, to) > 0.05f) continue;
                    CookwareLiquidVisual lv = cw.GetComponentInChildren<CookwareLiquidVisual>();
                    if (lv != null) lv.Ripple(to);
                    break;
                }
        }

        /// <summary>Выстрел из «рогатки»: по направлению прицела с силой натяжения.</summary>
        [ServerRpc(RequireOwnership = true)]
        private void CmdShoot(Vector3 dir, float charge)
        {
            _chargeNet.Value = 0;
            if (IsEmpty) return;
            float speed = Mathf.Lerp(_shotSpeed.x, _shotSpeed.y, Mathf.Clamp01(charge));
            Vector3 v = dir.normalized * speed + Vector3.up * 0.8f;
            Throw(LaunchPoint(), v);
            if (_log) Debug.Log($"[Лопата] выстрел, сила {Mathf.RoundToInt(charge * 100f)}%", this);
        }

        private Vector3 LaunchPoint() => (_blade != null ? _blade.position : transform.position) + Vector3.up * 0.05f;

        private void Throw(Vector3 from, Vector3 velocity)
        {
            if (HasFriesLoad) return;
            // кубик бисквита из рогатки — летит кубиком (на тарелку попадёт — тарелка проглотит)
            if (SpongePiece.TryGetPrefab(_loadProduct.Value, out GameObject piecePrefab))
            {
                FoodDatabase pdb = FoodDatabase.Instance;
                ProductDef pd = pdb != null ? pdb.Get(_loadProduct.Value) : null;
                for (int i = 0; i < _loadCount.Value; i++)
                {
                    GameObject go = Instantiate(piecePrefab, from + Vector3.up * (0.1f * i), Quaternion.identity);
                    FoodPiece fp = go.GetComponent<FoodPiece>();
                    if (fp != null) fp.ServerPreset(pd, (FoodState)_loadState.Value, _loadClean.Value, _loadCook.Value, 100);
                    base.Spawn(go);
                    Rigidbody prb = go.GetComponent<Rigidbody>();
                    if (prb != null) prb.linearVelocity = velocity;
                }
                _loadCount.Value = 0; _loadClean.Value = 100; _loadCook.Value = 0;
                return;
            }
            FoodHeap prefab = HeapPrefab;
            if (prefab == null)
            {
                Debug.LogError("[Лопата] не назначен Heap Prefab (и ни у одной тары нет Spill Heap Prefab) — перетащи truha", this);
                return;
            }
            FoodHeap heap = Instantiate(prefab, from, Quaternion.identity);
            heap.ServerPreset(_loadProduct.Value, (FoodState)_loadState.Value, _loadCount.Value,
                              _loadCook.Value, _loadClean.Value);
            base.Spawn(heap.gameObject);
            heap.ServerLaunch(velocity);

            _loadCount.Value = 0;
            _loadClean.Value = 100;
            _loadCook.Value = 0;
        }

        // ───────────────────────── РУКА ─────────────────────────

        public override void ServerOnDrop(PlayerHand hand, Vector3 tossDirection, float force = 0f)
        {
            _chargeNet.Value = 0;
            _plovVessel.Value = null;
            EndPlovInput(false);
            _servingNotice.Value = "";
            _look.Release();
            base.ServerOnDrop(hand, tossDirection, force);
        }

        public override void UpdateHeldPose(Transform handAnchor)
        {
            _look.Pose(handAnchor);
            // Базовая поза в руке — от PickupItem (его Hold Offset), к ней — наше движение.
            base.UpdateHeldPose(handAnchor);
            if (SetPlovPose(handAnchor)) return;
            if (_stroke.Active) { _stroke.Pose(transform, 0.04f); return; }   // растираешь — мастерок по мясу
            Vector3 pos = transform.position;
            Quaternion rot = transform.rotation;
            // Рогатка: лопата оттягивается назад и чуть вверх, дрожит на полном натяжении.
            if (_shownCharge > 0.001f)
            {
                pos += handAnchor.rotation * (Vector3.back * _pullBack + Vector3.up * _pullBack * 0.3f) * _shownCharge;
                if (_shownCharge > 0.85f) pos += Random.insideUnitSphere * 0.006f;
                rot *= Quaternion.Euler(-25f * _shownCharge, 0f, 0f);
            }
            transform.SetPositionAndRotation(pos, rot);
        }
    }

    /// <summary>
    /// ИСТОЧНИК, из которого черпают лопатой/мастерком: мешок сахара, муки, соли.
    /// Навёлся на любой его коллайдер — ЛКМ, набрал. Бесконечный или с запасом — решает он сам.
    /// </summary>
    public interface IScoopSource
    {
        NetworkObject NetworkObject { get; }
        /// <summary>Что даст (и есть ли что). Клиент и сервер.</summary>
        bool PeekScoop(out ushort product, out FoodState state);
        /// <summary>Взять до max порций. Только сервер.</summary>
        int ServerScoop(int max, out ushort product, out FoodState state, out byte cook, out byte clean);
    }
}
