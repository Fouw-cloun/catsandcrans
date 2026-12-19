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
        private float interval=2.8f;
        private bool milk, oil;

        internal void SetLiquid(PrepLook look)
        {
            milk=look==PrepLook.Milk;
            oil=look==PrepLook.Oil;
            interval=oil ? 4.8f : 3.6f;
        }

        private void Awake()
        {
            surface=GetComponent<MeshRenderer>();
            block=new MaterialPropertyBlock();
            block.SetFloat("_SampleRadius",GetComponent<MeshFilter>().sharedMesh.bounds.extents.x);
            surface.SetPropertyBlock(block);
            for (int i=0;i<rings.Length;i++) rings[i].w=-1;
        }

        private void Update()
        {
            if (!surface.isVisible) return;
            elapsed += Time.deltaTime;
            if (elapsed >= interval)
            {
                elapsed=0;
                Vector3 hit=transform.TransformPoint(new Vector3(.025f,.154f,-.013f));
                rings[0]=new Vector4(hit.x,hit.y,hit.z,0f);
                if (!oil)
                    LiquidFx.Splash(hit,Vector3.up,milk ? new Color(1f,.96f,.86f) : new Color(.68f,.93f,.97f),
                        milk ? 2 : 3,milk ? .008f : .010f,milk ? .32f : .42f);
            }
            if (rings[0].w<0f) return;
            rings[0].w=elapsed<1.4f ? elapsed : -1f;
            block.SetFloat("_Agitation",rings[0].w<0 ? 0f : Mathf.Exp(-4f*elapsed)*(oil ? .32f : .68f));
            block.SetVectorArray("_Rings",rings);
            surface.SetPropertyBlock(block);
        }
    }
}
