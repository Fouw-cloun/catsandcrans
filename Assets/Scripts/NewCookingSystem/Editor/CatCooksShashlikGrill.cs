#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using CatCooks.Food.Tools;
using FishNet.Object;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using DS = CatCooks.Food.CatCooksDessertSetup;

namespace CatCooks.Food
{
    /// <summary>
    /// v171: ШАШЛЫК → 7. РАМА ДЛЯ ШАМПУРОВ НА КОСТЁР (жарка) + снятие на тарелку.
    ///
    ///   • Рама из арматуры (ShashlikGrillRack): квадратная, две зоны по 3 шампура (ручки снаружи, остриё к середине),
    ///     в каждой ложбинке — упоры, чтобы шампур не катился. Ставится на колонны костра (BonfirePit в сцене —
    ///     ближайший к окну Scene): размер — по шампуру, длинные нижние прутья лежат на колоннах.
    ///     Уже есть в сцене — пересобирается на месте.
    ///   • Шампуру (Shashlik_Shampur) — запасные префабы куска мяса и кольца лука: ими куски падают на тарелку,
    ///     если шампур нанизан не из лежащих кусков. После «Шашлык → 5» (пересборки шампура) — нажать 7 ещё раз.
    /// Нужны «Шашлык → 2» (кусок) и «→ 5» (шампур). СОХРАНИ СЦЕНУ (рама — сетевой объект сцены).
    /// </summary>
    public static class CatCooksShashlikGrill
    {
        private const string Root = "Assets/CatCooks/Shashlik";
        private const string ChunkPath = "Assets/CatCooks/Supply/Products/Shashlik_Kubik.prefab";
        private const string OnionPath = "Assets/Scripts/NewCookingSystem/baseproductprefabs/Luk_bez_strelki.prefab";
        private const string RackName = "Рама для шампуров (на костёр)";
        private const int PerZone = 3;

        [MenuItem("CatCooks/Блюда/Гриль/Шашлык/7. Рама для шампуров на костёр (жарка) и снятие на тарелку", priority = 347)]
        public static void Menu()
        {
            var log = new StringBuilder("ШАШЛЫК → 7. Рама на костёр\n");
            GameObject skPf = AssetDatabase.LoadAssetAtPath<GameObject>(CatCooksShashlikSkewers.SkewerPath);
            ShashlikSkewer sk = skPf != null ? skPf.GetComponent<ShashlikSkewer>() : null;
            if (sk == null) { log.AppendLine($"✖ нет шампура {CatCooksShashlikSkewers.SkewerPath} — сначала Шашлык → 5"); DS.Done("Шашлык — рама", log); return; }

            // ── шампур: размеры ──
            BoxCollider sbc = skPf.GetComponent<BoxCollider>();
            float L = sbc != null ? sbc.size.x : 1.2f;
            float rodR = sbc != null ? Mathf.Clamp(sbc.size.y / 3f, 0.008f, 0.06f) : 0.02f;
            var sso = new SerializedObject(sk);
            int n = sso.FindProperty("_maxPieces") != null ? sso.FindProperty("_maxPieces").intValue : 3;
            float firstAt = sk.EditorFirstAt, step = sk.EditorStep;
            float mr = 0.12f;
            if (sk.EditorPieceMesh != null)
            {
                Vector3 e = Vector3.Scale(sk.EditorPieceMesh.bounds.extents, sk.EditorPieceScale);
                mr = Mathf.Max(0.04f, Mathf.Max(Mathf.Abs(e.y), Mathf.Abs(e.z)));
            }
            log.AppendLine($"  шампур: длина {L:0.00} м, ⌀{rodR * 200f:0} см, мяса {n} шт. (шаг {step:0.00} м), кусок ⌀{mr * 2f:0.00} м");

            // ── шампуру: префабы куска и кольца — для тарелки ──
            ServePrefabs(skPf, sk, log);

            // ── костёр в сцене ──
            BonfirePit pit = NearestPit();
            Transform dock = null;
            float colX = 0f, colZ = 0f, colW = 0f, colTop = float.NaN;
            if (pit != null)
            {
                CookwareDock cd = pit.PotDock != null ? pit.PotDock : pit.GetComponentInChildren<CookwareDock>(true);
                dock = cd != null ? cd.transform : pit.transform;
                Columns(pit, out colX, out colZ, out colW, out colTop, log);
            }
            else log.AppendLine("⚠ в сцене нет костра (Bonfire Pit) — рама встанет у окна Scene, поставишь руками (отпустишь у костра — встанет сама)");

            // ── геометрия рамы (локально: корень — низ рамы, Y вверх, зоны по Z) ──
            float rootZ = L + 0.02f;                                         // ручка (X шампура = 0) — здесь; остриё — у середины
            float xOut = Mathf.Max(0.02f, firstAt - step * 0.5f - 0.04f);     // упор у ручки
            float xIn = Mathf.Min(L - 0.03f, firstAt + (n - 0.5f) * step + 0.03f);   // упор за последним куском
            float zOut = rootZ - xOut, zIn = Mathf.Max(0.03f, rootZ - xIn);
            float rb = Mathf.Clamp(rodR * 1.5f, 0.012f, 0.045f);              // прут рамы
            bool cols = !float.IsNaN(colTop) && colX > 0.05f && colZ > 0.05f;
            // шампуры — поровну по всей ширине между колоннами (рама квадратная, как на рисунке); тесно — не меньше куска с запасом
            float W = Mathf.Max(PerZone * Mathf.Max(mr * 2.6f, 0.14f), cols ? 2f * colX : 0f);
            float slotStep = W / PerZone;
            float zc = cols ? colZ : zOut;                                   // нижние прутья — по колоннам
            float xRail = cols ? Mathf.Max(colX + colW * 0.5f, W * 0.5f + 0.1f) : W * 0.5f + 0.1f;
            // ярусы: 0 — прутья на колоннах (вдоль X), 1 — боковины (вдоль Z), 2 — перекладины-упоры (вдоль X)
            float y0 = rb, y1 = 3f * rb, y2 = 5f * rb;
            float axisY = y2 + rb + rodR;
            float lift = 0f;
            // мясо висит вокруг шампура — не должно задевать нижние прутья, если они под мясом
            bool railUnderMeat = zc < zOut - 0.02f && zc > zIn + 0.02f;
            if (railUnderMeat && axisY - mr < 2f * rb + 0.03f) lift = 2f * rb + 0.03f - (axisY - mr);
            y1 += lift; y2 += lift; axisY += lift;
            float zSide = Mathf.Max(zc, zOut) + rb;
            log.AppendLine($"  рама: {W:0.00} × {2f * zSide:0.00} м, две зоны по {PerZone} шампура, ось шампуров на {axisY:0.00} м над колоннами" +
                           (lift > 0f ? $" (поднята на {lift:0.00} м — мясо не цепляет прутья)" : ""));

            // ── меш ──
            var b = new Mb();
            Color steel = new Color(0.45f, 0.40f, 0.37f), rust = new Color(0.55f, 0.33f, 0.20f), dark = new Color(0.30f, 0.28f, 0.27f);
            var boxes = new List<(Vector3 c, Vector3 s)>();
            void Rod(Vector3 a, Vector3 c2, float r, Color col, bool collide)
            {
                b.Tube(a, c2, r, col);
                // рёбра арматуры
                Vector3 d = c2 - a; float len = d.magnitude; Vector3 dn = d / Mathf.Max(1e-5f, len);
                float rib = Mathf.Max(r * 6f, 0.04f);
                for (float t = rib; t < len - rib * 0.5f; t += rib) b.Tube(a + dn * (t - r * 0.3f), a + dn * (t + r * 0.3f), r * 1.25f, dark);
                if (collide)
                {
                    Vector3 mid = (a + c2) * 0.5f;
                    Vector3 sz = new Vector3(Mathf.Abs(d.x) + 2f * r, Mathf.Abs(d.y) + 2f * r, Mathf.Abs(d.z) + 2f * r);
                    boxes.Add((mid, sz));
                }
            }
            foreach (float sz in new[] { -1f, 1f })
            {
                Rod(new Vector3(-xRail, y0, sz * zc), new Vector3(xRail, y0, sz * zc), rb, rust, true);                    // 0: на колоннах
                Rod(new Vector3(sz * W * 0.5f, y1, -zSide), new Vector3(sz * W * 0.5f, y1, zSide), rb, steel, true);      // 1: боковины
                if (lift > 0f)
                    foreach (float sx2 in new[] { -1f, 1f })
                        Rod(new Vector3(sx2 * W * 0.5f, y0, sz * zc), new Vector3(sx2 * W * 0.5f, y1, sz * zc), rb, steel, false);   // стойки
                foreach (float z in new[] { zOut, zIn })
                {
                    Rod(new Vector3(-W * 0.5f, y2, sz * z), new Vector3(W * 0.5f, y2, sz * z), rb, steel, true);           // 2: упоры
                    // ложбинки: по два штырька у каждого шампура — не катится
                    for (int i = 0; i < PerZone; i++)
                    {
                        float x = (i - (PerZone - 1) * 0.5f) * slotStep;
                        foreach (float side in new[] { -1f, 1f })
                        {
                            float xs = x + side * (rodR + rb * 1.2f);
                            b.Tube(new Vector3(xs, y2, sz * z), new Vector3(xs, axisY + rodR * 0.6f, sz * z), rb * 0.6f, dark);
                        }
                    }
                }
            }
            Mesh mesh = SaveMesh(b.Build("Shashlik_GrillRack"), "Shashlik_GrillRack", log);

            // ── объект в сцене ──
            ShashlikGrillRack rack = Object.FindFirstObjectByType<ShashlikGrillRack>(FindObjectsInactive.Include);
            bool fresh = rack == null;
            GameObject go;
            if (fresh)
            {
                go = new GameObject(RackName);
                Undo.RegisterCreatedObjectUndo(go, RackName);
            }
            else { go = rack.gameObject; Undo.RegisterFullObjectHierarchyUndo(go, RackName); }
            for (int i = go.transform.childCount - 1; i >= 0; i--)
                if (go.transform.GetChild(i).name == "RackModel") Object.DestroyImmediate(go.transform.GetChild(i).gameObject);
            foreach (Collider c in go.GetComponents<Collider>()) Object.DestroyImmediate(c);
            var model = new GameObject("RackModel");
            model.transform.SetParent(go.transform, false);
            model.AddComponent<MeshFilter>().sharedMesh = mesh;
            model.AddComponent<MeshRenderer>().sharedMaterial = DS.PlateMat(log);
            foreach (var bx in boxes)
            {
                BoxCollider bc = go.AddComponent<BoxCollider>();
                bc.center = bx.c; bc.size = bx.s;
            }
            Rigidbody rbd = go.GetComponent<Rigidbody>();
            if (rbd == null) rbd = Undo.AddComponent<Rigidbody>(go);
            rbd.mass = 25f;
            rbd.isKinematic = true;
            rbd.interpolation = RigidbodyInterpolation.Interpolate;
            rbd.angularDamping = 2f;
            DS.AddByName(go, "NetworkObject", log);
            DS.AddByName(go, "NetworkTransform", log);
            rack = go.GetComponent<ShashlikGrillRack>();
            if (rack == null) rack = Undo.AddComponent<ShashlikGrillRack>(go);
            float seatLift = cols && dock != null ? colTop - dock.position.y : 0f;
            rack.EditorSetup(PerZone, slotStep, rootZ, axisY, new Vector2(W + 0.2f, 2f * zSide), seatLift);
            var so = new SerializedObject(rack);
            SerializedProperty cs = so.FindProperty("_carrySpeed"), hp = so.FindProperty("_holdPositionOffset");
            if (cs != null) cs.floatValue = 0.55f;
            if (hp != null) hp.vector3Value = new Vector3(0f, -0.35f, zSide + 0.4f);
            so.ApplyModifiedPropertiesWithoutUndo();
            int lay = LayerMask.NameToLayer("Interactable");
            if (lay >= 0) foreach (Transform t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = lay;

            // на костёр
            if (pit != null && dock != null)
            {
                float yaw = pit.transform.eulerAngles.y;
                go.transform.SetPositionAndRotation(dock.position + Vector3.up * seatLift, Quaternion.Euler(0f, yaw, 0f));
                log.AppendLine($"{(fresh ? "＋" : "✔")} «{go.name}» стоит на колоннах костра «{pit.name}»" +
                               (cols ? $" (верх колонн {colTop:0.00}, колонны ±{colX:0.00} × ±{colZ:0.00} м)" : " (колонн не нашёл — по точке кастрюли)"));
            }
            else
            {
                if (fresh) go.transform.position = SceneView.lastActiveSceneView != null ? SceneView.lastActiveSceneView.pivot : Vector3.zero;
                log.AppendLine($"{(fresh ? "＋" : "✔")} «{go.name}» в сцене (костра нет)");
            }
            EditorUtility.SetDirty(go);
            EditorSceneManager.MarkSceneDirty(go.scene);
            Selection.activeGameObject = go;

            log.AppendLine("\nКАК ИГРАТЬ:");
            log.AppendLine("  1. Костёр: доски, поджечь горелкой, раздувать шинами (жарче — быстрее жарится и быстрее подгорает).");
            log.AppendLine("  2. Шампур с мясом и луком в руке → ЛКМ по раме: ложится в ближайшее место зоны, куда смотришь.");
            log.AppendLine("  3. R, глядя на зону, — повернуть весь ряд на четверть. Жарится сторона снизу: 4 стороны до золотой корочки.");
            log.AppendLine("  4. Термощуп: ЛКМ зажать, ткнуть в мясо — внутри 72–90 °C готов (зелёный). Меньше — жарить, больше — пересушен.");
            log.AppendLine("  5. F по шампуру — снять. ЛКМ жареным шампуром по тарелке — куски и кольца падают на тарелку, над ней звёзды.");
            log.AppendLine("СОХРАНИ СЦЕНУ.");
            DS.Done("Шашлык — рама на костёр", log);
        }

        // ───────────────────────── шампур: что падает на тарелку ─────────────────────────

        private static void ServePrefabs(GameObject skPf, ShashlikSkewer sk, StringBuilder log)
        {
            GameObject chunk = AssetDatabase.LoadAssetAtPath<GameObject>(ChunkPath);
            NetworkObject meat = chunk != null ? chunk.GetComponent<NetworkObject>() : null;
            NetworkObject ring = null;
            GameObject onion = AssetDatabase.LoadAssetAtPath<GameObject>(OnionPath);
            if (onion == null)
            {
                foreach (string g in AssetDatabase.FindAssets("Luk_bez_strelki t:Prefab"))
                {
                    onion = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(g));
                    if (onion != null) break;
                }
            }
            FoodWholeSlicer ws = onion != null ? onion.GetComponent<FoodWholeSlicer>() : null;
            if (ws != null)
            {
                SerializedProperty arr = new SerializedObject(ws).FindProperty("_slicePrefabs");
                if (arr != null && arr.isArray)
                    for (int i = 0; i < arr.arraySize && ring == null; i++)
                    {
                        Object o = arr.GetArrayElementAtIndex(i).objectReferenceValue;
                        GameObject g = o as GameObject;
                        if (g == null && o is Component cmp) g = cmp.gameObject;
                        if (g != null) ring = g.GetComponent<NetworkObject>();
                    }
            }
            sk.EditorSetupServe(meat, ring);
            PrefabUtility.SavePrefabAsset(skPf);
            log.AppendLine(meat != null ? $"✔ шампур: кусок мяса на тарелку — «{chunk.name}»" : $"⚠ нет куска {ChunkPath} — мясо на тарелку только из нанизанных кусков (Шашлык → 2)");
            log.AppendLine(ring != null ? $"✔ шампур: кольцо лука на тарелку — «{ring.name}»" : "⚠ не нашёл префаб кольца лука (Luk_bez_strelki → Slice Prefabs) — кольца на тарелку только из нанизанных");
        }

        // ───────────────────────── костёр и колонны ─────────────────────────

        private static BonfirePit NearestPit()
        {
            BonfirePit[] pits = Object.FindObjectsByType<BonfirePit>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (pits.Length == 0) return null;
            Vector3 at = SceneView.lastActiveSceneView != null ? SceneView.lastActiveSceneView.pivot : Vector3.zero;
            BonfirePit best = null; float bd = float.MaxValue;
            foreach (BonfirePit p in pits)
            {
                float d = (p.transform.position - at).sqrMagnitude;
                if (d < bd) { bd = d; best = p; }
            }
            return best;
        }

        /// <summary>Колонны костра: дети с «Column»/«Колонн» в имени. Расстояние от центра (в осях костра), ширина, верх.</summary>
        private static void Columns(BonfirePit pit, out float colX, out float colZ, out float colW, out float colTop, StringBuilder log)
        {
            colX = 0f; colZ = 0f; colW = 0f; colTop = float.NaN;
            var found = new List<Bounds>();
            foreach (Transform t in pit.GetComponentsInChildren<Transform>(true))
            {
                string nm = t.name.ToLowerInvariant();
                if (!nm.Contains("column") && !nm.Contains("колонн")) continue;
                bool any = false; Bounds bb = new Bounds();
                foreach (Renderer r in t.GetComponentsInChildren<Renderer>(true))
                {
                    if (r is ParticleSystemRenderer) continue;
                    if (!any) { bb = r.bounds; any = true; } else bb.Encapsulate(r.bounds);
                }
                if (!any) foreach (Collider c in t.GetComponentsInChildren<Collider>(true))
                    { if (c.isTrigger) continue; if (!any) { bb = c.bounds; any = true; } else bb.Encapsulate(c.bounds); }
                if (any) found.Add(bb);
            }
            if (found.Count < 2) { log.AppendLine($"  ⚠ колонн у костра «{pit.name}» не нашёл (дети с именем Column) — рама по точке кастрюли"); return; }
            Vector3 centre = Vector3.zero;
            foreach (Bounds bb in found) centre += bb.center;
            centre /= found.Count;
            float top = float.MinValue;
            foreach (Bounds bb in found)
            {
                Vector3 l = pit.transform.InverseTransformVector(bb.center - centre);
                colX = Mathf.Max(colX, Mathf.Abs(l.x));
                colZ = Mathf.Max(colZ, Mathf.Abs(l.z));
                colW = Mathf.Max(colW, Mathf.Min(bb.size.x, bb.size.z));
                top = Mathf.Max(top, bb.max.y);
            }
            colTop = top;
            log.AppendLine($"  колонны: {found.Count} шт., от центра ±{colX:0.00} (X) × ±{colZ:0.00} (Z) м, верх {colTop:0.00}");
        }

        // ───────────────────────── меш ─────────────────────────

        /// <summary>Простой сборщик меша с цветом в вершинах: трубы (как у шампура).</summary>
        private sealed class Mb
        {
            private readonly List<Vector3> _v = new List<Vector3>();
            private readonly List<Vector3> _n = new List<Vector3>();
            private readonly List<Color> _c = new List<Color>();
            private readonly List<int> _t = new List<int>();

            public void Tube(Vector3 a, Vector3 b, float r, Color col)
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
                    _v.Add(a + rad * r); _n.Add(rad); _c.Add(col);
                    _v.Add(b + rad * r); _n.Add(rad); _c.Add(col);
                }
                for (int k = 0; k < seg; k++)
                {
                    int p = i0 + k * 2;
                    Side(p, p + 1, p + 2, a, b); Side(p + 2, p + 1, p + 3, a, b);
                }
                Cap(a, -dir, u, w, r, col);
                Cap(b, dir, u, w, r, col);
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

            private void Side(int i, int j, int k, Vector3 a, Vector3 b)
            {
                Vector3 mid = (_v[i] + _v[j] + _v[k]) / 3f;
                Vector3 ab = b - a;
                Vector3 onAxis = a + ab * Mathf.Clamp01(Vector3.Dot(mid - a, ab) / Mathf.Max(1e-8f, ab.sqrMagnitude));
                Oriented(i, j, k, mid - onAxis);
            }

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

        /// <summary>Меш в папку шашлыка; есть — геометрия переписывается на месте (ссылки целы).</summary>
        private static Mesh SaveMesh(Mesh m, string name, StringBuilder log)
        {
            Dir(Root);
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
