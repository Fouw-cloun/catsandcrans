using System.Collections.Generic;
using CatCooks.Food.Tools;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food
{
    [DefaultExecutionOrder(120)]
    [RequireComponent(typeof(FoodPiece), typeof(Rigidbody), typeof(BoxCollider))]
    public sealed class CodFillet : NetworkBehaviour, IFoodPutHandler
    {
        private enum Mount : byte { Free, Grip, Dip, Oil, Plate }
        private readonly SyncVar<byte> _mount = new(0), _coat = new(0), _progress = new(0);
        private readonly SyncVar<byte> _stars = new(0);
        private readonly SyncVar<bool> _wet = new(true), _sauced = new(false);
        private readonly SyncVar<NetworkObject> _anchor = new(null);
        private readonly SyncVar<Vector3> _plateLocal = new(Vector3.zero);
        private readonly SyncVar<Quaternion> _plateRotation = new(Quaternion.identity);
        private readonly SyncVar<int> _slot = new(0);
        private FoodPiece _food;
        private Rigidbody _rb;
        private BoxCollider _box;
        private Renderer _renderer;
        private MeshFilter _meshFilter;
        private Mesh _rawMesh;
        private CodBatterVat _vat;
        private float _dry, _cook, _oilStress, _hotOil, _dipDistance, _dipAt, _fxAt = -10f;
        private int _batterGrade = 5, _look = -1;
        private bool _resting;
        private bool _flash;
        private Vector3 _lastDip, _lastTip;
        private Quaternion _dipFacing;
        private TongsItem _gripTool;
        private Vector3 _lastGripTip;
        private Quaternion _gripFacing;
        private float _gripSway;
        private Transform _model;
        private Vector3 _modelRestPosition;
        private Quaternion _modelRestRotation;
        private bool _visualGripPose;
        private float _lastFx;
        private ParticleSystem _drips;
        private static readonly int Sauce = Shader.PropertyToID("_FishSauce");
        private MaterialPropertyBlock _properties;
        internal static readonly List<CodFillet> All = new();
        internal FoodPiece Piece => _food;
        internal byte Stars => (byte)Mathf.Max(0, _stars.Value - (OnPlate && !_sauced.Value ? 1 : 0));
        internal bool HasSauce => _sauced.Value;
        internal bool ReadyToPlate => _progress.Value >= 100;
        internal bool InBatter => _coat.Value == 2;
        internal bool IsWet => _wet.Value;
        internal int OilSlot => _slot.Value;
        internal bool IsInOil(CodOilPan pan) => Place == Mount.Oil && _anchor.Value == pan.NetworkObject;
        private Mount Place => (Mount)_mount.Value;
        internal bool OnPlate => Place == Mount.Plate;
        internal NetworkObject Plate => OnPlate ? _anchor.Value : null;
        internal Cookware HudCookware => (Place == Mount.Oil || Place == Mount.Plate) && _anchor.Value != null ?
            CookwareLookup.Of(_anchor.Value, transform.position) : null;

        private void Awake()
        {
            _food = GetComponent<FoodPiece>();
            _rb = GetComponent<Rigidbody>();
            _box = GetComponent<BoxCollider>();
            _renderer = GetComponentInChildren<MeshRenderer>();
            if (_renderer != null && _renderer.TryGetComponent(out _meshFilter)) _rawMesh = _meshFilter.sharedMesh;
            if (_renderer != null && _renderer.transform != transform)
            {
                _model = _renderer.transform;
                _modelRestPosition = _model.localPosition;
                _modelRestRotation = _model.localRotation;
            }
            RefreshPickup();
        }

        public override void OnStartNetwork()
        {
            base.OnStartNetwork();
            _mount.OnChange += OnHandlingChanged;
            _coat.OnChange += OnHandlingChanged;
            RefreshPickup();
        }

        public override void OnStopNetwork()
        {
            _mount.OnChange -= OnHandlingChanged;
            _coat.OnChange -= OnHandlingChanged;
            base.OnStopNetwork();
        }

        private void OnHandlingChanged(byte previous, byte current, bool asServer) => RefreshPickup();

        private void RefreshPickup() => _food.SetHandPickupAllowed(Place == Mount.Free && _coat.Value == 0);

        private void OnEnable() => All.Add(this);
        private void OnDisable()
        {
            All.Remove(this);
            ResetGripPose();
            if (_drips != null) SafeDestroy.Kill(_drips.gameObject);
            _drips = null;
        }

        public bool ServerHandlePut(Cookware cookware, out bool put)
        {
            // Филе остаётся отдельным предметом. Кляр, масло и подача идут через клещи.
            put = false;
            return true;
        }

        internal bool IsHeldBy(TongsItem tool) => (Place == Mount.Grip || Place == Mount.Dip) &&
            tool != null && _anchor.Value == tool.NetworkObject;

        internal bool ServerGrab(TongsItem tool)
        {
            if (!IsServerInitialized || _food.IsConsumed || _food.IsHeldNet || tool == null ||
                Place == Mount.Grip || Place == Mount.Dip) return false;
            if (OnPlate && Plate != null && Plate.GetComponent<KroshkaPlate>() is KroshkaPlate serving && serving.InUse) return false;
            if (Place == Mount.Oil && OilPan() is CodOilPan pan)
            {
                if (!pan.CanLift) return false;
                pan.ServerRemove(this);
            }
            SetMount(Mount.Grip, tool.NetworkObject);
            return true;
        }

        internal void ServerRelease()
        {
            if (!IsServerInitialized) return;
            if (Place == Mount.Oil) OilPan()?.ServerRemove(this);
            _vat = null;
            _resting = false;
            SetMount(Mount.Free, null);
        }

        private void SetMount(Mount value, NetworkObject anchor)
        {
            bool free = value == Mount.Free;
            if (!_rb.isKinematic)
            {
                _rb.linearVelocity = Vector3.zero;
                _rb.angularVelocity = Vector3.zero;
            }
            _rb.isKinematic = !free;
            _rb.useGravity = free;
            _box.enabled = value != Mount.Grip && value != Mount.Dip;
            _anchor.Value = anchor;
            _mount.Value = (byte)value;
        }

        internal string ServerUseTongs(TongsItem tool, RaycastHit hit, Cookware plate)
        {
            if (!IsHeldBy(tool)) return null;
            if (Place == Mount.Dip)
            {
                _vat = null;
                SetMount(Mount.Grip, tool.NetworkObject);
                return _coat.Value == 2 ? "Филе в кляре." : "Подняли филе до окончания обмакивания.";
            }
            Cookware vessel = FishServingPlate.OnCollider(hit.collider);
            if (plate != null || IsServingPlate(vessel))
                return ServerPlate(plate != null ? plate : vessel);
            if (vessel != null && vessel.TryGetComponent(out CodOilPan pan))
                return pan.ServerAdd(this, out string reason) ? "Филе в масле." : reason;
            if (vessel != null && vessel.TryGetComponent(out CodBatterVat vat))
            {
                if (InBatter) return "Филе уже в кляре · пора переносить в горячее масло.";
                if (_coat.Value != 1) return "Сначала обваляй филе в муке.";
                string problem = vat.DipIssue();
                if (problem != null) return problem;
                _vat = vat;
                _lastDip = vat.DipPoint(hit.point);
                _lastTip = tool.Tip.position;
                _dipFacing = GripFacing(tool, transform.rotation);
                _dipDistance = 0f;
                _dipAt = Time.time;
                SetMount(Mount.Dip, tool.NetworkObject);
                Pose(_lastDip, _dipFacing);
                return null;
            }
            var a = CodAssets.Get;
            int flour = CodAssets.Count(vessel, a?.Flour);
            if (flour > 0)
            {
                if (_coat.Value != 0) return "Филе уже обваляно · перенеси его в кляр или в масло.";
                if (vessel.HasLoosePieces || flour != vessel.TotalCount)
                    return "Для обвалки нужна отдельная тара с чистой сухой мукой.";
                if (flour < CodBatterVat.FlourPerFillet ||
                    vessel.ServerTake(a.Flour.Id, CodBatterVat.FlourPerFillet) != CodBatterVat.FlourPerFillet)
                    return "Муки на обвалку не хватило.";
                _coat.Value = 1;
                return $"Филе в муке · осталось {flour - CodBatterVat.FlourPerFillet} порц. для обвалки.";
            }
            if (hit.collider != null && hit.normal.y > .83f &&
                (hit.rigidbody == null || hit.rigidbody.isKinematic) && vessel == null)
            {
                ServerRelease();
                Vector3 at = hit.point + Vector3.up * .018f;
                Quaternion facing = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
                _rb.position = at;
                _rb.rotation = facing;
                Pose(at, facing);
                _resting = true;
                return "Филе на поверхности.";
            }
            return "Клещами: ЛКМ по муке, кляру, сковороде или тарелке.";
        }


        internal static bool IsServingPlate(Cookware vessel) => FishServingPlate.Accepts(vessel);

        internal static CodFillet On(Cookware plate)
        {
            if (plate == null || plate.NetworkObject == null) return null;
            foreach (CodFillet fish in All)
                if (fish != null && fish.Plate == plate.NetworkObject && fish._food != null && !fish._food.IsConsumed)
                    return fish;
            return null;
        }

        private string ServerPlate(Cookware vessel)
        {
            if (!ReadyToPlate) return "Филе ещё сырое. Его можно дожарить.";
            string issue = FishServingPlate.PlacementIssue(vessel);
            if (issue != null) return issue;
            if (On(vessel) != null) return "На тарелке уже есть филе.";

            var spot = KroshkaPlate.GetOrAdd(vessel);
            Quaternion plateRotation = spot.ServingRotation();
            Quaternion facing = plateRotation * Quaternion.Euler(0f, 90f, 0f);
            Vector3 center = spot.Center() - plateRotation * Vector3.right * (spot.Radius() * .33f);
            Vector3 at = spot.Surface(center) + Vector3.up * .025f;
            _plateLocal.Value = vessel.transform.InverseTransformPoint(at);
            _plateRotation.Value = Quaternion.Inverse(vessel.transform.rotation) * facing;
            SetMount(Mount.Plate, vessel.NetworkObject);
            Pose(at, facing);
            return "Филе на тарелке · сбрызни вустерским соусом.";
        }

        internal static bool ServerSeason(Cookware vessel, ProductDef product, int amount)
        {
            if (amount <= 0 || CodAssets.Get?.Sauce == null || product?.Id != CodAssets.Get.Sauce.Id) return false;
            if (vessel == null || (vessel.TryGetComponent(out KroshkaPlate spot) && spot.InUse)) return false;
            CodFillet fish = On(vessel);
            if (fish == null || !fish.IsServerInitialized) return false;
            fish._sauced.Value = true;
            return true;
        }

        internal void ServerEnterOil(CodOilPan pan, int slot, bool splash)
        {
            _slot.Value = slot;
            _flash |= splash;
            _wet.Value = false;
            SetMount(Mount.Oil, pan.NetworkObject);
            Pose(pan.FloatingPoint(slot), pan.FloatingRotation);
        }

        private CodOilPan OilPan() => _anchor.Value != null ? _anchor.Value.GetComponent<CodOilPan>() : null;

        internal void ServerFry(float temp, float dt)
        {
            if (Place != Mount.Oil || !IsServerInitialized || _food.IsConsumed) return;
            const float readySeconds = 15f;
            float rate = temp >= CodOilPan.TargetFrom ? (temp > 195f ? 1.24f : 1f) :
                temp < 115f ? 0f : Mathf.Lerp(.16f, .96f, Mathf.InverseLerp(115f, CodOilPan.TargetFrom, temp));
            _cook = Mathf.Min(readySeconds * 1.8f, _cook + dt * rate);
            if (temp >= CodOilPan.SmokeTemperature) _hotOil += dt;
            if (temp >= 115f && temp < 160f && _cook < 15f) _oilStress += dt;
            int progress = _hotOil >= 7f ? 180 : Mathf.Min(180, Mathf.FloorToInt(_cook / readySeconds * 100f + .0001f));
            if (_progress.Value != progress) _progress.Value = (byte)progress;
            FoodState state = progress >= 154 ? FoodState.Burnt : progress >= 100 ? FoodState.Fried : FoodState.Undercooked;
            if (_food.State != state) _food.ServerSetProductState(null, state);
            byte stars = (byte)(state == FoodState.Fried ? Mathf.Min(_batterGrade, _oilStress > 4f || _flash || progress > 125 ? 3 : 5) : 0);
            if (_stars.Value != stars) _stars.Value = stars;
        }

        private void OnCollisionEnter(Collision hit)
        {
            if (!IsServerInitialized || Place != Mount.Free) return;
            for (int i = 0; i < hit.contactCount; i++)
                if (hit.GetContact(i).normal.y >= .60f) { _resting = true; break; }
        }

        private void Update()
        {
            if (_food.IsConsumed) return;
            if (IsServerInitialized)
            {
                if (_food.IsHeldNet) _resting = false;
                if (_wet.Value && Place == Mount.Free && _resting && !_rb.isKinematic && _rb.linearVelocity.sqrMagnitude < .35f)
                {
                    _dry += Time.deltaTime;
                    if (_dry >= 3f) _wet.Value = false;
                }
                if (Place != Mount.Free && _anchor.Value == null) ServerRelease();
                if (Place == Mount.Dip) UpdateDip();
            }
            if (!IsClientInitialized || Application.isBatchMode) return;
            bool solid = !_food.IsHeldNet && Place != Mount.Grip && Place != Mount.Dip;
            if (_box.enabled != solid) _box.enabled = solid;
            Draw();
        }

        private void UpdateDip()
        {
            TongsItem tool = _anchor.Value != null ? _anchor.Value.GetComponent<TongsItem>() : null;
            if (tool == null || tool.ServerHolder == null) { ServerRelease(); return; }
            float reach = tool.FishReach + 1.25f;
            if (_vat == null || (_vat.transform.position - tool.ServerHolder.transform.position).sqrMagnitude > reach * reach)
            {
                _vat = null;
                SetMount(Mount.Grip, tool.NetworkObject);
                return;
            }
            Vector3 tip = tool.Tip.position;
            Vector3 motion = Vector3.ProjectOnPlane(tip - _lastTip, Vector3.up);
            Vector3 at = _vat.DipPoint(_lastDip + Vector3.ClampMagnitude(motion, .28f));
            _lastTip = tip;
            _dipDistance += Vector3.ProjectOnPlane(at - _lastDip, Vector3.up).magnitude;
            _lastDip = at;
            _dipFacing = Quaternion.Slerp(_dipFacing, GripFacing(tool, _dipFacing), 1f - Mathf.Exp(-8f * Time.deltaTime));
            Pose(at, _dipFacing);
            if (_coat.Value != 1 || _dipDistance < .43f || Time.time - _dipAt < .65f) return;
            int grade = _vat.ServerDip();
            if (grade == 0) { _vat = null; SetMount(Mount.Grip, tool.NetworkObject); return; }
            _batterGrade = grade;
            _coat.Value = 2;
        }

        private static Quaternion GripFacing(TongsItem tool, Quaternion fallback)
        {
            Vector3 shaft = tool.Tip.position - tool.transform.position;
            if (shaft.sqrMagnitude < .0001f) shaft = tool.transform.forward;
            Vector3 right = Vector3.ProjectOnPlane(shaft.normalized, Vector3.up);
            return right.sqrMagnitude < .05f ? fallback :
                Quaternion.LookRotation(Vector3.Cross(right, Vector3.up), Vector3.up);
        }

        private void FollowGrip(TongsItem tool)
        {
            Vector3 tip = tool.Tip.position;
            bool newGrip = _gripTool != tool;
            Quaternion target = GripFacing(tool, newGrip ? Quaternion.Euler(0, transform.eulerAngles.y, 0) : _gripFacing);
            if (newGrip)
            {
                _gripTool = tool;
                _gripFacing = target;
                _lastGripTip = tip;
                _gripSway = 0f;
            }
            float dt = Mathf.Clamp(Time.deltaTime, .001f, .05f);
            float follow = 1f - Mathf.Exp(-18f * dt);
            Vector3 motion = (tip - _lastGripTip) / dt;
            _lastGripTip = tip;
            _gripFacing = Quaternion.Slerp(_gripFacing, target, follow);
            float sway = Mathf.Clamp(Vector3.Dot(motion, _gripFacing * Vector3.forward) * -.85f, -3f, 3f);
            _gripSway = Mathf.Lerp(_gripSway, sway, follow);
            Quaternion rotation = _gripFacing * Quaternion.Euler(_gripSway, 0f, -5f);
            // The pinched end stays at the tip while the rest of the fillet tilts.
            Vector3 pinch = new Vector3(-.69f, .102f, 0f);
            Vector3 position = tip - rotation * pinch;
            if (IsServerInitialized) Pose(position, rotation);
            else if (_model != null)
            {
                // FishNet owns the root on observers. Only the visible model follows their local tongs pose.
                _model.SetPositionAndRotation(position + rotation * _modelRestPosition, rotation * _modelRestRotation);
                _visualGripPose = true;
            }
        }

        private void ResetGripPose()
        {
            _gripTool = null;
            if (!_visualGripPose) return;
            _visualGripPose = false;
            if (_model == null) return;
            _model.localPosition = _modelRestPosition;
            _model.localRotation = _modelRestRotation;
        }

        private void LateUpdate()
        {
            if (_food.IsConsumed || !(IsClientInitialized || IsServerInitialized)) return;
            NetworkObject anchor = _anchor.Value;
            if (Place == Mount.Grip && anchor != null && anchor.TryGetComponent(out TongsItem tool))
            {
                FollowGrip(tool);
            }
            else
            {
                ResetGripPose();
                if (Place == Mount.Oil && OilPan() is CodOilPan pan)
                {
                    float phase = Time.time * 2.4f + _slot.Value * 2f;
                    Vector3 at = pan.FloatingPoint(_slot.Value) + pan.transform.right * (Mathf.Sin(phase) * .056f) +
                        Vector3.up * (Mathf.Sin(phase * 1.6f) * .018f);
                    Pose(at, pan.FloatingRotation * Quaternion.Euler(0f, Mathf.Sin(phase) * 2f, Mathf.Sin(phase) * 1.6f));
                }
                else if (Place == Mount.Plate && anchor != null)
                    Pose(anchor.transform.TransformPoint(_plateLocal.Value), anchor.transform.rotation * _plateRotation.Value);
            }
            if (IsClientInitialized && !Application.isBatchMode) DrawFx();
        }

        private void Pose(Vector3 position, Quaternion rotation)
        {
            if (IsServerInitialized && _rb.isKinematic) { _rb.position = position; _rb.rotation = rotation; }
            transform.SetPositionAndRotation(position, rotation);
        }

        private void Draw()
        {
            int style = _progress.Value >= 154 ? 4 : _progress.Value >= 66 ? 3 : _coat.Value;
            if (_renderer != null && style != _look && CodAssets.Get?.FilletLooks is Material[] looks && style < looks.Length)
            {
                _look = style;
                _renderer.sharedMaterial = looks[style];
                if (_meshFilter != null && _rawMesh != null)
                    _meshFilter.sharedMesh = style >= 3 ? CodCrustMesh.Shared : _rawMesh;
                _renderer.transform.localScale = style == 2 ? new Vector3(1.052f, 1.25f, 1.075f) : Vector3.one;
            }
            if (_renderer != null && _sauced.Value && _properties == null)
            {
                _properties = new MaterialPropertyBlock();
                _properties.SetFloat(Sauce, 1f);
                _renderer.SetPropertyBlock(_properties);
            }
        }

        private void DrawFx()
        {
            // Keep the drop trail in world space so the drops stay behind when the player walks.
            if (Place == Mount.Dip || Place == Mount.Oil) _fxAt = Time.time;
            bool carrying = Place == Mount.Grip && _progress.Value == 0 && (_wet.Value || InBatter && Time.time < _fxAt + 5.5f);
            CodOilPan pan = Place == Mount.Oil ? OilPan() : null;
            bool sizzling = pan != null && pan.Sizzling;
            if ((carrying || sizzling) && _drips == null)
            {
                _drips = LiquidFx.CreateStream(transform, .027f, .48f);
                if (_drips != null)
                {
                    _drips.transform.SetParent(null, false);
                    _drips.transform.localScale = Vector3.one;
                    var main = _drips.main;
                    main.simulationSpace = ParticleSystemSimulationSpace.World;
                }
            }
            if (_drips != null)
            {
                Color tint = InBatter ? new Color(1f, .89f, .66f) : new Color(.72f, .86f, .91f);
                Transform visual = _model != null ? _model : transform;
                Vector3 at = visual.TransformPoint(new Vector3(.62f, .03f, 0f));
                CCRuntimeParticles.SetStream(_drips, carrying || sizzling, at,
                    sizzling ? Vector3.up : Vector3.down, tint, tint, sizzling ? 22f : 9f, .25f);
            }
            if ((sizzling || Place == Mount.Grip && _progress.Value > 0 && Time.time < _fxAt + 5.5f) &&
                Time.time >= _lastFx)
            {
                _lastFx = Time.time + .21f;
                Transform visual = _model != null ? _model : transform;
                Vector3 edge = visual.TransformPoint(new Vector3(Random.Range(-.57f, .57f), .13f, Random.value < .5f ? -.23f : .23f));
                if (sizzling) pan.Ripple(edge);
                CCRuntimeParticles.Burst(edge + Vector3.up * .12f, Vector3.up,
                    new Color(1f, .94f, .82f, .50f), new Color(.87f, .84f, .78f, .28f), 2,
                    CCRuntimeParticles.Look.Gunk.Scaled(.50f));
            }
        }

        internal string Hint()
        {
            if (Place == Mount.Dip) return _coat.Value == 2 ? "Кляр лёг · ЛКМ поднять" : "Поводи клещами по сторонам · кляр покрывает филе";
            if (OnPlate) return $"Треска в кляре · {Stars}★" + (_sauced.Value ? " · с вустерским соусом" : " · ПКМ бутылкой добавить соус");
            if (Place == Mount.Grip && ReadyToPlate)
                return _progress.Value >= 154 ? "Треска сгорела · ЛКМ клещами выложить на тарелку." :
                    $"Треска готова · {_stars.Value}★ · ЛКМ клещами по тарелке.";
            if (_progress.Value >= 154) return "Треска сгорела · вынь клещами";
            if (Place == Mount.Oil) return "Треска · " + FryStatus() + " · ПКМ клещами вынуть";
            if (_progress.Value > 0)
                return $"Треска · жарка {_progress.Value}% · " + (_stars.Value > 0 ? $"{_stars.Value}★" : "можно дожарить");
            if (_coat.Value == 2) return "Треска в кляре · клещами ЛКМ по сковороде с маслом";
            if (_coat.Value == 1) return "Филе в муке · клещами ЛКМ по кляру";
            if (Place == Mount.Grip) return _wet.Value ? "Мокрое филе · дай стечь на поверхности · ЛКМ по чистой муке" :
                "Сухое филе в клещах · ЛКМ по таре с чистой мукой";
            return _wet.Value ? "Сырое филе · F взять руками · дай стечь на решётке или столе" :
                "Сухое филе · F взять руками · ПКМ клещами взять для обвалки";
        }

        internal string FryStatus() => _progress.Value >= 154 ? "сгорело" :
            _progress.Value >= 100 ? $"готово · {_stars.Value}★" : $"жарится · {_progress.Value}%";
    }
}
