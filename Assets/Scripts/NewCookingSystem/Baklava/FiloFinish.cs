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
            var cfg=Resources.Load<FiloProducts>("Baklava/FiloProducts");
            if(cfg!=null){sweet=cfg.Sweet;syrup=cfg.Syrup;}
            loaded=true;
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
        public static bool Blade(Transform blade,ushort product,int n)
        {
            Resolve();
            bool visible=n>0 && sweet!=null && product==sweet.Id;
            if(blade!=null)FiloServingView.Single(blade,visible,.245f);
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
            if(p==100)return t>0?"Пахлава испеклась · вынь форму и поставь на стол":"F · полей медовым сиропом с мастерка";
            if(p<111)return "Пахлава пропитывается · ещё "+(111-p)+" с";
            return "Пахлава · осталось "+Count(Pieces(code))+"/12 · F пустым мастерком → F на тарелку";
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
            if(p==100 && Temperature(code)==0 && tool.Spend247(syrup.Id))
            {
                board.Layers247=Pack(101,mask,0);
                Debug.Log("[Пахлава] Сироп нанесён. Пропитка 10 с.",pan);
            }
            else if(p==111 && mask!=0 && scoop.IsEmpty)
            {
                float best=float.MaxValue;int selected=-1;
                for(int i=0;i<12;i++)
                {
                    if((mask&(1<<i))==0)continue;
                    float dist=(uv-Center(i)).sqrMagnitude;
                    if(dist<best){best=dist;selected=i;}
                }
                if(selected>=0 && tool.Fill247(sweet.Id))
                {
                    mask&=~(1<<selected);
                    board.Layers247=mask==0?0:Pack(111,mask,0);
                    Debug.Log("[Пахлава] На мастерке 1 ромб. В форме "+Count(mask)+"/12.",pan);
                }
            }
            return true;
        }
        public static Vector2 Center(int i)=>new Vector2((i%4-1.5f)*.24f,(i/4-1)*.32f);

        public static bool Other(Cookware c,InteractableItem held,bool server,bool repeat)
        {
            if(c==null || repeat)return false;
            Resolve();
            if(sweet==null || syrup==null)return false;
            if(c.TryGetComponent<DessertPlate>(out var plate))
            {
                if(!server && OnPlate(c))FiloLayers.Say("★ Пахлава · порция готова · F — взять тарелку");
                if(!(held is IFiloLoad scoop))return false;
                if(!server)FiloLayers.Say(c.IsEmpty?"Пахлава · F — положить ромб на тарелку":"Тарелка занята · нужна пустая");
                if(server && c.IsServerInitialized && c.Def!=null && c.IsEmpty && c.FreeSpace>0 && scoop.Spend247(sweet.Id))
                {
                    if(c.ServerAddPinch(sweet.Id,FoodState.Ready,1,100,false)!=1)scoop.Fill247(sweet.Id);
                    else Debug.Log("[Пахлава] Сервировка · 1 порция на "+plate.name,plate);
                }
                return true;
            }
            if(!(held is IFiloLoad tool) || !c.TryGetComponent<CookwareHeat>(out var heat) || c.TryGetComponent<BakeTray>(out _))return false;
            int w=0,h=0,s=0;ushort wi=0,hi=0,si=0;
            var db=FoodDatabase.Instance;if(db==null)return false;
            for(int i=0;i<c.ViewCount;i++)
            {
                var v=c.GetView(i);
                if(v.State==FoodState.Frozen || FoodStateInfo.IsSpoiled(v.State))return false;
                switch(db.Get(v.Product)?.Title)
                {
                    case "Мёд":case "Мед":hi=v.Product;h+=v.Count;break;
                    case "Сахар":si=v.Product;s+=v.Count;break;
                    case "Вода":wi=v.Product;w+=v.Count;break;
                    default:return false;
                }
            }
            if(h==0)return false;
            bool ready=w>=3 && w<=6 && h>=3 && h<=4 && s>=3 && s<=5 && heat.TemperatureC>=75f;
            if(!server)FiloLayers.Say("Сироп · вода "+w+"/3–6 · мёд "+h+"/3–4 · сахар "+s+"/3–5 · "+Mathf.FloorToInt(heat.TemperatureC)+" °C\n"+
                (ready?"F пустым мастерком — собрать сироп на всю форму":"Проверь пропорции и нагрей до 75 °C"));
            if(server && ready && c.IsServerInitialized && c.CountOf(wi)==w && c.CountOf(hi)==h && c.CountOf(si)==s && tool.Fill247(syrup.Id))
            {
                c.ServerTake(wi,w);c.ServerTake(hi,h);c.ServerTake(si,s);
                Debug.Log("[Пахлава] Сироп на мастерке. F по испечённой форме.",c);
            }
            return true;
        }
    }
}
