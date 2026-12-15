using FishNet.Object;
using UnityEngine;
namespace CatCooks.Food
{
    public sealed class TapiocaCut : MonoBehaviour, ICuttable
    {
        Cookware vessel;
        void Awake()=>vessel=GetComponent<Cookware>();
        public NetworkObject NetworkObject=>vessel.NetworkObject;
        public bool CanCut=>vessel && vessel.AsianStage.Value/1000==12;
        public bool ClampWhileCutting=>false;
        public float SecondsPerCut=>.65f;
        public string CutLabel=>$"Тапиока · резы {vessel.AsianStage.Value%1000/10}/6";
        public Color CrumbColor=>new Color(.72f,.41f,.19f);
        public Vector3 CutPoint()=>vessel.MouthPoint;
        public void ServerSetClamped(bool value){}
        public void ServerCutOne(ProcessDef cutProcess,float quality01)
        {
            if(CanCut)vessel.AsianWork(12,0);
        }
    }
}
