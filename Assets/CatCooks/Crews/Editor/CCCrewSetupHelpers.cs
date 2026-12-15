#if UNITY_EDITOR
using System;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace CatCooks.Crews.Editor
{
    /// <summary>v150. Меню 19: подсобники и уборщики (на крыше дома, у монтажа).</summary>
    public static partial class CCCrewSetup
    {
        [MenuItem("CatCooks/Стройка/Специалисты/19. Подсобники и уборщики", priority = 19)]
        public static void AddHelpers()
        {
            if (!TeamMenuGuard()) return;
            var log = new StringBuilder("БРИГАДЫ v150 → подсобники и уборщики\n");
            int group = BeginUndo("Бригады: подсобники");
            try
            {
                Vector3 at = TeamSpot(true, new Vector3(-4f, 0f, -4f), log);
                string[] names = { "Под уборщик А", "Под уборщик Б", "Под подносчик", "Под водонос" };
                CCHelperCrew team = MakeTeam<CCHelperCrew>("Подсобники (v150)", "Подсобники", names, at, 0, log, out bool rebuilt);
                team.Zone = CCCrewTeam.ZoneMode.Auto;
                if (!rebuilt) team.ZoneSize = new Vector3(40f, 6f, 40f);
                TeamModel(team, CCTeamProp.Container, "Assets/CatCooks/1layer/street props/trashbin.fbx", 1.6f, true, log);
                KitTool(CCTool.Shovel, "Assets/CatCooks/CatCooksMasonry/Models/MixingShovel.obj", 1.25f, log);
                EditorUtility.SetDirty(team);
                log.AppendLine("\nМусор появляется рядом с работающими котами (любых бригад) — уборщики метут и носят мешки в контейнер.");
                log.AppendLine("Бригаду можно поставить и на землю (своя площадка) — тогда работает в своей голубой коробке.");
                FinishTeam(team, log, group);
            }
            catch (Exception e)
            {
                Undo.RevertAllDownToGroup(group);
                Debug.LogError("[Бригады] ✖ " + e.Message + "\n" + e.StackTrace);
            }
        }
    }
}
#endif
