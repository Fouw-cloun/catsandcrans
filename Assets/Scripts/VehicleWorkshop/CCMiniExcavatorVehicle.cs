using CatCooks.Food.Tools;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;
using Food = CatCooks.Food;
using Cookware = CatCooks.Food.Cookware;
using FoodPiece = CatCooks.Food.FoodPiece;
using SupplyCrate = CatCooks.Food.Supply.SupplyCrate;
using System.Collections.Generic;

public sealed class CCMiniExcavatorVehicle : ExcavatorVehicle, IScoopSource, ICCVehicleHelp
{
    [Header("v28.6: проще управление и надёжнее пила")]
    [Tooltip("Траншеекопатель / диск застревают в туше. Выкл — пилят без остановок")]
    public bool toolsJamInCarcass = false;
    [Tooltip("Мульчер перегревается. Выкл — работает без остановок")]
    public bool mulcherOverheats = false;
    [Tooltip("v29.2: мульчер в таре мелет куски только в этом радиусе от винта (м, × размер машины). Большая бочка — не всё сразу")]
    public float mulchReach = 2.2f;

    [Header("v29.7: лук пачками, чистка миксером")]
    [Tooltip("Клещи / грейфер: взял продукт — заодно цепляет соседние куски в этом радиусе (м, × размер машины)")]
    public float bunchRadius = .7f;
    [Tooltip("Сколько соседних кусков максимум цепляет за раз")]
    public int bunchMax = 16;
    [Tooltip("Миксер в таре с мытыми целыми овощами — чистит их (во сколько раз быстрее, чем вручную)")]
    public float mixerPeelSpeed = 3f;

    // v28.6: насадки — мышью. ЛКМ — взять / отпустить (захват, вилы), ПКМ (держать) — включить насадку
    public new string ControlHelp => base.ControlHelp +
        "\nНасадки (в режиме работы): 1–9 выбрать • ЛКМ — взять / отпустить • ПКМ (держать) — включить (пила, мульчер, молот, миксер)" +
        "\nДисковая пила (9): колёсико (нажать) — горизонтально / вертикально";

    private readonly SyncVar<bool> _sawVertical = new(false);          // v28.7: положение диска

    [ServerRpc(RequireOwnership = true)]
    private void RequestSawFlip()
    {
        var tool = ActiveTool;
        if (!HasDriver || !InWorkMode || tool == null || tool.kind != CCMiniTool.Saw) return;
        _sawVertical.Value = !_sawVertical.Value;
    }

    public CCMiniExcavatorAttachment[] attachments;
    public Cookware bucket;
    public LayerMask toolMask = ~0;
    [Min(1)] public float maxCargoMass = 350f;
    [Tooltip("Вилы: радиус поиска ящика поставки от кончика вил (ящик большой — кончик может быть под полозьями).")]
    [Min(.1f)] public float forkCrateReach = 1.8f;
    [Tooltip("Вилы: ящик берётся, только если его дно не выше кончика вил на это значение (вилы должны быть под ящиком).")]
    public float forkCrateMaxAbove = .9f;
    [Tooltip("v25.5: траншеекопатель по туше — сколько шва пропиливает за касание (× ширины шва). Больше ручной пилы, но грубее")]
    [Range(.5f, 5f)] public float trencherCarcassWidth = 1.7f;
    [Tooltip("v28.5: дисковая пила по туше — ширина пропила за касание (× ширины шва). Тоньше траншеекопателя")]
    [Range(.3f, 5f)] public float sawCarcassWidth = 1.1f;

    /// <summary>v28.5: размер машины (масштаб корня; 1 — исходный, 2 — увеличенный). Все расстояния в коде × Scale.</summary>
    public float Scale => Mathf.Max(.01f, transform.lossyScale.x);
    private float Reach(CCMiniExcavatorAttachment t) => t.reach * Scale;

    private readonly SyncVar<int> _selected = new(0);
    private readonly SyncVar<bool> _power = new(false);
    private readonly SyncVar<bool> _grip = new(false);
    private readonly SyncVar<bool> _stuck = new(false);                  // v25.6: цепь траншеекопателя застряла в туше
    // v25.6b: мульчер — наматывает мясо на винт и перегревается
    private readonly SyncVar<byte> _wound = new(0);
    private readonly SyncVar<ushort> _woundProduct = new(0);
    private readonly SyncVar<byte> _woundState = new((byte)Food.FoodState.Minced);   // v51: чем забит — тем, что мелет (пюре, фарш, тёртое)
    private readonly SyncVar<bool> _overheat = new(false);
    private readonly SyncVar<byte> _heatNet = new(0);
    private float _heat, _woundAcc;
    private ParticleSystem _steam;
    private readonly Collider[] _contacts = new Collider[256];   // v25.2: у ящика с продуктами много коллайдеров — 64 не хватало
    private readonly RaycastHit[] _parkingHits = new RaycastHit[24];
    private const RigidbodyConstraints ParkingAxes =
        RigidbodyConstraints.FreezePositionX | RigidbodyConstraints.FreezePositionZ;
    private RigidbodyConstraints _addedParkingAxes;
    private bool _parkingHeld;
    private Rigidbody _cargo;
    private NetworkObject _cargoNetwork;
    private Vector3 _cargoOffset, _lastPosition;
    private Quaternion _cargoRotation;
    // v24.7: содержимое ящика едет вместе с ним (иначе продукты вываливаются при подъёме).
    private struct Rider { public Rigidbody body; public Vector3 pos; public Quaternion rot; public bool wasKinematic; }
    private readonly List<Rider> _riders = new();
    private readonly Collider[] _inside = new Collider[256];
    private float _inputExpires, _nextInput, _nextHit, _speed;
    private int _visibleTool = -1;
    private bool _sentPower;

    private bool InWorkMode => !base.CanDrive;
    private CCMiniExcavatorAttachment ActiveTool =>
        attachments != null && _selected.Value >= 0 && _selected.Value < attachments.Length ?
            attachments[_selected.Value] : null;
    protected override bool CanDrive => base.CanDrive && !UiModal.AnyOpen && !_stuck.Value;

    /// <summary>v25.6: туша зажала цепь — экскаватор не едет, цепь стоит, пока цепь не отпилят пилой.</summary>
    [Server]
    public void ServerSetStuck(bool stuck)
    {
        if (_stuck.Value == stuck) return;
        _stuck.Value = stuck;
        if (stuck) { _inputExpires = 0f; _power.Value = false; }
        Debug.Log(stuck ? "[Мини-экскаватор] цепь ЗАСТРЯЛА в туше — не едет, пока цепь не отпилят пилой" : "[Мини-экскаватор] цепь свободна", this);
    }

    protected override void DriverUpdate()
    {
        if (UiModal.AnyOpen) return;
        base.DriverUpdate(); // Tab and arm controls from the full-size excavator.
        if (!InWorkMode) return;
        if (Input.GetMouseButtonDown(0)) RequestGrip();                     // v28.6: ЛКМ — захват (было G)
        if (Input.GetMouseButtonDown(2) && ActiveTool != null && ActiveTool.kind == CCMiniTool.Saw) RequestSawFlip();   // v28.7: колёсико — повернуть пилу
        if (_body != null && _body.linearVelocity.sqrMagnitude > .25f) return;
        if (attachments == null) return;
        for (int i = 0; i < attachments.Length && i < 9; i++)
        {
            if (!Input.GetKeyDown((KeyCode)((int)KeyCode.Alpha1 + i))) continue;
            RequestTool(i);
            break;
        }
    }

    protected override void DriverTick()
    {
        base.DriverTick();
        var tool = ActiveTool;
        bool power = InWorkMode && !UiModal.AnyOpen && tool != null &&
            HasMotor(tool.kind) && Input.GetMouseButton(1);                  // v28.6: ПКМ — включить (было Y)
        if (power == _sentPower && (!power || Time.time < _nextInput)) return;
        _sentPower = power;
        _nextInput = Time.time + .12f;
        RequestPower(power);
    }

    [ServerRpc(RequireOwnership = true)]
    private void RequestTool(int index)
    {
        if (!HasDriver || !InWorkMode || !Stopped() || _power.Value || _grip.Value ||
            attachments == null || index < 0 || index >= attachments.Length ||
            index == _selected.Value || attachments[index] == null) return;
        if (_selected.Value == 0 && bucket != null)
        {
            if (bucket.TotalCount > 0) return;
            foreach (var piece in bucket.Loose)
                if (piece != null && !piece.IsConsumed && !piece.IsHeld && bucket.IsInside(piece.transform.position))
                    return;
        }

        _inputExpires = 0;
        _selected.Value = index;
        ApplyToolSelection();
    }

    [ServerRpc(RequireOwnership = true)]
    private void RequestPower(bool power)
    {
        var tool = ActiveTool;
        _inputExpires = power && HasDriver && InWorkMode && tool != null &&
            HasMotor(tool.kind) ? Time.time + .4f : 0f;
    }

    [ServerRpc(RequireOwnership = true)]
    private void RequestGrip()
    {
        var tool = ActiveTool;
        if (!HasDriver || !InWorkMode || tool == null || !HasGrip(tool.kind)) return;
        if (_grip.Value)
        {
            ReleaseCargo();
            return;
        }

        Rigidbody candidate = FindCargo(tool, out NetworkObject networkObject);
        if (tool.kind == CCMiniTool.Forks)                                       // v25.2: понятно, почему не взял
            Debug.Log(candidate != null ? $"[Мини-экскаватор] вилы: взял «{candidate.name}» ({candidate.mass:0} кг)"
                : $"[Мини-экскаватор] вилы: рядом с кончиком (≤{Mathf.Max(Reach(tool), forkCrateReach * Scale):0.0} м) нет ящика/поддона, или его дно выше вил больше чем на {forkCrateMaxAbove * Scale:0.0} м. Кончик: {(tool.tip != null ? tool.tip.position.ToString("F1") : "НЕ ЗАДАН")}", this);
        _grip.Value = candidate != null || tool.kind != CCMiniTool.Forks;
        if (candidate == null) return;
        _cargo = candidate;
        _cargoNetwork = networkObject;
        _cargoOffset = tool.tip.InverseTransformPoint(_cargo.position);
        _cargoRotation = Quaternion.Inverse(tool.tip.rotation) * _cargo.rotation;
        _cargo.linearVelocity = Vector3.zero;
        _cargo.angularVelocity = Vector3.zero;
        _cargo.isKinematic = true;
        CollectRiders();
    }

    protected override void ApplyDriverState(NetworkObject player, bool entering)
    {
        base.ApplyDriverState(player, entering);
        if (!entering)
        {
            _sentPower = false;
            if (IsServerInitialized) _inputExpires = 0f;
        }
    }

    public override void OnStartServer()
    {
        base.OnStartServer();
        _lastPosition = transform.position;
        if (bucket != null && bucket.GetComponent<Food.CookwareKeepWhole>() == null)
            bucket.gameObject.AddComponent<Food.CookwareKeepWhole>();          // v29.7: целый лук в ковше остаётся луком
    }

    public override void OnStopServer()
    {
        ReleaseCargo();
        base.OnStopServer();
    }

    protected override void Update()
    {
        base.Update();
        if (!IsServerInitialized) return;
        var tool = ActiveTool;
        float dt = Time.deltaTime;
        Vector3 position = transform.position;
        if (dt > .0001f)
            _speed = Mathf.Lerp(_speed, (position - _lastPosition).magnitude / dt, 1f - Mathf.Exp(-12f * dt));
        _lastPosition = position;

        _power.Value = HasDriver && InWorkMode && tool != null && HasMotor(tool.kind) &&
            Time.time < _inputExpires && !_stuck.Value && !(tool.kind == CCMiniTool.Mulcher && mulcherOverheats && _overheat.Value);
        // v25.6b: перегрев мульчера — греется, пока крутится; остывает, пока стоит
        bool mulching = _power.Value && tool != null && tool.kind == CCMiniTool.Mulcher;
        _heat = mulcherOverheats ? Mathf.Clamp01(_heat + (mulching ? dt / mulchOverheatSeconds : -dt / mulchCooldownSeconds * .7f)) : 0f;
        if (!_overheat.Value && _heat >= 1f) { _overheat.Value = true; Debug.Log("[Мини-экскаватор] мульчер ПЕРЕГРЕЛСЯ — пусть остынет", this); }
        else if (_overheat.Value && _heat <= .3f) { _overheat.Value = false; Debug.Log("[Мини-экскаватор] мульчер остыл", this); }
        byte hn = (byte)Mathf.RoundToInt(_heat * 100f);
        if (hn / 5 != _heatNet.Value / 5) _heatNet.Value = hn;
        if (_power.Value && tool.tip != null) RunTool(tool, Mathf.Min(dt, .05f));
    }

    public override void OnStopNetwork()
    {
        ReleaseParkingBrake();
        base.OnStopNetwork();
    }

    protected override void VehicleFixedUpdate()
    {
        bool driving = IsDriving && !Input.GetKey(KeyCode.Space) &&
            (Mathf.Abs(Input.GetAxisRaw("Vertical")) > .01f ||
             Mathf.Abs(Input.GetAxisRaw("Horizontal")) > .01f);
        if (driving) ReleaseParkingBrake();

        base.VehicleFixedUpdate();
        if (driving) return;

        Vector3 velocity = _body.linearVelocity;
        if (GroundContacts < 4 || Vector3.Dot(transform.up, Vector3.up) < .65f ||
            Mathf.Abs(velocity.y) > .45f ||
            !HasStaticSupport(leftTrackPoints) || !HasStaticSupport(rightTrackPoints))
        {
            ReleaseParkingBrake();
            return;
        }

        if (_parkingHeld) return;
        Vector3 travel = new Vector3(velocity.x, 0f, velocity.z);
        if (travel.sqrMagnitude > .23f * .23f)
        {
            // Settle gently before holding the horizontal position.
            Vector3 brake = Vector3.ClampMagnitude(-travel / Time.fixedDeltaTime, 5f);
            _body.AddForce(brake, ForceMode.Acceleration);
            return;
        }

        _body.linearVelocity = new Vector3(0f, velocity.y, 0f);
        _addedParkingAxes = ParkingAxes & ~_body.constraints;
        _body.constraints |= ParkingAxes;
        _parkingHeld = true;
    }

    private bool HasStaticSupport(Transform[] points)
    {
        if (points == null) return false;
        Vector3 down = -transform.up;
        float reach = restLength + trackRadius;
        foreach (Transform point in points)
        {
            if (point == null) continue;
            if (CCVehicleGround.Cast(transform, _body, point.position, down, reach,
                groundMask, _parkingHits, out RaycastHit hit) && hit.rigidbody == null)
                return true;
        }
        return false;
    }

    private void ReleaseParkingBrake()
    {
        if (!_parkingHeld) return;
        if (_body != null) _body.constraints &= ~_addedParkingAxes;
        _addedParkingAxes = RigidbodyConstraints.None;
        _parkingHeld = false;
    }

    protected override void FixedUpdate()
    {
        if (!HasMoveAuthority || _body == null || _body.isKinematic) ReleaseParkingBrake();
        base.FixedUpdate();
        if (!IsServerInitialized || _cargo == null) return;
        var tool = ActiveTool;
        if (!CargoAvailable() || tool == null || tool.tip == null)
        {
            ReleaseCargo();
            return;
        }
        _cargo.MovePosition(tool.tip.TransformPoint(_cargoOffset));
        _cargo.MoveRotation(tool.tip.rotation * _cargoRotation);
        MoveRiders(tool.tip.TransformPoint(_cargoOffset), tool.tip.rotation * _cargoRotation);
    }

    protected override void ApplyVisuals()
    {
        base.ApplyVisuals();
        ApplyToolSelection();
        var tool = ActiveTool;
        if (tool != null && tool.kind == CCMiniTool.Saw) tool.vertical = _sawVertical.Value;
        if (tool != null) tool.Animate(_power.Value, _grip.Value, Time.deltaTime);
    }

    private void ApplyToolSelection()
    {
        if (attachments == null || _visibleTool == _selected.Value) return;
        _visibleTool = _selected.Value;
        for (int i = 0; i < attachments.Length; i++)
        {
            var attachment = attachments[i];
            if (attachment != null) attachment.Show(i == _visibleTool);
        }
    }

    private bool Stopped() =>
        HasMoveAuthority && _body != null ? _body.linearVelocity.sqrMagnitude <= .25f : _speed <= .5f;

    private static bool HasGrip(CCMiniTool kind) =>
        kind == CCMiniTool.Clamp || kind == CCMiniTool.Grapple || kind == CCMiniTool.Forks;

    private static bool HasMotor(CCMiniTool kind) =>
        kind == CCMiniTool.Trencher || kind == CCMiniTool.Mulcher ||
        kind == CCMiniTool.Hammer || kind == CCMiniTool.Mixer || kind == CCMiniTool.Saw;

    private bool CargoAvailable()
    {
        if (_cargoNetwork == null || !_cargoNetwork.IsSpawned || (_cargoNetwork.Owner != null && _cargoNetwork.Owner.IsValid)) return false;
        var food = _cargo.GetComponentInParent<FoodPiece>();
        return food == null || (!food.IsConsumed && !food.IsHeld);
    }

    private void ReleaseCargo()
    {
        if (_cargo != null && CargoAvailable())
        {
            _cargo.isKinematic = false;
            _cargo.WakeUp();
        }
        DropRiders();
        _cargo = null;
        _cargoNetwork = null;
        if (IsServerInitialized) _grip.Value = false;
    }

    private Rigidbody FindCargo(CCMiniExcavatorAttachment tool, out NetworkObject networkObject)
    {
        networkObject = null;
        if (tool.tip == null) return null;
        Vector3 point = tool.tip.position;
        bool forks = tool.kind == CCMiniTool.Forks;
        int count = forks ?
            Physics.OverlapSphereNonAlloc(point, Mathf.Max(Reach(tool), forkCrateReach * Scale), _contacts, toolMask, QueryTriggerInteraction.Ignore) :
            Scan(tool);
        float nearest = float.PositiveInfinity;
        Rigidbody result = null;
        for (int i = 0; i < count; i++)
        {
            var col = _contacts[i];
            Rigidbody body = col.attachedRigidbody;
            if (body == null || body.isKinematic || body.mass > maxCargoMass ||
                !body.TryGetComponent(out NetworkObject net) || !net.IsSpawned ||
                (net.Owner != null && net.Owner.IsValid) || body.transform.IsChildOf(transform)) continue;
            var food = body.GetComponentInParent<FoodPiece>();
            var pallet = body.GetComponentInParent<BreakablePallet>();
            bool canLiftFood = tool.kind != CCMiniTool.Forks && food != null && !food.IsHeld && !food.IsConsumed;
            // v24.7: вилы поднимают ящики поставки (S/M/L) — если вилы подведены под дно.
            bool canLiftCrate = forks && body.GetComponent<SupplyCrate>() != null &&
                body.GetComponentInChildren<Collider>().bounds.min.y <= point.y + forkCrateMaxAbove * Scale;   // v25.2: дно ящика не выше вил (+запас)
            if (!canLiftFood && pallet == null && !canLiftCrate) continue;

            float distance = (col.ClosestPoint(point) - point).sqrMagnitude;
            if (distance >= nearest) continue;
            nearest = distance;
            result = body;
            networkObject = net;
        }
        return result;
    }

    private void CollectRiders()
    {
        _riders.Clear();
        if (_cargo == null) return;
        var crate = _cargo.GetComponent<SupplyCrate>();
        if (crate == null) { CollectBunch(); return; }
        Transform ct = _cargo.transform;
        Vector3 inner = crate.InnerSize;
        Vector3 center = ct.TransformPoint(crate.InnerBottom + Vector3.up * (inner.y * .5f + .25f));
        Vector3 half = new Vector3(inner.x * .5f, inner.y * .5f + .3f, inner.z * .5f);
        int n = Physics.OverlapBoxNonAlloc(center, half, _inside, ct.rotation, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            Rigidbody rb = _inside[i].attachedRigidbody;
            if (rb == null || rb == _cargo || rb.transform.IsChildOf(transform)) continue;
            if (rb.TryGetComponent(out NetworkObject net) && net.Owner != null && net.Owner.IsValid) continue; // в руке у игрока
            bool dup = false;
            foreach (var r in _riders) if (r.body == rb) { dup = true; break; }
            if (dup) continue;
            _riders.Add(new Rider
            {
                body = rb,
                pos = Quaternion.Inverse(ct.rotation) * (rb.position - ct.position),     // v29.8: без масштаба ящика
                rot = Quaternion.Inverse(ct.rotation) * rb.rotation,
                wasKinematic = rb.isKinematic
            });
            if (!rb.isKinematic) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
            rb.isKinematic = true;
        }
    }

    /// <summary>v29.7: клещи / грейфер взяли продукт — соседние куски едут пачкой.</summary>
    private void CollectBunch()
    {
        var tool = ActiveTool;
        if (tool == null || (tool.kind != CCMiniTool.Clamp && tool.kind != CCMiniTool.Grapple)) return;
        if (_cargo.GetComponentInParent<FoodPiece>() == null) return;
        Transform ct = _cargo.transform;
        float r = bunchRadius * Scale;
        float pack = r * .45f;                                                     // v29.8: пачка плотно в клещах (смещение без масштаба луковицы)
        int n = Physics.OverlapSphereNonAlloc(_cargo.position, r, _inside, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n && _riders.Count < bunchMax; i++)
        {
            Rigidbody rb = _inside[i].attachedRigidbody;
            if (rb == null || rb == _cargo || rb.isKinematic || rb.transform.IsChildOf(transform)) continue;
            var food = rb.GetComponentInParent<FoodPiece>();
            if (food == null || food.IsHeld || food.IsConsumed) continue;
            if (rb.TryGetComponent(out NetworkObject net) && net.Owner != null && net.Owner.IsValid) continue;
            bool dup = false;
            foreach (var x in _riders) if (x.body == rb) { dup = true; break; }
            if (dup) continue;
            _riders.Add(new Rider
            {
                body = rb,
                pos = Quaternion.Inverse(ct.rotation) * Pack(rb.position - ct.position, pack),
                rot = Quaternion.Inverse(ct.rotation) * rb.rotation,
                wasKinematic = false
            });
            rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero;
            rb.isKinematic = true;
        }
        if (_riders.Count > 0) Debug.Log($"[Мини-экскаватор] захват пачкой: +{_riders.Count} кусков", this);
    }

    /// <summary>v33: груз в клещах и то, что едет с ним, — не препятствие для руки.</summary>
    protected override bool ArmIgnores(Collider o)
    {
        Rigidbody rb = o.attachedRigidbody;
        if (rb == null) return false;
        if (_cargo != null && rb == _cargo) return true;
        foreach (var r in _riders) if (r.body == rb) return true;
        return false;
    }

    private static Vector3 Pack(Vector3 offset, float max)
    {
        float d = offset.magnitude;
        if (d <= max || d < 1e-4f) return offset;
        return offset * ((max + (d - max) * .15f) / d);
    }

    private void MoveRiders(Vector3 cratePos, Quaternion crateRot)
    {
        for (int i = _riders.Count - 1; i >= 0; i--)
        {
            var r = _riders[i];
            if (r.body == null) { _riders.RemoveAt(i); continue; }
            // игрок схватил продукт из ящика — отпускаем его
            if (r.body.TryGetComponent(out NetworkObject net) && net.Owner != null && net.Owner.IsValid)
            { _riders.RemoveAt(i); continue; }
            r.body.MovePosition(cratePos + crateRot * r.pos);
            r.body.MoveRotation(crateRot * r.rot);
        }
    }

    private void DropRiders()
    {
        foreach (var r in _riders)
        {
            if (r.body == null) continue;
            if (r.body.TryGetComponent(out NetworkObject net) && net.Owner != null && net.Owner.IsValid) continue;
            r.body.isKinematic = r.wasKinematic;
            if (!r.wasKinematic) r.body.WakeUp();
        }
        _riders.Clear();
    }

    [Server]
    private void Wind(ushort product, int n) => Wind(product, n, Food.FoodState.Minced);

    [Server]
    private void Wind(ushort product, int n, Food.FoodState state)
    {
        if (n <= 0) return;
        // v51: другое на винте — старое перемешалось с новым: считаем новым (что сейчас мелем)
        _woundProduct.Value = product;
        _woundState.Value = (byte)state;
        int w = Mathf.Min(255, _wound.Value + n);
        _wound.Value = (byte)w;
        if (w >= mulchWoundLimit) Debug.Log($"[Мини-экскаватор] на винт мульчера НАМОТАЛО {WoundName()} ({w}) — встал. Сними мастерком или лопатой", this);
    }

    // ── v25.6b: IScoopSource — намотанное на винт мульчера снимают мастерком / лопатой ──
    public bool PeekScoop(out ushort product, out Food.FoodState state)
    {
        product = _woundProduct.Value;
        state = (Food.FoodState)_woundState.Value;
        var tool = ActiveTool;
        return _wound.Value > 0 && product != 0 && tool != null && tool.kind == CCMiniTool.Mulcher && !_power.Value;
    }

    public int ServerScoop(int max, out ushort product, out Food.FoodState state, out byte cook, out byte clean)
    {
        cook = 0; clean = 45;                                                      // с винта — не первой свежести
        if (!PeekScoop(out product, out state) || max <= 0) return 0;
        int got = Mathf.Min(max, Mathf.Min(3, _wound.Value));
        _wound.Value = (byte)(_wound.Value - got);
        Debug.Log($"[Мини-экскаватор] сняли с винта {got} порц., осталось {_wound.Value}", this);
        return got;
    }

    /// <summary>v51: чем забит винт — по продукту и состоянию («пюре картофельное», «фарш», «лук тёртый»).</summary>
    private string WoundName()
    {
        var db = Food.FoodDatabase.Instance;
        Food.ProductDef d = db != null ? db.Get(_woundProduct.Value) : null;
        string t = d != null && !string.IsNullOrEmpty(d.Title) ? d.Title.ToLowerInvariant() : "мясо";
        var st = (Food.FoodState)_woundState.Value;
        if (st == Food.FoodState.Puree && !t.Contains("пюре")) return t + " (пюре)";
        if (st == Food.FoodState.Grated) return t + " (тёртый)";
        return t;
    }

    private static GUIStyle _mulchHint;

    private void OnGUI()
    {
        if (Event.current.type != EventType.Repaint) return;
        var tool = ActiveTool;
        if (tool == null || tool.kind != CCMiniTool.Mulcher) return;
        bool wound = _wound.Value >= mulchWoundLimit, hot = _overheat.Value;
        bool warm = _heatNet.Value >= 70;
        if (!wound && !hot && !warm && _wound.Value == 0) return;
        Camera cam = Camera.main;
        bool near = IsDriving || (cam != null && (cam.transform.position - tool.transform.position).sqrMagnitude < 64f);
        if (!near) return;
        string t = hot ? $"Мульчер ПЕРЕГРЕЛСЯ — остывает ({_heatNet.Value}%)"
                 : wound ? $"На винт мульчера намотало: {WoundName()} — встал. Мотор выкл, сними мастерком или лопатой (ЛКМ по мульчеру): {_wound.Value}"
                 : warm ? $"Мульчер греется: {_heatNet.Value}% — дай передышку"
                 : $"На винте: {WoundName()} {_wound.Value}/{mulchWoundLimit}";
        if (_mulchHint == null) { _mulchHint = new GUIStyle(GUI.skin.box) { fontSize = 15, alignment = TextAnchor.MiddleCenter, wordWrap = true }; _mulchHint.normal.textColor = Color.white; }
        float w = Mathf.Min(760f, Screen.width - 40f);
        GUI.Box(new Rect((Screen.width - w) * .5f, Screen.height * .34f, w, 42f), t, _mulchHint);
    }

    private Collider _mulchZone;

    /// <summary>v33d: у винта мульчера нет коллайдера — зона-триггер по его модели, чтобы мастерок/лопата «видели» винт.</summary>
    private void EnsureMulchZone()
    {
        if (_mulchZone != null || attachments == null) return;
        foreach (var t in attachments)
        {
            if (t == null || t.kind != CCMiniTool.Mulcher) continue;
            Bounds b = new Bounds(); bool any = false;
            foreach (MeshFilter mf in t.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                foreach (Vector3 c in Corners(mf.sharedMesh.bounds))
                {
                    Vector3 l = t.transform.InverseTransformPoint(mf.transform.TransformPoint(c));
                    if (!any) { b = new Bounds(l, Vector3.zero); any = true; } else b.Encapsulate(l);
                }
            }
            if (!any) return;
            var go = new GameObject("MulchScoopZone (auto)") { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(t.transform, false);
            var bc = go.AddComponent<BoxCollider>();
            bc.isTrigger = true; bc.center = b.center; bc.size = b.size * 1.1f;
            _mulchZone = bc;
            return;
        }
    }

    private static IEnumerable<Vector3> Corners(Bounds b)
    {
        for (int i = 0; i < 8; i++)
            yield return b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
    }

    private void LateUpdate()
    {
        EnsureMulchZone();
        // пар над перегретым мульчером (у всех)
        var tool = ActiveTool;
        bool on = _overheat.Value && tool != null && tool.kind == CCMiniTool.Mulcher && tool.tip != null && !Application.isBatchMode;
        if (on && _steam == null)
        {
            var go = new GameObject("Mulcher Steam (auto)") { hideFlags = HideFlags.DontSave };
            _steam = go.AddComponent<ParticleSystem>();
            _steam.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = _steam.main; main.loop = true; main.startLifetime = 1.6f; main.startSpeed = 1.2f;
            main.startSize = new ParticleSystem.MinMaxCurve(.4f, 1f); main.startColor = new Color(1f, 1f, 1f, .5f);
            main.gravityModifier = -.15f; main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = _steam.emission; em.rateOverTime = 25f;
            var sh = _steam.shape; sh.shapeType = ParticleSystemShapeType.Sphere; sh.radius = .3f * Scale;
            var r = go.GetComponent<ParticleSystemRenderer>();
            Shader sd = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (sd != null) r.sharedMaterial = new Material(sd) { hideFlags = HideFlags.DontSave };
        }
        if (_steam == null) return;
        if (tool != null && tool.tip != null) _steam.transform.position = tool.tip.position;
        if (on && !_steam.isEmitting) _steam.Play();
        else if (!on && _steam.isEmitting) _steam.Stop(true, ParticleSystemStopBehavior.StopEmitting);
    }

    private float _mulchT;
    [Tooltip("v25.6: мульчер в таре — секунд на один кусок мяса (кусок → фарш прямо в таре)")]
    [Min(.1f)] public float mulchSecondsPerPiece = .6f;
    [Header("v25.6b: мульчер ломается")]
    [Tooltip("Сколько порций мяса намотается на винт — и он встанет. Снимать мастерком или лопатой (ЛКМ по мульчеру)")]
    [Range(2, 40)] public int mulchWoundLimit = 10;
    [Tooltip("Шанс, что кусок намотается на винт (за каждый смолотый кусок)")]
    [Range(0f, 1f)] public float mulchWindChance = .35f;
    [Tooltip("Сколько секунд мотор (мульчер) работает подряд до перегрева")]
    [Min(5f)] public float mulchOverheatSeconds = 90f;
    [Tooltip("Сколько секунд остывать после перегрева (до 30% нагрева)")]
    [Min(3f)] public float mulchCooldownSeconds = 40f;

    /// <summary>
    /// v25.6: мульчер опущен в тару (корыто, ведро, кузов) — куски мяса в ней по одному мелются в фарш:
    /// кусок исчезает, в таре прибавляется фарш (столько порций, сколько дал бы измельчитель).
    /// </summary>
    private bool MulchInCookware(Vector3 point, float dt)
    {
        Cookware cw = null;
        float sc = Scale, closest = .9f * sc * .9f * sc;
        foreach (var c in Cookware.All)
        {
            if (c == null || c == bucket || !c.IsServerInitialized) continue;
            if (c.IsInside(point) || c.IsInside(point + Vector3.down * .5f * sc)) { cw = c; break; }   // v29.2: винт чуть над краем — тоже в таре
            Vector3 d = c.MouthPoint - point;
            float h = d.x * d.x + d.z * d.z;
            if (h >= closest || d.y < -.3f * sc || d.y > .8f * sc) continue;
            cw = c; closest = h;
        }
        if (cw == null) return false;
        cw.ServerAgitate(.9f);                                               // v30: винт в таре — мешает (набухший мякиш уходит в массу)
        AdoptStrays(cw);                                                     // v52: куски, что лежат в таре, но не числятся в ней — тоже в работу
        float reach = Mathf.Max(mulchReach, 2.2f) * sc;                       // v33: винт хватает шире (в сцене могло остаться старое 1.3)
        FoodPiece best = null; float bd = reach * reach;
        FoodPiece far = null; float fd = float.MaxValue;                     // v32: в большой таре — ближайший кусок где угодно в ней
        var skipped = new System.Text.StringBuilder();
        int loose = 0, meat = 0, veg = 0;
        foreach (FoodPiece p in cw.Loose)
        {
            if (p == null || p.IsHeld || p.IsConsumed) continue;
            // v32: остаток туши — точка у куска, а не у корня туши (окорок может лежать далеко от корня)
            Collider pc0 = p.GetComponentInChildren<Collider>();
            Vector3 at = pc0 != null ? pc0.bounds.center : p.transform.position;
            // v33c: кусок числится в таре — мелем, даже если утонул в фарше / провалился за видимое дно
            if (!cw.IsInside(at) && !cw.IsInside(p.transform.position) && (at - point).sqrMagnitude > 100f * sc * sc) continue;
            loose++;
            bool isMeat = ShredderStation.MinceOf(p, out _, out _, out _);
            if (!isMeat && !VegMashOf(p.ProductId, p.State, out _))                  // v29.9: чищеный лук и др. овощи — тереть
            {
                if (skipped.Length < 300) skipped.Append($"«{p.Def?.Title}» ({Food.FoodStateInfo.NameOf(p.State)}{SkipWhy(p)}); ");
                continue;
            }
            if (isMeat) meat++; else veg++;
            // v29.2: ближе к винту (по точке куска, ближайшей к винту — большой кусок достаётся краем)
            Collider pc = pc0;
            Vector3 near = pc != null && pc.enabled ? pc.ClosestPoint(point) : p.transform.position;
            float d = (near - point).sqrMagnitude;
            if (d < bd) { bd = d; best = p; }
            if (d < fd) { fd = d; far = p; }
        }
        bool reached = best != null;
        if (best == null && far != null) best = far;                         // винт в таре — затягивает и дальний кусок (медленнее)
        if (best != null) PullTo(best, point, reached ? 1.2f : 2.2f);        // v52: кусок видно тянет к винту
        // v29.9: рецепт ждёт «перемолоть» (хлебная масса: мякиш размок в молоке) — мульчер и есть отбойник
        if (best == null && Food.CookRecipeBook.Wants(cw, Food.CookStepKind.Grind) && Food.CookRecipeBook.ServerProcess(cw, Food.CookStepKind.Grind, dt))
        {
            cw.ServerAgitate(.5f);
            if (Time.time > _mulchHintAt) { _mulchHintAt = Time.time + 3f; Debug.Log($"[Мини-экскаватор] мульчер: мелю по рецепту в «{cw.Def?.Title}»", this); }
            return true;
        }
        if (best == null && MulchContent(cw, dt)) return true;              // v29.5: мясо уже порциями в таре — тоже в фарш
        if (best == null)
        {
            if (Time.time > _mulchHintAt)
            {
                _mulchHintAt = Time.time + 2f;
                Debug.Log($"[Мини-экскаватор] мульчер в «{cw.Def?.Title}»: молоть нечего — кусков в таре {loose}, мяса {meat}, овощей тереть {veg}" +
                          (skipped.Length > 0 ? $". Не мелю: {skipped}" : ""), this);
            }
            return true;                                                     // в таре — по полу не мелем
        }
        if (Time.time > _mulchHintAt)
        {
            _mulchHintAt = Time.time + 3f;
            Debug.Log($"[Мини-экскаватор] мульчер в «{cw.Def?.Title}»: мелю «{best.Def?.Title}» ({Food.FoodStateInfo.NameOf(best.State)}){(reached ? "" : " — затягиваю издалека")}" +
                      (skipped.Length > 0 ? $"; не мелю: {skipped}" : ""), this);
        }
        _mulchT += reached ? dt : dt * .6f;
        cw.ServerAgitate(.3f);
        if (_mulchT < mulchSecondsPerPiece) return true;
        _mulchT = 0f;
        ushort product; Food.FoodState state; int portions;
        if (!ShredderStation.MinceOf(best, out product, out state, out portions))
        {
            if (!VegMashOf(best.ProductId, best.State, out state)) return true;
            product = best.ProductId; portions = Food.FoodMeasure.PiecePortions(best);       // v33: по мерке (луковица ≈ 4)
        }
        byte cook = best.Cook;
        if (!best.ServerTryConsume()) return true;
        int added = cw.ServerAddContent(product, state, portions, cook);
        Wind(product, Random.value < mulchWindChance ? Random.Range(1, 4) : 0, state);
        Debug.Log($"[Мини-экскаватор] мульчер: «{best.Def?.Title}» → {Food.FoodStateInfo.NameOf(state)} {added} порц. в «{cw.Def?.Title}»", this);
        best.NetworkObject.Despawn();
        return true;
    }

    private float _adoptAt;
    private readonly Collider[] _strayHits = new Collider[64];

    /// <summary>v52: всё, что физически лежит в полости тары (или на её кромке), но не числится в ней куском, — принять в тару.</summary>
    private void AdoptStrays(Cookware cw)
    {
        if (Time.time < _adoptAt) return;
        _adoptAt = Time.time + .3f;
        Collider iv = cw.InsideVolume;
        if (iv == null) return;
        Bounds b = iv.bounds;
        int n = Physics.OverlapBoxNonAlloc(b.center, b.extents + new Vector3(.15f, .4f, .15f), _strayHits, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            FoodPiece p = _strayHits[i].GetComponentInParent<FoodPiece>();
            if (p == null || p.IsHeld || p.IsConsumed) continue;
            bool listed = false;
            foreach (FoodPiece q in cw.Loose) if (q == p) { listed = true; break; }
            if (listed) continue;
            if (!ShredderStation.MinceOf(p, out _, out _, out _) && !VegMashOf(p.ProductId, p.State, out _)) continue;
            cw.ServerAdoptLoose(p);
        }
    }

    /// <summary>v52: подтянуть кусок к винту (видно, как его засасывает), не швыряя.</summary>
    private static void PullTo(FoodPiece p, Vector3 point, float speed)
    {
        Rigidbody rb = p != null ? p.GetComponent<Rigidbody>() : null;
        if (rb == null || rb.isKinematic) return;
        Vector3 d = point - rb.position; d.y = Mathf.Min(d.y, 0f);
        if (d.sqrMagnitude < .01f) return;
        Vector3 want = d.normalized * speed;
        rb.linearVelocity = Vector3.Lerp(rb.linearVelocity, new Vector3(want.x, rb.linearVelocity.y, want.z), .35f);
    }

    /// <summary>v33b: почему кусок не мелется — для подсказки в консоли.</summary>
    private static string SkipWhy(FoodPiece p)
    {
        if (p.GetComponent<Food.FoodCarcass>() is Food.FoodCarcass fc) return fc.PartsLeft > 3 ? $" — туша из {fc.PartsLeft} кусков, сначала распилить" : " — туша";
        string t = p.Def != null && p.Def.Title != null ? p.Def.Title.ToLowerInvariant() : "";
        if (p.State == Food.FoodState.Dirty) return " — сначала помыть";
        if (p.State == Food.FoodState.Washed || p.State == Food.FoodState.Raw) return " — сначала почистить";
        if (t.Contains("ребр") || t.Contains("рёбр") || t.Contains("сало") || t.Contains("кост")) return " — в фарш не идёт";
        return "";
    }

    [Tooltip("v29.5: сколько порций мяса из содержимого тары мульчер перемалывает за раз")]
    public int mulchContentPortions = 6;

    /// <summary>v29.5: мясо в таре порциями (кинули раньше, «глотнула») — мелем прямо в содержимом.</summary>
    private bool MulchContent(Cookware cw, float dt)
    {
        if (cw.Bag == null) return false;
        Food.BagEntry src = default; bool found = false;
        ushort mince = 0; Food.FoodState ms = Food.FoodState.None;
        foreach (Food.BagEntry e in cw.Bag.Entries)
            if (e.Count > 0 && ShredderStation.MinceOfContent(e.Product, e.State, out mince, out ms)) { src = e; found = true; break; }
        if (!found)                                                          // v29.9: овощи порциями (кусочки лука) — тереть
            foreach (Food.BagEntry e in cw.Bag.Entries)
                if (e.Count > 0 && VegMashOf(e.Product, e.State, out ms)) { src = e; mince = e.Product; found = true; break; }
        if (!found) return false;
        _mulchT += dt;
        cw.ServerAgitate(.3f);
        if (_mulchT < mulchSecondsPerPiece * .5f) return true;
        _mulchT = 0f;
        int taken = cw.ServerTake(src.Product, Mathf.Min(src.Count, Mathf.Max(1, mulchContentPortions)));
        if (taken <= 0) return true;
        int added = cw.ServerAddContent(mince, ms, taken, src.Cook);
        Wind(mince, Random.value < mulchWindChance * .5f ? 1 : 0, ms);
        Debug.Log($"[Мини-экскаватор] мульчер: из тары {taken} порц. → {Food.FoodStateInfo.NameOf(ms)} {added} порц. в «{cw.Def?.Title}»", this);
        return true;
    }

    /// <summary>v29.9: во что мульчер превратит овощ: тёртое (Grate), иначе пюре (Mash). Не мясо.</summary>
    private static bool VegMashOf(ushort productId, Food.FoodState st, out Food.FoodState outState)
    {
        outState = st;
        var db = Food.FoodDatabase.Instance;
        if (db == null || db.Table == null) return false;
        if (st == Food.FoodState.Puree || st == Food.FoodState.Minced) return false;
        if (st == Food.FoodState.Grated) return false;
        // тёртое — первым: фаршу для котлет нужен ТЁРТЫЙ лук; нет такого правила — пюре
        if (db.Table.TryGet(productId, st, Food.FoodProcess.Grate, out Food.FoodTransition t)) { outState = t.To; return true; }
        if (db.Table.TryGet(productId, st, Food.FoodProcess.Mash, out t)) { outState = t.To; return true; }
        return false;
    }

    private float _lastCarcassSaw = -10f;
    private float _mulchHintAt;

    /// <summary>v25.5: траншеекопатель у туши — пропиливает шов там, где цепь касается (грубо и широко).</summary>
    private bool SawCarcass(CCMiniExcavatorAttachment tool)
    {
        int count = Scan(tool);
        Vector3 tip = tool.tip.position;
        Food.FoodCarcass best = null; Vector3 at = tip; float bd = float.PositiveInfinity;
        for (int i = 0; i < count; i++)
        {
            Collider col = _contacts[i];
            if (col == null || col.transform.IsChildOf(transform)) continue;
            var fc = col.GetComponentInParent<Food.FoodCarcass>();
            if (fc == null || !fc.TraceSeam || !fc.CanCut) continue;
            Vector3 p = col.ClosestPoint(tip);
            float d = (p - tip).sqrMagnitude;
            // v28.5: коллайдер куска — коробка больше мяса; кончик внутри коробки → пилим там, где кончик
            if (d < bd) { bd = d; best = fc; at = d < 1e-6f ? tip : p; }
        }
        if (best == null) return false;
        if (_stuck.Value) return true;                                      // застряла — цепь стоит
        if (Time.time - _lastCarcassSaw < .08f) return true;
        bool newStroke = Time.time - _lastCarcassSaw > .4f;
        _lastCarcassSaw = Time.time;
        // v28.6: пилим там, где кончик (туша сама притянет к ближайшей линии разделки), без застревания
        best.ServerSawAt(tip, tool.kind == CCMiniTool.Saw ? sawCarcassWidth : trencherCarcassWidth, newStroke, NetworkObject,
            toolsJamInCarcass ? Food.FoodCarcass.JamKind.Trencher : Food.FoodCarcass.JamKind.None, 1.6f);
        return true;
    }

    private int Scan(CCMiniExcavatorAttachment tool) =>
        Physics.OverlapSphereNonAlloc(tool.tip.position, Reach(tool), _contacts, toolMask,
            QueryTriggerInteraction.Collide);

    private void RunTool(CCMiniExcavatorAttachment tool, float dt)
    {
        if ((tool.kind == CCMiniTool.Trencher || tool.kind == CCMiniTool.Saw) && SawCarcass(tool)) return;   // v25.5 / v28.5: траншеекопатель и диск пилят тушу по шву
        if (tool.kind == CCMiniTool.Mulcher && (_wound.Value >= mulchWoundLimit || (mulcherOverheats && _overheat.Value)))   // v25.6b: намотало / перегрев — винт стоит
        {
            if (Time.time > _mulchHintAt) { _mulchHintAt = Time.time + 3f; Debug.Log($"[Мини-экскаватор] мульчер СТОИТ: на винт намотало {WoundName()} ({_wound.Value}/{mulchWoundLimit}) — выключи мотор (отпусти ПКМ) и сними мастерком/лопатой: ЛКМ по мульчеру", this); }
            return;
        }
        if (tool.kind == CCMiniTool.Mulcher && MulchInCookware(tool.tip.position, dt)) return;   // v25.6: мульчер в таре — фарш
        if (tool.kind == CCMiniTool.Mixer)
        {
            Mix(tool.tip.position, dt);
            return;
        }

        if (tool.kind == CCMiniTool.Hammer && Time.time < _nextHit) return;
        int count = Scan(tool);
        Vector3 point = tool.tip.position;
        float nearest = float.PositiveInfinity;
        FoodPiece piece = null;
        IHammerTarget target = null;
        Food.FoodProcess process = Food.FoodProcess.None;

        for (int i = 0; i < count; i++)
        {
            Collider col = _contacts[i];
            if (col.transform.IsChildOf(transform)) continue;
            float distance = (col.ClosestPoint(point) - point).sqrMagnitude;
            if (distance >= nearest) continue;

            var hitTarget = tool.kind == CCMiniTool.Hammer ? col.GetComponentInParent<IHammerTarget>() : null;
            var hitFood = col.GetComponentInParent<FoodPiece>();
            Food.FoodProcess work = GetProcess(tool.kind, hitFood);
            if (hitTarget == null && work == Food.FoodProcess.None) continue;
            nearest = distance;
            target = hitTarget;
            piece = hitFood;
            process = work;
        }

        if (tool.kind == CCMiniTool.Hammer)
        {
            if (target == null && piece == null) return;
            _nextHit = Time.time + .26f;
            if (target != null) target.ServerHammerHit(point, -tool.transform.up);
            else piece.ServerAddWork(process, .26f);
            Component hitThing = target as Component;
            if (hitThing == null && piece != null) hitThing = piece;
            ServerShock(point, hitThing);                                         // v34: удар молота — всё лёгкое рядом подпрыгивает
        }
        else if (piece == null && tool.kind == CCMiniTool.Mulcher)
        {
            // v52: на полу — ближайший подходящий кусок рядом тянется к винту (не надо целиться миллиметрами)
            Collider[] near = Physics.OverlapSphere(point, 1.6f * Scale, ~0, QueryTriggerInteraction.Ignore);
            FoodPiece bestP = null; float bd = float.MaxValue;
            foreach (Collider c in near)
            {
                FoodPiece fp = c.GetComponentInParent<FoodPiece>();
                if (fp == null || fp.IsHeld || fp.IsConsumed || GetProcess(tool.kind, fp) == Food.FoodProcess.None) continue;
                float d = (c.ClosestPoint(point) - point).sqrMagnitude;
                if (d < bd) { bd = d; bestP = fp; }
            }
            if (bestP != null) PullTo(bestP, point, 2f);
        }
        else if (piece != null)
        {
            piece.ServerAddWork(process, dt);
            if (tool.kind == CCMiniTool.Mulcher && process == Food.FoodProcess.Mince)
            {
                _woundAcc += dt * mulchWindChance * .5f;                           // мелешь по полу — тоже наматывается
                if (_woundAcc >= 1f)
                {
                    _woundAcc -= 1f;
                    // v51: наматывается то, во что мелем этот кусок (мясо — фарш, овощ — пюре/тёртое)
                    if (ShredderStation.MinceOf(piece, out ushort wp, out Food.FoodState ws, out _)) Wind(wp, 1, ws);
                    else if (VegMashOf(piece.ProductId, piece.State, out Food.FoodState vs)) Wind(piece.ProductId, 1, vs);
                    else Wind(piece.ProductId, 1, Food.FoodState.Minced);
                }
            }
        }
    }

    [Header("v34: молот — ударная волна")]
    [Tooltip("Радиус, в котором всё лёгкое подпрыгивает от удара (м, × размер машины)")]
    public float shockRadius = 2.2f;
    [Tooltip("Скорость подброса, м/с")]
    public float shockUp = 3.2f;
    [Tooltip("Тяжелее этого (кг) — не подпрыгивает")]
    public float shockMaxMass = 80f;
    [Tooltip("Не чаще раза в столько секунд")]
    public float shockCooldown = .4f;
    private float _nextShock;
    private readonly Collider[] _shockHits = new Collider[96];
    private readonly HashSet<Rigidbody> _shockDone = new HashSet<Rigidbody>();

    /// <summary>v34: удар молотом с экскаватора — предметы и коты рядом чуть подлетают (не та тара, по которой бьёшь).</summary>
    [Server]
    private void ServerShock(Vector3 at, Component hitThing)
    {
        if (Time.time < _nextShock) return;                                       // не трясём каждый тик молота
        _nextShock = Time.time + shockCooldown;
        float r = shockRadius * Scale;
        Rigidbody hitBody = hitThing != null ? hitThing.GetComponentInParent<Rigidbody>() : null;
        // то, по чему бьём, и всё, что лежит в нём, — не подпрыгивает
        Bounds keep = new Bounds(at, Vector3.zero);
        bool hasKeep = false;
        if (hitThing != null)
        {
            Transform root = hitBody != null ? hitBody.transform : hitThing.transform;
            foreach (Collider c in root.GetComponentsInChildren<Collider>())
            {
                if (c.isTrigger) continue;
                if (!hasKeep) { keep = c.bounds; hasKeep = true; } else keep.Encapsulate(c.bounds);
            }
            if (hasKeep) keep.Expand(new Vector3(.1f, .5f, .1f));
        }
        int n = Physics.OverlapSphereNonAlloc(at, r, _shockHits, ~0, QueryTriggerInteraction.Ignore);
        _shockDone.Clear();
        for (int i = 0; i < n; i++)
        {
            Rigidbody rb = _shockHits[i].attachedRigidbody;
            if (rb == null || rb.isKinematic || rb == hitBody || rb == _body || rb.mass > shockMaxMass || !_shockDone.Add(rb)) continue;
            if (rb.transform.IsChildOf(transform)) continue;
            if (hasKeep && keep.Contains(rb.worldCenterOfMass)) continue;            // лежит в бьемой таре
            float k = 1f - Mathf.Clamp01((rb.worldCenterOfMass - at).magnitude / r);
            Vector3 side = Vector3.ProjectOnPlane(rb.worldCenterOfMass - at, Vector3.up).normalized * .6f;
            rb.AddForce((Vector3.up * (shockUp * (.5f + k)) + side + Random.insideUnitSphere * .4f), ForceMode.VelocityChange);
            rb.AddTorque(Random.insideUnitSphere * 3f, ForceMode.VelocityChange);
        }
        RpcShock(at, r);
    }

    [ObserversRpc(RunLocally = false)]
    private void RpcShock(Vector3 at, float r)
    {
        if (IsDriving) return;                                                   // водитель в кабине не прыгает
        Camera cam = Camera.main;
        FirstPersonController fpc = cam != null ? cam.GetComponentInParent<FirstPersonController>() : null;
        if (fpc == null) return;
        float d = Vector3.Distance(fpc.transform.position, at);
        if (d > r) return;
        fpc.LaunchUp(shockUp * (.45f + .55f * (1f - d / r)));                    // кот подпрыгивает от удара
    }

    private static Food.FoodProcess GetProcess(CCMiniTool kind, FoodPiece piece)
    {
        if (piece == null || piece.IsHeld || piece.IsConsumed) return Food.FoodProcess.None;
        if ((kind == CCMiniTool.Trencher || kind == CCMiniTool.Saw) && piece.CanApplyNow(Food.FoodProcess.Cut)) return Food.FoodProcess.Cut;
        if (kind == CCMiniTool.Hammer && piece.CanApplyNow(Food.FoodProcess.Pound)) return Food.FoodProcess.Pound;
        if (kind != CCMiniTool.Mulcher) return Food.FoodProcess.None;

        if (piece.CanApplyNow(Food.FoodProcess.Mince)) return Food.FoodProcess.Mince;
        if (piece.CanApplyNow(Food.FoodProcess.Mash)) return Food.FoodProcess.Mash;
        if (piece.CanApplyNow(Food.FoodProcess.Grate)) return Food.FoodProcess.Grate;
        return Food.FoodProcess.None;
    }

    private void Mix(Vector3 point, float dt)
    {
        Cookware nearest = null;
        float sc = Scale, closest = .55f * sc * .55f * sc;
        foreach (var cookware in Cookware.All)
        {
            if (cookware == null || cookware == bucket || !cookware.IsServerInitialized) continue;
            if (cookware.IsInside(point)) { nearest = cookware; break; }
            Vector3 delta = cookware.MouthPoint - point;
            float horizontal = delta.x * delta.x + delta.z * delta.z;
            if (horizontal >= closest || delta.y < -.18f * sc || delta.y > .6f * sc) continue;
            nearest = cookware;
            closest = horizontal;
        }
        if (nearest == null) { PeelNear(point, dt); return; }
        nearest.ServerAgitate(.85f);
        int peeled = 0;                                                            // v29.7: миксер-щётка чистит целые мытые овощи
        foreach (FoodPiece p in nearest.Loose)
            if (p != null && !p.IsConsumed && !p.IsHeld && p.CanApplyNow(Food.FoodProcess.Peel))
            { p.ServerAddWork(Food.FoodProcess.Peel, dt * mixerPeelSpeed); peeled++; }
        if (peeled > 0) return;
        if (!Food.CookRecipeBook.ServerProcessAny(nearest, 0f, Food.CookStepKind.Whip, Food.CookStepKind.Mix))
            Food.ChocolateWork.ServerMix(nearest, dt);
    }

    /// <summary>v29.7: миксер на полу — чистит мытые овощи рядом с венчиком.</summary>
    private void PeelNear(Vector3 point, float dt)
    {
        int n = Physics.OverlapSphereNonAlloc(point, .6f * Scale, _inside, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            var p = _inside[i].GetComponentInParent<FoodPiece>();
            if (p != null && !p.IsConsumed && !p.IsHeld && p.CanApplyNow(Food.FoodProcess.Peel))
                p.ServerAddWork(Food.FoodProcess.Peel, dt * mixerPeelSpeed);
        }
    }
}
