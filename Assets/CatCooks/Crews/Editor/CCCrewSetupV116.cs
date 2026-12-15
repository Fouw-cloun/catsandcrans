#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using CatCooks.Level;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CatCooks.Crews.Editor
{
    /// <summary>
    /// v116. ПЕРЕСБОРКА БРИГАД ПО КРАНАМ — с нуля и чисто.
    /// Убирает всех котов бригад (стропальщики и приёмщики кранов остаются), зоны, ящики, стремянки, подъёмники, кучи прошлых версий,
    /// и ставит у КАЖДОГО крана: две бригады монтажников по 4 кота (сварщики и монтажники с кувалдой) с этим краном,
    /// их точку сбора — на крыше-арене со стороны крана, ящик с инструментами, 2 стремянки и ножничный подъёмник.
    /// Прораб — в режим «только монтаж».
    /// </summary>
    public static partial class CCCrewSetup
    {
        private const string CraneCrewsName = "Бригады у кранов (v116)";

        [MenuItem("CatCooks/Стройка/Бригады/11. Бригады с ролями: по 4 кота на кран (с нуля)", priority = 11)]
        public static void RebuildRoleCrews() => Rebuild(true);

        [MenuItem("CatCooks/Стройка/Бригады/10. Пересобрать бригады по кранам (с нуля)", priority = 10)]
        public static void RebuildByCranes() => Rebuild(false);

        /// <summary>roles — v130: одна бригада из 4 на кран (монтажник А, монтажник Б, сигнальщик, сварщик), без стремянок и подъёмников.</summary>
        private static void Rebuild(bool roles)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[Бригады] выйди из Play"); return; }
            CCCrewBoss boss = UnityEngine.Object.FindFirstObjectByType<CCCrewBoss>(FindObjectsInactive.Include);
            if (boss == null) { Debug.LogError("[Бригады] нет прораба — сначала «1. Стройка у выбранного дома»"); return; }
            CCHouseBuild site = null;
            foreach (CCBrigade b in boss.Brigades) if (b.Site != null) { site = b.Site; break; }
            if (site == null) site = UnityEngine.Object.FindFirstObjectByType<CCHouseBuild>(FindObjectsInactive.Include);
            if (site == null || site.House == null) { Debug.LogError("[Бригады] нет стройки с домом"); return; }
            var cranes = new List<CCWorkCrane>(UnityEngine.Object.FindObjectsByType<CCWorkCrane>(FindObjectsInactive.Exclude, FindObjectsSortMode.None));
            cranes.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            if (cranes.Count == 0) { Debug.LogError("[Бригады] нет кранов — сначала «6. Краны бригад из выделенных моделей»"); return; }
            CityModuleHouse house = site.House;
            var scene = boss.gameObject.scene;
            var log = new StringBuilder("БРИГАДЫ v116 → пересборка по кранам у «" + house.name + "»\n");

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Бригады по кранам");
            try
            {
                // 1. убрать всё прежнее (кроме котов кранов)
                var keep = new HashSet<CCCrewCat>();
                foreach (CCWorkCrane c in cranes) { if (c.Rigger != null) keep.Add(c.Rigger); if (c.Receiver != null) keep.Add(c.Receiver); }
                Undo.RecordObject(boss, "Бригады");
                int cats = 0;
                foreach (CCBrigade b in boss.Brigades)
                    foreach (CCCrewCat c in b.Cats)
                        if (c != null && !keep.Contains(c)) { Undo.DestroyObjectImmediate(c.gameObject); cats++; }
                boss.Brigades.Clear();
                foreach (string n in new[] { ZonesName, GearName, PilesName, MoreCatsName, CraneCrewsName, "Коты бригад" })
                {
                    GameObject old = FindRoot(scene, n);
                    if (old == null) continue;
                    bool hasKept = false;
                    foreach (CCCrewCat k in keep) if (k != null && k.transform.IsChildOf(old.transform)) { hasKept = true; break; }
                    if (hasKept) { log.AppendLine($"  «{n}» оставлен: там коты кранов"); continue; }
                    Undo.DestroyObjectImmediate(old);
                }
                foreach (CCLiftGear g in UnityEngine.Object.FindObjectsByType<CCLiftGear>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (g != null) Undo.DestroyObjectImmediate(g.gameObject);
                foreach (CCToolBox t in UnityEngine.Object.FindObjectsByType<CCToolBox>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (t != null) Undo.DestroyObjectImmediate(t.gameObject);
                log.AppendLine($"  убрано котов бригад: {cats}, а также старые зоны, ящики, стремянки, подъёмники, кучи");

                // 2. где работают: крыша-арена (пол, на котором стоят коты) и область призраков
                Bounds area = GhostArea(house, out bool fromGhosts);
                CCArena.Spots arena = CCArena.Find(house);
                float floorY = arena.Ok ? arena.Rest.y : area.min.y;
                Vector3 c0 = new Vector3(area.center.x, floorY, area.center.z);
                float ex = Mathf.Max(2f, area.extents.x), ez = Mathf.Max(2f, area.extents.z);
                log.AppendLine($"  пол работы: {floorY:0.0} м ({(arena.Ok ? "крыша-арена, этаж " + arena.Floor : "низ призраков")}), область {area.size.x:0.#}×{area.size.z:0.#} м");

                // 3. у каждого крана — две бригады
                var root = New(CraneCrewsName, null, c0, scene).transform;
                GameObject model = FindCatModel(log);
                s_matLogged = false;
                s_buildMat = boss.CatMaterial != null ? boss.CatMaterial : PickCatMaterial(model);
                for (int k = 0; k < cranes.Count; k++)
                {
                    CCWorkCrane cr = cranes[k];
                    Vector3 tw = cr.Slew != null ? cr.Slew.position : cr.transform.position;
                    // точка сбора: край области призраков со стороны крана, на полу работы
                    Vector3 want = new Vector3(Mathf.Clamp(tw.x, c0.x - ex - 1f, c0.x + ex + 1f), floorY, Mathf.Clamp(tw.z, c0.z - ez - 1f, c0.z + ez + 1f));
                    Vector3 zone = ZoneSpot(c0, want, floorY);
                    var g = New($"Кран {k + 1} «{cr.name}»", root, zone, scene).transform;
                    var rest = New("Точка сбора", g, zone, scene).transform;
                    var catsRoot = New("Коты", g, zone, scene).transform;
                    if (roles)
                    {
                        var rb = new CCBrigade { Name = $"Кран {k + 1} · бригада", Role = CCCrewRole.Builders, Site = site, RestPoint = rest, StartTool = CCTool.Sledge, StayInZone = true, Crane = cr };
                        string[] rn = { "монтажник А", "монтажник Б", "сигнальщик", "сварщик" };
                        for (int i = 0; i < 4; i++) rb.Cats.Add(Cat(catsRoot, model, $"К{k + 1} {rn[i]}", CatSpot(zone, i, 4)));
                        boss.Brigades.Add(rb);
                        ToolBox(g, "Ящик с инструментами", ZoneSpot(zone, zone + Vector3.Cross(Vector3.up, Side(zone, c0)) * 1.8f, floorY));
                        if (cr.Site == null) { Undo.RecordObject(cr, "Кран"); cr.Site = site; EditorUtility.SetDirty(cr); }
                        log.AppendLine($"  кран {k + 1} «{cr.name}»: бригада из 4 — монтажники А и Б, сигнальщик, сварщик; точка сбора {zone}");
                        continue;
                    }
                    string[] names = { "сварщики", "монтажники" };
                    CCTool[] tools = { CCTool.Welder, CCTool.Sledge };
                    for (int bi = 0; bi < 2; bi++)
                    {
                        var br = new CCBrigade
                        {
                            Name = $"Кран {k + 1} · {names[bi]}", Role = CCCrewRole.Builders, Site = site, RestPoint = rest,
                            StartTool = tools[bi], StayInZone = true, Crane = cr
                        };
                        for (int i = 0; i < 4; i++)
                            br.Cats.Add(Cat(catsRoot, model, $"К{k + 1} {names[bi]} {i + 1}", CatSpot(zone, bi * 4 + i, 8)));
                        boss.Brigades.Add(br);
                    }
                    Vector3 side = Vector3.Cross(Vector3.up, Side(zone, c0));
                    ToolBox(g, "Ящик с инструментами", ZoneSpot(zone, zone + side * 1.8f, floorY));
                    Gear(g, CCLiftGear.GearKind.Ladder, "Стремянка 1", ZoneSpot(zone, zone - side * 1.6f, floorY));
                    Gear(g, CCLiftGear.GearKind.Ladder, "Стремянка 2", ZoneSpot(zone, zone - side * 2.4f, floorY));
                    Gear(g, CCLiftGear.GearKind.Scissor, "Ножничный подъёмник", ZoneSpot(zone, zone - Side(zone, c0) * 0.5f + side * 3.2f, floorY));
                    if (cr.Site == null) { Undo.RecordObject(cr, "Кран"); cr.Site = site; EditorUtility.SetDirty(cr); }
                    log.AppendLine($"  кран {k + 1} «{cr.name}»: 2 бригады × 4 кота (сварщики, монтажники), ящик, 2 стремянки, подъёмник — точка сбора {zone}");
                }
                s_buildMat = null;

                // 4. прораб
                boss.ModuleOnly = true; boss.CraneInstall = true; boss.Bustle = true;
                boss.UseGear = !roles;                    // v130: бригады с ролями — без стремянок (снизу и с соседних плит)
                boss.FixedCrews = roles;
                EditorUtility.SetDirty(boss);
                foreach (CCCrewNavMesh nm in UnityEngine.Object.FindObjectsByType<CCCrewNavMesh>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    Undo.RecordObject(nm, "Навмеш");
                    nm.Size = Vector3.Max(nm.Size, new Vector3(area.size.x + 40f, nm.Size.y, area.size.z + 40f));
                    EditorUtility.SetDirty(nm);
                }
                Undo.RecordObject(site, "Стройка");
                site.AutoColliders = true;
                EditorUtility.SetDirty(site);

                FixSceneIds(scene, log);
                EditorSceneManager.MarkSceneDirty(scene);
                Undo.CollapseUndoOperations(group);
                Selection.activeGameObject = root.gameObject;
                log.AppendLine("\nДальше: сохрани сцену → Play (хост). Точки сбора, ящики, стремянки можно двигать. Свой кран у бригады — поле Crane в «Прорабе».");
                Debug.Log(log.ToString(), boss);
            }
            catch (Exception e)
            {
                Undo.RevertAllDownToGroup(group);
                s_buildMat = null;
                Debug.LogError("[Бригады] ✖ " + e.Message + "\n" + e.StackTrace);
            }
        }
    }
}
#endif
