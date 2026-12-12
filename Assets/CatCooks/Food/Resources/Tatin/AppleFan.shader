Shader "CatCooks/Food/Apple Fan"
{
    Properties
    {
        [MainTexture] _BaseMap ("Apple Surface", 2D) = "white" {}
        _AppleStew ("Stewing", Float) = 0
        _AppleSink ("Settling Depth", Float) = 0
        _TartCut ("Cut row", Vector) = (0,0,0,0)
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

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float _AppleStew;
                float _AppleSink;
                float4 _TartCut;
            CBUFFER_END

            struct Attributes
            {
                float4 position : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                float2 aging : TEXCOORD1;
            };

            struct Varyings
            {
                float4 clip : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 world : TEXCOORD1;
                half3 normal : TEXCOORD2;
                half2 cook : TEXCOORD3;
                float2 tart : TEXCOORD4;
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                half age = saturate(_AppleStew - v.aging.x);
                float3 position = v.position.xyz - float3(0, age * _AppleSink, 0);
                VertexPositionInputs pos = GetVertexPositionInputs(position);
                o.clip = pos.positionCS;
                o.world = pos.positionWS;
                o.normal = TransformObjectToWorldNormal(v.normal);
                o.uv = v.uv;
                o.tart = v.position.xz / max(_TartCut.w, .001);
                o.cook = half2(smoothstep(0, 1, age), ComputeFogFactor(o.clip.z));
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                if (_TartCut.w > 0 && (i.tart.y < _TartCut.x || (i.tart.y < _TartCut.y && i.tart.x < _TartCut.z)))
                    discard;
                half3 fruit = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).rgb;
                half3 normal = normalize(i.normal);
                Light main = GetMainLight();
                half diffusion = saturate(dot(normal, main.direction));
                half3 light = .51 + main.color * diffusion * .49;
                half flesh = step(.25, i.uv.x) * (1 - step(.50, i.uv.x));
                half3 glaze = lerp(half3(.75, .53, .32), half3(1, .61, .24), flesh);
                half3 color = fruit * lerp(half3(1, 1, 1), glaze, i.cook.x) * light;

                half3 view = GetWorldSpaceNormalizeViewDir(i.world);
                half3 halfAngle = SafeNormalize(main.direction + view);
                half shine = pow(saturate(dot(normal, halfAngle)), 20) * diffusion;
                color += main.color * shine * lerp(.03, .15, i.cook.x);
                return half4(MixFog(color, i.cook.y), 1);
            }
            ENDHLSL
        }
    }
}
