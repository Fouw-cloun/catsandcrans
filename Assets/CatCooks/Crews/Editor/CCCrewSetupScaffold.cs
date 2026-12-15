#if UNITY_EDITOR
using System;
using System.Text;
using FishNet.Object;
using UnityEditor;
using UnityEngine;

namespace CatCooks.Crews.Editor
{
    /// <summary>v150. Меню 15: леса и подъёмник (на крыше дома, работают на каменщиков).</summary>
    public static partial class CCCrewSetup
    {
        [MenuItem("CatCooks/Стройка/Специалисты/15. Леса и подъёмник (для каменщиков)", priority = 15)]
        public static void AddScaffoldCrew()
        {
            if (!TeamMenuGuard()) return;
            var log = new StringBuilder("БРИГАДЫ v150 → леса и подъёмник\n");
            int group = BeginUndo("Бригады: леса");
            try
            {
                Vector3 at = TeamSpot(true, new Vector3(-4f, 0f, 4f), log);
                string[] names = { "Лес монтажник А", "Лес монтажник Б", "Лес верхолаз (подъёмник)" };
                CCScaffoldCrew team = MakeTeam<CCScaffoldCrew>("Леса (v150)", "Леса", names, at, 4, log, out bool rebuilt);
                team.Zone = CCCrewTeam.ZoneMode.Roof;
                if (!rebuilt) team.ZoneSize = new Vector3(40f, 6f, 40f);

                foreach (CCLiftGear old in UnityEngine.Object.FindObjectsByType<CCLiftGear>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (old != null && old.name == "Подъёмник лесов") Undo.DestroyObjectImmediate(old.gameObject);
                GameObject lg = New("Подъёмник лесов", null, team.transform.TransformPoint(team.LiftAt), team.gameObject.scene);
                Undo.AddComponent<NetworkObject>(lg);
                var gear = Undo.AddComponent<CCLiftGear>(lg);
                gear.Kind = CCLiftGear.GearKind.Scissor;
                gear.MaxHeight = 4.5f;
                EditorUtility.SetDirty(gear);
                team.Lift = gear;
                EditorUtility.SetDirty(team);
                log.AppendLine("  ножничный подъёмник «Подъёмник лесов» — верхолаз подвозит его к лесам и крепит перила сверху");

                CCCrewBoss boss = UnityEngine.Object.FindFirstObjectByType<CCCrewBoss>(FindObjectsInactive.Include);
                bool masons = false;
                if (boss != null) foreach (CCBrigade b in boss.Brigades) if (b != null && b.Role == CCCrewRole.Masons) masons = true;
                log.AppendLine(masons ? "  каменщики есть — верх стены будут класть с лесов"
                                      : "  ⚠ каменщиков нет (меню 13) — лесам некого обслуживать, будут отдыхать");
                log.AppendLine("\nЛеса — на крыше дома (навмеш прораба). Каменщики заказывают леса, когда берут стену; ставят, когда низ выложен.");
                log.AppendLine("Не успели за «Scaffold Wait» (поле прораба) — каменщики кладут верх с пола, как раньше. Высота настила — Deck Height.");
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
