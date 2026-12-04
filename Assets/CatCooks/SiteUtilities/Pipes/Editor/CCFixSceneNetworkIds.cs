#if UNITY_EDITOR
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using FishNet.Object;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CatCooks.SiteTools
{
    /// <summary>
    /// v160: СЕТЕВЫЕ ID ОБЪЕКТОВ СЦЕНЫ. Арматура труб (переключатель, ревизионный люк — «Арматура линии 1/2/3»), выходы для шланга
    /// и всё, что меню собирают прямо в сцене, получают Network Object через AddComponent. FishNet ставит им Scene Id сам, но
    /// не чаще раза в 0,25 с — при пакетной сборке (восстановил трубы) часть объектов остаётся с Scene Id = 0.
    /// В игре такой объект пишет «is expected to be initialized but was not» и НЕ СПАВНИТСЯ (вентили, люки не работают).
    ///
    /// Меню находит такие объекты во всех открытых сценах и раздаёт им Scene Id тем же расчётом, что FishNet
    /// (Reserialize NetworkObjects → Scenes), и пишет, кого починило. Потом — сохранить сцену.
    /// </summary>
    public static class CCFixSceneNetworkIds
    {
        [MenuItem("CatCooks/Строительные сети/Починить сетевые ID в сцене (Арматура линии, выходы для шланга)", priority = 200)]
        public static void Fix()
        {
            if (Application.isPlaying) { EditorUtility.DisplayDialog("Сетевые ID", "Выйди из Play и нажми ещё раз.", "Ок"); return; }
            var log = new StringBuilder("[Сеть] Scene Id у сетевых объектов сцены\n");
            MethodInfo create = typeof(NetworkObject).GetMethod("CreateSceneId", BindingFlags.NonPublic | BindingFlags.Static, null,
                                                                new[] { typeof(Scene), typeof(bool), typeof(int).MakeByRefType() }, null);
            int fixedTotal = 0;
            for (int s = 0; s < SceneManager.sceneCount; s++)
            {
                Scene scene = SceneManager.GetSceneAt(s);
                if (!scene.IsValid() || !scene.isLoaded) continue;
                List<NetworkObject> missing = Missing(scene);
                if (missing.Count == 0) { log.AppendLine($"  ✔ «{scene.name}»: у всех есть Scene Id"); continue; }
                log.AppendLine($"  «{scene.name}»: без Scene Id {missing.Count}:");
                for (int i = 0; i < missing.Count && i < 40; i++) log.AppendLine($"    • {Path(missing[i].transform)}");
                if (missing.Count > 40) log.AppendLine($"    … и ещё {missing.Count - 40}");
                if (create == null)
                {
                    log.AppendLine("  ✖ не нашёл в FishNet NetworkObject.CreateSceneId — сделай руками: Tools → Fish-Networking → Utility → " +
                                   "Reserialize NetworkObjects, галка Scenes (и Prefabs) → Reserialize, потом сохрани сцену");
                    continue;
                }
                object[] args = { scene, false, 0 };
                create.Invoke(null, args);
                int changed = (int)args[2];
                int still = Missing(scene).Count;
                fixedTotal += changed;
                EditorSceneManager.MarkSceneDirty(scene);
                log.AppendLine(still == 0 ? $"  ✔ раздал Scene Id: {changed} — СОХРАНИ СЦЕНУ"
                                          : $"  ⚠ раздал {changed}, всё ещё без Scene Id {still} — Tools → Fish-Networking → Utility → Reserialize NetworkObjects (Scenes)");
            }
            log.AppendLine(fixedTotal > 0 ? "\nГотово. Сохрани сцену (Ctrl+S) и запускай Play." : "\nЧинить нечего.");
            Debug.Log(log.ToString());
        }

        /// <summary>Сетевые объекты сцены без Scene Id (не префабы, не в режиме префаба).</summary>
        private static List<NetworkObject> Missing(Scene scene)
        {
            var res = new List<NetworkObject>();
            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (NetworkObject no in root.GetComponentsInChildren<NetworkObject>(true))
                    if (no != null && !no.IsSceneObject && !EditorUtility.IsPersistent(no)) res.Add(no);
            return res;
        }

        private static string Path(Transform t)
        {
            string p = t.name;
            for (Transform x = t.parent; x != null && p.Length < 160; x = x.parent) p = x.name + "/" + p;
            return p;
        }
    }
}
#endif
