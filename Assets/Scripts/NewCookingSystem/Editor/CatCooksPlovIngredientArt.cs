#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace CatCooks.Food
{
    internal static partial class CatCooksPlovSupplySetup
    {
        private readonly struct Model
        {
            public readonly Mesh Mesh;
            public readonly Material[] Materials;

            public Model(Mesh mesh, Material[] materials)
            {
                Mesh = mesh;
                Materials = materials;
            }
        }

        private readonly struct Ring
        {
            public readonly float Height, X, Z;

            public Ring(float height, float x, float z)
            {
                Height = height;
                X = x;
                Z = z;
            }
        }

        private static Model RiceBagArt()
        {
            var mesh = new IngredientMesh(6);
            mesh.Lathe(Vector3.zero, Quaternion.identity, 24, .71f, .046f, new Ring[]
            {
                new(.022f,.009f,.009f), new(.022f,.232f,.177f), new(.083f,.300f,.214f),
                new(.271f,.286f,.221f), new(.418f,.264f,.199f), new(.507f,.219f,.167f),
                new(.570f,.232f,.179f), new(.602f,.222f,.165f), new(.586f,.193f,.148f),
                new(.522f,.186f,.140f), new(.512f,.006f,.006f),
            }, 1, 0, 0, 0, 1, 2, 2, 2, 1, 1);
            mesh.Panel(3, 0, .281f, .242f, .197f, .094f, .028f);
            mesh.Panel(2, 0, .194f, .237f, .184f, .008f, .025f);
            mesh.Panel(2, 0, .363f, .225f, .184f, .008f, .027f);
            mesh.Word("РИС", .016f, .003f, .267f, .244f, .194f, .028f, 4);
            for (int i = 0; i < 5; i++)
            {
                float x = (i - 2) * .029f;
                mesh.Panel(5, x, .214f + Mathf.Abs(i - 2) * .004f, .245f - Mathf.Abs(i - 2) * .002f,
                    .008f, .004f, 0);
            }
            return ModelOf("RiceSack", mesh,
                Paint("RiceOliveCloth", new(.29f,.42f,.27f), .04f),
                Paint("RiceDarkFold", new(.18f,.26f,.17f), .04f),
                Paint("RiceBinding", new(.65f,.43f,.21f), .14f),
                Paint("RiceCanvasLabel", new(.94f,.83f,.59f), .11f),
                Paint("RiceInk", new(.20f,.30f,.20f), .05f),
                Paint("RiceStitch", new(.70f,.51f,.28f), .08f));
        }

        private static Model RiceFillArt()
        {
            var mesh = new IngredientMesh(3);
            mesh.Lathe(Vector3.zero, Quaternion.identity, 20, .79f, .02f, new Ring[]
            {
                new(.551f,.004f,.004f), new(.553f,.193f,.148f), new(.584f,.121f,.092f), new(.593f,.005f,.005f),
            }, 0, 0, 1);
            var random = new System.Random(234);
            for (int i = 0; i < 66; i++)
            {
                float angle = (float)random.NextDouble() * 2f * Mathf.PI;
                float radius = Mathf.Sqrt((float)random.NextDouble()) * .93f;
                float x = Mathf.Cos(angle) * radius * .178f;
                float z = Mathf.Sin(angle) * radius * .136f;
                float y = .589f - radius * radius * .028f;
                float width = .77f + (float)random.NextDouble() * .39f;
                var grain = new Ring[]
                {
                    new(-.021f*width,.001f,.001f), new(-.012f*width,.006f,.005f),
                    new(.011f*width,.007f,.005f), new(.020f*width,.001f,.001f),
                };
                int shade = i % 4 == 0 ? 2 : 1;
                Quaternion rotation = Quaternion.Euler(i * 9f % 23f, i * 137.5f, 74f + i % 5 * 5f);
                mesh.Lathe(new(x,y,z), rotation, 6, 1f, 0f, grain, shade, shade, shade);
            }
            return ModelOf("RiceGrains", mesh,
                Paint("RiceFillBase", new(.82f,.72f,.52f), .10f),
                Paint("RiceOatIvory", new(.99f,.94f,.81f), .22f),
                Paint("RicePearl", new(.91f,.86f,.72f), .30f));
        }

        private static Model ZiraJarArt()
        {
            var mesh = new IngredientMesh(5);
            mesh.Lathe(Vector3.zero, Quaternion.identity, 24, 1f, 0f, new Ring[]
            {
                new(.010f,.002f,.002f), new(.010f,.101f,.101f), new(.027f,.119f,.119f),
                new(.085f,.122f,.122f), new(.091f,.123f,.123f), new(.223f,.123f,.123f),
                new(.232f,.121f,.121f), new(.268f,.105f,.105f), new(.284f,.095f,.095f),
                new(.288f,.002f,.002f),
            }, 0, 1, 0, 3, 2, 3, 0, 1, 1);
            mesh.Panel(3, 0, .156f, .127f, .083f, .045f, .028f);
            mesh.Word("ЗИРА", .0064f, 0, .156f, .129f, .083f, .028f, 4);
            return ModelOf("ZiraJar", mesh,
                Paint("ZiraBrownGlass", new(.42f,.23f,.13f), .66f),
                Paint("ZiraGlassEdge", new(.56f,.29f,.14f), .57f),
                Paint("ZiraLabelBand", new(.42f,.50f,.26f), .18f),
                Paint("ZiraLabel", new(.90f,.83f,.59f), .15f),
                Paint("ZiraLabelInk", new(.27f,.15f,.09f), .14f));
        }

        private static Model ZiraLidArt()
        {
            var mesh = new IngredientMesh(3);
            mesh.Lathe(Vector3.zero, Quaternion.identity, 24, 1f, .045f, new Ring[]
            {
                new(.273f,.090f,.090f), new(.278f,.103f,.103f), new(.315f,.103f,.103f),
                new(.326f,.092f,.092f), new(.326f,.002f,.002f),
            }, 0, 1, 0, 0);
            for (int i = 0; i < 7; i++)
            {
                float a = i * 2.399963f;
                float r = .024f * Mathf.Sqrt(i);
                mesh.Lathe(new Vector3(Mathf.Cos(a)*r,0,Mathf.Sin(a)*r), Quaternion.identity, 8, 1f, 0f, new Ring[]
                {
                    new(.327f,.010f,.010f), new(.327f,.001f,.001f)
                }, 2);
            }
            return ModelOf("ZiraLid", mesh,
                Paint("ZiraBrassCap", new(.51f,.31f,.105f), .48f, .35f),
                Paint("ZiraCapRidge", new(.71f,.49f,.20f), .39f, .28f),
                Paint("ZiraSifterHoles", new(.18f,.12f,.077f), .24f));
        }

        private static Model TailFatArt()
        {
            var mesh = new IngredientMesh(3);
            mesh.Lathe(new Vector3(-.06f,0,0), Quaternion.Euler(0,12,0), 22, .82f, .12f, new Ring[]
            {
                new(.017f,.015f,.018f), new(.028f,.208f,.133f), new(.061f,.265f,.152f),
                new(.134f,.259f,.159f), new(.208f,.184f,.125f), new(.247f,.102f,.086f),
                new(.255f,.002f,.003f),
            }, 2, 2, 1, 0, 0, 0);
            mesh.Lathe(new Vector3(.123f,0,.033f), Quaternion.Euler(1,-20,-6), 18, .92f, .10f, new Ring[]
            {
                new(.038f,.005f,.005f), new(.053f,.114f,.085f), new(.105f,.176f,.134f),
                new(.186f,.140f,.108f), new(.223f,.079f,.067f), new(.235f,.003f,.003f),
            }, 2, 1, 0, 0, 0);
            return ModelOf("TailFat", mesh,
                Paint("TailFatIvory", new(.99f,.88f,.72f), .32f),
                Paint("TailFatCreamEdge", new(.95f,.71f,.49f), .28f),
                Paint("TailFatSoftPink", new(.82f,.52f,.39f), .25f));
        }

        private static Model BarberryArt()
        {
            var mesh = new IngredientMesh(4);
            var stems = new Vector3[]
            {
                new(-.100f,.055f,-.044f), new(.079f,.049f,-.051f), new(.028f,.041f,.058f),
                new(-.077f,.093f,.038f), new(.099f,.095f,.038f), new(-.002f,.128f,-.004f),
            };
            for (int i = 0; i < stems.Length; i++)
            {
                Quaternion tilt = Quaternion.Euler(i * 14f - 19f, i * 52f, 66f + (i % 3) * 13f);
                int skin = i % 3;
                mesh.Lathe(stems[i], tilt, 10, 1.07f, .113f, new Ring[]
                {
                    new(-.073f,.004f,.004f), new(-.056f,.032f,.029f), new(-.019f,.039f,.034f),
                    new(.013f,.035f,.032f), new(.046f,.031f,.029f), new(.067f,.017f,.015f),
                    new(.073f,.005f,.005f),
                }, 3, skin, skin, skin, skin, 3);
            }
            return ModelOf("BarberryCluster", mesh,
                Paint("BerryBurgundy", new(.49f,.066f,.094f), .24f),
                Paint("BerryBrick", new(.67f,.14f,.155f), .31f),
                Paint("BerryWine", new(.40f,.08f,.118f), .28f),
                Paint("BerryDriedEnds", new(.24f,.078f,.080f), .16f));
        }

        private static Material Paint(string asset, Color color, float shine, float metal = 0f)
        {
            string path = Root + "/M_" + asset + ".mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Lit");
                if (shader == null) throw new InvalidOperationException("Не найден Universal Render Pipeline/Lit.");
                material = new Material(shader) { name = asset };
                AssetDatabase.CreateAsset(material, path);
            }
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Smoothness", shine);
            material.SetFloat("_Metallic", metal);
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Model ModelOf(string name, IngredientMesh builder, params Material[] materials)
        {
            string path = Root + "/" + name + "_Mesh.asset";
            Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            bool create = mesh == null;
            if (create) mesh = new Mesh { name = name };
            builder.Write(mesh);
            if (create) AssetDatabase.CreateAsset(mesh, path);
            else EditorUtility.SetDirty(mesh);
            return new Model(mesh, materials);
        }

        private sealed class IngredientMesh
        {
            private readonly List<Vector3> _vertices = new();
            private readonly List<int>[] _triangles;

            public IngredientMesh(int slots)
            {
                _triangles = new List<int>[slots];
                for (int i = 0; i < slots; i++) _triangles[i] = new List<int>();
            }

            public void Lathe(Vector3 center, Quaternion rotation, int sides, float exponent, float folds,
                Ring[] rings, params int[] slots)
            {
                int start = _vertices.Count;
                for (int row = 0; row < rings.Length; row++)
                    for (int i = 0; i < sides; i++)
                    {
                        float a = i * 2f * Mathf.PI / sides;
                        float wave = 1f + folds * (.74f * Mathf.Sin(a * 3f + row * .58f) + .26f * Mathf.Cos(a * 7f));
                        float x = Mathf.Sin(a), z = Mathf.Cos(a);
                        var p = new Vector3(Mathf.Sign(x) * Mathf.Pow(Mathf.Abs(x), exponent) * rings[row].X * wave,
                            rings[row].Height, Mathf.Sign(z) * Mathf.Pow(Mathf.Abs(z), exponent) * rings[row].Z * wave);
                        _vertices.Add(center + rotation * p);
                    }
                for (int row = 0; row < slots.Length; row++)
                    for (int i = 0; i < sides; i++)
                    {
                        int b = start + row * sides;
                        int right = (i + 1) % sides;
                        Quad(slots[row], b + i, b + right, b + right + sides, b + i + sides);
                    }
            }

            public void Panel(int slot, float x, float y, float z, float w, float h, float bow)
            {
                int strips = bow > 0f ? 12 : 1;
                for (int i = 0; i < strips; i++)
                {
                    float left = Mathf.Lerp(x - w, x + w, i / (float)strips);
                    float right = Mathf.Lerp(x - w, x + w, (i + 1f) / strips);
                    PanelBounds(slot, left, right, y-h, y+h, z, w, bow);
                }
            }

            public void Word(string word, float pixel, float x, float y, float z, float width, float bow, int slot)
            {
                float left = x - (word.Length * 6 - 1) * pixel * .5f;
                float top = y + 3.5f * pixel;
                for (int letter = 0; letter < word.Length; letter++)
                {
                    string pattern = Glyph(word[letter]);
                    for (int row = 0; row < 7; row++)
                        for (int col = 0; col < 5; col++)
                        {
                            if (pattern[row * 5 + col] != '#') continue;
                            float px = left + (letter * 6 + col) * pixel;
                            float py = top - row * pixel;
                            PanelBounds(slot, px, px + pixel, py - pixel, py, z, width, bow);
                        }
                }
            }

            private void PanelBounds(int slot, float left, float right, float bottom, float top,
                float z, float width, float bow)
            {
                int v = _vertices.Count;
                float lz = z - bow * (left / width) * (left / width);
                float rz = z - bow * (right / width) * (right / width);
                _vertices.Add(new Vector3(left, bottom, lz));
                _vertices.Add(new Vector3(right, bottom, rz));
                _vertices.Add(new Vector3(right, top, rz));
                _vertices.Add(new Vector3(left, top, lz));
                Quad(slot, v, v + 1, v + 2, v + 3);
            }

            private static string Glyph(char letter) => letter switch
            {
                'Р' => "####." + "#...#" + "#...#" + "####." + "#...." + "#...." + "#....",
                'И' => "#...#" + "#..##" + "#..##" + "#.#.#" + "##..#" + "##..#" + "#...#",
                'С' => ".####" + "#...." + "#...." + "#...." + "#...." + "#...." + ".####",
                'З' => "####." + "....#" + "....#" + ".###." + "....#" + "....#" + "####.",
                'А' => ".###." + "#...#" + "#...#" + "#####" + "#...#" + "#...#" + "#...#",
                _ => throw new ArgumentOutOfRangeException(nameof(letter))
            };

            private void Quad(int slot, int a, int b, int c, int d)
            {
                List<int> t = _triangles[slot];
                t.Add(a); t.Add(b); t.Add(c);
                t.Add(a); t.Add(c); t.Add(d);
            }

            public void Write(Mesh mesh)
            {
                mesh.Clear();
                mesh.SetVertices(_vertices);
                mesh.subMeshCount = _triangles.Length;
                for (int i = 0; i < _triangles.Length; i++) mesh.SetTriangles(_triangles[i], i, false);
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
            }
        }
    }
}
#endif
