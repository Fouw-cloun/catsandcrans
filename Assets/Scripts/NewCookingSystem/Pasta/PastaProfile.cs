using UnityEngine;
using CatCooks.Food.Tools;
namespace CatCooks.Food
{
    [CreateAssetMenu(menuName="CatCooks/Pasta profile")]
    public sealed class PastaProfile:ScriptableObject
    {
        public PastaShape Die;
        [Range(1,32)] public int Portions=12;
        [Range(3,18)] public int Strands=9;
        public float Radius=.009f,Length=.48f,Turns=1.5f,WindTurns=.6f;
        public float Ready=17,IdealEnd=25,SoftEnd=40;
        public int FlourScoops=6,Water=7,SaltPortions=2,SodaPortions=2;
        public float MixTime=20;
        public ProductDef Flour,Salt,Soda,Paste,Tare,Raw,Done,Soft,Ruined;
        public bool DirectPress;
        public ProductDef Ribbon;
        public GameObject RoundPlate,WidePlate,WideNest;
        public GameObject Sheet,Scraps,Basket,Nest,Cooked,Tender,Waste;
        public Mesh[] Steps;
        public Material Dough,Gold,Metal;
        static PastaProfile recipe;
        static bool checkedAsset;
        public static PastaProfile Ramen
        {
            get
            {
                if(!checkedAsset){recipe=Resources.Load<PastaProfile>("Ramen/Noodles");checkedAsset=true;}
                return recipe;
            }
        }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetRecipe(){recipe=null;checkedAsset=false;}
        public static bool IsTare(ushort id)=>Ramen && Ramen.Tare && id==Ramen.Tare.Id;
        public GameObject Result(float seconds)=>seconds<Ready?null:seconds<=IdealEnd?Cooked:seconds<=SoftEnd?Tender:Waste;
    }
}
