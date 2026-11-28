Shader "CatCooks/Food/Potato Surface"
{
    Properties
    {
        _FoodTex ("Фактура, рельеф в альфе", 2D) = "white" {}
        _NextTex ("Следующая стадия", 2D) = "white" {}
        _Dish ("Габариты и добавки", Vector) = (1,1,0,0)
        _Work ("След ложки", Range(0,1)) = 0
        _Finished ("Готовое пюре", Range(0,1)) = 0
        _Moist ("Влажность", Range(0,1)) = 0.4
        _Blend ("Разминание", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Name "PotatoForward"
            Tags { "LightMode"="UniversalForwardOnly" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_fog
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
            TEXTURE2D(_FoodTex); SAMPLER(sampler_FoodTex);
            TEXTURE2D(_NextTex); SAMPLER(sampler_NextTex);
            CBUFFER_START(UnityPerMaterial)
                float4 _Pats[4];
                float4 _Melt, _Dish, _Stir;
                float _Work;
                half _Moist, _Finished;
                half _Blend;
            CBUFFER_END
            struct Attributes { float4 pos:POSITION; float3 normal:NORMAL; float2 uv:TEXCOORD0; half4 tint:COLOR; };
            struct Varyings
            {
                float4 clip:SV_POSITION;
                float3 pos:TEXCOORD0;
                half3 normal:TEXCOORD1;
                float2 uv:TEXCOORD2;
                half4 tint:COLOR;
                half fog:TEXCOORD3;
                float4 shadow:TEXCOORD4;
            };
            Varyings vert(Attributes i)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(i.pos.xyz);
                o.pos=p.positionWS; o.clip=p.positionCS;
                o.normal=TransformObjectToWorldNormal(i.normal);
                o.uv=i.uv; o.tint=i.tint; o.fog=ComputeFogFactor(o.clip.z);
                o.shadow=GetShadowCoord(p);
                return o;
            }
            half3 FoodTint(half3 srgb)
            {
                #if defined(UNITY_COLORSPACE_GAMMA)
                return srgb;
                #else
                return SRGBToLinear(srgb);
                #endif
            }
            // v89: поворот зависит от расстояния до ложки. Центр мазка тянется сильнее хвоста.
            float2 swirl(float2 p, float2 pivot, float work)
            {
                float2 d=p-pivot;
                float a=work*(2.85*exp(-0.87*dot(d,d)) + 0.47*sin(1.9*d.y));
                float sn,cs; sincos(a,sn,cs);
                return pivot+float2(cs*d.x-sn*d.y,sn*d.x+cs*d.y);
            }
            float stroke(float sd)
            {
                float aa=max(0.008, fwidth(sd)*0.85);
                return 1-smoothstep(-aa,aa,sd);
            }
            float poolDistance(float2 p, float radius, float angle, float stretch)
            {
                float sn,cs; sincos(angle,sn,cs);
                float2 q=float2(cs*p.x+sn*p.y,-sn*p.x+cs*p.y)/max(radius,0.001);
                q.y += 0.26*q.x*q.x - 0.12*q.x;
                float2 q2=q*float2(1/stretch,1.22);
                float rim=1+0.09*sin(3.8*q.x+q.y)+0.07*cos(4.0*q.y-2.0*q.x);
                return length(q2)-rim;
            }
            // Отдельный сужающийся мазок: две кромки расходятся при работе ложки.
            float ribbonDistance(float2 d,float angle,float radius,float work,float branchOffset)
            {
                float sn,cs; sincos(angle,sn,cs);
                float2 v=float2(cs*d.x+sn*d.y,-sn*d.x+cs*d.y)/max(radius,0.001);
                float span=1.0+3.4*work;
                float t=saturate((v.x-0.18)/span);
                float bend=0.25+0.73*sin(t*4.1)-0.95*t + branchOffset*(0.38+0.42*t);
                float width=max(0.035,(0.11+0.17*work)*(1.0-0.93*t)*(1.0-0.48*abs(branchOffset)));
                float beyond=max(0.18-v.x,v.x-0.18-span);
                return length(float2(max(0,beyond),v.y-bend))/width-1;
            }
            half4 frag(Varyings i):SV_Target
            {
                float2 p=i.uv;
                half3 n=normalize(i.normal);
                Light light=GetMainLight(i.shadow);
                half nl=dot(n,light.direction);
                half3 eye=GetWorldSpaceNormalizeViewDir(i.pos);
                half spec=dot(n,SafeNormalize(eye+light.direction));
                bool cube=i.tint.r>0.98h;
                half3 paint;
                half wet;
                if (cube)
                {
                    paint=FoodTint(half3(1.0,0.79,0.32));
                    wet=0.87h;
                }
                else
                {
                    // Текстура задаёт редкие мазки. Объём читается по геометрии и большим плоскостям света.
                    float2 tile=p*0.63+float2(0.20,0.32);
                    half3 potato=lerp(SAMPLE_TEXTURE2D(_FoodTex,sampler_FoodTex,tile).rgb,
                                      SAMPLE_TEXTURE2D(_NextTex,sampler_NextTex,tile).rgb,_Blend);
                    float work=saturate(_Work);
                    float2 q=swirl(p,float2(-0.12,0.09),work);
                    q += 0.07*float2(_Stir.x*sin(2.9*q.y+1.2*q.x),_Stir.y*cos(2.6*q.x-q.y));
                    float butterDistance=8, creamDistance=8;
                    [unroll] for (int j=0;j<4;j++)
                    {
                        float4 stamp=_Pats[j];
                        if (stamp.z>0.0001)
                        {
                            float melt=_Melt[j];
                            float radius=stamp.z*(0.23+1.68*melt);
                            float2 d=q-stamp.xy;
                            d.x-=0.27*stamp.z*melt*cos(stamp.w);
                            d.y-=0.27*stamp.z*melt*sin(stamp.w);
                            float shape=poolDistance(d,radius,stamp.w,1.04+0.69*work);
                            float reveal=1-smoothstep(0.025,0.30,work);
                            float2 fromPat=q-stamp.xy;
                            float ribbon=ribbonDistance(fromPat,stamp.w+3.14,radius,work,0);
                            float split=ribbonDistance(fromPat,stamp.w+3.14,radius,work,1);
                            shape=min(shape,min(ribbon,split+0.16)+reveal*3.0);
                            butterDistance=min(butterDistance,shape);
                        }
                    }
                    if (_Dish.z>0)
                    {
                        float r=min(0.80,0.105+0.95*sqrt(_Dish.z));
                        creamDistance=poolDistance(q-_Dish.xy*float2(-0.43,0.13),r,0.62,1.32+work);
                        creamDistance=min(creamDistance,poolDistance(q-_Dish.xy*float2(0.22,-0.23),r*0.76,-0.68,1.55+work));
                        creamDistance=min(creamDistance,poolDistance(q-_Dish.xy*float2(0.52,0.18),r*0.40,0.42,1.25));
                        float tail=ribbonDistance(q-_Dish.xy*float2(-0.43,0.13),0.35,r,work,-1);
                        creamDistance=min(creamDistance,tail+3.0*(1-smoothstep(0.025,0.30,work)));
                    }
                    // К концу замеса островки истончаются, затем исчезают вместе с кромкой.
                    float dissolve=work*work;
                    butterDistance+=dissolve*0.91;
                    creamDistance+=dissolve*0.86;
                    half left=1-smoothstep(0.77,1.0,work);
                    half butter=stroke(butterDistance)*left;
                    half cream=stroke(creamDistance)*left;
                    half crevice=(1-smoothstep(0.16,0.73,i.tint.g))*(1-_Moist);
                    paint=potato*lerp(half3(1,1,1),half3(.84,.67,.50),crevice*0.60h);
                    half wetEdge=(stroke(butterDistance-0.10)-stroke(butterDistance))*left;
                    paint=lerp(paint,FoodTint(half3(.86,.58,.28)),0.48h*wetEdge);
                    half rim=stroke(butterDistance)-stroke(butterDistance+0.15);
                    half3 gold=lerp(FoodTint(half3(1,.73,.25)),FoodTint(half3(1,.87,.48)),saturate(rim+0.24));
                    paint=lerp(paint,gold,butter);
                    half creamEdge=stroke(creamDistance)-stroke(creamDistance+0.14);
                    half3 ivory=lerp(FoodTint(half3(1,.965,.84)),FoodTint(half3(.95,.83,.66)),creamEdge*0.75);
                    half milkLip=(stroke(creamDistance-0.10)-stroke(creamDistance))*left;
                    paint=lerp(paint,FoodTint(half3(.85,.70,.51)),milkLip*.48h);
                    paint=lerp(paint,ivory,cream);
                    if (_Dish.w>0)
                    {
                        float2 s=q-_Dish.xy*float2(0.18,0.40);
                        float radius=min(0.32,0.06+sqrt(_Dish.w)*0.85);
                        float pinch=stroke(length(s)/radius-1)*left;
                        float2 cell=frac(s*26)-0.5;
                        float crystals=stroke((abs(cell.x)+abs(cell.y))*2.4-0.65);
                        paint=lerp(paint,FoodTint(half3(1,.985,.94)),pinch*(0.36+0.64*crystals));
                    }
                    wet=saturate(_Moist*.62h+butter*.8h+cream*.45h);
                }

                // Три световых значения, тёплая тень, небольшой молочный блик на обращённых к свету гранях.
                half shadow=light.shadowAttenuation;
                half band=smoothstep(.13h,.26h,nl)*shadow;
                half top=smoothstep(.66h,.77h,nl)*shadow;
                half3 tone=lerp(half3(.65,.50,.44),half3(.91,.83,.74),band);
                tone=lerp(tone,half3(1.06,1.035,.99),top);
                half3 env=max(SampleSH(n),half3(.18,.16,.16));
                half3 lamp=clamp(env*.37h + light.color*.85h,.45h,1.36h);
                half glint=smoothstep(.943h,.964h,spec)*wet*shadow*saturate(nl*4);
                half3 col=paint*tone*lamp*lerp(.87h,1.0h,i.tint.a);
                col=lerp(col,FoodTint(half3(1.0,.966,.795))*lamp,glint*.56h);
                if (_Finished > 0.5h && !cube)
                {
                    // Broad illustrated planes keep their creamy colour inside the dark trough.
                    half shape = saturate(dot(n,normalize(half3(-.42,.80,.34)))*.68h+.26h);
                    half3 shade = FoodTint(half3(.83,.58,.30));
                    half3 mid = FoodTint(half3(1,.825,.49));
                    half3 sun = FoodTint(half3(1,.947,.76));
                    half3 custard = lerp(shade,mid,smoothstep(.10,.38,shape));
                    custard = lerp(custard,sun,smoothstep(.64,.84,shape));
                    custard *= lerp(.86h,1.03h,saturate(dot(paint,half3(.32,.59,.09))));
                    col = lerp(col,custard,.82h);
                    col = lerp(col,FoodTint(half3(1,.985,.86)),glint*.43h);
                }
                return half4(MixFog(col,i.fog),1);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
}
