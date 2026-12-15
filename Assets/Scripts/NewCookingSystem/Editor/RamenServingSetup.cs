using System;
using System.Collections.Generic;
using System.Text;
using CatCooks.Food.Supply;
using CatCooks.Food.Tools;
using FishNet.Object;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using DS=CatCooks.Food.CatCooksDessertSetup;
using B=CatCooks.Food.ChashuArt.Builder;
namespace CatCooks.Food
{
    internal static partial class TonkotsuSetup
    {
        static Mesh EggMesh(bool half)
        {
            var b=new B(half?4:1);
            void Ring(int slot,float y,float next,float r,float end,float z,float stretch)
            {
                Vector3 Point(int i,float h,float radius)
                {
                    float t=i*Mathf.PI/12;
                    return new Vector3(Mathf.Cos(t)*radius*(1-.09f*Mathf.Sin(t)*radius/.067f),h,z+stretch*Mathf.Sin(t)*radius);
                }
                for(int i=0;i<24;i++)b.Quad(slot,Point(i,y,r),Point(i,next,end),Point(i+1,next,end),Point(i+1,y,r),
                    Vector2.zero,Vector2.right,Vector2.one,Vector2.up);
            }
            for(int i=0;i<(half?8:16);i++)
            {
                float t=(i-8)*Mathf.PI/16,u=(i-7)*Mathf.PI/16;
                Ring(0,.067f*Mathf.Sin(t),.067f*Mathf.Sin(u),.067f*Mathf.Cos(t),.067f*Mathf.Cos(u),0,1.36f);
            }
            if(half)
            {
                Ring(1,0,.001f,.067f,0,0,1.36f);
                Ring(2,.001f,.006f,.042f,.035f,-.009f,1);
                Ring(3,.006f,.011f,.035f,.023f,-.009f,1);
                Ring(3,.011f,.012f,.023f,0,-.009f,1);
            }
            return b.Save(half?"AjitamaCutMesh":"AjitamaWholeMesh");
        }
        static RamenServing BuildServing(Tonkotsu soup,Chashu meat,PastaProfile pasta,List<NetworkObject> spawn,StringBuilder log)
        {
            var a=Asset<RamenServing>(Root+"Serving.asset");
            a.Shell=Tint("Shell","DA955B");a.White=Tint("Albumen","FFF9E6",.55f);
            a.Marinated=Tint("SoyEgg","AB5327",.54f);
            var gold=Tint("Yolk","FFAF14");var jam=Tint("Jam","F26006",.82f);
            string dir=DS.ProductsDir();ushort id=checked((ushort)(DS.MaxId()+1));
            var group=Group("AjitamaGroup","Адзитама",FoodState.Raw);
            a.Egg=DS.Ensure("Яйцо для рамена",group,a.Shell.color,.14f,false,dir,ref id,log);
            var cut=Group("AjitamaParts","Половинки адзитама",FoodState.Pieces);
            a.Half=DS.Ensure("Адзитама с мягким желтком",cut,jam.color,.14f,true,dir,ref id,log);
            a.FirmHalf=DS.Ensure("Адзитама вкрутую",cut,gold.color,.14f,true,dir,ref id,log);
            DS.Rule(a.Egg,FoodState.Boiled,FoodProcess.Peel,FoodState.Peeled,1.2f,log);
            a.Raw=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/CatCooks/Supply/Products/Yaytso_EggItem.prefab");
            if(!a.Raw || !a.Raw.GetComponent<EggItem>())throw new InvalidOperationException("Не найдено штатное яйцо Yaytso_EggItem");
            var shell=a.Raw.transform.Find("WholeShell");
            var egg=shell.GetComponent<MeshFilter>().sharedMesh;
            a.Shell=shell.GetComponent<MeshRenderer>().sharedMaterial;
            var half=EggMesh(true);
            Material[] Cut(bool firm)=>new[]{a.Marinated,a.White,gold,firm?gold:jam};
            GameObject Egg(string key,ProductDef product,FoodState state,bool firm=false)
            {
                var obj=Make(key,go=>{
                    var so=new SerializedObject(Part<FoodPiece>(go));
                    so.FindProperty("_product").objectReferenceValue=product;
                    so.FindProperty("_startState").intValue=(int)state;
                    so.FindProperty("_count").intValue=1;so.ApplyModifiedPropertiesWithoutUndo();
                    if(product==a.Egg){SetMesh(go,egg,a.Shell);go.transform.localScale=a.Raw.transform.localScale;Part<Ajitama>(go).Firm=firm;}
                    else {SetMesh(go,half,Cut(firm));go.transform.localScale=Vector3.one*4.2f;}
                });
                spawn.Add(obj);return obj.gameObject;
            }

            a.Boiled=Egg("RamenBoiled",a.Egg,FoodState.Boiled);
            a.Firm=Egg("RamenFirm",a.Egg,FoodState.Boiled,true);
            a.SoftSlice=Egg("RamenHalf",a.Half,FoodState.Pieces);
            a.FirmSlice=Egg("RamenHardHalf",a.FirmHalf,FoodState.Pieces,true);
            var soupMesh=new B(2);
            soupMesh.Tube(0,Vector3.up*.15f,Vector3.up*.194f,.285f,.305f,0,40);
            for(int i=0;i<26;i++)
            {
                var point=Quaternion.AngleAxis(i*137,Vector3.up)*new Vector3(.19f+.018f*(i%6),.194f,0);
                float r=.004f+.003f*(i%4);
                soupMesh.Tube(1,point,point+Vector3.up*.001f,r,r,0,10);
            }
            var stock=soupMesh.Save("CreamStock");
            var greens=new B(2);
            for(int i=0;i<22;i++)
            {
                var point=Quaternion.AngleAxis(i*137,Vector3.up)*new Vector3(.017f*Mathf.Sqrt(i),.004f*(i%4),0);
                greens.Tube(i%2,point,point+Vector3.up*.012f,.016f,.015f,.009f,9);
            }
            var rings=greens.Save("FreshRings");
            var baseMesh=new B(1);baseMesh.Tube(0,Vector3.up*.08f,Vector3.up*.09f,.22f,.225f,0,32);
            var pool=baseMesh.Save("TarePool");
            var toppings=new GameObject("RamenToppings");
            try
            {
                var view=Part<RamenBowl>(toppings);view.Set=a;view.Pasta=pasta;view.Meat=meat;view.Soup=soup;
                GameObject Place(string key,Vector3 pos,Mesh mesh,params Material[] mats)
                {
                    var child=Child(toppings,key);SetMesh(child,mesh,mats);child.transform.localPosition=pos;
                    child.SetActive(false);return child;
                }
                view.BaseSauce=Place("Tare",Vector3.zero,pool,Tint("Shoyu","552011"));
                view.Broth=Place("Soup",Vector3.zero,stock,Tint("Stock","F3CF89",.64f),Tint("Oil","EFA43C",.8f));
                view.Noodles=Place("Noodles",Vector3.up*.188f,pasta.Cooked.GetComponent<MeshFilter>().sharedMesh,pasta.Gold);
                view.Onion=Place("Onion",new Vector3(.14f,.25f,-.085f),rings,Tint("Scallion","489329"),Tint("Sprout","96D853"));
                view.Slices=new GameObject[3];view.Halves=new GameObject[2];view.Hard=new GameObject[2];
                var mats=new Material[19];for(int j=0;j<19;j++)mats[j]=meat.Paint[j<16?4:6];
                for(int i=0;i<3;i++)
                {
                    var piece=Place("Pork"+i,new Vector3((i-1)*.128f,.226f+.019f*i,.119f),meat.Shapes[11],mats);
                    piece.transform.localRotation=Quaternion.Euler(0,0,105);
                    view.Slices[i]=piece;
                }
                for(int i=0;i<2;i++)
                {
                    var pos=new Vector3(-.164f+i*.145f,.249f,-.114f);
                    view.Halves[i]=Place("Egg"+i,pos,half,Cut(false));
                    view.Hard[i]=Place("Firm"+i,pos,half,Cut(true));
                }
                a.Bowl=PrefabUtility.SaveAsPrefabAsset(toppings,ChashuArt.Root+"RamenToppings.prefab");
            }
            finally{UnityEngine.Object.DestroyImmediate(toppings);}
            EditorUtility.SetDirty(a);
            var viewCheck=a.Bowl.GetComponent<RamenBowl>();
            if(!viewCheck || viewCheck.Set!=a || !viewCheck.Broth || !viewCheck.Onion || !viewCheck.Noodles ||
                viewCheck.Halves.Length!=2 || viewCheck.Slices.Length!=3 || !a.Boiled.GetComponent<Ajitama>() ||
                !a.Firm.GetComponent<Ajitama>().Firm || !a.SoftSlice || !a.FirmSlice)
                throw new InvalidOperationException("Рамен · проверь адзитама и начинку миски");
            log.AppendLine("Рамен · штатные яйца и суповая миска, выдача лопатой");
            return a;
        }
    }
}
