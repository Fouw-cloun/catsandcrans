#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using FishNet.Object;
using UnityEditor;
using UnityEngine;

namespace CatCooks.Crews.Editor
{
    /// <summary>v150. Меню 17: сантехники (трубы с крана, опоры, раздвижные трубы, опрессовка).</summary>
    public static partial class CCCrewSetup
    {
        [MenuItem("CatCooks/Стройка/Специалисты/17. Сантехники (трубы подаёт кран)", priority = 17)]
        public static void AddPlumbCrew()
        {
            if (!TeamMenuGuard()) return;
            var log = new StringBuilder("БРИГАДЫ v150 → сантехники\n");
            int group = BeginUndo("Бригады: сантехники");
            try
            {
                Vector3 at = TeamSpot(false, Vector3.zero, log);
                string[] names = { "Сан мастер", "Сан трубоносчик А", "Сан трубоносчик Б", "Сан опорщик", "Сан слесарь" };
                CCPlumbCrew team = MakeTeam<CCPlumbCrew>("Сантехники (v150)", "Сантехники", names, at, 2, log, out bool rebuilt);
                team.Zone = CCCrewTeam.ZoneMode.Auto;
                if (!rebuilt)
                {
                    team.ZoneSize = new Vector3(28f, 8f, 24f);
                    team.Points.Clear();
                    team.Points.Add(new Vector3(0f, 0f, -7f));
                    team.Points.Add(new Vector3(0f, 0f, 3f));
                    team.Points.Add(new Vector3(7f, 0f, 3f));
                }

                // куча труб: отдельный сетевой объект (кран привозит в неё по очереди)
                foreach (CCMaterialStock old in UnityEngine.Object.FindObjectsByType<CCMaterialStock>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (old != null && old.name == "Куча труб (сантехники)") Undo.DestroyObjectImmediate(old.gameObject);
                GameObject pileGo = New("Куча труб (сантехники)", null, team.transform.TransformPoint(team.PileAt), team.gameObject.scene);
                Undo.AddComponent<NetworkObject>(pileGo);
                var pile = Undo.AddComponent<CCMaterialStock>(pileGo);
                pile.Cargo = CCCargo.Pipes; pile.Role = CCStockRole.Pile; pile.Max = 6; pile.StartCount = 0; pile.RefillSeconds = 0f;
                EditorUtility.SetDirty(pile);
                team.PipePile = pile;
                EditorUtility.SetDirty(team);
                log.AppendLine("  куча труб: «Куча труб (сантехники)» — кран привозит трубы сюда (место — голубой кубик Pile At)");

                // поддоны труб у кранов (копия поддона рядом, если нет)
                var cranes = new List<CCWorkCrane>(UnityEngine.Object.FindObjectsByType<CCWorkCrane>(FindObjectsInactive.Exclude, FindObjectsSortMode.None));
                if (cranes.Count == 0) log.AppendLine("  ⚠ кранов нет — трубы будут подвозить «машиной» (куча пополняется сама)");
                foreach (CCWorkCrane cr in cranes)
                {
                    bool has = false; CCMaterialStock any = null;
                    foreach (CCMaterialStock pal in cr.Pallets)
                    {
                        if (pal == null) continue;
                        if (pal.Cargo == CCCargo.Pipes) has = true;
                        if (any == null) any = pal;
                    }
                    if (has) { log.AppendLine($"  кран «{cr.name}»: поддон труб есть"); continue; }
                    if (any == null) { log.AppendLine($"  ⚠ кран «{cr.name}»: нет поддонов — нечего скопировать под трубы (меню 7)"); continue; }
                    GameObject copy = UnityEngine.Object.Instantiate(any.gameObject, any.transform.parent);
                    Undo.RegisterCreatedObjectUndo(copy, "Поддон труб");
                    copy.name = "Поддон: трубы";
                    copy.transform.position = any.transform.position - any.transform.right * 2.4f;
                    var st = copy.GetComponent<CCMaterialStock>();
                    st.Cargo = CCCargo.Pipes; st.Role = CCStockRole.Ground;
                    EditorUtility.SetDirty(st);
                    Undo.RecordObject(cr, "Кран");
                    cr.Pallets.Add(st);
                    EditorUtility.SetDirty(cr);
                    log.AppendLine($"  кран «{cr.name}»: поставлен поддон труб рядом с «{any.name}»");
                }
                log.AppendLine("\nТочки бригады = трасса трубопровода (по порядку). Куча труб должна быть в вылете крана — иначе подвозят машиной (в логе будет сказано).");
                log.AppendLine("Голубые кубики: куча труб (Pile At), стеллаж б/у труб, ящик опор, отдых.");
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
