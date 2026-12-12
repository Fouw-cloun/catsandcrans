using System.Collections.Generic;
using UnityEngine;

namespace CatCooks.Food
{
    internal static class CodCrustMesh
    {
        private const int Rings = 35, Sides = 32, FlakeSides = 8;
        private const float StartX = -.89f, EndX = .76f;
        // X position, half width and half thickness along the cooked fillet.
        private static readonly Vector3[] Profile =
        {
            new(StartX, .031f, .019f), new(-.79f, .063f, .034f), new(-.67f, .098f, .058f),
            new(-.52f, .142f, .083f), new(-.34f, .193f, .106f), new(-.15f, .230f, .120f),
            new(.05f, .266f, .130f), new(.26f, .284f, .132f), new(.44f, .280f, .124f),
            new(.57f, .248f, .112f), new(.69f, .192f, .094f), new(EndX, .052f, .026f)
        };
        private static Mesh _shared;

        internal static Mesh Shared
        {
            get
            {
                if (_shared == null) _shared = Build();
                return _shared;
            }
        }

        private static Mesh Build()
        {
            var vertices = new List<Vector3>(4200);
            var colors = new List<Color32>(4200);
            var triangles = new List<int>(24000);

            for (int ring = 0; ring < Rings; ring++)
            for (int side = 0; side < Sides; side++)
            {
                float x = Mathf.Lerp(StartX, EndX, ring / (float)(Rings - 1));
                float angle = 2f * Mathf.PI * side / Sides;
                Vector3 p = Point(x, angle, out _, out float toasted);
                vertices.Add(p);
                colors.Add(Tone(toasted));
            }

            for (int ring = 0; ring < Rings - 1; ring++)
            for (int side = 0; side < Sides; side++)
            {
                int a = ring * Sides + side;
                int b = ring * Sides + (side + 1) % Sides;
                Face(triangles, a, a + Sides, b);
                Face(triangles, b, a + Sides, b + Sides);
            }
            int last = (Rings - 1) * Sides;
            for (int side = 1; side < Sides - 1; side++)
            {
                Face(triangles, 0, side, side + 1);
                Face(triangles, last, last + side + 1, last + side);
            }

            var random = new System.Random(14721);
            const int rows = 16, columns = 9;
            for (int row = 0; row < rows; row++)
            for (int column = 0; column < columns; column++)
            {
                if (Next(random, 0f, 1f) < .24f) continue;
                float x = Mathf.Lerp(StartX + .035f, EndX - .023f, (row + Next(random, .10f, .92f)) / rows);
                float angle = Mathf.Lerp(-.24f, Mathf.PI + .24f, (column + Next(random, .08f, .92f)) / columns);
                Vector3 at = Point(x, angle, out Vector3 normal, out _);
                AddFlake(vertices, colors, triangles, random, at, normal);
            }

            var mesh = new Mesh { name = "Cod · puffed crust", hideFlags = HideFlags.DontSave };
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            return mesh;
        }

        private static Vector3 Point(float x, float angle, out Vector3 normal, out float tone)
        {
            int station = 0;
            while (station < Profile.Length - 2 && x > Profile[station + 1].x) station++;
            Vector3 from = Profile[station], to = Profile[station + 1];
            Vector3 section = Vector3.Lerp(from, to, Mathf.InverseLerp(from.x, to.x, x));
            float s = Mathf.Sin(angle), c = Mathf.Cos(angle);
            normal = new Vector3(0f, s / section.z, c / section.y).normalized;

            float coarse = Mathf.PerlinNoise(7.7f + x * 7f + c * 1.1f, 4.1f + s * 2.4f + c * 1.8f);
            float fine = Mathf.PerlinNoise(4.7f + x * 20f + c * 2.3f, 11.6f + c * 6.7f + s * 3.2f);
            float exposure = Mathf.SmoothStep(.15f, 1f, Mathf.InverseLerp(-.6f, .4f, s));
            float puff = Mathf.SmoothStep(0f, .048f, Mathf.InverseLerp(.30f, .78f, coarse));
            float relief = (puff + .021f * fine) * exposure;
            float center = .103f + section.z * .29f;
            float offset = .044f * Mathf.Sin(Mathf.InverseLerp(StartX, EndX, x) * 3.4f);
            tone = .29f + coarse * .24f + fine * .15f + exposure * .10f;
            return new Vector3(x, center + s * section.z, offset + c * section.y) + normal * relief;
        }

        private static void AddFlake(List<Vector3> vertices, List<Color32> colors, List<int> triangles,
            System.Random random, Vector3 at, Vector3 normal)
        {
            Vector3 tangent = Vector3.right;
            Vector3 across = Vector3.Cross(normal, tangent);
            float twist = Next(random, 0f, 2f * Mathf.PI);
            Vector3 along = tangent * Mathf.Cos(twist) + across * Mathf.Sin(twist);
            Vector3 cross = Vector3.Cross(normal, along);

            bool broad = Next(random, 0f, 1f) > .78f;
            float width = broad ? Next(random, .065f, .108f) : Next(random, .020f, .062f);
            float length = width * Next(random, .68f, 1.45f);
            float lift = broad ? Next(random, .040f, .075f) : Next(random, .018f, .047f);
            float shade = Next(random, -.17f, .15f);
            int start = vertices.Count;

            // A sunken root, a thin irregular rim and a folded crown.
            for (int side = 0; side < FlakeSides; side++)
            {
                float angle = (side + Next(random, -.18f, .18f)) * (2f * Mathf.PI / FlakeSides);
                float ridge = Next(random, .70f, 1.23f);
                Vector3 rim = along * (Mathf.Cos(angle) * length * ridge) + cross * (Mathf.Sin(angle) * width * ridge);
                float rimHeight = Next(random, .05f, .70f);
                vertices.Add(at + rim * .77f - normal * .028f);
                colors.Add(Tone(.25f + shade));
                vertices.Add(at + rim + normal * (lift * rimHeight));
                colors.Add(Tone(.63f + shade + rimHeight * .15f));
                vertices.Add(at + rim * .46f + along * (length * .15f) + normal * (lift * Next(random, .64f, 1.06f)));
                colors.Add(Tone(.70f + shade));
            }
            int peak = vertices.Count;
            vertices.Add(at + along * (length * .25f) + normal * lift);
            colors.Add(Tone(.87f + shade));

            for (int side = 0; side < FlakeSides; side++)
            {
                int a = start + side * 3;
                int b = start + (side + 1) % FlakeSides * 3;
                Face(triangles, a, b, a + 1);
                Face(triangles, b, b + 1, a + 1);
                Face(triangles, a + 1, b + 1, a + 2);
                Face(triangles, b + 1, b + 2, a + 2);
                Face(triangles, a + 2, b + 2, peak);
            }
        }

        private static Color32 Tone(float tone) => new((byte)Mathf.RoundToInt(Mathf.Clamp01(tone) * 255f), 0, 0, 255);
        private static float Next(System.Random random, float min, float max) => Mathf.Lerp(min, max, (float)random.NextDouble());

        private static void Face(List<int> triangles, int a, int b, int c)
        {
            triangles.Add(a);
            triangles.Add(b);
            triangles.Add(c);
        }
    }
}
