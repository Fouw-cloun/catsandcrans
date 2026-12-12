using System.Collections.Generic;
using CatCooks.Food.Tools;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food
{
    [RequireComponent(typeof(FoodPiece), typeof(BoxCollider))]
    public sealed class ChurroPieceLook : NetworkBehaviour, IFoodPutHandler, IFoodSecondaryHandler
    {
        [SerializeField] private MeshFilter _model;
        [SerializeField] private MeshRenderer _renderer;
        private readonly SyncVar<ushort> _look = new(0);
        private readonly SyncVar<NetworkObject> _plate = new(null);
        private readonly SyncVar<Vector3> _localPosition = new(Vector3.zero);
        private readonly SyncVar<Quaternion> _localRotation = new(Quaternion.identity);
        private readonly SyncVar<float> _plateScale = new(1f);
        private readonly SyncVar<byte> _slot = new(0);
        private ushort _initialLook;
        private FoodPiece _food;
        private BoxCollider _box;
        private Rigidbody _body;
        private Cookware _vessel;
        private MeshRenderer _sauceView;
        private readonly List<Collider> _plateContacts = new();
        private MaterialPropertyBlock _garnish;
        private bool _wasPlated;
        private bool _plateWasHeld;
        private bool _plateContactsReady;
        private bool _wasSugared;
        private int _dipAmount;
        private float _shownDip;
        private float _drawScale;

        internal static readonly List<ChurroPieceLook> All = new();
        internal NetworkObject Plate => _plate.Value;
        internal int Slot => _slot.Value;
        internal FoodPiece Piece => _food;

        private void Awake()
        {
            _food = GetComponent<FoodPiece>();
            _box = GetComponent<BoxCollider>();
            _body = GetComponent<Rigidbody>();
        }

        private void OnEnable() => All.Add(this);
        private void OnDisable() { All.Remove(this); ClearPlateContacts(); HideSauce(); }
        private void OnDestroy() { if (_sauceView != null) Destroy(_sauceView.gameObject); }

        internal void Preset(byte shape, byte length)
        {
            _initialLook = (ushort)((length << 8) | shape);
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            _look.Value = _initialLook;
            Apply();
        }

        public override void OnStartClient()
        {
            base.OnStartClient();
            _look.OnChange += LookChanged;
            _food.StateChanged += StateChanged;
            Apply();
        }

        public override void OnStopClient()
        {
            _food.StateChanged -= StateChanged;
            _look.OnChange -= LookChanged;
            HideSauce();
            base.OnStopClient();
        }

        private void LookChanged(ushort before, ushort after, bool asServer)
        {
            if (!asServer) Apply();
        }
        private void StateChanged(FoodState before, FoodState after) => Apply();

        private void Apply()
        {
            ChurrosAssets assets = ChurrosAssets.Get;
            if (assets == null || _model == null || _renderer == null) return;
            Mesh mesh = assets.MeshFor((byte)(_look.Value & 255));
            if (mesh == null) return;
            float length = ChurrosAssets.LengthScale((byte)(_look.Value >> 8));
            _drawScale = _plate.Value != null ? _plateScale.Value : 1f;
            _wasSugared = _vessel != null && ChurrosServing.SugarOn(_vessel) > 0;
            _dipAmount = ChurrosServing.DipOn(_vessel);
            Vector3 stretch = Stretch(length, _drawScale, _plate.Value != null);
            _model.sharedMesh = mesh;
            _model.transform.localScale = stretch;
            var finish = ChurrosFinishAssets.Get;
            Material baked = assets.Paint(_food.State);
            bool garnish = (_wasSugared || _dipAmount > 0) && finish?.SugarCrust != null && baked != null;
            _renderer.sharedMaterial = garnish ? finish.SugarCrust : baked;
            if (garnish)
            {
                _garnish ??= new MaterialPropertyBlock();
                Texture crust = baked.HasProperty("_BaseMap") ? baked.GetTexture("_BaseMap") : null;
                _garnish.SetTexture("_BaseMap", crust != null ? crust : Texture2D.whiteTexture);
                _garnish.SetFloat("_CinnamonSugar", _wasSugared ? 1f : 0f);
                _garnish.SetFloat("_ChocolateDrizzle", _shownDip);
                _renderer.SetPropertyBlock(_garnish);
            }
            else if (_garnish != null) _renderer.SetPropertyBlock(null);
            _box.center = Vector3.Scale(mesh.bounds.center, stretch);
            _box.size = Vector3.Scale(mesh.bounds.size, stretch);
        }

        private static Vector3 Stretch(float length, float size, bool plated) =>
            new Vector3(length, plated ? 1.28f : 1f, length) * size;

        public bool ServerHandlePut(Cookware vessel, out bool put)
        {
            put = false;
            if (ChurrosFinishAssets.Get == null) return false;
            if (Plate != null) { put = vessel != null && vessel.NetworkObject == Plate; return true; }
            if (!ChurrosServing.IsPlate(vessel)) return false;
            if (_food.IsHeld || _food.IsConsumed || !IsServerInitialized) return true;
            int free = ChurrosServing.FreeSlot(vessel);
            if (free < 0 || ChurrosServing.PlacementIssue(vessel) != null) return true;
            Place(vessel, free);
            put = true;
            return true;
        }

        public bool ServerHandleSecondary(FoodPiece piece, UseContext ctx)
        {
            if (!IsServerInitialized || ChurrosFinishAssets.Get == null || piece != _food ||
                ctx.Hand == null || ctx.Hand.HeldItem != _food ||
                !((ctx.Origin - ctx.Hand.transform.position).sqrMagnitude <= 16f) ||
                ctx.Direction.sqrMagnitude < .01f) return false;
            Cookware vessel = FishServingPlate.Aim(new Ray(ctx.Origin, ctx.Direction.normalized), 4.5f,
                transform, forChurros: true);
            if (vessel == null) return false;
            int free = ChurrosServing.FreeSlot(vessel);
            if (free < 0 || ChurrosServing.PlacementIssue(vessel) != null) return true;
            ctx.Hand.ServerDrop(Vector3.zero, 0f);
            if (!_food.IsHeld) Place(vessel, free);
            return true;
        }

        private void Place(Cookware vessel, int slot)
        {
            Cookware former = _vessel;
            KroshkaPlate layout = KroshkaPlate.GetOrAdd(vessel);
            Quaternion frame = layout.ServingRotation();
            float radius = layout.Radius();
            bool besideSauce = slot == 2;
            Vector3 offset = (besideSauce ? new Vector3(.43f, 0f, -.21f) :
                new Vector3(-.22f, 0f, slot == 0 ? -.32f : .32f)) * radius;
            Vector3 surface = layout.Surface(layout.Center() + frame * offset);
            float angle = besideSauce ? 85f : slot == 0 ? 5f : -5f;
            Quaternion rotation = frame * Quaternion.Euler(0f, angle, 0f);
            Mesh mesh = ChurrosAssets.Get?.MeshFor((byte)(_look.Value & 255));
            Bounds bounds = mesh != null ? mesh.bounds : new Bounds(Vector3.zero, new Vector3(.9f, .15f, .3f));
            float length = ChurrosAssets.LengthScale((byte)(_look.Value >> 8));
            float tilt = angle * Mathf.Deg2Rad;
            float xSpan = (Mathf.Abs(Mathf.Cos(tilt)) * bounds.size.x + Mathf.Abs(Mathf.Sin(tilt)) * bounds.size.z) * length;
            float zSpan = (Mathf.Abs(Mathf.Sin(tilt)) * bounds.size.x + Mathf.Abs(Mathf.Cos(tilt)) * bounds.size.z) * length;
            float scale = Mathf.Min(1.05f, Mathf.Min(radius * (besideSauce ? .44f : .81f) / Mathf.Max(.01f, xSpan),
                radius * (besideSauce ? .69f : .49f) / Mathf.Max(.01f, zSpan)));
            Vector3 bottom = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
            Vector3 at = surface + Vector3.up * .009f - rotation * Vector3.Scale(bottom, Stretch(length, scale, true));
            Transform axes = vessel.NetworkObject.transform;
            _localPosition.Value = axes.InverseTransformPoint(at);
            _localRotation.Value = Quaternion.Inverse(axes.rotation) * rotation;
            _plateScale.Value = scale;
            _slot.Value = (byte)slot;
            _plate.Value = vessel.NetworkObject;
            _vessel = vessel;
            _wasPlated = true;
            _plateWasHeld = false;
            IgnorePlateContacts(vessel);
            if (former != null && former != vessel) ChurrosServing.ClearIfEmpty(former);
            if (NetworkObject != null) NetworkObject.RemoveOwnership();
            if (_body != null)
            {
                if (!_body.isKinematic) { _body.linearVelocity = Vector3.zero; _body.angularVelocity = Vector3.zero; }
                _body.isKinematic = true;
                _body.position = at;
                _body.rotation = rotation;
            }
            transform.SetPositionAndRotation(at, rotation);
            Apply();
        }

        private void LateUpdate()
        {
            NetworkObject plate = _plate.Value;
            bool held = _food.IsHeld || _food.IsHeldNet;
            if (held || plate == null || !plate.IsSpawned)
            {
                if (IsServerInitialized && _wasPlated)
                {
                    Cookware former = _vessel;
                    _plate.Value = null;
                    if (!held && _body != null) _body.isKinematic = false;
                    ChurrosServing.ClearIfEmpty(former);
                }
                if (_wasPlated)
                {
                    ClearPlateContacts();
                    _vessel = null;
                    _wasPlated = false;
                    _shownDip = 0f;
                    Apply();
                }
                HideSauce();
                return;
            }

            if (_vessel == null || _vessel.NetworkObject != plate)
            {
                _vessel = CookwareLookup.Of(plate, transform.position);
                if (_vessel != null) IgnorePlateContacts(_vessel);
            }
            bool plateHeld = plate.TryGetComponent(out InteractableItem carrier) && carrier.IsHeldNet;
            if ((!_plateContactsReady || (_plateWasHeld && !plateHeld)) && !plateHeld && _vessel != null)
                IgnorePlateContacts(_vessel);
            _plateWasHeld = plateHeld;
            _wasPlated = true;
            if (_body != null && !_body.isKinematic) _body.isKinematic = true;
            transform.SetPositionAndRotation(plate.transform.TransformPoint(_localPosition.Value),
                plate.transform.rotation * _localRotation.Value);
            if (!Mathf.Approximately(_drawScale, _plateScale.Value) || _wasSugared != (ChurrosServing.SugarOn(_vessel) > 0) ||
                _dipAmount != ChurrosServing.DipOn(_vessel)) Apply();
            if (!Application.isBatchMode)
            {
                float target = Mathf.Clamp01(_dipAmount / (float)ChurrosServing.DipPerServing);
                if (_garnish != null && _shownDip != target)
                {
                    _shownDip = Mathf.MoveTowards(_shownDip, target, Time.deltaTime * 3.6f);
                    _garnish.SetFloat("_ChocolateDrizzle", _shownDip);
                    if (_wasSugared || _dipAmount > 0) _renderer.SetPropertyBlock(_garnish);
                }
                DrawSauce();
            }
        }

        private void IgnorePlateContacts(Cookware vessel)
        {
            ClearPlateContacts();
            if (_box == null || !_box.enabled || !_box.gameObject.activeInHierarchy) return;
            foreach (Collider surface in vessel.GetComponentsInChildren<Collider>()) IgnoreContact(surface);
            foreach (ChurroPieceLook stick in All)
                if (stick != this && ChurrosServing.Belongs(stick, vessel)) IgnoreContact(stick._box);
            _plateContactsReady = true;
        }

        private void IgnoreContact(Collider other)
        {
            if (_box == null || !_box.enabled || other == null || other == _box || !other.enabled || other.isTrigger ||
                Physics.GetIgnoreCollision(_box, other)) return;
            Physics.IgnoreCollision(_box, other, true);
            _plateContacts.Add(other);
        }

        private void ClearPlateContacts()
        {
            if (_box != null && _box.enabled && _box.gameObject.activeInHierarchy)
                foreach (Collider other in _plateContacts)
                    if (other != null && other.enabled && other.gameObject.activeInHierarchy)
                        Physics.IgnoreCollision(_box, other, false);
            _plateContacts.Clear();
            _plateContactsReady = false;
        }

        private void DrawSauce()
        {
            var assets = ChurrosFinishAssets.Get;
            if (assets?.DipMesh == null || ChurrosServing.DipOn(_vessel) <= 0 || !ChurrosServing.IsFirst(this, _vessel))
            {
                HideSauce();
                return;
            }
            if (_sauceView == null || _sauceView.transform.parent != _vessel.transform)
            {
                if (_sauceView != null) Destroy(_sauceView.gameObject);
                var model = new GameObject("Густой шоколад на тарелке (auto)") { hideFlags = HideFlags.DontSave };
                KroshkaPlate layout = KroshkaPlate.GetOrAdd(_vessel);
                float radius = layout.Radius();
                Quaternion frame = layout.ServingRotation();
                model.transform.SetParent(_vessel.transform, false);
                Vector3 point = layout.Surface(layout.Center() + frame * new Vector3(radius * .43f, 0f, radius * .42f));
                model.transform.SetPositionAndRotation(point + Vector3.up * .010f, frame);
                Vector3 scale = _vessel.transform.lossyScale;
                float size = Mathf.Min(radius * .17f, .34f);
                model.transform.localScale = new Vector3(size / Mathf.Max(.001f, Mathf.Abs(scale.x)),
                    size / Mathf.Max(.001f, Mathf.Abs(scale.y)), size / Mathf.Max(.001f, Mathf.Abs(scale.z)));
                model.AddComponent<MeshFilter>().sharedMesh = assets.DipMesh;
                _sauceView = model.AddComponent<MeshRenderer>();
            }
            Material paint = ChurrosServing.LumpyOn(_vessel) > 0 ? assets.LumpyMaterial : assets.DipMaterial;
            if (_sauceView.sharedMaterial != paint) _sauceView.sharedMaterial = paint;
            _sauceView.enabled = true;
        }

        private void HideSauce()
        {
            if (_sauceView != null) _sauceView.enabled = false;
        }
    }
}
