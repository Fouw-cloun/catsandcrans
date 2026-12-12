using UnityEngine;
using FishNet.Object.Synchronizing;
namespace CatCooks.Food
{
    // Separate pickup: a rolled sheet must never be swallowed as loose batter.
    public sealed class FiloLift:PickupItem
    {
        public ProductDef Filling,Dough;
        public readonly SyncVar<int> Portions=new SyncVar<int>(0);
        float next;
        void FixedUpdate()
        {
            if(!IsServerInitialized || IsHeldNet || Portions.Value<=0 || Time.time<next)return;
            next=Time.time+.08f;
            foreach(var cw in Cookware.All)
            {
                if(cw==null || !cw.TryGetComponent<BakeTray>(out var pan) || !(cw.InsideVolume is BoxCollider b))continue;
                var p=b.transform.InverseTransformPoint(transform.position)-b.center;
                float y=p.y*Mathf.Abs(b.transform.lossyScale.y);
                if(Mathf.Abs(p.x)<=b.size.x*.53f && Mathf.Abs(p.z)<=b.size.z*.53f && y>=0 && y<=b.bounds.extents.y+.14f &&
                    FiloLayers.Place(pan,this,null))return;
            }
        }
        public static Mesh Sheet()
        {
            const int n=24;
            var v=new Vector3[(n+1)*(n+1)*2];
            int side=v.Length/2;
            var tri=new System.Collections.Generic.List<int>();
            void Quad(int a,int b,int c,int d){tri.AddRange(new[]{a,b,c,a,c,d});}
            for(int j=0;j<=n;j++)for(int i=0;i<=n;i++){
                float x=i*2f/n-1,z=j*2f/n-1;
                int a=j*(n+1)+i,b=a+n+1;
                v[a]=new Vector3(.43f*x*(1-.05f*z*z),.015f*Mathf.Sin(7*x+z)-.055f*(x*x+z*z),.31f*z*(1+.025f*Mathf.Sin(8*x)));
                v[a+side]=v[a]-Vector3.up*.016f;
                if(i<n && j<n){Quad(a,b,b+1,a+1);Quad(a+side,a+1+side,b+1+side,b+side);}
                if(i<n && j==0)Quad(a,a+1,a+1+side,a+side);
                if(i<n && j==n)Quad(a,a+side,a+1+side,a+1);
                if(j<n && i==0)Quad(a,a+side,b+side,b);
                if(j<n && i==n)Quad(a,b,b+side,a+side);
            }
            var m=new Mesh{name="Filo rolled",vertices=v,triangles=tri.ToArray()};m.RecalculateNormals();m.RecalculateBounds();return m;
        }
    }
}
