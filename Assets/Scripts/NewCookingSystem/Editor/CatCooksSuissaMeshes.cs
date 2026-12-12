#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace CatCooks.Food
{
    internal static partial class CatCooksSuissaSetup
    {
        private static Mesh SaveMesh(string name, Mesh mesh)
        {
            mesh.name = name;
            string path = Root + "/" + name + ".asset";
            Mesh saved = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (saved == null)
            {
                AssetDatabase.CreateAsset(mesh, path);
                return mesh;
            }
            EditorUtility.CopySerialized(mesh, saved);
            EditorUtility.SetDirty(saved);
            Object.DestroyImmediate(mesh);
            return saved;
        }

        private static Mesh BuildLime(bool half)
        {
            const int around = 48;
            int rings = half ? 12 : 24;
            var vertices = new List<Vector3>();
            var indices = new[] { new List<int>(), new List<int>(), new List<int>(), new List<int>() };
            for (int ring = 0; ring <= rings; ring++)
            for (int side = 0; side < around; side++)
            {
                float theta = (ring / (float)rings) * (half ? Mathf.PI * .5f : Mathf.PI);
                float phi = side * Mathf.PI * 2f / around;
                float waviness = 1f + .021f * Mathf.Sin(phi * 7f + theta * 12f) * Mathf.Sin(theta);
                float tip = Mathf.Cos(theta);
                vertices.Add(new Vector3(.35f * Mathf.Sin(theta) * Mathf.Cos(phi) * waviness,
                    .32f * Mathf.Sin(theta) * Mathf.Sin(phi) * waviness, .43f * tip + .022f * Mathf.Pow(tip, 9f)));
                if (ring == rings) continue;
                int a = ring * around + side, b = ring * around + (side + 1) % around;
                Quad(indices[0], a, a + around, b + around, b);
            }
            if (half)
            {
                const int sectors = 8, span = around / sectors;
                for (int side = 0; side < around; side++)
                {
                    Vector3 a = vertices[rings * around + side];
                    Vector3 b = vertices[rings * around + (side + 1) % around];
                    a.z = b.z = 0f;
                    int n = vertices.Count;
                    vertices.Add(a); vertices.Add(b); vertices.Add(a * .87f); vertices.Add(b * .87f);
                    Quad(indices[1], n, n + 2, n + 3, n + 1);
                    const float margin = .17f;
                    Vector3 start = side % span == 0 ? Vector3.Lerp(a, b, margin) : a;
                    Vector3 end = side % span == span - 1 ? Vector3.Lerp(b, a, margin) : b;
                    Triangle(vertices, indices[1], Vector3.back * .002f, b * .87f, a * .87f);
                    Triangle(vertices, indices[2 + side / span % 2], Vector3.back * .011f,
                        end * .858f + Vector3.back * .008f, start * .858f + Vector3.back * .008f);
                }
            }
            return Assemble(vertices, indices);
        }

        private static Mesh BuildTin()
        {
            const int sides = 48;
            float[] heights = { -.25f, -.235f, -.203f, -.16f, -.095f, -.063f, .065f, .095f, .16f, .207f, .236f, .25f };
            float[] radii = { .18f, .198f, .183f, .185f, .184f, .185f, .185f, .185f, .183f, .184f, .199f, .18f };
            var vertices = new List<Vector3>();
            var indices = new[] { new List<int>(), new List<int>(), new List<int>() };
            for (int ring = 0; ring < heights.Length; ring++)
            for (int side = 0; side < sides; side++)
            {
                float angle = side * 2f * Mathf.PI / sides;
                vertices.Add(new Vector3(Mathf.Cos(angle) * radii[ring], heights[ring], Mathf.Sin(angle) * radii[ring]));
                if (ring == heights.Length - 1) continue;
                int a = ring * sides + side, b = ring * sides + (side + 1) % sides;
                int slot = ring == 4 || ring == 6 ? 2 : ring >= 3 && ring <= 7 ? 1 : 0;
                Quad(indices[slot], a, a + sides, b + sides, b);
            }
            for (int side = 0; side < sides; side++)
            {
                int next = (side + 1) % sides, top = (heights.Length - 1) * sides;
                Triangle(vertices, indices[0], new Vector3(0f, .25f, 0f), vertices[top + next], vertices[top + side]);
                Triangle(vertices, indices[0], new Vector3(0f, -.25f, 0f), vertices[side], vertices[next]);
            }
            return Assemble(vertices, indices);
        }

        private static Mesh BuildDisk(float radius)
        {
            var v = new List<Vector3>();
            var t = new List<int>();
            for (int i = 0; i < 16; i++)
            {
                float a = i * Mathf.PI / 8f, b = (i + 1) * Mathf.PI / 8f;
                Triangle(v, t, Vector3.zero, new Vector3(Mathf.Cos(b), 0f, Mathf.Sin(b)) * radius,
                    new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * radius);
            }
            return Assemble(v, new[] { t });
        }

        private static void Quad(List<int> t, int a, int b, int c, int d)
        {
            t.Add(a); t.Add(b); t.Add(c); t.Add(a); t.Add(c); t.Add(d);
        }

        private static void Triangle(List<Vector3> v, List<int> t, Vector3 a, Vector3 b, Vector3 c)
        {
            int n = v.Count;
            v.Add(a); v.Add(b); v.Add(c);
            t.Add(n); t.Add(n + 1); t.Add(n + 2);
        }

        private static Mesh Assemble(List<Vector3> vertices, List<int>[] indices)
        {
            var mesh = new Mesh();
            mesh.SetVertices(vertices);
            mesh.subMeshCount = indices.Length;
            for (int i = 0; i < indices.Length; i++) mesh.SetTriangles(indices[i], i);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
#endif
