Shader "CatCooks/Food/Cutlet prep"
{
    Properties
    {
        _Paint("Paint",2D)="white"{}
        _Beef("Beef",2D)="white"{}
        _Pork("Pork",2D)="white"{}
        _Gloss("Moisture",Range(0,1))=.25
        _Fold("Mixed fraction",Range(0,1))=1
        _PorkShare("Pork fraction",Range(0,1))=0
        _BreadShare("Bread fraction",Range(0,1))=0
        _WetCrumb("Bread wetness",Range(0,1))=0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            TEXTURE2D(_Paint); SAMPLER(sampler_Paint);
            TEXTURE2D(_Beef); TEXTURE2D(_Pork);
            CBUFFER_START(UnityPerMaterial)
                half _Gloss, _Fold, _PorkShare, _BreadShare, _WetCrumb;
            CBUFFER_END
            struct Vertex {float4 p:POSITION;float3 n:NORMAL;float2 uv:TEXCOORD0;};
            struct Surface {float4 clip:SV_POSITION;float3 pos:TEXCOORD0;half3 n:TEXCOORD1;float2 uv:TEXCOORD2;half fog:TEXCOORD3;};
            Surface vert(Vertex v)
            {
                Surface o;o.pos=TransformObjectToWorld(v.p.xyz);o.clip=TransformWorldToHClip(o.pos);
                o.n=TransformObjectToWorldNormal(v.n);o.uv=v.uv;o.fog=ComputeFogFactor(o.clip.z);return o;
            }
            half4 frag(Surface i):SV_Target
            {
                float2 uv=i.uv;
                half3 paint=SAMPLE_TEXTURE2D(_Paint,sampler_Paint,uv).rgb;
                if(_Fold<.998)
                {
                    float2 w=uv+.04*sin(uv.yx*12+_Fold*5);
                    half band=.5+.5*sin(w.x*7+w.y*3+1.4*sin(w.y*8));
                    half pork=smoothstep(1-_PorkShare-.03,1-_PorkShare+.03,band)*step(.001,_PorkShare);
                    half3 raw=lerp(SAMPLE_TEXTURE2D(_Beef,sampler_Paint,w).rgb,SAMPLE_TEXTURE2D(_Pork,sampler_Paint,w).rgb,pork);
                    float breadMask=.5+.5*cos(w.y*11-w.x*4+.8*sin(w.x*7));
                    raw=lerp(raw,half3(.88,.70,.46),smoothstep(.98-_BreadShare,.999-_BreadShare,breadMask)*step(.001,_BreadShare)*.77);
                    paint=lerp(raw,paint,smoothstep(0,1,_Fold));
                }
                half3 n=normalize(i.n),v=GetWorldSpaceNormalizeViewDir(i.pos);
                Light l=GetMainLight(TransformWorldToShadowCoord(i.pos));
                half facing=dot(n,l.direction)*.32+dot(n,normalize(half3(-.45,.8,.35)))*.39+.36;
                half3 color=paint*lerp(half3(.62,.55,.64),half3(1.05,1.02,1),smoothstep(.18,.40,facing));
                color*=lerp(.82,1,l.shadowAttenuation);
                color=lerp(color,color*half3(.88,.79,.65),_WetCrumb*.54);
                half shine=smoothstep(.934,.974,dot(n,SafeNormalize(v+l.direction)))*(_Gloss+.16*_WetCrumb);
                return half4(MixFog(lerp(color,half3(1,.92,.81),shine*.36),i.fog),1);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
    }
}
