// v170: МАРИНАД НА КУСКАХ ШАШЛЫКА — прозрачный слой поверх своего материала куска (мясо, кольца лука).
// Влажный глянец маринада пятнами + крапинки чёрного перца + крупинки соли. Без текстур и без UV:
// крапинки считаются по координатам куска (в метрах), поэтому «приклеены» к нему и одного размера на любом куске.
// Вешает ShashlikMarinadeCoat.cs (лишний материал на рендерер). Лежит в Resources — попадает в сборку сам.
Shader "CatCooks/Shashlik Marinade Coat"
{
    Properties
    {
        _Glaze ("Маринад: цвет (альфа — насколько покрыт)", Color) = (0.55, 0.26, 0.11, 0.3)
        _Shine ("Блеск (влажный)", Range(0, 1)) = 0.5
        _GlazeScale ("Пятна маринада: размер, м", Float) = 0.05

        _PepperColor ("Перец: цвет", Color) = (0.05, 0.04, 0.035, 1)
        _PepperCell ("Перец: шаг, м", Float) = 0.02
        _PepperSize ("Перец: размер (доля шага)", Range(0.02, 0.45)) = 0.2
        _PepperChance ("Перец: сколько", Range(0, 1)) = 0.5

        _SaltColor ("Соль: цвет", Color) = (0.98, 0.97, 0.93, 0.95)
        _SaltCell ("Соль: шаг, м", Float) = 0.016
        _SaltSize ("Соль: размер (доля шага)", Range(0.02, 0.45)) = 0.16
        _SaltChance ("Соль: сколько", Range(0, 1)) = 0.3

        _Amount ("Сколько маринада всего", Range(0, 1)) = 1
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+10" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }

        Pass
        {
            Name "MarinadeCoat"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Back
            Offset -1, -1

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Glaze;
                half _Shine;
                float _GlazeScale;
                half4 _PepperColor;
                float _PepperCell;
                half _PepperSize;
                half _PepperChance;
                half4 _SaltColor;
                float _SaltCell;
                half _SaltSize;
                half _SaltChance;
                half _Amount;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 posObj : TEXCOORD0;      // координаты куска, м (масштаб куска учтён)
                float3 posWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes i)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_TRANSFER_INSTANCE_ID(i, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs p = GetVertexPositionInputs(i.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.posWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(i.normalOS);
                float4x4 m = GetObjectToWorldMatrix();
                float3 sc = float3(length(float3(m[0].x, m[1].x, m[2].x)),
                                   length(float3(m[0].y, m[1].y, m[2].y)),
                                   length(float3(m[0].z, m[1].z, m[2].z)));
                o.posObj = i.positionOS.xyz * sc;
                return o;
            }

            float3 Hash33(float3 p)
            {
                p = frac(p * float3(0.1031, 0.1030, 0.0973));
                p += dot(p, p.yxz + 33.33);
                return frac((p.xxy + p.yxx) * p.zyx);
            }

            float Hash13(float3 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.zyx + 31.32);
                return frac((p.x + p.y) * p.z);
            }

            float ValueNoise(float3 p)
            {
                float3 c = floor(p);
                float3 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = Hash13(c);
                float b = Hash13(c + float3(1, 0, 0));
                float cc = Hash13(c + float3(0, 1, 0));
                float d = Hash13(c + float3(1, 1, 0));
                float e = Hash13(c + float3(0, 0, 1));
                float g = Hash13(c + float3(1, 0, 1));
                float h = Hash13(c + float3(0, 1, 1));
                float k = Hash13(c + float3(1, 1, 1));
                return lerp(lerp(lerp(a, b, f.x), lerp(cc, d, f.x), f.y),
                            lerp(lerp(e, g, f.x), lerp(h, k, f.x), f.y), f.z);
            }

            // Крапинки: в каждой ячейке (шаг cell) — может быть одна крупинка случайного размера в случайном месте.
            half Dots(float3 p, float cell, half size, half chance, float seed)
            {
                float3 g = p / max(cell, 1e-4) + seed;
                float3 c = floor(g);
                float3 f = g - c;
                float3 h = Hash33(c);
                float r = size * (0.55 + 0.9 * frac(h.z * 13.17 + h.x * 3.1));
                float3 ctr = r + h * (1.0 - 2.0 * r);
                float d = length(f - ctr);
                half on = step(frac(h.x * 7.13 + h.y * 3.71 + h.z * 1.93), chance);
                float w = max(fwidth(d), 1e-4);
                return on * (1.0 - smoothstep(r - w, r + w, d));
            }

            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                float3 p = i.posObj;
                half amount = saturate(_Amount);

                // пятна маринада: где гуще, где почти нет
                float n = ValueNoise(p / max(_GlazeScale, 1e-3)) * 0.65 + ValueNoise(p / max(_GlazeScale * 0.35, 1e-3)) * 0.35;
                half glaze = _Glaze.a * saturate(n * 1.6 - 0.15) * amount;

                half salt = Dots(p, _SaltCell, _SaltSize, _SaltChance * amount, 17.3) * _SaltColor.a;
                half pepper = Dots(p, _PepperCell, _PepperSize, _PepperChance * amount, 3.7) * _PepperColor.a;

                half3 col = _Glaze.rgb;
                half a = glaze;
                col = lerp(col, _SaltColor.rgb, salt);   a = max(a, salt);
                col = lerp(col, _PepperColor.rgb, pepper); a = max(a, pepper);

                float3 N = normalize(i.normalWS);
                Light L = GetMainLight(TransformWorldToShadowCoord(i.posWS));
                half sh = L.shadowAttenuation * L.distanceAttenuation;
                half ndl = saturate(dot(N, L.direction)) * sh;
                half3 lit = col * (L.color * (0.35 + 0.65 * ndl) + SampleSH(N));

                // влажный блик маринада (не на перце)
                float3 V = normalize(_WorldSpaceCameraPos - i.posWS);
                float3 H = normalize(L.direction + V);
                half spec = pow(saturate(dot(N, H)), 40.0) * _Shine * amount * sh * (1.0 - pepper) * saturate(glaze * 3.0 + 0.25);
                lit += L.color * spec;
                a = saturate(a + spec * 0.7);

                return half4(lit, a);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
