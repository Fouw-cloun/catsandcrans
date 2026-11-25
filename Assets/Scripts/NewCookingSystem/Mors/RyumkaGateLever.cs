using FishNet.Object;
using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// v61. Рычаг затвора рюмки: F — переключить (Закрыт → Наполовину → Открыт). Без своего NetworkObject:
    /// PlayerInteractor находит IVehiclePart, сеть — через NetworkObject рюмки. Нужен коллайдер и слой Interactable.
    /// </summary>
    public sealed class RyumkaGateLever : MonoBehaviour, IVehiclePart
    {
        private RyumkaGate _gate;
        private RyumkaGate Gate => _gate != null ? _gate : (_gate = GetComponentInParent<RyumkaGate>());
        public NetworkObject OwningNetworkObject => Gate != null ? Gate.NetworkObject : null;
        public int PartId => 61;
        public void ServerUse(PlayerInteractor interactor) { if (Gate != null) Gate.ServerToggle(); }
    }
}
