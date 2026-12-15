using System;
using System.Collections.Generic;
using System.Text;
using CatCooks.Food.Supply;
using CatCooks.Food.Tools;
using FishNet.Managing;
using FishNet.Managing.Object;
using FishNet.Object;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object=UnityEngine.Object;
using DS=CatCooks.Food.CatCooksDessertSetup;
using B=CatCooks.Food.ChashuArt.Builder;
using W=CCWorkshopEditor;

namespace CatCooks.Food
{
    internal static partial class TonkotsuSetup
    {
        static Mesh WellShape(bool ham,int left,bool slice)
        {
            int full=ham?8:12;
            float w=ham?.36f:.35f;
            float start=slice?-w*.5f:-full*w*.5f;
            float end=start+left*w;
            var b=new B(6);
            const int n=32;
            Vector3 V(float x,int j,float r)
            {
                float t=j*2f*Mathf.PI/n;
                float k=r*(1+.024f*Mathf.Cos(t*5)+.012f*Mathf.Sin(t*3));
                return new Vector3(x,Mathf.Cos(t)*k*(ham?.8f:.50f),Mathf.Sin(t)*k);
            }
            Vector2 UV(Vector3 p)=>new Vector2(.5f+p.y*.44f,.5f+p.z*.44f);
            void Quad(int slot,Vector3 a,Vector3 c,Vector3 d,Vector3 e)
            {
                b.Quad(slot,a,c,d,e,UV(a),UV(c),UV(d),UV(e));
            }
            float radius=ham?.77f:.94f;
            for(int j=0;j<n;j++)
            {
                for(int i=0;i<left;i++)
                {
                    float x=start+i*w;
                    for(int k=0;k<3;k++)
                    {
                        float ax=x+w*(k==0?0:k==1?.065f:.935f);
                        float bx=x+w*(k==0?.065f:k==1?.935f:1f);
                        float ra=radius*(k==0?.972f:1);
                        float rb=radius*(k==2?.972f:1);
                        Quad(k==1?0:1,V(ax,j,ra),V(ax,j+1,ra),V(bx,j+1,rb),V(bx,j,rb));
                    }
                }
                foreach(bool right in new[]{false,true})
                {
                    float x=right?end:start;
                    int a=right?j:j+1,c=right?j+1:j;
                    float[] rings=ham?new[]{0f,.45f,.66f,.685f,.73f,radius*.972f}:
                        new[]{0f,.49f,.555f,.68f,.744f,radius*.972f};
                    for(int k=0;k<5;k++)
                    {
                        int slot=ham?(k==2 || k==4?5:k==1?3:2):k==0?2:k==1?1:k==2?3:k==3?4:5;
                        Quad(slot,V(x,a,rings[k]),V(x,a,rings[k+1]),V(x,c,rings[k+1]),V(x,c,rings[k]));
                    }
                }
            }
            return b.Save("Well"+(ham?"Ham":"Bake")+(slice?"Portion":"Left"+left));
        }

        static Material[] WellPalette(bool ham)
        {
            string[] colors=(ham?"C75049 913735 ED9284 DE776C D1574B FFD9AB":
                "D97A24 793417 CB6251 493022 E88574 F6BB69").Split(' ');
            var mats=new Material[6];
            for(int i=0;i<6;i++)mats[i]=Tint("Well"+(ham?"Ham":"Beef")+i,colors[i],i==0?.62f:.35f);
            return mats;
        }
        static void WellModel(WellingtonCut cut,bool ham,GameObject slice)
        {
            cut.Ham=ham;cut.Slice=slice;cut.Palette=WellPalette(ham);
            int count=ham?8:12;
            cut.Shapes=new Mesh[count];
            for(int i=0;i<count;i++)cut.Shapes[i]=WellShape(ham,count-i,false);
            if(ham)return;
            cut.PastryShape=TenderloinMesh(true);
            cut.Duxelles=DS.Find("Дюксель");
            cut.Paste=Tint("MushroomBrown","584033",.35f);
            cut.Wrap=Tint("HamWrap","CE675B",.42f);
            cut.Cold=Tint("HamCold","EBACA4",.35f);
            cut.Dough=Tint("WelPastry","F6D794",.23f);
            cut.Wash=Tint("WelEgg","FFAE24",.78f);
        }
        static NetworkObject WellItem(string key,ProductDef def,bool ham,GameObject slice=null)
        {
            string path=Root+key+".prefab";
            bool exists=AssetDatabase.LoadAssetAtPath<GameObject>(path)!=null;
            var go=exists?PrefabUtility.LoadPrefabContents(path):new GameObject(key);
            try
            {
                int layer=LayerMask.NameToLayer("Food");if(layer>=0)go.layer=layer;
                var mf=Part<MeshFilter>(go);
                var mr=Part<MeshRenderer>(go);
                var box=Part<BoxCollider>(go);
                var rb=Part<Rigidbody>(go);rb.mass=slice?3:.3f;rb.angularDamping=3;
                Part<NetworkObject>(go);Part<FishNet.Component.Transforming.NetworkTransform>(go);
                var so=new SerializedObject(Part<FoodPiece>(go));
                so.FindProperty("_product").objectReferenceValue=def;
                so.FindProperty("_count").intValue=1;
                so.FindProperty("_startState").intValue=(int)def.StartState;
                so.ApplyModifiedPropertiesWithoutUndo();
                if(slice)
                {
                    var cut=Part<WellingtonCut>(go);WellModel(cut,true,slice);
                    mf.sharedMesh=cut.Shapes[0];mr.sharedMaterials=cut.Palette;
                }
                else
                {
                    if(ham)Part<WellingtonHamSlice>(go);
                    mf.sharedMesh=WellShape(ham,1,true);mr.sharedMaterials=WellPalette(ham);
                }
                box.center=mf.sharedMesh.bounds.center;box.size=mf.sharedMesh.bounds.size;
                var saved=PrefabUtility.SaveAsPrefabAsset(go,path,out bool ok);
                if(!ok || !saved)throw new InvalidOperationException(path);
                return saved.GetComponent<NetworkObject>();
            }
            finally{if(exists)PrefabUtility.UnloadPrefabContents(go);else Object.DestroyImmediate(go);}
        }
        static Mesh TenderloinMesh(bool dough=false)
        {
            const int length=32,around=32;
            var b=new B(33);
            Vector3 Point(int i,int j)
            {
                float u=i/(float)length,t=2*Mathf.PI*j/around-Mathf.PI/4;
                if(dough)
                {
                    float profile=(i==0 || i==length)?.82f:1f;
                    float ridge=.025f*Mathf.Cos(16*Mathf.PI*u+2*t);
                    return new Vector3((u-.5f)*4.2f,-Mathf.Cos(t)*(.45f+ridge)*profile,-Mathf.Sin(t)*(.91f+ridge)*profile);
                }
                float r=(.225f+.058f*Mathf.Sin(3.8f*u)-.035f*u)
                    *(1+.045f*Mathf.Cos(3*t+u*4)+.022f*Mathf.Sin(7*t-8*u));
                if(i==0 || i==length)r*=.83f;
                return 3f*new Vector3((u-.5f)*(WellingtonBeef.Length/3f),-Mathf.Cos(t)*r*.88f,-Mathf.Sin(t)*r+.038f*Mathf.Sin(5*u));
            }
            Vector2 UV(int i,int j)=>new Vector2(i/(float)length,j/(float)around);
            for(int j=0;j<around;j++)
            {
                for(int i=0;i<length;i++)
                    b.Quad(i/4*4+j/8,Point(i,j),Point(i,j+1),Point(i+1,j+1),Point(i+1,j),UV(i,j),UV(i,j+1),UV(i+1,j+1),UV(i+1,j));
                foreach(int i in new[]{0,length})
                {
                    Vector3 c=new Vector3(Point(i,0).x,0,dough?0:.114f*Mathf.Sin(5f*i/length));
                    Vector3 a=Point(i,i==0?j+1:j),d=Point(i,i==0?j:j+1);
                    Vector2 End(Vector3 v)=>new Vector2(.5f+v.y*2/3,.5f+v.z*2/3);
                    // Split the fan into pairs to keep both triangles non-degenerate.
                    if(j%2==0){
                        Vector3 e=Point(i,j+2);
                        if(i==0)b.Quad(32,c,e,a,d,End(c),End(e),End(a),End(d));
                        else b.Quad(32,c,a,d,e,End(c),End(a),End(d),End(e));
                    }
                }
            }
            return b.Save(dough?"WellingtonDough":"WellingtonTenderloin");
        }

        static Material TenderloinSurface(bool cross,int stage=0)
        {
            string key=stage==1?"WellSear":stage==2?"WellDijon":cross?"WellingtonCut":"WellingtonGrain";
            string path=Root+key+".asset";
            var tex=AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            const int n=512;
            if(!tex){tex=new Texture2D(n,n,TextureFormat.RGBA32,true);AssetDatabase.CreateAsset(tex,path);}
            var pixels=new Color32[n*n];
            for(int y=0;y<n;y++)for(int x=0;x<n;x++)
            {
                float u=x/(n-1f),v=y/(n-1f);
                float Noise(float sx,float sy)
                {
                    float h=Mathf.PerlinNoise(7+u*sx,13+v*sy);
                    return cross?h:Mathf.Lerp(h,Mathf.PerlinNoise(7+u*sx,13+(v-1)*sy),v);
                }
                float grain=Noise(cross?85:9,105),warp=Noise(5,6);
                float lines=Noise(cross?11:3,15)+.085f*(grain-.5f);
                float fat=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.70f,.83f,lines));
                if(!cross)fat=Mathf.Max(fat,.83f*Mathf.Clamp01(1-45*Mathf.Abs(v-.48f-.09f*(warp-.5f)-.025f*Mathf.Sin(u*8))));
                Color flesh=Color.Lerp(new Color(.39f,.045f,.082f),new Color(.97f,.32f,.29f),.54f*warp+.46f*grain);
                Color pixel=Color.Lerp(flesh,new Color(1,.82f,.66f),fat);
                if(stage==1)
                {
                    float heat=Noise(24,35)*.48f+warp*.52f;
                    pixel=Color.Lerp(new Color(.22f,.052f,.02f),new Color(.97f,.51f,.16f),Mathf.InverseLerp(.24f,.74f,heat));
                    pixel=Color.Lerp(pixel,new Color(.17f,.043f,.016f),.56f*Mathf.Pow(Mathf.Abs(Mathf.Sin(38*u+warp)),16));
                }
                if(stage==2)
                {
                    pixel=Color.Lerp(new Color(.61f,.25f,.025f),new Color(1,.79f,.16f),grain*.63f+warp*.37f);
                    if(Noise(174,174)>.79f)pixel*=.52f;
                }
                pixels[y*n+x]=pixel;
            }
            tex.wrapMode=TextureWrapMode.Clamp;tex.SetPixels32(pixels);tex.Apply();EditorUtility.SetDirty(tex);
            var mat=Tint(key,"FFFFFF",stage==2?.72f:cross?.34f:.46f);
            mat.mainTexture=tex;EditorUtility.SetDirty(mat);return mat;
        }
        static NetworkObject TenderloinStock(ProductDef beef,GameObject portion)
        {
            string path=Root+"WellingtonFillet.prefab";
            bool exists=AssetDatabase.LoadAssetAtPath<GameObject>(path)!=null;
            var go=exists?PrefabUtility.LoadPrefabContents(path):new GameObject("WellingtonFillet");
            try
            {
                int layer=LayerMask.NameToLayer("Food");if(layer>=0)go.layer=layer;
                var mesh=TenderloinMesh();
                Part<MeshFilter>(go).sharedMesh=mesh;
                var materials=new Material[33];
                var raw=TenderloinSurface(false);
                for(int i=0;i<32;i++)materials[i]=raw;
                materials[32]=TenderloinSurface(true);
                Part<MeshRenderer>(go).sharedMaterials=materials;
                var col=Part<BoxCollider>(go);col.center=mesh.bounds.center;col.size=mesh.bounds.size;
                var rb=Part<Rigidbody>(go);rb.mass=3f;rb.angularDamping=3;
                Part<NetworkObject>(go);Part<FishNet.Component.Transforming.NetworkTransform>(go);
                var so=new SerializedObject(Part<FoodPiece>(go));
                so.FindProperty("_product").objectReferenceValue=beef;
                so.FindProperty("_count").intValue=1;
                so.FindProperty("_startState").intValue=(int)FoodState.Raw;
                so.ApplyModifiedPropertiesWithoutUndo();
                var beefState=Part<WellingtonBeef>(go);
                beefState.Salt=DS.Find("Соль");
                beefState.Pepper=DS.Find("Перец чёрный")??DS.Find("Перец черный");
                beefState.Crust=TenderloinSurface(false,1);
                beefState.Mustard=TenderloinSurface(false,2);
                WellModel(Part<WellingtonCut>(go),false,portion);
                var saved=PrefabUtility.SaveAsPrefabAsset(go,path,out bool ok);
                if(!ok || !saved)throw new InvalidOperationException(path);
                return saved.GetComponent<NetworkObject>();
            }
            finally{if(exists)PrefabUtility.UnloadPrefabContents(go);else Object.DestroyImmediate(go);}
        }

        static NetworkObject WellChampignon(ProductDef beef)
        {
            string path=Root+"WellingtonMushroom.prefab";
            bool exists=AssetDatabase.LoadAssetAtPath<GameObject>(path)!=null;
            var go=exists?PrefabUtility.LoadPrefabContents(path):new GameObject("WellingtonMushroom");
            try
            {
                int layer=LayerMask.NameToLayer("Food");if(layer>=0)go.layer=layer;
                var mesh=CatCooksOrloffSetup.SaveMesh(CatCooksOrloffSetup.MushroomMesh(.17f,.06f,.13f,.12f),"WellChampignon",new StringBuilder());
                Part<MeshFilter>(go).sharedMesh=mesh;
                Part<MeshRenderer>(go).sharedMaterials=new[]{DS.PlateMat(new StringBuilder())};
                var col=Part<BoxCollider>(go);col.center=mesh.bounds.center;col.size=mesh.bounds.size;
                var rb=Part<Rigidbody>(go);rb.mass=.5f;rb.angularDamping=3;
                Part<NetworkObject>(go);Part<FishNet.Component.Transforming.NetworkTransform>(go);
                var so=new SerializedObject(Part<FoodPiece>(go));
                so.FindProperty("_product").objectReferenceValue=beef;
                so.FindProperty("_count").intValue=3;
                so.FindProperty("_startState").intValue=(int)FoodState.Dirty;
                so.ApplyModifiedPropertiesWithoutUndo();
                var saved=PrefabUtility.SaveAsPrefabAsset(go,path,out bool ok);
                if(!ok || !saved)throw new InvalidOperationException(path);
                return saved.GetComponent<NetworkObject>();
            }
            finally{if(exists)PrefabUtility.UnloadPrefabContents(go);else Object.DestroyImmediate(go);}
        }

        [MenuItem("CatCooks/Блюда/Веллингтон/1. Собрать вырезку и включить доставку")]
        static void BuildWellington()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)return;
            var a=AssetDatabase.LoadAssetAtPath<CoffeePrep>(Root+"CoffeePrep.asset");
            var deliveries=Object.FindObjectsByType<SupplyDelivery>(FindObjectsInactive.Include,FindObjectsSortMode.None);
            var cats=SherbetDeliverySetup.Catalogs(deliveries);
            var dbs=Object.FindObjectsByType<FoodDatabase>(FindObjectsInactive.Include,FindObjectsSortMode.None);
            if(!a || !a.VegetableMenu || cats.Count==0 || deliveries.Length==0 || dbs.Length==0)throw new InvalidOperationException("Открой 02_Game с доставкой и собранным гарниром");
            var registries=new HashSet<SinglePrefabObjects>();
            foreach(var manager in Object.FindObjectsByType<NetworkManager>(FindObjectsInactive.Include,FindObjectsSortMode.None))
                if(manager.SpawnablePrefabs is SinglePrefabObjects registry && registry!=null)
                    registries.Add(registry);
            if(registries.Count==0)
            {
                var defaults=AssetDatabase.LoadAssetAtPath<SinglePrefabObjects>("Assets/DefaultPrefabObjects.asset");
                if(defaults==null)
                {
                    var found=AssetDatabase.FindAssets("t:DefaultPrefabObjects",new[]{"Assets"});
                    if(found.Length==1)defaults=AssetDatabase.LoadAssetAtPath<SinglePrefabObjects>(AssetDatabase.GUIDToAssetPath(found[0]));
                    else if(found.Length>1)throw new InvalidOperationException("[Веллингтон] Найдено несколько реестров FishNet. Открой дополнительно сцену с нужным NetworkManager.");
                }
                if(defaults==null)throw new InvalidOperationException("[Веллингтон] Не найден реестр FishNet. Проверь Assets/DefaultPrefabObjects.asset и Spawnable Prefabs.");
                registries.Add(defaults);
            }

            if(!DS.Find("Дюксель") || !DS.Find("Шампиньоны") || !DS.Find("Тимьян"))
                CatCooksOrloffSetup.MakeProducts();
            if(!a.Yolk)throw new InvalidOperationException("Сначала собери крем-брюле для желтка");
            var pastry=CatCooksTatinStages.WellingtonDough(new StringBuilder());
            ushort next=checked((ushort)(DS.MaxId()+1));
            string dir=DS.ProductsDir();
            var log=new StringBuilder();
            DS.EnsureDir(ChashuArt.Root.TrimEnd('/'));
            var bull=DS.Find("Говядина");
            var salt=DS.Find("Соль");
            var pepper=DS.Find("Перец чёрный")??DS.Find("Перец черный");
            if(!bull || !salt || !pepper)throw new InvalidOperationException("Проверь продукты Говядина, Соль и Перец чёрный");
            var menu=Asset<SupplyPreset>("Assets/CatCooks/Supply/Presets/Preset_Set5_Wellington.asset");
            menu.Title="Веллингтон · правый толстый край";menu.Course=SupplyCourse.Hot;menu.InMenu=false;
            menu.BaseServings=menu.Portions=12;menu.WholeBatches=menu.LimitedStock=menu.ExactBulkStock=true;
            menu.ReservePercent=0;menu.Lines=new();menu.Sides=new(){a.VegetableMenu};
            menu.Lines.Add(new SupplyPreset.Line{Product=bull,Amount=1,Unit=SupplyUnit.Pieces});
            ProductDef Need(string title,int amount,SupplyUnit unit)
            {
                var productDef=DS.Find(title);
                if(!productDef)throw new InvalidOperationException("Не найден продукт "+title);
                menu.Lines.Add(new SupplyPreset.Line{Product=productDef,Amount=amount,Unit=unit});
                return productDef;
            }
            Need("Соль",4,SupplyUnit.Portions);
            menu.Lines.Add(new SupplyPreset.Line{Product=pepper,Amount=1,Unit=SupplyUnit.Portions});
            Need("Горчица",2,SupplyUnit.Portions);
            var mushroom=Need("Шампиньоны",2,SupplyUnit.Pieces);
            Need("Лук репчатый",1,SupplyUnit.Pieces);
            var butter=Need("Сливочное масло",4,SupplyUnit.Trowels);
            var thyme=Need("Тимьян",1,SupplyUnit.Trowels);
            int foodLayer=LayerMask.NameToLayer("Food");
            if(foodLayer>=0)
            {
                var paths=new HashSet<string>();
                foreach(var cat in cats)
                    foreach(var row in cat.Entries)
                        if(row!=null && row.Product==thyme && row.Prefab && row.Prefab.GetComponent<PowderShakerItem>())
                            paths.Add(AssetDatabase.GetAssetPath(row.Prefab.gameObject));
                foreach(var path in paths)
                {
                    if(string.IsNullOrEmpty(path) || !path.EndsWith(".prefab"))continue;
                    using(var scope=new PrefabUtility.EditPrefabContentsScope(path))
                        foreach(var node in scope.prefabContentsRoot.GetComponentsInChildren<Transform>(true))
                            node.gameObject.layer=foodLayer;
                }
            }
            Need("Мука пшеничная",12,SupplyUnit.Portions);
            Need("Яйцо",1,SupplyUnit.Pieces);
            var hamDef=DS.Ensure("Ветчина для Веллингтона",Group("WellHamBlock","Ветчина для Веллингтона",FoodState.Raw),
                new Color(.78f,.28f,.23f),.3f,false,dir,ref next,log);
            var slices=DS.Ensure("Ломтик ветчины",Group("WellHamStrip","Ломтик ветчины",FoodState.Pieces),
                new Color(.92f,.43f,.37f),.13f,true,dir,ref next,log);
            var dish=DS.Ensure("Ломтик Веллингтона",Group("WellDoneSlice","Ломтик Веллингтона",FoodState.Ready),
                new Color(.86f,.48f,.18f),.2f,true,dir,ref next,log);
            var strip=WellItem("WellHamSingle",slices,true);
            var block=WellItem("WellHamWhole",hamDef,true,strip.gameObject);
            var portion=WellItem("WellBeefSingle",dish,false);
            menu.Lines.Add(new SupplyPreset.Line{Product=hamDef,Amount=1,Unit=SupplyUnit.Pieces});
            foreach(var cat in cats)
            {
                cat.Entries.RemoveAll(e=>e!=null && e.Product==hamDef && e.Prefab==block);
                cat.Entries.Insert(0,new SupplyCatalog.Entry{Product=hamDef,Prefab=block,Size=SupplyDelivery.MeasurePrefab(block.gameObject),
                    OverrideCategory=true,Category=SupplyCategory.Meat,PortionsPerItem=1});
                EditorUtility.SetDirty(cat);
            }
            NetworkObject extra=null;
            foreach(var cat in cats)
            {
                if(cat.Entries.Exists(e=>e!=null && !e.Source && e.Product==mushroom && e.Prefab && e.Prefab.GetComponent<FoodPiece>()))continue;
                if(!extra)extra=WellChampignon(mushroom);
                cat.Entries.Insert(0,new SupplyCatalog.Entry{Product=mushroom,Prefab=extra,Size=SupplyDelivery.MeasurePrefab(extra.gameObject),
                    OverrideCategory=true,Category=SupplyCategory.Vegetables,PortionsPerItem=3});
                EditorUtility.SetDirty(cat);
            }
            foreach(var cat in cats)
            foreach(int n in new[]{1,12,13,24,25})
            {
                var plan=SupplyPlanner.Plan(new List<(SupplyPreset preset,int portions)>{(menu,n)},cat,menu,n);
                int batches=(n+11)/12;
                foreach(var line in menu.Lines)
                    if(!plan.Lines.Exists(x=>(line.Product==butter ? x.Product && string.Equals(x.Product.Title?.Trim(),"Молоко",StringComparison.OrdinalIgnoreCase) : x.Product==line.Product)
                        && x.Problem==null && x.Items>0 && x.NeedRounded>=batches*line.Amount*
                        (line.Product==butter?8:SupplyPreset.PortionsPer(line.Unit))))
                        throw new InvalidOperationException(plan.Report());
                int whole=0;
                foreach(var item in plan.Items)
                {
                    if(item.Product!=bull)continue;
                    if(!item.Prefab || !item.Prefab.GetComponent<FoodCarcass>() || item.TrimPortions>0 ||
                       !Array.Exists(item.Prefab.GetComponentsInChildren<MeatPartTag>(true),
                           t=>t.Species==MeatSpecies.Beef && t.Part==MeatPart.LoinR))
                        throw new InvalidOperationException("В каталоге для Говядины нужна целая новая туша быка с правым толстым краем");
                    whole++;
                }
                if(whole!=batches)throw new InvalidOperationException(plan.Report());
                if(n==12)Debug.Log(plan.Report());
            }
            var product=DS.Ensure("Говяжья вырезка",Group("WellingtonFilletGroup","Говяжья вырезка",FoodState.Raw),
                new Color(.74f,.16f,.14f),.2f,true,dir,ref next,log);
            var prefab=TenderloinStock(product,portion.gameObject);
            foreach(var list in registries)
            {
                foreach(var obj in new[]{strip,block,portion,pastry.GetComponent<NetworkObject>()})
                    list.AddObject(obj,checkForDuplicates:true,initializeAdded:false);
                if(extra)list.AddObject(extra,checkForDuplicates:true,initializeAdded:false);
                list.AddObject(prefab,checkForDuplicates:true,initializeAdded:false);
                EditorUtility.SetDirty(list);
            }
            EditorUtility.SetDirty(menu);AssetDatabase.SaveAssets();
            foreach(var db in dbs){Undo.RecordObject(db,"Веллингтон");db.CollectFromProject();EditorSceneManager.MarkSceneDirty(db.gameObject.scene);}
            foreach(var d in deliveries)
            {
                W.Set(d,"_wellingtonFillet",prefab.gameObject);W.Set(d,"_wellingtonDinner",menu);
                EditorSceneManager.MarkSceneDirty(d.gameObject.scene);
            }
            EditorApplication.ExecuteMenuItem("Tools/Fish-Networking/Utility/Refresh Default Prefabs");
            if(strip.GetComponent<WellingtonHamSlice>()==null || !block.GetComponent<WellingtonCut>() ||
               block.GetComponent<WellingtonCut>().Shapes.Length!=8 || !prefab.GetComponent<WellingtonCut>() ||
               prefab.GetComponent<WellingtonCut>().Shapes.Length!=12 || !prefab.GetComponent<WellingtonCut>().PastryShape ||
               !prefab.GetComponent<WellingtonCut>().Duxelles || !prefab.GetComponent<WellingtonCut>().Slice)
                throw new InvalidOperationException("Проверь префабы ветчины, рулета и ломтиков");
            Debug.Log("Веллингтон · доставка проверена на 1/12/13/24/25. Сохрани сцену. Home → бык → правый толстый край.");
        }

        [MenuItem("CatCooks/Блюда/Веллингтон/2. Вернуть прежнюю доставку")]
        static void StopWellington()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)return;
            foreach(var d in Object.FindObjectsByType<SupplyDelivery>(FindObjectsInactive.Include,FindObjectsSortMode.None))
            {W.Set(d,"_wellingtonDinner",null);EditorSceneManager.MarkSceneDirty(d.gameObject.scene);}
        }
    }
}
