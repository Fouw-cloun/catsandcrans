using System;
using System.Collections.Generic;
using System.Text;
using CatCooks.Food.Supply;
using CatCooks.Food.Tools;
using FishNet.Object;
using UnityEditor;
using UnityEngine;
using DS=CatCooks.Food.CatCooksDessertSetup;


namespace CatCooks.Food
{
    internal static partial class TonkotsuSetup
    {
        // Sides supply the two extra courses exactly once.
        sealed class AsianStock
        {
            public SupplyPreset Mochi,Tea;
            public readonly Dictionary<ProductDef,NetworkObject> Sources=new();
            public readonly Dictionary<ProductDef,int> Required=new();

            public void Register(SupplyCatalog catalog)
            {
                catalog.Entries.RemoveAll(e=>e!=null && e.Source && e.Prefab && e.Prefab.name=="Set4CrushedIce");
                foreach(var pair in Sources)
                {
                    var d=pair.Key;
                    var prefab=pair.Value;
                    catalog.Entries.RemoveAll(e=>e!=null && e.Product==d && e.Source && (!e.Prefab || e.Prefab==prefab));
                    if(catalog.Entries.Exists(e=>e!=null && e.Product==d && e.Source && e.Prefab))continue;
                    catalog.Entries.Add(new SupplyCatalog.Entry{Product=d,Prefab=prefab,Source=true,
                        Size=SupplyDelivery.MeasurePrefab(prefab.gameObject),PortionsPerItem=SupplyPlanner.CapacityOf(prefab),
                        OverrideCategory=true,Category=SupplyCategory.Grocery});
                }
                EditorUtility.SetDirty(catalog);
            }

            public void Check(SupplyPlan plan,int batches)
            {
                foreach(var pair in Required)
                {
                    int need=pair.Value*batches;
                    var row=plan.Lines.Find(l=>l.Product==pair.Key && !l.Pieces);
                    if(row==null || row.NeedRounded!=need || row.Items<1 || row.Problem!=null)
                        throw new InvalidOperationException($"Набор 4 · {pair.Key.Title} · требуется {need}\n"+plan.Report());
                    int stock=0;
                    foreach(var item in plan.Items)
                        if(item.Product==pair.Key)stock+=item.Bucket?item.Portions:Mathf.Max(0,item.Stock);
                    if(stock<need)throw new InvalidOperationException($"Недостаточно {pair.Key.Title} · {stock}/{need}");
                }
            }
        }

        static AsianStock BuildAsianStock(SupplyPreset hot,Tonkotsu soup,Chashu pork,PastaProfile pasta,
            List<NetworkObject> spawn,StringBuilder log)
        {
            var stock=new AsianStock();
            string dir=DS.ProductsDir();
            ushort next=checked((ushort)(DS.MaxId()+1));
            var dry=Group("AsianDry","Бакалея · моти и бабл-ти",FoodState.Scooped);
            ProductDef Dry(string title,string hex)
            {
                ColorUtility.TryParseHtmlString("#"+hex,out var color);
                return DS.Ensure(title,dry,color,.1f,false,dir,ref next,log);
            }
            var beans=Dry("Фасоль адзуки","8C3241");
            var rice=Dry("Клейкий рис","FFF4D7");
            var starch=Dry("Крахмал тапиоки","F6F7FD");
            var brown=DS.Find("Коричневый сахар");
            var tea=Dry("Чёрный чай","46241D");
            var ice=DS.Find("Дроблёный лёд");
            var milk=DS.Find("Молоко");
            if(!milk || !ice || !brown)throw new InvalidOperationException("Набор 4 · нужны Молоко, Дроблёный лёд и Коричневый сахар");
            SupplyPreset Course(string key,string title,SupplyCourse course)
            {
                var p=Asset<SupplyPreset>("Assets/CatCooks/Supply/Presets/Preset_Set4_"+key+".asset");
                p.Course=course;p.Title=title;p.IsDessert=course==SupplyCourse.Dessert;p.InMenu=false;
                p.BaseServings=p.Portions=12;p.ReservePercent=0;p.LimitedStock=true;p.WholeBatches=true;
                p.ExactBulkStock=true;
                p.Lines=new List<SupplyPreset.Line>();
                p.Sides=new List<SupplyPreset>();
                return p;
            }
            void Add(SupplyPreset p,ProductDef d,int count,SupplyUnit unit,string note)
            {
                p.Lines.Add(new SupplyPreset.Line{Product=d,Amount=count,Unit=unit,Note=note});
            }
            var m=stock.Mochi=Course("Mochi","Моти с анко",SupplyCourse.Dessert);
            var t=stock.Tea=Course("BubbleTea","Бабл-ти с тапиокой",SupplyCourse.Drink);
            Add(m,beans,3,SupplyUnit.Shovels,"Анко на 24 моти");
            Add(m,pork.Sugar,3,SupplyUnit.Trowels,"Сладкая начинка");
            Add(m,pasta.Salt,1,SupplyUnit.Trowels,"Анко");
            Add(m,rice,6,SupplyUnit.Shovels,"Рисовое тесто");
            Add(m,starch,3,SupplyUnit.Trowels,"Обсыпка");
            Add(m,soup.Water,4,SupplyUnit.Buckets,"По два ведра для фасоли и риса из крана");
            Add(t,starch,4,SupplyUnit.Shovels,"Тесто для жемчужин");
            Add(t,brown,6,SupplyUnit.Trowels,"Жемчужины и сироп");
            Add(t,tea,2,SupplyUnit.Trowels,"На 12 стаканов");
            Add(t,milk,2,SupplyUnit.Buckets,"Молоко для чая");
            Add(t,soup.Water,5,SupplyUnit.Buckets,"Из крана, включая 12 порций для заморозки и дробления кувалдой");
            hot.Sides??=new List<SupplyPreset>();
            hot.Sides.RemoveAll(x=>x==m || x==t);
            hot.Sides.Add(m);hot.Sides.Add(t);
            EditorUtility.SetDirty(hot);
            stock.Required[beans]=12;stock.Required[rice]=24;stock.Required[starch]=22;
            stock.Required[brown]=12;stock.Required[tea]=4;stock.Required[milk]=40;
            stock.Required[pork.Sugar]=16;stock.Required[pasta.Salt]=6;

            void Pack(ProductDef d,string key,string hex,int capacity)
            {
                var prefab=Make("Set4"+key,go=>{
                    AsianPackage(go,key,hex,capacity);
                    Part<PickupItem>(go);
                    var so=new SerializedObject(Part<BulkSack>(go));
                    so.FindProperty("_product").objectReferenceValue=d;
                    so.FindProperty("_state").intValue=(int)FoodState.Scooped;
                    so.FindProperty("_supply").intValue=capacity;
                    so.FindProperty("_showHeap").boolValue=false;
                    so.FindProperty("_showPortionHint").boolValue=true;
                    so.FindProperty("_infinite").boolValue=false;
                    so.ApplyModifiedPropertiesWithoutUndo();
                });
                stock.Sources.Add(d,prefab);spawn.Add(prefab);
            }
            Pack(beans,"Adzuki","942941",12);
            Pack(rice,"Rice","EDBB53",24);
            Pack(starch,"Tapioca","6C6ED0",22);
            var sugarBag=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/CatCooks/Supply/Products/Korichnevyy_sakhar_BulkSack.prefab");
            if(sugarBag && sugarBag.TryGetComponent<NetworkObject>(out var sugarNet) && sugarBag.GetComponent<BulkSack>())
            {
                stock.Sources.Add(brown,sugarNet);
                spawn.Add(sugarNet);
            }
            else Pack(brown,"BrownSugar","AE5227",12);
            Pack(tea,"BlackTea","236254",4);
            var prep=Asset<AsianPrep>(Root+"AsianPrep.asset");
            prep.Beans=beans;prep.Starch=starch;prep.Brown=brown;prep.Sugar=pork.Sugar;
            prep.Salt=pasta.Salt;prep.Water=soup.Water;prep.Ice=ice;
            prep.Anko=DS.Ensure("Паста анко",Group("AnkoGroup","Анко",FoodState.Puree),new Color(.44f,.08f,.16f),.1f,true,dir,ref next,log);
            prep.Syrup=DS.Ensure("Сироп из коричневого сахара",Group("AsianLiquid","Сироп тапиоки",FoodState.Poured),new Color(.45f,.16f,.035f),.1f,true,dir,ref next,log);
            prep.Dough=DS.Ensure("Тесто тапиоки",Group("AsianDough","Тапиока",FoodState.Kneaded),new Color(.77f,.43f,.19f),.1f,true,dir,ref next,log);
            prep.Rice=rice;
            ProductDef StageProduct(string key,string title,FoodState state,Color color)=>
                DS.Ensure(title,Group("Set4"+key,title,state),color,.1f,true,dir,ref next,log);
            prep.Steamed=StageProduct("BoiledRice","Клейкий рис варёный",FoodState.Boiled,rice.BaseColor);
            prep.Mochi=StageProduct("Mochi","Тесто моти",FoodState.Kneaded,new Color(1,.94f,.87f));
            prep.Pearls=StageProduct("Pearls","Жемчужины тапиоки сырые",FoodState.Raw,new Color(.51f,.23f,.09f));
            prep.Leaves=tea;prep.Milk=milk;
            Color amber=new Color(.57f,.23f,.05f),latte=new Color(.84f,.61f,.39f);
            prep.Brewed=StageProduct("TeaBrew","Заваренный чёрный чай",FoodState.Poured,amber);
            prep.Strong=StageProduct("TeaStrong","Перезаваренный чёрный чай",FoodState.Poured,amber*.7f);
            prep.Cooked=StageProduct("SoftPearls","Жемчужины тапиоки варёные",FoodState.Boiled,new Color(.19f,.08f,.04f));
            prep.Skins=StageProduct("MochiSkins","Тесто моти в крахмале",FoodState.Kneaded,Color.white);
            prep.Sweets=StageProduct("MochiPair","Моти с анко",FoodState.Kneaded,Color.white);
            prep.Bubble=StageProduct("BubbleDrink","Бабл-ти с тапиокой",FoodState.Poured,latte);
            prep.StrongBubble=StageProduct("BubbleBitter","Бабл-ти с горчинкой",FoodState.Poured,latte);
            prep.TeaColor=Tint("BrewTea","894115",.75f);
            prep.MilkColor=Tint("MilkTea","DCA673",.72f);
            prep.BlackPearl=Tint("CookedPearl","331020",.87f);
            prep.Powder=Grain("MochiDust","FFEFED");
            prep.IceTint=Tint("TeaIce","CDEBF1",.87f);
            AsianFinishArt(prep,spawn);
            return stock;
        }
    }
}
