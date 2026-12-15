using System;
using System.Collections.Generic;
using System.Text;
using CatCooks.Food.Supply;
using FishNet.Component.Transforming;
using FishNet.Managing;
using FishNet.Managing.Object;
using FishNet.Object;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object=UnityEngine.Object;
using DS=CatCooks.Food.CatCooksDessertSetup;

namespace CatCooks.Food
{
    internal static partial class TonkotsuSetup
    {
        const string Root="Assets/CatCooks/Food/Resources/Ramen/";
        const string Menu="CatCooks/Блюда/Рамен/";
        const string Preset="Assets/CatCooks/Supply/Presets/Preset_Set4_Tonkotsu.asset";

        static T Asset<T>(string name) where T:ScriptableObject
        {
            var a=AssetDatabase.LoadAssetAtPath<T>(name);
            if(!a){a=ScriptableObject.CreateInstance<T>();AssetDatabase.CreateAsset(a,name);}
            EditorUtility.SetDirty(a);
            return a;
        }
        static FoodGroupDef Group(string key,string name,FoodState state)
        {
            var group=Asset<FoodGroupDef>(Root+key+".asset");
            group.Title=name;group.StartState=state;
            return group;
        }
        static Material Paint(string key,Shader shader)
        {
            string path=Root+key+".mat";
            var mat=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(!mat){mat=new Material(shader);AssetDatabase.CreateAsset(mat,path);}
            mat.shader=shader;EditorUtility.SetDirty(mat);
            return mat;
        }
        static Mesh GingerModel()
        {
            string path=Root+"Ginger.asset";
            var mesh=AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if(!mesh){mesh=new Mesh();AssetDatabase.CreateAsset(mesh,path);}
            mesh.Clear();
            var verts=new List<Vector3>();var uv=new List<Vector2>();var tris=new List<int>();
            void Finger(Vector3 a,Vector3 b,float width,float phase)
            {
                const int rows=30, cols=24;
                Vector3 axis=(b-a).normalized;
                Vector3 u=Vector3.Cross(axis,Vector3.up).normalized,v=Vector3.Cross(axis,u);
                int start=verts.Count;
                for(int j=0;j<=rows;j++)
                {
                    float t=j/(float)rows;
                    float r=width*Mathf.Pow(Mathf.Max(0,Mathf.Sin(t*Mathf.PI)),.38f)
                        *(1+.09f*Mathf.Sin(16*t+phase)-.065f*Mathf.Pow(Mathf.Abs(Mathf.Cos(15*t)),12));
                    Vector3 c=Vector3.Lerp(a,b,t)+u*(.012f*Mathf.Sin(t*5+phase));
                    for(int i=0;i<=cols;i++)
                    {
                        float x=i/(float)cols, theta=x*2*Mathf.PI;
                        verts.Add(c+r*(Mathf.Cos(theta)*u+Mathf.Sin(theta)*v*.85f)*(1+.045f*Mathf.Cos(theta*3+phase)));
                        uv.Add(new Vector2(x,t));
                        if(i==cols || j==rows)continue;
                        int k=start+j*(cols+1)+i;
                        tris.Add(k);tris.Add(k+1);tris.Add(k+cols+1);
                        tris.Add(k+1);tris.Add(k+cols+2);tris.Add(k+cols+1);
                    }
                }
            }
            Finger(new(-.17f,0,0),new(.16f,0,.01f),.061f,0);
            Finger(new(-.08f,0,0),new(-.13f,.024f,.115f),.045f,1);
            Finger(new(.04f,0,0),new(.12f,.018f,-.11f),.043f,2);
            Finger(new(.055f,0,0),new(.036f,.033f,.093f),.035f,4);
            mesh.SetVertices(verts);mesh.SetUVs(0,uv);mesh.SetTriangles(tris,0);
            mesh.RecalculateNormals();mesh.RecalculateBounds();EditorUtility.SetDirty(mesh);
            return mesh;
        }
        static Material GingerSkin()
        {
            var mat=Paint("GingerSkin",Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
            const int size=256;
            string path=Root+"GingerGrain.asset";
            var tex=AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if(!tex){tex=new Texture2D(size,size,TextureFormat.RGBA32,true);AssetDatabase.CreateAsset(tex,path);}
            var pixels=new Color32[size*size];
            for(int y=0;y<size;y++)for(int x=0;x<size;x++)
            {
                float t=y/(float)size,s=x/(float)size;
                float fleck=Mathf.PerlinNoise(s*96,t*35),grain=Mathf.PerlinNoise(s*9,t*22);
                float rings=Mathf.Pow(Mathf.Abs(Mathf.Cos(t*15+.18f*grain)),16);
                float tone=.55f+.49f*(grain-.5f)+.29f*(fleck-.5f)-.43f*rings;
                Color c=Color.Lerp(new Color(.48f,.25f,.095f),new Color(1,.83f,.48f),tone);
                pixels[y*size+x]=Color.Lerp(c,new Color(.99f,.87f,.52f),Mathf.SmoothStep(0,1,Mathf.InverseLerp(.93f,1,t)));
            }
            tex.SetPixels32(pixels);tex.Apply();EditorUtility.SetDirty(tex);
            mat.mainTexture=tex;mat.color=Color.white;mat.SetFloat("_Smoothness",.24f);
            return mat;
        }
        static T Part<T>(GameObject go) where T:Component => go.TryGetComponent<T>(out var c)?c:go.AddComponent<T>();
        static NetworkObject Stock(ProductDef root)
        {
            string path=Root+"Ginger.prefab";
            bool exists=AssetDatabase.LoadAssetAtPath<GameObject>(path)!=null;
            var go=exists?PrefabUtility.LoadPrefabContents(path):new GameObject("Ginger");
            try
            {
                int layer=LayerMask.NameToLayer("Food");if(layer>=0)go.layer=layer;
                var mesh=GingerModel();
                Part<MeshFilter>(go).sharedMesh=mesh;
                Part<MeshRenderer>(go).sharedMaterial=GingerSkin();
                var col=Part<MeshCollider>(go);col.convex=true;col.sharedMesh=mesh;
                var rb=Part<Rigidbody>(go);rb.mass=.22f;rb.angularDamping=1.6f;
                Part<NetworkObject>(go);Part<NetworkTransform>(go);
                var so=new SerializedObject(Part<FoodPiece>(go));
                Part<FoodStateVisual>(go);
                Part<ChashuPiece>(go);
                so.FindProperty("_product").objectReferenceValue=root;
                so.FindProperty("_count").intValue=1;
                so.FindProperty("_startState").intValue=(int)FoodState.Raw;
                so.ApplyModifiedPropertiesWithoutUndo();
                var saved=PrefabUtility.SaveAsPrefabAsset(go,path,out bool ok);
                if(!ok || !saved)throw new InvalidOperationException(path);
                return saved.GetComponent<NetworkObject>();
            }
            finally{if(exists)PrefabUtility.UnloadPrefabContents(go);else Object.DestroyImmediate(go);}
        }
        static void Link(SupplyPreset menu)
        {
            foreach(var d in Object.FindObjectsByType<SupplyDelivery>(FindObjectsInactive.Include,FindObjectsSortMode.None))
            {
                var so=new SerializedObject(d);
                so.FindProperty("_coffeeDinner").objectReferenceValue=null;
                so.FindProperty("_ramenDinner").objectReferenceValue=menu;
                so.ApplyModifiedProperties();EditorSceneManager.MarkSceneDirty(d.gameObject.scene);
            }
        }
        [MenuItem(Menu+"2. Вернуть прежний ужин")]
        static void Restore(){if(!EditorApplication.isPlayingOrWillChangePlaymode)Link(null);}
        [MenuItem(Menu+"1. Собрать рамен с доставкой")]
        static void Install()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)return;
            var deliveries=Object.FindObjectsByType<SupplyDelivery>(FindObjectsInactive.Include,FindObjectsSortMode.None);
            var cats=SherbetDeliverySetup.Catalogs(deliveries);
            var dbs=Object.FindObjectsByType<FoodDatabase>(FindObjectsInactive.Include,FindObjectsSortMode.None);
            if(deliveries.Length==0)throw new InvalidOperationException("[Тонкоцу] В загруженных сценах нет компонента SupplyDelivery.");
            if(cats.Count==0)throw new InvalidOperationException("[Тонкоцу] Нет SupplyCatalog в Resources или в настройках SupplyDelivery.");
            if(dbs.Length==0)throw new InvalidOperationException("[Тонкоцу] В загруженных сценах нет компонента FoodDatabase.");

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
                    else if(found.Length>1)throw new InvalidOperationException("[Тонкоцу] Найдено несколько реестров FishNet. Открой дополнительно сцену с нужным NetworkManager.");
                }
                if(defaults==null)throw new InvalidOperationException("[Тонкоцу] Не найден реестр FishNet. Проверь Assets/DefaultPrefabObjects.asset и Spawnable Prefabs.");
                registries.Add(defaults);
            }
            bool pot=false;
            foreach(var soup in Object.FindObjectsByType<CookwareSoupFloat>(FindObjectsInactive.Include,FindObjectsSortMode.None))
                if(soup.TryGetComponent<CookwareHeat>(out _) && soup.TryGetComponent<Cookware>(out _))pot=true;
            if(!pot)throw new InvalidOperationException("В сцене нет кастрюли с CookwareSoupFloat и CookwareHeat");
            var shader=Shader.Find("CatCooks/Food/Tonkotsu");
            if(!shader || ShaderUtil.ShaderHasError(shader))throw new InvalidOperationException("Проверь TonkotsuSurface.shader");
            ProductDef Need(string t)=>DS.Find(t) ?? throw new InvalidOperationException("Нет продукта "+t);
            DS.EnsureDir(Root.TrimEnd('/'));DS.EnsureDir("Assets/CatCooks/Supply/Presets");
            var a=Asset<Tonkotsu>(Root+"Tonkotsu.asset");
            a.Pork=Need("Свинина");a.Water=Need("Вода");a.Bones=Need("Кости для бульона");
            a.Onion=Need("Лук репчатый");a.Garlic=Need("Чеснок");a.Clove=Need("Зубчик чеснока");
            var log=new StringBuilder("[Тонкоцу]\n");
            string dir=DS.ProductsDir();ushort id=checked((ushort)(DS.MaxId()+1));
            a.Ginger=DS.Ensure("Имбирь",Group("RootGroup","Имбирь",FoodState.Raw),new Color(.83f,.57f,.24f),.28f,false,dir,ref id,log);
            a.Broth=DS.Ensure("Бульон тонкоцу",Group("StockGroup","Тонкоцу",FoodState.Poured),new Color(.98f,.865f,.635f),.18f,true,dir,ref id,log);
            a.Surface=Paint("TonkotsuSurface",shader);
            var ginger=Stock(a.Ginger);
            var meal=Asset<SupplyPreset>(Preset);
            var spawn=new List<NetworkObject>{ginger};
            var pork=BuildPork(a,meal,spawn,log);
            var noodles=BuildPasta(spawn,log);
            var serving=BuildServing(a,pork,noodles,spawn,log);
            meal.Title="Рамен · тонкоцу, чашу, таре, лапша и адзитама";meal.Course=SupplyCourse.Hot;meal.InMenu=false;
            meal.BaseServings=meal.Portions=12;meal.LimitedStock=true;meal.ReservePercent=0;meal.WholeBatches=true;
            meal.Lines=new List<SupplyPreset.Line>();
            void Line(ProductDef d,int n,string note,SupplyUnit unit=SupplyUnit.Pieces)=>
                meal.Lines.Add(new SupplyPreset.Line{Product=d,Amount=n,Unit=unit,Note=note});
            Line(a.Pork,1,"Одна свиная туша. Кость выпадает при разделке.");
            Line(a.Onion,2,"Целые луковицы");Line(a.Garlic,3,"Головка в бульон и по 4 зубчика для чашу и таре");
            Line(a.Ginger,5,"2 в бульон, 2 нарезать, 1 очистить для таре");
            Line(pork.Green,2,"Крупно для соуса, кольцами для подачи");
            Line(pork.Soy,3,"Чашу, таре и маринад для яиц");
            var kitchenEgg=Need("Яйцо");
            Line(kitchenEgg,12,"По яйцу на миску");
            Line(pork.Sugar,5,"3 на чашу и 2 на таре",SupplyUnit.Trowels);
            Line(noodles.Salt,2,"По мастерку в тесто и таре",SupplyUnit.Trowels);
            Line(noodles.Flour,6,"Тесто лапши",SupplyUnit.Shovels);
            Line(noodles.Soda,1,"Строго один мастерок",SupplyUnit.Trowels);
            Line(a.Water,6,"Вода из крана",SupplyUnit.Buckets);
            var asian=BuildAsianStock(meal,a,pork,noodles,spawn,log);
            foreach(var cat in cats)
            {
                cat.Entries.RemoveAll(e=>e!=null && e.Product==a.Ginger && !e.Source);
                cat.Entries.Add(new SupplyCatalog.Entry{Product=a.Ginger,Prefab=ginger,Size=SupplyDelivery.MeasurePrefab(ginger.gameObject),
                    OverrideCategory=true,Category=SupplyCategory.Vegetables,PortionsPerItem=1});
                EditorUtility.SetDirty(cat);
                void Register(ProductDef d,NetworkObject prefab,bool source)
                {
                    cat.Entries.RemoveAll(e=>e!=null && e.Product==d);
                    cat.Entries.Add(new SupplyCatalog.Entry{Product=d,Prefab=prefab,Source=source,Size=SupplyDelivery.MeasurePrefab(prefab.gameObject),
                        OverrideCategory=true,Category=source?SupplyCategory.Grocery:SupplyCategory.Vegetables,PortionsPerItem=source?6*FoodUnits.Trowel:1});
                }
                Register(pork.Green,spawn.Find(x=>x.name=="Scallions"),false);Register(pork.Soy,spawn.Find(x=>x.name=="SoyBottle"),true);
                cat.Entries.RemoveAll(e=>e!=null && e.Product==serving.Egg);
                var eggStock=cat.Entries.Find(e=>e!=null && e.Product==kitchenEgg && e.Source && SupplyPlanner.IsCountSource(e.Prefab));
                int eggCapacity=eggStock==null?1:Mathf.Max(1,SupplyPlanner.CapacityOf(eggStock.Prefab));
                PastaSources(cat,noodles,spawn);
                asian.Register(cat);
                foreach(int bowls in new[]{1,12,13,20,24,25,30,40})
                {
                    var plan=SupplyPlanner.Plan(new List<(SupplyPreset preset,int portions)>{(meal,bowls)},cat);
                    int batches=(bowls+11)/12;
                    asian.Check(plan,batches);
                    log.AppendLine($"На {bowls} котов · {batches} партий · {24*batches} моти · {12*batches} стаканов");
                    if(plan.Lines.Count!=17)throw new InvalidOperationException(plan.Report());
                    foreach(var line in plan.Lines)
                    {
                        if(asian.Required.ContainsKey(line.Product))continue;
                        int expected=(line.Product==pork.Soy?3:line.Product==a.Ginger?5:line.Product==a.Garlic?3:line.Product==a.Pork?1:2)*batches;
                        if(line.Product==kitchenEgg)expected=Mathf.CeilToInt(12f*batches/eggCapacity);
                        if((line.Product==pork.Sugar || line.Product==noodles.Salt || line.Product==noodles.Flour || line.Product==noodles.Soda) && line.Items>0 && line.Problem==null)continue;
                        if(line.Problem!=null || line.Items!=expected)throw new InvalidOperationException(plan.Report());
                    }
                    log.AppendLine(plan.Report());
                }
            }
            foreach(var list in registries)
            {
                foreach(var prefab in spawn)list.AddObject(prefab,checkForDuplicates:true,initializeAdded:false);
                EditorUtility.SetDirty(list);
                log.AppendLine("Рамен · FishNet · "+AssetDatabase.GetAssetPath(list));
            }
            foreach(var db in dbs)
            {
                Undo.RecordObject(db,"Тонкоцу");db.CollectFromProject();
                EditorSceneManager.MarkSceneDirty(db.gameObject.scene);
            }
            Link(meal);AssetDatabase.SaveAssets();
            EditorApplication.ExecuteMenuItem("Tools/Fish-Networking/Utility/Refresh Default Prefabs");
            CookRecipeBook.Reload();
            Debug.Log(log.AppendLine("Ужин на три блюда · рамен, моти с анко и бабл-ти. Лёд делай из воды. Сохрани сцену.").ToString());
        }
    }
}
