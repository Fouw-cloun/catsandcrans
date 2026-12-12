using System.Collections.Generic;
using UnityEngine;

namespace CatCooks.Food
{
    internal static class TatinArt
    {
        private const int Sides = 80;
        private static readonly Dictionary<int, Rect[]> Layouts = new();

        internal static Mesh MakeMesh(string name) => new Mesh { name = name, hideFlags = HideFlags.DontSave };
        internal const int RimSectors = 8;
        private const float Tau = 2f * Mathf.PI;

        internal sealed class SheetBuffers
        {
            public readonly List<Vector3> Vertices = new();
            public readonly List<Color> Colors = new();
            public readonly List<Vector2> UV = new();
            public readonly List<int> Triangles = new();
        }

        internal static void Clump(Mesh mesh, float radius, float height, float roughness, bool dirty = false, bool ball = false)
        {
            const int sides = 40, rings = 9;
            var vertices = new List<Vector3>(sides * rings + 2) { new Vector3(.06f * radius, height, -.04f * radius) };
            float cleanliness = dirty ? .72f : 1f;
            var colors = new List<Color>(sides * rings + 2) { new Color(0f, 0f, .72f, cleanliness) };
            var uv = new List<Vector2>(sides * rings + 2) { Vector2.zero };
            var triangles = new List<int>(sides * rings * 6);
            for (int j = 1; j <= rings; j++)
            for (int i = 0; i < sides; i++)
            {
                float t = j / (float)rings;
                float a = i * 2f * Mathf.PI / sides;
                float lumps = Mathf.Cos(a * 3f - t * 4.7f) * .44f + Mathf.Sin(a * 5f + t * 6.1f) * .27f;
                float fold = Mathf.Sin(a * 8f - t * 10f) * .17f + Mathf.Cos(a * 13f + t * 15f) * .07f;
                float noise = (lumps + fold) * Mathf.Sin(t * Mathf.PI);
                float rim = radius * Mathf.Sin(t * (ball ? 2.90f : 1.87f)) * (1f + roughness * noise);
                float profile = ball ? .5f + .5f * Mathf.Cos(t * Mathf.PI) : 1f - t * t;
                float y = height * profile * (1f + roughness * noise * Mathf.Sin(t * Mathf.PI));
                var vertex = new Vector3(Mathf.Cos(a) * rim, y, Mathf.Sin(a) * rim * (ball ? .95f : .89f));
                vertices.Add(vertex);
                colors.Add(new Color(0f, 0f, .58f + .30f * t, cleanliness));
                uv.Add(new Vector2(vertex.x + vertex.y * .57f, vertex.z - vertex.y * .38f));
            }

            int bottom = vertices.Count;
            vertices.Add(Vector3.zero);
            colors.Add(new Color(0f, 0f, .84f, cleanliness));
            uv.Add(Vector2.zero);
            for (int i = 0; i < sides; i++)
            {
                int next = (i + 1) % sides;
                triangles.Add(0); triangles.Add(1 + next); triangles.Add(1 + i);
                for (int j = 0; j < rings - 1; j++)
                {
                    int a = 1 + j * sides + i, b = 1 + j * sides + next;
                    triangles.Add(a); triangles.Add(b); triangles.Add(a + sides);
                    triangles.Add(b); triangles.Add(b + sides); triangles.Add(a + sides);
                }
                triangles.Add(bottom); triangles.Add(1 + (rings - 1) * sides + i);
                triangles.Add(1 + (rings - 1) * sides + next);
            }
            Set(mesh, vertices, colors, uv, triangles);
        }

        internal static void Sheet(Mesh mesh, float radius, float height, float individuality, float yaw,
            float bake, SheetBuffers buffers = null, float[] pressure = null, float startRadius = 0f, float startHeight = 0f, bool dirty = false)
        {
            const int rings = 10;
            buffers ??= new SheetBuffers();
            var p = buffers.Vertices;
            var colors = buffers.Colors;
            var uv = buffers.UV;
            var triangles = buffers.Triangles;
            p.Clear(); colors.Clear(); uv.Clear(); triangles.Clear();
            float mean = 1f;
            if (pressure != null)
            {
                mean = 0f;
                foreach (float k in pressure) mean += k / pressure.Length;
            }
            float centerHeight = Mathf.Lerp(startHeight, height, mean);
            p.Add(Vector3.up * centerHeight);
            colors.Add(new Color(bake, 0f, 0f, dirty ? .72f : 1f));
            uv.Add(Vector2.zero);
            for (int i = 0; i < Sides; i++)
            {
                float a = i * Mathf.PI * 2f / Sides;
                float local = pressure == null ? 1f : AtAngle(pressure, a);
                float outline = OutlineFactor(a, individuality, yaw);
                float stretch = Mathf.Lerp(startRadius, radius, local);
                float crimp = Mathf.Sin(a * 4f + .5f) * .028f;
                for (int j = 1; j <= rings + 1; j++)
                {
                    float r = Mathf.Min(j, rings) / (float)rings;
                    Vector2 v = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (r * stretch * outline);
                    float rim = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.77f, 1f, r));
                    float y = Mathf.Lerp(centerHeight, Mathf.Lerp(startHeight, height, local), r) *
                        (1f - Mathf.Lerp(.76f, .33f, local) * rim + crimp * r);
                    if (j > rings) y = 0f;
                    p.Add(new Vector3(v.x, y, v.y));
                    colors.Add(new Color(bake, 0f, rim * .86f, dirty ? .72f : 1f));
                    uv.Add(new Vector2(v.x + y * .39f, v.y - y * .31f));
                }
            }
            p.Add(Vector3.zero);
            colors.Add(new Color(bake, 0f, .8f, dirty ? .72f : 1f));
            uv.Add(Vector2.zero);
            CloseSheet(triangles, rings + 1, p.Count - 1);
            Set(mesh, p, colors, uv, triangles);
        }

        // Height is measured from the inner lip. Every ring of dough fits the wall at its own height.
        internal readonly struct PanProfile
        {
            private const float SideAngle = Tau / 16f;
            private readonly float _rimX, _rimZ, _floorRatio;
            private readonly bool _faceted;
            public readonly float Depth, Turn;

            public PanProfile(float rimX, float rimZ, float floorRatio, float depth, float turn, bool faceted)
            {
                _rimX = rimX;
                _rimZ = rimZ;
                _floorRatio = floorRatio;
                Depth = depth;
                Turn = turn;
                _faceted = faceted;
            }

            internal float InnerRadius(float angle, float height)
            {
                float c = Mathf.Cos(angle - Turn) / _rimX;
                float s = Mathf.Sin(angle - Turn) / _rimZ;
                float radius = 1f / Mathf.Sqrt(c * c + s * s);
                if (_faceted)
                {
                    float arc = Mathf.Repeat(Mathf.Atan2(s, c), SideAngle) - SideAngle * .5f;
                    radius *= Mathf.Cos(SideAngle * .5f) / Mathf.Cos(arc);
                }
                float taper = Mathf.Lerp(_floorRatio, 1f, 1f + height / Depth);
                return radius * taper - Mathf.Min(.016f, radius * .008f);
            }

            internal float Top(float radial, float thickness, float fold)
            {
                float edge = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.80f, 1f, radial));
                float crest = Mathf.Min(thickness * .30f + .012f, Depth * .13f);
                float bevel = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.80f, .91f, radial)) * (1f - edge);
                return Mathf.Lerp(crest, -Depth * .012f, edge) + bevel * Mathf.Min(thickness * .12f, Depth * .045f) +
                    edge * fold * Mathf.Min(Depth * .18f, thickness * .44f + Depth * .035f);
            }

            internal Vector3 Point(float angle, float radial, float height)
            {
                float radius = InnerRadius(angle, height) * radial;
                return new Vector3(Mathf.Cos(angle) * radius, height, Mathf.Sin(angle) * radius);
            }
        }

        internal static void PanCrust(Mesh mesh, PanProfile pan, float thickness, float bake, ulong profile, byte tucks,
            SheetBuffers buffers)
        {
            const int rings = 20;
            var vertices = buffers.Vertices;
            var colors = buffers.Colors;
            var uv = buffers.UV;
            var triangles = buffers.Triangles;
            vertices.Clear(); colors.Clear(); uv.Clear(); triangles.Clear();
            Add(Vector3.up * pan.Top(0f, thickness, 0f), 0f);
            float skirt = -Mathf.Min(pan.Depth * .70f, thickness * .70f);
            for (int i = 0; i < Sides; i++)
            {
                float angle = pan.Turn + i * Tau / Sides;
                float fold = Mathf.InverseLerp(1f, 1.24f, PanOutline(angle, profile, tucks));
                for (int j = 1; j <= rings; j++)
                {
                    float radial = j / (float)rings;
                    float rim = Mathf.SmoothStep(.04f, .94f, Mathf.InverseLerp(.78f, 1f, radial));
                    Add(pan.Point(angle, radial, pan.Top(radial, thickness, fold)), rim);
                }
                // Follow the sloped wall down instead of extruding the wide rim vertically through it.
                Add(pan.Point(angle, 1f, skirt), 1f);
            }
            Add(Vector3.up * skirt, 0f);
            CloseSheet(triangles, rings + 1, vertices.Count - 1);
            Set(mesh, vertices, colors, uv, triangles);

            void Add(Vector3 point, float rim)
            {
                vertices.Add(point);
                colors.Add(new Color(bake, 0f, rim, 1f));
                uv.Add(new Vector2(point.x, point.z));
            }
        }

        private static void CloseSheet(List<int> triangles, int stride, int bottom)
        {
            for (int i = 0; i < Sides; i++)
            {
                int next = (i + 1) % Sides;
                int a = 1 + i * stride, b = 1 + next * stride;
                triangles.Add(0); triangles.Add(b); triangles.Add(a);
                for (int j = 0; j < stride - 1; j++)
                {
                    triangles.Add(a + j); triangles.Add(b + j); triangles.Add(a + j + 1);
                    triangles.Add(b + j); triangles.Add(b + j + 1); triangles.Add(a + j + 1);
                }
                triangles.Add(bottom); triangles.Add(a + stride - 1); triangles.Add(b + stride - 1);
            }
        }

        internal static float OutlineFactor(float angle, float individuality, float yaw)
        {
            float turn = yaw * Mathf.Deg2Rad;
            return 1f + individuality * (.50f * Mathf.Cos(angle * 2f - turn * 2f)
                + .28f * Mathf.Sin(angle * 3f + .8f) + .21f * Mathf.Cos(angle * 5f - .4f));
        }

        internal static float RimAngle(int sector) => (sector + .5f) * Tau / RimSectors;

        internal static int RimSector(float angle) => Mathf.FloorToInt(Mathf.Repeat(angle / Tau, 1f) * RimSectors) % RimSectors;

        internal static float RimRatio(ulong profile, int sector) => ((profile >> (8 * sector)) & 255UL) * .01f;

        internal static float PanOutline(float angle, ulong profile, byte tucks)
        {
            float cell = Mathf.Repeat(angle / Tau, 1f) * RimSectors - .5f;
            int first = Mathf.FloorToInt(cell);
            int i = (first + RimSectors) % RimSectors, j = (first + 1) % RimSectors;
            float a = (tucks & (1 << i)) != 0 ? 1f : RimRatio(profile, i);
            float b = (tucks & (1 << j)) != 0 ? 1f : RimRatio(profile, j);
            return Mathf.Lerp(a, b, Mathf.SmoothStep(0f, 1f, cell - first));
        }

        private static float AtAngle(float[] values, float angle)
        {
            float cell = Mathf.Repeat(angle / Tau, 1f) * values.Length - .5f;
            int i = Mathf.FloorToInt(cell);
            return Mathf.Lerp(values[(i + values.Length) % values.Length], values[(i + 1) % values.Length], cell - i);
        }

        internal static Vector3 Fan(int index, int total, float radius, out Quaternion rotation,
            out float diameter, out int layer)
        {
            int lowerCount = (total + 1) / 2;
            layer = index < lowerCount ? 0 : 1;
            int count = layer == 0 ? lowerCount : total - lowerCount;
            if (layer == 1) index -= lowerCount;

            int rings = AppleRings(count);
            int start = 0, end = 0, ring = 0;
            // Число слайсов в каждом кольце пропорционально его площади.
            for (; ring < rings; ring++)
            {
                float fraction = (ring + 1f) / rings;
                end = Mathf.RoundToInt(count * fraction * (2f - fraction));
                if (index < end) break;
                start = end;
            }
            int ringCount = end - start;
            float orbit = (rings - 1 - ring + .65f) / (rings + .55f);
            diameter = ring == 0 ? 2f * (.989f - orbit) : 1.99f / (rings + .55f);
            if (ringCount == 1 && ring == rings - 1) orbit = 0f;
            else if (ring == 0) orbit -= layer * .026f;
            float arc = ((index - start + .47f * layer) / ringCount + ring * .067f) * Mathf.PI * 2f;
            Vector3 outward = new Vector3(Mathf.Cos(arc), 0f, Mathf.Sin(arc));
            rotation = Quaternion.LookRotation(outward, Vector3.up) *
                Quaternion.Euler(2f + 2f * Mathf.Cos(arc * 2f), 19f + 9f * Mathf.Sin(arc * 4f), -4f);
            diameter *= radius * (1f + .016f * Mathf.Sin(arc * 3f + ring));
            return outward * (orbit * radius);
        }

        internal const float AppleLayerRise = .065f;
        internal static float FillingHeight(int total, int placed, float radius)
        {
            int lower = (total + 1) / 2;
            return radius * (.053f + .27f / (AppleRings(lower) + .55f) + (placed > lower ? AppleLayerRise : 0f));
        }

        private static int AppleRings(int count) => Mathf.Clamp(Mathf.RoundToInt(Mathf.Sqrt(count) * .60f), 1, 10);

        internal static Rect[] Layout(int portions)
        {
            portions = Mathf.Max(1, portions);
            if (Layouts.TryGetValue(portions, out Rect[] cached)) return cached;
            int rows = Mathf.Max(1, Mathf.RoundToInt(Mathf.Sqrt(portions)));
            var columns = new int[rows];
            for (int i = 0; i < rows; i++) columns[i] = 1;
            for (int i = rows; i < portions; i++)
            {
                int chosen = 0;
                float best = -1f;
                for (int j = 0; j < rows; j++)
                {
                    float mid = (j + .5f) * 2f / rows - 1f;
                    float weight = Mathf.Sqrt(Mathf.Max(0f, 1f - mid * mid)) / columns[j];
                    if (weight > best) { best = weight; chosen = j; }
                }
                columns[chosen]++;
            }
            var plan = new Rect[portions];
            int write = 0;
            float y0 = -1f;
            for (int row = 0; row < rows; row++)
            {
                int count = columns[row];
                float y1 = row == rows - 1 ? 1f : FindBoundary(-1f, 1f,
                    Mathf.PI * (write + count) / portions, DiskBelow);
                float x0 = -1f;
                for (int col = 0; col < count; col++)
                {
                    float x1 = col == count - 1 ? 1f : FindBoundary(-1f, 1f,
                        Mathf.PI * (col + 1) / portions, x => RowArea(y0, y1, x));
                    plan[write++] = Rect.MinMaxRect(x0, y0, x1, y1);
                    x0 = x1;
                }
                y0 = y1;
            }
            Layouts.Add(portions, plan);
            return plan;
        }

        private static float DiskBelow(float y) => y * Mathf.Sqrt(Mathf.Max(0, 1f - y * y)) + Mathf.Asin(y) + Mathf.PI / 2f;

        private static float RowArea(float min, float max, float x)
        {
            const int slices = 80;
            float dy = (max - min) / slices;
            float area = 0f;
            for (int i = 0; i < slices; i++)
            {
                float y = min + (i + .5f) * dy;
                float half = Mathf.Sqrt(Mathf.Max(0, 1f - y * y));
                area += Mathf.Clamp(x + half, 0f, 2f * half);
            }
            return area * dy;
        }

        private static float FindBoundary(float low, float high, float goal, System.Func<float, float> integral)
        {
            for (int i = 0; i < 17; i++)
            {
                float x = (low + high) / 2f;
                if (integral(x) < goal) low = x;
                else high = x;
            }
            return (low + high) / 2f;
        }

        internal static Vector2 Portion(Mesh mesh, Rect cut, float radius, float height, float bake, bool center)
        {
            var polygon = new List<Vector2>(Sides);
            for (int i = 0; i < Sides; i++)
            {
                float a = Mathf.PI * 2f * i / Sides;
                polygon.Add(new Vector2(Mathf.Cos(a), Mathf.Sin(a)));
            }

            const float seam = .003f;
            Clip(polygon, Vector2.right, cut.xMin + seam);
            Clip(polygon, Vector2.left, -cut.xMax + seam);
            Clip(polygon, Vector2.up, cut.yMin + seam);
            Clip(polygon, Vector2.down, -cut.yMax + seam);
            if (polygon.Count < 3) { mesh.Clear(); return Vector2.zero; }
            Vector2 middle = Vector2.zero;
            foreach (Vector2 v in polygon) middle += v;
            middle /= polygon.Count;
            Vector2 offset = center ? middle : Vector2.zero;
            var vertices = new List<Vector3>();
            var colors = new List<Color>();
            var uv = new List<Vector2>();
            var triangles = new List<int>();

            Add(middle, height, 1f, 0f);
            for (int i = 0; i < polygon.Count; i++)
            {
                Vector2 p = polygon[i];
                Add(p, height * Mathf.Lerp(1f, .88f, Mathf.InverseLerp(.94f, 1f, p.magnitude)), 1f, p.magnitude > .98f ? .8f : .2f);
                triangles.Add(0); triangles.Add(1 + (i + 1) % polygon.Count); triangles.Add(1 + i);
            }
            int bottom = vertices.Count;
            Add(middle, 0f, 0f, .5f);
            for (int i = 0; i < polygon.Count; i++)
            {
                Add(polygon[i], 0f, 0f, .5f);
                triangles.Add(bottom); triangles.Add(bottom + 1 + i); triangles.Add(bottom + 1 + (i + 1) % polygon.Count);
            }
            for (int i = 0; i < polygon.Count; i++)
            {
                Vector2 a = polygon[i], b = polygon[(i + 1) % polygon.Count];
                float edge = a.magnitude > .98f && b.magnitude > .98f ? .86f : .22f;
                int first = vertices.Count;
                Add(a, 0f, 0f, edge); Add(b, 0f, 0f, edge);
                Add(a, height * .64f, 0f, edge); Add(b, height * .64f, 0f, edge);
                Add(a, height * .64f, 1f, edge); Add(b, height * .64f, 1f, edge);
                Add(a, vertices[i + 1].y, 1f, edge); Add(b, vertices[(i + 1) % polygon.Count + 1].y, 1f, edge);
                Quad(first); Quad(first + 4);
            }
            Set(mesh, vertices, colors, uv, triangles);
            return middle * radius;

            void Add(Vector2 q, float y, float filling, float rim)
            {
                Vector2 v = (q - offset) * radius;
                vertices.Add(new Vector3(v.x, y, v.y));
                colors.Add(new Color(bake, filling, rim, 1f));
                uv.Add(q * radius + Vector2.one * y * .72f);
            }

            void Quad(int i)
            {
                triangles.Add(i); triangles.Add(i + 2); triangles.Add(i + 1);
                triangles.Add(i + 1); triangles.Add(i + 2); triangles.Add(i + 3);
            }
        }

        private static void Clip(List<Vector2> list, Vector2 inward, float boundary)
        {
            if (list.Count == 0) return;
            Vector2[] old = list.ToArray();
            list.Clear();
            Vector2 last = old[old.Length - 1];
            float previous = Vector2.Dot(last, inward) - boundary;
            foreach (Vector2 point in old)
            {
                float current = Vector2.Dot(point, inward) - boundary;
                if ((current >= 0f) != (previous >= 0f)) list.Add(Vector2.LerpUnclamped(last, point, previous / (previous - current)));
                if (current >= 0f) list.Add(point);
                previous = current;
                last = point;
            }
        }

        private static void Set(Mesh mesh, List<Vector3> p, List<Color> c, List<Vector2> uv, List<int> triangles)
        {
            mesh.Clear();
            mesh.SetVertices(p); mesh.SetColors(c); mesh.SetUVs(0, uv);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
        }
    }
}
