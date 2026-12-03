using System.Collections.Generic;
using UnityEngine;

namespace CatCooks.Food
{
    // Material swaps are local to the loaf renderer. Pooled bread gets its slots back.
    internal sealed class CutletSoakLook : MonoBehaviour
    {
        private FoodPiece piece;
        private Material paint;
        private readonly Dictionary<Renderer,Material[]> original = new Dictionary<Renderer,Material[]>();
        private MaterialPropertyBlock block;

        internal void SetWet(FoodPiece owner, float wet)
        {
            if (wet <= .001f || owner.IsConsumed) return;
            piece = owner;
            if (paint == null) paint = CutletPrepArt.Paint(PrepLook.Soaked);
            if (paint == null) return;
            if (original.Count == 0)
            {
                foreach (MeshRenderer renderer in owner.GetComponentsInChildren<MeshRenderer>())
                {
                    var slots = renderer.sharedMaterials;
                    if (slots.Length == 0 || !renderer.enabled) continue;
                    original.Add(renderer,slots);
                    var coated = (Material[])slots.Clone();
                    for (int i=0;i<coated.Length;i++) coated[i] = paint;
                    renderer.sharedMaterials = coated;
                }
            }
            if (block == null) block = new MaterialPropertyBlock();
            foreach (var renderer in original.Keys)
            {
                if (renderer == null) continue;
                renderer.GetPropertyBlock(block);
                block.SetFloat("_WetCrumb",wet);
                renderer.SetPropertyBlock(block);
            }
        }

        private void LateUpdate()
        {
            if (original.Count > 0 && (piece == null || piece.Def == null || piece.IsConsumed ||
                piece.Def.Title != CookRecipeBook.Cutlets.Crumb || FoodStateInfo.IsSpoiled(piece.State))) Restore();
        }

        private void Restore()
        {
            foreach (var entry in original)
            {
                if (entry.Key == null) continue;
                var slots = entry.Key.sharedMaterials;
                for (int i=0;i<Mathf.Min(slots.Length,entry.Value.Length);i++)
                    if (slots[i] == paint) slots[i] = entry.Value[i];
                entry.Key.sharedMaterials = slots;
                if (block == null) continue;
                entry.Key.GetPropertyBlock(block);
                block.SetFloat("_WetCrumb",0);
                entry.Key.SetPropertyBlock(block);
            }
            original.Clear();
        }

        private void OnDisable() => Restore();
    }
}
