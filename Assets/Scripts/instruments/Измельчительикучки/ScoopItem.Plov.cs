using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food.Tools
{
    public partial class ScoopItem
    {
        private readonly SyncVar<NetworkObject> _plovVessel = new();
        private readonly SyncVar<Vector2> _plovPointNet = new();
        private Cookware _plovLocalVessel;
        private Vector2 _plovLocalPoint, _plovSentPoint;
        private float _plovSendAt, _plovServerAt;
        private bool IsPlovShovel => _capacity > FoodUnits.Trowel;
        private bool HasPlovLoad => !IsEmpty && PlovKitchenAssets.Get?.Plov.Id == _loadProduct.Value;
        private float KazanWorkReach => Mathf.Max(5.5f, ToolRay.Reach(_range) + 1.4f);
        private const float KazanSweep = .95f;

        private bool PlovInput(Camera camera, Ray ray)
        {
            if (_plovLocalVessel != null)
            {
                if (!Input.GetMouseButton(0) || UiModal.AnyOpen || !IsHeldNet || !IsEmpty ||
                    !CanStirPlov(_plovLocalVessel) ||
                    (_plovLocalVessel.TryGetComponent(out PlovPot activePot) &&
                     !activePot.CanReachBody(camera.transform.position, KazanWorkReach + .35f)))
                {
                    EndPlovInput(true);
                    return true;
                }

                float dx = Mathf.Clamp(Input.GetAxisRaw("Mouse X"), -4f, 4f);
                float dy = Mathf.Clamp(Input.GetAxisRaw("Mouse Y"), -4f, 4f);
                Vector3 side = Vector3.ProjectOnPlane(camera.transform.right, Vector3.up).normalized;
                Vector3 forward = Vector3.Cross(side, Vector3.up);
                Vector3 here = PlovWorkArea.Point(_plovLocalVessel, _plovLocalPoint, .46f);
                float radius = Vector3.Distance(PlovWorkArea.Point(_plovLocalVessel, Vector2.zero, .46f),
                    PlovWorkArea.Point(_plovLocalVessel, Vector2.right, .46f));
                bool kazan = _plovLocalVessel.TryGetComponent<PlovPot>(out _);
                _plovLocalPoint = PlovWorkArea.Coordinates(_plovLocalVessel,
                    here + (side * dx + forward * dy) * ((kazan ? .14f : .11f) * radius),
                    kazan ? KazanSweep : .88f);
                if (Time.time >= _plovSendAt && (_plovLocalPoint - _plovSentPoint).sqrMagnitude >= .024f * .024f)
                {
                    _plovSendAt = Time.time + .07f;
                    _plovSentPoint = _plovLocalPoint;
                    CmdPlovWork(_plovLocalVessel.NetworkObject, _plovSentPoint, false);
                }
                return true;
            }

            if (PlovKitchenAssets.Get == null || !IsPlovShovel || !IsHeldNet || !IsEmpty ||
                UiModal.AnyOpen || !Input.GetMouseButtonDown(0)) return false;
            Cookware vessel = FindKazanForShovel(ray, out Vector3 hit);
            NetworkObject target;
            if (vessel != null) target = vessel.NetworkObject;
            else
            {
                target = FindScoopTarget(ray, out hit);
                vessel = CookwareLookup.Of(target, hit);
                if (vessel != null && vessel.TryGetComponent<PlovPot>(out _)) return false;
            }
            if (vessel == null) return false;
            Vector2 point = PlovWorkArea.Coordinates(vessel, hit,
                vessel.TryGetComponent<PlovPot>(out _) ? KazanSweep : .88f);
            if (vessel.TryGetComponent(out PlovPot pot) && pot.CanPoke)
            {
                CmdPlovWork(target, point, true);
                return true;
            }
            if (!CanStirPlov(vessel)) return false;

            _plovLocalVessel = vessel;
            _plovLocalPoint = _plovSentPoint = point;
            _plovSendAt = Time.time + .07f;
            CmdPlovWork(target, point, false);
            return true;
        }

        private Cookware FindKazanForShovel(Ray ray, out Vector3 point)
        {
            point = default;
            float blockedAt = float.PositiveInfinity, best = float.PositiveInfinity;
            Cookware vessel = null;
            int count = Physics.RaycastNonAlloc(ray, _hits, KazanWorkReach, ~0, QueryTriggerInteraction.Collide);
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = _hits[i];
                Collider collider = hit.collider;
                if (collider == null || collider.transform.IsChildOf(transform) ||
                    collider.GetComponentInParent<PlayerInteractor>() != null) continue;
                PlovPot pot = collider.GetComponentInParent<PlovPot>();
                if (pot != null && (pot.CanStir || pot.CanPoke))
                {
                    if (hit.distance >= best) continue;
                    best = hit.distance;
                    point = hit.point;
                    vessel = pot.Vessel;
                }
                else if (!collider.isTrigger) blockedAt = Mathf.Min(blockedAt, hit.distance);
            }
            return best <= blockedAt ? vessel : null;
        }

        private static bool CanStirPlov(Cookware vessel)
        {
            if (vessel.TryGetComponent(out PlovPot pot)) return pot.CanStir;
            return vessel.TryGetComponent(out PlovRiceRinser rinse) && rinse.CanStir;
        }

        private void EndPlovInput(bool notifyServer)
        {
            if (_plovLocalVessel == null) return;
            _plovLocalVessel = null;
            if (notifyServer && IsOwner && IsSpawned) CmdPlovEnd();
        }

        [ServerRpc(RequireOwnership = true)]
        private void CmdPlovEnd() => _plovVessel.Value = null;

        [ServerRpc(RequireOwnership = true)]
        private void CmdPlovWork(NetworkObject target, Vector2 point, bool poke)
        {
            if (!IsPlovShovel || !IsEmpty || ServerHolder == null || target == null || Time.time < _plovServerAt ||
                float.IsNaN(point.sqrMagnitude) || point.sqrMagnitude > .97f * .97f) return;
            Cookware vessel = CookwareLookup.Of(target, ServerHolder.transform.position);
            if (vessel == null) return;
            vessel.TryGetComponent(out PlovPot kazan);
            if (kazan != null)
            {
                if (!kazan.CanReachBody(PhysicsStability.EyeOf(ServerHolder), KazanWorkReach + .6f)) return;
            }
            else
            {
                float reach = ToolRay.Reach(_range) + 1.8f;
                Vector3 spot = PlovWorkArea.Point(vessel, point, .58f);
                if (point.sqrMagnitude > .92f * .92f ||
                    (spot - ServerHolder.transform.position).sqrMagnitude > reach * reach) return;
            }
            _plovServerAt = Time.time + .045f;
            if (poke)
            {
                if (kazan != null) kazan.ServerPoke(point);
                return;
            }
            if (!CanStirPlov(vessel)) { _plovVessel.Value = null; return; }
            float distance = _plovVessel.Value == target ? Mathf.Min(.3f, Vector2.Distance(_plovPointNet.Value, point)) : 0f;
            _plovVessel.Value = target;
            _plovPointNet.Value = point;
            if (kazan != null) kazan.ServerStir(point, distance);
            else if (vessel.TryGetComponent(out PlovRiceRinser rinse)) rinse.ServerStir(distance);
        }

        private bool SetPlovPose(Transform hand)
        {
            Cookware vessel = IsOwner ? _plovLocalVessel : CookwareLookup.Of(_plovVessel.Value, hand.position);
            if (vessel == null) return false;
            Vector2 point = IsOwner ? _plovLocalPoint : _plovPointNet.Value;
            Vector3 spot = PlovWorkArea.Point(vessel, point, Mathf.Lerp(.40f, .59f, point.magnitude));
            Quaternion tilt = Quaternion.AngleAxis(12f + point.y * 11f, hand.right) *
                Quaternion.AngleAxis(point.x * 17f, hand.forward);
            transform.rotation = tilt * transform.rotation;
            transform.position += spot - (_blade != null ? _blade.position : transform.position);
            return true;
        }

        private bool TryScoopPlov(Cookware vessel)
        {
            PlovKitchenAssets a = PlovKitchenAssets.Get;
            if (a == null || vessel == null) return false;
            if (vessel.TryGetComponent(out PlovRiceRinser rinse) && rinse.BlocksScooping)
            {
                _servingNotice.Value = "Сначала слей воду нижним затвором.";
                return true;
            }
            if (!vessel.TryGetComponent(out PlovPot pot) || pot.Current == PlovPot.Stage.Failed) return false;
            if (pot.CanScoopDish)
            {
                if (!IsPlovShovel || !IsEmpty)
                {
                    _servingNotice.Value = "Готовый плов набирают пустой лопатой.";
                    return true;
                }
                for (int i = 0; i < vessel.ViewCount; i++)
                {
                    BagView view = vessel.GetView(i);
                    if (view.Product != a.Plov.Id || view.Count < PlovKitchenAssets.PlatePortions) continue;
                    int count = vessel.ServerTake(a.Plov.Id, PlovKitchenAssets.PlatePortions);
                    Load(a.Plov.Id, view.State, count, view.Cook, 100);
                    _servingNotice.Value = "";
                    return true;
                }
            }
            if (!pot.Closed && (pot.Current == PlovPot.Stage.Fry || pot.Current == PlovPot.Stage.Broth))
            {
                // Allow recovery when someone adds rice before the zirvak is ready.
                for (int i = 0; i < vessel.ViewCount; i++)
                {
                    BagView view = vessel.GetView(i);
                    if ((view.Product != a.Rice.Id && view.Product != a.CleanRice.Id) || !CanTake(view.Product, view.State)) continue;
                    int count = vessel.ServerTake(view.Product, Mathf.Max(0, _capacity - LoadCount));
                    Load(view.Product, view.State, count, view.Cook, 100);
                    _servingNotice.Value = "";
                    return true;
                }
            }
            _servingNotice.Value = pot.Closed ? "Казан накрыт крышкой." : pot.Hint;
            return true;
        }

        private void TryServePlov(Cookware vessel, Vector3 from, Color color)
        {
            if (!PlovKitchenAssets.IsPlate(vessel) || !vessel.IsEmpty ||
                (vessel.GetComponentInParent<InteractableItem>() is InteractableItem carrier && carrier.IsHeldNet) ||
                (FishServingPlate.Accepts(vessel) && FishServingPlate.PlacementIssue(vessel) != null))
            {
                _servingNotice.Value = "Поставь пустую обеденную тарелку и наведи на неё.";
                return;
            }
            int put = vessel.ServerAddContent(_loadProduct.Value, (FoodState)_loadState.Value, LoadCount, _loadCook.Value, false);
            if (put < PlovKitchenAssets.PlatePortions)
            {
                if (put > 0) vessel.ServerTake(_loadProduct.Value, put);
                return;
            }
            _loadCount.Value = (byte)(LoadCount - put);
            _loadCook.Value = 0;
            _loadClean.Value = 100;
            _servingNotice.Value = "";
            RpcTossFx(from, vessel.MouthPoint, color, false);
        }
    }
}
