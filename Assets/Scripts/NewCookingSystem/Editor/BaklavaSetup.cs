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
    internal static class BaklavaSetup
    {
        const string Root="Assets/CatCooks/Food/Baklava/";
        const string Pending="CatCooks.Baklava243.Install";
        const string Recipes="Assets/CatCooks/Food/Recipes/Resources/CookRecipes";
        const string Presets="Assets/CatCooks/Supply/Presets";
        [MenuItem("CatCooks/Блюда/Пахлава/1. Орехи, доставка и фило")]
        static void Install()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogWarning("Выйди из Play Mode"); return; }
            try
            {
                if(Object.FindObjectsByType<SupplyDelivery>(FindObjectsInactive.Include,FindObjectsSortMode.None).Length==0)
                    throw new InvalidOperationException("Сначала открой игровую сцену с доставкой плова");
                if(BaklavaHooks.Apply())
                {
                    SessionState.SetBool(Pending,true);
                    AssetDatabase.Refresh();
                    return;
                }
                Build();
            }
            catch(Exception ex){Debug.LogException(ex);}
        }
        [InitializeOnLoadMethod]
        static void Resume()
        {
            if(!SessionState.GetBool(Pending,false))return;
            SessionState.SetBool(Pending,false);
            EditorApplication.delayCall+=Install;
        }
        static T Asset<T>(string path) where T:ScriptableObject
        {
            T obj=AssetDatabase.LoadAssetAtPath<T>(path);
            if(!obj){ obj=ScriptableObject.CreateInstance<T>(); AssetDatabase.CreateAsset(obj,path); }
            EditorUtility.SetDirty(obj);
            return obj;
        }
        static FoodGroupDef Group(string id,string title,FoodState state)
        {
            var g=Asset<FoodGroupDef>(Root+id+".asset"); g.Title=title; g.StartState=state; return g;
        }
        static ProductDef Need(string title) => DS.Find(title) ?? SherbetDeliverySetup.FindStock(title.ToLowerInvariant().Replace('ё','е'))
            ?? throw new InvalidOperationException("Не найден продукт "+title);
        static Mesh Model(string key)
        {
            foreach(var a in AssetDatabase.LoadAllAssetsAtPath(Root+key+".obj")) if(a is Mesh m)return m;
            throw new InvalidOperationException("Модель не импортирована "+key);
        }
        static Material Paint(string key,Color color)
        {
            string path=Root+key+".mat";
            Material mat=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(!mat)
            {
                mat=new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
                AssetDatabase.CreateAsset(mat,path);
            }
            mat.color=color; mat.SetFloat("_Smoothness",.24f); EditorUtility.SetDirty(mat);
            return mat;
        }
        static T Part<T>(GameObject go) where T:Component
        {
            if (go.TryGetComponent<T>(out var part) && part != null) return part;
            part = go.AddComponent<T>();
            if (part == null)
                throw new InvalidOperationException($"[Пахлава] {go.name}: не удалось добавить {typeof(T).Name}");
            return part;
        }
        static NetworkObject Stock(string key,ProductDef product,ProductDef kernel)
        {
            string path=Root+key+".prefab";
            bool exists=AssetDatabase.LoadAssetAtPath<GameObject>(path)!=null;
            var go=exists?PrefabUtility.LoadPrefabContents(path):new GameObject(key);
            try
            {
                int layer=LayerMask.NameToLayer("Food"); if(layer>=0)go.layer=layer;
                var mesh=Model(key); var paint=Paint(key,product.BaseColor);
                Part<MeshFilter>(go).sharedMesh=mesh;
                Part<MeshRenderer>(go).sharedMaterial=paint;
                Part<SphereCollider>(go).radius=mesh.bounds.extents.x;
                var rb=Part<Rigidbody>(go); rb.mass=.14f; rb.angularDamping=1.6f;
                Part<NetworkObject>(go); Part<NetworkTransform>(go);
                var nut=Part<BaklavaNut>(go);
                nut.Shell=kernel!=null?product:null;
                nut.Kernel=kernel??product;
                nut.ShellMesh=mesh; nut.ShellPaint=paint;
                nut.KernelMesh=kernel!=null?Model("Kernel"):mesh;
                nut.KernelPaint=kernel!=null?Paint("Kernel",kernel.BaseColor):paint;
                nut.Husk=kernel!=null?Model("Husk"):null;
                var so=new SerializedObject(nut);
                so.FindProperty("_product").objectReferenceValue=product;
                so.FindProperty("_count").intValue=1;
                so.FindProperty("_startState").intValue=(int)FoodState.Raw;
                so.ApplyModifiedPropertiesWithoutUndo();
                var saved = PrefabUtility.SaveAsPrefabAsset(go,path,out bool ok);
                if (!ok || saved == null) throw new InvalidOperationException("Не удалось сохранить "+path);
                if (!saved.TryGetComponent<MeshFilter>(out var filter) || filter.sharedMesh == null ||
                    !saved.TryGetComponent<MeshRenderer>(out var renderer) || renderer.sharedMaterial == null ||
                    !saved.TryGetComponent<SphereCollider>(out _) || !saved.TryGetComponent<Rigidbody>(out _) ||
                    !saved.TryGetComponent<NetworkTransform>(out _) || !saved.TryGetComponent<BaklavaNut>(out _) ||
                    !saved.TryGetComponent<NetworkObject>(out var network))
                    throw new InvalidOperationException("Неполный префаб ореха "+path);
                return network;
            }
            finally{ if(exists)PrefabUtility.UnloadPrefabContents(go);else Object.DestroyImmediate(go); }
        }
        static void Build()
        {
            bool haveBall=false;
            foreach(var dump in Object.FindObjectsByType<DoughSheetDump>(FindObjectsInactive.Include,FindObjectsSortMode.None))
                if(dump.EditorBallPrefab != null)haveBall=true;
            foreach(var sheet in Object.FindObjectsByType<DoughSheet>(FindObjectsInactive.Include,FindObjectsSortMode.None))
                if(sheet.PiecePrefab != null)haveBall=true;
            if(!haveBall) Debug.LogWarning("[Пахлава] Проверь префаб DoughSheetDump для выгрузки комов (меню Пельмени → 2).");
            var log=new StringBuilder("[Пахлава 243.3]\n");
            var deliveries=Object.FindObjectsByType<SupplyDelivery>(FindObjectsInactive.Include,FindObjectsSortMode.None);
            var cats=SherbetDeliverySetup.Catalogs(deliveries);
            if(deliveries.Length==0 || cats.Count==0) throw new InvalidOperationException("Открой игровую сцену с доставкой");
            var sherbet=AssetDatabase.LoadAssetAtPath<SupplyPreset>(Presets+"/Preset_Day_PomegranateSherbet.asset");
            var meals=new List<SupplyPreset>();
            foreach(string guid in AssetDatabase.FindAssets("t:SupplyPreset"))
            {
                var a=AssetDatabase.LoadAssetAtPath<SupplyPreset>(AssetDatabase.GUIDToAssetPath(guid));
                if(a && sherbet && a.Course==SupplyCourse.Hot && a.Sides!=null && a.Sides.Contains(sherbet)
                    && ((a.Title??"").Trim().StartsWith("Плов",StringComparison.OrdinalIgnoreCase) || a.name.ToLowerInvariant().Contains("plov"))) meals.Add(a);
            }
            if(meals.Count==0)throw new InvalidOperationException("Нет набора плов + гранатовый шербет");
            var flour=Need("Мука пшеничная"); var egg=Need("Яйцо"); var salt=Need("Соль"); var water=Need("Вода");
            var milk=Need("Молоко"); var sugar=Need("Сахар"); var honey=Need("Мёд");
            var stick=SherbetCinnamonStock.Find(cats)?.Stick ?? Need("Палочка корицы");
            string dir=DS.ProductsDir(); ushort id=checked((ushort)(DS.MaxId()+1));
            var group=Group("Nuts","Орехи",FoodState.Raw);
            var walnut=DS.Ensure("Грецкий орех в скорлупе",group,new Color(.57f,.325f,.155f),.30f,false,dir,ref id,log);
            var kernel=DS.Ensure("Ядро грецкого ореха",group,new Color(.93f,.695f,.397f),.21f,false,dir,ref id,log);
            var pist=DS.Ensure("Ядро фисташки",group,new Color(.60f,.76f,.19f),.18f,false,dir,ref id,log);
            var filo=DS.Ensure("Тесто фило",Group("FiloGroup","Фило",FoodState.Kneaded),new Color(.995f,.904f,.68f),.32f,true,dir,ref id,log);
            var w=Stock("Walnut",walnut,kernel); var p=Stock("Pistachio",pist,null);
            DS.EnsureDir(Recipes);
            var recipe=Asset<CookRecipeDef>(Recipes+"/Recipe_BaklavaFilo.asset");
            recipe.Title=filo.Title;recipe.Driver=CookDriver.Book;recipe.Base=water;recipe.BaseAmount=6;recipe.BaseUnit=CookUnit.Portion;
            recipe.Tolerance=.25f; recipe.BaseFillsContainer=false;recipe.PerContainer=false;
            recipe.OrderMatters=false;recipe.OnlyThese=true;recipe.FailsToSlop=false;recipe.MeasureVersion=FoodUnits.Version;
            recipe.Ingredients=new List<CookRecipeDef.Ingredient>{
                new(){Product=flour,Amount=8,Unit=CookUnit.Trowel,OwnTolerance=.25f},
                new(){Product=egg,Amount=3,Unit=CookUnit.Piece,OwnTolerance=.34f},
                new(){Product=salt,Amount=1,Unit=CookUnit.Trowel,OwnTolerance=.5f,MinPortions=1}};
            recipe.Steps=new List<CookRecipeDef.Step>{new(){Kind=CookStepKind.Mix,Seconds=10f,VolumeK=24f/27f}};
            recipe.Result=filo;
            var dessert=Asset<SupplyPreset>(Presets+"/Preset_Day_Baklava.asset");
            dessert.Title="Пахлава";dessert.Course=SupplyCourse.Dessert;dessert.InMenu=true;
            dessert.BaseServings=12;dessert.Portions=12;dessert.ReservePercent=0;dessert.LimitedStock=true;
            dessert.Lines=new List<SupplyPreset.Line>();
            void Line(ProductDef d,float n,SupplyUnit u)=>dessert.Lines.Add(new SupplyPreset.Line{Product=d,Amount=n,Unit=u});
            Line(walnut,12,SupplyUnit.Pieces);Line(pist,12,SupplyUnit.Pieces);Line(flour,8,SupplyUnit.Trowels);
            Line(egg,3,SupplyUnit.Pieces);Line(salt,1,SupplyUnit.Trowels);Line(sugar,4,SupplyUnit.Trowels);
            Line(stick,1,SupplyUnit.Pieces);Line(honey,4,SupplyUnit.Portions);Line(milk,2,SupplyUnit.Buckets);
            foreach(var cat in cats)
            {
                void Register(ProductDef product,NetworkObject prefab)
                {
                    cat.Entries.RemoveAll(x=>x!=null && x.Product==product && !x.Source);
                    cat.Entries.Add(new SupplyCatalog.Entry{Product=product,Prefab=prefab,Size=SupplyDelivery.MeasurePrefab(prefab.gameObject),
                        OverrideCategory=true,Category=SupplyCategory.Fruits});
                }
                Register(walnut,w);Register(pist,p);EditorUtility.SetDirty(cat);
                var plan=SupplyPlanner.Plan(new List<(SupplyPreset preset,int portions)>{(dessert,12)},cat);
                foreach(var line in plan.Lines)
                {
                    log.AppendLine(line.Product.Title+" · "+line.Via);
                    if(line.Problem!=null || line.Items<=0)throw new InvalidOperationException(line.Product.Title+" "+line.Problem);
                }
            }
            foreach(var meal in meals)
            {
                Undo.RecordObject(meal,"Пахлава к плову");
                meal.Sides.RemoveAll(x=>x==dessert);meal.Sides.Add(dessert);
                EditorUtility.SetDirty(meal);log.AppendLine(meal.Title+" + шербет + пахлава");
            }
            foreach(var db in Object.FindObjectsByType<FoodDatabase>(FindObjectsInactive.Include,FindObjectsSortMode.None))
            {
                Undo.RecordObject(db,"Продукты пахлавы");db.CollectFromProject();EditorSceneManager.MarkSceneDirty(db.gameObject.scene);
            }
            foreach(var m in Object.FindObjectsByType<NetworkManager>(FindObjectsInactive.Include,FindObjectsSortMode.None))
                if(m.SpawnablePrefabs is SinglePrefabObjects list)
                {
                    list.AddObject(w,checkForDuplicates:true,initializeAdded:false);
                    list.AddObject(p,checkForDuplicates:true,initializeAdded:false);
                    EditorUtility.SetDirty(list);
                }
            AssetDatabase.SaveAssets();
            EditorApplication.ExecuteMenuItem("Tools/Fish-Networking/Utility/Refresh Default Prefabs");
            CookRecipeBook.Reload();
            Debug.Log(log.AppendLine("Готово. Сохрани сцену.").ToString());
        }
    }
}
