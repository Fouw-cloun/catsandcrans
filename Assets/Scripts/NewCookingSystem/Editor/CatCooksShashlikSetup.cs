#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using CatCooks.Food.Supply;
using FishNet.Object;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using DS = CatCooks.Food.CatCooksDessertSetup;
using CS = CatCooks.Food.CatCooksCutletsSetup;
using SH = CatCooks.Food.CookRecipeBook.Shashlik;

namespace CatCooks.Food
{
    /// <summary>
    /// ШАШЛЫК (набор 1) — шаг 1: продукты, лимон (модель, долька, префабы, доставка), свиная шея с туши, маринад.
    /// Меню CatCooks → Шашлык → 1.
    ///
    ///   • «Свиная шея» — продукт ломтей с ПЕРЕДНЕЙ части свиной туши (лопатка с шеей): пилишь эту часть пилой —
    ///     ломти выпадают «Свиной шеей» (MeatCutSettings → Pork Slices[лопатка]). Целая часть остаётся «Свининой».
    ///   • «Лимон» — целый жёлтый лимон (Food Piece, 6 порций) режется пилой на 6 долек-колёсиков (Food Whole Slicer).
    ///     Мыть не обязательно. Едет в доставке ящиком «ФРУКТЫ», как клюква.
    ///   • Полуфабрикаты: «Мясо в маринаде», «Шашлык маринованный», «Шашлык перемаринован» — кучка «кубики».
    ///   • Рецепты собирает книга сама по названиям (CookRecipeBook.Shashlik.cs).
    /// </summary>
    public static class CatCooksShashlikSetup
    {
        private const string Root = "CatCooks/Шашлык/";
        private const string SupplyRoot = "Assets/CatCooks/Supply";
        private const string ModelDir = SupplyRoot + "/Models", MatDir = SupplyRoot + "/Materials", ProductDir = SupplyRoot + "/Products";
        private const string SlicePrefabPath = ProductDir + "/Limon_Dolka.prefab";

        // размеры (мир игры крупный: мясо ×4, клюква ×5) — лимон ×4
        private const float LemonHalfLen = 0.15f, LemonR = 0.105f;
        private const float SliceR = 0.10f, SliceHalfT = 0.024f;

        private static string LemonPrefabPath
        {
            get
            {
                SupplyCatalog c = AssetDatabase.LoadAssetAtPath<SupplyCatalog>(SupplyRoot + "/Resources/SupplyCatalog.asset");
                string f = c != null && !string.IsNullOrEmpty(c.BaseFolder) && AssetDatabase.IsValidFolder(c.BaseFolder.TrimEnd('/')) ? c.BaseFolder.TrimEnd('/') : ProductDir;
                return f + "/Limon.prefab";
            }
        }

        [MenuItem("CatCooks/Блюда/Гриль/Шашлык/1. Продукты, лимон, свиная шея с туши, маринад", priority = 340)]
        public static void MakeStep1()
        {
            var log = new StringBuilder("ШАШЛЫК → 1\n");
            Dir(ModelDir); Dir(MatDir); Dir(ProductDir);
            string dir = DS.ProductsDir();
            ushort next = (ushort)(DS.MaxId() + 1);

            // ── группы ──
            FoodGroupDef meatG = DS.GroupOf("Свинина");
            if (meatG == null) meatG = DS.GroupOf("Рёбра");
            if (meatG == null) meatG = DS.GroupOf("Говядина");
            FoodGroupDef fruitG = DS.GroupOf("Клюква");
            if (fruitG == null) fruitG = DS.GroupOf("Помидор");
            if (fruitG == null) fruitG = DS.GroupOf("Морковь");
            if (meatG == null) log.AppendLine("✖ нет группы мяса (нет «Свинина»/«Рёбра») — сначала CatCooks → Мясо → Новые туши → 1");
            if (fruitG == null) log.AppendLine("✖ нет группы овощей/фруктов (нет «Клюква»/«Помидор»/«Морковь»)");

            // ── продукты ──
            log.AppendLine("\nПРОДУКТЫ:");
            ProductDef neck = DS.Ensure(SH.Neck, meatG, new Color(0.86f, 0.45f, 0.42f), 0.08f, false, dir, ref next, log);
            ProductDef inMar = DS.Ensure(SH.InMarinade, meatG, new Color(0.84f, 0.50f, 0.44f), 0.05f, true, dir, ref next, log);
            ProductDef mar = DS.Ensure(SH.Marinated, meatG, new Color(0.80f, 0.42f, 0.36f), 0.05f, true, dir, ref next, log);
            ProductDef over = DS.Ensure(SH.Over, meatG, new Color(0.66f, 0.52f, 0.46f), 0.05f, true, dir, ref next, log);
            ProductDef lemon = DS.Ensure(SH.Lemon, fruitG, new Color(0.98f, 0.84f, 0.16f), LemonHalfLen * 2f, false, dir, ref next, log);
            foreach (ProductDef p in new[] { neck, inMar, mar, over, lemon })
            {
                if (p == null) continue;
                if (p.DebrisColor.a < 0.01f) { Color c = p.BaseColor; c.a = 1f; p.DebrisColor = c; }
                if (p.Solid) p.Solid = false;
                EditorUtility.SetDirty(p);
            }
            if (lemon != null)
            {
                lemon.BurntColor = new Color(0.30f, 0.22f, 0.05f);
                // лимон: мыть можно, резать — и сырой, и мытый (дольками)
                DS.Rule(lemon, FoodState.Raw, FoodProcess.Wash, FoodState.Washed, 1f, log);
                DS.Rule(lemon, FoodState.Dirty, FoodProcess.Wash, FoodState.Washed, 1f, log);
                DS.Rule(lemon, FoodState.Raw, FoodProcess.Cut, FoodState.Pieces, 0.5f, log);
                DS.Rule(lemon, FoodState.Washed, FoodProcess.Cut, FoodState.Pieces, 0.5f, log);
                DS.Rule(lemon, FoodState.Peeled, FoodProcess.Cut, FoodState.Pieces, 0.5f, log);
            }

            // ── вид кучек ──
            log.AppendLine("\nВИД КУЧЕК:");
            FoodHeapLook looks = CS.EnsureLooks(log);
            if (looks != null)
            {
                CS.Look(looks, neck, FoodHeapRenderer.HeapPreset.Cubes, log);
                CS.Look(looks, inMar, FoodHeapRenderer.HeapPreset.Cubes, log);
                CS.Look(looks, mar, FoodHeapRenderer.HeapPreset.Cubes, log);
                CS.Look(looks, over, FoodHeapRenderer.HeapPreset.Cubes, log);
                CS.Look(looks, lemon, FoodHeapRenderer.HeapPreset.Cubes, log);
                EditorUtility.SetDirty(looks);
            }

            // ── свиная шея с туши ──
            log.AppendLine("\nСВИНАЯ ШЕЯ С ТУШИ:");
            NeckFromCarcass(neck, log);

            // ── лимон: модель, долька, префабы, доставка ──
            log.AppendLine("\nЛИМОН:");
            if (lemon != null) BuildLemon(lemon, log);

            // ── что нужно для рецепта ──
            log.AppendLine("\nЧТО НУЖНО ДЛЯ МАРИНАДА:");
            ProductDef onion = DS.Find("Лук репчатый");
            log.AppendLine(onion != null ? "✔ «Лук репчатый»" : "✖ нет «Лук репчатый» — без лука маринад не соберётся");
            log.AppendLine(DS.Find("Соль") != null ? "✔ «Соль»" : "⚠ нет «Соль» — маринад без соли");
            log.AppendLine(DS.Find("Перец чёрный") != null || DS.Find("Перец черный") != null ? "✔ «Перец чёрный»" : "⚠ нет «Перец чёрный» — маринад без перца");
            ProductDef vin = DS.Find("Уксус");
            if (vin == null) vin = DS.Find("Яблочный уксус");
            log.AppendLine(vin != null ? $"✔ «{vin.Title}» — можно вместо лимона" : "· уксуса нет — только лимон (это нормально)");

            AssetDatabase.SaveAssets();
            FoodDatabase db = Object.FindFirstObjectByType<FoodDatabase>();
            if (db != null) { db.CollectFromProject(); EditorUtility.SetDirty(db); EditorSceneManager.MarkSceneDirty(db.gameObject.scene); log.AppendLine("\n✔ FoodDatabase пересобран — СОХРАНИ СЦЕНУ"); }
            else log.AppendLine("\n⚠ в сцене нет FoodDatabase — открой игровую сцену и повтори");
            CookRecipeBook.Reload();

            log.AppendLine("\nРЕЦЕПТ (книга собирает сама, всё от мяса):");
            log.AppendLine($"  1. Передняя часть свиной туши (лопатка с шеей) → пилой ломти → «{SH.Neck}» (порции по объёму, 2–{SH.MaxPortionsPerSlice}).");
            log.AppendLine($"  2. В ведро: шея + лук КОЛЬЦАМИ (пилой) {SH.OnionPerMeat:0.#} на порцию мяса + соль доза на 10 + перец доза на 20 + лимон ДОЛЬКАМИ 1 на 10 (деталь с чертежа; уксус — вместо).");
            log.AppendLine($"  3. Перемешать {SH.MixSeconds:0} с (вибратор/отбойник) → «{SH.InMarinade}».");
            log.AppendLine($"  4. Ждать {SH.MarinateSeconds:0} с (2 игровых часа) → «{SH.Marinated}».");
            log.AppendLine($"  ✖ Забыл ещё {SH.OverSeconds:0} с (8 игровых часов) → «{SH.Over}».");
            log.AppendLine("\nТара — до 3 вёдер (ведро, ковш): большая держит мясо куском, а не порциями.");
            DS.Done("Шашлык — шаг 1", log);
        }

        // ───────────────────────── свиная шея ─────────────────────────

        private static void NeckFromCarcass(ProductDef neck, StringBuilder log)
        {
            if (neck == null) return;
            MeatCutSettings st = null;
            foreach (string g in AssetDatabase.FindAssets("t:MeatCutSettings"))
            {
                st = AssetDatabase.LoadAssetAtPath<MeatCutSettings>(AssetDatabase.GUIDToAssetPath(g));
                if (st != null) break;
            }
            if (st == null) { log.AppendLine("✖ нет MeatCutSettings — CatCooks → Мясо → Новые туши → 1, потом это меню ещё раз"); return; }
            if (st.PorkSlices == null || st.PorkSlices.Length < CarcassModel.KindCount)
            {
                var a = new ProductDef[CarcassModel.KindCount];
                if (st.PorkSlices != null) for (int i = 0; i < st.PorkSlices.Length && i < a.Length; i++) a[i] = st.PorkSlices[i];
                st.PorkSlices = a;
            }
            const int front = 0;                                    // CarcassModel.Kind: 0 — лопатка (с шеей)
            if (st.PorkSlices[front] == neck) { log.AppendLine("✔ ломти передней части свиньи уже «Свиная шея»"); return; }
            string was = st.PorkSlices[front] != null ? st.PorkSlices[front].Title : "как у части (Свинина)";
            st.PorkSlices[front] = neck;
            EditorUtility.SetDirty(st);
            log.AppendLine($"✔ ломти передней части свиньи (лопатка с шеей): было «{was}» → «{neck.Title}». Целая часть — по-прежнему «Свинина».");
        }

        // ───────────────────────── лимон ─────────────────────────

        private static void BuildLemon(ProductDef lemon, StringBuilder log)
        {
            Mesh whole = SaveMesh(LemonMesh(), "Lemon_Whole", log);
            Mesh wheel = SaveMesh(SliceMesh(), "Lemon_Slice", log);
            Material rind = Mat("M_Lemon_Rind", new Color(0.98f, 0.82f, 0.12f), true, log);
            Material flesh = Mat("M_Lemon_Flesh", new Color(0.99f, 0.93f, 0.55f), true, log);
            int foodLayer = LayerMask.NameToLayer("Food");

            // 1. долька (колёсико) — сначала она: на неё ссылается целый лимон
            GameObject slicePrefab = null;
            var sgo = new GameObject("Limon_Dolka");
            try
            {
                if (foodLayer >= 0) sgo.layer = foodLayer;
                sgo.AddComponent<MeshFilter>().sharedMesh = wheel;
                sgo.AddComponent<MeshRenderer>().sharedMaterials = new[] { rind, flesh };
                var col = sgo.AddComponent<BoxCollider>();
                col.center = wheel.bounds.center; col.size = wheel.bounds.size;
                Rigidbody rb = sgo.AddComponent<Rigidbody>();
                rb.mass = 0.08f; rb.interpolation = RigidbodyInterpolation.Interpolate;
                rb.linearDamping = 1.5f; rb.angularDamping = 3f;
                DS.AddByName(sgo, "NetworkObject", log);
                DS.AddByName(sgo, "NetworkTransform", log);
                FoodPiece fp = sgo.AddComponent<FoodPiece>();
                var so = new SerializedObject(fp);
                DS.SetObj(so, "_product", lemon);
                DS.SetInt(so, "_count", 1);
                DS.SetInt(so, "_startState", (int)FoodState.Pieces);
                so.ApplyModifiedPropertiesWithoutUndo();
                slicePrefab = PrefabUtility.SaveAsPrefabAsset(sgo, SlicePrefabPath, out bool ok);
                if (!ok || slicePrefab == null) { log.AppendLine($"✖ долька не сохранилась: {SlicePrefabPath}"); return; }
                log.AppendLine($"＋ префаб дольки {SlicePrefabPath} — колёсико ⌀{SliceR * 200f:0} см, 1 порция «Кусочки»");
            }
            finally { Object.DestroyImmediate(sgo); }

            // 2. целый лимон
            string path = LemonPrefabPath;
            var go = new GameObject("Limon_FoodPiece");
            try
            {
                if (foodLayer >= 0) go.layer = foodLayer;
                go.AddComponent<MeshFilter>().sharedMesh = whole;
                go.AddComponent<MeshRenderer>().sharedMaterials = new[] { rind };
                var col = go.AddComponent<BoxCollider>();                       // коробка — лимон не катается по крыше
                col.center = whole.bounds.center; col.size = whole.bounds.size;
                Rigidbody rb = go.AddComponent<Rigidbody>();
                rb.mass = 0.5f; rb.interpolation = RigidbodyInterpolation.Interpolate;
                rb.linearDamping = 1.2f; rb.angularDamping = 3f;
                DS.AddByName(go, "NetworkObject", log);
                DS.AddByName(go, "NetworkTransform", log);
                FoodPiece fp = go.AddComponent<FoodPiece>();
                var so = new SerializedObject(fp);
                DS.SetObj(so, "_product", lemon);
                DS.SetInt(so, "_count", SH.LemonSlices);
                DS.SetInt(so, "_startState", (int)FoodState.Raw);
                so.ApplyModifiedPropertiesWithoutUndo();

                FoodWholeSlicer ws = go.AddComponent<FoodWholeSlicer>();
                var wso = new SerializedObject(ws);
                SerializedProperty arr = wso.FindProperty("_slicePrefabs");
                if (arr != null) { arr.arraySize = 1; arr.GetArrayElementAtIndex(0).objectReferenceValue = slicePrefab; }
                DS.SetObj(wso, "_sliceProduct", null);
                DS.SetInt(wso, "_sliceCount", SH.LemonSlices);
                SetBool(wso, "_scaleLikeOnion", false);
                SetVec(wso, "_axis", Vector3.right);
                DS.SetInt(wso, "_process", (int)FoodProcess.Cut);
                SetBool(wso, "_onlyPeeled", false);                       // лимон не чистят — режут с кожурой
                DS.SetF(wso, "_secondsPerSlice", 0.5f);
                wso.ApplyModifiedPropertiesWithoutUndo();

                GameObject saved = PrefabUtility.SaveAsPrefabAsset(go, path, out bool ok);
                if (!ok || saved == null) { log.AppendLine($"✖ лимон не сохранился: {path}"); return; }
                Vector3 hs = SupplyDelivery.MeasurePrefab(saved);
                log.AppendLine($"＋ префаб лимона {path} — {hs.x:0.00}×{hs.y:0.00}×{hs.z:0.00} м, {SH.LemonSlices} порций = {SH.LemonSlices} долек пилой");

                // 3. каталог доставки
                SupplyCatalog cat = AssetDatabase.LoadAssetAtPath<SupplyCatalog>(SupplyRoot + "/Resources/SupplyCatalog.asset");
                if (cat != null)
                {
                    cat.Entries.RemoveAll(e => e == null || e.Prefab == null || e.Product == lemon);
                    cat.Entries.Add(new SupplyCatalog.Entry
                    {
                        Product = lemon, Prefab = saved.GetComponent<NetworkObject>(), Source = false, OnPallet = false,
                        Size = hs,
                    });
                    EditorUtility.SetDirty(cat);
                    log.AppendLine("✔ в каталоге доставки: лимон едет штуками в ящике «ФРУКТЫ»");
                }
                else log.AppendLine("⚠ каталога доставки нет — «Доставка → 1» и «→ 3», потом это меню ещё раз");
            }
            finally { Object.DestroyImmediate(go); }
            log.AppendLine("Префабы лимона и дольки должны попасть в Spawnable Prefabs (DefaultPrefabObjects) — FishNet обычно добавляет сам.");
        }

        /// <summary>Лимон: вытянутый вдоль X эллипсоид с «носиками» на концах.</summary>
        private static Mesh LemonMesh()
        {
            const int seg = 28, ring = 22;
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var tri = new List<int>();
            for (int y = 0; y <= ring; y++)
            {
                float u = y / (float)ring;
                float ph = u * Mathf.PI;
                float c = Mathf.Cos(ph), s = Mathf.Sin(ph);
                float tip = 1f + 0.16f * Mathf.Pow(Mathf.Abs(c), 14f);               // носики
                float x = -c * LemonHalfLen * tip;
                float r = LemonR * Mathf.Pow(Mathf.Max(0f, s), 0.8f);
                for (int k = 0; k <= seg; k++)
                {
                    float a = k / (float)seg * Mathf.PI * 2f;
                    float bump = 1f + 0.012f * Mathf.Sin(a * 9f) * Mathf.Sin(ph * 7f);  // пористая кожура
                    v.Add(new Vector3(x, Mathf.Cos(a) * r * bump, Mathf.Sin(a) * r * bump * 0.94f));
                    uv.Add(new Vector2(k / (float)seg, u));
                }
            }
            for (int y = 0; y < ring; y++)
                for (int k = 0; k < seg; k++)
                {
                    int a = y * (seg + 1) + k, b = a + seg + 1;
                    tri.AddRange(new[] { a, b, a + 1, a + 1, b, b + 1 });
                }
            var m = new Mesh { name = "Lemon_Whole" };
            m.SetVertices(v); m.SetUVs(0, uv); m.SetTriangles(tri, 0);
            m.RecalculateNormals(); m.RecalculateBounds(); m.RecalculateTangents();
            return m;
        }

        /// <summary>Долька-колёсико: диск вдоль оси X. Сабмеш 0 — кожура (бок и кольцо), 1 — мякоть (круг с дольками).</summary>
        private static Mesh SliceMesh()
        {
            const int seg = 32;
            const float inner = 0.84f;
            var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>();
            var rindT = new List<int>(); var fleshT = new List<int>();

            // бок
            int s0 = v.Count;
            for (int k = 0; k <= seg; k++)
            {
                float a = k / (float)seg * Mathf.PI * 2f;
                Vector3 d = new Vector3(0f, Mathf.Cos(a), Mathf.Sin(a));
                v.Add(new Vector3(-SliceHalfT, 0f, 0f) + d * SliceR); n.Add(d); uv.Add(new Vector2(k / (float)seg, 0f));
                v.Add(new Vector3(SliceHalfT, 0f, 0f) + d * SliceR); n.Add(d); uv.Add(new Vector2(k / (float)seg, 1f));
            }
            for (int k = 0; k < seg; k++)
            {
                int a = s0 + k * 2;
                rindT.AddRange(new[] { a, a + 2, a + 1, a + 1, a + 2, a + 3 });
            }

            // две грани: кольцо кожуры + мякоть (центр и сегменты-дольки чуть темнее по краю)
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 nn = new Vector3(side, 0f, 0f);
                float x = side * SliceHalfT;
                int c0 = v.Count;
                v.Add(new Vector3(x, 0f, 0f)); n.Add(nn); uv.Add(new Vector2(0.5f, 0.5f));
                int ringIn = v.Count;
                for (int k = 0; k <= seg; k++)
                {
                    float a = k / (float)seg * Mathf.PI * 2f;
                    float wob = 1f - 0.05f * Mathf.Abs(Mathf.Sin(a * 4f));        // 8 долек — края чуть волной
                    v.Add(new Vector3(x, Mathf.Cos(a) * SliceR * inner * wob, Mathf.Sin(a) * SliceR * inner * wob)); n.Add(nn);
                    uv.Add(new Vector2(0.5f + Mathf.Cos(a) * 0.4f, 0.5f + Mathf.Sin(a) * 0.4f));
                }
                int ringOut = v.Count;
                for (int k = 0; k <= seg; k++)
                {
                    float a = k / (float)seg * Mathf.PI * 2f;
                    v.Add(new Vector3(x, Mathf.Cos(a) * SliceR, Mathf.Sin(a) * SliceR)); n.Add(nn);
                    uv.Add(new Vector2(0.5f + Mathf.Cos(a) * 0.5f, 0.5f + Mathf.Sin(a) * 0.5f));
                }
                for (int k = 0; k < seg; k++)
                {
                    int i0 = ringIn + k, i1 = ringIn + k + 1, o0 = ringOut + k, o1 = ringOut + k + 1;
                    if (side > 0)
                    {
                        fleshT.AddRange(new[] { c0, i0, i1 });
                        rindT.AddRange(new[] { i0, o0, i1, i1, o0, o1 });
                    }
                    else
                    {
                        fleshT.AddRange(new[] { c0, i1, i0 });
                        rindT.AddRange(new[] { i0, i1, o0, i1, o1, o0 });
                    }
                }
            }
            var m = new Mesh { name = "Lemon_Slice" };
            m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv);
            m.subMeshCount = 2;
            m.SetTriangles(rindT, 0); m.SetTriangles(fleshT, 1);
            m.RecalculateBounds(); m.RecalculateTangents();
            return m;
        }

        // ───────────────────────── помощники ─────────────────────────

        private static Mesh SaveMesh(Mesh m, string name, StringBuilder log)
        {
            string path = ModelDir + "/" + name + ".asset";
            Mesh have = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (have != null) { EditorUtility.CopySerialized(m, have); Object.DestroyImmediate(m); EditorUtility.SetDirty(have); return have; }
            AssetDatabase.CreateAsset(m, path);
            log.AppendLine($"＋ меш {path}");
            return m;
        }

        private static Material Mat(string name, Color c, bool glossy, StringBuilder log)
        {
            string path = MatDir + "/" + name + ".mat";
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m != null) return m;
            Shader sh = Shader.Find("CatCooks/Toon Props");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Lit");
            m = new Material(sh) { name = name };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            if (glossy)
            {
                if (m.HasProperty("_SpecIntensity")) m.SetFloat("_SpecIntensity", 1.0f);
                if (m.HasProperty("_SpecSize")) m.SetFloat("_SpecSize", 0.3f);
                if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.6f);
            }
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
