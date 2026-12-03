#ifndef CC_KITCHEN_LIQUID_INK
#define CC_KITCHEN_LIQUID_INK
// Soft-edged pools of colour and short tapered crescent reflections in vessel space.
float2 CCKitchenInk(float2 p, float time, float agitation)
{
    float2 cell = p*2.7;
    cell += .21*float2(sin(cell.y*1.35+time*.35),sin(cell.x*1.11-time*.23));
    cell += agitation*.10*float2(sin(time*2.3+cell.y),cos(time*1.72-cell.x));
    float2 id=floor(cell+.5);
    float2 q=frac(cell+.5)-.5;
    float phase=frac(dot(id,float2(.3819,.6180)));
    float2 d=q-float2(.04*sin(phase*6.28),.035*cos(phase*6.28));
    d.y+=.20*d.x+.036*sin(8*d.x+phase*6.28);
    float pool=length(d*float2(1.37,2.4));
    float aa=max(fwidth(pool),.012);
    float poolTone=1-smoothstep(.57-aa,.57+aa,pool);
    float lip=(1-smoothstep(.018,.035+aa,abs(pool-.54)))*
        smoothstep(-.07,.15,d.y)*(1-smoothstep(.20,.35,d.x));
    float satellite=length((d-float2(.18,-.034))*float2(1.4,4.5));
    return float2(poolTone,saturate(lip+1-smoothstep(.045,.060+aa,satellite)));
}
#endif
