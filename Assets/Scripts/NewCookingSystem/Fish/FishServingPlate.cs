using UnityEngine;

namespace CatCooks.Food
{
    internal static class FishServingPlate
    {
        private static readonly RaycastHit[] Hits = new RaycastHit[64];

        internal static bool Accepts(Cookware vessel)
        {
            if (vessel == null || vessel.Def == null || vessel.GetComponent<CodOilPan>() != null ||
                vessel.GetComponent<CodBatterVat>() != null) return false;
            // The dinner plate in 02_Game also has DessertPlate for Alaska and tart service.
            if (vessel.GetComponent<CutletPlate>() != null || vessel.GetComponent<KroshkaPlate>() != null ||
                vessel.GetComponent<ShashlikPlate>() != null) return true;
            return vessel.GetComponent<DessertPlate>() == null && ShashlikPlate.IsPlate(vessel);
        }

        internal static Cookware OnCollider(Collider collider)
        {
            if (collider == null) return null;
            var direct = collider.GetComponentInParent<Cookware>();
            if (direct != null) return direct;
            var cod = collider.GetComponentInParent<CodFillet>();
            if (cod != null && cod.Plate != null) return CookwareLookup.Of(cod.Plate, cod.transform.position);
            var fries = collider.GetComponentInParent<FriesServingPortion>();
            if (fries != null && fries.Plate != null) return CookwareLookup.Of(fries.Plate, fries.transform.position);
            var churro = collider.GetComponentInParent<ChurroPieceLook>();
            if (churro != null && churro.Plate != null) return CookwareLookup.Of(churro.Plate, churro.transform.position);
            return null;
        }

        internal static Cookware Aim(Ray ray, float reach, Transform tool, Transform carried = null, bool forChurros = false)
        {
            int count = Physics.RaycastNonAlloc(ray, Hits, reach, ~0, QueryTriggerInteraction.Collide);
            float solid = reach;
            float best = reach;
            Cookware plate = null;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = Hits[i];
                Collider collider = hit.collider;
                if (collider == null || (tool != null && collider.transform.IsChildOf(tool)) ||
                    (carried != null && collider.transform.IsChildOf(carried)) ||
                    collider.GetComponentInParent<PlayerInteractor>() != null) continue;

                if (!collider.isTrigger) solid = Mathf.Min(solid, hit.distance);
                if (hit.distance >= best) continue;
                Cookware candidate = OnCollider(collider);
                if (!(forChurros ? ChurrosServing.IsPlate(candidate) : Accepts(candidate))) continue;
                best = hit.distance;
                plate = candidate;
            }

            if (plate != null && best <= solid + .035f) return plate;
            if (ray.direction.y >= -.08f) return null;

            // A thin plate can have only a small pickup collider. Its visible top still accepts food.
            best = Mathf.Min(reach, solid + .035f);
            plate = null;
            foreach (Cookware candidate in Cookware.All)
            {
                if (!(forChurros ? ChurrosServing.IsPlate(candidate) : Accepts(candidate)) || !candidate.isActiveAndEnabled ||
                    candidate.GetComponentInParent<InteractableItem>() is InteractableItem carrier && carrier.IsHeldNet) continue;
                Bounds bounds = ShashlikPlate.PlateBounds(candidate);
                float distance = (bounds.max.y - ray.origin.y) / ray.direction.y;
                if (distance <= 0f || distance >= best) continue;
                Vector3 at = ray.GetPoint(distance) - bounds.center;
                float x = bounds.extents.x, z = bounds.extents.z;
                if (x < .015f || z < .015f || (at.x / x) * (at.x / x) + (at.z / z) * (at.z / z) > 1f) continue;
                best = distance;
                plate = candidate;
            }
            return plate;
        }

        internal static string PlacementIssue(Cookware plate)
        {
            if (!Accepts(plate) || plate.NetworkObject == null || !plate.NetworkObject.IsSpawned)
                return "Наведи на обеденную тарелку.";
            if (plate.GetComponentInParent<InteractableItem>() is InteractableItem carrier && carrier.IsHeldNet)
                return "Сначала поставь тарелку на стол.";
            if (plate.TryGetComponent(out KroshkaPlate servings) && servings.InUse) return "Кот уже взял тарелку.";
            if (ChurrosServing.Count(plate) > 0) return "На тарелке уже лежат чуррос.";
            foreach (TatinPortion tart in TatinPortion.All)
                if (tart != null && tart.Plate == plate.NetworkObject && tart.Piece != null && !tart.Piece.IsConsumed)
                    return "На тарелке уже есть десерт.";
            if (plate.TotalCount != FriesServingPortion.SaltOn(plate) || plate.HasLoosePieces ||
                (servings != null && servings.Count > 0) ||
                (plate.TryGetComponent(out ShashlikPlate shashlik) && shashlik.Meat > 0))
                return "Возьми чистую тарелку или добавь к рыбе и фри.";
            return null;
        }
    }
}
