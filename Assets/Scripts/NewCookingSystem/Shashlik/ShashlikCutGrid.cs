using FishNet;
using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// РЕШЁТКА-ВРЕЗКА ДЛЯ ШАШЛЫКА: рама на ножках, сверху решётка из заточенной арматуры. Ставится НАД ведром.
    ///
    /// Брось сверху (или со всей силы) сырой кусок мяса — кусок свиньи из доставки или ломоть, — и решётка
    /// продавит его КУБИКАМИ вниз, в ведро: сколько порций мяса было в куске (по объёму), столько и кубиков
    /// (не больше 16 штук; если мяса больше — кубики «тяжелее», по 2–3 порции).
    /// Слабо положил — не режет (в логе подсказка «брось сверху»). Кувалдой по куску на решётке — тоже режет.
    ///
    /// Без сети: обычный компонент в сцене. Режет только сервер (хост), кубики спавнит ServerManager.
    /// Префаб кубика и сама решётка — меню CatCooks → Шашлык → 3.
    /// </summary>
    public sealed class ShashlikCutGrid : MonoBehaviour
    {
        [Tooltip("Префаб кубика мяса (Food Piece + Network Object + Rigidbody)")]
        [SerializeField] private GameObject _chunkPrefab;
        [Tooltip("Откуда падают кубики (под ножами). Пусто — 0.25 м под решёткой")]
        [SerializeField] private Transform _dropPoint;
        [Tooltip("С какой скорости удара кусок продавливается, м/с (уронить с 0.5 м ≈ 3)")]
        [SerializeField] private float _minSpeed = 2.6f;
        [Tooltip("Больше кубиков за раз не бывает — тогда каждый «тяжелее»")]
        [SerializeField] private int _maxChunks = 16;
        [Tooltip("Разброс кубиков по горизонтали, м")]
        [SerializeField] private float _spread = 0.22f;
        [SerializeField] private bool _log = true;

        private float _hintAt;

        public GameObject ChunkPrefab => _chunkPrefab;

        private void OnCollisionEnter(Collision c) => Hit(c);
        private void OnCollisionStay(Collision c) { if (c.relativeVelocity.sqrMagnitude >= _minSpeed * _minSpeed) Hit(c); }

        private void Hit(Collision c)
        {
            if (!InstanceFinder.IsServerStarted || c == null || c.collider == null) return;
            MeatCut mc = c.rigidbody != null ? c.rigidbody.GetComponent<MeatCut>() : null;
            if (mc == null) mc = c.collider.GetComponentInParent<MeatCut>();
            if (mc == null || !mc.IsServerInitialized || mc.IsConsumed || mc.IsHeld || mc.IsCookedState) return;
            float v = c.relativeVelocity.magnitude;
            if (v < _minSpeed)
            {
                if (_log && Time.time > _hintAt) { _hintAt = Time.time + 4f; Debug.Log($"[Врезка] «{(mc.Def != null ? mc.Def.Title : "?")}» лёг слабо ({v:0.0} м/с) — брось сверху или ударь кувалдой", this); }
                return;
            }
            ServerChop(mc, v);
        }

        /// <summary>Сервер: кусок → кубики вниз (в ведро под решёткой).</summary>
        public void ServerChop(MeatCut mc, float speed = 0f)
        {
            if (mc == null || mc.IsConsumed || _chunkPrefab == null)
            {
                if (_chunkPrefab == null) Debug.LogError("[Врезка] не задан префаб кубика — меню CatCooks → Шашлык → 3", this);
                return;
            }
            ProductDef prod = mc.Def;
            int portions = Mathf.Max(1, Mathf.Max(mc.Count, Tools.ShredderStation.MeatAmount(mc)));
            int chunks = Mathf.Clamp(portions, 1, Mathf.Max(1, _maxChunks));
            int per = Mathf.CeilToInt(portions / (float)chunks);
            byte clean = mc.Clean, cook = mc.Cook, form = mc.FormScore;
            if (!mc.ServerTryConsume()) return;
            mc.NetworkObject.Despawn();

            Vector3 at = _dropPoint != null ? _dropPoint.position : transform.position - transform.up * 0.25f;
            int left = portions;
            for (int i = 0; i < chunks && left > 0; i++)
            {
                Vector2 r = Random.insideUnitCircle * _spread;
                Vector3 pos = at + transform.right * r.x + transform.forward * r.y - transform.up * (i % 4) * 0.05f;
                GameObject go = Instantiate(_chunkPrefab, pos, Random.rotation);
                FoodPiece fp = go.GetComponent<FoodPiece>();
                if (fp != null) fp.ServerPreset(prod, FoodState.Pieces, clean, cook, form);
                InstanceFinder.ServerManager.Spawn(go);
                int n = Mathf.Min(per, left);
                left -= n;
                if (fp != null && n > 1) fp.ServerSetCount(n);
                Rigidbody rb = go.GetComponent<Rigidbody>();
                if (rb != null) rb.linearVelocity = -transform.up * 1.2f + Random.insideUnitSphere * 0.4f;
            }
            if (_log) Debug.Log($"[Врезка] «{(prod != null ? prod.Title : "?")}» ({speed:0.0} м/с) → {chunks} кубиков по {per} порц. = {portions} порц. — вниз, в ведро", this);
        }

#if UNITY_EDITOR
        public void EditorSetup(GameObject chunk, Transform drop)
        {
            _chunkPrefab = chunk;
            _dropPoint = drop;
        }
#endif
    }
}
