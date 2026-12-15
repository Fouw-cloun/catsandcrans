using System.Collections.Generic;
using UnityEngine;
namespace CatCooks.Food
{
    // One shared mesh with a small colour palette. No extra colliders or network objects.
    public sealed class FiloServingView:MonoBehaviour
    {
        static Mesh diamond,edge;
        static readonly Material[] finishes=new Material[6];
        readonly List<MeshRenderer> pieces=new List<MeshRenderer>();
        static Mesh Model(bool half=false)
        {
            if(half && edge!=null)return edge;
            if(!half && diamond!=null)return diamond;
            int sides=half?3:4;
            var verts=new List<Vector3>();var uv=new List<Vector2>();var tris=new List<int>();
            void Tri(Vector3 a,Vector3 b,Vector3 c,int col)
            {
                int k=verts.Count;verts.Add(a);verts.Add(b);verts.Add(c);
                void Vertex(Vector3 point)
                {
                    // Top uses XZ, sides use the height to keep the fine pastry bands visible.
                    bool crust = point.y >= .969f;
                    float u = crust ? point.x : point.x + point.z*.36f;
                    float v = crust ? point.z+.5f : point.y;
                    uv.Add(new Vector2((col+.5f+u*.82f)/8f,Mathf.Clamp01(v)*.9f+.05f));
                }
                Vertex(a); Vertex(b); Vertex(c);
                tris.Add(k); tris.Add(k+1); tris.Add(k+2);
            }
            Vector3 Corner(int i,float r,float y)
            {
                if(half)
                {
                    switch(i%3)
                    {
                        case 0:return new Vector3(r,y,r/3);
                        case 1:return new Vector3(0,y,-2*r/3);
                        default:return new Vector3(-r,y,r/3);
                    }
                }
                switch(i%4){
                    case 0:return new Vector3(r,y,0);
                    case 1:return new Vector3(0,y,-r);
                    case 2:return new Vector3(-r,y,0);
                    default:return new Vector3(0,y,r);
                }
            }
            void Ring(float lo,float hi,float r,float top,int col)
            {
                for(int i=0;i<sides;i++)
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
            for(int i=0;i<sides;i++)
            {
                Tri(Corner(i,.41f,.97f),Corner(i+1,.41f,.97f),Vector3.up,i%2==0?1:2);
                Tri(Corner(i+1,.45f,0),Corner(i,.45f,0),Vector3.zero,2);
            }
            var rnd=new System.Random(249);
            float R()=>(float)rnd.NextDouble();
            for(int i=0;i<32;i++)
            {
                float angle=R()*Mathf.PI*2,r=R()*(half ? .08f : .165f);
                var center=new Vector3(r*Mathf.Cos(angle),.99f,r*Mathf.Sin(angle));
                float a=R()*6.28f;
                var x=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a))*(.019f+.033f*R());
                var z=new Vector3(-x.z,0,x.x)*.68f;
                var tip=center+Vector3.up*(.04f+.09f*R());
                int shade=4+rnd.Next(4);
                Tri(center+x,center-z,tip,shade);Tri(center-z,center-x,tip,shade);
                Tri(center-x,center+z,tip,shade);Tri(center+z,center+x,tip,shade);
            }
            var model=new Mesh{name=half?"Пахлава · край":"Пахлава · ромб",hideFlags=HideFlags.DontSave};
            model.SetVertices(verts);model.SetUVs(0,uv);model.SetTriangles(tris,0);
            model.RecalculateNormals();model.RecalculateBounds();
            if(half)edge=model;else diamond=model;
            return model;
        }
        static Material Look(int stage)
        {
            if(finishes[stage]!=null)return finishes[stage];
            string[] pale={"FFF0C3","F6DA94","EBC985","94803C","778E32","A3B840","CFD65D","E4B064"};
            string[] baked={"FFD67C","E69732","BB5B17","755018","61801E","94AD25","D9D958","FFE5A0"};
            var tex=new Texture2D(512,64,TextureFormat.RGBA32,false){filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp,hideFlags=HideFlags.DontSave};
            var random=new System.Random(247);
            var pixels=new Color32[512*64];
            for(int i=0;i<8;i++){
                ColorUtility.TryParseHtmlString("#"+pale[i],out var a);
                ColorUtility.TryParseHtmlString("#"+baked[i],out var b);
                Color tint=Color.Lerp(a,b,Mathf.Min(1,stage/4f));
                for(int y=0;y<64;y++)
                for(int x=0;x<64;x++)
                {
                    float grain=(float)random.NextDouble()-.5f;
                    float fleck=Mathf.PerlinNoise(x*.17f+i*9f,y*.24f);
                    float value=i==3 ? .72f+fleck*.55f+grain*.36f :
                        .91f+fleck*.18f+grain*.11f;
                    if(stage==5 && i<3) value+=.09f*Mathf.Sin(x*.37f+y*.19f+fleck);
                    Color c=tint*value; c.a=1;
                    pixels[y*512+i*64+x]=c;
                }
            }
            tex.SetPixels32(pixels);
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
        public static void Single(Transform anchor,bool visible,float size,bool half=false)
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
            part.GetComponent<MeshFilter>().sharedMesh=Model(half);
            var sc=anchor.lossyScale;
            part.transform.localScale=new Vector3(.84f*size/Mathf.Max(.001f,Mathf.Abs(sc.x)),.39f*size/Mathf.Max(.001f,Mathf.Abs(sc.y)),size/Mathf.Max(.001f,Mathf.Abs(sc.z)));
            part.transform.localPosition=Vector3.up*.003f;
            part.sharedMaterial=Look(5);
        }
    }
}
