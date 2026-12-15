using FishNet.Object.Synchronizing;
using UnityEngine;
namespace CatCooks.Food
{
    public sealed class PastaSheet:PickupItem
    {
        public PastaProfile Profile;
        public bool Scraps;
        readonly SyncVar<int> stage=new();
        readonly SyncVar<int> edges=new();
        RoadRollerVehicle[] rollers;
        float scan,travel;
        int seen=-1;
        public bool Ready=>edges.Value==15;
        void Update()
        {
            if(!Profile)return;
            if(Profile.DirectPress)return;
            int k=Ready?6:stage.Value;
            if(seen!=k)
            {
                var m=Profile.Steps[k];
                GetComponent<MeshFilter>().sharedMesh=m;
                var box=GetComponent<BoxCollider>();
                box.size=m.bounds.size;box.center=m.bounds.center;
                seen=k;
            }
            if(!IsServerInitialized || IsHeldNet || k>=5)return;
            var rb=GetComponent<Rigidbody>();
            if(rb && !rb.isKinematic && Vector3.Dot(transform.up,Vector3.up)<.99f && rb.linearVelocity.sqrMagnitude<.25f)
            {
                rb.rotation=Quaternion.Euler(0,transform.eulerAngles.y,0);
                rb.angularVelocity=Vector3.zero;
            }
            if(rollers==null || Time.time>scan)
            {
                scan=Time.time+3;rollers=FindObjectsByType<RoadRollerVehicle>(FindObjectsSortMode.None);
                var sheet=GetComponent<BoxCollider>();
                foreach(var vehicle in rollers)
                    foreach(var collider in vehicle.GetComponentsInChildren<Collider>())
                        if(collider.enabled && !collider.isTrigger)Physics.IgnoreCollision(sheet,collider);
            }
            foreach(var r in rollers)
            {
                if(!r || !r.TryGetComponent<Rigidbody>(out var body))continue;
                float speed=Vector3.ProjectOnPlane(body.linearVelocity,Vector3.up).magnitude;
                if(speed<.08f)continue;
                for(int i=0;i<2;i++)
                {
                    if(!r.DrumContact(i,out var g,out var axle))continue;
                    var delta=transform.position-g;
                    var along=Mathf.Clamp(Vector3.Dot(delta,axle),-r.DrumWidth*.5f,r.DrumWidth*.5f);
                    if((delta-axle*along).magnitude>.58f+k*.075f)continue;
                    travel+=Time.deltaTime*Mathf.Min(speed,4);
                    if(travel>=.65f){travel-=.65f;stage.Value++;}
                    return;
                }
            }
        }
        internal void Trim(Vector3 point)
        {
            if(Scraps || IsHeldNet || stage.Value!=5 || Ready)return;
            var p=transform.InverseTransformPoint(point)-GetComponent<BoxCollider>().center;
            var e=GetComponent<BoxCollider>().size*.5f;
            float x=p.x/e.x,z=p.z/e.z;
            if(Mathf.Max(Mathf.Abs(x),Mathf.Abs(z))<.7f)return;
            int bit=Mathf.Abs(x)>Mathf.Abs(z)?(x<0?1:2):(z<0?4:8);
            if((edges.Value&bit)!=0)return;
            edges.Value|=bit;
            RpcTrim(point);
            if(Ready && Profile.Scraps)
                Spawn(Instantiate(Profile.Scraps,transform.TransformPoint(new Vector3(0,.15f,.98f)),Quaternion.identity));
        }
        [FishNet.Object.ObserversRpc]
        void RpcTrim(Vector3 point)
        {
            CCRuntimeParticles.Burst(point,Vector3.up,Color.yellow,Color.white,6,CCRuntimeParticles.Look.Dust.Scaled(.5f));
        }
        public override void ServerPrimaryUse(UseContext ctx)
        {
            if(Profile && Profile.DirectPress)
            {
                if(!ServerHolder || !CodAssets.Aim(ctx,transform,5,out var target))return;
                var press=target.collider.GetComponentInParent<PastaPress>();
                if(!press || !press.Load(Profile))return;
                ServerHolder.ServerDrop(Vector3.zero);
                NetworkObject.Despawn();
                return;
            }
            if(Scraps)
            {
                if(!ServerHolder || stage.Value<5 || (ctx.Origin-ServerHolder.transform.position).sqrMagnitude>16)return;
                var tray=FiloFinish.Aim(new Ray(ctx.Origin,ctx.Direction),5,transform,ServerHolder.transform,out _);
                if(!tray || !RamenPrep.Tray(tray))return;
                tray.ServerAddPinch(Profile.Flour.Id,FoodState.Scooped,FoodUnits.Trowel,0,false);
                ServerHolder.ServerDrop(Vector3.zero);
                NetworkObject.Despawn();
                return;
            }
            if(!Ready || !ServerHolder || !CodAssets.Aim(ctx,transform,5,out var hit))return;
            var pump=hit.collider.GetComponentInParent<PastaStation>();
            if(!pump || !pump.Load(Profile))return;
            ServerHolder.ServerDrop(Vector3.zero);
            NetworkObject.Despawn();
        }
        void OnGUI()
        {
            if(!IsClientInitialized || !Camera.main || !Profile)return;
            var t=Camera.main.transform;
            if(!(IsOwner && IsHeldNet) && (!Physics.Raycast(t.position,t.forward,out var h,6,~0,QueryTriggerInteraction.Ignore) ||
                h.collider.GetComponentInParent<PastaSheet>()!=this))return;
            string msg=Ready?"Пласт готов · возьми F, ЛКМ на насос":stage.Value<5?$"Раскатай катком · {stage.Value}/5":
                $"Мастерок ЛКМ по четырём краям · {FiloLayers.FiloCount((ulong)edges.Value)}/4";
            if(Scraps)msg=stage.Value==5?"Обрезки · возьми и ЛКМ в корыто · заменят 2 порции муки":$"Обрезки · прокатай повторно {stage.Value}/5";
            if(Profile.DirectPress)msg=IsHeldNet?"Тесто · сначала матрица и корыто, затем ЛКМ по прессу":"Тесто лапши · F взять";
            GUI.Box(new Rect(Screen.width/2-230,Screen.height-210,460,26),msg);
        }
    }
}
