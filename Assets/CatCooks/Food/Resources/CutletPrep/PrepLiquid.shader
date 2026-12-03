Shader "CatCooks/Food/Milk and sunflower oil"
{
    Properties
    {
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
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Scripts/NewCookingSystem/KitchenLiquidInk.hlsl"
            TEXTURE2D(_Paint); SAMPLER(sampler_Paint);
            CBUFFER_START(UnityPerMaterial)
                half _Oil,_Agitation;
                float4 _Rings[4];
            CBUFFER_END
            struct Vertex {float4 p:POSITION;float3 n:NORMAL;};
            struct Surface {float4 clip:SV_POSITION;float3 pos:TEXCOORD0;float2 local:TEXCOORD1;half3 n:TEXCOORD2;half fog:TEXCOORD3;};
            Surface vert(Vertex v)
            {
                Surface o;o.pos=TransformObjectToWorld(v.p.xyz);o.clip=TransformWorldToHClip(o.pos);
                float2 axes=float2(length(unity_ObjectToWorld._m00_m10_m20),length(unity_ObjectToWorld._m02_m12_m22));
                o.local=v.p.xz*axes;o.n=TransformObjectToWorldNormal(v.n);o.fog=ComputeFogFactor(o.clip.z);return o;
            }
            half4 frag(Surface i):SV_Target
            {
                float2 uv=i.local*2.3;
                float phase=_Time.y*(.021+.04*saturate(_Agitation))*lerp(1,.52,_Oil);
                half3 flow=SAMPLE_TEXTURE2D(_Paint,sampler_Paint,uv+float2(phase,-.4*phase)).rgb;
                half3 detail=SAMPLE_TEXTURE2D(_Paint,sampler_Paint,uv.yx*.8+flow.rb*.10-phase).rgb;
                half fres=pow(1-saturate(abs(dot(normalize(i.n),GetWorldSpaceNormalizeViewDir(i.pos)))),2);
                half ripple=0;
                [unroll] for(int j=0;j<4;j++)
                {
                    float age=_Rings[j].w;
                    float d=length(i.pos.xz-_Rings[j].xz)-age*lerp(.47,.26,_Oil);
                    ripple=max(ripple,(1-smoothstep(.005,.010+fwidth(d),abs(d)))*saturate(1-age/1.4)*step(.001,age));
                }
                float2 ink=CCKitchenInk(i.local*1.22,_Time.y*lerp(1,.51,_Oil),_Agitation);
                half3 milk=lerp(half3(.66,.73,.85),half3(.99,.93,.78),.54+.46*ink.x);
                half3 oil=lerp(half3(.50,.21,.019),half3(1,.65,.089),.22+.78*ink.x);
                half3 c=lerp(milk,oil,_Oil);
                half accent=ink.y*lerp(.64,.91,_Oil)+fres*.18+ripple*.84;
                c=lerp(c,lerp(half3(1,1,.97),half3(1,.91,.57),_Oil),saturate(accent));
                return half4(MixFog(c,i.fog),1);
            }
            ENDHLSL
        }
    }
}
