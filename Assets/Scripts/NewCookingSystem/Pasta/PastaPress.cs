using CatCooks.Food.Tools;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;
namespace CatCooks.Food
{
    // One ball stays in the chamber until all strokes have been accepted by the server.
    public sealed class PastaPress:NetworkBehaviour,IHammerTarget
    {
        public PastaProfile Profile;
        public CookwareDock Dock;
        public Transform Hammer,Spring,Blade,Plug,Round,Wide,Socket,Gate;
        public BoxCollider Pad;
        public AudioClip Clang;
        readonly SyncVar<int> die=new(0),step=new(-1),notice=new();
        readonly SyncVar<bool> seated=new(),cutting=new();
        float until,nextScan,noticeUntil;
        int previous=-2,previousDie=-1;
        float slide,stroke,kick,cut,returnStroke;
        LineRenderer[] strands;
        AudioSource audioOut;
        Cookware Receiver()
        {
            var c=Dock?Dock.SeatedTray:null;
            if(!c || !c.InsideVolume || !RamenPrep.Tray(c) || !c.IsServerInitialized || !c.IsEmpty ||
                c.FreeSpace<Profile.Portions || c.HasLoosePieces)return null;
            if(c.TryGetComponent<InteractableItem>(out var item) && item.IsHeldNet)return null;
            var p=transform.InverseTransformPoint(c.MouthPoint);
            return Mathf.Abs(p.x)<.55f && Mathf.Abs(p.z)<.55f && p.y<1.38f?c:null;
        }
        void Awake()
        {
            if(Dock)Dock.ConfigurePress();
        }
        public override void OnStartServer()
        {
            base.OnStartServer();
            die.Value=0;step.Value=-1;cutting.Value=seated.Value=false;notice.Value=0;
        }
        void Warn(int reason){notice.Value=reason;noticeUntil=Time.time+2;}
        public bool Exchange(int type)
        {
            if(!IsServerInitialized || type<0 || type>2 || type==die.Value)return false;
            if(step.Value>=0 || cutting.Value){Warn(1);return false;}
            if(die.Value!=0)
            {
                var old=die.Value==1?Profile.RoundPlate:Profile.WidePlate;
                if(!old)return false;
                Spawn(Instantiate(old,transform.TransformPoint(new Vector3(0,1.42f,-.89f)),transform.rotation));
            }
            die.Value=type;notice.Value=0;return true;
        }
        public bool Load(PastaProfile profile)
        {
            if(!IsServerInitialized || profile!=Profile || step.Value>=0 || cutting.Value)return false;
            if(die.Value==0){Warn(2);return false;}
            if(!Receiver()){Warn(4);return false;}
            step.Value=0;notice.Value=0;return true;
        }
        float blockFeedUntil;
        internal bool CanReturn=>step.Value>=0 && step.Value<4 && !cutting.Value;
        internal void ReturnBall(PlayerHand hand)
        {
            if(!IsServerInitialized || !hand || hand.HasItem || !CanReturn ||
               !Profile || !Profile.Sheet || !Profile.Sheet.GetComponent<PastaSheet>())return;
            var ball=Instantiate(Profile.Sheet,Gate.position+Vector3.up*.4f,Quaternion.identity);
            Spawn(ball);
            if(!hand.ServerTryHold(ball.GetComponent<PastaSheet>()))
            {
                ball.GetComponent<FishNet.Object.NetworkObject>().Despawn();
                return;
            }
            step.Value=-1;notice.Value=0;blockFeedUntil=Time.time+1;
        }
        public void ServerHammerHit(Vector3 point,Vector3 direction)
        {
            if(!IsServerInitialized || cutting.Value || Time.time<until || step.Value<0 || die.Value==0)return;
            if((Pad.ClosestPoint(point)-point).sqrMagnitude>.12f){Warn(3);return;}
            var c=Receiver();
            if(!c){Warn(4);return;}
            until=Time.time+.48f;
            notice.Value=0;
            if(step.Value<3){step.Value++;return;}
            var product=die.Value==1?Profile.Raw:Profile.Ribbon;
            if(!product || c.ServerAddPinch(product.Id,FoodState.Raw,Profile.Portions,0,false)!=Profile.Portions)return;
            step.Value=4;cutting.Value=true;until=Time.time+1.25f;
        }
        void Update()
        {
            if(!Profile)return;
            if(IsServerInitialized)
            {
                if(cutting.Value && Time.time>=until){step.Value=-1;cutting.Value=false;}
                if(notice.Value!=0 && Time.time>=noticeUntil)notice.Value=0;
                if(Time.time>=nextScan)
                {
                    nextScan=Time.time+.15f;
                    bool available=Receiver()!=null;
                    if(seated.Value!=available)seated.Value=available;
                    if(available && step.Value<0 && die.Value!=0 && Time.time>=blockFeedUntil)
                    {
                        foreach(var col in Physics.OverlapBox(Gate.position,new Vector3(.35f,.31f,.29f),transform.rotation,~0,QueryTriggerInteraction.Ignore))
                        {
                            var ball=col.GetComponentInParent<PastaSheet>();
                            if(!ball || ball.IsHeldNet || ball.ServerHolder || ball.Scraps || !ball.IsSpawned || ball.Profile!=Profile)continue;
                            if(Load(ball.Profile)){ball.NetworkObject.Despawn();break;}
                        }
                    }
                }
            }
            if(IsClientInitialized)Draw();
        }
        void Draw()
        {
            int k=step.Value;
            if(previousDie!=die.Value){slide=previousDie<0?0:1;previousDie=die.Value;}
            slide=Mathf.MoveTowards(slide,0,Time.deltaTime*3);
            Round.gameObject.SetActive(die.Value==1);Wide.gameObject.SetActive(die.Value==2);
            Socket.localPosition=new Vector3(0,1.46f,-.64f*slide);
            if(previous!=k)
            {
                if(previous>=0 && k>previous)
                {
                    kick=1;
                    if(k==4){cut=1;returnStroke=1;}
                    CCRuntimeParticles.Burst(Pad.bounds.center,transform.up,Color.white,Profile.Raw.BaseColor,7,CCRuntimeParticles.Look.Dust.Scaled(.65f));
                    if(Clang)
                    {
                        if(!audioOut){audioOut=gameObject.AddComponent<AudioSource>();audioOut.spatialBlend=1;audioOut.maxDistance=13;}
                        audioOut.PlayOneShot(Clang,.6f);
                    }
                }
                previous=k;
            }
            float dt=Time.deltaTime;
            kick=Mathf.MoveTowards(kick,0,dt*4);
            cut=Mathf.MoveTowards(cut,0,dt*2);
            returnStroke=Mathf.MoveTowards(returnStroke,0,dt);
            float target=k<=0 || (k==4 && returnStroke<.4f)?0:k*.092f;
            stroke=Mathf.MoveTowards(stroke,target,dt*1.35f);
            Hammer.localPosition=Vector3.up*(2.03f-stroke-.045f*kick*Mathf.Sin(kick*5));
            Spring.localScale=new Vector3(1,Mathf.Max(.12f,(Hammer.localPosition.y-1.6f)/.43f),1);
            Blade.localPosition=new Vector3(.43f-.85f*Mathf.Sin(cut*Mathf.PI),1.405f,0);
            Plug.gameObject.SetActive(k>=0 && k<4);
            Plug.localPosition=new Vector3(0,Mathf.Lerp(1.72f,1.58f,Mathf.Clamp01(stroke*10)),-.63f*Mathf.Clamp01(1-stroke*10));
            Plug.localScale=new Vector3(1,Mathf.Max(.06f,.78f-stroke*1.9f),1);
            if(strands==null)
            {
                strands=new LineRenderer[16];
                for(int i=0;i<16;i++)
                {
                    var g=new GameObject("Прядь");g.transform.SetParent(transform,false);
                    var line=strands[i]=g.AddComponent<LineRenderer>();
                    line.sharedMaterial=Profile.Gold;line.useWorldSpace=false;line.positionCount=20;
                    line.numCapVertices=2;
                }
            }
            bool wide=die.Value==2;
            for(int i=0;i<strands.Length;i++)
            {
                var line=strands[i];line.enabled=k>0 && (k!=4 || cut>.5f) && (!wide || i<8);
                if(!line.enabled)continue;
                line.widthMultiplier=wide?.051f:.019f;
                Vector3 start=new Vector3((i%4-1.5f)*.099f,1.43f,(i/4-(wide?.5f:1.5f))*.094f);
                for(int j=0;j<20;j++)
                {
                    float d=j/19f*stroke*3.35f;
                    float trail=Mathf.Max(0,d-.61f);
                    float angle=trail*15+i*2.39f;
                    line.SetPosition(j,start+new Vector3(Mathf.Sin(angle)*(.02f*d+trail*.4f),-Mathf.Min(.61f,d)+trail*.11f,Mathf.Cos(angle)*(.014f*d+trail*.28f)));
                }
            }
        }
        void OnGUI()
        {
            if(!IsClientInitialized || !Camera.main)return;
            var cam=Camera.main.transform;
            if(!Physics.Raycast(cam.position,cam.forward,out var hit,6,~0,QueryTriggerInteraction.Ignore) ||
                hit.collider.GetComponentInParent<PastaPress>()!=this)return;
            string action=notice.Value switch {
                1=>"Смена матрицы только при пустой камере",2=>"Вставь матрицу",3=>"Ударь по красному бойку",4=>"Поставь чистое пустое корыто под пресс",
                _=>cutting.Value?"Срез · поршень возвращается":die.Value==0?"Матрица в руках · ЛКМ":!seated.Value?"Поставь пустое корыто под пресс":step.Value<0?"Корыто на месте · ЛКМ с тестом":$"Кувалда · ЛКМ · {step.Value}/4"};
            if(CanReturn)action+=" · F вернуть тесто";
            GUI.Box(new Rect(Screen.width/2-260,Screen.height-214,520,30),
                (die.Value==1?"Круглая":die.Value==2?"Щелевая":"Без матрицы")+" · "+action);
        }
    }
}
