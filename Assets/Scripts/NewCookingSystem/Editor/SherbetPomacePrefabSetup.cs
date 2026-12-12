#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using CatCooks.Food.Tools;
using FishNet.Managing;
using FishNet.Managing.Object;
using FishNet.Object;
using UnityEditor;
using UnityEngine;

namespace CatCooks.Food
{
    internal static class SherbetPomacePrefabSetup
    {
        internal static void Install(StringBuilder log)
        {
            var paths = new HashSet<string>();
            void Register(FoodHeap heap)
            {
                if (heap == null) return;
                string path = AssetDatabase.GetAssetPath(heap);
                if (path.EndsWith(".prefab", System.StringComparison.OrdinalIgnoreCase)) paths.Add(path);
            }

            Register(FoodSubstanceTable.Instance?.FloorHeapPrefab);
            foreach (Cookware vessel in Object.FindObjectsByType<Cookware>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                Register(vessel.SpillHeapPrefab);
            foreach (ScoopItem scoop in Object.FindObjectsByType<ScoopItem>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                Register(new SerializedObject(scoop).FindProperty("_heapPrefab")?.objectReferenceValue as FoodHeap);
            foreach (NetworkManager manager in Object.FindObjectsByType<NetworkManager>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (manager.SpawnablePrefabs is SinglePrefabObjects catalog)
                    foreach (NetworkObject prefab in catalog.Prefabs)
                        if (prefab != null) Register(prefab.GetComponentInChildren<FoodHeap>(true));

            foreach (string token in new[] { "cubes", "freepotato", "pure", "truha", "FoodHeap" })
                foreach (string guid in AssetDatabase.FindAssets(token + " t:Prefab"))
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                    if (prefab != null) Register(prefab.GetComponentInChildren<FoodHeap>(true));
                }

            int count = 0;
            foreach (string path in paths)
            {
                GameObject prefab = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    bool dirty = false;
                    foreach (FoodHeap heap in prefab.GetComponentsInChildren<FoodHeap>(true))
                    {
                        if (heap.GetComponent<SherbetPomaceHeapLook>() != null) continue;
                        heap.gameObject.AddComponent<SherbetPomaceHeapLook>();
                        dirty = true;
                        count++;
                    }
                    if (dirty)
                    {
                        PrefabUtility.SaveAsPrefabAsset(prefab, path, out bool saved);
                        if (!saved) Debug.LogWarning("[Шербет] Не удалось сохранить вид корок в " + path);
                    }
                }
                finally { PrefabUtility.UnloadPrefabContents(prefab); }
            }

            if (paths.Count > 0) log.AppendLine($"Корки граната подключены к кучкам: префабов {paths.Count}, обновлено {count}.");
            else Debug.LogWarning("[Шербет] Нет префаба напольной кучки. Установи вид корок из игровой сцены с мастерком.");
        }
    }
}
#endif
