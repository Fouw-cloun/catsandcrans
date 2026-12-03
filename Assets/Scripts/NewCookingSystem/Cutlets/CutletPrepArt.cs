using System.Collections.Generic;
using UnityEngine;

namespace CatCooks.Food
{
    internal enum PrepLook { None, Beef, Pork, Salt, Pepper, Crumbs, Soaked, Bread, Mix, Milk, Oil }

    internal static class CutletPrepArt
    {
        internal const string Folder = "CutletPrep/";
        private static readonly Dictionary<PrepLook, Mesh> Meshes = new Dictionary<PrepLook, Mesh>();
        private static readonly Dictionary<PrepLook, Material> Materials = new Dictionary<PrepLook, Material>();
        private static readonly Dictionary<PrepLook, FoodSubstance> Profiles = new Dictionary<PrepLook, FoodSubstance>();

        internal static PrepLook Identify(string title)
        {
            switch (title)
            {
                case CookRecipeBook.Cutlets.BeefMince: return PrepLook.Beef;
                case CookRecipeBook.Cutlets.PorkMince: return PrepLook.Pork;
                case "Соль": return PrepLook.Salt;
                case "Перец черный":
                case "Перец чёрный": return PrepLook.Pepper;
                case CookRecipeBook.Cutlets.Crumbs: return PrepLook.Crumbs;
                case CookRecipeBook.Cutlets.Crumb: return PrepLook.Soaked;
                case CookRecipeBook.Cutlets.BreadMass: return PrepLook.Bread;
                case CookRecipeBook.Cutlets.Mince: return PrepLook.Mix;
                case "Молоко": return PrepLook.Milk;
                case "Масло подсолнечное": return PrepLook.Oil;
                default: return PrepLook.None;
            }
        }

        internal static bool Liquid(PrepLook look) => look == PrepLook.Milk || look == PrepLook.Oil;
        private static bool Powder(PrepLook look) =>
            look == PrepLook.Salt || look == PrepLook.Pepper || look == PrepLook.Crumbs;

        internal static PrepLook Fresh(ProductDef product, FoodState state)
        {
            if (product == null || FoodStateInfo.IsSpoiled(state) || state == FoodState.Frozen ||
                state == FoodState.Dissolved || state == FoodState.Melted ||
                ((int)state >= (int)FoodState.Fried && (int)state <= (int)FoodState.Torched))
                return PrepLook.None;
            var look = Identify(product.Title);
            return look == PrepLook.Soaked && state != FoodState.PileSwollen ? PrepLook.None : look;
        }

        internal static Mesh Shape(PrepLook look)
        {
            if (!Meshes.TryGetValue(look,out Mesh mesh))
                Meshes[look] = mesh = Resources.Load<Mesh>(Folder + look);
            return mesh;
        }

        internal static Material Paint(PrepLook look)
        {
            if (look == PrepLook.None) return null;
            if (Materials.TryGetValue(look,out Material cached)) return cached;
            bool liquid = Liquid(look);
            var shader = Resources.Load<Shader>(Folder + (liquid ? "PrepLiquid" : "PrepFood"));
            var paint = Resources.Load<Texture2D>(Folder + "Paint/" + look);
            if (shader == null || !shader.isSupported || paint == null) return null;
            var material = new Material(shader) { name = "Котлеты • " + look, hideFlags = HideFlags.HideAndDontSave };
            material.SetTexture("_Paint",paint);
            if (liquid) material.SetFloat("_Oil",look == PrepLook.Oil ? 1f : 0f);
            else
            {
                material.SetFloat("_Gloss",Powder(look) ? .05f : look == PrepLook.Bread ? .20f : .45f);
                if (look == PrepLook.Mix)
                {
                    material.SetTexture("_Beef",Resources.Load<Texture2D>(Folder+"Paint/Beef"));
                    material.SetTexture("_Pork",Resources.Load<Texture2D>(Folder+"Paint/Pork"));
                }
            }
            Materials[look] = material;
            return material;
        }

        // Clone an existing project's profile so custom sounds, portion sizes and transfers survive.
        internal static FoodSubstance Style(ProductDef product, FoodState state, FoodSubstance original)
        {
            PrepLook look = Fresh(product,state);
            if (look == PrepLook.None || Liquid(look)) return original;
            if (Profiles.TryGetValue(look,out FoodSubstance existing)) return existing;
            var profile = original != null ? Object.Instantiate(original) : ScriptableObject.CreateInstance<FoodSubstance>();
            profile.hideFlags = HideFlags.HideAndDontSave;
            profile.name = "CutletPrep_" + look;
            profile.Title = product.Title;
            bool powder = Powder(look);
            profile.Look = SubstanceLook.Powder;
            profile.InCookware = true;
            profile.Flow = powder ? SubstanceFlow.Spills : SubstanceFlow.HoldsLump;
            profile.Material = Paint(look);
            profile.Salt = look == PrepLook.Salt;
            profile.FloorSlope = powder ? .57f : look == PrepLook.Soaked ? .38f : .65f;
            profile.Jiggle = powder ? .025f : look == PrepLook.Soaked ? .58f : look == PrepLook.Mix ? .24f : .33f;
            profile.DustOnScoop = powder;
            profile.DustAmount = look == PrepLook.Pepper ? .55f : look == PrepLook.Crumbs ? .30f : .13f;
            profile.EdgeDrips = powder;
            profile.DripSize = look == PrepLook.Crumbs ? .052f : .023f;
            profile.DripShake = look == PrepLook.Crumbs ? 17f : 13f;
            profile.BladeHeight = look == PrepLook.Bread ? .85f : 1.06f;
            profile.BladeCover = powder ? .69f : .78f;
            profile.UseProductColor = false;
            profile.Color = Swatch(look);
            Profiles[look] = profile;
            return profile;
        }

        private static Color Swatch(PrepLook look)
        {
            switch (look)
            {
                case PrepLook.Beef: return new Color(.71f,.18f,.23f);
                case PrepLook.Pork: return new Color(.93f,.52f,.52f);
                case PrepLook.Salt: return new Color(.92f,.93f,1);
                case PrepLook.Pepper: return new Color(.26f,.21f,.19f);
                case PrepLook.Crumbs: return new Color(.89f,.62f,.30f);
                case PrepLook.Mix: return new Color(.77f,.37f,.32f);
                default: return new Color(.93f,.81f,.60f);
            }
        }

        internal static bool Owns(FoodSubstance sub)
        {
            if (sub == null) return false;
            return Profiles.TryGetValue(Identify(sub.Title),out FoodSubstance value) && value == sub;
        }

        internal static Material Fit(FoodSubstance sub, Mesh target, FoodSubstanceMesh.Dims d, BarrelTroughInterior shell = null)
        {
            if (!Owns(sub)) return null;
            PrepLook look = Identify(sub.Title);
            var source = Shape(look);
            var paint = Paint(look);
            if (source == null || paint == null) return null;
            Vector3[] p = source.vertices;
            float edge = Mathf.Clamp01(d.Edge);
            float exponent = Mathf.Clamp(d.RectN,2f,8f);
            for (int i=0;i<p.Length;i++)
            {
                Vector3 v = p[i];
                float radius = Mathf.Sqrt(v.x*v.x+v.z*v.z);
                float stretch = 1f;
                if (exponent>2.01f && radius>.0001f)
                {
                    float sum = Mathf.Pow(Mathf.Abs(v.x/radius),exponent)+Mathf.Pow(Mathf.Abs(v.z/radius),exponent);
                    stretch = Mathf.Pow(sum,-1f/exponent);
                }
                float lift = Mathf.SmoothStep(0,edge,Mathf.Min(1,v.y*110f));
                float height = d.H*(lift+(1-edge)*v.y);
                float width = shell != null ? shell.WidthAt(height) : d.Rz;
                p[i] = new Vector3(v.x*stretch*d.Rx,height,v.z*stretch*width);
                if (shell != null) p[i] = shell.Clip(p[i]);
            }
            target.Clear();
            target.vertices = p;
            target.uv = source.uv;
            target.triangles = source.triangles;
            target.RecalculateNormals();
            target.RecalculateBounds();
            return paint;
        }
    }
}
