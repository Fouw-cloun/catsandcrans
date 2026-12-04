using FishNet;
using FishNet.Object;
using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// v155: СТОЙКА С АРМАТУРОЙ-ШАМПУРАМИ (набор 1, шаг 2). Стоит в сцене (меню CatCooks → Шашлык → 5).
    /// На полке лежат шампуры (Slots штук). Взял шампур — через Refill секунд на его место кладётся новый,
    /// пока за день не выдано Max Total (хватит на 40 котов с запасом). Новый день (перезапуск) — снова полная.
    ///
    /// ═══ НА КОРНЕ ═══ NetworkObject (сценовый) · этот компонент · модель и коллайдеры стойки.
    /// Skewer Prefab — Shashlik_Shampur (должен быть в DefaultPrefabObjects — меню обновляет само).
    /// </summary>
    public sealed class ShashlikSkewerRack : NetworkBehaviour
    {
        [SerializeField] private NetworkObject _skewerPrefab;
        [Range(1, 16)][SerializeField] private int _slots = 8;
        [Tooltip("Сколько шампуров стойка выдаст за день (40 котов = 40 шампуров + запас)")]
        [SerializeField] private int _maxTotal = 48;
        [Tooltip("Через сколько секунд на пустое место кладётся новый шампур")]
        [SerializeField] private float _refill = 1.5f;
        [Header("Полка (ставит меню)")]
        [Tooltip("Центр первого места на полке (локально). Шампуры лежат вдоль X, места идут по Z")]
        [SerializeField] private Vector3 _slotStart = new Vector3(0f, 1f, -0.5f);
        [SerializeField] private Vector3 _slotStep = new Vector3(0f, 0f, 0.15f);
        [Tooltip("Уехал от места дальше этого (м) — место свободно")]
        [SerializeField] private float _takenAway = 0.6f;
        [SerializeField] private bool _log = true;

        private NetworkObject[] _inSlot;
        private float[] _freeSince;
        private int _given;
        private float _checkAt;

        public int Given => _given;
        public int MaxTotal => _maxTotal;

        public override void OnStartServer()
        {
            base.OnStartServer();
            _inSlot = new NetworkObject[_slots];
            _freeSince = new float[_slots];
            _given = 0;
            for (int i = 0; i < _slots; i++) _freeSince[i] = -999f;
            if (_skewerPrefab == null) Debug.LogWarning("[Шампуры] у стойки нет Skewer Prefab — меню CatCooks → Шашлык → 5", this);
        }

        private Vector3 SlotPos(int i) => transform.TransformPoint(_slotStart + _slotStep * i);

        private void Update()
        {
            if (!base.IsServerInitialized || _inSlot == null || _skewerPrefab == null) return;
            if (Time.time < _checkAt) return;
            _checkAt = Time.time + 0.4f;
            for (int i = 0; i < _inSlot.Length; i++)
            {
                NetworkObject n = _inSlot[i];
                if (n != null)
                {
                    bool gone = !n.IsSpawned || (n.transform.position - SlotPos(i)).sqrMagnitude > _takenAway * _takenAway;
                    if (!gone) { InteractableItem it = n.GetComponent<InteractableItem>(); gone = it != null && it.IsHeldNet; }
                    if (!gone) continue;
                    _inSlot[i] = null;
                    _freeSince[i] = Time.time;
                    continue;
                }
                if (_given >= _maxTotal) continue;
                if (Time.time - _freeSince[i] < _refill) continue;
                Spawn(i);
            }
        }

        private void Spawn(int i)
        {
            NetworkObject n = Instantiate(_skewerPrefab, SlotPos(i) + transform.up * 0.03f, transform.rotation);
            InstanceFinder.ServerManager.Spawn(n.gameObject);
            _inSlot[i] = n;
            _given++;
            if (_log && (_given == 1 || _given == _maxTotal || _given % 10 == 0))
                Debug.Log($"[Шампуры] стойка «{name}»: выдано {_given}/{_maxTotal}" + (_given >= _maxTotal ? " — больше не будет до нового дня" : ""), this);
        }

#if UNITY_EDITOR
        public void EditorSetup(NetworkObject prefab, int slots, Vector3 slotStart, Vector3 slotStep, int maxTotal)
        {
            _skewerPrefab = prefab; _slots = Mathf.Clamp(slots, 1, 16);
            _slotStart = slotStart; _slotStep = slotStep; _maxTotal = Mathf.Max(1, maxTotal);
            UnityEditor.EditorUtility.SetDirty(this);
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.5f, 0.1f);
            for (int i = 0; i < _slots; i++) Gizmos.DrawWireSphere(transform.TransformPoint(_slotStart + _slotStep * i), 0.05f);
        }
#endif
    }
}
