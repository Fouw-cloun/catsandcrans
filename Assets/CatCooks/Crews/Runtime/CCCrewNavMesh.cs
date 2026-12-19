using System.Collections.Generic;
using CatCooks.Level;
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
        [Min(0.15f)] public float UpdateDelay = 0.25f;
        [Tooltip("v113b: ещё и просто раз в столько секунд (в фоне) — подхватит то, что появилось в игре: площадку доставки продуктов, " +
                 "передвинутые предметы. 0 — только когда коты что-то построили")]
        [Min(0f)] public float RefreshEvery = 15f;
        public bool Log = true;
        [Tooltip("v133: строить навмеш только слоем у пола котов (крыша-арена): без внутренностей дома, верха комнат и реквизита. " +
                 "Так кот не может «провалиться» на чужой кусок навмеша. Нет арены — вся коробка")]
        public bool RoofOnly = true;
        [Tooltip("v133: слой навмеша: сколько метров ниже и выше пола котов")]
        public Vector2 RoofBand = new Vector2(1.2f, 2.5f);
        [Tooltip("v133: пол крыши — из плана дома (ровные плиты по клеткам), из коллайдеров — только колонны и предметы на крыше")]
        public bool RoofFromPlan = true;
        [Tooltip("v175: печь навмеш также на готовых верхних плитах уголков (+1/+2 этажа выше крыши), чтобы верхолазы работали на разных высотах!")]
        public bool IncludeUpperCorners = true;

        private NavMeshData _data;
        private NavMeshDataInstance _instance;
        private AsyncOperation _op;
        private float _dirtyAt = -1f, _nextRefresh;
        private bool _built, _earlyDeliveryRefreshDone;

        /// <summary>v158: фактическая высота физического пола крыши (для точного монтажа и выкладки инструментов).</summary>
        public static float LastRoofFloorY { get; private set; }
        public static bool HasRoofFloorY { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { LastRoofFloorY = 0f; HasRoofFloorY = false; }

        private static bool Server => InstanceFinder.IsServerStarted;

        private void Update()
        {
            if (!Server)
            {
                if (_built) Clear();
                return;
            }
            if (!_built) { Build(false); Subscribe(true); _earlyDeliveryRefreshDone = false; _nextRefresh = Time.time + 4.2f; return; }
            if (!_earlyDeliveryRefreshDone && Time.time >= _nextRefresh && _dirtyAt < 0f)
            {
                // v173: площадка доставки продуктов спавнится ~через 3 с после старта — пересобираем навмеш сразу после неё!
                _earlyDeliveryRefreshDone = true;
                _nextRefresh = Time.time + Mathf.Min(10f, RefreshEvery > 0f ? RefreshEvery : 10f);
                _dirtyAt = Time.time;
            }
            else if (RefreshEvery > 0f && Time.time >= _nextRefresh && _dirtyAt < 0f) { _nextRefresh = Time.time + RefreshEvery; _dirtyAt = Time.time; }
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
            // v133: только слой у пола котов
            string band = "";
            CCHouseBuild plan = null;
            float roofY = 0f;
            if (RoofOnly)
                foreach (CCHouseBuild hb in CCHouseBuild.All)
                {
                    if (hb == null || !hb.Arena.Ok) continue;
                    roofY = hb.Arena.Rest.y;
                    float topSpan = IncludeUpperCorners ? Mathf.Max(26f, RoofBand.y) : Mathf.Max(1.2f, RoofBand.y);
                    float y0 = roofY - Mathf.Max(0.3f, RoofBand.x), y1 = roofY + topSpan;
                    bounds = new Bounds(new Vector3(transform.position.x, (y0 + y1) * 0.5f, transform.position.z), new Vector3(Size.x, y1 - y0, Size.z));
                    band = $", слой {y0:0.0}…{y1:0.0}";
                    if (RoofFromPlan && hb.House != null) plan = hb;
                    break;
                }
            CityModuleHouse house = plan != null ? plan.House : null;
            // v157/v175: пол котов по ФИЗИКЕ (основная крыша + верхние готовые уголки при IncludeUpperCorners)
            List<Vector3> floor = plan != null ? RoofFloor(plan, IncludeUpperCorners) : null;
            float floorY = roofY;
            if (floor != null && floor.Count > 0)
            {
                // медиану считаем по основной крыше (близкой к roofY), чтобы LastRoofFloorY оставался точным уровнем игрока
                var ys = new List<float>(floor.Count);
                foreach (Vector3 f in floor) if (Mathf.Abs(f.y - roofY) < 2.5f) ys.Add(f.y);
                if (ys.Count == 0) foreach (Vector3 f in floor) ys.Add(f.y);
                ys.Sort();
                floorY = ys[ys.Count / 2];
                LastRoofFloorY = floorY;
                HasRoofFloorY = true;
            }
            var sources = new List<NavMeshBuildSource>();
            NavMeshBuilder.CollectSources(bounds, Layers, NavMeshCollectGeometry.PhysicsColliders, 0, new List<NavMeshBuildMarkup>(), sources);
            int obstacles = 0;
            var skipped = new System.Text.StringBuilder();
            for (int i = sources.Count - 1; i >= 0; i--)
            {
                Component c = sources[i].component;
                if (c == null) continue;
                if (c is Collider trigCol && trigCol.isTrigger) { sources.RemoveAt(i); continue; }   // v133: зоны-триггеры — не пол и не стены
                if (c is CharacterController || c.GetComponentInParent<CCCrewCat>() != null) { sources.RemoveAt(i); continue; }
                // техника с корпусом ездит — её обходят «на ходу» (CCCrewHazards → NavMeshObstacle), в навмеш не впекаем
                NetworkVehicle veh = c.GetComponentInParent<NetworkVehicle>();
                if (veh != null && (veh.GetComponent<Rigidbody>() != null || veh.GetComponentInParent<Rigidbody>() != null)) { sources.RemoveAt(i); continue; }
                if (c.GetComponentInParent<CCLiftGear>() != null) { sources.RemoveAt(i); continue; }
                Rigidbody rb = c.GetComponentInParent<Rigidbody>();
                if (rb != null && !rb.isKinematic) { sources.RemoveAt(i); continue; }
                if (c.GetComponentInParent<CCWorkCrane>() != null) { sources.RemoveAt(i); continue; }   // кран котам не пол и не препятствие
                // v115: меш коллайдера без Read/Write (башня крана, лестницы модели) — в сборке не прочитается и сыпет ошибки.
                // Кран котам не нужен — убрать; остальное — коробкой по границам коллайдера
                NavMeshBuildSource src = sources[i];
                if (src.shape == NavMeshBuildSourceShape.Mesh && src.sourceObject is Mesh m && !m.isReadable)
                {
                    if (!(c is Collider col)) { sources.RemoveAt(i); continue; }
                    Bounds bb = col.bounds;
                    src.shape = NavMeshBuildSourceShape.Box;
                    src.sourceObject = null;
                    src.transform = Matrix4x4.TRS(bb.center, Quaternion.identity, Vector3.one);
                    src.size = bb.size;
                    sources[i] = src;
                }
                if (plan == null) continue;
                // v158: пол крыши строим из плана дома (ниже), а из коллайдеров берём ПРЕПЯТСТВИЯ на крыше:
                // колонны, готовые стены (тонкие и высокие) и предметы/столы кухни. Горизонтальные плиты и общие коробки каркаса отсекаем.
                Collider oc = c as Collider;
                if (oc == null) { sources.RemoveAt(i); continue; }
                Bounds ob = oc.bounds;
                // v169/v175: проверяем пересечение препятствия с основной крышей ИЛИ верхними ярусами уголков!
                float stepH = house != null ? house.Height * Mathf.Abs(house.transform.lossyScale.y) : 10.4f;
                bool hitsAnyLevel = (ob.max.y >= floorY + 0.14f && ob.min.y <= floorY + 1.15f);
                if (!hitsAnyLevel && IncludeUpperCorners)
                {
                    for (int lv = 1; lv <= 2; lv++)
                    {
                        float ly = floorY + stepH * lv;
                        if (ob.max.y >= ly + 0.14f && ob.min.y <= ly + 1.15f) { hitsAnyLevel = true; break; }
                    }
                }
                if (!hitsAnyLevel) { sources.RemoveAt(i); continue; }
                float maxFoot = Mathf.Max(ob.size.x, ob.size.z);
                float minFoot = Mathf.Min(ob.size.x, ob.size.z);
                bool ofHouse = house != null && oc.transform.IsChildOf(house.transform);
                if (ofHouse)
                {
                    // оставляем колонны (<= 1.6 м) И вертикальные стены (тонкие по одной оси <= 1.1 м и выше 0.7 м),
                    // но по-прежнему отсекаем широкие плиты пола и целиковые коробки каркаса
                    bool isWall = minFoot <= 1.1f && ob.size.y >= 0.7f && maxFoot <= 8f;
                    bool isColumn = maxFoot <= 1.6f;
                    if (!isColumn && !isWall) { sources.RemoveAt(i); continue; }
                }
                else
                {
                    // не дом: столы, верстаки, ограждения до 12 м, если это не гигантская плоская плита/земля
                    bool isThinBarrier = minFoot <= 3.5f && maxFoot <= 12f && ob.size.y >= 0.35f;
                    bool isNormalProp = maxFoot <= 6f;
                    if (!isNormalProp && !isThinBarrier)
                    {
                        if (skipped.Length < 400) skipped.Append(oc.name).Append(' ').Append(maxFoot.ToString("0.0")).Append("м; ");
                        sources.RemoveAt(i); continue;
                    }
                }
                src = sources[i];
                // v171: вырезаем с небольшим запасом (+0.14 м) только компактные вертикальные колонны, не раздувая широкие стены/проёмы
                if (ofHouse && maxFoot <= 1.45f)
                {
                    src.shape = NavMeshBuildSourceShape.Box;
                    src.sourceObject = null;
                    src.transform = Matrix4x4.TRS(ob.center, Quaternion.identity, Vector3.one);
                    src.size = new Vector3(ob.size.x + 0.14f, ob.size.y, ob.size.z + 0.14f);
                }
                src.area = 1;                                                                        // «не ходить»: только мешает, сверху не стоять
                sources[i] = src;
                obstacles++;
            }
            int slabs = plan != null ? AddRoofPlan(plan, floor, sources) : 0;
            NavMeshBuildSettings settings = NavMesh.GetSettingsByID(0);
            settings.agentRadius = 0.25f; settings.agentHeight = 1.0f; settings.agentClimb = 0.6f; settings.agentSlope = 45f;   // v129: бортики плит/пола и щели не режут крышу на островки
            var local = new Bounds(bounds.center - transform.position, bounds.size);
            if (_data == null)
            {
                _data = new NavMeshData(settings.agentTypeID) { position = transform.position, rotation = Quaternion.identity };
                _instance = NavMesh.AddNavMeshData(_data);
            }
            _data.position = transform.position;
            if (async) _op = NavMeshBuilder.UpdateNavMeshDataAsync(_data, settings, sources, local);
            else NavMeshBuilder.UpdateNavMeshData(_data, settings, sources, local);
            _built = true;
            if (Log && !async)
            {
                Debug.Log(plan != null
                    ? $"[Бригады] навмеш крыши по плану дома: плит {slabs}, препятствий {obstacles}{band} · v157: пол котов по физике {floorY:0.00} (по чертежу {roofY:0.00}, разница {(floorY - roofY):0.00})" + (skipped.Length > 0 ? $"\n  большие предметы не впечены (обходят на ходу): {skipped}" : "")
                    : $"[Бригады] навмеш построен: источников {sources.Count}{band}", this);
            }
        }

        /// <summary>
        /// v133: пол котов из плана дома: по коробке на каждую клетку этажа под ними, где плита есть (готовая или уже положена).
        /// Дыры (призрачные плиты, стояки без плиты) — пустые. Один ровный пол без щелей и бортиков.
        /// v157: высота коробки — по настоящему полу клетки (RoofFloor), а не по чертежу.
        /// </summary>
        private static int AddRoofPlan(CCHouseBuild site, List<Vector3> floor, List<NavMeshBuildSource> list)
        {
            CityModuleHouse h = site.House;
            if (h == null || floor == null) return 0;
            Vector3 sc = h.transform.lossyScale;
            var size = new Vector3(h.Pitch * Mathf.Abs(sc.x) + 0.06f, 0.4f, h.Pitch * Mathf.Abs(sc.z) + 0.06f);
            foreach (Vector3 top in floor)
                list.Add(new NavMeshBuildSource
                {
                    shape = NavMeshBuildSourceShape.Box,
                    size = size,
                    area = 0,
                    transform = Matrix4x4.TRS(top - h.transform.up * (size.y * 0.5f), h.transform.rotation, Vector3.one)
                });
            return floor.Count;
        }

        /// <summary>v157/v175: верх пола каждой клетки крыши + готовых верхних плит уголков (+1/+2 этажа), где плита уже стоит.</summary>
        private static List<Vector3> RoofFloor(CCHouseBuild site, bool includeUpper)
        {
            var res = new List<Vector3>();
            CityModuleHouse h = site.House;
            if (h == null) return res;
            Physics.SyncTransforms();                                                  // коллайдеры деталей могли добавиться в этом кадре
            int F = site.Arena.Floor;
            int maxCellY = includeUpper ? F + 1 : F - 1;
            float pitch = h.Pitch * Mathf.Abs(h.transform.lossyScale.x);
            foreach (CityModuleHouse.Cell cell in h.Cells)
            {
                if (cell == null || cell.Y < F - 1 || cell.Y > maxCellY) continue;
                if (!site.SlabStands(new Vector3Int(cell.X, cell.Y, cell.Z))) continue;
                Vector3 top = h.transform.TransformPoint(h.LocalPos(cell.X, cell.Y + 1, cell.Z));
                top.y = FloorAt(h, top, top.y, pitch);
                res.Add(top);
            }
            return res;
        }

        /// <summary>
        /// v157: ГДЕ НА САМОМ ДЕЛЕ ПОЛ КЛЕТКИ — там, где стоит игрок. 9 лучей сверху вниз по середине клетки (без краёв, где балки,
        /// бортики и колонны), у каждого — самая верхняя деталь дома; берём среднее по порядку (медиану): одиночные трубы, бортики
        /// и щели между плитами не сбивают. Раньше брался верх плиты НЕ ВЫШЕ чертежа + 0.3 м — а видимый пол (плиты-настил поверх
        /// несущей плиты) выше, и коты ходили по несущей плите, «по пояс в полу».
        /// </summary>
        private static float FloorAt(CityModuleHouse h, Vector3 c, float plan, float pitch)
        {
            var tops = new List<float>(9);
            float o = pitch * 0.3f;
            Vector3 rx = h.transform.right, fz = h.transform.forward;
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    Vector3 p = c + rx * (dx * o) + fz * (dz * o);
                    RaycastHit[] hits = Physics.RaycastAll(p + Vector3.up * 2.5f, Vector3.down, 5.5f, ~0, QueryTriggerInteraction.Ignore);
                    float best = float.MinValue;
                    foreach (RaycastHit hit in hits)
                    {
                        Collider col = hit.collider;
                        if (col == null || !col.transform.IsChildOf(h.transform)) continue;
                        Rigidbody rb = col.attachedRigidbody;
                        if (rb != null && !rb.isKinematic) continue;
                        if (hit.point.y > best) best = hit.point.y;
                    }
                    if (best > float.MinValue) tops.Add(best);
                }
            if (tops.Count < 3) return plan;
            tops.Sort();
            return tops[tops.Count / 2];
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
