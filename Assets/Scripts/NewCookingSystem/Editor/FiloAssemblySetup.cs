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
    internal static class FiloAssemblySetup
    {
        const string Root="Assets/CatCooks/Food/Resources/Baklava";

        const string Mark="// CatCooks filo 247";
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
            var backup="BaklavaBackups/Layers_"+DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
            Directory.CreateDirectory(backup);
            foreach(var pair in edits)File.Copy(pair.Key,backup+"/"+Path.GetFileName(pair.Key));
            try{foreach(var pair in edits)File.WriteAllText(pair.Key,pair.Value,new UTF8Encoding(true));}
            catch{foreach(var p in originals.Keys)File.Copy(backup+"/"+Path.GetFileName(p),p,true);throw;}
        }
        static void PrepareAll()
        {
            originals.Clear();edits.Clear();
            Prepare("DoughSheetDump",src=>{
                src=Once(src,@"(int have = cw.CountOf\(product\), per = [^;]+;)","$1\n            // CatCooks filo 247\n            if(kind==DoughKind.Baklava)per=255;");
                return Once(src,@"(int per = kind == DoughKind.Baklava [^;]+;)","$1\n            if(kind==DoughKind.Baklava)per=255;");});
            Prepare("PlayerInteractor",src=>{
                src=Once(src,@"(\bclass\s+PlayerInteractor\s*:\s*[\w., \t]+)([^\n{]*\s*\{)","$1$2\n    // CatCooks filo 247\n    private float _nextFilo247;\n    [FishNet.Object.ServerRpc]\n    private void CmdLayers247(UnityEngine.Vector3 from,UnityEngine.Vector3 aim,bool drop,bool repeat)\n    {\n        CatCooks.Food.FiloLayers.Act(this,from,aim,true,drop,repeat);\n    }\n    private bool ReadLayers247()\n    {\n        bool f=Input.GetKeyDown(KeyCode.F),g=Input.GetKeyDown(KeyCode.G);\n        if(!f && !g && Time.unscaledTime<_nextFilo247)return false;\n        _nextFilo247=Time.unscaledTime+.085f;\n        bool repeat=!f && !g && Input.GetKey(KeyCode.F);\n        var origin247=AimOrigin;\n        if(!CatCooks.Food.FiloLayers.Act(this,origin247.position,origin247.forward,false,g,repeat))return false;\n        if(f || g || repeat)CmdLayers247(origin247.position,origin247.forward,g,repeat);\n        return f || g || repeat;\n    }\n");
                src=Once(src,@"(^[ \t]*if\s*\(Input.GetKeyDown\(KeyCode.F\)\)\s*TryInteract\(\);)","        if(ReadLayers247())return;\n$1");
                src=Once(src,@"(private\s+void\s+OnGUI\s*\(\s*\)\s*\{)","$1\n        if(IsOwner && !UiModal.AnyOpen)CatCooks.Food.FiloLayers.Gui();");
                return src;});
            Prepare("DoughSheet",src=>{
                src=Once(src,@"(\bclass\s+DoughSheet\s*:\s*[\w., \t]+)([^\n{]*\s*\{)","$1, CatCooks.Food.IFiloRoll$2\n    // CatCooks filo 247\n        public int Amount247 {get;set;}\n        public bool Thin247 => _kind==DoughKind.Baklava && _h!=null && CoreThickness(out int cells)<=_targetMax*S && cells>0;\n");
                src=Once(src,@"(public void ServerPresetBall\([^)]*\)\s*\{)","$1\n            Amount247=portions;");
                src=Once(src,@"(if\s*\(!ServerDropLump\(world, v\)\) return false;)","$1\n            if(_kind==DoughKind.Baklava)Amount247+=portions;");
                src=Once(src,@"(public bool ServerSpatulaHit\([^)]*\)\s*\{)","$1\n            if(_kind==DoughKind.Baklava){why=\"Подними раскатанный лист через F\";return false;}");
                return src;});
            Prepare("BakeTray",src=>{
                src=Once(src,@"(\bclass\s+BakeTray\s*:\s*[\w., \t]+)([^\n{]*\s*\{)","$1, CatCooks.Food.IFiloPan$2\n    // CatCooks filo 247\n        private readonly FishNet.Object.Synchronizing.SyncVar<int> _filo247=new FishNet.Object.Synchronizing.SyncVar<int>(0);\n        public int Layers247 {get=>_filo247.Value;set=>_filo247.Value=value;}\n");
                src=Once(src,@"(private void Update\(\)\s*\{)","$1\n            CatCooks.Food.FiloPanView.Show(this,Layers247);\n            if(Layers247!=0)return;");
                return src;});
            Prepare("ScoopItem",src=>{
                src=Once(src,@"(\bclass\s+ScoopItem\s*:\s*[\w., \t]+)([^\n{]*\s*\{)","$1, CatCooks.Food.IFiloLoad$2\n    // CatCooks filo 247\n        public bool Fill247(ushort id)\n        {\n            if(!IsServerInitialized || !IsEmpty || id==0)return false;\n            Load(id,CatCooks.Food.FoodState.Raw,1,0,100);return true;\n        }\n        public bool Spend247(ushort id)\n        {\n            if(!IsServerInitialized || _loadProduct.Value!=id || _loadCount.Value<1)return false;\n            _loadCount.Value=(byte)(_loadCount.Value-1);return true;\n        }\n");
                return src;});
        }
        static NetworkObject MakeLift(ProductDef dough,ProductDef mix,Material mat)
        {
            string model=Root+"/FiloSheetHeld.asset",file=Root+"/FiloLift.prefab";
            Mesh mesh=AssetDatabase.LoadAssetAtPath<Mesh>(model);
            if(mesh==null){mesh=FiloLift.Sheet();AssetDatabase.CreateAsset(mesh,model);}
            bool exists=AssetDatabase.LoadAssetAtPath<GameObject>(file)!=null;
            var go=exists?PrefabUtility.LoadPrefabContents(file):new GameObject("FiloLift");
            try
            {
                T Part<T>() where T:Component
                {
                    if(go.TryGetComponent<T>(out var c) && c!=null)return c;
                    return go.AddComponent<T>();
                }
                int layer=LayerMask.NameToLayer("Food");if(layer>=0)go.layer=layer;
                Part<MeshFilter>().sharedMesh=mesh;Part<MeshRenderer>().sharedMaterial=mat;
                var box=Part<BoxCollider>();box.size=new Vector3(.82f,.095f,.58f);box.center=Vector3.down*.05f;
                var rb=Part<Rigidbody>();rb.mass=.55f;rb.angularDamping=3;
                rb.collisionDetectionMode=CollisionDetectionMode.ContinuousSpeculative;
                Part<NetworkObject>();Part<NetworkTransform>();
                var item=Part<FiloLift>();item.Dough=dough;item.Filling=mix;
                var result=PrefabUtility.SaveAsPrefabAsset(go,file,out bool ok);
                if(!ok || result==null)throw new InvalidOperationException(file);
                return result.GetComponent<NetworkObject>();
            }
            finally{if(exists)PrefabUtility.UnloadPrefabContents(go);else Object.DestroyImmediate(go);}
        }
        [MenuItem("CatCooks/Архив/Разовые установки/Пахлава/2. Лист, форма, начинка и ромбы")]
        static void Install()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)return;
            PrepareAll();
            var dough=DS.Find("Тесто фило");
            var nut=DS.Find("Ядро фисташки");
            var mat=AssetDatabase.LoadAssetAtPath<Material>(Root+"/FiloCream.mat");
            if(dough==null || nut==null || mat==null || Resources.Load<GameObject>(FiloHand.Path)==null)
                throw new InvalidOperationException("Сначала выполни шаг 1.3 в игровой сцене");
            var dbs=Object.FindObjectsByType<FoodDatabase>(FindObjectsInactive.Include,FindObjectsSortMode.None);
            if(dbs.Length==0)throw new InvalidOperationException("Открой игровую сцену с FoodDatabase");
            ushort next=checked((ushort)(DS.MaxId()+1));
            var mix=DS.Ensure("Ореховая начинка пахлавы",nut.Group,new Color(.65f,.73f,.23f),.14f,true,DS.ProductsDir(),ref next,new StringBuilder());
            if(mix==null)throw new InvalidOperationException("Нет группы для начинки");
            var net=MakeLift(dough,mix,mat);
            foreach(var db in dbs)
            {
                Undo.RecordObject(db,"Начинка пахлавы");db.CollectFromProject();
                EditorUtility.SetDirty(db);EditorSceneManager.MarkSceneDirty(db.gameObject.scene);
            }
            foreach(var m in Object.FindObjectsByType<NetworkManager>(FindObjectsInactive.Include,FindObjectsSortMode.None))
                if(m.SpawnablePrefabs is SinglePrefabObjects list)
                {
                    list.AddObject(net,checkForDuplicates:true,initializeAdded:false);
                    EditorUtility.SetDirty(list);
                }
            AssetDatabase.SaveAssets();
            EditorApplication.ExecuteMenuItem("Tools/Fish-Networking/Utility/Refresh Default Prefabs");
            Commit();
            AssetDatabase.Refresh();
            Debug.Log("[Пахлава] Сохрани сцену. F забрать ком → G на подстилку → каток → F поднять → G в опалубку.");
        }
    }
}
