using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace CatCooks.Food
{
    internal static class ChashuArt
    {
        internal const string Root="Assets/CatCooks/Food/Chashu/";
        static readonly string[] Colors={"E49483","CC6B32","D18A52","B12E09","60200D","EB9387","C47B51","F8DEAD","FFD77A","216635","86BF4C","EBF5C2","311B13","D13221","F7D594","33251C","CF6659","B94743"};
        static Color Tone(string s){ColorUtility.TryParseHtmlString("#"+s,out var c);return c;}
        internal static Material Paint(int k)
        {
            string path=Root+"Surface"+k+".mat";
            var m=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(!m){m=new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));AssetDatabase.CreateAsset(m,path);}
            var baseColor=Tone(Colors[k]);
            m.SetFloat("_Smoothness",k==3 || k==12?.84f:k==4?.37f:.29f);
            if(k<9 || k==14 || k>=16)
            {
                const int N=256;
                string texPath=Root+"Grain"+k+".asset";
                var tex=AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
                if(!tex){tex=new Texture2D(N,N,TextureFormat.RGBA32,true);AssetDatabase.CreateAsset(tex,texPath);}
                var px=new Color32[N*N];
                for(int y=0;y<N;y++)for(int x=0;x<N;x++)
                {
                    float u=x/(float)N,v=y/(float)N;
                    float a=u-.5f,b=v-.5f,r=Mathf.Sqrt(a*a+b*b)*2,angle=Mathf.Atan2(b,a);
                    float veins=Mathf.PerlinNoise(u*8,v*7)-.5f;
                    float fibre=Mathf.PerlinNoise(u*28,v*135)-.5f;
                    Color c=baseColor;
                    if(k>=16)
                    {
                        float h=v+.09f*veins+.014f*fibre;
                        float stripe=Mathf.Sin(18*h+.45f*Mathf.Sin(8*u));
                        float fat=k==17 ? Mathf.Max(Mathf.InverseLerp(.75f,.8f,h),Mathf.InverseLerp(.25f,.54f,stripe))
                            : Mathf.InverseLerp(.20f,.32f,veins+.12f*Mathf.Cos(39*h));
                        c=Color.Lerp(baseColor,new Color(1,.875f,.78f),fat)*(.99f+.28f*veins+.17f*fibre);
                    }
                    else if(k==5 || k==6)
                    {
                        float phase=r*2.45f-angle/(2*Mathf.PI)+.26f*veins+.022f*fibre;
                        float stripe=Mathf.Sin(phase*Mathf.PI*2);
                        float fat=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.08f,.48f,stripe));
                        c=Color.Lerp(baseColor,Tone("FFE4BC"),fat);
                        c=Color.Lerp(c,Tone("FFDBAE"),Mathf.SmoothStep(0,1,Mathf.InverseLerp(.78f,.89f,r)));
                        c=Color.Lerp(c,Tone(k==5?"C16C53":"843311"),Mathf.SmoothStep(0,1,Mathf.InverseLerp(.9f,.99f,r+.04f*veins)));
                        c*=.98f+.22f*veins+.19f*fibre+.037f*Mathf.Cos(phase*76);
                    }
                    else if(k<5)
                    {
                        float t=v+.06f*veins;
                        if(k==0)c=Color.Lerp(c,Tone("FFDEC3"),Mathf.SmoothStep(0,1,Mathf.InverseLerp(.44f,.67f,Mathf.Sin(t*31.416f))));
                        float groove=Mathf.Pow(Mathf.Max(0,Mathf.Cos((u-.5f)*33.58f)),16);
                        c*=.96f+.38f*veins+.17f*fibre-.15f*groove;
                        if(k==3)c=Color.Lerp(c,new Color(1,.52f,.09f),Mathf.Pow(Mathf.Max(0,Mathf.Sin(t*85+veins*3)),12)*.55f);
                        if(k==4)c=Color.Lerp(new Color(.12f,.032f,.012f),new Color(.98f,.38f,.055f),Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.12f,.32f,veins+.3f*fibre+.12f*Mathf.Sin(t*63))));
                        if(k>0)c=Color.Lerp(c,Tone("59200B"),Mathf.Clamp01((-veins-.18f)*2.1f));
                    }
                    else if(k==14)
                    {
                        if(v<.09f || v>.91f)c=Tone("A52F19");
                        else if(r<.63f)c=Tone("B42B16");
                        if(r<.5f && (Mathf.Abs(a)<.022f || (Mathf.Abs(b)<.15f && Mathf.Abs(Mathf.Sin(b*54))<.61f)))c=Tone("FFE6AF");
                    }
                    else c*=.97f+.15f*veins+.12f*fibre;
                    c.a=1;px[y*N+x]=c;
                }
                tex.SetPixels32(px);tex.Apply();EditorUtility.SetDirty(tex);m.mainTexture=tex;m.color=Color.white;
            }
            else m.color=baseColor;
            EditorUtility.SetDirty(m);
            return m;
        }
        internal sealed class Builder
        {
            readonly List<Vector3> pos=new();
            readonly List<Vector2> uv=new();
            readonly List<int>[] faces;
            public Builder(int n){faces=new List<int>[n];for(int i=0;i<n;i++)faces[i]=new();}
            public void Quad(int k,Vector3 a,Vector3 b,Vector3 c,Vector3 d,Vector2 u,Vector2 v,Vector2 w,Vector2 t)
            {
                int i=pos.Count;
                pos.AddRange(new[]{a,b,c,d});uv.AddRange(new[]{u,v,w,t});
                faces[k].AddRange(new[]{i,i+1,i+2,i,i+2,i+3});
            }
            public Mesh Save(string name)
            {
                string path=Root+name+".asset";
                var m=AssetDatabase.LoadAssetAtPath<Mesh>(path);
                if(!m){m=new Mesh();AssetDatabase.CreateAsset(m,path);}
                m.Clear();m.SetVertices(pos);m.SetUVs(0,uv);m.subMeshCount=faces.Length;
                for(int i=0;i<faces.Length;i++)m.SetTriangles(faces[i],i);
                m.RecalculateNormals();m.RecalculateBounds();EditorUtility.SetDirty(m);return m;
            }
            public void Tube(int k,Vector3 a,Vector3 b,float ra,float rb,float hollow=0,int n=16)
            {
                var ax=(b-a).normalized;
                var e=Vector3.Cross(ax,Mathf.Abs(ax.y)>.9f?Vector3.right:Vector3.up).normalized;
                var f=Vector3.Cross(ax,e);
                Vector3 At(int j)=>e*Mathf.Cos(j*6.283185f/n)+f*Mathf.Sin(j*6.283185f/n);
                for(int i=0;i<n;i++)
                {
                    var p=At(i);var q=At(i+1);
                    float u=i/(float)n,v=(i+1f)/n;
                    void Face(Vector3 A,Vector3 B,Vector3 C,Vector3 D)=>Quad(k,A,B,C,D,new(u,0),new(v,0),new(v,1),new(u,1));
                    Face(a+p*ra,a+q*ra,b+q*rb,b+p*rb);
                    Face(b+p*rb,b+q*rb,b+q*hollow,b+p*hollow);
                    Face(a+q*ra,a+p*ra,a+p*hollow,a+q*hollow);
                    if(hollow>0)Face(a+q*hollow,a+p*hollow,b+p*hollow,b+q*hollow);
                }
            }
        }
        static Mesh Roll(int stage,bool slice,int cut=0)
        {
            const int N=32,L=32;
            var m=new Builder(19);
            float k=stage/6f, remaining=(12-cut)/12f;
            Vector3 At(int i,int j)
            {
                float u=i/(float)L*remaining,theta=(j-4)*Mathf.PI*2/N;
                float sn=Mathf.Sin(theta),cs=Mathf.Cos(theta);
                float soft=Mathf.Lerp(.19f,1,k);
                float r=1-.045f*Mathf.Pow(Mathf.Max(0,Mathf.Cos((u-.5f)*33.58f)),6)*k
                   +.013f*Mathf.Sin(theta*5+u*6)-.045f*Mathf.Pow(Mathf.Abs(2*u-1),9);
                if(slice)r=1f-.024f*Mathf.Pow(Mathf.Abs(2*u-1),5);
                return new Vector3((u-.5f)*(slice?ChashuPiece.Width*.94f:.62f),
                    Mathf.Sign(cs)*Mathf.Pow(Mathf.Abs(cs),soft)*r*Mathf.Lerp(.034f,.135f,k),
                    Mathf.Sign(sn)*Mathf.Pow(Mathf.Abs(sn),soft)*r*Mathf.Lerp(.235f,.135f,k));
            }
            Vector2 Layer(Vector3 p)=>new(.5f+p.z/.49f,.5f+p.y/.072f);
            Vector2 End(int j)=>stage==0?Layer(At(L,j)):new(.5f+.5f*Mathf.Cos((j-4)*Mathf.PI*2/N),.5f+.5f*Mathf.Sin((j-4)*Mathf.PI*2/N));
            for(int j=0;j<N;j++)
            {
                for(int i=0;i<L;i++)
                {
                    float u=i/(float)L*remaining,v=(i+1f)/L*remaining,y=j/(float)N,z=(j+1f)/N;
                    if(stage==0)
                    {
                        Vector2 UV(int a,int b)
                        {
                            var q=Layer(At(a,b));
                            return new Vector2(a/(float)L,(j/8)%2==0?q.x:q.y);
                        }
                        m.Quad(j/8*4+i/8,At(i,j),At(i,j+1),At(i+1,j+1),At(i+1,j),UV(i,j),UV(i,j+1),UV(i+1,j+1),UV(i+1,j));
                        continue;
                    }
                    m.Quad(j/8*4+i/8,At(i,j),At(i,j+1),At(i+1,j+1),At(i+1,j),new(u,y),new(u,z),new(v,z),new(v,y));
                }
                Vector2 mid=Vector2.one*.5f;
                Vector3 h=Vector3.right*At(L,j).x;
                Vector3 left=Vector3.right*At(0,j).x;
                m.Quad(16,left,At(0,j+1),At(0,j),left,mid,End(j+1),End(j),mid);
                m.Quad(17,h,At(L,j),At(L,j+1),h,mid,End(j),End(j+1),mid);
            }
            return m.Save(slice?"Slice":cut>0?"SlicedRoll"+cut:"Roll"+stage);
        }
        internal static Mesh Tie(bool length)
        {
            var m=new Builder(1);
            if(length)m.Tube(0,new(-.297f,.137f,0),new(.297f,.137f,0),.006f,.006f);
            else
            {
                Vector3 P(int j)=>new(0,.134f*Mathf.Cos(j*Mathf.PI/16),.134f*Mathf.Sin(j*Mathf.PI/16));
                for(int i=0;i<32;i++)m.Tube(0,P(i),P(i+1),.006f,.006f,0,8);
                m.Tube(0,P(0)-Vector3.right*.013f,P(0)+Vector3.right*.013f,.012f,.012f);
            }
            return m.Save(length?"Cord":"Loop");
        }
        internal static Mesh Bottle()
        {
            var m=new Builder(3);
            void Band(int k,float y,float z,float r,float s)=>m.Tube(k,Vector3.up*y,Vector3.up*z,r,s,0,24);
            Band(0,-.22f,.055f,.092f,.094f);Band(0,.055f,.115f,.094f,.038f);
            Band(0,.115f,.178f,.038f,.035f);Band(1,.17f,.22f,.046f,.046f);
            Band(2,-.174f,.016f,.095f,.096f);
            return m.Save("Soy");
        }
        internal static void Build(Chashu a)
        {
            a.Paint=new Material[Colors.Length];for(int i=0;i<Colors.Length;i++)a.Paint[i]=Paint(i);
            a.Shapes=new Mesh[23];
            for(int cut=1;cut<=10;cut++)a.Shapes[12+cut]=Roll(6,false,cut);
            for(int i=0;i<7;i++)a.Shapes[i]=Roll(i,false);
            a.Shapes[11]=Roll(6,true);
            var rng=new System.Random(417);
            float R()=> (float)rng.NextDouble()-.5f;
            var bunch=new Builder(3);var cuts=new Builder(3);var rings=new Builder(3);var coins=new Builder(1);
            for(int i=0;i<11;i++)
            {
                Vector3 p=new(-.25f,R()*.048f,R()*.085f);
                Vector3 q=p+new Vector3(.155f,0,0),v=q+new Vector3(.14f,R()*.032f,R()*.038f);
                bunch.Tube(2,p,q,.017f,.012f);bunch.Tube(1,q,v,.012f,.011f);
                bunch.Tube(0,v,v+new Vector3(.22f+R()*.14f,R()*.07f,R()*.11f),.011f,.006f,.004f);
                for(int j=0;j<3;j++)
                {
                    var c=new Vector3(R()*.19f,R()*.087f,R()*.18f);
                    cuts.Tube(j,c,c+new Vector3(.09f,R()*.018f,R()*.09f),.013f,.012f,.008f,10);
                }
            }
            for(int i=0;i<76;i++)
            {
                float x=R()*.28f,z=R()*.25f;
                var p=new Vector3(x,.08f-.46f*Mathf.Sqrt(x*x+z*z)+R()*.037f,z);
                rings.Tube(i%3,p,p+new Vector3(R()*.009f,.009f,R()*.009f),.015f,.015f,.01f,12);
            }
            for(int i=0;i<6;i++)
            {
                var p=new Vector3((i-2.5f)*.031f,(i-2.5f)*.009f,R()*.05f);
                coins.Tube(0,p,p+Vector3.up*.013f,.053f,.052f);
            }
            a.Shapes[7]=bunch.Save("Scallions");a.Shapes[8]=cuts.Save("Segments");
            a.Shapes[9]=rings.Save("Rings");a.Shapes[10]=coins.Save("GingerCoins");
            var hull=new Builder(1);hull.Tube(0,new(-.1f,0,0),new(.1f,0,0),.05f,.05f);
            a.Shapes[12]=hull.Save("CoinHull");EditorUtility.SetDirty(a);
        }
    }
}
