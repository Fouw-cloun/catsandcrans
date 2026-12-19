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
    /// v159. ПОШАГОВАЯ СБОРКА БРИГАД С НУЛЯ:
    ///   • 0.  Очистить сцену от ВСЕХ котов и всех бригад (включая v150 CCCrewTeam), оставив дом, стройку и краны с поддонами.
    ///   • 0a. Собрать чистые визуальные копии инструментов из InstrumPrefs + ножничный подъёмник ScissorLift_Workshop в CrewTools.asset.
    ///   • 0b. Шаг 1: поставить ТОЛЬКО 1 бригаду монтажников (4 кота с чёткими ролями + стропальщик + ящик + стремянка + ножничный подъёмник).
    /// </summary>
    public static partial class CCCrewSetup
    {
        private const string InstrumPrefsFolder = "Assets/Scripts/NewCookingSystem/InstrumPrefs";
        private const string ScissorLiftPrefabPath = "Assets/VehicleWorkshop/Generated/ScissorLift_Workshop.prefab";

        // ───────── 0. убрать со сцены всех котов и все бригады ─────────

        [MenuItem("CatCooks/Стройка/Бригады/0. Очистить сцену от ВСЕХ котов и бригад", priority = -10)]
        public static void ClearAllCrewsAndCats()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[Бригады] выйди из Play"); return; }
            var scene = EditorSceneManager.GetActiveScene();
            var log = new StringBuilder("БРИГАДЫ v159 → полная очистка сцены от всех котов и бригад\n");

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Очистить сцену от всех котов и бригад");
            try
            {
                ClearAllCrewsInternal(scene, log, out _);
                EditorSceneManager.MarkSceneDirty(scene);
                Undo.CollapseUndoOperations(group);
                log.AppendLine("\nГотово: сцена чистая (дом, стройка, краны и нижние поддоны сохранены). Сохрани сцену.");
                Debug.Log(log.ToString());
            }
            catch (Exception e)
            {
                Undo.RevertAllDownToGroup(group);
                Debug.LogError("[Бригады] ✖ " + e.Message + "\n" + e.StackTrace);
            }
        }

        private static void ClearAllCrewsInternal(UnityEngine.SceneManagement.Scene scene, StringBuilder log, out Material savedCatMat)
        {
            savedCatMat = null;
            foreach (CCCrewBoss ob in UnityEngine.Object.FindObjectsByType<CCCrewBoss>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (ob != null && ob.CatMaterial != null) { savedCatMat = ob.CatMaterial; break; }

            int nCats = 0, nTeams = 0, nOther = 0;

            // отвязать котов от кранов (сами краны и нижние поддоны НЕ трогаем!)
            foreach (CCWorkCrane cr in UnityEngine.Object.FindObjectsByType<CCWorkCrane>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (cr == null) continue;
                Undo.RecordObject(cr, "Кран");
                cr.Rigger = null; cr.Receiver = null; cr.Pads.Clear(); cr.FeedPads = false;
                EditorUtility.SetDirty(cr);
            }

            // убрать все самостоятельные бригады v150 (бетонщики, электрики, сантехники, леса, начальство, подсобники)
            foreach (CCCrewTeam t in UnityEngine.Object.FindObjectsByType<CCCrewTeam>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (t != null) { Undo.DestroyObjectImmediate(t.gameObject); nTeams++; }

            // убрать всех котов бригад
            foreach (CCCrewCat c in UnityEngine.Object.FindObjectsByType<CCCrewCat>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (c != null) { Undo.DestroyObjectImmediate(c.gameObject); nCats++; }

            // прораб, навмеш, подъёмники/стремянки, ящики, переносные кучи
            foreach (CCCrewBoss b in UnityEngine.Object.FindObjectsByType<CCCrewBoss>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (b != null) { Undo.DestroyObjectImmediate(b.gameObject); nOther++; }
            foreach (CCCrewNavMesh nm in UnityEngine.Object.FindObjectsByType<CCCrewNavMesh>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (nm != null) { Undo.DestroyObjectImmediate(nm.gameObject); nOther++; }
            foreach (CCLiftGear g in UnityEngine.Object.FindObjectsByType<CCLiftGear>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (g != null) { Undo.DestroyObjectImmediate(g.gameObject); nOther++; }
            foreach (CCToolBox tb in UnityEngine.Object.FindObjectsByType<CCToolBox>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (tb != null) { Undo.DestroyObjectImmediate(tb.gameObject); nOther++; }
            foreach (CCMaterialStock st in UnityEngine.Object.FindObjectsByType<CCMaterialStock>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (st != null && st.Role != CCStockRole.Ground) { Undo.DestroyObjectImmediate(st.gameObject); nOther++; }

            // пустые контейнеры и сгенерированный реквизит прошлых бригад
            foreach (GameObject r in scene.GetRootGameObjects())
            {
                if (r == null) continue;
                string n = r.name;
                bool ours = n == ZonesName || n == GearName || n == PilesName || n == MoreCatsName || n == CraneCrewsName ||
                            n == "Коты бригад" || n == "Склады у дома" || n == "Склад доставки" ||
                            n.StartsWith("Склад деталей у крана") || n.StartsWith("Реквизит бригады") ||
                            n.StartsWith("Бригада — ");
                if (!ours) continue;
                if (r.GetComponentInChildren<CCWorkCrane>(true) != null || r.GetComponentInChildren<CCHouseBuild>(true) != null) continue;
                Undo.DestroyObjectImmediate(r); nOther++;
            }

            log.AppendLine($"  удалено: котов {nCats}, бригад v150 — {nTeams}, прочего {nOther} (прораб, навмеш, стремянки/подъёмники, ящики, кучи)");
        }

        // ───────── 0a. собрать копии инструментов и подъёмника для котов ─────────

        [MenuItem("CatCooks/Стройка/Бригады/0a. Собрать копии инструментов и подъёмника для котов", priority = -9)]
        public static void BuildCatToolCopies()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[Бригады] выйди из Play"); return; }

            string folder = AssetDatabase.IsValidFolder(InstrumPrefsFolder) ? InstrumPrefsFolder : ToolsDefaultFolder;
            if (!AssetDatabase.IsValidFolder(folder)) { System.IO.Directory.CreateDirectory(folder); AssetDatabase.Refresh(); }
            string outDir = folder + "/Коты (визуал)";
            if (!AssetDatabase.IsValidFolder(outDir)) { System.IO.Directory.CreateDirectory(outDir); AssetDatabase.Refresh(); }

            var log = new StringBuilder("ИНСТРУМЕНТЫ И ПОДЪЁМНИК ДЛЯ КОТОВ (v159)\n");
            log.AppendLine("  исходная папка: " + folder);

            var found = new Dictionary<CCTool, GameObject>();
            var boxes = new Dictionary<CCTool, GameObject>();
            GameObject ladder = null;
            Collect(new[] { folder }, outDir, found, boxes, ref ladder, false, log);
            Collect(new[] { "Assets" }, outDir, found, boxes, ref ladder, true, log);

            CCToolKit kit = AssetDatabase.LoadAssetAtPath<CCToolKit>(KitPath);
            if (kit == null)
            {
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(KitPath));
                kit = ScriptableObject.CreateInstance<CCToolKit>();
                AssetDatabase.CreateAsset(kit, KitPath);
                log.AppendLine("  создан набор: " + KitPath);
            }

            Undo.RecordObject(kit, "Инструменты котов v159");

            foreach (var kv in found)
            {
                float size = 0.35f;
                foreach (var k in ToolKeys) if (k.tool == kv.Key) size = k.size;
                GameObject dup = Duplicate(kv.Value, outDir, "Кот — " + CCCrew.ToolName(kv.Key), size);
                if (dup == null) continue;
                CCToolKit.Entry old = kit.FindEntry(kv.Key);
                kit.Tools.RemoveAll(e => e == null || e.Tool == kv.Key);
                DefaultGrip(kv.Key, out Vector3 defPos, out Vector3 defEuler);
                var entry = new CCToolKit.Entry
                {
                    Tool = kv.Key,
                    Prefab = dup,
                    Scale = old != null && old.Scale > 0.01f ? old.Scale : 1f,
                    HoldPos = old != null && old.HoldPos != new Vector3(0f, 0f, 0.05f) ? old.HoldPos : defPos,
                    HoldEuler = old != null && old.HoldEuler != Vector3.zero ? old.HoldEuler : defEuler,
                    Box = old != null ? old.Box : null,
                    BoxHoldPos = old != null ? old.BoxHoldPos : new Vector3(0f, 0.36f, 0.02f),
                    BoxHoldEuler = old != null ? old.BoxHoldEuler : new Vector3(180f, 0f, 0f)
                };
                kit.Tools.Add(entry);
                log.AppendLine($"  ✔ {CCCrew.ToolName(kv.Key)}: «{kv.Value.name}» → {AssetDatabase.GetAssetPath(dup)}");
            }

            foreach (var kv in boxes)
            {
                float size = 0.35f;
                foreach (var k in BoxKeys) if (k.tool == kv.Key) size = k.size;
                GameObject dup = Duplicate(kv.Value, outDir, "Кот — " + CCCrew.BoxName(kv.Key), size, true);
                if (dup == null) continue;
                CCToolKit.Entry e = kit.FindEntry(kv.Key);
                if (e == null) { e = new CCToolKit.Entry { Tool = kv.Key }; kit.Tools.Add(e); }
                e.Box = dup;
                log.AppendLine($"  ✔ {CCCrew.BoxName(kv.Key)} (коробка к «{CCCrew.ToolName(kv.Key)}»): «{kv.Value.name}» → {AssetDatabase.GetAssetPath(dup)}");
            }

            if (ladder != null)
            {
                // v170: сохраняем реальную иерархию раскладной лестницы (ladder1 + Hinge → ladder2) и масштаб без растягивания!
                GameObject dup = DuplicateKeepHierarchy(ladder, outDir, "Кот — стремянка");
                if (dup != null) { kit.Ladder = dup; log.AppendLine($"  ✔ стремянка (раскладная на шарнире): «{ladder.name}» → {AssetDatabase.GetAssetPath(dup)}"); }
            }

            // визуальная копия ножничного подъёмника (с сохранением иерархии Platform + ScissorBar0..11)
            GameObject liftSrc = AssetDatabase.LoadAssetAtPath<GameObject>(ScissorLiftPrefabPath);
            if (liftSrc != null)
            {
                GameObject liftDup = DuplicateKeepHierarchy(liftSrc, outDir, "Кот — ножничный подъёмник");
                if (liftDup != null)
                {
                    kit.ScissorLift = liftDup;
                    log.AppendLine($"  ✔ ножничный подъёмник: «{liftSrc.name}» → {AssetDatabase.GetAssetPath(liftDup)}");
                }
            }
            else log.AppendLine("  ⚠ ScissorLift_Workshop.prefab не найден — подъёмник будет из блоков");

            foreach (CCTool t in Enum.GetValues(typeof(CCTool)))
                if (t != CCTool.None && kit.Find(t) == null) log.AppendLine($"  • {CCCrew.ToolName(t)}: модели нет — временный муляж из блоков");

            EditorUtility.SetDirty(kit);
            AssetDatabase.SaveAssets();
            Selection.activeObject = kit;
            log.AppendLine("\nОригиналы не тронуты — все копии «только вид» лежат в «" + outDir + "» и подключены в CrewTools.asset.");
            Debug.Log(log.ToString(), kit);
        }

        private static void DefaultGrip(CCTool tool, out Vector3 pos, out Vector3 euler)
        {
            // v164: локальный хват в кости DEF-hand.R (ось +Y кости идёт вперёд вдоль лапы, +Z — вверх при работе)
            // локальный +Z всех префабов инструментов (диск/боёк/ствол/электрод) → вперёд (+Y кости), +Y инструмента → вверх (+Z кости)
            switch (tool)
            {
                case CCTool.Sledge:     pos = new Vector3(0f, 0.24f, 0.02f); euler = new Vector3(-90f, 0f, 180f); break;
                case CCTool.Hammer:     pos = new Vector3(0f, 0.14f, 0.02f); euler = new Vector3(-90f, 0f, 180f); break;
                case CCTool.Welder:     pos = new Vector3(-0.06f, 0.16f, 0.02f); euler = new Vector3(-90f, 25f, 180f); break;
                case CCTool.Grinder:    pos = new Vector3(0f, 0.14f, 0.02f); euler = new Vector3(-90f, 0f, 180f); break;
                case CCTool.NailGun:    pos = new Vector3(0f, 0.12f, 0.04f); euler = new Vector3(-90f, 0f, 180f); break;
                case CCTool.Drill:      pos = new Vector3(0f, 0.12f, 0.04f); euler = new Vector3(-90f, 0f, 180f); break;
                case CCTool.Crowbar:    pos = new Vector3(0f, 0.18f, 0.02f); euler = new Vector3(-90f, 0f, 180f); break;
                default:                pos = new Vector3(0f, 0.12f, 0.02f); euler = new Vector3(-90f, 0f, 180f); break;
            }
        }

        /// <summary>Копия модели техники «только вид» с сохранением дочерних имён (Platform, ScissorBar0..11) без сдвига пивота.</summary>
        private static GameObject DuplicateKeepHierarchy(GameObject src, string outDir, string name)
        {
            GameObject g = PrefabUtility.InstantiatePrefab(src) as GameObject;
            if (g == null) g = UnityEngine.Object.Instantiate(src);
            try
            {
                if (PrefabUtility.IsPartOfPrefabInstance(g)) PrefabUtility.UnpackPrefabInstance(g, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                g.transform.position = Vector3.zero;
                g.transform.rotation = Quaternion.identity;
                g.name = name;
                foreach (var c in g.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.DestroyImmediate(c);
                foreach (var c in g.GetComponentsInChildren<Rigidbody>(true)) UnityEngine.Object.DestroyImmediate(c);
                foreach (var c in g.GetComponentsInChildren<Camera>(true)) UnityEngine.Object.DestroyImmediate(c);
                foreach (var c in g.GetComponentsInChildren<AudioListener>(true)) UnityEngine.Object.DestroyImmediate(c);
                for (int pass = 0; pass < 3; pass++)
                {
                    MonoBehaviour[] all = g.GetComponentsInChildren<MonoBehaviour>(true);
                    for (int i = all.Length - 1; i >= 0; i--) if (all[i] != null && !(all[i] is NetworkObject)) UnityEngine.Object.DestroyImmediate(all[i]);
                }
                foreach (var c in g.GetComponentsInChildren<NetworkObject>(true)) UnityEngine.Object.DestroyImmediate(c);
                foreach (var c in g.GetComponentsInChildren<Animator>(true)) UnityEngine.Object.DestroyImmediate(c);

                string path = outDir + "/" + name + ".prefab";
                return PrefabUtility.SaveAsPrefabAsset(g, path);
            }
            finally { if (g != null) UnityEngine.Object.DestroyImmediate(g); }
        }

        // ───────── 0b. Шаг 1: поставить ТОЛЬКО 1 бригаду монтажников ─────────

        [MenuItem("CatCooks/Стройка/Бригады/0b. Шаг 1 — Поставить ТОЛЬКО 1 бригаду монтажников (+ стремянка и подъёмник)", priority = -8)]
        public static void SetupSingleBuildersCrew()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[Бригады] выйди из Play"); return; }
            CCHouseBuild site = UnityEngine.Object.FindFirstObjectByType<CCHouseBuild>(FindObjectsInactive.Include);
            if (site == null || site.House == null) { Debug.LogError("[Бригады] нет стройки с домом (CCHouseBuild)"); return; }
            var cranes = new List<CCWorkCrane>(UnityEngine.Object.FindObjectsByType<CCWorkCrane>(FindObjectsInactive.Exclude, FindObjectsSortMode.None));
            cranes.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            if (cranes.Count == 0) { Debug.LogError("[Бригады] нет рабочего крана (CCWorkCrane)"); return; }

            CityModuleHouse house = site.House;
            var scene = site.gameObject.scene;
            var log = new StringBuilder("БРИГАДЫ v159 → Шаг 1: 1 чистая бригада монтажников у «" + house.name + "»\n");

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Шаг 1: 1 бригада монтажников");
            try
            {
                ClearAllCrewsInternal(scene, log, out Material catMat);

                // привязываем стройку ко ВСЕМ кранам в сцене (чтобы 1 тестовая бригада могла работать с любым краном, достающим до детали!)
                foreach (CCWorkCrane eachCr in cranes)
                {
                    Undo.RecordObject(eachCr, "Кран");
                    eachCr.Site = site;
                    eachCr.FeedPads = false;
                    EditorUtility.SetDirty(eachCr);
                }
                CCWorkCrane cr = cranes[0];

                CCArena.Spots arena = CCArena.Find(house);
                Bounds hb = HouseBounds(house);
                Bounds area = GhostArea(house, out _);
                float floorY = arena.Ok ? arena.Rest.y : area.min.y;
                Vector3 c0 = new Vector3(area.center.x, floorY, area.center.z);
                float ex = Mathf.Max(2f, area.extents.x), ez = Mathf.Max(2f, area.extents.z);

                // 1. Навмеш крыши + всех кранов + поддонов
                Bounds all = hb;
                foreach (CCWorkCrane eachCr in cranes)
                {
                    all.Encapsulate(eachCr.transform.position);
                    foreach (CCMaterialStock pal in eachCr.Pallets) if (pal != null) all.Encapsulate(pal.transform.position);
                }
                var nav = New("Навмеш бригад", null, all.center, scene);
                var nm = Undo.AddComponent<CCCrewNavMesh>(nav);
                nm.Size = new Vector3(all.size.x + 24f, all.size.y + 12f, all.size.z + 24f);

                // 2. Прораб (включаем UseGear = true, чтобы коты пользовались стремянкой и ножничным подъёмником!)
                Vector3 bossAt = arena.Ok ? arena.Rest : c0;
                var bossGo = New("Прораб (бригады)", null, bossAt, scene);
                var boss = Undo.AddComponent<CCCrewBoss>(bossGo);
                GameObject model = FindCatModel(log);
                s_matLogged = false;
                boss.CatMaterial = s_buildMat = catMat != null ? catMat : PickCatMaterial(model);
                boss.ModuleOnly = true;
                boss.CraneInstall = true;
                boss.FixedCrews = true;
                boss.StrictFloors = true;
                boss.AutoBelow = false;
                boss.UseGear = true;                                                               // v159: стремянка + ножничный подъёмник!
                boss.Bustle = true;
                boss.Labels = true;
                boss.Log = true;
                boss.Brigades = new List<CCBrigade>();

                Undo.RecordObject(site, "Стройка");
                site.Camp = bossGo.transform;
                site.SiteStocks = null;
                site.DeliveryStocks = null;
                site.AutoArena = true;
                EditorUtility.SetDirty(site);

                // 3. Точка сбора бригады у первого крана
                Vector3 tw = cr.Slew != null ? cr.Slew.position : cr.transform.position;
                Vector3 want = new Vector3(Mathf.Clamp(tw.x, c0.x - ex - 1f, c0.x + ex + 1f), floorY, Mathf.Clamp(tw.z, c0.z - ez - 1f, c0.z + ez + 1f));
                Vector3 zone = ZoneSpot(c0, want, floorY);
                if (arena.Ok && CCArena.NearestOpenRoof(house, arena.Floor, tw, out Vector3 open)) zone = open;

                var root = New(CraneCrewsName, null, zone, scene).transform;
                var g = New($"Кран 1 «{cr.name}»", root, zone, scene).transform;
                var rest = New("Точка сбора", g, zone, scene).transform;
                var catsRoot = New("Коты", g, zone, scene).transform;

                // Стропальщик внизу у поддонов крана
                Vector3 palPos = cr.transform.position;
                foreach (CCMaterialStock pal in cr.Pallets) if (pal != null) { palPos = pal.transform.position; break; }
                cr.Rigger = Cat(catsRoot, model, "К1 стропальщик", RiggerSpot(cr, palPos, hb));
                EditorUtility.SetDirty(cr);

                // 4 монтажника с чёткими ролями
                var br = new CCBrigade
                {
                    Name = "Кран 1 · монтажники",
                    Role = CCCrewRole.Builders,
                    Site = site,
                    RestPoint = rest,
                    StartTool = CCTool.Sledge,
                    StayInZone = true,
                    Crane = cr
                };
                string[] rn =
                {
                    "К1 монтажник А (кувалда/молоток)",
                    "К1 монтажник Б (молоток/лом)",
                    "К1 сигнальщик (кран)",
                    "К1 сварщик (сварка/болгарка)"
                };
                for (int i = 0; i < 4; i++)
                    br.Cats.Add(Cat(catsRoot, model, rn[i], CatSpot(zone, i, 4)));
                boss.Brigades.Add(br);
                s_buildMat = null;
                EditorUtility.SetDirty(boss);

                // 4. Оборудование бригады: ящик с инструментами + стремянка + ножничный подъёмник
                var gearRoot = New(GearName, root, zone, scene).transform;
                Vector3 side = Side(zone, c0);
                Vector3 right = Vector3.Cross(Vector3.up, side);
                ToolBox(gearRoot, "Ящик с инструментами — К1", ZoneSpot(zone, zone + right * 2.0f, floorY));

                var ladGo = new GameObject("Стремянка — К1");
                Undo.RegisterCreatedObjectUndo(ladGo, ladGo.name);
                Undo.SetTransformParent(ladGo.transform, gearRoot, ladGo.name);
                ladGo.transform.position = ZoneSpot(zone, zone - right * 2.0f, floorY);
                Undo.AddComponent<NetworkObject>(ladGo);
                var ladGear = Undo.AddComponent<CCLiftGear>(ladGo);
                ladGear.Kind = CCLiftGear.GearKind.Ladder;
                ladGear.MaxHeight = 9.0f;
                ladGear.LiftSpeed = 2.6f;

                var liftGo = new GameObject("Ножничный подъёмник — К1");
                Undo.RegisterCreatedObjectUndo(liftGo, liftGo.name);
                Undo.SetTransformParent(liftGo.transform, gearRoot, liftGo.name);
                liftGo.transform.position = ZoneSpot(zone, zone - side * 2.2f + right * 1.2f, floorY);
                Undo.AddComponent<NetworkObject>(liftGo);
                var lift = Undo.AddComponent<CCLiftGear>(liftGo);
                lift.Kind = CCLiftGear.GearKind.Scissor;
                lift.MaxHeight = 9.0f;
                lift.LiftSpeed = 2.0f;
                lift.LiftSpeed = 0.9f;
                EditorUtility.SetDirty(lift);

                FixSceneIds(scene, log);
                EditorSceneManager.MarkSceneDirty(scene);
                Undo.CollapseUndoOperations(group);
                Selection.activeGameObject = g.gameObject;

                log.AppendLine($"  ✔ поставлена 1 бригада у крана «{cr.name}»: 4 монтажника + 1 стропальщик (итого 5 котов)");
                log.AppendLine("  ✔ добавлены: ящик с инструментами, стремянка (до 2.0 м) и ножничный подъёмник (до 4.8 м)");
                log.AppendLine("  ✔ если ещё не делал — запусти меню «0a. Собрать копии инструментов и подъёмника для котов»");
                log.AppendLine("\nСохрани сцену → Play (хост) → F9 для контроля фаз монтажа.");
                Debug.Log(log.ToString(), bossGo);
            }
            catch (Exception e)
            {
                Undo.RevertAllDownToGroup(group);
                s_buildMat = null;
                Debug.LogError("[Бригады] ✖ " + e.Message + "\n" + e.StackTrace);
            }
        }

        // ───────── 0c. Настроить новую бетономешалку + добавить бригаду растворщиков (4 кота) и Автокран (2 кота) ─────────

        private const string NewMixerPrefabPath = "Assets/Scripts/NewCookingSystem/InstrumPrefs/betonmixer (2).prefab";
        private const string MortarCrewRootName = "Бригада 2 — Растворщики и Автокран";

        [MenuItem("CatCooks/Стройка/Бригады/0c. Шаг 2 — Настроить бетономешалку + Бригада растворщиков (4 кота) и Автокран (2 кота)", priority = -7)]
        public static void SetupMortarAndMobileCraneCrews()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[Бригады] выйди из Play"); return; }

            var log = new StringBuilder("БРИГАДЫ v172 → настройка бетономешалки + бригада растворщиков (4 кота) + экипаж автокрана (2 кота)\n");

            // 1. Настраиваем префаб новой бетономешалки (betonmixer (2).prefab) со скриптами ConcreteMixer / MixerButtonPart / MixerHandlePart
            GameObject mixerPrefab = ConfigureNewMixerPrefab(log);

            // 2. Обновляем визуальные копии инструментов (мастерок shelma, ведро bucket, лопата shovel, ключ spanner1, брандспойт)
            BuildCatToolCopies();

            var scene = EditorSceneManager.GetActiveScene();
            CCHouseBuild site = UnityEngine.Object.FindFirstObjectByType<CCHouseBuild>(FindObjectsInactive.Include);
            CCCrewBoss boss = UnityEngine.Object.FindFirstObjectByType<CCCrewBoss>(FindObjectsInactive.Include);
            CCWorkshopCraneChassis mobileCrane = UnityEngine.Object.FindFirstObjectByType<CCWorkshopCraneChassis>(FindObjectsInactive.Include);

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Бригада растворщиков и Автокран");
            try
            {
                // убрать прошлый запуск этого шага (можно вызывать повторно)
                GameObject old = FindRoot(scene, MortarCrewRootName);
                if (old != null) Undo.DestroyObjectImmediate(old);

                GameObject model = FindCatModel(log);
                s_matLogged = false;
                s_buildMat = (boss != null && boss.CatMaterial != null) ? boss.CatMaterial : PickCatMaterial(model);

                float floorY = 165.89f;
                Vector3 baseSpot = new Vector3(2568f, floorY, 2068f);
                if (mobileCrane != null) baseSpot = new Vector3(mobileCrane.transform.position.x + 2.5f, floorY, mobileCrane.transform.position.z - 10f);
                else if (site != null && site.House != null)
                {
                    Bounds hb = GhostArea(site.House, out _);
                    floorY = hb.min.y;
                    baseSpot = new Vector3(hb.center.x, floorY, hb.center.z);
                }

                Transform root = New(MortarCrewRootName, null, baseSpot, scene).transform;

                // 3. Экземпляр новой настроенной бетономешалки на крыше
                ConcreteMixer sceneMixer = UnityEngine.Object.FindFirstObjectByType<ConcreteMixer>(FindObjectsInactive.Include);
                if (sceneMixer == null && mixerPrefab != null)
                {
                    GameObject mi = PrefabUtility.InstantiatePrefab(mixerPrefab, scene) as GameObject;
                    if (mi == null) mi = UnityEngine.Object.Instantiate(mixerPrefab);
                    Undo.RegisterCreatedObjectUndo(mi, "Бетономешалка бригады");
                    Undo.SetTransformParent(mi.transform, root, "Бетономешалка");
                    mi.name = "Бетономешалка (новая)";
                    mi.transform.position = baseSpot + new Vector3(1.5f, 0.55f, -3.0f);
                    sceneMixer = mi.GetComponent<ConcreteMixer>();
                    log.AppendLine("  ✔ поставлена настроенная новая бетономешалка: " + mi.transform.position.ToString("F1"));
                }

                // 4. Бригада растворщиков (4 кота)
                GameObject mortarGo = New("Бригада растворщиков (4 кота)", root, baseSpot, scene);
                Undo.AddComponent<NetworkObject>(mortarGo);
                CCMortarCrew mortar = Undo.AddComponent<CCMortarCrew>(mortarGo);
                mortar.Site = site;
                mortar.Mixer = sceneMixer;
                Transform dropSpot = New("Зона выгрузки мешков (цемент/песок)", mortarGo.transform, baseSpot + new Vector3(-3.5f, 0f, -2.5f), scene).transform;
                Transform restSpot = New("Точка сбора растворщиков", mortarGo.transform, baseSpot, scene).transform;
                mortar.BagDropSpot = dropSpot;
                mortar.RestPoint = restSpot;

                string[] mortarNames =
                {
                    "К2 растворщик 1 (мешки/мешалка)",
                    "К2 растворщик 2 (мешки/лопата)",
                    "К2 растворщик 3 (лопата/затирка)",
                    "К2 растворщик 4 (вода/затирка)"
                };
                for (int i = 0; i < 4; i++)
                {
                    CCCrewCat cat = Cat(mortarGo.transform, model, mortarNames[i], CatSpot(baseSpot, i, 4));
                    mortar.Cats.Add(cat);
                }
                mortar.AutoWire();
                EditorUtility.SetDirty(mortar);

                // 5. Экипаж автокрана (2 кота на «Автокран Workshop»)
                if (mobileCrane != null)
                {
                    Vector3 mcPos = new Vector3(mobileCrane.transform.position.x, floorY, mobileCrane.transform.position.z);
                    GameObject mcGo = New("Экипаж Автокрана (2 кота)", root, mcPos, scene);
                    Undo.AddComponent<NetworkObject>(mcGo);
                    CCMobileCraneCrew mcCrew = Undo.AddComponent<CCMobileCraneCrew>(mcGo);
                    mcCrew.Chassis = mobileCrane;
                    mcCrew.AutoWire();
                    mcCrew.DriverCat = Cat(mcGo.transform, model, "Автокран — водитель (шасси/опоры)", mcPos + new Vector3(-2.8f, 0f, 1.5f));
                    mcCrew.OperatorCat = Cat(mcGo.transform, model, "Автокран — оператор (стрела)", mcPos + new Vector3(2.8f, 0f, -1.0f));
                    EditorUtility.SetDirty(mcCrew);
                    log.AppendLine("  ✔ подключён экипаж автокрана (2 кота: водитель + оператор стрелы) к «" + mobileCrane.name + "»");
                }
                else
                {
                    log.AppendLine("  ⚠ «Автокран Workshop» (CCWorkshopCraneChassis) не найден в сцене");
                }

                s_buildMat = null;
                FixSceneIds(scene, log);
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveOpenScenes();
                Undo.CollapseUndoOperations(group);

                log.AppendLine("  ✔ добавлена бригада растворщиков (4 кота: мешки вдвоём, вода через ключ+шланг+брандспойт, замес в мешалке/банке, замазка швов вёдрами и мастерками)");
                Debug.Log(log.ToString(), mortarGo);
            }
            catch (Exception e)
            {
                Undo.RevertAllDownToGroup(group);
                s_buildMat = null;
                Debug.LogError("[Бригады] ✖ " + e.Message + "\n" + e.StackTrace);
            }
        }

        private const string Crane1Brigade2RootName = "Бригада 1Б — Монтажники (Кран 1)";
        private const string MixerLadderObjName = "Стремянка — бетономешалка";

        [MenuItem("CatCooks/Стройка/Бригады/0d. Шаг 3 — Вторая бригада монтажников (Кран 1) + Наша стремянка у бетономешалки", priority = -6)]
        public static void SetupSecondCrane1BrigadeAndMixerLadder()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[Бригады] выйди из Play"); return; }

            var scene = EditorSceneManager.GetActiveScene();
            CCCrewBoss boss = UnityEngine.Object.FindFirstObjectByType<CCCrewBoss>(FindObjectsInactive.Include);
            CCHouseBuild site = UnityEngine.Object.FindFirstObjectByType<CCHouseBuild>(FindObjectsInactive.Include);
            if (boss == null || site == null) { Debug.LogError("[Бригады] нет прораба или стройки"); return; }

            CCWorkCrane cr1 = null;
            foreach (CCBrigade b in boss.Brigades)
                if (b != null && b.Role == CCCrewRole.Builders && b.Crane != null) { cr1 = b.Crane; break; }
            if (cr1 == null)
            {
                var cranes = new List<CCWorkCrane>(UnityEngine.Object.FindObjectsByType<CCWorkCrane>(FindObjectsInactive.Exclude, FindObjectsSortMode.None));
                cranes.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
                if (cranes.Count > 0) cr1 = cranes[0];
            }
            if (cr1 == null) { Debug.LogError("[Бригады] нет первого башенного крана"); return; }

            var log = new StringBuilder("БРИГАДЫ v174 → 2-я бригада монтажников на «" + cr1.name + "» + наша стремянка у бетономешалки\n");
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Вторая бригада К1 + стремянка бетономешалки");
            try
            {
                Undo.RecordObject(boss, "Вторая бригада К1");
                // убрать предыдущую версию Бригады 1Б (если вызываем повторно)
                for (int i = boss.Brigades.Count - 1; i >= 0; i--)
                {
                    CCBrigade b = boss.Brigades[i];
                    if (b != null && b.Name == "Кран 1 · монтажники 2")
                    {
                        foreach (CCCrewCat c in b.Cats) if (c != null) Undo.DestroyObjectImmediate(c.gameObject);
                        boss.Brigades.RemoveAt(i);
                    }
                }
                GameObject oldB2 = FindRoot(scene, Crane1Brigade2RootName);
                if (oldB2 != null) Undo.DestroyObjectImmediate(oldB2);

                GameObject model = FindCatModel(log);
                s_matLogged = false;
                s_buildMat = boss.CatMaterial != null ? boss.CatMaterial : PickCatMaterial(model);

                float floorY = 165.89f;
                Vector3 restB1 = new Vector3(2558.5f, floorY, 2080.8f);
                foreach (CCBrigade b in boss.Brigades)
                    if (b != null && b.Role == CCCrewRole.Builders && b.RestPoint != null) { restB1 = b.RestPoint.position; floorY = restB1.y; break; }

                // точка сбора Бригады 1Б — в зоне Крана 1, но в ~13 м в стороне от Бригады 1А, чтобы бригады не толпились!
                Vector3 restB2Pos = new Vector3(restB1.x - 5.5f, floorY, restB1.z - 12.5f);
                if (site.House != null)
                {
                    Bounds area = GhostArea(site.House, out _);
                    restB2Pos = ZoneSpot(new Vector3(area.center.x, floorY, area.center.z), restB2Pos, floorY);
                }

                Transform rootB2 = New(Crane1Brigade2RootName, null, restB2Pos, scene).transform;
                Transform restB2 = New("Точка сбора (К1 · бригада 2)", rootB2, restB2Pos, scene).transform;
                Transform catsRoot = New("Коты (К1 · бригада 2)", rootB2, restB2Pos, scene).transform;

                var br2 = new CCBrigade
                {
                    Name = "Кран 1 · монтажники 2",
                    Role = CCCrewRole.Builders,
                    Site = site,
                    RestPoint = restB2,
                    StartTool = CCTool.Sledge,
                    StayInZone = true,
                    Crane = cr1
                };
                string[] rn = { "монтажник А (кувалда/молоток)", "монтажник Б (молоток/кувалда)", "сигнальщик (командир)", "сварщик (сварка/болгарка)" };
                for (int i = 0; i < 4; i++)
                    br2.Cats.Add(Cat(catsRoot, model, "К1.2 " + rn[i], CatSpot(restB2Pos, i, 4)));
                boss.Brigades.Add(br2);
                EditorUtility.SetDirty(boss);

                // вторая реальная раскладная стремянка (лестница (3)) для второй бригады К1
                Gear(rootB2, CCLiftGear.GearKind.Ladder, "Стремянка — К1.2", restB2Pos + new Vector3(-2.0f, 0f, 1.2f));
                log.AppendLine($"  ✔ добавлена «Кран 1 · монтажники 2» (4 кота + Стремянка К1.2) у {restB2Pos:F1} на «{cr1.name}»");

                // 2. Реальная наша раскладная стремянка (CCLiftGear Ladder = лестница (3)) рядом с бетономешалкой!
                CCMortarCrew mortar = UnityEngine.Object.FindFirstObjectByType<CCMortarCrew>(FindObjectsInactive.Include);
                if (mortar != null)
                {
                    GameObject oldLad = GameObject.Find(MixerLadderObjName);
                    if (oldLad != null) Undo.DestroyObjectImmediate(oldLad);
                    Vector3 ladPos = mortar.Mixer != null
                        ? new Vector3(mortar.Mixer.transform.position.x + 1.85f, floorY, mortar.Mixer.transform.position.z)
                        : (mortar.transform.position + new Vector3(1.8f, 0f, 0f));
                    Gear(mortar.transform, CCLiftGear.GearKind.Ladder, MixerLadderObjName, ladPos);
                    Transform lt = mortar.transform.Find(MixerLadderObjName);
                    if (lt != null)
                    {
                        CCLiftGear lg = lt.GetComponent<CCLiftGear>();
                        Undo.RecordObject(mortar, "Стремянка бетономешалки");
                        mortar.MixerLadder = lg;
                        EditorUtility.SetDirty(mortar);
                        log.AppendLine($"  ✔ поставлена НАША раскладная стремянка «{MixerLadderObjName}» у {ladPos:F1} и привязана к растворщикам");
                    }
                }

                s_buildMat = null;
                FixSceneIds(scene, log);
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveOpenScenes();
                Undo.CollapseUndoOperations(group);
                Debug.Log(log.ToString(), boss);
            }
            catch (Exception e)
            {
                Undo.RevertAllDownToGroup(group);
                s_buildMat = null;
                Debug.LogError("[Бригады] ✖ " + e.Message + "\n" + e.StackTrace);
            }
        }

        private const string FormworkRootName = "Бригады 3–4 — Монолитчики-опалубщики (2×4 кота)";
        private const string FormworkPrefabPath = "Assets/CatCooks/Crews/Prefabs/ColumnFormworkSet.prefab";

        [MenuItem("CatCooks/Стройка/Бригады/0e. Шаг 4 — 2 бригады опалубщиков + Многоразовая опалубка + Разделение высот (уголки)", priority = -5)]
        public static void SetupFormworkCrewsAndHeightTiers()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[Бригады] выйди из Play"); return; }

            var scene = EditorSceneManager.GetActiveScene();
            CCCrewBoss boss = UnityEngine.Object.FindFirstObjectByType<CCCrewBoss>(FindObjectsInactive.Include);
            CCHouseBuild site = UnityEngine.Object.FindFirstObjectByType<CCHouseBuild>(FindObjectsInactive.Include);
            if (boss == null || site == null || site.House == null) { Debug.LogError("[Бригады] нет прораба или дома"); return; }

            var log = new StringBuilder("БРИГАДЫ v175 → 2 бригады опалубщиков (металлическая опалубка с опорами) + разделение высот (уголки +10.4 м)\n");
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Опалубщики и разделение высот");
            try
            {
                // 1. Сохраняем префаб многоразовой металлической опалубки с опорами
                SaveFormworkPrefab(log);

                // 2. Убираем прошлый запуск опалубщиков (идемпотентно)
                GameObject oldFw = FindRoot(scene, FormworkRootName);
                if (oldFw != null) Undo.DestroyObjectImmediate(oldFw);

                GameObject model = FindCatModel(log);
                s_matLogged = false;
                s_buildMat = boss.CatMaterial != null ? boss.CatMaterial : PickCatMaterial(model);

                // 3. Находим ВСЕ реально стоящие готовые стальные колонны (1.14 × 10.40 × 1.20) на половине Крана 1 (X < 2600, Y = 165.88)
                float floorY = 165.89f;
                var nwCols = new List<Vector3>();
                var swCols = new List<Vector3>();
                var seenKey = new HashSet<string>();
                var ghostSet = new HashSet<Renderer>();
                foreach (CCGhostCell g in site.House.GetComponentsInChildren<CCGhostCell>(true))
                    if (g.Parts != null) foreach (CCGhostCell.Part p in g.Parts) if (p.Renderer != null) ghostSet.Add(p.Renderer);

                Transform builtRoot = site.House.transform.Find(CityModuleHouse.BuiltName);
                if (builtRoot != null)
                {
                    foreach (Transform cellT in builtRoot)
                    {
                        if (!cellT.name.StartsWith("C_")) continue;
                        string[] pp = cellT.name.Substring(2).Split('_');
                        if (pp.Length != 3 || int.Parse(pp[1]) != 1) continue;
                        foreach (Renderer mr in cellT.GetComponentsInChildren<Renderer>(true))
                        {
                            if (ghostSet.Contains(mr)) continue;
                            if (!mr.name.ToLower().Contains("vertical bulk")) continue;
                            Bounds b = mr.bounds;
                            if (b.size.y < 5f || b.center.x >= 2596f) continue;
                            string key = Mathf.RoundToInt(b.center.x) + "_" + Mathf.RoundToInt(b.center.z);
                            if (!seenKey.Add(key)) continue;
                            // пропускаем самые наружные краевые колонны по X <= 2544 или Z >= 2094 / Z <= 1994, чтобы коты могли обходить колонну со всех 4 сторон!
                            if (b.center.x <= 2544.5f || b.center.z >= 2094.5f || b.center.z <= 1994.5f) continue;
                            Vector3 basePos = new Vector3(b.center.x, b.min.y, b.center.z);
                            if (b.center.z >= 2048f) nwCols.Add(basePos);
                            else swCols.Add(basePos);
                        }
                    }
                }

                // сортируем по близости к внутреннему периметру и оставляем по 4 отличные доступные колонны на каждую бригаду
                nwCols.Sort((a, b) => a.z.CompareTo(b.z));
                swCols.Sort((a, b) => b.z.CompareTo(a.z));
                if (nwCols.Count > 4) nwCols.RemoveRange(4, nwCols.Count - 4);
                if (swCols.Count > 4) swCols.RemoveRange(4, swCols.Count - 4);

                Transform fwRoot = New(FormworkRootName, null, new Vector3(2565f, floorY, 2045f), scene).transform;

                CreateFormworkCrew(fwRoot, model, scene, "Бригада монолитчиков 1 (СЗ-угол)", "Монолитчики 1", 3,
                    new Vector3(2560.0f, floorY, 2079.5f), nwCols, log);
                CreateFormworkCrew(fwRoot, model, scene, "Бригада монолитчиков 2 (ЮЗ-угол)", "Монолитчики 2", 4,
                    new Vector3(2560.5f, floorY, 2019.0f), swCols, log);

                // 4. РАЗДЕЛЕНИЕ ВЫСОТ: переносим «Кран 1 · монтажники 2» на ВЕРХНИЙ СЗ-УГОЛОК (+10.4 м, y = 176.29, этаж Y=2)!
                foreach (CCCrewNavMesh nm in UnityEngine.Object.FindObjectsByType<CCCrewNavMesh>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    Undo.RecordObject(nm, "Навмеш верхних уголков");
                    nm.IncludeUpperCorners = true;
                    EditorUtility.SetDirty(nm);
                }

                Vector3 upperCornerPos = new Vector3(2558.5f, 176.29f, 2091.2f); // центр готовой верхней плиты C_1_1_9!
                Undo.RecordObject(boss, "Разделение высот бригад");
                foreach (CCBrigade b in boss.Brigades)
                {
                    if (b == null || b.Role != CCCrewRole.Builders) continue;
                    if (b.Name == "Кран 1 · монтажники 2")
                    {
                        b.PreferredFloor = 2;
                        if (b.RestPoint != null)
                        {
                            Undo.RecordObject(b.RestPoint, "Точка сбора верхолазов");
                            b.RestPoint.position = upperCornerPos;
                        }
                        for (int i = 0; i < b.Cats.Count; i++)
                        {
                            CCCrewCat c = b.Cats[i];
                            if (c == null) continue;
                            Undo.RecordObject(c.transform, "Позиция верхолаза");
                            c.transform.position = CatSpot(upperCornerPos, i, b.Cats.Count);
                        }
                        GameObject lad2 = GameObject.Find("Стремянка — К1.2");
                        if (lad2 != null)
                        {
                            Undo.RecordObject(lad2.transform, "Стремянка верхолазов");
                            lad2.transform.position = upperCornerPos + new Vector3(-2.4f, 0f, 0.5f);
                        }
                        log.AppendLine($"  ✔ «{b.Name}» переведена на ВЕРХНИЙ ЯРУС УГОЛКА (PreferredFloor=2, y=176.29 м, +10.4 м над игроком!)");
                    }
                    else
                    {
                        b.PreferredFloor = -1;
                    }
                }
                EditorUtility.SetDirty(boss);

                s_buildMat = null;
                FixSceneIds(scene, log);
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveOpenScenes();
                Undo.CollapseUndoOperations(group);
                Debug.Log(log.ToString(), fwRoot.gameObject);
            }
            catch (Exception e)
            {
                Undo.RevertAllDownToGroup(group);
                s_buildMat = null;
                Debug.LogError("[Бригады] ✖ " + e.Message + "\n" + e.StackTrace);
            }
        }

        private static void CreateFormworkCrew(Transform parent, GameObject catModel, UnityEngine.SceneManagement.Scene scene,
            string objName, string label, int colorIdx, Vector3 rackPos, List<Vector3> cols, StringBuilder log)
        {
            GameObject go = New(objName, parent, rackPos, scene);
            Undo.AddComponent<NetworkObject>(go);
            CCFormworkCrew crew = Undo.AddComponent<CCFormworkCrew>(go);
            crew.CrewLabel = label;
            crew.BrigadeColorIndex = colorIdx;

            Transform rack = New("Штабель металлической опалубки (" + label + ")", go.transform, rackPos, scene).transform;
            crew.PanelRackSpot = rack;

            for (int i = 0; i < cols.Count; i++)
            {
                GameObject fwGo = New($"Опалубка колонны ({label}) #{i + 1}", go.transform, cols[i], scene);
                Undo.AddComponent<NetworkObject>(fwGo);
                CCColumnFormwork fw = Undo.AddComponent<CCColumnFormwork>(fwGo);
                fw.BuildGeometry(fwGo.transform);
                crew.ColumnSlots.Add(fw);
            }

            string[] names = { "опалубщик 1А", "опалубщик 1Б", "опалубщик 2А", "опалубщик 2Б" };
            for (int i = 0; i < 4; i++)
            {
                Vector3 sp = rackPos + Quaternion.Euler(0f, i * 90f + 35f, 0f) * Vector3.forward * 2.5f;
                CCCrewCat cat = Cat(go.transform, catModel, label + " — " + names[i], sp);
                crew.Cats.Add(cat);
            }
            EditorUtility.SetDirty(crew);
            log.AppendLine($"  ✔ {objName}: 4 кота + штабель щитов @ {rackPos:F1} + {cols.Count} готовых колонн под металлическую опалубку");
        }

        private static void SaveFormworkPrefab(StringBuilder log)
        {
            string dir = "Assets/CatCooks/Crews/Prefabs";
            if (!AssetDatabase.IsValidFolder(dir))
                AssetDatabase.CreateFolder("Assets/CatCooks/Crews", "Prefabs");
            var temp = new GameObject("ColumnFormworkSet");
            var fw = temp.AddComponent<CCColumnFormwork>();
            fw.BuildGeometry(temp.transform);
            PrefabUtility.SaveAsPrefabAsset(temp, FormworkPrefabPath);
            UnityEngine.Object.DestroyImmediate(temp);
            log.AppendLine("  ✔ сохранён префаб многоразовой металлической опалубки с опорами: " + FormworkPrefabPath);
        }

        private const string Crane1SWRootName = "Бригада 1В — Монтажники ЮЗ-трубы (Кран 1)";

        [MenuItem("CatCooks/Стройка/Бригады/0f. Шаг 5 — Удлинить стрелы кранов + Бригада монтажников в ЮЗ-угол (трубы)", priority = -4)]
        public static void ExtendJibsAndAddSWMontazhniki()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[Бригады] выйди из Play"); return; }

            var scene = EditorSceneManager.GetActiveScene();
            CCCrewBoss boss = UnityEngine.Object.FindFirstObjectByType<CCCrewBoss>(FindObjectsInactive.Include);
            CCHouseBuild site = UnityEngine.Object.FindFirstObjectByType<CCHouseBuild>(FindObjectsInactive.Include);
            if (boss == null || site == null) { Debug.LogError("[Бригады] нет прораба или стройки"); return; }

            var log = new StringBuilder("БРИГАДЫ v176 → удлинение стрел башенных кранов + бригада монтажников ЮЗ (у труб) + чёткое разделение зон\n");
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Удлинение стрел + Бригада ЮЗ");
            try
            {
                // 1. Аккуратно удлиняем переднюю стрелу (crane boom forward) и TrolleyRange у ОБОИХ башенных кранов до ~106 м (от корня стрелы, без искажения мачты!)
                CCWorkCrane cr1 = null;
                foreach (CCWorkCrane wc in UnityEngine.Object.FindObjectsByType<CCWorkCrane>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                {
                    if (wc.name == "кран башенный сборка на тест") cr1 = wc;
                    if (wc.TrolleyRange.y < 103f)
                    {
                        Undo.RecordObject(wc, "Вылет стрелы крана");
                        if (wc.Slew != null)
                        {
                            Transform boom = wc.Slew.Find("crane boom forward");
                            if (boom != null && boom.localScale.x < 290f)
                            {
                                Undo.RecordObject(boom, "Удлинить стрелу");
                                float oldScaleX = boom.localScale.x;
                                float factor = 1.58f;
                                float oldLen = 67.0f;
                                float rootX = boom.localPosition.x - oldLen * 0.5f;
                                float newLen = oldLen * factor;
                                boom.localScale = new Vector3(oldScaleX * factor, boom.localScale.y, boom.localScale.z);
                                boom.localPosition = new Vector3(rootX + newLen * 0.5f, boom.localPosition.y, boom.localPosition.z);
                            }
                            Transform cable = wc.Slew.Find("forward boom cable");
                            if (cable != null && cable.localScale.x < 11.5f)
                            {
                                Undo.RecordObject(cable, "Удлинить оттяжку");
                                cable.localScale = new Vector3(cable.localScale.x * 1.42f, cable.localScale.y, cable.localScale.z);
                            }
                        }
                        wc.TrolleyRange = new Vector2(wc.TrolleyRange.x, 105.5f);
                        wc.JibLength = 106.5f;
                        EditorUtility.SetDirty(wc);
                        log.AppendLine($"  ✔ удлинена стрела «{wc.name}» → вылет {wc.TrolleyRange.y:0.0} м");
                    }
                }
                if (cr1 == null) { Debug.LogError("[Бригады] не найден «кран башенный сборка на тест»"); return; }

                // 2. Разделение зон по X/Z для существующих бригад Крана 1 (СЗ низ и СЗ верхний уголок)
                Undo.RecordObject(boss, "Зоны бригад Крана 1");
                for (int i = boss.Brigades.Count - 1; i >= 0; i--)
                {
                    CCBrigade b = boss.Brigades[i];
                    if (b == null) continue;
                    if (b.Name == "Кран 1 · монтажники 3 (ЮЗ трубы)")
                    {
                        foreach (CCCrewCat c in b.Cats) if (c != null) Undo.DestroyObjectImmediate(c.gameObject);
                        boss.Brigades.RemoveAt(i);
                        continue;
                    }
                    if (b.Role == CCCrewRole.Builders && b.Crane == cr1)
                    {
                        // СЗ-бригады работают строго в своей СЗ-половине (Z >= 2046, X <= 2600)
                        b.ZoneMinX = 2535f; b.ZoneMaxX = 2600f;
                        b.ZoneMinZ = 2046f; b.ZoneMaxZ = 2110f;
                        log.AppendLine($"  ✔ зона «{b.Name}»: X[2535..2600] Z[2046..2110] Floor={b.PreferredFloor}");
                    }
                }

                GameObject oldSW = FindRoot(scene, Crane1SWRootName);
                if (oldSW != null) Undo.DestroyObjectImmediate(oldSW);

                // 3. Новая 3-я бригада монтажников на ЮЗ-углу (где трубы и бетономешалка!) — 4 кота + своя раскладная стремянка
                GameObject model = FindCatModel(log);
                s_matLogged = false;
                s_buildMat = boss.CatMaterial != null ? boss.CatMaterial : PickCatMaterial(model);

                float floorY = 165.89f;
                Vector3 swRestPos = new Vector3(2556.5f, floorY, 2026.5f);
                Transform rootSW = New(Crane1SWRootName, null, swRestPos, scene).transform;
                Transform restSW = New("Точка сбора (К1 · ЮЗ трубы)", rootSW, swRestPos, scene).transform;
                Transform catsSW = New("Коты (К1 · ЮЗ трубы)", rootSW, swRestPos, scene).transform;

                var br3 = new CCBrigade
                {
                    Name = "Кран 1 · монтажники 3 (ЮЗ трубы)",
                    Role = CCCrewRole.Builders,
                    Site = site,
                    RestPoint = restSW,
                    StartTool = CCTool.Sledge,
                    StayInZone = true,
                    Crane = cr1,
                    PreferredFloor = -1,
                    ZoneMinX = 2535f,
                    ZoneMaxX = 2596f,
                    ZoneMinZ = 1985f,
                    ZoneMaxZ = 2046f
                };
                string[] rn = { "монтажник А (кувалда/молоток)", "монтажник Б (молоток/кувалда)", "сигнальщик (командир)", "сварщик (сварка/болгарка)" };
                for (int i = 0; i < 4; i++)
                    br3.Cats.Add(Cat(catsSW, model, "К1.3 ЮЗ " + rn[i], CatSpot(swRestPos, i, 4)));
                boss.Brigades.Add(br3);
                EditorUtility.SetDirty(boss);

                Gear(rootSW, CCLiftGear.GearKind.Ladder, "Стремянка — К1.3 ЮЗ", swRestPos + new Vector3(-2.2f, 0f, -1.6f));
                log.AppendLine($"  ✔ добавлена «{br3.Name}» (4 кота + Стремянка) @ {swRestPos:F1}, зона X[2535..2596] Z[1985..2046]");

                s_buildMat = null;
                FixSceneIds(scene, log);
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveOpenScenes();
                Undo.CollapseUndoOperations(group);
                Debug.Log(log.ToString(), rootSW.gameObject);
            }
            catch (Exception e)
            {
                Undo.RevertAllDownToGroup(group);
                s_buildMat = null;
                Debug.LogError("[Бригады] ✖ " + e.Message + "\n" + e.StackTrace);
            }
        }

        private const string PumpCrewRootName = "Бригада 5 — Бетононасос и сменный Бетоновоз (2+2 кота)";
        private const string PumpFbxPath = "Assets/TerrainPrefs/Concrete pump.fbx";
        private const string ConcreteTruckPrefabPath = "Assets/VehicleWorkshop/Generated/ConcreteTruck_Workshop.prefab";

        [MenuItem("CatCooks/Стройка/Бригады/0g. Шаг 6 — Бетононасос + клон Бетоновоза (зона смены) + 4 кота + 2-ярусная опалубка", priority = -3)]
        public static void SetupConcretePumpAndClonedTruck()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[Бригады] выйди из Play"); return; }

            var scene = EditorSceneManager.GetActiveScene();
            CCCrewBoss boss = UnityEngine.Object.FindFirstObjectByType<CCCrewBoss>(FindObjectsInactive.Include);
            if (boss == null) { Debug.LogError("[Бригады] нет CCCrewBoss в сцене"); return; }

            var log = new StringBuilder("БРИГАДЫ v176 → Бетононасос + выделенный клон Бетоновоза (зона смены) + экипажи 2+2 кота + 2-ярусная опалубка\n");
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Бетононасос и клон Бетоновоза");
            try
            {
                // 1. Обновляем префаб и существующие опалубки под 2-ярусную перестановку (ShellRoot + Lower/UpperConcreteCore)
                SaveFormworkPrefab(log);
                foreach (CCColumnFormwork fw in UnityEngine.Object.FindObjectsByType<CCColumnFormwork>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    Transform oldVis = fw.transform.Find("FormworkVisualRoot");
                    if (oldVis != null) Undo.DestroyObjectImmediate(oldVis.gameObject);
                    fw.BuildGeometry(fw.transform);
                    EditorUtility.SetDirty(fw);
                }
                log.AppendLine("  ✔ пересобрана геометрия всех CCColumnFormwork под 2 яруса (0..5.05 м → 5.05..10.10 м)");

                // 2. Убираем прошлый запуск связки (идемпотентно)
                GameObject oldRoot = FindRoot(scene, PumpCrewRootName);
                if (oldRoot != null) Undo.DestroyObjectImmediate(oldRoot);

                // Если в сцене был пустой декоративный «Concrete pump (1)» — переносим его на рабочую позицию вместо дублирования!
                GameObject existingPump = FindRoot(scene, "Concrete pump (1)");
                float floorY = 165.89f;
                Vector3 pumpPos = new Vector3(2567.95f, floorY, 2069.5f);
                Quaternion pumpRot = Quaternion.Euler(0f, 90f, 0f); // +Z (приёмный бункер) смотрит на +X к бетоновозу; -Z (кабина) смотрит на -X

                Transform root = New(PumpCrewRootName, null, pumpPos, scene).transform;
                GameObject crewGo = New("Контроллер Бетононасоса и Бетоновоза", root, pumpPos, scene);
                Undo.AddComponent<NetworkObject>(crewGo);
                CCConcretePumpCrew crew = Undo.AddComponent<CCConcretePumpCrew>(crewGo);

                GameObject pumpGo;
                if (existingPump != null)
                {
                    pumpGo = existingPump;
                    Undo.SetTransformParent(pumpGo.transform, root, "Перенос бетононасоса в бригаду");
                    Undo.RecordObject(pumpGo.transform, "Позиция бетононасоса");
                    pumpGo.name = "Бетононасос (Concrete pump)";
                    pumpGo.transform.position = pumpPos;
                    pumpGo.transform.rotation = pumpRot;
                    pumpGo.transform.localScale = Vector3.one;
                    pumpGo.SetActive(true);
                    log.AppendLine($"  ✔ задействован сценовый бетононасос @ {pumpPos:F1} rotY=90°");
                }
                else
                {
                    GameObject pumpFbx = AssetDatabase.LoadAssetAtPath<GameObject>(PumpFbxPath);
                    if (pumpFbx == null) { Debug.LogError("[Бригады] не найден " + PumpFbxPath); return; }
                    pumpGo = (GameObject)PrefabUtility.InstantiatePrefab(pumpFbx, scene);
                    Undo.RegisterCreatedObjectUndo(pumpGo, "Создать бетононасос");
                    pumpGo.name = "Бетононасос (Concrete pump)";
                    pumpGo.transform.SetParent(root, true);
                    pumpGo.transform.position = pumpPos;
                    pumpGo.transform.rotation = pumpRot;
                    pumpGo.transform.localScale = Vector3.one;
                    log.AppendLine($"  ✔ инстанцирован {PumpFbxPath} @ {pumpPos:F1} rotY=90°");
                }

                // v177: кинематический Rigidbody + твёрдый BoxCollider + NavMeshObstacle, чтобы CCCrewHazards видел бетононасос как технику
                // и коты НИКОГДА не проходили сквозь корпус (и уступали дорогу, когда насос едет к колонне)!
                Rigidbody pumpRb = pumpGo.GetComponent<Rigidbody>();
                if (pumpRb == null) pumpRb = Undo.AddComponent<Rigidbody>(pumpGo);
                pumpRb.mass = 9000f;
                pumpRb.isKinematic = true;
                pumpRb.useGravity = false;

                BoxCollider pumpCol = pumpGo.GetComponent<BoxCollider>();
                if (pumpCol == null) pumpCol = Undo.AddComponent<BoxCollider>(pumpGo);
                pumpCol.center = new Vector3(0f, 1.55f, 0.25f);
                pumpCol.size = new Vector3(2.75f, 2.95f, 8.3f);
                UnityEngine.AI.NavMeshObstacle pumpObs = pumpGo.GetComponent<UnityEngine.AI.NavMeshObstacle>();
                if (pumpObs == null) pumpObs = Undo.AddComponent<UnityEngine.AI.NavMeshObstacle>(pumpGo);
                pumpObs.shape = UnityEngine.AI.NavMeshObstacleShape.Box;
                pumpObs.center = new Vector3(0f, 1.3f, 0.25f);
                pumpObs.size = new Vector3(3.45f, 3.0f, 9.1f);
                pumpObs.carving = true;
                pumpObs.carveOnlyStationary = true;
                pumpObs.carvingMoveThreshold = 0.2f;
                pumpObs.carvingTimeToStationary = 0.25f;

                // 3. Зона смены бетоновозов (TruckSwapZone) с чистым зазором +10.35 м (жёлоб ровно по центру -Z, стрела не цепляет воронку!)
                Vector3 swapPos = pumpPos + pumpRot * (Vector3.forward * 10.35f);
                Transform swapZone = New("Площадка смены бетоновозов (TruckSwapZone)", root, swapPos, scene).transform;
                swapZone.rotation = pumpRot;
                BuildSwapZoneMarking(swapZone);

                // 4. Клонируем ИМЕННО сценовый ConcreteTruck_Workshop (у него настроены реальные ChuteSwivel, ChuteOutlet, mixLever и dischargeLever!)
                CCConcreteTruckVehicle origTruck = null;
                foreach (CCConcreteTruckVehicle ct in UnityEngine.Object.FindObjectsByType<CCConcreteTruckVehicle>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                {
                    if (ct.name == "ConcreteTruck_Workshop" || (ct.chutePivot != null && ct.mixLever != null))
                    {
                        origTruck = ct;
                        break;
                    }
                }
                GameObject truckGo = null;
                if (origTruck != null)
                {
                    truckGo = UnityEngine.Object.Instantiate(origTruck.gameObject);
                    Undo.RegisterCreatedObjectUndo(truckGo, "Клон бетоновоза монолитчиков");
                }
                else
                {
                    GameObject truckPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ConcreteTruckPrefabPath);
                    if (truckPrefab != null)
                    {
                        truckGo = (GameObject)PrefabUtility.InstantiatePrefab(truckPrefab, scene);
                        Undo.RegisterCreatedObjectUndo(truckGo, "Клон бетоновоза монолитчиков");
                    }
                }
                if (truckGo == null) { Debug.LogError("[Бригады] не найден ConcreteTruck_Workshop для клонирования!"); return; }

                truckGo.name = "Бетоновоз монолитчиков (сменный)";
                truckGo.transform.SetParent(root, true);
                Vector3 truckSpawnPos = swapPos + pumpRot * (Vector3.forward * 1.8f);
                truckGo.transform.position = truckSpawnPos;
                truckGo.transform.rotation = pumpRot;
                Rigidbody truckRb = truckGo.GetComponent<Rigidbody>();
                if (truckRb != null) truckRb.isKinematic = true;
                CCConcreteTruckVehicle truckComp = truckGo.GetComponent<CCConcreteTruckVehicle>();
                // v178: выставляем исходный ChuteSwivel на -90° по Y, чтобы при chuteStep=0 жёлоб смотрел РОВНО ПО ЦЕНТРУ назад (-Z) в бункер!
                if (truckComp != null && truckComp.chutePivot != null)
                    truckComp.chutePivot.localEulerAngles = new Vector3(0f, -90f, 0f);
                log.AppendLine($"  ✔ клонирован полный сценовый «{truckGo.name}» @ {truckSpawnPos:F1} (chute={(truckComp.chutePivot ? truckComp.chutePivot.name : "null")} @ -90°, levers={(truckComp.mixLever ? truckComp.mixLever.name : "null")}, оригинал игрока не тронут!)");

                // 5. Спавним 4 котов: 2 на бетоновоз + 2 на бетононасос
                GameObject model = FindCatModel(log);
                s_matLogged = false;
                s_buildMat = boss.CatMaterial != null ? boss.CatMaterial : PickCatMaterial(model);

                Transform catsRoot = New("Экипажи Бетононасоса и Бетоновоза (4 кота)", root, pumpPos, scene).transform;
                crew.PumpRoot = pumpGo.transform;
                crew.SupplyTruck = truckComp;
                crew.TruckSwapZone = swapZone;
                crew.PourDurationSeconds = 11.5f;
                crew.RefillDurationSeconds = 7.5f;
                crew.RefillSeparation = 10.35f;
                crew.TruckCapacityRefills = 3.0f;

                crew.TruckDriverCat = Cat(catsRoot, model, "Бетоновоз — водитель", truckSpawnPos + pumpRot * new Vector3(-3.4f, 0f, 2.2f));
                crew.TruckChuteCat = Cat(catsRoot, model, "Бетоновоз — оператор лотка", truckSpawnPos + pumpRot * new Vector3(3.1f, 0f, 1.4f));
                crew.PumpDriverCat = Cat(catsRoot, model, "Бетононасос — водитель", pumpPos + pumpRot * new Vector3(3.4f, 0f, -2.5f));
                crew.PumpOperatorCat = Cat(catsRoot, model, "Бетононасос — оператор стрелы", pumpPos + pumpRot * new Vector3(-3.2f, 0f, -0.8f));
                EditorUtility.SetDirty(crew);
                log.AppendLine("  ✔ созданы 2+2 кота (экипаж бетоновоза + экипаж бетононасоса) и привязаны к технике!");

                // Убираем пустую старую заглушку «Коты: Бетонщики» если она пустая
                GameObject emptyOld = FindRoot(scene, "Коты: Бетонщики");
                if (emptyOld != null && emptyOld.transform.childCount == 0 && emptyOld.GetComponents<Component>().Length <= 1)
                    Undo.DestroyObjectImmediate(emptyOld);

                s_buildMat = null;
                FixSceneIds(scene, log);
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveOpenScenes();
                Undo.CollapseUndoOperations(group);
                Debug.Log(log.ToString(), root.gameObject);
            }
            catch (Exception e)
            {
                Undo.RevertAllDownToGroup(group);
                s_buildMat = null;
                Debug.LogError("[Бригады] ✖ " + e.Message + "\n" + e.StackTrace);
            }
        }

        private static void BuildSwapZoneMarking(Transform zone)
        {
            Material yellowMat = LoadOrCreateZoneMat("Assets/CatCooks/Crews/Prefabs/SwapZoneYellow.mat", new Color(0.96f, 0.74f, 0.08f));
            Material darkMat = LoadOrCreateZoneMat("Assets/CatCooks/Crews/Prefabs/SwapZoneDark.mat", new Color(0.14f, 0.14f, 0.15f));
            // 4 плоских полосы-границы стоянки бетоновоза (3.9 × 9.2 м) на уровне пола
            float hw = 1.95f, hl = 4.6f;
            ZoneStrip(zone, "BorderL", new Vector3(-hw, 0.025f, 0f), new Vector3(0.20f, 0.03f, hl * 2f), yellowMat);
            ZoneStrip(zone, "BorderR", new Vector3(hw, 0.025f, 0f), new Vector3(0.20f, 0.03f, hl * 2f), yellowMat);
            ZoneStrip(zone, "BorderF", new Vector3(0f, 0.025f, hl), new Vector3(hw * 2f + 0.2f, 0.03f, 0.22f), darkMat);
            ZoneStrip(zone, "BorderB", new Vector3(0f, 0.025f, -hl), new Vector3(hw * 2f + 0.2f, 0.03f, 0.22f), yellowMat);
        }

        private static Material LoadOrCreateZoneMat(string assetPath, Color col)
        {
            Material m = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
            if (m != null) return m;
            if (!AssetDatabase.IsValidFolder("Assets/CatCooks/Crews/Prefabs"))
                AssetDatabase.CreateFolder("Assets/CatCooks/Crews", "Prefabs");
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Standard");
            m = new Material(sh) { color = col };
            AssetDatabase.CreateAsset(m, assetPath);
            return m;
        }

        private static void ZoneStrip(Transform parent, string name, Vector3 lp, Vector3 sc, Material mat)
        {
            GameObject g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            g.name = name;
            Collider c = g.GetComponent<Collider>();
            if (c != null) UnityEngine.Object.DestroyImmediate(c);
            g.transform.SetParent(parent, false);
            g.transform.localPosition = lp;
            g.transform.localScale = sc;
            Renderer r = g.GetComponent<Renderer>();
            if (r != null) r.sharedMaterial = mat;
        }

        private const string ElectricianRootName = "Бригада 6 — Электрики и инженерная сеть (4 кота)";
        private const string PowerMobilePrefab = "Assets/CatCooks/SiteUtilities/Generated/Power_Mobile.prefab";
        private const string PowerTripodTwinPrefab = "Assets/CatCooks/SiteUtilities/Generated/Power_TripodTwin.prefab";
        private const string PowerTripodFloodPrefab = "Assets/CatCooks/SiteUtilities/Generated/Power_TripodFlood.prefab";

        [MenuItem("CatCooks/Стройка/Бригады/0i. Шаг 7 — Бригада электриков (4 кота) + генератор, катушка, тройники, фонари и физичные провода", priority = -1)]
        public static void SetupElectricianCrew()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[Бригады] выйди из Play"); return; }

            var scene = EditorSceneManager.GetActiveScene();
            CCCrewBoss boss = UnityEngine.Object.FindFirstObjectByType<CCCrewBoss>(FindObjectsInactive.Include);
            if (boss == null) { Debug.LogError("[Бригады] нет CCCrewBoss в сцене"); return; }

            var log = new StringBuilder("БРИГАДЫ v180 → Новая модульная электросеть + физичные провода на полу + Бригада электриков (4 кота)\n");
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Бригада электриков и инженерная сеть");
            try
            {
                // 1. Чисто удаляем старую статичную электросеть на востоке (Power_*, Провода — ..., пустой Коты: Электрики)
                int removedOld = 0;
                foreach (GameObject r in scene.GetRootGameObjects())
                {
                    if (r == null) continue;
                    if (r.name == ElectricianRootName ||
                        r.name.StartsWith("Power_") ||
                        r.name.StartsWith("Провода — ") ||
                        r.name == "Коты: Электрики")
                    {
                        Undo.DestroyObjectImmediate(r);
                        removedOld++;
                    }
                }
                if (removedOld > 0) log.AppendLine($"  ✔ удалены старые статичные объекты электросети ({removedOld} шт.)");

                // 2. Сохраняем переиспользуемые префабы Катушки и Тройника в Assets/CatCooks/Power/Prefabs/
                SavePowerNodePrefab("PowerSpool", CatCooks.Power.CCPowerNode.NodeKind.Spool, 4, "Кабельная катушка (4 розетки)", log);
                SavePowerNodePrefab("PowerSplitter", CatCooks.Power.CCPowerNode.NodeKind.Splitter, 3, "Уличный тройник (3 розетки)", log);

                float floorY = 165.89f;
                Vector3 basePos = new Vector3(2585.5f, floorY, 2046.5f);
                Transform root = New(ElectricianRootName, null, basePos, scene).transform;

                GameObject crewGo = New("Контроллер Электриков", root, basePos, scene);
                Undo.AddComponent<NetworkObject>(crewGo);
                var crew = Undo.AddComponent<CatCooks.Power.CCElectricianCrew>(crewGo);

                // 3. Мобильный генератор на колёсиках (Power_Mobile.prefab)
                var genNode = SpawnPowerPrefab(root, scene, PowerMobilePrefab, "Генератор строительный",
                    new Vector3(2585.5f, floorY + 0.52f, 2046.5f), Quaternion.Euler(0f, -90f, 0f),
                    CatCooks.Power.CCPowerNode.NodeKind.Generator, 2, "Дизель-генератор");
                crew.Generator = genNode;
                log.AppendLine("  ✔ установлен дизель-генератор @ (2585.5, 2046.5)");

                // 4. Строительная кабельная катушка с 4 розетками и вращающимся барабаном (справа от площадки доставки — чистые коридоры для всех кабелей!)
                var spoolNode = SpawnProceduralPowerNode(root, scene, "Катушка-удлинитель (главная)",
                    new Vector3(2585.0f, floorY, 2051.8f), Quaternion.Euler(0f, -90f, 0f),
                    CatCooks.Power.CCPowerNode.NodeKind.Spool, 4, "Кабельная катушка (4 розетки)");
                crew.MainSpool = spoolNode;

                // 5. Два уличных распределительных тройника-колодки (у ЮЗ-растворщиков и у СЗ-кухни/монолитчиков)
                var split1 = SpawnProceduralPowerNode(root, scene, "Тройник-удлинитель #1 (ЮЗ — бетономешалка)",
                    new Vector3(2574.5f, floorY, 2040.5f), Quaternion.Euler(0f, 35f, 0f),
                    CatCooks.Power.CCPowerNode.NodeKind.Splitter, 3, "Тройник ЮЗ (3 розетки)");
                var split2 = SpawnProceduralPowerNode(root, scene, "Тройник-удлинитель #2 (СЗ — кухня/монолит)",
                    new Vector3(2576.5f, floorY, 2061.5f), Quaternion.Euler(0f, -20f, 0f),
                    CatCooks.Power.CCPowerNode.NodeKind.Splitter, 3, "Тройник СЗ (3 розетки)");
                crew.Splitters.Add(split1);
                crew.Splitters.Add(split2);

                // 6. Три переносных строительных прожектора на треногах (Power_TripodTwin + Power_TripodFlood)
                var lampSW = SpawnPowerPrefab(root, scene, PowerTripodTwinPrefab, "Прожектор #1 (ЮЗ — трубы и мешалка)",
                    new Vector3(2565.5f, floorY + 0.08f, 2036.0f), Quaternion.Euler(0f, -125f, 0f),
                    CatCooks.Power.CCPowerNode.NodeKind.Lamp, 1, "Прожектор ЮЗ");
                var lampNW = SpawnPowerPrefab(root, scene, PowerTripodFloodPrefab, "Прожектор #2 (СЗ — опалубка и насос)",
                    new Vector3(2567.8f, floorY + 0.08f, 2062.8f), Quaternion.Euler(0f, -45f, 0f),
                    CatCooks.Power.CCPowerNode.NodeKind.Lamp, 1, "Прожектор СЗ");
                var lampKitchen = SpawnPowerPrefab(root, scene, PowerTripodTwinPrefab, "Прожектор #3 (Кухня и доставка)",
                    new Vector3(2586.0f, floorY + 0.08f, 2059.0f), Quaternion.Euler(0f, -125f, 0f),
                    CatCooks.Power.CCPowerNode.NodeKind.Lamp, 1, "Прожектор Кухни");
                crew.Lamps.Add(lampSW);
                crew.Lamps.Add(lampNW);
                crew.Lamps.Add(lampKitchen);

                // 7. Шесть физичных Verlet-кабелей на полу (с реальным спотыканием и выдёргиванием при перенатяжении!)
                Transform cablesRoot = New("Физичные кабели электросети (6 линий)", root, basePos, scene).transform;
                AddCableTask(cablesRoot, scene, crew, "Кабель 1: Генератор → Катушка", genNode, 0, spoolNode, 0, 1, 14f, false);
                AddCableTask(cablesRoot, scene, crew, "Кабель 2: Катушка → Тройник ЮЗ", spoolNode, 1, split1, 0, 1, 18f, true);
                AddCableTask(cablesRoot, scene, crew, "Кабель 3: Катушка → Тройник СЗ", spoolNode, 2, split2, 0, 2, 22f, true);
                AddCableTask(cablesRoot, scene, crew, "Кабель 4: Катушка → Прожектор Кухни", spoolNode, 3, lampKitchen, 0, 2, 16f, true);
                AddCableTask(cablesRoot, scene, crew, "Кабель 5: Тройник ЮЗ → Прожектор ЮЗ", split1, 1, lampSW, 0, 3, 15f, false);
                AddCableTask(cablesRoot, scene, crew, "Кабель 6: Тройник СЗ → Прожектор СЗ", split2, 1, lampNW, 0, 3, 15f, false);

                // 8. Спавним 4 котов-электриков рядом с генератором и катушкой
                GameObject model = FindCatModel(log);
                s_matLogged = false;
                s_buildMat = boss.CatMaterial != null ? boss.CatMaterial : PickCatMaterial(model);

                Transform catsRoot = New("Коты-электрики (4 кота)", root, basePos, scene).transform;
                string[] eNames =
                {
                    "Электрик — мастер (генератор)",
                    "Электрик — кабельщик А (катушка)",
                    "Электрик — кабельщик Б (тройники)",
                    "Электрик — монтажник света (прожекторы)"
                };
                for (int i = 0; i < 4; i++)
                {
                    Vector3 sp = new Vector3(2582.5f + (i % 2) * 2.2f, floorY, 2044.5f - (i / 2) * 1.8f);
                    crew.Cats.Add(Cat(catsRoot, model, eNames[i], sp));
                }
                EditorUtility.SetDirty(crew);
                log.AppendLine("  ✔ созданы 4 кота-электрика + 1 генератор + 1 катушка + 2 тройника + 3 прожектора + 6 физичных кабелей!");

                s_buildMat = null;
                FixSceneIds(scene, log);
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveOpenScenes();
                Undo.CollapseUndoOperations(group);
                Debug.Log(log.ToString(), root.gameObject);
            }
            catch (Exception e)
            {
                Undo.RevertAllDownToGroup(group);
                s_buildMat = null;
                Debug.LogError("[Бригады] ✖ " + e.Message + "\n" + e.StackTrace);
            }
        }

        private const string MonolithCraneOpsRootName = "Бригада 7 — Рюмка бетона и Смена бетоновоза краном (2 кота)";
        private const string RyumkaBucketPrefabPath = "Assets/Scripts/NewCookingSystem/InstrumPrefs/рюмка бетона (1).prefab";

        [MenuItem("CatCooks/Стройка/Бригады/0j. Шаг 8 — Рюмка бетона + Смена бетоновоза Башенным краном #1 (+2 такелажника)", priority = 0)]
        public static void SetupMonolithCraneOps()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[Бригады] выйди из Play"); return; }

            var scene = EditorSceneManager.GetActiveScene();
            CCCrewBoss boss = UnityEngine.Object.FindFirstObjectByType<CCCrewBoss>(FindObjectsInactive.Include);
            if (boss == null) { Debug.LogError("[Бригады] нет CCCrewBoss в сцене"); return; }

            CCConcretePumpCrew pumpCrew = UnityEngine.Object.FindFirstObjectByType<CCConcretePumpCrew>(FindObjectsInactive.Include);
            if (pumpCrew == null) { Debug.LogError("[Бригады] сначала выполни шаг 6 (Бетононасос и Бетоновоз)"); return; }

            CCWorkCrane towerCrane = null;
            GameObject craneGo = GameObject.Find("кран башенный сборка на тест");
            if (craneGo != null) towerCrane = craneGo.GetComponent<CCWorkCrane>();
            if (towerCrane == null) towerCrane = UnityEngine.Object.FindFirstObjectByType<CCWorkCrane>(FindObjectsInactive.Include);
            if (towerCrane == null) { Debug.LogError("[Бригады] не найден Башенный кран #1 (CCWorkCrane)"); return; }

            var log = new StringBuilder("БРИГАДЫ v181 → Рюмка бетона + Смена бетоновоза Башенным краном #1 (+2 такелажника монолита)\n");
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Рюмка бетона и смена бетоновоза краном");
            try
            {
                // 1. Идемпотентная пересборка только своего контейнера (рюмка игрока в сцене НЕ трогается!)
                foreach (GameObject r in scene.GetRootGameObjects())
                    if (r != null && r.name == MonolithCraneOpsRootName)
                        Undo.DestroyObjectImmediate(r);

                float floorY = 165.89f;
                Vector3 bucketPadPos = new Vector3(2585.8f, floorY, 2076.5f);
                Vector3 offRoofDepotPos = new Vector3(2524.0f, 160.0f, 2068.0f);

                Transform root = New(MonolithCraneOpsRootName, null, bucketPadPos, scene).transform;

                // 2. Площадка стоянки рюмки (визуальная жёлтая разметка 2.6×2.6 м)
                Transform bucketPad = New("Площадка рюмки бетона (BucketPad)", root, bucketPadPos, scene).transform;
                Material yellowMat = LoadOrCreateZoneMat("Assets/CatCooks/Crews/Prefabs/SwapZoneYellow.mat", new Color(0.96f, 0.74f, 0.08f));
                ZoneStrip(bucketPad, "PadL", new Vector3(-1.3f, 0.025f, 0f), new Vector3(0.16f, 0.03f, 2.6f), yellowMat);
                ZoneStrip(bucketPad, "PadR", new Vector3(1.3f, 0.025f, 0f), new Vector3(0.16f, 0.03f, 2.6f), yellowMat);
                ZoneStrip(bucketPad, "PadF", new Vector3(0f, 0.025f, 1.3f), new Vector3(2.76f, 0.03f, 0.16f), yellowMat);
                ZoneStrip(bucketPad, "PadB", new Vector3(0f, 0.025f, -1.3f), new Vector3(2.76f, 0.03f, 0.16f), yellowMat);

                // 3. Депо смены бетоновозов за западным краем крыши (в зоне стрелы Крана #1: ~34.7 м)
                Transform swapDepot = New("Депо смены бетоновозов (OffRoofSwapDepot)", root, offRoofDepotPos, scene).transform;

                // 4. Клонируем выделенную «Рюмку бетона» из префаба пользователя (оригинал игрока в сцене не трогаем!)
                GameObject bucketPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(RyumkaBucketPrefabPath);
                if (bucketPrefab == null)
                    throw new InvalidOperationException("Не найден префаб рюмки: " + RyumkaBucketPrefabPath);

                GameObject crewBucketGo = (GameObject)PrefabUtility.InstantiatePrefab(bucketPrefab, scene);
                Undo.RegisterCreatedObjectUndo(crewBucketGo, "Создать рюмку бетона монолитчиков");
                crewBucketGo.name = "Рюмка бетона монолитчиков (кран)";
                crewBucketGo.transform.SetParent(root, true);
                crewBucketGo.transform.position = bucketPadPos;
                crewBucketGo.transform.rotation = Quaternion.identity;

                Rigidbody brb = crewBucketGo.GetComponent<Rigidbody>();
                if (brb != null)
                {
                    brb.isKinematic = true;
                    brb.useGravity = false;
                }
                var bObs = crewBucketGo.GetComponent<UnityEngine.AI.NavMeshObstacle>();
                if (bObs == null) bObs = Undo.AddComponent<UnityEngine.AI.NavMeshObstacle>(crewBucketGo);
                bObs.shape = UnityEngine.AI.NavMeshObstacleShape.Box;
                bObs.center = new Vector3(0f, 0.9f, 0f);
                bObs.size = new Vector3(1.55f, 1.8f, 1.55f);
                bObs.carving = true;

                CatCooks.Food.RyumkaGate bucketGate = crewBucketGo.GetComponent<CatCooks.Food.RyumkaGate>();
                log.AppendLine($"  ✔ создана выделенная рюмка бетона монолитчиков на {bucketPadPos:F1} (RyumkaGate={(bucketGate != null ? "OK" : "NULL")})");

                // 5. Спавним 2 выделенных котов-такелажников/бадейщиков монолита
                GameObject model = FindCatModel(log);
                s_matLogged = false;
                s_buildMat = boss.CatMaterial != null ? boss.CatMaterial : PickCatMaterial(model);

                Transform catsRoot = New("Такелажники монолита (2 кота)", root, bucketPadPos, scene).transform;
                CCCrewCat riggerA = Cat(catsRoot, model, "Монолит — такелажник А (рюмка/кран)", bucketPadPos + new Vector3(-2.2f, 0f, 1.4f));
                CCCrewCat riggerB = Cat(catsRoot, model, "Монолит — бадейщик Б (рюмка/кран)", bucketPadPos + new Vector3(2.2f, 0f, 1.4f));

                // 6. Контроллер операций башенного крана для монолитчиков
                GameObject opsGo = New("Контроллер Рюмки и Смены Бетоновоза", root, bucketPadPos, scene);
                Undo.AddComponent<NetworkObject>(opsGo);
                CCMonolithCraneOps ops = Undo.AddComponent<CCMonolithCraneOps>(opsGo);
                ops.TowerCrane = towerCrane;
                ops.PumpCrew = pumpCrew;
                ops.CrewBucket = crewBucketGo.transform;
                ops.BucketGate = bucketGate;
                ops.BucketPad = bucketPad;
                ops.OffRoofSwapDepot = swapDepot;
                ops.RiggerA = riggerA;
                ops.RiggerB = riggerB;
                ops.BucketFillSeconds = 5.5f;
                ops.BucketPourSeconds = 9.5f;
                ops.BucketCooldownSeconds = 16.0f;
                ops.Log = true;
                EditorUtility.SetDirty(ops);

                log.AppendLine($"  ✔ подключён Башенный кран #1 «{towerCrane.name}» + Бетононасос/Бетоновоз + 2 кота-такелажника!");

                s_buildMat = null;
                FixSceneIds(scene, log);
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveOpenScenes();
                Undo.CollapseUndoOperations(group);
                Debug.Log(log.ToString(), root.gameObject);
            }
            catch (Exception e)
            {
                Undo.RevertAllDownToGroup(group);
                s_buildMat = null;
                Debug.LogError("[Бригады] ✖ " + e.Message + "\n" + e.StackTrace);
            }
        }

        private static void AddCableTask(Transform parent, UnityEngine.SceneManagement.Scene scene,
            CatCooks.Power.CCElectricianCrew crew, string name,
            CatCooks.Power.CCPowerNode fromN, int fromSock, CatCooks.Power.CCPowerNode toN, int toSock,
            int catIdx, float maxLen, bool orange)
        {
            GameObject go = New(name, parent, fromN.transform.position, scene);
            Undo.AddComponent<NetworkObject>(go);
            var cab = Undo.AddComponent<CatCooks.Power.CCGroundCable>(go);
            cab.NodeA = fromN;
            cab.SocketIndexA = fromSock;
            cab.NodeB = toN;
            cab.SocketIndexB = toSock;
            cab.MaxLength = maxLen;
            cab.OrangeJacket = orange;
            crew.Tasks.Add(new CatCooks.Power.CCElectricianCrew.CableTask
            {
                Cable = cab,
                FromNode = fromN,
                FromSocket = fromSock,
                ToNode = toN,
                ToSocket = toSock,
                AssignedCatIndex = catIdx
            });
        }

        private static CatCooks.Power.CCPowerNode SpawnPowerPrefab(Transform parent, UnityEngine.SceneManagement.Scene scene,
            string prefabPath, string name, Vector3 pos, Quaternion rot,
            CatCooks.Power.CCPowerNode.NodeKind kind, int sockets, string label)
        {
            GameObject pf = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            GameObject go = pf != null ? (GameObject)PrefabUtility.InstantiatePrefab(pf, scene) : New(name, parent, pos, scene);
            if (pf != null) Undo.RegisterCreatedObjectUndo(go, "Создать " + name);
            go.name = name;
            go.transform.SetParent(parent, true);
            go.transform.position = pos;
            go.transform.rotation = rot;
            if (go.GetComponent<NetworkObject>() == null) Undo.AddComponent<NetworkObject>(go);
            var node = go.GetComponent<CatCooks.Power.CCPowerNode>();
            if (node == null) node = Undo.AddComponent<CatCooks.Power.CCPowerNode>(go);
            node.Kind = kind;
            node.MaxSockets = sockets;
            node.DisplayName = label;
            return node;
        }

        private static CatCooks.Power.CCPowerNode SpawnProceduralPowerNode(Transform parent, UnityEngine.SceneManagement.Scene scene,
            string name, Vector3 pos, Quaternion rot, CatCooks.Power.CCPowerNode.NodeKind kind, int sockets, string label)
        {
            GameObject go = New(name, parent, pos, scene);
            go.transform.rotation = rot;
            Undo.AddComponent<NetworkObject>(go);
            var node = Undo.AddComponent<CatCooks.Power.CCPowerNode>(go);
            node.Kind = kind;
            node.MaxSockets = sockets;
            node.DisplayName = label;
            node.BuildProceduralVisual(go.transform, kind);
            return node;
        }

        private static void SavePowerNodePrefab(string prefabName, CatCooks.Power.CCPowerNode.NodeKind kind, int sockets, string label, StringBuilder log)
        {
            if (!AssetDatabase.IsValidFolder("Assets/CatCooks/Power")) AssetDatabase.CreateFolder("Assets/CatCooks", "Power");
            if (!AssetDatabase.IsValidFolder("Assets/CatCooks/Power/Prefabs")) AssetDatabase.CreateFolder("Assets/CatCooks/Power", "Prefabs");
            string path = $"Assets/CatCooks/Power/Prefabs/{prefabName}.prefab";
            var temp = new GameObject(prefabName);
            var node = temp.AddComponent<CatCooks.Power.CCPowerNode>();
            node.Kind = kind;
            node.MaxSockets = sockets;
            node.DisplayName = label;
            node.BuildProceduralVisual(temp.transform, kind);
            PrefabUtility.SaveAsPrefabAsset(temp, path);
            UnityEngine.Object.DestroyImmediate(temp);
            log.AppendLine("  ✔ сохранён префаб: " + path);
        }

        private static GameObject ConfigureNewMixerPrefab(StringBuilder log)
        {
            GameObject src = AssetDatabase.LoadAssetAtPath<GameObject>(NewMixerPrefabPath);
            if (src == null)
            {
                log.AppendLine("  ⚠ не найден префаб новой бетономешалки: " + NewMixerPrefabPath);
                return null;
            }
            GameObject root = PrefabUtility.LoadPrefabContents(NewMixerPrefabPath);
            try
            {
                if (root.GetComponent<NetworkObject>() == null) root.AddComponent<NetworkObject>();
                if (root.GetComponent<FishNet.Component.Transforming.NetworkTransform>() == null)
                    root.AddComponent<FishNet.Component.Transforming.NetworkTransform>();
                Rigidbody rb = root.GetComponent<Rigidbody>();
                if (rb == null) rb = root.AddComponent<Rigidbody>();
                rb.mass = 140f;
                rb.isKinematic = true;
                rb.useGravity = false;

                if (root.GetComponent<BoxCollider>() == null)
                {
                    BoxCollider bc = root.AddComponent<BoxCollider>();
                    bc.center = new Vector3(0f, -0.002f, 0.002f);
                    bc.size = new Vector3(0.014f, 0.032f, 0.018f);
                }

                ConcreteMixer cm = root.GetComponent<ConcreteMixer>();
                if (cm == null) cm = root.AddComponent<ConcreteMixer>();

                Transform bowlBase = root.transform.Find("bowl base");
                Transform bowl = bowlBase != null ? bowlBase.Find("bowl") : null;
                Transform button = root.transform.Find("button");
                Transform handle = bowlBase != null ? bowlBase.Find("motor wheel") : null;

                var so = new SerializedObject(cm);
                so.FindProperty("_drum").objectReferenceValue = bowl;
                so.FindProperty("_barrelPivot").objectReferenceValue = bowlBase;
                so.FindProperty("_drumSpinAxis").vector3Value = new Vector3(0f, 0f, 1f);
                so.FindProperty("_barrelTurnAxis").vector3Value = new Vector3(0f, 1f, 0f);
                so.FindProperty("_turnMin").floatValue = -75f;
                so.FindProperty("_turnMax").floatValue = 75f;
                so.ApplyModifiedPropertiesWithoutUndo();

                if (button != null)
                {
                    if (button.GetComponent<BoxCollider>() == null) button.gameObject.AddComponent<BoxCollider>();
                    MixerButtonPart bp = button.GetComponent<MixerButtonPart>();
                    if (bp == null) bp = button.gameObject.AddComponent<MixerButtonPart>();
                    var sbp = new SerializedObject(bp);
                    sbp.FindProperty("_partId").intValue = 0;
                    sbp.FindProperty("_turnOn").boolValue = true;
                    sbp.FindProperty("_toggleMode").boolValue = true;
                    sbp.ApplyModifiedPropertiesWithoutUndo();
                }

                if (handle != null)
                {
                    if (handle.GetComponent<BoxCollider>() == null) handle.gameObject.AddComponent<BoxCollider>();
                    MixerHandlePart hp = handle.GetComponent<MixerHandlePart>();
                    if (hp == null) hp = handle.gameObject.AddComponent<MixerHandlePart>();
                    var shp = new SerializedObject(hp);
                    shp.FindProperty("_partId").intValue = 2;
                    shp.ApplyModifiedPropertiesWithoutUndo();
                }

                GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, NewMixerPrefabPath);
                log.AppendLine($"  ✔ настроен префаб новой бетономешалки: bowl={(bowl ? bowl.name : "null")}, pivot={(bowlBase ? bowlBase.name : "null")}, button={(button ? button.name : "null")}, handle={(handle ? handle.name : "null")}");
                return saved;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }
    }
}
#endif
