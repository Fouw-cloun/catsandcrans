using UnityEngine;

namespace CatCooks.Food
{
    public static partial class CookRecipeBook
    {
        private static bool IsFilo243(CookRecipeDef r) =>
            r != null && r.Result != null && r.Result.Title == "Тесто фило" && r.Base != null;

        private static int FiloBatches243(int water) => Mathf.Max(1, Mathf.RoundToInt(water / 6f));

        internal static int EggPart245(ushort id)
        {
            var p=FoodDatabase.Instance?.Get(id);
            if (p==null) return 0;
            if(p.Title=="Яичный белок") return 1;
            if(p.Title=="Яичный желток") return 2;
            return 0;
        }

        static int Pairs245(Cookware cw,out int whites,out int yolks)
        {
            whites=yolks=0;
            for(int i=0;i<cw.ViewCount;i++)
            {
                var v=cw.GetView(i);
                if(v.State==FoodState.Frozen || FoodStateInfo.IsSpoiled(v.State))continue;
                int part=EggPart245(v.Product);
                if(part==1) whites+=v.Count;
                if(part==2) yolks+=v.Count;
            }
            return Mathf.Min(whites,yolks);
        }

        static bool Uses245(CookRecipeDef r,ushort id) =>
            r.Uses(id) || (IsFilo243(r) && EggPart245(id)!=0);
        static int EggExtra245(Cookware cw,CookRecipeDef r,CookRecipeDef.Ingredient ing) =>
            IsFilo243(r) && ing.Product==r.Ingredients[1].Product ? Pairs245(cw,out _,out _) : 0;

        // Leave a valid competing recipe alone, even while the user is adding the ingredients in reverse order.
        private static CookRecipeDef FiloChoice243(Cookware cw, CookwareJournal j, bool readyOnly)
        {
            if (cw == null || j == null || cw.ViewCount < 2) return null;
            if (j.Recipe != null && !IsFilo243(j.Recipe) && (j.StepIndex > 0 || j.StepProgress > .001f)) return null;
            var r = _recipes.Find(IsFilo243);
            if (r == null || r.Ingredients.Count != 3 || r.Steps.Count == 0) return null;
            int w = j.CountOf(r.Base.Id);
            int flour = j.CountOf(r.Ingredients[0].Product.Id);
            int pairs=Pairs245(cw,out int whites,out int yolks);
            int eggs=j.CountOf(r.Ingredients[1].Product.Id)+pairs;
            if (flour <= 0 && (w==0 || eggs==0)) return null;
            if (CheckIngredients(cw,j,r,out _,out _,out _)) return r;
            if (readyOnly || !cw.IsBankaTray) return null;
            for (int i=0; i<cw.ViewCount; i++)
            {
                var v=cw.GetView(i);
                if (v.Count>0 && !Uses245(r,v.Product)) return null;
            }
            if (w == 0 && eggs == 0 && whites+yolks == 0) return null;
            // One bucket of water and a small egg count indicate pelmeni.
            if (w >= FoodUnits.Bucket - 2 && flour <= 30 && eggs <= 3) return null;
            foreach (var other in _recipes)
                if (other != null && other != r && other.Driver == CookDriver.Book && !other.IsMistake &&
                    other.Base != null && other.Result != null && other.Steps.Count > 0 &&
                    CheckIngredients(cw,j,other,out _,out _,out _)) return null;
            return r;
        }

        private static void FiloTip243(Cookware cw, CookwareJournal j, CookRecipeDef r, TipView v)
        {
            int water = BaseHave(cw,j,r);
            int n = v.Batches;
            int min=5*n,max=7*n;
            var row=v.Rows[0];
            row.Need=6*n; row.Min=min; row.Max=max;
            row.HaveText=FoodUnits.Describe(water,CookUnit.Bucket)+" ("+water+" порц.)";
            row.NeedText=FoodUnits.Describe(6*n,CookUnit.Bucket);
            row.RangeText=min+"–"+max+" порц.";
            row.Status=water<min?-1:water>max?1:0;
            v.Rows[0]=row;
            v.Ready=CheckIngredients(cw,j,r,out _,out float quality,out string why);
            v.Score=quality;
            Pairs245(cw,out int whites,out int yolks);
            if(whites+yolks>0)
                for(int i=1;i<v.Rows.Count;i++)
                {
                    var egg=v.Rows[i];
                    if(egg.Product!=r.Ingredients[1].Product)continue;
                    egg.Title="Яйца (белки "+whites+", желтки "+yolks+")";
                    v.Rows[i]=egg;
                }
            string tool=cw.GetComponentInParent<MixerDough>() != null ? "Барабан" : "Миксер в таре · ЛКМ и круги";
            if(v.Running && v.Ready) v.NextAction=tool+" · "+Mathf.RoundToInt(v.StepPct*100f)+"%";
            else if(v.Ready) v.NextAction=tool+" · "+r.Steps[0].Seconds.ToString("0")+" с";
            else if(whites!=yolks) v.NextAction=whites>yolks ? "Не хватает желтков: "+(whites-yolks) : "Не хватает белков: "+(yolks-whites);
            else if(water<min) v.NextAction="Долей воды до "+row.NeedText;
            else if(water>max) v.NextAction="Слишком много воды для фило · нужно "+row.RangeText;
            else if(!string.IsNullOrEmpty(why)) v.NextAction=why;
        }

        public static string FiloTray243(Cookware cw)
        {
            if(cw==null || !cw.IsBankaTray) return null;
            Ensure();
            var r=_recipes.Find(IsFilo243);
            if(r==null) return null;
            int n=cw.CountOf(r.Result.Id);
            if(n>0) return "<b>Фило готово</b> · "+n+" порц.\nF — взять весь ком пустой рукой\nG — на подстилку · раскатай катком крест-накрест";
            int pairs=Pairs245(cw,out int white,out int yolk);
            if(white+yolk>0 && cw.CountOf(r.Base.Id)==0 && cw.CountOf(r.Ingredients[0].Product.Id)==0)
            {
                bool onlyEggs=true;
                for(int i=0;i<cw.ViewCount;i++) if(EggPart245(cw.GetView(i).Product)==0)onlyEggs=false;
                if(onlyEggs)return "<b>Разбитые яйца</b> · пар "+pairs+" · белки "+white+" · желтки "+yolk+
                    "\nФило → 0,3 ведра воды, 8 мастерков муки, 3 яйца, 1 мастерок соли.\nЯичная масса → добавить сахар.";
            }
            if(cw.ViewCount==0) return "Фило · 0,3 ведра воды, 8 мастерков муки, 3 яйца, 1 мастерок соли. Миксер · 10 с.";
            if(cw.ViewCount==1 && r.Ingredients.Count>0 && (cw.CountOf(r.Base.Id)>0 || cw.CountOf(r.Ingredients[0].Product.Id)>0))
                return "Фило · 0,3 ведра воды, 8 мастерков муки, 3 яйца, 1 мастерок соли.\nПельмени · 1 ведро воды, 12 мастерков муки, 2 яйца, 1 мастерок соли.";
            return null;
        }
    }
}
