using UnityEngine;
namespace CatCooks.Food
{
    public sealed class RamenBowl : MonoBehaviour
    {
        public RamenServing Set;
        public PastaProfile Pasta;
        public Chashu Meat;
        public Tonkotsu Soup;
        public GameObject BaseSauce,Broth,Noodles,Onion;
        public GameObject[] Slices,Halves,Hard;
        public bool InUse;
        Cookware vessel;
        void Awake(){vessel=GetComponentInParent<Cookware>();}
        int N(ProductDef d)=>vessel.CountOf(d.Id);
        int Eggs=>N(Set.Half)+N(Set.FirmHalf);
        bool Nest=>N(Pasta.Done)+N(Pasta.Soft)+N(Pasta.Ruined)>0;
        public bool Ready=>N(Pasta.Tare)==1 && N(Soup.Broth)==Tonkotsu.Serving && Nest &&
            N(Meat.Slice)==3 && Eggs==2 && N(Meat.Rings)==1 && vessel.TotalCount==8+Tonkotsu.Serving;
        public int Stars=>5-(N(Pasta.Ruined)>0?3:N(Pasta.Soft)>0?1:0)-(N(Set.FirmHalf)>0?1:0);
        public string Hint()
        {
            string next=N(Pasta.Tare)==0?"Таре · 1 доза":N(Soup.Broth)<Tonkotsu.Serving?$"Тонкоцу · {N(Soup.Broth)}/{Tonkotsu.Serving}":
                !Nest?"ЛКМ · варёная лапша":N(Meat.Slice)<3?$"Чашу · {N(Meat.Slice)}/3":
                Eggs<2?$"Половинки яйца · {Eggs}/2":N(Meat.Rings)==0?"ЛКМ · кольца лука":Ready?"Готово · подай коту":"Убери лишнее";
            return "Рамен · миска\n"+next;
        }
        internal int Pour(ushort id,int count)
        {
            if(InUse || count<=0)return 0;
            int room=id==Pasta.Tare.Id && vessel.TotalCount==0?1:
                id==Soup.Broth.Id && N(Pasta.Tare)==1?Tonkotsu.Serving-N(Soup.Broth):0;
            return room>0?vessel.ServerAddPinch(id,FoodState.Poured,Mathf.Min(room,count),100,false):0;
        }
        internal bool AddNoodles(ushort id)
        {
            var d=id==Pasta.Done.Id?Pasta.Done:id==Pasta.Soft.Id?Pasta.Soft:id==Pasta.Ruined.Id?Pasta.Ruined:null;
            if(!d || !vessel.IsServerInitialized || !Accept(d))return false;
            return vessel.ServerAddPinch(id,FoodState.Boiled,1,100,false)==1;
        }
        bool Accept(ProductDef d)
        {
            if(!d || InUse || N(Pasta.Tare)!=1 || N(Soup.Broth)!=Tonkotsu.Serving)return false;
            if(!Nest)return d==Pasta.Done || d==Pasta.Soft || d==Pasta.Ruined;
            if(N(Meat.Slice)<3)return d==Meat.Slice;
            if(Eggs<2)return d==Set.Half || d==Set.FirmHalf;
            return d==Meat.Rings && N(Meat.Rings)==0;
        }
        internal bool Add(FoodPiece p,PlayerHand hand=null)
        {
            var d=p.Def;
            if(!vessel.IsServerInitialized || p.IsConsumed || p.IsStacked || !Accept(d))return false;
            if(p.StackCount!=0)
            {
                var top=p.TopStackPiece;
                if(!hand || !top || top.Def!=d || top.IsConsumed)return false;
                if(top.Count>1)
                {
                    if(d!=Meat.Rings)return false;
                    top.ServerSetCount(top.Count-1);
                }
                else if(!p.ServerReleaseStackPiece(top) || !vessel.ServerConsumeLoose(top))return false;
                vessel.ServerAddPinch(d.Id,FoodState.Boiled,1,100,false);
                return true;
            }
            if(p.Count>1)
            {
                if(d!=Meat.Rings || !hand)return false;
                p.ServerSetCount(p.Count-1);
            }
            else
            {
                if(hand)hand.ServerDrop(Vector3.zero);
                if(!vessel.ServerConsumeLoose(p))return false;
            }
            vessel.ServerAddPinch(d.Id,FoodState.Boiled,1,100,false);
            return true;
        }
        static void Show(GameObject go,bool visible)
        {
            if(go && go.activeSelf!=visible)go.SetActive(visible);
        }
        void LateUpdate()
        {
            if(!Set || !vessel || !Pasta || !Soup || !Meat)return;
            Show(BaseSauce,N(Pasta.Tare)>0 && N(Soup.Broth)==0);
            Show(Broth,N(Soup.Broth)>0);Show(Noodles,Nest);Show(Onion,N(Meat.Rings)>0);
            for(int i=0;i<3;i++)Show(Slices[i],i<N(Meat.Slice));
            for(int i=0;i<2;i++)
            {
                Show(Halves[i],i<N(Set.Half));
                Show(Hard[i],i>=N(Set.Half) && i<Eggs);
            }
        }
    }
}
