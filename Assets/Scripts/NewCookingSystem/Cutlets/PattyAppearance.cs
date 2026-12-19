using UnityEngine;

namespace CatCooks.Food
{
    // All six surfaces use the same vertex order. Side-specific cooking and coating
    // can therefore be interpolated without replacing the pickup or its collider.
    internal sealed class PattyAppearance
    {
        private const string Folder = "PattyArt/";
        private const int BodyVertices = 37 * 65;
        private const int VerticesPerFlake = 11;
        private static readonly string[] Names = { "Lump", "Formed", "Breaded", "Fried", "Overdone", "Charred" };
        private static Vector3[][] surfaces;
        private static Vector2[] uv;
        private static Vector2[] sideMap;
        private static int[] indices;
        private static float[] upper;
        private static float[] cavityMap;
        private static Material shared;
        private static bool attempted;

        private Vector3[] vertices;
        private Color[] stage;
        internal static Material Material { get { Load(); return shared; } }

        private static void Load()
        {
            if (attempted) return;
            attempted = true;
            var shader = Resources.Load<Shader>(Folder+"Patty");
            var atlas = Resources.Load<Texture2D>(Folder+"Crust");
            if (shader == null || !shader.isSupported || atlas == null) return;
            surfaces = new Vector3[Names.Length][];
            for (int i=0;i<Names.Length;i++)
            {
                var mesh = Resources.Load<Mesh>(Folder+Names[i]);
                if (mesh == null || !mesh.isReadable || (i>0 && mesh.vertexCount != surfaces[0].Length)) return;
                surfaces[i] = mesh.vertices;
                if (i == 1) { indices = mesh.triangles; uv = mesh.uv; }
            }
            // 1. Сформированная (1): пухлая сочная «подушечка» с мягкими округлыми боками, без летающих точек!
            var origFormed = surfaces[1];
            var plumpFormed = new Vector3[origFormed.Length];
            for (int i = 0; i < origFormed.Length; i++)
            {
                if (i >= BodyVertices) { plumpFormed[i] = Vector3.zero; continue; }
                Vector3 f = origFormed[i];
                float r2 = f.x * f.x + f.z * f.z;
                float dome = Mathf.Max(0f, 1f - r2 * 0.65f);
                plumpFormed[i] = new Vector3(f.x * 0.96f, f.y * (1.20f + 0.14f * dome), f.z * 0.96f);
            }
            surfaces[1] = plumpFormed;

            // 2. Сырой комок (0): уютный пухлый округлый комок фарша, без летающих крошек
            var lump = surfaces[0];
            var softLump = new Vector3[lump.Length];
            for (int i = 0; i < lump.Length; i++)
            {
                if (i >= BodyVertices) { softLump[i] = Vector3.zero; continue; }
                Vector3 f = plumpFormed[i];
                Vector3 plump = new Vector3(f.x * 0.86f, f.y * 1.24f, f.z * 0.86f);
                float n = Mathf.Sin(f.x * 9f + 1.1f) * Mathf.Cos(f.z * 8f - 0.7f) * 0.040f;
                plump.x += n * 0.6f;
                plump.y += Mathf.Abs(n) * 0.85f;
                plump.z -= n * 0.5f;
                softLump[i] = Vector3.Lerp(plump, lump[i], 0.18f);
            }
            surfaces[0] = softLump;

            // 3. Обваленная (2), Пожаренная (3), Пережаренная (4), Сгоревшая (5):
            //    Убираем ВСЕ отдельные летающие хлопья (i >= BodyVertices → zero) и делаем чистую,
            //    цельную скульптурную рельефность прямо на теле котлеты + карту впадин для мини-теней!
            cavityMap = new float[origFormed.Length];
            for (int i = 0; i < cavityMap.Length; i++) cavityMap[i] = 1f;

            for (int st = 2; st < surfaces.Length; st++)
            {
                var src = surfaces[st];
                var crisp = new Vector3[src.Length];
                float amp = st >= 3 ? 0.044f : 0.032f;
                for (int i = 0; i < src.Length; i++)
                {
                    if (i >= BodyVertices) { crisp[i] = Vector3.zero; continue; }
                    Vector3 p = plumpFormed[i];
                    // Органическая хрустящая рифлёность (2 октавы без резких шипов)
                    float b1 = Mathf.Sin(p.x * 13.0f + p.z * 8.5f) * Mathf.Cos(p.z * 11.5f - p.x * 6.2f);
                    float b2 = Mathf.Sin(p.x * 24.0f - p.z * 21.0f + 1.7f) * 0.42f;
                    float wave = b1 + b2; // примерно -1.4..+1.4
                    float bump = wave * amp;
                    float radial = 1f + bump * 0.75f;
                    crisp[i] = new Vector3(p.x * radial, p.y + bump * 0.52f, p.z * radial);
                    if (st == 3)
                        cavityMap[i] = Mathf.Clamp01(0.55f + wave * 0.36f);
                }
                surfaces[st] = crisp;
            }

            var formed = surfaces[1];
            upper = new float[formed.Length];
            sideMap = new Vector2[formed.Length];
            for (int i=0;i<upper.Length;i++)
            {
                // All vertices of one breadcrumb cook and move together.
                int index = i<BodyVertices ? i : BodyVertices+((i-BodyVertices)/VerticesPerFlake)*VerticesPerFlake+10;
                sideMap[i] = new Vector2(.27f + formed[i].y*.69f,0f);
                upper[i] = Mathf.SmoothStep(0,1,Mathf.InverseLerp(.19f,.42f,formed[index].y));
            }
            shared = new Material(shader) { name="Котлета • корочка",hideFlags=HideFlags.HideAndDontSave };
            shared.SetTexture("_StageAtlas",atlas);
        }

        internal bool Draw(Mesh target,float radius,float formed,float coatTop,float coatBottom,int loose,
            float fryTop,float fryBottom,float wonk)
        {
            if (Material == null) return false;
            bool first = vertices == null || target.vertexCount != upper.Length;
            if (first)
            {
                vertices = new Vector3[upper.Length];
                stage = new Color[upper.Length];
                target.Clear();
                target.MarkDynamic();
            }
            for (int i=0;i<vertices.Length;i++)
            {
                float side = upper[i];
                float fry = Mathf.Lerp(fryBottom,fryTop,side);
                float coat = Mathf.Lerp(coatBottom,coatTop,side);
                bool flake = i>=BodyVertices;
                if (flake)
                {
                    int group=(i-BodyVertices)/VerticesPerFlake;
                    float rank = ((group*67+23)%197 + .5f)/197f;
                    float looseCover = side*Mathf.Clamp01(loose*.105f);
                    coat = Mathf.SmoothStep(0,1,Mathf.InverseLerp(rank-.053f,rank+.053f,Mathf.Max(coat,looseCover)));
                }
                float sear = Mathf.SmoothStep(0,1,Mathf.InverseLerp(.12f,CutletPatty.GoldFrom,fry));
                float dark = Mathf.InverseLerp(CutletPatty.GoldTo,1.48f,fry);
                float burnt = Mathf.InverseLerp(1.48f,CutletPatty.BurnAt,fry);
                Vector3 p = Vector3.Lerp(surfaces[0][i],surfaces[1][i],formed);
                p = Vector3.Lerp(p,surfaces[2][i],coat);
                // Uncoated faces sear, but stray breadcrumbs remain under their surface.
                float crust = flake ? coat : 1f;
                p = Vector3.Lerp(p,surfaces[3][i],sear*crust);
                p = Vector3.Lerp(p,surfaces[4][i],dark*crust);
                p = Vector3.Lerp(p,surfaces[5][i],burnt*crust);
                if (wonk>.001f)
                {
                    float wobble=Mathf.Sin(4*p.x+2*p.z)*Mathf.Cos(3*p.z);
                    p.x+=wonk*(.11f*p.y+.08f*p.x*wobble);
                    p.y*=1f+wonk*.18f*wobble;
                }
                vertices[i] = p*radius;
                float cav = cavityMap != null ? Mathf.Lerp(1f, cavityMap[i], Mathf.Max(coat, sear)) : 1f;
                stage[i] = new Color(formed,coat,Mathf.Clamp01(fry*.5f),cav);
            }
            target.vertices = vertices;
            target.colors = stage;
            if (first) { target.uv=uv; target.uv2=sideMap; target.triangles=indices; }
            target.RecalculateNormals();
            target.RecalculateBounds();
            return true;
        }

        // Three normalized surfaces share topology. Bake once, never subdivide during frying.
        private sealed class Skin
        {
            internal Vector3[] Points, Normals;
            internal Color[] Tone;
        }
        private static Skin rawSkin, formedSkin, crispSkin;
        private static int[] skinFaces;
        private static float[] skinSide;
        private static Vector3[] positions, directions;
        private static Color[] tones;
        private static Material paintedMaterial;
        private Mesh displayMesh;
        private MeshRenderer displayRenderer;
        private MaterialPropertyBlock parameters;
        private (float,float,float,float,float,int) previous;
        private static Skin Bake(int index)
        {
            var source = new Mesh { hideFlags = HideFlags.DontSave };
            source.vertices = surfaces[index];
            source.triangles = indices;
            var result = ReliefSample(source, 1f, index != 3);
            var skin = new Skin { Points = result.vertices, Normals = result.normals, Tone = result.colors };
            if (index == 3) skinFaces = result.triangles;
            Object.Destroy(source);
            Object.Destroy(result);
            return skin;
        }

        internal void Display(Transform model, float radius, float shape, float top, float bottom,
                              int loose, float fryTop, float fryBottom, float wonk)
        {
            if (shared == null) return;
            if (paintedMaterial == null)
            {
                var shader = Resources.Load<Shader>(Folder + "PaintedCutlet");
                if (shader == null || !shader.isSupported) return;
                paintedMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                paintedMaterial.SetFloat("_Relief",1);

            }
            if (crispSkin == null)
            {
                rawSkin = Bake(0);
                formedSkin = Bake(1);
                crispSkin = Bake(3);
                int count = crispSkin.Points.Length;
                positions = new Vector3[count];
                directions = new Vector3[count];
                tones = new Color[count];
                skinSide = new float[count];
                for (int i=0; i<count; i++)
                    skinSide[i] = Mathf.SmoothStep(0,1,Mathf.InverseLerp(.19f,.42f,formedSkin.Points[i].y));
            }
            bool first = displayMesh == null;
            if (first)
            {
                displayMesh = new Mesh { name = "Cutlet C", hideFlags = HideFlags.DontSave };
                if (positions.Length > 65535) displayMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                model.GetComponent<MeshFilter>().sharedMesh = displayMesh;
                displayRenderer = model.GetComponent<MeshRenderer>();
                displayRenderer.sharedMaterial = paintedMaterial;
                parameters = new MaterialPropertyBlock();
            }
            var key = (radius,shape,top,bottom,wonk,loose);
            if (first || !previous.Equals(key))
            {
                previous = key;
                for (int i=0; i<positions.Length; ++i)
                {
                    float side = skinSide[i];
                    float coat = Mathf.Max(Mathf.Lerp(bottom,top,side),side*Mathf.Clamp01(loose*.105f));
                    Vector3 p = Vector3.Lerp(rawSkin.Points[i],formedSkin.Points[i],shape);
                    p = Vector3.Lerp(p,crispSkin.Points[i],coat);
                    if (wonk > .001f)
                    {
                        float wobble = Mathf.Sin(4*p.x+2*p.z)*Mathf.Cos(3*p.z);
                        p.x += wonk*(.11f*p.y+.08f*p.x*wobble);
                        p.y *= 1f+wonk*.18f*wobble;
                    }
                    positions[i] = p * radius;
                    directions[i] = Vector3.Lerp(Vector3.Lerp(rawSkin.Normals[i],formedSkin.Normals[i],shape),
                                                  crispSkin.Normals[i],coat).normalized;
                    float h = Mathf.Lerp(Mathf.Lerp(rawSkin.Tone[i].a,formedSkin.Tone[i].a,shape),crispSkin.Tone[i].a,coat);
                    tones[i] = new Color(side,coat,0,h);
                }
                displayMesh.vertices = positions;
                if (first) displayMesh.triangles = skinFaces;
                displayMesh.normals = directions;
                displayMesh.colors = tones;
                displayMesh.RecalculateBounds();
            }
            displayRenderer.GetPropertyBlock(parameters);
            parameters.SetFloat("_Radius", radius);
            parameters.SetVector("_Fry", new Vector4(fryBottom,fryTop,0,0));
            displayRenderer.SetPropertyBlock(parameters);
        }

        internal void Release()
        {
            if (displayMesh != null) Object.Destroy(displayMesh);
        }

        internal static void Stand(Transform row,float step,bool labels)
        {
            string[] captions = {"Фарш","Сформирована","В сухарях","Пожаренная","Пережаренная","Сгоревшая"};
            float[] cook = {0,0,0,1f,1.48f,1.72f};
            if (Material == null) return;
            for (int i=0; i<captions.Length; i++)
            {
                var obj = new GameObject(captions[i]);
                obj.transform.SetParent(row,false);
                obj.transform.localPosition = new Vector3(i*step,0,-Mathf.Max(.68f,step*1.6f));
                float radius = Mathf.Min(.138f,step*.31f);
                float coat = i>=2 ? 1f : 0f;
                var mesh = new Mesh {name=captions[i], hideFlags=HideFlags.DontSave};
                var appearance = new PattyAppearance();
                appearance.Draw(mesh,radius,i==0?0:1,coat,coat,0,cook[i],cook[i],0);
                obj.AddComponent<MeshFilter>().sharedMesh = mesh;
                obj.AddComponent<MeshRenderer>().sharedMaterial = Material;
                obj.AddComponent<PattySampleMesh>().Mesh = mesh;
                appearance.Display(obj.transform,radius,i==0?0:1,coat,coat,0,cook[i],cook[i],0);
                if (appearance.displayMesh != null)
                {
                    obj.GetComponent<PattySampleMesh>().Mesh = appearance.displayMesh;
                    Object.Destroy(mesh);
                }
                CCStyleStand.SnapToGround(obj.transform, row.parent);
                if (labels) AddStandLabel(obj,captions[i],step,i);
            }
        }

        private static Mesh ReliefSample(Mesh source, float radius, bool fibers)
        {
            var points = new System.Collections.Generic.List<Vector3>(40000);
            var faces = new System.Collections.Generic.List<int>();
            var weld = new System.Collections.Generic.Dictionary<Vector3Int,int>();
            int[] remap = new int[BodyVertices];
            var original = source.vertices;
            for (int i = 0; i < BodyVertices; ++i)
            {
                Vector3 p = original[i] / radius;
                var key = Vector3Int.RoundToInt(surfaces[1][i] * 100000f);
                if (!weld.TryGetValue(key, out int index))
                {
                    index = points.Count;
                    weld.Add(key, index);
                    points.Add(p);
                }
                remap[i] = index;
            }
            var triangles = source.triangles;
            for (int i = 0; i < triangles.Length; i += 3)
            {
                int a = triangles[i], b = triangles[i+1], c = triangles[i+2];
                if (a >= BodyVertices || b >= BodyVertices || c >= BodyVertices) continue;
                a = remap[a]; b = remap[b]; c = remap[c];
                if (a == b || b == c || c == a) continue;
                faces.Add(a); faces.Add(b); faces.Add(c);
            }
            var edges = new System.Collections.Generic.Dictionary<long,int>();
            int Mid(int a, int b)
            {
                long key = ((long)Mathf.Min(a,b) << 32) | (uint)Mathf.Max(a,b);
                if (edges.TryGetValue(key, out int id)) return id;
                id = points.Count;
                edges.Add(key, id);
                points.Add((points[a] + points[b]) * .5f);
                return id;
            }
            for (int pass = 0; pass < 2; ++pass)
            {
                edges.Clear();
                int count = faces.Count;
                faces.Capacity = count * 4;
                for (int i = 0; i < count; i += 3)
                {
                    int a = faces[i], b = faces[i+1], c = faces[i+2];
                    int ab = Mid(a,b), bc = Mid(b,c), ca = Mid(c,a);
                    faces[i] = ab; faces[i+1] = bc; faces[i+2] = ca;
                    faces.Add(a); faces.Add(ab); faces.Add(ca);
                    faces.Add(b); faces.Add(bc); faces.Add(ab);
                    faces.Add(c); faces.Add(ca); faces.Add(bc);
                }
            }
            var mesh = new Mesh { name = fibers ? "Meat folds" : "Panko", hideFlags = HideFlags.DontSave };
            if (points.Count > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(points);
            mesh.SetTriangles(faces, 0);
            mesh.RecalculateNormals();
            var normals = mesh.normals;
            var tones = new Color[points.Count];
            for (int i = 0; i < points.Count; ++i)
            {
                Vector3 p = points[i];
                float u = .86f*p.x + .51f*p.z + .23f*p.y;
                float v = -.51f*p.x + .86f*p.z + .72f*p.y;
                float bend = Mathf.PerlinNoise(12f + u*2.2f, 8f + v*2.2f);
                float h;
                if (fibers)
                {
                    // Short, curved strands interrupted by broader folds.
                    v += .21f*(bend-.5f);
                    float strand = Mathf.PerlinNoise(14f+u*4.6f, 31f+v*19f);
                    float fold = Mathf.PerlinNoise(7f+u*3.1f, 23f+v*8.5f);
                    h = Mathf.SmoothStep(0,1,Mathf.InverseLerp(.29f,.68f,.66f*strand+.34f*fold));
                }
                else
                {
                    // Broken angular flakes with small groups of taller toasted tips.
                    float shard = Mathf.PerlinNoise(22f+u*10f+bend*2f,18f+v*15f);
                    float broken = Mathf.PerlinNoise(16f+v*19f,15f-u*14f);
                    h = Mathf.SmoothStep(0,1,Mathf.InverseLerp(.42f,.68f,.68f*shard+.32f*broken+.16f*(bend-.5f)));
                }
                float cover = Mathf.SmoothStep(0,1,Mathf.InverseLerp(.12f,.36f,Mathf.Max(p.y,.59f-p.y)));
                float lift = (h - (fibers ? .53f : .24f)) * (fibers ? .032f : .042f);
                points[i] = radius * (p + normals[i] * (lift * cover));
                tones[i] = new Color(1,1,1,Mathf.Lerp(.45f,h,cover));
            }
            mesh.SetVertices(points);
            mesh.colors = tones;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void AddStandLabel(GameObject obj, string caption, float step, int i)
        {
            var tag=new GameObject("Подпись");
            tag.transform.SetParent(obj.transform,false);
            tag.transform.localPosition=Vector3.up*(.23f+.04f*(i%2));
            var text=tag.AddComponent<TextMesh>();
            text.text=caption;text.anchor=TextAnchor.MiddleCenter;
            text.fontSize=48;text.characterSize=Mathf.Min(.009f,step*.016f);
            text.color=new Color(1,.95f,.81f);
            CCStyleStandBillboard.SetFont(text);
            tag.AddComponent<CCStyleStandBillboard>();
        }

        internal static void StandGhibliVariants(Transform row, float step, bool labels)
        {
            var labShader = Resources.Load<Shader>(Folder + "PattyGhibliLab");
            var atlas = Resources.Load<Texture2D>(Folder + "Crust");
            if (labShader == null || !labShader.isSupported || atlas == null || Material == null) return;

            string[] styleNames =
            {
                "Шейдер 1: Bento Story (мини-тени)",
                "Шейдер 2: Ghibli (сиена + SSS)",
                "Шейдер 3: Аниме Глазурь (блик)",
                "Шейдер 4: Солнечный Пастель"
            };
            float[] outlines = { 0f, 0.0022f, 0f, 0f };
            Color[] outColors =
            {
                new Color(0.30f, 0.14f, 0.10f),
                new Color(0.28f, 0.13f, 0.09f),
                new Color(0.30f, 0.14f, 0.10f),
                new Color(0.30f, 0.14f, 0.10f)
            };

            string[] stages = { "Комок", "Сформирована", "В сухарях", "Пожарена" };
            float[] formedVals = { 0f, 1f, 1f, 1f };
            float[] coatVals   = { 0f, 0f, 1f, 1f };
            float[] fryVals    = { 0f, 0f, 0f, 1f };

            float baseZ = -Mathf.Max(.68f, step * 1.6f);
            float rowSpacing = Mathf.Max(.52f, step * 1.15f);

            for (int s = 0; s < styleNames.Length; s++)
            {
                var mat = new Material(labShader) { name = styleNames[s], hideFlags = HideFlags.HideAndDontSave };
                mat.SetTexture("_StageAtlas", atlas);
                mat.SetFloat("_StyleMode", s);
                mat.SetFloat("_OutlineWidth", outlines[s]);
                mat.SetColor("_OutlineColor", outColors[s]);

                float z = baseZ - (s + 1) * rowSpacing;
                if (labels)
                {
                    var head = new GameObject(styleNames[s]);
                    head.transform.SetParent(row, false);
                    head.transform.localPosition = new Vector3(-step * 1.15f, 0.22f, z);
                    var hText = head.AddComponent<TextMesh>();
                    hText.text = styleNames[s];
                    hText.anchor = TextAnchor.MiddleRight;
                    hText.fontSize = 52;
                    hText.characterSize = Mathf.Min(.010f, step * .018f);
                    hText.color = new Color(1f, 0.90f, 0.52f);
                    CCStyleStandBillboard.SetFont(hText);
                    head.AddComponent<CCStyleStandBillboard>();
                }

                for (int i = 0; i < stages.Length; i++)
                {
                    var obj = new GameObject(styleNames[s] + " • " + stages[i]);
                    obj.transform.SetParent(row, false);
                    obj.transform.localPosition = new Vector3(i * step, 0f, z);
                    var mesh = new Mesh { name = obj.name, hideFlags = HideFlags.DontSave };
                    new PattyAppearance().Draw(mesh, Mathf.Min(.138f, step * .31f),
                        formedVals[i], coatVals[i], coatVals[i], 0, fryVals[i], fryVals[i], 0f);
                    obj.AddComponent<MeshFilter>().sharedMesh = mesh;
                    obj.AddComponent<MeshRenderer>().sharedMaterial = mat;
                    obj.AddComponent<PattySampleMesh>().Mesh = mesh;
                }
            }
        }
    }
}
