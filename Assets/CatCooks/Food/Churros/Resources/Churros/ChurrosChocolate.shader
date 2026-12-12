Shader "CatCooks/Food/Churros Chocolate"
{
    Properties
    {
        _ChocolateColor ("Chocolate", Color) = (.39,.19,.105,1)
        _Smoothness ("Silk", Range(0,1)) = .72
        _Lumpy ("Soft lumps", Range(0,1)) = 0
        [HideInInspector] _Agitation ("Surface motion", Float) = 0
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
                float4 _ChocolateColor;
                float _Smoothness, _Lumpy, _Agitation;
            CBUFFER_END

            struct Attributes { float4 position : POSITION; float3 normal : NORMAL; };
            struct Varyings
            {
                float4 clip : SV_POSITION;
                float3 world : TEXCOORD0;
                float3 normal : TEXCOORD1;
                float2 local : TEXCOORD2;
                half fog : TEXCOORD3;
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.world = TransformObjectToWorld(v.position.xyz);
                o.clip = TransformWorldToHClip(o.world);
                o.normal = TransformObjectToWorldNormal(v.normal);
                o.local = v.position.xz * float2(length(TransformObjectToWorldDir(float3(1,0,0), false)),
                    length(TransformObjectToWorldDir(float3(0,0,1), false)));
                o.fog = ComputeFogFactor(o.clip.z);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float2 p = i.local;
                float phase = _Time.y * saturate(_Agitation) * .5;
                float fold = sin(p.x * 5.2 + p.y * 3.5 + .72 * sin(p.y * 4.8) - phase);
                float soft = sin(p.y * 8.6 - p.x * 2.7 + .46 * cos(p.x * 8.0) + phase);
                float lumps = sin(p.x * 31 + p.y * 11) * cos(p.y * 24 - p.x * 9);
                half3 n = normalize(i.normal + half3(fold, 0, soft) * .043 + half3(lumps, 0, -lumps) * (_Lumpy * .052));
                half3 eye = GetWorldSpaceNormalizeViewDir(i.world);
                Light light = GetMainLight();
                half3 h = SafeNormalize(eye + light.direction);
                half diffuse = saturate(dot(n, light.direction));
                half spec = saturate(dot(n, h));
                half rim = pow(1 - saturate(dot(n, eye)), 3);
                half shine = pow(spec, 12) * .13 + pow(spec, 55) * .47;
                half3 cocoa = _ChocolateColor.rgb * (.62 + diffuse * .38 + .068 * fold + _Lumpy * lumps * .065);
                cocoa += half3(1,.79,.64) * (shine * _Smoothness + rim * .052);
                return half4(MixFog(cocoa, i.fog), 1);
            }
            ENDHLSL
        }
    }
}
