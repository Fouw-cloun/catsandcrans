using UnityEngine;
namespace CatCooks.Food
{
    public sealed class CoffeeFoamView:MonoBehaviour
    {
        Cookware vessel;
        CoffeeBrew brew;
        CookwareLiquidVisual liquid;
        Transform cap;
        float rise;
        void Awake()
        {
            vessel=GetComponent<Cookware>();
            brew=GetComponent<CoffeeBrew>();
        }
        void LateUpdate()
        {
            var a=CoffeePrep.A;
            if(!a || !a.FoamMesh || !CoffeeBrew.Locked(vessel))
            {
                if(cap)Destroy(cap.gameObject);
                Destroy(this);return;
            }
            if(!liquid)liquid=GetComponentInChildren<CookwareLiquidVisual>();
            bool ready=CoffeeBrew.Drink(vessel.GetView(0).Product);
            rise=Mathf.MoveTowards(rise,brew && brew.Docked?brew.Foam:0,Time.deltaTime*2);
            Vector3 p=vessel.MouthPoint;
            float y=p.y;
            if((!ready && rise<=0) || ((!liquid || !liquid.TryGetSurfaceY(p,out y)) && !brew))
            {
                if(cap)cap.gameObject.SetActive(false);
                return;
            }
            if(!cap)
            {
                cap=new GameObject("Coffee foam").transform;
                cap.SetParent(transform,false);
                cap.gameObject.AddComponent<MeshFilter>().sharedMesh=a.FoamMesh;
                cap.gameObject.AddComponent<MeshRenderer>().sharedMaterial=a.Crema;
            }
            cap.gameObject.SetActive(true);
            p.y=y;
            if(brew)
            {
                var center=transform.position;
                center.y=liquid && liquid.HasLiquid?y:transform.position.y+.28f;
                p=Vector3.Lerp(center,transform.position+transform.up*.68f,rise);
            }
            cap.position=p;
            float radius=brew?.357f:liquid.RadiusAtRimWorld*.86f;
            if(vessel.CountOf(a.SpiltCoffee.Id)>0)radius*=.61f;
            float height=radius*(.28f+rise*(1.68f+.11f*Mathf.Sin(Time.time*9)));
            var s=transform.lossyScale;
            cap.localScale=new Vector3(radius/s.x,height/s.y,radius/s.z);
        }
    }
}
