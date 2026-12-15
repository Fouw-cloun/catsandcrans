using System.Collections.Generic;
using FishNet.Object;
using UnityEditor;
using UnityEngine;
using B=CatCooks.Food.ChashuArt.Builder;

namespace CatCooks.Food
{
    internal static partial class TonkotsuSetup
    {
        static void Oval(B b,int slot,Vector3 p,Vector3 r,Quaternion q,int n=8,float crease=0)
        {
            Vector3 At(int i,int j)
            {
                float a=i*2*Mathf.PI/n,t=(j*2f/n-.5f)*Mathf.PI;
                float s=Mathf.Cos(t)*(1+crease*Mathf.Sin(7*a+3*t)*Mathf.Cos(t));
                return p+q*Vector3.Scale(r,new Vector3(Mathf.Cos(a)*s,Mathf.Sin(t),Mathf.Sin(a)*s));
            }
            Vector2 UV(int i,int j)=>new Vector2(i/(float)n,j*2f/n);
            for(int i=0;i<n;i++)for(int j=0;j<n/2;j++)
                b.Quad(slot,At(i,j),At(i,j+1),At(i+1,j+1),At(i+1,j),
                    UV(i,j),UV(i,j+1),UV(i+1,j+1),UV(i+1,j));
        }
        static void Azuki(B b,int k,int count,float radius,float height,float size)
        {
            for(int i=0;i<count;i++)
            {
                float a=i*2.39996f,t=Mathf.Sqrt((i+.5f)/count);
                var p=new Vector3(t*radius*Mathf.Cos(a),height+size*.7f*(1-t*t),t*radius*Mathf.Sin(a));
                var q=Quaternion.Euler(16*Mathf.Sin(i),i*79,13*Mathf.Cos(i));
                Oval(b,k,p,size*new Vector3(1,.62f,.72f),q);
                Oval(b,k+1,p+q*Vector3.up*(.6f*size),size*new Vector3(.42f,.075f,.13f),q,6);
            }
        }
        static Material Grain(string key,string hex,bool linen=false)
        {
            var mat=Tint(key,hex,linen?.07f:.46f);
            string path=Root+key+"Grain.asset";
            var map=AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if(!map){map=new Texture2D(128,128,TextureFormat.RGBA32,true);AssetDatabase.CreateAsset(map,path);}
            for(int j=0;j<128;j++)for(int i=0;i<128;i++)
            {
                float v=linen?.73f+.12f*(i%4<2?1:0)+.12f*(j%4<2?1:0):
                    .76f+.17f*Mathf.PerlinNoise(i*.09f,j*.09f)+.14f*Mathf.PerlinNoise(i*.55f,j*.55f);
                map.SetPixel(i,j,new Color(v,v,v,1));
            }
            map.Apply();mat.mainTexture=map;
            EditorUtility.SetDirty(map);EditorUtility.SetDirty(mat);return mat;
        }
        static void AsianPackage(GameObject go,string key,string hex,int capacity)
        {
            bool sack=key=="Adzuki";
            var b=new B(sack?5:3);
            float r=sack?.236f:capacity>=20?.21f:.165f;
            void Band(int k,float y,float z,float a,float d,float hole=0)=>
                b.Tube(k,Vector3.up*y,Vector3.up*z,a*r,d*r,hole*r,32);
            var gold=Tint("TeaBrass","E8B254",.69f);
            gold.SetFloat("_Metallic",.53f);
            var ink=Tint(key+"Enamel",hex,.53f);
            var paper=Tint("TeaIvory","FFF2CE");
            if(sack)
            {
                Vector3 Fold(int i,int j)
                {
                    float a=i*Mathf.PI/20,t=j/12f;
                    float s=r*(.84f+.2f*Mathf.Sin(t*Mathf.PI)+(.016f+.046f*t)*Mathf.Sin(10*a+t*3));
                    return new Vector3(s*Mathf.Cos(a),-.26f+t*.47f+.012f*t*Mathf.Sin(5*a),s*Mathf.Sin(a)*.91f);
                }
                for(int i=0;i<40;i++)for(int j=0;j<12;j++)
                {
                    int k=j==4 || j==8?1:0;
                    b.Quad(k,Fold(i,j),Fold(i,j+1),Fold(i+1,j+1),Fold(i+1,j),
                        new(i/10f,j/10f),new(i/10f,(j+1)/10f),new((i+1)/10f,(j+1)/10f),new((i+1)/10f,j/10f));
                }
                Band(0,-.262f,-.235f,.75f,.81f);
                Band(0,.17f,.22f,.93f,.96f,.75f);
                Band(1,.16f,.177f,.94f,.94f,.72f);
                Band(3,.177f,.201f,.8f,.8f);
                Azuki(b,3,69,.164f,.216f,.025f);
                for(int i=0;i<2;i++)
                {
                    var q=Quaternion.Euler(0,180*i,0);
                    Oval(b,1,q*Vector3.forward*.218f,new(.105f,.101f,.017f),q,20);
                    for(int j=-1;j<=1;j++)
                        Oval(b,2,q*new Vector3(.044f*j,j==0?.035f:-.023f,.234f),new(.022f,.035f,.008f),q*Quaternion.Euler(0,0,30*j));
                }
                SetMesh(go,b.Save("Set4"+key+"Mesh"),Grain("AzukiLinen","EAC796",true),ink,paper,Tint("BeanSkin","8A2436"),paper);
                return;
            }
            Band(2,-.25f,-.233f,.97f,1.02f);
            Band(0,-.233f,.182f,1,1);
            Band(0,.182f,.212f,1,.91f);
            Band(2,.212f,.225f,.99f,.99f);
            Band(0,.225f,.257f,.99f,.99f);
            Band(2,.257f,.266f,1,1);
            Band(0,.266f,.268f,.88f,.88f);
            Band(2,.268f,.271f,.69f,.69f,.66f);
            foreach(float y in new[]{-.207f,-.19f,.129f,.146f})Band(2,y,y+.006f,1.005f,1.005f,.996f);
            for(int i=0;i<4;i++)
            {
                var q=Quaternion.Euler(0,90*i,0);
                void Mark(int k,float x,float y,float depth,float w,float h,float angle)=>
                    Oval(b,k,q*new Vector3(x,y,r+depth),new Vector3(w,h,.004f),q*Quaternion.Euler(0,0,angle),12);
                Mark(2,0,-.028f,0,.099f,.129f,0);
                Mark(1,0,-.028f,.004f,.092f,.12f,0);
                if(key=="Rice" || key=="BlackTea")
                {
                    Mark(2,0,-.03f,.009f,.004f,.088f,0);
                    for(int j=0;j<6;j++)
                    {
                        float sign=j%2==0?1:-1;
                        Mark(0,.025f*sign,-.078f+j*.021f,.01f,key=="Rice"?.011f:.016f,.031f,-48*sign);
                    }
                }
                else for(int j=0;j<6;j++)
                    Mark(0,(j%2-.5f)*.052f,-.083f+j/2*.052f,.01f,.021f,.021f,0);
            }
            SetMesh(go,b.Save("Set4"+key+"Mesh"),ink,paper,gold);
        }

        static void AsianFinishArt(AsianPrep a,List<NetworkObject> spawn)
        {
            var beans=new B(2);Azuki(beans,0,76,.91f,0,.105f);
            a.BeanCluster=beans.Save("AnkoBeans");
            a.BeanSkin=Tint("BeanSkin","8A2436");a.BeanMark=Tint("BeanHilum","F9C49C");
            a.Paste=Grain("AnkoPulp","95273F");a.Caramel=Grain("TapiocaAmber","DF8A44");
            a.Ivory=Grain("MochiRice","FFF6DF");
            a.PearlSkin=Tint("RawPearls","984E29",.67f);
            var fill=new B(1);
            fill.Tube(0,Vector3.zero,Vector3.up,.77f,.94f,0,36);
            a.CupFill=fill.Save("MilkTeaFill");
            var topping=new B(1);
            for(int i=0;i<22;i++)
            {
                float t=i*2.4f,r=.63f*Mathf.Sqrt((i+.5f)/22);
                Oval(topping,0,new Vector3(r*Mathf.Cos(t),.127f+.024f*Mathf.Sin(i),r*Mathf.Sin(t)),
                    Vector3.one*.121f,Quaternion.identity,12);
            }
            a.CupBeads=topping.Save("MilkTeaPearls");
            var ice=new B(1);
            for(int i=0;i<6;i++)
            {
                var q=Quaternion.Euler(0,i*60,0);
                var p=q*Vector3.right*(i%2==0?.57f:.43f);
                var h=Quaternion.Euler(16*i,0,15)*Vector3.up*.095f;
                ice.Tube(0,p-h,p+h,.19f,.175f,0,5);
            }
            a.CupIce=ice.Save("MilkTeaIce");
            var stripe=new B(1);
            for(int i=0;i<70;i++)
            {
                Vector3 Spiral(int j)
                {
                    float angle=.21f*j,r=.12f+.0102f*j;
                    return new Vector3(r*Mathf.Cos(angle),.012f,r*Mathf.Sin(angle));
                }
                stripe.Tube(0,Spiral(i),Spiral(i+1),.025f,.025f,0,6);
            }
            a.Drizzle=stripe.Save("MilkTeaBrownSwirl");
            var sweet=new B(2);
            Oval(sweet,0,Vector3.up*.58f,new(.98f,.68f,.94f),Quaternion.identity,32,.015f);
            for(int i=0;i<32;i++)
            {
                float r=.68f*Mathf.Sqrt((i+.5f)/32),angle=i*2.4f;
                Oval(sweet,1,new Vector3(r*Mathf.Cos(angle),.58f+.68f*Mathf.Sqrt(1-r*r/.92f),r*Mathf.Sin(angle)),
                    new(.034f,.019f,.023f),Quaternion.identity,6);
            }
            a.MochiTop=sweet.Save("MochiPowdered");
            var grains=new B(1);
            var beads=new B(1);
            for(int i=0;i<112;i++)
            {
                float angle=i*2.39996f,t=Mathf.Sqrt((i+.5f)/112);
                var center=new Vector3(t*Mathf.Cos(angle),.065f+.15f*(1-t*t),t*Mathf.Sin(angle));
                Oval(grains,0,center,new(.11f,.065f,.058f),Quaternion.Euler(12,i*53,7));
                Oval(beads,0,center,Vector3.one*.081f,Quaternion.identity,10);
            }
            a.Grains=grains.Save("StickyGrains");
            a.Beads=beads.Save("TapiocaBeads");
            var mound=new B(1);
            Oval(mound,0,Vector3.up*.29f,new(.86f,.31f,.81f),Quaternion.identity,32,.024f);
            a.RoundDough=mound.Save("MochiMound");
            a.Ropes=new Mesh[7];
            for(int cuts=0;cuts<=6;cuts++)
            {
                var bundle=new B(1);
                for(int row=-2;row<=2;row++)
                {
                    Vector3 End(float x)=>new Vector3(x,.115f,row*.265f);
                    for(int j=0;j<=cuts;j++)
                    {
                        float left=-.94f+j*1.88f/7;
                        float right=j==cuts?.94f:left+1.88f/7;
                        bundle.Tube(0,End(left+.012f),End(right-.012f),.112f,.112f,0,12);
                    }
                }
                a.Ropes[cuts]=bundle.Save("PearlRopes"+cuts);
            }
            var swirl=new B(1);
            Vector3 Surface(int i,int j)
            {
                float t=j/24f,angle=i*Mathf.PI/24;
                float y=(1-t*t)*(.16f+.026f*Mathf.Sin(t*34+angle*2)*Mathf.Min(1,6*t));
                return new Vector3(t*Mathf.Cos(angle),y,t*Mathf.Sin(angle));
            }
            Vector2 UV(int i,int j)=>new Vector2(i/48f,j/24f);
            for(int i=0;i<48;i++)for(int j=0;j<24;j++)
                swirl.Quad(0,Surface(i,j),Surface(i+1,j),Surface(i+1,j+1),Surface(i,j+1),
                    UV(i,j),UV(i+1,j),UV(i+1,j+1),UV(i,j+1));
            a.Swirl=swirl.Save("AsianSwirl");
            var ball=new B(1);Oval(ball,0,Vector3.zero,new(.27f,.225f,.26f),Quaternion.identity,32,.035f);
            var mesh=ball.Save("TapiocaDough");
            var net=Make("Set4TapiocaBall",go=>{
                SetMesh(go,mesh,a.Caramel);
                var so=new SerializedObject(Part<FoodPiece>(go));
                so.FindProperty("_product").objectReferenceValue=a.Dough;
                so.FindProperty("_startState").intValue=(int)FoodState.Kneaded;
                so.FindProperty("_count").intValue=1;so.ApplyModifiedPropertiesWithoutUndo();
            });
            spawn.Add(net);a.Ball=net.gameObject;EditorUtility.SetDirty(a);
        }
    }
}
