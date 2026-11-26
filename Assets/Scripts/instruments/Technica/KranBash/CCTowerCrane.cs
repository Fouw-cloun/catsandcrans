using FishNet.Component.Transforming;
using FishNet.Connection;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;
using UnityEngine.Rendering.Universal;

/// <summary>
/// v96. БАШЕННЫЙ КРАН — по образцу автокрана (CraneOperatorSeat + лебёдка + физический крюк со стропами).
///
/// Вход и выход (v96g, пока так): T — сесть в ближайший свободный башенный кран откуда угодно, T ещё раз — выйти
///       туда же, откуда садился. F кран не трогает.
/// Управление (как у автокрана):
///   A / D — поворот башни (с разгоном и инерцией — кран тяжёлый),
///   W / S — каретка по стреле вперёд / назад,
///   R / G — крюк вверх / вниз (каретка и крюк — ×6 к скорости из сборки, v96h),
///   ЛКМ — зацепить / отцепить тушу со стропами (CCMobileHookGuide, как у автокрана),
///   H — зацепить ближайший груз с петлёй (CraneLiftPoint: «паук», поддоны…) / отцепить,
///   C — камера: кабина ↔ над крюком (колесо мыши — ближе/дальше, мышь — облёт).
/// Крюк — отдельный сетевой объект (CraneHook + CCMobileHookGuide): пешком V — взять крюк в руку и подвести к туше, ПКМ — застропить.
///
/// Сеть: водитель считает значения у себя (без задержки) и шлёт абсолютные числа; сервер ограничивает и раздаёт,
/// физику крюка считает сервер (трос — ConfigurableJoint от блока каретки). Остальные видят сглаженно.
/// Собирается меню: CatCooks → Техника → Башенный кран: собрать из модели.
/// </summary>
public sealed class CCTowerCrane : NetworkVehicle, ICCHookRig
{
    [Header("Части (ставит меню сборки)")]
    [Tooltip("Поворотная часть: всё выше опорно-поворотного круга")]
    [SerializeField] private Transform _slew;
    [Tooltip("Каретка: едет по стреле, на ней блок троса")]
    [SerializeField] private Transform _trolley;
    [Tooltip("Откуда выходит трос (под кареткой)")]
    [SerializeField] private Transform _ropeTop;
    [Tooltip("Центр башни у земли — круг входа")]
    [SerializeField] private Transform _baseCenter;
    [SerializeField] private CraneHook _hook;
    [SerializeField] private CraneCableVisual _cable;

    [Header("Каретка: ход по стреле, м от оси башни")]
    [SerializeField] private float _trolleyStart = 10f;
    [SerializeField] private Vector2 _trolleyRange = new Vector2(5f, 30f);
    [Tooltip("Направление стрелы в локальных осях поворотной части")]
    [SerializeField] private Vector3 _jibLocalDir = Vector3.right;

    [Header("Трос, м")]
    [SerializeField] private float _ropeStart = 10f;
    [SerializeField] private Vector2 _ropeRange = new Vector2(2f, 40f);

    [Header("Скорости")]
    [SerializeField] private float _slewSpeed = 14f;
    [SerializeField] private float _trolleySpeed = 4f;
    [SerializeField] private float _hookSpeed = 5f;
    [Tooltip("v96h: каретка и крюк быстрее во столько раз (поворот башни — как есть)")]
    [SerializeField] private float _moveBoost = 6f;
    private float MoveBoost => _moveBoost > 0f ? _moveBoost : 6f;
    [Tooltip("Разгон и торможение механизмов, с (кран тяжёлый — не дёргается)")]
    [Min(0.05f)][SerializeField] private float _accelTime = 0.9f;
    [SerializeField] private float _visualSmooth = 6f;

    [Header("Вход")]
    [Tooltip("v96f: главная кнопка посадки (буква — не зависит от раскладки)")]
    [SerializeField] private KeyCode _seatKey = KeyCode.T;
    [Tooltip("Подсказка «Ё — сесть в кран» видна ближе этого, м")]
    [SerializeField] private float _hintDistance = 250f;
    [SerializeField] private float _enterRadius = 12f;
    [SerializeField] private float _enterHeight = 6f;

    [Header("Камера над крюком (C)")]
    [SerializeField] private float _hookCamDistance = 25f;
    [SerializeField] private Vector2 _hookCamDistanceRange = new Vector2(6f, 120f);

    private readonly SyncVar<float> _slewNet = new(0f);
    private readonly SyncVar<float> _trolleyNet = new(0f);
    private readonly SyncVar<float> _ropeNet = new(0f);
    private readonly SyncVar<bool> _readyNet = new(false);

    private float _lSlew, _lTrolley, _lRope;         // у водителя
    private float _vSlew, _vTrolley, _vRope;         // скорости механизмов (инерция)
    private float _visSlew, _visTrolley, _visRope;   // что рисуем
    private bool _visInit;
    private Quaternion _slewRest;
    private Vector3 _trolleyRest;
    private bool _restCaptured;

    private static readonly System.Collections.Generic.HashSet<CCTowerCrane> All = new System.Collections.Generic.HashSet<CCTowerCrane>();
    private Vector3 _returnPos; private Quaternion _returnRot; private bool _hasReturn;
    private bool _nearestFree;
    private PlayerInteractor _localPlayer;
    private float _nextSearch, _enterBlockedUntil;
    private bool _wasDriver, _nearBase, _hookCamOn;
    private Camera _hookCam, _cabCam;
    private float _camYaw, _camPitch = 35f;

    // ───────── ICCHookRig ─────────
    public Transform RopeTop => _ropeTop;
    public float RopeLength => !_readyNet.Value ? _ropeStart : _isLocalDriver ? _lRope : IsServerInitialized ? _ropeNet.Value : _visRope;
    public Vector3 BoomForward => _slew != null ? _slew.TransformDirection(Jib) : transform.forward;
    public bool HookReady => true;
    public bool LocalOperator => _isLocalDriver;
    public bool IsOperator(NetworkObject player) => IsDriver(player);
    public Transform RigRoot => transform;
    public CraneHook Hook => _hook;

    private Vector3 Jib => _jibLocalDir.sqrMagnitude > 1e-4f ? _jibLocalDir.normalized : Vector3.right;

    protected override void Awake()
    {
        _isStatic = true;                                   // корпус не ездит: физики корпуса нет
        base.Awake();
        CaptureRest();
        if (_cable != null && _hook != null && _ropeTop != null) _cable.Bind(_ropeTop, _hook);
    }

    private void CaptureRest()
    {
        if (_restCaptured) return;
        if (_slew != null) _slewRest = _slew.localRotation;
        if (_trolley != null) _trolleyRest = _trolley.localPosition;
        _restCaptured = true;
    }

    public override void OnStartServer()
    {
        base.OnStartServer();
        if (_slew == null || _trolley == null || _ropeTop == null || _hook == null)
        {
            Debug.LogError("[Башенный кран] не собран: нет поворотной части / каретки / блока / крюка. CatCooks → Техника → Башенный кран.", this);
            return;
        }
        _slewNet.Value = 0f;
        _trolleyNet.Value = Mathf.Clamp(_trolleyStart, _trolleyRange.x, _trolleyRange.y);
        float measured = Vector3.Distance(_ropeTop.position, _hook.RopeAnchorWorld);
        _ropeNet.Value = Mathf.Clamp(measured > 0.5f ? measured : _ropeStart, _ropeRange.x, _ropeRange.y);
        _readyNet.Value = true;
        _serverStartAt = Time.unscaledTime;
        // крюк — отдельный объект сцены: сеть может поднять его ПОСЛЕ крана. Тогда трос подвесим в первом же FixedUpdate.
        if (HookLive()) _hook.ServerSetSuspension(_ropeTop.position, _ropeNet.Value);
    }

    private float _serverStartAt;

    private NetworkObject _hookNob;
    private bool _hookWarned;

    /// <summary>v96c: крюк заспавнен сетью? Без SceneId сцена его не спавнит — тогда CraneHook падает на каждом шаге физики.</summary>
    private bool HookLive()
    {
        if (_hook == null) return false;
        if (_hookNob == null) _hookNob = _hook.GetComponent<NetworkObject>();
        if (_hookNob != null && _hookNob.IsServerInitialized) return true;
        if (!_hookWarned && Time.unscaledTime - _serverStartAt > 3f)               // v96e: не сразу — крюк мог просто ещё не подняться сетью
        {
            _hookWarned = true;
            Debug.LogError("[Башенный кран] крюк не появился в сети (у его NetworkObject нет SceneId). Выйди из Play: " +
                           "CatCooks → Техника → Башенный кран: починить сетевые id — и сохрани сцену.", _hook);
        }
        return false;
    }

    protected override bool CanEnter(PlayerInteractor interactor) => _slew != null;

    /// <summary>v96g: F по крану ничего не делает — садятся только своей кнопкой (T).</summary>
    public override void ServerInteract(PlayerInteractor interactor) { }

    // v96g: вышел — той же кнопкой, что сел (T); первые 0.4 с после посадки не срабатывает (то же нажатие не выкинет обратно)
    private float _enteredAt = -10f;
    protected override KeyCode ExitKey => Time.unscaledTime - _enteredAt < 0.4f ? KeyCode.None : _seatKey;

    private void OnEnable() => All.Add(this);
    private void OnDisable() => All.Remove(this);

    protected override void ApplyDriverState(NetworkObject player, bool entering)
    {
        if (entering)
        {
            _lSlew = _slewNet.Value; _lTrolley = _trolleyNet.Value; _lRope = _ropeNet.Value;
            _vSlew = _vTrolley = _vRope = 0f;
            // v96d: откуда сел — туда и вернём при выходе
            if (player != null && player.IsOwner) { _returnPos = player.transform.position; _returnRot = player.transform.rotation; _hasReturn = true; _enteredAt = Time.unscaledTime; }
        }
        base.ApplyDriverState(player, entering);
        if (!entering) { SetHookCam(false); PlaceAtBase(player); }
    }

    /// <summary>Вышел — туда, откуда садился (v96d); не знаем откуда — вниз к основанию. Контроллер на время переноса выключаем, иначе он вернёт игрока обратно.</summary>
    private void PlaceAtBase(NetworkObject player)
    {
        if (player == null || !player.IsOwner) return;
        if (!_hasReturn && _exitPoint == null) return;
        var cc = player.GetComponent<CharacterController>();
        bool was = cc != null && cc.enabled;
        if (cc != null) cc.enabled = false;
        Vector3 pos; Quaternion look;
        if (_hasReturn) { pos = _returnPos; look = _returnRot; _hasReturn = false; }
        else
        {
            pos = _exitPoint.position;
            Vector3 away = Vector3.ProjectOnPlane(_exitPoint.position - (_baseCenter != null ? _baseCenter.position : transform.position), Vector3.up);
            look = away.sqrMagnitude > 0.01f ? Quaternion.LookRotation(-away.normalized, Vector3.up) : player.transform.rotation;
        }
        player.transform.SetPositionAndRotation(pos, look);
        Physics.SyncTransforms();
        if (cc != null) cc.enabled = was;
        var fpc = player.GetComponent<FirstPersonController>();
        if (fpc != null) fpc.ResetLookToCurrent();
        if (player.TryGetComponent(out NetworkTransform nt)) nt.Teleport();
    }

    // ───────── пульт (у водителя) ─────────

    protected override void DriverUpdate()
    {
        if (UiModal.AnyOpen) return;
        float dt = Mathf.Min(Time.deltaTime, 0.05f);
        float k = MoveBoost;                                                      // v96h: без Shift; каретка и крюк ×6
        float slew = (Input.GetKey(KeyCode.D) ? 1f : 0f) - (Input.GetKey(KeyCode.A) ? 1f : 0f);
        float trol = (Input.GetKey(KeyCode.W) ? 1f : 0f) - (Input.GetKey(KeyCode.S) ? 1f : 0f);
        float hook = (Input.GetKey(KeyCode.G) ? 1f : 0f) - (Input.GetKey(KeyCode.R) ? 1f : 0f);
        float ramp = 1f / Mathf.Max(0.05f, _accelTime);
        _vSlew = Mathf.MoveTowards(_vSlew, slew * _slewSpeed, _slewSpeed * ramp * dt);
        _vTrolley = Mathf.MoveTowards(_vTrolley, trol * _trolleySpeed * k, _trolleySpeed * k * ramp * dt);
        _vRope = Mathf.MoveTowards(_vRope, hook * _hookSpeed * k, _hookSpeed * k * ramp * 1.5f * dt);
        _lSlew += _vSlew * dt;
        float t = Mathf.Clamp(_lTrolley + _vTrolley * dt, _trolleyRange.x, _trolleyRange.y);
        if (t != _lTrolley + _vTrolley * dt) _vTrolley = 0f;                    // упёрлась в конец стрелы — стоп без «пружины»
        _lTrolley = t;
        float r = Mathf.Clamp(_lRope + _vRope * dt, _ropeRange.x, _ropeRange.y);
        if (r != _lRope + _vRope * dt) _vRope = 0f;
        _lRope = r;

        if (Input.GetKeyDown(KeyCode.H)) CmdToggleNearest();
        if (Input.GetKeyDown(KeyCode.C)) SetHookCam(!_hookCamOn);
    }

    protected override void DriverTick() => CmdInput(_lSlew, _lTrolley, _lRope);

    [ServerRpc]
    private void CmdInput(float slew, float trolley, float rope)
    {
        if (!HasDriver || !CraneMath.Finite(slew) || !CraneMath.Finite(trolley) || !CraneMath.Finite(rope)) return;
        _slewNet.Value = slew;
        _trolleyNet.Value = Mathf.Clamp(trolley, _trolleyRange.x, _trolleyRange.y);
        _ropeNet.Value = Mathf.Clamp(rope, _ropeRange.x, _ropeRange.y);
    }

    private float _nextToggle;
    [ServerRpc]
    private void CmdToggleNearest()
    {
        if (!HasDriver || !HookLive() || Time.unscaledTime < _nextToggle) return;
        _nextToggle = Time.unscaledTime + 0.35f;
        _hook.ServerToggleNearest();
    }

    // ───────── части крана — у всех ─────────

    protected override void ApplyVisuals()
    {
        if (!_readyNet.Value) return;
        CaptureRest();
        float slew = _slewNet.Value, trol = _trolleyNet.Value, rope = _ropeNet.Value;
        if (_isLocalDriver) { slew = _lSlew; trol = _lTrolley; rope = _lRope; }
        if (!_visInit || IsServerInitialized || _isLocalDriver)
        {
            _visSlew = slew; _visTrolley = trol; _visRope = rope; _visInit = true;
        }
        else
        {
            float a = 1f - Mathf.Exp(-_visualSmooth * Time.deltaTime);
            _visSlew = Mathf.LerpAngle(_visSlew, slew, a);
            _visTrolley = Mathf.Lerp(_visTrolley, trol, a);
            _visRope = Mathf.Lerp(_visRope, rope, a);
        }
        ApplyParts(_visSlew, _visTrolley);
        if (_cable != null) _cable.Length = _visRope;
    }

    private void ApplyParts(float slew, float trolley)
    {
        if (_slew != null) _slew.localRotation = Quaternion.AngleAxis(slew, Vector3.up) * _slewRest;
        if (_trolley != null && _slew != null)
        {
            float scale = Mathf.Max(1e-4f, Mathf.Abs(_slew.lossyScale.x));
            Vector3 dirInParent = _trolley.parent == _slew ? Jib : _trolley.parent.InverseTransformDirection(_slew.TransformDirection(Jib)).normalized;
            _trolley.localPosition = _trolleyRest + dirInParent * ((trolley - _trolleyStart) / scale);
        }
    }

    protected override void FixedUpdate()
    {
        base.FixedUpdate();
        if (!IsServerInitialized || !_readyNet.Value || _ropeTop == null || !HookLive()) return;
        // сервер: та же поза, что у водителя (если водитель — хост, его значения без задержки)
        float slew = _isLocalDriver ? _lSlew : _slewNet.Value;
        float trol = _isLocalDriver ? _lTrolley : _trolleyNet.Value;
        float rope = _isLocalDriver ? _lRope : _ropeNet.Value;
        ApplyParts(slew, trol);
        _hook.ServerSetSuspension(_ropeTop.position, rope);
    }

    // ───────── вход у основания (без луча) ─────────

    protected override void Update()
    {
        base.Update();
        if (_wasDriver && !_isLocalDriver) _enterBlockedUntil = Time.unscaledTime + 0.6f;   // F выхода не должна сразу посадить обратно
        _wasDriver = _isLocalDriver;
        if (!IsClientInitialized || _isLocalDriver) { _nearBase = false; _nearestFree = false; return; }
        if (_localPlayer == null || !_localPlayer.IsOwner)
        {
            if (Time.unscaledTime < _nextSearch) return;
            _nextSearch = Time.unscaledTime + 0.5f;
            foreach (var p in FindObjectsByType<PlayerInteractor>(FindObjectsSortMode.None))
                if (p.IsSpawned && p.IsOwner) { _localPlayer = p; break; }
            if (_localPlayer == null) return;
        }
        bool free = _localPlayer.enabled && _localPlayer.Hand != null && !_localPlayer.Hand.HasItem;
        bool nearest = IsNearestTo(_localPlayer.transform.position);
        _nearestFree = free && nearest && !HasDriver;
        // v96f: T (и Ё) — сесть в ближайший башенный кран откуда угодно, сразу на сиденье в кабине (пока так)
        bool key = !UiModal.AnyOpen && Input.GetKeyDown(_seatKey);
        if (key && nearest && Time.unscaledTime >= _enterBlockedUntil)
        {
            if (!_localPlayer.enabled) Notice("Сейчас нельзя: ты в другой технике или на лестнице");
            else if (_localPlayer.Hand == null || _localPlayer.Hand.HasItem) Notice("Освободи руки (G — положить), потом садись в кран");
            else
            {
                Debug.Log($"[Башенный кран] посадка по кнопке: «{_localPlayer.name}» → «{name}»" + (HasDriver ? " (занят — сервер проверит, жив ли водитель)" : ""), this);
                CmdEnterFromBase(_localPlayer.NetworkObject, true);
            }
            return;
        }
        _nearBase = false;                                                      // v96g: F у основания больше не сажает — только своя кнопка
    }

    /// <summary>Этот кран — ближайший свободный к игроку (Ё сажает только в один).</summary>
    private bool IsNearestTo(Vector3 p)
    {
        float mine = (Base - p).sqrMagnitude;
        foreach (CCTowerCrane c in All)
            if (c != null && c != this && !c.HasDriver && c.IsSpawned && (c.Base - p).sqrMagnitude < mine) return false;
        return true;
    }

    private Vector3 Base => _baseCenter != null ? _baseCenter.position : transform.position;

    private bool NearBase(Vector3 p)
    {
        Vector3 c = _baseCenter != null ? _baseCenter.position : transform.position;
        Vector2 d = new Vector2(p.x - c.x, p.z - c.z);
        return d.sqrMagnitude <= _enterRadius * _enterRadius && Mathf.Abs(p.y - c.y) <= _enterHeight;
    }

    [ServerRpc(RequireOwnership = false)]
    private void CmdEnterFromBase(NetworkObject who, bool anywhere, NetworkConnection sender = null)
    {
        if (who == null || sender == null || who.Owner != sender) return;
        if (HasDriver)
        {
            NetworkObject d = _driver.Value;
            if (d != null && d.IsSpawned && d.Owner != null && d.Owner.IsActive)
            { TargetNotice(sender, "В кране уже сидит другой игрок"); return; }
            Debug.LogWarning("[Башенный кран] водитель пропал (вышел из игры) — кран освобождён", this);   // «залип» после обрыва связи
            _driver.Value = null;
            NetworkObject.RemoveOwnership();
        }
        if (!who.TryGetComponent(out PlayerInteractor pi) || (!anywhere && !NearBase(who.transform.position))) return;
        base.ServerInteract(pi);
        if (!HasDriver) { Debug.LogWarning($"[Башенный кран] «{who.name}» не сел (висит на крюке?)", this); TargetNotice(sender, "Не получилось сесть: отцепись от крюка"); }
        else Debug.Log($"[Башенный кран] «{who.name}» в кабине", this);
    }

    [TargetRpc]
    private void TargetNotice(NetworkConnection conn, string text) => Notice(text);

    private string _notice;
    private float _noticeUntil;
    private void Notice(string text) { _notice = text; _noticeUntil = Time.unscaledTime + 2.5f; }

    // ───────── камера над крюком (C) ─────────

    private void SetHookCam(bool on)
    {
        if (on == _hookCamOn) return;
        _hookCamOn = on;
        if (_cabCam == null && _vehicleCamera != null) _cabCam = _vehicleCamera.GetComponentInChildren<Camera>(true);
        if (on)
        {
            if (_hookCam == null)
            {
                var go = new GameObject("Башенный кран — камера над крюком (auto)") { hideFlags = HideFlags.DontSave };
                _hookCam = go.AddComponent<Camera>();
                if (_cabCam != null)
                {
                    _hookCam.CopyFrom(_cabCam);
                    var src = _cabCam.GetUniversalAdditionalCameraData();
                    var dst = _hookCam.GetUniversalAdditionalCameraData();
                    if (src != null && dst != null) { dst.renderPostProcessing = src.renderPostProcessing; dst.antialiasing = src.antialiasing; dst.renderShadows = src.renderShadows; }
                }
                _hookCam.farClipPlane = Mathf.Max(_hookCam.farClipPlane, 2000f);
            }
            _camYaw = Quaternion.LookRotation(Vector3.ProjectOnPlane(BoomForward, Vector3.up).sqrMagnitude > 1e-4f ? Vector3.ProjectOnPlane(BoomForward, Vector3.up) : Vector3.forward).eulerAngles.y;
            _hookCam.enabled = true;
            if (_cabCam != null) _cabCam.enabled = false;
        }
        else
        {
            if (_hookCam != null) _hookCam.enabled = false;
            if (_cabCam != null) _cabCam.enabled = true;
        }
    }

    private void LateUpdate()
    {
        if (!_hookCamOn || _hookCam == null || _hook == null) return;
        if (!_isLocalDriver) { SetHookCam(false); return; }
        if (!UiModal.AnyOpen && Cursor.lockState == CursorLockMode.Locked)
        {
            float gain = GameSettings.MouseSensitivity;
            _camYaw += Input.GetAxisRaw("Mouse X") * gain;
            _camPitch = Mathf.Clamp(_camPitch - Input.GetAxisRaw("Mouse Y") * gain, 5f, 85f);
            _hookCamDistance = Mathf.Clamp(_hookCamDistance * (1f - Input.mouseScrollDelta.y * 0.1f), _hookCamDistanceRange.x, _hookCamDistanceRange.y);
        }
        Vector3 target = _hook.transform.position;
        Quaternion rot = Quaternion.Euler(_camPitch, _camYaw, 0f);
        _hookCam.transform.SetPositionAndRotation(target - rot * Vector3.forward * _hookCamDistance, rot);
    }

    public override void OnStopNetwork()
    {
        SetHookCam(false);
        if (_hookCam != null) Destroy(_hookCam.gameObject);
        base.OnStopNetwork();
    }

    // ───────── подсказки ─────────

    private void OnGUI()
    {
        if (UiModal.AnyOpen) return;
        if (Time.unscaledTime < _noticeUntil && !string.IsNullOrEmpty(_notice))
            GUI.Box(new Rect(Screen.width * .5f - 220f, Screen.height - 140f, 440f, 26f), _notice);
        if (_isLocalDriver)
        {
            GUI.Box(new Rect(10f, 10f, 430f, 118f),
                "БАШЕННЫЙ КРАН\n" +
                "A / D — поворот башни     W / S — каретка по стреле\n" +
                "R / G — крюк вверх / вниз\n" +
                "ЛКМ — туша со стропами     H — груз с петлёй (поддон, «паук»)\n" +
                $"C — камера: {(_hookCamOn ? "над крюком (колесо — ближе/дальше)" : "кабина")}     {_seatKey} — выйти\n" +
                $"вылет {_visTrolley:0} м   трос {_visRope:0} м   поворот {Mathf.Repeat(_visSlew, 360f):0}°");
        }
        else if (Time.unscaledTime >= _enterBlockedUntil && !HasDriver && _localPlayer != null)
        {
            string key = _seatKey.ToString();
            if (_nearestFree && (Base - _localPlayer.transform.position).sqrMagnitude < _hintDistance * _hintDistance)
                GUI.Box(new Rect(Screen.width * .5f - 150f, Screen.height - 110f, 300f, 26f), $"{key} — сесть в башенный кран");
        }
    }

    private void OnDrawGizmosSelected()
    {
        Vector3 c = _baseCenter != null ? _baseCenter.position : transform.position;
        Gizmos.color = new Color(1f, 0.8f, 0.2f, 0.8f);
        const int n = 48;
        for (int i = 0; i < n; i++)
        {
            float a0 = i / (float)n * Mathf.PI * 2f, a1 = (i + 1) / (float)n * Mathf.PI * 2f;
            Gizmos.DrawLine(c + new Vector3(Mathf.Cos(a0), 0f, Mathf.Sin(a0)) * _enterRadius, c + new Vector3(Mathf.Cos(a1), 0f, Mathf.Sin(a1)) * _enterRadius);
        }
        if (_ropeTop != null) { Gizmos.color = Color.cyan; Gizmos.DrawLine(_ropeTop.position, _ropeTop.position + Vector3.down * _ropeStart); }
    }
}
