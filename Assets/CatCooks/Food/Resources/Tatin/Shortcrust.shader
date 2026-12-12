Shader "CatCooks/Food/Shortcrust"
{
    Properties
    {
        _DoughMotion ("Dough Motion", Vector) = (0,0,0,1)
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _DoughMotion;
            CBUFFER_END

            struct Attributes { float4 position : POSITION; float3 normal : NORMAL; float2 uv : TEXCOORD0; half4 data : COLOR; };
            struct Varyings
            {
                float4 clip : SV_POSITION;
                float2 uv : TEXCOORD0;
                half3 normal : TEXCOORD1;
                half4 data : TEXCOORD2;
                half fog : TEXCOORD3;
                float3 rest : TEXCOORD4;
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                float3 p = v.position.xyz;
                float3x3 objectToWorld = (float3x3)GetObjectToWorldMatrix();
                float3 axisScale = float3(length(mul(objectToWorld, float3(1,0,0))),
                    length(mul(objectToWorld, float3(0,1,0))), length(mul(objectToWorld, float3(0,0,1))));
                o.rest = p * axisScale;
                float weight = saturate(p.y / max(.05, _DoughMotion.w));
                p.xz *= 1 + .42 * _DoughMotion.y;
                p.y *= 1 - _DoughMotion.y;
                p.xz += _DoughMotion.xz * weight;
                o.clip = TransformObjectToHClip(p);
                o.uv = v.uv;
                o.normal = TransformObjectToWorldNormal(v.normal);
                o.data = v.data;
                o.fog = ComputeFogFactor(o.clip.z);
                return o;
            }

            float Hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
            float Grain(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3 - 2 * f);
                return lerp(lerp(Hash(i), Hash(i + float2(1,0)), f.x),
                            lerp(Hash(i + float2(0,1)), Hash(i + 1), f.x), f.y);
            }

            float HashVolume(float3 p)
            {
                p = frac(p * float3(.1031,.1030,.0973));
                p += dot(p, p.yzx + 33.33);
                return frac((p.x + p.y) * p.z);
            }

            float GrainVolume(float3 p)
            {
                float3 i = floor(p), f = frac(p);
                f = f * f * (3 - 2 * f);
                float a = lerp(HashVolume(i), HashVolume(i + float3(1,0,0)), f.x);
                float b = lerp(HashVolume(i + float3(0,1,0)), HashVolume(i + float3(1,1,0)), f.x);
                float c = lerp(HashVolume(i + float3(0,0,1)), HashVolume(i + float3(1,0,1)), f.x);
                float d = lerp(HashVolume(i + float3(0,1,1)), HashVolume(i + 1), f.x);
                return lerp(lerp(a, b, f.y), lerp(c, d, f.y), f.z);
            }

            // Antialiased, irregular specks in three dimensions. The pattern keeps its shape around the edge.
            float Fleck(float3 volume, float size, float seed, out float tone)
            {
                float3 cell = floor(volume);
                float3 id = cell + seed;
                float3 center = .5 + .24 * (float3(HashVolume(id + 7.1), HashVolume(id + 13.7),
                    HashVolume(id + 31.3)) - .5);
                float3 q = frac(volume) - center;
                tone = HashVolume(id + 19.8);
                float lobe = length(q * float3(1,.85,1.26));
                float shoulder = length((q + float3(-.085,.06,.025)) * float3(1.16,1,1.32));
                float silhouette = min(lobe, shoulder + .048);
                float width = size * lerp(.65, 1.15, tone);
                float aa = clamp(fwidth(volume.x) + fwidth(volume.y) + fwidth(volume.z), .007, .28);
                return (1 - smoothstep(width - aa * .45, width + aa * .65, silhouette)) *
                    (1 - smoothstep(.16, .28, aa));
            }

            half4 Frag(Varyings i) : SV_Target
            {
                half bake = i.data.x;
                half filling = i.data.y, rim = i.data.z;
                float2 uv = i.uv;
                float3 p = i.rest;

                float mottling = GrainVolume(p * 4.8 + float3(.8,2,6));
                float patch = GrainVolume(p * 8.4 + (mottling - .5) * 1.35);
                float soft = clamp(fwidth(patch), .025, .24);
                half caramel = smoothstep(.57 - soft, .68 + soft, patch);
                half flour = 1 - smoothstep(.32 - soft, .46 + soft, patch);
                float tone, grainTone;
                half crumbs = Fleck(p * 13 + float3(3,8.5,1.9), .31, 4.27, tone);
                half fineCrumbs = Fleck(p * 43 + float3(4.5,6.2,9), .23, 8.51, grainTone);

                half toast = smoothstep(.03, .76, bake);
                half scorch = smoothstep(.68, 1, bake) * lerp(.70, 1.0, mottling);
                half3 dough = lerp(half3(.98,.664,.337), half3(.91,.467,.155), toast);
                half3 goldPatch = lerp(half3(.79,.358,.102), half3(.63,.232,.054), toast);
                half3 flourPatch = lerp(half3(1,.835,.557), half3(.99,.638,.253), toast);
                dough = lerp(dough, flourPatch, flour * .72);
                dough = lerp(dough, goldPatch, caramel * (.70 + toast * .18));
                dough *= 1 - rim * (.095 + .18 * toast);
                dough = lerp(dough, goldPatch, crumbs * (1 - step(.57, tone)) * (.44 + .24 * toast));
                dough = lerp(dough, flourPatch, crumbs * step(.57, tone) * .68);
                dough = lerp(dough, lerp(goldPatch, flourPatch, step(.52, grainTone)), fineCrumbs * .37);
                dough = lerp(dough, half3(.26,.084,.026), scorch * (.69 + .31 * rim));
                half dirt = (1 - smoothstep(.78,.89,i.data.a)) * smoothstep(.40,.78,mottling) * .57;
                dough = lerp(dough, dough * half3(.61,.45,.28), dirt);
                half raw = 1 - smoothstep(.03,.41,bake);
                half fruit = Grain(float2(uv.x * 17 + uv.y * 8, uv.y * 42));
                half3 apple = lerp(half3(.44,.16,.033), half3(.97,.64,.23), smoothstep(.18,.87,fruit));
                apple = lerp(apple, half3(.21,.068,.018), scorch * .54);
                Light main = GetMainLight();
                half diffuse = saturate(dot(normalize(i.normal), main.direction));
                half toon = .56 * smoothstep(.20,.42,diffuse) + .44 * smoothstep(.65,.85,diffuse);
                half3 pastryLight = half3(.72,.65,.56) + toon * .30 * main.color;
                half3 crust = dough * pastryLight + raw * main.color * smoothstep(.83,.98,diffuse) *
                    (1 - caramel * .65) * half3(.068,.045,.02);
                half3 color = lerp(crust, apple * (.59 + .41 * diffuse * main.color), filling);
                return half4(MixFog(color, i.fog), 1);
            }
            ENDHLSL
        }
    }
}
