using FishNet.Object;
using UnityEngine;
namespace CatCooks.Food
{
    public sealed class ChashuBinder:PickupItem
    {
        float next,last;
        void Update()
        {
            if(!IsOwner || !IsHeldNet || UiModal.AnyOpen || Time.time<next || !Camera.main)return;
            bool remove=Input.GetMouseButton(1);
            if(!remove && !Input.GetMouseButton(0))return;
            next=Time.time+.055f;
            var cam=Camera.main.transform;
            CmdTie(cam.position,cam.forward,remove);
        }
        [ServerRpc(RequireOwnership=true)]
        void CmdTie(Vector3 origin,Vector3 direction,bool remove)
        {
            if(!ServerHolder || ServerHolder.HeldItem!=this || Time.time<last ||
               !((origin-ServerHolder.transform.position).sqrMagnitude<16f))return;
            last=Time.time+.045f;
            if(CodAssets.Aim(new Ray(origin,direction),transform,ToolRay.Reach(3.2f),out var h))
                h.collider.GetComponentInParent<ChashuPiece>()?.Bind(h.point,remove);
        }
    }
}
