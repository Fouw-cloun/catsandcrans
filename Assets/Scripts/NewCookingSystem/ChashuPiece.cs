using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food
{
    [RequireComponent(typeof(FoodPiece))]
    public sealed class ChashuPiece:NetworkBehaviour,ICuttable,IFoodPutHandler
    {
        public FoodPiece Food {get;private set;}
        readonly SyncVar<int> ties=new(), brown=new(), slices=new(), face=new();
        readonly SyncVar<bool> cooked=new();
        readonly SyncVar<NetworkObject> grip=new();
        readonly SyncVar<int> secondsLeft=new(4);
        readonly float[] sear=new float[4],flame=new float[64];
        Rigidbody body;
        BoxCollider box;
        int seen=-1;
        ulong seenPaint,seenTorch;
        float nextCut;
        readonly SyncVar<bool> crossing=new();
        static readonly Vector3[] normals={Vector3.up,Vector3.forward,Vector3.down,Vector3.back,Vector3.left,Vector3.right};
        public bool Grabbed=>grip.Value!=null;
        public bool Finished=>cooked.Value;
        public bool Seared=>brown.Value==15;
        public const float RawScale=4f;
        readonly SyncVar<bool> rolled=new();
        public bool Rolled=>rolled.Value;
        public float Size=>Rolled?RollScale:RawScale;
        float lastPan=-100f,nextTurn;
        static readonly string[] sides={"верх","правый край","низ","левый край"};
        public bool Pork=>Chashu.Get && Food && Food.Def==Chashu.Get.Belly;
        const ulong Full=ulong.MaxValue;
        readonly SyncVar<ulong> paint=new(),torch=new();
        public const float Width=.62f/12,RollScale=2.45f;
        Vector2 previous;
        float lastStroke;
        int painter;
        internal ChashuFinish surface;
        void OnDestroy(){surface?.Dispose();}
        void Awake(){Food=GetComponent<FoodPiece>();body=GetComponent<Rigidbody>();box=GetComponent<BoxCollider>();}
        public bool ServerHandlePut(Cookware vessel,out bool accepted)
        {
            accepted=false;
            if(!Chashu.Get)return false;
            if(Food.Def==Chashu.Get.Rings || Food.Def==Chashu.Get.Slice)return false;
            if(!Grabbed){vessel.ServerAdoptLoose(Food);accepted=true;}
            return true;
        }
        public bool CanCut=>Food && !Food.IsHeldNet && !Food.IsConsumed && !Grabbed && !Food.SpentRamen && Chashu.Get &&
            ((Pork && Finished && ties.Value==0 && torch.Value==Full && slices.Value<12) ||
            Food.Def==Chashu.Get.Green || Food.Def==Chashu.Get.Chopped ||
            (Tonkotsu.Get && Food.Def==Tonkotsu.Get.Ginger && Food.State==FoodState.Peeled));
        public float SecondsPerCut=>.68f;
        public bool ClampWhileCutting=>false;
        public Color CrumbColor=>Food && Food.Def ? Food.Def.BaseColor:Color.white;
        public string CutLabel=>Pork ? $"Чашу · {slices.Value}/12" : "Рамен · нарезка";
        public Vector3 CutPoint()=>transform.TransformPoint(Pork?Vector3.right*(.31f-Width*(slices.Value+1)):Vector3.zero);
        public void ServerSetClamped(bool value){}
        public void ServerCutOne(ProcessDef process,float quality)
        {
            if(!IsServerInitialized || !CanCut || Time.time<nextCut)return;
            nextCut=Time.time+.35f;
            var a=Chashu.Get;
            if(!Pork)
            {
                var d=Food.Def==a.Green?a.Chopped:Food.Def==a.Chopped?a.Rings:a.Coins;
                Food.ServerSetProductState(d,FoodState.Pieces);
                if(d==a.Rings)Food.ServerSetCount(Tonkotsu.Bowls);
                return;
            }
            if(!a.SlicePrefab || a.Shapes==null || a.Shapes.Length<23)return;
            int cut=slices.Value;
            bool pair=cut==10;
            if(pair && !Food.ServerTryConsume())return;
            Vector3 center=transform.TransformPoint(Vector3.right*(.31f-Width*(cut+.5f)));
            var axis=transform.right;
            var rotation=transform.rotation;
            if(pair)box.enabled=false;
            else
            {
                slices.Value=cut+1;
                ChashuView.Draw(this,0,brown.Value,Full,Full,slices.Value);
            }
            for(int i=0;i<(pair?2:1);i++)
            {
                var obj=Instantiate(a.SlicePrefab,center-axis*(i*Width*RollScale),rotation);
                obj.transform.localScale=Vector3.one*RollScale;
                Spawn(obj);
                if(obj.TryGetComponent<Rigidbody>(out var rb) && !rb.isKinematic)
                    rb.linearVelocity=axis*(i==0?.22f:-.17f);
            }
            if(pair)NetworkObject.Despawn();
        }
        public static int Side(Vector3 v)
        {
            int best=0;
            for(int i=1;i<4;i++)if(Vector3.Dot(v,normals[i])>Vector3.Dot(v,normals[best]))best=i;
            return best;
        }
        // Match the angular seam and UV direction of ChashuArt.Roll.
        static Vector2 UV(Vector3 q)=>new Vector2(Mathf.Clamp01(q.x/.62f+.5f),
            Mathf.Repeat(Mathf.Atan2(q.z,q.y)/(Mathf.PI*2)+.125f,1));
        static ulong Stamp(Vector2 uv,float radius)
        {
            ulong mask=0;
            for(int y=0;y<8;y++)
            {
                float dy=Mathf.Abs((y+.5f)/8-uv.y);
                dy=Mathf.Min(dy,1-dy)*.85f;
                for(int x=0;x<8;x++)
                {
                    float dx=((x+.5f)/8-uv.x)*.62f;
                    if(dx*dx+dy*dy<=radius*radius)mask|=1UL<<(8*y+x);
                }
            }
            return mask;
        }
        public void Fry(float dt)
        {
            if(!Pork || ties.Value!=6 || Finished || Grabbed || Food.IsHeld)return;
            lastPan=Time.time;
            int i=(6-face.Value)%4;
            Align();
            sear[i]+=dt;
            secondsLeft.Value=Mathf.CeilToInt(Mathf.Max(0,4f-sear[i]));
            if(sear[i]>=4f)brown.Value|=1<<i;
        }
        void Align()
        {
            var axis=Vector3.ProjectOnPlane(transform.right,Vector3.up);
            if(axis.sqrMagnitude<.001f)axis=Vector3.right;
            var rot=Quaternion.LookRotation(Vector3.Cross(axis,Vector3.up),Vector3.up)*Angle;
            if(Quaternion.Angle(body.rotation,rot)>.1f)body.rotation=rot;
            if(!body.isKinematic)body.angularVelocity=Vector3.zero;
        }
        internal bool TurnInPan()
        {
            if(!Pork || Grabbed || Food.IsHeld || Finished || Time.time-lastPan>1f)return false;
            if(Time.time<nextTurn || Seared)return true;
            nextTurn=Time.time+.35f;
            for(int j=0;j<4;j++)
            {
                Rotate(1);
                if((brown.Value&(1<<((6-face.Value)%4)))==0)break;
            }
            Align();
            return true;
        }
        public void Cook(){if(Seared && ties.Value==6)cooked.Value=true;}
        internal bool Coat(Vector3 point,int tool)
        {
            if(!Pork || !Finished || ties.Value!=0 || paint.Value==Full)return false;
            var uv=UV(transform.InverseTransformPoint(point));
            ulong bits=Stamp(uv,.165f);
            if(tool==painter && Time.time-lastStroke<.16f)
            {
                var delta=uv-previous;
                delta.y-=Mathf.Round(delta.y);
                if(delta.sqrMagnitude<.36f)
                    for(int i=1;i<6;i++)
                    {
                        var q=previous+delta*(i/6f);
                        q.y=Mathf.Repeat(q.y,1);
                        bits|=Stamp(q,.165f);
                    }
            }
            painter=tool;previous=uv;lastStroke=Time.time;
            ulong next=paint.Value|bits;
            if(next==paint.Value)return false;
            paint.Value=FiloLayers.FiloCount(next)>=56?Full:next;
            return true;
        }
        internal void Heat(Vector3 origin,Vector3 dir,float dt)
        {
            if(!IsServerInitialized || !Pork || paint.Value==0 || torch.Value==Full || !box)return;
            // FoodTorchHeat already checked the jet capsule. Catch grazing hits too.
            var point=box.Raycast(new Ray(origin,dir),out var hit,12)?hit.point:
                box.ClosestPoint(origin+Vector3.Project(box.bounds.center-origin,dir));
            ulong bits=Stamp(UV(transform.InverseTransformPoint(point)),.18f)&paint.Value;
            ulong next=torch.Value;
            for(int i=0;i<64;i++)
                if((bits&(1UL<<i))!=0 && (flame[i]+=dt)>=.22f)next|=1UL<<i;
            if(next!=torch.Value)torch.Value=paint.Value==Full && FiloLayers.FiloCount(next)>=56?Full:next;
        }
        public Vector3 Target(int i)
        {
            if(Finished)return new Vector3(i<5?(i-2)*.116f:.265f,.14f,0);
            float sign=crossing.Value?1:-1;
            return i<5 ? new Vector3((i-2)*.116f,Height,sign*.066f):new Vector3(sign*.235f,Height,0);
        }
        float Height=>Rolled?.135f:.034f;
        internal void Bind(Vector3 hit,bool remove)
        {
            if(!Pork || Food.IsHeld || Grabbed || remove!=Finished)return;
            if(!Rolled && !remove)
            {
                rolled.Value=true;
                body.position+=Vector3.up*(.135f*Size-.034f*RawScale);
                Align();
                seen=-1;
                return;
            }
            int i=remove ? ties.Value-1:ties.Value;
            if(i<0 || i>=6)return;
            Vector3 q=transform.InverseTransformPoint(hit);
            var mark=Target(i);
            if(Mathf.Abs(q.x-mark.x)>(i==5?.085f:.057f))return;
            if(!remove)
            {
                if(Mathf.Abs(q.z-mark.z)>.061f)return;
                if(!crossing.Value){crossing.Value=true;return;}
                crossing.Value=false;
            }
            ties.Value+=remove?-1:1;
        }
        internal bool Grab(TongsItem tool)
        {
            if(!Pork || Grabbed || Food.IsHeld || Food.IsConsumed || !tool)return false;
            grip.Value=tool.NetworkObject;
            Food.PickupLocked=true;body.isKinematic=true;box.isTrigger=false;
            return true;
        }
        internal void Rotate(int dir)
        {
            face.Value=(face.Value+(dir>0?1:3))%4;
            secondsLeft.Value=Mathf.CeilToInt(Mathf.Max(0,4f-sear[(6-face.Value)%4]));
        }
        Quaternion Angle
        {
            get
            {
                int i=face.Value;
                return Quaternion.Euler(i*90,0,0);
            }
        }
        internal void Release()
        {
            if(!IsServerInitialized)return;
            grip.Value=null;
            Food.PickupLocked=false;box.isTrigger=false;body.isKinematic=false;
            body.linearVelocity=Vector3.zero;body.angularVelocity=Vector3.zero;
        }
        public override void OnStartServer()
        {
            base.OnStartServer();
            ties.Value=brown.Value=slices.Value=face.Value=0;
            if(box && Pork)box.enabled=true;
            secondsLeft.Value=4;lastPan=-100f;nextTurn=0;rolled.Value=cooked.Value=crossing.Value=false;grip.Value=null;
            paint.Value=torch.Value=0;lastStroke=-1;
            System.Array.Clear(sear,0,4);System.Array.Clear(flame,0,64);
            seen=-1;
        }
        void Update()
        {
            if(!Chashu.Get || !Food || !Food.Def || (!IsServerInitialized && !IsClientInitialized))return;
            if(IsServerInitialized && body && body.isKinematic && !Food.IsHeld && Food.PickupLocked && Pork && !Grabbed)Release();
            if(IsServerInitialized && Grabbed)
            {
                var t=grip.Value.GetComponent<TongsItem>();
                if(!t || !t.ServerHolder || Food.IsHeld){Release();return;}
                body.position=t.Tip.position+Vector3.down*(Height*Size+.02f);
                body.rotation=Quaternion.Euler(0,t.transform.eulerAngles.y,0)*Angle;
            }
            int key=System.HashCode.Combine(Food.ProductId,Food.State,ties.Value+(Rolled?8:0),brown.Value,paint.Value,torch.Value,slices.Value,Finished);
            if(key==seen && seenPaint==paint.Value && seenTorch==torch.Value)return;
            seenPaint=paint.Value;seenTorch=torch.Value;
            seen=key;
            ChashuView.Draw(this,ties.Value,brown.Value,paint.Value,torch.Value,slices.Value);
        }
        internal string Hint()
        {
            if(Tonkotsu.Get && Food.Def==Tonkotsu.Get.Ginger)return Food.State==FoodState.Peeled?"Имбирь · пилой нарезать для чашу":"Имбирь · целиком в бульон или очистить шлифмашинкой";
            if(!Pork)return Food.Def==Chashu.Get.Green?"Пила · крупные отрезки":Food.Def==Chashu.Get.Chopped?"В соус · ещё раз пилой для колечек":Food.Def.Title;
            if(!Rolled)return "Пистолет · зажми ЛКМ, чтобы свернуть пласт";
            if(!Finished && ties.Value<6)return $"Вязка {ties.Value}/6 · веди ЛКМ от метки к метке";
            if(!Finished)
            {
                int side=Side(transform.InverseTransformDirection(Vector3.down));
                return $"Корочка {FiloFinish.Count(brown.Value)}/4 · снизу {sides[side]} {((brown.Value&(1<<side))==0?secondsLeft.Value+" с":"готово")} · ЛКМ переворот · ПКМ взять";
            }
            if(ties.Value>0)return $"ПКМ вязальным пистолетом справа налево · осталось {ties.Value}";
            if(paint.Value!=Full)return $"Кистью по всем сторонам · {FiloLayers.FiloCount(paint.Value)*100/56}%";
            if(torch.Value!=Full)return $"Горелкой по глазури · {Mathf.Min(100,FiloLayers.FiloCount(torch.Value)*100/56)}%";
            return $"Пила · осталось {12-slices.Value} ломт. · надрезов {11-slices.Value}";
        }
        void OnGUI()
        {
            if(!IsClientInitialized || Event.current.type!=EventType.Repaint || !Camera.main || !Chashu.Get || !Food || !Food.Def)return;
            var cam=Camera.main;
            if(!Physics.Raycast(cam.transform.position,cam.transform.forward,out var h,7,~0,QueryTriggerInteraction.Ignore) ||
                h.collider.GetComponentInParent<ChashuPiece>()!=this)return;
            GUI.Box(new Rect(Screen.width*.5f-238,Screen.height-202,476,25),Hint());
            if(!Pork || (Finished?ties.Value==0:ties.Value==6))return;
            int i=Finished?ties.Value-1:ties.Value;
            var pos=cam.WorldToScreenPoint(transform.TransformPoint(Target(i)));
            Color prev=GUI.color;
            GUI.color=Color.black;GUI.DrawTexture(new Rect(pos.x-7,Screen.height-pos.y-7,14,14),Texture2D.whiteTexture);
            GUI.color=Color.yellow;GUI.DrawTexture(new Rect(pos.x-5,Screen.height-pos.y-5,10,10),Texture2D.whiteTexture);
            GUI.color=prev;
        }
    }
}
