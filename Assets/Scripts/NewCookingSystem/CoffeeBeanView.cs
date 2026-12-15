using UnityEngine;
namespace CatCooks.Food
{
    internal sealed class CoffeeBeanView:MonoBehaviour
    {
        Cookware c;
        CookwareLiquidVisual liquid;
        MeshRenderer skin;
        MaterialPropertyBlock block;
        float angle,nextPop;
        AudioSource crackle;
        static AudioClip pop;
        void Crackle()
        {
            if(Time.time<nextPop)return;
            nextPop=Time.time+.22f+.43f*Mathf.PerlinNoise(Time.time,1.3f);
            if(!pop)
            {
                var noise=new System.Random(7201);
                var pcm=new float[1400];
                for(int i=0;i<pcm.Length;i++)
                {
                    float envelope=Mathf.Exp(-i*.008f);
                    pcm[i]=envelope*(.48f*Mathf.Sin(.71f*i)+(float)noise.NextDouble()-.5f);
                }
                pop=AudioClip.Create("Coffee crack",pcm.Length,1,22050,false);
                pop.SetData(pcm,0);
            }
            if(!crackle)
            {
                crackle=skin.gameObject.AddComponent<AudioSource>();
                crackle.playOnAwake=false;crackle.spatialBlend=1;crackle.minDistance=1;crackle.maxDistance=8;
            }
            crackle.pitch=.8f+.48f*Mathf.PerlinNoise(1,Time.time*3);
            crackle.PlayOneShot(pop,.26f);
        }
        void Awake()
        {
            c=GetComponent<Cookware>();
            liquid=GetComponentInChildren<CookwareLiquidVisual>();
            var g=new GameObject("Coffee grains"){hideFlags=HideFlags.DontSave};
            g.transform.SetParent(transform,false);
            g.AddComponent<MeshFilter>().sharedMesh=CoffeePrep.A.Beans;
            skin=g.AddComponent<MeshRenderer>();
            block=new MaterialPropertyBlock();
        }
        void LateUpdate()
        {
            bool pan=CoffeePrep.Pan(c);
            if(!pan && !CoffeePrep.Tray(c)){skin.enabled=false;return;}
            skin.enabled=true;
            var a=CoffeePrep.A;
            var b=c.InsideVolume?c.InsideVolume.bounds:new Bounds(c.MouthPoint,Vector3.one);
            float r=liquid?Mathf.Min(liquid.BottomHalfSizeWorld.x,liquid.BottomHalfSizeWorld.y):Mathf.Min(b.extents.x,b.extents.z);
            float t=(c.CoffeeTick.Value%1000)*.1f;
            float size=Mathf.Max(.12f,r*.73f)*Mathf.Sqrt(Mathf.Clamp01(c.TotalCount/6f));
            if(pan && t>=10 && t<45 && c.TryGetComponent<CookwareHeat>(out var heat) && heat.TemperatureC>=100)Crackle();
            var m=pan?a.GreenSkin:a.PodSkin;
            if(skin.sharedMaterial!=m)skin.sharedMaterial=m;
            var color=pan?Color.Lerp(Color.Lerp(m.color,a.BrownSkin.color,Mathf.SmoothStep(0,1,t/23)),
                a.DarkSkin.color,Mathf.InverseLerp(30,46,t)):m.color;
            block.SetColor("_BaseColor",color);block.SetColor("_Color",color);skin.SetPropertyBlock(block);
            angle+=Time.deltaTime*c.Agitation01*185;
            var p=liquid?liquid.transform.position:b.center-Vector3.up*b.extents.y;
            var s=transform.lossyScale;
            skin.transform.position=p+transform.up*(.008f+.023f*c.Agitation01*Mathf.Abs(Mathf.Sin(Time.time*21)));
            skin.transform.localRotation=Quaternion.Euler(0,angle,0);
            skin.transform.localScale=size*new Vector3(1/Mathf.Max(.001f,Mathf.Abs(s.x)),1/Mathf.Max(.001f,Mathf.Abs(s.y)),1/Mathf.Max(.001f,Mathf.Abs(s.z)));
        }
    }
}
