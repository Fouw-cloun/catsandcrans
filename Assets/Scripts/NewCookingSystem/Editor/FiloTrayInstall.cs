using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
namespace CatCooks.Food
{
    internal static class FiloTrayInstall
    {
        [MenuItem("CatCooks/Архив/Разовые установки/Пахлава/1.1. Замес в корыте и подсказки")]
        static void Run()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode){ Debug.LogWarning("Выйди из Play Mode");return; }
            const string tag="// CatCooks 243.4 FiloTray";
            var edits=new Dictionary<string,string>();
            void Patch(string key,string[] pairs)
            {
                string path="Assets/Scripts/NewCookingSystem/"+(key=="Cookware"?"":"Recipes/")+key+".cs";
                if(!File.Exists(path)) throw new FileNotFoundException(path);
                string raw=File.ReadAllText(path);
                if(raw.Contains(tag))return;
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
                "if (ties.Count == 0) return null;", "if(cw.IsBankaTray) ties.RemoveAll(IsFilo243);\n            if (ties.Count == 0) return null;",
                "cands.Sort((a, b) =>\n            {", "if(cw.IsBankaTray && j.Recipe == null) cands.RemoveAll(x=>IsFilo243(x.r));\n            cands.Sort((a, b) =>\n            {\n                if(cw.IsBankaTray && a.kinds==b.kinds)\n                {\n                    bool ra=CheckIngredients(cw,j,a.r,out _,out _,out _);\n                    bool rb=CheckIngredients(cw,j,b.r,out _,out _,out _);\n                    if(ra!=rb)return ra?-1:1;\n                }",
                "batches = r.BatchesFor(cw, baseHave);", "batches = IsFilo243(r) ? FiloBatches243(baseHave) : r.BatchesFor(cw, baseHave);",
                "if (baseHave < need)", "if (IsFilo243(r))\n                    {\n                        if (baseHave < 5*batches || baseHave > 7*batches)\n                            sb.Append($\"Вода: {baseHave} порц., нужно {5*batches}–{7*batches}; \");\n                    }\n                    else if (baseHave < need)",
                "string bestWhy = null;", "CookRecipeDef filo243 = kind == CookStepKind.Mix ? FiloChoice243(cw,j,true) : null;\n                string bestWhy = null;",
                "if (CheckIngredients(cw, j, r, out int batches, out float score, out string why))", "if (filo243 != null && r != filo243) continue;\n                    if (CheckIngredients(cw, j, r, out int batches, out float score, out string why))",
                "CookStepKind pick = kinds[0];", "if (System.Array.IndexOf(kinds,CookStepKind.Mix)>=0 && FiloChoice243(cw,j,true)!=null)\n                return ServerProcess(cw,CookStepKind.Mix,seconds);\n            CookStepKind pick = kinds[0];",
                "var cands = new List<(CookRecipeDef r, int kinds, int exact)>();", "var filo243 = FiloChoice243(cw,j,false);\n            if (filo243 != null && max > 0)\n            {\n                res.Add(Tip(cw,j,filo243,4));\n                return res;\n            }\n            var cands = new List<(CookRecipeDef r, int kinds, int exact)>();",
                "v.Batches = batches; v.Running = running;", "if (IsFilo243(r) && !running) batches=FiloBatches243(baseHave);\n            v.Batches = batches; v.Running = running;",
                "return v;\n        }\n\n        public static string StepTool", "if (IsFilo243(r)) FiloTip243(cw,j,r,v);\n            return v;\n        }\n\n        public static string StepTool",
                "var ties = new List<CookRecipeDef>();", "var filo243 = FiloChoice243(cw,j,false);\n            if (filo243 != null) return \"Тесто фило · \" + Tip(cw,j,filo243,4).NextAction;\n            var ties = new List<CookRecipeDef>();",
            });
            Patch("CookwareAnalyzerHud", new string[] {
                "CookwareJournal j = CookwareJournal.Peek(cw);", "string filo243 = CookRecipeBook.FiloTray243(cw);\n            if (!string.IsNullOrEmpty(filo243)) return sb.AppendLine(filo243).ToString();\n            CookwareJournal j = cw.IsBankaTray ? CookwareJournal.Of(cw) : CookwareJournal.Peek(cw);\n            if(cw.IsBankaTray && j != null) j.Sync();",
            });
            Patch("Cookware", new string[] {
                "if (IsLiquidHere(product, pdef, state) || DoughSheetDump.ServerTryDump(this, product, state, count, rim, outward))", "if (pdef != null && pdef.Title == \"Тесто фило\" && DoughSheetDump.IsSheetDough(product,state,out _))\n            {\n                if (!DoughSheetDump.ServerTryDump(this,product,state,count,rim,outward))\n                    ServerAddPinch(product,state,count,cook,false);\n                return;\n            }\n            if (IsLiquidHere(product, pdef, state) || DoughSheetDump.ServerTryDump(this, product, state, count, rim, outward))",
            });
            if(edits.Count==0){Debug.Log("[Фило 243.4] Уже установлено.");return;}
            string dir="BaklavaBackups/Filo_"+DateTime.Now.ToString("yyyyMMdd_HHmmss");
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
            Debug.Log("[Фило 243.4] Книга и подсказки обновлены. Копии в "+dir);
            AssetDatabase.Refresh();
        }
    }
}
