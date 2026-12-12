using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace CatCooks.Food
{
    internal enum MorsLook
    {
        None, Berries, Sugar, Crushed, Pomace, Water, Juice, Decoction, Drink, Sour, Sweet, Boiled,
        KvassWort, KvassBadWort, Kvass, KvassBad, LiquidSlop
    }

    internal static class MorsArt
    {
        private const string Folder = "MorsArt/";
        private static readonly Dictionary<MorsLook, Mesh> meshes = new Dictionary<MorsLook, Mesh>();
        private static readonly Dictionary<MorsLook, Material> materials = new Dictionary<MorsLook, Material>();
        private static readonly Dictionary<Mesh, Mesh> fittedBerries = new Dictionary<Mesh, Mesh>();
        private static readonly Dictionary<MorsLook, FoodSubstance> profiles = new Dictionary<MorsLook, FoodSubstance>();

        internal static MorsLook Identify(string title)
        {
            switch (title)
            {
                case CookRecipeBook.Mors.Berry: return MorsLook.Berries;
                case CookRecipeBook.Mors.Sugar: return MorsLook.Sugar;
                case CookRecipeBook.Mors.Crushed: return MorsLook.Crushed;
                case CookRecipeBook.Mors.Pulp: return MorsLook.Pomace;
                case CookRecipeBook.Mors.Water: return MorsLook.Water;
                case CookRecipeBook.Mors.Juice: return MorsLook.Juice;
                case CookRecipeBook.Mors.Decoction: return MorsLook.Decoction;
                case CookRecipeBook.Mors.Title: return MorsLook.Drink;
                case CookRecipeBook.Mors.Sour: return MorsLook.Sour;
                case CookRecipeBook.Mors.Sweet: return MorsLook.Sweet;
                case CookRecipeBook.Mors.Boiled: return MorsLook.Boiled;
                case CookRecipeBook.Kvass.Wort:
                case CookRecipeBook.Kvass.Fermented: return MorsLook.KvassWort;
                case CookRecipeBook.Kvass.BadWort:
                case CookRecipeBook.Kvass.BadFermented: return MorsLook.KvassBadWort;
                case CookRecipeBook.Kvass.Title: return MorsLook.Kvass;
                case CookRecipeBook.Kvass.BadDrink: return MorsLook.KvassBad;
                case CookRecipeBook.LiquidSlop: return MorsLook.LiquidSlop;
                default: return MorsLook.None;
            }
        }

        internal static bool IsDrink(MorsLook kind) => (int)kind >= (int)MorsLook.Water;
        internal static bool IsKvass(MorsLook kind) => (int)kind >= (int)MorsLook.KvassWort && kind != MorsLook.LiquidSlop;
        internal static bool IsFinishedKvass(MorsLook kind) => kind == MorsLook.Kvass || kind == MorsLook.KvassBad;
        internal static bool IsHeap(MorsLook kind) => kind == MorsLook.Pomace || kind == MorsLook.Crushed || kind == MorsLook.Sugar;

        internal static FoodSubstance PulpProfile(ProductDef def, FoodState state)
        {
            var kind = Identify(def.Title);
            if ((kind != MorsLook.Crushed && kind != MorsLook.Pomace) || FoodStateInfo.IsSpoiled(state)) return null;
            if (profiles.TryGetValue(kind, out FoodSubstance p) && p != null) return p;
            p = ScriptableObject.CreateInstance<FoodSubstance>();
            p.hideFlags = HideFlags.HideAndDontSave;
            p.Title = def.Title;
            p.Look = SubstanceLook.Powder;
            p.Flow = SubstanceFlow.HoldsLump;
            p.BladeCover = 0.8f;
            p.Jiggle = kind == MorsLook.Pomace ? 0.15f : 0.32f;
            p.DustOnScoop = false;
            profiles[kind] = p;
            return p;
        }

        private static Material streamMaterial;
        internal static Material StreamMaterial
        {
            get
            {
                if (streamMaterial != null) return streamMaterial;
                var source = Paint(MorsLook.Juice);
                if (source == null) return null;
                streamMaterial = new Material(source) { name = "Струя сока", hideFlags = HideFlags.HideAndDontSave };
                streamMaterial.SetFloat("_Stream",1f);
                return streamMaterial;
            }
        }

        internal static Mesh Shape(MorsLook kind)
        {
            if (!meshes.TryGetValue(kind, out Mesh mesh) || mesh == null)
                meshes[kind] = mesh = Resources.Load<Mesh>(Folder + (kind == MorsLook.Berries ? "Handful" : kind.ToString()));
            return mesh;
        }

        internal static Color Tint(MorsLook kind)
        {
            switch (kind)
            {
                case MorsLook.Water: return new Color(.19f,.60f,.70f);
                case MorsLook.Juice: return new Color(.79f,.16f,.29f);
                case MorsLook.Decoction: return new Color(.39f,.075f,.16f);
                case MorsLook.Sour: return new Color(.94f,.27f,.32f);
                case MorsLook.Sweet: return new Color(.71f,.085f,.36f);
                case MorsLook.Boiled: return new Color(.47f,.17f,.15f);
                case MorsLook.KvassWort: return new Color(.34f,.153f,.059f);
                case MorsLook.KvassBadWort: return new Color(.25f,.133f,.067f);
                case MorsLook.Kvass: return new Color(.145f,.061f,.029f);
                case MorsLook.KvassBad: return new Color(.135f,.069f,.044f);
                case MorsLook.LiquidSlop: return new Color(.27f,.205f,.098f);
                default: return new Color(.78f,.028f,.19f);
            }
        }

        internal static Material Paint(MorsLook kind)
        {
            if (kind == MorsLook.None) return null;
            if (materials.TryGetValue(kind, out Material mat) && mat != null) return mat;
            bool water = kind == MorsLook.Water;
            if (water || IsKvass(kind) || kind == MorsLook.LiquidSlop)
            {
                string path = water ? "DrinkArt/Water" : "DrinkArt/Kvass";
                Shader surface = Resources.Load<Shader>(path + "Surface");
                if (surface != null && surface.isSupported)
                {
                    mat = new Material(surface) { name = kind.ToString(), hideFlags = HideFlags.HideAndDontSave };
                    mat.SetTexture("_Paint", Resources.Load<Texture2D>(path + "Flow"));
                    mat.SetColor("_DrinkColor", Tint(kind));
                    materials[kind] = mat;
                    return mat;
                }
            }
            bool liquid = IsDrink(kind);
            Shader shader = Resources.Load<Shader>(Folder + (liquid ? "Drink" : "Fruit"));
            if (shader == null || !shader.isSupported) return null;
            mat = new Material(shader) { name = "Морс • " + kind, hideFlags = HideFlags.HideAndDontSave };
            mat.SetTexture("_Paint",Resources.Load<Texture2D>(Folder + (liquid ? "DrinkFlow" : "BerryPaint")));
            if (liquid)
            {
                mat.SetColor("_DrinkColor", Tint(kind));
                mat.SetFloat("_Water",water ? 1 : 0);
                mat.SetFloat("_Pulse",kind == MorsLook.Drink ? 0.84f : kind == MorsLook.Decoction ? 0.35f : 0.61f);
                mat.SetInt("_Src", (int)(water ? BlendMode.SrcAlpha : BlendMode.One));
                mat.SetInt("_Dst", (int)(water ? BlendMode.OneMinusSrcAlpha : BlendMode.Zero));
                mat.SetInt("_DepthWrite", water ? 0 : 1);
                mat.renderQueue = water ? (int)RenderQueue.Transparent : (int)RenderQueue.Geometry;
            }
            else
            {
                mat.SetFloat("_Gloss", kind == MorsLook.Pomace ? .18f : kind == MorsLook.Crushed ? .67f : .84f);
                mat.SetFloat("_Sugar",kind == MorsLook.Sugar ? 1f : 0f);
            }
            materials[kind] = mat;
            return mat;
        }

        internal static bool FillHeap(FoodSubstance sub, Mesh target, FoodSubstanceMesh.Dims d, BarrelTroughInterior shell = null)
        {
            if (sub == null) return false;
            MorsLook kind = Identify(sub.Title);
            if (!IsHeap(kind)) return false;
            Mesh source = Shape(kind);
            if (source == null || Paint(kind) == null) return false;
            Vector3[] p = source.vertices;
            float edge = Mathf.Clamp01(d.Edge);
            for (int i = 0; i < p.Length; i++)
            {
                Vector3 v = p[i];
                float h = v.y > .003f ? Mathf.Lerp(edge,1f,v.y) : 0f;
                float height = h*d.H;
                float width = shell != null ? shell.WidthAt(height) : d.Rz;
                p[i] = new Vector3(v.x*d.Rx,height,v.z*width);
            }
            target.Clear();
            target.vertices = p;
            target.uv = source.uv;
            target.triangles = source.triangles;
            target.RecalculateNormals();
            target.RecalculateBounds();
            return true;
        }

        internal static void DressHandful(GameObject owner)
        {
            var filter = owner.GetComponent<MeshFilter>();
            var renderer = owner.GetComponent<MeshRenderer>();
            Mesh model = Shape(MorsLook.Berries);
            Material mat = Paint(MorsLook.Berries);
            if (filter == null || renderer == null || filter.sharedMesh == null || model == null || mat == null) return;
            Mesh original = filter.sharedMesh;
            if (!fittedBerries.TryGetValue(original,out Mesh fit) || fit == null)
            {
                Bounds b = original.bounds;
                fit = Object.Instantiate(model);
                fit.hideFlags = HideFlags.HideAndDontSave;
                Vector3[] vertices = fit.vertices;
                for (int i=0;i<vertices.Length;i++)
                {
                    Vector3 v=vertices[i];
                    vertices[i]=b.center+Vector3.Scale(new Vector3(v.x*.5f,v.y-.5f,v.z*.5f),b.size);
                }
                fit.vertices=vertices;
                fit.RecalculateNormals();
                fit.RecalculateBounds();
                fittedBerries[original]=fit;
            }
            filter.sharedMesh=fit;
            renderer.sharedMaterials=new[] {mat};
        }
    }
}
