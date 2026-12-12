using FishNet.Object;
using UnityEngine;

/// <summary>
/// v86. СТОРОЖ ТЕЛА ПРЕДМЕТА. Вешается сам (InteractableItem.Awake) на всё, что берут в руки, — кроме техники и тачек.
///
/// У КЛИЕНТА (не хост):
///   • чужой / лежащий предмет — КИНЕМАТИЧЕСКИЙ: его двигает только сервер через NetworkTransform.
///     Раньше физика клиента спорила с сетью: предмет дрожал, «висел» в воздухе, проваливался у одного игрока.
///   • свой в руке — тоже кинематический (рука ставит его сама, гравитация не тянет между кадрами).
///
/// НА СЕРВЕРЕ:
///   • летит быстро — непрерывная проверка столкновений (не пролетает сквозь стены и тонкие полы);
///   • мягкое выталкивание (Item Depenetration): застрял в другом — вылезает, а не выстреливает;
///   • провалился под мир — возвращается на последнее место, где спокойно лежал;
///   • застрял в полу/стене дольше секунды — вытаскивается наружу (или на последнее хорошее место);
///   • держатель вышел из игры / рука его потеряла — предмет отпускается (не висит в воздухе без физики).
/// </summary>
[DisallowMultipleComponent]
public sealed class ItemBodyGuard : MonoBehaviour
{
    public static bool Enabled = true;
    /// <summary>Ниже последнего хорошего места на столько — «провалился».</summary>
    public static float FallLimit = 25f;
    public static bool Log = true;
    /// <summary>v93: предмет (не еда) легче FeatherMass кг — «пушинка», в игре получает MinMass.</summary>
    public static float FeatherMass = 0.05f, MinMass = 0.3f;

    private Rigidbody _rb;
    private NetworkObject _nob;
    private InteractableItem _item;
    private Collider[] _cols;
    private bool _isFood;
    private CraneLoad _crane;

    private bool _clientForced, _savedKin;
    private RigidbodyInterpolation _savedInterp;

    private CollisionDetectionMode _baseMode;
    private float _fastUntil;

    private Vector3 _safePos;
    private Quaternion _safeRot;
    private bool _hasSafe;
    private Vector3 _spawnPos;
    private Quaternion _spawnRot;
    private float _next, _stuckT, _burstLogAt;
    private int _rescues;
    private static readonly Collider[] _buf = new Collider[24];

    public static void Attach(GameObject go)
    {
        if (go == null || go.GetComponent<Rigidbody>() == null || go.GetComponent<ItemBodyGuard>() != null) return;
        go.AddComponent<ItemBodyGuard>();
    }

    private void Awake()
    {
        _rb = GetComponent<Rigidbody>();
        _nob = GetComponent<NetworkObject>();
        if (_nob == null) _nob = GetComponentInParent<NetworkObject>();
        _item = GetComponent<InteractableItem>();
        _isFood = GetComponent<CatCooks.Food.FoodPiece>() != null;
        _crane = GetComponentInParent<CraneLoad>();
        _cols = PhysicsStability.SolidColliders(gameObject);
        if (_rb != null)
        {
            _baseMode = _rb.collisionDetectionMode;
            if (_rb.maxDepenetrationVelocity > PhysicsStability.ItemDepenetration) _rb.maxDepenetrationVelocity = PhysicsStability.ItemDepenetration;
            // v93: «пушинка» (кастрюля весила 18 г) — в игре хотя бы 300 г, даже если «Физика → Массы» ещё не запускали
            if (_rb.mass < FeatherMass && !_isFood && GetComponent("EggItem") == null)
            {
                if (Log) Debug.LogWarning($"[Стабильность] «{name}»: масса {_rb.mass:0.###} кг — слишком лёгкий, ставлю {MinMass} (CatCooks → Физика → Массы)", this);
                _rb.mass = MinMass;
            }
        }
        _spawnPos = transform.position; _spawnRot = transform.rotation;
        _next = Time.time + Random.Range(0.2f, 0.7f);                 // проверки вразнобой, не все в один кадр
    }

    private void FixedUpdate()
    {
        if (!Enabled || _rb == null || _nob == null) return;
        if (_nob.IsServerInitialized) ServerFlight();
        else if (_nob.IsClientInitialized) ClientBody();
    }

    private void Update()
    {
        if (!Enabled || _rb == null || _nob == null || !_nob.IsServerInitialized) return;
        if (Time.time < _next) return;
        _next = Time.time + 0.5f;
        ServerWatch();
    }

    // ───────────────────────── КЛИЕНТ ─────────────────────────

    private void ClientBody()
    {
        bool own = _nob.IsOwner;
        bool held = _item != null && _item.IsHeldNet;
        bool wantKin = !own || held;
        if (wantKin)
        {
            if (!_rb.isKinematic)
            {
                if (!_clientForced) { _savedKin = false; _savedInterp = _rb.interpolation; }
                _rb.isKinematic = true;
                _rb.interpolation = RigidbodyInterpolation.None;      // двигает сеть/рука — интерполяция RB только мешает
                _clientForced = true;
            }
        }
        else if (_clientForced)
        {
            _rb.isKinematic = _savedKin;
            _rb.interpolation = _savedInterp;
            _clientForced = false;
        }
    }

    // ───────────────────────── СЕРВЕР ─────────────────────────

    /// <summary>Скачок скорости за один шаг физики при касании — больше этого считается «взрывом» (выталкивание, зажало), м/с.</summary>
    public static float BurstLimit = 7f;
    private Vector3 _prevV;
    private float _touchAt = -10f;

    private void OnCollisionEnter(Collision c) { _touchAt = Time.fixedTime; }

    private void ServerFlight()
    {
        if (_rb.isKinematic)
        {
            _prevV = Vector3.zero;
            if (_rb.collisionDetectionMode != _baseMode && _baseMode != CollisionDetectionMode.ContinuousDynamic && _baseMode != CollisionDetectionMode.Continuous)
                _rb.collisionDetectionMode = _baseMode;
            return;
        }
        // «взрыв»: касается чего-то и скорость прыгнула за один шаг (вытолкнуло из пола/соседа, зажало) — гасим скачок
        Vector3 v = _rb.linearVelocity;
        Vector3 dv = v - _prevV;
        if (Time.time > _fastUntil && Time.fixedTime - _touchAt < 0.05f && dv.sqrMagnitude > BurstLimit * BurstLimit)
        {
            v = _prevV + Vector3.ClampMagnitude(dv, 3f);
            _rb.linearVelocity = v;
            if (_rb.angularVelocity.sqrMagnitude > 100f) _rb.angularVelocity = _rb.angularVelocity.normalized * 10f;
            if (Log && Time.time > _burstLogAt) { _burstLogAt = Time.time + 2f; Debug.Log($"[Стабильность] «{name}»: погашен рывок {dv.magnitude:0.0} м/с (выталкивание)", this); }
        }
        _prevV = v;
        float v2 = v.sqrMagnitude;
        if (v2 > 9f)                                                   // > 3 м/с — непрерывная проверка
        {
            if (_rb.collisionDetectionMode == CollisionDetectionMode.Discrete) _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            _fastUntil = Time.time + 1f;
        }
        else if (Time.time > _fastUntil && _rb.collisionDetectionMode != _baseMode)
            _rb.collisionDetectionMode = _baseMode;
    }

    /// <summary>Сервер сразу после броска: непрерывная проверка с первого кадра.</summary>
    public void ServerFastNow()
    {
        if (_rb == null || _rb.isKinematic) return;
        if (_rb.collisionDetectionMode == CollisionDetectionMode.Discrete) _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        _fastUntil = Time.time + 1.5f;
        _stuckT = 0f;
    }

    /// <summary>Запасная точка после отпускания предмета, который начинал игру на креплении.</summary>
    public void ServerRememberReleasePose()
    {
        if (_rb == null || _nob == null || !_nob.IsServerInitialized) return;
        _spawnPos = _rb.position;
        _spawnRot = _rb.rotation;
        _hasSafe = false;
        _stuckT = 0f;
        _rescues = 0;
    }

    private void ServerWatch()
    {
        // держатель пропал — отпустить (иначе висит в воздухе кинематическим и без коллайдеров)
        if (_item != null && _item.ServerHolderLost)
        {
            if (Log) Debug.Log($"[Стабильность] «{name}»: держатель пропал — предмет отпущен", this);
            _item.ServerReleaseOrphan();
            return;
        }
        if (_rb.isKinematic) { _stuckT = 0f; return; }
        if (_crane != null && _crane.IsAttached) { _stuckT = 0f; return; }     // на кране — его ведёт трос

        Vector3 pos = _rb.position;
        // провалился под мир
        float floorY = (_hasSafe ? _safePos.y : _spawnPos.y) - FallLimit;
        if (pos.y < floorY || float.IsNaN(pos.x))
        {
            Rescue("провалился под мир");
            return;
        }

        bool slow = _rb.linearVelocity.sqrMagnitude < 0.04f;
        float pen = Penetration(out Vector3 push);
        if (pen > 0.04f)
        {
            _stuckT += 0.5f;
            if (_stuckT >= 1f)
            {
                if (pen > 0.6f && _hasSafe) { Rescue($"застрял глубоко ({pen:0.00} м)"); return; }
                Vector3 p = pos + Vector3.ClampMagnitude(push * 1.05f, 0.6f);
                _rb.position = p; transform.position = p;
                _rb.linearVelocity = Vector3.zero; _rb.angularVelocity = Vector3.zero;
                _stuckT = 0f;
                if (Log) Debug.Log($"[Стабильность] «{name}»: застрял на {pen:0.00} м — вытащен", this);
            }
            return;
        }
        _stuckT = 0f;
        if (slow && Grounded(pos)) { _safePos = pos; _safeRot = _rb.rotation; _hasSafe = true; _rescues = 0; }
    }

    private void Rescue(string why)
    {
        _rescues++;
        Vector3 p = (_hasSafe ? _safePos : _spawnPos) + Vector3.up * 0.25f;
        Quaternion r = _hasSafe ? _safeRot : _spawnRot;
        _rb.linearVelocity = Vector3.zero; _rb.angularVelocity = Vector3.zero;
        _rb.position = p; _rb.rotation = r;
        transform.SetPositionAndRotation(p, r);
        _stuckT = 0f;
        if (Log) Debug.LogWarning($"[Стабильность] «{name}»: {why} — возвращён на место ({p})", this);
        if (_rescues > 5) { _hasSafe = false; }                       // место само плохое — забыть
    }

    private bool Grounded(Vector3 pos)
    {
        float down = 0.3f;
        Vector3 from = pos + Vector3.up * 0.1f;
        if (_cols.Length > 0 && _cols[0] != null && _cols[0].enabled)
        {
            Bounds b = _cols[0].bounds;
            from = b.center; down = b.extents.y + 0.2f;
        }
        RaycastHit[] hits = Physics.RaycastAll(from, Vector3.down, down, ~0, QueryTriggerInteraction.Ignore);
        foreach (RaycastHit h in hits)
            if (h.collider != null && !h.collider.transform.IsChildOf(transform)) return true;
        return false;
    }

    /// <summary>Насколько тело сидит в неподвижной геометрии (пол, стены, статичные коллайдеры) и куда его толкать.</summary>
    private float Penetration(out Vector3 push)
    {
        push = Vector3.zero;
        float worst = 0f;
        int checkedCols = 0;
        foreach (Collider c in _cols)
        {
            if (c == null || !c.enabled || !c.gameObject.activeInHierarchy) continue;
            if (++checkedCols > 4) break;
            Bounds b = c.bounds;
            int n = Physics.OverlapBoxNonAlloc(b.center, b.extents, _buf, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Collider o = _buf[i];
                if (o == null || o == c || o.transform.IsChildOf(transform)) continue;
                Rigidbody orb = o.attachedRigidbody;
                if (orb != null && !orb.isKinematic) continue;            // живые тела решатель разведёт сам
                if (o is TerrainCollider) continue;
                if (_isFood && o.GetComponentInParent<CatCooks.Food.Cookware>() != null) continue;   // продукт в таре — тара его держит сама
                if (o is MeshCollider mc && !mc.convex && c is MeshCollider mc2 && !mc2.convex) continue;
                if (Physics.ComputePenetration(c, c.transform.position, c.transform.rotation,
                                               o, o.transform.position, o.transform.rotation, out Vector3 dir, out float dist))
                {
                    if (dist > worst) worst = dist;
                    push += dir * dist;
                }
            }
        }
        return worst;
    }
}
