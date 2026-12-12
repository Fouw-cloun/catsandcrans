Shader "CatCooks/Food/Mors Drink"
{
    Properties
    {
        _Paint("Flow and foam",2D)="gray"{}
        _DrinkColor("Drink",Color)=(.7,.08,.18,1)
        _Water("Water",Float)=0
        _Pulse("Surface highlights",Float)=.6
        _KvassTone("Amber highlights",Float)=0
        _Agitation("Slosh",Float)=0
        _Src("Source blend",Float)=1
        _Dst("Destination blend",Float)=0
        _DepthWrite("Depth write",Float)=1
        _Stream("Pour stream",Float)=0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull Off
            Blend [_Src] [_Dst]
            ZWrite [_DepthWrite]
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Scripts/NewCookingSystem/KitchenLiquidInk.hlsl"
            TEXTURE2D(_Paint); SAMPLER(sampler_Paint);
            CBUFFER_START(UnityPerMaterial)
                half4 _DrinkColor;
                float4 _Rings[4];
                half _Water,_Pulse,_Agitation,_Stream,_KvassTone;
            CBUFFER_END
            struct V {float4 p:POSITION; float3 n:NORMAL; float2 uv:TEXCOORD0;};
            struct I {float4 clip:SV_POSITION; float3 world:TEXCOORD0; half3 n:TEXCOORD1; float3 pos:TEXCOORD2; half fog:TEXCOORD3; float2 uv:TEXCOORD4;};
            I vert(V v)
            {
                I i; i.world=TransformObjectToWorld(v.p.xyz);i.clip=TransformWorldToHClip(i.world);
                i.n=TransformObjectToWorldNormal(v.n);i.pos=v.p.xyz*float3(length(unity_ObjectToWorld._m00_m10_m20),length(unity_ObjectToWorld._m01_m11_m21),length(unity_ObjectToWorld._m02_m12_m22));
                i.fog=ComputeFogFactor(i.clip.z);i.uv=v.uv; return i;
            }
            half4 frag(I i):SV_Target
            {
                float t=_Time.y;
                float2 p=i.pos.xz;
                if (_Stream>.5) p=float2(i.uv.y*.20,i.uv.x*1.7);
                float2 slide=float2(.031,.018)*t*(.55+_Agitation);
                half3 mask=SAMPLE_TEXTURE2D(_Paint,sampler_Paint,p*1.35+slide).rgb;
                half3 crossFlow=SAMPLE_TEXTURE2D(_Paint,sampler_Paint,p.yx*2.3-slide*.68+mask.b*.065).rgb;
                half band=smoothstep(.45,.64,mask.r*.75+crossFlow.b*.25);
                half gloss=smoothstep(.72,.91,mask.g)*smoothstep(.32,.78,crossFlow.r);
                // Broken window-light reflections stretch over the surface as it sloshes.
                float arc=p.y-(.034*sin(p.x*16+t*.48)+p.x*.18+.035);
                float aa=max(fwidth(arc),.001);
                half arcEdge=1-smoothstep(.0025,.0045+aa,abs(arc));
                half arcEnd=smoothstep(-.105,-.070,p.x)*(1-smoothstep(.030,.089,p.x));
                half brush=arcEnd*arcEdge;
                half ripple=0;
                [unroll] for(int j=0;j<4;j++)
                {
                    float age=_Rings[j].w;
                    float dist=length(i.world.xz-_Rings[j].xz);
                    float width=max(.009,fwidth(dist)*1.24);
                    float rings=1-smoothstep(width,width*2.15,abs(dist-age*.44));
                    ripple=max(ripple,rings*saturate(1-age/1.4)*step(.001,age));
                }
                float2 ink=CCKitchenInk(p*1.4,t*(.55+_Pulse*.65),_Agitation);
                half3 base=_DrinkColor.rgb;
                half3 pigment=lerp(base*half3(.61,.49,.67),base*half3(1.13,.99,1.05),.28+.72*ink.x);
                half rim=pow(1-saturate(abs(dot(normalize(i.n),GetWorldSpaceNormalizeViewDir(i.world)))),2);
                half3 highlight=lerp(half3(1,.68,.72),half3(1,.85,.58),_KvassTone);
                half3 glint=lerp(lerp(base,highlight,.62),half3(.76,.97,1),_Water);
                half flash=ink.y*(.67+.12*_Pulse);
                if (_Stream>.5)
                {
                    float stroke=abs(i.uv.y-.30-.06*sin(15*i.uv.x-4*t));
                    flash=(1-smoothstep(.035,.076+fwidth(stroke),stroke))*smoothstep(-.5,.4,sin(i.uv.x*12-t*5));
                }
                pigment=lerp(pigment,glint,saturate(flash+rim*.22+ripple*.90));
                half alpha=lerp(1,saturate(.49+.17*ink.x+.20*ink.y+.20*rim+.26*ripple),_Water);
                return half4(MixFog(pigment,i.fog),alpha);
            }
            ENDHLSL
        }
    }
}
