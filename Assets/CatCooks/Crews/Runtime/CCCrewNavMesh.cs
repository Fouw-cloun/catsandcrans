using System.Collections.Generic;
using FishNet;
using UnityEngine;
using UnityEngine.AI;

namespace CatCooks.Crews
{
    /// <summary>
    /// НАВМЕШ ДЛЯ БРИГАД (шаг 1): строится в игре на сервере по коллайдерам в коробке (жёлтая рамка) и
    /// ДОСТРАИВАЕТСЯ, когда коты кладут пол или плиту — по новым этажам сразу можно ходить.
    /// Клиентам навмеш не нужен: котов двигает сервер.
    /// Не берёт: игроков, котов, подвижные предметы (Rigidbody без кинематики), триггеры.
    /// </summary>
    public sealed class CCCrewNavMesh : MonoBehaviour
    {
        [Tooltip("Размер коробки (м), центр — этот объект")]
        public Vector3 Size = new Vector3(80f, 40f, 80f);
        public LayerMask Layers = ~0;
        [Tooltip("Обновить не чаще, с")]
        [Min(0.2f)] public float UpdateDelay = 1f;
        [Tooltip("v113b: ещё и просто раз в столько секунд (в фоне) — подхватит то, что появилось в игре: площадку доставки продуктов, " +
                 "передвинутые предметы. 0 — только когда коты что-то построили")]
        [Min(0f)] public float RefreshEvery = 15f;
        public bool Log = true;

        private NavMeshData _data;
        private NavMeshDataInstance _instance;
        private AsyncOperation _op;
        private float _dirtyAt = -1f, _nextRefresh;
        private bool _built;

        private static bool Server => InstanceFinder.IsServerStarted;

        private void Update()
        {
            if (!Server)
            {
                if (_built) Clear();
                return;
            }
            if (!_built) { Build(false); Subscribe(true); _nextRefresh = Time.time + Mathf.Min(6f, RefreshEvery > 0f ? RefreshEvery : 6f); return; }
            if (RefreshEvery > 0f && Time.time >= _nextRefresh && _dirtyAt < 0f) { _nextRefresh = Time.time + RefreshEvery; _dirtyAt = Time.time; }
            if (_dirtyAt >= 0f && Time.time >= _dirtyAt && (_op == null || _op.isDone)) { _dirtyAt = -1f; Build(true); }
        }

        private void Subscribe(bool on)
        {
            foreach (CCHouseBuild b in CCHouseBuild.All)
            {
                if (b == null) continue;
                b.PieceBuilt -= OnPiece;
                if (on) b.PieceBuilt += OnPiece;
            }
        }

        private void OnPiece(CCHouseBuild.Piece p)
        {
            if (p.Stage == CCPieceStage.Floor || p.Stage == CCPieceStage.Slab || p.Stage == CCPieceStage.Walls || p.Stage == CCPieceStage.Columns)
                if (_dirtyAt < 0f) _dirtyAt = Time.time + UpdateDelay;
        }

        /// <summary>Пересобрать навмеш (сразу — синхронно при старте, потом — в фоне).</summary>
        public void Build(bool async)
        {
            var bounds = new Bounds(transform.position, Size);
            var sources = new List<NavMeshBuildSource>();
            NavMeshBuilder.CollectSources(bounds, Layers, NavMeshCollectGeometry.PhysicsColliders, 0, new List<NavMeshBuildMarkup>(), sources);
            for (int i = sources.Count - 1; i >= 0; i--)
            {
                Component c = sources[i].component;
                if (c == null) continue;
                if (c is CharacterController || c.GetComponentInParent<CCCrewCat>() != null) { sources.RemoveAt(i); continue; }
                // техника с корпусом ездит — её обходят «на ходу» (CCCrewHazards → NavMeshObstacle), в навмеш не впекаем
                NetworkVehicle veh = c.GetComponentInParent<NetworkVehicle>();
                if (veh != null && veh.GetComponent<Rigidbody>() != null) { sources.RemoveAt(i); continue; }
                Rigidbody rb = c.GetComponentInParent<Rigidbody>();
                if (rb != null && !rb.isKinematic) { sources.RemoveAt(i); continue; }
                // v115: меш коллайдера без Read/Write (башня крана, лестницы модели) — в сборке не прочитается и сыпет ошибки.
                // Кран котам не нужен — убрать; остальное — коробкой по границам коллайдера
                NavMeshBuildSource src = sources[i];
                if (src.shape == NavMeshBuildSourceShape.Mesh && src.sourceObject is Mesh m && !m.isReadable)
                {
                    if (c.GetComponentInParent<CCWorkCrane>() != null || !(c is Collider col)) { sources.RemoveAt(i); continue; }
                    Bounds bb = col.bounds;
                    src.shape = NavMeshBuildSourceShape.Box;
                    src.sourceObject = null;
                    src.transform = Matrix4x4.TRS(bb.center, Quaternion.identity, Vector3.one);
                    src.size = bb.size;
                    sources[i] = src;
                }
            }
            NavMeshBuildSettings settings = NavMesh.GetSettingsByID(0);
            settings.agentRadius = 0.25f; settings.agentHeight = 1.0f; settings.agentClimb = 0.6f; settings.agentSlope = 45f;   // v129: бортики плит/пола и щели не режут крышу на островки
            var local = new Bounds(Vector3.zero, Size);
            if (_data == null)
            {
                _data = new NavMeshData(settings.agentTypeID) { position = transform.position, rotation = Quaternion.identity };
                _instance = NavMesh.AddNavMeshData(_data);
            }
            _data.position = transform.position;
            if (async) _op = NavMeshBuilder.UpdateNavMeshDataAsync(_data, settings, sources, local);
            else NavMeshBuilder.UpdateNavMeshData(_data, settings, sources, local);
            _built = true;
            if (Log && !async) Debug.Log($"[Бригады] навмеш построен: источников {sources.Count}", this);
        }

        private void Clear()
        {
            Subscribe(false);
            if (_instance.valid) NavMesh.RemoveNavMeshData(_instance);
            _data = null; _built = false;
        }

        private void OnDisable() { if (_built) Clear(); }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.85f, 0.2f, 0.7f);
            Gizmos.DrawWireCube(transform.position, Size);
        }
    }
}
