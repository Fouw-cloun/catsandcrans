Shader "CatCooks/Food/Clear Water"
{
    Properties
    {
        [HideInInspector] _SampleRadius("Preview radius",Float)=0
        _Paint("Water currents", 2D) = "gray" {}
        _DrinkColor("Water tint", Color) = (.15,.58,.67,1)
        _Agitation("Agitation", Range(0,1)) = 0
    }

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull Off
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            #include "Assets/Scripts/NewCookingSystem/KitchenLiquidInk.hlsl"
            TEXTURE2D(_Paint); SAMPLER(sampler_Paint);
            CBUFFER_START(UnityPerMaterial)
                float _SampleRadius;
                half4 _DrinkColor;
                float _Agitation;
                float4 _Rings[4];
            CBUFFER_END

            struct Attributes { float4 position : POSITION; float3 normal : NORMAL; float2 radial:TEXCOORD0; };
            struct Varyings
            {
                float4 clip : SV_POSITION;
                float3 world : TEXCOORD0;
                half3 normal : TEXCOORD1;
                float2 local : TEXCOORD2;
                half fog : TEXCOORD3; float radius:TEXCOORD4;
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.world = TransformObjectToWorld(v.position.xyz);
                o.clip = TransformWorldToHClip(o.world);
                o.normal = TransformObjectToWorldNormal(v.normal);
                o.local = v.position.xz * float2(length(unity_ObjectToWorld._m00_m10_m20),
                                               length(unity_ObjectToWorld._m02_m12_m22));
                o.radius=_SampleRadius>0 ? length(v.position.xz)/max(.001,_SampleRadius) : saturate(v.radial.x);
                o.fog = ComputeFogFactor(o.clip.z);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float motion=saturate(_Agitation);
                float t=_Time.y;
                float2 p=i.local;
                float2 flow=SAMPLE_TEXTURE2D(_Paint,sampler_Paint,p*1.67+float2(.026,-.019)*t).rg-.5;
                float2 q=p+flow*.023;
                q+=float2(sin(p.y*32+t*1.31),cos(p.x*27-t*1.62))*(.006+.012*motion);
                float w=sin(32*q.y+1.3*sin(q.x*22+t*.83)-t*.91)+.64*cos(q.x*37-q.y*18+t*.67);
                float aa=clamp(fwidth(w),.035,.42);
                half shelf=smoothstep(-.22-aa,-.22+aa,w);
                half light=smoothstep(.98-aa,.98+aa,w);
                half grazing=1-saturate(abs(dot(SafeNormalize(i.normal),GetWorldSpaceNormalizeViewDir(i.world))));
                half rim=smoothstep(.81,.98,i.radius);
                half3 deep=lerp(half3(.022,.26,.42),_DrinkColor.rgb,.32);
                half3 color=lerp(deep,half3(.075,.55,.69),shelf);
                color=lerp(color,half3(.31,.84,.87),.68*light+.27*rim);
                float ripple=0;
                [unroll] for(int j=0;j<4;j++)
                    ripple=max(ripple,CCImpact(i.world.xz,_Rings[j],.39,.0027,.56));
                float strokes=CCReflection(q,t*1.36,.0042);
                float crest=CCStroke((w-.94)*.021,.0013)*smoothstep(.01,.08,-q.x);
                float border=smoothstep(.942,.987,i.radius)*(.32+.55*shelf);
                half shine=saturate(strokes+.67*crest+border+grazing*grazing*.34+ripple);
                color=lerp(color,half3(.87,1,1),shine);
                half alpha=saturate(.48+.09*shelf+.12*rim+.44*shine);
                return half4(MixFog(color,i.fog),alpha);
            }
            ENDHLSL
        }
    }
}
