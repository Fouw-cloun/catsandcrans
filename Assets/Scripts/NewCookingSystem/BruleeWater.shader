Shader "CatCooks/BruleeWater"
{
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct View {float4 pos:SV_POSITION;float2 uv:TEXCOORD0;float3 eye:TEXCOORD1;};
            View vert(appdata_base v)
            {
                View o;
                o.pos=UnityObjectToClipPos(v.vertex);
                o.uv=v.texcoord.xy;
                o.eye=WorldSpaceViewDir(v.vertex);
                return o;
            }
            float4 frag(View i):SV_Target
            {
                float2 p=i.uv;
                float t=_Time.y;
                float2 d=min(p,1-p);
                float edge=min(d.x,d.y);
                float rim=1-smoothstep(.001,.012,edge);
                float w=sin(24*p.x+13*p.y+t*1.6)+.55*sin(53*p.y-8*p.x-t*1.9);
                float v=cos(31*p.y-11*p.x+t)+.36*cos(55*p.x+t*2);
                float3 n=normalize(float3(.047*w,1,.053*v));
                float f=pow(1-saturate(abs(dot(n,normalize(i.eye)))),3);
                float glow=smoothstep(.79,1,sin(17*p.y+5*p.x+.76*w+.4*v+t*.35));
                float3 c=lerp(float3(.35,.63,.66),float3(.88,.96,1),saturate(f+.35*glow+.6*rim+.07*w));
                return float4(c,.28+.26*f+.11*glow+.19*rim);
            }
            ENDCG
        }
    }
}
