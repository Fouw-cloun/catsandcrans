Shader "CatCooks/Food/SherbetLiquid"
{
    Properties
    {
        _BaseMap ("Liquid color texture", 2D) = "white" {}
        _Style ("Juice, spiced sherbet, honey", Float) = 0
        [HideInInspector] _Agitation ("Agitation", Range(0,1)) = 0
    }

    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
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
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float _Style;
                float _Agitation;
            CBUFFER_END

            struct Attributes { float4 position : POSITION; float3 normal : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings
            {
                float4 clip : SV_POSITION;
                float3 world : TEXCOORD0;
                half3 normal : TEXCOORD1;
                float2 local : TEXCOORD2;
                half2 rimAndFog : TEXCOORD3;
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                VertexPositionInputs pos = GetVertexPositionInputs(v.position.xyz);
                o.clip = pos.positionCS;
                o.world = pos.positionWS;
                o.normal = TransformObjectToWorldNormal(v.normal);
                float3x3 basis = (float3x3)GetObjectToWorldMatrix();
                o.local = v.position.xz * float2(length(mul(basis, float3(1,0,0))),
                    length(mul(basis, float3(0,0,1))));
                o.rimAndFog = half2(v.uv.x, ComputeFogFactor(o.clip.z));
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                bool honey = _Style > 1.5;
                bool spiced = _Style > .5 && !honey;
                float clock = _Time.y * (honey ? .17 : .56);
                float2 p = i.local;
                float wave = sin(dot(p, float2(12.1, 7.3)) + clock + .44 * sin(p.y * 7.8));
                float curl = cos(dot(p, float2(-8.1, 13.2)) - clock * .77);
                float2 flow = p * (honey ? 1.25 : .66) + float2(curl, wave) * (honey ? .032 : .022);
                half3 paint = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, flow).rgb;
                half3 ruby = spiced ? half3(.39,.024,.059) : half3(.31,.012,.044);
                half3 tint = honey ? paint : lerp(ruby, paint, .30);
                half3 normal = normalize(i.normal + half3(wave, 0, curl) * ((honey ? .030 : .018) + _Agitation * .03));
                half3 view = GetWorldSpaceNormalizeViewDir(i.world);
                Light sun = GetMainLight();
                half shine = saturate(dot(normal, SafeNormalize(view + sun.direction)));
                half fresnel = pow(1 - saturate(dot(normal, view)), 3.2);
                half edge = smoothstep(.70, .98, i.rimAndFog.x);
                half lip = smoothstep(.88,.965,i.rimAndFog.x) * (1 - smoothstep(.975,1,i.rimAndFog.x));

                if (spiced)
                {
                    float2 cell = (flow + .14) * 13.0;
                    float seed = frac(sin(dot(floor(cell),float2(12.9898,78.233))) * 43758.5453);
                    float2 speckAt = frac(cell) - float2(.32 + .31 * seed, .63 - .26 * seed);
                    float d = length(speckAt * float2(7.5, 12.0));
                    half speck = (1 - smoothstep(.55,.55 + max(.12,fwidth(d)),d)) * step(.67, seed);
                    tint = lerp(tint, half3(.28,.11,.08), speck * .62);
                }

                tint *= (.90 + .072 * wave + .041 * curl - .20 * edge);
                half3 gleam = honey ? half3(1,.70,.31) : half3(1,.54,.56);
                if (!honey) tint += half3(.68,.16,.17) * lip * .12;
                tint += gleam * (pow(shine,honey ? 31 : 59) * (honey ? .31 : .18) + fresnel * .09 + lip * .06);
                half alpha = honey ? .90 : (.92 + fresnel * .06);
                return half4(MixFog(tint, i.rimAndFog.y), alpha);
            }
            ENDHLSL
        }
    }
}
