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
    /// v140. КАМЕНЩИКИ. Добавляет к уже собранным бригадам (меню 12):
    ///  • бригаду каменщиков из 4 (двое кладут, один носит раствор, один подаёт кирпич) — у ближайшего к центру крыши крана;
    ///  • две переносные кучи (кирпич, банка раствора) — прораб ставит их у стены, кран привозит в них груз по очереди;
    ///  • у каждого крана — поддон раствора рядом с поддоном кирпича (кран берёт оттуда).
    /// Где класть — рисуется в карте дома: призрачный режим → стена «Кирпич» на нужных сторонах клеток.
    /// </summary>
    public static partial class CCCrewSetup
    {
        [MenuItem("CatCooks/Стройка/Специалисты/13. Каменщики: бригада, кучи кирпича и раствора, поддоны раствора у кранов", priority = 0)]
        public static void AddMasons()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[Бригады] выйди из Play"); return; }
            CCCrewBoss boss = UnityEngine.Object.FindFirstObjectByType<CCCrewBoss>(FindObjectsInactive.Include);
            if (boss == null) { Debug.LogError("[Бригады] нет прораба — сначала «12. Снести всё бригадное и собрать заново»"); return; }
            CCHouseBuild site = null;
            foreach (CCBrigade b in boss.Brigades) if (b != null && b.Site != null) { site = b.Site; break; }
            if (site == null) site = UnityEngine.Object.FindFirstObjectByType<CCHouseBuild>(FindObjectsInactive.Include);
            if (site == null || site.House == null) { Debug.LogError("[Бригады] нет стройки с домом"); return; }
            var cranes = new List<CCWorkCrane>(UnityEngine.Object.FindObjectsByType<CCWorkCrane>(FindObjectsInactive.Exclude, FindObjectsSortMode.None));
            if (cranes.Count == 0) { Debug.LogError("[Бригады] нет кранов"); return; }
            var scene = boss.gameObject.scene;
            var log = new StringBuilder("БРИГАДЫ v140 → каменщики\n");

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Бригады: каменщики");
            try
            {
                // 1. поддоны раствора у кранов (копия поддона кирпича рядом)
                foreach (CCWorkCrane cr in cranes)
                {
                    bool hasMortar = false; CCMaterialStock brick = null;
                    foreach (CCMaterialStock pal in cr.Pallets)
                    {
                        if (pal == null) continue;
                        if (pal.Cargo == CCCargo.Mortar) hasMortar = true;
                        if (pal.Cargo == CCCargo.Brick && brick == null) brick = pal;
                    }
                    if (hasMortar) { log.AppendLine($"  кран «{cr.name}»: поддон раствора уже есть"); continue; }
                    if (brick == null) { log.AppendLine($"  ⚠ кран «{cr.name}»: нет поддона кирпича — не к чему поставить раствор (сначала «7. Склады у кранов»)"); continue; }
                    GameObject copy = UnityEngine.Object.Instantiate(brick.gameObject, brick.transform.parent);
                    Undo.RegisterCreatedObjectUndo(copy, "Поддон раствора");
                    copy.name = "Поддон: раствор";
                    copy.transform.position = brick.transform.position + brick.transform.right * 2.2f;
                    var st = copy.GetComponent<CCMaterialStock>();
                    st.Cargo = CCCargo.Mortar; st.Role = CCStockRole.Ground;
                    EditorUtility.SetDirty(st);
                    Undo.RecordObject(cr, "Кран");
                    cr.Pallets.Add(st);
                    EditorUtility.SetDirty(cr);
                    log.AppendLine($"  кран «{cr.name}»: поставлен поддон раствора рядом с кирпичом");
                }

                // 2. где бригада: у крыши-арены, крану — ближайший
                CCArena.Spots arena = CCArena.Find(site.House);
                Vector3 c0 = arena.Ok ? arena.Rest : site.House.transform.position;
                CCWorkCrane near = cranes[0]; float nd = float.MaxValue;
                foreach (CCWorkCrane cr in cranes)
                {
                    Vector3 d = cr.transform.position - c0; d.y = 0f;
                    if (d.sqrMagnitude < nd) { nd = d.sqrMagnitude; near = cr; }
                }
                Vector3 zone = c0;
                if (arena.Ok && CCArena.NearestOpenRoof(site.House, arena.Floor, c0 + Vector3.right * site.House.Pitch, out Vector3 open)) zone = open;

                var g = New("Каменщики (v140)", null, zone, scene).transform;
                var rest = New("Точка сбора", g, zone, scene).transform;
                var catsRoot = New("Коты", g, zone, scene).transform;
                GameObject model = FindCatModel(log);
                s_matLogged = false;
                s_buildMat = boss.CatMaterial != null ? boss.CatMaterial : PickCatMaterial(model);
                var br = new CCBrigade { Name = "Каменщики", Role = CCCrewRole.Masons, Site = site, RestPoint = rest, StartTool = CCTool.None, StayInZone = true, Crane = near };
                string[] rn = { "каменщик А", "каменщик Б", "подносчик раствора", "подавальщик кирпича" };
                for (int i = 0; i < 4; i++) br.Cats.Add(Cat(catsRoot, model, $"Кл {rn[i]}", CatSpot(zone, i, 4)));
                s_buildMat = null;

                // 3. переносные кучи (ставит прораб у стены)
                br.BrickPile = Pile(g, "Куча: кирпич у стены", zone + Vector3.forward * 2f, CCCargo.Brick, 6);
                br.MortarPile = Pile(g, "Банка раствора у стены", zone - Vector3.forward * 2f, CCCargo.Mortar, 4);

                Undo.RecordObject(boss, "Прораб");
                boss.Brigades.RemoveAll(b => b != null && b.Role == CCCrewRole.Masons);   // повторный запуск — без дублей
                boss.Brigades.Add(br);
                EditorUtility.SetDirty(boss);
                log.AppendLine($"  бригада каменщиков из 4 у крана «{near.name}», кучи кирпича и раствора (кран привозит по очереди)");
                log.AppendLine("\nГде класть: карта дома → призрачный режим → инструмент «Стена» + «Кирпич» → отметь стороны клеток этажа над крышей котов.");

                FixSceneIds(scene, log);
                EditorSceneManager.MarkSceneDirty(scene);
                Undo.CollapseUndoOperations(group);
                Selection.activeGameObject = g.gameObject;
                Debug.Log(log.ToString(), g.gameObject);
            }
            catch (Exception e)
            {
                Undo.RevertAllDownToGroup(group);
                s_buildMat = null;
                Debug.LogError("[Бригады] ✖ " + e.Message + "\n" + e.StackTrace);
            }
        }

        private static CCMaterialStock Pile(Transform parent, string name, Vector3 at, CCCargo cargo, int max)
        {
            var go = New(name, parent, at, parent.gameObject.scene);
            Undo.AddComponent<NetworkObject>(go);
            var s = Undo.AddComponent<CCMaterialStock>(go);
            s.Cargo = cargo; s.Role = CCStockRole.Pile; s.Max = max; s.StartCount = 0; s.RefillSeconds = 0f;
            EditorUtility.SetDirty(s);
            return s;
        }
    }
}
#endif
