#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using CatCooks.Food.Supply;
using FishNet.Object;
using UnityEditor;
using UnityEngine;
using DS = CatCooks.Food.CatCooksDessertSetup;
using SH = CatCooks.Food.CookRecipeBook.Shashlik;

namespace CatCooks.Food
{
    /// <summary>
    /// v151: СВИНАЯ ШЕЯ — ДЛИННЫЙ КУСОК. Ровный продолговатый кусок мяса (с полоской жира сверху). Пилой режется поперёк,
    /// как лук на кольца: каждый пропил — один ровный кусок под шампур (кубик ~15 см), кусок становится короче.
    /// В куске 8 кусков = 8 порций (CookRecipeBook.Shashlik.NeckLogPieces). Мыть/чистить не надо.
    ///
    /// Строит: меш и префаб куска («Свиная шея», Food Piece + Food Whole Slicer), префаб кубика (Shashlik_Kubik),
    /// правило «сырая шея → резать → кусочки», запись в каталоге доставки (1 кусок = 8 порций).
    /// Зовётся из «Шашлык → 2» (доставка); отдельно — «Шашлык → 3», если надо пересобрать только кусок.
    ///
    /// v154: мясо ×3 — меш на дочернем «Model» со Scale 3 (крути в префабе, меню масштаб не сбрасывает);
    /// свой ящик доставки «МЯСО» под длину куска (SupplyOwnCrate) — шея едет в ящиках, а не россыпью на площадке.
    /// </summary>
    public static class CatCooksShashlikMeat
    {
        private const string SupplyRoot = "Assets/CatCooks/Supply";
        private const string ModelDir = SupplyRoot + "/Models", MatDir = SupplyRoot + "/Materials", ProductDir = SupplyRoot + "/Products";
        private const string ChunkPath = ProductDir + "/Shashlik_Kubik.prefab";
        // v152: меш куска шеи 3.6 м × ⌀0.78 м, кусок под шампур 36 см (пропил ~45 см)
        private const float LogHalfLen = 1.80f, LogRy = 0.39f, LogRz = 0.345f, Chunk = 0.36f;
        /// <summary>
        /// v154: МАСШТАБ МЯСА. Меш лежит на дочернем объекте «Model», у него Scale = это число (×3 к v153).
        /// Свой масштаб можно поставить прямо в префабе (Svinaya_Sheya → Model → Scale, Shashlik_Kubik → Model → Scale):
        /// меню «Шашлык → 3» его НЕ сбрасывает — берёт из префаба и подгоняет ящик и каталог под новый размер.
        /// </summary>
        public const float DefaultScale = 1f;
        /// <summary>v156: масштаб мяса ЗАПЕЧЁН В МЕШ (Model → Scale всегда 1). Выбранный в меню «Масштаб мяса» хранится здесь.</summary>
        private const string ScalePref = "CatCooks.Shashlik.MeatScale";
        public static float MeatScale => Mathf.Clamp(EditorPrefs.GetFloat(ScalePref, DefaultScale), 0.25f, 6f);
        /// <summary>v156: небольшой ящик «МЯСО»: 3 куска в ряд × 2 слоя = 6 (на 12 котов — 1 ящик, на 40 — 3).</summary>
        public const int LogsPerRow = 3, LogLayers = 2;
        public const int LogsPerCrate = LogsPerRow * LogLayers;
        private const string CrateTag = "Myaso_Sheya";
        private const string ModelName = "Model";

        [MenuItem("CatCooks/Блюда/Гриль/Шашлык/3. Свиная шея: длинный кусок (пересобрать)", priority = 342)]
        public static void Menu()
        {
            var log = new StringBuilder("ШАШЛЫК → 3. Свиная шея — длинный кусок\n");
            ProductDef neck = DS.Find(SH.Neck);
            SupplyCatalog cat = AssetDatabase.LoadAssetAtPath<SupplyCatalog>(SupplyRoot + "/Resources/SupplyCatalog.asset");
            if (neck == null) log.AppendLine("✖ нет «Свиная шея» — сначала Шашлык → 1");
            else
            {
                Ensure(neck, cat, log);
                RefreshNetworkPrefabs(log);
                log.AppendLine("\nШампуры и стойка — под размер куска: нажми ещё Шашлык → 5.");
            }
            DS.Done("Шашлык — свиная шея", log);
        }

        // v154: масштаб мяса одной кнопкой — ставит Scale у «Model» шеи и куска, пересобирает ящик «МЯСО» и каталог
        private static float _forceScale;
        [MenuItem("CatCooks/Блюда/Гриль/Шашлык/Масштаб мяса/×1 (обычный)", priority = 350)] public static void Scale1() => Rescale(1f);
        [MenuItem("CatCooks/Блюда/Гриль/Шашлык/Масштаб мяса/×2", priority = 351)] public static void Scale2() => Rescale(2f);
        [MenuItem("CatCooks/Блюда/Гриль/Шашлык/Масштаб мяса/×3", priority = 352)] public static void Scale3() => Rescale(3f);
        private static void Rescale(float k)
        {
            _forceScale = k;
            try { Menu(); }
            finally { _forceScale = 0f; }
        }

        /// <summary>Кусок шеи + кубик + каталог. Возвращает порций в куске (0 — не вышло).</summary>
        public static int Ensure(ProductDef neck, SupplyCatalog cat, StringBuilder log)
        {
            Dir(ModelDir); Dir(MatDir); Dir(ProductDir);
            // резать сырую (и мытую) шею → кусочки
            DS.Rule(neck, FoodState.Raw, FoodProcess.Cut, FoodState.Pieces, 0.5f, log);
            DS.Rule(neck, FoodState.Washed, FoodProcess.Cut, FoodState.Pieces, 0.5f, log);
            EditorUtility.SetDirty(neck);

            GameObject chunk = ChunkPrefab(neck, log);
            if (chunk == null) return 0;

            // v156: масштаб запекается в меш — никаких Scale на объектах (в игре кусок был меньше, чем считал ящик)
            Vector3 scale = Vector3.one * Kept(log, "кусок шеи");
            Mesh m = SaveMesh(Bake(LogMesh(), scale), "Shashlik_NeckLog", log);
            // v158: кусок короче на 1, 2 … ломтя — свой меш с ровным срезом (пила меняет меш, а не сжимает кусок)
            var lengths = new Mesh[SH.NeckLogPieces];
            for (int k = 1; k < SH.NeckLogPieces; k++)
                lengths[k - 1] = SaveMesh(Bake(LogMesh(k / (float)SH.NeckLogPieces), scale), "Shashlik_NeckLog_" + k, log);
            lengths[SH.NeckLogPieces - 1] = m;
            Material meat = Mat("M_Shashlik_Meat", new Color(0.84f, 0.42f, 0.40f), log);
            Material fat = Mat("M_Shashlik_Fat", new Color(0.97f, 0.90f, 0.84f), log);
            string folder = cat != null && !string.IsNullOrEmpty(cat.BaseFolder) && AssetDatabase.IsValidFolder(cat.BaseFolder.TrimEnd('/')) ? cat.BaseFolder.TrimEnd('/') : ProductDir;
            string path = folder + "/Svinaya_Sheya.prefab";

            Vector3 logSize = m.bounds.size;
            NetworkObject crate = MeatCrate(logSize, log);

            var go = new GameObject("Svinaya_Sheya");
            GameObject saved;
            try
            {
                int foodLayer = LayerMask.NameToLayer("Food");
                if (foodLayer >= 0) go.layer = foodLayer;
                var model = new GameObject(ModelName);
                model.transform.SetParent(go.transform, false);
                model.transform.localScale = Vector3.one;
                if (foodLayer >= 0) model.layer = foodLayer;
                model.AddComponent<MeshFilter>().sharedMesh = m;
                model.AddComponent<MeshRenderer>().sharedMaterials = new[] { meat, fat };
                // коллайдер на Model: пила укорачивает Model — коллайдер укорачивается вместе с мясом
                BoxCollider col = model.AddComponent<BoxCollider>();
                col.center = m.bounds.center; col.size = m.bounds.size;
                Rigidbody rb = go.AddComponent<Rigidbody>();
                rb.mass = 9f * Mathf.Max(1f, scale.x * scale.x); rb.interpolation = RigidbodyInterpolation.Interpolate;
                rb.linearDamping = 1f; rb.angularDamping = 3f;
                DS.AddByName(go, "NetworkObject", log);
                DS.AddByName(go, "NetworkTransform", log);
                FoodPiece fp = go.AddComponent<FoodPiece>();
                var so = new SerializedObject(fp);
                DS.SetObj(so, "_product", neck);
                DS.SetInt(so, "_count", SH.NeckLogPieces);
                DS.SetInt(so, "_startState", (int)FoodState.Raw);
                so.ApplyModifiedPropertiesWithoutUndo();

                FoodWholeSlicer ws = go.AddComponent<FoodWholeSlicer>();
                var wso = new SerializedObject(ws);
                SerializedProperty arr = wso.FindProperty("_slicePrefabs");
                if (arr != null) { arr.arraySize = 1; arr.GetArrayElementAtIndex(0).objectReferenceValue = chunk; }
                DS.SetObj(wso, "_sliceProduct", null);
                DS.SetObj(wso, "_model", model.transform);
                SerializedProperty lens = wso.FindProperty("_lengthMeshes");
                if (lens != null)
                {
                    lens.arraySize = lengths.Length;
                    for (int k = 0; k < lengths.Length; k++) lens.GetArrayElementAtIndex(k).objectReferenceValue = lengths[k];
                }
                else log.AppendLine("⚠ у Food Whole Slicer нет поля Length Meshes — поставь FoodWholeSlicer.cs из этого архива (иначе кусок сжимается)");
                DS.SetF(wso, "_sliceImpulse", 0.6f);
                DS.SetInt(wso, "_sliceCount", SH.NeckLogPieces);
                SetBool(wso, "_scaleLikeOnion", false);
                SetVec(wso, "_axis", Vector3.right);
                DS.SetInt(wso, "_process", (int)FoodProcess.Cut);
                SetBool(wso, "_onlyPeeled", false);
                DS.SetF(wso, "_secondsPerSlice", 0.5f);
                wso.ApplyModifiedPropertiesWithoutUndo();

                // v154: свой ящик доставки — «МЯСО», под длину куска
                if (crate != null)
                {
                    SupplyOwnCrate own = go.AddComponent<SupplyOwnCrate>();
                    own.Crate = crate;
                    own.Category = SupplyCategory.Meat;
                }

                // v152: старый префаб (кусок туши, Meat Cut) — удалить целиком: перезапись поверх давала FishNet «AssetPathHash is not set»
                GameObject old = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (old != null && old.GetComponent<MeatCut>() != null)
                {
                    AssetDatabase.DeleteAsset(path);
                    log.AppendLine($"  старый префаб шеи (кусок туши) удалён: {path}");
                }
                saved = PrefabUtility.SaveAsPrefabAsset(go, path, out bool ok);
                if (!ok || saved == null) { log.AppendLine($"✖ кусок шеи не сохранился: {path}"); return 0; }
                SetHash(saved, log);

            }
            finally { Object.DestroyImmediate(go); }
            log.AppendLine($"✔ {path} — длинный кусок шеи {logSize.x:0.0} м × {logSize.y:0.00} × {logSize.z:0.00} м (масштаб ×{scale.x:0.##} в меше), " +
                           $"пилой поперёк на {SH.NeckLogPieces} кусков по 1 порции");

            if (cat != null)
            {
                NetworkObject no = saved.GetComponent<NetworkObject>();
                cat.Entries.RemoveAll(e => e == null || e.Prefab == null || e.Product == neck);
                Vector3 measured = SupplyDelivery.MeasurePrefab(saved);
                cat.Entries.Add(new SupplyCatalog.Entry
                {
                    Product = neck, Prefab = no, Source = false, OnPallet = false,
                    Size = measured, PortionsPerItem = SH.NeckLogPieces,
                    OverrideCategory = true, Category = SupplyCategory.Meat,
                });
                EditorUtility.SetDirty(cat);
                SupplyCrate sc = crate != null ? crate.GetComponent<SupplyCrate>() : null;
                bool fits = sc != null && SupplyCrate.FitsEmpty(measured, sc.InnerSize);
                log.AppendLine($"✔ в каталоге доставки: «{neck.Title}» — кусок на {SH.NeckLogPieces} порций, " +
                               (fits ? $"едет в своём ящике «МЯСО» по {LogsPerCrate} шт. ({LogsPerRow} в ряд × {LogLayers} слоя)" : "⚠ в ящик не влез — поедет на площадке"));
            }
            else log.AppendLine("⚠ нет каталога доставки — CatCooks → Доставка → 1 и → 3");
            AssetDatabase.SaveAssets();
            return SH.NeckLogPieces;
        }

        // ───────────────────────── меши ─────────────────────────

        /// <summary>
        /// Кусок шеи: вытянутый вдоль X «батон» эллиптического сечения, слегка неровный; сверху полоска жира (сабмеш 1).
        /// v158: uEnd &lt; 1 — тот же кусок, но отпиленный: от −X до доли uEnd длины, на конце — ровный срез (мясо).
        /// Форма оставшейся части та же, что у целого (не сжимается).
        /// </summary>
        private static Mesh LogMesh(float uEnd = 1f)
        {
            const int seg = 28;
            int ring = Mathf.Max(3, Mathf.CeilToInt(24 * uEnd));
            var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>();
            var meatT = new List<int>(); var fatT = new List<int>();
            // бок
            for (int y = 0; y <= ring; y++)
            {
                float u = uEnd * y / ring;
                float x = Mathf.Lerp(-LogHalfLen, LogHalfLen, u);
                float taper = 1f - 0.18f * Mathf.Pow(Mathf.Abs(u * 2f - 1f), 6f);              // концы чуть уже
                float wob = 1f + 0.05f * Mathf.Sin(u * 17f) + 0.03f * Mathf.Sin(u * 41f + 1.3f);
                for (int k = 0; k <= seg; k++)
                {
                    float a = k / (float)seg * Mathf.PI * 2f;
                    float bump = 1f + 0.04f * Mathf.Sin(a * 3f + u * 9f);
                    v.Add(new Vector3(x, Mathf.Cos(a) * LogRy * taper * wob * bump, Mathf.Sin(a) * LogRz * taper * wob * bump));
                    n.Add(new Vector3(0f, Mathf.Cos(a) / LogRy, Mathf.Sin(a) / LogRz).normalized);
                    uv.Add(new Vector2(u, k / (float)seg));
                }
            }
            for (int y = 0; y < ring; y++)
                for (int k = 0; k < seg; k++)
                {
                    int a = y * (seg + 1) + k, b = a + seg + 1;
                    float ang = (k + 0.5f) / seg * 360f;
                    bool fatBand = ang < 32f || ang > 328f;                                    // полоска жира сверху (+Y)
                    (fatBand ? fatT : meatT).AddRange(new[] { a, b, a + 1, a + 1, b, b + 1 });
                }
            // торцы
            for (int side = -1; side <= 1; side += 2)
            {
                int ringStart = side < 0 ? 0 : ring * (seg + 1);
                int c0 = v.Count;
                Vector3 cn = new Vector3(side, 0f, 0f);
                v.Add(new Vector3(side < 0 ? -LogHalfLen : Mathf.Lerp(-LogHalfLen, LogHalfLen, uEnd), 0f, 0f)); n.Add(cn); uv.Add(new Vector2(0.5f, 0.5f));
                int r0 = v.Count;
                for (int k = 0; k <= seg; k++) { v.Add(v[ringStart + k]); n.Add(cn); uv.Add(new Vector2(0.5f + v[ringStart + k].y, 0.5f + v[ringStart + k].z)); }
                for (int k = 0; k < seg; k++) meatT.AddRange(new[] { c0, r0 + k, r0 + k + 1 });
            }
            var m = new Mesh { name = "Shashlik_NeckLog" };
            m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv);
            m.subMeshCount = 2;
            m.SetTriangles(meatT, 0); m.SetTriangles(fatT, 1);
            FixWinding(m);
            m.RecalculateBounds();
            return m;
        }

        /// <summary>
        /// v158: КУСОК = ЛОМОТЬ, ОТПИЛЕННЫЙ ОТ ШЕИ, СОРАЗМЕРНО: то же сечение, что у длинного куска (с той же полоской жира сверху),
        /// толщина — длина шеи / NeckLogPieces (сколько пила отпиливает за раз). Торцы — срезы, чуть не параллельные (резали на глаз).
        /// Сабмеш 0 — мясо (бок и срезы), 1 — жир. Ось X — толщина (через неё протыкает шампур).
        /// </summary>
        private static Mesh ChunkMesh()
        {
            const int seg = 28, ring = 3;
            float half = LogHalfLen / SH.NeckLogPieces * 0.95f;                         // толщина ломтя ≈ 0.43 м
            var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>();
            var meatT = new List<int>(); var fatT = new List<int>();
            // срез чуть косой: торец наклонён на несколько градусов
            float CutX(float side, float y, float z) => side * half + side * 0.08f * half * (y / LogRy) + 0.05f * half * (z / LogRz);
            // бок — кусочек того же «батона», что и шея (из середины: без сужения концов)
            for (int y = 0; y <= ring; y++)
            {
                float u = y / (float)ring;
                float side = Mathf.Lerp(-1f, 1f, u);
                float uLog = 0.43f + 0.14f * u;                                             // где по длине шеи был этот ломоть
                float wob = 1f + 0.05f * Mathf.Sin(uLog * 17f) + 0.03f * Mathf.Sin(uLog * 41f + 1.3f);
                for (int k = 0; k <= seg; k++)
                {
                    float a = k / (float)seg * Mathf.PI * 2f;
                    float bump = 1f + 0.04f * Mathf.Sin(a * 3f + uLog * 9f);
                    float py = Mathf.Cos(a) * LogRy * wob * bump, pz = Mathf.Sin(a) * LogRz * wob * bump;
                    float px = y == 0 || y == ring ? CutX(side, py, pz) : side * half;
                    v.Add(new Vector3(px, py, pz));
                    n.Add(new Vector3(0f, Mathf.Cos(a) / LogRy, Mathf.Sin(a) / LogRz).normalized);
                    uv.Add(new Vector2(u, k / (float)seg));
                }
            }
            for (int y = 0; y < ring; y++)
                for (int k = 0; k < seg; k++)
                {
                    int a = y * (seg + 1) + k, b = a + seg + 1;
                    float ang = (k + 0.5f) / seg * 360f;
                    bool fatBand = ang < 32f || ang > 328f;                                    // полоска жира сверху (+Y), как у шеи
                    (fatBand ? fatT : meatT).AddRange(new[] { a, b, a + 1, a + 1, b, b + 1 });
                }
            // срезы (торцы) — мясо
            for (int sIdx = 0; sIdx < 2; sIdx++)
            {
                int ringStart = sIdx == 0 ? 0 : ring * (seg + 1);
                float sd = sIdx == 0 ? -1f : 1f;
                Vector3 cn = new Vector3(sd, 0f, 0f);
                int c0 = v.Count;
                v.Add(new Vector3(CutX(sd, 0f, 0f), 0f, 0f)); n.Add(cn); uv.Add(new Vector2(0.5f, 0.5f));
                int r0 = v.Count;
                for (int k = 0; k <= seg; k++) { Vector3 q = v[ringStart + k]; v.Add(q); n.Add(cn); uv.Add(new Vector2(0.5f + q.y, 0.5f + q.z)); }
                for (int k = 0; k < seg; k++) meatT.AddRange(new[] { c0, r0 + k, r0 + k + 1 });
            }
            var m = new Mesh { name = "Shashlik_Kubik" };
            m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv);
            m.subMeshCount = 2;
            m.SetTriangles(meatT, 0); m.SetTriangles(fatT, 1);
            FixWinding(m);
            m.RecalculateBounds();
            return m;
        }

        /// <summary>Треугольники наружу (по нормали).</summary>
        private static void FixWinding(Mesh m)
        {
            Vector3[] v = m.vertices, n = m.normals;
            for (int s = 0; s < m.subMeshCount; s++)
            {
                int[] t = m.GetTriangles(s);
                for (int i = 0; i < t.Length; i += 3)
                {
                    Vector3 c = Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]);
                    Vector3 nn = n[t[i]] + n[t[i + 1]] + n[t[i + 2]];
                    if (Vector3.Dot(c, nn) < 0f) { int x = t[i + 1]; t[i + 1] = t[i + 2]; t[i + 2] = x; }
                }
                m.SetTriangles(t, s);
            }
        }

        private static GameObject ChunkPrefab(ProductDef neck, StringBuilder log)
        {
            Vector3 scale = Vector3.one * Kept(log, "кусок под шампур");
            Mesh m = SaveMesh(Bake(ChunkMesh(), scale), "Shashlik_Kubik", log);
            Material meat = Mat("M_Shashlik_Meat", new Color(0.84f, 0.42f, 0.40f), log);
            Material fat = Mat("M_Shashlik_Fat", new Color(0.97f, 0.90f, 0.84f), log);
            var go = new GameObject("Shashlik_Kubik");
            try
            {
                int foodLayer = LayerMask.NameToLayer("Food");
                if (foodLayer >= 0) go.layer = foodLayer;
                // меш и коллайдер — на «Model» (Scale 1: размер уже в меше)
                var model = new GameObject(ModelName);
                model.transform.SetParent(go.transform, false);
                model.transform.localScale = Vector3.one;
                if (foodLayer >= 0) model.layer = foodLayer;
                model.AddComponent<MeshFilter>().sharedMesh = m;
                model.AddComponent<MeshRenderer>().sharedMaterials = new[] { meat, fat };
                BoxCollider col = model.AddComponent<BoxCollider>();
                col.center = m.bounds.center; col.size = m.bounds.size;
                Rigidbody rb = go.AddComponent<Rigidbody>();
                rb.mass = 0.8f * Mathf.Max(1f, scale.x * scale.x); rb.interpolation = RigidbodyInterpolation.Interpolate;
                rb.linearDamping = 0.8f; rb.angularDamping = 2f;
                rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                DS.AddByName(go, "NetworkObject", log);
                DS.AddByName(go, "NetworkTransform", log);
                FoodPiece fp = go.AddComponent<FoodPiece>();
                var so = new SerializedObject(fp);
                DS.SetObj(so, "_product", neck);
                DS.SetInt(so, "_count", 1);
                DS.SetInt(so, "_startState", (int)FoodState.Pieces);
                so.ApplyModifiedPropertiesWithoutUndo();
                GameObject saved = PrefabUtility.SaveAsPrefabAsset(go, ChunkPath, out bool ok);
                if (!ok || saved == null) { log.AppendLine($"✖ кубик не сохранился: {ChunkPath}"); return null; }
                SetHash(saved, log);

                log.AppendLine($"✔ кусок под шампур {ChunkPath} — ломоть шеи {LogHalfLen * 2f / SH.NeckLogPieces * 0.95f * scale.x * 100f:0} см толщиной, сечение как у шеи (масштаб ×{scale.x:0.##} в меше), 1 порция «Кусочки»");
                return saved;
            }
            finally { Object.DestroyImmediate(go); }
        }

        // ───────────────────────── помощники ─────────────────────────

        /// <summary>
        /// v156: масштаб мяса — из меню «Масштаб мяса» (запоминается), иначе ×1. Scale у объектов больше НЕ читается:
        /// в игре кусок выходил меньше, чем Scale в префабе, и ящик строился в 3 раза больше мяса.
        /// </summary>
        private static float Kept(StringBuilder log, string what)
        {
            if (_forceScale > 0f) EditorPrefs.SetFloat(ScalePref, _forceScale);
            float k = MeatScale;
            log.AppendLine($"  {what}: масштаб ×{k:0.##} (запечён в меш; поменять — Шашлык → Масштаб мяса)");
            return k;
        }

        /// <summary>Умножить вершины меша на масштаб (размер прямо в меше, без Scale у объекта).</summary>
        private static Mesh Bake(Mesh m, Vector3 k)
        {
            if ((k - Vector3.one).sqrMagnitude < 1e-6f) return m;
            Vector3[] v = m.vertices;
            for (int i = 0; i < v.Length; i++) v[i] = Vector3.Scale(v[i], k);
            m.vertices = v;
            m.RecalculateBounds();
            return m;
        }

        /// <summary>
        /// v154: ЯЩИК «МЯСО» ПОД ШЕЮ — тот же деревянный ящик доставки (строит CatCooksSupplySetup), но длиной под кусок
        /// и шириной на LogsPerCrate кусков в ряд. Только для шеи (SupplyOwnCrate), общие ящики S/M/L не трогает.
        /// </summary>
        private static NetworkObject MeatCrate(Vector3 logSize, StringBuilder log)
        {
            const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
            System.Type t = typeof(CatCooks.Food.SupplyEditor.CatCooksSupplySetup);
            System.Reflection.MethodInfo build = t.GetMethod("BuildCrate", F);
            System.Reflection.MethodInfo mat = t.GetMethod("Mat", F);
            System.Reflection.MethodInfo emb = t.GetMethod("EmblemMat", F);
            if (build == null || mat == null || emb == null)
            {
                log.AppendLine("⚠ ящик «МЯСО»: не нашёл сборщик ящиков (CatCooksSupplySetup.BuildCrate) — шея поедет как раньше");
                return null;
            }
            // v155: внутри — по куску: длина куска + запас; поперёк LogsPerRow кусков (Layout кладёт с зазором 2 см); LogLayers слоя.
            // Получается вытянутый ящик по форме мяса, а не широкий плоский поддон.
            const float gap = 0.02f;
            float innerX = logSize.x + gap + 0.10f;
            float innerY = LogLayers * logSize.y + 0.06f;
            float innerZ = LogsPerRow * (logSize.z + gap) + 0.04f;
            float W = innerX + 0.08f, H = innerY + 0.06f, D = innerZ + 0.08f;           // как у CatCooksSupplySetup: внутри = W−0.08, H−0.06, D−0.08
            float mass = Mathf.Clamp(W * D * 12f, 150f, 900f);
            try
            {
                Material wood = (Material)mat.Invoke(null, new object[] { "Mat_SupplyWood", new Color(0.66f, 0.47f, 0.29f), 0.25f, log, 0f });
                Material woodDark = (Material)mat.Invoke(null, new object[] { "Mat_SupplyWoodDark", new Color(0.42f, 0.28f, 0.17f), 0.2f, log, 0f });
                Material band = (Material)mat.Invoke(null, new object[] { "Mat_SupplyBand", Color.white, 0.3f, log, 0f });
                Material emblem = (Material)emb.Invoke(null, new object[] { log });
                // v156: старые меши ящика — удалить: сборщик ящиков обновлял их через CopySerialized, и ящик оставался прежним
                // огромным (а размер в компоненте — новым), поэтому другие ящики вставали внутрь него
                foreach (string part in new[] { "_Body", "_Lid" })
                {
                    string mp = "Assets/CatCooks/Supply/Models/SupplyCrate_" + CrateTag + part + ".asset";
                    if (AssetDatabase.LoadAssetAtPath<Mesh>(mp) != null) AssetDatabase.DeleteAsset(mp);
                }
                GameObject pf = (GameObject)build.Invoke(null, new object[] { CrateTag, W, H, D, mass, wood, woodDark, emblem, band, log });
                NetworkObject no = pf != null ? pf.GetComponent<NetworkObject>() : null;
                if (no == null) { log.AppendLine("✖ ящик «МЯСО» не собрался"); return null; }
                Vector3 real = SupplyDelivery.MeasurePrefab(pf);
                bool same = Mathf.Abs(real.x - W) < 0.15f && Mathf.Abs(real.z - D) < 0.15f;
                log.AppendLine(same ? $"  ✔ модель ящика совпала с размером: {real.x:0.00}×{real.y:0.00}×{real.z:0.00} м"
                                    : $"  ✖ модель ящика {real.x:0.00}×{real.z:0.00} м, а должна {W:0.00}×{D:0.00} — пришли этот лог");
                log.AppendLine($"✔ ящик «МЯСО» под шею: {W:0.00}×{H + 0.14f:0.00}×{D:0.00} м (кусок {logSize.x:0.00}×{logSize.y:0.00}×{logSize.z:0.00}), " +
                               $"внутри {LogsPerRow} в ряд × {LogLayers} слоя = {LogsPerCrate} куска → {AssetDatabase.GetAssetPath(pf)}");
                SetHash(pf, log);
                return no;
            }
            catch (System.Exception e)
            {
                log.AppendLine($"✖ ящик «МЯСО»: {(e.InnerException ?? e).Message}");
                return null;
            }
        }

        /// <summary>
        /// v153: сетевые префабы: Refresh Default Prefabs (меню FishNet) + САМИ ставим AssetPathHash тем, у кого он 0
        /// (тот же расчёт, что у FishNet: путь+имя, только a–z и 0–9, GetStableHashU64). Без хеша FishNet падает на старте
        /// («AssetPathHash is not set», «same key has already been added»), а следом сыплются ошибки Steam и прочего.
        /// </summary>
        public static void RefreshNetworkPrefabs(StringBuilder log)
        {
            AssetDatabase.SaveAssets();
            string ran = null;
            // v155: у тебя FishNet в меню Tools (Tools → Fish-Networking → Utility → Refresh Default Prefabs); других путей не пробуем — Unity ругается красным
            const string fishMenu = "Tools/Fish-Networking/Utility/Refresh Default Prefabs";
            if (EditorApplication.ExecuteMenuItem(fishMenu)) ran = fishMenu;
            log.AppendLine(ran != null ? $"✔ {ran.Replace("/", " → ")} — выполнено" : "⚠ меню FishNet «Refresh Default Prefabs» не нашлось — хеши ставлю сам");
            int fixedN = FixHashes(log);
            AssetDatabase.SaveAssets();
            log.AppendLine(fixedN > 0 ? $"✔ AssetPathHash поставлен {fixedN} префабам (сохранено)" : "✔ AssetPathHash у всех сетевых префабов есть");
        }

        /// <summary>
        /// v155: хеш FishNet СРАЗУ после сохранения префаба (тем же расчётом: путь+имя, a–z 0–9). Иначе пересохранённые
        /// префабы на миг получают хеш 0, и FishNet ругается «Svinaya_Sheya and Shashlik_Kubik have the same assetPath hash».
        /// </summary>
        public static void SetHash(GameObject prefab, StringBuilder log)
        {
            if (prefab == null) return;
            NetworkObject no = prefab.GetComponent<NetworkObject>();
            if (no == null) return;
            System.Reflection.MethodInfo fn = FindStableHash();
            if (fn == null) return;
            string pathAndName = (AssetDatabase.GetAssetPath(prefab) + prefab.name).Trim().ToLowerInvariant();
            var sb = new StringBuilder();
            foreach (char c in pathAndName) if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9')) sb.Append(c);
            object h = fn.Invoke(null, new object[] { sb.ToString() });
            if (!(h is ulong hash) || hash == 0 || no.AssetPathHash == hash) return;
            no.SetAssetPathHash(hash);
            EditorUtility.SetDirty(no);
            EditorUtility.SetDirty(prefab);
            AssetDatabase.SaveAssetIfDirty(prefab);
        }

        private static System.Reflection.MethodInfo _stableHash;

        [MenuItem("CatCooks/Блюда/Гриль/Шашлык/Починить сетевые префабы (AssetPathHash)", priority = 360)]
        public static void FixMenu()
        {
            var log = new StringBuilder("ШАШЛЫК → сетевые префабы\n");
            RefreshNetworkPrefabs(log);
            DS.Done("Сетевые префабы", log);
        }

        /// <summary>Все префабы с Network Object в папках доставки и еды: хеш 0 → посчитать и записать.</summary>
        private static int FixHashes(StringBuilder log)
        {
            System.Reflection.MethodInfo hashFn = FindStableHash();
            if (hashFn == null) { log.AppendLine("✖ не нашёл GetStableHashU64 (FishNet) — сделай руками Fish-Networking → Utility → Refresh Default Prefabs"); return 0; }
            int n = 0;
            foreach (string g in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(g);
                GameObject go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (go == null) continue;
                NetworkObject no = go.GetComponent<NetworkObject>();
                if (no == null || no.AssetPathHash != 0) continue;
                string pathAndName = (path + go.name).Trim().ToLowerInvariant();
                var sb = new StringBuilder();
                foreach (char c in pathAndName) if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9')) sb.Append(c);
                object h = hashFn.Invoke(null, new object[] { sb.ToString() });
                if (!(h is ulong hash) || hash == 0) continue;
                no.SetAssetPathHash(hash);
                EditorUtility.SetDirty(no);
                EditorUtility.SetDirty(go);
                log.AppendLine($"  ＋ хеш {go.name} ({path})");
                n++;
            }
            return n;
        }

        /// <summary>FishNet-овский GetStableHashU64(string) — ищем по сборкам (он в GameKit FishNet).</summary>
        private static System.Reflection.MethodInfo FindStableHash()
        {
            if (_stableHash != null) return _stableHash;
            _stableHash = FindStableHashRaw();
            return _stableHash;
        }

        private static System.Reflection.MethodInfo FindStableHashRaw()
        {
            foreach (System.Reflection.Assembly a in System.AppDomain.CurrentDomain.GetAssemblies())
            {
                System.Type[] types;
                try { types = a.GetTypes(); } catch { continue; }
                foreach (System.Type t in types)
                {
                    if (!t.IsAbstract || !t.IsSealed) continue;                                       // статические классы
                    System.Reflection.MethodInfo m = t.GetMethod("GetStableHashU64", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static, null, new[] { typeof(string) }, null);
                    if (m != null && m.ReturnType == typeof(ulong)) return m;
                }
            }
            return null;
        }

        private static Mesh SaveMesh(Mesh m, string name, StringBuilder log)
        {
            string path = ModelDir + "/" + name + ".asset";
            Mesh have = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (have != null)
            {
                // v156: геометрию переписываем руками (CopySerialized на меш-ассет мог оставить старую форму); GUID тот же — ссылки целы
                have.Clear();
                have.indexFormat = m.indexFormat;
                have.SetVertices(m.vertices);
                have.SetNormals(m.normals);
                have.SetUVs(0, m.uv);
                have.subMeshCount = m.subMeshCount;
                for (int sub = 0; sub < m.subMeshCount; sub++) have.SetTriangles(m.GetTriangles(sub), sub);
                have.RecalculateBounds();
                Object.DestroyImmediate(m);
                EditorUtility.SetDirty(have);
                return have;
            }
            AssetDatabase.CreateAsset(m, path);
            log.AppendLine($"＋ меш {path}");
            return m;
        }

        private static Material Mat(string name, Color c, StringBuilder log)
        {
            string path = MatDir + "/" + name + ".mat";
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m != null) return m;
            Shader sh = Shader.Find("CatCooks/Toon Props");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Lit");
            m = new Material(sh) { name = name };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            AssetDatabase.CreateAsset(m, path);
            log.AppendLine($"＋ материал {path}");
            return m;
        }

        private static void SetBool(SerializedObject so, string f, bool v) { SerializedProperty p = so.FindProperty(f); if (p != null) p.boolValue = v; }
        private static void SetVec(SerializedObject so, string f, Vector3 v) { SerializedProperty p = so.FindProperty(f); if (p != null) p.vector3Value = v; }

        private static void Dir(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            Dir(parent);
            AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
        }
    }
}
#endif
