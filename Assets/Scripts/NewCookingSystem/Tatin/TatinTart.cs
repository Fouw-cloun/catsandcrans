using System.Collections.Generic;
using CatCooks.Food.Tools;
using FishNet;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food
{
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer), typeof(BoxCollider))]
    public sealed class TatinTart : PickupItem, ICuttable
    {
        private readonly SyncVar<Vector3> _shape = new(Vector3.zero);
        private readonly SyncVar<int> _cats = new(0), _apples = new(0), _cut = new(0);
        private readonly SyncVar<byte> _state = new(0), _stars = new(0);
        private readonly SyncVar<bool> _placed = new(false), _blocked = new(false);
        private readonly RaycastHit[] _placeHits = new RaycastHit[24];
        private readonly Collider[] _spaceHits = new Collider[24];
        private readonly List<(MeshRenderer Renderer, Mesh Geometry)> _remaining = new();
        private Vector3 _initialShape;
        private int _initialCats, _initialApples;
        private byte _initialState, _initialStars;
        private BoxCollider _box;
        private MeshFilter _filter;
        private MeshRenderer _renderer;
        private Mesh _whole;
        private TatinAppleFan _topping;
        private int _drawnCut = -1;
        private float _cutAt;

        private float Radius => _shape.Value.x;
        private float BodyHeight => _shape.Value.y;
        private float Bake => _shape.Value.z;
        private float TopHeight => BodyHeight + Radius * .22f;
        private int Left => Mathf.Max(0, _cats.Value - _cut.Value);
        public override bool UseHeldBlocking => false;
        public bool CanCut => _placed.Value && !IsHeldNet && Left > 0;
        public float SecondsPerCut => .55f;
        public bool ClampWhileCutting => false;
        public string CutLabel => $"Тарт Татен · осталось {Left} порц.";
        public Color CrumbColor => new(.75f, .43f, .19f);
        public void ServerSetClamped(bool value) { }

        protected override void Awake()
        {
            base.Awake();
            _filter = GetComponent<MeshFilter>();
            _renderer = GetComponent<MeshRenderer>();
            _box = GetComponent<BoxCollider>();
        }

        internal void Preset(int cats, int apples, FoodState state, byte stars, float radius, float height, byte bake)
        {
            _initialCats = cats;
            _initialApples = apples;
            _initialShape = new Vector3(radius, height, Mathf.Clamp01(bake / 145f));
            _initialState = (byte)state;
            _initialStars = stars;
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            _shape.Value = _initialShape;
            _cats.Value = _initialCats;
            _apples.Value = _initialApples;
            _state.Value = _initialState;
            _stars.Value = _initialStars;
            FitCollider();
        }

        private void FitCollider()
        {
            _box.center = Vector3.up * (TopHeight * .5f);
            _box.size = new Vector3(Radius * 1.94f, TopHeight, Radius * 1.94f);
        }

        public override void ServerOnPickup(PlayerHand hand)
        {
            _placed.Value = _blocked.Value = false;
            base.ServerOnPickup(hand);
        }

        public override void UpdateHeldPose(Transform handAnchor)
        {
            Vector3 forward = Vector3.ProjectOnPlane(handAnchor.forward, Vector3.up);
            if (forward.sqrMagnitude < .01f) forward = Vector3.ProjectOnPlane(handAnchor.up, Vector3.up);
            if (forward.sqrMagnitude < .01f) forward = Vector3.forward;
            forward.Normalize();
            transform.SetPositionAndRotation(handAnchor.position + forward * (Radius * .62f) - Vector3.up * (.35f + TopHeight * .52f),
                Quaternion.LookRotation(forward, Vector3.up));
        }

        [Server]
        public override void ServerPrimaryUse(UseContext ctx)
        {
            if (ctx.Hand == null || ctx.Hand.HeldItem != this ||
                (ctx.Origin - ctx.Hand.transform.position).sqrMagnitude > 16f) return;
            Vector3 direction = ctx.Direction.normalized;
            if (direction.sqrMagnitude < .99f) return;

            RaycastHit surface = default;
            float reach = ToolRay.Reach(3f);
            int hits = Physics.RaycastNonAlloc(ctx.Origin, direction, _placeHits, reach, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits; i++)
            {
                RaycastHit hit = _placeHits[i];
                if (hit.distance >= reach || hit.transform.IsChildOf(transform) ||
                    hit.collider.GetComponentInParent<PlayerInteractor>() != null) continue;
                reach = hit.distance;
                surface = hit;
            }
            Quaternion facing = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
            Vector3 at = surface.point + Vector3.up * .016f;
            if (!UsableSurface(surface.collider, surface.normal) || !HasRoom(at, facing, surface.collider))
            {
                _blocked.Value = true;
                return;
            }
            ctx.Hand.ServerDrop(direction, 0f);
            Settle(at, facing);
        }

        private bool HasRoom(Vector3 at, Quaternion facing, Collider support)
        {
            Vector3 half = new Vector3(Radius * .86f, TopHeight * .47f, Radius * .86f);
            int count = Physics.OverlapBoxNonAlloc(at + Vector3.up * (TopHeight * .53f), half, _spaceHits, facing,
                ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                Collider other = _spaceHits[i];
                if (other != support && !other.transform.IsChildOf(transform) &&
                    other.GetComponentInParent<PlayerInteractor>() == null) return false;
            }
            return count < _spaceHits.Length;
        }

        private static bool UsableSurface(Collider surface, Vector3 normal) =>
            surface != null && normal.y > .85f &&
            (surface.attachedRigidbody == null || surface.attachedRigidbody.isKinematic);

        private void OnCollisionEnter(Collision collision)
        {
            if (!IsServerInitialized || IsHeldNet || _placed.Value || collision.contactCount == 0) return;
            for (int i = 0; i < collision.contactCount; i++)
            {
                ContactPoint contact = collision.GetContact(i);
                if (!UsableSurface(collision.collider, contact.normal)) continue;
                Vector3 at = new Vector3(transform.position.x, contact.point.y + .016f, transform.position.z);
                Quaternion facing = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
                if (HasRoom(at, facing, collision.collider)) Settle(at, facing);
                return;
            }
        }

        private void Settle(Vector3 at, Quaternion upright)
        {
            if (_rb != null)
            {
                if (!_rb.isKinematic) { _rb.linearVelocity = Vector3.zero; _rb.angularVelocity = Vector3.zero; }
                _rb.isKinematic = true;
                _rb.useGravity = false;
                _rb.position = at;
                _rb.rotation = upright;
            }
            transform.SetPositionAndRotation(at, upright);
            _blocked.Value = false;
            _placed.Value = true;
        }

        public Vector3 CutPoint()
        {
            if (Left == 0) return transform.position;
            Rect next = TatinArt.Layout(_cats.Value)[_cut.Value];
            Vector2 point = Vector2.ClampMagnitude(next.center, .90f) * Radius;
            return transform.TransformPoint(new Vector3(point.x, BodyHeight + Radius * .10f, point.y));
        }

        [Server]
        public void ServerCutOne(ProcessDef process, float quality)
        {
            TatinAssets assets = TatinAssets.Get;
            if (!CanCut || Time.time < _cutAt || assets?.PortionPrefab == null || assets.Portion == null ||
                InstanceFinder.ServerManager == null) return;

            int index = _cut.Value;
            FoodState state = (FoodState)_state.Value;
            ProductDef result = state == FoodState.Spoiled && assets.Slop != null ? assets.Slop : assets.Portion;
            Vector3 offset = Quaternion.Euler(0f, 144f + index % 5 * 18f, 0f) * Vector3.forward;
            Vector3 at = transform.TransformPoint(offset * (Radius + .32f) + Vector3.up * .25f);
            TatinPortion piece = Instantiate(assets.PortionPrefab, at, transform.rotation);
            piece.Preset(result, state, _stars.Value, _cats.Value, index, Radius, BodyHeight, Bake);
            InstanceFinder.ServerManager.Spawn(piece.gameObject);
            _cutAt = Time.time + SecondsPerCut;
            _cut.Value = index + 1;
            if (Left == 0) NetworkObject.Despawn();
        }

        internal string Hint()
        {
            if (IsHeldNet)
                return _blocked.Value ? "Тарт Татен · нужна ровная свободная поверхность" : "Тарт Татен · ЛКМ поставить яблоками вверх";
            return $"{CutLabel} · {FoodStateInfo.NameOf((FoodState)_state.Value)} · {_stars.Value}★" +
                (_placed.Value ? "\nРучная пила или бензопила — нарезать." : "\nF взять · ЛКМ поставить.");
        }

        private void LateUpdate()
        {
            if (!IsClientInitialized || Application.isBatchMode || Radius <= 0f || _cats.Value <= 0 || _cut.Value == _drawnCut)
                return;
            TatinAssets assets = TatinAssets.Get;
            if (assets == null || assets.Pastry == null) return;
            _drawnCut = _cut.Value;

            if (_whole == null)
            {
                FitCollider();
                _whole = TatinArt.MakeMesh("Whole Tart Tatin");
                TatinArt.Portion(_whole, Rect.MinMaxRect(-1f, -1f, 1f, 1f), Radius, BodyHeight, Bake, false);
                _filter.sharedMesh = _whole;
                _renderer.sharedMaterial = assets.Pastry;
                if (assets.AppleFan != null && assets.Slices != null && assets.Slices.Length > 2)
                {
                    var top = new GameObject("Caramelized apples") { hideFlags = HideFlags.DontSave }.transform;
                    top.SetParent(transform, false);
                    top.localPosition = Vector3.up * (BodyHeight - Radius * .02f);
                    _topping = new TatinAppleFan(assets, top);
                    _topping.Refresh(_apples.Value, _cats.Value * TatinRules.ApplesPerCat, Radius,
                        Mathf.RoundToInt(TatinRules.StewSeconds * 10f), null);
                }
            }

            _renderer.enabled = _cut.Value == 0;
            if (_cut.Value == 0) return;
            Rect[] plan = TatinArt.Layout(_cats.Value);
            if (_cut.Value < plan.Length) _topping?.KeepFrom(plan[_cut.Value]);
            if (_remaining.Count == 0)
            {
                for (int i = 0; i < plan.Length; i++)
                {
                    var slice = new GameObject("Tart piece") { hideFlags = HideFlags.DontSave };
                    slice.transform.SetParent(transform, false);
                    Mesh mesh = TatinArt.MakeMesh("Cut Tart Tatin");
                    TatinArt.Portion(mesh, plan[i], Radius, BodyHeight, Bake, false);
                    slice.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var renderer = slice.AddComponent<MeshRenderer>();
                    renderer.sharedMaterial = assets.Pastry;
                    _remaining.Add((renderer, mesh));
                }
            }
            for (int i = 0; i < _remaining.Count; i++)
                _remaining[i].Renderer.enabled = i >= _cut.Value;
        }

        private void OnDestroy()
        {
            _topping?.Destroy();
            if (_whole != null) SafeDestroy.Kill(_whole);
            foreach (var piece in _remaining) SafeDestroy.Kill(piece.Geometry);
        }
    }
}
