using UnityEngine;

namespace CatCooks.Food
{
    internal static class PotatoIngredientStyle
    {
        internal const int Butter = 0, Salt = 1, Cream = 2;
        private static readonly Material[] materials = new Material[3];

        internal static Material For(int kind)
        {
            if (materials[kind] != null) return materials[kind];
            Shader shader = Resources.Load<Shader>("PotatoSurface/Ingredient");
            if (shader == null || !shader.isSupported) return null;
            var material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            material.SetFloat("_Kind", kind);
            materials[kind] = material;
            return material;
        }
    }
}
