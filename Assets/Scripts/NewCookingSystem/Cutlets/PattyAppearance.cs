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
                stage[i] = new Color(formed,coat,Mathf.Clamp01(fry*.5f),1);
            }
            target.vertices = vertices;
            target.colors = stage;
            if (first) { target.uv=uv; target.uv2=sideMap; target.triangles=indices; }
            target.RecalculateNormals();
            target.RecalculateBounds();
            return true;
        }

        internal static void Stand(Transform row,float step,bool labels)
        {
            string[] captions={"Комок в лапе","Сформированная","В сухарях","Пожаренная","Пережаренная","Сгоревшая"};
            float[] cook={0,0,0,1f,1.48f,1.72f};
            if (Material == null) return;
            for (int i=0;i<captions.Length;i++)
            {
                var obj=new GameObject(captions[i]);
                obj.transform.SetParent(row,false);
                obj.transform.localPosition=new Vector3(i*step,0,-Mathf.Max(.68f,step*1.6f));
                var mesh=new Mesh {name=captions[i],hideFlags=HideFlags.DontSave};
                float coat=i>=2 ? 1f : 0f;
                new PattyAppearance().Draw(mesh,Mathf.Min(.138f,step*.31f),i==0 ? 0 : 1,coat,coat,0,cook[i],cook[i],0);
                obj.AddComponent<MeshFilter>().sharedMesh=mesh;
                obj.AddComponent<MeshRenderer>().sharedMaterial=Material;
                obj.AddComponent<PattySampleMesh>().Mesh=mesh;
                if (!labels) continue;
                var tag=new GameObject("Подпись");
                tag.transform.SetParent(obj.transform,false);
                tag.transform.localPosition=Vector3.up*(.23f+.04f*(i%2));
                var text=tag.AddComponent<TextMesh>();
                text.text=captions[i];text.anchor=TextAnchor.MiddleCenter;
                text.fontSize=48;text.characterSize=Mathf.Min(.009f,step*.016f);
                text.color=new Color(1,.95f,.81f);
                CCStyleStandBillboard.SetFont(text);
                tag.AddComponent<CCStyleStandBillboard>();
            }
        }
    }
}
