using UnityEngine;
namespace CatCooks.Food
{
    // One network snapshot for the bed. The surface and the walk collider move together.
    public sealed class CoffeeSandBed:MonoBehaviour
    {
        public DumpTruckVehicle Truck;
        public Transform Surface;
        public Vector3 FullScale,Base;
        public float Height;
        Cookware vessel;
        float metal=20,sand=20,fill=1,clock;
        readonly RaycastHit[] hits=new RaycastHit[48];
        readonly float[] zones=new float[24];
        int visual=-1;
        public float SandC=>vessel?(vessel.BedState.Value/1000)%1000:20;
        public float MetalC=>vessel?vessel.BedState.Value%1000:20;
        public int Percent=>vessel?vessel.BedState.Value/1000000:100;
        public string Hint=>$"Кузов {MetalC:0} °C · песок {Percent}% · {SandC:0} °C\n"+(Percent==0?"Кузов разгружен":SandC<140?"Грей дно и борта горелкой":SandC<=200?"Песок прогрет":"Перегрев · дай остыть");
        void Awake(){vessel=GetComponent<Cookware>();for(int i=0;i<zones.Length;i++)zones[i]=20;}
        void Update()
        {
            if(!Truck || !Truck.Bed || !Surface || !vessel)return;
            if(vessel.IsServerInitialized)
            {
                clock+=Time.deltaTime;
                if(clock>=.1f){Tick(Mathf.Min(clock,.25f));clock=0;}
            }
            int percent=Percent;
            if(visual==percent)return;
            visual=percent;
            float k=percent*.01f;
            Surface.gameObject.SetActive(percent>0);
            Surface.localScale=new Vector3(FullScale.x,FullScale.y*Mathf.Max(.001f,k),FullScale.z);
            Surface.localPosition=Base+Vector3.up*(k*Height*.5f);
        }
        void Tick(float dt)
        {
            if(Truck.DischargeOpen)fill=Mathf.Max(0,fill-dt*.12f);
            HeatJets.Prune();
            foreach(var jet in HeatJets.All)
            {
                if(!jet.JetActive || jet.JetLength<=0)continue;
                int count=Physics.SphereCastNonAlloc(jet.JetOrigin,Mathf.Max(.025f,jet.JetRadius*.45f),
                    jet.JetDirection,hits,jet.JetLength,~0,QueryTriggerInteraction.Ignore);
                float best=float.MaxValue;Transform target=null;Vector3 point=default;
                for(int i=0;i<count;i++)
                {
                    var h=hits[i];var t=h.collider.transform;
                    if(h.distance>=best || h.distance<=.001f || t.IsChildOf(jet.JetRoot))continue;
                    best=h.distance;target=t;point=h.point;
                }
                if(!target || !target.IsChildOf(Truck.Bed) || target.IsChildOf(Surface))continue;
                var p=Surface.parent.InverseTransformPoint(point)-Base;
                float x=(p.x/FullScale.x+.5f)*4-.5f,z=(p.z/FullScale.z+.5f)*6-.5f;
                for(int i=0;i<zones.Length;i++)
                {
                    float d=Mathf.Pow(i%4-x,2)+Mathf.Pow(i/4-z,2);
                    zones[i]=Mathf.Min(440,zones[i]+dt*jet.JetPower*(3+52/(1+d)));
                }
            }
            float total=0;
            for(int i=0;i<zones.Length;i++)
            {
                float t=Mathf.Lerp(zones[i],metal,dt*.35f);
                zones[i]=Mathf.MoveTowards(t,20,dt*(.45f+.004f*(t-20)));
                total+=zones[i];
            }
            metal=total/zones.Length;
            sand=fill<=0?20:Mathf.Lerp(sand,metal,dt*.19f);
            vessel.ServerSetExternalTemperature(metal);
            int packed=Mathf.RoundToInt(fill*100)*1000000+Mathf.RoundToInt(sand)*1000+Mathf.RoundToInt(metal);
            if(vessel.BedState.Value!=packed)vessel.BedState.Value=packed;
        }
    }
}
