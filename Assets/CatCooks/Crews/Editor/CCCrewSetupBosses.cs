#if UNITY_EDITOR
using System;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace CatCooks.Crews.Editor
{
    /// <summary>v150. Меню 18: начальство с чертежом (на крыше дома, у монтажа).</summary>
    public static partial class CCCrewSetup
    {
        [MenuItem("CatCooks/Стройка/Специалисты/18. Начальство (ходят с чертежом)", priority = 18)]
        public static void AddInspectors()
        {
            if (!TeamMenuGuard()) return;
            var log = new StringBuilder("БРИГАДЫ v150 → начальство\n");
            int group = BeginUndo("Бригады: начальство");
            try
            {
                Vector3 at = TeamSpot(true, new Vector3(4f, 0f, -4f), log);
                string[] names = { "Нач главный (с чертежом)", "Нач инженер", "Нач заказчик" };
                CCInspectorCrew team = MakeTeam<CCInspectorCrew>("Начальство (v150)", "Начальство", names, at, 5, log, out bool rebuilt);
                team.Zone = CCCrewTeam.ZoneMode.Auto;
                if (!rebuilt) team.ZoneSize = new Vector3(40f, 6f, 40f);
                EditorUtility.SetDirty(team);
                log.AppendLine("\nХодят к деталям, которые сейчас монтируют, и к другим бригадам на том же уровне. Точки бригады — доп. места обхода (необязательно).");
                log.AppendLine("Голубой кубик — стол с чертежами (совещания).");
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
