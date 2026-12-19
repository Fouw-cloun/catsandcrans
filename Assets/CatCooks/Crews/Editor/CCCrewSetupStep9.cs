#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using CatCooks.SiteTools;
using FishNet.Object;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CatCooks.Crews.Editor
{
    /// <summary>
    /// v183. ШАГ 9 — ЗАВЕРШЕНИЕ БАЗОВОГО СОСТАВА ЗАПАДНОЙ ПОЛОВИНЫ СТРОЙКИ (+9 котов → 46 котов):
    ///  1) Создаёт переиспользуемые префабы модульных труб (прямые, отводы 90°, задвижка, ревизионный люк, замок шланга, связка труб)
    ///     в Assets/CatCooks/SiteUtilities/Pipes/Prefabs/ на базе стилей и арматуры CCPipeBuilder / CCUtilityArt!
    ///  2) Бригада 8 — Сантехники (4 кота): тянут 2 параллельные нитки труб (холодная синяя + горячая красная) от реального
    ///     существующего узла C_2_1_2 на ЮЗ, заказывая ЦЕЛЫЕ связки труб у Башенного крана #1.
    ///  3) Бригада 9 — Уборщики (3 кота): 2 сборщика с мешками (скидывают мусор в кузов Самосвала) + 1 с метлой.
    ///  4) Бригада 10 — Бригадиры с чертежами (2 кота): бесконечно обходят все участки, сверяют чертежи и собираются на планёрку.
    /// </summary>
    public static partial class CCCrewSetup
    {
        private const string PipePrefabsFolder = "Assets/CatCooks/SiteUtilities/Pipes/Prefabs";
        private const string PlumberRootName = "Бригада 8 — Сантехники (модульные трубы, 4 кота)";
        private const string CleanerRootName = "Бригада 9 — Уборщики стройки (пакеты, метла, самосвал, 3 кота)";
        private const string ForemanRootName = "Бригада 10 — Бригадиры с чертежами (2 кота)";

        [MenuItem("CatCooks/Стройка/Бригады/0k. Шаг 9 — Сантехники (4) + Уборщики (3) + Бригадиры с чертежами (2)", priority = 1)]
        public static void SetupPlumbersCleanersForemen()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[Бригады] выйди из Play"); return; }

            var scene = EditorSceneManager.GetActiveScene();
            CCCrewBoss boss = UnityEngine.Object.FindFirstObjectByType<CCCrewBoss>(FindObjectsInactive.Include);
            if (boss == null) { Debug.LogError("[Бригады] нет CCCrewBoss в сцене"); return; }

            CCWorkCrane towerCrane = null;
            GameObject craneGo = GameObject.Find("кран башенный сборка на тест");
            if (craneGo != null) towerCrane = craneGo.GetComponent<CCWorkCrane>();
            if (towerCrane == null) towerCrane = UnityEngine.Object.FindFirstObjectByType<CCWorkCrane>(FindObjectsInactive.Include);

            var log = new StringBuilder("БРИГАДЫ v183 → Шаг 9: Префабы труб + Сантехники (4) + Уборщики (3) + Бригадиры (2)\n");
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Шаг 9 — Сантехники, Уборщики, Бригадиры");
            try
            {
                // 1. Генерируем/обновляем переиспользуемые префабы модульных труб из CCPipeBuilder/CCUtilityArt
                EnsurePipePrefabs(log);

                // 2. Идемпотентная очистка предыдущей версии Шага 9 + пустой заглушки «Коты: Сантехники»
                foreach (GameObject r in scene.GetRootGameObjects())
                {
                    if (r == null) continue;
                    if (r.name == PlumberRootName || r.name == CleanerRootName || r.name == ForemanRootName ||
                        (r.name == "Коты: Сантехники" && r.transform.childCount == 0))
                        Undo.DestroyObjectImmediate(r);
                }

                GameObject model = FindCatModel(log);
                s_matLogged = false;
                s_buildMat = boss.CatMaterial != null ? boss.CatMaterial : PickCatMaterial(model);

                float floorY = 165.89f;

                // ───────── БРИГАДА 8: САНТЕХНИКИ (4 кота + модульная трасса от C_2_1_2 + связка труб для Крана #1) ─────────
                BuildPlumberBrigade(scene, model, towerCrane, floorY, log);

                // ───────── БРИГАДА 9: УБОРЩИКИ (3 кота + кучки мусора + сброс в Самосвал) ─────────
                BuildCleanerBrigade(scene, model, floorY, log);

                // ───────── БРИГАДА 10: ДВА БРИГАДИРА С ЧЕРТЕЖАМИ (2 кота) ─────────
                BuildForemanBrigade(scene, model, floorY, log);

                s_buildMat = null;
                FixSceneIds(scene, log);
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveOpenScenes();
                Undo.CollapseUndoOperations(group);
                Debug.Log(log.ToString());
            }
            catch (Exception e)
            {
                Undo.RevertAllDownToGroup(group);
                s_buildMat = null;
                Debug.LogError("[Бригады] ✖ " + e.Message + "\n" + e.StackTrace);
            }
        }

        // ───────── Генерация переиспользуемых префабов модульных труб ─────────

        private static void EnsurePipePrefabs(StringBuilder log)
        {
            if (!AssetDatabase.IsValidFolder("Assets/CatCooks/SiteUtilities/Pipes/Prefabs"))
                AssetDatabase.CreateFolder("Assets/CatCooks/SiteUtilities/Pipes", "Prefabs");

            SavePipeStraightPrefab("PipeModule_Straight_Cold", "367FAB", 0.24f, 3.2f, log);
            SavePipeStraightPrefab("PipeModule_Straight_Hot", "C05037", 0.24f, 3.2f, log);
            SavePipeElbowPrefab("PipeModule_Elbow90_Cold", "367FAB", 0.24f, log);
            SavePipeElbowPrefab("PipeModule_Elbow90_Hot", "C05037", 0.24f, log);
            SavePipeFittingModulePrefab("PipeModule_Valve_Cold", 0, 0, "367FAB", log);     // Задвижка (с ServiceHandwheel.fbx)
            SavePipeFittingModulePrefab("PipeModule_Hatch_Cold", 0, 2, "367FAB", log);     // Ревизионный люк (CCInspectionHatch)
            SavePipeFittingModulePrefab("PipeModule_HoseOutlet", 0, 1, "367FAB", log);     // Замок шланга (штуцер + вентиль)
            SavePipeBundlePrefab("PipeBundle_Crate", log);
        }

        private static void SavePipeStraightPrefab(string name, string colorHex, float radius, float length, StringBuilder log)
        {
            string path = $"{PipePrefabsFolder}/{name}.prefab";
            var root = new GameObject(name);
            float half = length * 0.5f;
            float pipeY = 0.52f;
            // Основная труба вдоль +X (без лишних коллайдеров на тонких частях, 1 аккуратный BoxCollider на всю секцию)
            CCUtilityArt.Rod(root.transform, "Труба", new Vector3(-half, pipeY, 0f), new Vector3(half, pipeY, 0f), radius, colorHex, false);
            CCUtilityArt.Rod(root.transform, "Фланец L", new Vector3(-half, pipeY, 0f), new Vector3(-half + 0.09f, pipeY, 0f), radius + 0.06f, "56616A", false);
            CCUtilityArt.Rod(root.transform, "Фланец R", new Vector3(half - 0.09f, pipeY, 0f), new Vector3(half, pipeY, 0f), radius + 0.06f, "56616A", false);
            // 2 стальные опоры-седла до пола
            foreach (float sx in new[] { -half * 0.62f, half * 0.62f })
            {
                CCUtilityArt.Box(root.transform, "Опора", new Vector3(sx, pipeY * 0.5f, 0f), new Vector3(0.14f, pipeY, 0.34f), "56616A", false);
                CCUtilityArt.Box(root.transform, "Пята", new Vector3(sx, 0.03f, 0f), new Vector3(0.28f, 0.06f, 0.48f), "ABB8B9", false);
            }
            AddPipeNavObstacle(root, new Vector3(0f, pipeY, 0f), new Vector3(length + 0.12f, 1.15f, radius * 2f + 0.24f));
            PrefabUtility.SaveAsPrefabAsset(root, path);
            UnityEngine.Object.DestroyImmediate(root);
            log.AppendLine("  ✔ префаб трубы: " + path);
        }

        private static void SavePipeElbowPrefab(string name, string colorHex, float radius, StringBuilder log)
        {
            string path = $"{PipePrefabsFolder}/{name}.prefab";
            var root = new GameObject(name);
            float pipeY = 0.52f;
            // Вход с -X до центра, выход в +Z (поворот 90° на север!)
            CCUtilityArt.Rod(root.transform, "Вход X", new Vector3(-0.95f, pipeY, 0f), new Vector3(0f, pipeY, 0f), radius, colorHex, false);
            CCUtilityArt.Rod(root.transform, "Выход Z", new Vector3(0f, pipeY, 0f), new Vector3(0f, pipeY, 0.95f), radius, colorHex, false);
            CCUtilityArt.Shape(root.transform, "Колено", PrimitiveType.Sphere, new Vector3(0f, pipeY, 0f), Vector3.one * (radius * 2.08f), colorHex, false);
            CCUtilityArt.Rod(root.transform, "Фланец X", new Vector3(-0.95f, pipeY, 0f), new Vector3(-0.86f, pipeY, 0f), radius + 0.06f, "56616A", false);
            CCUtilityArt.Rod(root.transform, "Фланец Z", new Vector3(0f, pipeY, 0.86f), new Vector3(0f, pipeY, 0.95f), radius + 0.06f, "56616A", false);
            CCUtilityArt.Box(root.transform, "Опора колена", new Vector3(0f, pipeY * 0.5f, 0f), new Vector3(0.28f, pipeY, 0.28f), "56616A", false);
            AddPipeNavObstacle(root, new Vector3(-0.35f, pipeY, 0.35f), new Vector3(1.25f, 1.15f, 1.25f));
            PrefabUtility.SaveAsPrefabAsset(root, path);
            UnityEngine.Object.DestroyImmediate(root);
            log.AppendLine("  ✔ префаб отвода: " + path);
        }

        private static void SavePipeFittingModulePrefab(string name, int line, int kind, string colorHex, StringBuilder log)
        {
            string path = $"{PipePrefabsFolder}/{name}.prefab";
            var root = new GameObject(name);
            float pipeY = 0.52f;
            // Короткий проходной патрубок вдоль +X длиной 1.3 м + настоящая арматура из CCPipeBuilder.BuildGridFitting!
            CCUtilityArt.Rod(root.transform, "Патрубок", new Vector3(-0.65f, pipeY, 0f), new Vector3(0.65f, pipeY, 0f), 0.24f, colorHex, false);
            CCUtilityArt.Rod(root.transform, "Фланец L", new Vector3(-0.65f, pipeY, 0f), new Vector3(-0.56f, pipeY, 0f), 0.30f, "56616A", false);
            CCUtilityArt.Rod(root.transform, "Фланец R", new Vector3(0.56f, pipeY, 0f), new Vector3(0.65f, pipeY, 0f), 0.30f, "56616A", false);
            CCUtilityArt.Box(root.transform, "Опора узла", new Vector3(0f, pipeY * 0.5f, 0f), new Vector3(0.22f, pipeY, 0.38f), "56616A", false);

            Transform fit = CCPipeBuilder.BuildGridFitting(root.transform, line, kind);
            // Удаляем сетевые скрипты интеракции у неактивных монтажных модулей (оставляя 100% реальную 3D-геометрию ServiceHandwheel, люка, болтов и штуцера!)
            foreach (var p in fit.GetComponentsInChildren<HydrantNutPart>(true)) UnityEngine.Object.DestroyImmediate(p);
            foreach (var n in fit.GetComponentsInChildren<HydrantNut>(true)) UnityEngine.Object.DestroyImmediate(n);
            foreach (var h in fit.GetComponentsInChildren<CCInspectionHatch>(true)) UnityEngine.Object.DestroyImmediate(h);
            foreach (var no in fit.GetComponentsInChildren<NetworkObject>(true)) UnityEngine.Object.DestroyImmediate(no);
            fit.localPosition = new Vector3(0f, pipeY, 0f);
            fit.localRotation = Quaternion.Euler(0f, 90f, 0f); // ось трубы вдоль X
            fit.localScale = Vector3.one * 0.62f;
            AddPipeNavObstacle(root, new Vector3(0f, pipeY + 0.1f, 0f), new Vector3(1.40f, 1.35f, 0.85f));

            PrefabUtility.SaveAsPrefabAsset(root, path);
            UnityEngine.Object.DestroyImmediate(root);
            log.AppendLine("  ✔ префаб арматуры: " + path);
        }

        private static void SavePipeBundlePrefab(string name, StringBuilder log)
        {
            string path = $"{PipePrefabsFolder}/{name}.prefab";
            var root = new GameObject(name);
            // Подложка-поддон + 6 отдельных дочерних труб PipeInBundle_1..6 (3 синие + 3 красные) в жёлтых стяжках!
            CCUtilityArt.Box(root.transform, "Брус L", new Vector3(-1.05f, 0.08f, 0f), new Vector3(0.16f, 0.16f, 1.35f), "7B5A38", false);
            CCUtilityArt.Box(root.transform, "Брус R", new Vector3(1.05f, 0.08f, 0f), new Vector3(0.16f, 0.16f, 1.35f), "7B5A38", false);
            Vector3[] slots =
            {
                new Vector3(0f, 0.32f, -0.34f), new Vector3(0f, 0.32f, 0f), new Vector3(0f, 0.32f, 0.34f),
                new Vector3(0f, 0.60f, -0.34f), new Vector3(0f, 0.60f, 0f), new Vector3(0f, 0.60f, 0.34f)
            };
            for (int i = 0; i < 6; i++)
            {
                string hex = i < 3 ? "367FAB" : "C05037";
                var pNode = CCUtilityArt.Node(root.transform, $"PipeInBundle_{i + 1}", slots[i]);
                CCUtilityArt.Rod(pNode, "Body", new Vector3(-1.45f, 0f, 0f), new Vector3(1.45f, 0f, 0f), 0.14f, hex, false);
                CCUtilityArt.Rod(pNode, "FlangeL", new Vector3(-1.45f, 0f, 0f), new Vector3(-1.38f, 0f, 0f), 0.17f, "56616A", false);
                CCUtilityArt.Rod(pNode, "FlangeR", new Vector3(1.38f, 0f, 0f), new Vector3(1.45f, 0f, 0f), 0.17f, "56616A", false);
            }
            // 2 жёлтых стяжных ремня связки
            foreach (float bx in new[] { -0.85f, 0.85f })
                CCUtilityArt.Box(root.transform, "Стяжка", new Vector3(bx, 0.46f, 0f), new Vector3(0.10f, 0.64f, 1.06f), "DF9D3E", false);

            var rb = root.AddComponent<Rigidbody>();
            rb.mass = 240f;
            rb.isKinematic = true;
            rb.useGravity = false;
            AddPipeNavObstacle(root, new Vector3(0f, 0.45f, 0f), new Vector3(3.15f, 1.0f, 1.25f));

            PrefabUtility.SaveAsPrefabAsset(root, path);
            UnityEngine.Object.DestroyImmediate(root);
            log.AppendLine("  ✔ префаб связки труб: " + path);
        }

        private static void AddPipeNavObstacle(GameObject go, Vector3 center, Vector3 size)
        {
            var obs = go.GetComponent<UnityEngine.AI.NavMeshObstacle>();
            if (obs == null) obs = go.AddComponent<UnityEngine.AI.NavMeshObstacle>();
            obs.shape = UnityEngine.AI.NavMeshObstacleShape.Box;
            obs.center = center;
            obs.size = size;
            obs.carving = true;
        }

        private static void BuildMainPipeTapIn(Transform parent, float floorY)
        {
            // Реальная заводская врезка (стальные хомуты-тройники + патрубок + опуск с 167.75 на 166.41),
            // соединяющая основные магистрали C_2_1_2 (синяя X=2567.38 Y=166.40; красная X=2568.90 Y=167.75)
            // с ответными фланцами нашей модульной трассы на X=2571.00 без миллиметра зазора!
            Transform tap = CCUtilityArt.Node(parent, "Врезка в основные магистрали C_2_1_2", Vector3.zero);
            tap.position = Vector3.zero;
            float targetY = floorY + 0.52f; // 166.410 м

            // 1) Синяя врезка (холодная вода: X=2567.38 → 2571.00, Y=166.41, Z=2017.50)
            float blueZ = 2017.50f;
            CCUtilityArt.Rod(tap, "Хомут синей магистрали", new Vector3(2567.38f, targetY, blueZ - 0.36f), new Vector3(2567.38f, targetY, blueZ + 0.36f), 0.455f, "56616A", false);
            CCUtilityArt.Rod(tap, "Переходник синий", new Vector3(2567.38f, targetY, blueZ), new Vector3(2571.00f, targetY, blueZ), 0.24f, "367FAB", false);
            CCUtilityArt.Rod(tap, "Фланец врезки синий", new Vector3(2570.91f, targetY, blueZ), new Vector3(2571.02f, targetY, blueZ), 0.31f, "56616A", false);
            CCUtilityArt.Box(tap, "Опора врезки синей", new Vector3(2569.4f, floorY + 0.26f, blueZ), new Vector3(0.18f, 0.52f, 0.36f), "56616A", false);
            AddPipeNavObstacle(tap.Find("Переходник синий").gameObject, Vector3.zero, new Vector3(1.4f, 1.0f, 1.4f));

            // 2) Красная врезка с плавным опуском (горячая вода: X=2568.90 Y=167.75 → колено X=2570.15 → вниз Y=166.41 → X=2571.00, Z=2019.20)
            float redZ = 2019.20f;
            float redTopY = 167.75f;
            float dropX = 2570.15f;
            CCUtilityArt.Rod(tap, "Хомут красной магистрали", new Vector3(2568.90f, redTopY, redZ - 0.40f), new Vector3(2568.90f, redTopY, redZ + 0.40f), 0.555f, "56616A", false);
            CCUtilityArt.Rod(tap, "Отвод верхний красный", new Vector3(2568.90f, redTopY, redZ), new Vector3(dropX, redTopY, redZ), 0.24f, "C05037", false);
            CCUtilityArt.Shape(tap, "Колено верхнее красное", PrimitiveType.Sphere, new Vector3(dropX, redTopY, redZ), Vector3.one * 0.50f, "C05037", false);
            CCUtilityArt.Rod(tap, "Опуск вертикальный красный", new Vector3(dropX, redTopY, redZ), new Vector3(dropX, targetY, redZ), 0.24f, "C05037", false);
            CCUtilityArt.Shape(tap, "Колено нижнее красное", PrimitiveType.Sphere, new Vector3(dropX, targetY, redZ), Vector3.one * 0.50f, "C05037", false);
            CCUtilityArt.Rod(tap, "Патрубок стыковки красный", new Vector3(dropX, targetY, redZ), new Vector3(2571.00f, targetY, redZ), 0.24f, "C05037", false);
            CCUtilityArt.Rod(tap, "Фланец врезки красный", new Vector3(2570.91f, targetY, redZ), new Vector3(2571.02f, targetY, redZ), 0.31f, "56616A", false);
            CCUtilityArt.Box(tap, "Опора врезки красной", new Vector3(dropX, floorY + 0.26f, redZ), new Vector3(0.24f, 0.52f, 0.38f), "56616A", false);
            // Общий NavMeshObstacle на зону врезки, чтобы коты не ходили под опуском
            GameObject obsGo = new GameObject("TapInObstacle");
            obsGo.transform.SetParent(tap, false);
            obsGo.transform.position = new Vector3(2569.4f, floorY + 0.6f, 2018.35f);
            AddPipeNavObstacle(obsGo, Vector3.zero, new Vector3(3.6f, 1.4f, 2.5f));
        }

        // ───────── Бригада 8: Сантехники (4 кота) ─────────

        private static void BuildPlumberBrigade(UnityEngine.SceneManagement.Scene scene, GameObject catModel, CCWorkCrane towerCrane, float floorY, StringBuilder log)
        {
            Vector3 padPos = new Vector3(2580.0f, floorY, 2013.0f);
            Transform root = New(PlumberRootName, null, padPos, scene).transform;

            // Площадка приёма связки труб от Башенного крана #1 (жёлтая разметка 3.6×2.0 м)
            Transform pad = New("Площадка связки труб (PipeBundlePad)", root, padPos, scene).transform;
            Material yMat = LoadOrCreateZoneMat("Assets/CatCooks/Crews/Prefabs/SwapZoneYellow.mat", new Color(0.96f, 0.74f, 0.08f));
            ZoneStrip(pad, "BL", new Vector3(-1.8f, 0.025f, 0f), new Vector3(0.14f, 0.03f, 2.0f), yMat);
            ZoneStrip(pad, "BR", new Vector3(1.8f, 0.025f, 0f), new Vector3(0.14f, 0.03f, 2.0f), yMat);
            ZoneStrip(pad, "BF", new Vector3(0f, 0.025f, 1.0f), new Vector3(3.74f, 0.03f, 0.14f), yMat);
            ZoneStrip(pad, "BB", new Vector3(0f, 0.025f, -1.0f), new Vector3(3.74f, 0.03f, 0.14f), yMat);

            // Связка труб (6 шт.) — Башенный кран #1 переносит её целиком!
            GameObject bundlePf = AssetDatabase.LoadAssetAtPath<GameObject>($"{PipePrefabsFolder}/PipeBundle_Crate.prefab");
            GameObject bundleGo = (GameObject)PrefabUtility.InstantiatePrefab(bundlePf, scene);
            Undo.RegisterCreatedObjectUndo(bundleGo, "Создать связку труб");
            bundleGo.name = "Связка труб сантехников (кран)";
            bundleGo.transform.SetParent(root, true);
            bundleGo.transform.position = padPos;
            bundleGo.transform.rotation = Quaternion.identity;
            if (bundleGo.GetComponent<NetworkObject>() == null) Undo.AddComponent<NetworkObject>(bundleGo);
            if (bundleGo.GetComponent<FishNet.Component.Transforming.NetworkTransform>() == null)
                Undo.AddComponent<FishNet.Component.Transforming.NetworkTransform>(bundleGo);

            Transform depot = New("Точка забора связки труб (поддон)", root, new Vector3(2533.8f, 182.3f, 2110.2f), scene).transform;

            // Модульная трасса из 11 элементов от существующего узла C_2_1_2 (2568.9, 165.9, 2018.4) вдоль сплошной ЮЗ плиты!
            Transform lineRoot = New("Модульная трасса сантехников (от C_2_1_2)", root, new Vector3(2571.0f, floorY, 2017.5f), scene).transform;
            BuildMainPipeTapIn(lineRoot, floorY);
            GameObject ctrlGo = New("Контроллер Сантехников", root, padPos, scene);
            Undo.AddComponent<NetworkObject>(ctrlGo);
            CCPlumberCrew crew = Undo.AddComponent<CCPlumberCrew>(ctrlGo);
            crew.TowerCrane = towerCrane;
            crew.PipeBundleObj = bundleGo.transform;
            crew.PipeBundlePad = pad;
            crew.CranePickDepot = depot;
            crew.PipesPerBundle = 6;
            crew.HoldCompletedSeconds = 40f;
            crew.Log = true;

            // Нитка 1 — Синяя (холодная вода, z = 2017.5, от C_2_1_2 на восток до x = 2588.0, потом поворот на север!)
            AddPipeModule(scene, lineRoot, crew, "PipeModule_Straight_Cold", "Синяя труба #1 (от узла C_2_1_2)", new Vector3(2572.6f, floorY, 2017.5f), Quaternion.identity, new Vector3(2571.0f, floorY + 0.5f, 2017.5f), true, false);
            AddPipeModule(scene, lineRoot, crew, "PipeModule_Valve_Cold", "Задвижка холодной воды", new Vector3(2574.85f, floorY, 2017.5f), Quaternion.identity, new Vector3(2574.2f, floorY + 0.5f, 2017.5f), false, true);
            AddPipeModule(scene, lineRoot, crew, "PipeModule_Straight_Cold", "Синяя труба #2 (магистраль)", new Vector3(2577.1f, floorY, 2017.5f), Quaternion.identity, new Vector3(2575.5f, floorY + 0.5f, 2017.5f), true, false);
            AddPipeModule(scene, lineRoot, crew, "PipeModule_Hatch_Cold", "Ревизионный люк магистрали", new Vector3(2579.35f, floorY, 2017.5f), Quaternion.identity, new Vector3(2578.7f, floorY + 0.5f, 2017.5f), false, true);
            AddPipeModule(scene, lineRoot, crew, "PipeModule_Straight_Cold", "Синяя труба #3 (к повороту)", new Vector3(2581.6f, floorY, 2017.5f), Quaternion.identity, new Vector3(2580.0f, floorY + 0.5f, 2017.5f), true, false);
            AddPipeModule(scene, lineRoot, crew, "PipeModule_Elbow90_Cold", "Отвод 90° синий (на север)", new Vector3(2584.15f, floorY, 2017.5f), Quaternion.identity, new Vector3(2583.2f, floorY + 0.5f, 2017.5f), false, false);
            AddPipeModule(scene, lineRoot, crew, "PipeModule_Straight_Cold", "Синяя труба #4 (северная ветка)", new Vector3(2584.15f, floorY, 2020.05f), Quaternion.Euler(0f, -90f, 0f), new Vector3(2584.15f, floorY + 0.5f, 2018.45f), true, false);
            AddPipeModule(scene, lineRoot, crew, "PipeModule_HoseOutlet", "Замок шланга (раздача воды)", new Vector3(2584.15f, floorY, 2022.3f), Quaternion.Euler(0f, -90f, 0f), new Vector3(2584.15f, floorY + 0.5f, 2021.65f), false, true);

            // Нитка 2 — Красная (горячая вода, параллельно на z = 2019.2 от того же узла C_2_1_2!)
            AddPipeModule(scene, lineRoot, crew, "PipeModule_Straight_Hot", "Красная труба #1 (горячая от C_2_1_2)", new Vector3(2572.6f, floorY, 2019.2f), Quaternion.identity, new Vector3(2571.0f, floorY + 0.5f, 2019.2f), true, false);
            AddPipeModule(scene, lineRoot, crew, "PipeModule_Straight_Hot", "Красная труба #2 (магистраль)", new Vector3(2575.8f, floorY, 2019.2f), Quaternion.identity, new Vector3(2574.2f, floorY + 0.5f, 2019.2f), true, false);
            AddPipeModule(scene, lineRoot, crew, "PipeModule_Elbow90_Hot", "Отвод 90° красный (к стояку)", new Vector3(2578.35f, floorY, 2019.2f), Quaternion.identity, new Vector3(2577.4f, floorY + 0.5f, 2019.2f), false, false);

            // 4 кота-сантехника
            Transform catsRoot = New("Коты-сантехники (4 кота)", root, padPos, scene).transform;
            crew.CarrierA = Cat(catsRoot, catModel, "Сантехник — монтажник А (трубы)", padPos + new Vector3(-2.4f, 0f, 1.5f));
            crew.CarrierB = Cat(catsRoot, catModel, "Сантехник — монтажник Б (трубы/придержка)", padPos + new Vector3(2.4f, 0f, 1.5f));
            crew.WelderCat = Cat(catsRoot, catModel, "Сантехник — сварщик труб", padPos + new Vector3(-2.4f, 0f, -1.5f));
            crew.FitterCat = Cat(catsRoot, catModel, "Сантехник — слесарь (задвижки/люки)", padPos + new Vector3(2.4f, 0f, -1.5f));

            EditorUtility.SetDirty(crew);
            log.AppendLine($"  ✔ Бригада 8 (Сантехники): 4 кота + 11 модулей труб от C_2_1_2 + связка для Башенного крана #1!");
        }

        private static void AddPipeModule(UnityEngine.SceneManagement.Scene scene, Transform parent, CCPlumberCrew crew,
            string prefabName, string label, Vector3 pos, Quaternion rot, Vector3 weldPos, bool isLong, bool isValveOrHatch)
        {
            GameObject pf = AssetDatabase.LoadAssetAtPath<GameObject>($"{PipePrefabsFolder}/{prefabName}.prefab");
            GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(pf, scene);
            Undo.RegisterCreatedObjectUndo(go, "Модуль трубы " + label);
            go.name = label;
            go.transform.SetParent(parent, true);
            go.transform.position = pos;
            go.transform.rotation = rot;
            go.SetActive(false); // включаются по мере монтажа и сварки!
            crew.Modules.Add(new CCPlumberCrew.PipeModuleSlot
            {
                Label = label,
                ModuleRoot = go.transform,
                WeldWorldPos = weldPos,
                IsLongPipe = isLong,
                IsValveOrHatch = isValveOrHatch
            });
        }

        // ───────── Бригада 9: Уборщики стройки (3 кота + мусор + Самосвал) ─────────

        private static void BuildCleanerBrigade(UnityEngine.SceneManagement.Scene scene, GameObject catModel, float floorY, StringBuilder log)
        {
            Vector3 basePos = new Vector3(2580.5f, floorY, 2085.0f);
            Transform root = New(CleanerRootName, null, basePos, scene).transform;

            GameObject ctrlGo = New("Контроллер Уборщиков", root, basePos, scene);
            Undo.AddComponent<NetworkObject>(ctrlGo);
            CCCleanerCrew crew = Undo.AddComponent<CCCleanerCrew>(ctrlGo);

            GameObject dump = GameObject.Find("DumpTruck_Workshop_Clean");
            crew.DumpTruck = dump != null ? dump.transform : null;
            crew.BagsBeforeDump = 3;
            crew.Log = true;

            // 14 безопасных ровных точек появления мусора вокруг всех рабочих зон стройки (вдали от дыр и колёс машин!)
            Vector3[] debrisPts =
            {
                new Vector3(2574.5f, floorY, 2085.0f),
                new Vector3(2568.5f, floorY, 2079.5f),
                new Vector3(2575.0f, floorY, 2061.5f),
                new Vector3(2584.5f, floorY, 2061.0f),
                new Vector3(2579.0f, floorY, 2054.0f),
                new Vector3(2572.5f, floorY, 2051.5f),
                new Vector3(2588.0f, floorY, 2046.5f),
                new Vector3(2586.5f, floorY, 2036.0f),
                new Vector3(2588.5f, floorY, 2024.0f),
                new Vector3(2575.0f, floorY, 2015.0f),
                new Vector3(2564.5f, floorY, 2031.5f),
                new Vector3(2558.5f, floorY, 2054.5f),
                new Vector3(2562.0f, floorY, 2063.5f),
                new Vector3(2589.5f, floorY, 2075.5f)
            };
            crew.DebrisAnchors.AddRange(debrisPts);

            Transform catsRoot = New("Коты-уборщики (3 кота)", root, basePos, scene).transform;
            crew.BagCollectorA = Cat(catsRoot, catModel, "Уборщик — сборщик с пакетом А", new Vector3(2579.5f, floorY, 2084.5f));
            crew.BagCollectorB = Cat(catsRoot, catModel, "Уборщик — сборщик с пакетом Б", new Vector3(2587.5f, floorY, 2084.5f));
            crew.SweeperCat = Cat(catsRoot, catModel, "Уборщик — подметала с метлой", new Vector3(2576.5f, floorY, 2058.5f));

            EditorUtility.SetDirty(crew);
            log.AppendLine($"  ✔ Бригада 9 (Уборщики): 3 кота (2 с пакетами + 1 с метлой) + 14 точек мусора + сброс в Самосвал!");
        }

        // ───────── Бригада 10: Два бригадира с чертежами (2 кота) ─────────

        private static void BuildForemanBrigade(UnityEngine.SceneManagement.Scene scene, GameObject catModel, float floorY, StringBuilder log)
        {
            Vector3 meetPos = new Vector3(2575.5f, floorY, 2058.0f);
            Transform root = New(ForemanRootName, null, meetPos, scene).transform;

            GameObject ctrlGo = New("Контроллер Бригадиров", root, meetPos, scene);
            Undo.AddComponent<NetworkObject>(ctrlGo);
            CCForemanCrew crew = Undo.AddComponent<CCForemanCrew>(ctrlGo);
            crew.MeetingSpot = meetPos;

            crew.Points.Add(new CCForemanCrew.InspectPoint { ZoneLabel = "Монтажники СЗ (балки)", StandPos = new Vector3(2564.5f, floorY, 2082.5f), LookAtPos = new Vector3(2556f, floorY + 2f, 2086f) });
            crew.Points.Add(new CCForemanCrew.InspectPoint { ZoneLabel = "Опалубка колонн СЗ", StandPos = new Vector3(2565.0f, floorY, 2088.0f), LookAtPos = new Vector3(2558f, floorY + 4f, 2088f) });
            crew.Points.Add(new CCForemanCrew.InspectPoint { ZoneLabel = "Площадка рюмки и бетоновоза", StandPos = new Vector3(2575.5f, floorY, 2075.5f), LookAtPos = new Vector3(2580f, floorY + 1.5f, 2074f) });
            crew.Points.Add(new CCForemanCrew.InspectPoint { ZoneLabel = "Самосвал и вывоз мусора", StandPos = new Vector3(2579.0f, floorY, 2086.5f), LookAtPos = new Vector3(2584f, floorY + 2f, 2088f) });
            crew.Points.Add(new CCForemanCrew.InspectPoint { ZoneLabel = "Растворный узел и мешалка", StandPos = new Vector3(2575.0f, floorY, 2036.0f), LookAtPos = new Vector3(2570f, floorY + 1.5f, 2033f) });
            crew.Points.Add(new CCForemanCrew.InspectPoint { ZoneLabel = "Электрогенератор и катушка", StandPos = new Vector3(2582.5f, floorY, 2048.5f), LookAtPos = new Vector3(2585.5f, floorY + 1.2f, 2046.5f) });
            crew.Points.Add(new CCForemanCrew.InspectPoint { ZoneLabel = "Трубная магистраль сантехников", StandPos = new Vector3(2577.5f, floorY, 2021.0f), LookAtPos = new Vector3(2577.5f, floorY + 0.8f, 2017.5f) });
            crew.Points.Add(new CCForemanCrew.InspectPoint { ZoneLabel = "Опалубка колонн ЮЗ", StandPos = new Vector3(2564.5f, floorY, 2025.0f), LookAtPos = new Vector3(2557f, floorY + 3f, 2022f) });
            crew.Points.Add(new CCForemanCrew.InspectPoint { ZoneLabel = "Прожекторная линия СЗ", StandPos = new Vector3(2571.0f, floorY, 2061.0f), LookAtPos = new Vector3(2568f, floorY + 2f, 2063f) });
            crew.Points.Add(new CCForemanCrew.InspectPoint { ZoneLabel = "Стоянка автокрана", StandPos = new Vector3(2572.5f, floorY, 2084.5f), LookAtPos = new Vector3(2568.5f, floorY + 2.5f, 2086f) });

            Transform catsRoot = New("Коты-бригадиры (2 кота)", root, meetPos, scene).transform;
            crew.ForemanA = Cat(catsRoot, catModel, "Бригадир — прораб СЗ (чертежи)", new Vector3(2574.0f, floorY, 2060.0f));
            crew.ForemanB = Cat(catsRoot, catModel, "Бригадир — прораб ЮЗ (чертежи)", new Vector3(2577.0f, floorY, 2056.0f));

            EditorUtility.SetDirty(crew);
            log.AppendLine("  ✔ Бригада 10 (Бригадиры): 2 прораба с синими чертежами + 10 точек сверки + планёрка!");
        }
    }
}
#endif
