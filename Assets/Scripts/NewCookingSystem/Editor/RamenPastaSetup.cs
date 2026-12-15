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
        static Material Tint(string key,string hex,float gloss=.3f)
        {
            var m=Paint("Pasta"+key,Shader.Find("Universal Render Pipeline/Lit")??Shader.Find("Standard"));
            ColorUtility.TryParseHtmlString("#"+hex,out var c);
            m.color=c;m.SetFloat("_Smoothness",gloss);EditorUtility.SetDirty(m);
            return m;
        }
        static Mesh SheetStep(int step)
        {
            var b=new B(1);
            const int N=48;
            float t=step/5f;
            float height=Mathf.Lerp(.51f,.065f,Mathf.Min(1,t));
            Vector3 P(int j,int layer)
            {
                float angle=j*2*Mathf.PI/N;
                float sn=Mathf.Sin(angle),cs=Mathf.Cos(angle);
                float r=step==6?1:1+.052f*Mathf.Sin(7*angle)+.024f*Mathf.Sin(13*angle);
                float power=Mathf.Lerp(1,.18f,t);
                float Shape(float q)=>Mathf.Abs(q)<.00001f?0:Mathf.Sign(q)*Mathf.Pow(Mathf.Abs(q),power);
                float rad=layer==0?.79f:layer==1?1:Mathf.Lerp(.62f,.98f,t);
                float x=step==6?1.18f:Mathf.Lerp(.29f,1.35f,t);
                float z=step==6?.69f:Mathf.Lerp(.28f,.8f,t);
                return new Vector3(x*Shape(cs)*r*rad,height*(layer==0?0:layer==1?.42f:1),z*Shape(sn)*r*rad);
            }
            void Quad(Vector3 a,Vector3 c,Vector3 d,Vector3 e)=>b.Quad(0,a,c,d,e,Vector2.zero,Vector2.right,Vector2.one,Vector2.up);
            for(int j=0;j<N;j++)
            {
                for(int l=0;l<2;l++)Quad(P(j,l),P(j,l+1),P(j+1,l+1),P(j+1,l));
                Quad(Vector3.zero,P(j,0),P(j+1,0),Vector3.zero);
                var top=Vector3.up*height;
                Quad(top,P(j+1,2),P(j,2),top);
            }
            return b.Save("PastaSheet"+step);
        }
        static Mesh NestMesh(string name,float scale,float sag)
        {
            var b=new B(1);
            for(int i=0;i<8;i++)
            {
                Vector3 P(float t)
                {
                    float angle=14*t+i*2.4f;
                    float r=(.112f+.011f*Mathf.Sin(3*angle+i)+.022f*Mathf.Sin(i*2.8f+t*5))*scale;
                    return new Vector3(Mathf.Cos(angle)*r,(i-3.5f)*.014f+(.008f+sag)*Mathf.Sin(angle*2+i),Mathf.Sin(angle)*r*.9f);
                }
                for(int j=0;j<52;j++)b.Tube(0,P(j/52f),P((j+1)/52f),.0105f*scale,.0105f*scale,0,6);
            }
            return b.Save(name);
        }
        static PastaProfile BuildPasta(List<NetworkObject> spawn,StringBuilder log)
        {
            var a=Asset<PastaProfile>(Root+"Noodles.asset");

            string dir=DS.ProductsDir();ushort id=checked((ushort)(DS.MaxId()+1));
            var dry=Group("NoodleDry","Сыпучее для лапши",FoodState.Scooped);
            var food=Group("NoodleFood","Лапша",FoodState.Raw);
            var liquid=Group("ChashuLiquid","Соусы рамена",FoodState.Poured);
            a.Flour=DS.Find("Мука пшеничная")??DS.Find("Мука");a.Salt=DS.Find("Соль");
            if(!a.Flour || !a.Salt)throw new InvalidOperationException("Для лапши нужны мука и соль в базе еды");
            a.Soda=DS.Ensure("Сода пищевая",dry,Color.white,.1f,false,dir,ref id,log);
            a.Paste=DS.Ensure("Имбирно-чесночная паста",Group("ChashuPile","Для соуса",FoodState.Grated),new Color(.97f,.78f,.36f),.1f,true,dir,ref id,log);
            a.Tare=DS.Ensure("Таре для рамена",liquid,new Color(.19f,.048f,.012f),.1f,true,dir,ref id,log);
            a.Dough=Tint("Dough","ECC15F");a.Gold=Tint("Strand","FFCF50",.42f);a.Metal=Tint("Wire","A6B7BB",.72f);
            a.Steps=new Mesh[7];for(int i=0;i<7;i++)a.Steps[i]=SheetStep(i);
            GameObject Nest(string key,string title,Material mat,float size,FoodState state,out ProductDef product)
            {
                var d=DS.Ensure(title,food,mat.color,.24f,true,dir,ref id,log);
                product=d;
                var mesh=NestMesh(key,size,(size-1)*.056f);
                var n=Make(key,go=>{
                    SetMesh(go,mesh,mat);
                    var so=new SerializedObject(Part<FoodPiece>(go));
                    so.FindProperty("_product").objectReferenceValue=d;
                    so.FindProperty("_startState").intValue=(int)state;
                    so.FindProperty("_count").intValue=1;so.ApplyModifiedPropertiesWithoutUndo();
                });
                spawn.Add(n);return n.gameObject;
            }
            a.Nest=Nest("NoodleRaw","Гнездо сырой лапши",a.Gold,1,FoodState.Raw,out a.Raw);
            a.Cooked=Nest("NoodleCooked","Лапша рамена",Tint("Ready","FFE799",.55f),1.2f,FoodState.Boiled,out a.Done);
            a.Tender=Nest("NoodleSoft","Мягкая лапша рамена",Tint("Soft","FFE4AE"),1.28f,FoodState.Boiled,out a.Soft);
            a.Waste=Nest("NoodleWaste","Разваренная лапша",Tint("Waste","C6B695"),1.38f,FoodState.Boiled,out a.Ruined);
            var sheet=Make("NoodleSheet",go=>{
                SetMesh(go,a.Steps[0],a.Dough);Part<PastaSheet>(go).Profile=a;
                go.GetComponent<Rigidbody>().mass=2;
            });
            var scraps=Make("PastaOffcuts",go=>{
                SetMesh(go,a.Steps[0],a.Dough);
                var part=Part<PastaSheet>(go);part.Profile=a;part.Scraps=true;
                go.transform.localScale=Vector3.one*.42f;
            });
            spawn.Add(scraps);a.Scraps=scraps.gameObject;
            a.Sheet=sheet.gameObject;a.Basket=null;
            spawn.Add(sheet);
            void Source(string key,ProductDef product,int stock,string color)
            {
                var item=Make(key,go=>{
                    var b=new B(2);
                    b.Tube(0,Vector3.down*.14f,Vector3.up*.14f,.104f,.104f);
                    b.Tube(1,Vector3.up*.14f,Vector3.up*.17f,.11f,.11f);
                    SetMesh(go,b.Save(key),Tint(key,color),a.Metal);
                    Part<PickupItem>(go);
                    var so=new SerializedObject(Part<BulkSack>(go));
                    so.FindProperty("_product").objectReferenceValue=product;
                    so.FindProperty("_supply").intValue=stock;
                    so.FindProperty("_infinite").boolValue=false;
                    so.ApplyModifiedPropertiesWithoutUndo();
                });spawn.Add(item);
            }
            Source("NoodleSoda",a.Soda,2,"13A7AC");
            Source("NoodleSalt",a.Salt,4,"EBEBED");
            Source("NoodleFlour",a.Flour,24,"DFA258");
            AssemblePump(a,log);
            BuildPress(a,spawn,log);
            CheckPasta(a,log);
            EditorUtility.SetDirty(a);return a;
        }
        [MenuItem(Menu+"3. Проверить таре и лапшу")]
        static void InspectPasta()
        {
            var log=new StringBuilder();
            CheckPasta(AssetDatabase.LoadAssetAtPath<PastaProfile>(Root+"Noodles.asset"),log);
            Debug.Log(log.ToString());
        }
        static void CheckPasta(PastaProfile a,StringBuilder log)
        {
            if(!a || !a.Sheet || !a.Scraps || !a.Nest || !a.Cooked || !a.Tender || !a.Waste ||
                !a.Soda || !a.Salt || !a.Flour || !a.Paste || !a.Tare || a.Steps==null || a.Steps.Length!=7)
                throw new InvalidOperationException("Рамен · пересобери профиль и префабы через пункт 1");
            foreach(var m in a.Steps)if(!m || m.vertexCount==0)throw new InvalidOperationException("Нет этапа раскатки");
            var station=UnityEngine.Object.FindFirstObjectByType<PastaStation>();
            if(!station || !station.Wheel || !station.LeftRoll || !station.RightRoll || !station.Feed ||
                !station.Outlet || !station.GetComponent<NetworkObject>() || station.Profile!=a)
                throw new InvalidOperationException("Проверь активный Pasta_Pump и точки станка");
            var press=UnityEngine.Object.FindFirstObjectByType<PastaPress>();
            if(!press || press.Profile!=a || !a.DirectPress || !press.Dock || !press.Pad ||
               !press.Hammer || !press.Socket || !press.Gate || !a.RoundPlate || !a.WidePlate || !a.WideNest || !a.Ribbon)
                throw new InvalidOperationException("Рамен · проверь сборку пресса и матриц");
            log.AppendLine("Пресс · круглая и щелевая матрицы, боёк и приёмник — ОК");
            if(a.Sheet.GetComponent<PastaSheet>().Profile!=a || !a.Scraps.GetComponent<PastaSheet>().Scraps)
                throw new InvalidOperationException("Проверь тесто и обрезки");
            if(a.Portions!=12 || a.Result(16)!=null || a.Result(20)!=a.Cooked ||
               a.Result(25)!=a.Cooked || a.Result(26)!=a.Tender || a.Result(40)!=a.Tender || a.Result(41)!=a.Waste)
                throw new InvalidOperationException("Проверь профиль рамена и время варки");
            log.AppendLine("Рамен · профиль, станок, 7 стадий пласта, варка в кастрюле, 12 гнёзд, пороги варки — ОК");
        }
        static void PastaSources(SupplyCatalog cat,PastaProfile a,List<NetworkObject> spawn)
        {
            void Supply(ProductDef d,string name)
            {
                if(cat.Entries.Exists(e=>e!=null && e.Source && e.Product==d && e.Prefab))return;
                var n=spawn.Find(x=>x.name==name);
                cat.Entries.Add(new SupplyCatalog.Entry{Product=d,Prefab=n,Source=true,Size=SupplyDelivery.MeasurePrefab(n.gameObject),
                    OverrideCategory=true,Category=SupplyCategory.Grocery,PortionsPerItem=SupplyPlanner.CapacityOf(n)});
            }
            Supply(a.Soda,"NoodleSoda");Supply(a.Flour,"NoodleFlour");Supply(a.Salt,"NoodleSalt");
            EditorUtility.SetDirty(cat);
        }
        static void AssemblePump(PastaProfile profile,StringBuilder log)
        {
            CatCooksPastaPumpSetup.BuildStation(false);
            var root=GameObject.Find("Pasta_Pump");
            if(!root)throw new InvalidOperationException("Включи объект Pasta_Pump в сцене");
            foreach(string part in new[]{"Frame","Auger_Motor","Control_Box","Hopper","Hose","Nozzle_Head"})
            {
                var mesh=AssetDatabase.LoadAssetAtPath<Mesh>("Assets/CatCooks/Food/Pasta/RamenParts/PastaPump_Pasta_Pump_"+part+".asset");
                if(!mesh)throw new InvalidOperationException("Не найден меш PastaPump "+part);
                var obj=root.transform.Find(part);
                obj.GetComponent<MeshFilter>().sharedMesh=mesh;
                if(obj.TryGetComponent<BoxCollider>(out var box)){box.center=mesh.bounds.center;box.size=mesh.bounds.size;}
            }
            Part<NetworkObject>(root);
            var station=Part<PastaStation>(root);station.Profile=profile;
            Material dark=Tint("Dark","353337"),red=Tint("Wheel","E34B23");
            Transform Add(string key,Vector3 point,Mesh mesh,params Material[] mat)
            {
                var go=Child(root,key);
                Part<BoxCollider>(go);SetMesh(go,mesh,mat);
                go.transform.localPosition=point;
                return go.transform;
            }
            var wheel=new B(2);
            for(int j=0;j<32;j++)
            {
                Vector3 P(int n)=>new Vector3(Mathf.Cos(n*Mathf.PI/16),Mathf.Sin(n*Mathf.PI/16),0)*.26f;
                wheel.Tube(0,P(j),P(j+1),.023f,.023f);
                if(j%8==0)wheel.Tube(1,Vector3.zero,P(j),.014f,.014f);
            }
            wheel.Tube(1,new Vector3(.26f,0,0),new Vector3(.26f,0,-.18f),.035f,.035f);
            wheel.Tube(1,Vector3.zero,Vector3.forward*.18f,.05f,.05f);
            station.Wheel=Add("Crank",new Vector3(0,1.04f,-.46f),wheel.Save("Crank"),red,dark);
            var rolls=new B(2);
            rolls.Tube(0,Vector3.left*.35f,Vector3.right*.35f,.078f,.078f);
            for(int j=0;j<22;j++)
            {
                float x=(j-11)*.03f;
                rolls.Tube(1,Vector3.right*x,Vector3.right*(x+.009f),.086f,.086f);
            }
            rolls.Tube(1,new Vector3(-.34f,.08f,0),new Vector3(.34f,.08f,0),.008f,.008f);
            var roller=rolls.Save("PastaRoll");
            station.LeftRoll=Add("RollA",new Vector3(0,1.06f,-.09f),roller,profile.Metal,dark);
            station.RightRoll=Add("RollB",new Vector3(0,1.06f,.09f),roller,profile.Metal,dark);
            var feed=Child(root,"SheetFeed");
            SetMesh(feed,Resources.GetBuiltinResource<Mesh>("Cube.fbx"),profile.Dough);
            station.Feed=feed.transform;
            feed.SetActive(false);
            var output=new B(2);
            output.Tube(0,new Vector3(0,-.44f,-.09f),new Vector3(0,0,-.09f),.065f,.065f);
            output.Tube(1,Vector3.back*.12f,Vector3.zero,.128f,.128f);
            for(int j=0;j<profile.Strands;j++)
            {
                var pos=Vector3.right*((j-(profile.Strands-1)*.5f)*profile.Radius*2.15f);
                output.Tube(0,pos,pos+Vector3.forward*.006f,profile.Radius,profile.Radius);
            }
            station.Outlet=Add("PastaOutlet",new Vector3(.12f,.88f,.53f),output.Save("PastaOutlet"),dark,Tint("Bronze","DB9032"));
            var rack=GameObject.Find("Pasta_Die_Rack");
            var die=rack?rack.transform.Find("Die_"+profile.Die):null;
            if(die)
            {
                var socket=Child(station.Outlet.gameObject,"Die");
                SetMesh(socket,die.GetComponent<MeshFilter>().sharedMesh,die.GetComponent<MeshRenderer>().sharedMaterials);
                socket.transform.localRotation=die.localRotation;
                socket.transform.localPosition=Vector3.forward*.012f;
                socket.transform.localScale=Vector3.one*2;
            }
            EditorUtility.SetDirty(station);EditorSceneManager.MarkSceneDirty(root.scene);
            log.AppendLine("Pasta_Pump · валы, колесо, выход и профиль лапши подключены.");
        }
    }
}
