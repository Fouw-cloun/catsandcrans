using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;
namespace CatCooks.Food
{
    public sealed class Ajitama : NetworkBehaviour,ICuttable,IFoodPutHandler
    {
        public bool Firm;
        FoodPiece food;
        Renderer skin;
        readonly SyncVar<int> soaked=new();
        float seconds;
        void Awake(){food=GetComponent<FoodPiece>();skin=GetComponent<Renderer>();}
        public bool ServerHandlePut(Cookware c,out bool accepted)
        {
            accepted=RamenPrep.Tray(c);
            if(accepted)c.ServerAdoptLoose(food);
            return true;
        }
        static PhysicsMaterial softMaterial;
        BoxCollider shell;
        PhysicsMaterial original;
        Transform spring,model;
        Renderer softSkin;
        bool soft;
        Vector3 lastPos,velocity;
        float squash,speed,impact,nextKick;

        void SetPeeled(bool value)
        {
            if(soft==value)return;
            soft=value;
            if(!shell)shell=GetComponent<BoxCollider>();
            if(value)
            {
                original=shell.sharedMaterial;
                if(!softMaterial)
                    softMaterial=new PhysicsMaterial("Ajitama")
                    {
                        bounciness=.17f, bounceCombine=PhysicsMaterialCombine.Maximum,
                        dynamicFriction=.55f, staticFriction=.65f,
                        frictionCombine=PhysicsMaterialCombine.Maximum
                    };
                shell.sharedMaterial=softMaterial;
            }
            else shell.sharedMaterial=original;
            if(!IsClientInitialized)return;
            if(value && !spring)
            {
                var mesh=GetComponent<MeshFilter>().sharedMesh;
                spring=new GameObject("Egg spring").transform;
                spring.SetParent(transform,false);
                spring.localPosition=mesh.bounds.center;
                model=new GameObject("Peeled egg").transform;
                model.SetParent(spring,false);
                model.gameObject.layer=gameObject.layer;
                model.gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;
                softSkin=model.gameObject.AddComponent<MeshRenderer>();
            }
            if(spring)spring.gameObject.SetActive(value);
            skin.forceRenderingOff=value;
            lastPos=transform.position;
            velocity=Vector3.zero;
            squash=impact=0;
            speed=value?1.05f:0;
        }
        void OnCollisionEnter(Collision hit)
        {
            if(soft && IsClientInitialized && hit.contactCount>0)
                impact=Mathf.Max(impact,Mathf.Abs(Vector3.Dot(hit.relativeVelocity,hit.GetContact(0).normal)));
        }
        void LateUpdate()
        {
            if(!soft || !spring || !skin || !IsClientInitialized)return;
            softSkin.enabled=skin.enabled;
            if(softSkin.sharedMaterial!=skin.sharedMaterial)softSkin.sharedMaterial=skin.sharedMaterial;
            float dt=Time.deltaTime;
            if(dt<=0)return;
            Vector3 delta=transform.position-lastPos;
            lastPos=transform.position;
            // Velocity changes also drive remote copies with kinematic network transforms.
            Vector3 v=delta.sqrMagnitude<.49f?Vector3.ClampMagnitude(delta/dt,9f):Vector3.zero;
            float kick=Mathf.Max(impact,(v-velocity).magnitude);
            velocity=v;impact=0;
            if(kick>.7f && Time.time>=nextKick)
            {
                nextKick=Time.time+.14f;
                speed=Mathf.Clamp(speed+Mathf.Min(3.4f,(kick-.7f)*.65f),-4,4);
            }
            float time=Mathf.Min(dt,.1f);
            while(time>0)
            {
                float h=Mathf.Min(time,1f/120);
                speed-=h*(560*squash+12*speed);
                squash=Mathf.Clamp(squash+h*speed,-.07f,.115f);
                time-=h;
            }
            float height=1-squash,width=1/Mathf.Sqrt(height);
            // Compress vertically even when the egg is on its side. Keep the physics root unchanged.
            spring.rotation=Quaternion.identity;
            spring.localScale=new Vector3(width,height,width);
            model.localRotation=transform.rotation;
            model.localPosition=model.localRotation*(-spring.localPosition);
        }
        void Update()
        {
            if(!food || food.IsConsumed || !RamenServing.Get)return;
            bool peeled=food.State==FoodState.Peeled;
            SetPeeled(peeled);
            var a=RamenServing.Get;
            var mat=soaked.Value>=60?a.Marinated:peeled?a.White:a.Shell;
            if(skin && skin.sharedMaterial!=mat)skin.sharedMaterial=mat;
            if(!IsServerInitialized || !peeled || food.IsHeld || soaked.Value>=60 || !Chashu.Get)return;
            ushort soy=Chashu.Get.Soy.Id;
            foreach(var c in Cookware.All)
            {
                if(!c || !RamenPrep.Tray(c) || !c.InsideVolume || (!c.IsInside(transform.position) && !c.IsInside(transform.position+Vector3.up*.055f))
                    || c.TotalCount<=0 || c.CountOf(soy)!=c.TotalCount)continue;
                seconds+=Time.deltaTime;
                if(seconds>=60 && c.ServerTake(soy,1)==1)soaked.Value=60;
                else soaked.Value=Mathf.Min(59,(int)seconds);
                break;
            }
        }
        void OnGUI()
        {
            if(!IsClientInitialized || !food || food.IsHeldNet || !Camera.main)return;
            var cam=Camera.main.transform;
            if(!Physics.Raycast(cam.position,cam.forward,out var hit,5,~0,QueryTriggerInteraction.Ignore)
               || hit.collider.GetComponentInParent<Ajitama>()!=this)return;
            var msg=food.State==FoodState.Raw?"Вари в кастрюле 22–28 с":
                food.State==FoodState.Boiled?"Шлифмашинкой сними скорлупу":
                CanCut?"ЛКМ пилой · разрезать пополам":$"В корыто с соевым соусом · {soaked.Value}/60 с";
            GUI.Box(new Rect(Screen.width/2-210,Screen.height-166,420,26),msg);
        }
        public bool CanCut=>food && !food.IsConsumed && !food.IsHeldNet && soaked.Value==60;
        public float SecondsPerCut=>.55f;
        public bool ClampWhileCutting=>false;
        public Color CrumbColor=>Color.white;
        public string CutLabel=>"Адзитама";
        public Vector3 CutPoint()=>transform.position;
        public void ServerSetClamped(bool value){}
        public void ServerCutOne(ProcessDef process,float quality)
        {
            if(!IsServerInitialized || !CanCut || food.IsHeld)return;
            var a=RamenServing.Get;
            var prefab=Firm?a.FirmSlice:a.SoftSlice;
            if(!prefab || !food.ServerTryConsume())return;
            GetComponent<BoxCollider>().enabled=false;
            for(int i=-1;i<=1;i+=2)
                Spawn(Instantiate(prefab,transform.position+Vector3.right*(.33f*i)+Vector3.up*.16f,Quaternion.identity));
            NetworkObject.Despawn();
        }
    }
}
