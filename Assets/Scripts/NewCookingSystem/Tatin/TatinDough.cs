using System.Collections.Generic;
using CatCooks.Food.Tools;
using FishNet;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food
{
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer), typeof(BoxCollider))]
    public sealed class TatinDough : PickupItem
    {
        private readonly SyncVar<int> _portions = new(0), _reference = new(1);
        private readonly SyncVar<byte> _pass = new(0), _quality = new(5), _angle = new(0);
        private readonly SyncVar<float> _radius = new(.61f);
        private readonly SyncVar<bool> _onSurface = new(false), _dirty = new(false);
        private readonly SyncVar<ulong> _pressNet = new(0);
        private readonly SyncVar<string> _notice = new(string.Empty);
        private readonly HashSet<RoadRollerVehicle> _ignored = new();
        private const int RollZones = 12;
        private const float Tau = Mathf.PI * 2f;
        private static readonly RaycastHit[] PawHits = new RaycastHit[32];
        private readonly Dictionary<RoadRollerVehicle, (Vector3 Front, Vector3 Rear)> _lastDrum = new();
        private readonly float[] _pressure = new float[RollZones], _visiblePressure = new float[RollZones];
        private readonly TatinArt.SheetBuffers _sheetBuffers = new();
        private static readonly int Motion = Shader.PropertyToID("_DoughMotion");
        private readonly RaycastHit[] _floorHits = new RaycastHit[16];
        private Mesh _mesh;
        private MeshRenderer _renderer;
        private MaterialPropertyBlock _motionBlock;
        private Vector3 _previousPosition, _previousVelocity, _wobble, _wobbleVelocity;
        private float _shapeAt, _impactAt, _impactStrength;
        private bool _motionReady, _motionActive;
        private MeshFilter _filter;
        private BoxCollider _box;
        private Rigidbody _body;
        private float _nextTick, _ignoreAt, _settleAt;
        private int _drawnSignature = int.MinValue;
        private int _initialCount, _initialReference;
        private bool _anchored, _initialDirty;
        private float _initialRadius;
        private byte _initialQuality;

        internal bool ReadyToLay => _pass.Value >= 150;
        internal byte Stars => (byte)Mathf.Max(1, _quality.Value - (_dirty.Value ? 1 : 0));
        internal int Portions => _portions.Value;
        private float Fill => Mathf.Clamp(Portions / (float)Mathf.Max(1, _reference.Value), .022f, 2f);
        private float Spread => Mathf.Sqrt(Mathf.Min(1f, Fill / .90f));
        private float LumpRadius => _radius.Value * .47f * Mathf.Pow(Fill, 1f / 3f);
        private bool IsLump => _pressNet.Value == 0;
        private float RestRadius => LumpRadius * (_onSurface.Value ? 1.16f : 1f);
        private float RestHeight => LumpRadius * (_onSurface.Value ? .70f : 1.62f);
        private float GoalRadius => _radius.Value * 1.18f * Spread;
        private float FinalThickness => Mathf.Max(.034f, _radius.Value * .103f * Fill / (Spread * Spread));
        protected override void Awake()
        {
            base.Awake();
            _filter = GetComponent<MeshFilter>();
            _renderer = GetComponent<MeshRenderer>();
            _box = GetComponent<BoxCollider>();
            _body = GetComponent<Rigidbody>();
            if (_body != null) _body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            _portions.Value = _initialCount;
            _reference.Value = Mathf.Max(1, _initialReference);
            _radius.Value = _initialRadius;
            _quality.Value = _initialQuality;
            _dirty.Value = _initialDirty;
            UpdateShape();
        }

        internal static bool IsDough(ushort product) => TatinAssets.Get?.Dough is ProductDef dough && dough.Id == product;

        internal static bool IsIn(Cookware vessel)
        {
            var a = TatinAssets.Get;
            return a != null && a.Dough != null && TatinRules.Count(vessel, a.Dough) > 0;
        }

        internal static int Handful(int reference) => Mathf.Clamp(Mathf.CeilToInt(reference / 3f), 5, 18);

        internal static bool TryDraw(Cookware vessel, Vector3 at, Vector3 direction) =>
            Extract(vessel, at, direction, null);

        private static bool Extract(Cookware vessel, Vector3 at, Vector3 direction, PlayerHand hand)
        {
            var a = TatinAssets.Get;
            if (a == null || a.Dough == null || a.DoughPrefab == null || !vessel.IsServerInitialized ||
                InstanceFinder.ServerManager == null) return false;
            for (int i = 0; i < vessel.ViewCount; i++)
            {
                BagView view = vessel.GetView(i);
                if (view.Product != a.Dough.Id || view.Count <= 0) continue;
                float r = TatinPan.NearestRadius(at);
                int reference = TatinRules.DoughForCats(TatinRules.Cats());
                bool well=CatCooks.Food.Supply.SupplyDelivery.Instance &&
                    CatCooks.Food.Supply.SupplyDelivery.Instance.WellingtonActive;
                if(well)reference=TatinRules.DoughForCats(12);
                int wanted = hand != null ? Mathf.Min(view.Count,well?reference:Handful(reference)) : view.Count;
                Vector3 flat = Flat(direction);
                Vector3 landing = hand != null ? at + flat * .30f + Vector3.up * .12f
                    : at + flat * Mathf.Max(.22f, r * .50f);
                int take = vessel.ServerTake(a.Dough.Id, wanted);
                if (take <= 0) return false;
                var obj = Spawn(a, landing, Quaternion.LookRotation(flat), take, reference, r, view.Cook);
                if (hand != null) hand.ServerTryHold(obj);
                return true;
            }
            return false;
        }

        private static TatinDough Spawn(TatinAssets assets, Vector3 position, Quaternion rotation,
            int count, int reference, float radius, byte cook, bool dirty = false)
        {
            var dough = Instantiate(assets.DoughPrefab, position, rotation);
            dough._initialCount = count;
            dough._initialReference = reference;
            dough._initialRadius = radius;
            dough._initialQuality = (byte)Mathf.Clamp(Mathf.RoundToInt(cook / 51f), 1, 5);
            dough._initialDirty = dirty;
            InstanceFinder.ServerManager.Spawn(dough.gameObject);
            return dough;
        }

        internal static bool SpillChunk(Cookware vessel, ushort product, int count, byte cook, Vector3 landing)
        {
            var a = TatinAssets.Get;
            if (a?.DoughPrefab == null || !IsDough(product) || count <= 0 || !vessel.IsServerInitialized ||
                InstanceFinder.ServerManager == null) return false;
            Spawn(a, landing + Vector3.up * .05f, Quaternion.identity, count,
                TatinRules.DoughForCats(TatinRules.Cats()), TatinPan.NearestRadius(landing), cook);
            return true;
        }

        internal static bool ServerPawUse(PlayerHand hand, Vector3 origin, Vector3 direction, float reach)
        {
            if (hand == null || hand.HasItem || TatinAssets.Get?.DoughPrefab == null) return false;
            var ray = new Ray(origin, direction);
            int hits = Physics.RaycastNonAlloc(ray, PawHits, reach, ~0, QueryTriggerInteraction.Ignore);
            RaycastHit solid = default;
            float limit = reach;
            for (int i = 0; i < hits; i++)
            {
                RaycastHit hit = PawHits[i];
                if (hit.distance >= limit || hit.collider.GetComponentInParent<PlayerInteractor>() != null) continue;
                solid = hit;
                limit = hit.distance;
            }

            if (TatinPan.ServerPawUse(hand, ray, reach, solid)) return true;
            if (solid.collider != null)
            {
                if (solid.collider.GetComponentInParent<TatinDough>() is TatinDough chunk)
                    return chunk.BreakOrTake(hand, solid.point, -direction);
                Cookware vessel = solid.collider.GetComponentInParent<Cookware>();
                if (vessel != null && IsIn(vessel)) return Extract(vessel, solid.point, -direction, hand);
            }

            Cookware choice = null;
            Vector3 point = default;
            foreach (Cookware vessel in Cookware.All)
            {
                if (vessel == null || !vessel.IsServerInitialized) continue;
                Collider inside = vessel.InsideVolume;
                if (inside == null || !inside.enabled || inside.bounds.SqrDistance(origin) > limit * limit) continue;
                Vector3 contact;
                float distance;
                if (inside.Raycast(ray, out RaycastHit interior, limit + .12f))
                {
                    contact = interior.point;
                    distance = interior.distance;
                }
                else
                {
                    if (!inside.bounds.Contains(origin) || (inside.ClosestPoint(origin) - origin).sqrMagnitude > .0001f) continue;
                    contact = ray.GetPoint(Mathf.Min(limit, .4f));
                    distance = 0f;
                }
                if (!IsIn(vessel)) continue;
                limit = distance;
                choice = vessel;
                point = contact;
            }
            return choice != null && Extract(choice, point, -direction, hand);
        }

        private bool BreakOrTake(PlayerHand hand, Vector3 at, Vector3 direction)
        {
            if (!IsServerInitialized || !CanPickup || PickupLocked || IsHeldNet || Portions <= 0) return false;
            if (!IsLump) return false;
            int size = Handful(_reference.Value);
            if (Portions <= size) return hand.ServerTryHold(this);
            var a = TatinAssets.Get;
            if (a?.DoughPrefab == null || InstanceFinder.ServerManager == null) return false;
            _portions.Value -= size;
            var piece = Spawn(a, at + Flat(direction) * .28f + Vector3.up * .04f, transform.rotation,
                size, _reference.Value, _radius.Value, (byte)(_quality.Value * 51), dirty: _dirty.Value);
            hand.ServerTryHold(piece);
            return true;
        }

        private static Vector3 Flat(Vector3 direction)
        {
            Vector3 flat = Vector3.ProjectOnPlane(direction, Vector3.up);
            return flat.sqrMagnitude > .001f ? flat.normalized : Vector3.forward;
        }

        public override bool ChargedPrimaryUse => false;

        [Server]
        public override void ServerPrimaryUse(UseContext ctx)
        {
            if (ctx.Hand == null || ctx.Hand.HeldItem != this) return;
            Vector3 origin = ctx.Origin;
            if ((origin - ctx.Hand.transform.position).sqrMagnitude > 16f) return;
            Vector3 dir = ctx.Direction.normalized;
            if (dir.sqrMagnitude < .99f) return;
            float distance = float.MaxValue;
            RaycastHit target = default;
            int hitCount = Physics.RaycastNonAlloc(origin, dir, _floorHits, ToolRay.Reach(3f), ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hitCount; i++)
            {
                RaycastHit hit = _floorHits[i];
                if (hit.transform.IsChildOf(transform) || hit.transform.GetComponentInParent<PlayerInteractor>() != null ||
                    hit.distance >= distance) continue;
                distance = hit.distance;
                target = hit;
            }
            if(target.collider && target.collider.GetComponentInParent<WellingtonCut>() is WellingtonCut meat)
            {
                if(!meat.Cover(this)){_notice.Value="Охлади рулет и раскатай пласт 16–30 порций";return;}
                ctx.Hand.ServerDrop(dir,0f);
                NetworkObject.Despawn();
                return;
            }
            if (target.collider != null && target.collider.GetComponentInParent<TatinPan>() is TatinPan pan)
            {
                string reason = pan.ServerLay(this);
                if (reason != null) { _notice.Value = reason; return; }
                ctx.Hand.ServerDrop(dir, 0f);
                NetworkObject.Despawn();
                return;
            }
            bool toss = IsLump;
            ctx.Hand.ServerDrop(dir, 0f);
            if (toss && _body != null && !_body.isKinematic)
            {
                _body.linearVelocity = PhysicsStability.ThrowVelocity(this, ctx.Hand, dir, 4.7f);
                _body.angularVelocity = Vector3.Cross(Vector3.up, dir) * 1.4f;
            }
            _notice.Value = string.Empty;
        }

        private bool TryCombine(TatinDough piece)
        {
            if (TatinAssets.Get?.RollingEnabled != true || !IsServerInitialized || IsHeldNet || !_onSurface.Value ||
                !piece.IsLump || piece.IsHeldNet || piece.Portions <= 0) return false;
            _portions.Value += piece.Portions;
            _quality.Value = (byte)Mathf.Min(_quality.Value, piece._quality.Value);
            _dirty.Value |= piece._dirty.Value;
            ResetRoll();
            _notice.Value = string.Empty;
            PlayImpact(.20f);
            piece._portions.Value = 0;
            piece.NetworkObject.Despawn();
            return true;
        }

        private void OnCollisionEnter(Collision collision)
        {
            if (!IsServerInitialized || IsHeldNet || _anchored || Portions <= 0 || collision.contactCount == 0) return;
            ContactPoint touch = collision.GetContact(0);
            for (int i = 1; i < collision.contactCount; i++)
            {
                ContactPoint other = collision.GetContact(i);
                if (other.normal.y > touch.normal.y) touch = other;
            }
            var sheet = collision.collider.GetComponentInParent<TatinDough>();
            if (sheet != null)
            {
                if (touch.normal.y >= .25f) sheet.TryCombine(this);
                return;
            }
            if (touch.normal.y < .45f || !CanSupport(collision.collider)) return;
            Settle(touch.point, collision.collider, collision.relativeVelocity.magnitude);
        }

        private static bool CanSupport(Collider surface) => surface != null && !surface.isTrigger &&
            surface.GetComponentInParent<RoadRollerVehicle>() == null &&
            surface.GetComponentInParent<TatinDough>() == null &&
            surface.GetComponentInParent<DoughSheet>() == null &&
            (surface.attachedRigidbody == null || surface.attachedRigidbody.isKinematic);

        private void Settle(Vector3 contact, Collider support, float speed)
        {
            Vector3 position = new Vector3(transform.position.x, contact.y + .009f, transform.position.z);
            Quaternion rotation = Quaternion.Euler(0, transform.eulerAngles.y, 0);
            if (_body != null)
            {
                if (!_body.isKinematic)
                {
                    _body.linearVelocity = Vector3.zero;
                    _body.angularVelocity = Vector3.zero;
                }
                _body.position = position;
                _body.rotation = rotation;
                _body.isKinematic = true;
                _body.useGravity = false;
            }
            transform.SetPositionAndRotation(position, rotation);
            _anchored = true;
            _onSurface.Value = true;
            if (!IsWaterproof(support)) _dirty.Value = true;
            PlayImpact(Mathf.Clamp(.10f + speed * .044f, .12f, .38f));
        }

        [ObserversRpc(RunLocally = true)]
        private void PlayImpact(float strength)
        {
            _impactAt = Time.time;
            _impactStrength = strength;
        }

        // PlayerHand releases the item on the server. PickupItem syncs the holder to observers.
        public override void ServerOnDrop(PlayerHand hand, Vector3 direction, float force = 0f)
        {
            base.ServerOnDrop(hand, direction, force);
            _settleAt = Time.time + .10f;
        }

        public override void ServerOnPickup(PlayerHand hand)
        {
            base.ServerOnPickup(hand);
            _onSurface.Value = false;
            _anchored = false;
            _notice.Value = string.Empty;
        }

        private void Update()
        {
            if (NetworkObject == null || !NetworkObject.IsSpawned) return;
            if (IsHeldNet)
            {
                if (_ignored.Count != 0) _ignored.Clear();
                _ignoreAt = 0f;
            }
            else if (_box.enabled && Time.time >= _ignoreAt)
            {
                _ignoreAt = Time.time + .9f;
                foreach (var roller in RoadRollerVehicle.All)
                {
                    if (roller == null || !_ignored.Add(roller)) continue;
                    foreach (Collider col in roller.GetComponentsInChildren<Collider>())
                        if (col != null) Physics.IgnoreCollision(_box, col, true);
                }
            }

            if (IsServerInitialized && Time.time >= _nextTick)
            {
                _nextTick = Time.time + .07f;
                TickRoller();
            }
            UpdateShape();
            Animate();
        }

        private void TickRoller()
        {
            if (IsHeldNet || Portions <= 0 || Time.time < _settleAt)
            {
                _lastDrum.Clear();
                return;
            }

            int hits = Physics.RaycastNonAlloc(transform.position + Vector3.up * .12f, Vector3.down,
                _floorHits, .4f, ~0, QueryTriggerInteraction.Ignore);
            RaycastHit support = default;
            float nearest = float.MaxValue;
            for (int i = 0; i < hits; i++)
            {
                var floor = _floorHits[i];
                if (floor.distance >= nearest || floor.transform.IsChildOf(transform) || !CanSupport(floor.collider)) continue;
                nearest = floor.distance;
                support = floor;
            }
            bool floorFound = support.collider != null && support.normal.y >= .5f && CanSupport(support.collider);
            if (floorFound && !_anchored && (_body == null ||
                (_body.linearVelocity.sqrMagnitude < .35f && _box.bounds.min.y - support.point.y <= .10f)))
                Settle(support.point, support.collider, 0f);
            else if (!floorFound && _anchored)
            {
                _anchored = false;
                _onSurface.Value = false;
                if (_body != null) { _body.isKinematic = false; _body.useGravity = true; }
            }
            if (!_anchored || TatinAssets.Get?.RollingEnabled != true || _pass.Value == 255)
            {
                _lastDrum.Clear();
                return;
            }

            bool changed = false;
            foreach (var roller in RoadRollerVehicle.All)
            {
                if (roller == null || (roller.transform.position - transform.position).sqrMagnitude > 144f) continue;
                bool front = roller.DrumContact(0, out Vector3 g0, out Vector3 axle0);
                bool rear = roller.DrumContact(1, out Vector3 g1, out Vector3 axle1);
                if (_lastDrum.TryGetValue(roller, out var previous))
                {
                    if (front && !roller.DrumJammed(0)) changed |= RollUnderDrum(previous.Front, g0, axle0, roller);
                    if (rear && !roller.DrumJammed(1)) changed |= RollUnderDrum(previous.Rear, g1, axle1, roller);
                }
                _lastDrum[roller] = (g0, g1);
            }
            if (!changed) return;

            ulong packed = 0;
            float sum = 0f;
            bool complete = true;
            for (int i = 0; i < RollZones; i++)
            {
                complete &= _pressure[i] >= .91f;
                sum += _pressure[i];
                packed |= (ulong)Mathf.RoundToInt(_pressure[i] * 31f) << (i * 5);
            }
            _pressNet.Value = complete ? (1UL << (RollZones * 5)) - 1UL : packed;
            _pass.Value = complete ? (byte)255 : (byte)Mathf.Clamp(Mathf.RoundToInt(sum / RollZones * 255f), 1, 254);
            _notice.Value = string.Empty;
        }

        private bool RollUnderDrum(Vector3 previous, Vector3 current, Vector3 axle, RoadRollerVehicle roller)
        {
            if (Mathf.Abs(current.y - transform.position.y) > Mathf.Max(.38f, roller.DrumRadius * 1.3f)) return false;
            Vector3 movement = Vector3.ProjectOnPlane(current - previous, Vector3.up);
            float travel = movement.magnitude;
            if (travel < .004f || travel > 1.3f) return false;
            Vector3 forward = movement / travel;
            Vector3 across = Vector3.ProjectOnPlane(axle, Vector3.up).normalized;
            if (across.sqrMagnitude < .01f) across = Vector3.Cross(Vector3.up, forward);
            float cell = Mathf.Max(.08f, GoalRadius * .14f);
            float minimum = FinalThickness;
            float startHeight = StartHeight;
            float bottom = Mathf.Max(0f, current.y - transform.position.y);
            float radius = Mathf.Max(cell, roller.DrumRadius);
            bool changed = false;
            for (int i = 0; i < RollZones; i++)
            {
                if (_pressure[i] >= .995f) continue;
                float angle = (i + .5f) * Tau / RollZones;
                float footprint = Mathf.Lerp(StartRadius, GoalRadius, _pressure[i]);
                Vector3 local = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * (footprint * .53f);
                Vector3 delta = transform.TransformPoint(local) - current;
                float side = Mathf.Abs(Vector3.Dot(delta, across));
                if (side > roller.DrumWidth * .5f + cell) continue;
                float along = Vector3.Dot(delta, forward);
                if (along < -travel - cell || along > radius * .94f) continue;
                float strength = Mathf.Clamp01((roller.DrumWidth * .5f + cell - side) / cell);
                float rate = Mathf.Clamp01(travel / cell * .94f) * strength;
                float before = Mathf.Lerp(startHeight, minimum, _pressure[i]);
                float after = DoughSheet.DrumHeight(before, minimum, bottom, radius, along, cell, cell * .09f, rate, rate * .86f, out _);
                float compression = Mathf.Clamp01((startHeight - after) / Mathf.Max(.005f, startHeight - minimum));
                if (compression <= _pressure[i] + .0005f) continue;
                _pressure[i] = compression;
                changed = true;
            }
            if (changed && _pass.Value == 0)
            {
                Vector3 local = transform.InverseTransformDirection(forward);
                float yaw = Mathf.Repeat(Mathf.Atan2(local.z, local.x) * Mathf.Rad2Deg, 180f);
                _angle.Value = (byte)Mathf.RoundToInt(yaw / 180f * 255f);
            }
            return changed;
        }

        private void ResetRoll()
        {
            System.Array.Clear(_pressure, 0, _pressure.Length);
            _pressNet.Value = 0;
            _pass.Value = 0;
            _lastDrum.Clear();
        }

        private static bool IsWaterproof(Collider c)
        {
            var surface = c != null ? c.GetComponentInParent<FoodCleanSurface>() : null;
            return surface != null && surface.Title == "гидроизоляция";
        }

        private const float OutlineRoughness = .092f;

        // Once rolled, lifting the sheet must not change its footprint.
        private float StartRadius => LumpRadius * 1.16f;
        private float StartHeight => Mathf.Max(FinalThickness * 1.24f, LumpRadius * .81f);
        private float RollYaw => _angle.Value * (180f / 255f);
        internal float SheetThickness => Mathf.Lerp(StartHeight, FinalThickness, _pass.Value / 255f);

        private float Pressure(int zone) => ((_pressNet.Value >> (zone * 5)) & 31UL) / 31f;

        internal float RadiusAt(float angle)
        {
            float cell = Mathf.Repeat(angle / Tau, 1f) * RollZones - .5f;
            int first = Mathf.FloorToInt(cell);
            float pressure = Mathf.Lerp(Pressure((first + RollZones) % RollZones),
                Pressure((first + 1) % RollZones), cell - first);
            return Mathf.Lerp(StartRadius, GoalRadius, pressure) * TatinArt.OutlineFactor(angle, OutlineRoughness, RollYaw);
        }

        private void UpdateShape()
        {
            if (Portions <= 0 || Time.time < _shapeAt) return;
            _shapeAt = Time.time + .078f;
            int sig = System.HashCode.Combine(_pressNet.Value, _radius.Value, _angle.Value, Portions,
                _dirty.Value, _onSurface.Value);
            bool blending = false;
            for (int i = 0; i < RollZones; i++)
            {
                float target = Pressure(i);
                float shown = Mathf.MoveTowards(_visiblePressure[i], target, .22f);
                blending |= !Mathf.Approximately(shown, _visiblePressure[i]);
                _visiblePressure[i] = shown;
            }
            if (sig == _drawnSignature && !blending) return;
            _drawnSignature = sig;
            if (_mesh == null)
            {
                _mesh = TatinArt.MakeMesh("Shortcrust");
                _mesh.MarkDynamic();
                if (!Application.isBatchMode)
                {
                    _filter.sharedMesh = _mesh;
                    if (TatinAssets.Get?.Pastry is Material pastry) _renderer.sharedMaterial = pastry;
                }
            }

            if (IsLump)
                TatinArt.Clump(_mesh, RestRadius, RestHeight, .23f, _dirty.Value, ball: !_onSurface.Value);
            else
                TatinArt.Sheet(_mesh, GoalRadius, FinalThickness, OutlineRoughness, RollYaw, 0f,
                    buffers: _sheetBuffers, pressure: _visiblePressure, startRadius: StartRadius, startHeight: StartHeight, dirty: _dirty.Value);
            _box.size = _mesh.bounds.size;
            _box.center = _mesh.bounds.center;
            if (_body != null) _body.mass = Mathf.Clamp(Portions * .10f, .25f, 12f);
        }

        private void Animate()
        {
            if (Application.isBatchMode || _mesh == null) return;
            Vector3 position = transform.position;
            if (!_motionReady)
            {
                _previousPosition = position;
                _motionReady = true;
                return;
            }
            float dt = Mathf.Clamp(Time.deltaTime, .002f, .045f);
            Vector3 velocity = (position - _previousPosition) / dt;
            Vector3 acceleration = velocity.sqrMagnitude > 196f ? Vector3.zero : (velocity - _previousVelocity) / dt;
            _previousPosition = position;
            _previousVelocity = velocity;
            Vector3 lag = Vector3.ClampMagnitude(transform.InverseTransformDirection(-acceleration) * .0018f, .16f);
            float elapsed = Time.time - _impactAt;
            float hit = elapsed < .48f ? _impactStrength * Mathf.Sin(elapsed * 19f) * Mathf.Exp(-elapsed * 5f) : 0f;
            if (IsLump)
            {
                _wobbleVelocity += (lag - _wobble) * (dt * 62f);
                _wobbleVelocity *= Mathf.Exp(-dt * 10f);
                _wobble += _wobbleVelocity * dt;
            }
            else { _wobble = Vector3.zero; _wobbleVelocity = Vector3.zero; }
            bool moving = _wobble.sqrMagnitude > .000012f || Mathf.Abs(hit) > .003f;
            if (!moving && !_motionActive) return;
            _motionActive = moving;
            _motionBlock ??= new MaterialPropertyBlock();
            _motionBlock.SetVector(Motion, new Vector4(_wobble.x * RestRadius, hit + _wobble.y * .45f,
                _wobble.z * RestRadius, _mesh.bounds.size.y));
            _renderer.SetPropertyBlock(_motionBlock);
        }

        internal string Hint()
        {
            if (!string.IsNullOrEmpty(_notice.Value)) return _notice.Value;
            string amount = $"Песочное тесто · {Portions} порц. · {Stars}★" +
                (_dirty.Value ? " · запачкалось" : "");
            if (TatinAssets.Get?.RollingEnabled != true) return amount + "\nЛКМ пустой лапой отломить кусок";
            if (ReadyToLay)
                return $"{amount} · Ø {(RadiusAt(0f) + RadiusAt(Mathf.PI)) * 100f:0} см\nF взять · ЛКМ на сковороду";
            if (!_onSurface.Value) return amount + "\nG опустить · ЛКМ бросить · на плёнке тесто останется чистым";
            return $"{amount}\nДобавь куски ЛКМ и раскатай катком примерно в круг · {_pass.Value * 100 / 255}%";
        }

        private void OnDestroy()
        {
            if (_mesh != null) SafeDestroy.Kill(_mesh);
        }
    }
}
