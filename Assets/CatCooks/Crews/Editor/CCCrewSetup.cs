#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using CatCooks.Level;
using FishNet.Component.Transforming;
using FishNet.Object;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;

namespace CatCooks.Crews.Editor
{
    /// <summary>
    /// v97/v98. СБОРКА БРИГАД У ДОМА ИЗ МОДУЛЕЙ.
    /// Выдели дом (Cat House (Modules) — объект с CityModuleHouse) → CatCooks → Бригады → 1. Стройка у выбранного дома.
    /// Создаёт рядом (всё через Undo, всё можно двигать):
    ///   «Стройка — дом»: NetworkObject + CCHouseBuild (чертёж — призраки в карте дома, «◇ Призрачный режим») + «Характер стройки»;
    ///   «Склады у дома» — 5 штабелей (металл, плиты, кирпич, стекло, трубы), «Склад доставки» — те же 5, пополняются сами;
    ///   «Навмеш бригад» — коробка вокруг дома и складов; «Прораб» — 2 бригады: строители (4 кота), носильщики (2 кота);
    ///   котов — из модели «кот с гейм ригом» (из Project, иначе копия из сцены, иначе капсула-заглушка).
    /// В конце раздаёт сетевые id (SceneId) новым объектам — потом сохрани сцену.
    /// </summary>
    public static partial class CCCrewSetup
    {
        private const string GhostPath = "Assets/CatCooks/Crews/Resources/CatCooksCrew/CrewGhost.mat";

        [MenuItem("CatCooks/Стройка/Бригады/1. Стройка у выбранного дома", priority = 1)]
        public static void Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[Бригады] выйди из Play"); return; }
            CityModuleHouse house = Selection.activeGameObject != null ? Selection.activeGameObject.GetComponentInParent<CityModuleHouse>() : null;
            if (house == null) { Debug.LogError("[Бригады] выдели дом из модулей (объект с City Module House)"); return; }
            if (house.transform.Find(CityModuleHouse.BuiltName) == null) { Debug.LogError("[Бригады] дом не собран — нажми у него «Пересобрать»", house); return; }
            var log = new StringBuilder("БРИГАДЫ → стройка у дома «" + house.name + "»\n");

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Бригады у дома");
            try
            {
                house.Reindex();
                Bounds hb = HouseBounds(house);
                RoofSpots(house, hb, out Vector3 spotSite, out Vector3 spotDeliv, out Vector3 spotRest, out float spacing, log);

                // стройка
                var siteGo = New("Стройка — " + house.name, null, new Vector3(hb.center.x, hb.min.y, hb.center.z), house.gameObject.scene);
                Undo.AddComponent<NetworkObject>(siteGo);
                var site = Undo.AddComponent<CCHouseBuild>(siteGo);
                site.House = house;
                site.GhostMaterial = GhostMaterial(log);
                site.Style = DefaultStyle(log);
                int ghosts = 0; foreach (var c in house.Cells) if (c != null && c.IsGhost) ghosts++;
                if (ghosts == 0) log.AppendLine("  ⚠ в доме нет призраков — включи в карте дома «◇ Призрачный режим» и отметь, что достроят коты");
                else log.AppendLine($"  чертёж: {ghosts} клеток-призраков");
                EditorUtility.SetDirty(site);

                // склады
                CCCargo[] kinds = { CCCargo.Steel, CCCargo.Slab, CCCargo.Brick, CCCargo.Glass, CCCargo.Pipes };
                int[] siteMax = { 6, 6, 12, 6, 6 };
                var sites = New("Склады у дома", null, spotSite, house.gameObject.scene);
                var deliv = New("Склад доставки", null, spotDeliv, house.gameObject.scene);
                for (int i = 0; i < kinds.Length; i++)
                {
                    float x = (i - 2) * spacing;
                    Stock(sites.transform, kinds[i], CCStockRole.Site, siteMax[i], siteMax[i] / 2, 0f, new Vector3(x, 0f, 0f));
                    Stock(deliv.transform, kinds[i], CCStockRole.Delivery, 20, 10, 6f, new Vector3(x, 0f, 0f));
                }
                log.AppendLine("  склады: у дома 5 штабелей, доставка 5 штабелей (+1 раз в 6 с)");

                // навмеш
                var nav = New("Навмеш бригад", null, hb.center, house.gameObject.scene);
                var nm = Undo.AddComponent<CCCrewNavMesh>(nav);
                nm.Size = new Vector3(hb.size.x + 30f, hb.size.y + 20f, hb.size.z + 30f);

                // прораб и бригады
                var bossGo = New("Прораб (бригады)", null, spotRest, house.gameObject.scene);
                var boss = Undo.AddComponent<CCCrewBoss>(bossGo);
                var rest = New("Бытовка (отдых)", bossGo.transform, bossGo.transform.position, house.gameObject.scene).transform;
                GameObject model = FindCatModel(log);
                s_matLogged = false;
                boss.CatMaterial = s_buildMat = PickCatMaterial(model);
                var builders = new CCBrigade { Name = "Строители", Role = CCCrewRole.Builders, Site = site, RestPoint = rest };
                var haulers = new CCBrigade { Name = "Носильщики", Role = CCCrewRole.Haulers, Site = site, RestPoint = rest };
                var catsRoot = New("Коты бригад", null, rest.position, house.gameObject.scene).transform;
                for (int i = 0; i < 4; i++) builders.Cats.Add(Cat(catsRoot, model, "Строитель " + (i + 1), CatSpot(rest.position, i, 6)));
                for (int i = 0; i < 2; i++) haulers.Cats.Add(Cat(catsRoot, model, "Носильщик " + (i + 1), CatSpot(rest.position, 4 + i, 6)));
                boss.Brigades = new List<CCBrigade> { builders, haulers };
                EditorUtility.SetDirty(boss);
                s_buildMat = null;
                site.SiteStocks = sites.transform; site.DeliveryStocks = deliv.transform; site.Camp = bossGo.transform; site.AutoArena = true;
                EditorUtility.SetDirty(site);
                log.AppendLine("  бригады: строители 4 кота, носильщики 2 кота; прораб и бытовка — на крыше рядом со складами");

                FixSceneIds(house.gameObject.scene, log);
                EditorSceneManager.MarkSceneDirty(house.gameObject.scene);
                Undo.CollapseUndoOperations(group);
                Selection.activeGameObject = siteGo;
                log.AppendLine("\nДальше: сохрани сцену, Play (хост). Склады, прораб и коты — обычные объекты, их можно двигать.");
                log.AppendLine("Без котов проверить: Num + — построить следующую деталь, Num − — разобрать в чертёж.");
                Debug.Log(log.ToString(), siteGo);
            }
            catch (Exception e)
            {
                Undo.RevertAllDownToGroup(group);
                Debug.LogError("[Бригады] ✖ " + e.Message + "\n" + e.StackTrace);
            }
        }

        [MenuItem("CatCooks/Стройка/Бригады/2. Раздать сетевые id (после правок)", priority = 2)]
        public static void FixIdsMenu()
        {
            var log = new StringBuilder("БРИГАДЫ → сетевые id\n");
            for (int i = 0; i < EditorSceneManager.sceneCount; i++)
            {
                var sc = EditorSceneManager.GetSceneAt(i);
                if (!sc.isLoaded) continue;
                FixSceneIds(sc, log);
                EditorSceneManager.MarkSceneDirty(sc);
            }
            Debug.Log(log.Append("Сохрани сцену.").ToString());
        }

        [MenuItem("CatCooks/Стройка/Бригады/3. Добавить кота в бригаду выбранного прораба", priority = 3)]
        public static void AddCat()
        {
            CCCrewBoss boss = Selection.activeGameObject != null ? Selection.activeGameObject.GetComponentInParent<CCCrewBoss>() : null;
            if (boss == null || boss.Brigades.Count == 0) { Debug.LogError("[Бригады] выдели «Прораб (бригады)»"); return; }
            var log = new StringBuilder();
            GameObject model = FindCatModel(log);
            CCBrigade b = boss.Brigades[0];
            Transform parent = b.Cats.Count > 0 && b.Cats[0] != null ? b.Cats[0].transform.parent : null;
            Vector3 at = b.RestPoint != null ? b.RestPoint.position : boss.transform.position;
            Undo.RecordObject(boss, "Кот в бригаду");
            s_buildMat = boss.CatMaterial;
            b.Cats.Add(Cat(parent, model, b.Name + " " + (b.Cats.Count + 1), at + UnityEngine.Random.insideUnitSphere.normalized * 1.5f));
            s_buildMat = null;
            EditorUtility.SetDirty(boss);
            FixSceneIds(boss.gameObject.scene, log);
            EditorSceneManager.MarkSceneDirty(boss.gameObject.scene);
            Debug.Log("[Бригады] кот добавлен в «" + b.Name + "». " + log, boss);
        }

        [MenuItem("CatCooks/Стройка/Бригады/4. Починить: стройку на крышу + материал котов", priority = 4)]
        public static void FixPlacement()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[Бригады] выйди из Play"); return; }
            CCHouseBuild site = null;
            if (Selection.activeGameObject != null)
            {
                site = Selection.activeGameObject.GetComponentInParent<CCHouseBuild>();
                if (site == null)
                {
                    var hh = Selection.activeGameObject.GetComponentInParent<CityModuleHouse>();
                    if (hh != null) foreach (var b in UnityEngine.Object.FindObjectsByType<CCHouseBuild>(FindObjectsInactive.Include, FindObjectsSortMode.None)) if (b.House == hh) site = b;
                }
            }
            if (site == null)
            {
                var all = UnityEngine.Object.FindObjectsByType<CCHouseBuild>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                if (all.Length == 1) site = all[0];
            }
            if (site == null || site.House == null) { Debug.LogError("[Бригады] выдели дом или «Стройка — …»"); return; }
            CityModuleHouse house = site.House;
            var log = new StringBuilder("БРИГАДЫ → починка «" + site.name + "»\n");
            s_matLogged = false;
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            house.Reindex();
            Bounds hb = HouseBounds(house);
            RoofSpots(house, hb, out Vector3 spotSite, out Vector3 spotDeliv, out Vector3 spotRest, out float spacing, log);
            var scene = site.gameObject.scene;

            Transform Place(string name, Vector3 at)
            {
                GameObject g = FindRoot(scene, name);
                if (g == null) { log.AppendLine("  ⚠ нет «" + name + "»"); return null; }
                Undo.RecordObject(g.transform, "Перенос");
                foreach (Transform ch in g.transform) Undo.RecordObject(ch, "Перенос");
                CCArena.Layout(g.transform, at, spacing);
                log.AppendLine("  «" + name + "» → " + at.ToString("F1"));
                return g.transform;
            }
            Undo.RecordObject(site, "Арена");
            site.SiteStocks = Place("Склады у дома", spotSite);
            site.DeliveryStocks = Place("Склад доставки", spotDeliv);
            site.AutoArena = true;

            CCCrewBoss boss = null;
            foreach (var b in UnityEngine.Object.FindObjectsByType<CCCrewBoss>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                foreach (var br in b.Brigades) if (br.Site == site) boss = b;
            GameObject model = FindCatModel(log);
            if (boss != null)
            {
                Undo.RecordObject(boss, "Материал котов");
                if (boss.CatMaterial == null) boss.CatMaterial = PickCatMaterial(model);
                if (boss.CatMaterial == null) log.AppendLine("  ⚠ материал котов не нашёл — перетащи его в поле «Cat Material» у «Прораб (бригады)»");
                EditorUtility.SetDirty(boss);
                Undo.RecordObject(boss.transform, "Перенос");
                boss.transform.position = spotRest;
                site.Camp = boss.transform;
                foreach (var br in boss.Brigades)
                    if (br.RestPoint != null) { Undo.RecordObject(br.RestPoint, "Перенос"); br.RestPoint.position = spotRest; }
                int k = 0, total = 0;
                foreach (var br in boss.Brigades) total += br.Cats.Count;
                foreach (var br in boss.Brigades)
                    foreach (var cat in br.Cats)
                    {
                        if (cat == null) continue;
                        Undo.RecordObject(cat.transform, "Перенос");
                        cat.transform.position = CatSpot(spotRest, k++, total);
                        if (cat.Visual != null) ApplyCatMaterial(cat.Visual.gameObject, boss.CatMaterial, log);
                    }
                log.AppendLine($"  прораб и {k} котов → {spotRest:F1}");
            }
            else log.AppendLine("  ⚠ не нашёл прораба этой стройки");

            GameObject nav = FindRoot(scene, "Навмеш бригад");
            if (nav != null && nav.TryGetComponent(out CCCrewNavMesh nm))
            {
                Undo.RecordObject(nav.transform, "Навмеш"); Undo.RecordObject(nm, "Навмеш");
                nav.transform.position = hb.center;
                nm.Size = new Vector3(hb.size.x + 30f, hb.size.y + 20f, hb.size.z + 30f);
                EditorUtility.SetDirty(nm);
            }
            EditorUtility.SetDirty(site);
            log.AppendLine("  при каждом запуске стройка сама найдёт этаж арены и переставит склады, бытовку и котов (галка Auto Arena у стройки)");
            EditorSceneManager.MarkSceneDirty(scene);
            Undo.CollapseUndoOperations(group);
            Debug.Log(log.Append("Сохрани сцену.").ToString(), site);
        }

        private static CCHouseBuild SiteFromSelection()
        {
            CCHouseBuild site = null;
            if (Selection.activeGameObject != null)
            {
                site = Selection.activeGameObject.GetComponentInParent<CCHouseBuild>();
                if (site == null)
                {
                    var hh = Selection.activeGameObject.GetComponentInParent<CityModuleHouse>();
                    if (hh != null) foreach (var b in UnityEngine.Object.FindObjectsByType<CCHouseBuild>(FindObjectsInactive.Include, FindObjectsSortMode.None)) if (b.House == hh) site = b;
                }
            }
            if (site == null)
            {
                var all = UnityEngine.Object.FindObjectsByType<CCHouseBuild>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                if (all.Length == 1) site = all[0];
            }
            return site;
        }

        /// <summary>
        /// v106. Два рабочих крана по диагональным углам крыши-арены: мачта у угла на земле (привязана к этажам),
        /// поддоны на земле (роль Ground, пополняются сами), площадка на крыше (5 штабелей, роль Delivery — носильщики разносят),
        /// кот-стропальщик внизу и кот-приёмщик наверху. Центральный «Склад доставки» перестаёт пополняться сам — материал теперь везут краны.
        /// </summary>
        [MenuItem("CatCooks/Стройка/Бригады/5. Краны бригад по углам дома", priority = 5)]
        public static void BuildCranes()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[Бригады] выйди из Play"); return; }
            CCHouseBuild site = SiteFromSelection();
            if (site == null || site.House == null) { Debug.LogError("[Бригады] выдели дом или «Стройка — …»"); return; }
            if (UnityEngine.Object.FindObjectsByType<CCWorkCrane>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length > 0)
            { Debug.LogError("[Бригады] краны уже есть в сцене — удали «Кран бригад …», «Площадка крана …», «Поддоны у крана …» и котов крана, чтобы собрать заново"); return; }
            CityModuleHouse h = site.House;
            var scene = site.gameObject.scene;
            var log = new StringBuilder("БРИГАДЫ → краны у дома «" + h.name + "»\n");
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            try
            {
                h.Reindex();
                CCArena.Spots a = CCArena.Find(h);
                if (!a.Ok) { Debug.LogError("[Бригады] не нашёл крышу-арену у дома"); return; }
                int F = a.Floor;
                float P = h.Pitch, HH = h.Height;
                int minX = int.MaxValue, maxX = int.MinValue, minZ = int.MaxValue, maxZ = int.MinValue, lowY = int.MaxValue;
                var free = new List<Vector2Int>();
                foreach (var c in h.Cells)
                {
                    if (c == null) continue;
                    lowY = Mathf.Min(lowY, c.Y);
                    if (c.Y != F - 1 || !CityModuleHouse.HasSlab(c.Kind) || (c.GhostParts & 11) != 0) continue;
                    minX = Mathf.Min(minX, c.X); maxX = Mathf.Max(maxX, c.X); minZ = Mathf.Min(minZ, c.Z); maxZ = Mathf.Max(maxZ, c.Z);
                    if (h.Find(c.X, F, c.Z) == null) free.Add(new Vector2Int(c.X, c.Z));
                }
                if (free.Count == 0) { Debug.LogError("[Бригады] на крыше нет свободных клеток для площадок кранов"); return; }
                Bounds hb = HouseBounds(h);
                GameObject model = FindCatModel(log);
                CCCrewBoss boss = null;
                foreach (var b in UnityEngine.Object.FindObjectsByType<CCCrewBoss>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    foreach (var br in b.Brigades) if (br.Site == site) boss = b;
                s_matLogged = false;
                s_buildMat = boss != null && boss.CatMaterial != null ? boss.CatMaterial : PickCatMaterial(model);
                GameObject catsRootGo = FindRoot(scene, "Коты бригад");
                Transform catsRoot = catsRootGo != null ? catsRootGo.transform : null;
                CCCargo[] kinds = { CCCargo.Steel, CCCargo.Slab, CCCargo.Brick, CCCargo.Glass, CCCargo.Pipes };
                int[,] corners = { { minX, minZ, -1, -1 }, { maxX, maxZ, 1, 1 } };

                for (int k = 0; k < 2; k++)
                {
                    int cx = corners[k, 0], cz = corners[k, 1], sx = corners[k, 2], sz = corners[k, 3];
                    Vector3 cl = h.LocalPos(cx, F, cz) + new Vector3(sx * P * 0.5f, 0f, sz * P * 0.5f);
                    Vector3 roofCorner = h.transform.TransformPoint(cl);
                    Vector3 outward = h.transform.TransformDirection(new Vector3(sx, 0f, sz)); outward.y = 0f; outward.Normalize();
                    Vector3 side = new Vector3(-outward.z, 0f, outward.x);
                    Vector3 baseXZ = roofCorner + outward * 2.2f;
                    float groundY = GroundBelow(baseXZ, roofCorner.y + 2f, hb.min.y);
                    Vector3 basePos = new Vector3(baseXZ.x, groundY, baseXZ.z);
                    float mastH = Mathf.Max(hb.max.y, roofCorner.y) + 4f - groundY;

                    // площадка на крыше — свободная клетка ближе к углу
                    Vector2Int padCell = free[0]; float bd = float.MaxValue;
                    foreach (var f in free) { float d = (f - new Vector2Int(cx, cz)).sqrMagnitude; if (d < bd) { bd = d; padCell = f; } }
                    Vector3 padPos = SnapDown(h.transform.TransformPoint(h.LocalPos(padCell.x, F, padCell.y)) + Vector3.up * 0.05f);
                    // поддоны на земле — дальше от дома
                    Vector3 palPos = basePos + outward * 5f;
                    palPos.y = GroundBelow(palPos, groundY + 3f, groundY);

                    var craneGo = New("Кран бригад " + (k + 1), null, basePos, scene);
                    Undo.AddComponent<NetworkObject>(craneGo);
                    var crane = Undo.AddComponent<CCWorkCrane>(craneGo);

                    var padG = New("Площадка крана " + (k + 1), null, padPos, scene);
                    var palG = New("Поддоны у крана " + (k + 1), null, palPos, scene);
                    palG.transform.rotation = Quaternion.LookRotation(outward);
                    for (int i = 0; i < kinds.Length; i++)
                    {
                        Stock(padG.transform, kinds[i], CCStockRole.Delivery, 8, 0, 0f, Vector3.zero);
                        Stock(palG.transform, kinds[i], CCStockRole.Ground, 30, 15, 5f, Vector3.zero);
                    }
                    CCArena.Layout(padG.transform, padPos, Mathf.Clamp(P * 0.22f, 0.8f, 1.4f));
                    CCArena.Layout(palG.transform, palPos, 1.8f);
                    foreach (Transform t in padG.transform) { var st = t.GetComponent<CCMaterialStock>(); if (st != null) crane.Pads.Add(st); }
                    foreach (Transform t in palG.transform) { var st = t.GetComponent<CCMaterialStock>(); if (st != null) crane.Pallets.Add(st); }

                    float need = 0f;
                    foreach (var st in crane.Pads) need = Mathf.Max(need, Vector3.ProjectOnPlane(st.transform.position - basePos, Vector3.up).magnitude);
                    foreach (var st in crane.Pallets) need = Mathf.Max(need, Vector3.ProjectOnPlane(st.transform.position - basePos, Vector3.up).magnitude);
                    crane.MastHeight = mastH;
                    crane.JibLength = Mathf.Clamp(need + 1.5f, 6f, 40f);
                    crane.MinRadius = 1.5f;
                    for (int y = lowY; y <= F - 1; y++)
                        if (h.Find(cx, y, cz) != null)
                            crane.Ties.Add(h.transform.TransformPoint(new Vector3(cl.x, y * HH + HH * 0.6f, cl.z)));

                    crane.Rigger = Cat(catsRoot, model, "Стропальщик крана " + (k + 1), SnapDown(basePos + outward * 3f + side * 1.5f + Vector3.up * 0.5f));
                    crane.Receiver = Cat(catsRoot, model, "Приёмщик крана " + (k + 1), CCArena.CatSpot(padPos, 0, 1));
                    EditorUtility.SetDirty(crane);
                    log.AppendLine($"  кран {k + 1}: угол [{cx},{cz}], мачта {mastH:0.#} м, стрела {crane.JibLength:0.#} м, площадка на крыше [{padCell.x},{padCell.y}], креплений к этажам {crane.Ties.Count}");
                }
                s_buildMat = null;

                if (site.DeliveryStocks != null)
                    foreach (Transform t in site.DeliveryStocks)
                    {
                        var st = t.GetComponent<CCMaterialStock>();
                        if (st == null) continue;
                        Undo.RecordObject(st, "Доставка — краны");
                        st.RefillSeconds = 0f;
                        EditorUtility.SetDirty(st);
                    }
                log.AppendLine("  «Склад доставки» больше не пополняется сам — материал поднимают краны (вернуть: Refill Seconds у штабелей)");
                log.AppendLine("  коты крана: стропальщик внизу у поддонов, приёмщик на крыше у площадки (голубая метка)");
                FixSceneIds(scene, log);
                EditorSceneManager.MarkSceneDirty(scene);
                Undo.CollapseUndoOperations(group);
                Debug.Log(log.Append("Сохрани сцену. Кран собирается из блоков при запуске (в редакторе — жёлтый контур).").ToString(), site);
            }
            catch (Exception e)
            {
                s_buildMat = null;
                Undo.RevertAllDownToGroup(group);
                Debug.LogError("[Бригады] ✖ " + e.Message + "\n" + e.StackTrace);
            }
        }

        // ═════════════ v107: краны бригад из моделей, которые поставил сам ═════════════

        /// <summary>
        /// Выдели в сцене модели башенных кранов (одну или несколько) → меню. Для каждой: поворотная часть и каретка по именам деталей
        /// модели (как у большого крана), управление — только боты (CCWorkCrane, игрок не садится), крепления к этажам,
        /// площадка на крыше в зоне стрелы, поддоны на земле снаружи, стропальщик внизу и приёмщик наверху — по одному на кран.
        /// Старые краны из блоков (меню 5) убираются вместе с их площадками, поддонами и котами.
        /// </summary>
        [MenuItem("CatCooks/Стройка/Бригады/6. Краны бригад из выделенных моделей", priority = 6)]
        public static void CranesFromModels()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[Бригады] выйди из Play"); return; }
            var models = new List<Transform>();
            foreach (GameObject g in Selection.gameObjects)
            {
                Transform m = FindCraneModel(g.transform);
                if (m != null && !models.Contains(m)) models.Add(m);
            }
            if (models.Count == 0) { Debug.LogError("[Бригады] выдели модели кранов в сцене (в модели должна быть деталь «static part of rotation»)"); return; }
            CCHouseBuild site = null; float best = float.MaxValue;
            foreach (var b in UnityEngine.Object.FindObjectsByType<CCHouseBuild>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (b.House == null) continue;
                float d = (b.House.transform.position - models[0].position).sqrMagnitude;
                if (d < best) { best = d; site = b; }
            }
            if (site == null) { Debug.LogError("[Бригады] нет стройки в сцене — сначала «1. Стройка у выбранного дома»"); return; }
            var scene = site.gameObject.scene;
            var log = new StringBuilder("БРИГАДЫ → краны из моделей у дома «" + site.House.name + "»\n");
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            try
            {
                foreach (var old in UnityEngine.Object.FindObjectsByType<CCWorkCrane>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (old.Slew == null) RemoveCrane(old, log);

                CityModuleHouse h = site.House;
                h.Reindex();
                CCArena.Spots a = CCArena.Find(h);
                if (!a.Ok) { Debug.LogError("[Бригады] не нашёл крышу-арену у дома"); return; }
                Bounds hb = HouseBounds(h);
                GameObject catModel = FindCatModel(log);
                CCCrewBoss boss = null;
                foreach (var b in UnityEngine.Object.FindObjectsByType<CCCrewBoss>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    foreach (var br in b.Brigades) if (br.Site == site) boss = b;
                s_matLogged = false;
                s_buildMat = boss != null && boss.CatMaterial != null ? boss.CatMaterial : PickCatMaterial(catModel);
                GameObject catsRootGo = FindRoot(scene, "Коты бригад");
                int k = 0;
                foreach (Transform m in models)
                {
                    k++;
                    if (m.GetComponent<CCWorkCrane>() != null) { log.AppendLine($"  «{m.name}» — уже кран бригад, пропускаю (удали компонент CCWorkCrane, чтобы собрать заново)"); continue; }
                    SetupCraneModel(m, site, h, a, hb, k, catModel, catsRootGo != null ? catsRootGo.transform : null, log);
                }
                s_buildMat = null;
                if (site.DeliveryStocks != null)
                    foreach (Transform t in site.DeliveryStocks)
                    {
                        var st = t.GetComponent<CCMaterialStock>();
                        if (st == null) continue;
                        Undo.RecordObject(st, "Доставка — краны");
                        st.RefillSeconds = 0f;
                        EditorUtility.SetDirty(st);
                    }
                log.AppendLine("  «Склад доставки» не пополняется сам — материал поднимают краны");
                FixSceneIds(scene, log);
                EditorSceneManager.MarkSceneDirty(scene);
                Undo.CollapseUndoOperations(group);
                Debug.Log(log.Append("Сохрани сцену.").ToString(), site);
            }
            catch (Exception e)
            {
                s_buildMat = null;
                Undo.RevertAllDownToGroup(group);
                Debug.LogError("[Бригады] ✖ " + e.Message + "\n" + e.StackTrace);
            }
        }

        private static Transform FindCraneModel(Transform t)
        {
            for (Transform p = t; p != null; p = p.parent)
                foreach (Transform c in p) if (c.name.ToLowerInvariant().Contains("static part of rotation")) return p;
            foreach (Transform d in t.GetComponentsInChildren<Transform>(true))
                if (d.name.ToLowerInvariant().Contains("static part of rotation") && d.parent != null) return d.parent;
            return null;
        }

        private static void RemoveCrane(CCWorkCrane c, StringBuilder log)
        {
            var kill = new HashSet<GameObject>();
            foreach (var st in c.Pads) if (st != null) kill.Add(st.transform.parent != null && st.transform.parent.name.StartsWith("Площадка крана") ? st.transform.parent.gameObject : st.gameObject);
            foreach (var st in c.Pallets) if (st != null) kill.Add(st.transform.parent != null && st.transform.parent.name.StartsWith("Поддоны у крана") ? st.transform.parent.gameObject : st.gameObject);
            if (c.Rigger != null) kill.Add(c.Rigger.gameObject);
            if (c.Receiver != null) kill.Add(c.Receiver.gameObject);
            string n = c.name;
            kill.Add(c.gameObject);
            foreach (var g in kill) if (g != null) Undo.DestroyObjectImmediate(g);
            log.AppendLine($"  убран старый «{n}» (кран из блоков) с площадкой, поддонами и котами");
        }

        private static bool CrHasMesh(Transform t) => t.GetComponentInChildren<Renderer>(true) != null;

        private static Bounds CrBounds(Transform t)
        {
            bool any = false; Bounds b = new Bounds(t.position, Vector3.zero);
            foreach (Renderer r in t.GetComponentsInChildren<Renderer>(true)) { if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds); }
            return b;
        }

        private static Bounds CrBounds(List<Transform> ts)
        {
            bool any = false; Bounds b = default;
            foreach (Transform t in ts) { Bounds x = CrBounds(t); if (!any) { b = x; any = true; } else b.Encapsulate(x); }
            return b;
        }

        private static float CrHalfAlong(Bounds b, Vector3 d) => Mathf.Abs(d.x) * b.extents.x + Mathf.Abs(d.z) * b.extents.z;

        private static Transform CrFind(List<Transform> ts, string part)
        {
            foreach (Transform t in ts) if (t.name.ToLowerInvariant().Contains(part)) return t;
            return null;
        }

        private static Transform CrNode(Transform parent, string name, Vector3 pos, Quaternion rot)
        {
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, name);
            go.transform.SetParent(parent, true);
            go.transform.SetPositionAndRotation(pos, rot);
            return go.transform;
        }

        private static void SetupCraneModel(Transform model, CCHouseBuild site, CityModuleHouse h, CCArena.Spots arena, Bounds hb, int k,
                                            GameObject catModel, Transform catsRoot, StringBuilder log)
        {
            GameObject outer = PrefabUtility.GetOutermostPrefabInstanceRoot(model.gameObject);
            if (outer != null) PrefabUtility.UnpackPrefabInstance(outer, PrefabUnpackMode.Completely, InteractionMode.UserAction);
            var parts = new List<Transform>();
            foreach (Transform t in model) parts.Add(t);
            Transform ring = CrFind(parts, "static part of rotation");
            Bounds ringB = CrBounds(ring);
            float ringTop = ringB.max.y;
            Vector3 axis = new Vector3(ringB.center.x, ringTop, ringB.center.z);

            var trolleyParts = new List<Transform>();
            var slewParts = new List<Transform>();
            var staticParts = new List<Transform>();
            foreach (Transform t in parts)
            {
                string n = t.name.ToLowerInvariant();
                if (n.Contains("sliding platform") || n.Contains("moving roller") || n.Contains("main roller")) { trolleyParts.Add(t); continue; }
                if (n.Contains("static part of rotation")) { staticParts.Add(t); continue; }
                if (n.Contains("rotating part of rotation")) { slewParts.Add(t); continue; }
                if (!CrHasMesh(t)) continue;
                if (CrBounds(t).center.y > ringTop) slewParts.Add(t); else staticParts.Add(t);
            }
            if (trolleyParts.Count == 0) throw new InvalidOperationException($"в модели «{model.name}» нет каретки («sliding platform»)");

            // земля под краном (до коллайдеров крана)
            float groundY = ringB.min.y - 50f;
            foreach (RaycastHit hit in Physics.RaycastAll(axis + Vector3.down * 0.5f, Vector3.down, 2000f, ~0, QueryTriggerInteraction.Ignore))
                if (!hit.transform.IsChildOf(model) && hit.point.y > groundY) groundY = hit.point.y;
            if (groundY < ringB.min.y - 49f) groundY = CrBounds(model).min.y;

            Transform slew = CrNode(model, "Поворотная часть", axis, model.rotation);
            foreach (Transform t in slewParts) Undo.SetTransformParent(t, slew, "Поворотная часть");
            Bounds trolleyB = CrBounds(trolleyParts);
            Transform trolley = CrNode(slew, "Каретка", trolleyB.center, slew.rotation);
            foreach (Transform t in trolleyParts) Undo.SetTransformParent(t, trolley, "Каретка");

            Vector3 d = Vector3.ProjectOnPlane(trolleyB.center - axis, Vector3.up);
            if (d.sqrMagnitude < 1e-4f) throw new InvalidOperationException("каретка на оси башни — не понять, куда стрела");
            d.Normalize();
            float t0 = Vector3.Dot(trolleyB.center - axis, d);
            float trolleyHalf = CrHalfAlong(trolleyB, d);
            Transform jib = CrFind(slewParts, "crane boom forward");
            float tip = jib != null ? Vector3.Dot(CrBounds(jib).center - axis, d) + CrHalfAlong(CrBounds(jib), d) : t0 * 2.5f;
            var range = new Vector2(Mathf.Max(CrHalfAlong(ringB, d) + trolleyHalf + 0.5f, 1f), Mathf.Max(t0 + 0.5f, tip - trolleyHalf - 0.3f));
            var sheaves = trolleyParts.FindAll(x => x.name.ToLowerInvariant().Contains("main roller"));
            Bounds sb = sheaves.Count > 0 ? CrBounds(sheaves) : trolleyB;
            Transform ropeTop = CrNode(trolley, "Блок троса", new Vector3(sb.center.x, sb.min.y, sb.center.z), trolley.rotation);

            // коллайдеры — только у неподвижной башни (игрок и коты упираются, навмеш её обходит)
            int cols = 0;
            foreach (Transform t in staticParts)
                foreach (MeshFilter mf in t.GetComponentsInChildren<MeshFilter>(true))
                    if (mf.sharedMesh != null && mf.GetComponent<Collider>() == null) { var mc = Undo.AddComponent<MeshCollider>(mf.gameObject); mc.sharedMesh = mf.sharedMesh; cols++; }

            Undo.AddComponent<NetworkObject>(model.gameObject);
            var crane = Undo.AddComponent<CCWorkCrane>(model.gameObject);
            crane.Slew = slew; crane.Trolley = trolley; crane.RopeTop = ropeTop;
            crane.JibLocalDir = slew.InverseTransformDirection(d).normalized;
            crane.TrolleyRange = range;
            crane.MinRadius = range.x; crane.JibLength = range.y;
            crane.MastHeight = Mathf.Max(4f, axis.y - model.position.y);
            crane.HoistSpeed = Mathf.Clamp((ropeTop.position.y - groundY) / 12f, 2f, 8f);
            crane.TrolleySpeed = Mathf.Clamp((range.y - range.x) / 8f, 1.5f, 6f);

            // площадка на крыше: свободная клетка в зоне стрелы, ближе к крану
            int F = arena.Floor;
            float P = h.Pitch, HH = h.Height;
            Vector3 padPos = Vector3.zero; bool havePad = false; float bestPad = float.MaxValue;
            int lowY = int.MaxValue;
            foreach (var c in h.Cells)
            {
                if (c == null) continue;
                lowY = Mathf.Min(lowY, c.Y);
                if (c.Y != F - 1 || !CityModuleHouse.HasSlab(c.Kind) || (c.GhostParts & 11) != 0 || h.Find(c.X, F, c.Z) != null) continue;
                Vector3 w = h.transform.TransformPoint(h.LocalPos(c.X, F, c.Z));
                float dist = Vector3.ProjectOnPlane(w - axis, Vector3.up).magnitude;
                float score = dist + (dist < range.x + 0.5f || dist > range.y - 0.8f ? 1000f : 0f);
                if (score < bestPad) { bestPad = score; padPos = w; havePad = true; }
            }
            if (!havePad) throw new InvalidOperationException("на крыше нет свободной клетки для площадки крана");
            if (bestPad >= 1000f) log.AppendLine($"  ⚠ «{model.name}»: свободная крыша дальше стрелы ({range.y:0.#} м) — площадка у края, подвинь кран ближе к дому");
            padPos = SnapDown(padPos + Vector3.up * 0.05f);

            // поддоны на земле: от дома наружу, в зоне стрелы
            Vector3 outward = Vector3.ProjectOnPlane(axis - hb.center, Vector3.up);
            outward = outward.sqrMagnitude > 0.01f ? outward.normalized : Vector3.forward;
            float palDist = Mathf.Clamp(CrHalfAlong(ringB, outward) + 4f, range.x + 1f, range.y - 1f);
            Vector3 palPos = axis + outward * palDist;
            palPos.y = GroundBelow(palPos, axis.y, groundY);
            Vector3 side = new Vector3(-outward.z, 0f, outward.x);

            var padG = New("Склад деталей у крана — " + model.name, null, padPos, model.gameObject.scene);
            var palG = New("Поддоны у крана — " + model.name, null, palPos, model.gameObject.scene);
            palG.transform.rotation = Quaternion.LookRotation(outward);
            CCCargo[] kinds = { CCCargo.Steel, CCCargo.Slab, CCCargo.Brick, CCCargo.Glass, CCCargo.Pipes };
            foreach (CCCargo kind in kinds)
            {
                Stock(padG.transform, kind, CCStockRole.Site, 8, 2, 0f, Vector3.zero);
                Stock(palG.transform, kind, CCStockRole.Ground, 30, 15, 5f, Vector3.zero);
            }
            CCArena.Layout(padG.transform, padPos, Mathf.Clamp(P * 0.22f, 0.8f, 1.4f));
            CCArena.Layout(palG.transform, palPos, 1.8f);
            foreach (Transform t in padG.transform) { var st = t.GetComponent<CCMaterialStock>(); if (st != null) crane.Pads.Add(st); }
            foreach (Transform t in palG.transform) { var st = t.GetComponent<CCMaterialStock>(); if (st != null) crane.Pallets.Add(st); }

            // крепления к этажам: от оси башни до ближайшей стены дома на каждом этаже ниже крыши
            for (int y = lowY; y <= F - 1; y++)
            {
                bool any = false; Bounds fb = default;
                foreach (var c in h.Cells)
                {
                    if (c == null || c.Y != y) continue;
                    Vector3 lc = h.LocalPos(c.X, y, c.Z);
                    for (int i = 0; i < 4; i++)
                    {
                        Vector3 w = h.transform.TransformPoint(lc + new Vector3((i & 1) == 0 ? -P * 0.5f : P * 0.5f, HH * 0.6f, (i & 2) == 0 ? -P * 0.5f : P * 0.5f));
                        if (!any) { fb = new Bounds(w, Vector3.zero); any = true; } else fb.Encapsulate(w);
                    }
                }
                if (!any) continue;
                Vector3 at = new Vector3(axis.x, fb.center.y, axis.z);
                Vector3 wall = new Vector3(Mathf.Clamp(at.x, fb.min.x, fb.max.x), at.y, Mathf.Clamp(at.z, fb.min.z, fb.max.z));
                float gap = Vector3.Distance(wall, at);
                if (gap > 0.3f && gap < 15f) crane.Ties.Add(wall);
            }

            // коты крана: по одному
            crane.LoadUnits = 2;
            palPos = PlacePallets(crane, palG.transform, hb, log);
            crane.Rigger = Cat(catsRoot, catModel, "Стропальщик крана — " + model.name, RiggerSpot(crane, palPos, hb));
            crane.Receiver = Cat(catsRoot, catModel, "Приёмщик крана — " + model.name, CCArena.CatSpot(padPos, 0, 1));
            EditorUtility.SetDirty(crane);
            log.AppendLine($"  «{model.name}»: поворот — {slewParts.Count} деталей, каретка — {trolleyParts.Count}; стрела {range.x:0.#}…{range.y:0.#} м, " +
                           $"блок троса над землёй {ropeTop.position.y - groundY:0.#} м; креплений к этажам {crane.Ties.Count}; коллайдеров башни {cols}");
        }

        /// <summary>Неподвижная часть крана (фундамент, башня): границы — чтобы поддоны и кот не встали на фундамент.</summary>
        private static Bounds CraneBaseBounds(CCWorkCrane crane)
        {
            bool any = false; Bounds b = new Bounds(crane.transform.position, Vector3.zero);
            foreach (Renderer r in crane.GetComponentsInChildren<Renderer>(true))
            {
                if (crane.Slew != null && r.transform.IsChildOf(crane.Slew)) continue;
                if (r.transform.name == "Крюк" || (r.transform.parent != null && r.transform.parent.name == "Крюк")) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            return b;
        }

        /// <summary>Уровень дороги/тротуара под точкой: самый верхний пол, который не кран и не поддоны.</summary>
        private static float RoadBelow(Vector3 p, float fromY, Transform crane, Transform pallets, float fallback)
        {
            Physics.SyncTransforms();
            float best = float.MinValue;
            foreach (RaycastHit hit in Physics.RaycastAll(new Vector3(p.x, fromY, p.z), Vector3.down, 2000f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (crane != null && hit.transform.IsChildOf(crane)) continue;
                if (pallets != null && hit.transform.IsChildOf(pallets)) continue;
                if (hit.transform.GetComponentInParent<CCCrewCat>() != null) continue;
                if (hit.point.y > best) best = hit.point.y;
            }
            return best > float.MinValue ? best : fallback;
        }

        /// <summary>Поддоны — на уровне дороги, снаружи от дома, за фундаментом крана, в зоне стрелы.</summary>
        private static Vector3 PlacePallets(CCWorkCrane crane, Transform palG, Bounds hb, StringBuilder log)
        {
            Vector3 axis = crane.Slew != null ? crane.Slew.position : crane.transform.position;
            Bounds cb = CraneBaseBounds(crane);
            Vector3 outward = Vector3.ProjectOnPlane(axis - hb.center, Vector3.up);
            outward = outward.sqrMagnitude > 0.01f ? outward.normalized : Vector3.forward;
            float baseHalf = Mathf.Max(Mathf.Abs(outward.x) * cb.extents.x + Mathf.Abs(outward.z) * cb.extents.z, 1f);
            float rMin = crane.Slew != null ? crane.TrolleyRange.x : crane.MinRadius, rMax = crane.Slew != null ? crane.TrolleyRange.y : crane.JibLength;
            float want = baseHalf + 3f;
            float dist = Mathf.Clamp(want, rMin + 1f, rMax - 1f);
            if (want > rMax - 1f) log?.AppendLine($"  ⚠ «{crane.name}»: фундамент шире зоны стрелы — поддоны у края фундамента");
            Vector3 p = axis + outward * dist;
            p.y = RoadBelow(p, axis.y, crane.transform, palG, cb.min.y);
            Undo.RecordObject(palG, "Поддоны");
            foreach (Transform ch in palG) Undo.RecordObject(ch, "Поддоны");
            palG.rotation = Quaternion.LookRotation(outward);
            palG.position = p;
            var stocks = new List<Transform>();
            foreach (Transform ch in palG) if (ch.GetComponent<CCMaterialStock>() != null) stocks.Add(ch);
            for (int i = 0; i < stocks.Count; i++)
            {
                stocks[i].localPosition = new Vector3((i - (stocks.Count - 1) * 0.5f) * 1.8f, 0f, 0f);
                Vector3 w = stocks[i].position;
                w.y = RoadBelow(w, axis.y, crane.transform, palG, p.y);
                stocks[i].position = w;
            }
            return p;
        }

        private static Vector3 RiggerSpot(CCWorkCrane crane, Vector3 palPos, Bounds hb)
        {
            Vector3 axis = crane.Slew != null ? crane.Slew.position : crane.transform.position;
            Vector3 outward = Vector3.ProjectOnPlane(palPos - axis, Vector3.up).normalized;
            Vector3 side = new Vector3(-outward.z, 0f, outward.x);
            Vector3 p = palPos + outward * 2.5f + side * 2f;
            p.y = RoadBelow(p, axis.y, crane.transform, null, palPos.y);
            return p;
        }

        /// <summary>
        /// v108. СКЛАДЫ ДЕТАЛЕЙ У КРАНОВ. Для кранов из моделей: площадка крана на крыше становится складом деталей
        /// (строители бегают сюда), поддоны — на уровень дороги за фундаментом, стропальщик — рядом с ними.
        /// Центральные «Склады у дома» и «Склад доставки» убираются; носильщики становятся строителями (детали теперь большие — нужны руки).
        /// </summary>
        [MenuItem("CatCooks/Стройка/Бригады/7. Склады деталей у кранов (убрать центральные)", priority = 7)]
        public static void DepotsAtCranes()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[Бригады] выйди из Play"); return; }
            var cranes = new List<CCWorkCrane>();
            foreach (var c in UnityEngine.Object.FindObjectsByType<CCWorkCrane>(FindObjectsInactive.Include, FindObjectsSortMode.None)) if (c.Slew != null) cranes.Add(c);
            if (cranes.Count == 0) { Debug.LogError("[Бригады] нет кранов из моделей — сначала «6. Краны бригад из выделенных моделей»"); return; }
            CCHouseBuild site = null; float best = float.MaxValue;
            foreach (var b in UnityEngine.Object.FindObjectsByType<CCHouseBuild>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (b.House == null) continue;
                float d = (b.House.transform.position - cranes[0].transform.position).sqrMagnitude;
                if (d < best) { best = d; site = b; }
            }
            if (site == null) { Debug.LogError("[Бригады] нет стройки в сцене"); return; }
            var log = new StringBuilder("БРИГАДЫ → склады деталей у кранов\n");
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Bounds hb = HouseBounds(site.House);
            foreach (var crane in cranes)
            {
                Undo.RecordObject(crane, "Кран");
                crane.LoadUnits = 2;
                Transform padG = null;
                foreach (var st in crane.Pads)
                {
                    if (st == null) continue;
                    Undo.RecordObject(st, "Склад деталей");
                    st.Role = CCStockRole.Site; st.Max = 8; st.StartCount = Mathf.Max(st.StartCount, 2); st.RefillSeconds = 0f;
                    EditorUtility.SetDirty(st);
                    padG = st.transform.parent;
                }
                if (padG != null && padG.name.StartsWith("Площадка крана")) { Undo.RecordObject(padG.gameObject, "Имя"); padG.name = padG.name.Replace("Площадка крана", "Склад деталей у крана"); }
                Transform palG = null;
                foreach (var st in crane.Pallets) if (st != null) { palG = st.transform.parent; break; }
                if (palG != null)
                {
                    Vector3 pal = PlacePallets(crane, palG, hb, log);
                    if (crane.Rigger != null) { Undo.RecordObject(crane.Rigger.transform, "Стропальщик"); crane.Rigger.transform.position = RiggerSpot(crane, pal, hb); }
                    log.AppendLine($"  «{crane.name}»: поддоны на дороге (высота {pal.y:0.0}), площадка на крыше — склад деталей для строителей");
                }
                EditorUtility.SetDirty(crane);
            }
            // центральные склады — убрать
            Undo.RecordObject(site, "Склады");
            foreach (Transform t in new[] { site.SiteStocks, site.DeliveryStocks })
                if (t != null) { log.AppendLine($"  убран «{t.name}»"); Undo.DestroyObjectImmediate(t.gameObject); }
            site.SiteStocks = null; site.DeliveryStocks = null;
            EditorUtility.SetDirty(site);
            // носильщики → строители
            foreach (var boss in UnityEngine.Object.FindObjectsByType<CCCrewBoss>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                Undo.RecordObject(boss, "Бригады");
                foreach (var br in boss.Brigades)
                    if (br.Site == site && br.Role == CCCrewRole.Haulers) { br.Role = CCCrewRole.Builders; log.AppendLine($"  бригада «{br.Name}» теперь строит (таскает детали со складов у кранов)"); }
                EditorUtility.SetDirty(boss);
            }
            EditorSceneManager.MarkSceneDirty(site.gameObject.scene);
            Undo.CollapseUndoOperations(group);
            Debug.Log(log.Append("Сохрани сцену.").ToString(), site);
        }

        private static float GroundBelow(Vector3 xz, float fromY, float fallback)
        {
            Physics.SyncTransforms();
            return Physics.Raycast(new Vector3(xz.x, fromY, xz.z), Vector3.down, out RaycastHit hit, 500f, ~0, QueryTriggerInteraction.Ignore) ? hit.point.y : fallback;
        }

        private static GameObject FindRoot(UnityEngine.SceneManagement.Scene scene, string name)
        {
            foreach (GameObject g in scene.GetRootGameObjects()) if (g.name == name) return g;
            foreach (GameObject g in scene.GetRootGameObjects())
                foreach (Transform t in g.GetComponentsInChildren<Transform>(true)) if (t.name == name) return t.gameObject;
            return null;
        }

        /// <summary>Места на крыше-арене — тот же поиск, что делает стройка при каждом запуске (CCArena).</summary>
        private static void RoofSpots(CityModuleHouse h, Bounds hb, out Vector3 site, out Vector3 deliv, out Vector3 rest, out float spacing, StringBuilder log)
        {
            CCArena.Spots a = CCArena.Find(h);
            spacing = a.Spacing;
            if (!a.Ok)
            {
                Vector3 c0 = SnapDown(hb.center + Vector3.up * hb.extents.y);
                site = c0; deliv = SnapDown(c0 + Vector3.right * spacing * 3f); rest = SnapDown(c0 - Vector3.right * spacing * 3f);
                log?.AppendLine("  ⚠ свободной крыши не нашёл — всё в центр дома, подвинь руками");
                return;
            }
            site = a.Site; deliv = a.Deliv; rest = a.Rest;
            log?.AppendLine($"  крыша-арена: этаж {a.Floor}, свободных клеток {a.Free}; склады [{a.SiteCell.x},{a.SiteCell.y}], доставка [{a.DelivCell.x},{a.DelivCell.y}], бытовка [{a.RestCell.x},{a.RestCell.y}]");
        }

        /// <summary>Опустить точку на поверхность под ней (крыша), не дальше 6 м.</summary>
        private static Vector3 SnapDown(Vector3 p) => CCArena.SnapDown(p);

        private static Vector3 CatSpot(Vector3 center, int i, int n) => CCArena.CatSpot(center, i, n);

        /// <summary>
        /// Материал кота из папки модели: без шейдера меха и с текстурой; среди таких — с «кот/cat» в имени, иначе первый.
        /// Точнее — перетащи нужный в поле «Cat Material» у «Прораб (бригады)».
        /// </summary>
        private static Material PickCatMaterial(GameObject model)
        {
            string path = model != null ? AssetDatabase.GetAssetPath(model) : null;
            if (string.IsNullOrEmpty(path)) return null;
            string dir = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            Material best = null; int bestScore = int.MinValue;
            foreach (string g in AssetDatabase.FindAssets("t:Material", new[] { dir }))
            {
                string mp = AssetDatabase.GUIDToAssetPath(g);
                if (System.IO.Path.GetDirectoryName(mp).Replace('\\', '/') != dir) continue;              // только сама папка
                var m = AssetDatabase.LoadAssetAtPath<Material>(mp);
                if (m == null) continue;
                int score = 0;
                bool fur = m.shader != null && m.shader.name.IndexOf("Fur", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!fur) score += 10;
                if (m.mainTexture != null || (m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null)) score += 5;
                string n = m.name.ToLowerInvariant();
                if (n.Contains("кот") || n.Contains("cat")) score += 2;
                if (score > bestScore) { bestScore = score; best = m; }
            }
            return best;
        }

        private static bool s_matLogged;
        private static Material s_buildMat;          // материал котов текущей сборки (поле прораба или подобранный)

        /// <summary>Материал на все рендеры модели кота.</summary>
        private static void ApplyCatMaterial(GameObject look, Material m, StringBuilder log)
        {
            if (look == null || m == null) return;
            foreach (Renderer r in look.GetComponentsInChildren<Renderer>(true))
            {
                if (r.name == "Каска бригады") continue;
                Material[] arr = r.sharedMaterials;
                if (arr.Length == 0) arr = new Material[1];
                for (int i = 0; i < arr.Length; i++) arr[i] = m;
                Undo.RecordObject(r, "Материал кота");
                r.sharedMaterials = arr;
            }
            if (log != null && !s_matLogged) { s_matLogged = true; log.AppendLine("  материал котов: «" + m.name + "» (" + AssetDatabase.GetAssetPath(m) + ")"); }
        }

        // ───────── части ─────────

        private static GameObject New(string name, Transform parent, Vector3 pos, UnityEngine.SceneManagement.Scene scene)
        {
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, name);
            if (parent != null) Undo.SetTransformParent(go.transform, parent, name);
            else if (go.scene != scene) UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, scene);
            go.transform.position = pos;
            return go;
        }

        private static void Stock(Transform parent, CCCargo cargo, CCStockRole role, int max, int start, float refill, Vector3 local)
        {
            var go = new GameObject((role == CCStockRole.Site ? "У дома: " : "Доставка: ") + CCCrew.Name(cargo));
            Undo.RegisterCreatedObjectUndo(go, "Склад");
            Undo.SetTransformParent(go.transform, parent, "Склад");
            go.transform.localPosition = local; go.transform.localRotation = Quaternion.identity;
            Undo.AddComponent<NetworkObject>(go);
            var s = Undo.AddComponent<CCMaterialStock>(go);
            s.Cargo = cargo; s.Role = role; s.Max = max; s.StartCount = start; s.RefillSeconds = refill;
            EditorUtility.SetDirty(s);
        }

        private static CCCrewCat Cat(Transform parent, GameObject model, string name, Vector3 pos)
        {
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, name);
            if (parent != null) Undo.SetTransformParent(go.transform, parent, name);
            go.transform.position = pos;
            GameObject look;
            if (model != null)
            {
                look = EditorUtility.IsPersistent(model) ? (GameObject)PrefabUtility.InstantiatePrefab(model) : UnityEngine.Object.Instantiate(model);
                if (PrefabUtility.IsPartOfPrefabInstance(look)) PrefabUtility.UnpackPrefabInstance(look, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                Undo.RegisterCreatedObjectUndo(look, "Модель кота");
                Strip(look);
                ApplyCatMaterial(look, s_buildMat != null ? s_buildMat : PickCatMaterial(model), null);
            }
            else
            {
                look = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                UnityEngine.Object.DestroyImmediate(look.GetComponent<Collider>());
                look.transform.localScale = new Vector3(0.5f, 0.45f, 0.5f);
                Undo.RegisterCreatedObjectUndo(look, "Заглушка кота");
            }
            look.name = "Модель";
            Undo.SetTransformParent(look.transform, go.transform, "Модель");
            look.transform.localPosition = model == null ? Vector3.up * 0.45f : Vector3.zero;
            look.transform.localRotation = Quaternion.identity;

            Undo.AddComponent<NetworkObject>(go);
            var nt = Undo.AddComponent<NetworkTransform>(go);
            var ns = new SerializedObject(nt);
            SetBool(ns, "_clientAuthoritative", false);
            SetBool(ns, "_synchronizePosition", true);
            SetBool(ns, "_synchronizeRotation", true);
            SetBool(ns, "_synchronizeScale", false);
            var conf = ns.FindProperty("_componentConfiguration");
            if (conf != null) conf.enumValueIndex = Array.IndexOf(conf.enumNames, "Disabled");
            ns.ApplyModifiedPropertiesWithoutUndo();
            var agent = Undo.AddComponent<NavMeshAgent>(go);
            agent.radius = 0.3f; agent.height = 1f; agent.baseOffset = 0f;
            agent.enabled = false;
            var cat = Undo.AddComponent<CCCrewCat>(go);
            cat.Visual = look.transform;
            cat.Anim = look.GetComponentInChildren<Animator>();
            EditorUtility.SetDirty(cat);
            return cat;
        }

        private static void SetBool(SerializedObject so, string name, bool v) { var p = so.FindProperty(name); if (p != null) p.boolValue = v; }

        /// <summary>Из копии модели — убрать всё, кроме вида и аниматора (коллайдеры, тела, сеть, скрипты).</summary>
        private static void Strip(GameObject g)
        {
            foreach (var c in g.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.DestroyImmediate(c);
            foreach (var c in g.GetComponentsInChildren<Rigidbody>(true)) UnityEngine.Object.DestroyImmediate(c);
            // скрипты — с конца (зависимые обычно добавлены позже) и в несколько проходов (RequireComponent), сеть — последней
            for (int pass = 0; pass < 3; pass++)
            {
                MonoBehaviour[] all = g.GetComponentsInChildren<MonoBehaviour>(true);
                for (int i = all.Length - 1; i >= 0; i--)
                    if (all[i] != null && !(all[i] is NetworkObject) && !IsFur(all[i])) UnityEngine.Object.DestroyImmediate(all[i]);
            }
            foreach (var c in g.GetComponentsInChildren<NetworkObject>(true)) UnityEngine.Object.DestroyImmediate(c);
        }

        /// <summary>Мех (CatFurController и подобные) — оставляем: без него шейдер меха рисует только «голую» основу.</summary>
        private static bool IsFur(Component c) => c != null && c.GetType().Name.IndexOf("Fur", StringComparison.OrdinalIgnoreCase) >= 0;

        private static GameObject FindCatModel(StringBuilder log)
        {
            foreach (string q in new[] { "кот с гейм ригом t:Prefab", "кот с гейм ригом t:Model" })
                foreach (string g in AssetDatabase.FindAssets(q))
                {
                    var a = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(g));
                    if (a != null) { log.AppendLine("  модель кота: " + AssetDatabase.GUIDToAssetPath(g)); return a; }
                }
            foreach (GameObject root in EditorSceneManager.GetActiveScene().GetRootGameObjects())
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                    if (t.name.StartsWith("кот с гейм ригом"))
                    {
                        GameObject src = PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject);
                        log.AppendLine("  модель кота: из сцены «" + t.name + "»" + (src != null ? " (" + AssetDatabase.GetAssetPath(src) + ")" : ""));
                        return src != null ? src : t.gameObject;
                    }
            log.AppendLine("  ⚠ модели «кот с гейм ригом» не нашёл — коты-капсулы (замени модель потом: поле Visual у CCCrewCat)");
            return null;
        }

        private const string StylePath = "Assets/CatCooks/Crews/Styles/Характер стройки.asset";

        private static CCBuildStyle DefaultStyle(StringBuilder log)
        {
            var st = AssetDatabase.LoadAssetAtPath<CCBuildStyle>(StylePath);
            if (st != null) return st;
            System.IO.Directory.CreateDirectory("Assets/CatCooks/Crews/Styles");
            st = ScriptableObject.CreateInstance<CCBuildStyle>();
            AssetDatabase.CreateAsset(st, StylePath);
            AssetDatabase.SaveAssets();
            log.AppendLine("  создан характер стройки: " + StylePath);
            return st;
        }

        private static Material GhostMaterial(StringBuilder log)
        {
            var gm = global::CatCooks.Crews.EditorTools.CCGhostEditor.GhostMaterial();
            if (gm != null) return gm;
            var m = AssetDatabase.LoadAssetAtPath<Material>(GhostPath);
            if (m != null) return m;
            Shader sh = Shader.Find("CatCooks/Crew Ghost");
            if (sh == null) { log.AppendLine("  ⚠ нет шейдера CatCooks/Crew Ghost — чертёж будет невидим"); return null; }
            m = new Material(sh) { name = "CrewGhost" };
            AssetDatabase.CreateAsset(m, GhostPath);
            AssetDatabase.SaveAssets();
            return m;
        }

        private static Bounds HouseBounds(CityModuleHouse h)
        {
            bool any = false; Bounds b = new Bounds(h.transform.position, Vector3.one);
            Transform built = h.transform.Find(CityModuleHouse.BuiltName);
            foreach (Renderer r in built.GetComponentsInChildren<Renderer>(true))
            { if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds); }
            return b;
        }

        private static float Ground(Vector3 p, float fallback)
        {
            Physics.SyncTransforms();
            return Physics.Raycast(p + Vector3.up * 30f, Vector3.down, out RaycastHit h, 200f, ~0, QueryTriggerInteraction.Ignore) ? h.point.y : fallback;
        }

        /// <summary>FishNet раздаёт SceneId не чаще раза в 0.25 с — созданным пачкой объектам раздаём сами.</summary>
        private static void FixSceneIds(UnityEngine.SceneManagement.Scene scene, StringBuilder log)
        {
            var m = typeof(NetworkObject).GetMethod("CreateSceneId", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public,
                null, new[] { typeof(UnityEngine.SceneManagement.Scene), typeof(bool), typeof(int).MakeByRefType() }, null);
            if (m == null) { log.AppendLine("  ⚠ раздай сетевые id: Tools → Fish-Networking → Utility → Reserialize NetworkObjects"); return; }
            object[] args = { scene, false, 0 };
            m.Invoke(null, args);
            log.AppendLine($"  сетевые id: новых {args[2]}");
        }
    }
}
#endif
