Shader "CatCooks/Food/Cutlet Direction Lab"
{
    Properties
    {
        _Mode("0 Bento Velvet, 1 Ghibli Hand-Painted, 2 Overcooked Toy, 3 Cozy Matte+Gloss", Float) = 0
        _BaseColor("Base Color", Color) = (0.88, 0.56, 0.24, 1)
        _EdgeColor("Edge / Rim Toast Color", Color) = (0.62, 0.30, 0.12, 1)
        _ShadowTint("Shadow Tint", Color) = (0.72, 0.46, 0.44, 1)
        _BottomTint("Bottom Contact AO", Color) = (0.56, 0.24, 0.22, 1)
        _Gloss("Gloss Strength", Range(0, 1)) = 0.12
        _GrainScale("Surface Grain Scale", Float) = 24.0
        _GrainStrength("Surface Grain Strength", Range(0, 1)) = 0.25
        _OutlineWidth("Outline Width", Range(0, 0.01)) = 0
        _OutlineColor("Outline Color", Color) = (0.28, 0.14, 0.10, 1)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }

        Pass
        {
            Name "ForwardLit"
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

            CBUFFER_START(UnityPerMaterial)
                float _Mode;
                half4 _BaseColor;
                half4 _EdgeColor;
                half4 _ShadowTint;
                half4 _BottomTint;
                float _Gloss;
                float _GrainScale;
                float _GrainStrength;
                float _OutlineWidth;
                half4 _OutlineColor;
            CBUFFER_END

            struct V
            {
                float4 p : POSITION;
                float3 n : NORMAL;
                half4 col : COLOR;     // rgb = per-vertex baked paint/gradient, a = cavity AO (0..1)
                float2 uv : TEXCOORD0; // x = radial 0(center)..1(edge), y = height 0(bottom)..1(top)
            };

            struct I
            {
                float4 p : SV_POSITION;
                float3 world : TEXCOORD0;
                float3 posOS : TEXCOORD1;
                float3 n : TEXCOORD2;
                half4 col : TEXCOORD3;
                float2 uv : TEXCOORD4;
                half fog : TEXCOORD5;
            };

            I vert(V v)
            {
                I o;
                o.world = TransformObjectToWorld(v.p.xyz);
                o.p = TransformWorldToHClip(o.world);
                o.posOS = v.p.xyz;
                o.n = TransformObjectToWorldNormal(v.n);
                o.col = v.col;
                o.uv = v.uv;
                o.fog = ComputeFogFactor(o.p.z);
                return o;
            }

            float SoftBand(float val, float center, float soft)
            {
                float hw = max(soft, 0.5 * fwidth(val));
                return smoothstep(center - hw, center + hw, val);
            }

            float Hash31(float3 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.yzx + 33.33);
                return frac((p.x + p.y) * p.z);
            }

            float VNoise(float3 p)
            {
                float3 i = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float n000 = Hash31(i + float3(0,0,0));
                float n100 = Hash31(i + float3(1,0,0));
                float n010 = Hash31(i + float3(0,1,0));
                float n110 = Hash31(i + float3(1,1,0));
                float n001 = Hash31(i + float3(0,0,1));
                float n101 = Hash31(i + float3(1,0,1));
                float n011 = Hash31(i + float3(0,1,1));
                float n111 = Hash31(i + float3(1,1,1));
                float nx00 = lerp(n000, n100, f.x);
                float nx10 = lerp(n010, n110, f.x);
                float nx01 = lerp(n001, n101, f.x);
                float nx11 = lerp(n011, n111, f.x);
                return lerp(lerp(nx00, nx10, f.y), lerp(nx01, nx11, f.y), f.z);
            }

            float Fbm(float3 p)
            {
                return VNoise(p) * 0.62 + VNoise(p * 2.15 + 4.7) * 0.38;
            }

            half3 Saturate3(half3 c, half s)
            {
                half l = dot(c, half3(0.299, 0.587, 0.114));
                return max(0, lerp(l.xxx, c, s));
            }

            half4 frag(I i) : SV_Target
            {
                float3 n = normalize(i.n);
                float3 v = GetWorldSpaceNormalizeViewDir(i.world);
                Light mainLight = GetMainLight(TransformWorldToShadowCoord(i.world));
                float3 lDir = mainLight.direction;

                // Портретная окраска по форме: центр светлее, ободок румянее, вершинные цвета уточняют детали!
                float radial = saturate(i.uv.x);
                float height = saturate(i.uv.y);
                float cavity = i.col.a;

                float3 albedo = lerp(_BaseColor.rgb, _EdgeColor.rgb, smoothstep(0.45, 0.98, radial));
                albedo *= i.col.rgb;

                // Органическая 3D-фактура без швов и без растяжения UV!
                float g1 = Fbm(i.posOS * _GrainScale);
                float g2 = VNoise(i.posOS * (_GrainScale * 2.2) + 11.3);
                float grain = lerp(0.5, g1 * 0.65 + g2 * 0.35, _GrainStrength);

                // Микро-нормаль из 3D-зерна (даёт мягкую бархатную/хрустящую рельефность без шума!)
                float3 dpdx = ddx(i.world), dpdy = ddy(i.world);
                float3 grainN = normalize(n - (dpdx * ddx(grain) + dpdy * ddy(grain)) * (3.5 * _GrainStrength));

                float bottomAO = 1.0 - smoothstep(0.05, 0.36, height);
                float vis = lerp(1.0, mainLight.shadowAttenuation, 0.72);
                float3 lightTint = lerp(float3(1, 1, 1), mainLight.color, 0.55);

                float3 c = albedo;

                if (_Mode < 0.5)
                {
                    // ═══ НАПРАВЛЕНИЕ 1: BENTO STORY (бархатная пастель + уютный AO + ноль пластика) ═══
                    float3 bn = normalize(lerp(n, grainN, 0.35));
                    float facing = dot(bn, lDir);
                    float band = SoftBand(facing, 0.25, 0.16);
                    albedo *= lerp(0.92, 1.08, grain);
                    float3 sh = albedo * _ShadowTint.rgb;
                    float3 lit = albedo * lightTint * 1.08;
                    c = lerp(sh, lit, band * vis);
                    // Мягкие мини-тени в рельефе и у контакта с тарелкой
                    c = lerp(c * _BottomTint.rgb, c, smoothstep(0.0, 0.85, cavity));
                    c = lerp(c, c * _BottomTint.rgb, bottomAO * 0.42);
                    // Деликатный тёплый Rim по солнцу, матовый финиш (Gloss почти 0!)
                    float rim = SoftBand(1.0 - saturate(dot(bn, v)), 0.70, 0.12) * smoothstep(-0.2, 0.7, facing) * vis;
                    c += rim * float3(1.0, 0.88, 0.72) * 0.16;
                    if (_Gloss > 0.01)
                    {
                        float spec = SoftBand(saturate(dot(bn, SafeNormalize(v + lDir))), 0.92, 0.04) * band * vis;
                        c += spec * float3(1.0, 0.95, 0.86) * _Gloss;
                    }
                }
                else if (_Mode < 1.5)
                {
                    // ═══ НАПРАВЛЕНИЕ 2: GHIBLI HAND-PAINTED (живописные ступени + SSS + тёплый контур) ═══
                    float3 bn = normalize(lerp(n, grainN, 0.45));
                    // Живописные мазки: чуть квантуем 3D-фактуру, как гуашь
                    float brush = smoothstep(0.28, 0.72, grain);
                    albedo = lerp(albedo * 0.86, albedo * 1.12, brush);
                    float facing = dot(bn, lDir) * 0.85 + 0.15;
                    float b1 = SoftBand(facing, 0.34, 0.06);
                    float b2 = SoftBand(facing, 0.74, 0.09);
                    float3 sh = Saturate3(albedo * _ShadowTint.rgb, 1.24);
                    float3 lit = Saturate3(albedo * lightTint * 1.08, 1.10);
                    c = lerp(sh, lit, b1 * vis);
                    c = lerp(c, min(c * 1.12 + float3(0.04, 0.03, 0.01), 1.0), b2 * vis * 0.45);
                    // Тёплое свечение на границе тени (Ghibli Fake SSS)
                    float sss = exp(-pow((facing - 0.34) * 6.0, 2.0)) * vis;
                    c += float3(0.95, 0.42, 0.14) * sss * 0.18;
                    c = lerp(c * _BottomTint.rgb, c, smoothstep(0.0, 0.80, cavity));
                    c = lerp(c, c * _BottomTint.rgb, bottomAO * 0.45);
                    if (_Gloss > 0.01)
                    {
                        // Графичный мультяшный блик-мазок (только где _Gloss > 0: масло/сок)
                        float spec = SoftBand(saturate(dot(bn, SafeNormalize(v + lDir))), 0.945, 0.012) * b1 * vis;
                        c = lerp(c, float3(1.0, 0.97, 0.88), spec * _Gloss);
                    }
                }
                else if (_Mode < 2.5)
                {
                    // ═══ НАПРАВЛЕНИЕ 3: OVERCOOKED / TOY CLAY (чистые вкусные пятна + 5м читаемость) ═══
                    float facing = dot(n, lDir);
                    float band = SoftBand(facing, 0.22, 0.08);
                    float hi = SoftBand(facing, 0.72, 0.08);
                    float3 clean = Saturate3(albedo * lerp(0.95, 1.06, step(0.52, grain)), 1.16);
                    float3 sh = Saturate3(clean * _ShadowTint.rgb, 1.18);
                    c = lerp(sh, clean * lightTint * 1.10, band * vis);
                    c = lerp(c, min(c * 1.10 + float3(0.05, 0.04, 0.02), 1.0), hi * vis * 0.35);
                    c = lerp(c, c * _BottomTint.rgb, bottomAO * 0.35);
                    float rim = SoftBand(1.0 - saturate(dot(n, v)), 0.66, 0.07) * band * vis;
                    c += rim * float3(1.0, 0.92, 0.72) * 0.24;
                    if (_Gloss > 0.01)
                    {
                        float spec = SoftBand(saturate(dot(n, SafeNormalize(v + lDir))), 0.93, 0.02) * band * vis;
                        c += spec * float3(1.0, 0.98, 0.92) * _Gloss;
                    }
                }
                else
                {
                    // ═══ НАПРАВЛЕНИЕ 4: COZY MATTE + GLOSS ACCENT (мягкий стилизованный объём + глянец соуса) ═══
                    float3 bn = normalize(lerp(n, grainN, 0.55));
                    float facing = dot(bn, lDir) * 0.5 + 0.5;
                    float ramp = smoothstep(0.22, 0.78, facing);
                    albedo *= lerp(0.88, 1.12, grain);
                    float3 sh = Saturate3(albedo * _ShadowTint.rgb, 1.20);
                    float3 lit = albedo * lightTint * 1.10;
                    c = lerp(sh, lit, ramp * vis);
                    c = lerp(c * _BottomTint.rgb, c, smoothstep(0.0, 0.78, cavity));
                    c = lerp(c, c * _BottomTint.rgb, bottomAO * 0.48);
                    float rim = pow(1.0 - saturate(dot(bn, v)), 2.8) * vis;
                    c += rim * float3(1.0, 0.86, 0.64) * 0.20;
                    if (_Gloss > 0.01)
                    {
                        float ndh = saturate(dot(bn, SafeNormalize(v + lDir)));
                        float broad = pow(ndh, 18.0) * 0.35 * _Gloss;
                        float sharp = SoftBand(ndh, 0.96, 0.015) * 0.85 * _Gloss;
                        c += (broad * float3(1.0, 0.90, 0.72) + sharp * float3(1.0, 0.99, 0.95)) * ramp * vis;
                    }
                }

                return half4(MixFog(c, i.fog), 1.0);
            }
            ENDHLSL
        }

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
                float _Mode;
                half4 _BaseColor;
                half4 _EdgeColor;
                half4 _ShadowTint;
                half4 _BottomTint;
                float _Gloss;
                float _GrainScale;
                float _GrainStrength;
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
