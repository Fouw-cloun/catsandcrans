using FishNet.Connection;
using FishNet.Object;
using UnityEngine;

/// <summary>
/// Движение и обзор от первого лица. Owner-authoritative: ввод читает только
/// владелец, NetworkTransform (Client Authoritative) синхронизирует позицию и
/// поворот тела остальным. Наклон камеры (pitch) — локальный, не синхронизируется.
///
/// ЗАМЕНЯЕТ старые скрипты PlayerMovement.cs и OwnerCamera.cs — удали их с префаба.
///
/// Структура префаба игрока:
///   Player (CharacterController, NetworkObject, NetworkTransform, этот скрипт)
///    └─ CameraRoot (пустой объект на высоте головы, ~1.6 по Y)
///        └─ Main Camera (тег MainCamera, + AudioListener)
/// Перетащи CameraRoot в поле Camera Root.
///
/// ВВОД: старый Input Manager. Если включён только новый Input System —
/// Project Settings → Player → Active Input Handling → Both.
///
/// ─────────────────────────────────────────────────────────────────────────
/// ИЗМЕНЕНО ПОД UI:
///
/// 1. Esc больше НЕ обрабатывается здесь — его забрал PauseMenuUI. Раньше Esc
///    просто освобождал курсор, а любой следующий клик захватывал обратно.
///    С меню это ломалось напрочь: открыл паузу, кликнул кнопку — курсор
///    мгновенно залочился, и меню стало неуправляемым.
///
/// 2. Пока открыто любое модальное окно (UiModal.AnyOpen), ввод не читается
///    вообще: ни движение, ни мышь, ни перезахват курсора. Курсором в это
///    время управляет UiModal, чтобы два места не дрались за него.
///
/// 3. Move() разбит на Move() и MoveInternal(): при открытом меню физика
///    продолжает считаться с нулевым вводом. Так игрок не зависает в воздухе,
///    если открыл паузу в прыжке, и его не выталкивает из коллизий.
///
/// 4. Чувствительность мыши умножается на GameSettings.MouseSensitivity из
///    меню настроек. Поле _mouseSensitivity стало базовым множителем —
///    поставь его в 1, иначе чувствительность умножится дважды.
/// ─────────────────────────────────────────────────────────────────────────
/// ДОБАВЛЕНО ЛАЗАНИЕ (LadderItem / LadderClimbZone):
///
/// 5. MoveInternal() уводит в ClimbInternal(), когда игрок висит на лестнице.
///    Отдельным компонентом это сделать нельзя: MoveInternal безусловно льёт
///    гравитацию и двигает CharacterController, и второй компонент дрался бы
///    с ним за одно и то же тело каждый кадр. Точка входа тут может быть
///    только одна.
///
/// 6. BeginClimb / UpdateClimb / EndClimb зовёт LadderClimbZone у СВОЕГО
///    игрока. По сети это не ходит: движение персонажа и так считает его
///    владелец, а позиция расходится через NetworkTransform.
///
/// 7. UpdateClimb приходит каждый кадр, а не один раз при захвате: напарник
///    может нести лестницу в руках, и висящего на ней надо тащить вместе с
///    ней. Смещение основания между кадрами копится в _climbCarry и
///    применяется к контроллеру.
/// ─────────────────────────────────────────────────────────────────────────
/// </summary>
[RequireComponent(typeof(CharacterController))]
public class FirstPersonController : NetworkBehaviour
{
    [Header("Движение")]
    [Tooltip("Старая скорость (до v92). Не используется — см. Walk Speed / Sprint Speed")]
    [HideInInspector][SerializeField] private float _moveSpeed = 5f;
    [SerializeField] private float _gravity = -20f;

    [Header("v92: Живое движение")]
    [Tooltip("Обычный шаг, м/с")]
    [SerializeField] private float _walkSpeed = 6.5f;
    [Tooltip("Спринт (Shift, вперёд), м/с")]
    [SerializeField] private float _sprintSpeed = 10.5f;
    [SerializeField] private KeyCode _sprintKey = KeyCode.LeftShift;
    [Tooltip("Разгон на земле, м/с² (больше — резче, меньше — инертнее)")]
    [SerializeField] private float _groundAccel = 40f;
    [Tooltip("Разгон до спринта (сверх шага), м/с² — спринт набирается чуть дольше, чувствуется вес")]
    [SerializeField] private float _sprintAccel = 18f;
    [Tooltip("Торможение на земле без ввода, м/с²")]
    [SerializeField] private float _groundDecel = 32f;
    [Tooltip("Разворот на земле (ввод против движения), м/с²")]
    [SerializeField] private float _turnAccel = 60f;
    [Tooltip("Управление в воздухе, м/с²")]
    [SerializeField] private float _airAccel = 12f;
    [Tooltip("Торможение в воздухе без ввода, м/с² (инерция прыжка сохраняется)")]
    [SerializeField] private float _airDecel = 2f;

    [Header("v92: Прыжок")]
    [Tooltip("Можно прыгнуть ещё столько секунд после схода с края")]
    [SerializeField] private float _coyoteTime = 0.12f;
    [Tooltip("Нажал прыжок чуть раньше приземления — прыжок сработает при касании, с")]
    [SerializeField] private float _jumpBuffer = 0.15f;
    [Tooltip("Отпустил пробел на подъёме — гравитация ×это (короткий прыжок)")]
    [SerializeField] private float _lowJumpGravity = 2.2f;
    [Tooltip("Падение — гравитация ×это (прыжок упругий, не «лунный»)")]
    [SerializeField] private float _fallGravity = 1.6f;
    [Tooltip("У вершины прыжка (держишь пробел) — гравитация ×это (лёгкое зависание)")]
    [SerializeField] private float _apexGravity = 0.65f;
    [Tooltip("Прыжок со спринта чуть выше, ×")]
    [SerializeField] private float _sprintJumpBoost = 1.12f;
    [Tooltip("Жёсткое приземление (быстрее этого, м/с) — короткая потеря скорости")]
    [SerializeField] private float _hardLandSpeed = 11f;

    [Header("v92: Камера")]
    [Tooltip("Покачивание головы при ходьбе, м")]
    [SerializeField] private float _bobAmount = 0.03f;
    [Tooltip("Частота шагов, шагов на метр")]
    [SerializeField] private float _bobPerMeter = 0.32f;
    [Tooltip("Камера приседает при приземлении (на 10 м/с падения), м")]
    [SerializeField] private float _landDip = 0.09f;
    [Tooltip("Крен камеры при стрейфе, градусы")]
    [SerializeField] private float _strafeRoll = 1.4f;
    [Tooltip("Шире обзор на спринте, градусы")]
    [SerializeField] private float _sprintFovKick = 7f;

    [Header("v92: Толкание предметов")]
    [Tooltip("Сила толчка предметов телом (0 — не толкать)")]
    [SerializeField] private float _pushStrength = 0.35f;

    [Header("Мышь")]
    [Tooltip("Пустой объект на высоте головы, к нему прикреплена камера")]
    [SerializeField] private Transform _cameraRoot;
    [Tooltip("Базовый множитель. Итог = это значение × настройка из меню. " +
             "Поставь 1, если пользуешься меню настроек")]
    [SerializeField] private float _mouseSensitivity = 1f;
    [SerializeField] private float _minPitch = -80f;
    [SerializeField] private float _maxPitch = 80f;

    [Header("Толчок/шланг (вышибание, упор)")]
    [Tooltip("Как быстро гаснет толчок от струи, ед/сек")]
    [SerializeField] private float _knockbackDrag = 8f;

    [Header("Прыжок")]
    [Tooltip("Разрешить прыжок. Выключи, если где-то понадобится персонаж, " +
             "который прыгать не должен.")]
    [SerializeField] private bool _jumpEnabled = true;

    [Tooltip("ВЫСОТА ПРЫЖКА В МЕТРАХ, а не скорость.\n\n" +
             "Скорость считается из неё и текущей гравитации по формуле " +
             "sqrt(2*g*h), поэтому подкрутишь гравитацию — высота останется " +
             "ровно такой, как здесь написано. Задавать скорость напрямую " +
             "было бы неудобно: она уезжала бы при каждой правке гравитации.\n\n" +
             "1.1 — комфортный прыжок, чтобы запрыгнуть на шину и раскачать меха.")]
    [Min(0.05f)][SerializeField] private float _jumpHeight = 1.1f;

    [Tooltip("Клавиша прыжка")]
    [SerializeField] private KeyCode _jumpKey = KeyCode.Space;

    [Header("Лазание по лестнице")]
    [Tooltip("Скорость подъёма и спуска, м/с")]
    [SerializeField] private float _climbSpeed = 2.6f;
    [Tooltip("Скорость перехвата вбок вдоль перекладин, доля от скорости подъёма")]
    [Range(0f, 1f)][SerializeField] private float _climbSideFactor = 0.5f;
    [Tooltip("С какой силой игрок отталкивается от лестницы на пробел")]
    [SerializeField] private float _climbPushOff = 4f;
    [Tooltip("Клавиша «спрыгнуть с лестницы»")]
    [SerializeField] private KeyCode _climbJumpKey = KeyCode.Space;

    private Vector3 _externalVelocity; // толчок струёй, затухает
    private CharacterController _controller;
    private Camera _camera;
    private AudioListener _listener;
    private float _pitch;
    private float _verticalVelocity;
    private bool _craneSuspended;

    // v92: живое движение
    private Vector3 _planar;                    // горизонтальная скорость (с инерцией)
    private float _lastGroundedAt = -10f, _jumpPressedAt = -10f;
    private bool _ownJump, _wasGrounded, _sprinting;
    private float _fallPeak;                    // самая большая скорость падения в этом полёте
    private Vector3 _camBase; private bool _camBaseSet;
    private float _bobPhase, _bobWeight, _dip, _dipVel, _roll, _fovBase = -1f, _fov;

    /// <summary>v92: бежит ли (Shift) — для анимаций, звука, усталости.</summary>
    public bool IsSprinting => _sprinting;
    /// <summary>v92: горизонтальная скорость игрока, м/с.</summary>
    public Vector3 PlanarVelocity => _planar;
    public bool CraneSuspended => _craneSuspended;

    // Пока серверный подвес двигает тело, оставляем только обзор мышью.
    public void SetCraneSuspended(bool suspended, Vector3 releaseVelocity)
    {
        _craneSuspended = suspended;
        if (suspended) { _climbing = false; _climbCarry = Vector3.zero; }
        _verticalVelocity = suspended ? 0f : releaseVelocity.y;
        _externalVelocity = suspended ? Vector3.zero : new Vector3(releaseVelocity.x, 0f, releaseVelocity.z);
        _planar = Vector3.zero;
    }


    // ───────── состояние лазания ─────────
    private bool _climbing;
    private Vector3 _climbBase;               // нижняя перекладина в мире
    private Vector3 _climbAxis = Vector3.up;  // куда лезть
    private float _climbLength;               // длина лестницы, метры
    private Vector3 _climbCarry;              // на сколько уехала лестница за кадр

    /// <summary>Множитель скорости (1 = норма). Снижается при переноске тяжёлого.</summary>
    [System.NonSerialized] public float SpeedMultiplier = 1f;

    /// <summary>Включён, пока игрок толкает тачку с рулением по A/D (см.
    /// PushCart). Пока включён: мышь не поворачивает тело по горизонтали
    /// (курс задаёт тачка), а стрейф (A/D) не двигает игрока вбок (те же
    /// клавиши уходят в поворот тачки). Наклон камеры мышью работает всегда.</summary>
    [System.NonSerialized] public bool CartSteering = false;

    // ───────── ПАУЗА ОБЗОРА ДЛЯ ИНСТРУМЕНТОВ ─────────
    // Ножовка, грохот, шприц: пока работаешь, мышь уходит в инструмент, а камера стоит.
    // Инструмент зовёт HoldLook() КАЖДЫЙ кадр, пока держит взгляд. Перестал звать —
    // на следующий кадр обзор возвращается сам (выронил пилу, отдал владение — не залипнет).
    // Углы при этом не трогаются, поэтому после отпускания камера остаётся там же, куда смотрел.
    private int _lookHoldFrame = -10;
    public void HoldLook() => _lookHoldFrame = Time.frameCount;
    public bool LookHeld => Time.frameCount - _lookHoldFrame <= 1;

    /// <summary>Жёстко поставить курс тела, градусы по мировой Y. Зовёт
    /// PushCart каждый кадр, пока рулит тачкой, — так тело игрока всегда
    /// смотрит туда же, куда сейчас повёрнута тачка, без борьбы с обычным
    /// поворотом мышью (который на это время выключен через CartSteering).</summary>
    public void SetYawDegrees(float yawDeg) => transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);

    private void Awake()
    {
        _controller = GetComponent<CharacterController>();
        if (_cameraRoot != null)
        {
            _camera = _cameraRoot.GetComponentInChildren<Camera>(true);
            _listener = _cameraRoot.GetComponentInChildren<AudioListener>(true);
        }
    }

    public override void OnStartClient()
    {
        base.OnStartClient();

        bool owner = base.IsOwner;

        // Камера и AudioListener активны ТОЛЬКО у владельца, иначе будет
        // конфликт нескольких камер и слушателей звука в сцене.
        if (_camera != null) _camera.enabled = owner;
        if (_listener != null) _listener.enabled = owner;

        if (!owner)
        {
            // Чужим персонажем не управляем — выключаем скрипт.
            enabled = false;
            return;
        }

        // Настройки читаем здесь: к этому моменту игрок точно в игровой сцене,
        // а Load() внутри защищён от повторного вызова.
        GameSettings.Load();

        // Курсор захватываем только если меню не открыто. Иначе, если игрок
        // зашёл в сессию с открытой паузой, мы бы отобрали у него курсор.
        if (!UiModal.AnyOpen) LockCursor(true);
    }

    private void Update()
    {
        if (!base.IsOwner) return;
        if (_craneSuspended)
        {
            if (!UiModal.AnyOpen && Cursor.lockState == CursorLockMode.Locked) Look();
            return;
        }

        // Открыто меню — ввод не читаем совсем. Курсором управляет UiModal:
        // держать это в двух местах нельзя, они начнут перебивать друг друга.
        if (UiModal.AnyOpen)
        {
            // Физику всё равно крутим, но с нулевым вводом — чтобы игрок,
            // открывший паузу в прыжке, нормально приземлился, а не завис.
            MoveInternal(0f, 0f);
            return;
        }

        // Esc обрабатывает PauseMenuUI. Здесь оставлен только перезахват
        // курсора кликом — удобно после Alt+Tab.
        if (Input.GetMouseButtonDown(0) && Cursor.lockState != CursorLockMode.Locked)
            LockCursor(true);

        if (Cursor.lockState == CursorLockMode.Locked) Look();
        Move();
    }

    private void Look()
    {
        if (LookHeld) return;   // инструмент держит взгляд (HoldLook) — мышь его, камера стоит

        // Базовый множитель × настройка игрока из меню.
        float sens = _mouseSensitivity * GameSettings.MouseSensitivity;

        float mouseX = Input.GetAxisRaw("Mouse X") * sens;
        float mouseY = Input.GetAxisRaw("Mouse Y") * sens;

        // Горизонталь — поворот всего тела (синхронизируется NetworkTransform).
        // ПОКА ВЕДЁШЬ ТАЧКУ, ЭТОТ ПОВОРОТ ОТКЛЮЧЕН: курс в этот момент задаёт
        // PushCart через SetYawDegrees, а не мышь. Две независимые команды на
        // один и тот же yaw дрались бы каждый кадр — то мышь довернёт, то
        // тачка перезапишет обратно, и вид дёргался бы. Просто не читаем
        // mouseX в тело, пока CartSteering включён; накопленное значение
        // теряется само собой (это дельта за кадр, а не абсолютный угол), так
        // что при отпускании тачки скачка не будет.
        if (!CartSteering) transform.Rotate(Vector3.up, mouseX);

        // Вертикаль — наклон только камеры (локально). Работает всегда, даже
        // с тачкой: смотреть под ноги или по сторонам, толкая её, можно.
        _pitch = Mathf.Clamp(_pitch - mouseY, _minPitch, _maxPitch);
        if (_cameraRoot != null)
            _cameraRoot.localRotation = Quaternion.Euler(_pitch, 0f, _roll);   // v92: + лёгкий крен при стрейфе
    }

    private void Move()
    {
        // ПОКА ВЕДЁШЬ ТАЧКУ, СТРЕЙФ (A/D) ВЫКЛЮЧЕН ЦЕЛИКОМ. Это не баг и не
        // временная мера: PushCart сам читает Horizontal и превращает его в
        // поворот тачки, а не в шаг вбок. Если бы игрок при этом ещё и
        // стрейфился, получалось бы два независимых движения от одной кнопки
        // — тачка поворачивает, а сам игрок вдобавок уезжает боком, как будто
        // выпустил ручки на середине поворота.
        float h = CartSteering ? 0f : Input.GetAxisRaw("Horizontal");
        MoveInternal(h, Input.GetAxisRaw("Vertical"));
    }

    /// <summary>Движение с заданным вводом. Вынесено отдельно, чтобы при
    /// открытом меню можно было прогнать гравитацию и затухание толчка,
    /// подав нули вместо клавиш.</summary>
    private void MoveInternal(float h, float v)
    {
        // Висим на лестнице — там своя физика, без гравитации.
        if (_climbing) { ClimbInternal(h, v); return; }

        float dt = Time.deltaTime;
        bool grounded = _controller.isGrounded;
        bool input = !UiModal.AnyOpen;

        Vector3 wish = transform.right * h + transform.forward * v;
        if (wish.sqrMagnitude > 1f) wish.Normalize();

        // ── СПРИНТ: Shift + вперёд, на земле (в воздухе сохраняется набранный) ──
        bool wantSprint = input && Input.GetKey(_sprintKey) && v > 0.1f && SpeedMultiplier > 0.01f && !CartSteering;
        if (grounded || !wantSprint) _sprinting = wantSprint;
        float top = (_sprinting ? _sprintSpeed : _walkSpeed) * SpeedMultiplier;
        Vector3 target = wish * top;

        // ── ИНЕРЦИЯ: скорость не появляется мгновенно, а набирается и гаснет ──
        float accel;
        if (grounded)
        {
            if (wish.sqrMagnitude < 0.01f) accel = _groundDecel;
            else if (Vector3.Dot(_planar, target) < 0f) accel = _turnAccel;                 // разворот — резко
            else if (target.magnitude > _walkSpeed * SpeedMultiplier + 0.1f && _planar.magnitude >= _walkSpeed * SpeedMultiplier - 0.2f)
                accel = _sprintAccel;                                                         // разгон до спринта — с весом
            else accel = _groundAccel;
        }
        else accel = wish.sqrMagnitude < 0.01f ? _airDecel : _airAccel;
        if (!grounded && wish.sqrMagnitude > 0.01f && _planar.magnitude > top)
            target = target.normalized * _planar.magnitude;                                  // в воздухе не теряем разгон спринта
        _planar = Vector3.MoveTowards(_planar, target, accel * dt);

        // ── ЗЕМЛЯ: прижим, «время койота», приземление ──
        if (grounded)
        {
            _lastGroundedAt = Time.time;
            if (!_wasGrounded) OnLand(_fallPeak);
            _fallPeak = 0f;
            _ownJump = false;
            if (_verticalVelocity < 0f) _verticalVelocity = -1f;   // -1, а не 0: иначе isGrounded мигает на неровностях
        }
        _wasGrounded = grounded;

        // ── ПРЫЖОК: буфер нажатия + койот; со спринта чуть выше ──
        if (input && Input.GetKeyDown(_jumpKey)) _jumpPressedAt = Time.time;
        if (_jumpEnabled && input && Time.time - _jumpPressedAt <= _jumpBuffer && Time.time - _lastGroundedAt <= _coyoteTime && !_ownJump)
        {
            float hgt = _jumpHeight * (_sprinting ? _sprintJumpBoost : 1f);
            _verticalVelocity = Mathf.Sqrt(2f * Mathf.Abs(_gravity) * hgt);
            _jumpPressedAt = -10f; _lastGroundedAt = -10f;
            _ownJump = true;
            _dipVel -= 0.6f;                                        // камера чуть проседает на толчке
        }

        // ── ГРАВИТАЦИЯ: упругая дуга (быстрее падаем, короткий прыжок, если отпустил, лёгкое зависание у вершины) ──
        float g = _gravity;
        if (!grounded)
        {
            bool hold = input && Input.GetKey(_jumpKey);
            if (_verticalVelocity < 0f) g *= _fallGravity;
            else if (_ownJump && !hold) g *= _lowJumpGravity;
            else if (_ownJump && hold && _verticalVelocity < 1.5f) g *= _apexGravity;
        }
        _verticalVelocity += g * dt;
        if (_verticalVelocity < 0f) _fallPeak = Mathf.Max(_fallPeak, -_verticalVelocity);

        Vector3 velocity = _planar;
        velocity.y = _verticalVelocity;
        velocity += _externalVelocity;          // толчок от струи (вышибание)
        CollisionFlags flags = _controller.Move(velocity * dt);

        // упёрся головой — не «прилипаем» к потолку
        if ((flags & CollisionFlags.Above) != 0 && _verticalVelocity > 0f) _verticalVelocity = 0f;
        // упёрся в стену — не копим скорость в стену (иначе после неё рывок)
        if ((flags & CollisionFlags.Sides) != 0)
        {
            Vector3 real = _controller.velocity; real.y = 0f;
            if (real.sqrMagnitude < _planar.sqrMagnitude) _planar = Vector3.MoveTowards(_planar, real, 30f * dt);
        }

        // Затухание толчка.
        _externalVelocity = Vector3.MoveTowards(_externalVelocity, Vector3.zero,
                                                _knockbackDrag * dt);

        CameraFeel(h, grounded, dt);
    }

    /// <summary>v92: приземление — камера приседает, жёсткое падение на миг гасит скорость.</summary>
    private void OnLand(float fall)
    {
        if (fall < 2f) return;
        _dipVel -= Mathf.Clamp(fall / 10f, 0f, 2f) * _landDip * 18f;
        if (fall > _hardLandSpeed) _planar *= 0.55f;
    }

    /// <summary>v92: покачивание головы, присед после прыжка, крен при стрейфе, шире обзор на спринте.</summary>
    private void CameraFeel(float h, bool grounded, float dt)
    {
        if (_cameraRoot == null || dt <= 0f) return;
        if (!_camBaseSet) { _camBase = _cameraRoot.localPosition; _camBaseSet = true; }

        float sp = _planar.magnitude;
        float wantBob = grounded && sp > 0.5f ? Mathf.Clamp01(sp / Mathf.Max(0.1f, _walkSpeed)) : 0f;
        _bobWeight = Mathf.MoveTowards(_bobWeight, wantBob, dt * 4f);
        _bobPhase += sp * _bobPerMeter * Mathf.PI * dt;
        float amp = _bobAmount * _bobWeight * (_sprinting ? 1.35f : 1f);
        Vector3 bob = new Vector3(Mathf.Cos(_bobPhase) * amp * 0.5f, Mathf.Abs(Mathf.Sin(_bobPhase)) * amp - amp * 0.5f, 0f);

        // присед: пружина возвращает камеру на место
        _dipVel += (-_dip * 120f - _dipVel * 14f) * dt;
        _dip += _dipVel * dt;
        _dip = Mathf.Clamp(_dip, -0.25f, 0.08f);

        _cameraRoot.localPosition = _camBase + bob + Vector3.up * _dip;
        _roll = Mathf.Lerp(_roll, -h * _strafeRoll, 1f - Mathf.Exp(-dt * 8f));

        if (_camera != null)
        {
            if (_fovBase < 0f) { _fovBase = _camera.fieldOfView; _fov = _fovBase; }
            float want = _fovBase + (_sprinting && sp > _walkSpeed + 0.5f ? _sprintFovKick : 0f);
            _fov = Mathf.Lerp(_fov, want, 1f - Mathf.Exp(-dt * 6f));
            _camera.fieldOfView = _fov;
        }
    }

    // ───────── v92: ЛЁГКАЯ ФИЗИКА — толкаем предметы телом ─────────

    private readonly System.Collections.Generic.Dictionary<Collider, float> _pushAt = new System.Collections.Generic.Dictionary<Collider, float>();

    private void OnControllerColliderHit(ControllerColliderHit hit)
    {
        if (!base.IsOwner || _pushStrength <= 0f || hit.collider == null) return;
        if (hit.moveDirection.y < -0.4f) return;                                     // стоим сверху — не пинаем
        Rigidbody rb = hit.collider.attachedRigidbody;
        if (rb == null) return;
        InteractableItem item = rb.GetComponentInParent<InteractableItem>();
        if (item == null || item is NetworkVehicle || item is VehicleItem || item.IsHeldNet) return;
        if (rb.GetComponentInParent<FirstPersonController>() != null) return;
        if (_pushAt.TryGetValue(hit.collider, out float t) && Time.time - t < 0.15f) return;
        _pushAt[hit.collider] = Time.time;
        if (_pushAt.Count > 64) _pushAt.Clear();

        Vector3 dir = new Vector3(hit.moveDirection.x, 0f, hit.moveDirection.z);
        float speed = _planar.magnitude;
        if (dir.sqrMagnitude < 1e-4f || speed < 1f) return;
        Vector3 dv = dir.normalized * Mathf.Min(speed, 11f) * _pushStrength + Vector3.up * 0.4f;
        NetworkObject nob = item.NetworkObject;
        if (base.IsServerInitialized) ServerPush(rb, hit.point, dv);
        else if (nob != null) CmdPush(nob, hit.point, dv);
    }

    [ServerRpc]
    private void CmdPush(NetworkObject nob, Vector3 point, Vector3 dv)
    {
        if (nob == null || (nob.transform.position - transform.position).sqrMagnitude > 16f) return;   // не дальше 4 м от игрока
        Rigidbody rb = nob.GetComponentInChildren<Rigidbody>();
        if (rb != null) ServerPush(rb, point, Vector3.ClampMagnitude(dv, 5f));
    }

    private static void ServerPush(Rigidbody rb, Vector3 point, Vector3 dv)
    {
        if (rb == null || rb.isKinematic) return;
        // тяжёлое почти не сдвинуть, лёгкое отлетает
        Vector3 k = dv / (1f + rb.mass * 0.15f);
        rb.AddForceAtPosition(k * rb.mass, point, ForceMode.Impulse);
    }

    private void LockCursor(bool locked)
    {
        Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !locked;
    }

    /// <summary>Выровнять взгляд после выхода из техники: убрать крен/тангаж
    /// тела (оставить только рыскание по Y) и обнулить наклон камеры. Нужно,
    /// потому что пока игрок сидел, его transform приравнивался к сиденью,
    /// которое могло крутиться/наклоняться (башня крана) — без сброса камеру
    /// после выхода мотает и переворачивает.</summary>
    public void ResetLookToCurrent()
    {
        // Тело — только горизонтальное направление, без крена и тангажа.
        Vector3 fwd = transform.forward;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 0.0001f) fwd = Vector3.forward;
        transform.rotation = Quaternion.LookRotation(fwd.normalized, Vector3.up);

        // Наклон камеры — в ноль, и синхронизируем внутреннее поле _pitch.
        _pitch = 0f;
        if (_cameraRoot != null)
            _cameraRoot.localRotation = Quaternion.identity;

        _verticalVelocity = 0f;
        _planar = Vector3.zero;                   // v92: из техники выходим без старой инерции
    }

    // ───────── ЛАЗАНИЕ ПО ЛЕСТНИЦЕ ─────────

    /// <summary>Висит ли игрок на лестнице. Читают инструменты, которым нельзя
    /// работать в подвешенном состоянии, и техника — чтобы не усадить в кабину
    /// человека, который сейчас на середине стремянки.</summary>
    public bool IsClimbing => _climbing;

    /// <summary>Зацепиться за лестницу. Зовёт LadderClimbZone у СВОЕГО игрока.</summary>
    public void BeginClimb(Vector3 basePoint, Vector3 axis, float length)
    {
        // Базу ставим ДО UpdateClimb, иначе тот посчитает смещение от прошлой
        // лестницы и в первый же кадр швырнёт игрока через всю площадку.
        _climbBase = basePoint;
        _climbCarry = Vector3.zero;

        _climbing = true;
        _verticalVelocity = 0f;
        _planar = Vector3.zero;                   // v92: на лестнице разгон не копится

        UpdateClimb(basePoint, axis, length);
    }

    /// <summary>Обновить геометрию лестницы. Зовётся каждый кадр, пока игрок
    /// висит: напарник может нести стремянку в руках, и держаться надо за её
    /// текущее место. Смещение основания копим и отдаём контроллеру в
    /// ClimbInternal — порядок Update у зоны и у контроллера не гарантирован,
    /// поэтому применять его прямо здесь нельзя.</summary>
    public void UpdateClimb(Vector3 basePoint, Vector3 axis, float length)
    {
        if (_climbing) _climbCarry += basePoint - _climbBase;

        _climbBase = basePoint;
        _climbAxis = axis.sqrMagnitude > 0.0001f ? axis.normalized : Vector3.up;
        _climbLength = length;
    }

    /// <summary>Отцепиться без толчка: вышел из зоны, лестницу сложили, унесли,
    /// выдернули из земли.</summary>
    public void EndClimb()
    {
        _climbing = false;
        _climbCarry = Vector3.zero;
    }

    /// <summary>
    /// Текущая вертикальная скорость, м/с. Отрицательная — падает.
    ///
    /// Нужна мехам: сила залпа там равна СИЛЕ УДАРА, а удар — это и есть
    /// скорость падения. Копить отдельный «заряд» незачем, физика уже всё
    /// посчитала.
    /// </summary>
    public float VerticalVelocity => _verticalVelocity;

    /// <summary>
    /// Толкнуть игрока. Зовут ветер от мехов и всё прочее, что должно сдувать.
    ///
    /// Пишем в _externalVelocity, а не в _verticalVelocity: этот вектор гаснет
    /// дрэгом и складывается с обычной ходьбой, поэтому толчок ощущается как
    /// «понесло», а игрок при этом сохраняет управление. Присваивать нельзя —
    /// два источника ветра должны складываться, а не перебивать друг друга.
    /// </summary>
    public void AddPush(Vector3 velocity)
    {
        if (_climbing) EndClimb();   // сдуло с лестницы
        _externalVelocity += velocity;

        // Если толкнули вверх — гасим падение, иначе гравитация съест подъём
        // в тот же кадр и вертикальная составляющая просто пропадёт.
        if (velocity.y > 0.1f && _verticalVelocity < 0f) _verticalVelocity = 0f;
    }

    // ───────── ПОДБРОС ─────────

    /// <summary>
    /// Подбросить вверх. Зовут меха-батут — локально, у своего же игрока.
    ///
    /// Пишем в _verticalVelocity, а НЕ в _externalVelocity: второй гаснет
    /// дрэгом за доли секунды, и подброс превратился бы в короткий рывок вместо
    /// нормальной дуги. Вертикальная скорость же интегрируется гравитацией —
    /// то есть игрок честно взлетает и падает.
    ///
    /// Присваиваем, а не прибавляем: прыжок с высоты не должен складываться со
    /// скоростью падения и выстреливать в стратосферу.
    /// </summary>
    public void LaunchUp(float speed)
    {
        if (_climbing) EndClimb();
        _verticalVelocity = Mathf.Max(speed, _verticalVelocity);
        _ownJump = false;                         // v92: подброс батутом не обрезается отпусканием пробела
    }

    /// <summary>
    /// Движение на лестнице. Гравитации нет, вместо неё — ось лестницы.
    ///
    /// W/S — ВСЕГДА вверх и вниз по оси, независимо от того, куда смотрит
    /// игрок. Привязка к взгляду («лезу туда, куда гляжу») звучит логично, но
    /// на деле означает, что стоит оглянуться на напарника — и ты поехал вниз.
    /// A/D — перехват вбок вдоль перекладин.
    ///
    /// ДВА СПОСОБА СЛЕЗТЬ, и оба нужны. Пробел — сойти где угодно, оттолкнувшись
    /// туда, куда смотришь. А наверху игрок отцепляется САМ: долез выше
    /// последней перекладины — получает толчок вперёд, на площадку. Без этого
    /// он висел бы у самого края, видел бы, куда надо шагнуть, и не мог бы.
    ///
    /// ВЫСОТА СЧИТАЕТСЯ ВДОЛЬ ОСИ, а не по мировому Y: у прислонённой лестницы
    /// это разные величины, и по Y игрок отцеплялся бы, не доехав до верха.
    /// </summary>
    private void ClimbInternal(float h, float v)
    {
        Vector3 side = Vector3.Cross(Vector3.up, _climbAxis);
        if (side.sqrMagnitude < 0.0001f) side = transform.right;
        side.Normalize();

        // Спрыгнуть. Проверку меню дублируем: сюда заходят и из ветки
        // MoveInternal(0,0) при открытой паузе, а там ввод читать нельзя.
        if (!UiModal.AnyOpen && Input.GetKeyDown(_climbJumpKey))
        {
            EndClimb();
            _externalVelocity += transform.forward * _climbPushOff;
            _verticalVelocity = 1.5f;
            return;
        }

        float along = Vector3.Dot(transform.position - _climbBase, _climbAxis);

        // Перелезть через верх.
        if (v > 0f && along > _climbLength)
        {
            EndClimb();
            _externalVelocity += transform.forward * (_climbPushOff * 0.6f);
            _verticalVelocity = 1f;
            return;
        }

        // Ниже нижней перекладины делать нечего — просто встаём на землю.
        if (v < 0f && along < 0.1f)
        {
            EndClimb();
            return;
        }

        Vector3 velocity = _climbAxis * (v * _climbSpeed)
                         + side * (h * _climbSpeed * _climbSideFactor)
                         + _externalVelocity;

        _verticalVelocity = 0f;

        // _climbCarry — уже готовое смещение за кадр, на deltaTime не умножаем.
        _controller.Move(velocity * Time.deltaTime + _climbCarry);
        _climbCarry = Vector3.zero;

        _externalVelocity = Vector3.MoveTowards(_externalVelocity, Vector3.zero,
                                                _knockbackDrag * Time.deltaTime);
    }

    // ───────── ШЛАНГ / ВЫШИБАНИЕ ─────────

    /// <summary>ПОСТОЯННАЯ реактивная тяга (полёт на струе брандспойта).
    /// Зовётся каждый FixedUpdate с сервера, пока льёт вода.</summary>
    public void ServerApplyThrust(Vector3 accel)
    {
        TargetThrust(base.Owner, accel);
    }

    [TargetRpc]
    private void TargetThrust(NetworkConnection conn, Vector3 accel)
    {
        // Струя срывает с лестницы: держаться одной рукой под напором нельзя.
        if (_climbing) EndClimb();

        // Прибавляем к внешней скорости; она же гасится дрэгом в MoveInternal().
        _externalVelocity += accel * Time.fixedDeltaTime;
        // Пока тянет — гасим падение, иначе гравитация съедает подъём.
        if (accel.y > 0.1f && _verticalVelocity < 0f) _verticalVelocity = 0f;
    }

    /// <summary>Толчок игрока струёй (вышибание при снятии кольца под напором).
    /// Зовётся на СЕРВЕРЕ — отправляем владельцу, движение считает он.</summary>
    public void ServerApplyKnockback(Vector3 velocity)
    {
        TargetKnockback(base.Owner, velocity);
    }

    [TargetRpc]
    private void TargetKnockback(NetworkConnection conn, Vector3 velocity)
    {
        if (_climbing) EndClimb();     // вышибло — значит сорвало и с лестницы
        _externalVelocity += velocity; // добавится к движению и плавно погаснет
    }

    /// <summary>Не пустить дальше длины шланга — вернуть на границу (упор как в
    /// стенку). Обычно зовётся уже у владельца (из NozzleGunItem.Update); если
    /// вызвано на сервере — переправляем владельцу.</summary>
    public void ServerClampPosition(Vector3 worldPos)
    {
        if (base.IsOwner) ApplyClamp(worldPos);
        else TargetClamp(base.Owner, worldPos);
    }

    [TargetRpc]
    private void TargetClamp(NetworkConnection conn, Vector3 worldPos) => ApplyClamp(worldPos);

    private void ApplyClamp(Vector3 worldPos)
    {
        // Двигаем CharacterController обратно к границе по горизонтали.
        Vector3 delta = worldPos - transform.position;
        delta.y = 0f;
        if (delta.sqrMagnitude > 0.0000001f)
            _controller.Move(delta);
    }
}
