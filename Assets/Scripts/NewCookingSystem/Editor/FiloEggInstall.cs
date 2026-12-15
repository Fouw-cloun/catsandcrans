using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
namespace CatCooks.Food
{
    internal static class FiloEggInstall
    {
        [MenuItem("CatCooks/Архив/Разовые установки/Пахлава/1.2. Фило — яйца и визуал")]
        static void Run()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode){ Debug.LogWarning("Выйди из Play Mode");return; }
            const string tag="// CatCooks 243.5 FiloEgg";
            var edits=new Dictionary<string,string>();
            void Patch(string key,string[] pairs)
            {
                string path="Assets/Scripts/NewCookingSystem/"+(key=="Cookware"?"":"Recipes/")+key+".cs";
                if(!File.Exists(path)) throw new FileNotFoundException(path);
                string raw=File.ReadAllText(path);
                if(raw.Contains(tag))return;
                if(!raw.Contains("FiloChoice243(")) throw new InvalidOperationException("Сначала выполни пункт 1.1 для замеса фило.");
                string s=raw.Replace("\r\n","\n");
                for(int i=0;i<pairs.Length;i+=2)
                {
                    var a=pairs[i];
                    if(s.IndexOf(a,StringComparison.Ordinal)<0 || s.IndexOf(a,StringComparison.Ordinal)!=s.LastIndexOf(a,StringComparison.Ordinal))
                        throw new InvalidOperationException("Другая версия "+path+" · "+a+" · исходники не изменены");
                    s=s.Replace(a,pairs[i+1]);
                }
                s=tag+"\n"+s;
                edits[path]=raw.Contains("\r\n")?s.Replace("\n","\r\n"):s;
            }
            Patch("CookRecipeBook", new string[] {
                "if (IsHidden(ing)) continue;", "if (IsHidden(ing) && !IsFilo243(r)) continue;",
                "row.Hidden = IsHidden(ing);", "row.Hidden = IsHidden(ing) && !IsFilo243(r);",
                "if (v.Count == 0 || r.Uses(v.Product) || SmallExtraOk(cw, r, v)) continue;", "if (v.Count == 0 || Uses245(r,v.Product) || SmallExtraOk(cw, r, v)) continue;",
                "if (bv.Count == 0 || r.Uses(bv.Product)) continue;", "if (bv.Count == 0 || Uses245(r,bv.Product)) continue;",
                "(!r.Uses(v.Product) && !r.IsSmallExtra(v.Product))", "(!Uses245(r,v.Product) && !r.IsSmallExtra(v.Product))",
                "                var snap = new List<BagView>();", "                int pairs245 = IsFilo243(r) ? Pairs245(cw,out _,out _) : 0;\n                var snap = new List<BagView>();",
                "float vk = step.VolumeK > 0.01f ? step.VolumeK : 1f;", "total -= pairs245;\n                float vk = step.VolumeK > 0.01f ? step.VolumeK : 1f;",
                "if (r.OrderMatters && !OrderOk(j, r, out string ow))", "if(IsFilo243(r))\n            {\n                Pairs245(cw,out int whites245,out int yolks245);\n                if(whites245!=yolks245) sb.Append(\"Нужны парные белки и желтки. \");\n                for(int i245=0;i245<cw.ViewCount;i245++)\n                {\n                    var part245=cw.GetView(i245);\n                    if(EggPart245(part245.Product)!=0 && (part245.State==FoodState.Frozen || FoodStateInfo.IsSpoiled(part245.State)))\n                        sb.Append(\"Убери испорченные или замороженные яйца. \");\n                }\n            }\n            if (r.OrderMatters && !OrderOk(j, r, out string ow))",
                "int have = Have(cw, j, ing, out int dirty);\n                if (have > 0 || dirty > 0) kinds++;", "int have = Have(cw, j, ing, out int dirty) + EggExtra245(cw,r,ing);\n                if (have > 0 || dirty > 0) kinds++;",
                "int have = Have(cw, j, ing, out int dirty);\n                int need = NeedOf(ing, batches);\n                int slack = SlackOf(r, ing, need);", "int have = Have(cw, j, ing, out int dirty) + EggExtra245(cw,r,ing);\n                int need = NeedOf(ing, batches);\n                int slack = SlackOf(r, ing, need);",
            });
            if(edits.Count==0){Debug.Log("[Фило 243.5] Уже установлено.");return;}
            string dir="BaklavaBackups/Eggs_"+DateTime.Now.ToString("yyyyMMdd_HHmmss");
            Directory.CreateDirectory(dir);
            foreach(var e in edits)File.Copy(e.Key,Path.Combine(dir,Path.GetFileName(e.Key)));
            try
            {
                foreach(var e in edits) File.WriteAllText(e.Key,e.Value,new System.Text.UTF8Encoding(true));
            }
            catch
            {
                foreach(var e in edits) File.Copy(Path.Combine(dir,Path.GetFileName(e.Key)),e.Key,true);
                throw;
            }
            Debug.Log("[Фило 243.5] Книга и подсказки обновлены. Копии в "+dir);
            AssetDatabase.Refresh();
        }
    }
}
