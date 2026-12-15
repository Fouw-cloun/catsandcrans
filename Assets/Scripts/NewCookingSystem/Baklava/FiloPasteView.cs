using System.Collections.Generic;
using UnityEngine;

namespace CatCooks.Food
{
    // One shared mound for the tray and blade. Each pan owns its evolving surface.
    public static class FiloPasteView
    {
        private static Material[] palette;
        private static Mesh mound;
        private const int N = 40;

        private static Material[] Palette()
        {
            if (palette != null && palette[0] != null) return palette;
            var art = FiloProducts.Get;
            var shader = art?.Walnut?.KernelPaint?.shader ?? Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            string[] colors = { "FFFFFF", "D79B56", "F2C583", "91A73E", "BCCB61", "845029" };
            palette = new Material[colors.Length];
            for (int i=0;i<colors.Length;i++)
            {
                ColorUtility.TryParseHtmlString("#"+colors[i],out Color c);
                var mat = new Material(shader){color=c, hideFlags=HideFlags.DontSave};
                mat.SetFloat("_Smoothness",i==0 ? .48f : .22f);
                palette[i]=mat;
            }
            var tex = new Texture2D(128,128,TextureFormat.RGBA32,true){hideFlags=HideFlags.DontSave};
            var pixels = new Color32[128*128];
            var rand = new System.Random(354);
            for (int i=0;i<pixels.Length;i++)
            {
                float x=(i%128)*.068f,z=(i/128)*.068f;
                float shade=Mathf.PerlinNoise(x,z)*.68f + .2f*Mathf.PerlinNoise(x*5,z*5) + .12f*(float)rand.NextDouble();
                pixels[i]=Color.Lerp(new Color(.37f,.18f,.075f),new Color(.83f,.59f,.27f),shade);
            }
            tex.SetPixels32(pixels); tex.Apply(true,true);
            palette[0].mainTexture=tex;
            return palette;
        }

        private static readonly Mesh[] spreads=new Mesh[4];
        public static void Spread(Transform anchor,int count)
        {
            int amount=Mathf.Clamp(count,1,3);
            if(spreads[amount]==null)
            {
                var patch=new Mesh{name="Паста · следы отбойника",hideFlags=HideFlags.DontSave};
                Build(patch,ulong.MaxValue,false,amount);
                spreads[amount]=patch;
            }
            if(!anchor.TryGetComponent<MeshFilter>(out var filter))
            {
                filter=anchor.gameObject.AddComponent<MeshFilter>();
                anchor.gameObject.AddComponent<MeshRenderer>().sharedMaterials=Palette();
            }
            filter.sharedMesh=spreads[amount];
        }

        public static void Pile(Transform anchor,int count)
        {
            if (anchor==null || Application.isBatchMode) return;
            for(int i=0;i<3;i++)
            {
                string key="Паста · "+i;
                var child=anchor.Find(key);
                if (i>=count)
                {
                    if(child!=null)child.gameObject.SetActive(false);
                    continue;
                }
                if(child==null)
                {
                    if(mound==null) { mound=new Mesh {name="Паста с ядрами", hideFlags=HideFlags.DontSave}; Build(mound,ulong.MaxValue,true); }
                    var go=new GameObject(key);
                    go.layer=anchor.gameObject.layer;
                    child=go.transform; child.SetParent(anchor,false);
                    go.AddComponent<MeshFilter>().sharedMesh=mound;
                    go.AddComponent<MeshRenderer>().sharedMaterials=Palette();
                }
                child.gameObject.SetActive(true);
                child.localPosition=new Vector3((i-(Mathf.Min(count,3)-1)*.5f)*.82f,0,(i%2)*.12f);
                child.localRotation=Quaternion.Euler(0,i*127f,0);
            }
        }

        public static void Sheet(MeshFilter filter, ulong mask)
        {
            filter.gameObject.SetActive(mask!=0);
            if(mask==0)return;
            filter.GetComponent<MeshRenderer>().sharedMaterials=Palette();
            Build(filter.sharedMesh,mask,false);
        }

        private static void Build(Mesh mesh,ulong mask,bool round,int amount=0)
        {
            var v=new List<Vector3>(5400);
            var uv=new List<Vector2>(5400);
            var faces=new List<int>[6];
            for(int i=0;i<6;i++)faces[i]=new List<int>();
            float Height(float x,float z)
            {
                float noise=Mathf.PerlinNoise(9*x+12,9*z+23);
                if(amount>0)
                {
                    float u=x+.065f*(3-amount),v=z-.026f*Mathf.Sin(10*x);
                    float rim=Mathf.Pow(Mathf.Abs(u)*2.12f,4)+Mathf.Pow(Mathf.Abs(v)*2.18f,4);
                    float inside=Mathf.Clamp01((.27f*amount+.23f+noise*.21f-rim)*5f);
                    float wave=Mathf.Sin(46f*Mathf.Sqrt(u*u+v*v)+Mathf.Sin(u*15)+v*8f);
                    float groove=Mathf.Sin(37f*v+7f*u+noise*5f);
                    return inside*(.048f+.04f*amount+.075f*noise+.018f*wave+.013f*groove);
                }
                if(round)
                {
                    float r=Mathf.Sqrt(x*x+z*z)*2f;
                    float swirl=Mathf.Sin(22*r+Mathf.Atan2(z,x)*2);
                    return Mathf.Max(0,1-r*r*(1.12f+.22f*noise))*(.30f+noise*.11f+swirl*.022f);
                }
                int cx=Mathf.Clamp((int)((x+.5f)*8),0,7),cz=Mathf.Clamp((int)((z+.5f)*8),0,7);
                float best=1;
                for(int j=Mathf.Max(0,cz-1);j<=Mathf.Min(7,cz+1);j++)
                for(int i=Mathf.Max(0,cx-1);i<=Mathf.Min(7,cx+1);i++)
                {
                    if((mask&(1UL<<(j*8+i)))==0)continue;
                    float dx=x-(i-3.5f)/8f,dz=z-(j-3.5f)/8f;
                    best=Mathf.Min(best,dx*dx+dz*dz);
                }
                float cover=Mathf.SmoothStep(0,1,Mathf.Clamp01((.013f-best)*170f));
                return -.007f + cover*(.059f+.022f*noise+.005f*Mathf.Sin(72*z+noise*5));
            }
            void Point(Vector3 p){v.Add(p);uv.Add(new Vector2(p.x+.5f,p.z+.5f));}
            void Tri(int shade,int a,int b,int c){faces[shade].Add(a);faces[shade].Add(b);faces[shade].Add(c);}
            for(int j=0;j<=N;j++)
            for(int i=0;i<=N;i++)
            {
                float x=(i/(float)N-.5f)*.96f,z=(j/(float)N-.5f)*.96f;
                float h=Height(x,z);
                int a=v.Count;
                Point(new Vector3(x,h,z));
                if(i==0 || j==0)continue;
                int b=a-N-1;
                if(h<=0 && v[a-1].y<=0 && v[b].y<=0 && v[b-1].y<=0)continue;
                Tri(0,b-1,a-1,a); Tri(0,b-1,a,b);
            }
            var random=new System.Random(282);
            float R()=>(float)random.NextDouble();
            for(int i=0;i<(round?116:360);i++)
            {
                float x=(R()-.5f)*.91f,z=(R()-.5f)*.91f;
                float y=Height(x,z),r=(.006f+.013f*R())*(round?2.3f:1f),angle=R()*6.28f;
                int shade=1+random.Next(5);
                if(y<.026f)continue;
                if(amount>0)r*=1.24f;
                var center=new Vector3(x,y-.009f,z);
                int k=v.Count;
                Point(center+Vector3.up*(round?r*1.35f+.013f:r+.013f));
                for(int side=0;side<5;side++)
                {
                    float t=angle+side*1.256637f;
                    Point(center+new Vector3(Mathf.Cos(t)*r,0,Mathf.Sin(t)*r*.77f));
                }
                for(int side=0;side<5;side++)Tri(shade,k,k+1+(side+1)%5,k+1+side);
            }
            mesh.Clear(); mesh.SetVertices(v);mesh.SetUVs(0,uv);mesh.subMeshCount=6;
            for(int i=0;i<6;i++)mesh.SetTriangles(faces[i],i);
            mesh.RecalculateNormals();mesh.RecalculateBounds();
        }
    }
}
