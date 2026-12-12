Shader "CatCooks/Food/Kvass Foam"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent-21" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes { float4 position : POSITION; float3 normal : NORMAL; float2 uv : TEXCOORD0; half4 color : COLOR; };
            struct Varyings
            {
                float4 clip : SV_POSITION;
                half3 normal : TEXCOORD0;
                float2 uv : TEXCOORD1;
                half fog : TEXCOORD2;
                half2 density : TEXCOORD3;
                float3 world : TEXCOORD4;
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.clip = TransformObjectToHClip(v.position.xyz);
                o.normal = TransformObjectToWorldNormal(v.normal);
                o.uv = v.uv;
                o.fog = ComputeFogFactor(o.clip.z);
                o.density = v.color.ra;
                o.world = TransformObjectToWorld(v.position.xyz);
                return o;
            }

            half2 Pocket(float2 uv)
            {
                float2 cell = floor(uv);
                float2 p = frac(uv);
                float hash = frac(sin(dot(cell, float2(37.1, 113.9))) * 43758.54);
                p -= .30 + float2(hash, frac(hash * 7.31)) * .39;
                float radial = length(p);
                float radius = .11 + .16 * frac(hash * 8.19);
                float feather = max(.024, fwidth(radial));
                half inside = 1 - smoothstep(radius - feather, radius + feather, radial);
                half lip = (1 - smoothstep(feather, feather * 2 + .038, abs(radial - radius))) *
                           saturate(.5 + p.y * 3);
                half detail = 1 - smoothstep(.16, .60, max(fwidth(uv.x), fwidth(uv.y)));
                return half2(inside * (.43 + hash * .57), lip) * detail;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                half3 n = normalize(i.normal);
                half3 light = normalize(half3(-.48, .72, .50));
                half shade = smoothstep(.09, .96, dot(n, light));
                half2 pores = Pocket(i.uv * 12);
                half2 finer = Pocket(i.uv * 24 + .34);
                half density = i.density.x;
                half3 tint = lerp(half3(.64, .43, .23), half3(1, .95, .82), shade);
                tint = lerp(half3(.71, .58, .38), tint, density);
                tint *= 1 - (pores.x * .25 + finer.x * .11) * (.44 + .56 * density);
                half3 halfway = normalize(light + GetWorldSpaceNormalizeViewDir(i.world));
                half sheen = smoothstep(.81, .99, dot(n, halfway));
                tint += (pores.y * .095 + finer.y * .039 + sheen * .072) * density;
                half lace = lerp(.5, 1, saturate(.74 + pores.y * .31 - finer.x * .61));
                return half4(MixFog(tint, i.fog), i.density.y * lerp(lace, 1, density));
            }
            ENDHLSL
        }
    }
}
