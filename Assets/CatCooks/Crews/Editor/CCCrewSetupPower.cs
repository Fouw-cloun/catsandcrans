#if UNITY_EDITOR
using System;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace CatCooks.Crews.Editor
{
    /// <summary>v150. Меню 16: электрики (столбы, провода, трансформатор, свет).</summary>
    public static partial class CCCrewSetup
    {
        [MenuItem("CatCooks/Стройка/Специалисты/16. Электрики (столбы, провода, трансформатор)", priority = 16)]
        public static void AddPowerCrew()
        {
            if (!TeamMenuGuard()) return;
            var log = new StringBuilder("БРИГАДЫ v150 → электрики\n");
            int group = BeginUndo("Бригады: электрики");
            try
            {
                Vector3 at = TeamSpot(false, Vector3.zero, log);
                string[] names = { "Эл бригадир", "Эл столбовой А", "Эл столбовой Б", "Эл землекоп", "Эл верхолаз" };
                CCPowerCrew team = MakeTeam<CCPowerCrew>("Электрики (v150)", "Электрики", names, at, 3, log, out bool rebuilt);
                team.Zone = CCCrewTeam.ZoneMode.Auto;
                if (!rebuilt)
                {
                    team.ZoneSize = new Vector3(36f, 10f, 22f);
                    team.Points.Clear();
                    for (int i = 0; i < 4; i++) team.Points.Add(new Vector3(-8f + i * 7f, 0f, 4f));
                }
                TeamModel(team, CCTeamProp.Pole, "Assets/CatCooks/SiteUtilities/Generated/Power_Pole.prefab", 6.2f, true, log);
                TeamModel(team, CCTeamProp.Transformer, "Assets/CatCooks/SiteUtilities/Generated/Power_Mobile.prefab", 2.4f, true, log);
                TeamModel(team, CCTeamProp.Lamp, "Assets/CatCooks/SiteUtilities/Generated/Power_TripodFlood.prefab", 2.3f, true, log);
                if (team.Models.Exists(m => m != null && m.Kind == CCTeamProp.Pole)) team.WireHeight = 5.6f;
                EditorUtility.SetDirty(team);
                log.AppendLine("\nТочки бригады = где встанут столбы (по порядку от трансформатора, ~6–8 м друг от друга).");
                log.AppendLine("Голубые кубики: трансформатор, катушка провода, штабель столбов, отдых. Высота крепления провода — Wire Height.");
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
