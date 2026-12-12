Shader "CatCooks/Food/PlovBeef"
{
    Properties
    {
        [HideInInspector] _Browning ("Browning", Range(0,1)) = 0
    }

    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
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
                float _Browning;
            CBUFFER_END

            struct Attributes
            {
                float4 position : POSITION;
                float3 normal : NORMAL;
            };

            struct Varyings
            {
                float4 clip : SV_POSITION;
                float3 world : TEXCOORD0;
                float3 normal : TEXCOORD1;
                float3 local : TEXCOORD2;
                half fog : TEXCOORD3;
                float3 localNormal : TEXCOORD4;
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                VertexPositionInputs pos = GetVertexPositionInputs(v.position.xyz);
                o.clip = pos.positionCS;
                o.world = pos.positionWS;
                o.normal = TransformObjectToWorldNormal(v.normal);
                o.local = v.position.xyz;
                o.fog = ComputeFogFactor(o.clip.z);
                o.localNormal = v.normal;
                return o;
            }

            float Hash(float3 v)
            {
                v = frac(v * float3(.1031, .11369, .13787));
                v += dot(v, v.yxz + 19.19);
                return frac((v.x + v.y) * v.z);
            }

            float Grain(float3 p)
            {
                float3 cell = floor(p);
                float3 f = frac(p);
                f = f * f * (3 - 2 * f);
                float lower = lerp(lerp(Hash(cell), Hash(cell + float3(1,0,0)), f.x),
                    lerp(Hash(cell + float3(0,1,0)), Hash(cell + float3(1,1,0)), f.x), f.y);
                float upper = lerp(lerp(Hash(cell + float3(0,0,1)), Hash(cell + float3(1,0,1)), f.x),
                    lerp(Hash(cell + float3(0,1,1)), Hash(cell + float3(1,1,1)), f.x), f.y);
                return lerp(lower, upper, f.z);
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float3 p = i.local;
                float coarse = Grain(p * 7.8 + float3(8.3, 2.4, 6.7));
                float fiberNoise = Grain(p * float3(6,29,19) + float3(4.2,8.1,11.5));
                float stretch = p.y * 27 + p.z * 12 + p.x * 6 + coarse * 3.0;
                float thread = 1 - smoothstep(.03,.19 + min(.18,fwidth(stretch)),abs(frac(stretch) - .5));
                half upper = smoothstep(.05,.78,normalize(i.localNormal).y);
                half cook = smoothstep(.04, .90, _Browning);
                half crust = smoothstep(.36,.65,coarse * .82 + fiberNoise * .18 + upper * .12);
                half3 raw = lerp(half3(.38,.053,.039), half3(.70,.213,.153), saturate(coarse + upper * .21));
                half3 sear = lerp(half3(.25,.075,.031), half3(.66,.255,.094), crust);
                sear = lerp(sear, half3(.77,.344,.142), upper * smoothstep(.45,.70,coarse) * .55);
                half3 color = lerp(raw, sear, cook);
                half streak = thread * smoothstep(.48,.71,fiberNoise) * smoothstep(.32,.59,coarse);
                color *= 1 - .21 * thread * smoothstep(.47,.66,1 - fiberNoise);
                color = lerp(color, lerp(half3(.84,.48,.37), half3(.88,.50,.22), cook), streak * .47);

                half3 normal = normalize(i.normal);
                half3 view = GetWorldSpaceNormalizeViewDir(i.world);
                Light sun = GetMainLight();
                half diffuse = saturate(dot(normal, sun.direction));
                half specular = pow(saturate(dot(normal, SafeNormalize(view + sun.direction))), 39);
                half rim = pow(1 - saturate(dot(normal, view)), 3.4);
                half lighting = .66 + .17 * smoothstep(.18,.35,diffuse) + .20 * smoothstep(.54,.72,diffuse);
                half3 lit = color * lighting;
                lit += half3(1,.72,.43) * (specular * (.10 + crust * .15) + rim * (.031 + upper * .058));
                return half4(MixFog(lit, i.fog), 1);
            }
            ENDHLSL
        }
    }
}
