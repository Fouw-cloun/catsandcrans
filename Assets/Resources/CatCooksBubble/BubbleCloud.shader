// v87. ОБЛАЧКО-ПОДСКАЗКА над тарой: пухлое 3D-облачко, мягкие (размытые) края, лёгкое «дыхание» пухов.
//  • свет — мультяшный, мягкий: светлая сторона _Color, теневая _ShadeColor;
//  • края растворяются по силуэту (френель) — облачко без жёсткого контура;
//  • вершины чуть дышат по нормали (каждый пух — со своей фазой);
//  • первый проход пишет только глубину — облачко полупрозрачное, но не «просвечивает само себя».
Shader "CatCooks/BubbleCloud"
{
    Properties
    {
        _Color ("Светлая сторона", Color) = (1, 0.995, 0.975, 1)
        _ShadeColor ("Теневая сторона", Color) = (0.80, 0.86, 0.96, 1)
        _RimColor ("Подсветка края", Color) = (1, 1, 1, 1)
        _Alpha ("Непрозрачность", Range(0, 1)) = 0.96
        _EdgeSoft ("Мягкость края (размытие силуэта)", Range(0.01, 1)) = 0.38
        _EdgePower ("Резкость перехода края", Range(0.5, 6)) = 2.2
        _WobbleAmp ("Дыхание пухов, м", Range(0, 0.05)) = 0.008
        _WobbleSpeed ("Скорость дыхания", Range(0, 8)) = 2.2
        _Fade ("Появление (0..1)", Range(0, 1)) = 1
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent+20" "IgnoreProjector"="True" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        CBUFFER_START(UnityPerMaterial)
            float4 _Color, _ShadeColor, _RimColor;
            float _Alpha, _EdgeSoft, _EdgePower, _WobbleAmp, _WobbleSpeed, _Fade;
        CBUFFER_END

        struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 color : COLOR; };
        struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; float3 viewWS : TEXCOORD1; float4 color : COLOR; };

        float3 Wobble(float3 p, float3 n, float phase)
        {
            float t = _Time.y * _WobbleSpeed + phase * 6.2831;
            float w = sin(t + p.x * 9.0) * 0.6 + sin(t * 1.37 + p.y * 7.0 + p.z * 5.0) * 0.4;
            return p + n * w * _WobbleAmp;
        }

        Varyings Vert(Attributes v)
        {
            Varyings o;
            // в vertex color.r — фаза пуха (каждый пух дышит по-своему)
            float3 p = Wobble(v.positionOS.xyz, v.normalOS, v.color.r);
            VertexPositionInputs pi = GetVertexPositionInputs(p);
            o.positionCS = pi.positionCS;
            o.normalWS = TransformObjectToWorldNormal(v.normalOS);
            o.viewWS = GetWorldSpaceViewDir(pi.positionWS);
            o.color = v.color;
            return o;
        }
        ENDHLSL

        // 1) только глубина — чтобы задние пухи не просвечивали сквозь передние
        Pass
        {
            Name "BubbleDepth"
            Tags { "LightMode"="SRPDefaultUnlit" }
            ZWrite On
            ColorMask 0
            Cull Back
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragDepth
            half4 FragDepth(Varyings i) : SV_Target { return 0; }
            ENDHLSL
        }

        // 2) цвет: мягкий мультяшный свет + растворение по краю
        Pass
        {
            Name "BubbleColor"
            Tags { "LightMode"="UniversalForward" }
            ZWrite Off
            ZTest LEqual
            Cull Back
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            half4 Frag(Varyings i) : SV_Target
            {
                float3 n = normalize(i.normalWS);
                float3 v = normalize(i.viewWS);
                Light l = GetMainLight();
                float ndl = dot(n, l.direction) * 0.5 + 0.5;               // мягкий «обёрнутый» свет
                float top = saturate(n.y * 0.5 + 0.5);                      // верх облака светлее
                float lit = smoothstep(0.15, 0.95, ndl * 0.6 + top * 0.4);
                float3 col = lerp(_ShadeColor.rgb, _Color.rgb, lit);
                float ndv = saturate(dot(n, v));
                float rim = pow(1.0 - ndv, 3.0);
                col = lerp(col, _RimColor.rgb, rim * 0.35);
                // размытый край: у силуэта (ndv → 0) прозрачность уходит в 0
                float edge = saturate(ndv / max(0.01, _EdgeSoft));
                edge = 1.0 - pow(1.0 - edge, _EdgePower);
                float a = _Alpha * edge * _Fade;
                return half4(col, a);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
