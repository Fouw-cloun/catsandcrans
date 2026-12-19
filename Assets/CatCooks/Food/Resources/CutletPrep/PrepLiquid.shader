Shader "CatCooks/Food/Milk and sunflower oil"
{
    Properties
    {
        [HideInInspector] _SampleRadius("Preview radius",Float)=0
        _Paint("Flow mask",2D)="gray"{}
        _Oil("Oil",Float)=0
        _Agitation("Motion",Float)=0
    }
    SubShader
    {
        Tags {"RenderPipeline"="UniversalPipeline" "RenderType"="Opaque"}
        Pass
        {
            Tags {"LightMode"="UniversalForwardOnly"}
            Cull Off
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Scripts/NewCookingSystem/KitchenLiquidInk.hlsl"
            TEXTURE2D(_Paint); SAMPLER(sampler_Paint);
            CBUFFER_START(UnityPerMaterial)
                float _SampleRadius;
                half _Oil,_Agitation;
                float4 _Rings[4];
            CBUFFER_END
            struct Vertex {float4 p:POSITION;float3 n:NORMAL; float2 radial:TEXCOORD0;};
            struct Surface {float4 clip:SV_POSITION;float3 pos:TEXCOORD0;float2 local:TEXCOORD1;half3 n:TEXCOORD2;half fog:TEXCOORD3; float radius:TEXCOORD4;};
            Surface vert(Vertex v)
            {
                Surface o;o.pos=TransformObjectToWorld(v.p.xyz);o.clip=TransformWorldToHClip(o.pos);
                float2 axes=float2(length(unity_ObjectToWorld._m00_m10_m20),length(unity_ObjectToWorld._m02_m12_m22));
                o.local=v.p.xz*axes;o.n=TransformObjectToWorldNormal(v.n);o.radius=_SampleRadius>0 ? length(v.p.xz)/max(.001,_SampleRadius) : saturate(v.radial.x);
                o.fog=ComputeFogFactor(o.clip.z);return o;
            }
            half4 frag(Surface i):SV_Target
            {
                float motion=saturate(_Agitation);
                float t=_Time.y*lerp(.76,.48,_Oil);
                float2 p=i.local;
                float2 grain=SAMPLE_TEXTURE2D(_Paint,sampler_Paint,p*2.3+float2(.021,-.012)*t).rg-.5;
                p+=grain*lerp(.009,.015,_Oil);
                half fres=1-saturate(abs(dot(SafeNormalize(i.n),GetWorldSpaceNormalizeViewDir(i.pos))));
                float ripple=0;
                [unroll] for(int j=0;j<4;j++)
                    ripple=max(ripple,CCImpact(i.pos.xz,_Rings[j],lerp(.29,.185,_Oil),.0038,lerp(.23,.08,_Oil)));
                half3 c;
                if(_Oil>.5) c=CCAmber(p,t,motion,i.radius,fres*fres,ripple);
                else c=CCCreamSurface(p,t,motion,i.radius,fres*fres,ripple);
                return half4(MixFog(c,i.fog),1);
            }
            ENDHLSL
        }
    }
}
