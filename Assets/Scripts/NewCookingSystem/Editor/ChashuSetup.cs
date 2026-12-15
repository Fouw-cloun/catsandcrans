using System;
using System.Collections.Generic;
using System.Text;
using CatCooks.Food.Supply;
using CatCooks.Food.Tools;
using FishNet.Component.Transforming;
using FishNet.Object;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;
using DS=CatCooks.Food.CatCooksDessertSetup;
namespace CatCooks.Food
{
    internal static partial class TonkotsuSetup
    {
        const string GunPath="Assets/prefabs/instrum/пистолет для обвзяки арматуры(+)/";
        static NetworkObject Make(string key,Action<GameObject> configure)
        {
            string path=ChashuArt.Root+key+".prefab";
            bool exists=AssetDatabase.LoadAssetAtPath<GameObject>(path)!=null;
            var go=exists?PrefabUtility.LoadPrefabContents(path):new GameObject(key);
            try
            {
                int layer=LayerMask.NameToLayer("Food");
                if(layer>=0 && key!="Binder")go.layer=layer;
                var rb=Part<Rigidbody>(go);rb.mass=.55f;rb.angularDamping=3;
                Part<BoxCollider>(go);Part<NetworkObject>(go);Part<NetworkTransform>(go);
                configure(go);
                var saved=PrefabUtility.SaveAsPrefabAsset(go,path,out bool ok);
                if(!ok || !saved)throw new InvalidOperationException(path);
                return saved.GetComponent<NetworkObject>();
            }
            finally{if(exists)PrefabUtility.UnloadPrefabContents(go);else Object.DestroyImmediate(go);}
        }
        static void SetMesh(GameObject obj,Mesh mesh,params Material[] materials)
        {
            Part<MeshFilter>(obj).sharedMesh=mesh;
            Part<MeshRenderer>(obj).sharedMaterials=materials;
            if(obj.TryGetComponent<BoxCollider>(out var box)){box.size=mesh.bounds.size;box.center=mesh.bounds.center;}
        }
        static GameObject Child(GameObject go,string name)
        {
            var existing=go.transform.Find(name);
            if(existing)return existing.gameObject;
            var child=new GameObject(name);child.transform.SetParent(go.transform,false);return child;
        }
        static void Piece(GameObject go,ProductDef product)
        {
            var so=new SerializedObject(Part<FoodPiece>(go));
            so.FindProperty("_product").objectReferenceValue=product;
            so.FindProperty("_count").intValue=1;
            so.FindProperty("_startState").intValue=(int)FoodState.Raw;
            so.ApplyModifiedPropertiesWithoutUndo();
            Part<ChashuPiece>(go);
        }
        static void Gun(GameObject go)
        {
            var gun=Part<ChashuBinder>(go);
            var fbx=AssetDatabase.LoadAssetAtPath<GameObject>(GunPath+"fbx/пистолет для обвзяки арматуры.fbx");
            if(!fbx)throw new InvalidOperationException("Не найдена модель "+GunPath);
            var old=go.transform.Find("Model");
            if(old)Object.DestroyImmediate(old.gameObject);
            var model=Object.Instantiate(fbx,go.transform,false);model.name="Model";
            model.transform.localPosition=Vector3.zero;
            var renderers=model.GetComponentsInChildren<MeshRenderer>(true);
            if(renderers.Length==0)throw new InvalidOperationException("У модели вязального пистолета нет MeshRenderer");
            var mat=AssetDatabase.LoadAssetAtPath<Material>(ChashuArt.Root+"Binder.mat");
            if(!mat){mat=new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));AssetDatabase.CreateAsset(mat,ChashuArt.Root+"Binder.mat");}
            Texture2D Tex(string suffix)=>AssetDatabase.LoadAssetAtPath<Texture2D>(GunPath+"tex/пистолет для обвзяки арматуры_Material.001_"+suffix+".png");
            mat.mainTexture=Tex("AlbedoTransparency");
            mat.SetTexture("_BumpMap",Tex("Normal"));mat.EnableKeyword("_NORMALMAP");
            mat.SetTexture("_OcclusionMap",Tex("AO"));mat.EnableKeyword("_OCCLUSIONMAP");
            mat.SetTexture("_MetallicGlossMap",Tex("MetallicSmoothness"));mat.EnableKeyword("_METALLICSPECGLOSSMAP");
            EditorUtility.SetDirty(mat);
            Bounds b=renderers[0].bounds;
            foreach(var r in renderers){b.Encapsulate(r.bounds);r.sharedMaterial=mat;}
            if(b.size.x>b.size.z)model.transform.Rotate(Vector3.up,-90,Space.World);
            model.transform.localScale*=.55f/Mathf.Max(.001f,b.size.x,b.size.y,b.size.z);
            b=renderers[0].bounds;foreach(var r in renderers)b.Encapsulate(r.bounds);
            model.transform.position+=go.transform.position-b.center;
            var col=go.GetComponent<BoxCollider>();col.size=b.size;col.center=Vector3.zero;
            var so=new SerializedObject(gun);
            so.FindProperty("_holdPositionOffset").vector3Value=new Vector3(.02f,.025f,.09f);
            so.ApplyModifiedPropertiesWithoutUndo();
        }
        static Chashu BuildPork(Tonkotsu t,SupplyPreset meal,List<NetworkObject> spawn,StringBuilder log)
        {
            DS.EnsureDir(ChashuArt.Root.TrimEnd('/'));
            var a=Asset<Chashu>(Root+"Chashu.asset");a.Dinner=meal;
            var raw=Group("ChashuRaw","Чашу",FoodState.Raw);
            var liquid=Group("ChashuLiquid","Соусы рамена",FoodState.Poured);
            var pile=Group("ChashuPile","Для соуса",FoodState.Grated);
            string dir=DS.ProductsDir();ushort id=checked((ushort)(DS.MaxId()+1));
            ProductDef Add(string title,FoodGroupDef g,Color c,bool made=true)=>DS.Ensure(title,g,c,.21f,made,dir,ref id,log);
            a.Belly=Add("Свиная грудинка для чашу",raw,new(.9f,.46f,.38f));
            a.Slice=Add("Ломтик чашу",raw,new(.74f,.32f,.11f));
            a.Green=Add("Лук зелёный пучком",raw,new(.23f,.69f,.18f),false);
            a.Chopped=Add("Зелёный лук крупно",raw,new(.38f,.76f,.27f));
            a.Rings=Add("Колечки зелёного лука",raw,new(.46f,.81f,.25f));
            a.Coins=Add("Ломтики имбиря",raw,new(.98f,.79f,.38f));
            a.GarlicPaste=Add("Тёртый чеснок для чашу",pile,new(.99f,.89f,.62f));
            a.Soy=Add("Соевый соус",liquid,new(.24f,.08f,.035f),false);
            a.Sauce=Add("Соус для тушения чашу",liquid,new(.4f,.12f,.025f));
            a.Glaze=Add("Глазурь чашу",liquid,new(.61f,.16f,.04f));
            a.Sugar=DS.Find("Сахар");
            DS.Rule(t.Ginger,FoodState.Raw,FoodProcess.Peel,FoodState.Peeled,2f,log);
            ChashuArt.Build(a);
            var ring=ChashuArt.Tie(false);var line=ChashuArt.Tie(true);
            var meat=Make("PorkBelly",go=>{
                var mats=new Material[19];for(int i=0;i<19;i++)mats[i]=a.Paint[i<16 && i/4%2==0?16:17];
                SetMesh(go,a.Shapes[0],mats);Piece(go,a.Belly);go.transform.localScale=Vector3.one*ChashuPiece.RawScale;
                var ties=Child(go,"Lacing");
                for(int i=0;i<6;i++)
                {
                    var c=Child(ties,"Tie"+i);
                    c.transform.localPosition=i<5?Vector3.right*((i-2)*.116f):Vector3.zero;
                    SetMesh(c,i<5?ring:line,a.Paint[7]);c.SetActive(false);
                }
            });
            var slice=Make("ChashuSlice",go=>{
                var mats=new Material[19];for(int i=0;i<19;i++)mats[i]=a.Paint[i<16?4:6];
                SetMesh(go,a.Shapes[11],mats);Piece(go,a.Slice);go.transform.localScale=Vector3.one*ChashuPiece.RollScale;
            });
            var bunch=Make("Scallions",go=>{SetMesh(go,a.Shapes[7],a.Paint[9],a.Paint[10],a.Paint[11]);Piece(go,a.Green);});
            var soy=Make("SoyBottle",go=>{
                SetMesh(go,ChashuArt.Bottle(),a.Paint[12],a.Paint[13],a.Paint[14]);
                var so=new SerializedObject(Part<LiquidDoseJarItem>(go));
                so.FindProperty("_product").objectReferenceValue=a.Soy;
                so.FindProperty("_capacity").intValue=6*FoodUnits.Trowel;
                so.FindProperty("_infinite").boolValue=false;
                so.FindProperty("_portionsPerDose").intValue=FoodUnits.Trowel;
                so.FindProperty("_color").colorValue=a.Soy.BaseColor;
                so.ApplyModifiedPropertiesWithoutUndo();
            });
            var gun=Make("Binder",Gun);
            if(!gun || !meat || !slice || !bunch || !soy)throw new InvalidOperationException("Не удалось создать префабы чашу");
            a.MeatPrefab=meat.gameObject;a.SlicePrefab=slice.gameObject;a.ToolPrefab=gun.gameObject;
            spawn.AddRange(new[]{meat,slice,bunch,soy,gun});
            EditorUtility.SetDirty(a);return a;
        }
    }
}
