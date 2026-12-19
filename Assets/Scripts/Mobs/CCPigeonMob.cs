using System.Collections.Generic;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

/// <summary>
/// v191: ГОЛУБИНАЯ БАНДА — стая из 4 мультяшных голубей на стройке!
///
///  • Сидят стайкой на действующих верхних балках/колоннах (живая проверка Raycast через 0.45 с),
///    воркуют и кивают головой;
///  • По очереди слетают на пол кухни, смешно ходят с покачиванием головы (Walk) и клюют крошки (Peck);
///  • Иногда с высоты или в полёте роняют комедийный «белый подарок» (чисто визуальная клякса на полу,
///    исчезает через 18 с — в базовом этапе ничего не портит);
///  • Противодействие: приближение игрока вплотную (< 2.5 м), выстрел гвоздемёта рядом или удар —
///    вся ближайшая стая с хлопаньем крыльев резко взмывает обратно на балки (Scatter)!
/// </summary>
public sealed class CCPigeonMob : NetworkBehaviour
{
    public enum PigeonState : byte { Perch = 0, FlyToFloor = 1, Walk = 2, Peck = 3, Scatter = 4 }

    public static readonly List<CCPigeonMob> All = new();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        All.Clear();
    }

    [Header("Режим и зоны")]
    public bool decorativeOnly = true;
    public Transform kitchenCenter;
    [Tooltip("Точки насестов на верхних балках/колоннах (авто-заполняется из CCPigeonSetup)")]
    public Vector3[] perchSpots;
    public LayerMask groundMask = ~0;

    [Header("Движение и привычки")]
    public float walkSpeed = 1.45f;
    public float flySpeed = 7.8f;
    public float scatterSpeed = 10.5f;
    public float kitchenRadius = 11.5f;
    public float scarePlayerDist = 2.6f;
    [Tooltip("Раз в столько секунд голубь с высоты может уронить смешной «белый подарок», с")]
    public float whiteGiftInterval = 34f;
    public bool log = true;

    private readonly SyncVar<byte> _state = new(0);
    public PigeonState State => (PigeonState)_state.Value;

    // ───── сервер ─────
    private Vector3 _perchPos, _goal;
    private float _floorY = 165.91f;
    private float _stateUntil;
    private float _nextGiftAt;
    private float _nextScareCheck;
    private float _placeAt;
    private bool _pendingPerch;
    private readonly RaycastHit[] _hits = new RaycastHit[16];
    private CatCooks.Food.Tools.BonfirePit _bonfire;

    // ───── визуал (у всех) ─────
    private Transform _model, _body, _head, _wingL, _wingR, _legL, _legR, _tail;
    private readonly Dictionary<Transform, Quaternion> _rest = new();
    private Vector3 _lastPos;
    private float _walkPhase, _flapPhase;

    private void Awake()
    {
        _model = transform.Find("Model");
        if (_model != null)
        {
            _body = Deep(_model, "Body");
            _head = Deep(_model, "Head");
            _wingL = Deep(_model, "WingL");
            _wingR = Deep(_model, "WingR");
            _legL = Deep(_model, "LegL");
            _legR = Deep(_model, "LegR");
            _tail = Deep(_model, "Tail");
            foreach (Transform t in new[] { _body, _head, _wingL, _wingR, _legL, _legR, _tail })
                if (t != null) _rest[t] = t.localRotation;
        }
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
    }

    public override void OnStartServer()
    {
        base.OnStartServer();
        _bonfire = Object.FindFirstObjectByType<CatCooks.Food.Tools.BonfirePit>();
        if (kitchenCenter == null && _bonfire != null) kitchenCenter = _bonfire.transform;
        if (kitchenCenter != null) _floorY = kitchenCenter.position.y;

        _perchPos = transform.position;
        _placeAt = Time.time + 0.45f;
        _pendingPerch = true;
        _nextGiftAt = Time.time + Random.Range(14f, whiteGiftInterval);
        Set(PigeonState.Perch, Random.Range(3f, 9f));
    }

    private void Set(PigeonState s, float seconds)
    {
        _state.Value = (byte)s;
        _stateUntil = Time.time + seconds;
    }

    private void Update()
    {
        if (IsServerInitialized) ServerTick(Time.deltaTime);
        if (IsClientInitialized || IsServerInitialized) Animate(Time.deltaTime);
    }

    // ═════════════════════════ ПУГАНИЕ СТАИ ═════════════════════════

    [Server]
    public static int ScatterNear(Vector3 origin, float radius, string reason)
    {
        int count = 0;
        float rSq = radius * radius;
        for (int i = 0; i < All.Count; i++)
        {
            CCPigeonMob p = All[i];
            if (p == null || !p.IsServerInitialized) continue;
            if (p.State == PigeonState.Scatter) continue;
            if ((p.transform.position - origin).sqrMagnitude <= rSq)
            {
                p.ServerScatter(reason, false);
                count++;
            }
        }
        return count;
    }

    [Server]
    public void ServerScatter(string reason, bool chainFlock = true)
    {
        if (!IsServerInitialized || State == PigeonState.Scatter) return;
        PickNewVerifiedPerch();
        Set(PigeonState.Scatter, 6.5f);
        if (log) Debug.Log($"[Голубь] 🕊 вспорхнул ({reason}) — летит на балку!", this);
        if (chainFlock) ScatterNear(transform.position, 5.2f, "испугался вместе со стаей");
    }

    // ═════════════════════════ СЕРВЕР: ИИ ═════════════════════════

    private void ServerTick(float dt)
    {
        if (_pendingPerch)
        {
            if (Time.time >= _placeAt)
            {
                _pendingPerch = false;
                PickNewVerifiedPerch();
                transform.SetPositionAndRotation(_perchPos, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
            }
            return;
        }

        // Проверка приближения игрока на полу — голуби пугаются и взлетают!
        if ((State == PigeonState.Walk || State == PigeonState.Peck) && Time.time >= _nextScareCheck)
        {
            _nextScareCheck = Time.time + 0.25f;
            PlayerInteractor[] players = Object.FindObjectsByType<PlayerInteractor>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            float rSq = scarePlayerDist * scarePlayerDist;
            for (int i = 0; i < players.Length; i++)
            {
                if (players[i] == null) continue;
                if ((players[i].transform.position - transform.position).sqrMagnitude <= rSq)
                {
                    ServerScatter("игрок подбежал близко");
                    return;
                }
            }
        }

        // Иногда с высоты роняют «белый подарок»
        if ((State == PigeonState.Perch || State == PigeonState.FlyToFloor || State == PigeonState.Scatter) &&
            Time.time >= _nextGiftAt)
        {
            _nextGiftAt = Time.time + whiteGiftInterval * Random.Range(0.75f, 1.4f);
            if (transform.position.y > _floorY + 3.0f)
                RpcDropWhiteGift(transform.position + Vector3.down * 0.12f, _floorY + 0.02f);
        }

        switch (State)
        {
            case PigeonState.Perch: TickPerch(dt); break;
            case PigeonState.FlyToFloor: TickFlyToFloor(dt); break;
            case PigeonState.Walk: TickWalk(dt); break;
            case PigeonState.Peck: TickPeck(); break;
            case PigeonState.Scatter: TickScatter(dt); break;
        }
    }

    private void TickPerch(float dt)
    {
        transform.position = Vector3.MoveTowards(transform.position, _perchPos, 5f * dt);
        if (Time.time >= _stateUntil)
        {
            if (TryPickKitchenFloorSpot(out _goal))
            {
                Set(PigeonState.FlyToFloor, 8f);
            }
            else
            {
                Set(PigeonState.Perch, Random.Range(4f, 8f));
            }
        }
    }

    private void TickFlyToFloor(float dt)
    {
        FlyTowards(_goal, flySpeed, dt);
        if ((transform.position - _goal).sqrMagnitude < 0.35f * 0.35f || Time.time >= _stateUntil)
        {
            Vector3 p = transform.position;
            SnapFloor(ref p);
            transform.position = p;
            PickShortWalkGoal();
            Set(PigeonState.Walk, Random.Range(4f, 8f));
        }
    }

    private void TickWalk(float dt)
    {
        Vector3 to = _goal - transform.position; to.y = 0f;
        if (to.magnitude < 0.32f)
        {
            Set(PigeonState.Peck, Random.Range(1.8f, 3.6f));
            return;
        }
        Vector3 dir = to.normalized;
        transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(dir, Vector3.up), 320f * dt);
        Vector3 next = transform.position + transform.forward * (walkSpeed * dt);
        if (!SnapFloor(ref next))
        {
            PickShortWalkGoal();
            return;
        }
        transform.position = next;

        if (Time.time >= _stateUntil)
        {
            PickNewVerifiedPerch();
            Set(PigeonState.Scatter, 6.5f);
        }
    }

    private void TickPeck()
    {
        if (Time.time >= _stateUntil)
        {
            if (Random.value < 0.42f)
            {
                PickNewVerifiedPerch();
                Set(PigeonState.Scatter, 6.5f);
            }
            else
            {
                PickShortWalkGoal();
                Set(PigeonState.Walk, Random.Range(3.5f, 7f));
            }
        }
    }

    private void TickScatter(float dt)
    {
        FlyTowards(_perchPos, scatterSpeed, dt);
        if ((transform.position - _perchPos).sqrMagnitude < 0.35f * 0.35f || Time.time >= _stateUntil)
        {
            transform.position = _perchPos;
            Set(PigeonState.Perch, Random.Range(5f, 12f));
        }
    }

    private void FlyTowards(Vector3 target, float speed, float dt)
    {
        Vector3 to = target - transform.position;
        float dist = to.magnitude;
        if (dist < 0.001f) return;
        Vector3 dir = to / dist;
        Vector3 flat = new Vector3(dir.x, 0f, dir.z);
        if (flat.sqrMagnitude > 0.001f)
            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(flat.normalized, Vector3.up), 360f * dt);
        transform.position += dir * Mathf.Min(dist, speed * dt);
    }

    private void PickNewVerifiedPerch()
    {
        if (perchSpots == null || perchSpots.Length == 0) return;
        for (int attempt = 0; attempt < perchSpots.Length * 2; attempt++)
        {
            Vector3 cand = perchSpots[Random.Range(0, perchSpots.Length)];
            if (Physics.Raycast(cand + Vector3.up * 0.45f, Vector3.down, out RaycastHit hit, 1.3f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider == null || hit.collider.isTrigger || hit.normal.y < 0.8f) continue;
                MeshRenderer mr = hit.collider.GetComponent<MeshRenderer>();
                if (mr == null) mr = hit.collider.GetComponentInChildren<MeshRenderer>();
                if (mr == null || !mr.enabled) continue;
                // Небольшой разброс по балке, чтобы 4 голубя сидели рядышком, а не в одной точке
                Vector2 jitter = Random.insideUnitCircle * 0.35f;
                Vector3 finalPt = new Vector3(hit.point.x + jitter.x, hit.point.y, hit.point.z + jitter.y);
                if (Physics.Raycast(finalPt + Vector3.up * 0.3f, Vector3.down, out RaycastHit hj, 0.8f, ~0, QueryTriggerInteraction.Ignore))
                    _perchPos = hj.point;
                else
                    _perchPos = hit.point;
                return;
            }
        }
    }

    private bool TryPickKitchenFloorSpot(out Vector3 spot)
    {
        Vector3 center = kitchenCenter != null ? kitchenCenter.position : transform.position;
        for (int i = 0; i < 14; i++)
        {
            Vector2 c = Random.insideUnitCircle * kitchenRadius;
            Vector3 p = new Vector3(center.x + c.x, _floorY, center.z + c.y);
            if (_bonfire != null)
            {
                Vector3 df = p - _bonfire.transform.position; df.y = 0f;
                if (df.sqrMagnitude < 3.0f * 3.0f) continue;
            }
            if (SnapFloor(ref p)) { spot = p; return true; }
        }
        spot = center;
        return false;
    }

    private void PickShortWalkGoal()
    {
        for (int i = 0; i < 8; i++)
        {
            Vector2 c = Random.insideUnitCircle * 3.5f;
            Vector3 p = new Vector3(transform.position.x + c.x, _floorY, transform.position.z + c.y);
            if (_bonfire != null)
            {
                Vector3 df = p - _bonfire.transform.position; df.y = 0f;
                if (df.sqrMagnitude < 2.8f * 2.8f) continue;
            }
            if (SnapFloor(ref p)) { _goal = p; return; }
        }
        _goal = transform.position;
    }

    private bool SnapFloor(ref Vector3 p)
    {
        int n = Physics.RaycastNonAlloc(new Vector3(p.x, _floorY + 0.9f, p.z), Vector3.down, _hits, 2.2f, groundMask, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue; bool ok = false; float y = _floorY;
        for (int i = 0; i < n; i++)
        {
            Collider col = _hits[i].collider;
            if (col == null || col.isTrigger || _hits[i].normal.y < 0.8f) continue;
            if (col.attachedRigidbody != null || col.transform.IsChildOf(transform)) continue;
            float hy = _hits[i].point.y;
            if (Mathf.Abs(hy - _floorY) > 0.35f) continue;
            if (_hits[i].distance < best) { best = _hits[i].distance; y = hy; ok = true; }
        }
        if (ok) p.y = y;
        return ok;
    }

    // ───── Комедийный «белый подарок» (лёгкий клиентский визуал, автоудаление через 18 с) ─────

    [ObserversRpc]
    private void RpcDropWhiteGift(Vector3 fromPos, float floorY)
    {
        GameObject drop = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        drop.name = "PigeonGift";
        Collider c = drop.GetComponent<Collider>();
        if (c != null) Destroy(c);
        drop.transform.position = fromPos;
        drop.transform.localScale = new Vector3(0.08f, 0.11f, 0.08f);
        var r = drop.GetComponent<MeshRenderer>();
        if (r != null)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Standard");
            Material m = new Material(sh);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", new Color(0.95f, 0.96f, 0.92f));
            r.sharedMaterial = m;
        }
        var comp = drop.AddComponent<CCPigeonGiftVisual>();
        comp.floorY = floorY;
    }

    // ═════════════════════════ ВИД И АНИМАЦИЯ (у всех) ═════════════════════════

    private void Animate(float dt)
    {
        if (_model == null) return;
        float speed = dt > 0f ? (transform.position - _lastPos).magnitude / dt : 0f;
        _lastPos = transform.position;
        float t = Time.time;

        float bodyP = 0f, headP = 0f, headY = 0f, wingZ = -65f, legL = 0f, legR = 0f;
        switch (State)
        {
            case PigeonState.Perch:
                headY = Mathf.Sin(t * 2.1f) * 32f;
                headP = Mathf.Sin(t * 4.2f) * 8f;
                break;

            case PigeonState.Walk:
                _walkPhase += dt * (8f + speed * 6f);
                float s = Mathf.Sin(_walkPhase);
                legL = s * 36f;
                legR = -s * 36f;
                headP = Mathf.Abs(s) * 24f - 8f; // фирменное голубиное кивание головой!
                bodyP = s * 4f;
                break;

            case PigeonState.Peck:
                float pk = Mathf.Max(0f, Mathf.Sin(t * 14f));
                bodyP = 28f * pk;
                headP = 42f * pk;
                break;

            case PigeonState.FlyToFloor:
            case PigeonState.Scatter:
                _flapPhase += dt * (State == PigeonState.Scatter ? 26f : 18f);
                wingZ = Mathf.Sin(_flapPhase) * 52f;
                bodyP = -10f;
                break;
        }

        Rot(_body, Quaternion.Euler(bodyP, 0f, 0f));
        Rot(_head, Quaternion.Euler(headP, headY, 0f));
        Rot(_wingL, Quaternion.Euler(0f, 0f, wingZ));
        Rot(_wingR, Quaternion.Euler(0f, 0f, -wingZ));
        Rot(_legL, Quaternion.Euler(legL, 0f, 0f));
        Rot(_legR, Quaternion.Euler(legR, 0f, 0f));
    }

    private void Rot(Transform tr, Quaternion add)
    {
        if (tr == null || !_rest.TryGetValue(tr, out Quaternion r)) return;
        tr.localRotation = Quaternion.Slerp(tr.localRotation, r * add, 0.35f);
    }
}

/// <summary>Лёгкий визуал падающего «белого подарка» голубя — сплющивается в кляксу и исчезает через 18 с.</summary>
public sealed class CCPigeonGiftVisual : MonoBehaviour
{
    public float floorY;
    private float _vy;
    private bool _splatted;
    private float _dieAt;

    private void Start() => _dieAt = Time.time + 18f;

    private void Update()
    {
        if (!_splatted)
        {
            _vy += 15f * Time.deltaTime;
            Vector3 p = transform.position;
            p.y -= _vy * Time.deltaTime;
            if (p.y <= floorY)
            {
                p.y = floorY;
                _splatted = true;
                transform.localScale = new Vector3(0.24f, 0.015f, 0.24f);
            }
            transform.position = p;
        }
        if (Time.time >= _dieAt) Destroy(gameObject);
    }
}
