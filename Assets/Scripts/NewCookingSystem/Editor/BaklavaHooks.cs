using System;
using System.IO;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
namespace CatCooks.Food
{
    internal static class BaklavaHooks
    {
        public static bool Apply()
        {
            var changes = new Dictionary<string,string>();
            const string mark = "// CatCooks Baklava 243.1";
            void Edit(string file, string[] pairs)
            {
                string s = File.ReadAllText(file);
                if (s.Contains(mark)) return;
                bool cr = s.Contains("\r\n");
                s = s.Replace("\r\n","\n");
                for (int i=0;i<pairs.Length;i+=2)
                {
                    string a = pairs[i];
                    int p=s.IndexOf(a,StringComparison.Ordinal);
                    if(p<0 || p!=s.LastIndexOf(a,StringComparison.Ordinal))
                        throw new InvalidOperationException("Другая версия "+file+" · не найден однозначный фрагмент "+a);
                    s=s.Replace(a,pairs[i+1]);
                }
                s=mark+"\n"+s;
                changes[file]=cr?s.Replace("\n","\r\n"):s;
            }
            Edit("Assets/Scripts/NewCookingSystem/Gnocchi/DoughSheet.cs",new string[]{
                "Custom = 2 }", "Custom = 2, Baklava = 3 }",
                "public static string KindTitle(DoughKind k) =>", "public static string KindTitle(DoughKind k) => k == DoughKind.Baklava ? \"пахлава · фило\" :",
                "else if (k == DoughKind.Pelmeni)", "else if (k == DoughKind.Baklava)\n            {\n                _doughColor = new Color(.995f,.904f,.68f);\n                _lumpy = .024f; _lumpHeight = .0008f;\n                _ballRadius = .36f; _sag = .24f; _maxH = .65f;\n                _maxSlope = 1.45f; _flowRate = .024f;\n                _hammerMin = .06f; _rollMin = .009f;\n                _targetMin = .009f; _targetMax = .015f; _rideMax = .021f;\n                _pieceMin = .18f; _pieceMax = 2.4f;\n                _rollPerPass = .53f; _rollContact = .016f;\n            }\n            else if (k == DoughKind.Pelmeni)",
                "Mathf.Max(0.012f * S, _rollMin * S * 0.5f)", "Mathf.Max((_kind == DoughKind.Baklava ? .004f : .012f) * S, _rollMin * S * .5f)",
                "float bottom = Mathf.Max(0f, l.y);", "float bottom = Mathf.Max(0f, l.y);\n            if (_kind == DoughKind.Baklava && bottom < .05f * S) bottom = 0f;",
                "if (mean > tMax * 1.05f)", "if (_kind == DoughKind.Baklava)\n                text = $\"<b>Фило</b> {L:0.00}×{W:0.00} м · {mean*1000f:0} мм · \" +\n                    (mean > tMax ? \"раскатай катком крест-накрест\" : \"<color=#9BE37A>тонкий лист готов</color>\") + \" · \" + fl;\n            else if (mean > tMax * 1.05f)",
                "public bool PeekScoop(out ushort product, out FoodState state)\n        {", "public bool PeekScoop(out ushort product, out FoodState state)\n        {\n            if (_kind == DoughKind.Baklava) { product = 0; state = FoodState.Kneaded; return false; }",
                "public int ServerScoop(int max, out ushort product, out FoodState state, out byte cook, out byte clean)\n        {", "public int ServerScoop(int max, out ushort product, out FoodState state, out byte cook, out byte clean)\n        {\n            if (_kind == DoughKind.Baklava) { product = 0; state = FoodState.Kneaded; cook = clean = 0; return 0; }",
            });
            Edit("Assets/Scripts/NewCookingSystem/Gnocchi/DoughSheetDump.cs",new string[]{
                "if (t == \"тесто для пельменей\")", "if (t == \"тесто фило\") { kind = DoughKind.Baklava; return true; }\n            if (t == \"тесто для пельменей\")",
                "int have = cw.CountOf(product), per = PortionsPerBall;", "int have = cw.CountOf(product), per = kind == DoughKind.Baklava ? 4 : PortionsPerBall;",
                "int per = PortionsPerBall;", "int per = kind == DoughKind.Baklava ? 4 : PortionsPerBall;",
            });
            Edit("Assets/Scripts/instruments/Измельчительикучки/SledgehammerItem.cs",new string[]{
                "ProductDef def = piece.Def;", "if (piece is CatCooks.Food.BaklavaNut walnut && walnut.Closed)\n            {\n                walnut.ServerHammerHit(point, Vector3.up);\n                RpcImpact(point, new Color(.63f,.36f,.15f), .3f, 1f, 1f);\n                return;\n            }\n            ProductDef def = piece.Def;",
            });
            if(changes.Count==0)return false;
            string dest="BaklavaBackups/"+DateTime.Now.ToString("yyyyMMdd_HHmmss");
            Directory.CreateDirectory(dest);
            foreach(var pair in changes) File.Copy(pair.Key,Path.Combine(dest,Path.GetFileName(pair.Key)));
            try
            {
                foreach(var pair in changes) File.WriteAllText(pair.Key,pair.Value,new System.Text.UTF8Encoding(true));
            }
            catch
            {
                foreach(var pair in changes) File.Copy(Path.Combine(dest,Path.GetFileName(pair.Key)),pair.Key,true);
                throw;
            }
            Debug.Log("[Пахлава] Исходники до установки сохранены в "+dest);
            return true;
        }
    }
}
