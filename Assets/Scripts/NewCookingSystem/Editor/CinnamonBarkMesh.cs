#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

namespace CatCooks.Food
{
    internal static class CinnamonBarkMesh
    {
        private const int LengthSteps = 16;
        private const int RollSteps = 44;

        internal static Mesh Build()
        {
            var vertices = new List<Vector3>();
            var uv = new List<Vector2>();
            var bark = new List<int>();
            var cuts = new List<int>();
            AddRibbon(vertices, uv, bark, cuts, RollSteps, t => Roll(false, t), 0f);
            AddRibbon(vertices, uv, bark, cuts, RollSteps, t => Roll(true, t), 1.7f);
            AddRibbon(vertices, uv, bark, cuts, 6, Bridge, .45f);
            var mesh = new Mesh { name = "Палочка корицы · два завитка коры" };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(bark, 0);
            mesh.SetTriangles(cuts, 1);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        // In the cross-section Vector2.x is horizontal and Vector2.y is vertical.
        private static Vector2 Roll(bool right, float t)
        {
            float a = right
                ? Mathf.PI + .57f - t * 2f * Mathf.PI * 1.31f
                : -.58f + t * 2f * Mathf.PI * 1.38f;
            float radius = Mathf.Lerp(right ? .101f : .110f, right ? .025f : .028f, t);
            radius *= 1f + .024f * Mathf.Sin(3f * a + (right ? .6f : -.8f));
            return new Vector2((right ? .106f : -.106f) + Mathf.Cos(a) * radius,
                (right ? -.006f : .009f) + Mathf.Sin(a) * radius);
        }

        private static Vector2 Bridge(float t)
        {
            Vector2 p = Vector2.Lerp(Roll(false, 0f), Roll(true, 0f), t);
            p.y -= Mathf.Sin(Mathf.PI * t) * .016f;
            return p;
        }

        private static void AddRibbon(List<Vector3> vertices, List<Vector2> uv, List<int> bark,
            List<int> cuts, int sectionSteps, Func<float, Vector2> section, float seed)
        {
            int stride = sectionSteps + 1;
            int faceSize = stride * (LengthSteps + 1);
            int start = vertices.Count;
            for (int side = 0; side < 2; side++)
            for (int i = 0; i <= LengthSteps; i++)
            for (int j = 0; j <= sectionSteps; j++)
            {
                float u = i / (float)LengthSteps, t = j / (float)sectionSteps;
                Vector2 center = section(t);
                Vector2 tangent = (section(Mathf.Min(1f, t + .006f)) - section(Mathf.Max(0f, t - .006f))).normalized;
                Vector2 normal = new Vector2(-tangent.y, tangent.x);
                float ripple = Mathf.Sin(u * 23f + t * 18f + seed) * .0016f +
                    Mathf.Sin(u * 8f - t * 26f + seed) * .0024f;
                float thickness = Mathf.Lerp(.015f, .009f, t) * .5f;
                Vector2 q = center + normal * ((side == 0 ? -thickness : thickness) + ripple);

                float x = (u - .5f) * .87f;
                float end = Mathf.Pow(Mathf.Abs(u * 2f - 1f), 9f);
                x += end * (.021f * Mathf.Sin(t * 19f + seed + u) + .009f * Mathf.Sin(t * 81f + u * 3f));
                float z = q.x + .023f * Mathf.Sin(u * 3.3f) + .008f * Mathf.Sin(u * 8.7f);
                float y = q.y + .010f * Mathf.Sin(u * 5f + .4f);
                vertices.Add(new Vector3(x, y, z));
                uv.Add(new Vector2(u, Mathf.Lerp(.08f, .93f, t)));
            }

            for (int i = 0; i < LengthSteps; i++)
            for (int j = 0; j < sectionSteps; j++)
            {
                int a = start + i * stride + j;
                Quad(bark, a, a + stride, a + stride + 1, a + 1);
                int outer = a + faceSize;
                Quad(bark, outer, outer + 1, outer + stride + 1, outer + stride);
            }

            for (int j = 0; j < sectionSteps; j++)
            {
                int left = start + j;
                Quad(cuts, left, left + 1, left + faceSize + 1, left + faceSize);
                int right = left + LengthSteps * stride;
                Quad(cuts, right, right + faceSize, right + faceSize + 1, right + 1);
            }

            for (int i = 0; i < LengthSteps; i++)
            {
                int begin = start + i * stride;
                Quad(bark, begin, begin + faceSize, begin + faceSize + stride, begin + stride);
                int end = begin + sectionSteps;
                Quad(bark, end, end + stride, end + stride + faceSize, end + faceSize);
            }
        }

        private static void Quad(List<int> triangles, int a, int b, int c, int d)
        {
            triangles.Add(a); triangles.Add(b); triangles.Add(c);
            triangles.Add(a); triangles.Add(c); triangles.Add(d);
        }
    }
}
#endif
