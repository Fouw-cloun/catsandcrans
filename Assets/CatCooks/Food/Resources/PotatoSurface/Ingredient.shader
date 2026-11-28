Shader "CatCooks/Food/Potato Ingredients"
{
    Properties { _Kind ("Butter / Salt / Cream", Float) = 0 }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _Kind;
            CBUFFER_END
            struct Input {float4 pos:POSITION; float3 normal:NORMAL; half4 color:COLOR;};
            struct Interpolator {float4 pos:SV_POSITION; float3 world:TEXCOORD0; half3 normal:TEXCOORD1; half4 tint:COLOR; half fog:TEXCOORD2; float3 local:TEXCOORD3;};
            Interpolator vert(Input v)
            {
                Interpolator o;
                o.world=TransformObjectToWorld(v.pos.xyz);
                o.pos=TransformWorldToHClip(o.world);
                o.normal=TransformObjectToWorldNormal(v.normal);
                o.local=v.pos.xyz; o.tint=v.color; o.fog=ComputeFogFactor(o.pos.z);
                return o;
            }
            half4 frag(Interpolator i):SV_Target
            {
                half3 n=normalize(i.normal);
                Light main=GetMainLight(TransformWorldToShadowCoord(i.world));
                half nl=dot(n,main.direction);
                half broad=saturate(dot(n,normalize(half3(-.48,.84,.26)))*.38h+nl*.30h+.30h);
                half shadow=main.shadowAttenuation;
                half3 shade, middle, lit;
                half shine;
                half milkFold=0;
                half3 view=GetWorldSpaceNormalizeViewDir(i.world);
                half spec=saturate(dot(n,SafeNormalize(view+main.direction)));
                if (_Kind < .5)
                {
                    shade=half3(.80,.57,.27); middle=half3(.995,.81,.41); lit=half3(1,.94,.66);
                    shine=smoothstep(.92,.95,spec)*.40h + (1-i.tint.a)*.22h;
                }
                else if (_Kind < 1.5)
                {
                    shade=half3(.66,.70,.80); middle=half3(.875,.90,.94); lit=half3(1,.99,.95);
                    broad+=.19h*(i.tint.b-.7h);
                    shine=.40h*smoothstep(.968,.985,spec);
                }
                else
                {
                    shade=half3(.85,.72,.61); middle=half3(.99,.886,.71); lit=half3(1,.965,.86);
                    // A broken crescent reflection crossing the moving milk surface.
                    float2 p=i.local.xz;
                    float arc=sin(p.x*5.2+1.35*sin(p.y*3.3+_Time.y*.32)+p.y*1.8);
                    half ribbon=smoothstep(.91,.975,arc)*smoothstep(-.12,.58,cos(p.y*4.5-p.x*1.7));
                    float wash=sin(p.x*3.7+1.38*sin(p.y*3.4+_Time.y*.27)+p.y*2.4);
                    milkFold=smoothstep(.46,.94,wash)*(.55h+.45h*smoothstep(-.6,.48,cos(p.y*3.6+p.x)));
                    shine=.54h*ribbon+.42h*smoothstep(.90,.96,spec);
                }
                half3 rgb=lerp(shade,middle,smoothstep(.22,.38,broad));
                rgb=lerp(rgb,lit,smoothstep(.64,.78,broad));
                if (_Kind > 1.5) rgb=lerp(rgb,half3(.97,.823,.65),.52h*milkFold);
                else
                {
                    // Preserve dull and green-tinted vertex patches when the food spoils.
                    half dull=1-smoothstep(.38h,.70h,i.tint.r);
                    rgb=lerp(rgb,saturate(i.tint.rgb),.75h*dull);
                }
                rgb=lerp(rgb,half3(1,1,.97),saturate(shine)*(.62h+.38h*shadow));
                rgb*=lerp(.88h,1.00h,shadow);
                #ifndef UNITY_COLORSPACE_GAMMA
                    rgb=SRGBToLinear(rgb);
                #endif
                return half4(MixFog(rgb,i.fog),1);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
}
