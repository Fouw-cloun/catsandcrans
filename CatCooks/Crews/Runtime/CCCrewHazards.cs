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
        public sealed class Hazard
        {
            public Rigidbody Body;
            public Transform Root;
            public Collider[] Cols;
            public bool Vehicle, Big;
            public float Radius, Height;
            public Vector3 Pos, Vel;
            internal Vector3 LastPos;
            internal bool Fresh = true;
            public float Speed => new Vector2(Vel.x, Vel.z).magnitude;
        }

        private static readonly List<Hazard> _all = new List<Hazard>();
        private static readonly HashSet<Rigidbody> _known = new HashSet<Rigidbody>();
        private static float _nextScan;
        private static int _frame = -1;
        private const float MaxCarve = 6f;                      // v133: больше — не вырезать в навмеше (обходят на ходу)

        public static IReadOnlyList<Hazard> All => _all;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { _all.Clear(); _known.Clear(); _nextScan = 0f; _frame = -1; }

        /// <summary>Обновить (раз в кадр, сколько бы котов ни спросило).</summary>
        public static void Tick()
        {
            if (_frame == Time.frameCount) return;
            _frame = Time.frameCount;
            if (Time.time >= _nextScan) { _nextScan = Time.time + 2f; Scan(); }
            float dt = Time.deltaTime;
            for (int i = _all.Count - 1; i >= 0; i--)
            {
                Hazard h = _all[i];
                if (h.Body == null || h.Root == null) { _all.RemoveAt(i); continue; }
                Vector3 p = h.Body.worldCenterOfMass;
                if (h.Fresh) { h.Fresh = false; h.LastPos = p; }
                if (dt > 1e-4f)
                {
                    Vector3 v = (p - h.LastPos) / dt;
                    if (v.sqrMagnitude > 40f * 40f) v = Vector3.zero;                     // телепорт
                    h.Vel = Vector3.Lerp(h.Vel, v, 0.35f);
                }
                h.LastPos = p; h.Pos = p;
            }
        }

        private static void Scan()
        {
            Rigidbody[] bodies = Object.FindObjectsByType<Rigidbody>(FindObjectsSortMode.None);
            foreach (Rigidbody rb in bodies)
            {
                if (rb == null || _known.Contains(rb)) continue;
                _known.Add(rb);
                if (rb.GetComponentInParent<CCCrewCat>() != null) continue;
                if (rb.GetComponentInParent<CharacterController>() != null) continue;
                NetworkVehicle veh = rb.GetComponentInParent<NetworkVehicle>();
                bool vehicle = veh != null;
                if (vehicle)
                {
                    // у техники — одно тело на машину (корпус на корне машины); крюки, ковши и т.п. — не отдельно.
                    // Без корпуса (башенный кран) — неподвижная, она уже в навмеше
                    if (veh.GetComponent<Rigidbody>() != rb) continue;
                }
                else if (rb.isKinematic) continue;                                          // неподвижное — уже в навмеше

                var cols = new List<Collider>();
                foreach (Collider c in (vehicle ? veh.gameObject : rb.gameObject).GetComponentsInChildren<Collider>(true))
                {
                    if (c.isTrigger) continue;
                    if (!vehicle && c.attachedRigidbody != rb) continue;
                    if (c.GetComponentInParent<CCCrewCat>() != null) continue;
                    cols.Add(c);
                }
                if (cols.Count == 0) continue;
                Bounds b = cols[0].bounds;
                foreach (Collider c in cols) b.Encapsulate(c.bounds);
                float horiz = Mathf.Max(b.size.x, b.size.z);
                if (horiz < 0.15f && b.size.y < 0.15f) continue;                            // мелочь
                bool big = vehicle || horiz > 1.2f || b.size.y > 0.9f;
                var h = new Hazard
                {
                    Body = rb, Root = vehicle ? veh.transform : rb.transform, Cols = cols.ToArray(),
                    Vehicle = vehicle, Big = big, Radius = Mathf.Max(0.15f, horiz * 0.5f), Height = b.size.y,
                    Pos = rb.worldCenterOfMass
                };
                if (big)
                {
                    // v133: вырезать в навмеше — только сам корпус (коллайдеры этого тела) и не больше 6 м.
                    // Раньше коробка охватывала все дочерние коллайдеры (стрела автокрана, ковш, кабели…) и вырезала полкрыши —
                    // коты оказывались на «островках». Крупное — коты обходят «на ходу» рефлексами.
                    bool anyOwn = false; Bounds own = default;
                    foreach (Collider c in cols)
                    {
                        if (c.attachedRigidbody != rb) continue;
                        if (!anyOwn) { own = c.bounds; anyOwn = true; } else own.Encapsulate(c.bounds);
                    }
                    if (anyOwn && Mathf.Max(own.size.x, own.size.z) <= MaxCarve) AddObstacle(h.Root, own);
                    else if (anyOwn) Debug.Log($"[Бригады] «{h.Root.name}» {own.size.x:0.0}×{own.size.z:0.0} м — не вырезаю в навмеше (больше {MaxCarve} м), коты обходят на ходу");
                }
                _all.Add(h);
            }
        }

        private static void AddObstacle(Transform root, Bounds world)
        {
            if (root.GetComponent<NavMeshObstacle>() != null) return;
            Bounds local = new Bounds(root.InverseTransformPoint(world.center), Vector3.zero);
            Vector3 e = world.extents;
            for (int i = 0; i < 8; i++)
            {
                Vector3 c = world.center + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z);
                local.Encapsulate(root.InverseTransformPoint(c));
            }
            NavMeshObstacle o = root.gameObject.AddComponent<NavMeshObstacle>();
            o.shape = NavMeshObstacleShape.Box;
            o.center = local.center;
            o.size = local.size;
            o.carving = true;
            o.carveOnlyStationary = true;
            o.carvingMoveThreshold = 0.2f;
            o.carvingTimeToStationary = 0.5f;
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        /// <summary>Лежит ли точка на пути техники в ближайшие horizon секунд (с запасом pad).</summary>
        public static bool OnPath(Vector3 point, Hazard h, float pad, float horizon = 1.6f)
        {
            Vector3 p = Flat(point - h.Pos), v = Flat(h.Vel);
            float vv = v.sqrMagnitude;
            float t = vv > 0.01f ? Mathf.Clamp(Vector3.Dot(p, v) / vv, 0f, horizon) : 0f;
            return (p - v * t).magnitude < h.Radius + pad;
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
                if (sp < 1f) continue;
                Vector3 p = Flat(cat - h.Pos);
                if (p.magnitude > 16f || Mathf.Abs(cat.y - h.Pos.y) > h.Height + 2f) continue;
                if (Vector3.Dot(p, v) < -h.Radius * sp) continue;                            // уже проехала
                float t = Mathf.Clamp(Vector3.Dot(p, v) / (sp * sp), 0f, horizon);
                float d = (p - v * t).magnitude;
                if (d > h.Radius + catR + 0.8f || t >= bestT) continue;
                bestT = t; hz = h;
                Vector3 perp = new Vector3(-v.z, 0f, v.x) / sp;
                float side = Vector3.Dot(p, perp);
                away = perp * (Mathf.Abs(side) < 0.05f ? 1f : Mathf.Sign(side));
            }
            return hz != null;
        }

        /// <summary>Сбила ли кота едущая техника (кот касается её коллайдеров).</summary>
        public static bool Hit(Vector3 cat, float catR, float catH, out Hazard hz)
        {
            hz = null;
            Vector3 c = cat + Vector3.up * Mathf.Max(0.3f, catH * 0.5f);
            foreach (Hazard h in _all)
            {
                if (!h.Big || h.Body == null || h.Speed < 1.5f) continue;
                if (Flat(c - h.Pos).magnitude > h.Radius + 3f) continue;
                foreach (Collider col in h.Cols)
                {
                    if (col == null || !col.enabled || !col.gameObject.activeInHierarchy) continue;
                    float r = catR + 0.05f;
                    bool touch;
                    if (col is MeshCollider mc && !mc.convex) touch = col.bounds.SqrDistance(c) <= r * r;
                    else touch = (col.ClosestPoint(c) - c).sqrMagnitude <= r * r;
                    if (touch) { hz = h; return true; }
                }
            }
            return false;
        }

        /// <summary>Мелкий предмет на пути впереди (на dist метров, в коридоре кота).</summary>
        public static Hazard SmallAhead(Vector3 cat, Vector3 dir, float dist, float catR)
        {
            dir = Flat(dir);
            if (dir.sqrMagnitude < 1e-4f) return null;
            dir.Normalize();
            Hazard best = null; float bestAlong = float.MaxValue;
            foreach (Hazard h in _all)
            {
                if (h.Big || h.Body == null || h.Body.isKinematic) continue;
                if (Mathf.Abs(h.Pos.y - cat.y) > 1f) continue;
                Vector3 q = Flat(h.Pos - cat);
                float along = Vector3.Dot(q, dir);
                if (along < 0.1f || along > dist) continue;
                if ((q - dir * along).magnitude > catR + h.Radius) continue;
                if (along < bestAlong) { bestAlong = along; best = h; }
            }
            return best;
        }
    }
}
