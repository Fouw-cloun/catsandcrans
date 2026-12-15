#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using CatCooks.Level;
using FishNet.Object;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CatCooks.Crews.Editor
{
    /// <summary>
    /// v131. СНЕСТИ ВСЁ БРИГАДНОЕ И СОБРАТЬ ЗАНОВО.
    /// Оставляет: стройку (чертёж дома), краны и их поддоны внизу. Удаляет: всех котов бригад и кранов, прораба, навмеш,
    /// склады на крыше и у дома, доставку, кучи, ящики, стремянки, подъёмники, зоны прошлых версий.
    /// Ставит заново: навмеш (дом + краны + поддоны), прораба на крыше (режим «только монтаж», бригады с ролями, простые коты),
    /// у каждого крана — стропальщика у поддонов и бригаду из 4: монтажник А, монтажник Б, сигнальщик, сварщик.
    /// </summary>
    public static partial class CCCrewSetup
    {
        [MenuItem("CatCooks/Архив/Пересборка бригад/12. Снести всё бригадное и собрать заново (чисто)", priority = 0)]
        public static void CleanRebuild()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[Бригады] выйди из Play"); return; }
            CCHouseBuild site = UnityEngine.Object.FindFirstObjectByType<CCHouseBuild>(FindObjectsInactive.Include);
            if (site == null || site.House == null) { Debug.LogError("[Бригады] нет стройки с домом — сначала «1. Стройка у выбранного дома»"); return; }
            var cranes = new List<CCWorkCrane>(UnityEngine.Object.FindObjectsByType<CCWorkCrane>(FindObjectsInactive.Exclude, FindObjectsSortMode.None));
            cranes.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            if (cranes.Count == 0) { Debug.LogError("[Бригады] нет кранов — сначала «6. Краны бригад из выделенных моделей»"); return; }
            CityModuleHouse house = site.House;
            var scene = site.gameObject.scene;
            var log = new StringBuilder("БРИГАДЫ v131 → снести всё и собрать заново у «" + house.name + "»\n");

            // материал котов — со старого прораба
            Material catMat = null;
            foreach (CCCrewBoss ob in UnityEngine.Object.FindObjectsByType<CCCrewBoss>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (ob.CatMaterial != null) { catMat = ob.CatMaterial; break; }

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Бригады: снести и собрать");
            try
            {
                // 1. снести
                int nCats = 0, nOther = 0;
                foreach (CCWorkCrane cr in cranes)
                {
                    Undo.RecordObject(cr, "Кран");
                    cr.Rigger = null; cr.Receiver = null; cr.Pads.Clear(); cr.FeedPads = false; cr.Site = site;
                    EditorUtility.SetDirty(cr);
                }
                foreach (CCCrewCat c in UnityEngine.Object.FindObjectsByType<CCCrewCat>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (c != null) { Undo.DestroyObjectImmediate(c.gameObject); nCats++; }
                foreach (CCCrewBoss b in UnityEngine.Object.FindObjectsByType<CCCrewBoss>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (b != null) { Undo.DestroyObjectImmediate(b.gameObject); nOther++; }
                foreach (CCCrewNavMesh n in UnityEngine.Object.FindObjectsByType<CCCrewNavMesh>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (n != null) { Undo.DestroyObjectImmediate(n.gameObject); nOther++; }
                foreach (CCLiftGear g in UnityEngine.Object.FindObjectsByType<CCLiftGear>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (g != null) { Undo.DestroyObjectImmediate(g.gameObject); nOther++; }
                foreach (CCToolBox t in UnityEngine.Object.FindObjectsByType<CCToolBox>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (t != null) { Undo.DestroyObjectImmediate(t.gameObject); nOther++; }
                foreach (CCMaterialStock st in UnityEngine.Object.FindObjectsByType<CCMaterialStock>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (st != null && st.Role != CCStockRole.Ground) { Undo.DestroyObjectImmediate(st.gameObject); nOther++; }
                // пустые корни прошлых версий
                foreach (GameObject r in scene.GetRootGameObjects())
                {
                    if (r == null) continue;
                    string n = r.name;
                    bool ours = n == ZonesName || n == GearName || n == PilesName || n == MoreCatsName || n == CraneCrewsName || n == "Коты бригад" ||
                                n == "Склады у дома" || n == "Склад доставки" || n.StartsWith("Склад деталей у крана");
                    if (!ours) continue;
                    if (r.GetComponentInChildren<CCWorkCrane>(true) != null || r.GetComponentInChildren<CCHouseBuild>(true) != null) continue;
                    Undo.DestroyObjectImmediate(r); nOther++;
                }
                log.AppendLine($"  снесено: котов {nCats}, прочего {nOther} (прораб, навмеш, склады, ящики, стремянки, зоны)");

                // 2. где работают
                CCArena.Spots arena = CCArena.Find(house);
                Bounds hb = HouseBounds(house);
                Bounds area = GhostArea(house, out _);
                float floorY = arena.Ok ? arena.Rest.y : area.min.y;
                Vector3 c0 = new Vector3(area.center.x, floorY, area.center.z);
                float ex = Mathf.Max(2f, area.extents.x), ez = Mathf.Max(2f, area.extents.z);

                // 3. навмеш: дом + краны + поддоны
                Bounds all = hb;
                foreach (CCWorkCrane cr in cranes)
                {
                    all.Encapsulate(cr.transform.position);
                    foreach (CCMaterialStock pal in cr.Pallets) if (pal != null) all.Encapsulate(pal.transform.position);
                }
                var nav = New("Навмеш бригад", null, all.center, scene);
                var nm = Undo.AddComponent<CCCrewNavMesh>(nav);
                nm.Size = new Vector3(all.size.x + 20f, all.size.y + 10f, all.size.z + 20f);

                // 4. прораб
                Vector3 bossAt = arena.Ok ? arena.Rest : c0;
                var bossGo = New("Прораб (бригады)", null, bossAt, scene);
                var boss = Undo.AddComponent<CCCrewBoss>(bossGo);
                GameObject model = FindCatModel(log);
                s_matLogged = false;
                boss.CatMaterial = s_buildMat = catMat != null ? catMat : PickCatMaterial(model);
                boss.ModuleOnly = true; boss.CraneInstall = true; boss.FixedCrews = true; boss.UseGear = false; boss.Bustle = true;
                boss.Labels = true; boss.Log = true;                       // v133: строки [Прораб] нужны для диагностики
                boss.Brigades = new List<CCBrigade>();
                Undo.RecordObject(site, "Стройка");
                site.Camp = bossGo.transform; site.SiteStocks = null; site.DeliveryStocks = null; site.AutoArena = true;   // v133: AutoColliders не трогаем — как выставил пользователь
                EditorUtility.SetDirty(site);

                // 5. у каждого крана — стропальщик и бригада из 4
                var root = New(CraneCrewsName, null, c0, scene).transform;
                for (int k = 0; k < cranes.Count; k++)
                {
                    CCWorkCrane cr = cranes[k];
                    Vector3 tw = cr.Slew != null ? cr.Slew.position : cr.transform.position;
                    Vector3 want = new Vector3(Mathf.Clamp(tw.x, c0.x - ex - 1f, c0.x + ex + 1f), floorY, Mathf.Clamp(tw.z, c0.z - ez - 1f, c0.z + ez + 1f));
                    Vector3 zone = ZoneSpot(c0, want, floorY);
                    // v133: точка сбора — на открытой крыше (не под готовой комнатой этажа выше и не у дыры), ближе к крану
                    if (arena.Ok && CCArena.NearestOpenRoof(house, arena.Floor, tw, out Vector3 open)) zone = open;
                    var g = New($"Кран {k + 1} «{cr.name}»", root, zone, scene).transform;
                    var rest = New("Точка сбора", g, zone, scene).transform;
                    var catsRoot = New("Коты", g, zone, scene).transform;

                    Vector3 palPos = cr.transform.position;
                    foreach (CCMaterialStock pal in cr.Pallets) if (pal != null) { palPos = pal.transform.position; break; }
                    cr.Rigger = Cat(catsRoot, model, $"К{k + 1} стропальщик", RiggerSpot(cr, palPos, hb));
                    EditorUtility.SetDirty(cr);

                    var br = new CCBrigade { Name = $"Кран {k + 1} · бригада", Role = CCCrewRole.Builders, Site = site, RestPoint = rest, StartTool = CCTool.Sledge, StayInZone = true, Crane = cr };
                    string[] rn = { "монтажник А", "монтажник Б", "сигнальщик", "сварщик" };
                    for (int i = 0; i < 4; i++) br.Cats.Add(Cat(catsRoot, model, $"К{k + 1} {rn[i]}", CatSpot(zone, i, 4)));
                    boss.Brigades.Add(br);
                    log.AppendLine($"  кран {k + 1} «{cr.name}»: стропальщик у поддонов, бригада из 4 (монтажники А и Б, сигнальщик, сварщик), сбор {zone}");
                }
                s_buildMat = null;
                EditorUtility.SetDirty(boss);

                FixSceneIds(scene, log);
                EditorSceneManager.MarkSceneDirty(scene);
                Undo.CollapseUndoOperations(group);
                Selection.activeGameObject = bossGo;
                log.AppendLine("\nГотово. Сохрани сцену → Play (хост). F9 — панель монтажа.");
                Debug.Log(log.ToString(), bossGo);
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
