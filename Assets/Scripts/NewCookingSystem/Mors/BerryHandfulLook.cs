using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// v55. Горсть клюквы сплющивается, когда из неё давят порции (FoodPiece.Count падает): ниже и шире.
    /// Считает у всех сама по числу порций — по сети ничего лишнего. Вешается на префаб клюквы (меню Морс → 2).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BerryHandfulLook : MonoBehaviour
    {
        [Tooltip("Порций в целой горсти")]
        [SerializeField] private int _full = 5;
        [Tooltip("Высота пустой (почти раздавленной) горсти от целой")]
        [SerializeField] private float _flat = 0.35f;

        private FoodPiece _fp;
        private Vector3 _base;
        private int _shown = -1;

        private void Awake()
        {
            _fp = GetComponent<FoodPiece>();
            MorsArt.DressHandful(gameObject);
            _base = transform.localScale;
        }

        private void LateUpdate()
        {
            if (_fp == null) return;
            int c = _fp.Count;
            if (c == _shown) return;
            _shown = c;
            float k = Mathf.Clamp01(c / (float)Mathf.Max(1, _full));
            float y = Mathf.Lerp(_flat, 1f, k), xz = Mathf.Lerp(1.25f, 1f, k);
            transform.localScale = new Vector3(_base.x * xz, _base.y * y, _base.z * xz);
        }
    }
}
