Shader "CatCooks/Food/Cutlet prep"
{
    Properties
    {
        _Paint("Paint",2D)="white"{}
        _Beef("Beef",2D)="white"{}
        _Pork("Pork",2D)="white"{}
        _BreadPaint("Bread mass",2D)="white"{}
        _OnionPaint("Grated onion",2D)="white"{}
        _MixExtras("Onion, salt, pepper",Vector)=(0,0,0,0)
        _SurfaceResponse("Highlight, width, backlight, creases",Vector)=(.90,.065,0,1)
        _CutletFood("Ingredient palette",Float)=0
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
            TEXTURE2D(_Beef); TEXTURE2D(_Pork); TEXTURE2D(_BreadPaint); TEXTURE2D(_OnionPaint);
            CBUFFER_START(UnityPerMaterial)
                half4 _SurfaceResponse, _MixExtras;
                half _CutletFood, _Gloss, _Fold, _PorkShare, _BreadShare, _WetCrumb;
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
                half4 brush=SAMPLE_TEXTURE2D(_Paint,sampler_Paint,uv); half3 paint=brush.rgb;
                if(_Fold<.998)
                {
                    float2 w=uv+.04*sin(uv.yx*12+_Fold*5);
                    half band=.5+.5*sin(w.x*7+w.y*3+1.4*sin(w.y*8));
                    half pork=_PorkShare>=.999 ? 1 : smoothstep(1-_PorkShare-.03,1-_PorkShare+.03,band)*step(.001,_PorkShare);
                    half4 raw=lerp(SAMPLE_TEXTURE2D(_Beef,sampler_Paint,w),SAMPLE_TEXTURE2D(_Pork,sampler_Paint,w),pork);
                    float breadMask=.5+.5*cos(w.y*11-w.x*4+.8*sin(w.x*7));
                    half4 bread=SAMPLE_TEXTURE2D(_BreadPaint,sampler_Paint,w);
                    breadMask += (bread.a-.5)*.32;
                    raw=lerp(raw,bread,smoothstep(.93-_BreadShare,1.01-_BreadShare,breadMask)*step(.001,_BreadShare));
                    half4 onion=SAMPLE_TEXTURE2D(_OnionPaint,sampler_Paint,w);
                    half patchTone=.5+.5*sin(w.y*19+w.x*13+2*sin(12*w.x));
                    half onionMask=smoothstep(.86,1.04,patchTone+.42*(onion.a-.5));
                    raw=lerp(raw,onion,onionMask*saturate(_MixExtras.x*8));
                    // Specks follow the fold in UV space. Keep the final texture continuous.
                    float2 grainUV=w*24;
                    float2 cell=floor(grainUV);
                    float pick=frac(52.982*frac(dot(cell,float2(.06711,.00584))));
                    float aa=max(.02,length(fwidth(grainUV))*.4);
                    float dotMask=(1-smoothstep(.145-aa,.145+aa,length(frac(grainUV)-.5)))*(1-smoothstep(.18,.5,aa));
                    half salt=1-step(saturate(_MixExtras.y*5)*.38,pick);
                    half pepper=1-step(saturate(_MixExtras.z*6)*.43,1-pick);
                    raw.rgb=lerp(raw.rgb,half3(1,.95,.81),salt*dotMask);
                    raw.rgb=lerp(raw.rgb,half3(.074,.033,.021),pepper*dotMask);
                    brush=lerp(raw,brush,smoothstep(0,1,_Fold));
                    paint=brush.rgb;
                }
                // Preserve the painted curls and the recipe's changing meat ratio.
                half style = saturate(_CutletFood);
                half ridge = lerp(.5,brush.a,style);

                half3 n=SafeNormalize(i.n),v=GetWorldSpaceNormalizeViewDir(i.pos);
                // Wrapped light on the ridges. Keep valley shadows warm, without a wet rim on dry grains.
                half pocket = 1-smoothstep(.15,.43,ridge);
                paint *= lerp(half3(1,1,1),half3(.84,.72,.67),saturate(pocket*style*_SurfaceResponse.w));
                paint = lerp(paint,half3(1,.82,.59),smoothstep(.64,.86,ridge)*style*.085);
                Light l=GetMainLight(TransformWorldToShadowCoord(i.pos));
                half facing=dot(n,l.direction)*.38+dot(n,normalize(half3(-.45,.8,.35)))*.36+.34;
                half band1=smoothstep(.16,.38,facing);
                half band2=smoothstep(.64,.84,facing);
                half3 shadeTint=lerp(half3(.58,.46,.52),half3(1.03,1.0,0.97),band1);
                half3 color=paint*shadeTint;
                color=lerp(color,min(color*1.09+half3(.022,.014,.006),1),band2*.33);
                color*=lerp(.80,1,l.shadowAttenuation);
                color=lerp(color,color*half3(.88,.79,.65),_WetCrumb*.54);
                half fresnel=pow(1-saturate(dot(n,v)),3.0);
                half3 rimCol=lerp(half3(1,.88,.76),half3(1,.95,.88),_WetCrumb);
                color+=rimCol*fresnel*(.14+.10*_Gloss)*band1*(1-.74*style);
                half edge = 1-smoothstep(.15,.27,saturate(dot(n,v)));
                color=lerp(color,half3(.20,.06,.034),edge*.24*style);
                half spec=dot(n,SafeNormalize(v+l.direction));
                half shine=smoothstep(_SurfaceResponse.x,_SurfaceResponse.x+_SurfaceResponse.y,spec)*(_Gloss+.18*_WetCrumb);
                // Opaque, thin-looking edges. No alpha cutout on tiny grated pieces.
                half transmitted=saturate(.45-dot(n,l.direction))*(.25+.75*fresnel);
                color=lerp(color,half3(1,.96,.72),transmitted*_SurfaceResponse.z*style*l.shadowAttenuation);
                return half4(MixFog(lerp(color,half3(1,.94,.84),shine*.60*lerp(.75,.16+.84*smoothstep(.37,.69,ridge),style)*l.shadowAttenuation),i.fog),1);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
    }
}
