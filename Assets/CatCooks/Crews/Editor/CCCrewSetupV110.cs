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
    /// v110. Больше бригад по краям стройки, ящики с инструментами, стремянки и подъёмники, запас переносных куч;
    /// набор инструментов котов из папки с моделями.
    /// </summary>
    public static partial class CCCrewSetup
    {
        private const string ZonesName = "Зоны бригад (v110)";
        private const string GearName = "Инструменты и стремянки (v110)";
        private const string PilesName = "Кучи у мест работы (запас)";
        private const string MoreCatsName = "Коты бригад (v110)";
        private const string KitPath = "Assets/CatCooks/Crews/Resources/CatCooksCrew/CrewTools.asset";
        private const string ToolsDefaultFolder = "Assets/CatCooks/Crews/Tools";

        // ───────── 8. больше бригад ─────────

        [MenuItem("CatCooks/Стройка/Бригады/8. Больше бригад, инструменты, стремянки, кучи", priority = 8)]
        public static void MoreBrigades()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[Бригады] выйди из Play"); return; }
            CCCrewBoss boss = UnityEngine.Object.FindFirstObjectByType<CCCrewBoss>(FindObjectsInactive.Include);
            if (boss == null) { Debug.LogError("[Бригады] нет прораба — сначала «1. Стройка у выбранного дома»"); return; }
            CCHouseBuild site = null;
            foreach (CCBrigade b in boss.Brigades) if (b.Site != null) { site = b.Site; break; }
            if (site == null) site = UnityEngine.Object.FindFirstObjectByType<CCHouseBuild>(FindObjectsInactive.Include);
            if (site == null || site.House == null) { Debug.LogError("[Бригады] нет стройки с домом"); return; }
            CityModuleHouse house = site.House;
            var scene = boss.gameObject.scene;
            var log = new StringBuilder("БРИГАДЫ v110 → больше бригад у «" + house.name + "»\n");

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Больше бригад");
            try
            {
                // прежний запуск этого пункта — убрать (можно жать повторно)
                Undo.RecordObject(boss, "Бригады");
                int removed = 0;
                for (int i = boss.Brigades.Count - 1; i >= 0; i--)
                {
                    CCBrigade b = boss.Brigades[i];
                    if (b.Name == null || !(b.Name.StartsWith("Монтажники ") || b.Name.StartsWith("Подносчики "))) continue;
                    foreach (CCCrewCat c in b.Cats) if (c != null) Undo.DestroyObjectImmediate(c.gameObject);
                    boss.Brigades.RemoveAt(i); removed++;
                }
                foreach (string n in new[] { ZonesName, GearName, PilesName, MoreCatsName })
                {
                    GameObject old = FindRoot(scene, n);
                    if (old != null) Undo.DestroyObjectImmediate(old);
                }
                if (removed > 0) log.AppendLine($"  убраны прежние v110-бригады: {removed}");

                // область работы — призраки (что строят коты), иначе крыша дома
                Bounds area = GhostArea(house, out bool fromGhosts);
                float floorY = area.min.y;
                Vector3 c0 = new Vector3(area.center.x, floorY, area.center.z);
                float ex = Mathf.Max(2f, area.extents.x), ez = Mathf.Max(2f, area.extents.z);
                log.AppendLine(fromGhosts ? $"  область работы: призраки {area.size.x:0.#}×{area.size.z:0.#} м, пол {floorY:0.0}" : "  ⚠ призраков нет — область по дому");

                // 8 зон: 4 угла и 4 середины сторон (чуть снаружи области, но на полу; край крыши — тянем к центру)
                var zonesRoot = New(ZonesName, null, c0, scene).transform;
                Vector3[] dirs =
                {
                    new Vector3(1, 0, 1), new Vector3(-1, 0, 1), new Vector3(-1, 0, -1), new Vector3(1, 0, -1),
                    new Vector3(1, 0, 0), new Vector3(0, 0, 1), new Vector3(-1, 0, 0), new Vector3(0, 0, -1)
                };
                string[] zoneNames = { "угол +X+Z", "угол −X+Z", "угол −X−Z", "угол +X−Z", "край +X", "край +Z", "край −X", "край −Z" };
                var zones = new Transform[8];
                for (int i = 0; i < 8; i++)
                {
                    Vector3 want = c0 + new Vector3(dirs[i].x * (ex + 1.5f), 0f, dirs[i].z * (ez + 1.5f));
                    Vector3 p = ZoneSpot(c0, want, floorY);
                    zones[i] = New("Зона " + (i + 1) + " (" + zoneNames[i] + ")", zonesRoot, p, scene).transform;
                }

                // коты
                GameObject model = FindCatModel(log);
                s_matLogged = false;
                s_buildMat = boss.CatMaterial != null ? boss.CatMaterial : PickCatMaterial(model);
                var catsRoot = New(MoreCatsName, null, c0, scene).transform;
                CCTool[] roleTools = { CCTool.Welder, CCTool.Sledge, CCTool.NailGun, CCTool.Drill };
                string[] roleNames = { "сварщики", "кувалда", "гвоздепистолет", "дрель" };
                int cats = 0;
                for (int k = 0; k < 4; k++)
                {
                    var br = new CCBrigade { Name = "Монтажники " + (k + 1) + " (" + roleNames[k] + ")", Role = CCCrewRole.Builders, Site = site,
                        RestPoint = zones[k], StartTool = roleTools[k], StayInZone = true };
                    for (int i = 0; i < 4; i++) { br.Cats.Add(Cat(catsRoot, model, $"Монтажник {k + 1}.{i + 1}", CatSpot(zones[k].position, i, 4))); cats++; }
                    boss.Brigades.Add(br);
                }
                for (int k = 0; k < 2; k++)
                {
                    Transform z = zones[4 + k * 2];
                    var br = new CCBrigade { Name = "Подносчики " + (k + 1), Role = CCCrewRole.Haulers, Site = site, RestPoint = z, StayInZone = true };
                    for (int i = 0; i < 3; i++) { br.Cats.Add(Cat(catsRoot, model, $"Подносчик {k + 1}.{i + 1}", CatSpot(z.position, i, 3))); cats++; }
                    boss.Brigades.Add(br);
                }
                s_buildMat = null;
                log.AppendLine($"  бригады: 4 × монтажники (по 4 кота, свои инструменты: сварка / кувалда / гвоздепистолет / дрель) по углам, 2 × подносчики (по 3) по краям — котов {cats}");

                // прежние бригады — тоже по зонам
                int zi = 5;
                foreach (CCBrigade b in boss.Brigades)
                {
                    if (b.Name != null && (b.Name.StartsWith("Монтажники ") || b.Name.StartsWith("Подносчики "))) continue;
                    b.StayInZone = true;
                    if (b.Role == CCCrewRole.Builders && b.StartTool == CCTool.None) b.StartTool = CCTool.Sledge;
                    if (b.RestPoint == null) { b.RestPoint = zones[zi]; zi = zi == 5 ? 7 : 5; }
                }

                // ящики с инструментами: у каждой зоны, у складов кранов и у бытовки
                var gearRoot = New(GearName, null, c0, scene).transform;
                int boxes = 0;
                for (int i = 0; i < 8; i++) { ToolBox(gearRoot, "Ящик с инструментами — зона " + (i + 1), ZoneSpot(zones[i].position, zones[i].position + Side(zones[i].position, c0) * 1.6f, floorY)); boxes++; }
                foreach (CCWorkCrane cr in UnityEngine.Object.FindObjectsByType<CCWorkCrane>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    if (cr.Site == null) { Undo.RecordObject(cr, "Кран"); cr.Site = site; EditorUtility.SetDirty(cr); }
                    foreach (CCMaterialStock pad in cr.Pads)
                        if (pad != null) { ToolBox(gearRoot, "Ящик с инструментами — у «" + cr.name + "»", pad.transform.position + pad.transform.right * 2.2f); boxes++; break; }
                }
                ToolBox(gearRoot, "Ящик с инструментами — бытовка", boss.transform.position + Vector3.right * 1.5f); boxes++;
                log.AppendLine($"  ящики с инструментами: {boxes} (общие — в каждом всё; у бригад свои большие с начала)");

                // стремянки и подъёмники
                int ladders = 0, lifts = 0;
                for (int i = 0; i < 4; i++) { Gear(gearRoot, CCLiftGear.GearKind.Ladder, "Стремянка " + (i + 1), ZoneSpot(zones[i].position, zones[i].position - Side(zones[i].position, c0) * 1.5f, floorY)); ladders++; }
                foreach (int i in new[] { 5, 7 }) { Gear(gearRoot, CCLiftGear.GearKind.Scissor, "Ножничный подъёмник " + (++lifts), ZoneSpot(zones[i].position, zones[i].position + Vector3.Cross(Vector3.up, Side(zones[i].position, c0)) * 2f, floorY)); }
                log.AppendLine($"  стремянки: {ladders} (по углам), ножничные подъёмники: {lifts}");

                // запас переносных куч (прораб ставит их у мест работы, пустые — убирает)
                var pilesRoot = New(PilesName, null, boss.transform.position, scene).transform;
                for (int i = 0; i < 8; i++)
                {
                    var go = new GameObject("Куча " + (i + 1));
                    Undo.RegisterCreatedObjectUndo(go, "Куча");
                    Undo.SetTransformParent(go.transform, pilesRoot, "Куча");
                    go.transform.localPosition = Vector3.zero;
                    Undo.AddComponent<NetworkObject>(go);
                    var s = Undo.AddComponent<CCMaterialStock>(go);
                    s.Cargo = i % 3 == 2 ? CCCargo.Pipes : CCCargo.Brick; s.Role = CCStockRole.Pile; s.Max = 6; s.StartCount = 0; s.RefillSeconds = 0f; s.ApproachRadius = 1.1f;
                    EditorUtility.SetDirty(s);
                }
                log.AppendLine("  переносные кучи: 8 в запасе (кирпич, трубы) — появятся у мест работы по мере нужды");

                // прораб: v110 включено
                boss.CraneInstall = true; boss.UseGear = true; boss.Bustle = true;
                if (boss.LightCargo == null || boss.LightCargo.Length == 0) boss.LightCargo = new[] { CCCargo.Brick, CCCargo.Pipes };
                EditorUtility.SetDirty(boss);

                // навмеш — шире (зоны снаружи)
                foreach (CCCrewNavMesh nm in UnityEngine.Object.FindObjectsByType<CCCrewNavMesh>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    Undo.RecordObject(nm, "Навмеш");
                    Vector3 need = new Vector3(area.size.x + 40f, nm.Size.y, area.size.z + 40f);
                    nm.Size = Vector3.Max(nm.Size, need);
                    EditorUtility.SetDirty(nm);
                }

                FixSceneIds(scene, log);
                EditorSceneManager.MarkSceneDirty(scene);
                Undo.CollapseUndoOperations(group);
                Selection.activeGameObject = zonesRoot.gameObject;
                log.AppendLine("\nДальше: сохрани сцену → Play (хост). Зоны, ящики, стремянки, подъёмники — обычные объекты, двигай как удобно.");
                log.AppendLine("Модели инструментов: положи в папку → выдели её в Project → «9. Инструменты котов из папки».");
                Debug.Log(log.ToString(), boss);
            }
            catch (Exception e)
            {
                Undo.RevertAllDownToGroup(group);
                s_buildMat = null;
                Debug.LogError("[Бригады] ✖ " + e.Message + "\n" + e.StackTrace);
            }
        }

        /// <summary>Где строят коты: границы призраков (в редакторе они видны), иначе верх дома.</summary>
        private static Bounds GhostArea(CityModuleHouse house, out bool fromGhosts)
        {
            fromGhosts = false;
            Bounds b = default; bool any = false;
            foreach (CCGhostCell g in house.GetComponentsInChildren<CCGhostCell>(true))
                foreach (Renderer r in g.GetComponentsInChildren<Renderer>(true))
                { if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds); }
            if (any) { fromGhosts = true; return b; }
            Bounds hb = HouseBounds(house);
            Vector3 top = SnapDown(hb.center + Vector3.up * hb.extents.y);
            return new Bounds(new Vector3(hb.center.x, top.y + 1.5f, hb.center.z), new Vector3(hb.size.x * 0.7f, 3f, hb.size.z * 0.7f));
        }

        /// <summary>Точка на полу (высота пола ±0.6): от желаемой — к центру, пока под ней не пол (край крыши).</summary>
        private static Vector3 ZoneSpot(Vector3 center, Vector3 want, float floorY)
        {
            Physics.SyncTransforms();
            for (int t = 0; t <= 12; t++)
            {
                Vector3 p = Vector3.Lerp(want, center, t / 12f);
                if (Physics.Raycast(new Vector3(p.x, floorY + 1.6f, p.z), Vector3.down, out RaycastHit hit, 2.4f, ~0, QueryTriggerInteraction.Ignore) &&
                    Mathf.Abs(hit.point.y - floorY) < 0.6f)
                    return hit.point;
            }
            return new Vector3(center.x, floorY, center.z);
        }

        private static Vector3 Side(Vector3 p, Vector3 center)
        {
            Vector3 d = Vector3.ProjectOnPlane(p - center, Vector3.up);
            return d.sqrMagnitude > 0.01f ? d.normalized : Vector3.forward;
        }

        private static void ToolBox(Transform parent, string name, Vector3 at)
        {
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, name);
            Undo.SetTransformParent(go.transform, parent, name);
            go.transform.position = at;
            Undo.AddComponent<CCToolBox>(go);
        }

        private static void Gear(Transform parent, CCLiftGear.GearKind kind, string name, Vector3 at)
        {
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, name);
            Undo.SetTransformParent(go.transform, parent, name);
            go.transform.position = at;
            Undo.AddComponent<NetworkObject>(go);
            var g = Undo.AddComponent<CCLiftGear>(go);
            g.Kind = kind;
            g.MaxHeight = kind == CCLiftGear.GearKind.Ladder ? 2f : 4.5f;
            EditorUtility.SetDirty(g);
        }

        // ───────── 9. инструменты из папки ─────────

        // v112/v173: коробки/вёдра (чуть крупнее — мультяшно-выразительные в лапах котов!)
        private static readonly (string[] keys, CCTool tool, float size)[] BoxKeys =
        {
            (new[] { "welding machine", "weldingmachine", "welding_machine", "weld machine", "сварочный аппарат", "сварочник" }, CCTool.Welder, 0.62f),
            (new[] { "nailbox", "nail box", "nail_box", "коробка гвозд" }, CCTool.NailGun, 0.34f),
            (new[] { "bucket", "ведро" }, CCTool.Trowel, 0.58f),
        };

        private static readonly (string[] keys, CCTool tool, float size)[] ToolKeys =
        {
            (new[] { "sledge", "кувалд" }, CCTool.Sledge, 1.18f),
            (new[] { "jackhammer", "jack hammer", "jack_hammer", "отбойн" }, CCTool.Jackhammer, 1.15f),
            (new[] { "shovel", "spade", "лопат" }, CCTool.Shovel, 1.58f),
            (new[] { "broom", "метл", "метёл", "швабр" }, CCTool.Broom, 1.55f),
            (new[] { "vibrator", "вибратор", "вибробулав" }, CCTool.Vibrator, 1.12f),
            (new[] { "perforator", "перфорат", "drill", "дрел", "шуруп", "screwdriver" }, CCTool.Drill, 0.64f),
            (new[] { "grinder", "болгар", "угловая шлиф" }, CCTool.Grinder, 0.66f),
            (new[] { "nailgun", "nail_gun", "nail gun", "гвоздезаб", "гвоздепист", "nailer" }, CCTool.NailGun, 0.62f),
            (new[] { "weld", "свар", "torch", "держак" }, CCTool.Welder, 0.58f),
            (new[] { "crowbar", "pry", "монтировк", "лом" }, CCTool.Crowbar, 0.96f),
            (new[] { "wrench", "spanner", "ключ" }, CCTool.Wrench, 0.48f),
            (new[] { "trowel", "shelma", "кельм", "мастерок", "мастерк", "шпател" }, CCTool.Trowel, 0.48f),
            (new[] { "брандспойт", "nozzle", "шланг" }, CCTool.Hose, 0.66f),
            (new[] { "tape", "рулетк", "level", "уровень" }, CCTool.Tape, 0.24f),
            (new[] { "hammer", "hummer", "молот" }, CCTool.Hammer, 0.64f),
        };

        private static readonly string[] LadderKeys = { "ladder", "стремян", "лестн" };

        [MenuItem("CatCooks/Стройка/Бригады/9. Инструменты котов из папки", priority = 9)]
        public static void ToolsFromFolder()
        {
            string folder = null;
            if (Selection.activeObject != null)
            {
                string sel = AssetDatabase.GetAssetPath(Selection.activeObject);
                if (AssetDatabase.IsValidFolder(sel)) folder = sel;
                else if (!string.IsNullOrEmpty(sel)) folder = System.IO.Path.GetDirectoryName(sel).Replace('\\', '/');
            }
            if (string.IsNullOrEmpty(folder) || !folder.StartsWith("Assets")) folder = ToolsDefaultFolder;
            if (!AssetDatabase.IsValidFolder(folder)) { System.IO.Directory.CreateDirectory(folder); AssetDatabase.Refresh(); }
            string outDir = folder + "/Коты (визуал)";
            var log = new StringBuilder("ИНСТРУМЕНТЫ КОТОВ из «" + folder + "»\n");

            // кандидаты: сперва папка, потом (чего не хватило) — весь проект по точным словам
            var found = new Dictionary<CCTool, GameObject>();
            var boxes = new Dictionary<CCTool, GameObject>();
            GameObject ladder = null;
            Collect(new[] { folder }, outDir, found, boxes, ref ladder, false, log);
            Collect(new[] { "Assets" }, outDir, found, boxes, ref ladder, true, log);

            if (!AssetDatabase.IsValidFolder(outDir)) { System.IO.Directory.CreateDirectory(outDir); AssetDatabase.Refresh(); }
            CCToolKit kit = AssetDatabase.LoadAssetAtPath<CCToolKit>(KitPath);
            if (kit == null)
            {
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(KitPath));
                kit = ScriptableObject.CreateInstance<CCToolKit>();
                AssetDatabase.CreateAsset(kit, KitPath);
                log.AppendLine("  создан набор: " + KitPath);
            }
            Undo.RecordObject(kit, "Инструменты котов");
            foreach (var kv in found)
            {
                float size = 0.35f;
                foreach (var k in ToolKeys) if (k.tool == kv.Key) size = k.size;
                GameObject dup = Duplicate(kv.Value, outDir, "Кот — " + CCCrew.ToolName(kv.Key), size);
                if (dup == null) continue;
                CCToolKit.Entry old = kit.FindEntry(kv.Key);
                kit.Tools.RemoveAll(e => e == null || e.Tool == kv.Key);
                var entry = new CCToolKit.Entry { Tool = kv.Key, Prefab = dup, Scale = 1f };
                if (old != null) { entry.HoldPos = old.HoldPos; entry.HoldEuler = old.HoldEuler; entry.Box = old.Box; entry.BoxHoldPos = old.BoxHoldPos; entry.BoxHoldEuler = old.BoxHoldEuler; }
                kit.Tools.Add(entry);
                log.AppendLine($"  {CCCrew.ToolName(kv.Key)}: «{kv.Value.name}» → {AssetDatabase.GetAssetPath(dup)}");
            }
            foreach (var kv in boxes)
            {
                float size = 0.3f;
                foreach (var k in BoxKeys) if (k.tool == kv.Key) size = k.size;
                GameObject dup = Duplicate(kv.Value, outDir, "Кот — " + CCCrew.BoxName(kv.Key), size, true);
                if (dup == null) continue;
                CCToolKit.Entry e = kit.FindEntry(kv.Key);
                if (e == null) { e = new CCToolKit.Entry { Tool = kv.Key }; kit.Tools.Add(e); }
                e.Box = dup;
                log.AppendLine($"  {CCCrew.BoxName(kv.Key)} (носит вместе с «{CCCrew.ToolName(kv.Key)}»): «{kv.Value.name}» → {AssetDatabase.GetAssetPath(dup)}");
            }
            if (ladder != null)
            {
                GameObject dup = Duplicate(ladder, outDir, "Кот — стремянка", 2.4f);
                if (dup != null) { kit.Ladder = dup; log.AppendLine($"  стремянка: «{ladder.name}» → {AssetDatabase.GetAssetPath(dup)}"); }
            }
            foreach (CCTool t in Enum.GetValues(typeof(CCTool)))
                if (t != CCTool.None && kit.Find(t) == null) log.AppendLine($"  {CCCrew.ToolName(t)}: модели нет — муляж из блоков");
            EditorUtility.SetDirty(kit);
            AssetDatabase.SaveAssets();
            log.AppendLine("\nОригиналы не тронуты — коты держат копии без скриптов и коллайдеров (папка «Коты (визуал)»).");
            log.AppendLine("Размер подогнан сам; как держит в лапе — CrewTools → Tools → Hold Pos / Hold Euler. Перезапусти Play.");
            Selection.activeObject = kit;
            Debug.Log(log.ToString(), kit);
        }

        private static void Collect(string[] roots, string outDir, Dictionary<CCTool, GameObject> found, Dictionary<CCTool, GameObject> boxes, ref GameObject ladder, bool strict, StringBuilder log)
        {
            var seen = new HashSet<string>();
            foreach (string q in new[] { "t:Prefab", "t:Model" })
                foreach (string guid in AssetDatabase.FindAssets(q, roots))
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    if (!seen.Add(path) || path.StartsWith(outDir) || path.Contains("/Коты (визуал)/")) continue;
                    string n = System.IO.Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
                    if (Has(n, LadderKeys)) { if (ladder == null) ladder = AssetDatabase.LoadAssetAtPath<GameObject>(path); continue; }
                    bool isBox = false;
                    foreach (var k in BoxKeys)
                    {
                        if (!Has(n, k.keys)) continue;
                        isBox = true;
                        if (!boxes.ContainsKey(k.tool))
                        {
                            var bgo = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                            if (bgo != null && bgo.GetComponentInChildren<Renderer>(true) != null) boxes[k.tool] = bgo;
                        }
                        break;
                    }
                    if (isBox) continue;
                    foreach (var k in ToolKeys)
                    {
                        if (found.ContainsKey(k.tool)) continue;
                        if (strict && (k.tool == CCTool.Tape || k.tool == CCTool.Crowbar)) continue;     // «level», «лом» — слишком частые слова
                        if (!Has(n, k.keys)) continue;
                        var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                        if (go != null && go.GetComponentInChildren<Renderer>(true) != null) found[k.tool] = go;
                        break;
                    }
                }
        }

        private static bool Has(string n, string[] keys) { foreach (string k in keys) if (n.Contains(k)) return true; return false; }

        /// <summary>Копия модели: только вид (без скриптов, коллайдеров, тел, сети), размер — под кота (длинная сторона = size, м).</summary>
        private static GameObject Duplicate(GameObject src, string outDir, string name, float size, bool standing = false)
        {
            GameObject g = PrefabUtility.InstantiatePrefab(src) as GameObject;
            if (g == null) g = UnityEngine.Object.Instantiate(src);
            try
            {
                if (PrefabUtility.IsPartOfPrefabInstance(g)) PrefabUtility.UnpackPrefabInstance(g, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                g.transform.position = Vector3.zero; g.transform.rotation = Quaternion.identity;
                foreach (var c in g.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.DestroyImmediate(c);
                foreach (var c in g.GetComponentsInChildren<Rigidbody>(true)) UnityEngine.Object.DestroyImmediate(c);
                for (int pass = 0; pass < 3; pass++)
                {
                    MonoBehaviour[] all = g.GetComponentsInChildren<MonoBehaviour>(true);
                    for (int i = all.Length - 1; i >= 0; i--) if (all[i] != null && !(all[i] is NetworkObject)) UnityEngine.Object.DestroyImmediate(all[i]);
                }
                foreach (var c in g.GetComponentsInChildren<NetworkObject>(true)) UnityEngine.Object.DestroyImmediate(c);
                foreach (var c in g.GetComponentsInChildren<Animator>(true)) UnityEngine.Object.DestroyImmediate(c);

                Bounds b = default; bool any = false;
                foreach (Renderer r in g.GetComponentsInChildren<Renderer>(true)) { if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds); }
                if (any)
                {
                    float big = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
                    if (big > 1e-4f) g.transform.localScale *= size / big;
                    // опорная точка — у низа (стремянка стоит на полу) или в центре (инструмент в лапе)
                    b = default; any = false;
                    foreach (Renderer r in g.GetComponentsInChildren<Renderer>(true)) { if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds); }
                    Vector3 pivot = size > 2f || standing ? new Vector3(b.center.x, b.min.y, b.center.z) : b.center;     // стремянка, коробка — стоят на полу
                    var root = new GameObject(name);
                    g.transform.SetParent(root.transform, true);
                    g.transform.position -= pivot;
                    g.name = "Модель";
                    g = root;
                }
                else g.name = name;
                string path = AssetDatabase.GenerateUniqueAssetPath(outDir + "/" + name + ".prefab");
                foreach (string guid in AssetDatabase.FindAssets(name + " t:Prefab", new[] { outDir }))
                {
                    string p = AssetDatabase.GUIDToAssetPath(guid);
                    if (System.IO.Path.GetFileNameWithoutExtension(p) == name) { path = p; break; }          // обновить прежнюю копию
                }
                return PrefabUtility.SaveAsPrefabAsset(g, path);
            }
            finally { if (g != null) UnityEngine.Object.DestroyImmediate(g); }
        }
    }
}
#endif
