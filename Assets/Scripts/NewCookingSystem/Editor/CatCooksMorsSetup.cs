#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using DS = CatCooks.Food.CatCooksDessertSetup;
using BS = CatCooks.Food.CatCooksBorschSetup;
using CS = CatCooks.Food.CatCooksCutletsSetup;
using M = CatCooks.Food.CookRecipeBook.Mors;
using CatCooks.Food.SupplyEditor;

namespace CatCooks.Food
{
    /// <summary>
    /// v54. МОРС КЛЮКВЕННЫЙ В БЕТОНОМЕШАЛКЕ — этап 1: продукты, вид кучек и жидкостей, рецепты (книга сама собирает по названиям).
    /// Дальше (этапы 2–7): рюмка-давильня, затвор, варка с пеной и крышкой, лоток, кружки.
    /// </summary>
    public static class CatCooksMorsSetup
    {
        private const string Root = "CatCooks/Морс/";

        [MenuItem("CatCooks/Блюда/Напитки/Морс/1. Продукты и рецепты (давленая клюква, сок, жмых, отвар, морс и ошибки)", priority = 320)]
        public static void MakeProducts()
        {
            var log = new StringBuilder();
            string dir = DS.ProductsDir();
            ushort next = (ushort)(DS.MaxId() + 1);
            FoodGroupDef paste = BS.EnsureGroup("Group_Paste", "Пасты (уваренное)", "Густая масса: берётся мастерком, лежит гладкой кучкой.", FoodState.Puree, log);
            FoodGroupDef liq = BS.Or(DS.GroupOf("Вода"), DS.FindGroup("Group_Liquid"));

            if (DS.Find(M.Berry) == null)
            {
                CatCooksCranberrySetup.EnsureProduct(log);
                log.AppendLine("  ⚠ «Клюква» — новый продукт: запусти «Доставка → 5» (модель, префаб, каталог)");
            }

            log.AppendLine("\nПРОДУКТЫ:");
            ProductDef crushed = DS.Ensure(M.Crushed, paste, new Color(0.62f, 0.05f, 0.12f), 0.05f, true, dir, ref next, log);
            ProductDef pulp = DS.Ensure(M.Pulp, paste, new Color(0.42f, 0.16f, 0.12f), 0.05f, true, dir, ref next, log);
            ProductDef juice = DS.Ensure(M.Juice, liq, new Color(0.70f, 0.03f, 0.13f), 0.05f, true, dir, ref next, log);
            ProductDef dec = DS.Ensure(M.Decoction, liq, new Color(0.86f, 0.42f, 0.50f), 0.05f, true, dir, ref next, log);
            ProductDef mors = DS.Ensure(M.Title, liq, new Color(0.80f, 0.08f, 0.18f), 0.05f, true, dir, ref next, log);
            ProductDef boiled = DS.Ensure(M.Boiled, liq, new Color(0.50f, 0.18f, 0.16f), 0.05f, true, dir, ref next, log);
            ProductDef sour = DS.Ensure(M.Sour, liq, new Color(0.88f, 0.16f, 0.22f), 0.05f, true, dir, ref next, log);
            ProductDef sweet = DS.Ensure(M.Sweet, liq, new Color(0.72f, 0.10f, 0.28f), 0.05f, true, dir, ref next, log);
            ProductDef slop = DS.Find(CookRecipeBook.Slop);
            if (slop == null) log.AppendLine("⚠ нет «Бурды» — CatCooks → Котлеты → 1 (без неё мимо пропорций просто ничего не сварится)");

            foreach (ProductDef p in new[] { crushed, pulp, juice, dec, mors, boiled, sour, sweet })
            {
                if (p == null) continue;
                if (p.Solid) { p.Solid = false; EditorUtility.SetDirty(p); }
                if (p.DebrisColor.a < 0.01f) { Color c = p.BaseColor; c.a = 1f; p.DebrisColor = c; EditorUtility.SetDirty(p); }
                p.BurntColor = new Color(0.25f, 0.06f, 0.07f); EditorUtility.SetDirty(p);
            }
            // жидкости: группа «Жидкое» и роль «Жидкость» во всех тарах сцены (льётся, кипит, цвет — свой)
            foreach (ProductDef p in new[] { juice, dec, mors, boiled, sour, sweet }) BS.LiquidProduct(p, log);

            log.AppendLine("\nВИД КУЧЕК:");
            FoodHeapLook looks = CS.EnsureLooks(log);
            if (looks != null)
            {
                CS.Look(looks, crushed, FoodHeapRenderer.HeapPreset.Puree, log);     // красная каша
                CS.Look(looks, pulp, FoodHeapRenderer.HeapPreset.Dollop, log);       // тёмная густая масса
                EditorUtility.SetDirty(looks);
            }

            log.AppendLine("\nЧТО НУЖНО:");
            foreach (string t in new[] { M.Berry, M.Water, M.Sugar, CookRecipeBook.Slop })
                log.AppendLine(DS.Find(t) != null ? $"✔ «{t}»" : $"✖ нет «{t}»");

            AssetDatabase.SaveAssets();
            FoodDatabase db = Object.FindFirstObjectByType<FoodDatabase>();
            if (db != null) { db.CollectFromProject(); EditorUtility.SetDirty(db); EditorSceneManager.MarkSceneDirty(db.gameObject.scene); log.AppendLine("\n✔ FoodDatabase пересобран — СОХРАНИ СЦЕНУ"); }
            else log.AppendLine("\n⚠ в сцене нет FoodDatabase — открой игровую сцену и повтори");
            CookRecipeBook.Reload();

            log.AppendLine("\nРЕЦЕПТ на 12 порций (книга собирает сама):");
            log.AppendLine($"  1. Клюква 12 порц. (≈2.5 горсти) в тару → отбойником {M.CrushSeconds:0} с → «{M.Crushed}» (ноги в рюмке — этап 2).");
            log.AppendLine($"  2. Затвор рюмки (этап 3): стекает «{M.Juice}» ({M.JuiceShare * 100f:0}%), остаётся «{M.Pulp}».");
            log.AppendLine($"  3. Жмых 6 + вода {M.WaterPerPulp * 6f:0} порц. (1.8 ведра) → кипеть {M.DecoctionSeconds:0} с → «{M.Decoction}» 36.");
            log.AppendLine($"  4. В кипящий отвар: сок 6 + сахар 6 (3 мастерка) → кипятить {M.MorsSeconds:0} с → «{M.Title}» 48 = 12 кружек по {M.MugPortions}.");
            log.AppendLine($"  ✖ Не снял с огня ещё {M.BoiledSeconds:0} с → «{M.Boiled}» (без звезды).");
            log.AppendLine($"  ✖ Сахар мимо ±25% (в ±50%) → «{M.Sour}» / «{M.Sweet}»; дальше — «{CookRecipeBook.Slop}».");
            log.AppendLine("\nОТЛАДКА (хост, смотришь на тару): Alt+J — по кругу: клюква 12 → жмых 6 + вода 36 → сок 6 + сахар 6 → готовый морс 48.");
            DS.Done("Морс — продукты и рецепты", log);
        }
        // ───────────────────────── 0. РЮМКА — ТАРА С НУЛЯ ─────────────────────────

        private const string RyumkaDefPath = "Assets/CatCooks/Food/Cookware/Cookware_RyumkaMors.asset";
        private static readonly string[] FrameParts = { "Circle", "Circle.001", "Plane.002", "Cube", "Cube.001", "ushko1", "ushko2", "ushko3", "ushko4" };
        private const string FrameCollName = "FrameColliders";
        private const string LeverName = "GateLever";

        private static void SetIf(SerializedObject so, string prop, float v) { SerializedProperty p = so.FindProperty(prop); if (p != null) p.floatValue = v; }
        private static void SetBoolIf(SerializedObject so, string prop, bool v) { SerializedProperty p = so.FindProperty(prop); if (p != null) p.boolValue = v; }

        /// <summary>Габариты частей в осях корня — по ОТРИСОВКЕ (Renderer.bounds, мир → корень).</summary>
        private static Bounds? Union(Transform root, params string[] names)
        {
            Bounds? u = null;
            foreach (string n in names)
            {
                Transform t = root.Find(n);
                Renderer r = t != null ? t.GetComponent<Renderer>() : null;
                if (r == null) continue;
                Bounds wb = r.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 c = wb.center + Vector3.Scale(wb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 p = root.InverseTransformPoint(c);
                    if (u.HasValue) { Bounds b = u.Value; b.Encapsulate(p); u = b; } else u = new Bounds(p, Vector3.zero);
                }
            }
            return u;
        }

        private static void AddRootBox(GameObject go, Vector3 center, Vector3 size)
        {
            BoxCollider bc = Undo.AddComponent<BoxCollider>(go);
            bc.center = center;
            bc.size = new Vector3(Mathf.Max(0.02f, Mathf.Abs(size.x)), Mathf.Max(0.02f, Mathf.Abs(size.y)), Mathf.Max(0.02f, Mathf.Abs(size.z)));
        }

        /// <summary>
        /// Чаша по вершинам: в осях корня (метры, без масштаба) — низ, верх, ось, радиус по высоте. Внутрь — минус стенка.
        /// </summary>
        private static Vector3 Shift; private static float ScaleK = 1f; private static int NeckCut;
        private static bool FitBowl(Transform root, Transform bowl, out Vector3 botLocal, out float depth, out float rBot, out float rTop, out float curve)
        {
            botLocal = Vector3.zero; depth = 1f; rBot = 0.3f; rTop = 1f; curve = 1f; NeckCut = 0; Shift = Vector3.zero; ScaleK = 1f;
            MeshFilter mf = bowl != null ? bowl.GetComponent<MeshFilter>() : null;
            if (mf == null || mf.sharedMesh == null) return false;
            Vector3[] v = mf.sharedMesh.vertices;
            if (v.Length < 8) return false;
            Quaternion inv = Quaternion.Inverse(root.rotation);
            var p = new Vector3[v.Length];
            float y0 = float.MaxValue, y1 = float.MinValue;
            for (int i = 0; i < v.Length; i++)
            {
                p[i] = inv * (bowl.TransformPoint(v[i]) - root.position);       // метры, оси корня
                y0 = Mathf.Min(y0, p[i].y); y1 = Mathf.Max(y1, p[i].y);
            }
            float H = Mathf.Max(1e-3f, y1 - y0);
            // ось — центр вершин верхнего края
            Vector3 sum = Vector3.zero; int nTop = 0;
            for (int i = 0; i < p.Length; i++) if (p[i].y > y1 - H * 0.03f) { sum += p[i]; nTop++; }
            Vector3 axis = nTop > 0 ? sum / nTop : Vector3.zero;

            // КОЛЬЦА: модель лоу-поли — вершины лежат ярусами. Ярус = высота + наибольший радиус.
            var ys = new List<float>(p.Length);
            foreach (Vector3 q in p) ys.Add(q.y);
            ys.Sort();
            var ringY = new List<float>(); var ringR = new List<float>(); var ringMin = new List<float>();
            float gap = H * 0.02f;
            int start = 0;
            for (int i = 1; i <= ys.Count; i++)
            {
                if (i < ys.Count && ys[i] - ys[i - 1] <= gap) continue;
                float lo = ys[start], hi = ys[i - 1], r = 0f, rm = float.MaxValue;
                foreach (Vector3 q in p)
                    if (q.y >= lo - 1e-5f && q.y <= hi + 1e-5f)
                    {
                        float qr = new Vector2(q.x - axis.x, q.z - axis.z).magnitude;
                        r = Mathf.Max(r, qr); if (qr > 0.02f) rm = Mathf.Min(rm, qr);
                    }
                ringY.Add((lo + hi) * 0.5f); ringR.Add(r); ringMin.Add(rm < float.MaxValue ? rm : r);
                start = i;
            }
            // дно — ВЕРХНЕЕ из нижних узких колец (край дырки над затвором), край — самое высокое кольцо
            float rMin = float.MaxValue;
            foreach (float r in ringR) rMin = Mathf.Min(rMin, r);
            int floorI = 0;
            for (int i = 0; i < ringR.Count - 1; i++) { if (ringR[i] <= rMin * 1.25f) floorI = i; else break; }
            // край — ПЕРВОЕ кольцо, где воронка дошла до полной ширины (выше — вертикальный бортик; иначе изгиб считается криво)
            float rMaxAll = 0f; foreach (float r in ringR) rMaxAll = Mathf.Max(rMaxAll, r);
            int topI = ringR.Count - 1;
            for (int i = floorI + 1; i < ringR.Count; i++) if (ringR[i] >= rMaxAll * 0.97f) { topI = i; break; }
            NeckCut = floorI;
            // ОСЬ — по центру дырки (нижнее кольцо): горка у дна ровно в горловине, а не со сдвигом вбок
            {
                Vector3 fs = Vector3.zero; int fn = 0;
                float band = H * 0.02f;
                foreach (Vector3 q in p) if (Mathf.Abs(q.y - ringY[floorI]) <= band) { fs += q; fn++; }
                if (fn >= 3) axis = new Vector3(fs.x / fn, axis.y, fs.z / fn);
                // радиусы колец заново — от новой оси
                for (int ri = 0; ri < ringY.Count; ri++)
                {
                    float rmx = 0f, rmn = float.MaxValue;
                    foreach (Vector3 q in p)
                        if (Mathf.Abs(q.y - ringY[ri]) <= band)
                        {
                            float qr = new Vector2(q.x - axis.x, q.z - axis.z).magnitude;
                            rmx = Mathf.Max(rmx, qr); if (qr > 0.02f) rmn = Mathf.Min(rmn, qr);
                        }
                    if (rmx > 0f) { ringR[ri] = rmx; ringMin[ri] = rmn < float.MaxValue ? rmn : rmx; }
                }
            }
            // многогранник: середина грани ближе к оси, чем вершина (cos π/N) + запас на волны поверхности
            const float PolyK = 0.92f;
            const float wall = 0.04f;
            float fy = ringY[floorI], ty = ringY[topI];
            rBot = Mathf.Max(0.05f, ringMin[floorI] * PolyK - wall);             // край дырки — самый узкий радиус кольца
            rTop = Mathf.Max(rBot + 0.05f, ringR[topI] * PolyK - wall);
            // изгиб — по промежуточным кольцам (если есть)
            float cs = 0f; int cn = 0;
            for (int i = floorI + 1; i < topI; i++)
            {
                float t = (ringY[i] - fy) / Mathf.Max(1e-3f, ty - fy), kk = ((ringR[i] - wall) - rBot) / Mathf.Max(1e-3f, rTop - rBot);
                if (t > 0.05f && t < 0.95f && kk > 0.02f && kk < 0.98f) { cs += Mathf.Log(kk) / Mathf.Log(t); cn++; }
            }
            curve = cn > 0 ? Mathf.Clamp(cs / cn, 0.6f, 1.8f) : 1f;                // воронка почти прямая

            // сверка с отрисовкой (масштаб/сдвиг)
            Renderer rr = bowl.GetComponent<Renderer>();
            if (rr != null)
            {
                Bounds wb = rr.bounds;
                Vector3 lo = inv * (wb.min - root.position), hi = inv * (wb.max - root.position);
                float ry1 = Mathf.Max(lo.y, hi.y);
                Vector3 rc = inv * (wb.center - root.position);
                float rHalf = Mathf.Max(wb.extents.x, wb.extents.z);
                float k0 = ringR[topI] > 1e-4f ? rHalf / ringR[topI] : 1f;
                Shift = new Vector3(rc.x - axis.x, ry1 - y1, rc.z - axis.z);
                ScaleK = k0;
                if (Mathf.Abs(Shift.y) > 0.15f || Mathf.Abs(k0 - 1f) > 0.15f)       // только если отрисовка и меш правда разные
                {
                    fy = ry1 - (y1 - fy) * k0; ty = ry1 - (y1 - ty) * k0;
                    rBot = Mathf.Max(0.05f, ringMin[floorI] * k0 * PolyK - wall);
                    rTop = Mathf.Max(rBot + 0.05f, ringR[topI] * k0 * PolyK - wall);
                }
            }
            // дно чуть выше стыка воронки с горловиной: там воронка уже шире — горка у дна не торчит наружу
            float lift = Mathf.Min(0.15f, (ty - fy) * 0.06f);
            fy += lift;
            rBot = Mathf.Max(rBot, rBot + (rTop - rBot) * Mathf.Pow(Mathf.Clamp01(lift / Mathf.Max(1e-3f, ty - (fy - lift))), curve) - 0.02f);
            depth = Mathf.Max(0.1f, ty - fy - wall);
            Vector3 botM = new Vector3(axis.x, fy + wall * 0.5f, axis.z);           // метры в осях корня
            botLocal = root.InverseTransformPoint(root.position + root.rotation * botM);
            RingInfo = $"колец {ringR.Count}, дно на кольце {floorI + 1} (радиус {ringMin[floorI]:0.00} м, высота {fy:0.00} м), край на кольце {topI + 1}, изгиб {curve:0.00}";
            return true;
        }

        private static string RingInfo = "";

        /// <summary>Ножки рамы: вершины «Plane.002» на средней высоте, сгруппированные по горизонтали → столбики (оси корня, локально).</summary>
        private static List<Bounds> FrameLegs(Transform root)
        {
            var legs = new List<Bounds>();
            Transform fr = root.Find("Plane.002");
            MeshFilter mf = fr != null ? fr.GetComponent<MeshFilter>() : null;
            if (mf == null || mf.sharedMesh == null) return legs;
            Vector3[] v = mf.sharedMesh.vertices;
            var p = new Vector3[v.Length];
            float y0 = float.MaxValue, y1 = float.MinValue;
            for (int i = 0; i < v.Length; i++) { p[i] = root.InverseTransformPoint(fr.TransformPoint(v[i])); y0 = Mathf.Min(y0, p[i].y); y1 = Mathf.Max(y1, p[i].y); }
            float H = y1 - y0;
            float cell = Mathf.Max(0.15f, H * 0.08f);
            var groups = new List<Bounds>();
            foreach (Vector3 q in p)
            {
                if (q.y < y0 + H * 0.3f || q.y > y0 + H * 0.7f) continue;            // середина высоты — только ножки
                bool added = false;
                for (int g = 0; g < groups.Count; g++)
                {
                    Bounds b = groups[g];
                    Vector2 d = new Vector2(q.x - b.center.x, q.z - b.center.z);
                    if (d.magnitude <= cell) { b.Encapsulate(q); groups[g] = b; added = true; break; }
                }
                if (!added) groups.Add(new Bounds(q, Vector3.zero));
            }
            foreach (Bounds g in groups)
            {
                float th = Mathf.Max(0.06f, Mathf.Max(g.size.x, g.size.z)) + 0.04f;
                float top = y0 + H * 0.62f;                                          // выше — ножки подходят к чаше, туда не лезем
                legs.Add(new Bounds(new Vector3(g.center.x, (y0 + top) * 0.5f, g.center.z), new Vector3(th, top - y0, th)));
            }
            return legs;
        }

        private static void AddBoxLocal(Transform holder, string name, Vector3 center, Vector3 size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(holder, false);
            go.layer = holder.gameObject.layer;
            BoxCollider bc = go.AddComponent<BoxCollider>();
            // holder без масштаба относительно корня → центр/размер в осях корня
            bc.center = center; bc.size = new Vector3(Mathf.Max(0.02f, size.x), Mathf.Max(0.02f, size.y), Mathf.Max(0.02f, size.z));
        }

        /// <summary>
        /// v56: рюмка бетона из голой модели — в полноценную тару-давильню. Выдели рюмку (любую её часть) в сцене.
        /// Ставит: NetworkObject + NetworkTransform, Rigidbody (физичная, 500 кг, центр масс низко),
        /// коллайдеры по мешам (рама, чаша, затвор, основание), Cookware (тара «Рюмка бетона», 60 порц. = 3 ведра),
        /// Cookware Cavity (конус по чаше: приём, горловина, горка, жидкость, стенки), Cookware Spill, Cookware Stomp.
        /// Снимает старый Cookware Auto Setup (мешал). Жать можно повторно — пересобирает.
        /// </summary>
        [MenuItem("CatCooks/Блюда/Напитки/Морс/0. Рюмка бетона — полная настройка тары (выдели рюмку в сцене)", priority = 319)]
        public static void SetupRyumka()
        {
            var log = new StringBuilder();
            GameObject sel = Selection.activeGameObject;
            if (sel == null) { EditorUtility.DisplayDialog("Рюмка", "Выдели рюмку бетона в сцене (любую её часть) и нажми ещё раз.", "Ок"); return; }
            Transform root = FindRyumkaRoot(sel.transform);
            if (root == null) { EditorUtility.DisplayDialog("Рюмка", $"У «{sel.name}» не нашёл чашу «Circle.001» среди детей — это точно рюмка бетона?", "Ок"); return; }
            GameObject go = root.gameObject;
            Undo.RegisterFullObjectHierarchyUndo(go, "Рюмка — настройка тары");
            log.AppendLine($"Рюмка: «{go.name}»");
            if (Mathf.Abs(Vector3.Dot(root.up, Vector3.up)) < 0.98f) log.AppendLine("⚠ рюмка стоит криво — поставь ровно (чашей вверх) и нажми ещё раз, иначе полость встанет набок");

            // 1) старьё
            CookwareAutoSetup auto = go.GetComponent<CookwareAutoSetup>();
            if (auto != null) { Undo.DestroyObjectImmediate(auto); log.AppendLine("－ снят Cookware Auto Setup (старая сборка, мешала)"); }
            CarriedContainer cc = go.GetComponent<CarriedContainer>();
            if (cc != null)
            {
                var cso = new SerializedObject(cc);
                SerializedProperty cp = cso.FindProperty("_canPickup");
                if (cp != null && cp.boolValue) { cp.boolValue = false; cso.ApplyModifiedProperties(); log.AppendLine("✔ Carried Container: «брать в руки» выключено — рюмку носит кран"); }
            }

            // 1б) «Static» снять со всей рюмки: статичные меши склеиваются (static batching) и в игре стоят на месте,
            //     а тело с коллайдерами падает отдельно — «коллайдеры упали, модель висит»
            int unstatic = 0;
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (GameObjectUtility.GetStaticEditorFlags(t.gameObject) == 0) continue;
                Undo.RecordObject(t.gameObject, "Рюмка — не статичная");
                GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);
                unstatic++;
            }
            if (unstatic > 0) log.AppendLine($"✔ снят «Static» с {unstatic} объектов рюмки — иначе в игре модель стоит, а коллайдеры падают отдельно");

            // 2) сеть и физика
            if (go.GetComponent<FishNet.Object.NetworkObject>() == null) { Undo.AddComponent<FishNet.Object.NetworkObject>(go); log.AppendLine("＋ Network Object"); }
            if (go.GetComponent<FishNet.Component.Transforming.NetworkTransform>() == null) { Undo.AddComponent<FishNet.Component.Transforming.NetworkTransform>(go); log.AppendLine("＋ Network Transform"); }
            Rigidbody rb = go.GetComponent<Rigidbody>();
            if (rb == null) { rb = Undo.AddComponent<Rigidbody>(go); log.AppendLine("＋ Rigidbody"); }
            rb.isKinematic = false; rb.useGravity = true; rb.mass = 250f;          // крюк держит до 300 кг
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            rb.linearDamping = 0.2f; rb.angularDamping = 1.5f;
            log.AppendLine("✔ Rigidbody: физичная, 250 кг (центр масс низко — котами не опрокинуть; крюк берёт до 300 кг)");

            // 3) старые коллайдеры частей и корня — снять (тара — стенками полости, остальное — две коробки на корне, ниже)
            int removed = 0;
            foreach (string n in FrameParts)
            {
                Transform t = root.Find(n);
                if (t == null) continue;
                foreach (Collider c in t.GetComponents<Collider>()) { Undo.DestroyObjectImmediate(c); removed++; }
            }
            foreach (Collider c in go.GetComponents<Collider>()) if (!c.isTrigger) { Undo.DestroyObjectImmediate(c); removed++; }
            Transform oldHolder = root.Find(FrameCollName);
            if (oldHolder != null) { Undo.DestroyObjectImmediate(oldHolder.gameObject); removed++; }
            Bounds? baseB = Union(root, "Circle", "Plane.002");
            Bounds? leverB = Union(root, "Cube", "Cube.001");

            // 4) тара
            CookwareDef def = EnsureRyumkaDef(log);
            Cookware cw = go.GetComponent<Cookware>();
            if (cw == null) { cw = Undo.AddComponent<Cookware>(go); log.AppendLine("＋ Cookware"); }
            if (cw.Def != def) { cw.Def = def; log.AppendLine($"✔ Cookware → «{def.Title}», {def.Capacity} порц. (3 ведра)"); }
            var wso = new SerializedObject(cw);
            SerializedProperty cr = wso.FindProperty("_cooksRecipes"); if (cr != null) cr.boolValue = true;
            SerializedProperty ho = wso.FindProperty("_heatOn"); if (ho != null) ho.boolValue = false;
            wso.ApplyModifiedProperties();

            // 5) полость — конус ПО ЧАШЕ, без скана: дно — низ чаши (там затвор), край — верх, радиусы — по вершинам меша
            Transform bowl = root.Find("Circle.001");
            CookwareCavity cav = go.GetComponent<CookwareCavity>();
            if (cav == null) { cav = Undo.AddComponent<CookwareCavity>(go); log.AppendLine("＋ Cookware Cavity"); }
            if (!FitBowl(root, bowl, out Vector3 botLocal, out float depth, out float rBot, out float rTop, out float curve))
            { log.AppendLine("✖ не смог измерить чашу «Circle.001» — нет меша?"); DS.Done("Рюмка бетона — тара", log); return; }
            if (Mathf.Abs(Shift.y) > 0.15f || Mathf.Abs(ScaleK - 1f) > 0.15f)
                log.AppendLine($"⚠ меш чаши и её отрисовка не совпадают (сдвиг {Shift.x:0.00}/{Shift.y:0.00}/{Shift.z:0.00} м, масштаб ×{ScaleK:0.00}) — полость поставил по ОТРИСОВКЕ");
            foreach (Transform other in Object.FindObjectsByType<Transform>(FindObjectsSortMode.None))
            {
                if (other == root || other.IsChildOf(root) || other.Find("Circle.001") == null || other.Find("Plane.002") == null) continue;
                if ((other.position - root.position).magnitude < 6f)
                    log.AppendLine($"⚠ рядом ещё одна рюмка «{other.name}» ({(other.position - root.position).magnitude:0.0} м) — не её ли ты видишь? Лишнюю удали или отодвинь");
            }
            var vso = new SerializedObject(cav);
            vso.FindProperty("_shape").enumValueIndex = (int)CookwareCavity.Shape.Cone;
            vso.FindProperty("_up").enumValueIndex = (int)CookwareCavity.Up.PlusY;
            SerializedProperty br = vso.FindProperty("_bodyRenderers");
            Renderer bowlR = bowl.GetComponent<Renderer>();
            br.arraySize = bowlR != null ? 1 : 0;
            if (bowlR != null) br.GetArrayElementAtIndex(0).objectReferenceValue = bowlR;
            vso.FindProperty("_frameLocal").quaternionValue = Quaternion.identity;
            vso.FindProperty("_bottomLocal").vector3Value = botLocal;
            vso.FindProperty("_depth").floatValue = depth;
            vso.FindProperty("_bottomHalf").vector2Value = new Vector2(rBot, rBot);
            vso.FindProperty("_topHalf").vector2Value = new Vector2(rTop, rTop);
            vso.FindProperty("_topShift").vector2Value = Vector2.zero;
            vso.FindProperty("_curve").floatValue = curve;
            vso.FindProperty("_makeColliders").boolValue = true;
            vso.FindProperty("_makeHeap").boolValue = true;
            vso.FindProperty("_makeLiquid").boolValue = true;
            vso.FindProperty("_disableRootColliders").boolValue = false;     // на корне — наш «низ»
            SetIf(vso, "_wall", 0.06f);
            SetIf(vso, "_receiveLow", 0f);                                     // приём — от самого дна: горсти стопкой у дна «в таре»
            SetIf(vso, "_minWallRuntime", 0.22f);                              // в игре стенки толще наружу — лестница не проваливается
            SetBoolIf(vso, "_thickenOnlyMoving", false);
            vso.ApplyModifiedProperties();
            cav.EditorBuild();
            FitHeapAndLiquid(root, cav, log);
            BuildLadderRing(root, cav, log);
            log.AppendLine("✔ дно полости — нижнее кольцо чаши (край дырки над затвором): " + RingInfo);
            log.AppendLine($"✔ полость по чаше: глубина {depth:0.00} м, радиус {rBot:0.00} → {rTop:0.00} м, объём {cav.Volume * 1000f:0} л; приём, горловина, горка, жидкость, стенки");
            if (cw.InsideVolume == null) log.AppendLine("✖ полость не собралась — смотри Console ([Полость] …)");
            if (go.GetComponent<CookwareSpill>() == null) { Undo.AddComponent<CookwareSpill>(go); log.AppendLine("＋ Cookware Spill"); }

            // 5б) коробки на КОРНЕ: низ (не проваливаться) и рычаг/затвор
            if (baseB.HasValue)
            {
                Bounds bb = baseB.Value;
                float slab = 0.06f / Mathf.Max(1e-4f, Mathf.Abs(root.lossyScale.y));          // 6 см в мире
                AddRootBox(go, new Vector3(bb.center.x, bb.min.y + slab * 0.5f, bb.center.z), new Vector3(bb.size.x, slab, bb.size.z));
            }
            else log.AppendLine("  ? нет «Circle»/«Plane.002» — низ не поставил");
            Transform oldLever = root.Find(LeverName);
            if (oldLever != null) Undo.DestroyObjectImmediate(oldLever.gameObject);
            if (leverB.HasValue)
            {
                var lv = new GameObject(LeverName);
                Undo.RegisterCreatedObjectUndo(lv, "Рюмка — рычаг");
                lv.transform.SetParent(root, false);
                int il = LayerMask.NameToLayer("Interactable");
                lv.layer = il >= 0 ? il : go.layer;
                BoxCollider lb = lv.AddComponent<BoxCollider>();
                lb.center = leverB.Value.center; lb.size = leverB.Value.size;
                lv.AddComponent<RyumkaGateLever>();
                log.AppendLine($"✔ рычаг затвора: «{LeverName}» (коллайдер, слой {(il >= 0 ? "Interactable" : "⚠ нет слоя Interactable")}) — F переключает");
            }
            else log.AppendLine("  ? нет «Cube»/«Cube.001» — рычаг не поставил");
            RyumkaGate gate = go.GetComponent<RyumkaGate>();
            if (gate == null) { gate = Undo.AddComponent<RyumkaGate>(go); log.AppendLine("＋ Ryumka Gate — затвор: сок стекает, жмых — кувалдой"); }
            gate.EditorSetParts(root.Find("Cube"), root.Find("Cube.001"));
            // ножки рамы — столбики на корне (лестницу можно прислонить)
            List<Bounds> legs = FrameLegs(root);
            foreach (Bounds lb2 in legs) AddRootBox(go, lb2.center, lb2.size);
            log.AppendLine($"✔ коллайдеры: «низ» + ножки рамы ({legs.Count}) на корне + рычаг; сняты старые: {removed}");

            // кран: груз + стропы на 4 ушка (зона строповки — вокруг всей рюмки)
            SetupCrane(root, go, rb, log);

            // центр масс — низко (у плиты): не кувыркается от прыжков
            rb.automaticCenterOfMass = true;                                   // по коллайдерам — на оси, рюмка висит ровно

            // 5в) содержимое — честный конус по объёму (стандартная горка растекалась за стенки)
            if (go.GetComponent<CookwareConeFill>() == null) { Undo.AddComponent<CookwareConeFill>(go); log.AppendLine("＋ Cookware Cone Fill — содержимое конусом по объёму (горка и жидкость тары скрыты)"); }

            // 6) давильня
            if (go.GetComponent<CookwareStomp>() == null) { Undo.AddComponent<CookwareStomp>(go); log.AppendLine("＋ Cookware Stomp — давить клюкву прыжками"); }

            EditorUtility.SetDirty(go);
            EditorSceneManager.MarkSceneDirty(go.scene);
            if (PrefabUtility.IsPartOfPrefabInstance(go))
                log.AppendLine("\n! рюмка — копия префаба: Overrides → Apply All, если хочешь так же во всех копиях");
            log.AppendLine("\nДАЛЬШЕ: CatCooks → Морс → 2 (горсть клюквы — коробка), сохрани сцену.");
            log.AppendLine("ПРОВЕРКА: Play → Alt+J на рюмку (клюква) → прыгай / отбойник → F4: «Клюква давленая».");
            log.AppendLine("ЗАТВОР: подставь банку/ведро под низ рюмки → F по рычагу (наполовину) — течёт сок, в рюмке остаётся жмых;");
            log.AppendLine("        ещё F (открыт) → кувалдой по рюмке — жмых комом вниз (в тару под затвором или на пол). F — закрыть.");
            Debug.Log("[Морс] рюмка:\n" + log, go);
            DS.Done("Рюмка бетона — тара", log);
            Selection.activeGameObject = go;
        }

        private const string SlingWebbing = "Assets/VehicleWorkshop/Models/Winch_Ochre.mat";

        /// <summary>Рюмка — груз крана, как туша: CraneLoad + точка над чашей + стропы к 4 ушкам.</summary>
        private static void SetupCrane(Transform root, GameObject go, Rigidbody rb, StringBuilder log)
        {
            CraneLoad load = go.GetComponent<CraneLoad>();
            if (load == null) { load = Undo.AddComponent<CraneLoad>(go); log.AppendLine("＋ Crane Load — рюмку можно цеплять крюком"); }
            // раскачка: гасят ДЕМПФЕРЫ груза (вес маятник не успокаивает; Crane Load сам ставит их телу — у Rigidbody править бесполезно)
            var lso = new SerializedObject(load);
            SetIf(lso, "_linearDamping", 0.9f);
            SetIf(lso, "_angularDamping", 5f);
            lso.ApplyModifiedProperties();
            log.AppendLine("✔ раскачка на кране: гашение 0.9 / вращение 5 (Crane Load → Linear/Angular Damping)");
            var ears = new List<Vector3>();
            foreach (string n in new[] { "ushko1", "ushko2", "ushko3", "ushko4" })
            {
                Transform e = root.Find(n);
                Renderer r = e != null ? e.GetComponent<Renderer>() : null;
                if (r != null) ears.Add(r.bounds.center);
            }
            Bounds all = new Bounds(root.position, Vector3.zero);
            bool any = false;
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (!(r is MeshRenderer) || r.GetComponentInParent<CookwareLiquidVisual>() != null) continue;
                if (!any) { all = r.bounds; any = true; } else all.Encapsulate(r.bounds);
            }
            float topY = ears.Count > 0 ? ears[0].y : all.max.y;
            foreach (Vector3 e in ears) topY = Mathf.Max(topY, e.y);
            CookwareCavity cav = go.GetComponent<CookwareCavity>();
            Vector3 axisW = cav != null ? cav.BottomWorld : all.center;            // ось чаши
            Vector3 apex = new Vector3(axisW.x, topY + Mathf.Clamp(all.extents.x * 0.6f, 0.6f, 1.6f), axisW.z);

            Transform old = root.Find("Петля строп рюмки");
            if (old != null) Undo.DestroyObjectImmediate(old.gameObject);
            var pt = new GameObject("Петля строп рюмки");
            Undo.RegisterCreatedObjectUndo(pt, "Рюмка — стропы");
            pt.transform.SetParent(root, false);
            pt.transform.position = apex;
            pt.layer = go.layer;
            pt.AddComponent<SphereCollider>().isTrigger = true;
            CraneLiftPoint lp = pt.AddComponent<CraneLiftPoint>();
            lp.CaptureRadius = 1.6f;
            lp.LockRotation = false;
            lp.AnchorAtPoint = true;                                            // висит ровно по центру, без перекоса

            CCCarcassSling sling = go.GetComponent<CCCarcassSling>();
            if (sling == null) sling = Undo.AddComponent<CCCarcassSling>(go);
            sling.point = lp;
            sling.zoneCenter = pt.transform;                                    // зона — шар у петли, а не капсула на всю рюмку
            sling.zoneRadius = 1.2f;
            Material web = AssetDatabase.LoadAssetAtPath<Material>(SlingWebbing);
            if (web != null) sling.webbing = web; else log.AppendLine($"⚠ нет материала строп {SlingWebbing} — стропы будут без цвета");
            Vector3 L(Vector3 w) => root.InverseTransformPoint(w);
            if (ears.Count == 4)
            {
                sling.frontWrap = new[] { L(apex), L(ears[0]), L(ears[1]), L(apex) };
                sling.rearWrap = new[] { L(apex), L(ears[2]), L(ears[3]), L(apex) };
                log.AppendLine("✔ стропы: петля над центром чаши → 4 ушка; зона строповки — шар 1.2 м у петли; висит ровно по центру");
            }
            else
            {
                sling.frontWrap = new[] { L(apex), L(all.center + Vector3.right * all.extents.x), L(apex) };
                sling.rearWrap = new[] { L(apex), L(all.center - Vector3.right * all.extents.x), L(apex) };
                log.AppendLine("⚠ ушки ushko1–4 не найдены — стропы на края чаши");
            }
            EditorUtility.SetDirty(sling);
        }

        /// <summary>Горсть: без отскока, цепкая — не прыгает и не катается.</summary>
        private static PhysicsMaterial BerryMaterial()
        {
            const string path = "Assets/CatCooks/Food/Cookware/Berry_NoBounce.asset";
            PhysicsMaterial m = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(path);
            if (m != null) return m;
            EnsureRyumkaDef(new StringBuilder());                              // папка
            m = new PhysicsMaterial("Berry_NoBounce") { bounciness = 0f, dynamicFriction = 0.9f, staticFriction = 1f,
                bounceCombine = PhysicsMaterialCombine.Minimum, frictionCombine = PhysicsMaterialCombine.Maximum };
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        /// <summary>Горка у дна узкая — не шире воронки на этой высоте (иначе красный диск вылезает наружу).</summary>
        private static void FitHeapAndLiquid(Transform root, CookwareCavity cav, StringBuilder log)
        {
            Transform heap = root.Find("HeapAnchor");
            FoodHeapRenderer fr = heap != null ? heap.GetComponent<FoodHeapRenderer>() : null;
            if (fr == null) return;
            // горка — ТРАПЕЦИЯ по воронке: узкое дно (край дырки), расширяется кверху как стенки (Flare Top ≤ 2.5)
            float D = Vector3.Distance(cav.PointAt(0f, 0f, 0f), cav.PointAt(1f, 0f, 0f));
            float r0 = cav.HalfAt(0.02f).x * 0.8f;
            float t = 1f;
            for (int i = 1; i <= 100; i++)
            {
                float tt = i / 100f;
                if (cav.HalfAt(tt).x * 0.8f / r0 > 2.5f) { t = (i - 1) / 100f; break; }
            }
            t = Mathf.Max(0.1f, t);
            float flare = Mathf.Clamp(cav.HalfAt(t).x * 0.8f / r0, 0.5f, 2.5f);
            var so = new SerializedObject(fr);
            SerializedProperty fp = so.FindProperty("_footprint"); if (fp != null) fp.vector2Value = new Vector2(r0, r0);
            SerializedProperty fl = so.FindProperty("_flareTop"); if (fl != null) fl.floatValue = flare;
            SerializedProperty mh = so.FindProperty("_maxHeight"); if (mh != null) mh.floatValue = D * t;
            SerializedProperty ar = so.FindProperty("_aboveRim"); if (ar != null) ar.floatValue = 0f;
            SerializedProperty rc = so.FindProperty("_fillRect"); if (rc != null) rc.boolValue = false;
            so.ApplyModifiedProperties();
            // давленая и жмых — гладкой массой (завитки «фарша» торчали за стенки воронки)
            FoodHeapLook looks = CS.EnsureLooks(new StringBuilder());
            ProductDef crushed = DS.Find(M.Crushed), pulp = DS.Find(M.Pulp);
            if (pulp != null)
            {
                // жмых — бурый (кожица), не «тёмный сок»: в рюмке гуща с пятнами кожицы и семечками
                pulp.BaseColor = new Color(0.42f, 0.16f, 0.12f);
                pulp.DebrisColor = new Color(0.30f, 0.10f, 0.08f);
                EditorUtility.SetDirty(pulp);
            }
            if (looks != null)
            {
                if (crushed != null) CS.Look(looks, crushed, FoodHeapRenderer.HeapPreset.Puree, new StringBuilder());
                if (pulp != null) CS.Look(looks, pulp, FoodHeapRenderer.HeapPreset.Dollop, new StringBuilder());
                EditorUtility.SetDirty(looks);
                log.AppendLine("✔ вид: «Клюква давленая» — пюре, «Жмых» — густая масса (без завитков наружу)");
            }
            log.AppendLine($"✔ горка — по воронке: дно {r0:0.00} м, расширение ×{flare:0.0} до высоты {D * t:0.00} м (не вылезает за стенки)");
        }

        private const string LadderRingName = "LadderRing";

        /// <summary>Снаружи верхней части воронки — кольцо наклонных плит: лестница опирается на чашу.</summary>
        private static void BuildLadderRing(Transform root, CookwareCavity cav, StringBuilder log)
        {
            Transform old = root.Find(LadderRingName);
            if (old != null) Undo.DestroyObjectImmediate(old.gameObject);
            var ring = new GameObject(LadderRingName);
            Undo.RegisterCreatedObjectUndo(ring, "Рюмка — кольцо для лестницы");
            ring.transform.SetParent(root, false);
            ring.layer = root.gameObject.layer;
            const int N = 12;
            const float t0 = 0.4f, t1 = 1f, gap = 0.05f, thick = 0.12f;
            for (int i = 0; i < N; i++)
            {
                float a = (i + 0.5f) / N * Mathf.PI * 2f;
                Vector3 n = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                float r0 = cav.HalfAt(t0).x + gap + thick * 0.5f, r1 = cav.HalfAt(t1).x + gap + thick * 0.5f;
                Vector3 p0 = cav.PointAt(t0, n.x * r0, n.z * r0), p1 = cav.PointAt(t1, n.x * r1, n.z * r1);
                Vector3 slant = (p1 - p0).normalized;
                Vector3 tangent = cav.FrameWorld * new Vector3(-n.z, 0f, n.x);
                Vector3 normal = Vector3.Cross(tangent, slant).normalized;
                var seg = new GameObject("Плита " + (i + 1));
                seg.layer = ring.layer;
                seg.transform.SetParent(ring.transform, false);
                seg.transform.SetPositionAndRotation((p0 + p1) * 0.5f, Quaternion.LookRotation(normal, slant));
                BoxCollider bc = seg.AddComponent<BoxCollider>();
                Vector3 ls = seg.transform.lossyScale;
                float width = 2f * r1 * Mathf.Tan(Mathf.PI / N) * 1.08f;
                bc.size = new Vector3(width / Mathf.Abs(ls.x), Vector3.Distance(p0, p1) / Mathf.Abs(ls.y), thick / Mathf.Abs(ls.z));
            }
            log.AppendLine($"✔ снаружи верха воронки — кольцо из {N} плит: лестница опирается на чашу");
        }

        // ───────────────────────── 4. БЕТОНОМЕШАЛКА — ВАРКА ─────────────────────────

        /// <summary>
        /// v70: бетоновоз (собран через Vehicle Workshop → 03/03C) — котёл для морса: засыпка/вода через воронку (логически),
        /// уровень жижи — как в таре, нагрев ГОРЕЛКОЙ по барабану (как ковш экскаватора), барабан крутится сам при варке.
        /// </summary>
        [MenuItem("CatCooks/Блюда/Напитки/Морс/4. Бетономешалка — варка (выдели бетоновоз)", priority = 323)]
        public static void SetupMixer()
        {
            var log = new StringBuilder();
            GameObject sel = Selection.activeGameObject;
            CCConcreteTruckVehicle truck = sel != null ? sel.GetComponentInParent<CCConcreteTruckVehicle>() : null;
            if (truck == null)
            {
                EditorUtility.DisplayDialog("Бетономешалка", "Выдели бетоновоз (любую часть). Нужен бетоновоз со скриптом CC Concrete Truck Vehicle — " +
                    "если его нет, сначала CatCooks → Vehicle Workshop → «03 Create corrected concrete truck».", "Ок");
                return;
            }
            Undo.RegisterFullObjectHierarchyUndo(truck.gameObject, "Бетономешалка — варка");
            log.AppendLine($"Бетоновоз: «{truck.name}»");

            // 1) тара барабана + воронка (точка засыпки) + жёлоб — штатная настройка 03C, если чего-то нет
            if (truck.cookware == null || truck.cookware.InsideVolume == null || truck.chuteOutlet == null)
            {
                try { CCConcreteTruckRearSetup.Setup(truck); log.AppendLine("✔ 03C: тара барабана, заливная воронка, рычаги и жёлоб"); }
                catch (System.Exception e) { log.AppendLine("✖ 03C не прошла: " + e.Message); DS.Done("Бетономешалка — варка", log); return; }
            }
            Cookware cw = truck.cookware;
            if (cw == null) { log.AppendLine("✖ у бетоновоза нет тары барабана (DrumContents)"); DS.Done("Бетономешалка — варка", log); return; }
            if (cw.InsideVolume != null)
            {
                cw.InsideVolume.enabled = true; cw.InsideVolume.isTrigger = true;
            }
            log.AppendLine($"✔ тара барабана «{cw.name}»: {(cw.Def != null ? cw.Def.Title + ", " + cw.Def.Capacity + " порц." : "⚠ нет Def")}");
            log.AppendLine($"✔ точка засыпки (воронка): «{(cw.InsideVolume != null ? cw.InsideVolume.name : "—")}» — кидай/лей/струя гидранта сюда; видеть её не надо");

            // 2) нагрев горелкой — как у ковша: Cookware Heat (температура, кипение, шаг «Варить») + Surface Heat Glow по барабану
            Transform drum = null;
            foreach (Transform t in truck.GetComponentsInChildren<Transform>(true)) if (t.name == "concrete container") { drum = t; break; }
            Renderer drumR = drum != null ? drum.GetComponent<Renderer>() : null;
            if (cw.GetComponent<CookwareHeat>() == null) { Undo.AddComponent<CookwareHeat>(cw.gameObject); log.AppendLine("＋ Cookware Heat — температура, кипение, «Варить»"); }
            SurfaceHeatGlow glow = cw.GetComponent<SurfaceHeatGlow>();
            if (glow == null) { glow = Undo.AddComponent<SurfaceHeatGlow>(cw.gameObject); log.AppendLine("＋ Surface Heat Glow — барабан раскаляется от горелки"); }
            var gso = new SerializedObject(glow);
            SerializedProperty surf = gso.FindProperty("_surfaces");
            if (surf != null && drumR != null) { surf.arraySize = 1; surf.GetArrayElementAtIndex(0).objectReferenceValue = drumR; }
            SetBoolIf(gso, "_contactAll", true);
            SetIf(gso, "_fullCoverage", 0.05f);                                // пятно горелки ~5% барабана — уже полный жар (иначе не закипит)
            gso.ApplyModifiedProperties();
            if (drumR == null) log.AppendLine("⚠ не нашёл барабан «concrete container» — Surface Heat Glow найдёт меши сам");
            // меш барабана должен читаться (как у ковша — Read/Write)
            MeshFilter dmf = drum != null ? drum.GetComponent<MeshFilter>() : null;
            if (dmf != null && dmf.sharedMesh != null && !dmf.sharedMesh.isReadable)
            {
                string mp = AssetDatabase.GetAssetPath(dmf.sharedMesh);
                if (AssetImporter.GetAtPath(mp) is ModelImporter mi) { mi.isReadable = true; mi.SaveAndReimport(); log.AppendLine($"✔ Read/Write включён у модели {mp}"); }
                else log.AppendLine($"⚠ меш барабана не читается ({mp}) — включи Read/Write в импорте, иначе свечения не будет");
            }
            log.AppendLine("✔ горелкой (ручной или кровельной) по барабану — металл раскаляется, жар идёт внутрь (весь барабан касается содержимого)");

            // 3) управление: рычаг барабана (3 положения) и рычаг подачи (слив в жёлоб вкл/выкл)
            CCVehicleHelp help = truck.GetComponent<CCVehicleHelp>();
            if (help != null)
            {
                Undo.RecordObject(help, "Подсказка");
                help.text = "WASD: ехать • Space: тормоз • F: выйти • H: подсказка\n" +
                            "Снаружи F: рычаг барабана — вверх / стоп / вниз / стоп; рычаг подачи — слив в жёлоб вкл/выкл; жёлоб — повернуть.";
                EditorUtility.SetDirty(help);
            }
            log.AppendLine("✔ рычаг барабана: F — вверх (крутит) → стоп → вниз (в другую сторону) → стоп");
            log.AppendLine("✔ рычаг подачи: F — слив в жёлоб ВКЛ/ВЫКЛ в любой момент (готово или нет — льётся)");

            // 4) пена
            MixerFoam foam = cw.GetComponent<MixerFoam>();
            if (foam == null) { foam = Undo.AddComponent<MixerFoam>(cw.gameObject); log.AppendLine("＋ Mixer Foam — пена: на сильном огне растёт и убегает, убавь огонь"); }

            // 5) горловина по верху трубы «base» + зона засыпки вокруг + крышка
            Transform opening = CatCooksMorsServeSetup.SetupOpening(truck, cw, log, out float opR);
            foam.EditorSetOpening(opening, opR);
            CatCooksMorsServeSetup.EnsureLid(truck, foam, cw, opR, log);
            CatCooksMorsServeSetup.FixChuteOutlet(truck, log);

            EditorSceneManager.MarkSceneDirty(truck.gameObject.scene);
            log.AppendLine("\nПРОВЕРКА:");
            log.AppendLine("  1) жмых в воронку (лопатой или рюмкой с краном + кувалда), 2) струя гидранта в воронку — вода 1.8 ведра на 12 порц.;");
            log.AppendLine("  3) горелкой по барабану — F4 на бетономешалку: температура → КИПИТ, шаг «Варить» 20 с → «Отвар клюквенный»;");
            log.AppendLine("  4) сок + сахар в воронку, кипятить 8 с, убрать горелку → «Морс клюквенный»; 5) рычаг слива + жёлоб — разлив.");
            log.AppendLine("ПЕНА: кипит и горелка жарит без перерыва — пена растёт (подсказка над воронкой), у края — убегает (теряешь отвар). Держи горелку с перерывами.");
            log.AppendLine("КРЫШКА (на петле): F по трубе — закрыть/открыть. Закрыта — пена не убегает и куски не сыплются, но растёт давление:");
            log.AppendLine("        свист, крышка подпрыгивает, не убавил огонь — БАХ: крышку распахивает, треть фонтаном, котов отбрасывает.");
            log.AppendLine("Сохрани сцену.");
            DS.Done("Бетономешалка — варка", log);
        }

        private static Transform FindRyumkaRoot(Transform t)
        {
            for (Transform x = t; x != null; x = x.parent)
                if (x.Find("Circle.001") != null && x.Find("Plane.002") != null) return x;
            return null;
        }

        private static CookwareDef EnsureRyumkaDef(StringBuilder log)
        {
            CookwareDef d = AssetDatabase.LoadAssetAtPath<CookwareDef>(RyumkaDefPath);
            if (d != null) return d;
            string dir = System.IO.Path.GetDirectoryName(RyumkaDefPath).Replace('\\', '/');
            if (!AssetDatabase.IsValidFolder(dir))
            {
                string[] parts = dir.Split('/');
                string cur = parts[0];
                for (int i = 1; i < parts.Length; i++)
                {
                    if (!AssetDatabase.IsValidFolder(cur + "/" + parts[i])) AssetDatabase.CreateFolder(cur, parts[i]);
                    cur += "/" + parts[i];
                }
            }
            d = ScriptableObject.CreateInstance<CookwareDef>();
            d.Title = "Рюмка бетона"; d.Kind = CookwareKind.Storage; d.Capacity = 3 * FoodUnits.Bucket;
            d.HeatProcess = FoodProcess.None; d.NeedsHeatSource = true; d.Absorbs = true; d.BlendsColor = true;
            AssetDatabase.CreateAsset(d, RyumkaDefPath);
            AssetDatabase.SaveAssets();
            log.AppendLine($"＋ тара {RyumkaDefPath}: «Рюмка бетона», 3 ведра, не греет");
            return d;
        }

        // ───────────────────────── 2. РЮМКА-ДАВИЛЬНЯ ─────────────────────────

        [MenuItem("CatCooks/Блюда/Напитки/Морс/2. Рюмка-давильня + горсть клюквы (выдели рюмку в сцене)", priority = 321)]
        public static void SetupStompVat()
        {
            var log = new StringBuilder();
            // 1) горсть клюквы: коробка вместо шара, гасим кувырки, сплющивание при давке
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(CatCooksCranberrySetup.PrefabPath);
            if (prefab == null) log.AppendLine($"✖ нет префаба клюквы ({CatCooksCranberrySetup.PrefabPath}) — «Доставка → 5»");
            else
            {
                string path = AssetDatabase.GetAssetPath(prefab);
                GameObject root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    MeshFilter mf = root.GetComponentInChildren<MeshFilter>();
                    Bounds mb = mf != null && mf.sharedMesh != null ? mf.sharedMesh.bounds : new Bounds(new Vector3(0f, 0.16f, 0f), Vector3.one * 0.4f);
                    foreach (SphereCollider sc in root.GetComponentsInChildren<SphereCollider>(true)) Object.DestroyImmediate(sc);
                    foreach (CapsuleCollider cc in root.GetComponentsInChildren<CapsuleCollider>(true)) Object.DestroyImmediate(cc);
                    BoxCollider box = root.GetComponent<BoxCollider>();
                    if (box == null) box = root.AddComponent<BoxCollider>();
                    if (mf != null && mf.transform != root.transform)
                    {
                        // меш на дочернем — коробку считаем в координатах корня
                        Bounds wb = mf.GetComponent<Renderer>() != null ? mf.GetComponent<Renderer>().bounds : new Bounds(root.transform.position, Vector3.one * 0.4f);
                        box.center = root.transform.InverseTransformPoint(wb.center);
                        Vector3 sz = root.transform.InverseTransformVector(wb.size);
                        box.size = new Vector3(Mathf.Abs(sz.x), Mathf.Abs(sz.y), Mathf.Abs(sz.z));
                    }
                    else { box.center = mb.center; box.size = mb.size; }
                    // v63: коробка чуть меньше горсти (снизу) — ягоды ложатся, утопая в давленой, а не висят над ней
                    Vector3 bs = box.size;
                    box.center += new Vector3(0f, bs.y * 0.15f, 0f);
                    box.size = new Vector3(bs.x * 0.85f, bs.y * 0.7f, bs.z * 0.85f);
                    box.sharedMaterial = BerryMaterial();
                    Rigidbody rb = root.GetComponent<Rigidbody>();
                    if (rb != null)
                    {
                        rb.linearDamping = 1.5f; rb.angularDamping = 4f;
                        rb.interpolation = RigidbodyInterpolation.Interpolate;
                        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
                    }
                    if (root.GetComponent<BerryHandfulLook>() == null) root.AddComponent<BerryHandfulLook>();
                    PrefabUtility.SaveAsPrefabAsset(root, path);
                    log.AppendLine($"✔ горсть клюквы: коробка {box.size.x:0.00}×{box.size.y:0.00}×{box.size.z:0.00} (чуть меньше — утопает в давленой), без отскока, гашение кувырков, сплющивается при давке");
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }
            }

            // 2) рюмка: давильня
            GameObject sel = Selection.activeGameObject;
            Cookware cw = sel != null ? sel.GetComponentInParent<Cookware>() : null;
            if (cw == null) log.AppendLine("\n⚠ рюмка не выделена (нужен объект с Cookware) — выдели «рюмка бетона» в сцене и нажми ещё раз");
            else
            {
                if (cw.GetComponent<CookwareStomp>() == null) { Undo.AddComponent<CookwareStomp>(cw.gameObject); log.AppendLine($"\n＋ «{cw.name}»: Cookware Stomp — давить клюкву прыжками"); }
                else log.AppendLine($"\n✔ «{cw.name}»: Cookware Stomp уже есть");
                if (cw.InsideVolume == null) log.AppendLine("⚠ у тары нет полости (Inside Volume) — прыжки считаются по габаритам модели");
                EditorSceneManager.MarkSceneDirty(cw.gameObject.scene);
                PrefabUtility.RecordPrefabInstancePropertyModifications(cw);
            }
            log.AppendLine("\nКАК ИГРАЕТСЯ:");
            log.AppendLine("  • горсти клюквы в любой таре лежат ягодами (не превращаются в жижу);");
            log.AppendLine("  • запрыгни в рюмку и прыгай (пробел): приземление давит 1 порцию из ближайшей горсти, горсть сплющивается, брызги;");
            log.AppendLine("  • 3+ прыжка в ровный ритм (неважно кто) — по 2 порции, «В РИТМ ×N»; двое приземлились разом — «В УНИСОН», каждому +1;");
            log.AppendLine("  • отбойником носиком в тару — 2 порции в секунду;");
            log.AppendLine("  • в таре прибывает «Клюква давленая». Слить сок — этап 3 (затвор).");
            log.AppendLine("ОТЛАДКА: Alt+J на рюмку — 12 порций клюквы горстями (с уровня или из ящиков). Сохрани сцену.");
            DS.Done("Морс — рюмка-давильня", log);
        }
    }
}
#endif
