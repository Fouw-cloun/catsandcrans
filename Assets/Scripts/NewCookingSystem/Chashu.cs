using UnityEngine;
using CatCooks.Food.Supply;
using System.Collections.Generic;

namespace CatCooks.Food
{
    public sealed class Chashu:ScriptableObject
    {
        public ProductDef Belly,Slice,Soy,Green,Chopped,Rings,Coins,GarlicPaste,Sugar,Sauce,Glaze;
        public GameObject MeatPrefab,SlicePrefab,ToolPrefab;
        public SupplyPreset Dinner;
        public Material[] Paint;
        public Mesh[] Shapes;
        static Chashu stock;
        static bool tried;
        public static Chashu Get
        {
            get {if(!tried){stock=Resources.Load<Chashu>("Ramen/Chashu");tried=true;} return stock;}
        }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetCache(){stock=null;tried=false;}
        internal static bool Selected=>Get && SupplyDelivery.Instance && SupplyDelivery.Instance.Hot==stock.Dinner && stock.Dinner;
        internal static bool Liquid(ushort id)=>Get && (stock.Soy.Id==id || stock.Sauce.Id==id || stock.Glaze.Id==id);
        internal static bool Onion(ProductDef d,ProductDef expected)
        {
            if(!d)return false;
            string t=d.Title?.Trim().ToLowerInvariant() ?? "";
            return d==expected || (expected && d.Id==expected.Id) || t=="лук красный" || t=="лук репчатый"
                || t=="лук очищенный" || t=="лук репчатый очищенный" || t=="очищенный лук" || t=="лук";
        }
        internal static bool Grind(Cookware c,float seconds,ref float progress)
        {
            if(!Selected || !Tonkotsu.Get || !c.IsServerInitialized)return false;
            if(RamenPrep.Grind(c,seconds))return true;
            if(!c.IsBankaTray)return false;
            var clove=Tonkotsu.Get.Clove;
            var list=new List<FoodPiece>();
            foreach(var p in c.Loose)
            {
                if(!p || p.IsConsumed || p.IsHeld)continue;
                if(p.Def!=clove || p.SpentRamen || FoodStateInfo.IsSpoiled(p.State))return false;
                list.Add(p);
            }
            int bag=c.CountOf(clove.Id);
            if(list.Count+bag==0 || c.TotalCount!=bag+c.CountOf(stock.GarlicPaste.Id))return false;
            progress+=seconds;
            if(progress>=1.5f && c.FreeSpace>=list.Count)
            {
                int count=c.ServerTake(clove.Id,bag);
                foreach(var p in list)if(c.ServerConsumeLoose(p))count++;
                if(count>0)c.ServerAddPinch(stock.GarlicPaste.Id,FoodState.Grated,count,0,false);
                progress=0;
            }
            return true;
        }

        // All timing, ingredient accounting and ownership checks run on the server.
        // Same integer slack rule as CookRecipeBook, 25% of the nominal dose.
        static int MinDose(int n)=>n-n/4;
        static int MaxDose(int n)=>n+n/4;
        static int SoyGoal=>6*FoodUnits.Trowel;
        static int SugarGoal=>3*FoodUnits.Trowel;
        // Sugar is dispensed in whole trowels. Allow one tool load either way.
        static int SugarMin=>SugarGoal-FoodUnits.Trowel;
        static int SugarMax=>SugarGoal+FoodUnits.Trowel;
        const int SimmerSeconds=180, ReduceSeconds=30;
        const float WaterPerSecond=1f;
        static bool Ingredient(ushort id)
        {
            var t=Tonkotsu.Get;
            return id==t.Water.Id || id==t.Clove.Id || id==stock.GarlicPaste.Id ||
                   id==stock.Soy.Id || id==stock.Sugar.Id || id==stock.Sauce.Id;
        }
        public sealed class Pan
        {
            readonly List<ChashuPiece> rolls=new();
            readonly List<FoodPiece> veg=new();
            readonly Collider[] nearby=new Collider[128];
            readonly List<ChashuPiece> batch=new();
            float time;
            bool simmer;
            int volume,mixedSoy,mixedSugar,mixedWater;
            float steam;
            readonly HashSet<FoodPiece> aromatics=new();
            void ClearAromatics(Cookware c)
            {
                var a=Chashu.Get;
                bool Match(FoodPiece p)=>p && !p.IsHeld && !p.IsConsumed &&
                    (p.Def==a.Coins || p.Def==a.Chopped || p.Def==Tonkotsu.Get.Clove);
                aromatics.Clear();
                foreach(var p in c.Loose)if(Match(p))aromatics.Add(p);
                if(c.InsideVolume)
                {
                    var b=c.InsideVolume.bounds;
                    foreach(var col in Physics.OverlapBox(b.center,b.extents))
                    {
                        var p=col.GetComponentInParent<FoodPiece>();
                        if(Match(p) && c.IsInside(p.transform.position))aromatics.Add(p);
                    }
                }
                foreach(var p in aromatics)c.ServerConsumeLoose(p);
                aromatics.Clear();
            }
            bool Evaporate(Cookware c,int excess,bool boil,float dt)
            {
                if(excess<=0){steam=0;return false;}
                if(boil)steam+=dt*WaterPerSecond;
                int n=Mathf.Min(excess,Mathf.FloorToInt(steam));
                if(n>0)steam-=c.ServerTake(Tonkotsu.Get.Water.Id,n);
                return true;
            }
            public bool Tick(Cookware c,float temp,bool heat,bool boil,float dt,out int state)
            {
                state=0;
                var a=Get;
                if(!a || !Tonkotsu.Get)return false;
                rolls.Clear();veg.Clear();
                int cloves=0;
                int onions=0,ginger=0,done=0,brown=0;
                foreach(var p in c.Loose)
                {
                    if(!p || p.IsConsumed || p.IsHeld)continue;
                    if(p.Def==Tonkotsu.Get.Clove && !p.SpentRamen && !FoodStateInfo.IsSpoiled(p.State) && p.State!=FoodState.Burnt)
                    {
                        veg.Add(p);
                        cloves+=Mathf.Max(1,p.Count);
                        continue;
                    }
                    if(!p.TryGetComponent<ChashuPiece>(out var x))continue;
                    if(p.Def==a.Belly)
                    {
                        if(x.Finished){if(!x.Grabbed)done++;continue;}
                        if(x.Grabbed)continue;
                        rolls.Add(x);
                        if(heat && temp>=120 && c.TotalCount==0)x.Fry(dt);
                        if(x.Seared)brown++;
                    }
                    else if(!p.SpentRamen && (p.Def==a.Chopped || p.Def==a.Coins))
                    {
                        veg.Add(p);
                        if(p.Def==a.Coins)ginger++;else onions++;
                    }
                }
                int sauce=c.CountOf(a.Sauce.Id);
                if(c.CountOf(a.Glaze.Id)>0){state=700;return true;}
                if(sauce>0)
                {
                    // A pour can continue after the first valid frame. Only evaporate
                    // actual free water, never the soy or the already mixed sauce.
                    if(volume==0)
                    {
                        if(sauce<MinDose(FoodUnits.Bucket)+MinDose(SoyGoal)){state=695;return true;}
                        if(rolls.Count!=3 || brown!=3){state=399;return true;}
                        volume=sauce;mixedWater=Mathf.Min(FoodUnits.Bucket,sauce);
                        mixedSoy=sauce-mixedWater;mixedSugar=SugarGoal;
                        batch.Clear();batch.AddRange(rolls);simmer=true;time=0;
                    }
                    foreach(var entry in c.Bag.Entries)
                        if(entry.Count>0 && !Ingredient(entry.Product)){state=698;return true;}
                    int addedSoy=c.CountOf(a.Soy.Id),addedSugar=c.CountOf(a.Sugar.Id);
                    if(addedSoy>0 && addedSoy+mixedSoy>MaxDose(SoyGoal)){state=696;return true;}
                    if(addedSugar>0 && addedSugar+mixedSugar>SugarMax){state=697;return true;}
                    int extraWater=c.CountOf(Tonkotsu.Get.Water.Id);
                    int topUp=Mathf.Min(extraWater,Mathf.Max(0,FoodUnits.Bucket-mixedWater));
                    if(topUp+addedSoy+addedSugar>0)
                    {
                        mixedWater+=c.ServerTake(Tonkotsu.Get.Water.Id,topUp);
                        mixedSoy+=c.ServerTake(a.Soy.Id,addedSoy);
                        mixedSugar+=c.ServerTake(a.Sugar.Id,addedSugar);
                        if(topUp+addedSoy>0)
                        {
                            volume+=topUp+addedSoy;
                            c.ServerAddPinch(a.Sauce.Id,FoodState.Poured,topUp+addedSoy,0,false);
                            sauce=c.CountOf(a.Sauce.Id);
                        }
                    }
                    if(c.CountOf(a.GarlicPaste.Id)>0)c.ServerTake(a.GarlicPaste.Id,c.CountOf(a.GarlicPaste.Id));
                    if(c.CountOf(Tonkotsu.Get.Clove.Id)>0)c.ServerTake(Tonkotsu.Get.Clove.Id,c.CountOf(Tonkotsu.Get.Clove.Id));
                    if(Evaporate(c,extraWater-topUp,boil,dt))
                    {
                        state=(simmer?200:500)+(int)time;
                        return true;
                    }
                    if(simmer)
                    {
                        bool present=batch.Count==3;
                        foreach(var p in batch)if(!p || (!rolls.Contains(p) && !p.Grabbed))present=false;
                        if(!present || rolls.Count!=3){state=399;return true;}
                        if(boil)time+=dt;
                        state=200+(int)time;
                        if(time>=SimmerSeconds)
                        {
                            foreach(var x in batch)x.Cook();
                            batch.Clear();simmer=false;time=0;state=400;
                        }
                        return true;
                    }
                    if(done>0 || rolls.Count>0){state=400;return true;}
                    if(boil)time+=dt;
                    if(boil && (time<=dt || time>=ReduceSeconds))ClearAromatics(c);
                    state=500+(int)time;
                    int target=Mathf.RoundToInt(Mathf.Lerp(volume,9,time/ReduceSeconds));
                    if(sauce>target && target>=9)c.ServerTake(a.Sauce.Id,sauce-target);
                    if(time>=ReduceSeconds)
                    {
                        int n=c.ServerTake(a.Sauce.Id,c.CountOf(a.Sauce.Id));
                        if(n>0)c.ServerAddPinch(a.Glaze.Id,FoodState.Poured,n,100,false);
                        time=0;volume=0;state=700;
                    }
                    return true;
                }
                if(simmer){batch.Clear();simmer=false;}
                volume=0;
                time=0;
                if(rolls.Count==0 && c.CountOf(a.Soy.Id)==0){steam=0;return false;}
                int water=c.CountOf(Tonkotsu.Get.Water.Id),soy=c.CountOf(a.Soy.Id),sugar=c.CountOf(a.Sugar.Id),paste=c.CountOf(a.GarlicPaste.Id);
                // A dropped clove can settle without a trigger-enter event.
                if(rolls.Count>0 && c.InsideVolume)
                {
                    Bounds b=c.InsideVolume.bounds;
                    int count=Physics.OverlapBoxNonAlloc(b.center,b.extents,nearby,Quaternion.identity,~0,QueryTriggerInteraction.Collide);
                    for(int i=0;i<count;i++)
                    {
                        var cl=nearby[i].GetComponentInParent<FoodPiece>();
                        if(!cl || cl.Def!=Tonkotsu.Get.Clove || cl.IsHeld || cl.IsConsumed ||
                           cl.SpentRamen || cl.State==FoodState.Burnt || FoodStateInfo.IsSpoiled(cl.State) ||
                           veg.Contains(cl) || !c.IsInside(cl.transform.position))continue;
                        veg.Add(cl);
                        cloves+=Mathf.Max(1,cl.Count);
                    }
                }
                int stored=c.CountOf(Tonkotsu.Get.Clove.Id);
                int raw=water+soy+sugar+paste+stored;
                int garlic=cloves+stored+paste;
                if(c.ChashuGarlic.Value!=garlic)c.ChashuGarlic.Value=garlic;
                state=1+Mathf.Min(3,brown)+Mathf.Min(3,rolls.Count)*4+Mathf.Min(2,ginger)*16+Mathf.Min(1,onions)*64;
                if(rolls.Count>3){state=114;return true;}
                if(c.TotalCount!=raw)return true;
                if(Evaporate(c,water-FoodUnits.Bucket,boil,dt))return true;
                if(rolls.Count==3 && brown==3 && ginger>=2 && onions>=1 && water>=MinDose(FoodUnits.Bucket) &&
                    soy>=MinDose(SoyGoal) && soy<=MaxDose(SoyGoal) &&
                    sugar>=SugarMin && sugar<=SugarMax && garlic>=MinDose(4) && boil)
                {
                    mixedSoy=soy;mixedSugar=sugar;mixedWater=water;
                    foreach(var x in veg)x.SpentRamen=true;
                    if(stored>0)c.ServerTake(Tonkotsu.Get.Clove.Id,stored);
                    c.ServerTake(a.Soy.Id,soy);c.ServerTake(a.Sugar.Id,sugar);
                    if(paste>0)c.ServerTake(a.GarlicPaste.Id,paste);
                    c.ServerTake(Tonkotsu.Get.Water.Id,water);
                    volume=soy+water;
                    c.ServerAddPinch(a.Sauce.Id,FoodState.Poured,volume,0,false);
                    batch.AddRange(rolls);simmer=true;state=200;
                }
                return true;
            }
        }
        internal static string Hint(Cookware c)
        {
            if(!Get || !c || !Tonkotsu.Get)return null;
            if(c.IsBankaTray && c.CountOf(stock.GarlicPaste.Id)>0)return $"Чесночная паста · {c.CountOf(stock.GarlicPaste.Id)} · мастерок ЛКМ → ПКМ на сковороду";
            int v=c.ChashuStatus;
            if(v==0)return null;
            string s="<b>Чашу · сковорода</b>\n";
            if(v==700)return s+"Глазурь · ЛКМ кистью · осталось "+c.CountOf(stock.Glaze.Id);
            for(int i=0;i<c.ViewCount;i++)
            {
                var item=c.GetView(i);
                if(item.Count<=0 || Ingredient(item.Product))continue;
                var db=FoodDatabase.Instance;
                var d=db?db.Get(item.Product):null;
                return s+"Убери из сковороды · "+(d?d.Title:"#"+item.Product)+" × "+item.Count;
            }
            if(v==114)return s+"Убери лишние рулеты · нужно ровно 3";
            if(v==695)return s+"Недостаточно готового соуса для тушения";
            if(v==698)return s+"Проверь состав соуса";
            if(v==696)return s+"Слишком много сои · убери долитый соевый соус";
            if(v==697)return s+"Слишком много сахара · убери добавленный сахар";
            if(v==400)return s+"Сними все рулеты клещами · ПКМ";
            if(v==399)return s+"Пауза · верни три обжаренных рулета в соус";
            int water=c.CountOf(Tonkotsu.Get.Water.Id);
            int extra=Mathf.Max(0,water-(v>=200?0:FoodUnits.Bucket));
            bool hot=c.ChashuBoiling.Value;
            string pause=hot?"":"Пауза · доведи до кипения\n";
            if(extra>0)return s+pause+$"Выпаривание · лишняя вода {extra} · {Mathf.CeilToInt(extra/WaterPerSecond)} с кипения";
            if(v>=500)return s+pause+$"Уваривание · осталось {ReduceSeconds-(v-500)} с из {ReduceSeconds}";
            if(v>=200)return s+pause+$"Тушение · осталось {SimmerSeconds-(v-200)} с из {SimmerSeconds}";
            int n=v-1;
            if((n&3)<3)s+=c.TotalCount>0?"Для обжарки нужна сухая сковорода\n":"Обжарка · 4 с на сторону от 120 °C\n";
            else if(!hot)s+="Доведи до кипения · тушение 180 с\n";
            int soy=c.CountOf(stock.Soy.Id),sugar=c.CountOf(stock.Sugar.Id);
            if(soy>MaxDose(SoyGoal))s+=$"Убери лишнюю сою · {soy-MaxDose(SoyGoal)}\n";
            if(sugar>SugarMax)s+=$"Убери лишний сахар · {sugar-SugarMax}\n";
            return s+$"Кусков {((n>>2)&3)}/3 · обжарено {n&3}/3\n"+
                $"Имбирь {(n>>4)&3}/2 · крупный лук {n>>6}/1 · чеснок {c.ChashuGarlic.Value} (от 3)\n"+
                $"Вода {water} ({MinDose(FoodUnits.Bucket)}–{FoodUnits.Bucket}) · соя {soy} ({MinDose(SoyGoal)}–{MaxDose(SoyGoal)}) · сахар {sugar} ({SugarMin}–{SugarMax})";
        }
    }
}
