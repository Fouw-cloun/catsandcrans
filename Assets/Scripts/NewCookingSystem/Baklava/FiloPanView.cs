using System.Collections.Generic;
using UnityEngine;
namespace CatCooks.Food
{
    public sealed class FiloPanView:MonoBehaviour
    {
        Mesh mesh;
        Material[] mats;
        int previous=-1;
        readonly List<Vector3> v=new List<Vector3>();
        readonly List<List<int>> faces=new List<List<int>>();
        public static void Show(BakeTray pan,int code)
        {
            if(Application.isBatchMode || !pan.IsClientInitialized)return;
            FiloServingView.Tray(pan,code);
            if(FiloFinish.Active(code))code=0;
            if(!pan.TryGetComponent<FiloPanView>(out var view))
            {
                if(code==0)return;
                view=pan.gameObject.AddComponent<FiloPanView>();
            }
            if(view.previous!=code)view.Build(code);
        }
        void OnDestroy()
        {
            if(mesh!=null)Destroy(mesh);
            if(mats!=null)foreach(var m in mats)if(m!=null)Destroy(m);
        }
        void Face(int color,Vector3 a,Vector3 b,Vector3 c,Vector3 d)
        {
            int k=v.Count;v.Add(a);v.Add(b);v.Add(c);v.Add(d);
            faces[color].AddRange(new[]{k,k+1,k+2,k,k+2,k+3});
        }
        void Slab(float x,float z,float w,float l,float y,float depth,int color,float droop=0)
        {
            Vector3 P(float i,float j)=>new Vector3(i,y-droop*Mathf.Max(0,Mathf.Abs(i)-.49f,Mathf.Abs(j)-.49f),j);
            var a=P(x-w/2,z-l/2);var b=P(x-w/2,z+l/2);var c=P(x+w/2,z+l/2);var d=P(x+w/2,z-l/2);
            var q=Vector3.up*depth;
            Face(color,a,b,c,d);Face(color,d-q,c-q,b-q,a-q);
            Face(color,a,a-q,b-q,b);Face(color,b,b-q,c-q,c);Face(color,c,c-q,d-q,d);Face(color,d,d-q,a-q,a);
        }
        void Filling(int mask,int level,float y)
        {
            var rng=new System.Random(307+level);
            float R()=>(float)rng.NextDouble();
            for(int i=0;i<6;i++)
            {
                float x=(i%3-1)*.32f,z=(i/3-.5f)*.48f;
                bool on=(mask&(1<<i))!=0;
                if(on)Slab(x,z,.319f,.479f,y,.064f,2);
                for(int j=0;j<52;j++)
                {
                    float u=x+(R()-.5f)*.29f,t=z+(R()-.5f)*.45f;
                    float a=R()*6.28f,h=R()*.024f;
                    int col=3+rng.Next(3);
                    if(!on)continue;
                    var p=new Vector3(u,y+.002f,t);
                    var dx=new Vector3(Mathf.Cos(a)*.014f,0,Mathf.Sin(a)*.014f);
                    var dz=new Vector3(-dx.z,0,dx.x)*.65f;
                    var top=p+Vector3.up*(.008f+h);
                    Face(col,p-dx,p+dz,top,top);Face(col,p+dz,p+dx,top,top);
                    Face(col,p+dx,p-dz,top,top);Face(col,p-dz,p-dx,top,top);
                }
            }
        }
        void Lines(int sign,float y)
        {
            for(int i=-3;i<=3;i++)
            {
                float k=i*.25f;
                float a=Mathf.Max(-.48f,-.48f-k),b=Mathf.Min(.48f,.48f-k);
                var p=new Vector3(a,y,sign*(a+k));var q=new Vector3(b,y,sign*(b+k));
                var w=new Vector3(-sign,0,1)*.003f;
                Face(6,p-w,p+w,q+w,q-w);
            }
        }
        void Build(int code)
        {
            if(!TryGetComponent<Cookware>(out var cw) || !(cw.InsideVolume is BoxCollider box))return;
            if(mesh==null)
            {
                var go=new GameObject("Пахлава · слои");
                go.transform.SetParent(box.transform,false);
                go.transform.localPosition=box.center-Vector3.up*(box.size.y*.49f);
                go.transform.localScale=box.size;
                mesh=new Mesh{name="Пахлава"};
                go.AddComponent<MeshFilter>().sharedMesh=mesh;
                var colors=new[]{"FBE4AC","E3B66B","998237","B4C955","EBC37C","699333","79431F"};
                mats=new Material[colors.Length];
                for(int i=0;i<colors.Length;i++)
                {
                    ColorUtility.TryParseHtmlString("#"+colors[i],out var color);
                    mats[i]=new Material(Shader.Find("Universal Render Pipeline/Lit")??Shader.Find("Standard")){color=color};
                    mats[i].SetFloat("_Smoothness",i==2 ? .4f : .18f);
                    faces.Add(new List<int>());
                }
                go.AddComponent<MeshRenderer>().sharedMaterials=mats;
            }
            mesh.Clear();v.Clear();foreach(var list in faces)list.Clear();
            previous=code;var s=new FiloStack(code);
            for(int i=1;i<=s.layer;i++)
            {
                float y=.105f+(i-1)*.176f;
                Slab(0,0,.98f,.98f,y-.04f,.05f,1);
                Slab(0,0,.975f,.975f,y,.04f,0);
                if(i<s.layer)Slab(0,0,.964f,.964f,y+.077f,.075f,2);
                else
                {
                    float rim=1.02f;
                    for(int e=0;e<4;e++)
                    {
                        if((s.edges&(1<<e))!=0)continue;
                        float sign=e%2==0?-1:1;
                        bool x=e<2;
                        for(int j=0;j<12;j++)
                        {
                            float mid=(j+.5f)/12-.5f;
                            float length=.147f+.016f*Mathf.Sin(2*j+e);
                            float pos=sign*(.49f+length/2);
                            Slab(x?pos:mid,x?mid:pos,x?length:.084f,x?.084f:length,rim,.033f,0,2.4f);
                            // Bridge the sheet across the inner wall.
                            float a=sign*.47f,b=sign*.492f,l=mid-.042f,r=mid+.042f;
                            Vector3 A=x?new Vector3(a,y,l):new Vector3(l,y,a);
                            Vector3 B=x?new Vector3(a,y,r):new Vector3(r,y,a);
                            Vector3 C=x?new Vector3(b,rim,r):new Vector3(r,rim,b);
                            Vector3 D=x?new Vector3(b,rim,l):new Vector3(l,rim,b);
                            Face(0,A,B,C,D);Face(0,D,C,B,A);
                        }
                    }
                    if(s.edges==15 && s.offcuts>0)
                    {
                        // Fold trimmings onto the near corner until they are taken.
                        float width=.11f+.075f*Mathf.Clamp01(s.offcuts/18f);
                        for(int j=0;j<7;j++)
                        {
                            float t=j*.017f;
                            Slab(.31f+.012f*Mathf.Sin(3*j),-.34f+.008f*Mathf.Cos(j),width-t*.52f,.14f-t*.48f,y+.024f+t,.018f,j%3==0?1:0);
                        }
                    }
                    if(s.cover!=0)Filling(s.cover,i,y+.073f);
                    if((s.cut&1)!=0)Lines(1,y+.005f);
                    if((s.cut&2)!=0)Lines(-1,y+.006f);
                }
            }
            mesh.SetVertices(v);mesh.subMeshCount=faces.Count;
            for(int i=0;i<faces.Count;i++)mesh.SetTriangles(faces[i],i);
            mesh.RecalculateNormals();mesh.RecalculateBounds();
        }
    }
}
