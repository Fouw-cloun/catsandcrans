using System;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// Перехватчик работы над продуктом. Если на объекте есть компонент с этим
    /// интерфейсом, FoodPiece сперва отдаёт работу ему.
    ///
    /// Зачем: у картошки из слайсов «Резать» — это не смена состояния целиком,
    /// а выпадение слайсов по одному (FoodSliceable). Любой инструмент с
    /// процессом «Резать» — FoodTool-зона или бензопила — придёт сюда и
    /// сам ничего про слайсы знать не будет.
    /// </summary>
    public interface IFoodWorkHandler
    {
        /// <summary>true — работа принята и обработана здесь, FoodPiece её не трогает.</summary>
        bool ServerHandleWork(FoodPiece piece, FoodProcess process, float seconds, float quality01);
        /// <summary>Работу прекратили (вынули из зоны).</summary>
        void ServerStopWork(FoodPiece piece);
    }

    /// <summary>
    /// ПКМ у продукта в руке. Пример: пампушку ПКМ по решётке духовки — кладём ровно рядом с соседками.
    /// true — обработано. Сервер.
    /// </summary>
    public interface IFoodSecondaryHandler
    {
        bool ServerHandleSecondary(FoodPiece piece, UseContext ctx);
    }

    /// <summary>
    /// ПРОДУКТ В МИРЕ — СЕТЕВАЯ ВЕРСИЯ.
    ///
    /// ═══ ЧЕМ ОТЛИЧАЕТСЯ ОТ ПРОШЛОГО FoodPiece ═══
    ///
    /// Прошлый был обычным MonoBehaviour: в кооперативе каждый клиент варил
    /// свою картошку сам, и через минуту у хоста она была варёной, а у друга
    /// сырой. Теперь правда одна — на сервере. Клиенты видят SyncVar и ничего
    /// не считают.
    ///
    ///   сервер   — CookTimer, переходы, шкалы, грязь при падении
    ///   все      — SyncVar: продукт, состояние, три шкалы, прогресс байтом
    ///
    /// ═══ ПОЧЕМУ НАСЛЕДНИК PickupItem ═══
    ///
    /// Продукт берут в руку, носят и бросают — это уже умеет PickupItem,
    /// включая составные коллайдеры и гашение их в руке у ВСЕХ клиентов.
    /// Заряженный бросок по ЛКМ — как у старого FoodItem.
    ///
    /// ═══ API ДЛЯ СТАРЫХ ОБРАБОТЧИКОВ ═══
    ///
    /// Пила, отбойник, болгарка, мойка звали у FoodItem:
    ///     CanApplyNow(ProcessDef)  и  ServerAddProgress(ProcessDef, delta01, quality)
    /// Здесь то же самое на FoodProcess:
    ///     CanApplyNow(FoodProcess) и  ServerAddWork(FoodProcess, seconds, quality)
    /// Имя второго метода ИЗМЕНЕНО НАМЕРЕННО: раньше передавалась доля 0..1,
    /// теперь секунды работы. Компилятор заставит пройтись по каждому вызову,
    /// и ни один не перенесётся молча с неверным смыслом.
    ///
    /// Требует: NetworkObject, NetworkTransform (Client Authoritative),
    /// Rigidbody, Collider. Рядом — FoodStateVisual.
    /// </summary>
    public class FoodPiece : PickupItem
    {
        [Header("Что это")]
        [Tooltip("Продукт. По сети летит его Id, а не ссылка.")]
        [SerializeField] private ProductDef _product;

        [Tooltip("Сколько порций в этом куске")]
        [Range(1, 255)][SerializeField] private int _count = 1;

        [Tooltip("Состояние при появлении. «— нет —» = стартовое состояние группы \n" +
                 "(у овощей «Грязное»).\n\n" +
                 "Здесь ставят исключения: гнилая картошка из ящика — «Порча/Испортилось», \n" +
                 "уже мытая для теста — «Подготовка/Мытое».")]
        [SerializeField] private FoodState _startState = FoodState.None;

        [Header("Бросок (ЛКМ зажать-отпустить)")]
        [SerializeField] private float _minThrowForce = 3f;
        [SerializeField] private float _maxThrowForce = 16f;

        [Header("Грязь при падении")]
        [Tooltip("С какой скорости удара продукт пачкается, м/с")]
        [SerializeField] private float _dirtySpeed = 3f;
        [Tooltip("Насколько падает чистота за удар, 0..1")]
        [Range(0f, 1f)][SerializeField] private float _dirtyPerHit = 0.35f;
        [Tooltip("Первые секунды после спавна падения не считаются: продукт \n" +
                 "появился над столом и приземлился — это не вина игрока.")]
        [SerializeField] private float _spawnGrace = 1.5f;

        [Header("Отладка")]
        [SerializeField] private bool _log = true;

        // ───────── сеть ─────────
        private readonly SyncVar<ushort> _productId = new SyncVar<ushort>(0);
        private readonly SyncVar<byte> _state = new SyncVar<byte>(0);
        private readonly SyncVar<byte> _countNet = new SyncVar<byte>(1);
        private readonly SyncVar<byte> _clean = new SyncVar<byte>(100);
        private readonly SyncVar<byte> _cook = new SyncVar<byte>(0);
        private readonly SyncVar<byte> _formScore = new SyncVar<byte>(100);
        /// <summary>Прогресс до готовности 0..255. Огрублён: полоске хватает.</summary>
        private readonly SyncVar<byte> _progress = new SyncVar<byte>(0);

        // ───────── только сервер ─────────
        private CookTimer _timer;
        private float _qualitySum, _qualityWeight;
        private bool _held;
        private IFoodWorkHandler _handler;
        private bool _handlerSearched;
        private bool _consumed;
        private float _spawnTime;
        private float _cleanCarry;

        // Значения, заданные ДО спавна (отрезанный кусок наследует состояние).
        private bool _preset;
        private FoodState _presetState;
        private byte _presetClean = 100, _presetCook, _presetForm = 100;

        /// <summary>Состояние сменилось. Приходит на КАЖДОМ клиенте один раз
        /// (на хосте — тоже один, а не два). prev, next.</summary>
        public event Action<FoodState, FoodState> StateChanged;

        /// <summary>Сменились шкалы или прогресс — для полосок и подсказок.</summary>
        public event Action ScalesChanged;

        // ───────── чтение, работает везде ─────────
        public ushort ProductId => _productId.Value;
        public FoodState State => (FoodState)_state.Value;
        public byte StateIndex => _state.Value;
        public int Count => _countNet.Value;
        public byte Clean => _clean.Value;
        public byte Cook => _cook.Value;
        public byte FormScore => _formScore.Value;
        public float Progress01 => _progress.Value / 255f;
        internal bool PorkBone, SpentRamen; // Server-only ingredient lifecycle
        public bool IsConsumed => _consumed;

        public ProductDef Def
        {
            get
            {
                FoodDatabase db = FoodDatabase.Instance;
                ProductDef d = db != null ? db.Get(_productId.Value) : null;
                return d != null ? d : _product;
            }
        }

        public override bool ChargedPrimaryUse => true;

        // ───────────────────────── ЖИЗНЕННЫЙ ЦИКЛ ─────────────────────────

        public override void OnStartServer()
        {
            PorkBone=SpentRamen=false;
            base.OnStartServer();
            _spawnTime = Time.time;

            if (_product == null && _productId.Value == 0)
            {
                Debug.LogError($"[Еда] «{name}»: не назначен ProductDef", this);
                return;
            }
            if (_product != null) _productId.Value = _product.Id;

            _countNet.Value = (byte)Mathf.Clamp(_count, 1, 255);

            if (_preset)
            {
                _state.Value = (byte)_presetState;
                _clean.Value = _presetClean;
                _cook.Value = _presetCook;
                _formScore.Value = _presetForm;
            }
            else if (_startState != FoodState.None)
            {
                _state.Value = (byte)_startState;
            }
            else
            {
                ProductDef d = Def;
                _state.Value = (byte)(d != null ? d.StartState : FoodState.Raw);
            }
        }

        public override void OnStartNetwork()
        {
            base.OnStartNetwork();
            FoodLookCache.Note(this);            // вид куска — для «кусков в супе» (CookwareFloaters)
            _state.OnChange += OnStateSync;
            _clean.OnChange += OnScaleSync;
            _cook.OnChange += OnScaleSync;
            _formScore.OnChange += OnScaleSync;
            _progress.OnChange += OnScaleSync;
            _stacked.OnChange += (a, b, srv) => SetPhysicsHeld(b);              // v33d: в стопке в руках — без физики у всех
        }

        public override void OnStopNetwork()
        {
            base.OnStopNetwork();
            FoodLookCache.Note(this);            // проглотила тара — вид остаётся плавать в супе
            _state.OnChange -= OnStateSync;
            _clean.OnChange -= OnScaleSync;
            _cook.OnChange -= OnScaleSync;
            _formScore.OnChange -= OnScaleSync;
            _progress.OnChange -= OnScaleSync;
        }

        private void OnStateSync(byte prev, byte next, bool asServer)
        {
            // На хосте колбэк приходит дважды: серверный и клиентский.
            // Визуалу нужен один — клиентский. На выделенном сервере — серверный.
            if (asServer && base.IsClientInitialized) return;
            StateChanged?.Invoke((FoodState)prev, (FoodState)next);
        }

        private void OnScaleSync(byte prev, byte next, bool asServer)
        {
            if (asServer && base.IsClientInitialized) return;
            ScalesChanged?.Invoke();
        }

        /// <summary>
        /// Задать состояние ДО Spawn. Для отрезанных кусков: кусок от чищеной
        /// картошки обязан быть чищеным, а не начинать с грязного.
        ///
        /// БЕЗ атрибута [Server] намеренно: объект в этот момент ещё НЕ
        /// заспавнен, и FishNet отклонил бы вызов как «сервер не запущен» —
        /// кусок родился бы без продукта («не назначен ProductDef» в логе).
        /// Метод вызывает только серверный код, перед Spawn.
        /// </summary>
        public void ServerPreset(ProductDef product, FoodState state, byte clean, byte cook, byte form)
        {
            if (product != null) _product = product;
            _preset = true;
            _presetState = state;
            _presetClean = clean;
            _presetCook = cook;
            _presetForm = form;
        }

        // ───────────────────────── РУКА И БРОСОК ─────────────────────────

        internal void SetHandPickupAllowed(bool allowed)
        {
            _canPickup = allowed;
            PickupLocked = !allowed;
        }

        internal KroshkaOvenNests VegRack;
        public override void ServerOnPickup(PlayerHand hand)
        {
            if(TryGetComponent<WellingtonCut>(out var well))well.LeaveOven(true);
            if(VegRack)VegRack.ReleaseVegetable(this);
            if (TryGetComponent(out TatinPortion tart)) tart.ServerDetach();
            base.ServerOnPickup(hand);
            _held = true;
            // Взял из-под инструмента — процесс прерван, фиксируем, что вышло.
            ServerStopWork();
        }

        public override void ServerOnDrop(PlayerHand hand, Vector3 tossDirection, float force = 0f)
        {
            base.ServerOnDrop(hand, tossDirection, force);
            _held = false;
            ServerReleaseStack(tossDirection, force);                         // v33d: стопка высыпается вместе
        }

        public override void ServerPrimaryUse(UseContext ctx)
        {
            if (ctx.Hand == null || ctx.Hand.HeldItem != this) return;
            if(TryGetComponent<WellingtonCut>(out var baking) && baking.OvenDrop(ctx))return;
            if((TryGetComponent<WellingtonHamSlice>(out _) || TryGetComponent<WellingtonCut>(out _)) &&
               CodAssets.Aim(ctx,transform,ToolRay.Reach(4),out var wellHit))
            {
                if(TryGetComponent<WellingtonHamSlice>(out _) &&
                   wellHit.collider.GetComponentInParent<WellingtonCut>() is WellingtonCut meat)
                {
                    meat.WrapSlice(this,ctx.Hand,ctx.Direction);
                    return;
                }
                if(TryGetComponent<WellingtonCut>(out var roll) && !roll.Ham &&
                   wellHit.collider.GetComponentInParent<TatinDough>() is TatinDough sheet)
                {
                    if(!sheet.IsHeldNet && roll.Cover(sheet))sheet.NetworkObject.Despawn();
                    return;
                }
            }
            if (RamenServing.Get && (ctx.Origin-ctx.Hand.transform.position).sqrMagnitude<=16)
            {
                var target=FiloFinish.Aim(new Ray(ctx.Origin,ctx.Direction),5,transform,ctx.Hand.transform,out _);
                if(target && target.DropNest(this,ctx.Hand))return;
                if(target && target.Dish() is RamenBowl bowl)
                {
                    bowl.Add(this,ctx.Hand);
                    return;
                }
            }
            if (TryGetComponent(out TatinPortion tart) && tart.ServerServeHeld(ctx)) return;
            if (TryGetComponent(out KroshkaPotato potato) && potato.ServerServeHeld(ctx)) return;
            float force = Mathf.Lerp(_minThrowForce, _maxThrowForce, ctx.Charge);
            ctx.Hand.ServerDrop(ctx.Direction, force);
        }

        /// <summary>ПКМ — свой у продукта (пампушка: положить на решётку), иначе ничего.</summary>
        public override void ServerSecondaryUse(UseContext ctx)
        {
            if (ctx.Hand == null || ctx.Hand.HeldItem != this) return;
            IFoodSecondaryHandler h = GetComponent<IFoodSecondaryHandler>();
            if (h != null && h.ServerHandleSecondary(this, ctx)) return;
            base.ServerSecondaryUse(ctx);
        }

        private IFoodWorkHandler Handler
        {
            get
            {
                if (!_handlerSearched) { _handler = GetComponent<IFoodWorkHandler>(); _handlerSearched = true; }
                return _handler;
            }
        }

        /// <summary>В руке у игрока. Тара не глотает то, что держат.</summary>
        public bool IsHeld => _held;

        // ───────────────────────── ОБРАБОТКА ─────────────────────────

        /// <summary>
        /// Есть ли ход по таблице. Работает и на клиенте — для подсветки
        /// инструмента и подсказки «что будет».
        /// </summary>
        public bool CanApplyNow(FoodProcess process)
        {
            if (_consumed || process == FoodProcess.None) return false;
            FoodDatabase db = FoodDatabase.Instance;
            if (db == null) return false;

            // Уже в окне этим же процессом — продолжать можно, хотя правила
            // из «Варёного» нет. Именно это и сломало окно в прошлой версии.
            if (_timer.IsRunning && _timer.Process == process && _timer.InWindow) return true;

            return db.CanApply(_productId.Value, State, process);
        }

        /// <summary>
        /// Поработать над продуктом. Зовётся каждый кадр контакта.
        /// seconds — секунды работы (Time.deltaTime × скорость инструмента).
        /// quality01 — насколько хорошо работает инструмент прямо сейчас
        /// (обороты, давление струи). Идёт в шкалу «форма» для ручных операций.
        /// Возвращает true в кадр, когда СМЕНИЛОСЬ состояние.
        /// </summary>
        [Server]
        public bool ServerAddWork(FoodProcess process, float seconds, float quality01 = 1f)
        {
            if (_consumed || seconds <= 0f) return false;

            IFoodWorkHandler h = Handler;
            if (h != null && h.ServerHandleWork(this, process, seconds, quality01)) return false;

            FoodDatabase db = FoodDatabase.Instance;
            if (db == null) return false;

            if (_timer.Process != process) { _qualitySum = 0f; _qualityWeight = 0f; }
            _qualitySum += Mathf.Clamp01(quality01) * seconds;
            _qualityWeight += seconds;

            FoodState state = State;
            FoodState was = state;
            CookEvent ev = CookTimer.Tick(ref _timer, ref state, _productId.Value, process,
                                          seconds, db.Table, out float acc);

            switch (ev)
            {
                case CookEvent.NotApplicable:
                    SetProgress(0f);
                    return false;

                case CookEvent.Done:
                    if (IsHandShaping(process))
                        _formScore.Value = ToByte(_qualityWeight > 0f ? _qualitySum / _qualityWeight : 1f);
                    break;

                case CookEvent.Ready:
                case CookEvent.None:
                    if (_timer.InWindow) _cook.Value = ToByte(acc);
                    break;

                case CookEvent.Spoiled:
                    _cook.Value = 0;
                    break;
            }

            SetProgress(CookTimer.Progress01(_timer, _productId.Value, db.Table));
            return CommitState(was, state);
        }

        /// <summary>
        /// Работа прекращена: вынули из зоны инструмента, взяли в руку.
        /// Здесь рождается недоготовленное — это решение игрока.
        /// </summary>
        [Server]
        public void ServerStopWork()
        {
            IFoodWorkHandler h = Handler;
            if (h != null) h.ServerStopWork(this);
            if (!_timer.IsRunning) return;
            FoodDatabase db = FoodDatabase.Instance;
            if (db == null) { _timer.Clear(); return; }

            bool wasInWindow = _timer.InWindow;
            FoodState state = State;
            FoodState was = state;
            CookEvent ev = CookTimer.Stop(ref _timer, ref state, _productId.Value, db.Table, out float acc);

            if (wasInWindow) _cook.Value = ToByte(acc);
            if (ev == CookEvent.Undercooked) _cook.Value = 0;

            SetProgress(0f);
            CommitState(was, state);
        }

        /// <summary>Уронили. Единственная причина грязи.</summary>
        [Server]
        public void ServerDirty(float severity01)
        {
            int v = _clean.Value - Mathf.RoundToInt(Mathf.Clamp01(severity01) * 100f);
            _clean.Value = (byte)Mathf.Max(0, v);
        }

        /// <summary>Помыли. Чистоту вернуть можно, в отличие от прожарки.</summary>
        [Server]
        public void ServerWash() => _clean.Value = 100;

        /// <summary>Отмывать постепенно: струя возвращает чистоту за несколько секунд.</summary>
        [Server]
        public void ServerAddClean(float amount01)
        {
            if (_clean.Value >= 100 || amount01 <= 0f) return;
            _cleanCarry += amount01 * 100f;
            int add = Mathf.FloorToInt(_cleanCarry);
            if (add <= 0) return;
            _cleanCarry -= add;
            _clean.Value = (byte)Mathf.Min(100, _clean.Value + add);
        }

        /// <summary>Сменить продукт и/или состояние уже живого куска (тесто испеклось в булку). Сервер.</summary>
        [Server]
        public void ServerSetProductState(ProductDef product, FoodState state)
        {
            if (product != null) { _product = product; _productId.Value = product.Id; }
            _state.Value = (byte)state;
        }

        /// <summary>Сколько порций в куске. Меняет нарезка: у картошки из 6 слайсов
        /// после каждого отрезанного остаётся на порцию меньше.</summary>
        [Server]
        public void ServerSetCount(int count) => _countNet.Value = (byte)Mathf.Clamp(count, 1, 255);

        /// <summary>Тара проглотила продукт. После этого его деспавнят —
        /// флаг защищает от двойного OnTriggerEnter составного коллайдера.</summary>
        [Server]
        public bool ServerTryConsume()
        {
            if (_consumed) return false;
            _consumed = true;
            _timer.Clear();
            return true;
        }

        // ───────────────────────── ГРЯЗЬ ПРИ ПАДЕНИИ ─────────────────────────

        private void OnCollisionEnter(Collision c)
        {
            if (!base.IsServerInitialized || _held || _consumed) return;
            if (Time.time - _spawnTime < _spawnGrace) return;
            if (c.relativeVelocity.magnitude < _dirtySpeed) return;

            // В таре и на другой еде не пачкается: грязь — это пол и стены.
            if (c.collider.GetComponentInParent<Cookware>() != null) return;
            if (c.collider.GetComponentInParent<FoodPiece>() != null) return;
            if (c.collider.GetComponentInParent<FoodCleanSurface>() != null) return;   // подстилка, стол — чисто

            ServerDirty(_dirtyPerHit);
            if (_log) Debug.Log($"[Еда] {this} — упало, испачкалось", this);
        }

        // ───────────────────────── ВНУТРЕННЕЕ ─────────────────────────

        private bool CommitState(FoodState was, FoodState now)
        {
            if (now == was) return false;
            _state.Value = (byte)now;
            if (FoodStateInfo.IsSpoiled(now)) _cook.Value = 0;
            if (_log)
                Debug.Log($"[{(Def != null ? Def.Title : "?")}] {FoodStateInfo.NameOf(was)} → " +
                          $"{FoodStateInfo.NameOf(now)} (прожарка {_cook.Value})", this);
            return true;
        }

        private void SetProgress(float p01)
        {
            byte p = ToByte(p01, 255f);
            // Не дёргаем SyncVar каждый кадр: десяток картошек под диском
            // забил бы канал. Только заметное изменение, ноль и полная.
            if (p != _progress.Value && (p == 0 || p == 255 || Mathf.Abs(p - _progress.Value) >= 4))
                _progress.Value = p;
        }

        private static byte ToByte(float v01, float scale = 100f)
            => (byte)Mathf.RoundToInt(Mathf.Clamp01(v01) * scale);

        /// <summary>Ручные операции, где важна аккуратность: резать, тереть,
        /// толочь, молоть, раскатывать, формовать (коды 20–25).</summary>
        private static bool IsHandShaping(FoodProcess p)
        {
            byte v = (byte)p;
            return v >= 20 && v <= 25;
        }

        // ───────────────────────── v33d: СТОПКА В РУКАХ ─────────────────────────
        // Держишь луковицу — F по такой же луковице: она ложится сверху горкой (и соседние такие же рядом — тоже).
        // Бросил / положил — высыпаются все. Буханки, луковицы, картошка… — один продукт в одном состоянии.

        public const int StackMax = 24;
        private readonly SyncList<NetworkObject> _stack = new SyncList<NetworkObject>();
        private readonly SyncVar<bool> _stacked = new SyncVar<bool>(false);
        private FoodPiece _stackOwner;
        private float _stackSize = -1f;

        /// <summary>Сколько ещё лежит сверху в руках.</summary>
        public int StackCount => _stack.Count;
        public bool IsStacked => _stacked.Value;

        internal FoodPiece TopStackPiece
        {
            get
            {
                for (int i = _stack.Count - 1; i >= 0; i--)
                {
                    NetworkObject item = _stack[i];
                    if (item != null && item.TryGetComponent(out FoodPiece piece)) return piece;
                }
                return null;
            }
        }

        /// <summary>Годится в стопку: целый некрупный продукт (не туша, не фарш, не жидкость).</summary>
        public bool Stackable
        {
            get
            {
                if (Def == null || GetComponent<FoodCarcass>() != null || TryGetComponent(out CodFillet _)) return false;
                FoodState st = State;
                if (st == FoodState.Minced || st == FoodState.Puree || st == FoodState.Grated || st == FoodState.PileSwollen) return false;
                if (FoodHeapLook.IsLiquid(Def, st)) return false;
                return StackSize() <= 2.2f;
            }
        }

        private float StackSize()
        {
            if (_stackSize >= 0f) return _stackSize;
            Bounds b = new Bounds(transform.position, Vector3.zero); bool any = false;
            foreach (Renderer r in GetComponentsInChildren<Renderer>())
            {
                if (r is ParticleSystemRenderer) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            _stackSize = any ? Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z)) : 0.4f;
            return _stackSize;
        }

        public bool CanStackWith(FoodPiece other) =>
            other != null && other != this && !other.IsConsumed && !other.IsHeld && !other._stacked.Value &&
            other.ProductId == ProductId && other.State == State && Stackable && _stack.Count < StackMax;

        /// <summary>F с продуктом в руке: если такой же — в стопку.</summary>
        public override bool AllowInteractWhileHeld => Stackable;

        public override void ServerInteract(PlayerInteractor interactor)
        {
            if (_stacked.Value) return;                                              // лежит в чужой стопке
            if (interactor != null && interactor.Hand != null && interactor.Hand.HeldItem is FoodPiece held && held != this)
            {
                if (held.CanStackWith(this)) { held.ServerStack(this, interactor); return; }
                return;                                                              // другое в руках — не хватаем
            }
            base.ServerInteract(interactor);
        }

        [Server]
        private void ServerStack(FoodPiece first, PlayerInteractor who)
        {
            int added = 0;
            if (TakeIntoStack(first, who)) added++;
            // соседние такие же (из того же ящика) — тоже, пока влезает
            Collider[] near = Physics.OverlapSphere(first.transform.position, Mathf.Max(0.6f, StackSize() * 1.6f), ~0, QueryTriggerInteraction.Ignore);
            foreach (Collider c in near)
            {
                if (_stack.Count >= StackMax) break;
                FoodPiece p = c.GetComponentInParent<FoodPiece>();
                if (p != null && CanStackWith(p) && !_stack.Contains(p.NetworkObject) && TakeIntoStack(p, who)) added++;
            }
            if (added > 0) Debug.Log($"[Стопка] «{Def?.Title}»: в руках {_stack.Count + 1} шт.", this);
        }

        private bool TakeIntoStack(FoodPiece p, PlayerInteractor who)
        {
            if (!CanStackWith(p) || p.NetworkObject == null) return false;
            if(p.VegRack)p.VegRack.ReleaseVegetable(p);
            p.ServerStopWork();
            p._held = true;
            p._stackOwner = this;
            p._stacked.Value = true;
            p.SetPhysicsHeld(true);
            if (Owner != null && Owner.IsValid) p.NetworkObject.GiveOwnership(Owner);
            _stack.Add(p.NetworkObject);
            return true;
        }

        /// <summary>Высыпать стопку (бросил / положил главный).</summary>
        [Server]
        private void ServerReleaseStack(Vector3 toss, float force)
        {
            if (_stack.Count == 0) return;
            foreach (NetworkObject nob in _stack)
            {
                if (nob != null && nob.TryGetComponent(out FoodPiece piece)) piece.ReleaseFromStack(toss, force);
            }
            _stack.Clear();
        }

        [Server]
        internal bool ServerReleaseStackPiece(FoodPiece piece)
        {
            if (piece == null || piece._stackOwner != this || !_stack.Remove(piece.NetworkObject)) return false;
            piece.ReleaseFromStack(Vector3.zero, 0f);
            return true;
        }

        private void ReleaseFromStack(Vector3 toss, float force)
        {
            _held = false;
            _stackOwner = null;
            _stacked.Value = false;
            SetPhysicsHeld(false);
            NetworkObject.RemoveOwnership();
            Rigidbody body = GetComponent<Rigidbody>();
            if (body != null && !body.isKinematic)
            {
                Vector3 speed = force > 0f ? toss.normalized * force * 0.9f : Vector3.zero;
                body.linearVelocity = speed + UnityEngine.Random.insideUnitSphere * 0.6f;
            }
        }

        /// <summary>Стопка над главным: слоями по 4 (2×2), горкой.</summary>
        private void PoseStack()
        {
            if (_stack.Count == 0) return;
            float s = StackSize() * 0.85f;
            for (int i = 0; i < _stack.Count; i++)
            {
                NetworkObject nob = _stack[i];
                if (nob == null) continue;
                int layer = 1 + i / 4, k = i % 4;
                float spread = Mathf.Max(0f, 0.55f - layer * 0.12f) * s;
                Vector3 off = new Vector3((k & 1) == 0 ? -spread : spread, layer * s * 0.72f, (k & 2) == 0 ? -spread : spread);
                nob.transform.SetPositionAndRotation(transform.TransformPoint(Vector3.Scale(off, InvScale())), transform.rotation * Quaternion.Euler(0f, k * 37f, 0f));
            }
        }

        private Vector3 InvScale()
        {
            Vector3 l = transform.lossyScale;
            return new Vector3(l.x != 0f ? 1f / l.x : 1f, l.y != 0f ? 1f / l.y : 1f, l.z != 0f ? 1f / l.z : 1f);
        }

        // ───────────────────────── v30: МЯСО — НАД ГОЛОВОЙ ─────────────────────────

        [Header("v30: Носить над головой")]
        [Tooltip("Куски мяса (и туша) в руках — над головой, как туша: не закрывают обзор. Выкл — как обычный предмет")]
        [SerializeField] private bool _carryOverhead = true;
        /// <summary>v50: носить над головой любой продукт куском (не только мясо).</summary>
        public static bool CarryAllOverhead = true;
        private int _overheadKnown = -1;               // -1 не знаем, 0 нет, 1 да
        private ProductDef _overheadFor;
        private float _overheadH = -1f;

        /// <summary>Мясо куском (не фарш, не порции): свинина, говядина, телятина, туша, кусок туши.</summary>
        private bool IsOverheadMeat()
        {
            if (!_carryOverhead) return false;
            // v50: ВСЕ продукты куском — над головой (не лезут в экран); кроме комка котлеты, который лепят в лапах
            if (CarryAllOverhead)
            {
                CutletPatty cp = GetComponent<CutletPatty>();
                return cp == null || cp.Shaped;
            }
            if (_overheadKnown >= 0 && _overheadFor == Def) return _overheadKnown == 1;
            _overheadFor = Def;
            bool meat = GetComponent<FoodCarcass>() != null || GetComponentInChildren<MeatPartTag>(true) != null;
            if (!meat && Def != null && !string.IsNullOrEmpty(Def.Title))
            {
                string t = Def.Title.ToLowerInvariant();
                bool kind = t.Contains("свин") || t.Contains("говяж") || t.Contains("говяд") || t.Contains("телят") || t.Contains("телячь")
                         || t.Contains("баран") || t.Contains("мяс") || t.Contains("сало") || t.Contains("рёбр") || t.Contains("ребр") || t.Contains("окорок");
                meat = kind && !t.Contains("фарш") && !t.Contains("котлет") && !t.Contains("бульон");
            }
            _overheadKnown = meat ? 1 : 0;
            return meat;
        }

        /// <summary>Над головой — не упирается и не рисуется поверх мира (иначе блокер стащит кусок обратно в кадр).</summary>
        public override bool UseHeldBlocking => !(IsOverheadMeat() && State != FoodState.Minced);

        public override void UpdateHeldPose(Transform handAnchor)
        {
            Camera cam = Camera.main;
            if (cam == null || !IsOverheadMeat() || State == FoodState.Minced) { base.UpdateHeldPose(handAnchor); PoseStack(); return; }
            if (_overheadH < 0f)
            {
                // высота куска в его осях (поворот не влияет)
                Bounds b = new Bounds(Vector3.zero, Vector3.zero); bool any = false;
                foreach (Renderer r in GetComponentsInChildren<Renderer>())
                {
                    if (r is ParticleSystemRenderer) continue;
                    if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
                }
                _overheadH = any ? Mathf.Clamp(b.size.magnitude, 0.2f, 3f) : 0.4f;
            }
            Vector3 fwd = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up);
            if (fwd.sqrMagnitude < 1e-4f) fwd = transform.forward;
            fwd.Normalize();
            // над головой, чуть впереди: смотришь прямо — кусок над кадром; поднял взгляд — видно, что несёшь
            Vector3 pos = cam.transform.position + Vector3.up * (0.25f + _overheadH * 0.45f) + fwd * (0.2f + _overheadH * 0.15f);
            transform.SetPositionAndRotation(pos, Quaternion.LookRotation(fwd, Vector3.up));
            PoseStack();
        }

        public override string ToString()
        {
            ProductDef d = Def;
            return $"{(d != null ? d.Title : "?")} · {FoodStateInfo.NameOf(State)} · ×{Count} · " +
                   $"чистота {Clean} прожарка {Cook} форма {FormScore}";
        }
    }
}
