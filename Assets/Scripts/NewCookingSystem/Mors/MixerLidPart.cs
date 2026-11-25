using FishNet.Object;
using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// v78. F по трубе бетономешалки (зона засыпки) — открыть/закрыть крышку на петле. Без своего NetworkObject (через машину).
    /// Заодно F по трубе больше не сажает в машину — садятся через кабину.
    /// </summary>
    public sealed class MixerLidPart : MonoBehaviour, IVehiclePart
    {
        [SerializeField] private MixerFoam _foam;
        private NetworkObject _owner;

        public NetworkObject OwningNetworkObject
        {
            get
            {
                if (_owner == null) _owner = GetComponentInParent<NetworkObject>();
                return _owner;
            }
        }

        public int PartId => 778;

        public void ServerUse(PlayerInteractor interactor)
        {
            if (_foam == null) _foam = GetComponentInParent<Cookware>() != null ? GetComponentInParent<Cookware>().GetComponent<MixerFoam>() : null;
            if (_foam != null) _foam.ServerToggleLid();
        }

#if UNITY_EDITOR
        public void EditorSet(MixerFoam f) { _foam = f; UnityEditor.EditorUtility.SetDirty(this); }
#endif
    }
}
