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
// Dimensions in metres. Use screen derivatives to soften distant highlights.
float CCStroke(float d, float width)
{
    float aa=max(.00035,.65*fwidth(d));
    return 1-smoothstep(max(0,width-aa),width+aa,abs(d));
}
float CCImpact(float2 worldXZ,float4 hit,float speed,float width,float echo)
{
    float age=max(0,hit.w);
    float d=length(worldXZ-hit.xz)-speed*age;
    float wake=CCStroke(d+.036,width*.60)*smoothstep(.04,.13,age);
    return max(CCStroke(d,width),echo*wake)*step(.001,hit.w)*(1-smoothstep(.06,1.37,age));
}
float CCReflection(float2 p,float t,float width)
{
    float u=p.x+.019*sin(t*.81);
    float v=p.y-.027-.036*sin(14*u+t*.65)+.28*u;
    float taper=saturate(1-135*u*u);
    float stroke=CCStroke(v,width*(.19+.81*taper))*smoothstep(0,.24,taper);
    float second=CCStroke(v+.018,width*.34)*(1-smoothstep(.012,.032,abs(u-.036)));
    return max(stroke,second);
}
half3 CCAmber(float2 p,float t,float motion,float radius,float fres,float ripple)
{
    float2 q=float2(p.x*.86+p.y*.51,p.y*.86-p.x*.51);
    q.y+=(.008+.009*motion)*sin(q.x*30+t*1.3);
    float folds=sin(29*q.y+.68*sin(21*q.x+t*.59)-t*.72)+.45*cos(34*q.x+19*q.y+t*.46);
    half edge=smoothstep(.72,1,radius);
    half3 oil=lerp(half3(.74,.275,.016),half3(1,.59,.048),smoothstep(-.38,-.15,folds));
    oil=lerp(oil,half3(1,.76,.15),.68*smoothstep(.75,.92,folds));
    oil*=1-edge*half3(.19,.36,.42);
    float lip=smoothstep(.925,.98,radius)*(.23+.51*smoothstep(-.25,.65,folds));
    return lerp(oil,half3(1,.95,.58),saturate(.84*CCReflection(q,t,.0065)+lip+.2*fres+.78*ripple));
}
half3 CCCreamSurface(float2 p,float t,float motion,float radius,float fres,float ripple)
{
    float2 q=p+(.008+.013*motion)*float2(sin(p.y*25+t),cos(p.x*29-t*.82));
    float curl=sin(q.x*23+.84*cos(q.y*24-t*.46))+cos(q.y*19+t*.33);
    half3 cream=lerp(half3(.71,.775,.87),half3(1,.94,.805),smoothstep(-1.08,-.72,curl));
    cream=lerp(cream,half3(.68,.745,.84),.56*smoothstep(.76,.96,radius));
    float2 cells=q*104;
    float seed=frac(dot(floor(cells),float2(.317,.733)));
    float bead=length(frac(cells)-.5);
    float aa=max(.02,length(fwidth(cells))*.33);
    float foam=(1-smoothstep(.13+seed*.18-aa,.13+seed*.18+aa,bead))
        *smoothstep(.78,.92,radius)*smoothstep(-.6,.1,curl)*(1-smoothstep(.21,.48,aa));
    float shine=.76*CCReflection(q,t,.011)+.56*smoothstep(.94,.986,radius)+foam;
    return lerp(cream,half3(1,1,.99),saturate(shine+.18*fres+ripple));
}
#endif
