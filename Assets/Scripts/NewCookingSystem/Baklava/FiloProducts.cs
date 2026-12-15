using UnityEngine;
namespace CatCooks.Food
{
    public sealed class FiloProducts:ScriptableObject
    {
        public ProductDef Sweet,Syrup;
        public BaklavaNut Walnut, Pistachio;
        public ProductDef Filling;
        static FiloProducts cached;
        public static FiloProducts Get => cached != null ? cached :
            (cached = Resources.Load<FiloProducts>("Baklava/FiloProducts"));
    }
}
