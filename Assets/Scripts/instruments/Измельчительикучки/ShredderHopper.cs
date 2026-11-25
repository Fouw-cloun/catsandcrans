using CatCooks.Food;
using FishNet;
using UnityEngine;

// В пространстве имён НАМЕРЕННО: в проекте ещё живёт старая система со
// своими глобальными FoodState и FoodTransition. Из глобального
// пространства компилятор взял бы их вместо новых (CatCooks.Food).
namespace CatCooks.Food.Tools
{
    /// <summary>
    /// ВОРОНКА ИЗМЕЛЬЧИТЕЛЯ. Триггер внутри воронки передаёт станку всё, что
    /// в него упало. Отдельный компонент, потому что Unity шлёт OnTriggerEnter
    /// только объекту с коллайдером, а коллайдер воронки — дочерний.
    ///
    /// Вешать на дочерний объект с BoxCollider (Is Trigger) внутри раструба.
    /// </summary>
    [RequireComponent(typeof(Collider))]
    public class ShredderHopper : MonoBehaviour
    {
        [SerializeField] private ShredderStation _station;
        [Tooltip("v33b: всасывает только в этом шаре над ножами (м). 0 — по размеру воронки")]
        [Min(0f)][SerializeField] private float _suckRadius = 0f;
        private float _r = -1f;

        private void Awake()
        {
            if (_station == null) _station = GetComponentInParent<ShredderStation>();
            Collider c = GetComponent<Collider>();
            if (!c.isTrigger)
                Debug.LogWarning($"[Воронка] «{name}»: коллайдер должен быть Is Trigger", this);
        }

        private void OnTriggerEnter(Collider other) => Feed(other);

        // Продукт мог влететь, пока его держали, и отпущен уже внутри —
        // второго Enter не будет, ловим на Stay.
        private void OnTriggerStay(Collider other) => Feed(other);

        private void Feed(Collider other)
        {
            if (_station == null || !InstanceFinder.IsServerStarted) return;
            FoodPiece p = other.GetComponentInParent<FoodPiece>();
            if (p == null || p.IsHeld || p.IsConsumed) return;
            // v33b: только то, что над ножами (шар у раструба), — не из корыта рядом
            if (_r < 0f)
            {
                Collider c = GetComponent<Collider>();
                Vector3 e = c.bounds.extents;
                _r = _suckRadius > 0f ? _suckRadius : Mathf.Min(e.x, e.z);
            }
            Vector3 at = other.bounds.center;
            if ((at - transform.position).sqrMagnitude > _r * _r) return;
            foreach (Cookware cw in Cookware.All)
                if (cw != null && cw.IsInside(at)) return;                            // лежит в таре — не наше
            _station.ServerAccept(p);
        }
    }
}
