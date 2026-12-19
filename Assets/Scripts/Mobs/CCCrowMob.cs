using System.Collections.Generic;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;
using Food = CatCooks.Food;

/// <summary>
/// v188: ВОРОНА-КЛЕПТОМАНКА — живёт в случайном высоком гнезде (CCCrowNest) на балках,
/// кружит над стройкой, иногда пикирует и утаскивает лежащие предметы/инструменты в гнездо.
///
///  • Выстрел из гвоздемёта (NailProjectile) в обычном состоянии (сидит / кружит / пикирует без добычи):
///      ничего критичного не происходит — просто вылетает облачко чёрных перьев и ворона вздрагивает.
///  • Выстрел, КОГДА ВОРОНА ТАЩИТ ПРЕДМЕТ (CarryToNest):
///      вылетают перья, ворона сразу роняет предмет вниз (физика возвращается) и удирает к гнезду!
///  • Всё, что ворона успела донести в гнездо, остаётся там — игроку нужно забраться и достать.
/// </summary>
public sealed class CCCrowMob : NetworkBehaviour
{
    public enum CrowState : byte { Perch = 0, Circle = 1, Swoop = 2, CarryToNest = 3, Flee = 4 }

    public static readonly List<CCCrowMob> All = new();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        All.Clear();
    }

    [Header("Гнездо и зона охоты")]
    [Tooltip("Гнездо на балке (если пусто — находится CCCrowNest автоматически)")]
    public CCCrowNest nest;
    [Tooltip("Центр кухни/костра для поиска добычи (если пусто — BonfirePit)")]
    public Transform huntCenter;
    [Tooltip("Радиус поиска лежащих предметов от центра кухни, м")]
    public float stealRadius = 34f;
    [Tooltip("Радиус кружения над стройкой, м")]
    public float circleRadius = 11f;
    [Tooltip("Высота кружения над уровнем пола, м")]
    public float cruiseHeightAboveFloor = 11.5f;

    [Header("Ритм краж")]
    [Tooltip("Пауза между попытками стащить предмет, с")]
    public float stealInterval = 20f;
    [Tooltip("Первая кража после старта (чтобы быстро увидеть в деле), с")]
    public float firstStealDelay = 7f;
    [Tooltip("Максимум предметов в гнезде одновременно (дальше просто сидит/кружит)")]
    public int maxItemsInNest = 5;
    [Tooltip("Макс. размер предмета для кражи (по полуразмеру коллайдера), м")]
    public float maxItemExtent = 1.15f;
    [Tooltip("Скорость обычного полёта, м/с")]
    public float flySpeed = 8.5f;
    [Tooltip("Скорость пикирования за предметом, м/с")]
    public float swoopSpeed = 11.5f;
    [Tooltip("Скорость полёта с добычей в гнездо, м/с")]
    public float carrySpeed = 6.2f;

    [Header("Отладка")]
    public bool log = true;

    // ───── сеть ─────
    private readonly SyncVar<byte> _state = new(0);
    public CrowState State => (CrowState)_state.Value;
    public bool IsCarryingItem => _carried != null;
    public InteractableItem CarriedItem => _carried;

    // ───── сервер ─────
    private float _floorY = 165.91f;
    private float _stateUntil;
    private float _nextStealAt;
    private float _circleAngle;
    private float _circleDir = 1f;
    private float _lastShotTime = -10f;
    private float _swoopDeadline;
    private InteractableItem _targetItem;
    private InteractableItem _carried;
    private Rigidbody _carriedRb;
    private Vector3 _nestAnchor;
    private bool _snappedToFinalNest;

    // ───── визуал (у всех) ─────
    private Transform _model, _body, _head, _beakLower, _wingL, _wingR, _tail;
    private ParticleSystem _feathers;
    private readonly Dictionary<Transform, Quaternion> _rest = new();
    private Vector3 _lastPos;
    private float _flapPhase, _flinchUntil, _cawPhase;
    private CrowState _shownState;

    private void Awake()
    {
        _model = transform.Find("Model");
        if (_model != null)
        {
            _body = Deep(_model, "Body");
            _head = Deep(_model, "Head");
            _beakLower = Deep(_model, "BeakLower");
            _wingL = Deep(_model, "WingL");
            _wingR = Deep(_model, "WingR");
            _tail = Deep(_model, "Tail");
            foreach (Transform t in new[] { _body, _head, _beakLower, _wingL, _wingR, _tail })
                if (t != null) _rest[t] = t.localRotation;
        }
        _feathers = GetComponentInChildren<ParticleSystem>(true);
        _lastPos = transform.position;
    }

    private static Transform Deep(Transform root, string name)
    {
        if (root == null) return null;
        if (root.name == name) return root;
        for (int i = 0; i < root.childCount; i++)
        {
            Transform r = Deep(root.GetChild(i), name);
            if (r != null) return r;
        }
        return null;
    }

    private void OnEnable()
    {
        if (!All.Contains(this)) All.Add(this);
    }

    private void OnDisable()
    {
        All.Remove(this);
        if (IsServerInitialized && _carried != null) ReleaseCarriedItem(Vector3.zero);
    }

    public override void OnStopServer()
    {
        if (_carried != null) ReleaseCarriedItem(Vector3.zero);
        base.OnStopServer();
    }

    public override void OnStartServer()
    {
        base.OnStartServer();
        if (nest == null) nest = Object.FindFirstObjectByType<CCCrowNest>();
        if (huntCenter == null)
        {
            var bf = Object.FindFirstObjectByType<CatCooks.Food.Tools.BonfirePit>();
            if (bf != null) huntCenter = bf.transform;
        }
        if (huntCenter != null) _floorY = huntCenter.position.y;

        _nestAnchor = nest != null ? nest.PerchPoint : transform.position;
        transform.SetPositionAndRotation(_nestAnchor, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
        _circleAngle = Random.Range(0f, Mathf.PI * 2f);
        _circleDir = Random.value < 0.5f ? 1f : -1f;
        _nextStealAt = Time.time + firstStealDelay;
        Set(CrowState.Perch, Random.Range(3.5f, 6.0f));
        if (log) Debug.Log($"[Ворона] прилетела на гнездо {_nestAnchor:F1}", this);
    }

    // ═════════════════════════ ПОПАДАНИЕ ВЫСТРЕЛА (ГВОЗДЕМЁТ И ПР.) ═════════════════════════

    [Server]
    public bool ServerOnShot(Vector3 hitPos, Vector3 shotDir)
    {
        if (!IsServerInitialized) return false;
        if (Time.time - _lastShotTime < 0.22f) return false;
        _lastShotTime = Time.time;

        bool wasCarrying = _carried != null;
        if (wasCarrying)
        {
            string itemName = _carried.name;
            Vector3 dropVel = shotDir.sqrMagnitude > 0.01f ? shotDir.normalized * 1.8f + Vector3.down * 1.2f : Vector3.down * 1.5f;
            ReleaseCarriedItem(dropVel);
            _targetItem = null;
            _nextStealAt = Time.time + stealInterval * Random.Range(0.9f, 1.3f);
            Set(CrowState.Flee, 4.5f);
            RpcFeatherBurst(hitPos, true);
            if (log) Debug.Log($"[Ворона] 🪶 ПОПАДАНИЕ при переноске! Выронила «{itemName}» и удирает к гнезду!", this);
            return true;
        }

        // В обычном состоянии — просто летят перья и лёгкое вздрагивание!
        RpcFeatherBurst(hitPos, false);
        if (log) Debug.Log($"[Ворона] 🪶 попадание в обычном состоянии ({State}) — полетели перья, вороне хоть бы хны!", this);
        return true;
    }

    [ObserversRpc]
    private void RpcFeatherBurst(Vector3 at, bool droppedLoot)
    {
        _flinchUntil = Time.time + (droppedLoot ? 0.55f : 0.35f);
        if (_feathers != null)
        {
            _feathers.transform.position = Vector3.Lerp(transform.position, at, 0.4f);
            _feathers.Emit(droppedLoot ? 24 : 13);
        }
    }

    private void OnTriggerEnter(Collider other)
    {
        if (!IsServerInitialized || other == null) return;
        NailProjectile nail = other.GetComponentInParent<NailProjectile>();
        if (nail != null)
        {
            Rigidbody nrb = nail.GetComponent<Rigidbody>();
            Vector3 vel = nrb != null ? nrb.linearVelocity : nail.transform.forward;
            ServerOnShot(nail.transform.position, vel);
            if (nail.NetworkObject != null && nail.NetworkObject.IsSpawned)
                nail.Despawn();
        }
    }

    // ═════════════════════════ СЕРВЕР: ПОВЕДЕНИЕ ═════════════════════════

    private void Set(CrowState s, float seconds)
    {
        _state.Value = (byte)s;
        _stateUntil = Time.time + seconds;
    }

    private void Update()
    {
        if (IsServerInitialized) ServerTick(Time.deltaTime);
        if (IsClientInitialized || IsServerInitialized) Animate(Time.deltaTime);
    }

    private void ServerTick(float dt)
    {
        if (nest != null)
        {
            _nestAnchor = nest.PerchPoint;
            if (nest.SpotFinalized && !_snappedToFinalNest)
            {
                _snappedToFinalNest = true;
                if (State == CrowState.Perch) transform.position = _nestAnchor;
            }
        }

        switch (State)
        {
            case CrowState.Perch: TickPerch(dt); break;
            case CrowState.Circle: TickCircle(dt); break;
            case CrowState.Swoop: TickSwoop(dt); break;
            case CrowState.CarryToNest: TickCarry(dt); break;
            case CrowState.Flee: TickFlee(dt); break;
        }
    }

    private void TickPerch(float dt)
    {
        // Плавно сидим на краю гнезда
        transform.position = Vector3.MoveTowards(transform.position, _nestAnchor, 6f * dt);

        if (Time.time >= _nextStealAt)
        {
            if (TryStartRaid()) return;
            _nextStealAt = Time.time + 6f;
        }

        if (Time.time >= _stateUntil)
        {
            _circleDir = Random.value < 0.5f ? 1f : -1f;
            Set(CrowState.Circle, Random.Range(7f, 13f));
        }
    }

    private void TickCircle(float dt)
    {
        Vector3 center = huntCenter != null ? huntCenter.position : _nestAnchor;
        _circleAngle += _circleDir * (flySpeed / Mathf.Max(5f, circleRadius)) * dt;
        float cruiseY = Mathf.Max(_floorY + cruiseHeightAboveFloor, _nestAnchor.y + 1.8f);
        Vector3 desired = new Vector3(
            center.x + Mathf.Cos(_circleAngle) * circleRadius,
            cruiseY + Mathf.Sin(_circleAngle * 2f) * 1.1f,
            center.z + Mathf.Sin(_circleAngle) * circleRadius);

        FlyTowards(desired, flySpeed, dt, 180f);

        if (Time.time >= _nextStealAt)
        {
            if (TryStartRaid()) return;
            _nextStealAt = Time.time + 6f;
        }

        if (Time.time >= _stateUntil)
        {
            Set(CrowState.Flee, 6f); // возвращается посидеть на гнездо
        }
    }

    private bool TryStartRaid()
    {
        if (nest != null && nest.CountStashedItems() >= maxItemsInNest) return false;
        InteractableItem cand = FindStealableItem();
        if (cand == null) return false;

        _targetItem = cand;
        _swoopDeadline = Time.time + 9f;
        Set(CrowState.Swoop, 9f);
        if (log) Debug.Log($"[Ворона] высмотрела «{cand.name}» — пикирует за добычей!", this);
        return true;
    }

    private void TickSwoop(float dt)
    {
        if (!CanSteal(_targetItem) || Time.time >= _swoopDeadline)
        {
            _targetItem = null;
            _nextStealAt = Time.time + 8f;
            Set(CrowState.Flee, 5f);
            return;
        }

        Vector3 grabPt = _targetItem.transform.position + Vector3.up * 0.35f;
        FlyTowards(grabPt, swoopSpeed, dt, 360f);

        if ((transform.position - grabPt).sqrMagnitude <= 0.65f * 0.65f)
        {
            GrabTargetItem();
        }
    }

    private void GrabTargetItem()
    {
        if (!CanSteal(_targetItem))
        {
            _targetItem = null;
            Set(CrowState.Flee, 4f);
            return;
        }

        _carried = _targetItem;
        _targetItem = null;
        _carried.PickupLocked = true;
        if (_carried.NetworkObject != null && _carried.NetworkObject.Owner.IsValid)
            _carried.NetworkObject.RemoveOwnership();

        _carriedRb = _carried.GetComponent<Rigidbody>();
        if (_carriedRb != null)
        {
            _carriedRb.isKinematic = true;
            _carriedRb.linearVelocity = Vector3.zero;
            _carriedRb.angularVelocity = Vector3.zero;
        }

        Set(CrowState.CarryToNest, 16f);
        if (log) Debug.Log($"[Ворона] сцапала «{_carried.name}» и несёт в гнездо! Стреляй, чтобы выронила!", this);
    }

    private void TickCarry(float dt)
    {
        if (_carried == null || !_carried)
        {
            _carried = null;
            _carriedRb = null;
            Set(CrowState.Flee, 4f);
            return;
        }

        Vector3 dropTarget = nest != null ? nest.DropPoint + Vector3.up * 0.45f : _nestAnchor + Vector3.up * 0.45f;
        // Сначала набирает высоту, если слишком низко и далеко от гнезда — чтобы не чертить предметом по столам
        Vector3 flat = dropTarget - transform.position; flat.y = 0f;
        Vector3 waypoint = dropTarget;
        if (flat.magnitude > 4.5f && transform.position.y < dropTarget.y - 1.0f)
            waypoint = new Vector3(dropTarget.x, dropTarget.y + 1.5f, dropTarget.z);

        FlyTowards(waypoint, carrySpeed, dt, 220f);

        // Тащим предмет ровно под лапками/клювом (под масштаб вороны 1.5x)
        Vector3 holdPos = transform.position + Vector3.down * 0.44f + transform.forward * 0.22f;
        _carried.transform.SetPositionAndRotation(holdPos, transform.rotation);

        if ((transform.position - dropTarget).sqrMagnitude <= 0.75f * 0.75f || Time.time >= _stateUntil)
        {
            string itemName = _carried.name;
            Vector3 nestDrop = nest != null ? nest.DropPoint : _nestAnchor;
            _carried.transform.position = nestDrop;
            ReleaseCarriedItem(Vector3.down * 0.4f);
            _nextStealAt = Time.time + stealInterval * Random.Range(0.8f, 1.25f);
            Set(CrowState.Perch, Random.Range(4.5f, 8.5f));
            if (log) Debug.Log($"[Ворона] ✔ спрятала «{itemName}» в гнезде на балке {nestDrop:F1}! Теперь доставать сверху!", this);
        }
    }

    private void TickFlee(float dt)
    {
        FlyTowards(_nestAnchor, flySpeed * 1.15f, dt, 280f);
        if ((transform.position - _nestAnchor).sqrMagnitude <= 0.45f * 0.45f || Time.time >= _stateUntil)
        {
            transform.position = _nestAnchor;
            Set(CrowState.Perch, Random.Range(4f, 7.5f));
        }
    }

    private void ReleaseCarriedItem(Vector3 extraVelocity)
    {
        if (_carried == null) return;
        InteractableItem item = _carried;
        Rigidbody rb = _carriedRb;
        _carried = null;
        _carriedRb = null;

        item.PickupLocked = false;
        if (rb != null)
        {
            rb.isKinematic = false;
            rb.linearVelocity = extraVelocity;
            rb.angularVelocity = new Vector3(Random.Range(-3f, 3f), Random.Range(-3f, 3f), Random.Range(-3f, 3f));
        }
    }

    private void FlyTowards(Vector3 target, float speed, float dt, float turnDegPerSec)
    {
        Vector3 to = target - transform.position;
        float dist = to.magnitude;
        if (dist < 0.001f) return;
        Vector3 dir = to / dist;
        Vector3 flatDir = new Vector3(dir.x, 0f, dir.z);
        if (flatDir.sqrMagnitude > 0.001f)
        {
            float pitch = Mathf.Clamp(-Mathf.Asin(Mathf.Clamp(dir.y, -0.85f, 0.85f)) * Mathf.Rad2Deg, -38f, 38f);
            Quaternion look = Quaternion.LookRotation(flatDir.normalized, Vector3.up) * Quaternion.Euler(pitch, 0f, 0f);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, look, turnDegPerSec * dt);
        }
        float step = Mathf.Min(dist, speed * dt);
        transform.position += dir * step;
    }

    // ───── поиск добычи ─────

    private InteractableItem FindStealableItem()
    {
        Vector3 center = huntCenter != null ? huntCenter.position : _nestAnchor;
        float maxSq = stealRadius * stealRadius;
        InteractableItem best = null;
        float bestScore = -1f;

        InteractableItem[] all = Object.FindObjectsByType<InteractableItem>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < all.Length; i++)
        {
            InteractableItem item = all[i];
            if (!CanSteal(item)) continue;
            Vector3 d = item.transform.position - center; d.y = 0f;
            float sq = d.sqrMagnitude;
            if (sq > maxSq) continue;

            // Блестящие инструменты — любимая добыча вороны, но и мелкие предметы/еду тоже таскает!
            string nm = item.name.ToLowerInvariant();
            float shinyBonus = (nm.Contains("wrench") || nm.Contains("ключ") || nm.Contains("trowel") || nm.Contains("мастер") ||
                                nm.Contains("scoop") || nm.Contains("лопат") || nm.Contains("ladle") || nm.Contains("полов") ||
                                nm.Contains("thermo") || nm.Contains("щуп") || nm.Contains("hammer") || nm.Contains("молот") ||
                                nm.Contains("knife") || nm.Contains("нож") || nm.Contains("spoon") || nm.Contains("ложк"))
                               ? 25f : 8f;

            float score = shinyBonus - Mathf.Sqrt(sq) * 0.6f + Random.Range(0f, 6f);
            if (score > bestScore) { bestScore = score; best = item; }
        }
        return best;
    }

    private bool CanSteal(InteractableItem item)
    {
        if (item == null || !item || !item.IsServerInitialized) return false;
        if (!item.CanPickup || item.IsHeldNet || item.ServerHolder != null || item.PickupLocked) return false;
        if (item is NetworkVehicle || item is VehicleItem || item is PushCart || item is FoodCart) return false;
        if (item is NailGunItem) return false; // гвоздемёт не воруем, чтобы игрок всегда мог отстреливаться!
        if (item.GetComponent<Food.Cookware>() != null) return false; // тяжёлые кастрюли/сковороды не по силам вороне
        if (nest != null && nest.ContainsPosition(item.transform.position, 1.85f)) return false;

        // Проверяем, что предмет на рабочей высоте кухни/столов (а не улетел в бездну или уже на верхних балках)
        float y = item.transform.position.y;
        if (y < _floorY - 0.6f || y > _floorY + 3.5f) return false;

        Rigidbody rb = item.GetComponent<Rigidbody>();
        if (rb == null || rb.mass > 12f) return false;

        Collider col = item.GetComponentInChildren<Collider>(false);
        if (col != null)
        {
            Vector3 ext = col.bounds.extents;
            if (Mathf.Max(ext.x, Mathf.Max(ext.y, ext.z)) > maxItemExtent) return false;
        }
        return true;
    }

    // ═════════════════════════ ВИД И АНИМАЦИЯ (у всех) ═════════════════════════

    private void Animate(float dt)
    {
        if (_model == null) return;
        if (_shownState != State) _shownState = State;

        Vector3 pos = transform.position;
        float speed = dt > 0f ? (pos - _lastPos).magnitude / dt : 0f;
        _lastPos = pos;

        float t = Time.time;
        bool flinch = t < _flinchUntil;
        float wingDeg = 0f, wingFoldY = 0f, bodyPitch = 0f, headYaw = 0f, headPitch = 0f, beakOpen = 0f, tailPitch = 0f;

        switch (State)
        {
            case CrowState.Perch:
            {
                wingDeg = -62f; // сложены вдоль спины
                wingFoldY = 18f;
                bodyPitch = -14f;
                headYaw = Mathf.Sin(t * 1.4f) * 38f;
                headPitch = Mathf.Sin(t * 2.1f) * 10f;
                // Периодическое карканье (раз в ~4 секунды)
                _cawPhase = (t * 0.25f) % 1f;
                if (_cawPhase > 0.82f)
                {
                    float c = Mathf.Sin((_cawPhase - 0.82f) / 0.18f * Mathf.PI * 3f);
                    beakOpen = Mathf.Max(0f, c) * 28f;
                    headPitch = -14f * Mathf.Max(0f, c);
                }
                tailPitch = -12f;
                break;
            }
            case CrowState.Swoop:
            {
                wingDeg = -28f + Mathf.Sin(t * 16f) * 8f; // крылья прижаты в пике
                wingFoldY = 26f;
                bodyPitch = 18f;
                headPitch = -12f;
                tailPitch = 14f;
                break;
            }
            case CrowState.Circle:
            case CrowState.CarryToNest:
            case CrowState.Flee:
            {
                float rate = State == CrowState.CarryToNest ? 16f : (State == CrowState.Flee ? 18f : 11f);
                _flapPhase += dt * rate;
                // В Circle чередуем взмахи и короткое парение
                bool glide = State == CrowState.Circle && Mathf.Sin(t * 0.85f) > 0.35f;
                wingDeg = glide ? 10f + Mathf.Sin(t * 3f) * 4f : Mathf.Sin(_flapPhase) * 46f;
                bodyPitch = State == CrowState.CarryToNest ? 6f : 0f;
                headPitch = State == CrowState.CarryToNest ? 12f : -4f;
                tailPitch = -Mathf.Sin(_flapPhase) * 8f;
                break;
            }
        }

        if (flinch)
        {
            float shake = Mathf.Sin(t * 55f);
            wingDeg += 35f + shake * 22f;
            beakOpen = 32f;
            bodyPitch += shake * 12f;
        }

        Rot(_body, Quaternion.Euler(bodyPitch, 0f, 0f));
        Rot(_head, Quaternion.Euler(headPitch, headYaw, 0f));
        Rot(_beakLower, Quaternion.Euler(beakOpen, 0f, 0f));
        Rot(_wingL, Quaternion.Euler(0f, -wingFoldY, wingDeg));
        Rot(_wingR, Quaternion.Euler(0f, wingFoldY, -wingDeg));
        Rot(_tail, Quaternion.Euler(tailPitch, 0f, 0f));
    }

    private void Rot(Transform tr, Quaternion add)
    {
        if (tr == null || !_rest.TryGetValue(tr, out Quaternion r)) return;
        tr.localRotation = Quaternion.Slerp(tr.localRotation, r * add, 0.35f);
    }
}
