using FishNet.Object;
using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>v29.6: кнопка весов (F): ОБНУЛИТЬ или СБРОС. Коллайдер на слое Interactable.</summary>
    public sealed class FoodScaleButton : MonoBehaviour, IVehiclePart
    {
        public enum Action : byte { Tare = 0, Reset = 1 }
        [SerializeField] private Action _action = Action.Tare;
        [SerializeField] private int _partId = 0;

        private FoodScale _scale;
        private NetworkObject _nob;
        private Vector3 _rest;
        private float _pressUntil;

        private void Awake()
        {
            _scale = GetComponentInParent<FoodScale>();
            _nob = GetComponentInParent<NetworkObject>();
            _rest = transform.localPosition;
        }

        public NetworkObject OwningNetworkObject => _nob;
        public int PartId => _partId;

        public void ServerUse(PlayerInteractor interactor)
        {
            if (_scale == null) return;
            if (_action == Action.Tare) _scale.ServerTare(); else _scale.ServerReset();
            _pressUntil = Time.time + 0.2f;
        }

        private void Update()
        {
            // щелчок кнопки (у сервера; у клиентов видно по стрелке)
            float k = Time.time < _pressUntil ? 1f : 0f;
            transform.localPosition = _rest + Vector3.forward * 0.03f * k * transform.localScale.z;
        }
    }
}
