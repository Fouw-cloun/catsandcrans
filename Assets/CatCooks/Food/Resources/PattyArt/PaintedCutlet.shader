Shader "CatCooks/Food/PaintedCutlet"
{
    Properties
    {
        _Fry ("Bottom / top", Vector) = (0,0,0,0)
        _SoftStyle ("Soft light", Range(0,1)) = 0
        _Relief ("Relief mode", Float) = 0
        _Radius ("Sample radius", Float) = 0.138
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
            CBUFFER_START(UnityPerMaterial)
                float4 _Fry;
                float _SoftStyle, _Radius, _Relief;
            CBUFFER_END
            struct Input { float3 pos:POSITION; float3 n:NORMAL; float4 stage:COLOR; };
            struct Data {
                float4 clipPos:SV_POSITION;
                float3 world:TEXCOORD0;
                float3 local:TEXCOORD1;
                half3 n:TEXCOORD2;
                half2 fogCavity:TEXCOORD3;
                half2 state:TEXCOORD4;
            };
            Data vert(Input v)
            {
                Data o;
                o.world = TransformObjectToWorld(v.pos);
                o.clipPos = TransformWorldToHClip(o.world);
                o.local = v.pos / max(0.001, _Radius);
                o.n = TransformObjectToWorldNormal(v.n);
                o.state = v.stage.rg;
                o.fogCavity = half2(ComputeFogFactor(o.clipPos.z), v.stage.a);
                return o;
            }
            float hash21(float2 p)
            {
                float3 a = frac(p.xyx * float3(.1031,.1030,.0973));
                a += dot(a,a.yzx+33.33);
                return frac((a.x+a.y)*a.z);
            }
            float wash(float2 p)
            {
                float2 i=floor(p), f=frac(p);
                f=f*f*(3-2*f);
                return lerp(lerp(hash21(i),hash21(i+float2(1,0)),f.x),
                            lerp(hash21(i+float2(0,1)),hash21(i+1),f.x),f.y);
            }
            float band(float x, float threshold, float softness)
            {
                float w=max(softness, fwidth(x)*.65);
                return smoothstep(threshold-w,threshold+w,x);
            }
            half4 frag(Data i):SV_Target
            {
                float soft=_SoftStyle;
                float3 p=i.local;
                float2 q=float2(p.x+.36*p.z,p.z-.36*p.x)+p.y*float2(.17,.31);
                q*=float2(.86,1.32);
                float grain=wash(q*19.0+7.2);
                float mid=wash(q*6.7+3.5);
                float pigment=.62*wash(q*2.8+float2(4.1,9.3))+.26*mid+.12*grain;
                float toast=band(pigment,.565,.019+.045*soft);
                float dark=band(pigment,.69,.014+.035*soft);
                float crumb=band(.73*grain+.27*mid,.785,.026);
                half3 base=lerp(half3(.83,.302,.059),half3(.95,.454,.113),1-band(pigment,.38,.06));
                base=lerp(base,half3(.49,.121,.032),toast);
                base=lerp(base,half3(.245,.047,.018),dark);
                base=lerp(base,half3(1,.615,.22),crumb*(.69-.27*soft));
                base=lerp(base,half3(.98,.52,.22),soft*.19);
                float3 dome=normalize(float3(p.x,(p.y-.295)*5.3,p.z)+float3(0,.001,0));
                half3 n=SafeNormalize(lerp(TransformObjectToWorldNormal(dome),i.n,.22));
                float fry = lerp(_Fry.x,_Fry.y,i.state.x);
                float coat = saturate(i.state.y);
                float cooked = smoothstep(.12,.80,fry);
                float over = smoothstep(1.25,1.48,fry);
                float burn = smoothstep(1.48,1.60,fry);
                if (_Relief > .5)
                {
                    float h = i.fogCavity.y;
                    float fiber = step(1.5, _Relief);
                    float tip = band(h,.71,.09);
                    float groove = 1-band(h,.24,.09);
                    half3 honey = lerp(half3(1,.55,.14),half3(.82,.28,.085),fiber);
                    base = lerp(base,base*half3(.79,.58,.57),fiber);
                    base = lerp(base,honey,tip*(.62-.29*fiber)*(1-.55*dark));
                    base *= lerp(half3(1,1,1),half3(.73,.56,.49),groove);
                    half3 charred = lerp(half3(.103,.037,.015),half3(.019,.012,.011),band(pigment,.39,.09));
                    charred += half3(.054,.032,.019)*tip*(1-.68*toast);
                    charred *= 1-.36*groove;
                    half3 fried = lerp(base,half3(.86,.344,.078),.12+.16*toast+.09*dark);
                    fried += half3(.038,.027,.012)*tip;
                    half3 bread = lerp(half3(.99,.743,.386),half3(.81,.473,.172),.68*toast+.21*groove);
                    bread = lerp(bread,half3(1,.897,.629),tip*.84);
                    half3 raw = lerp(half3(.88,.241,.185),half3(.58,.102,.083),.46*toast+.42*groove);
                    raw = lerp(raw,half3(1,.467,.345),tip*.48);
                    raw = lerp(raw,half3(1,.72,.526),band(.76*grain+.24*mid,.798,.028)*.73);
                    half3 seared = lerp(fried*half3(.74,.58,.54),fried,coat);
                    base = lerp(lerp(raw,bread,coat),seared,cooked);
                    base = lerp(base,base*half3(.58,.36,.25),over);
                    base = lerp(base,charred,burn);
                    n = SafeNormalize(lerp(n,i.n,.51));
                }
                Light sun=GetMainLight(TransformWorldToShadowCoord(i.world));
                half3 v=GetWorldSpaceNormalizeViewDir(i.world);
                float facing=dot(n,sun.direction)*.68+n.y*.32;
                float lit=band(facing,.29,.075+.23*soft);
                half3 col=base*lerp(half3(.56,.40,.38),half3(1,.99,.96),lit);
                if (_Relief > .5)
                    col += base * half3(.079,.084,.069) * (1-lit) * (1-burn);
                col*=lerp(.74,1.0,sun.shadowAttenuation);
                col*=lerp(.88,1.0,smoothstep(.1,.62,i.fogCavity.y));
                col*=lerp(.71,1.0,smoothstep(.01,.22,p.y));
                float oil=band(mid*.6+grain*.4,.66,.04);
                oil *= smoothstep(.42,.88,i.fogCavity.y) * lerp(.38*(1-coat),1,cooked) * (1-over);
                float glint=band(dot(n,SafeNormalize(v+sun.direction)),.945,.014);
                col=lerp(col,half3(1,.78,.39),glint*oil*lit*sun.shadowAttenuation*(.77-.64*soft));
                float edge=1-band(saturate(dot(n,v)),.215,.056);
                col=lerp(col,lerp(half3(.18,.045,.024),half3(.012,.007,.006),burn),edge*(.74-.54*soft));
                return half4(MixFog(col,i.fogCavity.x),1);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
}