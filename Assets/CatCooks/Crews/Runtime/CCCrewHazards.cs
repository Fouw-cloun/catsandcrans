using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace CatCooks.Crews
{
    /// <summary>
    /// ОПАСНОСТИ ДЛЯ КОТОВ (v106, только сервер). Раз в 2 с ищет в сцене тела с Rigidbody:
    ///  • техника (NetworkVehicle) и крупные предметы — получают NavMeshObstacle: стоят — вырезают дыру в навмеше (коты обходят),
    ///    едут — коты обходят их «на ходу» (уклонение агентов);
    ///  • мелкие предметы — коты перепрыгивают или обходят шагом в сторону (решают сами, у каждого свой характер).
    /// Скорость считает по сдвигу позиции (работает и для машины чужого игрока). Отвечает на вопросы котов:
    /// «едет ли на меня техника» (с упреждением), «сбила ли», «что под ногами впереди».
    /// </summary>
    public static class CCCrewHazards
    {
        public enum HazardKind : byte { Tiny = 0, Medium = 1, Big = 2 }

        public sealed class Hazard
        {
            public Rigidbody Body;
            public Transform Root;
            public InteractableItem Item;
            public Collider[] Cols;
            public Collider[] OwnCols;
            public HazardKind Kind;
            public bool Vehicle, Big, Carved;
            public float Radius, Height, BoundsMinY, BoundsMaxY;
            public Bounds LiveBounds;
            public Vector3 Pos, Vel;
            internal Vector3 LastPos, LastBoundsPos;
            internal float NextBoundsAt;
            public float LastNudgeAt;
            internal bool Fresh = true;
            public float Speed => new Vector2(Vel.x, Vel.z).magnitude;
        }

        private static readonly List<Hazard> _all = new List<Hazard>();
        private static readonly HashSet<Rigidbody> _known = new HashSet<Rigidbody>();
        private static readonly HashSet<Transform> _knownRoots = new HashSet<Transform>();
        private static float _nextScan;
        private static int _frame = -1;
        private const float MaxCarve = 9.5f;                      // крупные не-машины вырезаем до 9.5 м
        private const float MaxVehicleCarve = 16.5f;              // v175: ЛЮБАЯ техника (бетоновоз, автокран, самосвал, бульдозер, экскаватор) вырезается ЦЕЛИКОМ одним сплошным блоком без дыр под пузом!
        private const float MaxColliderCarve = 6f;

        public static IReadOnlyList<Hazard> All => _all;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { _all.Clear(); _known.Clear(); _knownRoots.Clear(); _nextScan = 0f; _frame = -1; }

        /// <summary>Обновить (раз в кадр, сколько бы котов ни спросило).</summary>
        public static void Tick()
        {
            if (_frame == Time.frameCount) return;
            _frame = Time.frameCount;
            if (Time.time >= _nextScan) { _nextScan = Time.time + (Time.time < 10f ? 1.5f : 2.5f); Scan(); }
            float dt = Time.deltaTime;
            float now = Time.time;
            for (int i = _all.Count - 1; i >= 0; i--)
            {
                Hazard h = _all[i];
                if (h.Body == null || h.Root == null)
                {
                    _all.RemoveAt(i);
                    continue;
                }
                if (h.Big)
                {
                    Vector3 p = UpdateBounds(h);
                    if (h.Fresh) { h.Fresh = false; h.LastPos = p; }
                    if (dt > 1e-4f)
                    {
                        Vector3 v = (p - h.LastPos) / dt;
                        if (v.sqrMagnitude > 40f * 40f) v = Vector3.zero;                 // телепорт
                        h.Vel = Vector3.Lerp(h.Vel, v, 0.45f);
                    }
                    h.LastPos = p;
                    h.Pos = p;
                }
                else
                {
                    // лёгкие/средние предметы: дёшево читаем центр, а габарит обновляем только если сдвинулся или раз в 1 с (например, бидон лёг на бок)
                    Vector3 p = h.Body.worldCenterOfMass;
                    h.Pos = p;
                    if (h.Fresh || (p - h.LastBoundsPos).sqrMagnitude > 0.06f || now >= h.NextBoundsAt)
                    {
                        h.Fresh = false;
                        h.LastBoundsPos = p;
                        h.NextBoundsAt = now + 1.0f;
                        RefreshSmallBounds(h);
                    }
                }
            }
        }

        private static void RefreshSmallBounds(Hazard h)
        {
            if (h.Cols == null || h.Cols.Length == 0) return;
            bool any = false;
            Bounds b = default;
            for (int i = 0; i < h.Cols.Length; i++)
            {
                Collider c = h.Cols[i];
                if (c == null || !c.enabled || !c.gameObject.activeInHierarchy) continue;
                if (!any) { b = c.bounds; any = true; }
                else b.Encapsulate(c.bounds);
            }
            if (!any) return;
            h.LiveBounds = b;
            h.BoundsMinY = b.min.y;
            h.BoundsMaxY = b.max.y;
            float horiz = Mathf.Max(b.size.x, b.size.z);
            h.Radius = Mathf.Max(0.04f, horiz * 0.5f);
            h.Height = Mathf.Max(0.04f, b.size.y);
            // пересчитываем Tiny/Medium (например, предмет уронили на бок или он вырос)
            if (!h.Big)
            {
                bool isTiny = horiz <= 0.34f && h.Height <= 0.24f && h.Body.mass <= 5f;
                h.Kind = isTiny ? HazardKind.Tiny : HazardKind.Medium;
            }
        }

        private static Vector3 UpdateBounds(Hazard h)
        {
            Collider[] src = (h.OwnCols != null && h.OwnCols.Length > 0) ? h.OwnCols : h.Cols;
            bool any = false;
            Bounds b = default;
            if (src != null)
            {
                for (int i = 0; i < src.Length; i++)
                {
                    Collider c = src[i];
                    if (c == null || !c.enabled || !c.gameObject.activeInHierarchy) continue;
                    if (!any) { b = c.bounds; any = true; }
                    else b.Encapsulate(c.bounds);
                }
            }
            if (!any)
            {
                Vector3 c = h.Body.worldCenterOfMass;
                h.LiveBounds = new Bounds(c, new Vector3(h.Radius * 2f, Mathf.Max(0.3f, h.Height), h.Radius * 2f));
                return c;
            }
            h.LiveBounds = b;
            float horiz = Mathf.Max(b.size.x, b.size.z);
            h.Radius = Mathf.Max(0.2f, horiz * 0.5f);
            h.Height = Mathf.Max(0.2f, b.size.y);
            return b.center;
        }

        private static void Scan()
        {
            // подчищаем уничтоженные тела, чтобы множества не росли бесконечно
            _known.RemoveWhere(r => r == null);
            _knownRoots.RemoveWhere(t => t == null);

            Rigidbody[] bodies = Object.FindObjectsByType<Rigidbody>(FindObjectsSortMode.None);
            foreach (Rigidbody rb in bodies)
            {
                if (rb == null || _known.Contains(rb)) continue;
                _known.Add(rb);
                if (rb.GetComponentInParent<CCCrewCat>() != null) continue;
                if (rb.GetComponentInParent<CharacterController>() != null) continue;
                if (rb.GetComponentInParent<CCWorkCrane>() != null) continue;

                NetworkVehicle veh = rb.GetComponent<NetworkVehicle>();
                if (veh == null) veh = rb.GetComponentInParent<NetworkVehicle>();
                if (veh == null) veh = rb.GetComponentInChildren<NetworkVehicle>();
                bool isPump = rb.name.Contains("Бетононасос") || rb.name.Contains("Concrete pump");
                bool vehicle = veh != null || isPump;
                InteractableItem item = rb.GetComponent<InteractableItem>();
                if (item == null) item = rb.GetComponentInParent<InteractableItem>();
                Transform root = rb.transform;
                if (veh != null)
                {
                    // если у техники несколько кабин/деталей — берём главный Rigidbody корпуса, не дочерние крюки/ковши.
                    // Если у техники вообще нет Rigidbody на корпусе (статичный башенный кран) — это не ездящая машина.
                    Rigidbody vehRb = veh.GetComponent<Rigidbody>();
                    if (vehRb == null) vehRb = veh.GetComponentInParent<Rigidbody>();
                    if (vehRb == null)
                    {
                        vehicle = false;
                        if (rb.isKinematic && item == null) continue;
                    }
                    else
                    {
                        if (vehRb != rb) continue;
                        root = vehRb.transform;
                    }
                }
                else if (isPump)
                {
                    root = rb.transform;
                }
                else if (rb.isKinematic && item == null) continue;                          // статичное не-предмет уже в навмеше; InteractableItem регистрируем сразу (даже если пока в руке!)

                if (_knownRoots.Contains(root)) continue;
                _knownRoots.Add(root);

                var cols = new List<Collider>();
                var ownCols = new List<Collider>();
                foreach (Collider c in root.GetComponentsInChildren<Collider>(true))
                {
                    if (c.isTrigger) continue;
                    if (!vehicle && c.attachedRigidbody != rb) continue;
                    if (c.GetComponentInParent<CCCrewCat>() != null) continue;
                    cols.Add(c);
                    if (c.attachedRigidbody == rb) ownCols.Add(c);
                }
                if (cols.Count == 0) continue;

                // вычисляем базовые границы корпуса (для техники — только коллайдеры самого корпуса)
                List<Collider> refCols = ownCols.Count > 0 ? ownCols : cols;
                Bounds b = refCols[0].bounds;
                for (int i = 1; i < refCols.Count; i++) b.Encapsulate(refCols[i].bounds);

                float horiz = Mathf.Max(b.size.x, b.size.z);
                if (!vehicle && item == null && horiz < 0.04f && b.size.y < 0.03f) continue;
                // v173: техника, ящики/туши доставки продуктов (SupplyCrate, EggCrate, Carcass) и тяжёлые объекты (>= 1.15 м) вырезаются в навмеше;
                // лёгкие ручные инструменты/банки (лопата, молоток, крышка) — НЕ вырезаются, их коты обходят/перепрыгивают!
                string rn = root.name;
                bool isDeliveryCargo = rn.Contains("Crate") || rn.Contains("Carcass") || rn.Contains("Delivery") || rn.Contains("Supply") || rn.Contains("Pallet") || rn.Contains("Поддон");
                bool heavyProp = isDeliveryCargo || item == null || rb.mass >= 25f || horiz > 2.4f;
                bool big = vehicle || isDeliveryCargo || (heavyProp && (horiz > 1.15f || b.size.y > 1.05f));
                HazardKind kind = big
                    ? HazardKind.Big
                    : (horiz <= 0.34f && b.size.y <= 0.24f && rb.mass <= 5f ? HazardKind.Tiny : HazardKind.Medium);

                var h = new Hazard
                {
                    Body = rb,
                    Root = root,
                    Item = item,
                    Cols = cols.ToArray(),
                    OwnCols = ownCols.ToArray(),
                    Kind = kind,
                    Vehicle = vehicle,
                    Big = big,
                    LiveBounds = b,
                    BoundsMinY = b.min.y,
                    BoundsMaxY = b.max.y,
                    Radius = Mathf.Max(0.04f, horiz * 0.5f),
                    Height = Mathf.Max(0.04f, b.size.y),
                    Pos = b.center
                };
                if (big)
                {
                    // v175: для ЛЮБОЙ техники (NetworkVehicle) и рюмки бетона вырезаем ОДИН СПЛОШНОЙ контур корпуса от пола до +3.2 м,
                    // чтобы под брюхом грузовика и между колёсами НЕ оставалось пустых дыр навмеша и коты ВСЕГДА строили маршруты строго в обход техники!
                    float floorY = CCCrewNavMesh.HasRoofFloorY ? CCCrewNavMesh.LastRoofFloorY : b.min.y;
                    bool anyLow = false;
                    Bounds low = default;
                    float floorCut = floorY + (vehicle ? 4.2f : 2.8f);
                    if (vehicle)
                    {
                        // берём общий габарит шасси, колёс и кузова/барабана (игнорируем только высоко задранную стрелу > floorY + 4.2 м)
                        foreach (Collider c in cols)
                        {
                            if (!c.enabled || !c.gameObject.activeInHierarchy) continue;
                            Bounds cb = c.bounds;
                            if (cb.min.y > floorCut) continue;
                            if (!anyLow) { low = cb; anyLow = true; }
                            else low.Encapsulate(cb);
                        }
                        if (!anyLow) low = b;
                        // гарантированно прорезаем навмеш пола насквозь (от floorY - 0.5 м до floorY + 3.2 м), чтобы клиренс грузовика не оставлял проход под ним!
                        low.min = new Vector3(low.min.x, Mathf.Min(low.min.y, floorY - 0.5f), low.min.z);
                        low.max = new Vector3(low.max.x, Mathf.Max(low.max.y, floorY + 3.2f), low.max.z);
                        h.Carved = AddObstacle(h.Root, low, true);
                    }
                    else
                    {
                        foreach (Collider c in refCols)
                        {
                            if (!c.enabled || !c.gameObject.activeInHierarchy) continue;
                            Bounds cb = c.bounds;
                            if (cb.min.y > floorCut) continue;
                            if (!anyLow) { low = cb; anyLow = true; }
                            else low.Encapsulate(cb);
                        }
                        if (!anyLow) low = b;
                        low.min = new Vector3(low.min.x, Mathf.Min(low.min.y, floorY - 0.35f), low.min.z);
                        float lowSpan = Mathf.Max(low.size.x, low.size.z);
                        if (lowSpan <= MaxCarve)
                        {
                            h.Carved = AddObstacle(h.Root, low, false);
                        }
                        else
                        {
                            int carvedParts = 0;
                            foreach (Collider c in refCols)
                            {
                                if (!c.enabled || !c.gameObject.activeInHierarchy) continue;
                                Bounds cb = c.bounds;
                                if (cb.min.y > floorCut) continue;
                                if (Mathf.Max(cb.size.x, cb.size.z) > MaxColliderCarve) continue;
                                if (AddObstacle(c.transform, cb, false)) carvedParts++;
                            }
                            h.Carved = carvedParts > 0;
                        }
                    }
                }
                _all.Add(h);
            }

            // v173: площадка доставки продуктов (SupplyDelivery) появляется через ~3 с после старта как статическая платформа — вырезаем её целиком в навмеше, чтобы коты не бились об её борта и ящики!
            CarveDeliveryZones();
        }

        private static void CarveDeliveryZones()
        {
            GameObject pad = GameObject.Find("SupplyPlatform(Clone)");
            if (pad == null) pad = GameObject.Find("SupplyPlatform");
            if (pad == null) pad = GameObject.Find("SupplyDelivery");
            if (pad == null || _knownRoots.Contains(pad.transform)) return;
            bool any = false;
            Bounds b = default;
            foreach (Collider c in pad.GetComponentsInChildren<Collider>(false))
            {
                if (c == null || c.isTrigger || !c.enabled) continue;
                if (!any) { b = c.bounds; any = true; }
                else b.Encapsulate(c.bounds);
            }
            if (!any || Mathf.Max(b.size.x, b.size.z) < 0.5f) return;
            _knownRoots.Add(pad.transform);
            // расширяем зону площадки на 0.55 м по краям и вверх на 1.5 м, чтобы коты с мешками и техникой уверенно обходили всю доставку
            b.Expand(new Vector3(1.1f, 0f, 1.1f));
            b.max = new Vector3(b.max.x, b.max.y + 1.5f, b.max.z);
            AddObstacle(pad.transform, b);
        }

        private static bool AddObstacle(Transform target, Bounds world, bool isVehicle = false)
        {
            if (target == null) return false;
            NavMeshObstacle existing = target.GetComponent<NavMeshObstacle>();
            if (existing != null)
            {
                if (isVehicle)
                {
                    existing.carving = true;
                    existing.carveOnlyStationary = true;
                    existing.carvingMoveThreshold = 0.2f;
                    existing.carvingTimeToStationary = 0.25f;
                }
                return true;
            }
            // v171/v175: запас добавляем В МИРОВЫХ КООРДИНАТАХ; для техники даём +0.55 м по периметру, чтобы коты всегда шли в чистый обход!
            Vector3 ls = target.lossyScale;
            if (Mathf.Abs(ls.x) < 1e-4f || Mathf.Abs(ls.y) < 1e-4f || Mathf.Abs(ls.z) < 1e-4f) return false;
            float pad = isVehicle ? 0.55f : 0.16f;
            Vector3 e = world.extents + new Vector3(pad, 0f, pad);
            Bounds local = new Bounds(target.InverseTransformPoint(world.center), Vector3.zero);
            for (int i = 0; i < 8; i++)
            {
                Vector3 c = world.center + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z);
                local.Encapsulate(target.InverseTransformPoint(c));
            }
            // жёсткая страховка мирового размера — никогда не вырезаем гигантскую стену
            Vector3 worldSize = new Vector3(
                Mathf.Abs(local.size.x * ls.x),
                Mathf.Abs(local.size.y * ls.y),
                Mathf.Abs(local.size.z * ls.z));
            bool isDeliveryPad = target.name.StartsWith("SupplyPlatform", System.StringComparison.Ordinal) || target.name == "SupplyDelivery";
            float maxAllowed = isDeliveryPad ? 20f : (isVehicle ? MaxVehicleCarve : (MaxCarve + 1.2f));
            if (Mathf.Max(worldSize.x, worldSize.z) > maxAllowed) return false;
            if (worldSize.y < 0.12f) return false;

            NavMeshObstacle o = target.gameObject.AddComponent<NavMeshObstacle>();
            o.shape = NavMeshObstacleShape.Box;
            o.center = local.center;
            o.size = local.size;
            o.carving = true;
            o.carveOnlyStationary = true;
            o.carvingMoveThreshold = 0.25f;
            o.carvingTimeToStationary = 0.35f;
            return true;
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        private static float BoundsDistXZ(Bounds b, Vector3 pt)
        {
            float dx = pt.x < b.min.x ? b.min.x - pt.x : (pt.x > b.max.x ? pt.x - b.max.x : 0f);
            float dz = pt.z < b.min.z ? b.min.z - pt.z : (pt.z > b.max.z ? pt.z - b.max.z : 0f);
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>Лежит ли точка на пути техники в ближайшие horizon секунд (с запасом pad).</summary>
        public static bool OnPath(Vector3 point, Hazard h, float pad, float horizon = 2.2f)
        {
            if (h == null || h.Body == null) return false;
            Vector3 v = Flat(h.Vel);
            float vv = v.sqrMagnitude;
            if (vv < 0.01f) return BoundsDistXZ(h.LiveBounds, point) < pad;
            // проверяем несколько шагов вдоль траектории реального габарита (важно для длинных машин!)
            int steps = 4;
            for (int s = 0; s <= steps; s++)
            {
                float t = horizon * s / steps;
                Bounds shifted = h.LiveBounds;
                shifted.center += v * t;
                if (BoundsDistXZ(shifted, point) < pad) return true;
            }
            return false;
        }

        /// <summary>Едет ли на кота техника: ближайшая по времени угроза и куда отпрыгивать (вбок от её пути).</summary>
        public static bool Threat(Vector3 cat, float catR, float horizon, out Hazard hz, out Vector3 away)
        {
            hz = null; away = Vector3.zero;
            float bestT = float.MaxValue;
            foreach (Hazard h in _all)
            {
                if (!h.Big || h.Body == null) continue;
                Vector3 v = Flat(h.Vel);
                float sp = v.magnitude;
                if (sp < 0.35f) continue;                                                   // v158: реагируем даже на медленно ползущую технику!
                Bounds b = h.LiveBounds;
                if (cat.y < b.min.y - 1.5f || cat.y > b.max.y + 1.5f) continue;
                float curDist = BoundsDistXZ(b, cat);
                if (curDist > 14f + sp * horizon) continue;

                Vector3 p = Flat(cat - b.center);
                float along = Vector3.Dot(p, v) / sp;
                // уже полностью проехала мимо
                if (along < -(h.Radius + 0.6f)) continue;

                // проверяем пересечение коридора (с учётом реального габарита LiveBounds)
                float pad = catR + (h.Vehicle ? 1.25f : 0.95f);
                float hitT = -1f;
                int samples = 5;
                for (int s = 0; s <= samples; s++)
                {
                    float t = horizon * s / samples;
                    Bounds shifted = b;
                    shifted.center += v * t;
                    if (BoundsDistXZ(shifted, cat) <= pad) { hitT = t; break; }
                }
                if (hitT < 0f || hitT >= bestT) continue;

                bestT = hitT;
                hz = h;
                Vector3 perp = new Vector3(-v.z, 0f, v.x) / sp;
                float side = Vector3.Dot(p, perp);
                away = perp * (Mathf.Abs(side) < 0.08f ? 1f : Mathf.Sign(side));
            }
            return hz != null;
        }

        /// <summary>v158: стоячая или медленная крупная помеха прямо по курсу (если не вырезана в навмеше или только остановилась).</summary>
        public static bool BlockedAhead(Vector3 cat, Vector3 dir, float lookAhead, float catR, out Hazard hz, out Vector3 steer)
        {
            hz = null; steer = Vector3.zero;
            dir = Flat(dir);
            if (dir.sqrMagnitude < 1e-4f) return false;
            dir.Normalize();
            float bestD = float.MaxValue;
            Vector3 probe = cat + dir * Mathf.Min(lookAhead, 1.4f);
            foreach (Hazard h in _all)
            {
                if (!h.Big || h.Body == null) continue;
                if (h.Speed >= 0.35f) continue;                                             // движущиеся обрабатывает Threat
                Bounds b = h.LiveBounds;
                if (cat.y < b.min.y - 1.2f || cat.y > b.max.y + 0.8f) continue;
                float dNow = BoundsDistXZ(b, cat);
                float dProbe = BoundsDistXZ(b, probe);
                if (dProbe > catR + 0.45f && dNow > catR + 0.35f) continue;
                if (dProbe > dNow + 0.25f) continue;                                        // кот уже уходит ОТ помехи
                if (dNow >= bestD) continue;
                bestD = dNow;
                hz = h;
                Vector3 perp = new Vector3(-dir.z, 0f, dir.x);
                float side = Vector3.Dot(Flat(cat - b.center), perp);
                steer = perp * (Mathf.Abs(side) < 0.05f ? 1f : Mathf.Sign(side));
            }
            return hz != null;
        }

        /// <summary>Сбила ли кота едущая техника (кот касается её коллайдеров на заметной скорости; медленный кран и подвешенный груз только отпугивают в сторону).</summary>
        public static bool Hit(Vector3 cat, float catR, float catH, out Hazard hz)
        {
            hz = null;
            Vector3 c = cat + Vector3.up * Mathf.Max(0.3f, catH * 0.5f);
            foreach (Hazard h in _all)
            {
                if (!h.Big || h.Body == null) continue;
                // подвешенная на крюке банка (kinematic) и медленно ползущая техника не сбивают котов — коты плавно отходят!
                if (!h.Vehicle && h.Body.isKinematic) continue;
                float minHitSpd = h.Vehicle ? 1.85f : 2.1f;
                if (h.Speed < minHitSpd) continue;
                if (BoundsDistXZ(h.LiveBounds, c) > catR + 1.5f) continue;
                foreach (Collider col in h.Cols)
                {
                    if (col == null || !col.enabled || !col.gameObject.activeInHierarchy) continue;
                    float r = catR + 0.08f;
                    bool touch;
                    if (col is MeshCollider mc && !mc.convex) touch = col.bounds.SqrDistance(c) <= r * r;
                    else touch = (col.ClosestPoint(c) - c).sqrMagnitude <= r * r;
                    if (touch) { hz = h; return true; }
                }
            }
            return false;
        }

        private static bool ActiveFloorItem(Hazard h)
        {
            if (h == null || h.Body == null || h.Root == null || !h.Root.gameObject.activeInHierarchy) return false;
            if (h.Body.isKinematic) return false;
            if (h.Item != null && h.Item.ServerHolder != null) return false;
            return true;
        }

        /// <summary>v158: мелочь под лапами (картошка, котлета, кусок еды) — кот слегка отталкивает её ногой в сторону.</summary>
        public static Hazard TinyUnderFoot(Vector3 cat, Vector3 dir, float catR)
        {
            dir = Flat(dir);
            if (dir.sqrMagnitude < 1e-4f) return null;
            dir.Normalize();
            float now = Time.time;
            Hazard best = null; float bestDist = float.MaxValue;
            foreach (Hazard h in _all)
            {
                if (h.Kind != HazardKind.Tiny || now < h.LastNudgeAt || !ActiveFloorItem(h)) continue;
                if (h.BoundsMinY > cat.y + 0.35f || h.BoundsMaxY < cat.y - 0.15f) continue;
                Vector3 q = Flat(h.Pos - cat);
                float along = Vector3.Dot(q, dir);
                if (along < -0.1f || along > 0.62f) continue;
                float lat = (q - dir * along).magnitude;
                if (lat > catR + h.Radius + 0.12f) continue;
                float d = q.sqrMagnitude;
                if (d < bestDist) { bestDist = d; best = h; }
            }
            return best;
        }

        /// <summary>v177: жёсткая защита от прохода сквозь любую технику (бетононасос, бетоновоз, автокран и др.):
        /// если кот оказался внутри габарита машины — выталкиваем наружу к ближайшему безопасному краю.</summary>
        public static bool PushOutOfVehicles(Vector3 catPos, float catR, out Vector3 safePos)
        {
            safePos = catPos;
            float pad = catR + 0.35f;
            for (int i = 0; i < _all.Count; i++)
            {
                Hazard h = _all[i];
                if (!h.Vehicle || h.Root == null || !h.Root.gameObject.activeInHierarchy) continue;
                Bounds b = h.LiveBounds;
                if (catPos.y < b.min.y - 0.8f || catPos.y > b.max.y + 0.4f) continue;
                float minX = b.min.x - pad, maxX = b.max.x + pad;
                float minZ = b.min.z - pad, maxZ = b.max.z + pad;
                if (catPos.x <= minX || catPos.x >= maxX || catPos.z <= minZ || catPos.z >= maxZ) continue;

                // выбираем ближайшую грань выталкивания наружу
                float dL = catPos.x - minX;
                float dR = maxX - catPos.x;
                float dB = catPos.z - minZ;
                float dF = maxZ - catPos.z;
                Vector3 cand = catPos;
                float best = dL;
                cand.x = minX - 0.35f;
                if (dR < best) { best = dR; cand = new Vector3(maxX + 0.35f, catPos.y, catPos.z); }
                if (dB < best) { best = dB; cand = new Vector3(catPos.x, catPos.y, minZ - 0.35f); }
                if (dF < best) { cand = new Vector3(catPos.x, catPos.y, maxZ + 0.35f); }

                if (NavMesh.SamplePosition(cand, out NavMeshHit nh, 2.2f, NavMesh.AllAreas) && Mathf.Abs(nh.position.y - catPos.y) <= 0.8f)
                    safePos = nh.position;
                else
                    safePos = cand;
                return true;
            }
            return false;
        }

        private static readonly Collider[] _kickBuf = new Collider[24];

        /// <summary>v177: ищет подвижный не-технический предмет перед застрявшим котом (банка бетона <= 35 кг максимум и всё, что меньше),
        /// который кот может слегка отпихнуть ногой, чтобы освободить проход! Тяжёлую технику и рюмки (250 кг) никогда не пинаем.</summary>
        public static bool FindKickableProp(Vector3 catPos, Vector3 dir, float catR, out Rigidbody propRb, out float propMass)
        {
            propRb = null; propMass = 0f;
            dir = Flat(dir);
            if (dir.sqrMagnitude < 1e-4f) dir = Vector3.forward;
            dir.Normalize();

            // 1) сначала проверяем зарегистрированные Hazard (включая банку бетона, бидоны, кастрюли, ведра)
            float bestSq = float.MaxValue;
            for (int i = 0; i < _all.Count; i++)
            {
                Hazard h = _all[i];
                if (h.Vehicle || h.Body == null || h.Body.isKinematic || h.Root == null) continue;
                if (h.Item != null && h.Item.ServerHolder != null) continue;
                if (h.Body.mass > 35f) continue; // максимум банка для бетона (~16 кг), рюмки (250 кг) и техника запрещены!
                if (h.Radius > 1.25f) continue;
                if (Time.time < h.LastNudgeAt) continue;
                if (h.LiveBounds.min.y > catPos.y + 0.9f || h.LiveBounds.max.y < catPos.y - 0.2f) continue;
                float dist = BoundsDistXZ(h.LiveBounds, catPos);
                if (dist > catR + 0.95f) continue;
                Vector3 to = Flat(h.Pos - catPos);
                if (to.sqrMagnitude > 0.01f && Vector3.Dot(to.normalized, dir) < -0.25f) continue;
                if (dist * dist < bestSq)
                {
                    bestSq = dist * dist;
                    propRb = h.Body;
                    propMass = h.Body.mass;
                }
            }
            if (propRb != null) return true;

            // 2) запасная физическая сфера — на случай если свежий физический предмет ещё не попал в Scan()
            int n = Physics.OverlapSphereNonAlloc(catPos + dir * 0.65f + Vector3.up * 0.45f, catR + 0.75f, _kickBuf, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Collider c = _kickBuf[i];
                if (c == null) continue;
                Rigidbody rb = c.attachedRigidbody;
                if (rb == null || rb.isKinematic || rb.mass > 35f) continue;
                if (rb.GetComponentInParent<CCCrewCat>() != null || rb.GetComponentInParent<CharacterController>() != null) continue;
                if (rb.GetComponentInParent<NetworkVehicle>() != null || rb.GetComponentInParent<ConcreteMixer>() != null) continue;
                if (rb.name.Contains("Бетононасос") || rb.name.Contains("Concrete pump") || rb.name.Contains("рюмка")) continue;
                Bounds cb = c.bounds;
                if (Mathf.Max(cb.size.x, cb.size.z) > 2.35f) continue;
                propRb = rb;
                propMass = rb.mass;
                return true;
            }
            return false;
        }

        public static void MarkNudged(Rigidbody rb, float cooldown = 2.4f)
        {
            if (rb == null) return;
            for (int i = 0; i < _all.Count; i++)
                if (_all[i].Body == rb) { _all[i].LastNudgeAt = Time.time + cooldown; return; }
        }

        /// <summary>Средний физический предмет на пути впереди (бидон, кастрюля, ведро, ящик) — перепрыгнуть или обойти.</summary>
        public static Hazard SmallAhead(Vector3 cat, Vector3 dir, float dist, float catR)
        {
            dir = Flat(dir);
            if (dir.sqrMagnitude < 1e-4f) return null;
            dir.Normalize();
            Hazard best = null; float bestAlong = float.MaxValue;
            foreach (Hazard h in _all)
            {
                if (h.Kind != HazardKind.Medium || !ActiveFloorItem(h)) continue;
                // не реагируем на предметы высоко на столе/полке над котом или глубоко под полом
                if (h.BoundsMinY > cat.y + 0.55f || h.BoundsMaxY < cat.y + 0.06f) continue;
                Vector3 q = Flat(h.Pos - cat);
                float along = Vector3.Dot(q, dir);
                if (along < 0.08f || along > dist + h.Radius * 0.5f) continue;
                float lat = (q - dir * along).magnitude;
                if (lat > catR + h.Radius + 0.12f) continue;
                if (along < bestAlong) { bestAlong = along; best = h; }
            }
            return best;
        }
    }
}
