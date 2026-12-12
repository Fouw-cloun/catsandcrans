using FishNet;
using UnityEngine;

namespace CatCooks.Food
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(FoodPiece), typeof(BoxCollider))]
    public sealed class CinnamonStick : MonoBehaviour
    {
        public const string StickTitle = "Корица в палочках";
        public const string PowderTitle = "Корица молотая";
        public const int DosesPerStick = 2;

        [SerializeField] private ProductDef _powder;
        [SerializeField] private FoodHeap _heapPrefab;
        private FoodPiece _piece;
        private BoxCollider _shape;
        private readonly RaycastHit[] _supportHits = new RaycastHit[12];

        internal Color PowderColor => _powder != null ? _powder.BaseColor : new Color(.55f, .26f, .12f);

        private void Awake()
        {
            _piece = GetComponent<FoodPiece>();
            _shape = GetComponent<BoxCollider>();
        }

        internal string Hint(bool held) => held
            ? "Палочка корицы · G положить на стол или в сухую тару."
            : $"Палочка корицы · ЛКМ кувалдой · {DosesPerStick} дозы молотой корицы.";

        internal bool ServerCrush(Vector3 hitPoint, out Vector3 dustPoint)
        {
            dustPoint = hitPoint;
            if (_piece == null || !_piece.IsServerInitialized || _piece.IsHeld || _piece.IsConsumed ||
                _shape == null || _powder == null || !(_shape.bounds.SqrDistance(hitPoint) <= .25f)) return false;

            Bounds bounds = _shape.bounds;
            Cookware vessel = VesselHolding(bounds.center);
            int doses = Mathf.Max(1, _piece.Count) * DosesPerStick;
            if (vessel != null)
            {
                if ((!vessel.Def.Absorbs && !vessel.TryGetComponent(out ChurrosFinishVat _)) || vessel.ServerHasSolvent() ||
                    (vessel.TryGetComponent(out PotLidSocket lid) && lid.HasLid)) return false;
                if (vessel.ServerAddPinch(_powder.Id, FoodState.Dust, doses, _piece.Cook, false) != doses) return false;
                dustPoint = bounds.center;
                vessel.ServerConsumeLoose(_piece);
                return true;
            }

            FoodHeap prefab = _heapPrefab != null ? _heapPrefab : FoodSubstanceTable.Instance?.FloorHeapPrefab;
            if (prefab == null || InstanceFinder.ServerManager == null || !SupportBelow(bounds, out Vector3 surface)) return false;
            FoodHeap heap = FoodHeap.ServerDropOnFloor(prefab, _powder.Id, FoodState.Dust, doses,
                _piece.Cook, _piece.Clean, surface + Vector3.up * .015f, .18f, ~0);
            if (heap == null || !heap.IsSpawned) return false;
            dustPoint = surface + Vector3.up * .05f;
            if (_piece.ServerTryConsume()) _piece.NetworkObject.Despawn();
            return true;
        }

        private Cookware VesselHolding(Vector3 center)
        {
            foreach (Cookware vessel in Cookware.All)
            {
                if (vessel == null || vessel.Def == null || !vessel.IsServerInitialized ||
                    !vessel.IsInside(center)) continue;
                foreach (FoodPiece piece in vessel.Loose)
                    if (piece == _piece) return vessel;
            }
            return null;
        }

        private bool SupportBelow(Bounds bounds, out Vector3 surface)
        {
            surface = default;
            float reach = bounds.extents.y + .24f;
            int hits = Physics.RaycastNonAlloc(bounds.center + Vector3.up * .04f, Vector3.down, _supportHits,
                reach, ~0, QueryTriggerInteraction.Ignore);
            float best = float.PositiveInfinity;
            for (int i = 0; i < hits; i++)
            {
                RaycastHit hit = _supportHits[i];
                if (hit.collider == null || hit.distance >= best || hit.normal.y < .42f ||
                    hit.collider.GetComponentInParent<FoodPiece>() != null ||
                    hit.collider.GetComponentInParent<PlayerInteractor>() != null) continue;
                best = hit.distance;
                surface = hit.point;
            }
            return best < float.PositiveInfinity;
        }
    }
}
