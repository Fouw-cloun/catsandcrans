Shader "CatCooks/Food/Churro Garnish"
{
    Properties
    {
        _BaseMap ("Baked crust", 2D) = "white" {}
        _BaseColor ("Crust tint", Color) = (1,1,1,1)
        _CinnamonSugar ("Cinnamon sugar", Range(0,1)) = 0
        _ChocolateDrizzle ("Chocolate ribbons", Range(0,1)) = 0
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
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST, _BaseColor;
                float _CinnamonSugar, _ChocolateDrizzle;
            CBUFFER_END
            struct Attributes { float4 position : POSITION; float3 normal : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings
            {
                float4 clip : SV_POSITION;
                float3 world : TEXCOORD0;
                float3 normal : TEXCOORD1;
                float2 uv : TEXCOORD2;
                half fog : TEXCOORD3;
            };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.world = TransformObjectToWorld(v.position.xyz);
                o.clip = TransformWorldToHClip(o.world);
                o.normal = TransformObjectToWorldNormal(v.normal);
                o.uv = v.uv;
                o.fog = ComputeFogFactor(o.clip.z);
                return o;
            }
            float Cell(float2 p)
            {
                float3 seed = frac(float3(p.xyx) * float3(.1031,.1030,.0973));
                seed += dot(seed, seed.yzx + 33.33);
                return frac((seed.x + seed.y) * seed.z);
            }
            half4 Frag(Varyings i) : SV_Target
            {
                half3 n = normalize(i.normal);
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.world));
                half3 eye = GetWorldSpaceNormalizeViewDir(i.world);
                half light = (.15 + .85 * saturate(dot(n,sun.direction))) * sun.shadowAttenuation;
                half spec = saturate(dot(n, SafeNormalize(eye + sun.direction)));
                half3 crust = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, TRANSFORM_TEX(i.uv,_BaseMap)).rgb * _BaseColor.rgb;
                float ring = i.uv.y * 6.2831853;
                float top = sin(ring);
                float2 grid = i.uv * float2(66.0,38.0);
                float grain = Cell(floor(grid));
                float2 crystal = abs(frac(grid) - float2(lerp(.30,.70,grain), .47));
                float edge = dot(crystal, float2(.84,1.08));
                float w = clamp(length(fwidth(grid)) * .42, .012,.25);
                half sugar = (1-smoothstep(.15-w,.15+w,edge)) * step(.46, grain) *
                    smoothstep(-.30,.52,top) * _CinnamonSugar * (1-smoothstep(.22,.25,w));
                crust = lerp(crust, grain < .55 ? half3(.33,.13,.057) : half3(.91,.83,.66), sugar * .87);

                float stripeAngle = i.uv.x * 4.6 + i.uv.y * .72 + .08 * top;
                float stripe = abs(frac(stripeAngle) - .5);
                float flow = sin(floor(stripeAngle) * 2.37 + .80);
                float ribbonWidth = lerp(.115,.19,_ChocolateDrizzle) + flow * .022;
                float aa = max(.002,fwidth(stripe));
                half chocolate = (1-smoothstep(ribbonWidth-aa,ribbonWidth+aa,stripe)) *
                    smoothstep(-.13 + flow * .25,.18 + flow * .25,top) * saturate(_ChocolateDrizzle*3);
                half3 cocoa = lerp(half3(.145,.055,.025), half3(.32,.147,.069), 1-saturate(stripe / .22));
                half3 color = lerp(crust,cocoa,chocolate) * (.58 + light*.42);
                color += half3(1,.82,.64) * (pow(spec,36) * .36 + pow(spec,11)*.10) * chocolate * sun.shadowAttenuation;
                return half4(MixFog(color,i.fog),1);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
    }
}
