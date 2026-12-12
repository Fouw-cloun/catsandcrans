#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using K = CatCooks.Food.CookRecipeBook.Kvass;

namespace CatCooks.Food
{
    internal static class CatCooksKvassBreadArt
    {
        internal struct Materials
        {
            public KvassBreadLook.Palette Fresh, Toasted, Burnt;
        }

        internal static Materials CreateMaterials(string folder)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) throw new InvalidOperationException("Не найден шейдер URP/Lit для хлеба.");
            Texture2D crumb = BreadTexture(folder, "CrumbGrain", true);
            Texture2D crust = BreadTexture(folder, "CrustGrain", false);
            CreateCharTextures(folder, out Texture2D charcoal, out Texture2D relief);

            return new Materials
            {
                Fresh = new KvassBreadLook.Palette
                {
                    Crumb = CreateMaterial(folder, "BreadCrumb", shader, crumb, new Color(0.98f, 0.86f, 0.68f)),
                    Crust = CreateMaterial(folder, "BreadCrust", shader, crust, new Color(0.65f, 0.35f, 0.15f)),
                },
                Toasted = new KvassBreadLook.Palette
                {
                    Crumb = CreateMaterial(folder, "BreadToastCrumb", shader, crumb, new Color(0.60f, 0.36f, 0.17f)),
                    Crust = CreateMaterial(folder, "BreadToast", shader, crust, new Color(0.33f, 0.155f, 0.065f)),
                },
                Burnt = new KvassBreadLook.Palette
                {
                    Crumb = CreateMaterial(folder, "BreadBurntCrumb", shader, charcoal, new Color(0.19f, 0.173f, 0.15f), relief),
                    Crust = CreateMaterial(folder, "BreadBurntCrust", shader, charcoal, new Color(0.145f, 0.132f, 0.12f), relief),
                },
            };
        }

        private static Material CreateMaterial(string folder, string name, Shader shader, Texture2D texture, Color tint, Texture2D relief = null)
        {
            string path = $"{folder}/{name}.mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(material, path);
            }
            material.SetTexture("_BaseMap", texture);
            material.SetColor("_BaseColor", tint);
            material.SetFloat("_Smoothness", 0.12f);
            if (relief != null)
            {
                material.SetTexture("_BumpMap", relief);
                material.SetFloat("_BumpScale", 1.65f);
                material.SetFloat("_Smoothness", 0.07f);
                material.EnableKeyword("_NORMALMAP");
            }
            EditorUtility.SetDirty(material);
            return material;
        }

        private static void CreateCharTextures(string folder, out Texture2D charcoal, out Texture2D relief)
        {
            string albedoPath = $"{folder}/BreadCharcoal.asset";
            string reliefPath = $"{folder}/BreadCharcoalNormal.png";
            charcoal = AssetDatabase.LoadAssetAtPath<Texture2D>(albedoPath);
            relief = AssetDatabase.LoadAssetAtPath<Texture2D>(reliefPath);
            if (charcoal != null && relief != null) return;

            const int size = 160, cells = 12;
            var random = new System.Random(6113);
            var sites = new Vector2[cells * cells];
            for (int i = 0; i < sites.Length; i++)
                sites[i] = new Vector2(.18f + (float)random.NextDouble() * .64f, .18f + (float)random.NextDouble() * .64f);

            var height = new float[size * size];
            var colors = new Color32[height.Length];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                Vector2 p = new Vector2(x, y) * (cells / (float)size);
                int px = (int)p.x, py = (int)p.y;
                float nearest = float.PositiveInfinity, second = float.PositiveInfinity;
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int ix = px + dx, iy = py + dy;
                    Vector2 site = sites[((iy + cells) % cells) * cells + (ix + cells) % cells] + new Vector2(ix, iy);
                    float d = (site - p).sqrMagnitude;
                    if (d < nearest) { second = nearest; nearest = d; }
                    else if (d < second) second = d;
                }
                float blister = Mathf.SmoothStep(0f, 1f, (Mathf.Sqrt(second) - Mathf.Sqrt(nearest)) * 5.2f);
                float grain = Mathf.PerlinNoise(x * .19f, y * .21f);
                int k = y * size + x;
                height[k] = blister * .73f + grain * .23f;
                byte shade = (byte)Mathf.RoundToInt((.21f + .56f * blister + .15f * grain) * 255f);
                colors[k] = new Color32(shade, shade, shade, 255);
            }

            if (charcoal == null)
            {
                charcoal = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = "BreadCharcoal", wrapMode = TextureWrapMode.Repeat };
                charcoal.SetPixels32(colors);
                charcoal.Apply(true);
                AssetDatabase.CreateAsset(charcoal, albedoPath);
            }
            if (relief != null) return;

            float At(int x, int y) => height[((y + size) % size) * size + (x + size) % size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                Vector3 n = new Vector3(At(x - 1, y) - At(x + 1, y), At(x, y - 1) - At(x, y + 1), .78f).normalized;
                colors[y * size + x] = new Color(n.x * .5f + .5f, n.y * .5f + .5f, n.z * .5f + .5f, 1f);
            }
            var normal = new Texture2D(size, size, TextureFormat.RGBA32, false, true);
            normal.SetPixels32(colors);
            normal.Apply();
            File.WriteAllBytes(reliefPath, normal.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(normal);
            AssetDatabase.ImportAsset(reliefPath, ImportAssetOptions.ForceSynchronousImport);
            if (AssetImporter.GetAtPath(reliefPath) is TextureImporter importer)
            {
                importer.textureType = TextureImporterType.NormalMap;
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.SaveAndReimport();
            }
            relief = AssetDatabase.LoadAssetAtPath<Texture2D>(reliefPath);
        }

        private static Texture2D BreadTexture(string folder, string name, bool crumb)
        {
            string path = $"{folder}/{name}.asset";
            Texture2D existing = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (existing != null) return existing;
            const int size = 160;
            var random = new System.Random(crumb ? 283 : 973);
            var shade = new float[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    shade[y * size + x] = 0.64f + 0.21f * Mathf.PerlinNoise(x / 27f, y / 22f)
                                               + 0.12f * Mathf.PerlinNoise(x / 3.8f, y / 4.7f)
                                               + 0.05f * (float)random.NextDouble();

            int holes = crumb ? 250 : 125;
            for (int i = 0; i < holes; i++)
            {
                int cx = random.Next(size), cy = random.Next(size);
                float radiusX = crumb && i % 7 == 0 ? 2f + 3f * (float)random.NextDouble() : 0.7f + 1.6f * (float)random.NextDouble();
                float radiusY = radiusX * (0.65f + 0.7f * (float)random.NextDouble());
                float strength = crumb ? 0.18f + 0.25f * (float)random.NextDouble() : 0.08f;
                int pad = Mathf.CeilToInt(Mathf.Max(radiusX, radiusY) * 1.3f);
                for (int dy = -pad; dy <= pad; dy++)
                    for (int dx = -pad; dx <= pad; dx++)
                    {
                        float px = dx / radiusX, py = dy / radiusY;
                        float d = Mathf.Sqrt(px * px + py * py);
                        int index = ((cy + dy + size) % size) * size + (cx + dx + size) % size;
                        shade[index] -= strength * Mathf.Clamp01((1.03f - d) * 2.1f);
                        if (crumb) shade[index] += 0.09f * Mathf.Clamp01(1f - 6f * Mathf.Abs(d - 1.04f)) * Mathf.Max(0f, -py);
                    }
            }

            var pixels = new Color32[shade.Length];
            for (int i = 0; i < pixels.Length; i++)
            {
                byte value = (byte)Mathf.RoundToInt(Mathf.Clamp01(shade[i]) * 255f);
                pixels[i] = new Color32(value, value, value, 255);
            }
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true)
            {
                name = name,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
            };
            texture.SetPixels32(pixels);
            texture.Apply(true);
            AssetDatabase.CreateAsset(texture, path);
            return texture;
        }

        internal static Mesh SliceMesh(Bounds whole, Vector3 axis, bool round, string name, int heel)
        {
            const int sides = 32;
            Vector3 across = Vector3.Cross(Vector3.up, axis);
            float radius = Mathf.Abs(Vector3.Dot(whole.extents, across)) * 0.97f;
            float height = whole.extents.y * 0.97f;
            float segmentHalf = Vector3.Dot(whole.extents, axis) / K.BreadPortions;
            float depth = segmentHalf * 0.96f;
            float[] length = { -depth, -depth * 0.66f, depth * 0.66f, depth };
            float[] bevel = { heel == -1 ? 0.79f : 0.95f, 1f, 1f, heel == 1 ? 0.79f : 0.95f };
            var outline = new Vector2[sides];
            for (int i = 0; i < sides; i++)
            {
                float angle = i * 2f * Mathf.PI / sides;
                float x = Mathf.Cos(angle), y = Mathf.Sin(angle);
                if (!round)
                {
                    x = Mathf.Sign(x) * Mathf.Pow(Mathf.Abs(x), 0.47f) * (0.95f + 0.07f * y);
                    y = Mathf.Sign(y) * Mathf.Pow(Mathf.Abs(y), 0.58f);
                }
                outline[i] = new Vector2(x, y);
            }

            var vertices = new List<Vector3>();
            var uv = new List<Vector2>();
            var crumb = new List<int>();
            var crust = new List<int>();

            Vector3 Position(Vector2 edge, float along) => across * (edge.x * radius) + Vector3.up * (edge.y * height) + axis * along;

            int Ring(float along, float scale, bool side, float row = 0f)
            {
                int start = vertices.Count;
                int count = side ? sides + 1 : sides;
                for (int i = 0; i < count; i++)
                {
                    Vector2 edge = outline[i % sides] * scale;
                    vertices.Add(Position(edge, along));
                    uv.Add(side ? new Vector2(2f * i / sides, row) : Vector2.one * 0.5f + edge * 0.5f);
                }
                return start;
            }

            int previous = Ring(length[0], bevel[0], true);
            for (int row = 1; row < length.Length; row++)
            {
                int current = Ring(length[row], bevel[row], true, (float)row / (length.Length - 1));
                for (int i = 0; i < sides; i++)
                {
                    Triangle(crust, previous + i, previous + i + 1, current + i + 1);
                    Triangle(crust, previous + i, current + i + 1, current + i);
                }
                previous = current;
            }

            for (int side = -1; side <= 1; side += 2)
            {
                bool heelEnd = side == heel;
                bool flip = side < 0;
                float scale = side < 0 ? bevel[0] : bevel[bevel.Length - 1];
                int outer = Ring(side * depth, scale, false);
                int inner = heelEnd ? outer : Ring(side * depth, scale * KvassBreadLook.CrumbInset, false);
                int centre = vertices.Count;
                vertices.Add(axis * (side * (heelEnd ? segmentHalf * 0.995f : depth)));
                uv.Add(Vector2.one * 0.5f);
                List<int> face = heelEnd ? crust : crumb;
                for (int i = 0; i < sides; i++)
                {
                    int next = (i + 1) % sides;
                    Triangle(face, centre, inner + i, inner + next, flip);
                    if (heelEnd) continue;
                    Triangle(crust, inner + i, outer + i, outer + next, flip);
                    Triangle(crust, inner + i, outer + next, inner + next, flip);
                }
            }

            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(crumb, 0);
            mesh.SetTriangles(crust, 1);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void Triangle(List<int> triangles, int a, int b, int c, bool flip = false)
        {
            triangles.Add(a);
            triangles.Add(flip ? c : b);
            triangles.Add(flip ? b : c);
        }
    }
}
#endif
