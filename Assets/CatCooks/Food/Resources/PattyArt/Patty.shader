Shader "CatCooks/Food/Patty crust"
{
    Properties { _StageAtlas("Painted stages",2D)="white"{} }
    SubShader
    {
        Tags {"RenderPipeline"="UniversalPipeline" "RenderType"="Opaque"}
        Pass
        {
            Tags {"LightMode"="UniversalForwardOnly"}
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            TEXTURE2D(_StageAtlas); SAMPLER(sampler_StageAtlas);
            struct V {float4 p:POSITION;float3 n:NORMAL;float2 uv:TEXCOORD0;half4 state:COLOR;float2 side:TEXCOORD1;};
            struct I {float4 p:SV_POSITION;float3 world:TEXCOORD0;half3 n:TEXCOORD1;float2 uv:TEXCOORD2;half3 state:TEXCOORD3;half fog:TEXCOORD4;half3 localNormal:TEXCOORD5;float height:TEXCOORD6;};
            I vert(V v)
            {
                I o;o.world=TransformObjectToWorld(v.p.xyz);o.p=TransformWorldToHClip(o.world);
                o.n=TransformObjectToWorldNormal(v.n);o.uv=v.uv;o.state=v.state.rgb;o.localNormal=v.n;o.height=v.side.x;o.fog=ComputeFogFactor(o.p.z);return o;
            }
            half3 tile(float index,float2 uv)
            {
                float2 cell=float2(fmod(index,4),1-floor(index/4));
                return SAMPLE_TEXTURE2D(_StageAtlas,sampler_StageAtlas,(cell+.018+.964*uv)/float2(4,2)).rgb;
            }
            half3 crust(float index,float2 topUV,float2 sideUV,half edge)
            {
                return lerp(tile(index,topUV),tile(index,sideUV),edge);
            }
            half4 frag(I i):SV_Target
            {
                float2 uv=i.uv;
                half3 axes=abs(normalize(i.localNormal));
                float2 sideUV=float2(axes.x>axes.z ? uv.y : uv.x,i.height);
                half edge=smoothstep(.15,.80,max(axes.x,axes.z)-axes.y+.24);half coat=i.state.y,f=i.state.z*2;
                half3 raw=lerp(crust(0,uv,sideUV,edge),crust(1,uv,sideUV,edge),i.state.x);
                half3 bread=crust(2,uv,sideUV,edge);
                half3 base=lerp(raw,bread,coat);
                half3 seared=lerp(raw*half3(.63,.38,.25)+half3(.13,.053,.013),crust(3,uv,sideUV,edge),coat);
                base=lerp(base,seared,smoothstep(.12,.8,f));
                base=lerp(base,crust(4,uv,sideUV,edge),smoothstep(1.25,1.48,f));
                base=lerp(base,crust(5,uv,sideUV,edge),smoothstep(1.48,1.60,f));
                half3 n=normalize(i.n),v=GetWorldSpaceNormalizeViewDir(i.world);
                // Микрорельеф корочки и хлопьев сухарей для живого аппетитного блеска
                half luma=dot(base,half3(.299,.587,.114));
                half3 dpdx=ddx(i.world),dpdy=ddy(i.world);
                half3 bump=normalize(n-(dpdx*ddx(luma)+dpdy*ddy(luma))*6.0);
                n=normalize(lerp(n,bump,.50));
                Light l=GetMainLight(TransformWorldToShadowCoord(i.world));
                half facing=.46+.34*dot(n,l.direction)+.22*dot(n,normalize(half3(-.50,.8,.3)));
                half band=smoothstep(.26,.42,facing);
                half hiBand=smoothstep(.72,.90,facing);
                half3 c=base*lerp(half3(.52,.44,.48),half3(1.05,1.01,.96),band)*lerp(.78,1,l.shadowAttenuation);
                c=lerp(c,min(c*1.12+half3(.04,.025,.01),1),hiBand*.35);
                half goldZone=smoothstep(.35,.75,f)*(1-smoothstep(1.22,1.52,f));
                half fresnel=pow(1-saturate(dot(n,v)),3.1);
                half3 rimCol=lerp(half3(1,.82,.72),half3(1,.78,.38),goldZone)*(1-smoothstep(1.42,1.62,f)*.8);
                c+=rimCol*fresnel*(.16+.14*goldZone)*band;
                half gleam=smoothstep(.895,.96,dot(n,SafeNormalize(v+l.direction)))*smoothstep(.28,.65,f)*(1-smoothstep(1.20,1.52,f));
                return half4(MixFog(lerp(c,half3(1,.84,.52),gleam*.38),i.fog),1);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
}
