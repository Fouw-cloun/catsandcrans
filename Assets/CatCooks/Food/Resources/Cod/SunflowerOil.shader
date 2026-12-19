Shader "CatCooks/Food/SunflowerOil"
{
    Properties
    {
        [HideInInspector] _Agitation ("Surface motion", Float) = 0
        [HideInInspector] _OilContamination ("Oil impurities", Range(0, 1)) = 0
    }
    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            ZWrite On
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            #include "Assets/Scripts/NewCookingSystem/KitchenLiquidInk.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _Rings[4];
                float _Agitation;
                float _OilContamination;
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
                float3x3 objectToWorld = (float3x3)GetObjectToWorldMatrix();
                o.local = v.position.xz * float2(length(mul(objectToWorld, float3(1,0,0))),
                    length(mul(objectToWorld, float3(0,0,1))));
                o.rimAndFog = half2(v.surface.x, ComputeFogFactor(o.clip.z));
                return o;
            }

            float OilCell(float2 cell)
            {
                float3 seed = frac(float3(cell.xyx) * float3(.1031,.1030,.0973));
                seed += dot(seed, seed.yzx + 33.33);
                return frac((seed.x + seed.y) * seed.z);
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float2 p = i.local;
                float t = _Time.y;
                float motion = saturate(_Agitation);
                float swell = sin(dot(p, float2(1.7, .78)) - t * .46 + .6 * sin(p.y * 1.2));
                float drift = sin(dot(p, float2(-.84, 1.32)) + t * .34 + .8 * cos(p.x * .75));
                half edge = smoothstep(.72, 1, i.rimAndFog.x);
                half3 normal = normalize(i.normal + half3(swell, 0, drift) * (.050 + motion * .055));
                half3 view = GetWorldSpaceNormalizeViewDir(i.world);
                half grazing = pow(1 - saturate(dot(normal, view)), 3);

                float impact=0;
                [unroll] for(int j=0;j<4;j++)
                    impact=max(impact,CCImpact(i.world.xz,_Rings[j],.185,.0038,.08));
                half3 oil=CCAmber(p,t*.48,motion,i.rimAndFog.x,grazing,impact);
                Light sun = GetMainLight();
                half lit = saturate(dot(normal, sun.direction));
                half glint = saturate(dot(normal, SafeNormalize(view + sun.direction)));
                half reflection = .065 * pow(glint, 13) + .21 * smoothstep(.967,.995,glint);
                half lip = smoothstep(.955, .99, i.rimAndFog.x) * (.08 + .08 * grazing);
                half3 color = oil * (.72 + .28 * lit) + half3(1,.83,.47) * (reflection + grazing * .12 + lip);
                if (_OilContamination > 0.001)
                {
                    float2 flow = p + float2(swell, drift) * (.09 + motion * .06);
                    half cloud = smoothstep(-.30, .68, sin(dot(flow, float2(2.2,-1.7))) * .66 +
                        sin(dot(flow, float2(.89,3.8)) + drift) * .34);
                    half3 haze = lerp(half3(.34,.145,.041), half3(.68,.42,.18), cloud);
                    color = lerp(color, haze * (.79 + lit * .21) + half3(1,.82,.59) * reflection * .43,
                        saturate(_OilContamination * (.85 + .25 * cloud)));
                    float2 patch = flow * 10.2;
                    float2 cell = floor(patch);
                    float grain = OilCell(cell);
                    float2 localCrumb = frac(patch) - float2(lerp(.30,.70,grain), lerp(.28,.69,OilCell(cell + 9.7)));
                    float size = lerp(.023,.12, grain);
                    float aa = max(.005, length(fwidth(patch)) * .7);
                    half crumb = (1 - smoothstep(size - aa, size + aa, length(localCrumb))) *
                        step(.70 - _OilContamination * .18, grain) * (1 - smoothstep(.22,.62,aa));
                    color = lerp(color, lerp(half3(.26,.11,.027),half3(.81,.59,.31),grain), crumb * .78);
                    color += half3(.18,.12,.064) * edge * cloud * _OilContamination * .37;
                }
                return half4(MixFog(color, i.rimAndFog.y), 1);
            }
            ENDHLSL
        }
    }
}
