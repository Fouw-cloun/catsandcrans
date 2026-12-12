Shader "CatCooks/Food/PlovRice"
{
    Properties
    {
        [HideInInspector] _CookedRice ("Cooked", Range(0,1)) = 0
        [HideInInspector] _RicePlanar ("Planar projection", Range(0,1)) = 0
    }

    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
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
                float _CookedRice;
                float _RicePlanar;
            CBUFFER_END

            struct Attributes
            {
                float4 position : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 clip : SV_POSITION;
                float3 normal : TEXCOORD0;
                float2 uv : TEXCOORD1;
                half fog : TEXCOORD2;
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.clip = TransformObjectToHClip(v.position.xyz);
                o.normal = TransformObjectToWorldNormal(v.normal);
                o.uv = lerp(v.uv, v.position.xz + .5, _RicePlanar);
                o.fog = ComputeFogFactor(o.clip.z);
                return o;
            }

            float Hash(float2 p)
            {
                float3 v = frac(float3(p.x, p.y, p.x) * .1031);
                v += dot(v, v.yzx + 33.33);
                return frac((v.x + v.y) * v.z);
            }

            half3 Grain(float2 uv)
            {
                float2 tile = floor(uv);
                float seed = Hash(tile);
                float turn = seed * 6.2831853;
                float2 p = frac(uv) - .5 + (float2(Hash(tile + 13.7), seed) - .5) * .095;
                float2 q = float2(dot(p, float2(cos(turn), sin(turn))), dot(p, float2(-sin(turn), cos(turn))));
                float distance = length(q / float2(.42, lerp(.135, .195, seed)));
                half edge = 1 - smoothstep(.83, 1, distance);
                half relief = sqrt(saturate(1 - distance * distance));
                half shine = smoothstep(.08, .74, relief) * saturate(.62 + q.y * 1.65 + q.x * .30);
                half shade = 1 - smoothstep(.91, 1.31, distance);
                return half3(edge, edge * (shine * .82 + seed * .18), shade);
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float density = lerp(24, 21, _RicePlanar);
                float2 uv = i.uv * density;
                half3 bottom = Grain(uv + float2(.17, .41));
                float2 slant = float2(uv.x * .81 - uv.y * .59, uv.x * .59 + uv.y * .81);
                half3 top = Grain(slant * .89 + float2(18.47, 21.29));
                half3 baseTone = lerp(half3(.68,.57,.37), half3(.68,.46,.23), _CookedRice);
                half3 butter = lerp(half3(.95,.88,.70), half3(.98,.79,.51), _CookedRice);
                half3 pearl = lerp(half3(1,.96,.83), half3(1,.91,.66), _CookedRice);
                half3 rice = baseTone * (1 - bottom.z * .16 - top.z * .10);
                rice = lerp(rice, lerp(butter, pearl, bottom.y), bottom.x * .91);
                rice = lerp(rice, lerp(butter, pearl, top.y), top.x);
                // Soften the small outlines at a distance.
                half distant = smoothstep(.28, .85, max(length(ddx(uv)), length(ddy(uv))));
                rice = lerp(rice, lerp(baseTone, pearl, .60), distant * .85);
                Light lightSource = GetMainLight();
                half sun = saturate(dot(normalize(i.normal), lightSource.direction));
                half light = .77 + .12 * smoothstep(.21,.41,sun) + .13 * smoothstep(.55,.79,sun);
                return half4(MixFog(rice * light, i.fog), 1);
            }
            ENDHLSL
        }
    }
}
