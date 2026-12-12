using FishNet;
using FishNet.Object;
using UnityEngine;

namespace CatCooks.Food
{
    [RequireComponent(typeof(FoodPiece))]
    public sealed class LimeCutter : NetworkBehaviour, ICuttable
    {
        [SerializeField] private FoodPiece _half;
        private FoodPiece _fruit;
        private void Awake() => _fruit = GetComponent<FoodPiece>();
        public bool CanCut => _fruit != null && !_fruit.IsConsumed && !_fruit.IsHeld && _half != null && SuissaAssets.Get != null;
        public float SecondsPerCut => .55f;
        public bool ClampWhileCutting => false;
        public string CutLabel => "Лайм · распилить пополам";
        public Color CrumbColor => new(.75f, .86f, .33f);
        public Vector3 CutPoint() => transform.position;
        public void ServerSetClamped(bool value) { }

        [Server]
        public void ServerCutOne(ProcessDef process, float quality01)
        {
            if (!CanCut || !IsServerInitialized || InstanceFinder.ServerManager == null) return;
            Vector3 axis = transform.forward;
            var left = SpawnHalf(transform.position + axis * .22f, transform.rotation);
            var right = SpawnHalf(transform.position - axis * .22f, transform.rotation * Quaternion.Euler(0f, 180f, 0f));
            if (left == null || right == null || !_fruit.ServerTryConsume())
            {
                if (left != null) left.NetworkObject.Despawn();
                if (right != null) right.NetworkObject.Despawn();
                return;
            }
            if (left.TryGetComponent(out Rigidbody leftBody)) leftBody.linearVelocity = axis * .45f + Vector3.up * .23f;
            if (right.TryGetComponent(out Rigidbody rightBody)) rightBody.linearVelocity = -axis * .45f + Vector3.up * .23f;
            NetworkObject.Despawn();
        }

        private FoodPiece SpawnHalf(Vector3 position, Quaternion rotation)
        {
            FoodPiece piece = Instantiate(_half, position, rotation);
            piece.ServerPreset(SuissaAssets.Get.Half, FoodState.Raw, _fruit.Clean, 0, _fruit.FormScore);
            InstanceFinder.ServerManager.Spawn(piece.gameObject);
            if (piece.IsSpawned) return piece;
            Destroy(piece.gameObject);
            return null;
        }
    }
}
