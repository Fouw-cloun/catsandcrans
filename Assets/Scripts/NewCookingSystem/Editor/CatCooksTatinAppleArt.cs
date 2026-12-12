#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace CatCooks.Food
{
    internal static class CatCooksTatinAppleArt
    {
        internal const float ModelScale = 1.5f;
        private const int Sides = 28;
        private const int Tile = 256, AtlasWidth = Tile * 4, Gutter = 8, Content = Tile - Gutter * 2;
        private const int Skin = 0, Flesh = 1, Stalk = 2;
        private const float Radius = .198f, Height = .342f;

        // Широкие плечики, более узкий низ и углубление под плодоножкой.
        private static readonly float[] Profile = { .11f, .49f, .73f, .87f, .94f, .99f, 1f, .97f, .81f, .12f };

        internal static Material SurfaceMaterial(string dir)
        {
            const string atlasName = "T_Apple_SurfaceAtlas";
            string path = $"{dir}/{atlasName}.asset";
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (texture == null)
            {
                texture = new Texture2D(AtlasWidth, Tile, TextureFormat.RGBA32, true)
                    { name = atlasName, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
                var pixels = new Color32[AtlasWidth * Tile];
                for (int y = 0; y < Tile; y++)
                for (int x = 0; x < AtlasWidth; x++)
                {
                    float u = Mathf.Clamp01((x % Tile - Gutter) / (float)(Content - 1));
                    float v = Mathf.Clamp01((y - Gutter) / (float)(Content - 1));
                    pixels[y * AtlasWidth + x] = (x / Tile) switch
                    {
                        Skin => SkinColor(u, v),
                        Flesh => FleshColor(u, v),
                        _ => new Color(.29f, .15f, .062f)
                    };
                }
                texture.SetPixels32(pixels);
                texture.Apply(true);
                AssetDatabase.CreateAsset(texture, path);
            }
            return SaveMaterial($"{dir}/M_Apple_Surface.mat", Shader.Find("Universal Render Pipeline/Lit"), texture);
        }

        internal static Material FanMaterial(string dir, Texture atlas)
        {
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>($"{dir}/AppleFan.shader");
            return SaveMaterial($"{dir}/M_Apple_Fan.mat", shader, atlas);
        }

        private static Material SaveMaterial(string path, Shader shader, Texture atlas)
        {
            if (shader == null || atlas == null) throw new System.InvalidOperationException("Не найден шейдер или атлас яблока.");
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            bool fresh = mat == null;
            if (fresh) mat = new Material(shader);
            else mat.shader = shader;
            mat.SetTexture("_BaseMap", atlas);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", .27f);
            if (fresh) AssetDatabase.CreateAsset(mat, path);
            else EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Vector2 AtlasUv(int tile, float u, float v) => new Vector2(
            (tile * Tile + Gutter + .5f + Mathf.Clamp01(u) * (Content - 1)) / AtlasWidth,
            (Gutter + .5f + Mathf.Clamp01(v) * (Content - 1)) / Tile);

        internal static Mesh Build(float from, float to, bool center, out Vector3 origin)
        {
            var v = new List<Vector3>();
            var uv = new List<Vector2>();
            var triangles = new List<int>();
            int rings = Mathf.Max(4, Mathf.CeilToInt((to - from) * 24f));
            for (int ring = 0; ring <= rings; ring++)
            {
                float t = Mathf.Lerp(from, to, ring / (float)rings);
                for (int side = 0; side <= Sides; side++)
                {
                    float u = side / (float)Sides;
                    v.Add(Point(t, side == Sides ? 0f : u * Mathf.PI * 2f));
                    uv.Add(AtlasUv(Skin, u, t));
                }
            }

            for (int ring = 0; ring < rings; ring++)
            for (int side = 0; side < Sides; side++)
            {
                int a = ring * (Sides + 1) + side;
                int b = a + 1, c = a + Sides + 1, d = c + 1;
                triangles.Add(a); triangles.Add(c); triangles.Add(b);
                triangles.Add(b); triangles.Add(c); triangles.Add(d);
            }

            Cap(from, top: false);
            Cap(to, top: true);
            if (to >= 1f) Stem(v, uv, triangles);

            origin = Vector3.zero;
            if (center)
            {
                var bounds = new Bounds(v[0], Vector3.zero);
                foreach (Vector3 p in v) bounds.Encapsulate(p);
                origin = bounds.center;
                for (int i = 0; i < v.Count; i++) v[i] -= origin;
            }
            var m = new Mesh();
            m.SetVertices(v);
            m.SetUVs(0, uv);
            m.SetTriangles(triangles, 0);
            m.RecalculateNormals();
            Vector3[] normals = m.normals;
            for (int ring = 0; ring <= rings; ring++)
            {
                int first = ring * (Sides + 1), last = first + Sides;
                normals[first] = normals[last] = (normals[first] + normals[last]).normalized;
            }
            m.normals = normals;
            m.RecalculateBounds();
            return m;

            void Cap(float t, bool top)
            {
                int middle = v.Count;
                Vector3 c = Center(t);
                bool naturalEnd = t <= 0f || t >= 1f;
                Vector3 inset = naturalEnd ? Vector3.up * (top ? -.015f : .012f) : Vector3.zero;
                v.Add(c + inset);
                uv.Add(naturalEnd ? AtlasUv(Skin, .5f, t) : AtlasUv(Flesh, .5f, .5f));
                for (int side = 0; side <= Sides; side++)
                {
                    float u = side / (float)Sides;
                    Vector3 p = CapRim(t, u);
                    v.Add(p);
                    Vector3 d = (p - c) / (Radius * 2f);
                    uv.Add(naturalEnd ? AtlasUv(Skin, u, t) : AtlasUv(Flesh, d.x + .5f, d.z + .5f));
                }
                for (int i = 0; i < Sides; i++)
                {
                    int a = middle + 1 + i;
                    triangles.Add(middle); triangles.Add(top ? a + 1 : a); triangles.Add(top ? a : a + 1);
                }
            }
        }

        private static Vector3 CapRim(float t, float u) => Point(t, u >= 1f ? 0f : u * Mathf.PI * 2f);

        internal static Mesh Collision(float from, float to, Vector3 origin)
        {
            const int sides = 14;
            int rings = Mathf.Max(2, Mathf.CeilToInt((to - from) * 7f));
            var vertices = new List<Vector3>();
            var tris = new List<int>();
            for (int j = 0; j <= rings; j++)
            for (int side = 0; side < sides; side++)
                vertices.Add(CapRim(Mathf.Lerp(from, to, j / (float)rings), side / (float)sides) - origin);
            for (int j = 0; j < rings; j++)
            for (int side = 0; side < sides; side++)
            {
                int a = j * sides + side, b = j * sides + (side + 1) % sides;
                tris.Add(a); tris.Add(a + sides); tris.Add(b);
                tris.Add(b); tris.Add(a + sides); tris.Add(b + sides);
            }
            int last = rings * sides;
            for (int side = 1; side < sides - 1; side++)
            {
                tris.Add(0); tris.Add(side); tris.Add(side + 1);
                tris.Add(last); tris.Add(last + side + 1); tris.Add(last + side);
            }
            var mesh = new Mesh();
            mesh.SetVertices(vertices);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Vector3 Center(float t) =>
            new Vector3(.012f * (t - .5f), (t - .5f) * Height, -.009f * Mathf.Sin(Mathf.PI * t));

        private static Vector3 Point(float t, float angle)
        {
            float s = t * (Profile.Length - 1);
            int i = Mathf.Min(Profile.Length - 2, Mathf.FloorToInt(s));
            float blend = s - i;
            float a = Profile[i], b = Profile[i + 1];
            float slopeA = (b - Profile[Mathf.Max(0, i - 1)]) * .5f;
            float slopeB = (Profile[Mathf.Min(Profile.Length - 1, i + 2)] - a) * .5f;
            float smooth = blend * blend * (3f - 2f * blend);
            float r = Mathf.Lerp(a, b, smooth) + blend * (1f - blend) * ((1f - blend) * slopeA - blend * slopeB);
            float shoulders = .034f + .036f * Mathf.Abs(t - .5f) * 2f;
            r *= Radius * (1f + shoulders * Mathf.Cos(angle * 5f + .42f) + .022f * Mathf.Sin(angle * 3f - 2.6f * t));
            return Center(t) + new Vector3(r * Mathf.Cos(angle), 0f, r * .98f * Mathf.Sin(angle));
        }

        private static void Stem(List<Vector3> v, List<Vector2> uv, List<int> triangles)
        {
            int start = v.Count;
            const int segments = 8;
            Vector3 basePoint = Center(1f) - Vector3.up * .016f;
            Vector3 tip = basePoint + new Vector3(.017f, .061f, .009f);
            for (int ring = 0; ring < 2; ring++)
            for (int side = 0; side < segments; side++)
            {
                float angle = side * Mathf.PI * 2f / segments;
                float r = ring == 0 ? .010f : .0065f;
                v.Add((ring == 0 ? basePoint : tip) + new Vector3(r * Mathf.Cos(angle), 0f, r * Mathf.Sin(angle)));
                uv.Add(AtlasUv(Stalk, .5f, .5f));
            }

            int cap = v.Count;
            v.Add(tip);
            uv.Add(AtlasUv(Stalk, .5f, .5f));
            for (int side = 0; side < segments; side++)
            {
                int a = start + side, b = start + (side + 1) % segments;
                int c = a + segments, d = b + segments;
                triangles.Add(a); triangles.Add(c); triangles.Add(b);
                triangles.Add(b); triangles.Add(c); triangles.Add(d);
                triangles.Add(cap); triangles.Add(d); triangles.Add(c);
            }
        }

        internal static void ValidateCutFaces(Mesh mesh, bool hasBottomCut, bool hasTopCut)
        {
            if (mesh == null || mesh.subMeshCount != 1)
                throw new System.InvalidOperationException("Сначала пересобери яблоки пунктом 1.");
            Vector2[] uv = mesh.uv;
            Vector3[] normals = mesh.normals;
            int[] indices = mesh.GetTriangles(0);
            int top = 0, bottom = 0;
            for (int i = 0; i < indices.Length; i += 3)
            {
                if (!IsFlesh(indices[i]) || !IsFlesh(indices[i + 1]) || !IsFlesh(indices[i + 2])) continue;
                float y = normals[indices[i]].y;
                if (y > .99f) top++;
                if (y < -.99f) bottom++;
            }
            if (top != (hasTopCut ? Sides : 0) || bottom != (hasBottomCut ? Sides : 0))
                throw new System.InvalidOperationException($"Некорректные срезы в меше «{mesh.name}».");

            bool IsFlesh(int i) => uv[i].x > .25f && uv[i].x < .50f;
        }

        private static Color SkinColor(float u, float v)
        {
            float a = u * Mathf.PI * 2f;
            float streak = .5f + .5f * Mathf.Sin(a * 31f + 2.7f * Mathf.Sin(v * 4f + a * 5f));
            float haze = Mathf.PerlinNoise(CircleX(a, 2.4f, v * .9f), CircleY(a, 2.4f, v * 3.2f));
            float grain = Mathf.PerlinNoise(CircleX(a, 47f, 0f), CircleY(a, 47f, v * 130f));
            float blush = Mathf.Clamp01(.44f * haze + .21f * streak + .21f * Mathf.Cos(a - .8f));
            Color ruby = new Color(.59f, .085f, .063f);
            Color scarlet = new Color(.96f, .30f, .078f);
            Color peel = Color.Lerp(ruby, scarlet, .23f + .77f * blush);
            float crown = Mathf.SmoothStep(0f, 1f, (v - .73f) / .27f) * (.44f + .28f * haze);
            float heel = Mathf.SmoothStep(0f, 1f, (.17f - v) / .17f) * .28f;
            peel = Color.Lerp(peel, new Color(.96f, .69f, .24f), crown + heel);
            return Color.Lerp(peel, new Color(1f, .84f, .49f), Mathf.SmoothStep(0f, 1f, (grain - .75f) * 6f) * .55f);
        }

        private static float CircleX(float a, float radius, float offset) => 64f + radius * Mathf.Cos(a) + offset;
        private static float CircleY(float a, float radius, float offset) => 64f + radius * Mathf.Sin(a) + offset;

        private static Color FleshColor(float u, float v)
        {
            Vector2 p = new Vector2(u - .5f, v - .5f) * 2f;
            float angle = Mathf.Atan2(p.y, p.x), r = p.magnitude;
            float pores = Mathf.PerlinNoise(45f * u + 8.4f, 45f * v + 3.6f);
            float fibers = .5f + .5f * Mathf.Sin(angle * 67f + r * 42f);
            Color cream = Color.Lerp(new Color(.96f, .77f, .46f), new Color(1f, .955f, .77f),
                .89f - pores * .26f + fibers * .085f);
            float veins = Mathf.Exp(-Mathf.Pow((r - .16f - .038f * Mathf.Cos(angle * 5f)) / .021f, 2f));
            cream = Color.Lerp(cream, new Color(.88f, .67f, .39f), veins * .64f);
            for (int seed = 0; seed < 5; seed++)
            {
                float a = seed * Mathf.PI * 2f / 5f + .47f;
                var dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                Vector2 d = p - dir * .13f;
                float x = Vector2.Dot(d, dir) / .041f;
                float y = Vector2.Dot(d, new Vector2(-dir.y, dir.x)) / .015f;
                float mask = 1f - Mathf.SmoothStep(0f, 1f, (x * x + y * y - .68f) / .43f);
                cream = Color.Lerp(cream, new Color(.36f, .17f, .092f), mask * .94f);
            }
            return cream;
        }
    }
}
#endif
