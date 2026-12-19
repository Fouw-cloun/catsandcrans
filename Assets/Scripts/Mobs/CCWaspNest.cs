using System.Collections.Generic;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

/// <summary>
/// v190: БУМАЖНОЕ ГНЕЗДО СТРОИТЕЛЬНЫХ ОС — случайно подвешивается ПОД реальной видимой балкой!
///
///  • Через 0.45 с после старта сервера проверяет точки-кандидаты живым Physics.Raycast ВВЕРХ
///    и проверяет MeshRenderer.enabled + свободное место под балкой — висит ровно под балкой,
///    не в воздухе и не внутри плит.
///  • Противодействие по гнезду:
///      – Струя воды (WaterJet) 1.0 с или 3 гвоздя из гвоздемёта → гнездо сбивается и падает вниз!
///      – Горелка (IHeatJet) → окуривает гнездо, рой разлетается!
///      – Азотка (NitrogenGunItem) → замораживает гнездо и рой льдинками!
/// </summary>
public sealed class CCWaspNest : NetworkBehaviour
{
    public enum NestState : byte { Intact = 0, KnockedDown = 1, Frozen = 2 }

    public static readonly List<CCWaspNest> All = new();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        All.Clear();
    }

    [Header("Случайный спавн под действующей балкой")]
    public bool pickRandomOnServerStart = true;
    public Vector3[] candidateSpots;

    [Header("Прочность и восстановление")]
    [Tooltip("Сколько секунд струи воды нужно, чтобы сбить гнездо")] public float waterSecondsToKnock = 0.9f;
    [Tooltip("Сколько гвоздей из гвоздемёта нужно, чтобы сбить гнездо")] public int nailsToKnock = 3;
    [Tooltip("Через сколько секунд сбитое гнездо снова отрастёт на балке, с")] public float regrowSeconds = 45f;
    [Tooltip("Сколько секунд гнездо стоит замороженным от азотки, с")] public float frozenSeconds = 22f;
    public bool log = true;

    private readonly SyncVar<byte> _state = new(0);
    public NestState State => (NestState)_state.Value;
    public bool SpotFinalized { get; private set; }
    public string SupportName { get; private set; } = "";
    public Vector3 HangPoint { get; private set; }

    /// <summary>Точка входа/вылета ос чуть ниже бумажного кокона.</summary>
    public Vector3 SwarmHomePoint => transform.position + Vector3.down * 0.75f;

    private float _placeAt;
    private bool _pendingPlace;
    private float _waterAcc;
    private int _nailHits;
    private float _stateUntil;
    private float _fallVel;
    private float _floorY = 165.91f;

    private Renderer[] _renderers;
    private Material _normalMat;
    private Material _iceMat;
    private NestState _shownState;
    private readonly Collider[] _clearBuf = new Collider[16];

    private void Awake()
    {
        _renderers = GetComponentsInChildren<Renderer>(true);
        if (_renderers != null && _renderers.Length > 0 && _renderers[0] != null)
            _normalMat = _renderers[0].sharedMaterial;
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
        var bf = Object.FindFirstObjectByType<CatCooks.Food.Tools.BonfirePit>();
        if (bf != null) _floorY = bf.transform.position.y;
        HangPoint = transform.position;
        SpotFinalized = false;
        _placeAt = Time.time + 0.45f;
        _pendingPlace = true;
    }

    public override void OnStartClient()
    {
        base.OnStartClient();
        _state.OnChange += (a, b, s) => ApplyVisual();
        ApplyVisual();
    }

    private void Update()
    {
        if (IsServerInitialized) ServerTick(Time.deltaTime);
        if (IsClientInitialized || IsServerInitialized) VisualTick(Time.deltaTime);
    }

    private void ServerTick(float dt)
    {
        if (_pendingPlace)
        {
            if (Time.time >= _placeAt)
            {
                _pendingPlace = false;
                ServerPickVerifiedUnderBeam();
            }
            return;
        }

        if (State == NestState.KnockedDown)
        {
            // Падаем вниз до пола
            if (transform.position.y > _floorY + 0.35f)
            {
                _fallVel += 18f * dt;
                Vector3 p = transform.position;
                p.y = Mathf.Max(_floorY + 0.35f, p.y - _fallVel * dt);
                transform.position = p;
                transform.Rotate(95f * dt, 60f * dt, 40f * dt, Space.World);
            }
            if (Time.time >= _stateUntil)
            {
                ServerRegrow();
            }
        }
        else if (State == NestState.Frozen)
        {
            if (Time.time >= _stateUntil)
            {
                _state.Value = (byte)NestState.Intact;
                if (log) Debug.Log("[Осы] гнездо оттаяло — рой снова активен!", this);
            }
        }
        else
        {
            _waterAcc = Mathf.Max(0f, _waterAcc - dt * 0.25f);
        }
    }

    private void ServerPickVerifiedUnderBeam()
    {
        var valid = new List<(Vector3 pt, string sup)>();
        if (pickRandomOnServerStart && candidateSpots != null)
        {
            for (int i = 0; i < candidateSpots.Length; i++)
                if (TryValidateUnderBeam(candidateSpots[i], out Vector3 exact, out string sup))
                    valid.Add((exact, sup));
        }

        if (valid.Count == 0)
        {
            var bf = Object.FindFirstObjectByType<CatCooks.Food.Tools.BonfirePit>();
            Vector3 center = bf != null ? bf.transform.position : transform.position;
            Collider[] cols = FindObjectsByType<Collider>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            for (int i = 0; i < cols.Length; i++)
            {
                Collider col = cols[i];
                if (col == null || col.isTrigger || col.attachedRigidbody != null) continue;
                string nm = col.gameObject.name.ToLowerInvariant();
                if (!nm.Contains("horizontal bulk") && !nm.Contains("beam") && !nm.Contains("balka")) continue;
                Bounds b = col.bounds;
                if (b.min.y < 171f || b.min.y > 179f) continue;
                Vector3 d = b.center - center; d.y = 0f;
                if (d.magnitude < 6f || d.magnitude > 36f) continue;
                Vector3 cand = new Vector3(b.center.x, b.min.y, b.center.z);
                if (TryValidateUnderBeam(cand, out Vector3 exact, out string sup))
                    valid.Add((exact, sup));
            }
        }

        if (valid.Count > 0)
        {
            var pick = valid[Random.Range(0, valid.Count)];
            HangPoint = pick.pt;
            SupportName = pick.sup;
            transform.SetPositionAndRotation(HangPoint, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
            if (log) Debug.Log($"[Осы] ✔ гнездо подвешено под балкой «{pick.sup}» в {HangPoint:F1} (проверено {valid.Count} живых балок)", this);
        }
        else
        {
            HangPoint = transform.position;
            if (log) Debug.LogWarning($"[Осы] ⚠ живых балок не найдено — гнездо осталось в {HangPoint:F1}", this);
        }

        SpotFinalized = true;
    }

    private bool TryValidateUnderBeam(Vector3 cand, out Vector3 exactPoint, out string supportName)
    {
        exactPoint = cand;
        supportName = "";

        // Луч ВВЕРХ прямо в нижнюю грань балки!
        if (!Physics.Raycast(cand + Vector3.down * 0.45f, Vector3.up, out RaycastHit hit, 1.35f, ~0, QueryTriggerInteraction.Ignore))
            return false;
        if (hit.collider == null || hit.collider.isTrigger || hit.collider.attachedRigidbody != null) return false;
        if (hit.collider.transform.IsChildOf(transform)) return false;
        if (hit.normal.y > -0.75f) return false; // нужна именно нижняя грань балки

        MeshRenderer mr = hit.collider.GetComponent<MeshRenderer>();
        if (mr == null) mr = hit.collider.GetComponentInChildren<MeshRenderer>();
        if (mr == null || !mr.enabled || !mr.gameObject.activeInHierarchy) return false;

        // Проверяем свободное место ПОД балкой под сам кокон (~0.9 м вниз)
        int n = Physics.OverlapSphereNonAlloc(hit.point + Vector3.down * 0.55f, 0.42f, _clearBuf, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            Collider c = _clearBuf[i];
            if (c == null || c == hit.collider || c.transform.IsChildOf(transform)) continue;
            return false;
        }

        exactPoint = hit.point;
        string p = hit.collider.transform.parent != null && hit.collider.transform.parent.parent != null
            ? hit.collider.transform.parent.parent.name + "/" + hit.collider.gameObject.name
            : hit.collider.gameObject.name;
        supportName = p;
        return true;
    }

    private void ServerRegrow()
    {
        _waterAcc = 0f;
        _nailHits = 0;
        _fallVel = 0f;
        ServerPickVerifiedUnderBeam();
        _state.Value = (byte)NestState.Intact;
        if (log) Debug.Log($"[Осы] новое бумажное гнездо появилось на балке {HangPoint:F1}", this);
    }

    // ───── противодействия по гнезду ─────

    [Server]
    public void ServerHitByWater(float dt)
    {
        if (State != NestState.Intact) return;
        _waterAcc += dt;
        if (_waterAcc >= waterSecondsToKnock)
            ServerKnockDown("сбито струёй воды!");
    }

    [Server]
    public void ServerHitByNail()
    {
        if (State != NestState.Intact) return;
        _nailHits++;
        if (_nailHits >= nailsToKnock)
            ServerKnockDown("сбито гвоздемётом!");
        else if (log)
            Debug.Log($"[Осы] гвоздь попал в гнездо ({_nailHits}/{nailsToKnock}) — осы злятся!", this);
    }

    [Server]
    public void ServerKnockDown(string reason)
    {
        if (State == NestState.KnockedDown) return;
        _state.Value = (byte)NestState.KnockedDown;
        _stateUntil = Time.time + regrowSeconds;
        _fallVel = 1.5f;
        NotifySwarmsDisperse($"гнездо {reason}");
        if (log) Debug.Log($"[Осы] 💦 Гнездо {reason} Падает вниз (вернётся через {regrowSeconds:0} с)", this);
    }

    [Server]
    public void ServerFreeze(string reason)
    {
        if (State == NestState.KnockedDown) return;
        _state.Value = (byte)NestState.Frozen;
        _stateUntil = Time.time + frozenSeconds;
        NotifySwarmsFreeze(reason);
        if (log) Debug.Log($"[Осы] ❄ Гнездо заморожено ({reason}) на {frozenSeconds:0} с!", this);
    }

    [Server]
    public void ServerSmokeOut(string reason)
    {
        if (State != NestState.Intact) return;
        NotifySwarmsDisperse(reason);
    }

    private void NotifySwarmsDisperse(string reason)
    {
        for (int i = 0; i < CCWaspSwarm.All.Count; i++)
        {
            CCWaspSwarm s = CCWaspSwarm.All[i];
            if (s != null && s.nest == this) s.ServerDisperse(reason);
        }
    }

    private void NotifySwarmsFreeze(string reason)
    {
        for (int i = 0; i < CCWaspSwarm.All.Count; i++)
        {
            CCWaspSwarm s = CCWaspSwarm.All[i];
            if (s != null && s.nest == this) s.ServerFreeze(reason);
        }
    }

    // ───── вид ─────

    private void ApplyVisual()
    {
        _shownState = State;
        if (_renderers == null) return;
        bool frozen = State == NestState.Frozen;
        if (frozen && _iceMat == null)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Standard");
            _iceMat = new Material(sh) { name = "WaspNest_IceRuntime" };
            if (_iceMat.HasProperty("_BaseColor")) _iceMat.SetColor("_BaseColor", new Color(0.58f, 0.88f, 1f));
            if (_iceMat.HasProperty("_Smoothness")) _iceMat.SetFloat("_Smoothness", 0.85f);
        }

        for (int i = 0; i < _renderers.Length; i++)
        {
            Renderer r = _renderers[i];
            if (r == null) continue;
            if (frozen) r.sharedMaterial = _iceMat;
            else if (_normalMat != null && r.sharedMaterial == _iceMat) r.sharedMaterial = _normalMat;
        }
    }

    private void VisualTick(float dt)
    {
        if (_shownState != State) ApplyVisual();
        if (State == NestState.Intact)
        {
            // Живое лёгкое покачивание кокона на ветру + вибрация от роя внутри
            float sway = Mathf.Sin(Time.time * 1.9f) * 2.5f;
            Transform vis = transform.Find("Visual");
            if (vis != null) vis.localRotation = Quaternion.Euler(sway, 0f, Mathf.Cos(Time.time * 2.3f) * 2f);
        }
    }
}
