// v99: чертёж стройки — синий «призрак» детали, которую ещё не построили коты.
// Ярко-синие края (френель), сетка чертежа, бегущие полосы снизу вверх, пульсация.
// Второй проход — слабое свечение СКВОЗЬ стены (видно, где призрак, даже за готовыми модулями). Без теней.
Shader "CatCooks/Crew Ghost"
{
    Properties
    {
        _Color ("Цвет", Color) = (0.18, 0.45, 1, 1)
        _Edge ("Цвет краёв", Color) = (0.55, 0.85, 1, 1)
        _Alpha ("Прозрачность", Range(0, 1)) = 0.3
        _Rim ("Яркость краёв", Range(0, 4)) = 2.2
        _Grid ("Сетка чертежа (клеток на метр)", Range(0, 8)) = 2
        _Lines ("Полосы на метр", Range(0, 10)) = 1.5
        _Speed ("Скорость полос", Range(0, 3)) = 0.7
        _Behind ("Видно сквозь стены", Range(0, 1)) = 0.18
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
            float4 _Color, _Edge;
            float _Alpha, _Rim, _Grid, _Lines, _Speed, _Behind;
        CBUFFER_END

        struct A { float4 pos : POSITION; float3 n : NORMAL; };
        struct V { float4 pos : SV_POSITION; float3 wp : TEXCOORD0; float3 n : TEXCOORD1; };

        V vert(A i)
        {
            V o;
            o.wp = TransformObjectToWorld(i.pos.xyz);
            o.n = TransformObjectToWorldNormal(i.n);
            o.pos = TransformWorldToHClip(o.wp);
            return o;
        }

        float RimOf(V i)
        {
            float3 v = normalize(GetWorldSpaceViewDir(i.wp));
            return pow(1.0 - saturate(abs(dot(normalize(i.n), v))), 2.0);
        }
        ENDHLSL

        // сквозь стены: слабый синий силуэт там, где призрак закрыт готовым
        Pass
        {
            Name "GhostBehind"
            Tags { "LightMode"="SRPDefaultUnlit" }
            Blend SrcAlpha One
            ZWrite Off
            ZTest Greater
            Cull Back
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment fragBehind
            half4 fragBehind(V i) : SV_Target
            {
                float rim = RimOf(i);
                return half4(_Edge.rgb, saturate(_Behind * (0.3 + rim)));
            }
            ENDHLSL
        }

        Pass
        {
            Name "Ghost"
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            half4 frag(V i) : SV_Target
            {
                float rim = RimOf(i) * _Rim;
                float3 g = abs(frac(i.wp * _Grid + 0.5) - 0.5) / max(fwidth(i.wp * _Grid), 1e-4);
                float grid = (1.0 - saturate(min(g.x, min(g.y, g.z)))) * step(0.01, _Grid);
                float ln = smoothstep(0.8, 1.0, frac(i.wp.y * _Lines - _Time.y * _Speed));
                float pulse = 0.85 + 0.15 * sin(_Time.y * 2.5);
                float a = saturate((_Alpha + rim * 0.35 + ln * 0.2 + grid * 0.35) * pulse);
                float3 c = lerp(_Color.rgb, _Edge.rgb, saturate(rim * 0.6 + grid * 0.7 + ln * 0.5));
                return half4(c * (1.0 + rim * 0.5), a);
            }
            ENDHLSL
        }
    }
}
