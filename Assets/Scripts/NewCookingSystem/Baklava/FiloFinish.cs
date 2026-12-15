using UnityEngine;
using CatCooks.Food.Tools;
namespace CatCooks.Food
{
    public static class FiloFinish
    {
        public const int Flag=1<<29, All=4095;
        static ProductDef sweet, syrup;
        static bool loaded;
        static void Resolve()
        {
            if(loaded)return;
            var cfg=FiloProducts.Get;
            if(cfg!=null){sweet=cfg.Sweet;syrup=cfg.Syrup;}
            loaded=true;
        }
        public const int BatchSize=12;
        public static bool IsSyrup(ushort id)
        {
            Resolve();
            return syrup!=null && id==syrup.Id;
        }
        // At 100% the mask tracks dry portions. Once fully glazed it becomes the serving mask.
        public static int Pour(BakeTray pan,int amount,Vector2 uv)
        {
            if(pan==null || !pan.IsServerInitialized || pan.IsHeldNet || amount<=0)return 0;
            int code=pan.Layers247;
            if(!Active(code) || Progress(code)!=100 || Temperature(code)!=0)return 0;
            int dry=Pieces(code),used=0;
            while(dry!=0 && used<amount)
            {
                int best=-1;
                float distance=float.MaxValue;
                for(int i=0;i<BatchSize;i++)
                {
                    if((dry&(1<<i))==0)continue;
                    float d=(Center(i)-uv).sqrMagnitude;
                    if(d<distance){best=i;distance=d;}
                }
                if(best<0)break;
                dry&=~(1<<best);
                used++;
            }
            if(used>0)pan.Layers247=dry==0?Pack(101,All,0):Pack(100,dry,0);
            return used;
        }
        public static bool Active(int code)=>(code&Flag)!=0;
        public static int Progress(int code)=>code&127;
        public static int Pieces(int code)=>(code>>7)&All;
        static int Temperature(int code)=>(code>>19)&511;
        static int Pack(int pct,int pieces,int oven)=>Flag|pct|(pieces<<7)|(oven<<19);
        public static int Count(int mask)
        {
            int n=0;while(mask>0){n+=mask&1;mask>>=1;}return n;
        }
        public static FoodState State(ushort product)
        {
            Resolve();
            return (sweet!=null && product==sweet.Id)||(syrup!=null && product==syrup.Id)?FoodState.Ready:FoodState.Raw;
        }
        public static bool OnPlate(Cookware c)
        {
            Resolve();
            return sweet!=null && c!=null && c.TotalCount==1 && c.CountOf(sweet.Id)==1;
        }
        public static bool Blade(Transform blade,ushort product,int n,bool half)
        {
            Resolve();
            bool visible=n>0 && sweet!=null && product==sweet.Id;
            if(blade!=null)FiloServingView.Single(blade,visible,.245f,half);
            return visible;
        }
        // Only the server advances cooking. The existing Layers247 SyncVar also carries the remaining pieces.
        public static bool Tick(BakeTray pan,BakeOven oven,ref float fraction)
        {
            if(!pan.IsServerInitialized || !(pan is IFiloPan board))return false;
            int code=board.Layers247;
            if(!Active(code))
            {
                var s=new FiloStack(code);
                if(s.layer!=4 || s.edges!=15 || s.cut!=3 || s.offcuts!=0)return false;
                fraction=0;code=Pack(0,All,0);
            }
            int p=Progress(code),temperature=oven==null || pan.IsHeldNet?0:Mathf.Clamp(Mathf.RoundToInt(oven.TemperatureC),1,511);
            bool baking=p<100 && temperature>=150;
            if(baking || (p>100 && p<111))
            {
                fraction+=Time.deltaTime*(baking?Mathf.Clamp(temperature/180f,.6f,1.5f)*oven.BakeSpeed*100f/60f:1f);
                int step=Mathf.FloorToInt(fraction);
                fraction-=step;
                p=Mathf.Min(baking?100:111,p+step);
                if(p==100 || p==111)fraction=0;
            }
            int next=Pack(p,Pieces(code),p>100?0:temperature);
            if(board.Layers247!=next)board.Layers247=next;
            return baking && p<100;
        }
        public static void OvenHud(BakeTray pan,int code)
        {
            if(Event.current.type!=EventType.Repaint || Progress(code)>=100 || Temperature(code)==0)return;
            var cam=Camera.main;
            if(cam==null || Vector3.Distance(cam.transform.position,pan.transform.position)>7f)return;
            var p=cam.WorldToScreenPoint(pan.transform.position+Vector3.up*.45f);
            if(p.z<=0 || Mathf.Abs(p.x-Screen.width*.5f)>Screen.width*.33f)return;
            GUI.Box(new Rect(p.x-176,Screen.height-p.y-15,352,30),Describe(code));
        }
        public static string Describe(int code)
        {
            int p=Progress(code),t=Temperature(code);
            if(p<100)return "Пахлава · выпечка "+p+"% · "+(t==0?"ЛКМ на решётку духовки":t+" °C · "+(t<150?"нагрей до 150 °C":"закрой дверцу"));
            if(p==100)return t>0?"Пахлава испеклась · вынь форму и поставь на стол":"Сироп · полито "+(BatchSize-Count(Pieces(code)))+"/12 · ПКМ мастерком или половником";
            if(p<111)return "Пахлава пропитывается · ещё "+(111-p)+" с";
            return "Пахлава · осталось "+Count(Pieces(code))+"/12 · ЛКМ мастерком → ПКМ на тарелку";
        }
        public static bool PanAction(BakeTray pan,IFiloPan board,InteractableItem held,Vector2 uv,bool server,bool repeat)
        {
            int code=board.Layers247;
            if(!server)FiloLayers.Say(Describe(code));
            if(!(held is ScoopItem scoop) || !(held is IFiloLoad tool))return false;
            if(!server || repeat || !pan.IsServerInitialized || pan.IsHeldNet)return true;
            Resolve();
            if(sweet==null || syrup==null)return true;
            int p=Progress(code),mask=Pieces(code);
            if(p==100 && scoop.CarriesFilo(syrup.Id))
            {
                int used=Pour(pan,scoop.LoadCount,uv);
                if(used>0)scoop.SpendSyrup(used);
            }
            else if(p==111 && mask!=0 && scoop.IsEmpty)
            {
                float best=.251f;int selected=-1;
                for(int i=0;i<12;i++)
                {
                    var offset=uv-Center(i);
                    float dist=Mathf.Abs(offset.x)+Mathf.Abs(offset.y);
                    if(dist<best){best=dist;selected=i;}
                }
                if(selected>=0 && (mask&(1<<selected))!=0 && tool.Fill247(sweet.Id))
                {
                    scoop.FiloEdge=selected>=4;
                    mask&=~(1<<selected);
                    board.Layers247=mask==0?0:Pack(111,mask,0);
                    Debug.Log("[Пахлава] На мастерке 1 порция. В форме "+Count(mask)+"/12.",pan);
                }
            }
            return true;
        }
        // The six diagonals partition the rectangle into four diamonds and eight edge halves.
        public static void Segment(int i,out Vector2 a,out Vector2 b)
        {
            float k=(i%3-1)*.48f, sign=i<3?1:-1;
            float x0=Mathf.Max(-.48f,-.48f-sign*k), x1=Mathf.Min(.48f,.48f-sign*k);
            a=new Vector2(x0,sign*x0+k); b=new Vector2(x1,sign*x1+k);
        }
        public static Vector2 Center(int i)
        {
            float x=i%2==0?-.24f:.24f;
            if(i<2)return new Vector2(x,0);
            if(i<4)return new Vector2(0,x);
            if(i<8)return new Vector2(x,i<6?-.48f:.48f);
            return new Vector2(i<10?-.48f:.48f,x);
        }

        internal struct Glaze
        {
            public int water,honey,sugar;
            ushort wi,hi,si;
            public bool Ready;
            public int Doses;
            public bool Balanced => water>=3 && water<=6 && honey>=3 && honey<=4 && sugar>=3 && sugar<=8;
            public bool Read(Cookware c)
            {
                if(c==null || c.ViewCount==0 || c.Def==null)return false;
                Resolve();
                if(syrup==null)return false;
                var db=FoodDatabase.Instance;
                if(db==null)return false;
                for(int i=0;i<c.ViewCount;i++)
                {
                    var v=c.GetView(i);
                    if(v.State==FoodState.Frozen || FoodStateInfo.IsSpoiled(v.State))return false;
                    if(v.Product==syrup.Id)
                    {
                        Doses=c.CountOf(syrup.Id);
                        Ready=Doses>0 && c.TotalCount==Doses;
                        return Ready;
                    }
                    switch(db.Get(v.Product)?.Title)
                    {
                        case "Мёд": case "Мед":hi=v.Product;honey+=v.Count;break;
                        case "Сахар":si=v.Product;sugar+=v.Count;break;
                        case "Вода":wi=v.Product;water+=v.Count;break;
                        default:return false;
                    }
                }
                return water>0 && honey>0 && sugar>0;
            }
            public string Hint(float temperature)
            {
                if(Ready)return "<b>Медовый сироп · готов</b>\nЛКМ мастерком или половником · осталось "+Doses+" порц.";
                string action=!Balanced ? "Проверь количество порций" :
                    temperature<75f ? "Нагрей до 75 °C" : "Сироп густеет";
                return $"<b>Сироп для пахлавы · {temperature:0} °C</b>\nВода {water}/3–6 · мёд {honey}/3–4 · сахар {sugar}/3–8 порц.\n{action}";
            }
            public bool Cook(Cookware c)
            {
                if(!c.IsServerInitialized || !Balanced || c.Def==null || c.TotalCount!=water+honey+sugar ||
                   c.CountOf(wi)!=water || c.CountOf(hi)!=honey || c.CountOf(si)!=sugar)return false;
                c.ServerTake(wi,water); c.ServerTake(hi,honey); c.ServerTake(si,sugar);
                c.ServerAddPinch(syrup.Id,FoodState.Poured,BatchSize,100,false);
                Debug.Log("[Пахлава] Медовый сироп · 12 порций на форму",c);
                return true;
            }
        }

        public static bool SpecialLoad(ScoopItem tool)
        {
            Resolve();
            return !tool.IsEmpty && ((sweet!=null && tool.CarriesFilo(sweet.Id)) ||
                (syrup!=null && tool.CarriesFilo(syrup.Id)));
        }

        // Include open vessels with a trigger at their mouth, even if the ray misses the bottom.
        public static Cookware Aim(Ray ray,float reach,Transform tool,Transform camera,out Vector3 point)
        {
            point=ray.origin;
            Cookware vessel=null;
            var player=camera.GetComponentInParent<PlayerHand>();
            foreach(var h in Physics.RaycastAll(ray,reach,~0,QueryTriggerInteraction.Collide))
            {
                if(h.distance>=reach || h.distance<.05f || h.transform.IsChildOf(tool) ||
                   (player!=null && h.transform.IsChildOf(player.transform)))continue;
                var c=h.collider.GetComponentInParent<Cookware>();
                if(c==null && h.collider.isTrigger)continue;
                if(c!=null && h.collider.isTrigger && h.collider!=c.InsideVolume)continue;
                vessel=c; point=h.point; reach=h.distance;
            }
            return vessel;
        }
        public static bool Mouse(Cookware c,ScoopItem tool,Vector3 point,bool apply,bool server)
        {
            Resolve();
            if(c==null || syrup==null || sweet==null || (server && !c.IsServerInitialized))return false;
            if(c.TryGetComponent<BakeTray>(out var pan) && Active(pan.Layers247))
            {
                if(!(c.InsideVolume is BoxCollider box))return true;
                var local=box.transform.InverseTransformPoint(point)-box.center;
                var uv=new Vector2(local.x/box.size.x,local.z/box.size.z);
                if(Mathf.Abs(uv.x)>.58f || Mathf.Abs(uv.y)>.58f)return true;
                if(apply ? tool.CarriesFilo(syrup.Id) : tool.IsEmpty)
                    PanAction(pan,pan,tool,uv,server,false);
                return true;
            }
            if(apply && tool.CarriesFilo(sweet.Id) && c.TryGetComponent<DessertPlate>(out var plate))
            {
                if(!server)FiloLayers.Say(c.IsEmpty?"Пахлава · подача":"Тарелка занята · нужна пустая");
                if(server && c.Def!=null && c.IsEmpty && c.FreeSpace>0 && tool.Spend247(sweet.Id))
                {
                    if(c.ServerAddPinch(sweet.Id,FoodState.Ready,1,100,false)!=1)tool.Fill247(sweet.Id);
                    else
                    {
                        plate.FiloEdge=tool.FiloEdge;
                        Debug.Log("[Пахлава] Сервировка · 1 порция на "+plate.name,plate);
                    }
                }
                return true;
            }
            if(apply || !tool.IsEmpty)return false;
            var glaze=new Glaze();
            if(!glaze.Read(c))return false;
            if(!glaze.Ready)
            {
                if(!glaze.Balanced || !c.TryGetComponent<CookwareHeat>(out var heat))return false;
                if(!server)FiloLayers.Say(heat.TemperatureC<75f?"Сироп · нагрей до 75 °C":"Сироп густеет · подожди");
                return true;
            }
            if(server)tool.TakeSyrup(c,syrup.Id);
            return true;
        }
    }
}
