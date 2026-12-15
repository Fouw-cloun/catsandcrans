using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food
{
    public sealed class CoffeeBrew:NetworkBehaviour
    {
        readonly SyncVar<NetworkObject> truck=new((NetworkObject)null);
        readonly SyncVar<Vector3> seat=new(Vector3.zero);
        readonly SyncVar<int> depth=new(2),progress=new(0);
        readonly SyncVar<bool> raised=new(false);
        Cookware pot;
        PickupItem pickup;
        Rigidbody body;
        CoffeeSandBed bed;
        PlayerHand barista;
        float lease,boil,rest,nextPour,heat=20;
        int rises;
        bool parked;
        readonly System.Collections.Generic.List<(Collider pot,Collider vehicle)> contacts=new();
        CoffeeSandBed isolated;
        float liftHeight;
        void RestoreContacts()
        {
            foreach(var pair in contacts)
                if(pair.pot && pair.vehicle)Physics.IgnoreCollision(pair.pot,pair.vehicle,false);
            contacts.Clear();isolated=null;
        }
        void OnDisable()=>RestoreContacts();
        void Isolate()
        {
            if(isolated==bed)return;
            RestoreContacts();
            var parts=bed.Truck.GetComponentsInChildren<Collider>(true);
            foreach(var c in GetComponentsInChildren<Collider>())
            {
                if(!c.enabled || c.isTrigger || c.attachedRigidbody!=body)continue;
                foreach(var other in parts)
                {
                    if(!other.enabled || !other.gameObject.activeInHierarchy || other.isTrigger ||
                       other.attachedRigidbody==body || Physics.GetIgnoreCollision(c,other))continue;
                    Physics.IgnoreCollision(c,other,true);
                    contacts.Add((c,other));
                }
            }
            if(contacts.Count>0)isolated=bed;
        }
        public bool Docked=>truck.Value!=null;
        internal float Heat=>heat;
        internal bool ControlsHeat=>CoffeePrep.A && pot && pot.CountOf(CoffeePrep.A.Mix.Id)>0 && Docked;
        void Awake()
        {
            pot=GetComponent<Cookware>();pickup=GetComponent<PickupItem>();body=GetComponent<Rigidbody>();
        }

        internal static bool Drink(ushort id)
        {
            var a=CoffeePrep.A;
            return a && a.ReadyCoffee && (id==a.ReadyCoffee.Id || id==a.MildCoffee.Id || id==a.SpiltCoffee.Id);
        }
        internal static bool Locked(Cookware c)=>c && c.ViewCount>0 && CoffeePrep.Liquid(c.GetView(0).Product);
        internal static bool Cup(Cookware c)=>c && c.ViewCount>0 && Drink(c.GetView(0).Product) && SherbetGlassLook.IsGlass(c);
        internal static int Serve(Cookware c,ushort id,int n,byte grade)
        {
            if(!Drink(id) || !SherbetGlassLook.IsGlass(c) || c.AsianInUse || c.HasLoosePieces ||
                c.TotalCount!=c.CountOf(id) || c.TotalCount>=5 || n<=0)return 0;
            return c.ServerAddPinch(id,FoodState.Poured,Mathf.Min(5-c.TotalCount,n),grade,false);
        }
        public static bool TestFill(Cookware c)
        {
#if UNITY_EDITOR
            if(!c || !c.IsServerInitialized || !CoffeePrep.IsPot(c) || !c.TryGetComponent<CoffeeBrew>(out var brew) ||
                !c.IsEmpty || c.HasLoosePieces || brew.Docked || !CoffeePrep.A.ReadyCoffee)return false;
            brew.ResetBatch();
            return c.ServerAddPinch(CoffeePrep.A.Mix.Id,FoodState.Poured,60,100,false)==60;
#else
            return false;
#endif
        }

        internal static bool Locate(CoffeeSandBed sand,Vector3 hit,out Vector3 local)
        {
            local=default;
            if(!sand || !sand.GetComponent<Cookware>().IsServerInitialized || !sand.Surface || sand.Percent<30 || !sand.Truck || sand.Truck.DischargeOpen ||
                Vector3.Dot(sand.Surface.up,Vector3.up)<.97f)return false;
            Transform t=sand.Surface;
            var size=t.lossyScale;
            float x=.77f/Mathf.Abs(size.x),z=.77f/Mathf.Abs(size.z);
            if(x>=.5f || z>=.5f)return false;
            local=t.InverseTransformPoint(hit);
            local.x=Mathf.Clamp(local.x,x-.5f,.5f-x);
            local.z=Mathf.Clamp(local.z,z-.5f,.5f-z);
            local.y=.5f;
            return true;
        }
        internal void Place(PlayerHand hand,CoffeeSandBed sand,Vector3 hit,int level)
        {
            if(!IsServerInitialized || !CoffeePrep.A || !CoffeePrep.A.ReadyCoffee || Docked || !hand || hand.HeldItem!=pickup || !Locate(sand,hit,out var pos))return;
            Vector3 where=sand.Surface.TransformPoint(pos);
            foreach(var vessel in Cookware.All)
                if(vessel && vessel!=pot && CoffeePrep.IsPot(vessel) &&
                    (vessel.transform.position-where).sqrMagnitude<2.56f)return;
            hand.ServerDrop(Vector3.zero);
            if(hand.HasItem)return;
            bed=sand;seat.Value=pos;depth.Value=Mathf.Clamp(level,0,3);
            truck.Value=sand.GetComponent<Cookware>().NetworkObject;
            Anchor();
        }
        internal void Control(PlayerHand hand,bool lift,int wheel)
        {
            if(!IsServerInitialized || !Docked || !hand || hand.HasItem ||
                (barista && barista!=hand && Time.time<lease))return;
            if(wheel!=0)depth.Value=Mathf.Clamp(depth.Value+Mathf.Clamp(wheel,-1,1),0,3);
            if(lift){barista=hand;lease=Time.time+.4f;}
            else if(barista==hand)lease=0;
        }
        internal void Detach(bool taking)
        {
            if(!IsServerInitialized || !Docked)return;
            truck.Value=null;barista=null;raised.Value=false;
            if(!taking && bed && bed.Surface)
            {
                body.position=bed.Surface.TransformPoint(seat.Value)+bed.Surface.up*.71f;
                transform.position=body.position;
            }
            RestoreContacts();bed=null;parked=false;
            if(!taking)body.isKinematic=false;
        }
        void Anchor()
        {
            if(!bed || !bed.Surface)return;
            if(!body.isKinematic){body.linearVelocity=Vector3.zero;body.angularVelocity=Vector3.zero;body.isKinematic=true;}
            Isolate();
            if(!parked)liftHeight=0;
            parked=true;
            var t=bed.Surface;
            float sink=Mathf.Min(.19f*depth.Value,Mathf.Abs(t.lossyScale.y)*.81f);
            liftHeight=Mathf.MoveTowards(liftHeight,raised.Value?1f:0f,Time.deltaTime*3.5f);
            float y=Mathf.Lerp(.655f-sink,.98f,Mathf.SmoothStep(0,1,liftHeight));
            var p=t.TransformPoint(seat.Value)+t.up*y;
            var rot=t.rotation*Quaternion.Euler(0,seat.Value.z>0?-90:90,0);
            body.position=p;body.rotation=rot;
            transform.SetPositionAndRotation(p,rot);
        }
        void LateUpdate()
        {
            if(!Docked)
            {
                if(isolated || contacts.Count>0)RestoreContacts();
                if(parked && IsServerInitialized && !pickup.IsHeldNet)body.isKinematic=false;
                parked=false;bed=null;return;
            }
            if(!bed)bed=truck.Value.GetComponentInChildren<CoffeeSandBed>(true);
            if(!bed || !bed.Surface || !bed.Truck || bed.Percent<30 || bed.Truck.DischargeOpen || Vector3.Dot(bed.Surface.up,Vector3.up)<.94f)
            {
                if(IsServerInitialized)Detach(false);
                return;
            }
            if(!pickup.IsHeldNet)Anchor();
        }
        void ResetBatch()
        {
            heat=20;rises=0;rest=boil=0;
            if(progress.Value!=0)progress.Value=0;
        }
        void Update()
        {
            if(!IsServerInitialized || !CoffeePrep.A || !CoffeePrep.A.ReadyCoffee)return;
            if(Docked)
            {
                bool up=barista && !barista.HasItem && Time.time<lease &&
                    (barista.transform.position-transform.position).sqrMagnitude<49;
                if(raised.Value!=up)raised.Value=up;
            }
            var a=CoffeePrep.A;
            int n=pot.CountOf(a.Mix.Id);
            if(n==0){ResetBatch();return;}
            if(n!=pot.TotalCount || !Docked || !bed)
            {
                boil=rest=0;
                if(progress.Value!=rises*10000)progress.Value=rises*10000;
                heat=Mathf.MoveTowards(heat,20,Time.deltaTime);
                return;
            }
            float dt=Mathf.Min(.15f,Time.deltaTime);
            float sand=bed.SandC;
            bool upNow=raised.Value;
            float speed=.38f+.25f*depth.Value;
            heat=Mathf.MoveTowards(heat,upNow?20:Mathf.Min(100,sand),dt*(upNow?3:Mathf.Max(1,sand*.038f)*speed));
            if(upNow)
            {
                if(boil>=3)
                {
                    rest+=dt;
                    if(rest>=3)
                    {
                        rises++;rest=boil=0;heat=Mathf.Min(heat,85);
                        if(rises>=2){Finish(n,false);return;}
                    }
                }
                else boil=Mathf.Max(0,boil-2*dt);
            }
            else
            {
                rest=0;
                if(heat>=92 && sand>100)boil+=dt*Mathf.Min(1.15f,speed*Mathf.Clamp(sand/165,.65f,1.65f));
                else boil=Mathf.Max(0,boil-dt);
                if(boil>=7){Finish(n,true);return;}
            }
            int snapshot=rises*10000+Mathf.FloorToInt(rest*10)*100+Mathf.FloorToInt(boil*10);
            if(progress.Value!=snapshot)progress.Value=snapshot;
        }
        void Finish(int n,bool spilled)
        {
            var a=CoffeePrep.A;
            byte grade=pot.GetView(0).Cook;
            int lost=spilled?Mathf.Min(5,n):0;
            ushort id=(spilled?a.SpiltCoffee:grade>=90?a.ReadyCoffee:a.MildCoffee).Id;
            pot.ServerTake(a.Mix.Id,n);
            if(n>lost)pot.ServerAddPinch(id,FoodState.Poured,n-lost,grade,false);
            if(lost>0 && LiquidPuddle.DefaultPrefab)
                LiquidPuddle.ServerAddAt(LiquidPuddle.DefaultPrefab,id,transform.TransformPoint(.67f,.58f,0),lost);
            ResetBatch();
        }
        internal void Pour(PlayerHand hand,Cookware cup)
        {
            if(!IsServerInitialized || !hand || hand.HeldItem!=pickup || Time.time<nextPour ||
                !cup || pot.ViewCount!=1 || pot.TotalCount<5 || !cup.IsEmpty || !SherbetGlassLook.IsGlass(cup))return;
            var v=pot.GetView(0);
            if(!Drink(v.Product) || Serve(cup,v.Product,5,v.Cook)!=5)return;
            pot.ServerTake(v.Product,5);nextPour=Time.time+.65f;
            RpcStream(cup.MouthPoint);
        }
        [ObserversRpc]
        void RpcStream(Vector3 end)
        {
            var go=new GameObject("Coffee stream");
            var line=go.AddComponent<LineRenderer>();line.sharedMaterial=CoffeePrep.A.BrownSkin;
            line.startWidth=.045f;line.endWidth=.023f;line.positionCount=13;
            var start=transform.TransformPoint(.64f,.59f,0);
            for(int i=0;i<=12;i++){float u=i/12f;var p=Vector3.Lerp(start,end,u);p.y=Mathf.Lerp(start.y,end.y,u*u);line.SetPosition(i,p);}
            Destroy(go,.43f);
        }
        internal float Foam=>Mathf.Clamp01(progress.Value%100*.01f/.45f)*(1-progress.Value/100%100/30f);
        internal string Status()
        {
            int p=progress.Value,b=p%100,r=p/100%100;
            if(pot.ViewCount==1 && Drink(pot.GetView(0).Product))
                return (pot.GetView(0).Product==CoffeePrep.A.SpiltCoffee.Id?"Кофе убежал":"Кофе готов")+
                    $" · {pot.TotalCount/5} чашек\nПоловник ЛКМ или F взять · ПКМ в пустую кружку";
            if(!Docked)return pot.CountOf(CoffeePrep.A.Mix.Id)>0?"Смесь готова · F взять · ЛКМ по песку":null;
            string cue=pot.IsEmpty?"Турка пуста":r>0?$"Держи над песком {r*.1f:0.0}/3 с":
                raised.Value?"Отпусти ЛКМ":b>=30?"ПОДНИМИ · зажми ЛКМ!":b>0?"Пенка растёт":"Жди подъёма пены";
            return $"Турка · {pot.GetComponent<CookwareHeat>().TemperatureC:0} °C · песок {(bed?bed.SandC:0):0} °C\nГлубина {depth.Value}/3 · подъёмы {p/10000}/2 · {cue}";
        }
    }
}
