Shader "CatCooks/Food/Clear Water"
{
    Properties
    {
        _Paint("Water currents", 2D) = "gray" {}
        _DrinkColor("Water tint", Color) = (.15,.58,.67,1)
        _Agitation("Agitation", Range(0,1)) = 0
    }

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull Off
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_Paint); SAMPLER(sampler_Paint);
            CBUFFER_START(UnityPerMaterial)
                half4 _DrinkColor;
                float _Agitation;
                float4 _Rings[4];
            CBUFFER_END

            struct Attributes { float4 position : POSITION; float3 normal : NORMAL; };
            struct Varyings
            {
                float4 clip : SV_POSITION;
                float3 world : TEXCOORD0;
                half3 normal : TEXCOORD1;
                float2 local : TEXCOORD2;
                half fog : TEXCOORD3;
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.world = TransformObjectToWorld(v.position.xyz);
                o.clip = TransformWorldToHClip(o.world);
                o.normal = TransformObjectToWorldNormal(v.normal);
                o.local = v.position.xz * float2(length(unity_ObjectToWorld._m00_m10_m20),
                                               length(unity_ObjectToWorld._m02_m12_m22));
                o.fog = ComputeFogFactor(o.clip.z);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float t = _Time.y * (1 + _Agitation * .55);
                float2 p = i.local;
                float2 wake = float2(.028, .052) * t;
                half3 shape = SAMPLE_TEXTURE2D(_Paint, sampler_Paint, p * 1.13 + wake).rgb;
                float2 flow = float2(p.x * .66 + p.y * .48, p.y * 2.25) + (shape.gb - .5) * .23;
                half3 curlSample = SAMPLE_TEXTURE2D(_Paint, sampler_Paint, flow - wake * .72).rgb;
                half light = smoothstep(.58,.90, shape.r * .44 + curlSample.b * .56);
                half reflection = smoothstep(.63,.9, curlSample.r) * smoothstep(.42,.82, shape.g);
                half fresnel = 1 - saturate(abs(dot(normalize(i.normal), GetWorldSpaceNormalizeViewDir(i.world))));
                half wave = 0;
                [unroll] for (int j = 0; j < 4; j++)
                {
                    float age = _Rings[j].w;
                    float d = abs(length(i.world.xz - _Rings[j].xz) - age * .44);
                    wave = max(wave, (1 - smoothstep(.003,.011,d)) * saturate(1 - age / 1.4) * step(.001,age));
                }
                half shine = saturate(light * .23 + reflection * .42 + fresnel * fresnel * .48 + wave * .60);
                half3 color = lerp(_DrinkColor.rgb * lerp(.67,1.14,shape.b), half3(.78,.97,1), shine);
                half alpha = saturate(.35 + curlSample.g * .13 + shine * .40);
                return half4(MixFog(color, i.fog), alpha);
            }
            ENDHLSL
        }
    }
}
