using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace CatCooks.Level
{
    /// <summary>
    /// v141. СТЕНА «КЛАДКА» — рисуется кодом, без модели: кирпичная кладка с перевязкой по размеру стороны клетки
    /// (между колоннами, от пола до низа балок). Собрана из рядов («Ряд 01», «Ряд 02»…, в каждом — «Кирпичи» и «Раствор»),
    /// чтобы коты-каменщики выкладывали её ряд за рядом (CCHouseBuild показывает ряды по мере кладки).
    /// Меши и материалы — ассеты в Assets/Generated/City/Masonry (общие для одинаковых стен).
    /// </summary>
    public static class CityMasonryWall
    {
        public const string Folder = "Assets/Generated/City/Masonry";

        // кирпич в «масштабе котов» (модули ×2.6): длина, высота, толщина; шов
        public const float BrickL = 0.62f, BrickH = 0.20f, BrickD = 0.28f, Joint = 0.03f;
        public const int CoursesPerRow = 4;                                  // рядов кладки в одном «ряду» для котов

        /// <summary>Поставить стену «Кладка» на сторону s клетки (cell — объект клетки, ось Y вверх, центр низа клетки).</summary>
        public static GameObject Build(CityModuleHouse h, Transform cell, int s, string name)
        {
            float pitch = h.Pitch, half = pitch * 0.5f;
            float len = Mathf.Max(1f, pitch - 0.9f);                         // между колоннами
            float top = Mathf.Max(1.5f, h.Height - 1.1f);                     // до низа балок
            var wall = new GameObject(name);
            wall.transform.SetParent(cell, false);
            Vector3 dir = s == 0 ? Vector3.right : s == 1 ? Vector3.left : s == 2 ? Vector3.forward : Vector3.back;
            wall.transform.localPosition = dir * (half - BrickD * 0.5f - 0.05f);
            wall.transform.localRotation = s < 2 ? Quaternion.Euler(0f, 90f, 0f) : Quaternion.identity;   // кладка идёт вдоль стороны
            wall.transform.localScale = Vector3.one;

            Material brick = Mat("CC_Masonry_Brick", new Color(0.72f, 0.31f, 0.21f));
            Material mortar = Mat("CC_Masonry_Mortar", new Color(0.80f, 0.77f, 0.70f));
            float ch = BrickH + Joint;
            int courses = Mathf.Max(1, Mathf.FloorToInt(top / ch));
            int rows = Mathf.CeilToInt(courses / (float)CoursesPerRow);
            for (int r = 0; r < rows; r++)
            {
                int c0 = r * CoursesPerRow, cn = Mathf.Min(CoursesPerRow, courses - c0);
                var row = new GameObject("Ряд " + (r + 1).ToString("00"));
                row.transform.SetParent(wall.transform, false);
                row.transform.localPosition = Vector3.up * (c0 * ch);
                Part(row.transform, "Кирпичи", BricksMesh(len, cn, c0 % 2), brick);
                Part(row.transform, "Раствор", MortarMesh(len, cn), mortar);
            }
            if (h.AddColliders)
            {
                var bc = wall.AddComponent<BoxCollider>();
                bc.center = new Vector3(0f, courses * ch * 0.5f, 0f);
                bc.size = new Vector3(len, courses * ch, BrickD);
            }
            return wall;
        }

        private static void Part(Transform parent, string name, Mesh mesh, Material mat)
        {
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(parent, false);
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
        }

        // ───────── меши (ассеты, общие) ─────────

        private static Mesh BricksMesh(float len, int courses, int parity)
        {
            string key = $"Masonry_Bricks_{len:0.00}_{courses}_{parity}";
            Mesh m = Load(key);
            if (m != null) return m;
            var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>();
            float ch = BrickH + Joint, step = BrickL + Joint, x0 = -len * 0.5f, x1 = len * 0.5f;
            for (int c = 0; c < courses; c++)
            {
                float off = ((c + parity) % 2 == 0) ? 0f : step * 0.5f;         // перевязка: каждый второй ряд — со сдвигом на полкирпича
                float y = c * ch + Joint * 0.5f;
                for (float a = x0 - off; a < x1; a += step)
                {
                    float b0 = Mathf.Max(a, x0), b1 = Mathf.Min(a + BrickL, x1);
                    if (b1 - b0 < 0.08f) continue;
                    AddBox(v, n, uv, t, new Vector3((b0 + b1) * 0.5f, y + BrickH * 0.5f, 0f), new Vector3(b1 - b0, BrickH, BrickD));
                }
            }
            return Save(key, v, n, uv, t);
        }

        private static Mesh MortarMesh(float len, int courses)
        {
            string key = $"Masonry_Mortar_{len:0.00}_{courses}";
            Mesh m = Load(key);
            if (m != null) return m;
            var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>();
            float hgt = courses * (BrickH + Joint);
            AddBox(v, n, uv, t, new Vector3(0f, hgt * 0.5f, 0f), new Vector3(len, hgt, BrickD - 0.06f));   // раствор виден в швах
            return Save(key, v, n, uv, t);
        }

        private static void AddBox(List<Vector3> v, List<Vector3> n, List<Vector2> uv, List<int> t, Vector3 c, Vector3 s)
        {
            Vector3 e = s * 0.5f;
            Vector3[] dirs = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
            foreach (Vector3 d in dirs)
            {
                Vector3 u = Mathf.Abs(d.y) > 0.5f ? Vector3.right : Vector3.up;
                Vector3 w = Vector3.Cross(d, u);
                Vector3 fc = c + Vector3.Scale(d, e);
                float eu = Mathf.Abs(Vector3.Dot(u, e)), ew = Mathf.Abs(Vector3.Dot(w, e));
                int i0 = v.Count;
                v.Add(fc - u * eu - w * ew); v.Add(fc + u * eu - w * ew); v.Add(fc + u * eu + w * ew); v.Add(fc - u * eu + w * ew);
                for (int k = 0; k < 4; k++) n.Add(d);
                uv.Add(new Vector2(0, 0)); uv.Add(new Vector2(1, 0)); uv.Add(new Vector2(1, 1)); uv.Add(new Vector2(0, 1));
                // лицевая сторона наружу: (p1−p0)×(p2−p0) = +d (как у стандартного квадрата Unity)
                t.Add(i0); t.Add(i0 + 1); t.Add(i0 + 2);
                t.Add(i0); t.Add(i0 + 2); t.Add(i0 + 3);
            }
        }

        private static Mesh Load(string key) => AssetDatabase.LoadAssetAtPath<Mesh>(Folder + "/" + key + ".asset");

        private static Mesh Save(string key, List<Vector3> v, List<Vector3> n, List<Vector2> uv, List<int> t)
        {
            EnsureFolder(Folder);
            var m = new Mesh { name = key };
            if (v.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetTriangles(t, 0);
            m.RecalculateBounds();
            AssetDatabase.CreateAsset(m, Folder + "/" + key + ".asset");
            return m;
        }

        private static Material Mat(string key, Color c)
        {
            string path = Folder + "/" + key + ".mat";
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m != null) return m;
            EnsureFolder(Folder);
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Standard");
            m = new Material(sh) { name = key, color = c };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.15f);
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            int i = path.LastIndexOf('/');
            string parent = path.Substring(0, i), leaf = path.Substring(i + 1);
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, leaf);
        }
    }
}
