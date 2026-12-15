Shader "CatCooks/Food/Tonkotsu"
{
 Properties { _Milkiness("Reduction",Float)=1 _Agitation("Bubbles",Range(0,1))=0 }
 SubShader
 {
  Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent" }
  Pass
  {
   Cull Off ZWrite Off Blend SrcAlpha OneMinusSrcAlpha
   HLSLPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
   CBUFFER_START(UnityPerMaterial)
   float _Milkiness, _Agitation;
   CBUFFER_END
   struct V {float4 pos:SV_POSITION;float2 xy:TEXCOORD0;float r:TEXCOORD1;};
   V vert(float4 p:POSITION,float2 uv:TEXCOORD0)
   {
    V o;
    o.pos=TransformObjectToHClip(p.xyz);
    o.xy=p.xz*float2(length(TransformObjectToWorldDir(float3(1,0,0),false)),length(TransformObjectToWorldDir(float3(0,0,1),false)));
    o.r=uv.x;
    return o;
   }
   float hash(float2 p)
   {
    float3 q=frac(p.xyx*float3(.1031,.1030,.0973));
    q+=dot(q,q.yzx+33.33);
    return frac((q.x+q.y)*q.z);
   }
   float field(float2 p)
   {
    float2 i=floor(p),u=frac(p);u=u*u*(3-2*u);
    return lerp(lerp(hash(i),hash(i+float2(1,0)),u.x),
        lerp(hash(i+float2(0,1)),hash(i+1),u.x),u.y);
   }
   half4 frag(V i):SV_Target
   {
    float t=_Time.y, k=saturate(_Milkiness), heat=saturate(_Agitation*2);
    float2 p=i.xy*3;
    float2 drift=float2(sin(p.y*1.6+t*.43),cos(p.x*1.7-t*.39));
    p+=drift*(.085+.08*heat);
    float clouds=field(p+field(p*2.7+.05*t))*.65+field(p*5+drift*.25)*.35;
    float rim=smoothstep(.86,1,i.r);
    float3 c=lerp(float3(.39,.21,.062),float3(.98,.78,.49),smoothstep(.02,.95,k));
    c*=.81+.28*clouds-.13*rim;
    float foam=smoothstep(.54,.79,clouds+.15*rim+.055*field(p*18));
    c=lerp(c,float3(1,.92,.72),foam*(.32+.56*k));
    float2 q=p*8;
    float a=hash(floor(q));
    float2 d=frac(q)-.5+.24*(float2(a,hash(floor(q)+71))-.5);
    float radius=.07+.17*a+.04*sin(t*(1+heat*2)+a*47);
    float aa=max(.018,fwidth(q.x)*.5);
    float ring=1-smoothstep(.015,.015+aa,abs(length(d)-radius));
    float light=1-smoothstep(.01,.055+aa,length(d+.47*radius));
    float f=saturate(foam+heat*.26+rim*.42)*smoothstep(.15,.55,a);
    c=lerp(c,float3(1,.96,.81),f*saturate(.6*ring+light));
    if(_Milkiness<0)
    {
        float caramel=saturate(-1-_Milkiness);
        c=lerp(float3(.068,.012,.003),float3(.024,.004,.001),caramel)*(.72+clouds*.65);
        c+=float3(.61,.24,.046)*foam*.23+float3(.85,.51,.22)*(light+ring*.34)*f;
        c+=float3(.11,.045,.012)*smoothstep(.65,.82,clouds)*(.35+caramel*.6);
        k=.94;
    }
    #if defined(UNITY_COLORSPACE_GAMMA)
    c=LinearToSRGB(c);
    #endif
    return half4(c,lerp(.43,.99,smoothstep(0,.68,k)));
   }
   ENDHLSL
  }
 }
}
