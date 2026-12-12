Shader "CatCooks/Food/Cod"
{
    Properties
    {
        [NoScaleOffset] _FishTex ("Surface tile", 2D) = "white" {}
        _FishStyle ("Raw / flour / batter / fried / burnt / whole / bones / vat", Float) = 0
        _FishBend ("Fish bend", Float) = 0
        _FishSauce ("Worcestershire", Float) = 0
        [HideInInspector] _Agitation ("Surface motion", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_FishTex);
            SAMPLER(sampler_FishTex);
            CBUFFER_START(UnityPerMaterial)
                float _FishStyle, _FishBend, _FishSauce, _Agitation;
            CBUFFER_END

            struct Attributes { float4 position : POSITION; float3 normal : NORMAL; float2 surface : TEXCOORD0; half4 data : COLOR; };
            struct Varyings
            {
                float4 clip : SV_POSITION;
                float3 rest : TEXCOORD0;
                float3 world : TEXCOORD1;
                half3 normal : TEXCOORD2;
                half3 localNormal : TEXCOORD3;
                half3 info : TEXCOORD4;
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                float3 p = v.position.xyz;
                float3x3 objectToWorld = (float3x3)GetObjectToWorldMatrix();
                float3 scale = float3(length(mul(objectToWorld,float3(1,0,0))), length(mul(objectToWorld,float3(0,1,0))),
                    length(mul(objectToWorld,float3(0,0,1))));
                o.rest = p * scale;
                p.z += _FishBend * (p.x * p.x) * (.24 + .22 * saturate(-p.x));
                p.y += abs(_FishBend) * p.x * p.x * .16;
                VertexPositionInputs pos = GetVertexPositionInputs(p);
                o.clip = pos.positionCS;
                o.world = pos.positionWS;
                o.normal = TransformObjectToWorldNormal(v.normal);
                o.localNormal = v.normal;
                o.info = half3(v.data.r, ComputeFogFactor(o.clip.z), v.surface.x);
                return o;
            }

            half3 BatterTile(float2 p)
            {
                float2 mirrored = abs(frac(p * .5) * 2 - 1);
                return SAMPLE_TEXTURE2D(_FishTex, sampler_FishTex, mirrored).rgb;
            }

            half3 Detail(float3 q, half3 normal, bool batter)
            {
                half3 blend = pow(abs(normalize(normal)), 4);
                blend /= max(.001, blend.x + blend.y + blend.z);
                if (batter)
                    return BatterTile(q.yz) * blend.x + BatterTile(q.xz) * blend.y + BatterTile(q.xy) * blend.z;
                return SAMPLE_TEXTURE2D(_FishTex,sampler_FishTex,q.yz).rgb*blend.x +
                    SAMPLE_TEXTURE2D(_FishTex,sampler_FishTex,q.xz).rgb*blend.y +
                    SAMPLE_TEXTURE2D(_FishTex,sampler_FishTex,q.xy).rgb*blend.z;
            }

            half Stripe(float value, float threshold)
            {
                float aa = max(.01, fwidth(value));
                return smoothstep(threshold-aa, threshold+aa, value);
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float3 p = i.rest;
                half region = i.info.x;
                half3 baseColor;
                half gloss = .10;
                half3 n = normalize(i.normal);
                if (_FishStyle > 6.5)
                {
                    float motion = saturate(_Agitation);
                    float phase = p.x * 2.4 + p.z * 1.5 + sin(p.z * 1.8) - _Time.y * .32;
                    float fold = sin(phase);
                    half3 textureColor = BatterTile(p.xz * .65 + float2(.18, .43));
                    half edge = smoothstep(.83, 1, i.info.z);
                    baseColor = lerp(half3(.94,.77,.53), textureColor, .68);
                    baseColor *= 1 + .025 * fold - .13 * edge;
                    n = normalize(n + half3(cos(phase), 0, sin(phase + .6)) * (.040 + .065 * motion));
                    gloss = .24 + edge * .12;
                }
                else if (_FishStyle > 5.5)
                {
                    baseColor = lerp(half3(.94,.80,.57),half3(.73,.49,.28),step(.26,region));
                    if (region > .86) baseColor = half3(.105,.074,.051);
                }
                else if (_FishStyle > 4.5)
                {
                    float bands = sin(p.x*30 + sin(p.y*10+p.z*8)*1.6);
                    float freckles = sin(p.x*96 + p.z*22) * sin(p.y*77 - p.z*56) * sin(p.x*56+p.y*35);
                    half belly = smoothstep(.16,.34,p.y);
                    baseColor = lerp(half3(.86,.85,.67),half3(.22,.37,.31),belly);
                    baseColor *= 1 + .12*bands*belly - .22*Stripe(freckles,.48)*belly;
                    if (region > .21) baseColor = lerp(half3(.26,.26,.17),half3(.60,.54,.34),.57+.22*bands);
                    if (region > .50) baseColor = half3(.99,.88,.57);
                    if (region > .83) baseColor = half3(.027,.041,.039);
                    gloss = region > .50 ? .39 : .14;
                }
                else if (_FishStyle > 1.5)
                {
                    bool batter = _FishStyle < 2.5;
                    if (batter)
                    {
                        baseColor = Detail(p * .88 + float3(.20,.41,.13), i.localNormal, true);
                        baseColor = lerp(half3(.93,.74,.49), baseColor, .70);
                        gloss = .29;
                    }
                    else
                    {
                        half3 grain = Detail(p * 2.35 + float3(.20,.41,.13), i.localNormal, false);
                        half toasted = smoothstep(.16, .91, region);
                        half3 golden = lerp(half3(.47,.149,.032), half3(.98,.56,.212), toasted);
                        baseColor = golden * (.83 + .23 * grain.r);
                        baseColor += half3(.08,.053,.019) * saturate(grain.g - .34);
                        if (_FishStyle > 3.5)
                            baseColor = lerp(half3(.042,.012,.008), half3(.25,.075,.026), toasted) * (.79 + .22 * grain.r);
                        gloss = .11 + .045 * toasted;
                    }
                }
                else
                {
                    float bands = cos(p.x*47 + p.z*8 + p.z*p.z*72 + sin(p.x*11));
                    half strip = Stripe(bands,.68);
                    half edge = saturate(1-i.localNormal.y*.75);
                    baseColor = lerp(half3(.97,.82,.72),half3(.81,.54,.44),strip*.21+edge*.18);
                    if (_FishStyle > .5) baseColor = lerp(baseColor,half3(.99,.94,.78),.78+strip*.12);
                    gloss = .20;
                }

                if (_FishSauce > .5)
                {
                    float lane = abs(p.z - .08*sin(p.x*7)) + .020*sin(p.x*40);
                    half glaze = (1-Stripe(lane,.080)) * smoothstep(.2,.82,i.localNormal.y);
                    baseColor = lerp(baseColor, half3(.31,.095,.028), glaze*.57);
                    gloss += glaze*.20;
                }
                Light sun = GetMainLight();
                half ndl = saturate(dot(n,sun.direction));
                half stepLight = .62*smoothstep(.15,.43,ndl)+.38*smoothstep(.60,.86,ndl);
                half3 view = GetWorldSpaceNormalizeViewDir(i.world);
                half shine = pow(saturate(dot(n,SafeNormalize(sun.direction+view))),17)*ndl;
                half3 color = baseColor * (half3(.63,.59,.55)+sun.color*.50*stepLight) + sun.color*shine*gloss;
                return half4(MixFog(color, i.info.y), 1);
            }
            ENDHLSL
        }
    }
}
