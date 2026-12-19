Shader "CatCooks/Food/Patty Ghibli Lab"
{
    Properties
    {
        _StageAtlas("Painted stages", 2D) = "white" {}
        _StyleMode("0 Bento Story, 1 Ghibli Warm, 2 Anime Gloss, 3 Sunny Pastel", Float) = 0
        _OutlineWidth("Outline width", Range(0, 0.015)) = 0
        _OutlineColor("Outline tint", Color) = (0.30, 0.14, 0.10, 1)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }

        Pass
        {
            Name "ToonForward"
            Tags { "LightMode"="UniversalForward" }
            Cull Back
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_StageAtlas); SAMPLER(sampler_StageAtlas);
            CBUFFER_START(UnityPerMaterial)
                float _StyleMode;
                float _OutlineWidth;
                half4 _OutlineColor;
            CBUFFER_END

            struct V
            {
                float4 p : POSITION;
                float3 n : NORMAL;
                float2 uv : TEXCOORD0;
                half4 state : COLOR;      // r=formed, g=coat, b=fry/2, a=creviceAO (0=впадина, 1=вершина)
                float2 side : TEXCOORD1;  // x=height 0..1
            };

            struct I
            {
                float4 p : SV_POSITION;
                float3 world : TEXCOORD0;
                float3 n : TEXCOORD1;
                float2 uv : TEXCOORD2;
                half4 state : TEXCOORD3;
                half fog : TEXCOORD4;
                float3 localNormal : TEXCOORD5;
                float height : TEXCOORD6;
            };

            I vert(V v)
            {
                I o;
                o.world = TransformObjectToWorld(v.p.xyz);
                o.p = TransformWorldToHClip(o.world);
                o.n = TransformObjectToWorldNormal(v.n);
                o.uv = v.uv;
                o.state = v.state;
                o.localNormal = v.n;
                o.height = v.side.x;
                o.fog = ComputeFogFactor(o.p.z);
                return o;
            }

            // Derivative-antialiased SoftBand из Bento Story (KitchenToonURP.shader)
            float SoftBand(float value, float center, float softness)
            {
                float hw = max(softness, 0.5 * fwidth(value));
                return smoothstep(center - hw, center + hw, value);
            }

            half3 tile(float index, float2 uv)
            {
                float2 cell = float2(fmod(index, 4), 1 - floor(index / 4));
                return SAMPLE_TEXTURE2D(_StageAtlas, sampler_StageAtlas, (cell + .018 + .964 * uv) / float2(4, 2)).rgb;
            }

            half3 crust(float index, float2 topUV, float2 sideUV, half edge)
            {
                return lerp(tile(index, topUV), tile(index, sideUV), edge);
            }

            half3 Saturate3(half3 c, half s)
            {
                half l = dot(c, half3(.299, .587, .114));
                return max(0, lerp(l.xxx, c, s));
            }

            half4 frag(I i) : SV_Target
            {
                float2 uv = i.uv;
                half3 axes = abs(normalize(i.localNormal));
                float2 sideUV = float2(axes.x > axes.z ? uv.y : uv.x, i.height);
                half edge = smoothstep(.15, .80, max(axes.x, axes.z) - axes.y + .24);
                half coat = i.state.g;
                half f = i.state.b * 2.0;
                half cavity = i.state.a; // 0 = углубление рельефа, 1 = вершина бугорка

                half3 raw = lerp(crust(0, uv, sideUV, edge), crust(1, uv, sideUV, edge), i.state.r);
                half3 bread = crust(2, uv, sideUV, edge);
                half3 base = lerp(raw, bread, coat);
                half3 seared = lerp(raw * half3(.63, .38, .25) + half3(.13, .053, .013), crust(3, uv, sideUV, edge), coat);
                base = lerp(base, seared, smoothstep(.12, .8, f));
                base = lerp(base, crust(4, uv, sideUV, edge), smoothstep(1.25, 1.48, f));
                base = lerp(base, crust(5, uv, sideUV, edge), smoothstep(1.48, 1.60, f));

                float3 n = normalize(i.n);
                float3 v = GetWorldSpaceNormalizeViewDir(i.world);
                Light mainLight = GetMainLight(TransformWorldToShadowCoord(i.world));
                float3 lightDir = mainLight.direction;

                // Мягкий микрорельеф из яркости текстуры (создаёт живые мини-тени на чешуйках корочки)
                float luma = dot(base, half3(.299, .587, .114));
                float3 dpdx = ddx(i.world), dpdy = ddy(i.world);
                float3 bumpN = normalize(n - (dpdx * ddx(luma) + dpdy * ddy(luma)) * 5.2);

                float goldZone = smoothstep(.30, .75, f) * (1.0 - smoothstep(1.22, 1.52, f));
                float dryBread = coat * (1.0 - goldZone); // сырые сухари — матовые!
                // Контактная мини-тень у самого дна (как _OverlayColor + _FadeScale в Bento Story!)
                float bottomAO = 1.0 - smoothstep(0.24, 0.44, i.height);
                // Мини-тень во впадинах 3D-рельефа и чешуек
                float microAO = saturate(cavity * 0.72 + luma * 0.42);

                float3 col = base;

                if (_StyleMode < 0.5)
                {
                    // ═══ ШЕЙДЕР 1: BENTO STORY (уютные мини-тени + розово-терракотовый AO) ═══
                    float3 bn = normalize(lerp(n, bumpN, 0.35));
                    float facing = dot(bn, lightDir);
                    float vis = lerp(1.0, mainLight.shadowAttenuation, 0.75);
                    float diffBand = SoftBand(facing, 0.28, 0.14);
                    float3 lightTint = lerp(float3(1, 1, 1), mainLight.color, 0.65);

                    // Фирменная палитра Bento Story: _ShadowTint=(0.74,0.53,0.49), _OverlayColor=(0.56,0.22,0.20)
                    float3 shadowCol = base * float3(0.74, 0.50, 0.48);
                    float3 litCol = base * lightTint * 1.08;
                    col = lerp(shadowCol, litCol, diffBand * vis);

                    // Уютные мини-тени в складках рельефа + мягкая нижняя контактная тень
                    float3 aoTint = float3(0.62, 0.32, 0.30);
                    col = lerp(col * aoTint, col, smoothstep(0.15, 0.75, microAO));
                    col = lerp(col, col * float3(0.70, 0.42, 0.38), bottomAO * 0.42);

                    // Бархатный блик (только в освещённой зоне, слабее на сухих сухарях)
                    float3 hDir = SafeNormalize(v + lightDir);
                    float gloss = SoftBand(saturate(dot(bn, hDir)), 0.91, 0.035) * diffBand * vis;
                    col += gloss * float3(1.0, 0.91, 0.78) * lerp(0.32, 0.44, goldZone) * (1.0 - dryBread * 0.65);

                    // Тёплый Rim строго по свету (_RimLightAlign = 0.8)
                    float rim = SoftBand(1.0 - saturate(dot(bn, v)), 0.68, 0.10);
                    float rimAlign = smoothstep(-0.25, 0.70, facing) * vis;
                    col += rim * lerp(1.0, rimAlign, 0.8) * float3(1.0, 0.80, 0.56) * 0.18;
                }
                else if (_StyleMode < 1.5)
                {
                    // ═══ ШЕЙДЕР 2: GHIBLI ТЁПЛЫЙ (жжёная сиена + Fake SSS + чёткий блик) ═══
                    float3 bn = normalize(lerp(n, bumpN, 0.45));
                    float facing = dot(bn, lightDir) * 0.85 + 0.15;
                    float vis = lerp(1.0, mainLight.shadowAttenuation, 0.78);
                    float b1 = SoftBand(facing, 0.32, 0.07);
                    float b2 = SoftBand(facing, 0.72, 0.10);

                    float3 shCol = Saturate3(base * float3(0.62, 0.38, 0.34), 1.25);
                    float3 litCol = Saturate3(base * float3(1.08, 1.02, 0.94), 1.12);
                    col = lerp(shCol, litCol, b1 * vis);
                    col = lerp(col, min(col * 1.14 + float3(0.04, 0.025, 0.01), 1.0), b2 * vis * 0.45);

                    // Тёплое подповерхностное свечение (Fake SSS) прямо на границе тени!
                    float sss = exp(-pow((facing - 0.32) * 6.5, 2.0)) * vis;
                    col += float3(0.95, 0.40, 0.16) * sss * 0.22;

                    // Мини-тени рельефа и дна
                    col = lerp(col * float3(0.58, 0.32, 0.26), col, smoothstep(0.10, 0.72, microAO));
                    col = lerp(col, col * float3(0.66, 0.38, 0.30), bottomAO * 0.45);

                    // Чёткий графичный Ghibli-блик
                    float3 hDir = SafeNormalize(v + lightDir);
                    float gloss = SoftBand(saturate(dot(bn, hDir)), 0.935, 0.018) * b1 * vis;
                    col = lerp(col, float3(1.0, 0.96, 0.86), gloss * lerp(0.32, 0.65, goldZone) * (1.0 - dryBread * 0.70));

                    float rim = SoftBand(1.0 - saturate(dot(bn, v)), 0.66, 0.08) * b1 * vis;
                    col += rim * float3(1.0, 0.82, 0.50) * 0.22;
                }
                else if (_StyleMode < 2.5)
                {
                    // ═══ ШЕЙДЕР 3: АНИМЕ ГЛАЗУРЬ (глубокие мини-тени + двойной «мокрый» блик) ═══
                    float3 bn = normalize(lerp(n, bumpN, 0.60));
                    float facing = dot(bn, lightDir);
                    float vis = lerp(1.0, mainLight.shadowAttenuation, 0.80);
                    float diffBand = SoftBand(facing, 0.24, 0.11);

                    float3 shCol = Saturate3(base * float3(0.56, 0.36, 0.44), 1.32);
                    float3 litCol = Saturate3(base * float3(1.10, 1.04, 0.98), 1.18);
                    col = lerp(shCol, litCol, diffBand * vis);

                    // Выразительные мини-тени в каждой складке корочки
                    col = lerp(col * float3(0.50, 0.28, 0.30), col, smoothstep(0.12, 0.80, microAO));
                    col = lerp(col, col * float3(0.60, 0.34, 0.36), bottomAO * 0.50);

                    // Двойной блик: широкий масляный ореол + резкая белая искра
                    float3 hDir = SafeNormalize(v + lightDir);
                    float ndh = saturate(dot(bn, hDir));
                    float broad = SoftBand(ndh, 0.82, 0.09) * diffBand * vis * lerp(0.24, 0.40, goldZone);
                    float spark = SoftBand(ndh, 0.955, 0.014) * diffBand * vis * lerp(0.50, 0.88, goldZone);
                    float wetMask = 1.0 - dryBread * 0.65;
                    col += broad * float3(1.0, 0.86, 0.62) * wetMask;
                    col = lerp(col, float3(1.0, 0.99, 0.95), spark * wetMask);

                    float rim = SoftBand(1.0 - saturate(dot(bn, v)), 0.62, 0.11) * smoothstep(-0.2, 0.6, facing) * vis;
                    col += rim * float3(1.0, 0.88, 0.66) * 0.28;
                }
                else
                {
                    // ═══ ШЕЙДЕР 4: СОЛНЕЧНЫЙ ПАСТЕЛЬ (светлый Bento Photo Mode + воздушные тени) ═══
                    float3 bn = normalize(lerp(n, bumpN, 0.28));
                    float facing = dot(bn, lightDir);
                    float vis = lerp(1.0, mainLight.shadowAttenuation, 0.60);
                    float diffBand = SoftBand(facing, 0.18, 0.18);

                    float3 shCol = Saturate3(base * float3(0.80, 0.60, 0.58), 1.15);
                    float3 litCol = min(base * float3(1.14, 1.10, 1.04) + float3(0.03, 0.02, 0.01), 1.0);
                    col = lerp(shCol, litCol, diffBand * vis);

                    // Деликатные тёплые мини-тени (не перетемняют!)
                    col = lerp(col * float3(0.76, 0.54, 0.50), col, smoothstep(0.10, 0.72, microAO));
                    col = lerp(col, col * float3(0.78, 0.56, 0.52), bottomAO * 0.34);

                    float3 hDir = SafeNormalize(v + lightDir);
                    float gloss = SoftBand(saturate(dot(bn, hDir)), 0.90, 0.045) * diffBand * vis;
                    col += gloss * float3(1.0, 0.95, 0.86) * lerp(0.24, 0.38, goldZone) * (1.0 - dryBread * 0.60);

                    float rim = SoftBand(1.0 - saturate(dot(bn, v)), 0.64, 0.14);
                    col += rim * float3(1.0, 0.92, 0.76) * 0.24 * diffBand;
                }

                return half4(MixFog(col, i.fog), 1.0);
            }
            ENDHLSL
        }

        // Тёплый тонкий контур (включается только если _OutlineWidth > 0)
        Pass
        {
            Name "WarmOutline"
            Tags { "LightMode"="SRPDefaultUnlit" }
            Cull Front
            ZWrite On

            HLSLPROGRAM
            #pragma vertex vertOut
            #pragma fragment fragOut
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _StyleMode;
                float _OutlineWidth;
                half4 _OutlineColor;
            CBUFFER_END

            struct V { float4 p : POSITION; float3 n : NORMAL; };
            struct I { float4 p : SV_POSITION; half fog : TEXCOORD0; };

            I vertOut(V v)
            {
                I o;
                float3 wp = TransformObjectToWorld(v.p.xyz);
                float3 wn = normalize(TransformObjectToWorldNormal(v.n));
                wp += wn * _OutlineWidth;
                o.p = TransformWorldToHClip(wp);
                o.fog = ComputeFogFactor(o.p.z);
                return o;
            }

            half4 fragOut(I i) : SV_Target
            {
                if (_OutlineWidth <= 0.0001) discard;
                return half4(MixFog(_OutlineColor.rgb, i.fog), 1.0);
            }
            ENDHLSL
        }

        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
}
