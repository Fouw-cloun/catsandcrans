using System.Collections.Generic;
using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// Лаборатория 4 принципиально разных направлений арт-дирекшена (с нуля, на чистых керамических тарелках):
    ///   1. Bento Story     — бархатная пастель, мягкая «подушечка», кубик масла и листик зелени, ноль пластика.
    ///   2. Ghibli Кацу     — живописные ступени, тонкий тёплый контур, нарезка с розовой сочной серединкой + соус.
    ///   3. Overcooked Toy  — чистые сочные цвета, чёткие подпалины гриля, максимум читаемости с 5 метров.
    ///   4. Cozy Диорама    — матовая рельефная корочка + контрастно глянцевая подливка/масло сверху.
    /// На каждой тарелке: сырая котлета + готовая котлета + горка пюре, чтобы сразу оценивать и кусок, и кучку.
    /// </summary>
    internal static class CutletArtDirectionLab
    {
        private const string ShaderPath = "PattyArt/CutletDirectionLab";

        internal static void Build(Transform parent, float step, bool labels)
        {
            Shader sh = Resources.Load<Shader>(ShaderPath);
            if (sh == null || !sh.isSupported) return;

            var root = new GameObject("Арт-направления (4 стиля с нуля)").transform;
            root.SetParent(parent, false);
            float z = -Mathf.Max(1.35f, step * 3.1f);
            root.localPosition = new Vector3(0f, 0f, z);

            float spacing = Mathf.Max(0.76f, step * 1.48f);
            string[] titles =
            {
                "1. Bento Story\n(бархат + масло)",
                "2. Ghibli Кацу\n(разрез + тёплый контур)",
                "3. Overcooked Toy\n(чистый 3D + гриль)",
                "4. Cozy Диорама\n(мат + глянец соуса)"
            };

            Mesh plateMesh = BuildPlateMesh(0.28f, 0.032f);

            for (int mode = 0; mode < 4; mode++)
            {
                var station = new GameObject("Направление " + (mode + 1)).transform;
                station.SetParent(root, false);
                station.localPosition = new Vector3(mode * spacing, 0f, 0f);

                // 1. Чистая тёплая керамическая тарелка (контраст к оранжевому полу!)
                Material plateMat = MakeMat(sh, mode,
                    mode == 1 ? new Color(0.96f, 0.94f, 0.89f) : new Color(0.97f, 0.95f, 0.91f),
                    new Color(0.86f, 0.81f, 0.74f),
                    new Color(0.76f, 0.68f, 0.66f),
                    new Color(0.68f, 0.58f, 0.56f),
                    gloss: 0.08f, grainScale: 8f, grainStr: 0.04f,
                    outline: mode == 1 ? 0.0022f : 0f);
                SpawnPart(station, "Тарелка", plateMesh, plateMat, Vector3.zero, Quaternion.identity, Vector3.one);

                // 2. Горка пюре слева-сзади на тарелке (видим, как кучка работает в этом же стиле!)
                Mesh pureeMesh = BuildPureeSwirlMesh(0.095f, 0.052f, mode);
                Material pureeMat = MakeMat(sh, mode,
                    new Color(0.98f, 0.88f, 0.56f),
                    new Color(0.92f, 0.78f, 0.42f),
                    new Color(0.82f, 0.62f, 0.44f),
                    new Color(0.74f, 0.52f, 0.34f),
                    gloss: mode == 3 ? 0.14f : 0.04f, grainScale: 16f, grainStr: mode == 2 ? 0.05f : 0.14f,
                    outline: mode == 1 ? 0.0018f : 0f);
                SpawnPart(station, "Пюре", pureeMesh, pureeMat, new Vector3(-0.085f, 0.016f, 0.065f), Quaternion.identity, Vector3.one);

                // Маленький кусочек масла в пюре
                Material butterMat = MakeMat(sh, mode,
                    new Color(1.00f, 0.92f, 0.48f),
                    new Color(0.96f, 0.80f, 0.32f),
                    new Color(0.84f, 0.64f, 0.36f),
                    new Color(0.76f, 0.54f, 0.28f),
                    gloss: 0.28f, grainScale: 10f, grainStr: 0.03f,
                    outline: mode == 1 ? 0.0014f : 0f);
                Mesh butterMesh = BuildRoundedBoxMesh(0.030f, 0.014f, 0.030f);
                SpawnPart(station, "МаслоПюре", butterMesh, butterMat, new Vector3(-0.085f, 0.064f, 0.065f), Quaternion.Euler(4f, 22f, -6f), Vector3.one);

                // 3. Сырая сформированная котлета справа-сзади (чтобы видеть и сырую стадию!)
                Mesh rawMesh = BuildPattyMesh(0.072f, 0.034f, 0.056f, mode, isFried: false, seed: 10 + mode);
                Material rawMat = MakeMat(sh, mode,
                    mode == 0 ? new Color(0.90f, 0.52f, 0.48f) : new Color(0.86f, 0.44f, 0.40f),
                    new Color(0.74f, 0.34f, 0.32f),
                    new Color(0.70f, 0.44f, 0.44f),
                    new Color(0.56f, 0.26f, 0.28f),
                    gloss: 0f, // ноль пластикового блеска на сыром мясе!
                    grainScale: mode == 2 ? 12f : 22f,
                    grainStr: mode == 2 ? 0.08f : 0.24f,
                    outline: mode == 1 ? 0.0020f : 0f);
                SpawnPart(station, "Сырая", rawMesh, rawMat, new Vector3(0.095f, 0.016f, 0.068f), Quaternion.Euler(0f, -18f, 0f), Vector3.one);

                // 4. ГЛАВНАЯ ГОТОВАЯ КОТЛЕТА в центре-спереди (уникальная геометрия и акценты для каждого направления!)
                BuildHeroCutlet(station, sh, mode, butterMesh, butterMat);

                if (labels)
                {
                    var tag = new GameObject("Подпись").transform;
                    tag.SetParent(station, false);
                    tag.localPosition = new Vector3(0f, 0.24f, 0f);
                    var text = tag.gameObject.AddComponent<TextMesh>();
                    text.text = titles[mode];
                    text.anchor = TextAnchor.MiddleCenter;
                    text.alignment = TextAlignment.Center;
                    text.fontSize = 46;
                    text.characterSize = Mathf.Min(0.0095f, step * 0.017f);
                    text.color = new Color(1f, 0.94f, 0.72f);
                    CCStyleStandBillboard.SetFont(text);
                    tag.gameObject.AddComponent<CCStyleStandBillboard>();
                }
            }
        }

        private static void BuildHeroCutlet(Transform station, Shader sh, int mode, Mesh butterMesh, Material butterMat)
        {
            Vector3 pos = new Vector3(0.01f, 0.017f, -0.068f);

            if (mode == 0)
            {
                // ═══ 1. BENTO STORY: бархатная пухлая «подушечка» + тающий кубик масла + листик зелени ═══
                Mesh mesh = BuildPattyMesh(0.115f, 0.048f, 0.084f, mode, isFried: true, seed: 100);
                Material mat = MakeMat(sh, mode,
                    new Color(0.92f, 0.62f, 0.28f),  // мягкий медово-золотистый верх
                    new Color(0.74f, 0.40f, 0.16f),  // румяный поджаристый бортик
                    new Color(0.74f, 0.50f, 0.46f),  // фирменная пыльно-розовая тень Bento
                    new Color(0.58f, 0.28f, 0.24f),  // уютная контактная мини-тень
                    gloss: 0.05f, grainScale: 26f, grainStr: 0.22f, outline: 0f);
                SpawnPart(station, "Котлета_Bento", mesh, mat, pos, Quaternion.Euler(0f, 10f, 0f), Vector3.one);

                // Кубик масла сверху + 2 милых листика зелени
                SpawnPart(station, "Масло", butterMesh, butterMat, pos + new Vector3(0f, 0.046f, 0f), Quaternion.Euler(3f, 28f, -4f), Vector3.one * 1.15f);
                Material herbMat = MakeMat(sh, mode, new Color(0.36f, 0.72f, 0.30f), new Color(0.24f, 0.54f, 0.22f),
                    new Color(0.55f, 0.66f, 0.48f), new Color(0.36f, 0.48f, 0.30f), 0.06f, 14f, 0.08f, 0f);
                Mesh leaf = BuildLeafMesh(0.036f, 0.018f);
                SpawnPart(station, "Лист1", leaf, herbMat, pos + new Vector3(0.022f, 0.053f, 0.008f), Quaternion.Euler(14f, 35f, -12f), Vector3.one);
                SpawnPart(station, "Лист2", leaf, herbMat, pos + new Vector3(-0.016f, 0.052f, -0.010f), Quaternion.Euler(12f, -125f, 10f), Vector3.one * 0.85f);
            }
            else if (mode == 1)
            {
                // ═══ 2. GHIBLI КАЦУ: нарезанные ломтики с сочной розовой серединкой + тонкий контур + полоски соуса ═══
                Material crustMat = MakeMat(sh, mode,
                    new Color(0.92f, 0.56f, 0.20f),
                    new Color(0.68f, 0.30f, 0.10f),
                    new Color(0.64f, 0.38f, 0.34f),
                    new Color(0.50f, 0.24f, 0.18f),
                    gloss: 0.08f, grainScale: 30f, grainStr: 0.38f, outline: 0.0022f);
                Material insideMat = MakeMat(sh, mode,
                    new Color(0.92f, 0.64f, 0.60f), // нежная розовая серединка на срезе!
                    new Color(0.84f, 0.52f, 0.48f),
                    new Color(0.72f, 0.48f, 0.48f),
                    new Color(0.60f, 0.36f, 0.36f),
                    gloss: 0.22f, grainScale: 18f, grainStr: 0.12f, outline: 0.0014f);
                Material sauceMat = MakeMat(sh, mode,
                    new Color(0.32f, 0.13f, 0.07f),
                    new Color(0.22f, 0.08f, 0.04f),
                    new Color(0.45f, 0.25f, 0.20f),
                    new Color(0.35f, 0.18f, 0.14f),
                    gloss: 0.82f, grainScale: 10f, grainStr: 0.04f, outline: 0.0012f);

                Mesh sliceCrust = BuildKatsuSliceMesh(0.036f, 0.044f, 0.082f, false);
                Mesh sliceMeat  = BuildKatsuSliceMesh(0.037f, 0.031f, 0.064f, true);
                for (int k = -2; k <= 2; k++)
                {
                    float xOff = k * 0.042f;
                    float zOff = Mathf.Abs(k) * -0.004f;
                    float tilt = k == 2 ? -14f : -4f; // крайний ломтик чуть наклонён — виден розовый срез!
                    Vector3 sp = pos + new Vector3(xOff, 0.002f, zOff);
                    Quaternion sr = Quaternion.Euler(0f, 8f, tilt);
                    SpawnPart(station, "Ломоть_" + k, sliceCrust, crustMat, sp, sr, Vector3.one);
                    SpawnPart(station, "Срез_" + k, sliceMeat, insideMat, sp + new Vector3(0.002f, 0.005f, 0f), sr, Vector3.one);
                }
                // Зигзаг глянцевого соуса тонkацу поверх ломтиков
                Mesh ribbon = BuildSauceRibbonMesh(0.16f, 0.028f);
                SpawnPart(station, "Соус", ribbon, sauceMat, pos + new Vector3(0f, 0.045f, 0f), Quaternion.Euler(0f, 8f, 0f), Vector3.one);
            }
            else if (mode == 2)
            {
                // ═══ 3. OVERCOOKED TOY: чистая сочная пухлая котлета + чёткие полоски гриля + веточка зелени ═══
                Mesh mesh = BuildPattyMesh(0.118f, 0.050f, 0.086f, mode, isFried: true, seed: 300);
                Material mat = MakeMat(sh, mode,
                    new Color(0.86f, 0.46f, 0.18f),
                    new Color(0.64f, 0.28f, 0.10f),
                    new Color(0.66f, 0.38f, 0.34f),
                    new Color(0.52f, 0.24f, 0.18f),
                    gloss: 0.10f, grainScale: 14f, grainStr: 0.10f, outline: 0f);
                SpawnPart(station, "Котлета_Toy", mesh, mat, pos, Quaternion.Euler(0f, -8f, 0f), Vector3.one);

                // Чёткие аппетитные полоски-подпалины от сковороды/гриля
                Material searMat = MakeMat(sh, mode,
                    new Color(0.36f, 0.15f, 0.07f),
                    new Color(0.28f, 0.11f, 0.05f),
                    new Color(0.50f, 0.30f, 0.26f),
                    new Color(0.40f, 0.20f, 0.16f),
                    gloss: 0.15f, grainScale: 10f, grainStr: 0.05f, outline: 0f);
                Mesh bar = BuildRoundedBoxMesh(0.014f, 0.007f, 0.125f);
                for (int b = -1; b <= 1; b++)
                {
                    SpawnPart(station, "Гриль_" + b, bar, searMat,
                        pos + new Vector3(b * 0.044f, 0.046f - Mathf.Abs(b) * 0.003f, 0f),
                        Quaternion.Euler(0f, 24f, b * -7f), Vector3.one);
                }
            }
            else
            {
                // ═══ 4. COZY ДИОРАМА: матовая рельефная золотистая корочка + по-настоящему глянцевая лужица подливки ═══
                Mesh mesh = BuildPattyMesh(0.116f, 0.048f, 0.086f, mode, isFried: true, seed: 400);
                Material mat = MakeMat(sh, mode,
                    new Color(0.88f, 0.52f, 0.20f),
                    new Color(0.64f, 0.28f, 0.10f),
                    new Color(0.62f, 0.36f, 0.34f),
                    new Color(0.48f, 0.22f, 0.18f),
                    gloss: 0.04f, // сама корочка МАТОВАЯ хрустящая!
                    grainScale: 34f, grainStr: 0.42f, outline: 0f);
                SpawnPart(station, "Котлета_Диорама", mesh, mat, pos, Quaternion.Euler(0f, 6f, 0f), Vector3.one);

                // Глянцевая лужица тёплой мясной подливки поверх матовой котлеты (максимальный контраст мат vs глянец!)
                Mesh gravyMesh = BuildGravyCapMesh(0.072f, 0.016f, 0.052f);
                Material gravyMat = MakeMat(sh, mode,
                    new Color(0.42f, 0.16f, 0.08f),
                    new Color(0.30f, 0.10f, 0.05f),
                    new Color(0.48f, 0.24f, 0.20f),
                    new Color(0.38f, 0.18f, 0.14f),
                    gloss: 0.95f, grainScale: 8f, grainStr: 0.04f, outline: 0f);
                SpawnPart(station, "Подливка", gravyMesh, gravyMat, pos + new Vector3(-0.006f, 0.036f, 0.004f), Quaternion.Euler(0f, 15f, 0f), Vector3.one);

                Material herbMat = MakeMat(sh, mode, new Color(0.30f, 0.68f, 0.26f), new Color(0.20f, 0.48f, 0.18f),
                    new Color(0.48f, 0.62f, 0.42f), new Color(0.34f, 0.46f, 0.28f), 0.12f, 14f, 0.08f, 0f);
                Mesh leaf = BuildLeafMesh(0.038f, 0.019f);
                SpawnPart(station, "Зелень", leaf, herbMat, pos + new Vector3(0.008f, 0.052f, -0.004f), Quaternion.Euler(10f, -25f, 8f), Vector3.one);
            }
        }

        private static Material MakeMat(Shader sh, int mode, Color baseCol, Color edgeCol, Color shadowTint, Color bottomTint,
                                        float gloss, float grainScale, float grainStr, float outline)
        {
            var m = new Material(sh) { name = "DirLab_" + mode, hideFlags = HideFlags.HideAndDontSave };
            m.SetFloat("_Mode", mode);
            m.SetColor("_BaseColor", baseCol);
            m.SetColor("_EdgeColor", edgeCol);
            m.SetColor("_ShadowTint", shadowTint);
            m.SetColor("_BottomTint", bottomTint);
            m.SetFloat("_Gloss", gloss);
            m.SetFloat("_GrainScale", grainScale);
            m.SetFloat("_GrainStrength", grainStr);
            m.SetFloat("_OutlineWidth", outline);
            m.SetColor("_OutlineColor", new Color(0.28f, 0.13f, 0.09f));
            return m;
        }

        private static void SpawnPart(Transform parent, string name, Mesh mesh, Material mat, Vector3 pos, Quaternion rot, Vector3 scale)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            go.transform.localScale = scale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            go.AddComponent<PattySampleMesh>().Mesh = mesh;
        }

        // ───────────────────────── ПРОЦЕДУРНЫЕ 3D-МЕШИ С НУЛЯ ─────────────────────────

        private static Mesh BuildPattyMesh(float rx, float h, float rz, int mode, bool isFried, int seed)
        {
            const int rings = 14, segs = 36;
            var verts = new List<Vector3>();
            var cols = new List<Color>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            float bumpAmp = !isFried ? 0.025f : (mode == 2 ? 0.018f : mode == 0 ? 0.032f : 0.052f);

            for (int r = 0; r <= rings; r++)
            {
                float phi = (float)r / rings * Mathf.PI; // 0 = top, PI = bottom
                float sinP = Mathf.Max(0f, Mathf.Sin(phi));
                float cosP = Mathf.Cos(phi);
                // Пухлый «подушечный» профиль (плоское устойчивое дно, округлый высокий бок, мягкий купол)
                float yNorm = cosP >= 0f ? Mathf.Pow(Mathf.Max(0f, cosP), 0.72f) * 0.55f + 0.45f
                                         : (1f - Mathf.Pow(Mathf.Max(0f, -cosP), 0.55f)) * 0.45f;
                float radScale = sinP > 1e-5f ? Mathf.Pow(sinP, 0.80f) : 0f;

                for (int s = 0; s <= segs; s++)
                {
                    float th = (float)s / segs * Mathf.PI * 2f;
                    float cx = Mathf.Cos(th), cz = Mathf.Sin(th);
                    float b1 = Mathf.Sin(cx * 5.2f + seed + cz * 3.7f) * Mathf.Cos(cz * 4.8f - cx * 2.9f + yNorm * 4f);
                    float b2 = Mathf.Sin(cx * 11.4f - cz * 9.8f + seed * 1.7f) * 0.45f;
                    float wave = b1 + b2;
                    float rad = radScale * (1f + wave * bumpAmp);
                    float x = cx * rx * rad;
                    float z = cz * rz * rad;
                    float y = yNorm * h + wave * h * bumpAmp * 0.45f;
                    if (y < 0f) y = 0f;

                    verts.Add(new Vector3(x, y, z));
                    // Светлее на макушке, слегка теплее/румянее к краю; альфа = cavity AO для мини-теней!
                    float cav = Mathf.Clamp01(0.65f + wave * 0.28f);
                    float topLift = Mathf.Lerp(0.92f, 1.06f, yNorm);
                    cols.Add(new Color(topLift, topLift, topLift, cav));
                    uvs.Add(new Vector2(radScale, yNorm));
                }
            }

            int rowLen = segs + 1;
            for (int r = 0; r < rings; r++)
            {
                for (int s = 0; s < segs; s++)
                {
                    int a = r * rowLen + s;
                    int b = a + 1;
                    int c = a + rowLen;
                    int d = c + 1;
                    tris.Add(a); tris.Add(b); tris.Add(c);
                    tris.Add(b); tris.Add(d); tris.Add(c);
                }
            }

            var m = new Mesh { name = "PattyScratch_" + mode, hideFlags = HideFlags.DontSave };
            m.SetVertices(verts); m.SetColors(cols); m.SetUVs(0, uvs); m.SetTriangles(tris, 0);
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        private static Mesh BuildKatsuSliceMesh(float thickness, float height, float depth, bool isInnerMeat)
        {
            // Округлый «хлебный» срез ломтика кацу
            const int segs = 24;
            float hx = thickness * 0.5f, hy = height * 0.5f, hz = depth * 0.5f;
            var verts = new List<Vector3>();
            var cols = new List<Color>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            // Профиль сечения (в плоскости YZ) выдавливается вдоль X
            Vector2[] ring = new Vector2[segs];
            for (int i = 0; i < segs; i++)
            {
                float a = (float)i / segs * Mathf.PI * 2f;
                float cz = Mathf.Cos(a), cy = Mathf.Sin(a);
                float bump = isInnerMeat ? 0f : Mathf.Sin(a * 7f) * 0.045f + Mathf.Cos(a * 11f) * 0.025f;
                float z = Mathf.Sign(cz) * Mathf.Pow(Mathf.Abs(cz), 0.78f) * hz * (1f + bump);
                float y = (Mathf.Sign(cy) * Mathf.Pow(Mathf.Abs(cy), 0.82f) * 0.5f + 0.5f) * height * (1f + bump * 0.5f);
                ring[i] = new Vector2(z, y);
            }

            // Боковая оболочка (хрустящая корочка)
            if (!isInnerMeat)
            {
                for (int i = 0; i < segs; i++)
                {
                    int n = (i + 1) % segs;
                    int v0 = verts.Count;
                    Vector2 p0 = ring[i], p1 = ring[n];
                    verts.Add(new Vector3(-hx, p0.y, p0.x)); uvs.Add(new Vector2(0.85f, p0.y / height)); cols.Add(Color.white);
                    verts.Add(new Vector3( hx, p0.y, p0.x)); uvs.Add(new Vector2(0.85f, p0.y / height)); cols.Add(Color.white);
                    verts.Add(new Vector3( hx, p1.y, p1.x)); uvs.Add(new Vector2(0.85f, p1.y / height)); cols.Add(Color.white);
                    verts.Add(new Vector3(-hx, p1.y, p1.x)); uvs.Add(new Vector2(0.85f, p1.y / height)); cols.Add(Color.white);
                    tris.Add(v0); tris.Add(v0 + 2); tris.Add(v0 + 1);
                    tris.Add(v0); tris.Add(v0 + 3); tris.Add(v0 + 2);
                }
            }

            // Торцы (слева -hx и справа +hx)
            for (int side = -1; side <= 1; side += 2)
            {
                float x = side * hx;
                int center = verts.Count;
                verts.Add(new Vector3(x, hy, 0f));
                uvs.Add(new Vector2(0.1f, 0.5f));
                cols.Add(Color.white);
                for (int i = 0; i < segs; i++)
                {
                    verts.Add(new Vector3(x, ring[i].y, ring[i].x));
                    uvs.Add(new Vector2(0.9f, ring[i].y / height));
                    cols.Add(new Color(0.96f, 0.94f, 0.94f, 1f));
                }
                for (int i = 0; i < segs; i++)
                {
                    int a = center + 1 + i;
                    int b = center + 1 + (i + 1) % segs;
                    if (side > 0) { tris.Add(center); tris.Add(b); tris.Add(a); }
                    else          { tris.Add(center); tris.Add(a); tris.Add(b); }
                }
            }

            var m = new Mesh { name = isInnerMeat ? "KatsuMeat" : "KatsuCrust", hideFlags = HideFlags.DontSave };
            m.SetVertices(verts); m.SetColors(cols); m.SetUVs(0, uvs); m.SetTriangles(tris, 0);
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        private static Mesh BuildPureeSwirlMesh(float rMax, float hMax, int mode)
        {
            const int rings = 12, segs = 28;
            var verts = new List<Vector3>();
            var cols = new List<Color>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            for (int r = 0; r <= rings; r++)
            {
                float t = (float)r / rings; // 0 = top peak, 1 = rim
                float rad = Mathf.Pow(t, 0.72f) * rMax;
                float yBase = Mathf.Cos(t * Mathf.PI * 0.5f) * hMax;
                for (int s = 0; s <= segs; s++)
                {
                    float a = (float)s / segs * Mathf.PI * 2f;
                    // Мягкий завиток ложки как на пюре!
                    float swirl = Mathf.Sin(a * 3f + t * 7.5f) * 0.0045f * Mathf.Sin(t * Mathf.PI);
                    float crater = t < 0.35f ? -0.010f * (1f - t / 0.35f) : 0f; // уютная ямка под масло
                    float y = Mathf.Max(0f, yBase + swirl + crater);
                    verts.Add(new Vector3(Mathf.Cos(a) * rad, y, Mathf.Sin(a) * rad));
                    cols.Add(new Color(1f, 1f, 1f, Mathf.Clamp01(0.70f + swirl * 40f)));
                    uvs.Add(new Vector2(t, y / Mathf.Max(0.001f, hMax)));
                }
            }
            int rl = segs + 1;
            for (int r = 0; r < rings; r++)
                for (int s = 0; s < segs; s++)
                {
                    int a = r * rl + s, b = a + 1, c = a + rl, d = c + 1;
                    tris.Add(a); tris.Add(b); tris.Add(c);
                    tris.Add(b); tris.Add(d); tris.Add(c);
                }
            var m = new Mesh { name = "PureeSwirl_" + mode, hideFlags = HideFlags.DontSave };
            m.SetVertices(verts); m.SetColors(cols); m.SetUVs(0, uvs); m.SetTriangles(tris, 0);
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        private static Mesh BuildPlateMesh(float radius, float height)
        {
            const int segs = 36;
            float[] rs = { 0f, radius * 0.62f, radius * 0.86f, radius, radius * 0.96f, radius * 0.68f, 0f };
            float[] ys = { height * 0.42f, height * 0.45f, height * 0.96f, height, height * 0.40f, 0f, 0f };
            var verts = new List<Vector3>();
            var cols = new List<Color>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            for (int r = 0; r < rs.Length; r++)
            {
                for (int s = 0; s <= segs; s++)
                {
                    float a = (float)s / segs * Mathf.PI * 2f;
                    verts.Add(new Vector3(Mathf.Cos(a) * rs[r], ys[r], Mathf.Sin(a) * rs[r]));
                    float rimTint = r == 2 || r == 3 ? 0.96f : 1f;
                    cols.Add(new Color(rimTint, rimTint, rimTint, 1f));
                    uvs.Add(new Vector2(rs[r] / radius, ys[r] / height));
                }
            }
            int rl = segs + 1;
            for (int r = 0; r < rs.Length - 1; r++)
                for (int s = 0; s < segs; s++)
                {
                    int a = r * rl + s, b = a + 1, c = a + rl, d = c + 1;
                    tris.Add(a); tris.Add(b); tris.Add(c);
                    tris.Add(b); tris.Add(d); tris.Add(c);
                }
            var m = new Mesh { name = "CeramicPlate", hideFlags = HideFlags.DontSave };
            m.SetVertices(verts); m.SetColors(cols); m.SetUVs(0, uvs); m.SetTriangles(tris, 0);
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        private static Mesh BuildGravyCapMesh(float rx, float h, float rz)
        {
            const int rings = 6, segs = 24;
            var verts = new List<Vector3>();
            var cols = new List<Color>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            for (int r = 0; r <= rings; r++)
            {
                float t = (float)r / rings;
                for (int s = 0; s <= segs; s++)
                {
                    float a = (float)s / segs * Mathf.PI * 2f;
                    float lobe = 1f + Mathf.Sin(a * 3f + 0.5f) * 0.16f + Mathf.Cos(a * 5f) * 0.08f;
                    float rad = t * lobe;
                    float y = Mathf.Cos(t * Mathf.PI * 0.5f) * h;
                    verts.Add(new Vector3(Mathf.Cos(a) * rx * rad, y, Mathf.Sin(a) * rz * rad));
                    cols.Add(Color.white);
                    uvs.Add(new Vector2(t, 1f - t * 0.5f));
                }
            }
            int rl = segs + 1;
            for (int r = 0; r < rings; r++)
                for (int s = 0; s < segs; s++)
                {
                    int a = r * rl + s, b = a + 1, c = a + rl, d = c + 1;
                    tris.Add(a); tris.Add(b); tris.Add(c);
                    tris.Add(b); tris.Add(d); tris.Add(c);
                }
            var m = new Mesh { name = "GravyCap", hideFlags = HideFlags.DontSave };
            m.SetVertices(verts); m.SetColors(cols); m.SetUVs(0, uvs); m.SetTriangles(tris, 0);
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        private static Mesh BuildSauceRibbonMesh(float len, float amp)
        {
            const int steps = 26;
            float w = 0.008f;
            var verts = new List<Vector3>();
            var cols = new List<Color>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            for (int i = 0; i <= steps; i++)
            {
                float t = (float)i / steps;
                float x = (t - 0.5f) * len;
                float z = Mathf.Sin(t * Mathf.PI * 5f) * amp;
                verts.Add(new Vector3(x, 0.004f, z - w)); cols.Add(Color.white); uvs.Add(new Vector2(0.2f, 0.8f));
                verts.Add(new Vector3(x, 0.004f, z + w)); cols.Add(Color.white); uvs.Add(new Vector2(0.8f, 0.8f));
            }
            for (int i = 0; i < steps; i++)
            {
                int a = i * 2, b = a + 1, c = a + 2, d = a + 3;
                tris.Add(a); tris.Add(c); tris.Add(b);
                tris.Add(b); tris.Add(c); tris.Add(d);
            }
            var m = new Mesh { name = "SauceRibbon", hideFlags = HideFlags.DontSave };
            m.SetVertices(verts); m.SetColors(cols); m.SetUVs(0, uvs); m.SetTriangles(tris, 0);
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        private static Mesh BuildRoundedBoxMesh(float sx, float sy, float sz)
        {
            var m = BuildPattyMesh(sx * 0.5f, sy, sz * 0.5f, 2, false, 77);
            m.name = "RoundedBox";
            return m;
        }

        private static Mesh BuildLeafMesh(float len, float wid)
        {
            var verts = new[]
            {
                new Vector3(0f, 0f, 0f),
                new Vector3(len * 0.35f, 0.004f,  wid * 0.5f),
                new Vector3(len * 0.35f, 0.004f, -wid * 0.5f),
                new Vector3(len * 0.72f, 0.003f,  wid * 0.42f),
                new Vector3(len * 0.72f, 0.003f, -wid * 0.42f),
                new Vector3(len, -0.002f, 0f)
            };
            var cols = new[] { Color.white, Color.white, Color.white, Color.white, Color.white, Color.white };
            var uvs = new[]
            {
                new Vector2(0f, 0.5f), new Vector2(0.4f, 0.8f), new Vector2(0.4f, 0.8f),
                new Vector2(0.7f, 0.8f), new Vector2(0.7f, 0.8f), new Vector2(1f, 0.5f)
            };
            var tris = new[] { 0, 1, 2, 1, 3, 2, 2, 3, 4, 3, 5, 4 };
            var m = new Mesh { name = "HerbLeaf", hideFlags = HideFlags.DontSave };
            m.SetVertices(verts); m.SetColors(cols); m.SetUVs(0, uvs); m.SetTriangles(tris, 0);
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }
    }
}
