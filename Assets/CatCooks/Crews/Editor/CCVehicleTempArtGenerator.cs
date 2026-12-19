#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CatCooks.Crews
{
    /// <summary>
    /// v179. ГЕНЕРАТОР ВРЕМЕННЫХ МУЛЬТЯШНО-АНИМЕШНЫХ ТЕКСТУР И МАТЕРИАЛОВ (CatCooks/Toon Props)
    /// для 4 активных строительных машин сцены (бетоновоз игрока + сменный бетоновоз, бетононасос, самосвал, автокран).
    /// Сохраняет реальные PNG-текстуры (512×512, hand-painted мазки, строительные полосы, протектор, панели/заклёпки)
    /// и настроенные Toon-материалы в Assets/CatCooks/Crews/TempVehicleArt/, чтобы можно было сразу работать с эффектами
    /// (фары, дым, пыль, вибрация), а позже безболезненно подменить модели художника.
    /// </summary>
    public static class CCVehicleTempArtGenerator
    {
        private const string OutDir = "Assets/CatCooks/Crews/TempVehicleArt";

        [MenuItem("CatCooks/Стройка/Бригады/0h. Временные аниме-текстуры для 4 машин техники", priority = -2)]
        public static void GenerateAndApplyAll()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogError("[Техника] выйди из Play Mode перед генерацией текстур");
                return;
            }

            EnsureFolder(OutDir);
            Shader toon = Shader.Find("CatCooks/Toon Props");
            if (toon == null) toon = Shader.Find("Universal Render Pipeline/Lit");

            // 1. Генерируем hand-painted мультяшно-анимешные текстуры (512×512 PNG)
            Texture2D texCraneYellow   = SavePng("T_Paint_CraneYellow.png",   BuildPaintedMetal(512, new Color(0.98f, 0.74f, 0.14f), new Color(0.90f, 0.56f, 0.08f), new Color(1.00f, 0.89f, 0.45f), true, 101));
            Texture2D texCraneBoom     = SavePng("T_Paint_CraneBoom.png",     BuildBoomPattern(512,  new Color(0.99f, 0.78f, 0.16f), new Color(0.16f, 0.15f, 0.18f), new Color(0.98f, 0.96f, 0.88f), 202));
            Texture2D texPumpTeal      = SavePng("T_Paint_PumpTeal.png",      BuildPaintedMetal(512, new Color(0.16f, 0.62f, 0.74f), new Color(0.10f, 0.44f, 0.56f), new Color(0.48f, 0.85f, 0.92f), true, 303));
            Texture2D texPumpBoom      = SavePng("T_Paint_PumpBoom.png",      BuildBoomPattern(512,  new Color(0.92f, 0.30f, 0.22f), new Color(0.98f, 0.94f, 0.84f), new Color(0.18f, 0.18f, 0.22f), 404));
            Texture2D texMixerOrange   = SavePng("T_Paint_MixerOrange.png",   BuildPaintedMetal(512, new Color(0.96f, 0.46f, 0.14f), new Color(0.82f, 0.30f, 0.08f), new Color(1.00f, 0.74f, 0.42f), true, 505));
            Texture2D texDrumOrange    = SavePng("T_Drum_SpiralOrange.png",   BuildDrumSpiral(512,   new Color(0.97f, 0.93f, 0.83f), new Color(0.96f, 0.44f, 0.12f), new Color(0.24f, 0.22f, 0.26f), 606));
            Texture2D texMixerBlue     = SavePng("T_Paint_MixerBlue.png",     BuildPaintedMetal(512, new Color(0.22f, 0.48f, 0.82f), new Color(0.14f, 0.32f, 0.62f), new Color(0.56f, 0.78f, 0.98f), true, 707));
            Texture2D texDrumBlue      = SavePng("T_Drum_SpiralBlue.png",     BuildDrumSpiral(512,   new Color(0.96f, 0.94f, 0.86f), new Color(0.22f, 0.50f, 0.86f), new Color(0.96f, 0.76f, 0.14f), 808));
            Texture2D texDumpCoral     = SavePng("T_Paint_DumpCoral.png",     BuildPaintedMetal(512, new Color(0.88f, 0.28f, 0.22f), new Color(0.68f, 0.16f, 0.14f), new Color(0.98f, 0.56f, 0.42f), true, 909));
            Texture2D texDumpBed       = SavePng("T_Paint_DumpBed.png",       BuildPaintedMetal(512, new Color(0.95f, 0.68f, 0.16f), new Color(0.76f, 0.48f, 0.10f), new Color(0.85f, 0.82f, 0.76f), true, 1010));
            Texture2D texDarkChassis   = SavePng("T_Metal_ChassisDark.png",   BuildPaintedMetal(512, new Color(0.24f, 0.26f, 0.31f), new Color(0.16f, 0.17f, 0.22f), new Color(0.42f, 0.45f, 0.52f), false, 1111));
            Texture2D texSteelLight    = SavePng("T_Metal_SteelLight.png",    BuildPaintedMetal(512, new Color(0.76f, 0.79f, 0.84f), new Color(0.58f, 0.62f, 0.68f), new Color(0.94f, 0.96f, 0.99f), false, 1212));
            Texture2D texTire          = SavePng("T_Rubber_Tire.png",         BuildTireTread(512,    new Color(0.16f, 0.16f, 0.19f), new Color(0.24f, 0.25f, 0.29f), 1313));
            Texture2D texHazard        = SavePng("T_Safety_Hazard.png",       BuildHazardStripes(512, new Color(0.98f, 0.78f, 0.10f), new Color(0.15f, 0.14f, 0.17f)));
            Texture2D texLeather       = SavePng("T_Seat_Leather.png",        BuildPaintedMetal(256, new Color(0.54f, 0.31f, 0.17f), new Color(0.38f, 0.20f, 0.10f), new Color(0.70f, 0.46f, 0.28f), false, 1414));
            Texture2D texConcretePipe  = SavePng("T_Rubber_Hose.png",         BuildTireTread(256,    new Color(0.20f, 0.21f, 0.25f), new Color(0.32f, 0.34f, 0.39f), 1515));

            AssetDatabase.Refresh();

            // 2. Создаём/обновляем настроенные Toon-материалы (CatCooks/Toon Props в стиле M_ladder!)
            var mats = new Dictionary<string, Material>
            {
                ["CraneYellow"]  = MakeToonMat("M_Veh_CraneYellow.mat",   toon, texCraneYellow,  Color.white, spec: 0.78f, rim: 0.65f, outline: 1.45f, dust: 0.10f, wear: 0.22f),
                ["CraneBoom"]    = MakeToonMat("M_Veh_CraneBoom.mat",     toon, texCraneBoom,    Color.white, spec: 0.72f, rim: 0.60f, outline: 1.45f, dust: 0.08f, wear: 0.25f),
                ["PumpTeal"]     = MakeToonMat("M_Veh_PumpTeal.mat",      toon, texPumpTeal,     Color.white, spec: 0.80f, rim: 0.68f, outline: 1.45f, dust: 0.10f, wear: 0.20f),
                ["PumpBoom"]     = MakeToonMat("M_Veh_PumpBoom.mat",      toon, texPumpBoom,     Color.white, spec: 0.75f, rim: 0.65f, outline: 1.35f, dust: 0.06f, wear: 0.22f),
                ["MixerOrange"]  = MakeToonMat("M_Veh_MixerOrange.mat",   toon, texMixerOrange,  Color.white, spec: 0.80f, rim: 0.65f, outline: 1.45f, dust: 0.12f, wear: 0.22f),
                ["DrumOrange"]   = MakeToonMat("M_Veh_DrumOrange.mat",    toon, texDrumOrange,   Color.white, spec: 0.70f, rim: 0.58f, outline: 1.45f, dust: 0.14f, wear: 0.20f),
                ["MixerBlue"]    = MakeToonMat("M_Veh_MixerBlue.mat",     toon, texMixerBlue,    Color.white, spec: 0.80f, rim: 0.68f, outline: 1.45f, dust: 0.12f, wear: 0.20f),
                ["DrumBlue"]     = MakeToonMat("M_Veh_DrumBlue.mat",      toon, texDrumBlue,     Color.white, spec: 0.70f, rim: 0.58f, outline: 1.45f, dust: 0.14f, wear: 0.20f),
                ["DumpCoral"]    = MakeToonMat("M_Veh_DumpCoral.mat",     toon, texDumpCoral,    Color.white, spec: 0.80f, rim: 0.65f, outline: 1.45f, dust: 0.12f, wear: 0.22f),
                ["DumpBed"]      = MakeToonMat("M_Veh_DumpBed.mat",       toon, texDumpBed,      Color.white, spec: 0.62f, rim: 0.52f, outline: 1.45f, dust: 0.18f, wear: 0.30f),
                ["ChassisDark"]  = MakeToonMat("M_Veh_ChassisDark.mat",   toon, texDarkChassis,  Color.white, spec: 0.50f, rim: 0.45f, outline: 1.35f, dust: 0.15f, wear: 0.26f),
                ["SteelLight"]   = MakeToonMat("M_Veh_SteelLight.mat",    toon, texSteelLight,   Color.white, spec: 0.92f, rim: 0.78f, outline: 1.25f, dust: 0.05f, wear: 0.15f),
                ["Tire"]         = MakeToonMat("M_Veh_Tire.mat",          toon, texTire,         Color.white, spec: 0.22f, rim: 0.35f, outline: 1.35f, dust: 0.16f, wear: 0.10f),
                ["Hazard"]       = MakeToonMat("M_Veh_HazardStripes.mat", toon, texHazard,       Color.white, spec: 0.55f, rim: 0.45f, outline: 1.30f, dust: 0.08f, wear: 0.18f),
                ["SeatLeather"]  = MakeToonMat("M_Veh_SeatLeather.mat",   toon, texLeather,      Color.white, spec: 0.35f, rim: 0.40f, outline: 1.15f, dust: 0.00f, wear: 0.00f),
                ["RubberHose"]   = MakeToonMat("M_Veh_RubberHose.mat",    toon, texConcretePipe, Color.white, spec: 0.30f, rim: 0.40f, outline: 1.20f, dust: 0.12f, wear: 0.08f),
                ["LeverRed"]     = MakeToonMat("M_Veh_LeverRed.mat",      toon, null, new Color(0.92f, 0.20f, 0.16f), spec: 0.85f, rim: 0.70f, outline: 1.10f, dust: 0f, wear: 0f),
                ["Headlight"]    = MakeToonMat("M_Veh_Headlight.mat",     toon, null, new Color(1.00f, 0.96f, 0.74f), spec: 1.00f, rim: 0.80f, outline: 1.00f, dust: 0f, wear: 0f, emission: new Color(1.65f, 1.48f, 0.88f)),
                ["TailLight"]    = MakeToonMat("M_Veh_TailLight.mat",     toon, null, new Color(0.98f, 0.20f, 0.16f), spec: 0.95f, rim: 0.70f, outline: 1.00f, dust: 0f, wear: 0f, emission: new Color(1.50f, 0.22f, 0.14f)),
                ["BeaconAmber"]  = MakeToonMat("M_Veh_BeaconAmber.mat",   toon, null, new Color(1.00f, 0.68f, 0.08f), spec: 1.00f, rim: 0.80f, outline: 1.00f, dust: 0f, wear: 0f, emission: new Color(1.70f, 0.95f, 0.10f), pulseSpeed: 4.5f)
            };

            AssetDatabase.SaveAssets();

            // 3. Аккуратно раскрашиваем все 5 активных машин в сцене (не трогая песок самосвала и трос крана!)
            int totalApplied = 0;
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Временные аниме-текстуры техники");

            totalApplied += PaintVehicle("ConcreteTruck_Workshop",          mats, "MixerOrange", "DrumOrange",  "MixerOrange");
            totalApplied += PaintVehicle("Бетоновоз монолитчиков (сменный)", mats, "MixerBlue",   "DrumBlue",    "MixerBlue");
            totalApplied += PaintVehicle("Бетононасос (Concrete pump)",      mats, "PumpTeal",    "PumpBoom",    "PumpTeal");
            totalApplied += PaintVehicle("DumpTruck_Workshop_Clean",         mats, "DumpCoral",   "DumpBed",     "DumpCoral");
            totalApplied += PaintVehicle("Автокран Workshop",                mats, "CraneYellow", "CraneBoom",   "CraneYellow");

            var scene = EditorSceneManager.GetActiveScene();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveOpenScenes();
            Undo.CollapseUndoOperations(group);

            Debug.Log($"[Техника v179] ✔ сгенерировано 16 аниме-текстур + 20 материалов в {OutDir} и применено на {totalApplied} деталях 5 машин!");
        }

        private static int PaintVehicle(string rootName, Dictionary<string, Material> mats, string cabMatKey, string featureMatKey, string accentMatKey)
        {
            GameObject go = GameObject.Find(rootName);
            if (go == null)
            {
                Debug.LogWarning($"[Техника] не найдена машина «{rootName}»");
                return 0;
            }
            int count = 0;
            bool isPump = rootName.Contains("насос") || rootName.Contains("pump");
            bool isDump = rootName.Contains("Dump");
            bool isCrane = rootName.Contains("кран") || rootName.Contains("Crane");

            foreach (MeshRenderer mr in go.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (mr == null) continue;
                string n = mr.name.ToLowerInvariant();
                // Не трогаем песок внутри кузова самосвала, бетон в бункере, визуал жидкости или плетёный трос!
                if (n.Contains("sand") || n.Contains("liquid") || n.Contains("concrete") && n.Contains("surface") || n.Contains("трос"))
                    continue;

                Material chosen = PickMaterialForPart(n, mats, cabMatKey, featureMatKey, accentMatKey, isPump, isDump, isCrane);
                if (chosen == null) continue;
                Undo.RecordObject(mr, "Материал детали техники");
                mr.sharedMaterial = chosen;
                EditorUtility.SetDirty(mr);
                count++;
            }
            return count;
        }

        private static Material PickMaterialForPart(string n, Dictionary<string, Material> m,
            string cabKey, string featKey, string accentKey, bool isPump, bool isDump, bool isCrane)
        {
            // 1. Светящиеся фары и задние фонари (готовы под эффекты света!)
            if (n.Contains("back light")) return m["TailLight"];
            if (n.StartsWith("light")) return m["Headlight"];

            // 2. Колёса и резина
            if (n.Contains("tire shield")) return m["ChassisDark"];
            if (n.Contains("tire axe")) return m["ChassisDark"];
            if (n.Contains("tire") || n.Contains("fortire")) return m["Tire"];

            // 3. Интерьер кабины: кресла, руль, рычаги, педали
            if (n.Contains("seat")) return m["SeatLeather"];
            if (n.Contains("steering")) return m["ChassisDark"];
            if (n.Contains("pedal")) return m["ChassisDark"];
            if (n.Contains("lever") || n.Contains("joystick")) return m["LeverRed"];
            if (n.Contains("pult")) return m["Hazard"];

            // 4. Выдвижные опоры (лапы), крюк крана — полосы безопасности!
            if (n.Contains("support moving") || n.Contains("crane block")) return m["Hazard"];
            if (n.Contains("support base")) return m["ChassisDark"];

            // 5. Хром / стальные штоки / зеркала / ручки / выхлопная труба
            if (n.Contains("mirror") || n.Contains("handle") || n.Contains("piston") || n.Contains("comb tube"))
                return m["SteelLight"];

            // 6. Спецдетали каждой машины
            if (isPump)
            {
                if (n == "cylinder.002" || n.Contains("bézier") || n.Contains("bezier")) return m["RubberHose"];
                if (n == "cube.003" || n == "cube.004" || n == "cube.005" || n == "cube.006") return m[featKey]; // красно-кремовая 4-коленная стрела!
                if (n == "cube.002") return m[cabKey]; // поворотная башня
                if (n == "cube.001") return m["ChassisDark"]; // приёмный бункер
                if (n == "cube") return m["ChassisDark"]; // станина
                if (n.StartsWith("cylinder")) return m["SteelLight"];
            }
            else if (isCrane)
            {
                if (n.Contains("crane boom")) return m[featKey]; // жёлто-чёрная телескопическая стрела!
                if (n.Contains("cran cabin") || n.Contains("cran door")) return m[cabKey];
                if (n.Contains("crane base")) return m["ChassisDark"];
            }
            else if (isDump)
            {
                if (n == "cube" || n == "cube.001") return m[featKey]; // мощный жёлтый потёртый кузов самосвала!
                if (n.StartsWith("cylinder")) return m["SteelLight"];
            }
            else
            {
                // Бетоновоз (игрока и сменный)
                if (n.Contains("concrete container")) return m[featKey]; // спиральная раскраска вращающейся груши!
                if (n.Contains("concrete slider")) return m["SteelLight"]; // металлический лоток
                if (n.StartsWith("cylinder")) return m["SteelLight"];
            }

            // 7. Кабина, двери, бак
            if (n.Contains("cabin") || n.Contains("door")) return m[cabKey];
            if (n.Contains("oil tank") && !n.Contains("cage")) return m["SteelLight"];
            if (n == "tank" || n == "balons") return m[accentKey];

            // 8. Рама, мосты, клетки, защита
            if (n.Contains("base") || n.Contains("axes") || n.Contains("cage")) return m["ChassisDark"];

            return m[cabKey];
        }

        // ───────── Создание настроенного Toon-материала (CatCooks/Toon Props) ─────────

        private static Material MakeToonMat(string fileName, Shader sh, Texture2D tex, Color tint,
            float spec, float rim, float outline, float dust, float wear, Color? emission = null, float pulseSpeed = 0f)
        {
            string path = OutDir + "/" + fileName;
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(sh);
                AssetDatabase.CreateAsset(mat, path);
            }
            else
            {
                mat.shader = sh;
            }

            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", tint);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", tint);

            // Точно в стиле эталонного M_ladder (тёплые аниме-тени + цветной терминатор + мягкий блик + чернильный контур)
            SetF(mat, "_ShadowThreshold", 0.44f);
            SetF(mat, "_ShadowSoftness", 0.065f);
            SetC(mat, "_ShadowTint", new Color(0.60f, 0.59f, 0.76f, 1f));
            SetF(mat, "_ShadowSaturation", 0.34f);
            SetF(mat, "_TerminatorStrength", 0.24f);
            SetC(mat, "_TerminatorColor", new Color(1.00f, 0.64f, 0.38f, 1f));
            SetF(mat, "_TerminatorWidth", 0.14f);

            SetF(mat, "_SpecularOn", spec > 0.01f ? 1f : 0f);
            SetF(mat, "_SpecSize", 0.56f);
            SetF(mat, "_SpecSoftness", 0.08f);
            SetF(mat, "_SpecIntensity", spec);
            SetC(mat, "_SpecColor2", new Color(1.00f, 0.98f, 0.90f, 1f));

            SetF(mat, "_RimOn", rim > 0.01f ? 1f : 0f);
            SetF(mat, "_RimIntensity", rim);
            SetF(mat, "_RimPower", 3.0f);
            SetF(mat, "_RimThreshold", 0.36f);
            SetF(mat, "_RimSoftness", 0.12f);
            SetC(mat, "_RimColor", new Color(1.00f, 0.96f, 0.86f, 1f));
            SetF(mat, "_RimLightMask", 0.65f);

            // Лёгкая строительная пыль сверху и аккуратные потёртости кромок (выглядит живо и не перегружено!)
            SetF(mat, "_DustStrength", dust);
            SetC(mat, "_DustColor", new Color(0.86f, 0.78f, 0.66f, 1f));
            SetF(mat, "_DustSharpness", 3.2f);
            SetF(mat, "_WearOn", wear > 0.01f ? 1f : 0f);
            SetF(mat, "_WearAmount", wear);
            SetF(mat, "_WearPower", 3.5f);
            SetC(mat, "_WearColor", new Color(0.95f, 0.93f, 0.88f, 1f));

            // Контур с затуханием вдали
            SetF(mat, "_OutlineWidth", outline);
            SetF(mat, "_OutlineMode", 0f);
            SetC(mat, "_OutlineColor", new Color(0.13f, 0.09f, 0.11f, 1f));
            SetF(mat, "_OutlineTextureBlend", 0.15f);
            SetF(mat, "_OutlineFadeStart", 30f);
            SetF(mat, "_OutlineFadeEnd", 80f);

            if (emission.HasValue)
            {
                SetC(mat, "_EmissionColor", emission.Value);
                SetF(mat, "_EmissionPulseSpeed", pulseSpeed);
                SetF(mat, "_EmissionPulseMin", 0.35f);
            }
            else
            {
                SetC(mat, "_EmissionColor", Color.black);
                SetF(mat, "_EmissionPulseSpeed", 0f);
            }

            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void SetF(Material m, string p, float v) { if (m.HasProperty(p)) m.SetFloat(p, v); }
        private static void SetC(Material m, string p, Color c) { if (m.HasProperty(p)) m.SetColor(p, c); }

        // ───────── Процедурная генерация hand-painted аниме-текстур (PNG) ─────────

        private static Texture2D BuildPaintedMetal(int size, Color baseCol, Color shadeCol, Color hiCol, bool panelLines, int seed)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            var px = new Color32[size * size];
            float ox = (seed * 37) % 1000, oy = (seed * 73) % 1000;

            for (int y = 0; y < size; y++)
            {
                float v = y / (float)size;
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size;
                    // Мягкие живописные мазки кисти (анизотропный Перлин + крупная волна как в Ghibli)
                    float stroke = Mathf.PerlinNoise(u * 4.5f + ox, v * 14f + oy) * 0.65f +
                                   Mathf.PerlinNoise(u * 12f + ox * 0.5f, v * 5f + oy * 0.5f) * 0.35f;
                    float fine = Mathf.PerlinNoise(u * 26f + oy, v * 26f + ox);

                    // Тёплый градиент сверху-вниз + мазки
                    Color c = Color.Lerp(shadeCol, baseCol, Mathf.Clamp01(0.32f + v * 0.45f + (stroke - 0.5f) * 0.35f));
                    if (stroke > 0.68f) c = Color.Lerp(c, hiCol, (stroke - 0.68f) * 0.65f);
                    c = Color.Lerp(c, c * (0.94f + fine * 0.12f), 0.45f);

                    // Аккуратные рисованные швы панелей и заклёпки
                    if (panelLines)
                    {
                        float gx = Mathf.Min(u % 0.5f, 0.5f - (u % 0.5f));
                        float gy = Mathf.Min(v % 0.5f, 0.5f - (v % 0.5f));
                        if (gx < 0.0055f || gy < 0.0055f)
                            c = Color.Lerp(c, shadeCol * 0.55f, 0.55f);
                        else if (gx < 0.011f || gy < 0.011f)
                            c = Color.Lerp(c, hiCol, 0.28f);

                        // Мелкие аккуратные заклёпки вдоль стыков
                        float rx = (u * 8f) % 1f - 0.5f;
                        float ry = (v * 8f) % 1f - 0.5f;
                        if ((gx < 0.032f || gy < 0.032f) && (rx * rx + ry * ry) < 0.014f)
                            c = Color.Lerp(c, hiCol, 0.42f);
                    }

                    px[y * size + x] = c;
                }
            }
            tex.SetPixels32(px);
            tex.Apply(true);
            return tex;
        }

        private static Texture2D BuildBoomPattern(int size, Color mainCol, Color stripeCol, Color accentCol, int seed)
        {
            var tex = BuildPaintedMetal(size, mainCol, mainCol * 0.78f, Color.Lerp(mainCol, Color.white, 0.35f), true, seed);
            var px = tex.GetPixels32();
            for (int y = 0; y < size; y++)
            {
                float v = y / (float)size;
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size;
                    // Выразительные спортивно-строительные полосы вдоль и по краям секции стрелы
                    float band = (u + v * 0.5f) % 0.5f;
                    if (band > 0.36f && band < 0.44f)
                    {
                        Color cur = px[y * size + x];
                        px[y * size + x] = Color.Lerp(cur, stripeCol, 0.85f);
                    }
                    else if (band >= 0.44f && band < 0.465f)
                    {
                        Color cur = px[y * size + x];
                        px[y * size + x] = Color.Lerp(cur, accentCol, 0.78f);
                    }
                }
            }
            tex.SetPixels32(px);
            tex.Apply(true);
            return tex;
        }

        private static Texture2D BuildDrumSpiral(int size, Color creamCol, Color stripeCol, Color trimCol, int seed)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            var px = new Color32[size * size];
            float ox = seed * 11f;
            for (int y = 0; y < size; y++)
            {
                float v = y / (float)size;
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size;
                    float brush = Mathf.PerlinNoise(u * 10f + ox, v * 10f + ox);
                    float phase = Mathf.Repeat(u * 2.0f + v * 2.0f, 1.0f);
                    Color c;
                    if (phase < 0.38f) c = stripeCol;
                    else if (phase < 0.42f || phase > 0.96f) c = trimCol;
                    else c = creamCol;
                    c = Color.Lerp(c * 0.90f, Color.Lerp(c, Color.white, 0.14f), brush);
                    px[y * size + x] = c;
                }
            }
            tex.SetPixels32(px);
            tex.Apply(true);
            return tex;
        }

        private static Texture2D BuildTireTread(int size, Color darkRubber, Color ribRubber, int seed)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                float v = y / (float)size;
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size;
                    float n = Mathf.PerlinNoise(u * 22f + seed, v * 22f + seed);
                    float chev = Mathf.Repeat(v * 14f + Mathf.Abs(u - 0.5f) * 6f, 1f);
                    Color c = chev < 0.52f ? ribRubber : darkRubber;
                    c = Color.Lerp(c * 0.88f, c * 1.12f, n);
                    px[y * size + x] = c;
                }
            }
            tex.SetPixels32(px);
            tex.Apply(true);
            return tex;
        }

        private static Texture2D BuildHazardStripes(int size, Color yellowCol, Color blackCol)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                float v = y / (float)size;
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size;
                    float n = Mathf.PerlinNoise(u * 14f, v * 14f);
                    float s = Mathf.Repeat((u + v) * 6f, 1f);
                    Color c = s < 0.5f ? yellowCol : blackCol;
                    c = Color.Lerp(c * 0.90f, Color.Lerp(c, Color.white, 0.12f), n);
                    px[y * size + x] = c;
                }
            }
            tex.SetPixels32(px);
            tex.Apply(true);
            return tex;
        }

        private static Texture2D SavePng(string fileName, Texture2D src)
        {
            string assetPath = OutDir + "/" + fileName;
            string fullPath = Path.GetFullPath(assetPath);
            File.WriteAllBytes(fullPath, src.EncodeToPNG());
            Object.DestroyImmediate(src);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            TextureImporter ti = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (ti != null)
            {
                ti.wrapMode = TextureWrapMode.Repeat;
                ti.filterMode = FilterMode.Bilinear;
                ti.sRGBTexture = true;
                ti.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string[] parts = path.Split('/');
            string cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = cur + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(cur, parts[i]);
                cur = next;
            }
        }
    }
}
#endif
