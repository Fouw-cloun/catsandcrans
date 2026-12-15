using CatCooks.Food.Supply;
using UnityEngine;

namespace CatCooks.Food
{
    public sealed class CoffeePrep:ScriptableObject
    {
        public ProductDef Green,Roast,Coarse,Fine,Pods,Spice,Sugar,Water,Mix;
        public CookwareDef Pot;
        public SupplyPreset Menu,BruleeMenu;
        public ProductDef Cream,Yolk,Custard;
        public Material CustardSkin,BathWater;
        public ProductDef Brulee;
        public SupplyPreset VegetableMenu;
        public ProductDef[] Vegetables;
        public ProductDef VegHoney,RoastVegetables;
        public Material VegGlaze;
        public Mesh[] VegWhole,VegSlices;
        public Material[] VegRaw,VegGold,VegBurn;
        internal static bool VegAvailable=>A && A.RoastVegetables && A.Vegetables!=null && A.Vegetables.Length==5;
        internal static int VegIndex(FoodPiece p)
        {
            if(!p || !VegAvailable || !p.Def)return -1;
            if(Chashu.Onion(p.Def,A.Vegetables[1]))return 1;
            if(GarlicUnits(p)>0)return 4;
            return System.Array.FindIndex(A.Vegetables,d=>d && d.Id==p.ProductId);
        }
        internal static int GarlicUnits(FoodPiece p)
        {
            if(!p || !p.Def || !VegAvailable)return 0;
            var t=Tonkotsu.Get;
            string name=(p.Def.Title??"").Trim().ToLowerInvariant();
            if((t && t.Clove && p.ProductId==t.Clove.Id) || (name.Contains("чеснок") && name.Contains("зуб")))
                return Mathf.Clamp(p.Count,1,4);
            return (t && t.Garlic && p.ProductId==t.Garlic.Id) || p.ProductId==A.Vegetables[4].Id ||
                   (p.TryGetComponent<FoodSplitIntoParts>(out _) && name.Contains("чеснок")) ||
                   name=="чеснок" || name=="головка чеснока" || name=="чеснок очищенный" ? 4:0;
        }
        internal static bool VegPlate(Cookware c)=>c && c.ViewCount==1 && VegAvailable &&
            c.GetView(0).Product==A.RoastVegetables.Id && c.TotalCount==1;
        internal static void VegModel(Transform parent,int kind,bool sliced,int roast,Vector3 pos,float scale,int seed)
        {
            var obj=new GameObject("Овощи");
            var t=obj.transform;t.SetParent(parent,false);t.localPosition=pos;
            t.localScale=Vector3.one*scale;t.localRotation=Quaternion.Euler(0,seed*137.5f,0);
            obj.AddComponent<MeshFilter>().sharedMesh=(sliced?A.VegSlices:A.VegWhole)[kind];
            var colors=roast==2?A.VegBurn:roast==1?A.VegGold:A.VegRaw;
            obj.AddComponent<MeshRenderer>().sharedMaterials=new[]{colors[kind],colors[kind+5],colors[10]};
        }
        internal static Transform VegLook(Cookware c)
        {
            var root=new GameObject("Запечённые овощи").transform;
            root.SetParent(c.transform,false);
            root.position=c.MouthPoint-c.transform.up*.025f;
            float radius=.24f;
            if(c.InsideVolume)
            {
                var bounds=c.InsideVolume.bounds;
                radius=Mathf.Clamp(Mathf.Min(bounds.extents.x,bounds.extents.z)*.77f,.13f,.46f);
            }
            var s=c.transform.lossyScale;
            root.localScale=new Vector3(radius/s.x,radius/s.y,radius/s.z);
            for(int j=0;j<10;j++)
            {
                float angle=j*2.4f, r=.7f*Mathf.Sqrt(j/10f);
                VegModel(root,j%5,true,c.GetView(0).Cook<60?2:1,new Vector3(r*Mathf.Cos(angle),.10f+.22f*(1-j/10f),r*Mathf.Sin(angle)),1.12f,j);
            }
            return root;
        }
        public Material Baked,Crystals,Amber,Toffee,Char;
        public Mesh CrustMesh,CakeMesh;
        internal static bool Served(Cookware c)=>c && c.ViewCount==1 && A && A.Brulee &&
            c.GetView(0).Product==A.Brulee.Id && c.TotalCount==1;
        internal static void Crust(Transform parent,int t)
        {
            if(!A || !A.CrustMesh)return;
            var top=new GameObject("Корочка");
            top.transform.SetParent(parent,false);
            top.transform.localPosition=Vector3.up*.843f;
            top.AddComponent<MeshFilter>().sharedMesh=A.CrustMesh;
            var baseMat=t>=120?A.Char:t>=110?A.Toffee:t>=80?A.Amber:t>=65?A.Baked:t>=50?A.Crystals:A.Baked;
            var dots=t>=120?A.DarkSkin:t>=110?A.Char:t>=80?A.Toffee:t>=65?A.Amber:t>=50?A.Crystals:A.Baked;
            top.AddComponent<MeshRenderer>().sharedMaterials=new[]{baseMat,dots};
        }
        internal static Transform PlateLook(Cookware c)
        {
            var obj=new GameObject("Крем-брюле");
            var tr=obj.transform;
            tr.SetParent(c.transform,false);
            tr.position=c.MouthPoint-c.transform.up*.018f;
            var size=c.transform.lossyScale;
            float radius=.21f;
            if(c.InsideVolume)
            {
                var bounds=c.InsideVolume.bounds;
                radius=Mathf.Clamp(Mathf.Min(bounds.extents.x,bounds.extents.z)*.74f,.09f,.48f);
            }
            tr.localScale=new Vector3(radius/size.x,radius*.62f/size.y,radius/size.z);
            obj.AddComponent<MeshFilter>().sharedMesh=A.CakeMesh;
            obj.AddComponent<MeshRenderer>().sharedMaterial=A.CustardSkin;
            byte grade=c.GetView(0).Cook;
            Crust(tr,grade>=90?80:grade>=70?110:120);
            return tr;
        }
        internal static bool IsCustard(ushort id)=>A && A.Custard && id==A.Custard.Id;
        internal static bool Ingredients(Cookware c)
        {
            if(!c || !A || !A.Custard || !A.Cream || !A.Yolk || c.HasLoosePieces)return false;
            int cream=c.CountOf(A.Cream.Id),yolk=c.CountOf(A.Yolk.Id),sugar=c.CountOf(A.Sugar.Id);
            if(cream<11 || cream>13 || yolk!=6 || sugar<3 || sugar>5 || c.TotalCount!=cream+yolk+sugar)return false;
            for(int i=0;i<c.ViewCount;i++)
            {
                var st=c.GetView(i).State;
                if(st==FoodState.Frozen || FoodStateInfo.IsSpoiled(st))return false;
            }
            return true;
        }
        public GameObject PotPrefab;
        public Material GreenSkin,BrownSkin,DarkSkin,PodSkin,Sand;
        public Mesh Beans,FoamMesh;
        public Material Crema;
        public ProductDef ReadyCoffee,MildCoffee,SpiltCoffee;
        static CoffeePrep cached;
        static bool checkedAsset;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetCache(){cached=null;checkedAsset=false;}
        internal static CoffeePrep A
        {
            get
            {
                if(!checkedAsset){cached=Resources.Load<CoffeePrep>("Ramen/CoffeePrep");checkedAsset=true;}
                return cached;
            }
        }
        internal static bool IsPot(Cookware c)=>c && A && A.Pot && c.Def==A.Pot;
        internal static bool Pan(Cookware c)=>c && c.TotalCount>0 && A && c.CountOf(A.Green.Id)>0 &&
            c.TryGetComponent<CookwareHeat>(out var heat) && heat.IsPan;
        internal static bool Tray(Cookware c)=>c && A && c.TotalCount>0 && RamenPrep.Tray(c) && c.CountOf(A.Pods.Id)>0;
        internal static bool Ground(ushort id)=>A && (id==A.Fine.Id || id==A.Coarse.Id || id==A.Roast.Id || id==A.Spice.Id);
        internal static bool Owns(Cookware c)=>IsPot(c) || Pan(c) || Tray(c);
        internal static bool Liquid(ushort id)=>A && (A.Mix.Id==id || CoffeeBrew.Drink(id));
        internal static bool Ready(Cookware c)
        {
            int w=c.CountOf(A.Water.Id),g=c.CountOf(A.Fine.Id),s=c.CountOf(A.Sugar.Id),p=c.CountOf(A.Spice.Id);
            if(w<55 || w>65 || g<5 || g>7 || s<5 || s>7 || p<1 || p>3 || c.TotalCount!=w+g+s+p || c.HasLoosePieces)return false;
            for(int i=0;i<c.ViewCount;i++)
            {
                var v=c.GetView(i);
                if(v.State==FoodState.Frozen || FoodStateInfo.IsSpoiled(v.State))return false;
            }
            return !c.TryGetComponent<CookwareHeat>(out var h) || h.TemperatureC<=35;
        }
        internal sealed class Batch
        {
            float work,lastStir;
            int mode;
            internal bool Work(Cookware c,int tool,float dt)
            {
                int next=Pan(c)?1:Tray(c)?2:IsPot(c) && c.TotalCount>0?3:0;
                if(mode!=next){mode=next;work=0;lastStir=Time.time;}
                if(mode==0){c.CoffeeTick.Value=0;return false;}
                if(mode==1)
                {
                    if(tool==1){lastStir=Time.time;c.ServerAgitate(.98f);}
                    var h=c.GetComponent<CookwareHeat>();
                    if(tool==0 && h.FireC>0 && h.TemperatureC>=100 && c.TotalCount==c.CountOf(A.Green.Id))
                    {
                        if(work==0)lastStir=Time.time;
                        work=Mathf.Min(46,work+dt*(Time.time-lastStir>6?1.8f:1));
                    }
                }
                else if(mode==2 && tool==2 && c.CountOf(A.Pods.Id)==c.TotalCount)
                {
                    work+=Mathf.Clamp(dt,0,.5f);
                    if(work>=3)
                    {
                        int n=c.ServerTake(A.Pods.Id,c.TotalCount);
                        c.ServerAddPinch(A.Spice.Id,FoodState.Dust,n,0,false);
                        work=0;
                    }
                }
                else if(mode==3 && tool==4 && Ready(c))
                {
                    work+=Mathf.Clamp(dt,0,.5f);
                    if(work>=5)
                    {
                        byte grade=100;
                        for(int i=0;i<c.ViewCount;i++)
                            if(c.GetView(i).Product==A.Fine.Id)grade=c.GetView(i).Cook;
                        foreach(var d in new[]{A.Fine,A.Sugar,A.Spice,A.Water})c.ServerTake(d.Id,c.CountOf(d.Id));
                        c.ServerAddPinch(A.Mix.Id,FoodState.Poured,60,grade,false);
                        work=0;
                    }
                }
                int ticks=Mathf.FloorToInt(work*10);
                if(mode==1 && work>0 && Time.time-lastStir>6)ticks+=1000;
                if(c.CoffeeTick.Value!=ticks)c.CoffeeTick.Value=ticks;
                return true;
            }
        }
        internal static string Hint(Cookware c)
        {
            if(!A || !c)return null;
            if(VegPlate(c))return "Запечённые овощи · подай коту";
            if(Served(c))return "Крем-брюле · готово к подаче";
            if(A.Custard && c.CountOf(A.Custard.Id)>0)return $"Крем-брюле · {c.TotalCount} порц. · половником в формочки";
            if(A.Cream && A.Yolk && c.CountOf(A.Cream.Id)>0 && c.CountOf(A.Yolk.Id)>0)
                return $"Крем-брюле · сливки {c.CountOf(A.Cream.Id)}/12 · желтки {c.CountOf(A.Yolk.Id)}/6 · сахар {c.CountOf(A.Sugar.Id)}/4\n"+
                    (Ingredients(c)?$"Миксер · {c.CreamTime.Value*.1f:0.0}/6 с":"Проверь пропорции и лишние продукты");
            if(c.TryGetComponent<CoffeeBrew>(out var brew) && brew.Status() is string status)return status;
            if(CoffeeBrew.Cup(c))return $"Кофе · {c.TotalCount}/5 · "+(c.TotalCount==5?"подай коту":"долей");
            if(c.TryGetComponent<CoffeeSandBed>(out var sand))return sand.Hint;
            float t=(c.CoffeeTick.Value%1000)*.1f;
            int N(ProductDef d)=>c.CountOf(d.Id);
            if(Pan(c))
            {
                string stage=t<10?"подсушивание":t<20?"светлая":t<=35?"средняя":t<=45?"тёмная":"подгорело";
                if(N(A.Green)!=c.TotalCount)return "Обжарка · оставь на сковороде только зелёные зёрна";
                return $"Кофе · {N(A.Green)} мер · {stage} · {t:0.0} с\nОт 100 °C · ЛКМ шпателем или пустой лопатой"+(c.CoffeeTick.Value>=1000?" · скорее!":"")+
                    "\n20–35 с · сними с огня и забери мастерком";
            }
            if(Tray(c))return $"Кардамон · отбойник ЛКМ · {t:0.0}/3 с"+(N(A.Pods)!=c.TotalCount?" · убери лишнее":"");
            if(IsPot(c))
            {
                if(N(A.Mix)>0)return $"Турка · смесь готова к варке · {N(A.Mix)}/60";
                return $"Турка · {t:0.0}/5 с · вода {N(A.Water)}/60\nПыль {N(A.Fine)}/6 · сахар {N(A.Sugar)}/6 · кардамон {N(A.Spice)}/2\n"+
                    (Ready(c)?"ЛКМ · води миксером":"Проверь состав · не горячее 35 °C");
            }
            if(c.ViewCount==1 && Ground(c.GetView(0).Product))
                return (N(A.Coarse)>0?"Крупный помол · ещё раз в измельчитель":N(A.Fine)>0?"Кофейная пыль":N(A.Spice)>0?"Кардамон молотый":"Кофе обжаренный")+
                    $" · {c.TotalCount} · ЛКМ зачерпнуть";
            return null;
        }
    }
}
