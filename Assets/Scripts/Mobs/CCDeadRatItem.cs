using System.Collections.Generic;
using FishNet.Object;
using UnityEngine;

/// <summary>
/// v187: ДОХЛАЯ КРЫСА (предмет) — появляется лапами вверх, когда живая крыса (CCRatMob)
/// попадает в огонь костра или на горячую сковороду / кастрюлю.
///
///  • Полноценный физичный PickupItem: игрок может взять её в руку (F), носить, выбросить (G / ПКМ)
///    или выбить прямо со сковороды лопатой (ScoopItem + ЛКМ)!
///  • Пока предмет НЕ держат в руках, по истечении lifetimeSeconds аккуратно деспавнится,
///    чтобы не захламлять сцену; также поддерживается лимит maxInstancesInScene.
/// </summary>
public sealed class CCDeadRatItem : PickupItem
{
    public static readonly List<CCDeadRatItem> All = new();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        All.Clear();
    }

    [Header("Дохлая крыса (предмет)")]
    [Tooltip("Через сколько секунд без рук игрока предмет автоматически исчезнет, с")]
    public float lifetimeSeconds = 90f;

    [Tooltip("Максимум неиспользуемых тушек в сцене (лишние старые убираются сразу)")]
    public int maxInstancesInScene = 6;

    [Tooltip("Скорость полёта от удара лопатой (горизонталь / вверх), м/с")]
    public float shovelLaunchSpeed = 20f;
    public float shovelLaunchUp = 10f;

    private float _despawnAt;
    private float _spawnedAt;
    private Transform _model;
    private readonly Transform[] _legs = new Transform[4];
    private readonly Quaternion[] _legRest = new Quaternion[4];

    protected override void Awake()
    {
        base.Awake();
        _model = transform.Find("Model");
        if (_model != null)
        {
            _legs[0] = Deep(_model, "LegFL");
            _legs[1] = Deep(_model, "LegFR");
            _legs[2] = Deep(_model, "LegBL");
            _legs[3] = Deep(_model, "LegBR");
            for (int i = 0; i < 4; i++)
                if (_legs[i] != null) _legRest[i] = _legs[i].localRotation;
        }
        _spawnedAt = Time.time;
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
        _spawnedAt = Time.time;
    }

    private void OnDisable()
    {
        All.Remove(this);
    }

    public override void OnStartServer()
    {
        base.OnStartServer();
        _despawnAt = Time.time + Mathf.Max(10f, lifetimeSeconds);
        EnforceSceneCap();
    }

    private void EnforceSceneCap()
    {
        if (maxInstancesInScene <= 0) return;
        int guard = 0;
        while (All.Count > maxInstancesInScene && guard++ < 12)
        {
            CCDeadRatItem oldest = null;
            float oldestAt = float.MaxValue;
            for (int i = 0; i < All.Count; i++)
            {
                CCDeadRatItem item = All[i];
                if (item == null || item == this || !item.IsServerInitialized) continue;
                if (item.ServerHolder != null) continue;
                if (item._spawnedAt < oldestAt)
                {
                    oldestAt = item._spawnedAt;
                    oldest = item;
                }
            }
            if (oldest == null) break;
            if (oldest.NetworkObject != null && oldest.NetworkObject.IsSpawned)
                oldest.Despawn();
            else
                break;
        }
    }

    private void Update()
    {
        // Лёгкое комедийное подёргивание лапок вверх первые 2 секунды после падения на сковороду
        float age = Time.time - _spawnedAt;
        if (age < 2.2f)
        {
            float damp = 1f - age / 2.2f;
            float t = Time.time * 24f;
            for (int i = 0; i < 4; i++)
            {
                if (_legs[i] == null) continue;
                float wag = Mathf.Sin(t + i * 1.6f) * 14f * damp;
                _legs[i].localRotation = _legRest[i] * Quaternion.Euler(wag, 0f, wag * 0.4f);
            }
        }

        if (!IsServerInitialized) return;

        if (ServerHolder != null)
        {
            // Пока игрок держит крысу в руках — таймер очистки обновляется
            _despawnAt = Time.time + Mathf.Max(10f, lifetimeSeconds);
            return;
        }

        if (Time.time >= _despawnAt && NetworkObject != null && NetworkObject.IsSpawned)
            Despawn();
    }

    /// <summary>Сервер: выбить дохлую крысу лопатой (как живую — улетает далеко!).</summary>
    [Server]
    public bool ServerLaunchByShovel(Vector3 dir, Vector3 from)
    {
        if (ServerHolder != null || _rb == null) return false;
        Vector3 flat = Vector3.ProjectOnPlane(dir, Vector3.up);
        if (flat.sqrMagnitude < 0.01f) flat = Vector3.ProjectOnPlane(transform.position - from, Vector3.up);
        if (flat.sqrMagnitude < 0.01f) flat = Vector3.forward;
        flat.Normalize();

        _rb.isKinematic = false;
        _rb.linearVelocity = flat * shovelLaunchSpeed + Vector3.up * shovelLaunchUp;
        _rb.angularVelocity = new Vector3(Random.Range(-16f, 16f), Random.Range(-16f, 16f), Random.Range(-16f, 16f));
        _despawnAt = Time.time + Mathf.Max(10f, lifetimeSeconds);
        return true;
    }

    public static CCDeadRatItem FindInCone(Vector3 origin, Vector3 direction, float maxDist, float maxAngleDeg = 50f, bool requireServer = true)
    {
        Vector3 flat = Vector3.ProjectOnPlane(direction, Vector3.up);
        if (flat.sqrMagnitude < 0.001f) return null;
        flat.Normalize();
        CCDeadRatItem best = null;
        float bestScore = float.MaxValue;
        for (int i = 0; i < All.Count; i++)
        {
            CCDeadRatItem item = All[i];
            if (item == null) continue;
            if (requireServer && !item.IsServerInitialized) continue;
            if (item.IsHeldNet) continue;
            Vector3 to = item.transform.position + Vector3.up * 0.1f - origin;
            float dist = to.magnitude;
            if (dist > maxDist) continue;
            Vector3 toFlat = Vector3.ProjectOnPlane(to, Vector3.up);
            float ang = toFlat.sqrMagnitude < 0.01f ? 0f : Vector3.Angle(flat, toFlat);
            if (ang > maxAngleDeg) continue;
            float score = dist + ang * 0.025f;
            if (score < bestScore) { bestScore = score; best = item; }
        }
        return best;
    }
}
