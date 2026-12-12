Shader "CatCooks/Food/RenderedFat"
{
    Properties
    {
        [HideInInspector] _Agitation ("Surface motion", Float) = 0
        [HideInInspector] _FatHeat ("Heat", Float) = 0
        [HideInInspector] _BrothStyle ("Broth, cumin, barberry, fat", Vector) = (0,0,0,0)
    }

    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Agitation;
                float _FatHeat;
                float4 _BrothStyle;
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
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                VertexPositionInputs pos = GetVertexPositionInputs(v.position.xyz);
                o.clip = pos.positionCS;
                o.world = pos.positionWS;
                o.normal = TransformObjectToWorldNormal(v.normal);
                float3x3 objectBasis = (float3x3)GetObjectToWorldMatrix();
                o.local = v.position.xz * float2(length(mul(objectBasis, float3(1,0,0))),
                    length(mul(objectBasis, float3(0,0,1))));
                o.rimAndFog = half2(v.surface.x, ComputeFogFactor(o.clip.z));
                return o;
            }

            float CellSeed(float2 tile)
            {
                return frac(sin(dot(tile, float2(29.33, 71.19))) * 4741.71);
            }

            half3 Zirvak(float2 p, float time, float wave, float drift, half shine, half rim)
            {
                float2 flow = p + float2(.025 * sin(p.y * 5.0 + time * .43), .021 * cos(p.x * 6.0 - time * .39));
                half spiced = saturate(_BrothStyle.y * .67 + _BrothStyle.z * .46);
                half3 honey = lerp(half3(.72,.36,.12), half3(.46,.17,.056), spiced);
                half3 amber = lerp(half3(.91,.59,.23), half3(.72,.32,.11), spiced);
                half3 broth = lerp(honey, amber, saturate(.53 + .13 * wave + .11 * drift - .32 * rim));

                float2 oilCell = flow * 4.5;
                float oilSeed = CellSeed(floor(oilCell) + 1.7);
                float2 oval = (frac(oilCell) - float2(.34 + .30 * oilSeed, .53 - .19 * oilSeed)) * float2(.84, 1.17);
                float boundary = length(oval) - lerp(.11,.24,oilSeed);
                half lens = (1 - smoothstep(-.014,.018,boundary)) * step(.67, oilSeed) * _BrothStyle.w;
                half edge = (1 - smoothstep(.005,.032,abs(boundary))) * lens;
                broth = lerp(broth, half3(.94,.56,.16), lens * .44);
                broth += half3(1,.73,.30) * (shine * .14 + edge * .20);

                float2 cuminCell = flow * 17.0;
                float cuminSeed = CellSeed(floor(cuminCell) + 3.6);
                float2 cuminAt = frac(cuminCell) - float2(.35 + .25 * cuminSeed, .56 - .14 * cuminSeed);
                float2 heading = float2(cos(cuminSeed * 6.283), sin(cuminSeed * 6.283));
                float cuminDistance = length(float2(dot(cuminAt, heading), dot(cuminAt, float2(-heading.y, heading.x))) * float2(3.4,8.2));
                float cuminFeather = max(.08, fwidth(cuminDistance));
                half cumin = (1 - smoothstep(.72,.72 + cuminFeather,cuminDistance)) *
                    step(1 - .39 * _BrothStyle.y, cuminSeed) * _BrothStyle.y;
                broth = lerp(broth, half3(.24,.108,.042), cumin * .78);

                float2 berryCell = (flow + .23) * 6.2;
                float berrySeed = CellSeed(floor(berryCell) + 5.1);
                float2 berryAt = frac(berryCell) - float2(.35 + .27 * berrySeed, .63 - .29 * berrySeed);
                float berryDistance = length(berryAt * float2(6.8,11.5));
                half berry = (1 - smoothstep(.78,.78 + max(.08,fwidth(berryDistance)),berryDistance)) *
                    step(1 - .48 * _BrothStyle.z, berrySeed) * smoothstep(0,.32,_BrothStyle.z);
                broth = lerp(broth, lerp(half3(.34,.040,.055), half3(.68,.135,.125), saturate(.51 - berryAt.y * 4)), berry);
                return broth;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float2 p = i.local;
                float t = _Time.y;
                float wave = sin(dot(p, float2(9.4, 6.7)) - t * .85 + .75 * sin(p.y * 6.0));
                float drift = sin(dot(p, float2(-5.3, 10.1)) + t * .63);
                float ripple = .017 + .025 * saturate(_Agitation);
                half3 normal = normalize(i.normal + half3(wave, 0, drift) * ripple);
                half3 view = GetWorldSpaceNormalizeViewDir(i.world);
                Light sun = GetMainLight();
                half facing = saturate(dot(normal, view));
                half fresnel = pow(1 - facing, 3);
                half glint = saturate(dot(normal, SafeNormalize(view + sun.direction)));

                float radial = saturate(i.rimAndFog.x);
                half edge = smoothstep(.70, .97, radial);
                half3 oil = lerp(half3(.66,.34,.075), half3(.91,.57,.19),
                    saturate(.68 + .08 * wave + .06 * drift - .49 * edge));
                half reflection = .14 * pow(glint, 14) + .25 * pow(glint, 59);
                half lip = smoothstep(.83, .96, radial) * (1 - smoothstep(.97, 1, radial)) * .095;

                // A few tiny ripples appear and fade on the hot surface.
                float2 cells = p * 13.0;
                float2 cell = floor(cells);
                float seed = CellSeed(cell);
                float life = frac(t * .86 + seed * 23.0);
                float distanceToCentre = length(frac(cells) - float2(.38 + seed * .23, .42 - seed * .14));
                float ring = 1 - smoothstep(.014, .039, abs(distanceToCentre - lerp(.07, .19, life)));
                half sizzle = ring * _FatHeat * step(.84, seed) * (1 - life) * (1 - edge) * .085;

                half3 tint = oil * (.82 + .18 * saturate(dot(normal, sun.direction)));
                tint += half3(1,.79,.43) * (reflection + fresnel * .16 + lip + sizzle);
                half alpha = (.65 + fresnel * .22) * (1 - smoothstep(.985, 1.0, radial) * .30);
                if (_BrothStyle.x > .5)
                {
                    tint = Zirvak(p, t, wave, drift, pow(glint, 21), edge);
                    tint += half3(1,.75,.43) * (fresnel * .10 + lip * .53 + sizzle * 1.25);
                    alpha = (.80 + fresnel * .12) * (1 - smoothstep(.989,1.0,radial) * .18);
                }
                return half4(MixFog(tint, i.rimAndFog.y), alpha);
            }
            ENDHLSL
        }
    }
}
