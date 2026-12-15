using UnityEngine;
namespace CatCooks.Food
{
    // One recipe per ladle pot or soup pot. Ingredient quantities use the cookware's internal units.
    public sealed class AsianPrep : ScriptableObject
    {
        public ProductDef Beans,Starch,Brown,Sugar,Salt,Water,Ice,Anko,Syrup,Dough;
        public ProductDef Leaves,Milk,Brewed,Strong,Cooked,Skins,Sweets,Bubble,StrongBubble;
        public Material TeaColor,MilkColor,BlackPearl,Powder,IceTint;
        public ProductDef Rice,Steamed,Mochi,Pearls;
        public Mesh CupFill,CupBeads,CupIce,Drizzle,MochiTop;
        public Mesh Grains,RoundDough,Beads;
        public Mesh[] Ropes;
        public Material Ivory,PearlSkin;
        public GameObject Ball;
        public Mesh BeanCluster,Swirl;
        public Material BeanSkin,BeanMark,Paste,Caramel;
        static AsianPrep data;
        static bool checkedAsset;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetCache(){data=null;checkedAsset=false;}
        internal static AsianPrep Get
        {
            get
            {
                if(!checkedAsset){data=Resources.Load<AsianPrep>("Ramen/AsianPrep");checkedAsset=true;}
                return data;
            }
        }
        internal static bool IsSyrup(ushort id)=>Get && data.Syrup && data.Syrup.Id==id;
        internal static bool IsAnko(ushort id)=>Get && data.Anko && data.Anko.Id==id;
        // Keep tare's ladle-only rule local to RamenPrep.
        internal static bool Supports(Cookware c)
        {
            if(RamenPrep.Pot(c))return true;
            if(!c.Def || c.TryGetComponent<CodOilPan>(out _) || c.HasRamenBatch)return false;
            return c.TryGetComponent<CookwareSoupFloat>(out _) ||
                c.Def.Title?.IndexOf("кастрюл",System.StringComparison.OrdinalIgnoreCase)>=0;
        }

        internal static bool Tray(Cookware c)=>c && c.Def && RamenPrep.Tray(c);
        internal static bool IsStageProduct(ushort id)=>Get && data.Rice &&
            (id==data.Rice.Id || id==data.Steamed.Id || id==data.Mochi.Id || id==data.Dough.Id || id==data.Pearls.Id);
        internal static int Kind(Cookware c)
        {
            if(!c || c.TotalCount==0 || !Get)return 0;
            int serving=AsianFinish.Serving(c);
            if(serving!=0)return serving;
            if(data.Pearls && Tray(c))
            {
                if(c.CountOf(data.Pearls.Id)>0)return 14;
                if(c.CountOf(data.Dough.Id)>0)return 11;
                return 0;
            }
            if(!Supports(c))return 0;
            int pot=AsianFinish.Pot(c);
            if(pot!=0)return pot;
            if(data.Mochi && c.CountOf(data.Mochi.Id)>0)return 10;
            if(data.Steamed && c.CountOf(data.Steamed.Id)>0)return 9;
            if(c.CountOf(data.Anko.Id)>0)return 6;
            if(c.CountOf(data.Syrup.Id)>0)return 7;
            if(!RamenPrep.Active)return 0;
            if(data.Rice && c.CountOf(data.Rice.Id)>0)return 8;
            if(c.CountOf(data.Beans.Id)>0)return 1;
            if(c.CountOf(data.Starch.Id)>0)return 4;
            if(c.CountOf(data.Brown.Id)>0 && c.TotalCount==c.CountOf(data.Brown.Id)+c.CountOf(data.Water.Id))return 5;
            return 0;
        }
        internal static bool Owns(Cookware c)=>Kind(c)!=0;
        internal static int Duration(int step)=>step switch {1=>60,2=>4,3=>30,4=>15,5=>30,8=>40,9=>12,11=>3,12=>6,13=>8,_=>0};
        static bool Range(int n,int lo,int hi)=>n>=lo && n<=hi;
        static bool Valid(Cookware c,int step,out string info,bool describe=false)
        {
            var a=Get;
            int w=c.CountOf(a.Water.Id),brown=c.CountOf(a.Brown.Id),starch=c.CountOf(a.Starch.Id);
            int beans=c.CountOf(a.Beans.Id),sugar=c.CountOf(a.Sugar.Id),salt=c.CountOf(a.Salt.Id);
            int used;
            bool valid;
            if(step==8)
            {
                int rice=c.CountOf(a.Rice.Id);
                used=rice+w;
                valid=rice==24 && Range(w,36,44);
                info=describe?$"Клейкий рис {rice}/24 · вода {w}/40":null;
            }
            else if(step==9 || step>=11)
            {
                used=step==9?24:1;
                valid=c.CountOf(step==9?a.Steamed.Id:a.Dough.Id)==used;
                info=describe && !valid?"Проверь количество":null;
            }
            else if(step<=3)
            {
                used=w+beans+sugar+salt;
                info=!describe?null:$"Фасоль {beans}/12 · вода {w}/40\nСахар {sugar}/6 · соль {salt}/2";
                valid=Range(beans,11,13) && Range(w,36,44) && sugar<=7 && salt<=3 &&
                    (step==1 || (sugar>=5 && salt>=1));
            }
            else if(step==4)
            {
                used=w+starch+brown;
                info=!describe?null:$"Крахмал {starch}/16 · вода {w}/10 · коричневый сахар {brown}/4";
                valid=Range(starch,15,17) && Range(w,9,11) && Range(brown,3,5);
            }
            else
            {
                used=w+brown;
                info=!describe?null:$"Коричневый сахар {brown}/8 · вода {w}/20";
                valid=Range(brown,7,9) && Range(w,18,22);
            }
            if(c.TotalCount!=used || c.HasLoosePieces){if(describe)info+="\nУбери посторонние продукты";return false;}
            for(int i=0;i<c.ViewCount;i++)
            {
                var s=c.GetView(i).State;
                if(s==FoodState.Frozen || s==FoodState.Burnt || FoodStateInfo.IsSpoiled(s))
                {if(describe)info+="\nПроверь состояние продуктов";return false;}
            }
            return valid;
        }

        internal sealed class Batch
        {
            int recipe,step;
            float seconds,nextStrike;
            void Publish(Cookware c)
            {
                int code=step*1000+Mathf.FloorToInt(seconds*10);
                if(c.AsianStage.Value!=code)c.AsianStage.Value=code;
            }
            internal void Work(Cookware c,int tool,float dt)
            {
                int kind=Kind(c);
                if(kind!=recipe){recipe=step=kind;seconds=0;}
                Publish(c);
                if(AsianFinish.Available && (step==10 || step>=15))
                {
                    if(tool==0)
                    {
                        AsianFinish.Tick(c,step,ref seconds,Mathf.Clamp(dt,0,.5f));
                        int now=Kind(c);
                        if(now!=recipe){recipe=step=now;seconds=0;}
                        Publish(c);
                    }
                    return;
                }
                if(Duration(step)==0 || !Valid(c,step,out _))return;
                if(step==9 || step==11 || step==12)
                {
                    if(tool!=(step==12?12:9) || Time.time<nextStrike)return;
                    nextStrike=Time.time+.18f;
                    c.ServerAgitate(.75f);
                    if(++seconds<Duration(step)){Publish(c);return;}
                    seconds=0;
                    if(step==9)
                    {
                        c.ServerTake(Get.Steamed.Id,24);
                        c.ServerAddPinch(Get.Mochi.Id,FoodState.Kneaded,24,100,false);
                        recipe=step=10;
                    }
                    else step++;
                    Publish(c);return;
                }
                if(step==13)
                {
                    if(tool!=4)return;
                    seconds+=Mathf.Clamp(dt,0,.5f);
                    if(seconds<Duration(step)){Publish(c);return;}
                    seconds=0;
                    c.ServerTake(Get.Dough.Id,1);
                    c.ServerAddPinch(Get.Pearls.Id,FoodState.Raw,12,0,false);
                    recipe=step=14;Publish(c);return;
                }
                var h=c.GetComponent<CookwareHeat>();
                if(step==2 || step==4)
                {
                    if(tool!=step)return;
                    if(step==4 && (!h || h.TemperatureC<80))return;
                    c.ServerAgitate(.86f);
                }
                else if(tool!=0 || !h || h.FireC<=0 || h.TemperatureC<h.BoilPointC-.6f)return;
                seconds+=Mathf.Clamp(dt,0,.5f);
                if(seconds<Duration(step)){Publish(c);return;}
                seconds=0;
                if(step<3){step++;Publish(c);return;}
                var a=Get;
                if(step==4 && !a.Ball)return;
                // Valid() accounts for every unit. Never clear unrelated contents.
                void Remove(ProductDef d)
                {
                    int n=c.CountOf(d.Id);
                    if(n>0)c.ServerTake(d.Id,n);
                }
                Remove(a.Water);
                if(step==8)
                {
                    Remove(a.Rice);
                    c.ServerAddPinch(a.Steamed.Id,FoodState.Boiled,24,100,false);
                    recipe=step=9;
                }
                else if(step==3)
                {
                    Remove(a.Beans);Remove(a.Sugar);Remove(a.Salt);
                    c.ServerAddPinch(a.Anko.Id,FoodState.Puree,24,100,false);
                    recipe=step=6;
                }
                else if(step==4)
                {
                    Remove(a.Starch);Remove(a.Brown);
                    c.SpawnPasta(Object.Instantiate(a.Ball,c.MouthPoint+Vector3.up*.39f,Quaternion.identity));
                    recipe=step=0;
                }
                else
                {
                    Remove(a.Brown);
                    c.ServerAddPinch(a.Syrup.Id,FoodState.Poured,12,100,false);
                    recipe=step=7;
                }
                Publish(c);
            }
        }

        internal static string Hint(Cookware c)
        {
            int code=c.AsianStage.Value,step=code/1000;
            if(!Get || step==0 || c.TotalCount==0)return null;
            string finish=AsianFinish.Hint(c,step,code%1000*.1f);
            if(finish!=null)return finish;
            if(step==6)return $"Анко · готово · {c.CountOf(data.Anko.Id)} доз\nЛКМ мастерком · 1 доза";
            if(step==7)return $"Коричневый сироп · готово · {c.CountOf(data.Syrup.Id)} доз\nЛКМ половником · 1 доза";
            if(step==10)return $"Моти · тесто готово · {c.CountOf(data.Mochi.Id)} доз";
            if(step==14)return $"Тапиока · сырые жемчужины · {c.CountOf(data.Pearls.Id)} доз";
            if(step==9 || step>=11)
            {
                string action=step switch {9=>"Моти · отбивай рис кувалдой",11=>"Тапиока · формируй жгуты кувалдой",
                    12=>"Нарежь жгуты пилой",_=>"Обкатывай кусочки миксером"};
                if(!Valid(c,step,out string reason,true))return action+"\n"+reason;
                return $"{action} · ЛКМ · {code%1000*.1f:0.#}/{Duration(step)}"+(step==13?" с":"");
            }
            var heat=c.GetComponent<CookwareHeat>();
            string title=step switch{1=>"Анко · вари фасоль",2=>"Анко · води отбойником",3=>"Анко · уваривай",
                8=>"Моти · вари рис",4=>"Тапиока · води миксером",_=>"Сироп · уваривай"};
            bool ok=Valid(c,step,out string items,true);
            int water=c.CountOf(data.Water.Id);
            if((step<=3 || step==8) && water<36)items+=$" · долей {(40-water)/(float)FoodUnits.Bucket:0.##} ведра воды";
            string wait=!ok?"Проверь пропорции":step==2?"ЛКМ отбойником":!heat?"Нужна кастрюля или ковш с нагревом":
                step==4?(heat.TemperatureC<80?"Нагрей до 80 °C":"Мешай до готовности"):"Держи кипение на огне";
            return $"{title} · {code%1000*.1f:0.0}/{Duration(step)} с\n{items}\n{(heat?heat.TemperatureC:0):0} °C · {wait}";
        }
    }
}
