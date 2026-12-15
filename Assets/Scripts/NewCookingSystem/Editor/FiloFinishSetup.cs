using System;
using System.Collections.Generic;
using System.Text;
using CatCooks.Food.Supply;
using FishNet.Component.Transforming;
using FishNet.Managing;
using FishNet.Managing.Object;
using FishNet.Object;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object=UnityEngine.Object;
using DS=CatCooks.Food.CatCooksDessertSetup;
using System.IO;
using System.Text.RegularExpressions;

namespace CatCooks.Food
{
    internal static class FiloFinishSetup
    {
        const string Root="Assets/CatCooks/Food/Resources/Baklava";

        const string Mark="// CatCooks finish 249";
        static string Once(string src,string regex,string value)
        {
            var matches=Regex.Matches(src,regex,RegexOptions.Multiline);
            if(matches.Count!=1)throw new InvalidOperationException("Фило · не найден единственный фрагмент "+regex);
            var m=matches[0];
            return src.Remove(m.Index,m.Length).Insert(m.Index,m.Result(value));
        }
        static readonly Dictionary<string,string> originals=new Dictionary<string,string>();
        static readonly Dictionary<string,string> edits=new Dictionary<string,string>();
        static void Prepare(string file,Func<string,string> apply)
        {
            var paths=Directory.GetFiles("Assets/Scripts",file+".cs",SearchOption.AllDirectories);
            if(paths.Length!=1)throw new InvalidOperationException("Нужен один "+file+".cs");
            string p=paths[0],src=File.ReadAllText(p);
            if(src.Contains(Mark))return;
            originals[p]=src;edits[p]=apply(src);
        }
        static void Commit()
        {
            if(edits.Count==0)return;
            var backup="BaklavaBackups/Finish_"+DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
            Directory.CreateDirectory(backup);
            foreach(var pair in edits)File.Copy(pair.Key,backup+"/"+Path.GetFileName(pair.Key));
            try{foreach(var pair in edits)File.WriteAllText(pair.Key,pair.Value,new UTF8Encoding(true));}
            catch{foreach(var p in originals.Keys)File.Copy(backup+"/"+Path.GetFileName(p),p,true);throw;}
        }

        [MenuItem("CatCooks/Архив/Разовые установки/Пахлава/3. Выпечка, сироп и сервировка")]
        static void Install()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)return;
            originals.Clear();edits.Clear();
            Prepare("BakeTray",src=>{
                src=Once(src,@"(private\s+void\s+Update\s*\(\s*\))","private float _finishFraction249;\n        private void Update()\n        // CatCooks finish 249\n");
                src=Once(src,@"(CatCooks\.Food\.FiloPanView\.Show\(this,\s*Layers247\);)","if(base.IsServerInitialized && Layers247!=0)\n            {\n                _heating=FiloFinish.Tick(this,FindOven(),ref _finishFraction249);\n            }\n            $1");
                src=Once(src,@"(DrawBakeHud\(\);)","if(Layers247==0)DrawBakeHud(); else if(FiloFinish.Active(Layers247))FiloFinish.OvenHud(this,Layers247);");
                return src;});
            Prepare("ScoopItem",src=>{
                src=Once(src,@"(Load\(id,CatCooks\.Food\.FoodState\.Raw,1,0,100\);return true;)","Load(id,CatCooks.Food.FiloFinish.State(id),1,0,100);return true;\n        // CatCooks finish 249\n");
                src=Once(src,@"(private\s+void\s+RefreshBlade\s*\(\s*\)\s*\{)","$1\n            if(_blade!=null && CatCooks.Food.FiloFinish.Blade(_blade,_loadProduct.Value,_loadCount.Value))\n            {\n                ShowBladePiece(null);\n                if(_bladeHeap!=null)_bladeHeap.Show(0,Color.white,0);\n                return;\n            }");
                return src;});
            Prepare("DessertPlate",src=>{
                src=Once(src,@"(public bool IsDone\s*=>\s*[^;]+;)","public bool HasBaklava249 => FiloFinish.OnPlate(_cw);\n        $1\n        // CatCooks finish 249\n");
                src=Once(src,@"(public bool IsDone\s*=>\s*)","$1HasBaklava249 || ");
                src=Once(src,@"(public float Ready01\s*=>\s*)","$1HasBaklava249 ? 1f : ");
                src=Once(src,@"(private void OnContents\(\)\s*\{)","$1\n            FiloServingView.Single(_anchor,HasBaklava249,Mathf.Clamp(_spongeSize.x,.24f,.72f));");
                src=Once(src,@"(private string Stage\(out float bar, out Color col\)\s*\{)","$1\n            if(HasBaklava249){bar=1f;col=new Color(1f,.75f,.2f);return \"★ ГОТОВО — Пахлава\";}");
                return src;});

            var dbs=Object.FindObjectsByType<FoodDatabase>(FindObjectsInactive.Include,FindObjectsSortMode.None);
            if(dbs.Length==0)throw new InvalidOperationException("Открой игровую сцену с FoodDatabase");
            DS.EnsureDir(Root);
            string gp=Root+"/ReadyBaklavaGroup.asset";
            var group=AssetDatabase.LoadAssetAtPath<FoodGroupDef>(gp);
            if(group==null)
            {
                group=ScriptableObject.CreateInstance<FoodGroupDef>();
                group.Title="Готовая пахлава";group.StartState=FoodState.Ready;
                AssetDatabase.CreateAsset(group,gp);
            }
            ushort id=checked((ushort)(DS.MaxId()+1));
            var log=new StringBuilder();
            var sweet=DS.Ensure("Пахлава",group,new Color(.96f,.63f,.17f),.28f,true,Root,ref id,log);
            var syrup=DS.Ensure("Медовый сироп для пахлавы",group,new Color(1f,.55f,.08f),.14f,true,Root,ref id,log);
            if(sweet==null || syrup==null || sweet.Id==syrup.Id)throw new InvalidOperationException("Проверь ProductDef пахлавы и сиропа");
            string cfgPath=Root+"/FiloProducts.asset";
            var cfg=AssetDatabase.LoadAssetAtPath<FiloProducts>(cfgPath);
            if(cfg==null){cfg=ScriptableObject.CreateInstance<FiloProducts>();AssetDatabase.CreateAsset(cfg,cfgPath);}
            cfg.Sweet=sweet;cfg.Syrup=syrup;EditorUtility.SetDirty(cfg);
            foreach(var db in dbs)
            {
                Undo.RecordObject(db,"Пахлава · подача");db.CollectFromProject();
                EditorUtility.SetDirty(db);EditorSceneManager.MarkSceneDirty(db.gameObject.scene);
            }
            AssetDatabase.SaveAssets();Commit();AssetDatabase.Refresh();
            Debug.Log("[Пахлава] Шаг 3 установлен. Сохрани сцену. Пахлава #"+sweet.Id+", сироп #"+syrup.Id);
            if(Object.FindObjectsByType<DessertPlate>(FindObjectsInactive.Include,FindObjectsSortMode.None).Length==0)
                Debug.LogWarning("[Пахлава] В открытой сцене нет DessertPlate. Для подачи поставь десертную тарелку Аляски.");
        }
    }
}
