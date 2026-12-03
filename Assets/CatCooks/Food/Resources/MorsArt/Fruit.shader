Shader "CatCooks/Food/Mors Fruit"
{
    Properties
    {
        _Paint("Paint",2D)="white"{}
        _Gloss("Gloss",Range(0,1))=.6
        _Sugar("Crystal",Float)=0
        _ConeTile("Projected atlas tile",Float)=-1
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
            CBUFFER_START(UnityPerMaterial)
                half _Gloss, _Sugar, _ConeTile;
            CBUFFER_END
            struct V {float4 p:POSITION; float3 n:NORMAL; float2 uv:TEXCOORD0;};
            struct I {float4 clip:SV_POSITION; float3 world:TEXCOORD0; half3 n:TEXCOORD1; float2 uv:TEXCOORD2; half fog:TEXCOORD3;};
            I vert(V v)
            {
                I i; i.world=TransformObjectToWorld(v.p.xyz); i.clip=TransformWorldToHClip(i.world);
                i.n=TransformObjectToWorldNormal(v.n); i.uv=v.uv; i.fog=ComputeFogFactor(i.clip.z); return i;
            }
            half4 frag(I i):SV_Target
            {
                float2 uv=i.uv;
                if (_ConeTile>=0) uv=(float2(fmod(_ConeTile,4),floor(_ConeTile/4))+.04+.92*frac(uv*.85))/float2(4,2);
                half3 paint=SAMPLE_TEXTURE2D(_Paint,sampler_Paint,uv).rgb;
                half3 n=normalize(i.n), eye=GetWorldSpaceNormalizeViewDir(i.world);
                Light l=GetMainLight(TransformWorldToShadowCoord(i.world));
                half facing=dot(n,normalize(half3(-.46,.82,.31)))*.37+dot(n,l.direction)*.32+.32;
                half shade=smoothstep(.17,.34,facing), sun=smoothstep(.63,.76,facing);
                half3 color=paint*lerp(half3(.64,.54,.66),half3(1.10,1.02,1.02),shade)*lerp(.85,1,l.shadowAttenuation);
                color+=paint*half3(.12,.10,.09)*sun;
                half s=dot(n,SafeNormalize(eye+l.direction));
                half gloss=smoothstep(.927,.955,s)*_Gloss;
                color=lerp(color,lerp(half3(.98,.55,.54),half3(1,.985,.84),_Sugar),gloss*.68);
                return half4(MixFog(color,i.fog),1);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
    }
}
