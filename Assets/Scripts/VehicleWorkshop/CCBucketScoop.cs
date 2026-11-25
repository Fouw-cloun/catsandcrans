using System.Collections.Generic;
using CatCooks.Food;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;
using Food = CatCooks.Food;                                                   // FoodState — явно: в проекте есть второй без пространства имён

/// <summary>Когда ковш / отвал высыпает груз.</summary>
public enum CCScoopDump : byte
{
    [InspectorName("Угол ковша экскаватора (T — от себя)")] ExcavatorBucket = 0,
    [InspectorName("Наклон отвала бульдозера")] BulldozerTilt = 1,
    [InspectorName("Ковш перевёрнут (ось вверх смотрит вниз)")] MouthDown = 2,
}

/// <summary>
/// v29.8: КОВШ ЧЕРПАЕТ ЕДУ. Одно правило на всю технику (экскаватор, мини-экскаватор, бульдозер):
///   • НЕ целое (кусочки, тёртое, пюре, фарш) и любая жидкость — ковш черпает:
///       из тары (ковш внутри корыта / бочки) и кучки на полу рядом с ковшом;
///   • ЦЕЛОЕ (луковица, картофелина, кусок мяса) ковшом НЕ цепляется — только клещами / грейфером:
///       проскальзывает сквозь ковш (Whole Fall Through).
///   • Высыпать: ковш от себя (T) за угол Dump Angle / отвал наклонён до упора / ковш перевёрнут.
///     Под ковшом тара — в неё; пол — кучка (жидкость — лужа).
///
/// Ставится меню «CatCooks → Техника → Ковши черпают пюре и фарш». Висит на корне машины.
/// Груз хранится в Store (тара ковша мини-экскаватора) или в себе (одна кучка одного продукта).
/// </summary>
public sealed class CCBucketScoop : NetworkBehaviour
{
    [Header("Ковш")]
    [Tooltip("Ковш / отвал (что крутится). Его коллайдеры не держат целые продукты")]
    public Transform bucket;
    [Tooltip("Точка внутри ковша, где лежит груз. Пусто — центр ковша")]
    public Transform mouth;
    [Tooltip("Тара ковша (мини-экскаватор). Пусто — груз хранится в этом скрипте")]
    public Cookware store;

    [Header("Черпать")]
    [Tooltip("Радиус, в котором ковш забирает кучки с пола, м")]
    public float pickRadius = .8f;
    [Tooltip("Сколько порций влезает (если нет Store)")]
    [Min(1)] public int capacity = 60;
    [Tooltip("Скорость черпания и высыпания, порций в секунду")]
    public float portionsPerSecond = 16f;
    [Tooltip("Целые продукты проходят сквозь ковш (их берут клещами / грейфером)")]
    public bool wholeFallThrough = true;

    [Header("Высыпать")]
    public CCScoopDump dumpBy = CCScoopDump.ExcavatorBucket;
    [Tooltip("Угол: ковш экскаватора — градусы ковша; отвал — наклон")]
    public float dumpAngle = 60f;
    [Tooltip("Высыпает, когда угол БОЛЬШЕ Dump Angle (выкл — когда меньше)")]
    public bool dumpAbove = true;
    [Tooltip("Для «Ковш перевёрнут»: локальная ось ковша, смотрящая из ковша вверх")]
    public Vector3 mouthUpLocal = Vector3.up;
    public LayerMask landingMask = ~0;
    public bool log = true;

    private readonly SyncVar<ushort> _product = new(0);
    private readonly SyncVar<byte> _state = new(0);
    private readonly SyncVar<ushort> _count = new(0);
    private readonly SyncVar<byte> _cook = new(0);

    private ExcavatorVehicle _excavator;
    private NetworkVehicle _vehicle;
    private CCBulldozerBlade _blade;
    private Collider[] _bucketColliders;
    private readonly HashSet<Collider> _ignored = new();
    private readonly Collider[] _near = new Collider[96];
    private readonly RaycastHit[] _hits = new RaycastHit[48];
    private FoodHeapRenderer _visual;
    private float _budget, _noScoopUntil, _nextWhole;
    private bool _wasDumping;
    private Cookware _dumpedInto;                                           // высыпали в эту тару — из неё не черпаем, пока ковш не вынут

    public int Count => store != null ? store.TotalCount : _count.Value;
    public int Capacity => store != null ? store.Capacity : capacity;

    private void Awake()
    {
        _excavator = GetComponent<ExcavatorVehicle>();
        _blade = GetComponentInChildren<CCBulldozerBlade>(true);
        if (bucket == null && _excavator != null) bucket = _excavator.BucketPart;
        if (bucket != null) _bucketColliders = bucket.GetComponentsInChildren<Collider>(true);
    }

    public override void OnStartServer()
    {
        base.OnStartServer();
        if (store != null) store.PutFilter = p => !IsWhole(p);              // целую луковицу тара ковша не глотает
        if (log) Debug.Log($"[Ковш] «{name}» готов черпать: ковш «{(bucket != null ? bucket.name : "НЕТ")}», груз {(store != null ? "в таре ковша" : "свой")}, высыпает: {dumpBy} {(dumpAbove ? "≥" : "≤")} {dumpAngle:0}", this);
    }

    public override void OnStartClient()
    {
        base.OnStartClient();
        _count.OnChange += (_, __, ___) => RefreshVisual();
        _product.OnChange += (_, __, ___) => RefreshVisual();
        RefreshVisual();
    }

    /// <summary>Целое: не кусочки / тёртое / пюре / фарш и не жидкость.</summary>
    public static bool IsWhole(FoodPiece p)
    {
        if (p == null) return false;
        Food.FoodState s = p.State;
        if (s == Food.FoodState.Pieces || s == Food.FoodState.Grated || s == Food.FoodState.Puree || s == Food.FoodState.Minced) return false;
        return !FoodHeapLook.IsLiquid(p.Def, s);
    }

    private Vector3 MouthPos
    {
        get
        {
            if (mouth != null) return mouth.position;
            if (store != null) return store.MouthPoint;
            return bucket != null ? bucket.position : transform.position;
        }
    }

    private bool BucketActive => bucket != null && bucket.gameObject.activeInHierarchy;

    private bool IsDumping()
    {
        switch (dumpBy)
        {
            case CCScoopDump.ExcavatorBucket:
                if (_excavator == null) return false;
                return dumpAbove ? _excavator.BucketAngle >= dumpAngle : _excavator.BucketAngle <= dumpAngle;
            case CCScoopDump.BulldozerTilt:
                if (_blade == null) return false;
                return dumpAbove ? _blade.Pose.y >= dumpAngle : _blade.Pose.y <= dumpAngle;
            default:
                return bucket != null && Vector3.Dot(bucket.TransformDirection(mouthUpLocal).normalized, Vector3.up) < -.1f;
        }
    }

    private void Update()
    {
        if (!IsServerInitialized || !BucketActive) return;
        // v33c: черпает и высыпает только машина с водителем (и экскаватор — в рабочем режиме). Стоящая рядом с корытом
        // техника больше не таскает из него фарш и лук и не сыплет их на пол.
        if (_vehicle == null) _vehicle = GetComponent<NetworkVehicle>();
        if (_vehicle != null && !_vehicle.HasDriver) return;
        if (_excavator != null && !_excavator.WorkMode) return;
        if (wholeFallThrough && Time.time >= _nextWhole) { _nextWhole = Time.time + .1f; LetWholeThrough(); }

        bool dumping = IsDumping();
        if (dumping != _wasDumping)
        {
            _wasDumping = dumping;
            if (log && dumping && Count > 0) Debug.Log($"[Ковш] высыпаю {Count} порц.", this);
        }
        _budget = Mathf.Min(8f, _budget + Time.deltaTime * portionsPerSecond);
        while (_budget >= 1f)
        {
            _budget -= 1f;
            bool ok = dumping ? DumpOne() : (Time.time >= _noScoopUntil && ScoopOne());
            if (!ok) { _budget = 0f; break; }
        }
    }

    // ───────── целое сквозь ковш ─────────

    private void LetWholeThrough()
    {
        if (_bucketColliders == null || _bucketColliders.Length == 0) return;
        float r = pickRadius * 1.3f;
        int n = Physics.OverlapSphereNonAlloc(MouthPos, r, _near, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            Collider c = _near[i];
            if (c == null || _ignored.Contains(c) || c.transform.IsChildOf(transform)) continue;
            FoodPiece p = c.GetComponentInParent<FoodPiece>();
            if (p == null || !IsWhole(p)) continue;
            foreach (Collider b in _bucketColliders) if (b != null) Physics.IgnoreCollision(c, b, true);
            _ignored.Add(c);
            if (c.attachedRigidbody != null) c.attachedRigidbody.WakeUp();
        }
    }

    // ───────── черпать ─────────

    private bool ScoopOne()
    {
        if (Count >= Capacity) return false;
        Vector3 m = MouthPos;

        if (_dumpedInto != null && !_dumpedInto.IsInside(m)) _dumpedInto = null;

        // 1) ковш в таре — берём сверху (твёрдое раньше воды: фарш под водой тоже достаём)
        Bounds bb = BucketBounds();
        Vector3 p1 = bb.center, p2 = new Vector3(bb.center.x, bb.min.y + bb.extents.y * .25f, bb.center.z);
        Cookware close = null; float closeD = 9f;
        foreach (Cookware cw in Cookware.All)
        {
            if (cw == null || cw == store || !cw.IsServerInitialized || cw.transform.IsChildOf(transform)) continue;
            if (cw == _dumpedInto || cw.ViewCount == 0) continue;
            if (!cw.IsInside(m) && !cw.IsInside(p1) && !cw.IsInside(p2))
            {
                Vector3 d = cw.MouthPoint - p1; d.y = 0f;
                if (d.magnitude < closeD) { closeD = d.magnitude; close = cw; }
                continue;
            }
            int pick = -1;
            for (int pass = 0; pass < 2 && pick < 0; pass++)
                for (int i = cw.ViewCount - 1; i >= 0; i--)
                {
                    BagView v = cw.GetView(i);
                    bool liquid = FoodHeapLook.IsLiquid(FoodDatabase.Instance != null ? FoodDatabase.Instance.Get(v.Product) : null, v.State);
                    if ((pass == 0) == liquid || !Accepts(v.Product, v.State)) continue;
                    pick = i; break;
                }
            if (pick < 0) { Diag($"ковш в «{cw.Def?.Title}», но взять нечего (груз ковша другой: {Count} порц.)"); return false; }
            BagView top = cw.GetView(pick);
            int took = cw.ServerTake(top.Product, 1);
            if (took <= 0) return false;
            int put = Put(top.Product, top.State, took, top.Cook);
            if (put < took) cw.ServerAddPinch(top.Product, top.State, took - put, top.Cook, false);
            if (put > 0 && log && Count == put) Debug.Log($"[Ковш] черпаю из «{cw.Def?.Title}»", this);
            return put > 0;
        }
        if (close != null && closeD < 3f)
            Diag($"ковш рядом с «{close.Def?.Title}» ({closeD:0.0} м), но не внутри: дно ковша y={bb.min.y:0.00}, край тары y={close.MouthPoint.y:0.00} — опусти ковш глубже");

        // 2) кучка на полу рядом с ковшом
        int n = Physics.OverlapSphereNonAlloc(m, pickRadius, _near, ~0, QueryTriggerInteraction.Collide);
        for (int i = 0; i < n; i++)
        {
            FoodHeap h = _near[i] != null ? _near[i].GetComponentInParent<FoodHeap>() : null;
            if (h == null || !h.IsServerInitialized || h.Count <= 0 || !Accepts(h.ProductId, h.State)) continue;
            ushort product = h.ProductId; Food.FoodState state = h.State; byte cook = h.Cook;
            int took = h.ServerTake(1);
            if (took <= 0) continue;
            int put = Put(product, state, took, cook);
            if (put > 0 && log && Count == put) Debug.Log($"[Ковш] подхватил кучку «{h.Def?.Title}»", this);
            return put > 0;
        }
        return false;
    }

    private bool Accepts(ushort product, Food.FoodState state)
    {
        if (store != null) return store.FreeSpace > 0;
        return _count.Value == 0 || (_product.Value == product && (Food.FoodState)_state.Value == state);
    }

    private int Put(ushort product, Food.FoodState state, int n, byte cook)
    {
        if (store != null) return store.ServerAddContent(product, state, n, cook, false);
        if (!Accepts(product, state)) return 0;
        int put = Mathf.Min(n, capacity - _count.Value);
        if (put <= 0) return 0;
        _cook.Value = (byte)((_cook.Value * _count.Value + cook * put) / Mathf.Max(1, _count.Value + put));
        _product.Value = product;
        _state.Value = (byte)state;
        _count.Value = (ushort)(_count.Value + put);
        return put;
    }

    // ───────── высыпать ─────────

    private bool DumpOne()
    {
        if (Count <= 0) return false;
        ushort product; Food.FoodState state; byte cook;
        if (store != null)
        {
            if (store.ViewCount == 0) return false;
            BagView top = store.GetView(store.ViewCount - 1);
            product = top.Product; state = top.State; cook = top.Cook;
        }
        else { product = _product.Value; state = (Food.FoodState)_state.Value; cook = _cook.Value; }

        if (!FindLanding(out RaycastHit land, out Cookware target)) return false;
        FoodDatabase db = FoodDatabase.Instance;
        ProductDef def = db != null ? db.Get(product) : null;
        bool liquid = FoodHeapLook.IsLiquid(def, state);
        if (target != null && target.IsFull) return false;

        // забираем порцию
        if (store != null)
        {
            if (store.ServerTakeTop(1, out product, out state, out cook) <= 0) return false;
        }
        else
        {
            _count.Value = (ushort)(_count.Value - 1);
            if (_count.Value == 0) _product.Value = 0;
        }

        bool ok;
        if (target != null) ok = target.ServerAddContent(product, state, 1, cook, false) == 1;
        else if (liquid) ok = LiquidPuddle.DefaultPrefab != null && LiquidPuddle.ServerAddAt(LiquidPuddle.DefaultPrefab, product, land.point, 1) != null;
        else ok = FoodHeap.ServerDropOnFloor(HeapPrefab(), product, state, 1, cook, 50, land.point, .45f, landingMask) != null;

        if (!ok) { Put(product, state, 1, cook); return false; }
        if (target != null) _dumpedInto = target;
        _noScoopUntil = Time.time + 2.5f;                                  // высыпанное сразу не подхватываем обратно
        return true;
    }

    private float _nextDiag;
    private Renderer[] _renderers;

    private void Diag(string msg)
    {
        if (!log || Time.time < _nextDiag) return;
        _nextDiag = Time.time + 2f;
        Debug.Log($"[Ковш] {msg}", this);
    }

    private Bounds BucketBounds()
    {
        if (_renderers == null && bucket != null) _renderers = bucket.GetComponentsInChildren<Renderer>(true);
        Bounds b = new Bounds(MouthPos, Vector3.one * .1f); bool any = false;
        if (_renderers != null)
            foreach (Renderer r in _renderers)
            {
                if (r == null || !r.enabled || r is ParticleSystemRenderer || r.GetComponentInParent<FoodHeapRenderer>() != null) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
        return b;
    }

    private static FoodHeap HeapPrefab()
    {
        foreach (Cookware c in Cookware.All)
            if (c != null && c.SpillHeapPrefab != null) return c.SpillHeapPrefab;
        return null;
    }

    private bool FindLanding(out RaycastHit nearest, out Cookware target)
    {
        nearest = default; target = null;
        Vector3 start = MouthPos + Vector3.up * .1f;
        int count = Physics.RaycastNonAlloc(start, Vector3.down, _hits, 40f, landingMask, QueryTriggerInteraction.Collide);
        float best = float.PositiveInfinity;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = _hits[i];
            if (hit.collider == null || hit.distance >= best || hit.transform.IsChildOf(transform)) continue;
            Cookware cw = hit.collider.GetComponentInParent<Cookware>();
            if (cw == store && cw != null) continue;
            if (hit.collider.isTrigger && cw == null) continue;
            if (cw == null && hit.normal.y < .4f) continue;
            if (hit.collider.GetComponentInParent<PlayerInteractor>() != null || hit.collider.GetComponentInParent<FoodPiece>() != null) continue;
            if (hit.collider.GetComponentInParent<FoodHeap>() != null) { nearest = hit; target = null; best = hit.distance; continue; }
            nearest = hit; target = cw; best = hit.distance;
        }
        return nearest.collider != null;
    }

    // ───────── вид своего груза ─────────

    private void RefreshVisual()
    {
        if (store != null) return;                                            // у тары ковша свой вид
        if (_visual == null)
        {
            FoodHeap prefab = HeapPrefab();
            FoodHeapRenderer src = prefab != null ? prefab.GetComponentInChildren<FoodHeapRenderer>(true) : null;
            if (src == null) return;
            Transform parent = mouth != null ? mouth : bucket;
            if (parent == null) return;
            GameObject go = Instantiate(src.gameObject, parent);
            go.name = "Груз ковша";
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            foreach (Collider c in go.GetComponentsInChildren<Collider>(true)) Destroy(c);
            _visual = go.GetComponent<FoodHeapRenderer>();
            if (_visual == null) return;
            _visual.FollowParentRotation(false);
        }
        int n = _count.Value;
        if (n <= 0) { _visual.Clear(); return; }
        FoodDatabase db = FoodDatabase.Instance;
        ProductDef def = db != null ? db.Get(_product.Value) : null;
        Food.FoodState st = (Food.FoodState)_state.Value;
        FoodHeapLook.Apply(_visual, def, st);
        _visual.Show(n, FoodColors.Of(def, st), _product.Value * 31 + 7);
    }
}
