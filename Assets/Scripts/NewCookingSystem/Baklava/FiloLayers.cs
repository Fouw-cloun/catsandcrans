using UnityEngine;
using CatCooks.Food.Tools;
using FishNet;
namespace CatCooks.Food
{
    public interface IFiloPan { int Layers247 {get;set;} }
    public interface IFiloRoll { int Amount247 {get;set;} bool Thin247 {get;} }
    public interface IFiloLoad { bool Fill247(ushort id); bool Spend247(ushort id); }
    public struct FiloStack
    {
        public int layer,offcuts,edges,cover,cut;
        public FiloStack(int n){layer=n&7;offcuts=(n>>3)&255;edges=(n>>11)&15;cover=(n>>15)&63;cut=(n>>21)&3;}
        public int Code=>layer|(offcuts<<3)|(edges<<11)|(cover<<15)|(cut<<21);
        public bool Accept=>layer<4 && offcuts==0 && (layer==0 || (edges==15 && cover==63));
        public string Hint=>layer==0?"Положи лист в форму · ЛКМ":
          edges!=15?"Зажми ЛКМ · веди пустым мастерком вдоль краёв":
          offcuts>0?"F пустой рукой · забери обрезки ("+offcuts+") и раскатай снова":
          layer==4?(cut==3?"Готово к выпечке":"Пила · ЛКМ по светлой линии · ручной пили вперёд-назад"):
          cover==63?"Накрой следующим листом · ЛКМ":cover==0?"Мастерок с пастой · зажми ЛКМ и размажь":"ЛКМ · размажь пасту по листу";
    }

    public static class FiloLayers
    {
        static FiloLift prefab;
        static FiloLift Art
        {
            get{if(prefab==null)prefab=Resources.Load<GameObject>("Baklava/FiloLift")?.GetComponent<FiloLift>();return prefab;}
        }
        static bool Inside(Cookware c,out BoxCollider box)
        {
            box=c.InsideVolume as BoxCollider;
            if(box==null)box=c.transform.Find("Receive")?.GetComponent<BoxCollider>();
            return box!=null;
        }
        public static bool Place(BakeTray pan,FiloLift lift,PlayerInteractor owner)
        {
            if(pan==null || !pan.IsServerInitialized || !(pan is IFiloPan state) || pan.State!=BakeTray.TrayState.Empty ||
                owner==null || lift==null || !lift.IsServerInitialized || !pan.TryGetComponent<Cookware>(out var c) || c.TotalCount!=0 ||
                !Inside(c,out _) || owner.Hand.HeldItem!=lift)return false;
            if(FiloFinish.Active(state.Layers247))return false;
            var s=new FiloStack(state.Layers247);
            int n=lift.Portions.Value, left=4-s.layer;
            if(!s.Accept || n<left || n>255)return false;
            // Allocate an equal share of the remaining batch, including odd counts.
            s.offcuts=n-(n+left-1)/left;
            s.layer++;s.edges=s.cover=s.cut=0;
            lift.Portions.Value=0;
            owner.Hand.ServerDrop(Vector3.zero);
            pan.FiloPaint=0;
            state.Layers247=s.Code;
            lift.NetworkObject.Despawn();
            return true;
        }
        static void Lift(PlayerInteractor player,DoughSheet sheet,Vector3 from,Vector3 dir)
        {
            if(!sheet.IsServerInitialized || !sheet.IsSpawned || !((object)sheet is IFiloRoll roll) ||
                !roll.Thin247 || roll.Amount247<1 || roll.Amount247>255 || Art==null)return;
            var item=Object.Instantiate(Art,from+dir*.55f,Quaternion.identity);
            item.Portions.Value=roll.Amount247;
            InstanceFinder.ServerManager.Spawn(item.gameObject);
            if(!item.IsSpawned){Object.Destroy(item.gameObject);return;}
            if(!player.Hand.ServerTryHold(item)){item.NetworkObject.Despawn();return;}
            roll.Amount247=0;
            sheet.NetworkObject.Despawn();
        }
        internal struct Nuts
        {
            public ushort walnut,pist,butter;
            public int w,p,b,m;
            public bool Read(Cookware c)
            {
                if(c.ViewCount==0 || FoodDatabase.Instance==null || Art==null || Art.Filling==null)return false;
                for(int i=0;i<c.ViewCount;i++)
                {
                    var v=c.GetView(i);
                    if(FoodStateInfo.IsSpoiled(v.State)||v.State==FoodState.Frozen)return false;
                    if(v.Product==Art.Filling.Id){m+=v.Count;continue;}
                    switch(FoodDatabase.Instance.Get(v.Product)?.Title)
                    {
                        case "Ядро грецкого ореха":walnut=v.Product;w+=v.Count;break;
                        case "Ядро фисташки":pist=v.Product;p+=v.Count;break;
                        case "Сливочное масло":butter=v.Product;b+=v.Count;break;
                        default:return false;
                    }
                }
                return w+p+m>0;
            }
            public int Batches=>Mathf.Min(w/3,p/3,b);
            public void Crush(Cookware c)
            {
                int k=Batches;if(k<=0 || c.Def==null || !c.IsServerInitialized)return;
                if(c.CountOf(walnut)<3*k || c.CountOf(pist)<3*k || c.CountOf(butter)<k)return;
                c.ServerTake(walnut,3*k);c.ServerTake(pist,3*k);c.ServerTake(butter,k);
                c.ServerAddPinch(Art.Filling.Id,FoodState.Raw,k);
            }
        }
        internal static int FiloCount(ulong bits)
        {
            int n=0;
            while(bits!=0){bits&=bits-1; n++;}
            return n;
        }
        static string hint;
        static float until;
        internal static void Say(string s){hint=s;until=Time.unscaledTime+.25f;}
        public static void Gui()
        {
            if(Time.unscaledTime>=until || string.IsNullOrEmpty(hint))return;
            float w=Mathf.Min(Screen.width-12,670);
            GUI.Box(new Rect((Screen.width-w)/2,Screen.height*.72f,w,46),hint);
        }
        // Query on owner, then repeat against the authoritative scene on the server.
        public static bool Act(PlayerInteractor player,Vector3 from,Vector3 aim,bool server,bool placing)
        {
            if(player==null || player.Hand==null || (server && !player.IsServerInitialized) ||
                !((from-player.transform.position).sqrMagnitude<9 && aim.sqrMagnitude>.9f && aim.sqrMagnitude<1.1f))return false;
            var held=player.Hand.HeldItem;
            if(held!=null && !(held is FiloLift))return false;
            if(server && placing!=(held is FiloLift))return false;
            var ray=new Ray(from,aim.normalized);
            float max=player.Reach;
            Transform blocker=null;
            foreach(var hit in Physics.RaycastAll(ray,max,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
            {
                var t=hit.collider.transform;
                if(t.IsChildOf(player.transform) || (held!=null && t.IsChildOf(held.transform)) || hit.distance>=max)continue;
                max=hit.distance;blocker=t;
            }
            if(held==null)
            {
                DoughSheet found=null;float nearest=max+.045f;
                foreach(var ds in DoughSheet.All)
                {
                    if(ds==null || ds.Kind!=DoughKind.Baklava)continue;
                    float dist;
                    if(blocker!=null && blocker.IsChildOf(ds.transform))dist=max;
                    else if(!new Plane(Vector3.up,ds.transform.position).Raycast(ray,out dist) || !ds.HeightAt(ray.GetPoint(dist),out _))continue;
                    if(dist<nearest){nearest=dist;found=ds;}
                }
                if(found!=null)
                {
                    if(server)Lift(player,found,from,aim);
                    else if((object)found is IFiloRoll r && r.Thin247)Say("Фило · F — поднять лист целиком");
                    return true;
                }
            }
            Cookware vessel=null;
            float best=player.Reach;
            foreach(var c in Cookware.All)
            {
                if(c==null || !Inside(c,out var b))continue;
                if(!c.TryGetComponent<BakeTray>(out _))continue;
                var t=b.transform;
                if(Vector3.Dot(ray.direction,t.up)>=0 || !new Plane(t.up,t.TransformPoint(b.center)).Raycast(ray,out float d) || d>best)continue;
                if(d>max+.025f && blocker!=null && !blocker.IsChildOf(c.transform))continue;
                var a=t.InverseTransformPoint(ray.GetPoint(d))-b.center;
                var u=new Vector2(a.x/b.size.x,a.z/b.size.z);
                if(Mathf.Abs(u.x)>.57f || Mathf.Abs(u.y)>.57f)continue;
                vessel=c;best=d;
            }
            if(vessel==null && blocker!=null)vessel=blocker.GetComponentInParent<Cookware>();
            if(vessel==null)return false;

            if(vessel.TryGetComponent<BakeTray>(out var pan) && pan is IFiloPan board)
            {
                if(FiloFinish.Active(board.Layers247))return false;
                var s=new FiloStack(board.Layers247);
                if(s.layer==0 && !(held is FiloLift))return false;
                if(pan.IsHeldNet || pan.State!=BakeTray.TrayState.Empty || vessel.TotalCount!=0)
                {
                    if(!server)Say("Пахлава · поставь пустую форму на стол");
                    return held is FiloLift;
                }
                if(!server)
                {
                    string action=s.Hint;
                    if(s.layer>0 && s.edges!=15)action+=" · "+FiloCount(pan.FiloPaint)+"/48";
                    else if(s.cover>0 && s.cover!=63)action+=" · "+(FiloCount(pan.FiloPaint)*100/64)+"%";
                    Say("Пахлава · лист "+s.layer+"/4\n"+action);
                }
                if(held is FiloLift flat)
                {
                    if(server)Place(pan,flat,player);
                    return true;
                }
                if(held==null)
                {
                    if(s.edges!=15 || s.offcuts==0)return false;
                    if(server && Art!=null && FiloHand.Ball(player,Art.Dough,s.offcuts,from,aim))
                    {s.offcuts=0;board.Layers247=s.Code;}
                    return true;
                }
                return false;
            }
            return false;
        }
    }
}
