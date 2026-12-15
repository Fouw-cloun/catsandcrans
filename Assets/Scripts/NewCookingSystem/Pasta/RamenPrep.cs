using UnityEngine;
using System.Collections.Generic;
namespace CatCooks.Food
{
    internal static class RamenPrep
    {
        internal static bool Tray(Cookware c)=>c.IsBankaTray || c.Def?.Title=="Корыто";
        internal static bool Pot(Cookware c)=>c && c.Def && !c.TryGetComponent<CodOilPan>(out _) &&
            (c.Def.Title?.ToLowerInvariant().Contains("ковш")==true || c.name.ToLowerInvariant().Contains("kovsh"));
        internal static bool Active=>PastaProfile.Ramen && Chashu.Selected && Tonkotsu.Get;
        internal static bool Sauce(Cookware c)=>Active && Pot(c) &&
            (c.TareStatus.Value!=0 || c.CountOf(Chashu.Get.Soy.Id)>0 || c.CountOf(PastaProfile.Ramen.Paste.Id)>0 || c.CountOf(PastaProfile.Ramen.Tare.Id)>0);
        static int Contents(Cookware c,List<FoodPiece> pieces)
        {
            if(!Active || (!Tray(c) && !Pot(c)))return 0;
            var t=Tonkotsu.Get;
            var a=PastaProfile.Ramen;
            int cloves=c.CountOf(t.Clove.Id);
            int garlic=cloves,ginger=0;
            bool peel=false,bad=false;
            foreach(var p in c.Loose)
            {
                if(!p || p.IsHeld || p.IsConsumed)continue;
                if(p.Def==t.Ginger)
                {
                    ginger++;
                    peel|=p.State!=FoodState.Peeled;
                }
                else if(p.Def==t.Clove)garlic+=Mathf.Max(1,p.Count);
                else{bad=true;continue;}
                bad|=p.SpentRamen || FoodStateInfo.IsSpoiled(p.State) || p.State==FoodState.Burnt || p.State==FoodState.Dirty;
                pieces?.Add(p);
            }
            if(ginger==0 && (!Pot(c) || garlic==0 || c.CountOf(a.Paste.Id)>0))return 0;
            int allowed=cloves;
            if(Pot(c))allowed+=c.CountOf(a.Salt.Id)+c.CountOf(Chashu.Get.Sugar.Id)+c.CountOf(Chashu.Get.Soy.Id);
            bad|=c.TotalCount!=allowed;
            int reason=bad?1:peel?2:ginger!=1?3:garlic<3 || garlic>5?4:5;
            return reason|(Mathf.Min(15,ginger)<<4)|(Mathf.Min(255,garlic)<<8);
        }
        static void Publish(Cookware c,int info)
        {
            if((info&15)!=5 || (c.TareStatus.Value&65535)!=info)c.TareGrinding=0;
            int value=info|(Mathf.Clamp((int)(c.TareGrinding*50),0,99)<<16);
            if(c.TareStatus.Value!=value)c.TareStatus.Value=value;
        }
        internal static void Scan(Cookware c)
        {
            if(c.TareStatus.Value!=0 || c.HasLoosePieces || (Pot(c) && Active && c.CountOf(Tonkotsu.Get.Clove.Id)>0))
                Publish(c,Contents(c,null));
        }
        internal static bool Grind(Cookware c,float dt)
        {
            if(!Active || (!Tray(c) && !Pot(c)))return false;
            var pieces=new List<FoodPiece>();
            int info=Contents(c,pieces);
            Publish(c,info);
            if(info==0)return false;
            if((info&15)!=5)return true;
            c.TareGrinding+=dt;
            if(c.TareGrinding<2){Publish(c,info);return true;}
            var t=Tonkotsu.Get;
            foreach(var p in pieces)c.ServerConsumeLoose(p);
            c.ServerTake(t.Clove.Id,c.CountOf(t.Clove.Id));
            c.ServerAddPinch(PastaProfile.Ramen.Paste.Id,FoodState.Grated,FoodUnits.Trowel,0,false);
            Publish(c,0);
            return true;
        }
        static int Kind(Cookware c)
        {
            if(!Active)return 0;
            if(Sauce(c))return 1;
            return Tray(c) && c.CountOf(PastaProfile.Ramen.Soda.Id)>0?2:0;
        }
        static int Qty(Cookware c,ProductDef d)=>c.CountOf(d.Id);
        static bool Valid(Cookware c,int mode,out string message)
        {
            var a=PastaProfile.Ramen;
            int salt=Qty(c,a.Salt);
            if(mode==1)
            {
                int soy=Qty(c,Chashu.Get.Soy),sugar=Qty(c,Chashu.Get.Sugar),paste=Qty(c,a.Paste);
                message=$"Соя {soy}/12 · сахар {sugar}/4 · соль {salt}/2 · паста {paste}/2";
                if(c.TotalCount!=soy+sugar+salt+paste){message+="\nУбери посторонние продукты";return false;}
                if(soy<10 || soy>14 || salt<1 || salt>3 || sugar<3 || sugar>5 || paste!=FoodUnits.Trowel)return false;
                var h=c.GetComponent<CookwareHeat>();
                if(!h){message+="\nНужен ковш с нагревом";return false;}
                message+=$"\n{h.TemperatureC:0} °C · держи 80–95 °C";
                return h.TemperatureC>=80 && h.TemperatureC<=95;
            }
            int flour=Qty(c,a.Flour),water=Qty(c,Tonkotsu.Get.Water),soda=Qty(c,a.Soda);
            int goal=a.FlourScoops*FoodUnits.Shovel;
            int min=Mathf.Max(goal-4,Mathf.CeilToInt(water*goal/(a.Water+1f)));
            int max=Mathf.Min(goal*2,Mathf.FloorToInt(water*goal/(a.Water-1f)));
            message=$"Мука {flour}/{goal} · вода {water}/{a.Water} · соль {salt}/{a.SaltPortions} · сода {soda}/{a.SodaPortions}";
            if(c.TotalCount!=flour+water+salt+soda){message+="\nУбери посторонние продукты";return false;}
            if(water>2*(a.Water+1)){message+="\nОтлей лишнюю воду";return false;}
            if(flour<min)message+=$"\nДобавь муки · {min-flour}";
            else if(flour>max)message+="\nДобавь воды";
            return flour>=min && flour<=max && soda==a.SodaPortions && Mathf.Abs(salt-a.SaltPortions)<=1;
        }
        internal static void ResetIfChanged(Cookware c)
        {
            if(c.PastaTime<=0)return;
            if(c.TotalCount!=c.PastaTotal || Kind(c)!=c.PastaMode)
            {c.PastaTime=0;c.PastaStep.Value=0;}
        }
        internal static bool Mix(Cookware c,float dt)
        {
            int k=Kind(c);
            if(k==0)return false;
            ResetIfChanged(c);
            var a=PastaProfile.Ramen;
            if(k==1 && Qty(c,a.Tare)==0)c.PastaStirUntil=Time.time+.45f;
            if(Qty(c,a.Tare)>0 || !Valid(c,k,out _) || c.HasLoosePieces)return true;
            float duration=k==1?15:a.MixTime;
            c.PastaTotal=c.TotalCount;c.PastaMode=k;
            c.PastaTime+=dt;
            int tick=Mathf.FloorToInt(c.PastaTime*10);
            if(c.PastaStep.Value!=tick)c.PastaStep.Value=tick;
            if(c.PastaTime<duration)return true;
            c.PastaTime=0;c.PastaStep.Value=0;
            if(k==2 && !a.Sheet)return true;
            if(k==1)
            {
                Take(c,Chashu.Get.Soy);Take(c,Chashu.Get.Sugar);Take(c,a.Paste);Take(c,a.Salt);
                c.ServerAddPinch(a.Tare.Id,FoodState.Poured,12,100,false);
            }
            else
            {
                Take(c,a.Flour);Take(c,Tonkotsu.Get.Water);Take(c,a.Soda);Take(c,a.Salt);
                var go=Object.Instantiate(a.Sheet,c.MouthPoint+Vector3.up*.39f,Quaternion.identity);
                c.SpawnPasta(go);
            }
            return true;
        }
        static void Take(Cookware c,ProductDef d)=>c.ServerTake(d.Id,Qty(c,d));
        internal static string Hint(Cookware c)
        {
            if(!Active)return null;
            var a=PastaProfile.Ramen;
            if(a.DirectPress && Tray(c) && a.Ribbon)
            {
                int thin=Qty(c,a.Raw),wide=Qty(c,a.Ribbon);
                if(thin+wide>0)return $"Лапша · {(wide>0?"широкая":"тонкая")} · {thin+wide} порц.\nКлещи · ЛКМ захватить, колесо намотать, ПКМ выложить";
            }
            int info=c.TareStatus.Value;
            if(info!=0)
            {
                string action=(info&15) switch
                {
                    1=>"Убери лишние или испорченные продукты",
                    2=>"Очисти целый имбирь шлифмашинкой",
                    3=>"Нужен один очищенный имбирь",
                    4=>"Оставь 3–5 зубчиков чеснока",
                    _=>$"Отбойник · веди с ЛКМ · {info>>16}%"
                };
                return $"Таре · имбирь {(info>>4)&15}/1 · чеснок {(info>>8)&255}/4\n"+action;
            }
            if(Qty(c,a.Tare)>0)return $"Таре · {Qty(c,a.Tare)} доз · половник по одной";
            if(Tray(c) && Qty(c,a.Paste)>0)return "Таре · мастерком ЛКМ забери пасту, ПКМ в ковш";
            int mode=Kind(c);
            if(mode==0)return null;
            bool valid=Valid(c,mode,out var summary);
            if(c.HasLoosePieces){valid=false;summary+="\nУбери цельные продукты из тары";}
            float sec=c.PastaStep.Value*.1f;
            string label=mode==1?"Таре":sec<5?"Мука":sec<11?"Влажная крошка":sec<16?"Комки теста":"Плотное тесто";
            return label+" · "+(valid?"води миксером":"пауза")+$" · {sec:0.0}/{(mode==1?15:a.MixTime)} с\n"+summary;
        }
    }
}
