#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using FishNet.Object;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CatCooks.Crews.Editor
{
    /// <summary>
    /// v150. Общее для меню новых бригад (14–19): создать бригаду с котами (повторный запуск — пересобрать на том же месте,
    /// точки сохраняются), копии моделей проекта «только вид» для реквизита, инструменты в набор котов.
    /// </summary>
    public static partial class CCCrewSetup
    {
        private const string PropsFolder = "Assets/CatCooks/Crews/Generated/Реквизит бригад";

        /// <summary>Где ставить новую бригаду: выделенный объект → центр вида сцены → у дома. roof — на крышу дома (рядом с монтажом).</summary>
        private static Vector3 TeamSpot(bool roof, Vector3 roofShift, StringBuilder log)
        {
            if (roof)
            {
                CCHouseBuild site = UnityEngine.Object.FindFirstObjectByType<CCHouseBuild>(FindObjectsInactive.Include);
                if (site != null && site.House != null)
                {
                    CCArena.Spots a = CCArena.Find(site.House);
                    if (a.Ok)
                    {
                        Vector3 p = a.Rest + roofShift;
                        if (CCArena.NearestOpenRoof(site.House, a.Floor, p, out Vector3 open)) p = open;
                        log.AppendLine("  место: крыша дома (у монтажа) " + p.ToString("F1"));
                        return p;
                    }
                }
            }
            if (Selection.activeTransform != null)
            {
                log.AppendLine("  место: у выделенного «" + Selection.activeTransform.name + "»");
                return Selection.activeTransform.position;
            }
            SceneView sv = SceneView.lastActiveSceneView;
            if (sv != null)
            {
                Vector3 p = sv.pivot;
                p.y = Ground(p, p.y);
                log.AppendLine("  место: центр вида сцены " + p.ToString("F1") + " (передвинь объект бригады, куда нужно)");
                return p;
            }
            return Vector3.zero;
        }

        /// <summary>Создать (или пересобрать) бригаду типа T с котами. Старая такая же — удаляется, место и точки — сохраняются.</summary>
        private static T MakeTeam<T>(string goName, string teamName, string[] catNames, Vector3 at, int hat, StringBuilder log, out bool rebuilt) where T : CCCrewTeam
        {
            rebuilt = false;
            var scene = EditorSceneManager.GetActiveScene();
            List<Vector3> keepPoints = null;
            Quaternion keepRot = Quaternion.identity;
            Vector3 keepSize = Vector3.zero;
            foreach (T old in UnityEngine.Object.FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (old == null) continue;
                at = old.transform.position; keepRot = old.transform.rotation; keepSize = old.ZoneSize;
                keepPoints = new List<Vector3>(old.Points);
                scene = old.gameObject.scene;
                var roots = new HashSet<GameObject>();
                foreach (CCCrewCat oc in old.Cats)
                    if (oc != null && oc.transform.parent != null && oc.transform.parent.name.StartsWith("Коты: ")) roots.Add(oc.transform.parent.gameObject);
                foreach (GameObject rg in roots) if (rg != null) Undo.DestroyObjectImmediate(rg);
                Undo.DestroyObjectImmediate(old.gameObject);
                rebuilt = true;
            }
            GameObject g = New(goName, null, at, scene);
            g.transform.rotation = keepRot;
            Undo.AddComponent<NetworkObject>(g);
            T team = Undo.AddComponent<T>(g);
            team.TeamName = teamName;
            team.HatColor = hat;
            if (keepPoints != null) { team.Points = keepPoints; team.ZoneSize = keepSize; }
            // коты — отдельной группой рядом (не внутри сетевого объекта бригады: так проще FishNet)
            Transform catsRoot = New("Коты: " + teamName, null, at, scene).transform;
            GameObject model = FindCatModel(log);
            CCCrewBoss boss = UnityEngine.Object.FindFirstObjectByType<CCCrewBoss>(FindObjectsInactive.Include);
            s_matLogged = false;
            s_buildMat = boss != null && boss.CatMaterial != null ? boss.CatMaterial : PickCatMaterial(model);
            try
            {
                for (int i = 0; i < catNames.Length; i++)
                    team.Cats.Add(Cat(catsRoot, model, catNames[i], CatSpot(at, i, catNames.Length)));
            }
            finally { s_buildMat = null; }
            EditorUtility.SetDirty(team);
            log.AppendLine(rebuilt ? $"  бригада «{teamName}» пересобрана на прежнем месте (точки сохранены)" : $"  бригада «{teamName}»: котов {catNames.Length}");
            return team;
        }

        /// <summary>Модель проекта → копия «только вид» (размер: длинная сторона = size, м) → реквизит бригады.</summary>
        private static void TeamModel(CCCrewTeam team, CCTeamProp kind, string assetPath, float size, bool standing, StringBuilder log, Vector3 euler = default)
        {
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            if (src == null) { log.AppendLine($"  {kind}: модели «{assetPath}» нет — из блоков"); return; }
            if (!AssetDatabase.IsValidFolder(PropsFolder)) { System.IO.Directory.CreateDirectory(PropsFolder); AssetDatabase.Refresh(); }
            GameObject dup = Duplicate(src, PropsFolder, "Бригады — " + kind, size, standing);
            if (dup == null) { log.AppendLine($"  {kind}: не вышло скопировать «{assetPath}» — из блоков"); return; }
            team.Models.RemoveAll(m => m == null || m.Kind == kind);
            team.Models.Add(new CCTeamModel { Kind = kind, Prefab = dup, Euler = euler, Scale = 1f });
            log.AppendLine($"  {kind}: модель «{src.name}» → {AssetDatabase.GetAssetPath(dup)}");
        }

        /// <summary>Инструмент из проекта в набор котов (если в наборе его ещё нет).</summary>
        private static void KitTool(CCTool tool, string assetPath, float size, StringBuilder log)
        {
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            if (src == null) return;
            CCToolKit kit = AssetDatabase.LoadAssetAtPath<CCToolKit>(KitPath);
            if (kit == null)
            {
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(KitPath));
                kit = ScriptableObject.CreateInstance<CCToolKit>();
                AssetDatabase.CreateAsset(kit, KitPath);
            }
            if (kit.Find(tool) != null) { log.AppendLine($"  {CCCrew.ToolName(tool)}: уже есть в наборе котов"); return; }
            string outDir = ToolsDefaultFolder + "/Коты (визуал)";
            if (!AssetDatabase.IsValidFolder(outDir)) { System.IO.Directory.CreateDirectory(outDir); AssetDatabase.Refresh(); }
            GameObject dup = Duplicate(src, outDir, "Кот — " + CCCrew.ToolName(tool), size);
            if (dup == null) return;
            Undo.RecordObject(kit, "Инструменты котов");
            kit.Tools.RemoveAll(e => e == null || e.Tool == tool);
            kit.Tools.Add(new CCToolKit.Entry { Tool = tool, Prefab = dup, Scale = 1f });
            EditorUtility.SetDirty(kit);
            AssetDatabase.SaveAssets();
            log.AppendLine($"  {CCCrew.ToolName(tool)}: модель «{src.name}» в наборе котов (как держит — CrewTools → Hold Pos/Euler)");
        }

        /// <summary>Общий конец меню бригады: сетевые id, сцена изменена, выделить, лог.</summary>
        private static void FinishTeam(CCCrewTeam team, StringBuilder log, int group)
        {
            FixSceneIds(team.gameObject.scene, log);
            EditorSceneManager.MarkSceneDirty(team.gameObject.scene);
            Undo.CollapseUndoOperations(group);
            Selection.activeGameObject = team.gameObject;
            log.AppendLine("\nВыдели бригаду — в сцене видны площадка (голубая коробка) и точки работ (оранжевые шарики: щёлкни — появятся стрелки).");
            log.AppendLine("Сохрани сцену. В игре F9 (хост) — панель: что делает каждая бригада.");
            Debug.Log(log.ToString(), team.gameObject);
        }

        private static bool TeamMenuGuard()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[Бригады] выйди из Play"); return false; }
            return true;
        }

        private static int BeginUndo(string name)
        {
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(name);
            return group;
        }

        /// <summary>Объект сцены с таким именем (корень экземпляра префаба), ближайший к p.</summary>
        private static Transform FindByName(string[] names, Vector3 p, float maxDist)
        {
            Transform best = null; float bd = maxDist * maxDist;
            foreach (Transform t in UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                string n = t.name.ToLowerInvariant();
                bool hit = false;
                foreach (string k in names) if (n.Contains(k)) { hit = true; break; }
                if (!hit) continue;
                Transform root = t;
                while (root.parent != null && root.parent.name.ToLowerInvariant().Contains(n)) root = root.parent;
                float d = (root.position - p).sqrMagnitude;
                if (d < bd) { bd = d; best = root; }
            }
            return best;
        }
    }
}
#endif
