#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// v168: РОВНЫЙ СРЕЗ — Read/Write моделям того, что режется слайсами (Food Whole Slicer: лук, лимон, шея…).
    /// Срез считается из вершин модели в игре, а Unity отдаёт вершины только моделям с галкой Read/Write.
    /// Без неё слайсер режет по-старому — сжатием. Меню находит все префабы со слайсером, все меши в них
    /// (и «чищеный» меш, который ставит Food State Visual) и включает Read/Write у их моделей.
    /// </summary>
    public static class CatCooksSlicerReadWrite
    {
        [MenuItem("CatCooks/Кухня/Овощи/Ровный срез: Read-Write моделям слайсеров (лук, лимон…)", priority = 60)]
        public static void Run()
        {
            var log = new StringBuilder("[Слайсы] Read/Write моделям слайсеров\n");
            var paths = new HashSet<string>();
            int prefabs = 0;
            foreach (string g in AssetDatabase.FindAssets("t:Prefab"))
            {
                string pp = AssetDatabase.GUIDToAssetPath(g);
                GameObject pf = AssetDatabase.LoadAssetAtPath<GameObject>(pp);
                if (pf == null || pf.GetComponentInChildren<FoodWholeSlicer>(true) == null) continue;
                prefabs++;
                foreach (Component c in pf.GetComponentsInChildren<Component>(true))
                {
                    if (c == null) continue;
                    if (c is MeshFilter mf && mf.sharedMesh != null) Add(mf.sharedMesh, paths);
                    var so = new SerializedObject(c);
                    SerializedProperty it = so.GetIterator();
                    while (it.Next(true))
                        if (it.propertyType == SerializedPropertyType.ObjectReference && it.objectReferenceValue is Mesh m) Add(m, paths);
                }
            }
            int changed = 0;
            foreach (string p in paths)
            {
                if (AssetImporter.GetAtPath(p) is ModelImporter mi)
                {
                    if (mi.isReadable) { log.AppendLine($"  ✔ уже: {p}"); continue; }
                    mi.isReadable = true;
                    mi.SaveAndReimport();
                    changed++;
                    log.AppendLine($"  ＋ Read/Write: {p}");
                }
            }
            log.AppendLine($"Префабов со слайсером: {prefabs}, моделей: {paths.Count}, включено сейчас: {changed}." +
                           (changed > 0 ? " Срез теперь ровный (кольца на срезе), без сжатия." : ""));
            Debug.Log(log.ToString());
        }

        private static void Add(Mesh m, HashSet<string> paths)
        {
            string p = AssetDatabase.GetAssetPath(m);
            if (string.IsNullOrEmpty(p) || p.EndsWith(".asset")) return;            // меши из кода (.asset) и так читаются
            paths.Add(p);
        }
    }
}
#endif
