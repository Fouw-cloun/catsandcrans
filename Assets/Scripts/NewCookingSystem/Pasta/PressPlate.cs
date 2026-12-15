using UnityEngine;
namespace CatCooks.Food
{
    public sealed class PressPlate:PickupItem
    {
        public int Kind;
        public override void ServerPrimaryUse(UseContext ctx)
        {
            if(!ServerHolder || !CodAssets.Aim(ctx,transform,5,out var h))return;
            var press=h.collider.GetComponentInParent<PastaPress>();
            if(!press || !press.Exchange(Kind))return;
            ServerHolder.ServerDrop(Vector3.zero);
            NetworkObject.Despawn();
        }
    }
}
