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
    internal static class FiloHandSetup
    {
        const string Root="Assets/CatCooks/Food/Resources/Baklava";
        const string Rpc=@"[FishNet.Object.ServerRpc]
    private void CmdFilo246(FishNet.Object.NetworkObject tray, UnityEngine.Vector3 from, UnityEngine.Vector3 aim)
    {
        CatCooks.Food.FiloHand.Give(this,tray,from,aim);
    }

    ";
        const string Pick=@"
        if (Hand != null && !Hand.HasItem)
        {
            var filo246 = CatCooks.Food.FiloHand.Aim(this,AimOrigin.position,AimOrigin.forward);
            if (filo246 != null)
            {
                CmdFilo246(filo246.NetworkObject,AimOrigin.position,AimOrigin.forward);
                return;
            }
        }
";
        static string Patch(string s)
        {
            if(s.Contains("CmdFilo246("))return s;
            var ms=Regex.Matches(s,@"(?m)^[ \t]*(private\s+void\s+TryInteract\s*\(\s*\)\s*\{)");
            if(ms.Count!=1)throw new InvalidOperationException("Не найден единственный TryInteract() в PlayerInteractor.cs");
            var m=ms[0].Groups[1];
            return s.Insert(m.Index+m.Length,Pick).Insert(m.Index,Rpc);
        }
        static T Part<T>(GameObject go) where T:Component
        {
            if(go.TryGetComponent<T>(out var c) && c!=null)return c;
            return go.AddComponent<T>();
        }
        static GameObject Build(string key,Material mat,ProductDef def,bool sheet)
        {
            string path=Root+"/"+key+".prefab";
            bool exists=AssetDatabase.LoadAssetAtPath<GameObject>(path)!=null;
            var go=exists?PrefabUtility.LoadPrefabContents(path):new GameObject(key);
            try
            {
                int layer=LayerMask.NameToLayer("Food");if(layer>=0)go.layer=layer;
                var mf=Part<MeshFilter>(go);
                Part<MeshRenderer>(go).sharedMaterial=mat;
                Part<NetworkObject>(go);
                if(sheet)
                {
                    Part<MeshCollider>(go);
                    var ds=Part<DoughSheet>(go);
                    ds.EditorSetup(DS.Find("Мука пшеничная"),DoughKind.Baklava);
                    ds.EditorSetupPieceTemplate();
                }
                else
                {
                    string asset=Root+"/FiloFold.asset";
                    var mesh=AssetDatabase.LoadAssetAtPath<Mesh>(asset);
                    if(mesh==null){mesh=FiloHand.Shape();AssetDatabase.CreateAsset(mesh,asset);}
                    mf.sharedMesh=mesh;
                    var col=Part<SphereCollider>(go);col.radius=.176f;col.center=Vector3.up*.034f;
                    var rb=Part<Rigidbody>(go);rb.mass=.5f;rb.angularDamping=2f;
                    Part<NetworkTransform>(go);
                    var so=new SerializedObject(Part<FoodPiece>(go));
                    so.FindProperty("_product").objectReferenceValue=def;
                    so.FindProperty("_count").intValue=4;
                    so.FindProperty("_startState").intValue=(int)FoodState.Kneaded;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
                var pf=PrefabUtility.SaveAsPrefabAsset(go,path,out bool ok);
                if(!ok || pf==null)throw new InvalidOperationException(path);
                return pf;
            }
            finally{if(exists)PrefabUtility.UnloadPrefabContents(go);else Object.DestroyImmediate(go);}
        }
        [MenuItem("CatCooks/Архив/Разовые установки/Пахлава/1.3. Фило в руки и раскатка")]
        static void Install()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)return;
            var files=Directory.GetFiles("Assets/Scripts","PlayerInteractor.cs",SearchOption.AllDirectories);
            if(files.Length!=1)throw new InvalidOperationException("Нужен один PlayerInteractor.cs в Assets/Scripts");
            string file=files[0],src=File.ReadAllText(file),patched=Patch(src);
            var def=DS.Find("Тесто фило");
            if(def==null)throw new InvalidOperationException("Сначала установи рецепт фило");
            DS.EnsureDir(Root);
            string mp=Root+"/FiloCream.mat";
            var mat=AssetDatabase.LoadAssetAtPath<Material>(mp);
            if(mat==null)
            {
                mat=new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
                mat.color=new Color(.97f,.86f,.67f);
                mat.SetFloat("_Smoothness",.23f);
                AssetDatabase.CreateAsset(mat,mp);
            }
            var hand=Build("FiloPortion",mat,def,false);
            var dump=Object.FindFirstObjectByType<DoughSheetDump>();
            GameObject ball=dump!=null?dump.EditorBallPrefab:null;
            if(ball==null)
            {
                foreach(var ds in Object.FindObjectsByType<DoughSheet>(FindObjectsSortMode.None))
                    if(ds.PiecePrefab!=null){ball=ds.PiecePrefab;break;}
                if(ball==null)ball=Build("FiloSheet",mat,def,true);
                if(dump==null)
                {
                    var g=new GameObject("DoughSheetDump");
                    Undo.RegisterCreatedObjectUndo(g,"Фило");
                    dump=Undo.AddComponent<DoughSheetDump>(g);
                }
                dump.EditorSetup(ball);
                EditorSceneManager.MarkSceneDirty(dump.gameObject.scene);
            }
            if(!ball.TryGetComponent<DoughSheet>(out _) || !ball.TryGetComponent<NetworkObject>(out var net))
                throw new InvalidOperationException("Проверь Ball Prefab на DoughSheetDump");
            foreach(var m in Object.FindObjectsByType<NetworkManager>(FindObjectsInactive.Include,FindObjectsSortMode.None))
                if(m.SpawnablePrefabs is SinglePrefabObjects list)
                {
                    list.AddObject(hand.GetComponent<NetworkObject>(),checkForDuplicates:true,initializeAdded:false);
                    list.AddObject(net,checkForDuplicates:true,initializeAdded:false);
                    EditorUtility.SetDirty(list);
                }
            AssetDatabase.SaveAssets();
            EditorApplication.ExecuteMenuItem("Tools/Fish-Networking/Utility/Refresh Default Prefabs");
            if(patched!=src)
            {
                string backup="BaklavaBackups/Hand_"+DateTime.Now.ToString("yyyyMMdd_HHmmss");
                Directory.CreateDirectory(backup);
                File.Copy(file,backup+"/PlayerInteractor.cs");
                File.WriteAllText(file,patched,new UTF8Encoding(true));
            }
            AssetDatabase.Refresh();
            Debug.Log("[Фило] Сохрани сцену. F по тесту → G над подстилкой → каток.");
        }
    }
}
