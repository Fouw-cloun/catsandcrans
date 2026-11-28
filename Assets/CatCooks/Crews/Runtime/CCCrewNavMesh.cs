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
        public bool Log = true;

        private NavMeshData _data;
        private NavMeshDataInstance _instance;
        private AsyncOperation _op;
        private float _dirtyAt = -1f;
        private bool _built;

        private static bool Server => InstanceFinder.IsServerStarted;

        private void Update()
        {
            if (!Server)
            {
                if (_built) Clear();
                return;
            }
            if (!_built) { Build(false); Subscribe(true); return; }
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
                if (rb != null && !rb.isKinematic) sources.RemoveAt(i);
            }
            NavMeshBuildSettings settings = NavMesh.GetSettingsByID(0);
            settings.agentRadius = 0.3f; settings.agentHeight = 1.0f; settings.agentClimb = 0.4f; settings.agentSlope = 40f;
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
            if (Log) Debug.Log($"[Бригады] навмеш {(async ? "обновляется" : "построен")}: источников {sources.Count}", this);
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
