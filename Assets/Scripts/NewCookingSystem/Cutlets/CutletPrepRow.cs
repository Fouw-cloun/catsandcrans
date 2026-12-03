using UnityEngine;

namespace CatCooks.Food
{
    internal static class CutletPrepRow
    {
        private static readonly string[] Names = { "Говяжий фарш", "Свиной фарш", "Соль", "Чёрный перец",
            "Панировочные сухари", "Мякиш в молоке", "Хлебная масса", "Котлетный замес", "Молоко", "Подсолнечное масло" };

        internal static void Build(CCStyleStand stand, int start, Material metal, int rowIndex)
        {
            if (stand.transform.Find("Котлеты • подготовка") != null) return;
            var row = new GameObject("Котлеты • подготовка").transform;
            row.SetParent(stand.transform,false);
            float step = Mathf.Max(.40f,stand.PlateStep);
            row.localPosition = new Vector3(start*stand.PlateStep,0,
                stand.PlateRowZ-rowIndex*Mathf.Max(.80f,stand.PlateSize.y*2.6f));
            PattyAppearance.Stand(row,step,stand.Labels);
            for (int i=0;i<Names.Length;i++)
            {
                PrepLook look = (PrepLook)(i+1);
                var slot = new GameObject(Names[i]).transform;
                slot.SetParent(row,false);
                slot.localPosition = Vector3.right*(i*step);
                bool liquid = CutletPrepArt.Liquid(look);
                if (liquid)
                {
                    Draw(slot,Resources.Load<Mesh>(CutletPrepArt.Folder+"Pail"),metal,Vector3.one);
                    Draw(slot,Resources.Load<Mesh>(CutletPrepArt.Folder+"SampleLiquid"),CutletPrepArt.Paint(look),Vector3.one);
                }
                else
                {
                    float r = Mathf.Min(.17f,step*.34f);
                    Draw(slot,CutletPrepArt.Shape(look),CutletPrepArt.Paint(look),new Vector3(r,.72f*r,.93f*r));
                }
                if (!stand.Labels) continue;
                var tag = new GameObject("Подпись").transform;
                tag.SetParent(slot,false);
                tag.localPosition = Vector3.up*(liquid ? .36f : .25f+.05f*(i%2));
                var text = tag.gameObject.AddComponent<TextMesh>();
                text.text = Names[i]; text.anchor = TextAnchor.MiddleCenter;
                text.fontSize = 48; text.characterSize = Mathf.Min(.009f,step*.016f);
                text.color = new Color(1,.95f,.81f);
                CCStyleStandBillboard.SetFont(text);
                tag.gameObject.AddComponent<CCStyleStandBillboard>();
            }
        }

        private static void Draw(Transform slot, Mesh mesh, Material mat, Vector3 scale)
        {
            if (mesh == null || mat == null) return;
            var obj = new GameObject(mesh.name);
            obj.transform.SetParent(slot,false);
            obj.transform.localScale = scale;
            obj.AddComponent<MeshFilter>().sharedMesh = mesh;
            obj.AddComponent<MeshRenderer>().sharedMaterial = mat;
        }
    }
}
