using CatCooks.Food;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

public sealed class CCConcreteTruckVehicle : WheeledVehicle
{
    public Transform drumPivot;
    public Cookware cookware;
    [Min(0)] public float drumSpeed = 40;
    [Min(0)] public float spinAcceleration = 30;
    public Transform mixLever, dischargeLever, chutePivot, chuteOutlet;
    public LiquidPourSource stream;
    [Min(0)] public float flowSpeed = 1.8f;
    [Range(0, 70)] public float chuteArc = 40f;
    [Min(.25f)] public float portionsPerSecond = 6;
    public LiquidPuddle puddlePrefab;

    [Tooltip("v76: горячее этой температуры — вращение только перемешивает (шаг «Варить» не сбивается)")]
    public float autoSpinFromC = 60f;
    private CookwareHeat _heat;
    private MixerFoam _lid;
    private CookwareLiquidVisual _liquidVisual;
    private SuissaMixer _suissa;
    private readonly CookRecipeBook.Kvass.Batch _kvass = new();
    private readonly SyncVar<string> _kvassHint = new(string.Empty);
    private readonly SyncVar<byte> _kvassStage = new(0);
    private readonly SyncVar<byte> _kvassProgress = new(0);
    private readonly SyncVar<int> _direction = new(0);
    // v76: рычаг барабана — 3 положения по кругу: вверх (+1) → стоп → вниз (−1) → стоп …
    private readonly SyncVar<byte> _mixStep = new(0);
    // v76: рычаг подачи — вкл/выкл слив в жёлоб в любой момент (готово или нет)
    private readonly SyncVar<bool> _pourOn = new(false);
    private readonly SyncVar<int> _chuteStep = new(0);
    private readonly SyncVar<bool> _pouring = new(false);
    private readonly RaycastHit[] _hits = new RaycastHit[32];
    private Quaternion _drumRest, _chuteRest, _mixRest, _dischargeRest;
    private Vector3 _drumScale;
    private KvassPressureMesh _drumPressure;
    private bool _bound;
    private float _swelling, _burstVisualUntil;
    private float _angle, _speed, _chuteAngle, _mixAngle, _dischargeAngle;
    private float _nextUse, _pourBudget, _lastPour;

    public void ServerUseRearPart(CCConcreteTruckRearPart.Action action)
    {
        if (!IsServerInitialized || Time.time < _nextUse) return;
        _nextUse = Time.time + .15f;
        if (action == CCConcreteTruckRearPart.Action.AimChute)
        {
            _chuteStep.Value = (_chuteStep.Value + 1) % 3;
            return;
        }
        if (action == CCConcreteTruckRearPart.Action.Mix)
        {
            // v76: рычаг барабана: стоп → вверх (крутит в одну сторону) → стоп → вниз (в другую) → стоп …
            _mixStep.Value = (byte)((_mixStep.Value + 1) % 4);
            _direction.Value = _mixStep.Value == 1 ? 1 : _mixStep.Value == 3 ? -1 : 0;
            return;
        }
        // v76: рычаг подачи — включить/выключить слив по жёлобу
        _pourOn.Value = !_pourOn.Value;
        if (_pourOn.Value) ServerVentKvass(true);
    }

    protected override void ApplyVisuals()
    {
        base.ApplyVisuals();
        if (!_bound)
        {
            if (drumPivot != null)
            {
                _drumRest = drumPivot.localRotation;
                _drumScale = drumPivot.localScale;
                Transform shell = drumPivot.Find("concrete container");
                MeshFilter filter = shell != null ? shell.GetComponent<MeshFilter>() : null;
                if (filter == null) filter = drumPivot.GetComponentInChildren<MeshFilter>(true);
                _drumPressure = KvassPressureMesh.Bind(filter, drumPivot, false);
            }
            if (chutePivot != null) _chuteRest = chutePivot.localRotation;
            if (mixLever != null) _mixRest = mixLever.localRotation;
            if (dischargeLever != null) _dischargeRest = dischargeLever.localRotation;
            if (cookware != null)
            {
                _heat = cookware.GetComponent<CookwareHeat>();
                _lid = cookware.GetComponent<MixerFoam>();
                _liquidVisual = cookware.GetComponentInChildren<CookwareLiquidVisual>(true);
                _suissa = cookware.GetComponent<SuissaMixer>();
                if (_liquidVisual != null && drumPivot != null) _liquidVisual.FitConcreteDrum(drumPivot, transform.up);
            }
            _bound = true;
        }

        float dt = Mathf.Min(Time.deltaTime, .1f);
        _speed = Mathf.MoveTowards(_speed, _direction.Value * drumSpeed, spinAcceleration * dt);
        _angle = Mathf.Repeat(_angle + _speed * dt, 360);
        if (drumPivot != null)
        {
            int pressure = KvassPressureStage;
            float targetSwelling = pressure == 2 ? 1f : pressure == 1 ? .57f : 0f;
            _swelling = Mathf.MoveTowards(_swelling, targetSwelling, dt * (pressure == 0 ? 6f : 2.2f));
            float flex = _swelling * (pressure == 2 ? 1f + .085f * Mathf.Sin(Time.time * 16f) : 1f);
            if (_drumPressure != null) _drumPressure.Apply(flex);
            else drumPivot.localScale = Vector3.Scale(_drumScale, Vector3.one + new Vector3(.38f, .35f, .035f) * flex);
            float shake = pressure == 2 ? Mathf.Sin(Time.time * 26f) * 3.8f : 0f;
            drumPivot.localRotation = _drumRest * Quaternion.Euler(shake, shake * .58f, _angle);
        }

        float target = _chuteStep.Value == 1 ? -chuteArc : _chuteStep.Value == 2 ? chuteArc : 0;
        _chuteAngle = Mathf.MoveTowards(_chuteAngle, target, 75f * dt);
        if (chutePivot != null)
            chutePivot.localRotation = _chuteRest * Quaternion.AngleAxis(_chuteAngle, Vector3.up);
        AnimateLever3(mixLever, _mixRest, ref _mixAngle, _direction.Value, dt);
        AnimateLever(dischargeLever, _dischargeRest, ref _dischargeAngle, _pourOn.Value, dt);

        if (IsServerInitialized && cookware != null)
        {
            // v76: крутит игрок рычагом. Горячее — вращение только мешает (шаг «Варить» не сбиваем)
            bool cooking = _heat != null && _heat.TemperatureC >= autoSpinFromC && !cookware.IsEmpty;
            bool rotating = _direction.Value != 0 && Mathf.Abs(_speed) > 5f;
            bool makingSuissa = _suissa != null && _suissa.ServerTick(rotating, _pourOn.Value, dt);
            if (rotating)
            {
                cookware.ServerAgitate(.5f);
                if (!makingSuissa && !CookRecipeBook.Kvass.ServerMix(cookware, dt) && !cooking &&
                    !CookRecipeBook.ServerProcessAny(cookware, dt, CookStepKind.Mix, CookStepKind.Whip))
                    ChocolateWork.ServerMix(cookware, dt);
            }
            string hint = _kvass.Tick(cookware, _lid, _heat, rotating, _direction.Value == 0 && Mathf.Abs(_speed) < 1f, _pourOn.Value, dt);
            if (_kvassHint.Value != hint) _kvassHint.Value = hint;
            _kvassStage.Value = (byte)_kvass.CurrentStage;
            _kvassProgress.Value = _kvass.Progress;
            if (_kvass.BurstDue) ServerVentKvass(false);
            TickDischarge(dt);
        }
        if (stream != null)
        {
            stream.Flow = _pouring.Value ? 1 : 0;
            if (_liquidVisual != null) stream.LiquidColor = _liquidVisual.LiquidColor;
        }
    }

    private static void AnimateLever3(Transform lever, Quaternion rest, ref float angle, int dir, float dt)
    {
        if (lever == null) return;
        angle = Mathf.MoveTowards(angle, dir * 22f, dt * 135);
        lever.localRotation = rest * Quaternion.AngleAxis(angle, Vector3.forward);
    }

    /// <summary>v176: серверное управление барабаном и жёлобом от котов-монолитчиков (не ломает ручное управление игрока).</summary>
    public void ServerAiSetMixer(int drumDir, int chuteStep, bool pourVisual)
    {
        if (!IsServerInitialized) return;
        _direction.Value = Mathf.Clamp(drumDir, -1, 1);
        _mixStep.Value = drumDir > 0 ? (byte)1 : drumDir < 0 ? (byte)3 : (byte)0;
        _chuteStep.Value = Mathf.Clamp(chuteStep, 0, 2);
        _pourOn.Value = pourVisual;
        _pouring.Value = pourVisual;
    }

    /// <summary>v76: что сейчас с рычагами (для подсказки).</summary>
    public int DrumDirection => _direction.Value;
    public bool PourOn => _pourOn.Value;
    internal string KvassHint => _kvassHint.Value;
    internal CookRecipeBook.Kvass.Stage KvassStage => (CookRecipeBook.Kvass.Stage)_kvassStage.Value;
    internal byte KvassProgress => _kvassProgress.Value;
    internal int KvassTemperature => _heat != null ? Mathf.RoundToInt(_heat.TemperatureC) : -1;
    internal int KvassPressureStage => KvassStage == CookRecipeBook.Kvass.Stage.Critical ? 2
        : KvassStage == CookRecipeBook.Kvass.Stage.Overfermented ? 1 : 0;
    internal bool KvassBurstVisual => Time.time < _burstVisualUntil;

    internal void ServerVentKvass(bool fromChute)
    {
        if (!IsServerInitialized || cookware == null) return;
        int pressure = _kvass.Vent(cookware, out ushort spilled, out int lost);
        if (pressure == 0) return;

        _kvassStage.Value = (byte)_kvass.CurrentStage;
        _kvassProgress.Value = _kvass.Progress;
        bool burst = pressure == 2;
        _kvassHint.Value = burst ? $"Крышку сорвало. Потеряно {lost} порц." : "Пена сброшена. Можно разливать.";
        bool useChute = fromChute && !burst && chuteOutlet != null;
        Vector3 mouth = _lid != null ? _lid.OpeningPoint : cookware.MouthPoint;
        Vector3 at = useChute ? chuteOutlet.position : mouth;
        Vector3 direction = useChute ? (chuteOutlet.forward + Vector3.up * .32f).normalized : Vector3.up;
        float aperture = useChute ? .29f : _lid != null ? _lid.OpeningRadius : .58f;
        RpcKvassFoam(at, direction, aperture, burst);
        if (burst)
        {
            if (_lid != null && _lid.LidClosed) _lid.ServerSetLid(false);
            ServerSpillKvass(mouth, spilled, lost);
        }
    }

    private void ServerSpillKvass(Vector3 origin, ushort product, int remaining)
    {
        LiquidPuddle puddle = puddlePrefab != null ? puddlePrefab : LiquidPuddle.DefaultPrefab;
        if (puddle == null || remaining <= 0) return;
        Vector3 side = transform.right;
        Vector3 rear = chuteOutlet != null ? Vector3.ProjectOnPlane(chuteOutlet.forward, Vector3.up).normalized : -transform.forward;
        for (int i = 0; i < 3 && remaining > 0; i++)
        {
            int portions = Mathf.CeilToInt(remaining / (float)(3 - i));
            remaining -= portions;
            Vector3 from = origin + Vector3.up + rear * 1.8f + side * ((i - 1) * 1.6f);
            float best = float.MaxValue;
            Vector3 ground = default;
            foreach (RaycastHit hit in Physics.RaycastAll(from, Vector3.down, 12f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.distance >= best || hit.transform.IsChildOf(transform) || hit.normal.y < .45f) continue;
                ground = hit.point;
                best = hit.distance;
            }
            if (best < float.MaxValue) LiquidPuddle.ServerAddAt(puddle, product, ground, portions);
        }
    }

    [ObserversRpc]
    private void RpcKvassFoam(Vector3 at, Vector3 direction, float aperture, bool burst)
    {
        if (burst) _burstVisualUntil = Time.time + .55f;
        KvassBurstFx.Play(at, direction, aperture, burst);
    }

    private static void AnimateLever(Transform lever, Quaternion rest, ref float angle, bool active, float dt)
    {
        if (lever == null) return;
        angle = Mathf.MoveTowards(angle, active ? 22 : 0, dt * 135);
        lever.localRotation = rest * Quaternion.AngleAxis(angle, Vector3.forward);
    }

    private void TickDischarge(float dt)
    {
        if (!_pourOn.Value || chuteOutlet == null || cookware.IsEmpty)
        {
            _pourBudget = 0;
            _pouring.Value = false;
            return;
        }

        if (TatinDough.IsIn(cookware))
        {
            _pouring.Value = false;
            _pourBudget = 0f;
            if (_direction.Value == 0 && Mathf.Abs(_speed) < 1f)
                TatinDough.TryDraw(cookware, chuteOutlet.position, chuteOutlet.forward);
            return;
        }

        _pourBudget = Mathf.Min(2, _pourBudget + dt * portionsPerSecond);
        while (_pourBudget >= 1)
        {
            _pourBudget--;
            if (!TryTransfer()) break;
            _lastPour = Time.time;
            _pouring.Value = true;
        }
        if (_pouring.Value && Time.time - _lastPour > Mathf.Max(.25f, 1.25f / portionsPerSecond))
            _pouring.Value = false;
    }

    private bool TryTransfer()
    {
        if (cookware.ViewCount == 0 || FoodDatabase.Instance == null) return false;
        var db = FoodDatabase.Instance;
        int i = cookware.ViewCount - 1;
        bool hasSolvent = cookware.ServerHasSolvent();
        while (i >= 0)
        {
            BagView view = cookware.GetView(i);
            if (!hasSolvent || !Cookware.DissolvesIn(db.Get(view.Product), view.State)) break;
            i--;
        }
        if (i < 0) return false;
        BagView top = cookware.GetView(i);
        bool liquid = FoodHeapLook.IsLiquid(db.Get(top.Product), top.State);
        if (!FindLanding(out RaycastHit hit, out Cookware target)) return false;
        if (!liquid && target == null) return false;                              // v76: гущу — только в тару (на пол лужей не льём)

        LiquidPuddle puddle = puddlePrefab != null ? puddlePrefab : LiquidPuddle.DefaultPrefab;
        if (target == null && puddle == null) return false;
        if (target != null && target.IsFull && !FoodUnits.IsAdditive(db.Get(top.Product), top.State))
            return false;

        int taken = cookware.ServerTakeTop(1, out ushort product, out var state, out byte cook);
        if (taken <= 0) return false;
        bool accepted = false;
        if (product == top.Product && state == top.State)
        {
            if (target != null) accepted = target.ServerAddContent(product, state, taken, cook, false) == taken;
            else accepted = LiquidPuddle.ServerAddAt(puddle, product, hit.point, taken) != null;
        }
        if (!accepted) cookware.ServerAddPinch(product, state, taken, cook, false);
        return accepted;
    }

    private bool FindLanding(out RaycastHit landing, out Cookware receiver)
    {
        landing = default;
        receiver = null;
        Vector3 start = chuteOutlet.position;
        Vector3 velocity = chuteOutlet.forward * (flowSpeed * 1.2f);
        Vector3 previous = start;
        const float step = .06f;
        for (int j = 1; j <= 44; j++)
        {
            float t = j * step;
            Vector3 point = start + velocity * t + .5f * Physics.gravity * t * t;
            Vector3 segment = point - previous;
            float length = segment.magnitude;
            if (length < .0001f) continue;
            int count = Physics.RaycastNonAlloc(previous, segment / length, _hits, length, ~0, QueryTriggerInteraction.Collide);
            float closest = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                var hit = _hits[i];
                if (hit.collider == null || hit.transform.IsChildOf(transform) || hit.distance >= closest) continue;
                var target = hit.collider.GetComponentInParent<Cookware>();
                if (hit.collider.isTrigger && target == null) continue;
                closest = hit.distance;
                landing = hit;
                receiver = target;
            }
            if (landing.collider != null)
                return receiver != null || Vector3.Dot(landing.normal, Vector3.up) > .4f;
            previous = point;
        }
        return false;
    }
}
