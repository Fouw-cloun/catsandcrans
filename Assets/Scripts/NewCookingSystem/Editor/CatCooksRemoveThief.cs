#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CatCooks.Food
{
    /// <summary>
    /// v162: УДАЛИТЬ КОТА-ВОРИШКУ ЦЕЛИКОМ. Одна кнопка:
    ///   1) убирает из открытых сцен все объекты с CatThief / CatThiefAnimator / CatHideSpot (кот и его укрытия);
    ///   2) удаляет папку со скриптами, префабом и анимациями вора и второй префаб в Assets/CatCaper/Thief;
    ///   3) обновляет сетевые префабы FishNet (префаб вора уходит из списка).
    /// На классы вора ссылок нет (только имена строкой) — этот файл компилируется и после удаления вора.
    /// Другие скрипты проекта на вора не ссылаются (проверено по коду: только строка в списке исключений «Физика → Массы»).
    /// </summary>
    public static class CatCooksRemoveThief
    {
        private static readonly string[] Types = { "CatThief", "CatThiefAnimator", "CatHideSpot" };
        private static readonly string[] Folders =
        {
            "Assets/Scripts/shadersbasepart/FurToon/NPC CAT THIN MODEL/Thief",
            "Assets/CatCaper/Thief",
        };

        [MenuItem("CatCooks/Архив/Удаление/Кот-воришка/✖ Удалить кота-воришку совсем (сцена + скрипты + префабы)", priority = 900)]
        public static void Remove()
        {
            if (Application.isPlaying) { EditorUtility.DisplayDialog("Кот-воришка", "Выйди из Play и нажми ещё раз.", "Ок"); return; }
            if (!EditorUtility.DisplayDialog("Кот-воришка",
                    "Удалить кота-воришку совсем?\n\n• объекты кота и укрытий из открытых сцен\n• папку Thief (скрипты, префаб, анимации)\n• Assets/CatCaper/Thief\n\nОтменить можно только из гита.",
                    "Удалить", "Отмена"))
                return;
            var log = new StringBuilder("[Кот-воришка] удаление\n");

            // 1) сцены
            int removed = 0;
            for (int s = 0; s < SceneManager.sceneCount; s++)
            {
                Scene scene = SceneManager.GetSceneAt(s);
                if (!scene.IsValid() || !scene.isLoaded) continue;
                var kill = new List<GameObject>();
                foreach (GameObject root in scene.GetRootGameObjects())
                    foreach (MonoBehaviour mb in root.GetComponentsInChildren<MonoBehaviour>(true))
                    {
                        if (mb == null || System.Array.IndexOf(Types, mb.GetType().Name) < 0) continue;
                        // удаляем верхний объект кота (у укрытия — сам объект)
                        GameObject go = mb.GetType().Name == "CatHideSpot" ? mb.gameObject : TopWithType(mb.transform);
                        if (!kill.Contains(go)) kill.Add(go);
                    }
                // ещё и сломанные экземпляры префаба вора (скрипты уже удалены — Missing Script)
                foreach (GameObject root in scene.GetRootGameObjects())
                    foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                    {
                        GameObject src = PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject);
                        string path = src != null ? AssetDatabase.GetAssetPath(src) : null;
                        if (string.IsNullOrEmpty(path) || !IsThiefPath(path)) continue;
                        GameObject top = PrefabUtility.GetNearestPrefabInstanceRoot(t.gameObject);
                        if (top != null && !kill.Contains(top)) kill.Add(top);
                    }
                foreach (GameObject go in kill)
                {
                    if (go == null) continue;
                    Transform par = go.transform.parent;
                    if (par != null && PrefabUtility.IsPartOfPrefabInstance(par.gameObject))
                    {
                        log.AppendLine($"  ⚠ «{Path(go.transform)}» сидит внутри другого префаба — открой тот префаб и удали руками");
                        continue;
                    }
                    try
                    {
                        string where = Path(go.transform);
                        Undo.DestroyObjectImmediate(go);
                        log.AppendLine($"  ✖ из сцены «{scene.name}»: {where}");
                        removed++;
                    }
                    catch (System.Exception e) { log.AppendLine($"  ⚠ «{Path(go.transform)}» не удалился ({e.Message}) — удали руками"); }
                }
                if (kill.Count > 0) EditorSceneManager.MarkSceneDirty(scene);
            }
            if (removed == 0) log.AppendLine("  в открытых сценах кота-воришки нет");

            // 2) файлы
            foreach (string f in Folders)
            {
                if (!AssetDatabase.IsValidFolder(f)) { log.AppendLine($"  папки нет: {f}"); continue; }
                bool ok = AssetDatabase.DeleteAsset(f);
                log.AppendLine(ok ? $"  ✖ удалена папка {f}" : $"  ⚠ не удалось удалить {f} — удали руками");
            }
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            // 3) FishNet
            if (EditorApplication.ExecuteMenuItem("Tools/Fish-Networking/Utility/Refresh Default Prefabs"))
                log.AppendLine("  ✔ Tools → Fish-Networking → Refresh Default Prefabs — выполнено");
            else log.AppendLine("  ⚠ сделай руками: Tools → Fish-Networking → Utility → Refresh Default Prefabs");

            log.AppendLine("\nСОХРАНИ СЦЕНУ (Ctrl+S). Проект перекомпилируется — красных ошибок про CatThief быть не должно; будут — пришли.");
            Debug.Log(log.ToString());
        }

        private static bool IsThiefPath(string p)
        {
            foreach (string f in Folders) if (p.StartsWith(f + "/")) return true;
            return false;
        }

        /// <summary>Самый верхний предок, на котором ещё есть компонент вора (корень кота).</summary>
        private static GameObject TopWithType(Transform t)
        {
            GameObject best = t.gameObject;
            for (Transform x = t; x != null; x = x.parent)
                foreach (MonoBehaviour mb in x.GetComponents<MonoBehaviour>())
                    if (mb != null && (mb.GetType().Name == "CatThief" || mb.GetType().Name == "CatThiefAnimator")) best = x.gameObject;
            GameObject top = PrefabUtility.GetNearestPrefabInstanceRoot(best);
            return top != null ? top : best;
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
