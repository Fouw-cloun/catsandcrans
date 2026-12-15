using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;
namespace CatCooks.Food
{
    public sealed class PastaBasket:PickupItem
    {
        public PastaProfile Profile;
        public Transform[] Slots;
        readonly SyncVar<int> count=new(),ticks=new(),drain=new();
        readonly SyncVar<NetworkObject> vessel=new();
        readonly SyncVar<bool> hot=new();
        float seconds,shake,cooldown;
        Vector3 last;
        Cookware Pan=>vessel.Value?vessel.Value.GetComponent<Cookware>():null;
        readonly SyncVar<bool> eggs=new();
        bool displayedEgg;
        bool Fits(FoodPiece p)
        {
            bool egg=RamenServing.Get && p.Def==RamenServing.Get.Egg && p.State==FoodState.Raw;
            if(count.Value>0 && egg!=eggs.Value)return false;
            return egg || p.Def==Profile.Raw || (Profile.Ribbon && p.Def==Profile.Ribbon);
        }
        bool Water(Cookware c)=>c && Tonkotsu.Get && c.CountOf(Tonkotsu.Get.Water.Id)>=10 &&
            c.TotalCount==c.CountOf(Tonkotsu.Get.Water.Id) && c.GetComponent<CookwareHeat>();
        public override void ServerPrimaryUse(UseContext ctx)
        {
            if(!ServerHolder || !Profile || Time.time<cooldown || (ctx.Origin-ServerHolder.transform.position).sqrMagnitude>16)return;
            cooldown=Time.time+.2f;
            if(vessel.Value){vessel.Value=null;hot.Value=false;last=transform.position;return;}
            if(seconds==0 && count.Value<Slots.Length && CodAssets.Aim(ctx,transform,5,out var hit) &&
                hit.collider.GetComponentInParent<FoodPiece>() is FoodPiece p && Fits(p) && !p.IsHeld &&
                p.Count==1 && p.StackCount==0 && !p.IsConsumed && p.ServerTryConsume())
            {
                eggs.Value=RamenServing.Get && p.Def==RamenServing.Get.Egg;
                p.NetworkObject.Despawn();count.Value++;return;
            }
            if(count.Value==0)return;
            var cw=FiloFinish.Aim(new Ray(ctx.Origin,ctx.Direction),5,transform,ServerHolder.transform,out _);
            if(!Water(cw) || !cw.NetworkObject)return;
            vessel.Value=cw.NetworkObject;drain.Value=0;shake=0;
        }
        public override void ServerSecondaryUse(UseContext ctx)
        {
            if(!ServerHolder || vessel.Value || count.Value==0 || (eggs.Value?ticks.Value<220:drain.Value<100) || Time.time<cooldown)return;
            var result=eggs.Value?(ticks.Value<=280?RamenServing.Get.Boiled:RamenServing.Get.Firm):Profile.Result(ticks.Value*.1f);
            if(!result || !CodAssets.Aim(ctx,transform,4,out var h) || h.normal.y<.45f)return;
            cooldown=Time.time+.2f;
            Spawn(Instantiate(result,h.point+Vector3.up*.14f,Quaternion.identity));
            count.Value--;
            if(count.Value==0){eggs.Value=false;seconds=shake=0;ticks.Value=drain.Value=0;}
        }
        public override void UpdateHeldPose(Transform anchor)
        {
            var c=Pan;
            if(c)transform.SetPositionAndRotation(c.MouthPoint-Vector3.up*.21f,Quaternion.Euler(0,anchor.eulerAngles.y,0));
            else base.UpdateHeldPose(anchor);
        }
        public override void ServerOnDrop(PlayerHand hand,Vector3 dir,float force=0)
        {
            vessel.Value=null;hot.Value=false;
            base.ServerOnDrop(hand,dir,force);
        }
        void Update()
        {
            if(!Profile || Slots==null)return;
            for(int i=0;i<Slots.Length;i++)
            {
                var s=Slots[i];
                s.gameObject.SetActive(i<count.Value);
                if(displayedEgg!=eggs.Value)
                {
                    var model=eggs.Value?RamenServing.Get.Raw:Profile.Nest;
                    s.GetComponent<MeshFilter>().sharedMesh=model.GetComponent<MeshFilter>().sharedMesh;
                    s.GetComponent<Renderer>().sharedMaterial=eggs.Value?RamenServing.Get.Shell:Profile.Gold;
                }
                s.localScale=eggs.Value?Vector3.one*.81f:Vector3.one*Mathf.Lerp(.51f,.69f,Mathf.Clamp01(ticks.Value/(Profile.Ready*10)));
            }
            displayedEgg=eggs.Value;
            if(!IsServerInitialized)return;
            if(!ServerHolder){if(vessel.Value)vessel.Value=null;return;}
            var c=Pan;
            if(c)
            {
                if(!Water(c) || (ServerHolder.transform.position-c.MouthPoint).sqrMagnitude>36)
                {vessel.Value=null;hot.Value=false;return;}
                var heat=c.GetComponent<CookwareHeat>();
                hot.Value=heat.TemperatureC>=heat.BoilPointC-.6f && heat.FireC>0;
                if(hot.Value)
                {
                    seconds=Mathf.Min(eggs.Value?30:Profile.SoftEnd+1,seconds+Time.deltaTime);
                    int n=Mathf.FloorToInt(seconds*10);
                    if(n!=ticks.Value)ticks.Value=n;
                    int starch=Mathf.Min(42,n/5);
                    if(!eggs.Value && starch>c.PastaCloud.Value)c.PastaCloud.Value=starch;
                }
            }
            else if(!eggs.Value && seconds>=Profile.Ready && drain.Value<100)
            {
                shake+=Mathf.Min(.05f,Mathf.Abs(last.y-transform.position.y))+Time.deltaTime*.11f;
                drain.Value=Mathf.Clamp((int)(shake*100),0,100);
            }
            last=transform.position;
        }
        float splash;
        void LateUpdate()
        {
            if(eggs.Value || !Profile || !IsClientInitialized || vessel.Value || drain.Value>=100 || ticks.Value<Profile.Ready*10 || Time.time<splash)return;
            splash=Time.time+.14f;
            CCRuntimeParticles.Burst(transform.position-Vector3.up*.12f,Vector3.down,Color.cyan,Color.white,3,CCRuntimeParticles.Look.Dust.Scaled(.25f));
        }
        void OnGUI()
        {
            if(!IsOwner || !IsHeldNet || !Profile)return;
            float t=ticks.Value*.1f;
            string state=t<Profile.Ready?"сырая":t<=Profile.IdealEnd?"идеальная":t<=Profile.SoftEnd?"мягкая":"разваренная";
            string msg=vessel.Value?(hot.Value?$"{t:0.0} с · {state} · ЛКМ поднять":"Ждём кипения · ЛКМ поднять"):
                t<Profile.Ready?"ЛКМ · гнездо или кастрюля с водой":drain.Value<100?$"Встряхни вверх-вниз · {drain.Value}%":state+" · ПКМ выложить порцию";
            if(eggs.Value)
            {
                string stage=t<22?"вари до 22 с":t<=28?"мягкий желток":"вкрутую";
                msg=vessel.Value?(hot.Value?$"{t:0.0} с · {stage} · ЛКМ поднять":"Ждём кипения · ЛКМ поднять"):
                    t<22?"ЛКМ на яйцо или кастрюлю с водой":stage+" · ПКМ выложить яйцо";
            }
            GUI.Box(new Rect(Screen.width/2-270,Screen.height-204,540,28),$"Корзина {count.Value}/{Slots.Length} · {msg}");
        }
    }
}
