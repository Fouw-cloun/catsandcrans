using System.Collections.Generic;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;
using Food = CatCooks.Food;

/// <summary>
/// v190: РОЙ СТРОИТЕЛЬНЫХ ОС — живое жужжащее облачко из 10 полосатых ос вокруг бумажного гнезда
/// (CCWaspNest) и над кухней.
///
///  • Поведение:
///      – IdleAtNest: вьётся вокруг бумажного гнезда под балкой;
///      – PatrolKitchen: спускается небольшим роем покружить над кухней;
///      – ChaseSweet: чует сладкое (сахар, морс, сироп, сгущёнку, крем-брюле, ягоды, чуррос, татен)
///        в тарах или в руках игрока — подлетает и назойливо кружит вокруг!
///  • Все 3 противодействия работают с реальными инструментами проекта (проверка на сервере):
///      1) Дым / горелка (RoofingTorchItem / BlowTorchItem / дым костра BonfirePit) → Dispersed (разлетаются)!
///      2) Вода (WaterJet — брандспойт/шланг) → смывает рой (Dispersed) и сбивает гнездо (KnockedDown)!
///      3) Азотка (NitrogenGunItem) → Frozen (осы синеют льдом и падают сосульками на пол)!
/// </summary>
public sealed class CCWaspSwarm : NetworkBehaviour
{
    public enum SwarmState : byte { IdleAtNest = 0, PatrolKitchen = 1, ChaseSweet = 2, Dispersed = 3, Frozen = 4 }

    public static readonly List<CCWaspSwarm> All = new();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        All.Clear();
    }

    [Header("Режим и привязка")]
    [Tooltip("true = базовый декоративный режим (не портит еду, но весело вьётся, летит на сладкое и реагирует на все противодействия)")]
    public bool decorativeOnly = true;
    public CCWaspNest nest;
    public Transform kitchenCenter;

    [Header("Движение роя")]
    public float flySpeed = 4.6f;
    public float chaseSpeed = 5.4f;
    public float detectSweetRadius = 28f;
    public float disperseDuration = 22f;
    public float frozenDuration = 20f;
    public bool log = true;

    private readonly SyncVar<byte> _state = new(0);
    public SwarmState State => (SwarmState)_state.Value;

    // ───── сервер ─────
    private Vector3 _home, _goal;
    private float _floorY = 165.91f;
    private float _stateUntil;
    private float _nextCounterScan;
    private float _nextSweetScan;
    private Transform _sweetTarget;
    private bool _snappedToNest;
    private CatCooks.Food.Tools.BonfirePit _bonfire;

    // ───── визуал 10 ос (у всех, 0 GC) ─────
    private readonly List<Transform> _wasps = new(12);
    private readonly List<Transform> _wingsL = new(12);
    private readonly List<Transform> _wingsR = new(12);
    private readonly List<Renderer> _waspBodyRends = new(12);
    private readonly List<Material> _origMats = new(12);
    private readonly Vector3[] _waspOffsets = new Vector3[12];
    private readonly float[] _waspSeeds = new float[12];
    private Material _iceMat;
    private SwarmState _shownState;
    private float _stateT;

    private static readonly string[] SweetKeywords =
    {
        "sugar", "сахар", "mors", "морс", "syrup", "сироп", "milk", "сгущ",
        "cream", "крем", "brulee", "брюле", "berry", "ягод", "jam", "варен",
        "honey", "мёд", "alaska", "аляск", "churros", "чуррос", "tatin", "татен", "sweet", "слад"
    };

    private void Awake()
    {
        Transform cloud = transform.Find("SwarmCloud");
        if (cloud != null)
        {
            for (int i = 0; i < 12; i++)
            {
                Transform w = cloud.Find("Wasp" + i);
                if (w == null) break;
                _wasps.Add(w);
                _wingsL.Add(w.Find("WingL"));
                _wingsR.Add(w.Find("WingR"));
                Renderer br = w.GetComponentInChildren<Renderer>();
                _waspBodyRends.Add(br);
                _origMats.Add(br != null ? br.sharedMaterial : null);
                _waspSeeds[i] = i * 1.73f + 0.5f;
                _waspOffsets[i] = new Vector3(
                    Mathf.Cos(i * 1.9f) * 0.55f,
                    Mathf.Sin(i * 2.7f) * 0.32f,
                    Mathf.Sin(i * 1.9f) * 0.55f);
            }
        }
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
        if (nest == null) nest = Object.FindFirstObjectByType<CCWaspNest>();
        _bonfire = Object.FindFirstObjectByType<CatCooks.Food.Tools.BonfirePit>();
        if (kitchenCenter == null && _bonfire != null) kitchenCenter = _bonfire.transform;
        if (kitchenCenter != null) _floorY = kitchenCenter.position.y;

        _home = nest != null ? nest.SwarmHomePoint : transform.position;
        transform.position = _home;
        _goal = _home;
        _nextSweetScan = Time.time + 3.5f;
        Set(SwarmState.IdleAtNest, Random.Range(4f, 7f));
    }

    public override void OnStartClient()
    {
        base.OnStartClient();
        _state.OnChange += (a, b, s) => { _stateT = 0f; ApplyVisualState(); };
        ApplyVisualState();
    }

    private void Set(SwarmState s, float seconds)
    {
        _state.Value = (byte)s;
        _stateUntil = Time.time + seconds;
    }

    private void Update()
    {
        if (IsServerInitialized) ServerTick(Time.deltaTime);
        if (IsClientInitialized || IsServerInitialized) AnimateSwarm(Time.deltaTime);
    }

    // ═════════════════════════ СЕРВЕР: ИИ И ПРОТИВОДЕЙСТВИЯ ═════════════════════════

    private void ServerTick(float dt)
    {
        if (nest != null)
        {
            _home = nest.SwarmHomePoint;
            if (nest.SpotFinalized && !_snappedToNest)
            {
                _snappedToNest = true;
                if (State == SwarmState.IdleAtNest) transform.position = _home;
            }
        }

        // Проверяем все активные инструменты игрока раз в 0.12 с
        if (Time.time >= _nextCounterScan)
        {
            _nextCounterScan = Time.time + 0.12f;
            ScanPlayerCounterplays(0.12f);
        }

        switch (State)
        {
            case SwarmState.IdleAtNest: TickIdle(dt); break;
            case SwarmState.PatrolKitchen: TickPatrol(dt); break;
            case SwarmState.ChaseSweet: TickChase(dt); break;
            case SwarmState.Dispersed:
                if (Time.time >= _stateUntil && (nest == null || nest.State == CCWaspNest.NestState.Intact))
                {
                    transform.position = _home;
                    Set(SwarmState.IdleAtNest, Random.Range(4f, 7f));
                    if (log) Debug.Log("[Осы] рой вернулся к гнезду", this);
                }
                break;
            case SwarmState.Frozen:
                // Замороженный рой падает льдинками на пол!
                if (transform.position.y > _floorY + 0.18f)
                {
                    Vector3 p = transform.position;
                    p.y = Mathf.Max(_floorY + 0.18f, p.y - 11f * dt);
                    transform.position = p;
                }
                if (Time.time >= _stateUntil && (nest == null || nest.State == CCWaspNest.NestState.Intact))
                {
                    transform.position = _home;
                    Set(SwarmState.IdleAtNest, Random.Range(4f, 7f));
                    if (log) Debug.Log("[Осы] осы оттаяли и вернулись в гнездо!", this);
                }
                break;
        }
    }

    private void TickIdle(float dt)
    {
        if (nest != null && nest.State != CCWaspNest.NestState.Intact) return;

        Vector3 hover = _home + new Vector3(Mathf.Sin(Time.time * 1.1f) * 1.1f, Mathf.Cos(Time.time * 1.5f) * 0.35f, Mathf.Cos(Time.time * 0.9f) * 1.1f);
        MoveTowards(hover, flySpeed * 0.7f, dt);

        if (Time.time >= _nextSweetScan)
        {
            _nextSweetScan = Time.time + 4.5f;
            if (TryFindSweetTarget()) return;
        }

        if (Time.time >= _stateUntil)
        {
            PickKitchenPatrolGoal();
            Set(SwarmState.PatrolKitchen, Random.Range(8f, 14f));
        }
    }

    private void TickPatrol(float dt)
    {
        MoveTowards(_goal, flySpeed, dt);
        if ((transform.position - _goal).sqrMagnitude < 1.2f * 1.2f)
            PickKitchenPatrolGoal();

        if (Time.time >= _nextSweetScan)
        {
            _nextSweetScan = Time.time + 3.0f;
            if (TryFindSweetTarget()) return;
        }

        if (Time.time >= _stateUntil)
            Set(SwarmState.IdleAtNest, Random.Range(5f, 9f));
    }

    private void TickChase(float dt)
    {
        if (_sweetTarget == null || !_sweetTarget || Time.time >= _stateUntil)
        {
            _sweetTarget = null;
            Set(SwarmState.IdleAtNest, Random.Range(5f, 8f));
            return;
        }

        Vector3 aim = _sweetTarget.position + Vector3.up * 0.85f +
                      new Vector3(Mathf.Sin(Time.time * 2.8f) * 0.75f, Mathf.Cos(Time.time * 3.4f) * 0.25f, Mathf.Cos(Time.time * 2.8f) * 0.75f);
        MoveTowards(aim, chaseSpeed, dt);

        // Если игрок со сладким забежал в дым костра — осы разлетаются!
        if (_bonfire != null)
        {
            Vector3 d = transform.position - _bonfire.transform.position; d.y = 0f;
            if (d.sqrMagnitude < 3.4f * 3.4f && transform.position.y < _bonfire.transform.position.y + 3.5f)
            {
                ServerDisperse("рассеян дымом костра!");
            }
        }
    }

    private void MoveTowards(Vector3 target, float speed, float dt)
    {
        Vector3 to = target - transform.position;
        float dist = to.magnitude;
        if (dist < 0.01f) return;
        transform.position += (to / dist) * Mathf.Min(dist, speed * dt);
    }

    private void PickKitchenPatrolGoal()
    {
        Vector3 center = kitchenCenter != null ? kitchenCenter.position : _home;
        for (int i = 0; i < 8; i++)
        {
            Vector2 rnd = Random.insideUnitCircle * 11f;
            Vector3 cand = new Vector3(center.x + rnd.x, _floorY + Random.Range(2.2f, 4.6f), center.z + rnd.y);
            // Не залетать случайно прямо в дым костра во время обычного патруля
            if (_bonfire != null)
            {
                Vector3 df = cand - _bonfire.transform.position; df.y = 0f;
                if (df.sqrMagnitude < 4.2f * 4.2f) continue;
            }
            _goal = cand;
            return;
        }
        _goal = _home;
    }

    private bool TryFindSweetTarget()
    {
        Vector3 center = kitchenCenter != null ? kitchenCenter.position : _home;
        float maxSq = detectSweetRadius * detectSweetRadius;

        // 1) Ищем сладкое в пищевой таре
        for (int i = 0; i < Food.Cookware.All.Count; i++)
        {
            Food.Cookware c = Food.Cookware.All[i];
            if (c == null || !c.IsServerInitialized || c.TotalCount <= 0) continue;
            Vector3 d = c.transform.position - center; d.y = 0f;
            if (d.sqrMagnitude > maxSq) continue;
            string nm = (c.Def != null ? c.Def.Title : c.name).ToLowerInvariant();
            if (ContainsSweetKeyword(nm))
            {
                _sweetTarget = c.transform;
                Set(SwarmState.ChaseSweet, Random.Range(9f, 14f));
                if (log) Debug.Log($"[Осы] учуяли сладкое в «{c.name}» — рой летит туда!", this);
                return true;
            }
        }

        // 2) Ищем сладкий предмет (сахар, сгущёнку, крем-брюле и т.п.) на столе или в руках игрока
        InteractableItem[] items = Object.FindObjectsByType<InteractableItem>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < items.Length; i++)
        {
            InteractableItem it = items[i];
            if (it == null || !it.IsServerInitialized) continue;
            Vector3 d = it.transform.position - center; d.y = 0f;
            if (d.sqrMagnitude > maxSq) continue;
            if (ContainsSweetKeyword(it.name.ToLowerInvariant()))
            {
                _sweetTarget = it.transform;
                Set(SwarmState.ChaseSweet, Random.Range(9f, 14f));
                if (log) Debug.Log($"[Осы] рой погнался за сладким «{it.name}»!", this);
                return true;
            }
        }
        return false;
    }

    private static bool ContainsSweetKeyword(string lower)
    {
        for (int i = 0; i < SweetKeywords.Length; i++)
            if (lower.Contains(SweetKeywords[i])) return true;
        return false;
    }

    // ───── Противодействия: Вода, Горелка/Дым, Азотка ─────

    private void ScanPlayerCounterplays(float dt)
    {
        bool activeSwarm = State != SwarmState.Dispersed && State != SwarmState.Frozen;
        bool activeNest = nest != null && nest.State == CCWaspNest.NestState.Intact;
        if (!activeSwarm && !activeNest) return;

        // 1) ВОДА (WaterJet — брандспойт/шланг)
        WaterJet[] jets = Object.FindObjectsByType<WaterJet>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < jets.Length; i++)
        {
            WaterJet jet = jets[i];
            if (jet == null || !jet.IsFlowing || jet.Flow01 < 0.15f) continue;
            Vector3[] pts = jet.PathPointsWorld;
            int cnt = jet.PathCount;
            if (pts == null || cnt < 2) continue;

            if (activeSwarm && StreamHitsPoint(pts, cnt, transform.position, 1.35f))
            {
                ServerDisperse("смыт струёй воды!");
                return;
            }
            if (activeNest && StreamHitsPoint(pts, cnt, nest.transform.position + Vector3.down * 0.35f, 1.05f))
            {
                nest.ServerHitByWater(dt);
            }
        }

        // 2) АЗОТКА (NitrogenGunItem — замораживает осы в льдинки!)
        Food.Tools.NitrogenGunItem[] nitros = Object.FindObjectsByType<Food.Tools.NitrogenGunItem>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < nitros.Length; i++)
        {
            var ng = nitros[i];
            if (ng == null || !ng.IsFlowingNet) continue;
            if (activeSwarm && RayConeHitsPoint(ng.JetOriginWorld, ng.JetDirWorld, ng.JetRangeWorld + 1.4f, transform.position, 1.35f))
            {
                ServerFreeze("заморожен азоткой!");
                return;
            }
            if (activeNest && RayConeHitsPoint(ng.JetOriginWorld, ng.JetDirWorld, ng.JetRangeWorld + 1.4f, nest.transform.position + Vector3.down * 0.35f, 1.15f))
            {
                nest.ServerFreeze("заморожено азоткой!");
                return;
            }
        }

        // 3) ГОРЕЛКИ (RoofingTorchItem + BlowTorchItem — дым и жар рассеивают рой!)
        RoofingTorchItem[] roofTorches = Object.FindObjectsByType<RoofingTorchItem>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < roofTorches.Length; i++)
        {
            var rt = roofTorches[i];
            if (rt == null || !rt.JetActive) continue;
            if (activeSwarm && RayConeHitsPoint(rt.JetOrigin, rt.JetDirection, rt.JetLength + 1.8f, transform.position, 1.55f))
            {
                ServerDisperse("окурен кровельной горелкой!");
                return;
            }
            if (activeNest && RayConeHitsPoint(rt.JetOrigin, rt.JetDirection, rt.JetLength + 1.8f, nest.transform.position + Vector3.down * 0.35f, 1.25f))
            {
                nest.ServerSmokeOut("гнездо окурено кровельной горелкой!");
                return;
            }
        }

        BlowTorchItem[] blowTorches = Object.FindObjectsByType<BlowTorchItem>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < blowTorches.Length; i++)
        {
            var bt = blowTorches[i];
            if (bt == null || !bt.JetActive) continue;
            if (activeSwarm && RayConeHitsPoint(bt.JetOrigin, bt.JetDirection, bt.JetLength + 1.5f, transform.position, 1.45f))
            {
                ServerDisperse("окурен газовой горелкой!");
                return;
            }
            if (activeNest && RayConeHitsPoint(bt.JetOrigin, bt.JetDirection, bt.JetLength + 1.5f, nest.transform.position + Vector3.down * 0.35f, 1.2f))
            {
                nest.ServerSmokeOut("гнездо окурено газовой горелкой!");
                return;
            }
        }
    }

    private static bool StreamHitsPoint(Vector3[] pts, int count, Vector3 target, float radius)
    {
        float rSq = radius * radius;
        for (int i = 1; i < count; i++)
        {
            if (DistPointSegmentSq(target, pts[i - 1], pts[i]) <= rSq) return true;
        }
        return false;
    }

    private static bool RayConeHitsPoint(Vector3 origin, Vector3 dir, float length, Vector3 target, float radius)
    {
        if (dir.sqrMagnitude < 0.001f) return false;
        Vector3 end = origin + dir.normalized * length;
        return DistPointSegmentSq(target, origin, end) <= radius * radius;
    }

    private static float DistPointSegmentSq(Vector3 p, Vector3 a, Vector3 b)
    {
        Vector3 ab = b - a;
        float lenSq = ab.sqrMagnitude;
        if (lenSq < 0.0001f) return (p - a).sqrMagnitude;
        float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / lenSq);
        return (p - (a + ab * t)).sqrMagnitude;
    }

    [Server]
    public void ServerDisperse(string reason)
    {
        if (State == SwarmState.Dispersed) return;
        _sweetTarget = null;
        Set(SwarmState.Dispersed, disperseDuration);
        if (log) Debug.Log($"[Осы] 💨 Рой разлетелся ({reason}) на {disperseDuration:0} с!", this);
    }

    [Server]
    public void ServerFreeze(string reason)
    {
        if (State == SwarmState.Frozen) return;
        _sweetTarget = null;
        Set(SwarmState.Frozen, frozenDuration);
        if (log) Debug.Log($"[Осы] ❄ Рой замёрз ({reason}) — осы падают сосульками на {frozenDuration:0} с!", this);
    }

    // ═════════════════════════ ВИЗУАЛ 10 ПОЛОСАТЫХ ОС (у всех) ═════════════════════════

    private void ApplyVisualState()
    {
        _shownState = State;
        bool frozen = State == SwarmState.Frozen;
        if (frozen && _iceMat == null)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Standard");
            _iceMat = new Material(sh) { name = "Wasp_IceRuntime" };
            if (_iceMat.HasProperty("_BaseColor")) _iceMat.SetColor("_BaseColor", new Color(0.52f, 0.90f, 1f));
            if (_iceMat.HasProperty("_Smoothness")) _iceMat.SetFloat("_Smoothness", 0.9f);
        }

        for (int i = 0; i < _wasps.Count; i++)
        {
            Transform w = _wasps[i];
            if (w == null) continue;
            bool visible = State != SwarmState.Dispersed || _stateT < 1.2f;
            w.gameObject.SetActive(visible);
            if (_waspBodyRends[i] != null)
            {
                Renderer[] rs = w.GetComponentsInChildren<Renderer>(true);
                for (int k = 0; k < rs.Length; k++)
                {
                    if (rs[k] == null) continue;
                    if (frozen) rs[k].sharedMaterial = _iceMat;
                    else if (_origMats[i] != null && rs[k].sharedMaterial == _iceMat) rs[k].sharedMaterial = _origMats[i];
                }
            }
        }
    }

    private void AnimateSwarm(float dt)
    {
        if (_shownState != State) { _stateT = 0f; ApplyVisualState(); }
        _stateT += dt;
        float t = Time.time;

        for (int i = 0; i < _wasps.Count; i++)
        {
            Transform w = _wasps[i];
            if (w == null) continue;

            if (State == SwarmState.Dispersed)
            {
                if (_stateT > 1.25f) { w.gameObject.SetActive(false); continue; }
                Vector3 dir = _waspOffsets[i].sqrMagnitude > 0.01f ? _waspOffsets[i].normalized : Vector3.up;
                w.localPosition = _waspOffsets[i] + dir * (_stateT * 8.5f);
                w.localRotation = Quaternion.LookRotation(dir, Vector3.up);
                FlapWings(i, t * 75f);
                continue;
            }

            if (State == SwarmState.Frozen)
            {
                // Лежат как маленькие ледышки вокруг точки падения
                w.localPosition = new Vector3(_waspOffsets[i].x * 1.15f, 0.04f, _waspOffsets[i].z * 1.15f);
                w.localRotation = Quaternion.Euler(0f, i * 47f, 180f);
                continue;
            }

            // Живое хаотичное жужжание 10 ос по фигурам Лиссажу
            float s = _waspSeeds[i];
            float rad = State == SwarmState.ChaseSweet ? 0.85f : 0.95f;
            float speed = State == SwarmState.ChaseSweet ? 5.2f : 3.4f;
            Vector3 p = new Vector3(
                Mathf.Sin(t * speed + s) * rad + Mathf.Cos(t * (speed * 1.7f) + s * 2f) * 0.25f,
                Mathf.Sin(t * (speed * 1.3f) + s * 1.4f) * 0.42f,
                Mathf.Cos(t * (speed * 0.9f) + s * 1.1f) * rad);
            Vector3 delta = p - w.localPosition;
            w.localPosition = p;
            if (delta.sqrMagnitude > 0.00001f)
                w.localRotation = Quaternion.Slerp(w.localRotation, Quaternion.LookRotation(delta.normalized, Vector3.up), 14f * dt);

            FlapWings(i, t * 65f + s * 4f);
        }
    }

    private void FlapWings(int i, float phase)
    {
        float ang = Mathf.Sin(phase) * 48f;
        if (_wingsL[i] != null) _wingsL[i].localRotation = Quaternion.Euler(0f, 0f, 18f + ang);
        if (_wingsR[i] != null) _wingsR[i].localRotation = Quaternion.Euler(0f, 0f, -18f - ang);
    }
}
