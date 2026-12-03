using UnityEngine;

namespace CatCooks.Food
{
    // Demonstrate an impact on the local sample without putting water into the game inventory.
    internal sealed class MorsWaterSample : MonoBehaviour
    {
        private MeshRenderer surface;
        private MaterialPropertyBlock block;
        private readonly Vector4[] rings = new Vector4[4];
        private float elapsed;

        private void Awake()
        {
            surface=GetComponent<MeshRenderer>();
            block=new MaterialPropertyBlock();
            for (int i=0;i<rings.Length;i++) rings[i].w=-1;
        }

        private void Update()
        {
            if (!surface.isVisible) return;
            elapsed += Time.deltaTime;
            if (elapsed >= 2.8f)
            {
                elapsed=0;
                Vector3 hit=transform.TransformPoint(new Vector3(.025f,.154f,-.013f));
                rings[0]=new Vector4(hit.x,hit.y,hit.z,0f);
                LiquidFx.Splash(hit,Vector3.up,new Color(.68f,.93f,.97f),3,.010f,.42f);
            }
            if (rings[0].w<0f) return;
            rings[0].w=elapsed<1.4f ? elapsed : -1f;
            block.SetVectorArray("_Rings",rings);
            surface.SetPropertyBlock(block);
        }
    }
}
