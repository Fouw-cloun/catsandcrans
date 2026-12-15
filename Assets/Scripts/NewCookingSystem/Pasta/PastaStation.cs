using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;
namespace CatCooks.Food
{
    public sealed class PastaStation:NetworkBehaviour
    {
        public PastaProfile Profile;
        public Transform Wheel,LeftRoll,RightRoll,Outlet,Feed;
        readonly SyncVar<int> remaining=new(),feed=new(),wind=new();
        float advance,coil,lastCrank,lastWind;
        LineRenderer[] strands;
        int drawn=-1;
        public bool Load(PastaProfile p)
        {
            if(!IsServerInitialized || !p || p.DirectPress || p!=Profile || remaining.Value>0)return false;
            advance=coil=0;feed.Value=wind.Value=0;remaining.Value=p.Portions;
            return true;
        }
        internal void Work(bool output,float turns)
        {
            if(!Profile || !IsServerInitialized || remaining.Value<=0)return;
            if(!output && feed.Value<100)
            {
                if(Time.time<lastCrank)return;
                lastCrank=Time.time+.035f;
                advance+=Mathf.Clamp(turns,0,.2f);
                feed.Value=Mathf.Min(100,(int)(100*advance/Mathf.Max(.1f,Profile.Turns)));
            }
            if(output && feed.Value==100 && wind.Value<100)
            {
                if(Time.time<lastWind)return;
                lastWind=Time.time+.035f;
                coil+=Mathf.Clamp(turns,0,.2f);
                wind.Value=Mathf.Min(100,(int)(100*coil/Mathf.Max(.1f,Profile.WindTurns)));
            }
        }
        internal void ReleaseNest()
        {
            if(!IsServerInitialized || wind.Value!=100 || remaining.Value<=0 || !Profile.Nest)return;
            wind.Value=feed.Value=0;advance=coil=0;remaining.Value--;
            var obj=Instantiate(Profile.Nest,Outlet.position+Outlet.right*.47f+Vector3.up*.12f,Quaternion.identity);
            Spawn(obj);
        }
        void Update()
        {
            if(!Profile || !IsClientInitialized || !Outlet)return;
            int key=remaining.Value*20000+feed.Value*101+wind.Value;
            if(drawn==key)return;
            if(feed.Value>0 && feed.Value<100 && (drawn<0 || drawn/2500!=key/2500))
                CCRuntimeParticles.Burst(LeftRoll.position,Vector3.up,Color.white,Color.white,3,CCRuntimeParticles.Look.Dust.Scaled(.45f));
            drawn=key;
            float f=feed.Value*.01f,w=wind.Value*.01f;
            float degrees=(Profile.Portions-remaining.Value+f)*Profile.Turns*360;
            Wheel.localRotation=Quaternion.AngleAxis(degrees,Vector3.forward);
            LeftRoll.localRotation=Quaternion.AngleAxis(degrees,Vector3.right);
            RightRoll.localRotation=Quaternion.AngleAxis(-degrees,Vector3.right);
            Feed.gameObject.SetActive(remaining.Value>0);
            Feed.localScale=new Vector3(.43f,.52f*Mathf.Max(.02f,(remaining.Value-f)/Profile.Portions),.033f);
            Feed.localPosition=new Vector3(0,1.08f+Feed.localScale.y*.5f,0);
            if(strands==null)
            {
                strands=new LineRenderer[Profile.Strands];
                for(int i=0;i<strands.Length;i++)
                {
                    var g=new GameObject("Noodle "+i);
                    g.transform.SetParent(Outlet,false);
                    var line=strands[i]=g.AddComponent<LineRenderer>();
                    line.sharedMaterial=Profile.Gold;line.useWorldSpace=false;
                    line.widthMultiplier=Profile.Radius*(Profile.Die==Tools.PastaShape.Linguine?3.5f:2f);line.numCapVertices=3;line.positionCount=36;
                }
            }
            for(int i=0;i<strands.Length;i++)
            {
                var line=strands[i];line.enabled=f>0;
                if(!line.enabled)continue;
                for(int j=0;j<36;j++)
                {
                    float t=j/35f,angle=t*12+i*.8f;
                    float ripple=Profile.Die==Tools.PastaShape.Fusilli?.032f:.009f;
                    float x=(i-(strands.Length-1)*.5f)*Profile.Radius*2.15f;
                    var hanging=new Vector3(x+ripple*Mathf.Sin(angle),-t*t*Profile.Length*f,t*f*.18f);
                    var curled=new Vector3(.11f*Mathf.Cos(angle),-.18f+.06f*t+i*.007f,.12f+.11f*Mathf.Sin(angle));
                    line.SetPosition(j,Outlet.TransformPoint(Vector3.Lerp(hanging,curled,w)));
                }
            }
        }
        void OnGUI()
        {
            if(!IsClientInitialized || !Profile || Profile.DirectPress || !Camera.main)return;
            var t=Camera.main.transform;
            if(!Physics.Raycast(t.position,t.forward,out var h,6,~0,QueryTriggerInteraction.Ignore) ||
               h.collider.GetComponentInParent<PastaStation>()!=this)return;
            string action=remaining.Value==0?"Пласт в руках · ЛКМ на станок":feed.Value<100?
                $"Клещи · ЛКМ кругами на колесе · {feed.Value}%":wind.Value<100?
                $"Клещи · ЛКМ кругами на выходе · {wind.Value}%":"Клещи · ПКМ снять гнездо";
            GUI.Box(new Rect(Screen.width/2-250,Screen.height-180,500,28),$"Паста · {remaining.Value} · {action}");
        }
    }
}
