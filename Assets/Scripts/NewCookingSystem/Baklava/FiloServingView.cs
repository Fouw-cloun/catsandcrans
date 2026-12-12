using System.Collections.Generic;
using UnityEngine;
namespace CatCooks.Food
{
    // One shared mesh with a small colour palette. No extra colliders or network objects.
    public sealed class FiloServingView:MonoBehaviour
    {
        static Mesh diamond;
        static readonly Material[] finishes=new Material[6];
        readonly List<MeshRenderer> pieces=new List<MeshRenderer>();
        int last=-1;
        static Mesh Model()
        {
            if(diamond!=null)return diamond;
            var verts=new List<Vector3>();var uv=new List<Vector2>();var tris=new List<int>();
            void Tri(Vector3 a,Vector3 b,Vector3 c,int col)
            {
                int k=verts.Count;verts.Add(a);verts.Add(b);verts.Add(c);
                for(int i=0;i<3;i++){uv.Add(new Vector2((col+.5f)/8f,.5f));tris.Add(k+i);}
            }
            Vector3 Corner(int i,float r,float y)
            {
                switch(i%4){
                    case 0:return new Vector3(r,y,0);
                    case 1:return new Vector3(0,y,-r);
                    case 2:return new Vector3(-r,y,0);
                    default:return new Vector3(0,y,r);
                }
            }
            void Ring(float lo,float hi,float r,float top,int col)
            {
                for(int i=0;i<4;i++)
                {
                    Vector3 a=Corner(i,r,lo),b=Corner(i+1,r,lo),c=Corner(i+1,top,hi),d=Corner(i,top,hi);
                    Tri(a,b,c,col);Tri(a,c,d,col);
                }
            }
            for(int i=0;i<4;i++)
            {
                float y=i*.24f;
                Ring(y,y+.065f,.45f,.485f,1);
                Ring(y+.065f,y+.09f,.485f,.46f,0);
                Ring(y+.09f,y+.145f,.46f,.49f,2);
                if(i<3)Ring(y+.145f,y+.24f,.45f,.45f,3);
            }
            Ring(.865f,.93f,.49f,.455f,1);
            Ring(.93f,.97f,.455f,.41f,0);
            for(int i=0;i<4;i++)
            {
                Tri(Corner(i,.41f,.97f),Corner(i+1,.41f,.97f),Vector3.up,i%2==0?1:2);
                Tri(Corner(i+1,.45f,0),Corner(i,.45f,0),Vector3.zero,2);
            }
            var rnd=new System.Random(249);
            float R()=>(float)rnd.NextDouble();
            for(int i=0;i<32;i++)
            {
                float angle=R()*Mathf.PI*2,r=R()*.165f;
                var center=new Vector3(r*Mathf.Cos(angle),.99f,r*Mathf.Sin(angle));
                float a=R()*6.28f;
                var x=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a))*(.019f+.033f*R());
                var z=new Vector3(-x.z,0,x.x)*.68f;
                var tip=center+Vector3.up*(.04f+.09f*R());
                int shade=4+rnd.Next(4);
                Tri(center+x,center-z,tip,shade);Tri(center-z,center-x,tip,shade);
                Tri(center-x,center+z,tip,shade);Tri(center+z,center+x,tip,shade);
            }
            diamond=new Mesh{name="Пахлава · слоёный ромб",hideFlags=HideFlags.DontSave};
            diamond.SetVertices(verts);diamond.SetUVs(0,uv);diamond.SetTriangles(tris,0);
            diamond.RecalculateNormals();diamond.RecalculateBounds();return diamond;
        }
        static Material Look(int stage)
        {
            if(finishes[stage]!=null)return finishes[stage];
            string[] pale={"FFF0C3","F6DA94","EBC985","94803C","778E32","A3B840","CFD65D","E4B064"};
            string[] baked={"FFD67C","E69732","BB5B17","755018","61801E","94AD25","D9D958","FFE5A0"};
            var tex=new Texture2D(8,1,TextureFormat.RGBA32,false){filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp,hideFlags=HideFlags.DontSave};
            for(int i=0;i<8;i++){
                ColorUtility.TryParseHtmlString("#"+pale[i],out var a);
                ColorUtility.TryParseHtmlString("#"+baked[i],out var b);
                tex.SetPixel(i,0,Color.Lerp(a,b,Mathf.Min(1,stage/4f)));
            }
            tex.Apply(false,true);
            var mat=new Material(Shader.Find("Universal Render Pipeline/Lit")??Shader.Find("Standard")){hideFlags=HideFlags.DontSave};
            mat.mainTexture=tex;
            if(mat.HasProperty("_BaseMap"))mat.SetTexture("_BaseMap",tex);
            mat.SetFloat("_Smoothness",stage==5 ? .74f : .23f);
            return finishes[stage]=mat;
        }
        MeshRenderer Get(int n)
        {
            while(pieces.Count<=n)
            {
                var go=new GameObject("Пахлава · порция "+(pieces.Count+1));
                go.transform.SetParent(transform,false);
                go.AddComponent<MeshFilter>().sharedMesh=Model();
                pieces.Add(go.AddComponent<MeshRenderer>());
            }
            return pieces[n];
        }
        public static void Single(Transform anchor,bool visible,float size)
        {
            if(anchor==null || Application.isBatchMode)return;
            if(!anchor.TryGetComponent<FiloServingView>(out var v))
            {
                if(!visible)return;
                v=anchor.gameObject.AddComponent<FiloServingView>();
            }
            var part=v.Get(0);
            part.enabled=visible;
            if(!visible)return;
            var sc=anchor.lossyScale;
            part.transform.localScale=new Vector3(.84f*size/Mathf.Max(.001f,Mathf.Abs(sc.x)),.39f*size/Mathf.Max(.001f,Mathf.Abs(sc.y)),size/Mathf.Max(.001f,Mathf.Abs(sc.z)));
            part.transform.localPosition=Vector3.up*.003f;
            part.sharedMaterial=Look(5);
        }
        public static void Tray(BakeTray pan,int code)
        {
            if(!pan.TryGetComponent<Cookware>(out var c) || !(c.InsideVolume is BoxCollider box))return;
            var t=box.transform;
            if(!t.TryGetComponent<FiloServingView>(out var view))
            {
                if(!FiloFinish.Active(code))return;
                view=t.gameObject.AddComponent<FiloServingView>();
            }
            int p=FiloFinish.Progress(code);
            int stage=p>100?5:p/25;
            int mask=FiloFinish.Active(code)?FiloFinish.Pieces(code):0;
            int key=stage*4096+mask;
            if(view.last==key)return;
            view.last=key;
            for(int i=0;i<12;i++)
            {
                var part=view.Get(i);
                part.enabled=(mask&(1<<i))!=0;
                if(!part.enabled)continue;
                var pos=FiloFinish.Center(i);
                part.transform.localPosition=box.center+Vector3.Scale(box.size,new Vector3(pos.x,-.48f,pos.y));
                part.transform.localScale=Vector3.Scale(box.size,new Vector3(.239f,.64f,.318f));
                part.sharedMaterial=Look(stage);
            }
        }
    }
}
