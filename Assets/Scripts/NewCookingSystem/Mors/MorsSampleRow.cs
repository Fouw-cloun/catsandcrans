using UnityEngine;

namespace CatCooks.Food
{
    internal static class MorsSampleRow
    {
        private static readonly MorsLook[] Looks = {
            MorsLook.Berries, MorsLook.Water, MorsLook.Sugar, MorsLook.Crushed, MorsLook.Juice,
            MorsLook.Pomace, MorsLook.Decoction, MorsLook.Drink, MorsLook.Sour, MorsLook.Sweet, MorsLook.Boiled };
        private static readonly string[] Labels = { "Клюква", "Вода", "Сахар", "Давленая клюква", "Сок", "Жмых",
            "Отвар", "Морс", "Кислый морс", "Приторный морс", "Варёный морс" };

        internal static void Build(CCStyleStand stand, int firstPotato, Material steel)
        {
            if (stand.transform.Find("Морс • образцы") != null) return;
            Transform row = new GameObject("Морс • образцы").transform;
            row.SetParent(stand.transform,false);
            float width = Mathf.Max(.38f,stand.PlateStep);
            row.localPosition = new Vector3(firstPotato*stand.PlateStep,0,stand.PlateRowZ - Mathf.Max(.80f,stand.PlateSize.y*2.6f));
            var pail = Resources.Load<Mesh>("MorsArt/Pail");
            var surface = Resources.Load<Mesh>("MorsArt/SampleLiquid");
            for(int i=0;i<Looks.Length;i++)
            {
                MorsLook kind=Looks[i];
                Transform slot=new GameObject(Labels[i]).transform;
                slot.SetParent(row,false);
                slot.localPosition=Vector3.right*i*width;
                bool drink=MorsArt.IsDrink(kind);
                if (drink)
                {
                    Draw(slot,pail,steel,Vector3.one,Vector3.zero);
                    var liquid = Draw(slot,surface,MorsArt.Paint(kind),Vector3.one,Vector3.zero);
                    if (kind == MorsLook.Water && liquid != null)
                        liquid.gameObject.AddComponent<MorsWaterSample>();
                }
                else
                {
                    float x=Mathf.Min(.17f,width*.31f);
                    Draw(slot,MorsArt.Shape(kind),MorsArt.Paint(kind),new Vector3(x,x*(kind==MorsLook.Crushed?.61f:.89f),x*.86f),Vector3.up*.007f);
                }
                if (!stand.Labels) continue;
                var tag=new GameObject("Подпись");
                tag.transform.SetParent(slot,false);
                tag.transform.localPosition=Vector3.up*(drink?.38f:.26f);
                var label=tag.AddComponent<TextMesh>();
                label.fontSize=48;
                label.characterSize=Mathf.Min(.010f,width*.019f);
                label.anchor=TextAnchor.MiddleCenter;
                label.color=new Color(1,.95f,.77f);
                label.text=Labels[i];
                CCStyleStandBillboard.SetFont(label);
                tag.AddComponent<CCStyleStandBillboard>();
            }
        }

        private static MeshRenderer Draw(Transform slot,Mesh mesh,Material mat,Vector3 scale,Vector3 position)
        {
            if(mesh==null || mat==null) return null;
            var obj=new GameObject(mesh.name);
            obj.transform.SetParent(slot,false);
            obj.transform.localPosition=position;
            obj.transform.localScale=scale;
            obj.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=obj.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=mat;
            return renderer;
        }
    }
}
