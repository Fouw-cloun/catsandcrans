using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

/// <summary>
/// Экскаватор. Гусеничная физика (TrackedVehicle). Два режима по Tab:
///   DRIVE — WASD движет машину на гусеницах (A/D — поворот дифференциалом).
///   WORK  — движение заблокировано (CanDrive=false), управляем рукой:
///       A/D — башня, W/S — стрела, Q/E — рукоять, R/T — ковш.
///   F — выйти.
///
/// АРХИТЕКТУРА РУКИ (та же схема, что и у кузова самосвала): углы считаются
/// ЛОКАЛЬНО у водителя каждый Update по Time.deltaTime (не по сетевым тикам —
/// иначе короткое нажатие может дать скачок при "досрочных" тиках после лагов).
/// На сервер уходит АБСОЛЮТНОЕ значение каждый тик, идемпотентно. Водитель
/// видит свою руку без задержки, остальные — сглаженно по SyncVar.
/// </summary>
public class ExcavatorVehicle : TrackedVehicle, ICCVehicleHelp
{
    [Header("Подвижные части (рука)")]
    [SerializeField] private Transform _tower;
    [Tooltip("Локальная ось вращения башни. У этой модели — Z (0,0,1). " +
             "Если башня крутится не туда — поменяй ось здесь.")]
    [SerializeField] private Vector3 _towerAxis = new Vector3(0f, 0f, 1f);
    [SerializeField] private Transform _boom;
    [SerializeField] private Transform _arm;
    [SerializeField] private Transform _bucket;

    [Header("Скорости частей (градусы/сек)")]
    [SerializeField] private float _towerSpeed = 40f;
    [SerializeField] private float _armSpeed = 30f;
    [Tooltip("Скорость визуального сглаживания для НЕ-водителя (градусы/сек)")]
    [SerializeField] private float _visualSmoothSpeed = 120f;

    [Header("Пределы углов")]
    [SerializeField] private Vector2 _boomLimit = new Vector2(-45, 45);
    [SerializeField] private Vector2 _armLimit = new Vector2(-60, 60);
    [SerializeField] private Vector2 _bucketLimit = new Vector2(-120, 120);

    [Header("Управление (можно переназначить)")]
    public KeyCode modeKey = KeyCode.Tab;
    public KeyCode towerLeftKey = KeyCode.A, towerRightKey = KeyCode.D;
    public KeyCode boomUpKey = KeyCode.W, boomDownKey = KeyCode.S;
    public KeyCode armOutKey = KeyCode.E, armInKey = KeyCode.Q;
    public KeyCode bucketOutKey = KeyCode.T, bucketInKey = KeyCode.R;
    [Header("Оси шарниров относительно импортной позы")]
    public Vector3 boomAxis = Vector3.right, armAxis = Vector3.right, bucketAxis = Vector3.right;
    public bool WorkMode => _workMode.Value;
    /// <summary>v29.8: угол ковша (сервер / сеть). T — от себя (растёт), R — к себе.</summary>
    public float BucketAngle => _bucketAngle.Value;
    public Vector2 BucketLimit => _bucketLimit;
    public string ControlHelp => $"Tab: {(WorkMode ? "РАБОТА" : "ЕЗДА")} | WASD: ход / поворот\n" +
        $"{modeKey}: режим • работа: {towerLeftKey}/{towerRightKey} башня, {boomUpKey}/{boomDownKey} стрела, " +
        $"{armInKey}/{armOutKey} рукоять, {bucketInKey}/{bucketOutKey} ковш\nSpace: тормоз • F: выйти • H: подсказка";

    // Авторитетные (серверные) значения — синхронизируются всем.
    private readonly SyncVar<bool> _workMode = new(false);
    private readonly SyncVar<float> _towerAngle = new(0f);
    private readonly SyncVar<float> _boomAngle = new(0f);
    private readonly SyncVar<float> _armAngle = new(0f);
    private readonly SyncVar<float> _bucketAngle = new(0f);

    // Локальные значения у водителя — считаются каждый кадр, без сетевой задержки.
    private float _localTower, _localBoom, _localArm, _localBucket;

    // Визуальные значения — у водителя = локальные напрямую, у остальных
    // плавно догоняют SyncVar.
    private float _visTower, _visBoom, _visArm, _visBucket;

    // Базовые (импортные) локальные повороты частей руки — захватываются один
    // раз, дальше крутим ОТНОСИТЕЛЬНО них.
    private Quaternion _towerBaseRot, _boomBaseRot, _armBaseRot, _bucketBaseRot;
    private bool _armBaseCaptured;

    private readonly SyncVar<NetworkObject> _npc=new(null);
    private float _npcMove,_npcTurn,_npcExpires;
    public bool HasNpcDriver => _npc.Value!=null;
    public Transform NpcSeat => _seatPoint;
    public Transform NpcExit => _exitPoint;
    public Transform TowerPart => _tower;
    public Transform BoomPart => _boom;
    public Transform ArmPart => _arm;
    public Transform BucketPart => _bucket;
    public Vector3 TowerAxis => _towerAxis;
    public float BodySpeed => _body!=null?_body.linearVelocity.magnitude:0;
    public Vector4 CurrentArmPose => new Vector4(_isLocalDriver?_localTower:_towerAngle.Value,
        _isLocalDriver?_localBoom:_boomAngle.Value,_isLocalDriver?_localArm:_armAngle.Value,_isLocalDriver?_localBucket:_bucketAngle.Value);
    public Vector4 ClampNpcPose(Vector4 p) => new Vector4(p.x,Mathf.Clamp(p.y,_boomLimit.x,_boomLimit.y),
        Mathf.Clamp(p.z,_armLimit.x,_armLimit.y),Mathf.Clamp(p.w,_bucketLimit.x,_bucketLimit.y));
    public override void OnStartServer()
    {
        base.OnStartServer();_npc.Value=null;_npcMove=_npcTurn=0;_npcExpires=0;
    }
    public bool ServerAcquireNpc(NetworkObject cat)
    {
        if(!IsServerInitialized || HasDriver || HasNpcDriver || cat==null || !cat.IsSpawned || _isStatic || _body==null) return false;
        NetworkObject.RemoveOwnership();_npc.Value=cat;_npcMove=_npcTurn=0;_npcExpires=0;_workMode.Value=true;return true;
    }
    public void ServerReleaseNpc(NetworkObject cat)
    {
        if(!IsServerInitialized || HasDriver || _npc.Value!=cat) return;
        _npc.Value=null;_npcMove=_npcTurn=0;_npcExpires=0;_workMode.Value=false;
    }
    public bool ServerNpcControl(NetworkObject cat,Vector4 pose,float move,float turn,bool drive,float delta)
    {
        if(!IsServerInitialized || cat==null || _npc.Value!=cat || HasDriver || !cat.IsSpawned) return false;
        pose=ClampNpcPose(pose);float dt=Mathf.Clamp(delta,0,.2f);
        _towerAngle.Value=Mathf.MoveTowardsAngle(_towerAngle.Value,pose.x,Mathf.Max(0,_towerSpeed)*dt);
        _boomAngle.Value=Mathf.MoveTowards(_boomAngle.Value,pose.y,Mathf.Max(0,_armSpeed)*dt);
        _armAngle.Value=Mathf.MoveTowards(_armAngle.Value,pose.z,Mathf.Max(0,_armSpeed)*dt);
        _bucketAngle.Value=Mathf.MoveTowards(_bucketAngle.Value,pose.w,Mathf.Max(0,_armSpeed)*dt);
        _npcMove=drive?Mathf.Clamp(move,-1,1):0;_npcTurn=drive?Mathf.Clamp(turn,-1,1):0;
        _npcExpires=Time.time+.6f;_workMode.Value=!drive;return true;
    }
    protected override bool TryAutomatedInput(out float move,out float turn)
    {
        bool valid=IsServerInitialized && _npc.Value!=null && _npc.Value.IsSpawned && !HasDriver && Time.time<_npcExpires;
        move=valid?_npcMove:0;turn=valid?_npcTurn:0;return valid;
    }
    protected override bool CanEnter(PlayerInteractor interactor) => !HasNpcDriver && base.CanEnter(interactor);
    protected override void ApplyDriverState(NetworkObject player,bool entering)
    {
        if(entering) { _localTower=_towerAngle.Value;_localBoom=_boomAngle.Value;_localArm=_armAngle.Value;_localBucket=_bucketAngle.Value; }
        base.ApplyDriverState(player,entering);
    }

    // В режиме работы рукой ездить нельзя.
    protected override bool CanDrive => !_workMode.Value;

    protected override void DriverUpdate()
    {
        if (Input.GetKeyDown(modeKey)) CmdToggleMode();

        if (!_workMode.Value) return; // рука активна только в режиме работы

        float dt = Mathf.Min(Time.deltaTime, .05f);
        float tower = (Input.GetKey(towerRightKey) ? 1f : 0f) - (Input.GetKey(towerLeftKey) ? 1f : 0f);
        float boom = (Input.GetKey(boomUpKey) ? 1f : 0f) - (Input.GetKey(boomDownKey) ? 1f : 0f);
        float arm = (Input.GetKey(armOutKey) ? 1f : 0f) - (Input.GetKey(armInKey) ? 1f : 0f);
        float bucket = (Input.GetKey(bucketOutKey) ? 1f : 0f) - (Input.GetKey(bucketInKey) ? 1f : 0f);

        float oT = _localTower, oB = _localBoom, oA = _localArm, oK = _localBucket;
        _localTower = Mathf.Repeat(_localTower + tower * _towerSpeed * dt + 180f, 360f) - 180f; // башня крутится свободно, без предела
        _localBoom = Mathf.Clamp(_localBoom + boom * _armSpeed * dt, _boomLimit.x, _boomLimit.y);
        _localArm = Mathf.Clamp(_localArm + arm * _armSpeed * dt, _armLimit.x, _armLimit.y);
        _localBucket = Mathf.Clamp(_localBucket + bucket * _armSpeed * dt, _bucketLimit.x, _bucketLimit.y);

        // v33: рука и насадки упираются в стены, тару, технику — не проходят насквозь
        if (armCollides && _armBaseCaptured && (tower != 0f || boom != 0f || arm != 0f || bucket != 0f))
        {
            float before = Penetration(oT, oB, oA, oK);
            float after = Penetration(_localTower, _localBoom, _localArm, _localBucket);
            if (after > before + .01f)
            {
                // пробуем по одному суставу: что не упирается — двигаем
                float nT = _localTower, nB = _localBoom, nA = _localArm, nK = _localBucket;
                _localTower = oT; _localBoom = oB; _localArm = oA; _localBucket = oK;
                if (nT != oT && Penetration(nT, oB, oA, oK) <= before + .01f) _localTower = nT;
                if (nB != oB && Penetration(_localTower, nB, oA, oK) <= before + .01f) _localBoom = nB;
                if (nA != oA && Penetration(_localTower, _localBoom, nA, oK) <= before + .01f) _localArm = nA;
                if (nK != oK && Penetration(_localTower, _localBoom, _localArm, nK) <= before + .01f) _localBucket = nK;
            }
            PoseArm(_visTower, _visBoom, _visArm, _visBucket);
        }
    }

    /// <summary>Что рука не считает препятствием (мини-экскаватор: груз в клещах).</summary>
    protected virtual bool ArmIgnores(Collider o) => false;

    [Header("v33: Рука упирается")]
    [Tooltip("Стрела, рука и насадки не проходят сквозь стены, тару и технику")]
    public bool armCollides = true;
    private Collider[] _armCols;
    private readonly Collider[] _armHits = new Collider[32];

    private void PoseArm(float t, float b, float a, float k)
    {
        if (_tower != null) _tower.localRotation = _towerBaseRot * Quaternion.AngleAxis(t, _towerAxis);
        if (_boom != null) _boom.localRotation = _boomBaseRot * Quaternion.AngleAxis(b, boomAxis);
        if (_arm != null) _arm.localRotation = _armBaseRot * Quaternion.AngleAxis(a, armAxis);
        if (_bucket != null) _bucket.localRotation = _bucketBaseRot * Quaternion.AngleAxis(k, bucketAxis);
    }

    /// <summary>
    /// v33b: у насадок часто нет своих коллайдеров (одни модели) — делаем им «щупы»: невидимые триггер-коробки
    /// по каждому мешу руки. Физике не мешают (триггеры), служат только для проверки «упёрлась ли».
    /// </summary>
    private Collider[] BuildArmProbes(Transform root)
    {
        var list = new System.Collections.Generic.List<Collider>();
        foreach (Collider c in root.GetComponentsInChildren<Collider>(true))
            if (c != null && !c.isTrigger && !(c is MeshCollider mc && !mc.convex)) list.Add(c);
        foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null || mf.GetComponent<Renderer>() == null) continue;
            if (mf.GetComponentInParent<CatCooks.Food.FoodHeapRenderer>() != null) continue;
            Bounds b = mf.sharedMesh.bounds;
            if (b.size.sqrMagnitude < 1e-6f) continue;
            var go = new GameObject("ArmProbe (auto)") { hideFlags = HideFlags.DontSave, layer = 2 };   // Ignore Raycast
            go.transform.SetParent(mf.transform, false);
            var bc = go.AddComponent<BoxCollider>();
            bc.isTrigger = true; bc.center = b.center; bc.size = b.size * .92f;              // чуть меньше модели — не цепляет краем
            list.Add(bc);
        }
        return list.ToArray();
    }

    /// <summary>Насколько рука в этой позе влезла в чужое твёрдое (сумма глубин, м).</summary>
    private float Penetration(float t, float b, float a, float k)
    {
        Transform root = _boom != null ? _boom : _tower;
        if (root == null) return 0f;
        if (_armCols == null) _armCols = BuildArmProbes(root);
        PoseArm(t, b, a, k);
        Physics.SyncTransforms();
        float sum = 0f;
        foreach (Collider c in _armCols)
        {
            if (c == null || !c.enabled || !c.gameObject.activeInHierarchy) continue;
            Bounds bb = c.bounds;
            int n = Physics.OverlapBoxNonAlloc(bb.center, bb.extents, _armHits, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Collider o = _armHits[i];
                if (o == null || o.transform.IsChildOf(transform) || !Solid(o)) continue;
                if (Physics.ComputePenetration(c, c.transform.position, c.transform.rotation, o, o.transform.position, o.transform.rotation, out _, out float d))
                    sum += d;
            }
        }
        return sum;
    }

    /// <summary>Во что упираемся: статика, тара, тяжёлое (техника, станки). Еду, людей, лёгкие предметы — двигаем.</summary>
    private bool Solid(Collider o)
    {
        if (ArmIgnores(o)) return false;
        if (o.GetComponentInParent<CatCooks.Food.FoodPiece>() != null || o.GetComponentInParent<CatCooks.Food.FoodHeap>() != null) return false;
        if (o.GetComponentInParent<PlayerInteractor>() != null || o is CharacterController) return false;
        if (o.GetComponentInParent<CatCooks.Food.Cookware>() != null)
            return !(o is MeshCollider mc && mc.convex);                    // выпуклая «оболочка» тары закрывает и нутро — по ней не упираемся, только по стенкам
        Rigidbody rb = o.attachedRigidbody;
        return rb == null || rb.isKinematic || rb.mass >= 400f;
    }

    protected override void DriverTick()
    {
        if (!_workMode.Value) return;
        // Абсолютные значения каждый тик — идемпотентно, безопасно при "догоняющих" тиках.
        CmdArmInput(_localTower, _localBoom, _localArm, _localBucket);
    }

    [ServerRpc]
    private void CmdToggleMode() => _workMode.Value = !_workMode.Value;

    [ServerRpc]
    private void CmdArmInput(float tower, float boom, float arm, float bucket)
    {
        if (!CCVehicleGround.Finite(tower) || !CCVehicleGround.Finite(boom) || !CCVehicleGround.Finite(arm) || !CCVehicleGround.Finite(bucket) || !_workMode.Value) return;
        _towerAngle.Value = Mathf.Repeat(tower + 180f, 360f) - 180f;
        _boomAngle.Value = Mathf.Clamp(boom, _boomLimit.x, _boomLimit.y);
        _armAngle.Value = Mathf.Clamp(arm, _armLimit.x, _armLimit.y);
        _bucketAngle.Value = Mathf.Clamp(bucket, _bucketLimit.x, _bucketLimit.y);
    }

    protected override void ApplyVisuals()
    {
        if (!_armBaseCaptured)
        {
            if (_tower != null) _towerBaseRot = _tower.localRotation;
            if (_boom != null) _boomBaseRot = _boom.localRotation;
            if (_arm != null) _armBaseRot = _arm.localRotation;
            if (_bucket != null) _bucketBaseRot = _bucket.localRotation;

            _visTower = _localTower = _towerAngle.Value;
            _visBoom = _localBoom = _boomAngle.Value;
            _visArm = _localArm = _armAngle.Value;
            _visBucket = _localBucket = _bucketAngle.Value;
            _armBaseCaptured = true;
        }

        float dt = Mathf.Min(Time.deltaTime, .05f);
        if (_isLocalDriver)
        {
            _visTower = _localTower;
            _visBoom = _localBoom;
            _visArm = _localArm;
            _visBucket = _localBucket;
        }
        else
        {
            _visTower = Mathf.MoveTowardsAngle(_visTower, _towerAngle.Value, _visualSmoothSpeed * dt);
            _visBoom = Mathf.MoveTowards(_visBoom, _boomAngle.Value, _visualSmoothSpeed * dt);
            _visArm = Mathf.MoveTowards(_visArm, _armAngle.Value, _visualSmoothSpeed * dt);
            _visBucket = Mathf.MoveTowards(_visBucket, _bucketAngle.Value, _visualSmoothSpeed * dt);
        }

        if (_tower != null) _tower.localRotation = _towerBaseRot * Quaternion.AngleAxis(_visTower, _towerAxis);
        if (_boom != null) _boom.localRotation = _boomBaseRot * Quaternion.AngleAxis(_visBoom, boomAxis);
        if (_arm != null) _arm.localRotation = _armBaseRot * Quaternion.AngleAxis(_visArm, armAxis);
        if (_bucket != null) _bucket.localRotation = _bucketBaseRot * Quaternion.AngleAxis(_visBucket, bucketAxis);
    }
}
