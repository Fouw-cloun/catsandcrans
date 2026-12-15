using System.Collections.Generic;
using UnityEngine;
namespace CatCooks.Food
{
    public sealed class FiloPanView:MonoBehaviour
    {
        Mesh mesh;
        Material[] mats;
        int previous=-1;
        ulong paint;
        MeshFilter paste, scraps;
        readonly List<Vector3> v=new List<Vector3>();
        readonly List<List<int>> faces=new List<List<int>>();
        public static void Show(BakeTray pan,int code)
        {
            if(Application.isBatchMode || !pan.IsClientInitialized)return;
            // Oven temperature changes do not affect the mesh.
            if(FiloFinish.Active(code))code=FiloFinish.Flag|(FiloFinish.Pieces(code)<<7)|FiloFinish.Progress(code);
            if(!pan.TryGetComponent<FiloPanView>(out var view))
            {
                if(code==0)return;
                view=pan.gameObject.AddComponent<FiloPanView>();
            }
            if(view.previous!=code || view.paint!=pan.FiloPaint)
            {
                view.paint=pan.FiloPaint;
                view.Build(code);
            }
        }
        void OnDestroy()
        {
            if(mesh!=null)Destroy(mesh);
            if(paste!=null)Destroy(paste.sharedMesh);
            if(scraps!=null)Destroy(scraps.sharedMesh);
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
        static readonly Vector2[] tips={Vector2.right,Vector2.down,Vector2.left,Vector2.up};
        static readonly Color raw=new Color(.984f,.894f,.675f);
        void Pastry(int mask,int progress,int wet)
        {
            float bake=Mathf.Clamp01(progress/100f);
            mats[0].color=Color.Lerp(raw,new Color(.94f,.52f,.115f),bake);
            mats[1].color=Color.Lerp(new Color(.89f,.71f,.42f),new Color(.65f,.29f,.07f),bake);
            mats[0].SetFloat("_Smoothness",progress>100 ? .72f : .19f);
            var corners=new Vector3[4];
            const float top=.633f;
            for(int i=0;i<12;i++)
            {
                if((mask&(1<<i))==0)continue;
                Vector2 c=FiloFinish.Center(i);
                int n=0;
                var mid=Vector3.zero;
                foreach(var tip in tips)
                {
                    Vector2 t=c+tip*.24f;
                    if(Mathf.Abs(t.x)>.481f || Mathf.Abs(t.y)>.481f)continue;
                    corners[n]=new Vector3(t.x,top,t.y);
                    mid+=corners[n++];
                }
                mid/=n;
                for(int j=0;j<n;j++)
                {
                    var a=corners[j];var b=corners[(j+1)%n];
                    Face((wet&(1<<i))!=0 ? 7 : 0,mid,a,b,mid);
                    for(int layer=0;layer<4;layer++)
                    {
                        var u=a-Vector3.up*(layer*.176f);var w=b-Vector3.up*(layer*.176f);
                        Vector3 crust=Vector3.up*.055f, bottom=Vector3.up*.09f;
                        Face(0,u,u-crust,w-crust,w);
                        Face(1,u-crust,u-bottom,w-bottom,w-crust);
                        if(layer<3)Face(2,u-bottom,u-Vector3.up*.176f,w-Vector3.up*.176f,w-bottom);
                    }
                }
                Face(1,corners[n-1]-Vector3.up*.618f,corners[n-2]-Vector3.up*.618f,
                    corners[n-3]-Vector3.up*.618f,corners[0]-Vector3.up*.618f);
                if(progress>0)
                {
                    var rand=new System.Random(481+i);
                    for(int k=0;k<23;k++)
                    {
                        float a=(float)rand.NextDouble()*6.28f, r=(float)rand.NextDouble()*.048f;
                        var p=mid+new Vector3(Mathf.Cos(a)*r,.001f,Mathf.Sin(a)*r);
                        float d=(.004f+.009f*(float)rand.NextDouble())*bake;
                        var x=new Vector3(d*Mathf.Cos(a),0,d*Mathf.Sin(a));
                        var z=new Vector3(-x.z,0,x.x)*.75f;
                        var peak=p+Vector3.up*d*2;
                        int color=3+rand.Next(3);
                        Face(color,p+x,p-z,peak,peak);Face(color,p-z,p-x,peak,peak);
                        Face(color,p-x,p+z,peak,peak);Face(color,p+z,p+x,peak,peak);
                    }
                }
            }
            for(int line=0;line<6;line++)
            {
                FiloFinish.Segment(line,out var a,out var b);
                bool cut=(paint&(1UL<<line))!=0;
                int steps=line%3==1?32:16;
                for(int j=0;j<steps;j++)
                {
                    if(!cut && j%2==1)continue;
                    var m=Vector2.Lerp(a,b,(j+.5f)/steps);
                    if(mask!=4095)
                    {
                        bool present=false;
                        for(int i=0;i<12;i++)
                        {
                            var d=m-FiloFinish.Center(i);
                            if((mask&(1<<i))!=0 && Mathf.Abs(d.x)+Mathf.Abs(d.y)<.241f)present=true;
                        }
                        if(!present)continue;
                    }
                    var p=Vector2.Lerp(a,b,j/(float)steps);var q=Vector2.Lerp(a,b,(j+1f)/steps);
                    float h=top+.002f+line*.0002f;
                    var u=new Vector3(p.x,h,p.y);var v2=new Vector3(q.x,h,q.y);
                    var w=Vector3.Cross(v2-u,Vector3.up).normalized*(cut ? .0045f : .0018f);
                    Face(cut?6:1,u-w,u+w,v2+w,v2-w);
                }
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
                var colors=new[]{"FBE4AC","E3B66B","998237","B4C955","EBC37C","699333","79431F","FFAA35"};
                mats=new Material[colors.Length];
                for(int i=0;i<colors.Length;i++)
                {
                    ColorUtility.TryParseHtmlString("#"+colors[i],out var color);
                    mats[i]=new Material(Shader.Find("Universal Render Pipeline/Lit")??Shader.Find("Standard")){color=color};
                    mats[i].SetFloat("_Smoothness",i==2 ? .4f : .18f);
                    faces.Add(new List<int>());
                }
                mats[7].SetFloat("_Smoothness",.86f);
                go.AddComponent<MeshRenderer>().sharedMaterials=mats;
                var ball=new GameObject("Фило · ком обрезков");
                ball.transform.SetParent(go.transform,false);
                scraps=ball.AddComponent<MeshFilter>();
                scraps.sharedMesh=FiloHand.Shape();
                ball.AddComponent<MeshRenderer>().sharedMaterial=mats[0];
                var surface=new GameObject("Пахлава · мазки");
                surface.transform.SetParent(go.transform,false);
                paste=surface.AddComponent<MeshFilter>();
                paste.sharedMesh=new Mesh{name="Паста на листе"};
                surface.AddComponent<MeshRenderer>();
            }
            mesh.Clear();v.Clear();foreach(var list in faces)list.Clear();
            int old=previous;
            previous=code;
            scraps.gameObject.SetActive(false);
            bool oven=FiloFinish.Active(code);
            var s=new FiloStack(oven?0:code);
            mats[0].color=raw; mats[0].SetFloat("_Smoothness",.18f);
            mats[1].color=new Color(.89f,.71f,.42f);
            paste.transform.localPosition=Vector3.up*(.105f+(s.layer-1)*.176f);
            FiloPasteView.Sheet(paste,s.cover==0 ? 0UL : s.cover==63 ? ulong.MaxValue : paint);
            if(oven || (s.layer==4 && s.edges==15))
            {
                int progress=oven ? FiloFinish.Progress(code) : 0;
                int mask=progress>=111 ? FiloFinish.Pieces(code) : FiloFinish.All;
                int wet=progress>100 ? FiloFinish.All : progress==100 ? FiloFinish.All ^ FiloFinish.Pieces(code) : 0;
                if(old>=0 && FiloFinish.Active(old) && FiloFinish.Progress(old)==100)
                {
                    int added=wet&FiloFinish.Pieces(old);
                    for(int i=0;i<12;i++)
                    {
                        if((added&(1<<i))==0)continue;
                        var pos=FiloFinish.Center(i);
                        if(i>=4)pos*=.84f;
                        var hit=box.transform.TransformPoint(box.center+Vector3.Scale(box.size,new Vector3(pos.x,.16f,pos.y)));
                        LiquidFx.Splash(hit,box.transform.up,new Color(1f,.58f,.08f),6,.023f,.52f);
                    }
                }
                Pastry(mask,progress,wet);
            }
            else for(int i=1;i<=s.layer;i++)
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
                            if((paint&(1UL<<(e*12+j)))!=0)continue;
                            float l=j/12f-.5f,r=(j+1)/12f-.5f;
                            Vector3 Fold(float u,int step)
                            {
                                float wave=Mathf.Sin(u*19f+e)*.014f+Mathf.Cos(u*31f)*.006f;
                                float across=step==0 ? .472f : step==1 ? .49f : step==2 ? .54f : .618f+wave;
                                float high=step==0 ? y : step==1 ? rim : step==2 ? rim+.035f+wave : rim-.24f+wave*4;
                                return x ? new Vector3(sign*across,high,u) : new Vector3(u,high,sign*across);
                            }
                            for(int k=0;k<3;k++)
                            {
                                var a=Fold(l,k);var b=Fold(r,k);var c=Fold(r,k+1);var d=Fold(l,k+1);
                                Face(0,a,b,c,d);Face(0,d,c,b,a);
                            }
                            var end=Fold(l,3);var next=Fold(r,3);
                            Face(1,end,next,next-Vector3.up*.03f,end-Vector3.up*.03f);
                            Face(1,next,end,end-Vector3.up*.03f,next-Vector3.up*.03f);
                        }
                    }
                    if(s.edges==15 && s.offcuts>0)
                    {
                        var t=scraps.transform;
                        var scale=t.parent.lossyScale;
                        float x=Mathf.Max(.001f,Mathf.Abs(scale.x)),z=Mathf.Max(.001f,Mathf.Abs(scale.z));
                        float h=Mathf.Max(.001f,Mathf.Abs(scale.y));
                        float r=Mathf.Min(x,z)*(.075f+.052f*Mathf.Pow(s.offcuts/18f,1f/3f));
                        t.localScale=new Vector3(r/(.233f*x),r/(.14f*h),r/(.2f*z));
                        t.localPosition=new Vector3(.29f,y+.093f*t.localScale.y,-.29f);
                        scraps.gameObject.SetActive(true);
                    }
                }
            }
            mesh.SetVertices(v);mesh.subMeshCount=faces.Count;
            for(int i=0;i<faces.Count;i++)mesh.SetTriangles(faces[i],i);
            mesh.RecalculateNormals();mesh.RecalculateBounds();
        }
    }
}
