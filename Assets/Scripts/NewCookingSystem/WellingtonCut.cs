using UnityEngine;
using FishNet.Object;
using FishNet.Object.Synchronizing;

namespace CatCooks.Food
{
    public sealed class WellingtonCut:NetworkBehaviour,ICuttable,IFoodPutHandler
    {
        public bool Ham;
        public GameObject Slice;
        public Mesh[] Shapes;
        public Mesh PastryShape;
        bool pastryDrawn;
        public Material[] Palette;
        public Material Paste,Wrap,Cold,Dough,Wash;
        public ProductDef Duxelles;
        readonly SyncVar<int> cuts=new(),paste=new(),ham=new(),chill=new(),wash=new(),core=new(20),rest=new(30);
        readonly SyncVar<bool> sheet=new(),baked=new(),inside=new();
        WellingtonBeef beef;
        FoodPiece food;
        MeshRenderer skin;
        BoxCollider box;
        float cold,heat=20,wait=30,nextCut;
        int drawn=-1;
        BakeOven seated;
        Rigidbody body;
        Vector3 rackLocal;
        Quaternion rackRotation;
        bool anchored;
        float retrySeat;
        internal bool HeatingIn(BakeOven oven)=>anchored && seated==oven && !baked.Value &&
            Free && !oven.DoorOpen && oven.TemperatureC>=160;
        internal void LeaveOven(bool pickup)
        {
            if(!anchored)return;
            anchored=false;
            seated=null;
            inside.Value=false;
            if(!pickup && body && Free)
            {
                body.isKinematic=false;
                body.useGravity=true;
            }
        }
        void FollowGrill()
        {
            var rotation=seated.transform.rotation*rackRotation;
            var point=seated.transform.TransformPoint(rackLocal);
            var offset=new Vector3(-box.center.x,.012f-box.center.y+box.size.y*.5f,-box.center.z);
            var position=point+rotation*offset;
            transform.SetPositionAndRotation(position,rotation);
            body.position=position;
            body.rotation=rotation;
        }
        void Seat(BakeOven oven,Vector3 point,Quaternion rotation)
        {
            if(!body.isKinematic){body.linearVelocity=Vector3.zero;body.angularVelocity=Vector3.zero;}
            body.isKinematic=true;
            body.useGravity=false;
            seated=oven;
            rackLocal=oven.transform.InverseTransformPoint(point);
            rackRotation=Quaternion.Inverse(oven.transform.rotation)*rotation;
            anchored=true;
            inside.Value=true;
            FollowGrill();
        }
        bool Busy(Bounds cavity)
        {
            foreach(var collider in Physics.OverlapBox(cavity.center,cavity.extents*.94f,Quaternion.identity,~0,QueryTriggerInteraction.Ignore))
            {
                var other=collider.GetComponentInParent<FoodPiece>();
                if(other && other!=food && !other.IsHeld && !other.IsConsumed)return true;
            }
            return false;
        }
        void FixedUpdate()
        {
            if(!IsServerInitialized || Ham || wash.Value!=255)return;
            if(anchored)
            {
                if(!Free || !seated || !seated.isActiveAndEnabled || !body.isKinematic)
                {
                    LeaveOven(food && food.IsHeld);
                    retrySeat=Time.time+1;
                    return;
                }
                FollowGrill();
                return;
            }
            if(!Free || baked.Value || Time.time<retrySeat)return;
            // Also catch a roll released with G inside the actual chamber.
            var oven=BakeOven.Find(transform.position);
            if(oven && oven.WellingtonSeat(out var point,out var rotation) && !Busy(oven.CavityBounds))
                Seat(oven,point,rotation);
        }
        int Total=>Ham?8:12;
        float Width=>Ham?.36f:.35f;
        bool Free=>food && !food.IsConsumed && !food.IsHeld;
        public bool CanCut=>food && !food.IsHeldNet && !food.IsConsumed && (Ham || rest.Value==0) && cuts.Value<Total-1;
        public float SecondsPerCut=>.65f;
        public bool ClampWhileCutting=>false;
        public Color CrumbColor=>Ham?new Color(1,.53f,.47f):new Color(1,.7f,.25f);
        public string CutLabel=>(Ham?"Ветчина":"Веллингтон")+$" · ломтики {cuts.Value}/{Total}";
        public Vector3 CutPoint()=>transform.TransformPoint(Vector3.right*Width*(Total*.5f-cuts.Value-1));
        public void ServerSetClamped(bool value){}
        public bool ServerHandlePut(Cookware vessel,out bool accepted)
        {
            accepted=false;
            if(Ham)return true;
            return beef.ServerHandlePut(vessel,out accepted);
        }
        void Awake()
        {
            beef=GetComponent<WellingtonBeef>();
            food=GetComponent<FoodPiece>();
            skin=GetComponent<MeshRenderer>();
            box=GetComponent<BoxCollider>();
            body=GetComponent<Rigidbody>();
        }
        internal static ushort DuxIn(Cookware vessel,out bool mushrooms)
        {
            mushrooms=false;
            if(!vessel || vessel.ViewCount==0)return 0;
            var db=FoodDatabase.Instance;
            if(!db)return 0;
            for(int i=0;i<vessel.ViewCount;i++)
            {
                var v=vessel.GetView(i);
                if(v.Count<=0)continue;
                var def=db.Get(v.Product);
                if(!def)continue;
                if(def.Title=="Шампиньоны")mushrooms=true;
                if(def.Title=="Дюксель" && v.State!=FoodState.Frozen && !FoodStateInfo.IsSpoiled(v.State))
                    return v.Product;
            }
            return 0;
        }
        public bool Spread(ushort product,Vector3 point)
        {
            if(!IsServerInitialized || !Free || Ham || !beef.Ready || !Duxelles || product!=Duxelles.Id || paste.Value==255)return false;
            int mask=Mark(paste.Value,point);
            if(mask==paste.Value)return false;
            paste.Value=mask;
            return true;
        }
        int Mark(int old,Vector3 point)
        {
            int i=Mathf.Clamp((int)((transform.InverseTransformPoint(point).x/WellingtonBeef.Length+.5f)*8),0,7);
            int value=old|(((7<<i)>>1)&255);
            int n=0;
            for(int k=value;k!=0;k>>=1)n+=k&1;
            return n>=7?255:value;
        }
        public bool WrapSlice(FoodPiece piece,PlayerHand hand,Vector3 dir)
        {
            if(!IsServerInitialized || Ham || !Free || paste.Value!=255 || ham.Value>=8 ||
               !hand || hand.HeldItem!=piece || !piece.GetComponent<WellingtonHamSlice>())return false;
            var top=piece.TopStackPiece;
            if(top)
            {
                if(!top.GetComponent<WellingtonHamSlice>() || top.IsConsumed || !piece.ServerReleaseStackPiece(top))return false;
            }
            else top=piece;
            if(!top.ServerTryConsume())return false;
            if(top==piece)hand.ServerDrop(dir,0);
            ham.Value++;
            top.NetworkObject.Despawn();
            return true;
        }
        public void Chill(float dt)
        {
            if(!IsServerInitialized || !Free || Ham || ham.Value!=8 || sheet.Value || chill.Value>=30)return;
            cold+=dt;
            chill.Value=Mathf.Min(30,Mathf.FloorToInt(cold*10));
        }
        public bool Cover(TatinDough dough)
        {
            if(!IsServerInitialized || !food || food.IsConsumed || Ham || sheet.Value || chill.Value<30 || !dough || !dough.IsSpawned ||
               !dough.ReadyToLay || dough.Portions<16 || dough.Portions>30)return false;
            sheet.Value=true;
            return true;
        }
        public bool Brush(Vector3 point)
        {
            if(!IsServerInitialized || !Free || !sheet.Value || wash.Value==255)return false;
            int mask=Mark(wash.Value,point);
            if(mask==wash.Value)return false;
            wash.Value=mask;
            return true;
        }
        public bool OvenDrop(UseContext ctx)
        {
            if(!IsServerInitialized || Ham || wash.Value!=255 || baked.Value || ctx.Hand==null ||
                ctx.Hand.HeldItem!=food || (ctx.Hand.transform.position-ctx.Origin).sqrMagnitude>16)return false;
            var ray=new Ray(ctx.Origin,ctx.Direction);
            foreach(var oven in BakeOven.All)
            {
                if(!oven)continue;
                var cavity=oven.CavityBounds;
                if(!cavity.IntersectRay(ray,out float distance) || distance>ToolRay.Reach(4))continue;
                if(oven.HingedLid && !oven.DoorOpen)return true;
                if(CodAssets.Aim(ctx,transform,ToolRay.Reach(4),out var hit) && hit.distance+.15f<distance &&
                   hit.collider.GetComponentInParent<BakeOven>()!=oven)continue;
                if(Busy(cavity) || !oven.WellingtonSeat(out var point,out var rotation))return true;
                ctx.Hand.ServerDrop(ctx.Direction,0);
                Seat(oven,point,rotation);
                return true;
            }
            return false;
        }
        void Update()
        {
            if(sheet.Value && !pastryDrawn && !baked.Value && PastryShape)
            {
                pastryDrawn=true;
                GetComponent<MeshFilter>().sharedMesh=PastryShape;
                box.center=PastryShape.bounds.center;
                box.size=PastryShape.bounds.size;
            }
            if(IsServerInitialized && !Ham && wash.Value==255 && rest.Value>0)
            {
                var oven=anchored ? seated : BakeOven.Find(transform.position);
                inside.Value=oven!=null;
                if(oven && HeatingIn(oven))
                {
                    heat=Mathf.Min(54,heat+Time.deltaTime*Mathf.Clamp(oven.TemperatureC/180f,.85f,1.3f)*.55f);
                    core.Value=Mathf.FloorToInt(heat);
                    if(heat>=54 && Shapes!=null && Shapes.Length>=Total && Shapes[0])
                    {
                        baked.Value=true;
                        DrawCut();
                        FollowGrill();
                    }
                }
                if(baked.Value && !anchored && !oven && Free && !body.isKinematic && body.linearVelocity.sqrMagnitude<.09f)
                {
                    wait=Mathf.Max(0,wait-Time.deltaTime);
                    rest.Value=Mathf.CeilToInt(wait);
                }
            }
            if(Ham || baked.Value)DrawCut();
        }
        internal bool Finished=>baked.Value;
        internal int LayerKey=>paste.Value|(ham.Value<<8)|((chill.Value>=30?1:0)<<12)|((sheet.Value?1:0)<<13)|(wash.Value<<14);
        internal Material Layer(int i,Material original)
        {
            if(sheet.Value)return (wash.Value&(1<<i))!=0?Wash:Dough;
            if(i<ham.Value)return chill.Value>=30?Cold:Wrap;
            return (paste.Value&(1<<i))!=0?Paste:original;
        }
        internal string Hint()
        {
            if(rest.Value==0)return CutLabel+" · пила ЛКМ";
            if(baked.Value)return inside.Value?"54 °C · достань из духовки":$"Положи на стол · отдых {rest.Value} с";
            if(wash.Value==255)return $"Духовка от 160 °C · закрой дверцу · внутри {core.Value}/54 °C";
            if(sheet.Value)return "Желток · кистью ЛКМ вдоль теста";
            if(chill.Value>=30)return "ЛКМ вырезкой по пласту · 16–30 порций · каток от 59%";
            if(ham.Value==8)return $"Охлади азотом · {chill.Value*.1f:0.0}/3 с";
            if(paste.Value==255)return $"Ветчина {ham.Value}/8 · ломтиком ЛКМ по мясу";
            return "Дюксель · веди мастерком с ПКМ вдоль мяса";
        }
        void DrawCut()
        {
            if(drawn==cuts.Value || Shapes==null || Shapes.Length<Total)return;
            var mesh=Shapes[cuts.Value];
            if(!mesh || mesh.vertexCount==0 || Palette==null || Palette.Length<mesh.subMeshCount)return;
            drawn=cuts.Value;
            GetComponent<MeshFilter>().sharedMesh=mesh;
            skin.sharedMaterials=Palette;
            box.center=mesh.bounds.center;
            box.size=mesh.bounds.size;
            var rb=GetComponent<Rigidbody>();
            if(rb)rb.ResetCenterOfMass();
        }
        public void ServerCutOne(ProcessDef process,float quality)
        {
            if(!IsServerInitialized || !CanCut || !Free || !Slice || Time.time<nextCut)return;
            nextCut=Time.time+.32f;
            int n=cuts.Value;
            bool pair=n==Total-2;
            if(!pair && (Shapes==null || Shapes.Length<=n+1 || !Shapes[n+1]))return;
            if(!Slice.TryGetComponent<NetworkObject>(out _) || !Slice.TryGetComponent<FoodPiece>(out _))return;
            // Commit the cut only after all new network objects have spawned.
            var created=new GameObject[pair?2:1];
            bool committed=false;
            try
            {
                for(int i=0;i<created.Length;i++)
                {
                    var pos=transform.TransformPoint(Vector3.right*(Width*(Total*.5f-n-i-.5f)));
                    var obj=created[i]=Instantiate(Slice,pos,transform.rotation);
                    Spawn(obj);
                    if(!obj.GetComponent<NetworkObject>().IsSpawned)return;
                    if(obj.TryGetComponent<Rigidbody>(out var rb) && !rb.isKinematic)
                        rb.linearVelocity=transform.right*(i==0?.32f:-.14f);
                }
                if(pair)
                {
                    if(!food.ServerTryConsume())return;
                    box.enabled=false;
                    committed=true;
                    NetworkObject.Despawn();
                }
                else
                {
                    cuts.Value=n+1;
                    DrawCut();
                    committed=true;
                }
            }
            finally
            {
                if(!committed)
                    foreach(var obj in created)
                    {
                        if(!obj)continue;
                        var net=obj.GetComponent<NetworkObject>();
                        if(net && net.IsSpawned)net.Despawn();
                        else Destroy(obj);
                    }
            }
        }
    }
}
