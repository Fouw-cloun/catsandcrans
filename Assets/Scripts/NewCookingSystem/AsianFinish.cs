using UnityEngine;

namespace CatCooks.Food
{
    // The bag is authoritative. Only whole batches are converted. A ready plate or glass
    // becomes a single serving so that taking a sip cannot leave recipe fragments.
    internal static class AsianFinish
    {
        internal const int PearlBoil=15, Brew=16, Soft=17, Tea=18, Dusted=19,
            Plate=20, Cup=21, Dessert=22, Drink=23, Bitter=24;
        internal const string SweetName="Моти с анко", DrinkName="Бабл-ти с тапиокой";
        internal static AsianPrep A=>AsianPrep.Get;
        internal static bool Available=>A && A.Bubble;
        internal static bool Dinner=>Available && Chashu.Get && Chashu.Get.Dinner &&
            Supply.SupplyDelivery.Instance && (Chashu.Selected ||
            (!Supply.SupplyDelivery.Instance.IsServerInitialized &&
            Supply.SupplyDelivery.Instance.HotTitle==Chashu.Get.Dinner.Title));
        internal static bool Brewed(ushort id)=>Available && (id==A.Brewed.Id || id==A.Strong.Id);
        internal static bool Dish(Cookware c)=>c && (c.TryGetComponent<DessertPlate>(out _) ||
            (c.Def && c.Def.Title?.IndexOf("тарел",System.StringComparison.OrdinalIgnoreCase)>=0 && c.Def.Capacity<=40));
        internal static int Serving(Cookware c)
        {
            if(!Available || !c || c.TotalCount==0)return 0;
            if(c.CountOf(A.Sweets.Id)>0)return Dessert;
            if(c.CountOf(A.Bubble.Id)+c.CountOf(A.StrongBubble.Id)>0)return Drink;
            if(c.CountOf(A.Skins.Id)>0 && Dish(c))return Plate;
            if(c.CountOf(A.Cooked.Id)>0 && SherbetGlassLook.IsGlass(c))return Cup;
            return 0;
        }
        internal static int Pot(Cookware c)
        {
            if(!Available)return 0;
            if(c.CountOf(A.Skins.Id)>0)return Dusted;
            if(c.CountOf(A.Cooked.Id)>0)return Soft;
            if(c.CountOf(A.Brewed.Id)>0)return Tea;
            if(c.CountOf(A.Strong.Id)>0)return Bitter;
            if(c.CountOf(A.Pearls.Id)>0)return PearlBoil;
            if(c.CountOf(A.Leaves.Id)>0)return Brew;
            return 0;
        }
        static int TeaN(Cookware c)=>c.CountOf(A.Brewed.Id)+c.CountOf(A.Strong.Id);
        static bool Good(Cookware c)
        {
            if(c.HasLoosePieces)return false;
            for(int i=0;i<c.ViewCount;i++)
            {
                var s=c.GetView(i).State;
                if(s==FoodState.Frozen || FoodStateInfo.IsSpoiled(s))return false;
            }
            return true;
        }
        static bool Balanced(Cookware c,int step)
        {
            int w=c.CountOf(A.Water.Id),n=step==Brew?4:12;
            int target=step==Brew?20:30;
            return Mathf.Abs(w-target)<=target/10 && c.CountOf(step==Brew?A.Leaves.Id:A.Pearls.Id)==n &&
                c.TotalCount==w+n && Good(c);
        }
        static void Replace(Cookware c,ProductDef result,FoodState state,int count)
        {
            // Only called after checking all products and the total.
            while(c.ViewCount>0)
            {
                var v=c.GetView(0);
                if(c.ServerTake(v.Product,v.Count)<=0)return;
            }
            c.ServerAddPinch(result.Id,state,count,100,false);
        }
        internal static void Tick(Cookware c,int step,ref float seconds,float dt)
        {
            if(step==10)
            {
                if(c.CountOf(A.Mochi.Id)==24 && c.CountOf(A.Starch.Id)==6 && c.TotalCount==30 && Good(c))
                    Replace(c,A.Skins,FoodState.Kneaded,24);
                return;
            }
            if(step==Cup)
            {
                if(c.CountOf(A.Cooked.Id)!=1 || c.CountOf(A.Syrup.Id)!=1 || !Good(c))return;
                seconds=Mathf.Min(5,seconds+dt);
                if(seconds>=5 && TeaN(c)==1 && c.CountOf(A.Milk.Id)==3 && c.CountOf(A.Ice.Id)==1 && c.TotalCount==7)
                    Replace(c,c.CountOf(A.Strong.Id)>0?A.StrongBubble:A.Bubble,FoodState.Poured,1);
                return;
            }
            if(step!=Brew && step!=PearlBoil && step!=Tea)return;
            if(step==Tea ? c.TotalCount!=c.CountOf(A.Brewed.Id) : !Balanced(c,step))return;
            var h=c.GetComponent<CookwareHeat>();
            if(!h || h.FireC<=0 || h.TemperatureC<h.BoilPointC-.6f)return;
            seconds+=dt;
            if(step==Tea)
            {
                if(seconds>=40)Replace(c,A.Strong,FoodState.Poured,c.TotalCount);
            }
            else if(step==Brew && seconds>=20)Replace(c,A.Brewed,FoodState.Poured,12);
            else if(step==PearlBoil && seconds>=30)Replace(c,A.Cooked,FoodState.Boiled,12);
        }
        internal static bool Fold(Cookware c,bool server)
        {
            if(Serving(c)!=Plate)return false;
            if(server && c.TotalCount==4 && c.CountOf(A.Skins.Id)==2 && c.CountOf(A.Anko.Id)==2 && Good(c))
                Replace(c,A.Sweets,FoodState.Kneaded,1);
            return true;
        }
        // -1 delegates unrelated transfers to standard Cookware.
        internal static int Put(Cookware c,ushort id,FoodState state,int count,byte cook)
        {
            if(!Available || !c || count<1)return -1;
            int s=Serving(c);
            if(s==Dessert || s==Drink || c.AsianInUse)return 0;
            int room;
            if(s==Plate || (id==A.Skins.Id && c.IsEmpty && Dish(c)))
                room=id==A.Skins.Id?2-c.CountOf(id):id==A.Anko.Id && c.CountOf(A.Skins.Id)==2?2-c.CountOf(id):0;
            else if(s==Cup || (id==A.Cooked.Id && c.IsEmpty && SherbetGlassLook.IsGlass(c)))
                room=id==A.Cooked.Id || id==A.Syrup.Id || id==A.Ice.Id?1-c.CountOf(id):
                    Brewed(id)?1-TeaN(c):id==A.Milk.Id?3-c.CountOf(id):0;
            else if(id==A.Skins.Id || id==A.Cooked.Id || id==A.Anko.Id && Dish(c))return 0;
            else if(SherbetGlassLook.IsGlass(c) && (Brewed(id) || id==A.Syrup.Id))return 0;
            else if(id==A.Pearls.Id)
            {
                if(!AsianPrep.Supports(c) || c.TotalCount!=c.CountOf(A.Water.Id)+c.CountOf(id))return 0;
                room=12-c.CountOf(id);
            }
            else if(id==A.Starch.Id && c.CountOf(A.Mochi.Id)>0)room=6-c.CountOf(id);
            else return -1;
            if(room<=0 || FoodStateInfo.IsSpoiled(state) || state==FoodState.Frozen)return 0;
            return c.ServerAddPinch(id,state,Mathf.Min(room,count),cook,false);
        }
        internal static string Hint(Cookware c,int step,float seconds)
        {
            if(!Available)return null;
            int N(ProductDef d)=>c.CountOf(d.Id);
            switch(step)
            {
                case 10:return $"Моти · тесто {N(A.Mochi)}/24 · обсыпка {N(A.Starch)}/6\nДобавь 3 мастерка крахмала тапиоки в тесто";
                case 14:return $"Сырые жемчужины · {N(A.Pearls)} доз\nЛКМ лопатой → ПКМ в ковш или кастрюлю";
                case PearlBoil:case Brew:
                    bool tea=step==Brew;
                    string what=tea?$"Чай {N(A.Leaves)}/4":$"Тапиока {N(A.Pearls)}/12";
                    return $"{what} · вода {N(A.Water)}/{(tea?20:30)} · {seconds:0.0}/{(tea?20:30)} с\n"+
                        (Balanced(c,step)?"Держи на огне при кипении":"Проверь пропорции и лишние продукты");
                case Soft:return $"Варёные жемчужины · {N(A.Cooked)} доз · мастерком в стакан";
                case Tea:return $"Чай · {N(A.Brewed)} доз · сними с огня\nДо горечи при кипении {40-seconds:0.0} с · половник";
                case Bitter:return $"Крепкий чай · горчит · {N(A.Strong)} доз · половник";
                case Dusted:return $"Моти · тесто в крахмале · {N(A.Skins)} шт.\nЛКМ мастерком → ПКМ на десертную тарелку";
                case Plate:return $"Моти · лепёшки {N(A.Skins)}/2 · анко {N(A.Anko)}/2\n"+
                    (N(A.Skins)<2?"Добавь тесто":N(A.Anko)<2?"ПКМ мастерком с анко":"ЛКМ пустым мастерком · защипнуть оба моти");
                case Cup:return $"Бабл-ти · чай {TeaN(c)}/1 · сироп {N(A.Syrup)}/1\nМолоко {N(A.Milk)}/3 · лёд {N(A.Ice)}/1 · пропитка {seconds:0.0}/5 с";
                case Dessert:return "Моти с анко · 2 шт. · готово к подаче";
                case Drink:return N(A.StrongBubble)>0?"Бабл-ти · крепкий чай · горчит":"Бабл-ти · готово к подаче";
                default:return null;
            }
        }
    }
}
