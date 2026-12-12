using System.Collections.Generic;
using CatCooks.Food.Tools;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food
{
    [RequireComponent(typeof(FoodPiece), typeof(MeshFilter), typeof(BoxCollider))]
    public sealed class TatinPortion : NetworkBehaviour, IFoodPutHandler
    {
        private readonly SyncVar<Vector4> _shape = new(Vector4.zero);
        private readonly SyncVar<Vector2> _dimensions = new(Vector2.zero);
        private readonly SyncVar<float> _bake = new(0f);
        private readonly SyncVar<byte> _stars = new(0);
        private readonly SyncVar<NetworkObject> _plate = new(null);
        private readonly SyncVar<Vector3> _localSpot = new(Vector3.zero);
        private readonly SyncVar<Quaternion> _localRot = new(Quaternion.identity);
        private Vector4 _initialShape;
        private Vector2 _initialDimensions;
        private float _initialBake;
        private byte _initialStars;
        private Mesh _mesh;
        private Vector4 _drawnShape;
        private FoodPiece _food;
        private Rigidbody _body;
        private BoxCollider _box;
        internal static readonly List<TatinPortion> All = new();
        internal NetworkObject Plate => _plate.Value;
        internal FoodPiece Piece => _food;
        internal int Stars => _stars.Value;

        private void Awake()
        {
            _food = GetComponent<FoodPiece>();
            _body = GetComponent<Rigidbody>();
            _box = GetComponent<BoxCollider>();
        }

        internal void Preset(ProductDef product, FoodState state, byte stars, int count, int index, float radius, float height, float bake)
        {
            Rect cut = TatinArt.Layout(count)[index];
            _initialShape = new Vector4(cut.xMin, cut.yMin, cut.xMax, cut.yMax);
            _initialDimensions = new Vector2(radius, height);
            _initialBake = bake;
            _initialStars = stars;
            _food.ServerPreset(product, state, 100, (byte)(51 * stars), 100);
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            _shape.Value = _initialShape;
            _dimensions.Value = _initialDimensions;
            _bake.Value = _initialBake;
            _stars.Value = _initialStars;
            Draw();
        }

        private void OnEnable() => All.Add(this);
        private void OnDisable() => All.Remove(this);

        internal bool ServerServeHeld(UseContext ctx)
        {
            if (!IsServerInitialized || ctx.Hand == null || ctx.Hand.HeldItem != _food) return false;
            if ((ctx.Origin - ctx.Hand.transform.position).sqrMagnitude > 16f) return false;
            Cookware vessel = ShashlikPlate.AimedPlate(ctx.Origin, ctx.Direction, ToolRay.Reach(3f), transform);
            if (!IsDessertPlate(vessel)) return false;
            KroshkaPlate spot = KroshkaPlate.GetOrAdd(vessel);
            if (!Available(spot)) return true;
            ctx.Hand.ServerDrop(ctx.Direction, 0f);
            Place(spot);
            return true;
        }

        internal void ServerDetach()
        {
            if (IsServerInitialized && _plate.Value != null) _plate.Value = null;
        }

        public bool ServerHandlePut(Cookware cookware, out bool put)
        {
            put = false;
            if (!IsDessertPlate(cookware)) return false;
            if (!IsServerInitialized || _food.IsConsumed || _food.IsHeld) return true;
            var spot = KroshkaPlate.GetOrAdd(cookware);
            if (!Available(spot)) return true;
            Place(spot);
            put = true;
            return true;
        }

        private static bool IsDessertPlate(Cookware vessel)
        {
            if (vessel == null) return false;
            return vessel.GetComponent<DessertPlate>() != null ||
                   (vessel.Def?.Title != null && vessel.Def.Title.ToLowerInvariant().Contains("тарелка для десерт"));
        }

        private bool Available(KroshkaPlate target)
        {
            if (!target.CanServe()) return false;
            if (target.Count > 0) return false;
            if (target.TryGetComponent(out ShashlikPlate hot) && hot.Meat > 0) return false;
            if (target.TryGetComponent(out Cookware vessel) && !vessel.IsEmpty) return false;
            foreach (TatinPortion piece in All)
                if (piece != null && piece != this && piece.Plate == target.Net && !piece._food.IsConsumed) return false;
            return true;
        }

        private void Place(KroshkaPlate spot)
        {
            NetworkObject plate = spot.Net;
            Vector3 at = spot.Surface(spot.Center()) + Vector3.up * .01f;
            Quaternion rot = spot.ServingRotation();
            _localSpot.Value = plate.transform.InverseTransformPoint(at);
            _localRot.Value = Quaternion.Inverse(plate.transform.rotation) * rot;
            _plate.Value = plate;
            transform.SetPositionAndRotation(at, rot);
            if (_body != null)
            {
                if (!_body.isKinematic) { _body.linearVelocity = Vector3.zero; _body.angularVelocity = Vector3.zero; }
                _body.isKinematic = true;
                _body.position = at; _body.rotation = rot;
            }
        }

        private void LateUpdate()
        {
            Draw();
            NetworkObject plate = _plate.Value;
            if (plate == null || _food.IsHeldNet || _food.IsHeld) return;
            Vector3 pos = plate.transform.TransformPoint(_localSpot.Value);
            Quaternion rot = plate.transform.rotation * _localRot.Value;
            if (_body != null && !_body.isKinematic) _body.isKinematic = true;
            transform.SetPositionAndRotation(pos, rot);
        }

        private void Draw()
        {
            if (_dimensions.Value.x <= .001f || _shape.Value == _drawnShape) return;
            _drawnShape = _shape.Value;
            if (_mesh == null) _mesh = TatinArt.MakeMesh("Tart portion");
            Vector4 box = _shape.Value;
            TatinArt.Portion(_mesh, Rect.MinMaxRect(box.x, box.y, box.z, box.w), _dimensions.Value.x, _dimensions.Value.y, _bake.Value, true);
            GetComponent<MeshFilter>().sharedMesh = _mesh;
            _box.center = _mesh.bounds.center;
            _box.size = _mesh.bounds.size;
        }

        private void OnDestroy()
        {
            if (_mesh != null) SafeDestroy.Kill(_mesh);
        }
    }
}
