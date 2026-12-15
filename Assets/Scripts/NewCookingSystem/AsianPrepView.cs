using UnityEngine;

namespace CatCooks.Food
{
    internal sealed class AsianPrepView : MonoBehaviour
    {
        Cookware vessel;
        CookwareLiquidVisual liquid;
        Transform beans,swirl;
        MeshRenderer surface;
        int previous;
        Transform food;
        MeshFilter model;
        MeshRenderer coating;
        int lastCode;
        float impact;
        void DrawStage(AsianPrep a,int step,int code)
        {
            if(!food)
            {
                food=Layer(a.Grains,a.Ivory);
                model=food.GetComponent<MeshFilter>();
                coating=food.GetComponent<MeshRenderer>();
            }
            int n=code%1000/10;
            bool rice=step<=10;
            bool grain=step==8 || step==9 && n<6;
            bool ropes=step==12 || step==13 && n<3;
            bool pearls=step==14 || step==13 && n>=3;
            Mesh mesh=grain?a.Grains:ropes?a.Ropes[step==12?Mathf.Clamp(n,0,6):6]:pearls?a.Beads:a.RoundDough;
            Material mat=rice?a.Ivory:pearls?a.PearlSkin:a.Caramel;
            if(model.sharedMesh!=mesh)model.sharedMesh=mesh;
            if(coating.sharedMaterial!=mat)coating.sharedMaterial=mat;
            if(code!=lastCode && (step==9 || step==11))impact=Time.time;
            lastCode=code;
            float squash=Mathf.Max(0,1-(Time.time-impact)*5);
            var bounds=vessel.InsideVolume?vessel.InsideVolume.bounds:new Bounds(vessel.MouthPoint,Vector3.one);
            var p=bounds.center;
            p.y=bounds.min.y+.05f;
            float radius=.72f*Mathf.Min(bounds.extents.x,bounds.extents.z);
            if(liquid)
            {
                var half=liquid.BottomHalfSizeWorld;
                if(Mathf.Min(half.x,half.y)>.05f)radius=.76f*Mathf.Min(half.x,half.y);
                p=liquid.transform.position+transform.up*.018f;
                if(step==8 && liquid.TryGetSurfaceY(p,out float level))p.y=level-.05f*radius;
            }
            if(step==11)radius*=.48f+n*.19f;
            float flatten=step==11?1-n*.28f:1;
            var scale=transform.lossyScale;
            food.position=p;
            food.localRotation=Quaternion.Euler(0,step==13?code%1000*5:0,0);
            food.localScale=radius*new Vector3((1+squash*.1f)/Mathf.Max(.001f,Mathf.Abs(scale.x)),
                flatten*(1-squash*.34f)/Mathf.Max(.001f,Mathf.Abs(scale.y)),1/Mathf.Max(.001f,Mathf.Abs(scale.z)));
            food.gameObject.SetActive(true);
        }
        Transform Layer(Mesh mesh,params Material[] materials)
        {
            var obj=new GameObject(mesh.name){hideFlags=HideFlags.DontSave};
            obj.transform.SetParent(transform,false);
            obj.AddComponent<MeshFilter>().sharedMesh=mesh;
            obj.AddComponent<MeshRenderer>().sharedMaterials=materials;
            return obj.transform;
        }
        void Awake()
        {
            vessel=GetComponent<Cookware>();
            liquid=GetComponentInChildren<CookwareLiquidVisual>();
        }
        readonly Transform[] pieces=new Transform[8];
        int shown;
        void HideFinish()
        {
            for(int i=0;i<shown;i++)pieces[i].gameObject.SetActive(false);
            shown=0;
        }
        void DrawFinish(AsianPrep a,int step)
        {
            int used=0;
            var b=vessel.InsideVolume?vessel.InsideVolume.bounds:new Bounds(vessel.MouthPoint,Vector3.one*.6f);
            var up=transform.up;
            float r=liquid?liquid.RadiusAtRimWorld:Mathf.Min(b.extents.x,b.extents.z);
            r=Mathf.Max(.04f,r);
            Vector3 bottom=liquid?liquid.transform.position:b.center-up*b.extents.y;
            int N(ProductDef d)=>vessel.CountOf(d.Id);
            void Place(Mesh mesh,Material material,Vector3 pos,float width,float height,Material accent=null)
            {
                int slot=used++;
                var obj=pieces[slot];
                if(!obj)obj=pieces[slot]=Layer(mesh,material);
                var filter=obj.GetComponent<MeshFilter>();
                var renderer=obj.GetComponent<MeshRenderer>();
                if(filter.sharedMesh!=mesh || renderer.sharedMaterial!=material || accent && renderer.sharedMaterials.Length!=2)
                {
                    filter.sharedMesh=mesh;
                    renderer.sharedMaterials=accent?new[]{material,accent}:new[]{material};
                }
                obj.gameObject.SetActive(true);
                obj.position=pos;
                var scale=transform.lossyScale;
                obj.localScale=new Vector3(width/Mathf.Max(.001f,Mathf.Abs(scale.x)),
                    height/Mathf.Max(.001f,Mathf.Abs(scale.y)),width/Mathf.Max(.001f,Mathf.Abs(scale.z)));
            }
            if(step==AsianFinish.Plate || step==AsianFinish.Dessert)
            {
                var anchor=transform.Find("DessertAnchor");
                Vector3 center=anchor?anchor.position:bottom+up*.015f;
                float size=Mathf.Clamp(r*.4f,.045f,.32f);
                int count=step==AsianFinish.Dessert?2:N(a.Skins);
                for(int i=0;i<Mathf.Min(count,2);i++)
                {
                    var pos=center+transform.right*((i==0?-1:1)*size*1.08f);
                    if(step==AsianFinish.Dessert)Place(a.MochiTop,a.Powder,pos+up*size*.1f,size,size,a.Ivory);
                    else
                    {
                        Place(a.RoundDough,a.Ivory,pos,size*1.19f,size*.31f);
                        if(i<N(a.Anko))Place(a.Swirl,a.Paste,pos+up*size*.18f,size*.62f,size*1.8f);
                    }
                }
            }
            else if(step==AsianFinish.Cup || step==AsianFinish.Drink)
            {
                bool ready=step==AsianFinish.Drink;
                float h=liquid?liquid.RimHeightWorld:b.size.y;
                int amount=ready?6:N(a.Brewed)+N(a.Strong)+N(a.Syrup)+N(a.Milk)+N(a.Ice);
                float level=h*(.15f+.12f*amount);
                Vector3 top=bottom+up*level;
                if(amount>0)Place(a.CupFill,ready || N(a.Milk)>0?a.MilkColor:a.TeaColor,bottom,r,level);
                Place(a.CupBeads,a.BlackPearl,bottom,r,r);
                if(amount>0)Place(a.CupBeads,a.BlackPearl,top-up*r*.095f,r*.86f,r*.7f);
                if(ready || N(a.Syrup)>0)Place(a.Drizzle,a.TeaColor,top,r,r);
                if(ready || N(a.Ice)>0)Place(a.CupIce,a.IceTint,top+up*r*.035f,r,r);
            }
            else if(step==AsianFinish.Dusted)
            {
                float size=r*.68f*Mathf.Pow(N(a.Skins)/24f,.3333f);
                Place(a.RoundDough,a.Powder,bottom,size,size);
            }
            else if(step==AsianFinish.PearlBoil || step==AsianFinish.Soft)
            {
                if(step==AsianFinish.PearlBoil && liquid && liquid.TryGetSurfaceY(bottom,out float y))
                    bottom.y=y-.07f*r;
                float size=.7f*r*Mathf.Sqrt(Mathf.Clamp01((N(a.Pearls)+N(a.Cooked))/12f));
                Place(a.Beads,step==AsianFinish.Soft?a.BlackPearl:a.PearlSkin,bottom,size,size);
            }
            for(int i=used;i<shown;i++)pieces[i].gameObject.SetActive(false);
            shown=used;
        }
        void LateUpdate()
        {
            var a=AsianPrep.Get;
            int code=vessel.AsianStage.Value,step=code/1000;
            if(step>=15 && a && a.Bubble && vessel.TotalCount>0)
            {
                if(beans)beans.gameObject.SetActive(false);
                if(swirl)swirl.gameObject.SetActive(false);
                if(food)food.gameObject.SetActive(false);
                DrawFinish(a,step);return;
            }
            HideFinish();
            if(step>=8 && step<15 && a && a.Grains && vessel.TotalCount>0)
            {
                if(beans)beans.gameObject.SetActive(false);
                if(swirl)swirl.gameObject.SetActive(false);
                DrawStage(a,step,code);return;
            }
            if(food)food.gameObject.SetActive(false);
            Vector3 p=vessel.MouthPoint;
            bool show=a && liquid && step>0 && step<7 && step!=5 && vessel.TotalCount>0;
            if(!show || !liquid.TryGetSurfaceY(p,out float y))
            {
                if(beans)beans.gameObject.SetActive(false);
                if(swirl)swirl.gameObject.SetActive(false);
                return;
            }
            p.y=y+.004f;
            float radius=liquid.RadiusAtRimWorld*.67f;
            float k=step==2?Mathf.Clamp01(code%1000/40f):step==1?0:1;
            var s=transform.lossyScale;
            Vector3 size=new Vector3(radius/Mathf.Max(.001f,Mathf.Abs(s.x)),
                radius/Mathf.Max(.001f,Mathf.Abs(s.y)),radius/Mathf.Max(.001f,Mathf.Abs(s.z)));
            if(step<=2 && !beans)beans=Layer(a.BeanCluster,a.BeanSkin,a.BeanMark);
            if(beans)
            {
                beans.gameObject.SetActive(k<1);
                beans.position=p+Vector3.up*(.008f*Mathf.Sin(Time.time*3)-k*.12f*radius);
                beans.localScale=Vector3.Scale(size,new Vector3(1,1-k,1));
                beans.localRotation=Quaternion.Euler(0,Time.time*4,0);
            }
            if(k>0 && !swirl){swirl=Layer(a.Swirl,a.Paste);surface=swirl.GetComponent<MeshRenderer>();}
            if(swirl)
            {
                if(previous!=step)surface.sharedMaterial=step==4?a.Caramel:a.Paste;
                swirl.gameObject.SetActive(k>0);swirl.position=p;
                float remaining=step==6?Mathf.Sqrt(Mathf.Clamp01(vessel.CountOf(a.Anko.Id)/24f)):1;
                swirl.localScale=size*(k*remaining);
                swirl.localRotation=Quaternion.Euler(0,step==4?code%1000*3:step==2?k*180:0,0);
            }
            previous=step;
        }
    }
}
