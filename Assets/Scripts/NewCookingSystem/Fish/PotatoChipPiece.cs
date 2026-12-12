using UnityEngine;

namespace CatCooks.Food
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(FoodPiece))]
    public sealed class PotatoChipPiece : MonoBehaviour, IFoodPutHandler
    {
        private FoodPiece _piece;

        private void Awake() => _piece = GetComponent<FoodPiece>();

        internal static bool IsRawStick(FoodPiece piece)
        {
            if (piece == null || piece.IsHeld || piece.IsConsumed || piece.Count != 1) return false;
            // Recover sticks that the old generic cookware code already marked as boiled.
            if (piece.State != FoodState.Pieces && piece.State != FoodState.Boiled) return false;
            return piece.TryGetComponent<PotatoChipPiece>(out _) || piece.Def?.Title == "Картофельные бруски";
        }

        internal static int FreeSpace(Cookware vessel)
        {
            int available = vessel.FreeSpace;
            foreach (FoodPiece piece in vessel.Loose)
                if (piece != null && !piece.IsHeld && !piece.IsConsumed) available -= piece.Count;
            return Mathf.Max(0, available);
        }

        public bool ServerHandlePut(Cookware vessel, out bool put)
        {
            put = false;
            if (vessel == null || !vessel.IsServerInitialized || _piece == null) return true;
            foreach (FoodPiece piece in vessel.Loose)
                if (piece == _piece) { put = true; return true; }
            if (FreeSpace(vessel) < _piece.Count) return true;
            vessel.ServerAdoptLoose(_piece);
            put = true;
            return true;
        }
    }
}
