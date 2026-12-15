using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food
{
    [RequireComponent(typeof(FoodPiece),typeof(Rigidbody))]
    public sealed class WellingtonBeef : NetworkBehaviour, IFoodPutHandler
    {
        public const float Length=3.78f;
        public ProductDef Salt, Pepper;
        public Material Crust, Mustard;
        readonly SyncVar<int> seasoning=new(), face=new(), done=new(), coating=new(), remaining=new(5);
        readonly SyncVar<int> temperature=new(-1);
        readonly float[] elapsed=new float[4];
        FoodPiece food;
        Rigidbody body;
        MeshRenderer skin;
        Material[] surfaces;
        Material raw;
        int last=-1;
        float contact=-10,turnAt;
        public bool Ready=>coating.Value==255;

        void Awake()
        {
            food=GetComponent<FoodPiece>();
            body=GetComponent<Rigidbody>();
            skin=GetComponent<MeshRenderer>();
            surfaces=skin.sharedMaterials;
            raw=surfaces[0];
        }

        public bool ServerHandlePut(Cookware vessel,out bool accepted)
        {
            accepted=!food.IsHeld;
            if(accepted)vessel.ServerAdoptLoose(food);
            return true;
        }

        public bool Season(ushort id)
        {
            if(!IsServerInitialized || food.IsHeld)return false;
            int bit=Salt && Salt.Id==id?1:Pepper && Pepper.Id==id?2:0;
            if(bit==0 || (seasoning.Value&bit)!=0)return false;
            seasoning.Value|=bit;
            return true;
        }

        public void Pan(Cookware pan,float temp,bool heat,float dt)
        {
            if(food.IsHeld || food.IsConsumed)return;
            var volume=pan.InsideVolume;
            if(volume && (volume.ClosestPoint(body.worldCenterOfMass)-body.worldCenterOfMass).sqrMagnitude>1f)return;
            contact=Time.time;
            temperature.Value=Mathf.RoundToInt(temp);
            if(done.Value==15)return;
            Align();
            if(seasoning.Value!=3 || !heat || temp<120 || pan.TotalCount!=0)return;
            int i=face.Value;
            elapsed[i]=Mathf.Min(5,elapsed[i]+dt);
            remaining.Value=Mathf.CeilToInt(5-elapsed[i]);
            if(elapsed[i]>=5)done.Value|=1<<i;
        }
        void Align()
        {
            Vector3 axis=Vector3.ProjectOnPlane(transform.right,Vector3.up);
            if(axis.sqrMagnitude<.001f)axis=Vector3.right;
            var rot=Quaternion.LookRotation(Vector3.Cross(axis,Vector3.up),Vector3.up)*Quaternion.AngleAxis(-90*face.Value,Vector3.right);
            if(Quaternion.Angle(body.rotation,rot)>.2f)body.rotation=rot;
            if(!body.isKinematic)body.angularVelocity=Vector3.zero;
        }
        public void Turn()
        {
            if(!IsServerInitialized || food.IsHeld || Time.time-contact>1 || Time.time<turnAt || done.Value==15)return;
            turnAt=Time.time+.25f;
            face.Value=(face.Value+1)%4;
            remaining.Value=Mathf.CeilToInt(5-elapsed[face.Value]);
            Align();
        }
        public bool Coat(Vector3 point)
        {
            if(!IsServerInitialized || done.Value!=15 || Ready || food.IsHeld)return false;
            int i=Mathf.Clamp(Mathf.FloorToInt((transform.InverseTransformPoint(point).x/Length+.5f)*8),0,7);
            int mask=coating.Value|((7<<i)>>1 & 255);
            if(mask==coating.Value)return false;
            coating.Value=Count(mask)>=7?255:mask;
            return true;
        }
        static int Count(int mask)
        {
            int n=0;
            for(;mask!=0;mask>>=1)n+=mask&1;
            return n;
        }

        WellingtonCut finish;
        int previousLayer=-1;
        void Update()
        {
            if(IsServerInitialized && temperature.Value>=0 && Time.time-contact>1)temperature.Value=-1;
            if(!finish)finish=GetComponent<WellingtonCut>();
            if(finish && finish.Finished)return;
            int layer=finish?finish.LayerKey:0;
            if(layer!=previousLayer){last=-1;previousLayer=layer;}
            int key=done.Value|(coating.Value<<4);
            if(last==key || surfaces.Length!=33)return;
            last=key;
            for(int i=0;i<32;i++)
                surfaces[i]=(coating.Value&(1<<(i/4)))!=0?Mustard:(done.Value&(1<<(i%4)))!=0?Crust:raw;
            if(finish && Ready)
            {
                for(int i=0;i<32;i++)surfaces[i]=finish.Layer(i/4,surfaces[i]);
                if(layer>0)surfaces[32]=finish.Layer(0,surfaces[32]);
            }
            skin.sharedMaterials=surfaces;
        }
        void OnGUI()
        {
            if(Event.current.type!=EventType.Repaint || !IsClientInitialized || food.IsHeld || !Camera.main)return;
            var ray=Camera.main.ViewportPointToRay(new Vector3(.5f,.5f,0));
            if(!Physics.Raycast(ray,out var h,9f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore) ||
                h.collider.GetComponentInParent<WellingtonBeef>()!=this)return;
            string text=Ready && finish?finish.Hint():
                done.Value==15?$"Горчица {Count(coating.Value)}/8 · веди кистью вдоль мяса с ЛКМ":
                seasoning.Value!=3?"ПКМ · добавь "+((seasoning.Value&1)==0?"соль мастерком ":"")+((seasoning.Value&2)==0?"перец из банки":""):
                temperature.Value<0?"На пустую сковороду · огонь от 120 °C":
                $"Сковорода {temperature.Value} °C · готово {Count(done.Value)}/4 · грань {face.Value+1} · "+
                (remaining.Value==0?"клещи ЛКМ — повернуть":$"{remaining.Value} с · сухая жарка от 120 °C");
            GUI.Box(new Rect(Screen.width*.5f-260,Screen.height*.73f,520,28),"Веллингтон · "+text);
        }
    }
}
