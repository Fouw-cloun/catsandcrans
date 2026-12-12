Shader "CatCooks/Food/SuissaSurface"
{
    Properties
    {
        [HideInInspector] _Agitation ("Agitation", Range(0, 1)) = 0
        [HideInInspector] _SuissaScale ("Detail scale", Float) = 1
        [HideInInspector] _SuissaTone ("Oxidized lime", Range(0, 1)) = 0
    }

    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "SuissaForward"
            Tags { "LightMode"="UniversalForwardOnly" }
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Agitation;
                float _SuissaScale;
                float _SuissaTone;
            CBUFFER_END

            struct Attributes
            {
                float4 position : POSITION;
                float3 normal : NORMAL;
                float2 surface : TEXCOORD0;
            };

            struct Varyings
            {
                float4 clip : SV_POSITION;
                float3 world : TEXCOORD0;
                float3 normal : TEXCOORD1;
                float2 local : TEXCOORD2;
                half2 rimAndFog : TEXCOORD3;
                float4 shadow : TEXCOORD4;
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                VertexPositionInputs pos = GetVertexPositionInputs(v.position.xyz);
                o.clip = pos.positionCS;
                o.world = pos.positionWS;
                o.normal = TransformObjectToWorldNormal(v.normal);
                float3x3 objectToWorld = (float3x3)GetObjectToWorldMatrix();
                float2 axisScale = float2(length(mul(objectToWorld, float3(1, 0, 0))),
                    length(mul(objectToWorld, float3(0, 0, 1))));
                // Use local metres so the detail follows the vessel and keeps its proportions.
                o.local = v.position.xz * axisScale * _SuissaScale;
                o.rimAndFog = half2(v.surface.x, ComputeFogFactor(o.clip.z));
                o.shadow = GetShadowCoord(pos);
                return o;
            }

            float HashCell(float2 p)
            {
                float3 seed = frac(float3(p.xyx) * float3(.1031, .11369, .13787));
                seed += dot(seed, seed.yzx + 19.19);
                return frac((seed.x + seed.y) * seed.z);
            }

            float SoftPulp(float2 p)
            {
                float2 cell = floor(p);
                float2 u = frac(p);
                u = u * u * (3 - 2 * u);
                return lerp(lerp(HashCell(cell), HashCell(cell + float2(1, 0)), u.x),
                    lerp(HashCell(cell + float2(0, 1)), HashCell(cell + 1), u.x), u.y);
            }

            float Flecks(float2 p)
            {
                float2 cell = floor(p);
                float seed = HashCell(cell + 8.53);
                float2 center = .25 + .5 * float2(seed, HashCell(cell + 45.81));
                float2 delta = frac(p) - center;
                float size = lerp(.023, .11, seed);
                float aa = max(.005, length(fwidth(p)) * .70);
                float small = 1 - smoothstep(size - aa, size + aa, length(delta * float2(1, 1.4)));
                return small * step(.84, seed) * (1 - smoothstep(.08, .33, aa));
            }

            float2 Foam(float2 p, float edge, float motion)
            {
                float2 cell = floor(p);
                float shape = HashCell(cell + 71.35);
                float2 center = .25 + .5 * float2(HashCell(cell - 16.3), HashCell(cell + 7.24));
                float2 delta = frac(p) - center;
                float distanceToCenter = length(delta);
                float size = lerp(.065, .19, shape);
                float aa = max(.005, length(fwidth(p)) * .56);
                float area = 1 - smoothstep(size - aa, size + aa, distanceToCenter);
                float rim = 1 - smoothstep(.022 - aa, .022 + aa, abs(distanceToCenter - size));
                float highlight = .42 + .58 * smoothstep(-.05, .13, -dot(delta, float2(.56, .83)));
                float coverage = step(lerp(.96 - motion * .13, .52, edge), shape) * (1 - smoothstep(.09, .29, aa));
                return float2(area, rim * highlight) * coverage;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float2 p = i.local;
                float t = _Time.y;
                float motion = saturate(_Agitation);
                float edge = smoothstep(.72, 1, i.rimAndFog.x);
                float wavesX = sin(dot(p, float2(4.0, 1.6)) - t * .63);
                float wavesZ = cos(dot(p, float2(-1.5, 3.0)) + t * .51);
                float2 drift = float2(wavesX, wavesZ) * (.023 + motion * .025);
                float2 flow = p + drift;
                float cloud = SoftPulp(flow * 2.8 + 5.2) * .68 + SoftPulp(flow * 7.4 - 2.3) * .32;
                float swirl = smoothstep(.51, .79, cloud) * (1 - edge * .45);
                float specks = Flecks(flow * 23.0 + 1.7);

                half3 lime = lerp(half3(.34, .54, .12), half3(.61, .74, .29), smoothstep(.22, .77, cloud));
                lime = lerp(lime, half3(.84, .89, .54), swirl * .55);
                lime = lerp(lime, half3(.16, .34, .055), specks * .72);
                half3 muted = lerp(half3(.40, .40, .13), half3(.67, .64, .30), cloud);
                lime = lerp(lime, muted, _SuissaTone * .84);
                lime *= 1 - edge * .16;

                float3 normal = normalize(i.normal + float3(wavesX, 0, wavesZ) * (.027 + motion * .032));
                float3 view = GetWorldSpaceNormalizeViewDir(i.world);
                Light sun = GetMainLight(i.shadow);
                half lightFacing = saturate(dot(normal, sun.direction));
                half shadow = sun.shadowAttenuation;
                half3 lit = max(SampleSH(normal) * .42, half3(.42, .47, .39)) +
                    sun.color * (lightFacing * shadow * .49);
                half glint = saturate(dot(normal, SafeNormalize(view + sun.direction)));
                half grazing = pow(1 - saturate(dot(normal, view)), 3);
                half gleam = (.075 * pow(glint, 14) + .27 * pow(glint, 90)) * shadow;

                float foamEdge = smoothstep(.84, 1, i.rimAndFog.x) * (.45 + .55 * cloud);
                float foamSkirt = foamEdge * smoothstep(.48, .82, cloud) * .58;
                float2 bubbles = Foam(flow * 16.5 - float2(t * .028, 0), foamEdge, motion);
                half3 color = lime * lit + sun.color * gleam + half3(.13, .20, .09) * grazing;
                color = lerp(color, half3(.80, .89, .56) * lit, saturate(bubbles.x * .27 + foamSkirt));
                color += half3(.82, .91, .61) * (bubbles.y * .37 + foamEdge * grazing * .15);
                return half4(MixFog(color, i.rimAndFog.y), 1);
            }
            ENDHLSL
        }

        UsePass "Universal Render Pipeline/Lit/DepthOnly"
    }
}
