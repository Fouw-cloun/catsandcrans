using FishNet;
using FishNet.Object;
using UnityEngine;

namespace CatCooks.Food
{
    [RequireComponent(typeof(FoodPiece))]
    public sealed class PlovFatCutter : NetworkBehaviour, ICuttable
    {
        [SerializeField] private FoodPiece _slice;
        private FoodPiece _piece;
        public bool CanCut => _slice != null && _piece != null && !_piece.IsHeld && !_piece.IsConsumed;
        public float SecondsPerCut => .55f;
        public bool ClampWhileCutting => false;
        public string CutLabel => "Курдюк · нарезать";
        public Color CrumbColor => new(.95f,.84f,.67f);
        public Vector3 CutPoint() => transform.position;
        public void ServerSetClamped(bool value) { }
        private void Awake() => _piece = GetComponent<FoodPiece>();

        [Server]
        public void ServerCutOne(ProcessDef process, float quality01)
        {
            if (!CanCut || !IsServerInitialized || InstanceFinder.ServerManager == null) return;
            Vector3 axis = transform.right;
            var spawned = new FoodPiece[3];
            for (int i = 0; i < spawned.Length; i++)
            {
                FoodPiece part = Instantiate(_slice, transform.position + axis * ((i - 1) * .32f), transform.rotation);
                part.ServerPreset(_piece.Def, FoodState.Pieces, _piece.Clean, 0, _piece.FormScore);
                InstanceFinder.ServerManager.Spawn(part.gameObject);
                if (!part.IsSpawned)
                {
                    Destroy(part.gameObject);
                    RemoveSlices(spawned);
                    return;
                }
                spawned[i] = part;
            }
            if (!_piece.ServerTryConsume()) { RemoveSlices(spawned); return; }
            NetworkObject.Despawn();
        }

        private static void RemoveSlices(FoodPiece[] parts)
        {
            foreach (FoodPiece part in parts)
                if (part != null && part.IsSpawned) part.NetworkObject.Despawn();
        }
    }
}
