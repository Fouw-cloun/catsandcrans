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
    [CustomEditor(typeof(CoffeeBrew))]
    sealed class CoffeeTestInspector:UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            if(Application.isPlaying && GUILayout.Button("Тест · заполнить на 12 чашек") &&
               !CoffeeBrew.TestFill(((CoffeeBrew)target).GetComponent<Cookware>()))
                Debug.LogWarning("Нужна пустая турка вне песка на хосте.");
        }
    }

    internal static partial class TonkotsuSetup
    {
        const string CoffeeMenu="CatCooks/Блюда/Кофе/";
        [MenuItem(CoffeeMenu+"1. Собрать кофе и заполнить самосвал")]
        static void BuildCoffee()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)return;
            var deliveries=Object.FindObjectsByType<SupplyDelivery>(FindObjectsInactive.Include,FindObjectsSortMode.None);
            var cats=SherbetDeliverySetup.Catalogs(deliveries);
            var dbs=Object.FindObjectsByType<FoodDatabase>(FindObjectsInactive.Include,FindObjectsSortMode.None);
            if(deliveries.Length==0 || dbs.Length==0 || cats.Count==0)
                throw new InvalidOperationException("Открой 02_Game с доставкой, каталогом и FoodDatabase");
            var truck=Selection.activeGameObject?Selection.activeGameObject.GetComponentInParent<CCDumpTruckCargo>():null;
            if(!truck)
            {
                foreach(var candidate in Object.FindObjectsByType<CCDumpTruckCargo>(FindObjectsInactive.Include,FindObjectsSortMode.None))
                {
                    if(candidate.name!="DumpTruck_Workshop_Clean")continue;
                    if(truck)throw new InvalidOperationException("Выдели нужный самосвал в Hierarchy");
                    truck=candidate;
                }
            }
            if(!truck || !truck.gameObject.scene.IsValid() || !truck.truck || !truck.truck.Bed ||
                !truck.cookware || !(truck.cookware.InsideVolume is BoxCollider volume))
                throw new InvalidOperationException("Выдели DumpTruck_Workshop_Clean в сцене. Проверь CCDumpTruckCargo → Truck, Cookware и Receive.");
            // 02_Game can be edited without the FishNet bootstrap scene.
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
                    else if(found.Length>1)throw new InvalidOperationException("[Кофе] Найдено несколько реестров FishNet. Открой дополнительно сцену с нужным NetworkManager.");
                }
                if(defaults==null)throw new InvalidOperationException("[Кофе] Не найден реестр FishNet. Проверь Assets/DefaultPrefabObjects.asset и Spawnable Prefabs.");
                registries.Add(defaults);
            }
            DS.EnsureDir(Root.TrimEnd('/'));DS.EnsureDir(ChashuArt.Root.TrimEnd('/'));
            DS.EnsureDir("Assets/CatCooks/Supply/Presets");
            var log=new StringBuilder("[Кофе · подготовка]\n");
            var a=Asset<CoffeePrep>(Root+"CoffeePrep.asset");
            a.Sugar=DS.Find("Сахар");a.Water=DS.Find("Вода");
            if(!a.Sugar || !a.Water)throw new InvalidOperationException("Нужны Сахар и Вода");
            ushort next=checked((ushort)(DS.MaxId()+1));
            string dir=DS.ProductsDir();
            ProductDef Product(string key,string title,string hex,FoodState state,bool made=true)
            {
                ColorUtility.TryParseHtmlString("#"+hex,out var color);
                return DS.Ensure(title,Group("Cezve"+key,title,state),color,.1f,made,dir,ref next,log);
            }
            a.Green=Product("Green","Зелёный кофе","9EA462",FoodState.Scooped,false);
            a.Roast=Product("Roast","Обжаренный кофе","854322",FoodState.Scooped);
            a.Coarse=Product("Coarse","Кофе крупного помола","68391F",FoodState.Grated);
            a.Fine=Product("Powder","Кофейная пыль","462211",FoodState.Dust);
            a.Pods=Product("Pods","Кардамон в стручках","9AAB45",FoodState.Scooped,false);
            a.Spice=Product("Spice","Кардамон молотый","B3A761",FoodState.Dust);
            a.Mix=Product("Cold","Кофе в турке · холодная смесь","492411",FoodState.Poured);
            a.ReadyCoffee=Product("Brew","Кофе по-турецки","391B10",FoodState.Poured);
            a.MildCoffee=Product("Light","Кофе слабой обжарки","572C19",FoodState.Poured);
            a.SpiltCoffee=Product("Over","Кофе убежавший","27150D",FoodState.Poured);
            a.Crema=Grain("CoffeeCrema","C58046");
            var foam=new B(1);
            Oval(foam,0,Vector3.zero,new Vector3(1,.145f,1),Quaternion.identity,32);
            for(int j=0;j<86;j++){
                float r=.91f*Mathf.Sqrt((j+.5f)/86),angle=j*2.39996f;
                var pos=new Vector3(r*Mathf.Cos(angle),.137f*Mathf.Sqrt(1-r*r),r*Mathf.Sin(angle));
                Oval(foam,0,pos,Vector3.one*(.029f+j%6*.012f),Quaternion.identity,6);
            }
            a.FoamMesh=foam.Save("CezveFoam");
            a.GreenSkin=Grain("GreenBeans","A5AC70");
            a.BrownSkin=Tint("RoastBean","914C29",.44f);
            a.DarkSkin=Tint("BurntBean","2B160E");
            a.PodSkin=Grain("GreenPods","97A344");
            a.Sand=Grain("TruckSand","E3B66E");
            a.Sand.mainTextureScale=new Vector2(4,8);a.Sand.SetFloat("_Smoothness",.07f);
            var cluster=new B(1);
            SeedPile(cluster,0,108,Vector3.zero,.94f,.099f);
            a.Beans=cluster.Save("CezveBeans");
            var spawn=new List<NetworkObject>();
            NetworkObject Bag(ProductDef product,string key,int count,bool pods)
            {
                var bag=Make("Set5"+key,go=>{
                    var b=new B(3);
                    void Ring(int k,float low,float high,float r,float end,float hole=0)=>
                        b.Tube(k,Vector3.up*low,Vector3.up*high,r,end,hole,20);
                    Ring(0,-.26f,-.2f,.19f,.24f);
                    Ring(0,-.2f,.06f,.24f,.255f);
                    Ring(1,-.135f,-.109f,.248f,.25f,.235f);
                    Ring(1,-.094f,-.085f,.25f,.251f,.235f);
                    Ring(0,.06f,.19f,.255f,.203f);
                    Ring(1,.17f,.19f,.22f,.22f,.19f);
                    Ring(0,.19f,.235f,.214f,.23f,.186f);
                    SeedPile(b,2,64,.224f*Vector3.up,.17f,.024f);
                    Oval(b,1,new Vector3(0,.015f,.251f),new Vector3(.093f,.092f,.012f),Quaternion.identity,18);
                    Seed(b,2,new Vector3(0,.014f,.265f),.067f,Quaternion.Euler(90,0,37));
                    SetMesh(go,b.Save("Set5"+key),Grain("CoffeeSack","E6C294",true),
                        Tint(key+"Band",pods?"326455":"793727"),pods?a.PodSkin:a.GreenSkin);
                    if(pods)go.transform.localScale=Vector3.one*.72f;
                    Part<PickupItem>(go);
                    var sack=Part<BulkSack>(go);
                    W.Set(sack,"_product",product);W.Set(sack,"_state",(int)FoodState.Scooped);
                    W.Set(sack,"_supply",count);W.Set(sack,"_showHeap",false);
                    W.Set(sack,"_infinite",false);W.Set(sack,"_showPortionHint",true);
                });
                spawn.Add(bag);return bag;
            }
            var green=Bag(a.Green,"Coffee",6,false);
            var spice=Bag(a.Pods,"Cardamom",2,true);
            var menu=a.Menu=Asset<SupplyPreset>("Assets/CatCooks/Supply/Presets/Preset_Set5_Coffee.asset");
            menu.Title="Кофе по-турецки";menu.Course=SupplyCourse.Drink;menu.InMenu=false;
            menu.BaseServings=menu.Portions=12;menu.WholeBatches=menu.LimitedStock=menu.ExactBulkStock=true;
            menu.ReservePercent=0;menu.Lines=new();menu.Sides=new();
            void Line(ProductDef d,int n,SupplyUnit unit)=>menu.Lines.Add(new SupplyPreset.Line{Product=d,Amount=n,Unit=unit});
            Line(a.Green,3,SupplyUnit.Trowels);Line(a.Pods,1,SupplyUnit.Trowels);
            Line(a.Sugar,3,SupplyUnit.Trowels);Line(a.Water,3,SupplyUnit.Buckets);
            a.Pot=Asset<CookwareDef>(Root+"CezveDef.asset");a.Pot.Title="Медная турка";
            a.Pot.Capacity=80;a.Pot.Absorbs=true;a.Pot.Kind=CookwareKind.Pot;a.Pot.HeatProcess=FoodProcess.None;
            var pot=MakeCezve(a);a.PotPrefab=pot.gameObject;spawn.Add(pot);
            foreach(var cat in cats)
            {
                void Register(ProductDef d,NetworkObject prefab)
                {
                    cat.Entries.RemoveAll(e=>e!=null && e.Source && e.Product==d && (!e.Prefab || e.Prefab==prefab));
                    cat.Entries.Add(new SupplyCatalog.Entry{Product=d,Prefab=prefab,Source=true,
                        Size=SupplyDelivery.MeasurePrefab(prefab.gameObject),PortionsPerItem=SupplyPlanner.CapacityOf(prefab),
                        OverrideCategory=true,Category=SupplyCategory.Grocery});
                }
                Register(a.Green,green);Register(a.Pods,spice);EditorUtility.SetDirty(cat);
                foreach(int guests in new[]{1,12,13,20,24,30,40})
                {
                    var plan=SupplyPlanner.Plan(new List<(SupplyPreset preset,int portions)>{(menu,guests)},cat);
                    int batches=(guests+11)/12;
                    foreach(var d in new[]{a.Green,a.Sugar,a.Pods})
                    {
                        var line=plan.Lines.Find(x=>x.Product==d);
                        if(line==null || line.Problem!=null || line.Items<1 || line.NeedRounded!=batches*(d==a.Pods?2:6))
                            throw new InvalidOperationException(plan.Report());
                    }
                    log.AppendLine($"Котов {guests} · турок в поставке 1 · партий {batches}");
                }
            }
            foreach(var list in registries)
            {
                foreach(var prefab in spawn)list.AddObject(prefab,checkForDuplicates:true,initializeAdded:false);
                EditorUtility.SetDirty(list);
            }
            foreach(var db in dbs)
            {
                Undo.RecordObject(db,"Кофе");db.CollectFromProject();
                EditorSceneManager.MarkSceneDirty(db.gameObject.scene);
            }
            foreach(var d in deliveries)
            {
                W.Set(d,"_coffeeDinner",menu);
                EditorSceneManager.MarkSceneDirty(d.gameObject.scene);
            }
            InstallSand(truck,volume,a);
            EditorUtility.SetDirty(a);EditorUtility.SetDirty(menu);
            AssetDatabase.SaveAssets();
            EditorApplication.ExecuteMenuItem("Tools/Fish-Networking/Utility/Refresh Default Prefabs");
            CookRecipeBook.Reload();
            Debug.Log(log.AppendLine("Кофе · сохрани сцену и начни новую доставку через Home.").ToString(),truck);
        }

        [MenuItem(CoffeeMenu+"Тест. Наполнить пустую турку")]
        static void FillTestCoffee()
        {
            if(!Application.isPlaying){Debug.LogWarning("Запусти игру хостом");return;}
            var selected=Selection.activeGameObject?Selection.activeGameObject.GetComponentInParent<CoffeeBrew>():null;
            var cam=Camera.main;
            var pots=Object.FindObjectsByType<CoffeeBrew>(FindObjectsInactive.Exclude,FindObjectsSortMode.None);
            if(cam)Array.Sort(pots,(x,y)=>(x.transform.position-cam.transform.position).sqrMagnitude.CompareTo((y.transform.position-cam.transform.position).sqrMagnitude));
            foreach(var item in pots)
                if((!selected || item==selected) && CoffeeBrew.TestFill(item.GetComponent<Cookware>()))
                {Debug.Log("Турка заполнена · 12 порций",item);return;}
            Debug.LogWarning("Нужна пустая турка вне песка на хосте. Проверь сборку кофе.");
        }
        [MenuItem("CatCooks/Блюда/Крем-брюле/1. Подключить крем и доставку")]
        static void BuildBrulee()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)return;
            var a=AssetDatabase.LoadAssetAtPath<CoffeePrep>(Root+"CoffeePrep.asset");
            var deliveries=Object.FindObjectsByType<SupplyDelivery>(FindObjectsInactive.Include,FindObjectsSortMode.None);
            if(!a || !a.Sugar || deliveries.Length==0)throw new InvalidOperationException("Открой 02_Game с настроенным кофе");
            var egg=DS.Find("Яйцо");
            a.Cream=DS.Find("Сливки");a.Yolk=DS.Find("Яичный желток");
            if(!a.Cream || !a.Yolk || !egg)throw new InvalidOperationException("Нужны Сливки, Яичный желток и Яйцо");
            var shader=Shader.Find("CatCooks/BruleeWater");
            if(!shader)throw new InvalidOperationException("Не импортирован BruleeWater.shader");
            string path=Root+"BruleeWater.mat";
            a.BathWater=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(!a.BathWater){a.BathWater=new Material(shader);AssetDatabase.CreateAsset(a.BathWater,path);}
            a.CustardSkin=Tint("BruleeCustard","FFD480",.68f);
            ushort next=checked((ushort)(DS.MaxId()+1));
            var log=new StringBuilder();
            a.Custard=DS.Ensure("Смесь крем-брюле",Group("BruleeCustard","Смесь крем-брюле",FoodState.Poured),
                new Color(1,.82f,.48f),.1f,true,DS.ProductsDir(),ref next,log);
            a.Brulee=DS.Ensure("Крем-брюле",Group("BruleeReady","Крем-брюле",FoodState.Ready),
                new Color(.93f,.52f,.14f),.1f,true,DS.ProductsDir(),ref next,log);
            a.Baked=Tint("CreamSet","FFBF58",.42f);
            a.Crystals=Tint("SugarWhite","FFF3D2",.3f);
            a.Amber=Tint("AmberGlass","DD6812",.84f);
            a.Toffee=Tint("Toffee","833408",.72f);
            a.Char=Tint("CharredTop","381C12",.22f);
            var crust=new B(2);
            Oval(crust,0,Vector3.zero,new Vector3(.826f,.046f,.826f),Quaternion.identity,40,.006f);
            for(int j=0;j<90;j++)
            {
                float t=j*2.39996f,r=.765f*Mathf.Sqrt((j+.5f)/90);
                float size=.016f+.009f*(j%6);
                Oval(crust,1,new Vector3(r*Mathf.Cos(t),.042f*Mathf.Sqrt(1-r*r/.69f),r*Mathf.Sin(t)),
                     new Vector3(size,.016f,size*.77f),Quaternion.identity,6);
            }
            a.CrustMesh=crust.Save("BruleeCrust");
            var cake=new B(1);
            cake.Tube(0,Vector3.zero,Vector3.up*.83f,.72f,.824f,0,48);
            a.CakeMesh=cake.Save("BruleeCake");
            var menu=a.BruleeMenu=Asset<SupplyPreset>("Assets/CatCooks/Supply/Presets/Preset_Set5_Brulee.asset");
            menu.Title="Крем-брюле";menu.Course=SupplyCourse.Dessert;menu.InMenu=false;
            menu.BaseServings=menu.Portions=12;menu.WholeBatches=menu.LimitedStock=menu.ExactBulkStock=true;
            menu.ReservePercent=0;menu.Lines=new();menu.Sides=new();
            void Need(ProductDef p,int n,SupplyUnit u)=>menu.Lines.Add(new SupplyPreset.Line{Product=p,Amount=n,Unit=u});
            Need(a.Cream,12,SupplyUnit.Portions);Need(egg,6,SupplyUnit.Pieces);Need(a.Sugar,8,SupplyUnit.Trowels);
            foreach(var cat in SherbetDeliverySetup.Catalogs(deliveries))
            {
                foreach(int guests in new[]{1,12,13,24,25})
                {
                    var plan=SupplyPlanner.Plan(new List<(SupplyPreset preset,int portions)>{(menu,guests)},cat);
                    int batches=(guests+11)/12;
                    if(plan.Lines.Exists(x=>x.Problem!=null) ||
                        !plan.Lines.Exists(x=>x.Product==egg && x.NeedRounded==6*batches) ||
                        !plan.Lines.Exists(x=>x.Product==a.Sugar && x.NeedRounded==16*batches) ||
                        !plan.Lines.Exists(x=>x.Product && x.Product.Title.Trim()=="Молоко" && x.NeedRounded==24*batches))
                        throw new InvalidOperationException(plan.Report());
                    if(guests==12)Debug.Log(plan.Report());
                }
            }
            EditorUtility.SetDirty(menu);EditorUtility.SetDirty(a);AssetDatabase.SaveAssets();
            foreach(var db in Object.FindObjectsByType<FoodDatabase>(FindObjectsInactive.Include,FindObjectsSortMode.None))
            {
                Undo.RecordObject(db,"Крем-брюле");db.CollectFromProject();
                EditorSceneManager.MarkSceneDirty(db.gameObject.scene);
            }
            foreach(var d in deliveries)
            {
                W.Set(d,"_bruleeDinner",menu);
                EditorSceneManager.MarkSceneDirty(d.gameObject.scene);
            }
            Debug.Log("Крем-брюле подключён · сохрани сцену · Home");
        }

        [MenuItem("CatCooks/Блюда/Крем-брюле/2. Отключить доставку десерта")]
        static void StopBrulee()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)return;
            foreach(var d in Object.FindObjectsByType<SupplyDelivery>(FindObjectsInactive.Include,FindObjectsSortMode.None))
            {
                W.Set(d,"_bruleeDinner",null);
                EditorSceneManager.MarkSceneDirty(d.gameObject.scene);
            }
        }
        [MenuItem(CoffeeMenu+"2. Вернуть прежнюю доставку")]
        static void StopCoffee()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)return;
            foreach(var d in Object.FindObjectsByType<SupplyDelivery>(FindObjectsInactive.Include,FindObjectsSortMode.None))
            {
                W.Set(d,"_coffeeDinner",null);
                EditorSceneManager.MarkSceneDirty(d.gameObject.scene);
            }
        }

        static Mesh VegetableShape(int kind,bool sliced)
        {
            var b=new B(3);
            var up=Vector3.up;
            void Bulb(int slot,Vector3 centre,Vector3 size)=>Oval(b,slot,centre,size,Quaternion.identity,14,.019f);
            if(!sliced)
            {
                if(kind==0)
                {
                    b.Tube(0,Vector3.left*.29f,Vector3.right*.19f,.025f,.115f,0,16);
                    Bulb(1,Vector3.right*.19f,new Vector3(.06f,.112f,.112f));
                    b.Tube(2,Vector3.right*.23f,Vector3.right*.31f,.04f,.02f);
                }
                else if(kind==2)
                {
                    Bulb(0,Vector3.zero,new Vector3(.36f,.118f,.12f));
                    for(int i=0;i<7;i++)
                    {
                        float a=i*6.283f/7;
                        Bulb(1,new Vector3(0,.084f*Mathf.Sin(a),.084f*Mathf.Cos(a)),new Vector3(.28f,.036f,.036f));
                    }
                    b.Tube(2,Vector3.right*.3f,Vector3.right*.39f,.048f,.031f);
                }
                else
                {
                    int lobes=kind==3?4:kind==4?8:1;
                    float r=kind==1?.17f:kind==3?.125f:.075f;
                    for(int j=0;j<lobes;j++)
                    {
                        float a=j*6.283f/lobes;
                        Bulb(j%2,new Vector3(Mathf.Cos(a),0,Mathf.Sin(a))*(lobes>1?.09f:0),
                             new Vector3(r,kind==3?.202f:.15f,r));
                    }
                    b.Tube(1,up*.1f,up*.19f,.08f,.041f);
                    b.Tube(2,up*.18f,up*.26f+Vector3.right*.04f,.036f,.018f);
                }
            }
            else
            {
                if(kind==0 || kind==2)
                {
                    b.Tube(0,-up*.05f,up*.05f,.16f,.16f,0,18);
                    b.Tube(1,up*.05f,up*.055f,.138f,.138f,0,18);
                    for(int j=0;j<5;j++)Bulb(2,new Vector3(.069f*Mathf.Cos(j*1.257f),.056f,.069f*Mathf.Sin(j*1.257f)),new Vector3(.012f,.006f,.02f));
                }
                else if(kind==1)
                {
                    for(int j=0;j<3;j++)b.Tube(j,-up*.038f,up*.038f,.183f-j*.038f,.18f-j*.038f,.15f-j*.038f,22);
                }
                else if(kind==3)
                {
                    for(int j=0;j<7;j++)
                    {
                        float a=(j-3)*.35f;
                        Oval(b,0,new Vector3(.21f*Mathf.Sin(a),0,.19f*Mathf.Cos(a)-.14f),
                            new Vector3(.078f,.044f,.058f),Quaternion.Euler(0,a*57,0),10);
                    }
                    Bulb(1,new Vector3(0,.037f,.04f),new Vector3(.10f,.012f,.031f));
                    Bulb(2,new Vector3(.12f,.034f,.015f),new Vector3(.024f,.012f,.017f));
                }
                else
                {
                    Bulb(0,Vector3.zero,new Vector3(.129f,.068f,.085f));
                    Bulb(1,Vector3.right*.078f,new Vector3(.079f,.046f,.054f));
                    Bulb(2,Vector3.left*.12f,new Vector3(.02f,.025f,.04f));
                }
            }
            return b.Save("RoastVeg"+kind+(sliced?"Slice":"Whole"));
        }

        static NetworkObject VegStock(CoffeePrep a,int k)
        {
            string path=Root+"RoastStock"+k+".prefab";
            bool exists=AssetDatabase.LoadAssetAtPath<GameObject>(path)!=null;
            var go=exists?PrefabUtility.LoadPrefabContents(path):new GameObject("RoastStock"+k);
            try
            {
                int layer=LayerMask.NameToLayer("Food");if(layer>=0)go.layer=layer;
                var mesh=a.VegWhole[k];
                Part<MeshFilter>(go).sharedMesh=mesh;
                Part<MeshRenderer>(go).sharedMaterials=new[]{a.VegRaw[k],a.VegRaw[k+5],a.VegRaw[10]};
                var col=Part<BoxCollider>(go);col.center=mesh.bounds.center;col.size=mesh.bounds.size;
                var rb=Part<Rigidbody>(go);rb.mass=.24f;rb.angularDamping=3;
                Part<NetworkObject>(go);Part<FishNet.Component.Transforming.NetworkTransform>(go);
                var so=new SerializedObject(Part<FoodPiece>(go));
                so.FindProperty("_product").objectReferenceValue=a.Vegetables[k];
                so.FindProperty("_count").intValue=1;
                so.FindProperty("_startState").intValue=(int)FoodState.Raw;
                so.ApplyModifiedPropertiesWithoutUndo();
                var saved=PrefabUtility.SaveAsPrefabAsset(go,path,out bool ok);
                if(!ok || !saved)throw new InvalidOperationException(path);
                return saved.GetComponent<NetworkObject>();
            }
            finally{if(exists)PrefabUtility.UnloadPrefabContents(go);else Object.DestroyImmediate(go);}
        }

        [MenuItem("CatCooks/Блюда/Запечённые овощи/1. Собрать гарнир и включить доставку")]
        static void BuildVegetables()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)return;
            var a=AssetDatabase.LoadAssetAtPath<CoffeePrep>(Root+"CoffeePrep.asset");
            var deliveries=Object.FindObjectsByType<SupplyDelivery>(FindObjectsInactive.Include,FindObjectsSortMode.None);
            var cats=SherbetDeliverySetup.Catalogs(deliveries);
            var dbs=Object.FindObjectsByType<FoodDatabase>(FindObjectsInactive.Include,FindObjectsSortMode.None);
            if(!a || cats.Count==0 || deliveries.Length==0 || dbs.Length==0)throw new InvalidOperationException("Открой 02_Game с доставкой и набором кофе");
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
                    else if(found.Length>1)throw new InvalidOperationException("[Кофе] Найдено несколько реестров FishNet. Открой дополнительно сцену с нужным NetworkManager.");
                }
                if(defaults==null)throw new InvalidOperationException("[Кофе] Не найден реестр FishNet. Проверь Assets/DefaultPrefabObjects.asset и Spawnable Prefabs.");
                registries.Add(defaults);
            }

            ushort next=checked((ushort)(DS.MaxId()+1));
            string dir=DS.ProductsDir();
            var log=new StringBuilder();
            ProductDef Veg(string key,string title,string hex)
            {
                ColorUtility.TryParseHtmlString("#"+hex,out var c);
                return DS.Find(title)??DS.Ensure(title,Group("Garden"+key,title,FoodState.Raw),c,.18f,false,dir,ref next,log);
            }
            a.Vegetables=new[]{DS.Find("Морковь"),DS.Find("Лук репчатый"),Veg("Zucchini","Кабачок","55903B"),
                Veg("RedPepper","Перец болгарский","D43219"),DS.Find("Чеснок")};
            a.VegHoney=DS.Find("Мёд")??DS.Find("Мед");
            if(!a.VegHoney || Array.Exists(a.Vegetables,v=>!v))throw new InvalidOperationException("Проверь морковь, лук, чеснок и мёд");
            a.RoastVegetables=DS.Ensure("Запечённые овощи",Group("GardenRoast","Запечённые овощи",FoodState.Ready),
                new Color(.93f,.38f,.1f),.1f,true,dir,ref next,log);
            a.VegGlaze=Tint("GardenHoney","F4A125",.91f);
            a.VegWhole=new Mesh[5];a.VegSlices=new Mesh[5];
            for(int k=0;k<5;k++){a.VegWhole[k]=VegetableShape(k,false);a.VegSlices[k]=VegetableShape(k,true);}
            Material[] Palette(string key,string hex,float gloss)
            {
                string[] colors=hex.Split(' ');
                var result=new Material[colors.Length];
                for(int j=0;j<colors.Length;j++)result[j]=Tint("Garden"+key+j,colors[j],gloss);
                return result;
            }
            a.VegRaw=Palette("Raw","EF6816 F1BE85 296436 D72813 FCEBC2 FF9F23 FCE8B4 77A940 FF5032 FFF6CB 6F952F",.35f);
            a.VegGold=Palette("Gold","C94E0C 9A4927 416322 B3210A E5A244 FF8823 E9A85F D8D776 F85014 F4C669 73300D",.68f);
            a.VegBurn=Palette("Dark","6F2813 57281D 28310E 711907 A76726 B95818 AA6534 817530 B6220E C08246 301409",.33f);
            var menu=a.VegetableMenu=Asset<SupplyPreset>("Assets/CatCooks/Supply/Presets/Preset_Set5_Vegetables.asset");
            menu.Title="Запечённые овощи";menu.Course=SupplyCourse.Hot;menu.InMenu=false;
            menu.BaseServings=menu.Portions=12;menu.WholeBatches=menu.LimitedStock=menu.ExactBulkStock=true;
            menu.ReservePercent=0;menu.Lines=new();menu.Sides=new();
            for(int k=0;k<5;k++)menu.Lines.Add(new SupplyPreset.Line{Product=a.Vegetables[k],Amount=k==4?1:2,Unit=SupplyUnit.Pieces});
            menu.Lines.Add(new SupplyPreset.Line{Product=a.VegHoney,Amount=2,Unit=SupplyUnit.Portions});
            var jar=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/CatCooks/Supply/Products/Med_LiquidDoseJarItem.prefab");
            if(!jar || !jar.GetComponent<NetworkObject>() || !jar.GetComponent<LiquidDoseJarItem>())throw new InvalidOperationException("Нужна банка мёда из набора щербета");
            var prefabs=new List<NetworkObject>{jar.GetComponent<NetworkObject>()};
            for(int k=0;k<5;k++)
            {
                var product=a.Vegetables[k];
                NetworkObject stock=null;
                foreach(var cat in cats)
                {
                    if(cat.Entries.Exists(e=>e!=null && e.Product==product && !e.Source && e.Prefab && e.Prefab.GetComponent<FoodPiece>()))continue;
                    if(!stock){stock=VegStock(a,k);prefabs.Add(stock);}
                    cat.Entries.Insert(0,new SupplyCatalog.Entry{Product=product,Prefab=stock,Size=SupplyDelivery.MeasurePrefab(stock.gameObject),
                        OverrideCategory=true,Category=SupplyCategory.Vegetables,PortionsPerItem=1});
                }
            }
            foreach(var cat in cats)
            {
                if(!cat.Entries.Exists(e=>e!=null && e.Source && e.Product==a.VegHoney && e.Prefab && e.Prefab.GetComponent<LiquidDoseJarItem>()))
                    cat.Entries.Insert(0,new SupplyCatalog.Entry{Product=a.VegHoney,Prefab=prefabs[0],Source=true,Size=SupplyDelivery.MeasurePrefab(jar)});
                EditorUtility.SetDirty(cat);
                foreach(int n in new[]{1,12,13,24,25})
                {
                    var plan=SupplyPlanner.Plan(new List<(SupplyPreset preset,int portions)>{(menu,n)},cat);
                    foreach(var l in menu.Lines)
                        if(!plan.Lines.Exists(x=>x.Product==l.Product && x.Problem==null && x.Items>0 && x.NeedRounded==l.Amount*((n+11)/12)))
                            throw new InvalidOperationException(plan.Report());
                    if(n==12)Debug.Log(plan.Report());
                }
            }
            foreach(var list in registries)
            {
                foreach(var prefab in prefabs)list.AddObject(prefab,checkForDuplicates:true,initializeAdded:false);
                EditorUtility.SetDirty(list);
            }
            EditorUtility.SetDirty(menu);EditorUtility.SetDirty(a);AssetDatabase.SaveAssets();
            foreach(var db in dbs){Undo.RecordObject(db,"Гарнир");db.CollectFromProject();EditorSceneManager.MarkSceneDirty(db.gameObject.scene);}
            foreach(var d in deliveries){W.Set(d,"_vegDinner",menu);EditorSceneManager.MarkSceneDirty(d.gameObject.scene);}
            EditorApplication.ExecuteMenuItem("Tools/Fish-Networking/Utility/Refresh Default Prefabs");
            Debug.Log("Овощи · сохрани сцену и вызови Home");
        }
        [MenuItem("CatCooks/Блюда/Запечённые овощи/2. Отключить гарнир")]
        static void StopVegetables()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)return;
            foreach(var d in Object.FindObjectsByType<SupplyDelivery>(FindObjectsInactive.Include,FindObjectsSortMode.None))
            {W.Set(d,"_vegDinner",null);EditorSceneManager.MarkSceneDirty(d.gameObject.scene);}
        }
        static void Seed(B b,int slot,Vector3 center,float size,Quaternion q)
        {
            for(int side=-1;side<=1;side+=2)
                Oval(b,slot,center+q*Vector3.forward*(size*side*.293f),
                    size*new Vector3(1,.47f,.36f),q*Quaternion.Euler(side*12,side*3,0));
        }
        static void SeedPile(B b,int slot,int count,Vector3 center,float radius,float size)
        {
            for(int i=0;i<count;i++)
            {
                float t=Mathf.Sqrt((i+.5f)/count),angle=i*2.39996f;
                Seed(b,slot,center+new Vector3(Mathf.Cos(angle)*radius*t,size*(.6f+.85f*(1-t*t)),Mathf.Sin(angle)*radius*t),
                    size,Quaternion.Euler(i%22,i*71,i%14));
            }
        }

        static void InstallSand(CCDumpTruckCargo cargo,BoxCollider volume,CoffeePrep a)
        {
            var c=cargo.cookware;
            var bed=W.Add<CoffeeSandBed>(c.gameObject);
            Undo.RecordObject(bed,"Песок в кузове");
            bed.Truck=cargo.truck;
            var root=volume.transform;
            var t=root.Find("CoffeeSand");
            if(!t)
            {
                var obj=GameObject.CreatePrimitive(PrimitiveType.Cube);
                obj.name="CoffeeSand";
                Undo.RegisterCreatedObjectUndo(obj,"Поверхность песка");
                t=obj.transform;t.SetParent(root,false);
            }
            Undo.RecordObject(t,"Высота песка");
            t.gameObject.layer=0;
            bed.Surface=t;bed.Height=volume.size.y*.61f;
            bed.FullScale=new Vector3(volume.size.x*.99f,bed.Height,volume.size.z*.99f);
            bed.Base=volume.center-Vector3.up*volume.size.y*.5f;
            t.localPosition=bed.Base+Vector3.up*bed.Height*.5f;
            t.localRotation=Quaternion.identity;t.localScale=bed.FullScale;
            t.GetComponent<BoxCollider>().isTrigger=false;
            var sandMesh=new B(1);
            Vector3 Dune(int i,int j)
            {
                float u=i/24f,v=j/40f;
                float crest=Mathf.Sin(Mathf.PI*u)*Mathf.Sin(Mathf.PI*v);
                return new Vector3(u-.5f,.5f+crest*(Mathf.PerlinNoise(u*8,v*11)-.5f)*.038f,v-.5f);
            }
            Vector2 Tex(int i,int j)=>new Vector2(i/24f,j/40f);
            for(int i=0;i<24;i++)for(int j=0;j<40;j++)
                sandMesh.Quad(0,Dune(i,j),Dune(i,j+1),Dune(i+1,j+1),Dune(i+1,j),Tex(i,j),Tex(i,j+1),Tex(i+1,j+1),Tex(i+1,j));
            void Side(Vector3 left,Vector3 right)=>sandMesh.Quad(0,left,right,right-Vector3.up,left-Vector3.up,
                Vector2.zero,Vector2.right,Vector2.one,Vector2.up);
            Side(Dune(0,0),Dune(24,0));Side(Dune(24,0),Dune(24,40));
            Side(Dune(24,40),Dune(0,40));Side(Dune(0,40),Dune(0,0));
            t.GetComponent<MeshFilter>().sharedMesh=sandMesh.Save("CoffeeSandSurface");
            t.GetComponent<MeshRenderer>().sharedMaterial=a.Sand;
            var collider=t.GetComponent<BoxCollider>();collider.center=Vector3.zero;collider.size=Vector3.one;
            EditorUtility.SetDirty(bed);
            PrefabUtility.RecordPrefabInstancePropertyModifications(bed);
            EditorSceneManager.MarkSceneDirty(c.gameObject.scene);
        }
        static NetworkObject MakeCezve(CoffeePrep a)
        {
            var b=new B(5);
            // Outer shell, rolled lip and inner wall. No discs across the opening.
            float[] y={-.65f,-.58f,-.44f,-.12f,.18f,.39f,.53f,.61f,.65f,.65f,.57f,.41f,.19f,-.1f,-.43f,-.56f};
            float[] r={.58f,.67f,.70f,.66f,.55f,.42f,.395f,.427f,.45f,.406f,.365f,.378f,.50f,.605f,.64f,.60f};
            Vector3 P(int j,int i)
            {
                float angle=2*Mathf.PI*i/48;
                float nose=Mathf.Pow(Mathf.Max(0,Mathf.Cos(angle)),26)*Mathf.InverseLerp(.37f,.64f,y[j]);
                return new Vector3(Mathf.Cos(angle)*r[j]+nose*.22f,y[j]-.045f*nose,Mathf.Sin(angle)*r[j]);
            }
            Vector2 UV(int j,int i)=>new Vector2(i/12f,y[j]+.65f);
            for(int j=0;j<y.Length-1;j++)for(int i=0;i<48;i++)
                b.Quad(j<=1?1:j==7 || j==8?2:0,P(j,i),P(j+1,i),P(j+1,i+1),P(j,i+1),
                    UV(j,i),UV(j+1,i),UV(j+1,i+1),UV(j,i+1));
            b.Tube(1,Vector3.down*.65f,Vector3.down*.559f,.58f,.605f,0,48);
            foreach(float level in new[]{-.47f,-.29f,-.07f,.22f})
            {
                float radius=level<-.32f?.632f:level<-.15f?.62f:level<0?.59f:.477f;
                b.Tube(2,Vector3.up*level,Vector3.up*(level+.009f),radius,radius,radius-.019f,40);
            }
            Vector3 Grip(float t)=>new Vector3(-.49f-1.8f*t,.19f+.33f*t,0);
            for(int side=-1;side<=1;side+=2)
            {
                Vector3 At(float t)=>Grip(t)+Vector3.forward*side*.051f;
                b.Tube(3,At(-.025f),At(1),.046f,.046f,0,12);
                for(int i=1;i<27;i++)b.Tube(3,At(i*.022f),At(i*.022f+.007f),.055f,.054f,.044f,10);
                Oval(b,2,At(0),new(.102f,.114f,.081f),Quaternion.identity,12);
            }
            b.Tube(4,Grip(.57f),Grip(1.015f),.106f,.11f,0,16);
            for(int i=0;i<13;i++)b.Tube(1,Grip(.58f+i*.033f),Grip(.586f+i*.033f),.112f,.112f,.103f,16);
            b.Tube(2,Grip(1.01f),Grip(1.026f),.11f,.11f,0,16);
            var mesh=b.Save("CoffeeCopperPot");
            var copper=Grain("CezveCopper","D47949");
            copper.SetFloat("_Metallic",.62f);
            var brass=Tint("CezveWeld","E5AA65",.55f);
            brass.SetFloat("_Metallic",.48f);
            return Make("Set5Cezve",go=>{
                SetMesh(go,mesh,copper,Tint("CezveSoot","492F25"),brass,Tint("CezveSteel","615958"),Tint("CezveTape","24242B"));
                go.GetComponent<BoxCollider>().enabled=false;
                var rb=go.GetComponent<Rigidbody>();rb.mass=3;rb.angularDamping=5;
                var grip=Child(go,"RebarHandle");grip.layer=go.layer;
                grip.transform.localPosition=Grip(.5f);
                grip.transform.localRotation=Quaternion.FromToRotation(Vector3.right,Grip(1)-Grip(0));
                Part<BoxCollider>(grip).size=new Vector3(1.87f,.154f,.17f);
                var stamp=Child(go,"CapacityStamp");
                stamp.transform.localPosition=new Vector3(0,-.196f,-.681f);
                stamp.transform.localRotation=Quaternion.Euler(-7,0,0);
                var label=Part<TextMesh>(stamp);
                label.text="12 КОТОВ";label.anchor=TextAnchor.MiddleCenter;label.fontSize=44;
                label.characterSize=.019f;label.color=new Color(.32f,.15f,.065f);
                label.font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                if(label.font)Part<MeshRenderer>(stamp).sharedMaterial=label.font.material;
                var pickup=Part<PickupItem>(go);
                W.Set(pickup,"_preserveDisabledColliders",true);
                W.Set(pickup,"_carrySpeed",.85f);
                W.Set(pickup,"_holdPositionOffset",new Vector3(0,-.28f,.72f));
                var vessel=Part<Cookware>(go);vessel.Def=a.Pot;
                var spout=Child(go,"PourNose");
                spout.transform.localPosition=P(8,0);
                W.Set(vessel,"_nose",spout.transform);
                W.Set(vessel,"_hasUpright",true);
                W.Set(vessel,"_uprightRot",Quaternion.identity);
                Part<CookwareHeat>(go);Part<CookwareSpill>(go);Part<CoffeeBrew>(go);
                var cavity=Part<CookwareCavity>(go);
                W.Set(cavity,"_shape",(int)CookwareCavity.Shape.Cone);
                W.Set(cavity,"_bottomLocal",Vector3.down*.554f);
                W.Set(cavity,"_depth",1.16f);
                W.Set(cavity,"_bottomHalf",Vector2.one*.606f);
                W.Set(cavity,"_topHalf",Vector2.one*.368f);
                W.Set(cavity,"_curve",1.35f);W.Set(cavity,"_wall",.05f);
                W.Set(cavity,"_minWallRuntime",.05f);
                W.Set(cavity,"_receiveLow",.62f);
                W.Set(cavity,"_bands",4);W.Set(cavity,"_segments",16);
                cavity.EditorBuild();
                var fluid=go.GetComponentInChildren<CookwareLiquidVisual>(true);
                if(!fluid || !vessel.InsideVolume)throw new InvalidOperationException("Не собралась полость турки");
                var config=new SerializedObject(fluid);
                config.FindProperty("_cookware").objectReferenceValue=vessel;
                var products=config.FindProperty("_products");
                products.arraySize=2;
                for(int i=0;i<2;i++)
                {
                    var e=products.GetArrayElementAtIndex(i);
                    e.FindPropertyRelative("Product").objectReferenceValue=i==0?a.Water:a.Mix;
                    e.FindPropertyRelative("Role").intValue=(int)CookwareLiquidVisual.Role.Liquid;
                    e.FindPropertyRelative("Color").colorValue=Color.clear;
                }
                config.ApplyModifiedPropertiesWithoutUndo();
            });
        }
    }
}
