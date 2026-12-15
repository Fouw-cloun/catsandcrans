#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using CatCooks.Food.Supply;
using FishNet.Object;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using DS = CatCooks.Food.CatCooksDessertSetup;
using SH = CatCooks.Food.CookRecipeBook.Shashlik;

namespace CatCooks.Food
{
    /// <summary>
    /// v155: ШАШЛЫК → 5. ШАМПУРЫ-АРМАТУРА И СТОЙКА (набор 1, шаг 2 — нанизать).
    ///
    ///   • Префаб шампура Shashlik_Shampur: ребристая арматура с загнутой ручкой и острым концом, длина — под SH.SkewerPieces (3)
    ///     куска мяса ТВОЕГО размера (берётся с префаба Shashlik_Kubik, вместе с его Model → Scale). Компонент ShashlikSkewer.
    ///   • В сцену — «Стойка с арматурой»: полка, на ней 8 шампуров; взял — через 1,5 с кладётся новый (за день до 48 шт.).
    ///     Стойка ставится туда, куда смотрит окно Scene; уже есть в сцене — обновляется на месте.
    ///   • Обновляет сетевые префабы FishNet (шампур спавнит стойка).
    /// Нужны «Шашлык → 1» и «→ 2» (продукты, кусок под шампур).
    /// </summary>
    public static class CatCooksShashlikSkewers
    {
        private const string Root = "Assets/CatCooks/Shashlik";
        private const string ChunkPath = "Assets/CatCooks/Supply/Products/Shashlik_Kubik.prefab";
        public const string SkewerPath = Root + "/Shashlik_Shampur.prefab";
        public const int RackSlots = 8, RackMaxTotal = 48;

        [MenuItem("CatCooks/Блюда/Гриль/Шашлык/5. Шампуры-арматура и стойка в сцену (нанизать)", priority = 344)]
        public static void Menu()
        {
            var log = new StringBuilder("ШАШЛЫК → 5. Шампуры-арматура\n");
            GameObject chunk = AssetDatabase.LoadAssetAtPath<GameObject>(ChunkPath);
            if (chunk == null) { log.AppendLine($"✖ нет куска под шампур ({ChunkPath}) — сначала Шашлык → 2"); DS.Done("Шашлык — шампуры", log); return; }
            Dir(Root);

            // ── кусок: меш, материалы, масштаб (как ты оставил в префабе) ──
            MeshFilter cmf = chunk.GetComponentInChildren<MeshFilter>(true);
            MeshRenderer cmr = cmf != null ? cmf.GetComponent<MeshRenderer>() : null;
            if (cmf == null || cmf.sharedMesh == null || cmr == null) { log.AppendLine("✖ у куска под шампур нет меша — Шашлык → 2"); DS.Done("Шашлык — шампуры", log); return; }
            Vector3 pieceScale = cmf.transform.lossyScale;                                  // у префаба-ассета lossy = корень × Model
            Vector3 cs = SupplyDelivery.MeasurePrefab(chunk);
            float c = Mathf.Max(cs.x, Mathf.Max(cs.y, cs.z));                               // ребро куска, м
            log.AppendLine($"  кусок под шампур: {cs.x:0.00}×{cs.y:0.00}×{cs.z:0.00} м (толщина вдоль шампура {cs.x:0.00})");

            // ── размеры шампура от куска ──
            // v157: кусок — ломоть (толщина по оси X — вдоль шампура), шаг — по толщине, а не по самой большой стороне
            float thick = Mathf.Max(0.05f, cs.x);
            int n = SH.SkewerPieces;
            float handle = 0.8f * c, step = 1.12f * thick + 0.02f, firstAt = handle + 0.6f * thick + 0.05f;
            float tip = 0.5f * c;
            float L = firstAt + (n - 1) * step + 0.6f * thick + tip;
            float r = Mathf.Clamp(c * 0.05f, 0.012f, 0.09f);

            GameObject skewer = SkewerPrefab(L, r, c, handle, cmf.sharedMesh, cmr.sharedMaterials, pieceScale, firstAt, step, n, log);
            if (skewer == null) { DS.Done("Шашлык — шампуры", log); return; }

            // ── стойка в сцене ──
            Rack(skewer.GetComponent<NetworkObject>(), L, r, c, log);

            log.AppendLine();
            CatCooksShashlikMeat.RefreshNetworkPrefabs(log);
            log.AppendLine("\nКАК ИГРАТЬ: F по шампуру на стойке — взять. ЛКМ по ведру с «Шашлык маринованный» — нанизать кусок (3 на шампур).");
            log.AppendLine("  ЛКМ по отпиленному куску мяса — нанизать его. ПКМ по таре — снять последний кусок обратно.");
            log.AppendLine("  Без маринада / рано снятый / перемаринованный кусок тоже нанизывается, но потолок оценки ниже (5/4/3/2★).");
            log.AppendLine("СОХРАНИ СЦЕНУ (стойка — сетевой объект сцены).");
            DS.Done("Шашлык — шампуры", log);
        }

        // ───────────────────────── шампур ─────────────────────────

        private static GameObject SkewerPrefab(float L, float r, float c, float handle, Mesh pieceMesh, Material[] pieceMats, Vector3 pieceScale,
                                               float firstAt, float step, int n, StringBuilder log)
        {
            Mesh m = SaveMesh(RebarMesh(L, r, c), "Shashlik_Shampur_Rebar", log);
            Material mat = DS.PlateMat(log);
            var go = new GameObject("Shashlik_Shampur");
            try
            {
                int layer = LayerMask.NameToLayer("Interactable");
                var rod = new GameObject("Rod");
                rod.transform.SetParent(go.transform, false);
                rod.AddComponent<MeshFilter>().sharedMesh = m;
                rod.AddComponent<MeshRenderer>().sharedMaterial = mat;
                // коллайдер — по стержню (чуть толще, чтобы не проваливался)
                BoxCollider bc = go.AddComponent<BoxCollider>();
                float thick = Mathf.Max(r * 3f, 0.05f);
                bc.center = new Vector3(L * 0.5f, 0f, 0f);
                bc.size = new Vector3(L, thick, thick);
                Rigidbody rb = go.AddComponent<Rigidbody>();
                rb.mass = Mathf.Clamp(L * 2f, 1f, 12f);
                rb.interpolation = RigidbodyInterpolation.Interpolate;
                rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                rb.angularDamping = 2f;
                DS.AddByName(go, "NetworkObject", log);
                DS.AddByName(go, "NetworkTransform", log);
                ShashlikSkewer sk = go.AddComponent<ShashlikSkewer>();
                sk.EditorSetup(pieceMesh, pieceMats, pieceScale, firstAt, step, n);
                // в руке: ручка в лапе, остриё — вперёд (ось X шампура → вперёд)
                var so = new SerializedObject(sk);
                SerializedProperty e = so.FindProperty("_holdEulerOffset"), p = so.FindProperty("_holdPositionOffset");
                if (e != null) e.vector3Value = new Vector3(0f, -90f, 0f);
                if (p != null) p.vector3Value = new Vector3(0f, 0f, -handle * 0.5f);
                so.ApplyModifiedPropertiesWithoutUndo();
                if (layer >= 0) foreach (Transform t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;

                GameObject saved = PrefabUtility.SaveAsPrefabAsset(go, SkewerPath, out bool ok);
                if (!ok || saved == null) { log.AppendLine($"✖ шампур не сохранился: {SkewerPath}"); return null; }
                CatCooksShashlikMeat.SetHash(saved, log);
                log.AppendLine($"✔ {SkewerPath} — арматура {L:0.00} м, ⌀{r * 2f * 100f:0} см, на {n} куска (шаг {step:0.00} м)");
                return saved;
            }
            finally { Object.DestroyImmediate(go); }
        }

        /// <summary>Ребристая арматура вдоль +X: загнутая ручка-кольцо у 0, острый конец у L. Цвет — в вершинах (ржавая сталь).</summary>
        private static Mesh RebarMesh(float L, float r, float c)
        {
            var b = new Mb();
            Color steel = new Color(0.45f, 0.40f, 0.37f), rust = new Color(0.55f, 0.33f, 0.20f), dark = new Color(0.30f, 0.28f, 0.27f);
            float tip = 0.55f * c;
            b.Tube(new Vector3(0f, 0f, 0f), new Vector3(L - tip, 0f, 0f), r, steel);
            b.Cone(new Vector3(L - tip, 0f, 0f), new Vector3(L, 0f, 0f), r, rust);
            // рёбра арматуры: кольца через ~6 радиусов
            float rib = Mathf.Max(r * 6f, 0.03f);
            for (float x = rib; x < L - tip - rib * 0.5f; x += rib)
                b.Tube(new Vector3(x - r * 0.3f, 0f, 0f), new Vector3(x + r * 0.3f, 0f, 0f), r * 1.28f, dark);
            // ручка — загнутое кольцо (8 отрезков) в плоскости XZ у начала
            float R = Mathf.Max(0.18f * c, r * 4f);
            Vector3 centre = new Vector3(-R, 0f, 0f);
            Vector3 prev = centre + new Vector3(R, 0f, 0f);
            for (int i = 1; i <= 10; i++)
            {
                float a = i / 10f * Mathf.PI * 2f * 0.9f;
                Vector3 pt = centre + new Vector3(Mathf.Cos(a) * R, 0f, Mathf.Sin(a) * R);
                b.Tube(prev, pt, r, rust);
                prev = pt;
            }
            return b.Build("Shashlik_Shampur_Rebar");
        }

        // ───────────────────────── стойка ─────────────────────────

        private static void Rack(NetworkObject skewer, float L, float r, float c, StringBuilder log)
        {
            ShashlikSkewerRack rack = Object.FindFirstObjectByType<ShashlikSkewerRack>(FindObjectsInactive.Include);
            bool fresh = rack == null;
            GameObject go;
            if (fresh)
            {
                go = new GameObject("Стойка с арматурой (шампуры)");
                Undo.RegisterCreatedObjectUndo(go, "Стойка с арматурой");
                go.transform.position = SceneView.lastActiveSceneView != null ? SceneView.lastActiveSceneView.pivot : Vector3.zero;
            }
            else go = rack.gameObject;

            // размеры: полка короче шампура (концы свисают), места поперёк
            float slotStep = Mathf.Max(r * 7f, 0.1f);
            float shelfW = L * 0.7f, shelfD = RackSlots * slotStep + 0.12f, shelfH = 1.0f, board = 0.05f;
            // модель — пересобрать
            for (int i = go.transform.childCount - 1; i >= 0; i--)
            {
                Transform ch = go.transform.GetChild(i);
                if (ch.name == "RackModel") Object.DestroyImmediate(ch.gameObject);
            }
            foreach (Collider col in go.GetComponents<Collider>()) Object.DestroyImmediate(col);

            var b = new Mb();
            Color wood = new Color(0.66f, 0.47f, 0.29f), woodDark = new Color(0.45f, 0.31f, 0.19f), yellow = new Color(0.98f, 0.76f, 0.1f);
            float lx = shelfW * 0.5f - 0.06f, lz = shelfD * 0.5f - 0.04f;
            foreach (float sx in new[] { -1f, 1f })
            {
                // козлы: две ноги и перекладина с каждой стороны
                b.Box(new Vector3(sx * lx, shelfH * 0.5f, -lz), new Vector3(0.06f, shelfH, 0.06f), woodDark);
                b.Box(new Vector3(sx * lx, shelfH * 0.5f, lz), new Vector3(0.06f, shelfH, 0.06f), woodDark);
                b.Box(new Vector3(sx * lx, shelfH * 0.35f, 0f), new Vector3(0.05f, 0.05f, shelfD - 0.08f), woodDark);
            }
            b.Box(new Vector3(0f, shelfH - board * 0.5f, 0f), new Vector3(shelfW, board, shelfD), wood);                   // полка
            b.Box(new Vector3(0f, shelfH + 0.03f, -shelfD * 0.5f + 0.02f), new Vector3(shelfW, 0.06f, 0.04f), yellow);   // бортики
            b.Box(new Vector3(0f, shelfH + 0.03f, shelfD * 0.5f - 0.02f), new Vector3(shelfW, 0.06f, 0.04f), yellow);
            Mesh m = SaveMesh(b.Build("Shashlik_Rack"), "Shashlik_Rack", log);
            var model = new GameObject("RackModel");
            model.transform.SetParent(go.transform, false);
            model.AddComponent<MeshFilter>().sharedMesh = m;
            model.AddComponent<MeshRenderer>().sharedMaterial = DS.PlateMat(log);

            BoxCollider top = go.AddComponent<BoxCollider>();
            top.center = new Vector3(0f, shelfH - board * 0.5f, 0f); top.size = new Vector3(shelfW, board, shelfD);
            foreach (float sz in new[] { -1f, 1f })
            {
                BoxCollider lip = go.AddComponent<BoxCollider>();
                lip.center = new Vector3(0f, shelfH + 0.03f, sz * (shelfD * 0.5f - 0.02f)); lip.size = new Vector3(shelfW, 0.06f, 0.04f);
            }
            foreach (float sx in new[] { -1f, 1f })
            {
                BoxCollider leg = go.AddComponent<BoxCollider>();
                leg.center = new Vector3(sx * lx, shelfH * 0.5f, 0f); leg.size = new Vector3(0.06f, shelfH, shelfD - 0.02f);
            }

            DS.AddByName(go, "NetworkObject", log);
            rack = go.GetComponent<ShashlikSkewerRack>();
            if (rack == null) rack = Undo.AddComponent<ShashlikSkewerRack>(go);
            // шампур кладётся корнем (ручкой) на -L/2 — лежит по центру полки, вдоль X
            Vector3 start = new Vector3(-L * 0.5f, shelfH + r + 0.02f, -shelfD * 0.5f + 0.06f + slotStep * 0.5f);
            rack.EditorSetup(skewer, RackSlots, start, new Vector3(0f, 0f, slotStep), RackMaxTotal);
            int lay = LayerMask.NameToLayer("Interactable");
            if (lay >= 0) foreach (Transform t in go.GetComponentsInChildren<Transform>(true)) if (t.gameObject.layer == 0) t.gameObject.layer = lay;

            EditorUtility.SetDirty(go);
            EditorSceneManager.MarkSceneDirty(go.scene);
            Selection.activeGameObject = go;
            log.AppendLine($"{(fresh ? "＋" : "✔")} стойка «{go.name}» в сцене: полка {shelfW:0.0}×{shelfD:0.0} м на высоте {shelfH:0.0} м, " +
                           $"{RackSlots} шампуров на полке, за день до {RackMaxTotal} (40 котов + запас). Двигай/поворачивай как удобно.");
        }

        // ───────────────────────── меш ─────────────────────────

        /// <summary>Простой сборщик меша с цветом в вершинах: коробки, трубы, конусы.</summary>
        private sealed class Mb
        {
            private readonly List<Vector3> _v = new List<Vector3>();
            private readonly List<Vector3> _n = new List<Vector3>();
            private readonly List<Color> _c = new List<Color>();
            private readonly List<int> _t = new List<int>();

            public void Box(Vector3 center, Vector3 size, Color col)
            {
                Vector3 h = size * 0.5f;
                Vector3[] dirs = { Vector3.up, Vector3.down, Vector3.right, Vector3.left, Vector3.forward, Vector3.back };
                foreach (Vector3 d in dirs)
                {
                    Vector3 a = Mathf.Abs(d.y) > 0.5f ? Vector3.right : Vector3.up;
                    Vector3 u = Vector3.Cross(d, a).normalized, w = Vector3.Cross(d, u);
                    int i0 = _v.Count;
                    for (int k = 0; k < 4; k++)
                    {
                        float su = (k == 0 || k == 3) ? -1f : 1f, sw = k < 2 ? -1f : 1f;
                        Vector3 p = Vector3.Scale(d + u * su + w * sw, h);
                        _v.Add(center + p); _n.Add(d); _c.Add(col);
                    }
                    Quad(i0, d);
                }
            }

            /// <summary>Труба от a до b радиусом r (8 граней, с торцами).</summary>
            public void Tube(Vector3 a, Vector3 b, float r, Color col) => Frustum(a, b, r, r, col);

            /// <summary>Конус: у a радиус r, у b — точка.</summary>
            public void Cone(Vector3 a, Vector3 b, float r, Color col) => Frustum(a, b, r, 0.0005f, col);

            private void Frustum(Vector3 a, Vector3 b, float ra, float rb, Color col)
            {
                const int seg = 8;
                Vector3 ax = b - a;
                if (ax.sqrMagnitude < 1e-8f) return;
                Vector3 dir = ax.normalized;
                Vector3 u = Vector3.Cross(dir, Mathf.Abs(dir.y) > 0.9f ? Vector3.right : Vector3.up).normalized, w = Vector3.Cross(dir, u);
                int i0 = _v.Count;
                for (int k = 0; k <= seg; k++)
                {
                    float t = k / (float)seg * Mathf.PI * 2f;
                    Vector3 rad = u * Mathf.Cos(t) + w * Mathf.Sin(t);
                    _v.Add(a + rad * ra); _n.Add(rad); _c.Add(col);
                    _v.Add(b + rad * rb); _n.Add(rad); _c.Add(col);
                }
                for (int k = 0; k < seg; k++)
                {
                    int p = i0 + k * 2;
                    Tri(p, p + 1, p + 2, a, b); Tri(p + 2, p + 1, p + 3, a, b);
                }
                // торцы
                Cap(a, -dir, u, w, ra, col);
                if (rb > 0.001f) Cap(b, dir, u, w, rb, col);
            }

            private void Cap(Vector3 c, Vector3 nrm, Vector3 u, Vector3 w, float r, Color col)
            {
                const int seg = 8;
                int i0 = _v.Count;
                _v.Add(c); _n.Add(nrm); _c.Add(col);
                for (int k = 0; k <= seg; k++)
                {
                    float t = k / (float)seg * Mathf.PI * 2f;
                    _v.Add(c + (u * Mathf.Cos(t) + w * Mathf.Sin(t)) * r); _n.Add(nrm); _c.Add(col);
                }
                for (int k = 0; k < seg; k++) Oriented(i0, i0 + 1 + k, i0 + 2 + k, nrm);
            }

            private void Quad(int i0, Vector3 nrm)
            {
                Oriented(i0, i0 + 1, i0 + 2, nrm);
                Oriented(i0, i0 + 2, i0 + 3, nrm);
            }

            /// <summary>Боковой треугольник трубы — наружу от оси a–b.</summary>
            private void Tri(int i, int j, int k, Vector3 a, Vector3 b)
            {
                Vector3 mid = (_v[i] + _v[j] + _v[k]) / 3f;
                Vector3 ab = b - a;
                Vector3 onAxis = a + ab * Mathf.Clamp01(Vector3.Dot(mid - a, ab) / Mathf.Max(1e-8f, ab.sqrMagnitude));
                Oriented(i, j, k, mid - onAxis);
            }

            /// <summary>Треугольник, развёрнутый наружу (по нормали out).</summary>
            private void Oriented(int i, int j, int k, Vector3 outward)
            {
                Vector3 cr = Vector3.Cross(_v[j] - _v[i], _v[k] - _v[i]);
                if (Vector3.Dot(cr, outward) < 0f) { _t.Add(i); _t.Add(k); _t.Add(j); }
                else { _t.Add(i); _t.Add(j); _t.Add(k); }
            }

            public Mesh Build(string name)
            {
                var m = new Mesh { name = name };
                if (_v.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                m.SetVertices(_v); m.SetNormals(_n); m.SetColors(_c); m.SetTriangles(_t, 0);
                m.RecalculateBounds();
                return m;
            }
        }

        /// <summary>v156: меш в папку шашлыка; есть — геометрия переписывается на месте (ссылки целы, форма точно новая).</summary>
        private static Mesh SaveMesh(Mesh m, string name, StringBuilder log)
        {
            string path = Root + "/" + name + ".asset";
            m.name = name;
            Mesh have = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (have == null) { AssetDatabase.CreateAsset(m, path); log.AppendLine($"  ＋ меш {path}"); return m; }
            have.Clear();
            have.indexFormat = m.indexFormat;
            have.SetVertices(m.vertices);
            have.SetNormals(m.normals);
            have.SetColors(m.colors);
            have.subMeshCount = m.subMeshCount;
            for (int sub = 0; sub < m.subMeshCount; sub++) have.SetTriangles(m.GetTriangles(sub), sub);
            have.RecalculateBounds();
            Object.DestroyImmediate(m);
            EditorUtility.SetDirty(have);
            log.AppendLine($"  ✔ меш {path} обновлён");
            return have;
        }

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
