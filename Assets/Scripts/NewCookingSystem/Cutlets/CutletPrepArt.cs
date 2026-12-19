using System.Collections.Generic;
using UnityEngine;

namespace CatCooks.Food
{
    internal enum PrepLook { None, Beef, Pork, Salt, Pepper, Crumbs, Soaked, Bread, Mix, Milk, Oil, Pounded, Bad, BadPounded, Onion, BadPuree, Dough, Yeast, Flour }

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
                case CookRecipeBook.Cutlets.Pounded: return PrepLook.Pounded;
                case CookRecipeBook.Cutlets.Bad: return PrepLook.Bad;
                case CookRecipeBook.Cutlets.BadPounded: return PrepLook.BadPounded;
                case "Лук репчатый":
                case "Лук красный": return PrepLook.Onion;
                case CookRecipeBook.Puree.Bad: return PrepLook.BadPuree;
                case "Тесто дрожжевое": return PrepLook.Dough;
                case "Мука пшеничная": return PrepLook.Flour;
                case "Дрожжи": return PrepLook.Yeast;
                case "Молоко": return PrepLook.Milk;
                case "Масло подсолнечное": return PrepLook.Oil;
                default: return PrepLook.None;
            }
        }

        internal static bool Liquid(PrepLook look) => look == PrepLook.Milk || look == PrepLook.Oil;
        private static bool Powder(PrepLook look) =>
            look == PrepLook.Salt || look == PrepLook.Pepper || look == PrepLook.Crumbs || look == PrepLook.Flour || look == PrepLook.Yeast;

        internal static PrepLook Fresh(ProductDef product, FoodState state)
        {
            if (product == null || FoodStateInfo.IsSpoiled(state) || state == FoodState.Frozen ||
                state == FoodState.Dissolved || state == FoodState.Melted ||
                ((int)state >= (int)FoodState.Fried && (int)state <= (int)FoodState.Torched))
                return PrepLook.None;
            var look = Identify(product.Title);
            if (look == PrepLook.Onion && state != FoodState.Grated) return PrepLook.None;
            return look == PrepLook.Soaked && state != FoodState.PileSwollen ? PrepLook.None : look;
        }

        internal static Mesh Shape(PrepLook look)
        {
            if (!Meshes.TryGetValue(look,out Mesh mesh))
                Meshes[look] = mesh = look == PrepLook.Salt || Liquid(look) ? Resources.Load<Mesh>(Folder + look) : HeapPainting.Build(look);
            return mesh;
        }

        internal static Material Paint(PrepLook look)
        {
            if (look == PrepLook.None) return null;
            if (Materials.TryGetValue(look,out Material cached)) return cached;
            bool liquid = Liquid(look);
            var shader = Resources.Load<Shader>(Folder + (liquid ? "PrepLiquid" : "PrepFood"));
            var paint = liquid || look == PrepLook.Salt ? Resources.Load<Texture2D>(Folder + "Paint/" + look) : HeapPainting.Map(look);
            if (shader == null || !shader.isSupported || paint == null) return null;
            var material = new Material(shader) { name = "Котлеты • " + look, hideFlags = HideFlags.HideAndDontSave };
            material.SetTexture("_Paint",paint);
            if (liquid) material.SetFloat("_Oil",look == PrepLook.Oil ? 1f : 0f);
            else
            {
                material.SetFloat("_CutletFood",look == PrepLook.Salt ? 0f : 1f);
                float gloss = Powder(look) ? .015f : look == PrepLook.Soaked || look == PrepLook.Onion ? .62f :
                              look == PrepLook.Dough || look == PrepLook.Bread ? .16f : .38f;
                material.SetFloat("_Gloss",gloss);
                // Highlight threshold, width, soft backlight, strength of painted creases.
                Vector4 response;
                switch(look)
                {
                    case PrepLook.Onion: response=new Vector4(.936f,.031f,.26f,.45f);break;
                    case PrepLook.Soaked: response=new Vector4(.91f,.053f,.075f,.76f);break;
                    case PrepLook.Beef: response=new Vector4(.922f,.044f,.035f,1.15f);break;
                    case PrepLook.Pork: response=new Vector4(.864f,.079f,.088f,.78f);break;
                    case PrepLook.Bread: response=new Vector4(.84f,.095f,.06f,.57f);break;
                    case PrepLook.Flour: response=new Vector4(.965f,.03f,.04f,.19f);break;
                    case PrepLook.Dough: response=new Vector4(.81f,.13f,.045f,.43f);break;
                    case PrepLook.Crumbs: response=new Vector4(.96f,.03f,.0f,1.24f);break;
                    case PrepLook.Pepper: response=new Vector4(.94f,.04f,0f,.64f);break;
                    case PrepLook.BadPuree: response=new Vector4(.89f,.08f,.05f,.72f);break;
                    default: response=new Vector4(.90f,.065f,0f,1f);break;
                }
                material.SetVector("_SurfaceResponse",response);
                if (look == PrepLook.Mix || look == PrepLook.Bad)
                {
                    material.SetTexture("_Beef",HeapPainting.Map(PrepLook.Beef));
                    material.SetTexture("_Pork",HeapPainting.Map(PrepLook.Pork));
                    material.SetTexture("_BreadPaint",HeapPainting.Map(PrepLook.Bread));
                    material.SetTexture("_OnionPaint",HeapPainting.Map(PrepLook.Onion));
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
            // Retain interaction settings on existing profiles outside the original prep set.
            if ((int)look > (int)PrepLook.Oil && original != null)
            {
                if (!original.OwnLook) profile.Look = SubstanceLook.Powder;
                profile.Material = Paint(look);
                profile.InCookware = true;
                Profiles[look] = profile;
                return profile;
            }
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
                case PrepLook.Pounded: return new Color(.86f,.41f,.34f);
                case PrepLook.Bad:
                case PrepLook.BadPounded: return new Color(.69f,.35f,.25f);
                case PrepLook.Onion: return new Color(.98f,.90f,.72f);
                case PrepLook.Flour: return new Color(.97f,.92f,.84f);
                case PrepLook.Yeast: return new Color(.86f,.65f,.4f);
                case PrepLook.BadPuree: return new Color(.90f,.67f,.32f);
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
            // Keep a round hand-shaped serving on a rectangular blade.
            if (edge < .001f && look != PrepLook.Salt)
                exponent = Mathf.Lerp(2f,exponent, Powder(look) ? .44f : .16f);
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
                if (look != PrepLook.Salt)
                {
                    bool baseVertex = i >= HeapPainting.SurfaceCount &&
                        (i >= HeapPainting.BottomStart || ((i-HeapPainting.SurfaceCount)&1) == 1);
                    height = baseVertex ? 0f : d.H*(edge+(1-edge)*v.y);
                }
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
    // A single, deterministic height field drives both the painted map and the silhouette.
    internal static class HeapPainting
    {
        private struct Recipe
        {
            public Color deep, body, light;
            public float frequency, relief, power;
            public Recipe(int a,int b,int c,float frequency,float relief,float power)
            {
                deep = RGB(a); body = RGB(b); light = RGB(c);
                this.frequency=frequency; this.relief=relief; this.power=power;
            }
            private static Color RGB(int n) => new Color32((byte)(n>>16),(byte)(n>>8),(byte)n,255);
        }

        private static Recipe Palette(PrepLook k)
        {
            switch(k)
            {
                case PrepLook.Beef: return new Recipe(0x862F2D,0xC84E42,0xFFAB86,8,.15f,.78f);
                case PrepLook.Pork: return new Recipe(0xB94C48,0xEA8170,0xFFD4AA,7,.14f,.74f);
                case PrepLook.Mix: return new Recipe(0x9E3F32,0xDD6952,0xFFBA89,6,.12f,.72f);
                case PrepLook.Pounded: return new Recipe(0x9D4135,0xE4785F,0xFFBE96,4,.075f,.57f);
                case PrepLook.Bad: return new Recipe(0x85423A,0xB8664C,0xE8AB78,5,.22f,.92f);
                case PrepLook.BadPounded: return new Recipe(0x793A32,0xB9604B,0xE79A70,4,.15f,.63f);
                case PrepLook.Crumbs: return new Recipe(0xBE732D,0xEFB859,0xFFE6A5,12,.14f,.95f);
                case PrepLook.Pepper: return new Recipe(0x251A22,0x50342E,0xAD7850,16,.11f,.88f);
                case PrepLook.Soaked: return new Recipe(0xCA8A54,0xF5CF91,0xFFF3CF,5,.19f,.81f);
                case PrepLook.Bread: return new Recipe(0xC58B5B,0xF2CB8F,0xFFE9BA,4,.105f,.68f);
                case PrepLook.Onion: return new Recipe(0x9FA776,0xE6EBBC,0xFFFFF2,9,.105f,.73f);
                case PrepLook.Flour: return new Recipe(0xD4B898,0xF8EBD6,0xFFFBF1,4,.065f,1.22f);
                case PrepLook.Yeast: return new Recipe(0xA96D44,0xDBA665,0xFFE0A2,14,.095f,1.05f);
                case PrepLook.Dough: return new Recipe(0xC78B48,0xF3C77F,0xFFE6AD,2.4f,.085f,.49f);
                default: return new Recipe(0xAD743A,0xE7AC50,0xFFE098,4,.24f,.83f);
            }
        }

        // Each dab changes the paint and the height of one continuous surface.
        // Coordinates are normalized across the top. There are no separate ribbon meshes.
        private const int Size = 224;
        private sealed class Canvas
        {
            internal readonly float[] height = new float[Size*Size];
            internal readonly Color32[] color = new Color32[Size*Size];
            private readonly System.Random random;
            private readonly Recipe recipe;
            private float Next() => (float)random.NextDouble();
            private float Between(float lo,float hi) => lo+(hi-lo)*Next();
            private static float Bell(float x,float y) => Mathf.Max(0,1-x*x-y*y);

            internal Canvas(PrepLook k,Recipe r)
            {
                recipe = r;
                random = new System.Random(8671+139*(int)k);
                float origin = 20+(int)k*3;
                for(int j=0;j<Size;j++)
                for(int i=0;i<Size;i++)
                {
                    float x=(i+.5f)*2/Size-1, z=(j+.5f)*2/Size-1;
                    float large=Mathf.PerlinNoise(origin+x*2,9+z*2);
                    float fleck=Mathf.PerlinNoise(35+x*r.frequency,origin+z*r.frequency);
                    float t=.7f*large+.3f*fleck;
                    int at=j*Size+i;
                    height[at]=.39f+.32f*(t-.5f);
                    color[at]=Color.Lerp(r.deep,r.body,.72f+.27f*Mathf.SmoothStep(0,1,Mathf.InverseLerp(.22f,.64f,t)));
                }
                switch(k)
                {
                    case PrepLook.Beef:
                        // Several loose, curved bundles, separated by quieter planes of meat.
                        for(int g=0;g<12;g++)
                        {
                            float arc=g*2.4f, d=.08f+.068f*g;
                            float a=arc+Between(.8f,2.1f), bx=d*Mathf.Cos(arc),bz=d*Mathf.Sin(arc);
                            float bend=Between(-.105f,.105f);
                            for(int m=-1;m<=1;m++)
                                Dab(bx-Mathf.Sin(a)*m*.096f,bz+Mathf.Cos(a)*m*.096f,a,
                                    Between(.16f,.29f),Between(.043f,.062f),bend,Between(.29f,.46f),Between(.19f,.43f),1);
                        }
                        Scatter(32,.018f,.048f,.50f,.08f,.82f,0);
                        break;
                    case PrepLook.Pork:
                        Scatter(29,.115f,.245f,.61f,.31f,.29f,0);
                        for(int n=0;n<14;n++)
                        {
                            float a=n*2.4f, d=.17f+.052f*n;
                            float x=d*Mathf.Cos(a),z=d*Mathf.Sin(a);
                            Dab(x,z,a+.8f,.137f,.038f,.04f,.13f,.83f,1);
                            Dab(x+.074f,z-.065f,a,.051f,.033f,0,.16f,.98f,0);
                        }
                        break;
                    case PrepLook.Mix:
                        for(int n=0;n<11;n++)
                        {
                            float a=n*2.4f, d=.13f+.066f*n;
                            Dab(d*Mathf.Cos(a),d*Mathf.Sin(a),a+1.57f,.32f,.126f,.098f,.37f,.33f,1);
                        }
                        Scatter(52,.016f,.051f,.69f,.10f,.98f,2);
                        break;
                    case PrepLook.Pounded:
                        Dab(-.14f,.02f,-.5f,.64f,.30f,.11f,.19f,.12f,0);
                        Dab(.24f,.13f,-.45f,.48f,.22f,-.09f,-.24f,-.43f,0);
                        Dab(.29f,.30f,-.45f,.39f,.066f,-.09f,.23f,.58f,1);
                        Scatter(17,.022f,.055f,.53f,.055f,.55f,0);
                        break;
                    case PrepLook.Bad:
                        Scatter(24,.09f,.27f,.76f,.48f,.16f,2);
                        Scatter(18,.045f,.105f,.78f,-.26f,-.83f,0);
                        Scatter(18,.028f,.073f,.57f,.10f,.88f,2);
                        break;
                    case PrepLook.BadPounded:
                        Scatter(9,.17f,.34f,.62f,.34f,.19f,0);
                        Scatter(13,.07f,.17f,.23f,-.38f,-.77f,1);
                        Scatter(11,.026f,.064f,.72f,.08f,.65f,0);
                        break;
                    case PrepLook.Crumbs:
                        Scatter(96,.026f,.072f,.72f,.18f,-.43f,2);
                        for(int n=0;n<26;n++)
                        {
                            float a=n*2.4f, d=.24f+.71f*Mathf.Sqrt(Next());
                            for(int m=0;m<5;m++)
                                Dab(d*Mathf.Cos(a)+Between(-.11f,.11f),d*Mathf.Sin(a)+Between(-.11f,.11f),
                                    a+Between(-1.4f,1.4f),Between(.046f,.116f),Between(.019f,.046f),0,
                                    Between(.22f,.52f),Between(.38f,.97f),2);
                        }
                        break;
                    case PrepLook.Pepper:
                        Scatter(206,.019f,.057f,.85f,.37f,-.68f,2);
                        Scatter(61,.012f,.026f,.6f,.13f,.64f,2);
                        break;
                    case PrepLook.Yeast:
                        Scatter(222,.019f,.046f,.56f,.33f,.58f,0);
                        break;
                    case PrepLook.Flour:
                        Dab(-.12f,.1f,.42f,.28f,.22f,0,-.39f,-.23f,0);
                        Scatter(23,.046f,.119f,.79f,.14f,.59f,0);
                        Scatter(39,.009f,.021f,.79f,-.04f,-.32f,0);
                        break;
                    case PrepLook.Soaked:
                        for(int n=0;n<18;n++)
                        {
                            float a=n*2.4f,d=.06f+.048f*n,x=d*Mathf.Cos(a),z=d*Mathf.Sin(a);
                            Dab(x,z,a,.225f,.161f,.029f,.37f,.87f,2);
                            for(int m=0;m<4;m++)
                                Dab(x+Between(-.12f,.12f),z+Between(-.094f,.094f),a,
                                    Between(.018f,.049f),.017f,0,-.07f,-.38f,0);
                        }
                        break;
                    case PrepLook.Bread:
                        Dab(-.15f,-.25f,.2f,.64f,.21f,.19f,.35f,.48f,1);
                        Dab(.04f,.09f,-.08f,.61f,.19f,.17f,.28f,.61f,1);
                        Scatter(21,.023f,.069f,.85f,.09f,.75f,0);
                        break;
                    case PrepLook.Dough:
                        Dab(-.17f,.05f,-.64f,.66f,.32f,.18f,.31f,.47f,0);
                        Dab(.08f,.04f,-.64f,.59f,.055f,.16f,-.20f,-.50f,1);
                        Dab(.18f,.17f,-.64f,.55f,.13f,.14f,.28f,.52f,1);
                        Scatter(8,.012f,.032f,.87f,-.09f,-.25f,0);
                        break;
                    case PrepLook.Onion:
                        Scatter(67,.041f,.098f,.81f,.25f,.55f,2);
                        // Paired translucent onion lamellae stay embedded in the mound.
                        for(int n=0;n<16;n++)
                        {
                            float a=n*2.4f, d=.09f+.049f*n, tilt=a+Between(.75f,2.1f);
                            float x=d*Mathf.Cos(a),z=d*Mathf.Sin(a),len=Between(.105f,.19f);
                            Dab(x,z,tilt,len,.054f,len*.38f,.26f,-.36f,1);
                            Dab(x,z,tilt,len*.95f,.039f,len*.38f,.41f,.94f,1);
                            Dab(x-.077f*Mathf.Sin(tilt),z+.077f*Mathf.Cos(tilt),tilt,len*.77f,.022f,len*.31f,.32f,.76f,1);
                        }
                        break;
                    case PrepLook.BadPuree:
                        Scatter(14,.14f,.26f,.89f,.45f,.49f,0);
                        Scatter(17,.063f,.15f,.63f,-.24f,-.66f,2);
                        break;
                }
            }

            private void Scatter(int count,float min,float max,float aspect,float rise,float tint,int shape)
            {
                for(int i=0;i<count;i++)
                {
                    float a=Next()*6.283185f, dist=Mathf.Sqrt(Next())*1.04f;
                    float length=Between(min,max);
                    Dab(dist*Mathf.Cos(a),dist*Mathf.Sin(a),Next()*6.283185f,length,
                        length*aspect*Between(.67f,1.15f),shape==1 ? length*Between(-.45f,.45f) : 0,
                        rise*Between(.68f,1.14f),tint*Between(.65f,1.12f),shape);
                }
            }

            private void Dab(float x,float z,float a,float length,float width,float bend,float rise,float tint,int shape)
            {
                float c=Mathf.Cos(a),s=Mathf.Sin(a), reach=length+width+Mathf.Abs(bend);
                int ix=Mathf.Max(0,(int)((x+1-reach)*Size*.5f)), iz=Mathf.Max(0,(int)((z+1-reach)*Size*.5f));
                int endX=Mathf.Min(Size,Mathf.CeilToInt((x+1+reach)*Size*.5f));
                int endZ=Mathf.Min(Size,Mathf.CeilToInt((z+1+reach)*Size*.5f));
                Color tintColor=Color.Lerp(recipe.body,tint<0?recipe.deep:recipe.light,Mathf.Abs(tint));
                for(int j=iz;j<endZ;j++)
                for(int i=ix;i<endX;i++)
                {
                    float dx=(i+.5f)*2/Size-1-x,dz=(j+.5f)*2/Size-1-z;
                    float u=(dx*c+dz*s)/length;
                    if(Mathf.Abs(u)>=1) continue;
                    float v=(dz*c-dx*s-bend*(1-u*u))/width;
                    float mask=shape==2 ? 1-Mathf.Max(Mathf.Abs(u+.16f*v),Mathf.Abs(v-.21f*u)+.37f*Mathf.Abs(u)) :
                               shape==1 ? 1-u*u*u*u-v*v : Bell(u,v);
                    if(mask<=0) continue;
                    int at=j*Size+i;
                    float h=Mathf.SmoothStep(0,1,Mathf.Min(1,mask*(shape==2?2.5f:1.26f)));
                    float alpha=Mathf.Clamp01(14f*mask);
                    Color p=Color.Lerp(recipe.deep,tintColor,.43f+.57f*Mathf.SmoothStep(0,1,Mathf.Clamp01(mask*5)));
                    if(v<-.28f && rise>0 && mask>.22f) p=Color.Lerp(p,recipe.light,.34f);
                    color[at]=Color.Lerp(color[at],p,alpha*.88f);
                    height[at]=Mathf.Lerp(height[at],.39f+rise*h,alpha*.92f);
                }
            }
        }

        private static readonly Dictionary<PrepLook,Texture2D> maps = new Dictionary<PrepLook,Texture2D>();
        private static readonly Dictionary<PrepLook,byte[]> relief = new Dictionary<PrepLook,byte[]>();

        internal static Texture2D Map(PrepLook k)
        {
            if(maps.TryGetValue(k,out var cached) && cached!=null) return cached;
            var canvas=new Canvas(k,Palette(k));
            var field=new byte[Size*Size];
            for(int i=0;i<field.Length;i++)
                canvas.color[i].a=field[i]=(byte)Mathf.RoundToInt(Mathf.Clamp01(canvas.height[i])*255);
            relief[k]=field;
            var map=new Texture2D(Size,Size,TextureFormat.RGBA32,true,false) {
                name="Painted heap "+k, hideFlags=HideFlags.HideAndDontSave,
                wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear,anisoLevel=4 };
            map.SetPixels32(canvas.color);
            map.Apply(true,true);
            maps[k]=map;
            return map;
        }
        private const int Rings=42, Sides=112;
        internal const int SurfaceCount=1+Rings*Sides;
        internal const int BottomStart=SurfaceCount+2*(Sides+1);

        internal static Mesh Build(PrepLook k)
        {
            Map(k);
            var field=relief[k];
            Recipe r=Palette(k);
            var verts=new List<Vector3>(5200);
            var tex=new List<Vector2>(5200);
            var tris=new List<int>(30000);
            void Tri(int a,int b,int c) { tris.Add(a);tris.Add(b);tris.Add(c); }
            float H(float x,float z,float t)
            {
                float fx=Mathf.Clamp((.5f+.5f*x)*Size-.5f,0,Size-1.001f);
                float fy=Mathf.Clamp((.5f+.5f*z)*Size-.5f,0,Size-1.001f);
                int ix=(int)fx,iy=(int)fy,id=iy*Size+ix;
                float h=Mathf.Lerp(Mathf.Lerp(field[id],field[id+1],fx-ix),
                                   Mathf.Lerp(field[id+Size],field[id+Size+1],fx-ix),fy-iy)/255f;
                float fall=Mathf.Max(0,1-t*t);
                float dome=Mathf.Pow(fall,r.power);
                float B(float u,float v,float width) => Mathf.Exp(-((x-u)*(x-u)+(z-v)*(z-v))*width);
                switch(k)
                {
                    case PrepLook.Beef: dome*=.68f+.34f*B(-.32f,.11f,7)+.33f*B(.33f,-.21f,9);break;
                    case PrepLook.Pork: dome*=.78f+.27f*B(.16f,.19f,5); break;
                    case PrepLook.Mix: dome*=.93f+.13f*x-.24f*B(.13f,-.09f,22);break;
                    case PrepLook.Pounded: dome*=.77f-.13f*B(.08f,.1f,6);break;
                    case PrepLook.Bad: dome*=.7f+.46f*B(.42f,-.2f,10)+.47f*B(-.3f,.33f,8);break;
                    case PrepLook.BadPounded: dome*=.59f+.24f*B(-.33f,-.15f,7)-.16f*z;break;
                    case PrepLook.Crumbs: dome=(1-t)*.65f+.35f*dome;break;
                    case PrepLook.Pepper: dome=(1-t)*.94f;break;
                    case PrepLook.Yeast: dome*=.79f+.24f*z;break;
                    case PrepLook.Flour: dome=1.09f*(1-t*t)*(.95f-.34f*B(-.12f,.1f,18));break;
                    case PrepLook.Soaked: dome*=.49f+.45f*B(.32f,-.32f,13)+.38f*B(-.42f,-.15f,14)+.46f*B(.04f,.4f,12);break;
                    case PrepLook.Bread: dome*=.8f-.18f*x;break;
                    case PrepLook.Onion: dome*=.43f+.32f*B(-.34f,.03f,9)+.22f*B(.36f,.19f,13);break;
                    case PrepLook.Dough: dome*=1.08f+.065f*z;break;
                    case PrepLook.BadPuree: dome*=.53f+.45f*B(.16f,.43f,13)+.39f*B(-.38f,-.14f,16)+.28f*B(.39f,-.3f,19);break;
                }
                return Mathf.Max(.001f,dome+(h-.39f)*r.relief*2.15f*Mathf.Clamp01(5*fall));
            }
            verts.Add(new Vector3(0,H(0,0,0),0));
            tex.Add(new Vector2(.5f,.5f));
            float rough=k==PrepLook.Flour || k==PrepLook.Dough ? .014f :
                        k==PrepLook.Bad || k==PrepLook.Onion || k==PrepLook.Soaked ? .105f : .052f;
            float phase=(int)k*2.34f;
            for(int j=1;j<=Rings;j++)
            for(int i=0;i<Sides;i++)
            {
                float a=2*Mathf.PI*i/Sides;
                float t=j/(float)Rings;
                float lip=1-rough+rough*(.64f*Mathf.Sin(3*a+phase)+.36f*Mathf.Cos(7*a-phase));
                if(k==PrepLook.Crumbs || k==PrepLook.Pepper)
                    lip*=.958f+.025f*Mathf.Cos(19*a)+.017f*Mathf.Sin(31*a);
                if(k==PrepLook.Beef || k==PrepLook.Soaked)
                    lip*=.932f+.043f*Mathf.Cos(6*a+phase)+.025f*Mathf.Sin(13*a);
                float x=t*lip*Mathf.Cos(a),z=t*lip*Mathf.Sin(a);
                if(k==PrepLook.Pounded || k==PrepLook.Bread) z*=.82f;
                if(k==PrepLook.Dough) x*=.89f;
                verts.Add(new Vector3(x,j==Rings ? .014f:Mathf.Max(.014f,H(x,z,t)),z));
                tex.Add(new Vector2(.5f+.5f*x,.5f+.5f*z));
            }
            for(int i=0;i<Sides;i++)
            {
                int a=1+i,b=1+(i+1)%Sides;
                Tri(0,b,a);
                for(int j=1;j<Rings;j++)
                {
                    Tri(a,b,b+Sides);Tri(a,b+Sides,a+Sides);
                    a+=Sides;b+=Sides;
                }
            }

            // Independent UV islands for the wall of filled vessels. A flat mound has no visible skirt.
            int rim=SurfaceCount-Sides;
            for(int i=0;i<=Sides;i++)
            {
                Vector3 p=verts[rim+i%Sides];
                float u=1-Mathf.Abs(2f*i/Sides-1);
                verts.Add(p);tex.Add(new Vector2(u,.73f));
                p.y=0;verts.Add(p);tex.Add(new Vector2(u,.37f));
                if(i==0) continue;
                int a=SurfaceCount+2*(i-1);
                Tri(a,a+2,a+1);Tri(a+1,a+2,a+3);
            }
            // The underside is visible when tossing. Give it a planar island and a hard normal.
            int bottom=verts.Count;
            for(int i=0;i<Sides;i++)
            {
                var p=verts[rim+i]; p.y=0;
                verts.Add(p); tex.Add(tex[rim+i]);
            }
            int center=verts.Count;
            verts.Add(Vector3.zero); tex.Add(new Vector2(.5f,.5f));
            for(int i=0;i<Sides;i++) Tri(center,bottom+i,bottom+(i+1)%Sides);
            var m=new Mesh {name="Кучка "+k,hideFlags=HideFlags.HideAndDontSave};
            m.SetVertices(verts);m.SetUVs(0,tex);m.SetTriangles(tris,0);
            m.RecalculateNormals();m.RecalculateBounds();
            return m;
        }
    }
}
