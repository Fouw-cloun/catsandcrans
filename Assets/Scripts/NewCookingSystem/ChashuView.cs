using UnityEngine;
namespace CatCooks.Food
{
    // A soft circular footprint in the unwrapped skin. The seam wraps only around the roll.
    internal sealed class ChashuFinish
    {
        const int N=128;
        readonly Texture2D skin=new Texture2D(N,N,TextureFormat.RGBA32,true);
        readonly Color32[] pixels=new Color32[N*N];
        readonly Color32[][] layers=new Color32[3][];
        readonly Material mat;
        public ChashuFinish(Chashu a)
        {
            mat=new Material(a.Paint[3]);
            skin.wrapModeU=TextureWrapMode.Clamp;
            skin.wrapModeV=TextureWrapMode.Repeat;
            mat.mainTexture=skin;
            for(int i=0;i<3;i++)
            {
                var tex=(Texture2D)a.Paint[2+i].mainTexture;
                layers[i]=tex.GetPixels32(1);
            }
        }
        public void Dispose()
        {
            Object.Destroy(mat);
            Object.Destroy(skin);
        }
        public Material Draw(ulong coat,ulong fire)
        {
            for(int y=0;y<N;y++)
            for(int x=0;x<N;x++)
            {
                int index=x+y*N;
                float wet=0,charred=0;
                for(int row=y/16-1;row<=y/16+1;row++)
                for(int col=Mathf.Max(0,x/16-1);col<=Mathf.Min(7,x/16+1);col++)
                {
                    ulong bit=1UL<<((row&7)*8+col);
                    if((coat&bit)==0)continue;
                    float dx=(x+.5f)-(col*16+8),dy=(y+.5f)-(row*16+8);
                    float strength=Mathf.Clamp01((232-dx*dx-dy*dy)/106f);
                    wet=Mathf.Max(wet,strength);
                    if((fire&bit)!=0)charred=Mathf.Max(charred,strength);
                }
                var c=Color32.Lerp(layers[0][index],layers[1][index],wet);
                pixels[index]=Color32.Lerp(c,layers[2][index],charred);
            }
            skin.SetPixels32(pixels);skin.Apply();
            mat.SetFloat("_Smoothness",fire==0?.78f:.54f);
            return mat;
        }
    }

    public static class ChashuView
    {
        public static void Draw(ChashuPiece x,int ties,int brown,ulong coat,ulong flame,int slices)
        {
            var a=Chashu.Get;
            var d=x.Food.Def;
            var mf=x.GetComponent<MeshFilter>();
            var mr=x.GetComponent<MeshRenderer>();
            var box=x.GetComponent<BoxCollider>();
            if(!mf || !mr || a.Shapes==null || a.Shapes.Length<13)return;
            if(d==Tonkotsu.Get.Ginger)
            {
                if(x.Food.State==FoodState.Peeled)mr.sharedMaterial=a.Paint[8];
                return;
            }
            if(d==a.Coins || d==a.Green || d==a.Chopped || d==a.Rings)
            {
                int k=d==a.Green?7:d==a.Chopped?8:d==a.Rings?9:10;
                mf.sharedMesh=a.Shapes[k];
                mr.sharedMaterials=k==10 ? new[]{a.Paint[8]}:new[]{a.Paint[9],a.Paint[10],a.Paint[11]};
                var b=mf.sharedMesh.bounds;
                if(box){box.size=b.size;box.center=b.center;}
                else if(x.TryGetComponent<MeshCollider>(out var mc) && k==10)mc.sharedMesh=a.Shapes[12];
                return;
            }
            if(!x.Pork && d!=a.Slice)return;
            bool slice=d==a.Slice;
            int stage=x.Rolled || slice ? 6:0;
            mf.sharedMesh=a.Shapes[slice?11:slices>0?12+slices:stage];
            Material finish=null;
            if(!slice && coat!=0 && flame!=ulong.MaxValue && !Application.isBatchMode)
            {
                x.surface??=new ChashuFinish(a);
                finish=x.surface.Draw(coat,flame);
            }
            var mats=new Material[19];
            for(int i=0;i<18;i++)
            {
                int side=i<16?i/4:i-12;
                int m=i>=16 ? (x.Seared||x.Finished||slice?6:5) : slice || flame==ulong.MaxValue ? 4 :
                    coat!=0 ? 3:x.Finished ? 2:(brown&(1<<side))!=0 ? 1:0;
                mats[i]=i<16 && finish?finish:a.Paint[stage==0 && a.Paint.Length>=18 ? (i<16 && side%2==0?16:17):m];
            }
            mats[18]=a.Paint[7];
            mr.sharedMaterials=mats;
            if(box)
            {
                box.center=mf.sharedMesh.bounds.center;
                box.size=mf.sharedMesh.bounds.size;
            }
            if(slice)x.transform.localScale=Vector3.one*ChashuPiece.RollScale;
            if(!slice)
            {
                var tie=x.transform.Find("Lacing");
                if(tie)
                    for(int i=0;i<tie.childCount;i++)
                    {
                        var ring=tie.GetChild(i);
                        ring.gameObject.SetActive(i<ties);
                        ring.localScale=new Vector3(1,Mathf.Lerp(.078f,.135f,stage/6f)/.135f,Mathf.Lerp(.19f,.135f,stage/6f)/.135f);
                    }
                x.transform.localScale=x.Size*Vector3.one;
            }
        }
    }
}
