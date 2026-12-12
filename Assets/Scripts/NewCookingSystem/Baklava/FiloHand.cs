using UnityEngine;
using FishNet.Object;
using FishNet;

namespace CatCooks.Food
{
    public static class FiloHand
    {
        public const string Path="Baklava/FiloPortion";
        public static int Pieces(int n) => n>0?1:0;
        public static int Next(int n) => n;
        static ProductDef Product(Cookware tray)
        {
            if(tray==null || !tray.IsBankaTray || tray.ViewCount<1)return null;
            var v=tray.GetView(0);
            if(v.Count<=0 || (v.State!=FoodState.Kneaded && v.State!=FoodState.Proofed))return null;
            for(int i=1;i<tray.ViewCount;i++)
            {
                var more=tray.GetView(i);
                if(more.Product!=v.Product || (more.State!=FoodState.Kneaded && more.State!=FoodState.Proofed))return null;
            }
            var def=FoodDatabase.Instance?.Get(v.Product);
            return def!=null && def.Title=="Тесто фило"?def:null;
        }

        public static Cookware Aim(PlayerInteractor player, Vector3 origin, Vector3 direction)
        {
            if(player==null || player.Hand==null || player.Hand.HasItem || !(direction.sqrMagnitude>=.9f && direction.sqrMagnitude<=1.1f) ||
                !((origin-player.transform.position).sqrMagnitude<=9f))return null;
            var ray=new Ray(origin,direction.normalized);
            float reach=player.Reach;
            Cookware best=null;
            foreach(var tray in Cookware.All)
            {
                if(tray==null || !tray.IsBankaTray || Product(tray)==null)continue;
                var box=tray.transform.Find("Receive")?.GetComponent<BoxCollider>();
                if(box==null)box=tray.InsideVolume as BoxCollider;
                if(box==null)continue;
                var t=box.transform;
                var mid=t.TransformPoint(box.center-box.size.y*.32f*Vector3.up);
                if(!new Plane(t.up,mid).Raycast(ray,out float dist) || dist>reach || Vector3.Dot(ray.direction,t.up)>=0f) continue;
                var p=t.InverseTransformPoint(ray.GetPoint(dist))-box.center;
                if(Mathf.Abs(p.x)>box.size.x*.47f || Mathf.Abs(p.z)>box.size.z*.47f)continue;
                bool blocked=false;
                foreach(var h in Physics.RaycastAll(ray,dist,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
                {
                    if(h.collider.transform.IsChildOf(tray.transform) || h.collider.transform.IsChildOf(player.transform))continue;
                    blocked=true;break;
                }
                if(!blocked){best=tray;reach=dist;}
            }
            return best;
        }

        public static void Give(PlayerInteractor player,NetworkObject target,Vector3 from,Vector3 dir)
        {
            if(target==null || !player.IsServerInitialized || !target.TryGetComponent<Cookware>(out var tray) ||
                !tray.IsServerInitialized || Aim(player,from,dir)!=tray)return;
            var def=Product(tray);
            if(def==null)return;
            var pf=Resources.Load<GameObject>(Path);
            var sheet=DoughSheetDump.BallPrefab;
            if(pf==null || !pf.TryGetComponent<FoodPiece>(out _) || sheet==null || !sheet.TryGetComponent<DoughSheet>(out _))
            { Debug.LogWarning("[Фило] Проверь заготовку и префаб пласта в меню Пахлава → 1.3",tray);return; }
            int amount=Next(tray.CountOf(def.Id));
            if(amount<=0)return;
            Ball(player,def,amount,from,dir,tray);
        }
        public static bool Ball(PlayerInteractor player,ProductDef def,int amount,Vector3 from,Vector3 dir,Cookware tray=null)
        {
            var pf=Resources.Load<GameObject>(Path);
            if(pf==null || DoughSheetDump.BallPrefab==null || amount<=0 || amount>255 || player.Hand.HasItem)return false;
            var go=Object.Instantiate(pf,from+dir.normalized*.45f,Quaternion.identity);
            var fp=go.GetComponent<FoodPiece>();
            bool held=false;
            try
            {
                fp.ServerPreset(def,FoodState.Kneaded,100,0,100);
                InstanceFinder.ServerManager.Spawn(go);
                if(!fp.IsSpawned)return false;
                fp.ServerSetCount(amount);
                var carry=go.AddComponent<DoughSheetCarry>();
                carry.Kind=DoughKind.Baklava;
                if(!player.Hand.ServerTryHold(fp))return false;
                held=true;
                if(tray!=null)tray.ServerTake(def.Id,amount);
                return true;
            }
            finally
            {
                if(!held && go!=null)
                {
                    if(fp.IsSpawned)fp.NetworkObject.Despawn();
                    else Object.Destroy(go);
                }
            }
        }

        public static Mesh Shape()
        {
            const int N=64,H=32;
            var verts=new Vector3[N*(H+1)];
            var tris=new int[N*6*(H-1)];
            int at=0;
            for(int j=0;j<=H;j++)
            for(int i=0;i<N;i++)
            {
                float a=i*2*Mathf.PI/N, v=j*Mathf.PI/H;
                float r=Mathf.Sin(v), u=Mathf.Cos(v);
                float x=r*Mathf.Cos(a),z=r*Mathf.Sin(a);
                float edge=1+.035f*Mathf.Cos(3*a+.7f)*r+.019f*Mathf.Sin(5*a)*r;
                float cut=z+.24f*Mathf.Sin(3*x)-.12f;
                float crease=Mathf.Exp(-cut*cut*130f)*Mathf.Clamp01(1.3f-2*x*x)*Mathf.Max(0,u);
                float fold=Mathf.Exp(-Mathf.Pow((cut-.16f)*5,2))*Mathf.Max(0,u);
                float y=u<0?Mathf.Max(-.60f,u):u*(1+.055f*Mathf.Sin(6*x+z))-.14f*crease+.085f*fold;
                int k=j*N+i, b=j*N+(i+1)%N;
                verts[k]=new Vector3(.233f*x*edge,.155f*y,.20f*z*edge);
                if(j==H)continue;
                if(j>0){tris[at++]=k;tris[at++]=b;tris[at++]=k+N;}
                if(j<H-1){tris[at++]=k+N;tris[at++]=b;tris[at++]=b+N;}
            }
            var m=new Mesh{name="Фило · складка",vertices=verts,triangles=tris};
            m.RecalculateNormals();m.RecalculateBounds();return m;
        }
    }
}
