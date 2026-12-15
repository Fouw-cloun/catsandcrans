using UnityEngine;
namespace CatCooks.Food
{
    public sealed class RamenServing : ScriptableObject
    {
        public ProductDef Egg,Half,FirmHalf;
        public GameObject Raw,Boiled,Firm,SoftSlice,FirmSlice,Bowl;
        public Material Shell,White,Marinated;
        static RamenServing recipe;
        static bool loaded;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetRecipe(){recipe=null;loaded=false;}
        public static RamenServing Get
        {
            get
            {
                if(!loaded){recipe=Resources.Load<RamenServing>("Ramen/Serving");loaded=true;}
                return recipe;
            }
        }
    }
}
