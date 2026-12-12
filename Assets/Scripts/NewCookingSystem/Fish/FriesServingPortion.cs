using System.Collections.Generic;
using FishNet;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(FoodPiece))]
    public sealed class FriesServingPortion : NetworkBehaviour, IFoodPutHandler
    {
        [SerializeField] private MeshRenderer _mound;
        [SerializeField] private Material _pale;
        [SerializeField] private Material _burnt;

        internal static readonly List<FriesServingPortion> All = new();
        private readonly SyncVar<NetworkObject> _plate = new(null);
        private readonly SyncVar<Vector3> _localSpot = new(Vector3.zero);
        private readonly SyncVar<Quaternion> _localRotation = new(Quaternion.identity);
        private readonly SyncVar<float> _size = new(1f);
        private readonly SyncVar<bool> _underfried = new(false);
        private NetworkObject _initialPlate;
        private Vector3 _initialSpot;
        private Quaternion _initialRotation;
        private float _initialSize;
        private bool _initialUnderfried;
        private bool _served;
        private bool _specialLookApplied;
        private Collider _marker;

        internal FoodPiece Piece { get; private set; }
        internal NetworkObject Plate => _plate.Value;

        private void Awake()
        {
            Piece = GetComponent<FoodPiece>();
            _marker = GetComponent<Collider>();
        }
        private void OnEnable() => All.Add(this);
        private void OnDisable() => All.Remove(this);

        public override void OnStartNetwork()
        {
            base.OnStartNetwork();
            if (_marker != null) _marker.enabled = false;
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            if (_initialPlate == null) return;
            _localSpot.Value = _initialSpot;
            _localRotation.Value = _initialRotation;
            _size.Value = _initialSize;
            _underfried.Value = _initialUnderfried;
            _plate.Value = _initialPlate;
            _served = true;
            _initialPlate = null;
        }

        internal static FriesServingPortion On(Cookware plate)
        {
            if (plate == null || plate.NetworkObject == null) return null;
            foreach (FriesServingPortion fries in All)
                if (fries != null && fries.Plate == plate.NetworkObject && fries.Piece != null && !fries.Piece.IsConsumed) return fries;
            return null;
        }

        internal static int SaltOn(Cookware plate) => CodAssets.Count(plate, CodAssets.Get?.Salt);

        internal static int CountOn(Cookware plate)
        {
            if (plate == null || plate.NetworkObject == null) return 0;
            int count = 0;
            foreach (FriesServingPortion fries in All)
                if (fries != null && fries.Plate == plate.NetworkObject && fries.Piece != null && !fries.Piece.IsConsumed)
                    count += fries.Piece.Count;
            return count;
        }

        internal int Stars(Cookware plate)
        {
            int salt = SaltOn(plate);
            int penalty = salt == 0 ? 1 : salt <= 2 * FriesRecipe.SaltPerServing ? 0 :
                salt <= 3 * FriesRecipe.SaltPerServing ? 1 : 2;
            int score = 0;
            int count = 0;
            foreach (FriesServingPortion fries in All)
            {
                if (fries == null || fries.Plate != Plate || fries.Piece == null || fries.Piece.IsConsumed) continue;
                // Keep a burnt or raw half visible in the score even with a good second scoop.
                score += fries.Piece.Cook * fries.Piece.Count;
                count += fries.Piece.Count;
            }
            return count > 0 ? Mathf.Max(0, Mathf.RoundToInt(score / (51f * count)) - penalty) : 0;
        }

        internal string Hint(bool holdingShovel = false)
        {
            Cookware vessel = Plate != null ? Plate.GetComponent<Cookware>() : null;
            if (vessel == null) return null;
            int count = CountOn(vessel);
            int total = FriesRecipe.SticksPerServing;
            string header = $"Картофель фри · {count}/{total} брусков";
            if (count < total)
            {
                string nextScoop = holdingShovel ? $"ПКМ лопатой · добавить ещё {total - count} брусков." :
                    $"Добавь ещё {total - count} брусков.";
                return header + "\n" + nextScoop;
            }
            int salt = SaltOn(vessel);
            string next = salt == 0 ? "ПКМ мастерком · добавь дозу соли." :
                salt > 2 * FriesRecipe.SaltPerServing ? "Пересолено · можно подать с потерей качества." :
                "Гарнир готов · отнеси тарелку коту.";
            if (holdingShovel) next = "Порция собрана · наведи лопату на другую тарелку.\n" + next;
            return header + $" · соль {salt}/{FriesRecipe.SaltPerServing} · {Stars(vessel)}★\n" + next;
        }

        internal static string TryServe(Cookware plate, FoodState state, byte cook)
        {
            var prefab = FriesAssets.Get?.Serving;
            if (prefab == null) return "Включи этап 6 «Картофель фри до подачи».";
            string issue = FishServingPlate.PlacementIssue(plate);
            if (issue != null) return issue;
            int already = CountOn(plate);
            if (already + FriesRecipe.SticksPerShovel > FriesRecipe.SticksPerServing)
                return "Порция фри уже собрана · возьми другую тарелку.";
            var spot = KroshkaPlate.GetOrAdd(plate);

            Quaternion rotation = spot.ServingRotation();
            float radius = spot.Radius();
            float offset = already == 0 ? -.24f : .24f;
            Vector3 at = spot.Surface(spot.Center() + rotation * new Vector3(.43f, 0f, offset) * radius) + Vector3.up * .01f;
            Quaternion facing = rotation * Quaternion.Euler(0f, already == 0 ? -13f : 20f, 0f);
            FriesServingPortion portion = Instantiate(prefab, at, facing);
            portion.Piece.ServerPreset(null, state, 100, cook, 100);
            portion._initialSpot = plate.transform.InverseTransformPoint(at);
            portion._initialRotation = Quaternion.Inverse(plate.transform.rotation) * facing;
            portion._initialSize = Mathf.Min(1f, radius * 2.45f);
            portion._initialUnderfried = state != FoodState.Burnt && cook <= 2 * 51;
            portion._initialPlate = plate.NetworkObject;
            InstanceFinder.ServerManager.Spawn(portion.gameObject);
            portion.Draw();
            return null;
        }

        public bool ServerHandlePut(Cookware cookware, out bool put)
        {
            put = false;
            return true;
        }

        private void Draw()
        {
            if (_mound == null || _specialLookApplied) return;
            Material look = Piece.State == FoodState.Burnt ? _burnt : _underfried.Value ? _pale : null;
            if (look == null) return;
            SetLook(look);
            _specialLookApplied = true;
        }

        private void SetLook(Material look)
        {
            Material[] materials = _mound.sharedMaterials;
            for (int i = 0; i < materials.Length; i++) materials[i] = look;
            _mound.sharedMaterials = materials;
        }

        private void LateUpdate()
        {
            NetworkObject plate = Plate;
            if (plate == null)
            {
                if (_served && IsServerInitialized && NetworkObject.IsSpawned) NetworkObject.Despawn();
                return;
            }
            if (_marker != null && _marker.enabled) _marker.enabled = false;
            Draw();
            if (_mound != null && _mound.transform.localScale.x != _size.Value)
                _mound.transform.localScale = Vector3.one * _size.Value;
            transform.SetPositionAndRotation(plate.transform.TransformPoint(_localSpot.Value), plate.transform.rotation * _localRotation.Value);
        }
    }
}
