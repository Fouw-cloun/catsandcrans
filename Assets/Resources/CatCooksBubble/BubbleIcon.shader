// v87. КАРТИНКА В ОБЛАЧКЕ: ингредиент или инструмент. Без света, с мягким альфа-краем,
// поверх облачка (чуть ближе к камере), лёгкое «подпрыгивание» при смене картинки делает скрипт.
Shader "CatCooks/BubbleIcon"
{
    Properties
    {
        [MainTexture] _BaseMap ("Картинка", 2D) = "white" {}
        [MainColor] _Color ("Оттенок", Color) = (1, 1, 1, 1)
        _Fade ("Появление (0..1)", Range(0, 1)) = 1
        _Soft ("Мягкость альфы", Range(0, 0.5)) = 0.08
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent+30" "IgnoreProjector"="True" }
        Pass
        {
            Name "BubbleIcon"
            Tags { "LightMode"="UniversalForward" }
            ZWrite Off
            ZTest LEqual
            Cull Off
            Offset -2, -2
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _Color;
                float _Fade, _Soft;
            CBUFFER_END
            struct A { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct V { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
            V Vert(A a)
            {
                V o;
                o.positionCS = TransformObjectToHClip(a.positionOS.xyz);
                o.uv = TRANSFORM_TEX(a.uv, _BaseMap);
                return o;
            }
            half4 Frag(V i) : SV_Target
            {
                half4 c = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv) * _Color;
                c.a = smoothstep(0.0, max(0.001, _Soft * 2.0), c.a) * c.a;
                c.a *= _Fade;
                return c;
            }
            ENDHLSL
        }
    }
    FallBack Off
}
