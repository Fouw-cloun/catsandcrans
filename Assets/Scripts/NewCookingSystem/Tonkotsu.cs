using UnityEngine;
using System.Collections.Generic;

namespace CatCooks.Food
{
    // Recipe references are built by TonkotsuSetup. No hardcoded product IDs.
    public sealed class Tonkotsu : ScriptableObject
    {
        public ProductDef Pork, Bones, Ginger, Onion, Garlic, Clove, Water, Broth;
        public Material Surface;
        public const int Seconds=180, Serving=4, Bowls=12;
        static Tonkotsu data;
        static bool tried;
        public static Tonkotsu Get
        {
            get
            {
                if(!tried){data=Resources.Load<Tonkotsu>("Ramen/Tonkotsu"); tried=true;}
                return data;
            }
        }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetCache(){data=null;tried=false;}
        public static bool Liquid(ushort id)=>Get && data.Broth && id==data.Broth.Id;
        public static void Mark(GameObject obj,FoodPiece source)
        {
            if(Get && source && source.Def==data.Pork && obj.TryGetComponent<FoodPiece>(out var bone))
                bone.PorkBone=true;
        }
        public static string Hint(Cookware c)
        {
            if(!Get || !c || !data.Broth || !data.Water)return null;
            int n=c.CountOf(data.Broth.Id);
            if(n>0 && n==c.TotalCount && c.GetView(0).State==FoodState.Poured)return $"<b>Тонкоцу · готово</b>\nПоловников {n/Serving} · остаток {n%Serving}/{Serving}\nЛКМ половником · кости и овощи остаются";
            int v=c.Ramen;
            if(v==0)return null;
            int batches=(v>>25)&7;
            string msg=((int)((uint)v>>28)) switch {
                1=>"Убери лишнее, испорченное или вываренное",
                8=>"Лук · промой или очисти целиком, не режь",
                5=>"Промой грязные овощи",
                10=>"Лук грязный · промой или очисти шлифмашинкой",
                9=>"Посторонний продукт · проверь состав",
                6=>"Нужна кость из свиной туши",
                7=>"Замени сгоревшие ингредиенты",
                2=>"Нужна только вода · 3 ведра на 12 мисок",
                3=>"Добавь недостающие продукты",
                4=>"Доведи до кипения",
                _=>"Кипит"};
            return $"<b>Тонкоцу · {12*batches} мисок · {v&255}/180 с</b>\nСвиные кости {(v>>8)&15}/{batches} · лук {(v>>12)&15}/{2*batches} · имбирь {(v>>16)&15}/{2*batches}\nЧеснок {(v>>20)&31}/{4*batches} зубч. (головка за 4) · вода {c.CountOf(data.Water.Id)}/{3*FoodUnits.Bucket*batches}\n{msg}";
        }

        public sealed class Batch
        {
            readonly HashSet<FoodPiece> active=new HashSet<FoodPiece>();
            int previousWater;
            float elapsed;
            public bool Tick(Cookware c,bool boiling,float dt,out int status)
            {
                status=0;
                var a=Get;
                if(!a || !a.Water || !a.Broth)return false;
                int water=c.CountOf(a.Water.Id);
                int batches=Mathf.Clamp(Mathf.RoundToInt(water/(3f*FoodUnits.Bucket)),1,7);
                int bones=0,onions=0,ginger=0,garlic=0,n=0;
                int issue=0;
                bool invalid=false,changed=water!=previousWater;
                foreach(var p in c.Loose)
                {
                    if(!p || p.IsConsumed || p.IsHeld)continue;
                    n++;
                    changed|=!active.Contains(p);
                    bool onion=Chashu.Onion(p.Def,a.Onion);
                    if(onion && !p.SpentRamen && (p.State==FoodState.Washed || p.State==FoodState.Peeled))
                    {onions++;continue;}
                    if(p.State==FoodState.Pieces && onion)issue=8;
                    if(p.State==FoodState.Dirty)issue=onion?10:5;
                    if(p.State==FoodState.Burnt)issue=7;
                    if(p.Def==a.Bones && !p.PorkBone)issue=6;
                    if(p.SpentRamen || FoodStateInfo.IsSpoiled(p.State) || p.State==FoodState.Burnt ||
                       p.State==FoodState.Dirty || p.State==FoodState.Frozen || p.State==FoodState.Pieces)
                    {invalid=true;continue;}
                    var d=p.Def;
                    if(d==a.Ginger)ginger++;
                    else if(onion){invalid=true;issue=8;}
                    else if(d==a.Garlic)garlic+=4;
                    else if(d==a.Clove)garlic++;
                    else if(d==a.Bones && p.PorkBone)bones++;
                    else {invalid=true;if(issue==0)issue=9;}
                }
                if(changed || active.Count!=n)
                {
                    elapsed=0;previousWater=water;active.Clear();
                    foreach(var p in c.Loose)if(p && !p.IsConsumed && !p.IsHeld)active.Add(p);
                }
                if(ginger==0){elapsed=0;return false;}
                for(int i=0;i<c.ViewCount;i++)
                {
                    var v=c.GetView(i);
                    if(v.State==FoodState.Frozen || FoodStateInfo.IsSpoiled(v.State))invalid=true;
                }
                int why=invalid ? (issue==0?1:issue) :
                    water!=3*FoodUnits.Bucket*batches || c.TotalCount!=water ? 2 :
                    bones<batches || onions<2*batches || ginger<2*batches || garlic<4*batches ? 3 :
                    !boiling ? 4 : 0;
                if(why==0)elapsed+=dt;
                else if(why!=4)elapsed=0;
                if(elapsed>=Seconds)
                {
                    elapsed=0;
                    if(c.ServerTake(a.Water.Id,water)==water)
                    {
                        c.ServerAddPinch(a.Broth.Id,FoodState.Poured,Bowls*Serving*batches,100,false);
                        foreach(var p in active)if(p){p.SpentRamen=true;p.ServerSetProductState(p.Def,FoodState.Boiled);}
                        active.Clear();
                    }
                }
                else status=(int)elapsed | Mathf.Min(15,bones)<<8 | Mathf.Min(15,onions)<<12 |
                    Mathf.Min(15,ginger)<<16 | Mathf.Min(31,garlic)<<20 | batches<<25 | why<<28;
                return true;
            }
        }
    }
}
