#if UNITY_EDITOR
using System;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace CatCooks.Crews.Editor
{
    /// <summary>v150. Меню 14: бригада бетонщиков у бетононасоса.</summary>
    public static partial class CCCrewSetup
    {
        [MenuItem("CatCooks/Стройка/Специалисты/14. Бетонщики (у бетононасоса)", priority = 14)]
        public static void AddConcreteCrew()
        {
            if (!TeamMenuGuard()) return;
            var log = new StringBuilder("БРИГАДЫ v150 → бетонщики\n");
            int group = BeginUndo("Бригады: бетонщики");
            try
            {
                Vector3 guess = SceneView.lastActiveSceneView != null ? SceneView.lastActiveSceneView.pivot : Vector3.zero;
                Transform pump = FindByName(new[] { "concrete pump", "concretepump", "бетононасос" }, guess, 100000f);
                Transform truck = null;
                foreach (MonoBehaviour mb in UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                    if (mb != null && mb.GetType().Name == "CCConcreteTruckVehicle")
                    {
                        if (truck == null || pump != null && (mb.transform.position - pump.position).sqrMagnitude < (truck.position - pump.position).sqrMagnitude) truck = mb.transform;
                    }
                Vector3 at;
                if (Selection.activeTransform == null && pump != null)
                {
                    Vector3 side = Vector3.ProjectOnPlane(-pump.forward, Vector3.up);
                    if (side.sqrMagnitude < 0.01f) side = Vector3.forward;
                    at = pump.position + side.normalized * 9f;
                    at.y = Ground(at, pump.position.y);
                    log.AppendLine("  место: у бетононасоса «" + pump.name + "» " + at.ToString("F1") + " (передвинь объект бригады, куда нужно)");
                }
                else at = TeamSpot(false, Vector3.zero, log);

                string[] names = { "Бет мастер-насосник", "Бет шлангист", "Бет разравниватель", "Бет вибровщик", "Бет затирщик", "Бет замесчик" };
                CCConcreteCrew team = MakeTeam<CCConcreteCrew>("Бетонщики (v150)", "Бетонщики", names, at, 1, log, out bool rebuilt);
                team.Pump = pump; team.Truck = truck;
                team.Zone = CCCrewTeam.ZoneMode.Auto;
                if (!rebuilt)
                {
                    team.ZoneSize = new Vector3(30f, 8f, 26f);
                    team.Points.Clear();
                    team.Points.Add(new Vector3(2.5f, 0f, -5f));
                    team.Points.Add(new Vector3(2.5f, 0f, 0f));
                    team.Points.Add(new Vector3(2.5f, 0f, 5f));
                }
                log.AppendLine(pump != null ? "  бетононасос: «" + pump.name + "» — рукав от него" : "  ⚠ бетононасос не найден — рукав от бадьи (перетащи насос в поле Pump)");
                log.AppendLine(truck != null ? "  бетоновоз: «" + truck.name + "» — мастер машет ему перед заливкой" : "  бетоновоз не найден (необязательно)");
                TeamModel(team, CCTeamProp.SandPile, "Assets/CatCooks/CatCooksCraneLogistics/Models_v3/CC_SandPile_1.obj", 2.4f, true, log);
                KitTool(CCTool.Shovel, "Assets/CatCooks/CatCooksMasonry/Models/MixingShovel.obj", 1.25f, log);
                EditorUtility.SetDirty(team);
                log.AppendLine("\nТочки бригады = зоны заливки (плиты 4×3 м по порядку). Голубые кубики: корыто, песок, бочка, щиты, контейнер, отдых.");
                log.AppendLine("Площадка «Сам»: если бригада стоит на крыше дома — ходит по навмешу прораба, иначе строит свой навмеш в голубой коробке.");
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
