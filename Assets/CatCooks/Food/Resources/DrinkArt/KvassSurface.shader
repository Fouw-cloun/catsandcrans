Shader "CatCooks/Food/Bread Kvass"
{
    Properties
    {
        _Paint("Bread grain", 2D) = "gray" {}
        _DrinkColor("Kvass", Color) = (.145,.061,.029,1)
    }

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_Paint); SAMPLER(sampler_Paint);
            CBUFFER_START(UnityPerMaterial)
                half4 _DrinkColor;
            CBUFFER_END

            struct Attributes { float4 position : POSITION; };
            struct Varyings
            {
                float4 clip : SV_POSITION;
                float2 local : TEXCOORD0;
                half fog : TEXCOORD1;
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.clip = TransformObjectToHClip(v.position.xyz);
                o.local = v.position.xz * float2(length(unity_ObjectToWorld._m00_m10_m20),
                                               length(unity_ObjectToWorld._m02_m12_m22));
                o.fog = ComputeFogFactor(o.clip.z);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                half grain = SAMPLE_TEXTURE2D(_Paint, sampler_Paint, i.local * .82).r;
                half pigment = lerp(.87, 1.08, smoothstep(.10,.90,grain));
                half3 color = _DrinkColor.rgb * pigment;
                return half4(MixFog(color, i.fog), 1);
            }
            ENDHLSL
        }
    }
}
