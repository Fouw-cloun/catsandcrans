using System.Collections.Generic;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// РЕЗКА ЦЕЛОЙ МОДЕЛИ НА СЛАЙСЫ (лук). В отличие от FoodSliceable, модель не
    /// собрана из кусочков: она цельная, а слайсы — отдельные префабы.
    ///
    /// Режешь (пилой, ножом — любым ICuttable-инструментом) — с конца отваливается
    /// слайс (случайный из Slice Prefabs, если их несколько), сама луковица
    /// укорачивается на эту толщину. Последний слайс — луковица исчезает.
    /// Режется только то, что по правилам можно резать (лук: Мытое/Чищеное →
    /// Резать → Кусочки), слайсы — в этом состоянии.
    ///
    /// Ось резки — самая длинная сторона модели (или задай Axis).
    /// Настраивается кнопкой CatCooks → Овощи → Настроить выделенные.
    /// </summary>
    [RequireComponent(typeof(FoodPiece))]
    public sealed class FoodWholeSlicer : NetworkBehaviour, ICuttable, IFoodWorkHandler
    {
        [Header("Слайсы")]
        [Tooltip("Префабы слайса (FoodPiece). Несколько — берётся случайный")]
        [SerializeField] private GameObject[] _slicePrefabs;
        [Tooltip("Использовать префабы по порядку от первого среза до последнего.")]
        [SerializeField] private bool _orderedSlices;
        [Tooltip("Отдельные крайние ломти, если у продукта есть корка на торцах.")]
        [SerializeField] private GameObject _firstSlicePrefab, _lastSlicePrefab;
        [Tooltip("Продукт слайса. Пусто — тот же, что у целого (лук → лук). Какао-боб (половинка) → Какао-крупка")]
        [SerializeField] private ProductDef _sliceProduct;
        [Range(1, 20)][SerializeField] private int _sliceCount = 6;
        [Tooltip("Оставить исходное число порций целого продукта до первого среза (хлеб).")]
        [SerializeField] private bool _keepWholeCount;
        [Tooltip("Слайс того же размера, что и луковица (масштаб префаба × масштаб луковицы). " +
                 "Выключено — слайс появляется ровно в размере своего префаба.")]
        [SerializeField] private bool _scaleLikeOnion = false;

        [Header("Модель")]
        [Tooltip("Что укорачивать. Пусто — первый MeshRenderer")]
        [SerializeField] private Transform _model;
        [Tooltip("Ось резки в осях модели. Ноль — самая длинная сторона")]
        [SerializeField] private Vector3 _axis = Vector3.zero;

        [Header("v158: ровный срез (кусок мяса)")]
        [Tooltip("Меши по длине: [0] — остался 1 слайс, [1] — 2 … последний — целый. Задано (не меньше Slice Count) — модель НЕ сжимается " +
                 "по оси, а меняет меш на короче с ровным срезом на конце; слайс появляется на месте отрезанного. Пусто — как у лука (сжатие)")]
        [SerializeField] private Mesh[] _lengthMeshes;
        [SerializeField] private Mesh[] _lengthColliders;
        [Tooltip("Центры отрезанных кусков в локальных координатах целой модели, по порядку резки.")]
        [SerializeField] private Vector3[] _sliceOrigins;

        [Header("Работа")]
        [SerializeField] private FoodProcess _process = FoodProcess.Cut;
        [Tooltip("Резать только чищеную (грязную и мытую — нельзя, сначала почистить)")]
        [SerializeField] private bool _onlyPeeled = true;
        [Min(0.05f)][SerializeField] private float _secondsPerSlice = 0.5f;
        [SerializeField] private float _sliceImpulse = 0.8f;

        [Header("Отладка")]
        [SerializeField] private bool _log = true;

        private readonly SyncVar<byte> _cut = new SyncVar<byte>(0);
        private readonly SyncVar<bool> _clamped = new SyncVar<bool>(false);

        private FoodPiece _food;
        private KvassBreadLook _breadLook;
        private Rigidbody _rb;
        private bool _wasKinematic;
        private Vector3 _baseScale, _basePos, _axisL, _baseLossy;
        private float _halfLen, _fullMass;
        private bool _ready;
        private Mesh _cachedMesh;
        private bool _countSet;

        public int Left => Mathf.Max(0, _sliceCount - _cut.Value);
        private bool SwapMode => _lengthMeshes != null && _lengthMeshes.Length >= _sliceCount && _lengthMeshes[_sliceCount - 1] != null;
        private bool HasSliceOrigins => _sliceOrigins != null && _sliceOrigins.Length == _sliceCount;

        // ── ICuttable ──
        public bool CanCut => Left > 0 && _food != null && !_food.IsConsumed
                              && (!_onlyPeeled || _food.State == FoodState.Peeled) && RuleAllows();
        public float SecondsPerCut => _secondsPerSlice;
        public bool ClampWhileCutting => false;
        public string CutLabel => $"слайсов осталось {Left}";
        public Color CrumbColor => _food != null && _food.Def != null ? _food.Def.BaseColor : Color.white;
        public Vector3 CutPoint()
        {
            if (HasSliceOrigins && SwapMode && _model != null && Left > 1)
            {
                Mesh remainder = _lengthMeshes[Left - 2];
                if (remainder != null)
                {
                    Bounds bounds = remainder.bounds;
                    return _model.TransformPoint(bounds.center + _axisL * Vector3.Dot(bounds.extents, _axisL));
                }
            }
            return EndPoint();
        }

        [Server]
        public void ServerSetClamped(bool value) { if (_clamped.Value != value) _clamped.Value = value; }

        // ── v163: «работа» инструмента с прицелом (FoodAimTool: бензопила, болгарка, нож-станок) ──
        // Раньше она шла мимо слайсера: FoodPiece по правилу базы переводил ВСЮ луковицу в «Кусочки» (труха вместо колец).
        // Теперь резка — только слайсами: работа копится и режет по одному слайсу; если инструмент режет и сам
        // (ChainsawFoodProcessor / SawFoodProcessor → ServerCutOne), работу просто принимаем, чтобы не резать вдвое.
        private float _work;
        private float _directCutAt = -10f;
        private bool _cutFromWork;
        private float _notReadyLogAt;

        public bool ServerHandleWork(FoodPiece piece, FoodProcess process, float seconds, float quality01)
        {
            if (process != _process) return false;                     // мыть, чистить, греть — как обычно
            if (Left <= 0) return false;
            if (!CanCut)
            {
                if (_log && Time.time >= _notReadyLogAt && _food != null && _onlyPeeled && _food.State != FoodState.Peeled)
                {
                    _notReadyLogAt = Time.time + 3f;
                    Debug.Log($"[Слайсы] «{name}»: сначала почистить — потом резать (иначе не режется)", this);
                }
                return true;                                            // наше, но сейчас нельзя — целиком в «кусочки» НЕ превращаем
            }
            if (Time.time - _directCutAt < 1f) return true;             // пила режет сама — не дублировать
            _work += seconds;
            if (_work < _secondsPerSlice) return true;
            _work = 0f;
            _cutFromWork = true;
            try { ServerCutOne(null, quality01); }
            finally { _cutFromWork = false; }
            return true;
        }

        public void ServerStopWork(FoodPiece piece) => _work = 0f;

        [Server]
        public void ServerCutOne(ProcessDef cutProcess, float quality01)
        {
            if (!CanCut) return;
            if (!_cutFromWork) _directCutAt = Time.time;
            FoodDatabase db = FoodDatabase.Instance;
            if (db == null || !db.Table.TryGet(_food.ProductId, _food.State, _process, out FoodTransition t)) return;

            GameObject prefab = _cut.Value == 0 && _firstSlicePrefab != null ? _firstSlicePrefab : PickPrefab(_cut.Value);
            if (prefab == null) { Debug.LogError($"[Слайсы] «{name}»: не заданы Slice Prefabs", this); return; }
            ProductDef sliceDef = _sliceProduct != null ? _sliceProduct : _food.Def;

            // v168: сначала укоротить (ровный срез: меш короче, а не сжатие), потом слайс — ровно на место отрезанного:
            // не налезает на остаток, физика его не выстреливает. Касается и лука, и мяса.
            int cutIndex = _cut.Value;
            Vector3 oldEnd = EndPoint();
            _cut.Value = (byte)(_cut.Value + 1);
            ApplyShrink();
            if (!HasSliceOrigins) Physics.SyncTransforms();
            Vector3 at = HasSliceOrigins ? _model.TransformPoint(_sliceOrigins[cutIndex]) + AxisWorld() * .015f
                : Left > 0 ? (oldEnd + EndPoint()) * 0.5f : RemainCenter();
            SpawnSlice(prefab, at, sliceDef, t.To);
            if (_log) Debug.Log($"[Слайсы] «{name}»: отрезан слайс, {CutLabel}", this);

            // v168: остался последний — его не режут: он сам отпадает слайсом (луковица, кусок шеи)
            if (Left == 1)
            {
                Vector3 last = HasSliceOrigins ? _model.TransformPoint(_sliceOrigins[_sliceCount - 1]) : RemainCenter();
                _cut.Value = (byte)(_cut.Value + 1);
                GameObject lastPf = _lastSlicePrefab != null ? _lastSlicePrefab : PickPrefab(_sliceCount - 1);
                SpawnSlice(lastPf != null ? lastPf : prefab, last, sliceDef, t.To);
                if (_log) Debug.Log($"[Слайсы] «{name}»: последний кусок отпал сам", this);
            }
            if (Left <= 0)
            {
                _food.ServerTryConsume();
                base.NetworkObject.RemoveOwnership();
                base.Despawn(base.NetworkObject);
                return;
            }
            _food.ServerSetCount(Mathf.Max(1, Left));
        }

        [Server]
        private void SpawnSlice(GameObject prefab, Vector3 at, ProductDef def, FoodState state)
        {
            GameObject go = Instantiate(prefab, at, (_model != null ? _model : transform).rotation);
            if (_scaleLikeOnion) go.transform.localScale = Vector3.Scale(go.transform.localScale, ScaleOf());
            FoodPiece piece = go.GetComponent<FoodPiece>();
            if (piece != null) piece.ServerPreset(def, state, _food.Clean, _food.Cook, _food.FormScore);
            base.Spawn(go);
            Rigidbody rb = go.GetComponent<Rigidbody>();
            if (rb == null) return;
            if (HasSliceOrigins)
            {
                if (_rb != null && !_rb.isKinematic) rb.linearVelocity = _rb.GetPointVelocity(at);
                rb.AddForce(AxisWorld() * _sliceImpulse, ForceMode.VelocityChange);
            }
            else rb.AddForce(AxisWorld() * (_sliceImpulse * 0.15f), ForceMode.Impulse);
        }

        /// <summary>Центр того, что осталось от целого (мир).</summary>
        private Vector3 RemainCenter()
        {
            if (_model == null) return transform.position;
            MeshFilter mf = _model.GetComponent<MeshFilter>();
            return _model.TransformPoint(mf != null && mf.sharedMesh != null ? mf.sharedMesh.bounds.center : Vector3.zero);
        }

        // ── жизнь ──
        private void Awake()
        {
            _food = GetComponent<FoodPiece>();
            _breadLook = GetComponent<KvassBreadLook>();
            _rb = GetComponent<Rigidbody>();
            if (_rb != null) _fullMass = _rb.mass;
            if (_model == null)
            {
                MeshRenderer mr = GetComponentInChildren<MeshRenderer>(true);
                _model = mr != null ? mr.transform : transform;
            }
            CacheModel();
        }

        private void CacheModel()
        {
            _baseScale = _model.localScale;
            _baseLossy = _model.lossyScale;
            _basePos = _model.localPosition;
            RefreshBounds(true);
            _ready = true;
        }

        /// <summary>Ось и длина — от ТЕКУЩЕГО меша: при чистке меш меняется на «чищеный».</summary>
        private void RefreshBounds(bool force = false)
        {
            MeshFilter mf = _model != null ? _model.GetComponent<MeshFilter>() : null;
            Mesh cur = mf != null ? mf.sharedMesh : null;
            if (!force && cur == _cachedMesh) return;
            _cachedMesh = cur;
            Bounds b = mf != null && mf.sharedMesh != null ? mf.sharedMesh.bounds : new Bounds(Vector3.zero, Vector3.one * 0.1f);
            if (_axis.sqrMagnitude > 1e-6f) _axisL = _axis.normalized;
            else if (!_axisLocked)
            {
                Vector3 s = b.size;
                _axisL = s.x >= s.y && s.x >= s.z ? Vector3.right : s.y >= s.z ? Vector3.up : Vector3.forward;
            }
            // v168: ось — одна на всю резку (короткий остаток луковицы не должен «перевернуть» ось на ширину)
            if (cur != null && !_ourMeshes.Contains(cur)) _axisLocked = true;
            _halfLen = Mathf.Abs(Vector3.Dot(b.extents, _axisL));
        }

        /// <summary>
        /// Целая луковица = столько порций, сколько из неё выйдет слайсов (6). Тогда в кастрюле
        /// и в рецепте целая и нарезанная луковица весят одинаково.
        /// </summary>
        private void Update()
        {
            if (_countSet || !base.IsServerInitialized || _food == null) return;
            _countSet = true;
            if (!_keepWholeCount && _cut.Value == 0 && _food.Count < _sliceCount) _food.ServerSetCount(_sliceCount);
        }

        public override void OnStartNetwork()
        {
            base.OnStartNetwork();
            _cut.OnChange += OnCutChanged;
            _clamped.OnChange += OnClampChanged;
            ApplyShrink();
        }

        public override void OnStopNetwork()
        {
            base.OnStopNetwork();
            _cut.OnChange -= OnCutChanged;
            _clamped.OnChange -= OnClampChanged;
        }

        private void OnCutChanged(byte prev, byte next, bool asServer)
        {
            if (asServer && base.IsClientInitialized) return;
            ApplyShrink();
        }

        private void OnClampChanged(bool prev, bool next, bool asServer)
        {
            if (asServer && base.IsClientInitialized) return;
            if (_rb == null) return;
            if (next) { _wasKinematic = _rb.isKinematic; _rb.isKinematic = true; }
            else { _rb.isKinematic = _wasKinematic; _rb.WakeUp(); }
        }

        /// <summary>Луковица укорачивается с конца: масштаб по оси и сдвиг к оставшейся части.</summary>
        private void ApplyShrink()
        {
            if (!_ready || _model == null) return;
            RefreshBounds();
            float k = Mathf.Clamp01(Left / (float)Mathf.Max(1, _sliceCount));
            if (k <= 0f) return;
            if (SwapMode)
            {
                // v158: короче — другим мешем (ровный срез), а не сжатием «гармошкой»
                MeshFilter mf = _model.GetComponent<MeshFilter>();
                int stage = Mathf.Clamp(Left, 1, _sliceCount) - 1;
                Mesh want = _lengthMeshes[stage];
                if (mf != null && want != null && mf.sharedMesh != want)
                {
                    mf.sharedMesh = want;
                    BoxCollider bc = _model.GetComponent<BoxCollider>();
                    if (bc != null) { bc.center = want.bounds.center; bc.size = want.bounds.size; }
                }
                if (_lengthColliders != null && stage < _lengthColliders.Length &&
                    _model.TryGetComponent(out MeshCollider shape))
                {
                    Mesh hull = _lengthColliders[stage];
                    if (hull != null && shape.sharedMesh != hull) shape.sharedMesh = hull;
                    if (_rb != null) _rb.mass = _fullMass * Left / _sliceCount;
                }
                ResetModelTransform();
                RefreshBounds();
                return;
            }
            if (TryClip(k)) return;                                  // v168: ровный срез мешем (лук и всё без своих мешей по длине)
            Vector3 sc = _baseScale;
            Vector3 ax = new Vector3(Mathf.Abs(_axisL.x), Mathf.Abs(_axisL.y), Mathf.Abs(_axisL.z));
            sc = Vector3.Scale(sc, Vector3.one - ax * (1f - k));
            _model.localScale = sc;
            // v169: модель — это сам корень (луковица): позицию НЕ трогаем — иначе предмет прыгал туда, где появился (в ящик)
            if (ModelIsBody) return;
            // отрезанное — с «+» конца оси; остаток прижимается к «−» концу
            Vector3 shiftModel = -_axisL * _halfLen * (1f - k);
            _model.localPosition = _basePos + _model.localRotation * Vector3.Scale(shiftModel, _baseScale);
        }

        // ───────────────────────── v168: РОВНЫЙ СРЕЗ (меш режется плоскостью) ─────────────────────────
        // Модель целого (луковица) обрезается плоскостью поперёк оси: остаётся часть от «−» конца, на срезе — крышка
        // с материалом слайса (кольца лука). Меши считаются на каждом компьютере сами и запоминаются по «сколько осталось».
        // Нужен Read/Write у модели (меню CatCooks → Овощи → Ровный срез: Read/Write моделям); нет — сжатие, как раньше.
        private bool _axisLocked;
        private Mesh _fullMesh;
        private Material[] _fullMats;
        private readonly Dictionary<int, Mesh> _clipCache = new Dictionary<int, Mesh>();
        private readonly HashSet<Mesh> _ourMeshes = new HashSet<Mesh>();
        private bool _clipWarned;

        private bool TryClip(float k)
        {
            MeshFilter mf = _model.GetComponent<MeshFilter>();
            MeshRenderer mr = _model.GetComponent<MeshRenderer>();
            if (mf == null || mr == null) return false;
            Mesh cur = mf.sharedMesh;
            if (cur != null && !_ourMeshes.Contains(cur) && cur != _fullMesh)
            {
                // новая «основа» (поставили модель или почистили — меш сменился): срезы считаем заново
                _fullMesh = cur; _fullMats = mr.sharedMaterials;
                foreach (Mesh m in _clipCache.Values) if (m != null) Destroy(m);
                _clipCache.Clear(); _ourMeshes.Clear();
            }
            if (_fullMesh == null) return false;
            if (!_fullMesh.isReadable)
            {
                if (!_clipWarned && _log) { _clipWarned = true; Debug.LogWarning($"[Слайсы] «{name}»: у модели «{_fullMesh.name}» выключен Read/Write — режу сжатием. Меню CatCooks → Овощи → Ровный срез: Read/Write моделям", this); }
                return false;
            }
            ResetModelTransform();
            int left = Left;
            if (left >= _sliceCount)
            {
                if (mf.sharedMesh != _fullMesh)
                {
                    mf.sharedMesh = _fullMesh;
                    if (_breadLook != null) _breadLook.Refresh();
                    else mr.sharedMaterials = _fullMats;
                }
                FitCollider(_fullMesh, true);
                RefreshBounds();
                return true;
            }
            if (!_clipCache.TryGetValue(left, out Mesh clipped) || clipped == null)
            {
                clipped = ClipMesh(_fullMesh, _axisL, k, _breadLook != null);
                if (clipped == null) return false;
                _clipCache[left] = clipped;
                _ourMeshes.Add(clipped);
            }
            if (mf.sharedMesh != clipped)
            {
                mf.sharedMesh = clipped;
                if (_breadLook != null) _breadLook.Refresh();
                else
                {
                    var mats = new Material[clipped.subMeshCount];
                    for (int i = 0; i < mats.Length; i++)
                        mats[i] = i < _fullMesh.subMeshCount && _fullMats != null && _fullMats.Length > 0 ? _fullMats[Mathf.Min(i, _fullMats.Length - 1)] : CapMaterial();
                    mr.sharedMaterials = mats;
                }
                FitCollider(clipped, false);
            }
            RefreshBounds();
            return true;
        }

        /// <summary>v169: модель — тот же объект, что двигает физика (корень с Rigidbody / NetworkTransform)?</summary>
        private bool ModelIsBody => _model == transform || (_rb != null && _model == _rb.transform);

        /// <summary>Вернуть модели исходный масштаб; позицию — только если модель дочерняя (корень не двигаем никогда).</summary>
        private void ResetModelTransform()
        {
            if (_model.localScale != _baseScale) _model.localScale = _baseScale;
            if (!ModelIsBody && _model.localPosition != _basePos) _model.localPosition = _basePos;
        }

        // коллайдер на модели — по остатку (иначе короткая луковица лежит на «невидимом» целом)
        private bool _colSaved;
        private Vector3 _colCenter, _colSize; private float _colRadius, _colHeight;

        private void FitCollider(Mesh m, bool full)
        {
            Collider c = _model.GetComponent<Collider>();
            if (c == null || c is MeshCollider) return;
            if (!_colSaved)
            {
                _colSaved = true;
                if (c is BoxCollider b0) { _colCenter = b0.center; _colSize = b0.size; }
                else if (c is CapsuleCollider c0) { _colCenter = c0.center; _colRadius = c0.radius; _colHeight = c0.height; }
                else if (c is SphereCollider s0) { _colCenter = s0.center; _colRadius = s0.radius; }
            }
            Bounds bb = m.bounds;
            if (c is BoxCollider b)
            {
                if (full) { b.center = _colCenter; b.size = _colSize; }
                else { b.center = bb.center; b.size = bb.size; }
            }
            else if (c is CapsuleCollider cap)
            {
                if (full) { cap.center = _colCenter; cap.radius = _colRadius; cap.height = _colHeight; return; }
                int d = cap.direction;
                float len = bb.size[d];
                cap.center = bb.center;
                cap.radius = Mathf.Min(_colRadius, Mathf.Max(1e-6f, len * 0.5f));
                cap.height = Mathf.Max(len, cap.radius * 2f);
            }
            else if (c is SphereCollider sph)
            {
                if (full) { sph.center = _colCenter; sph.radius = _colRadius; return; }
                sph.center = bb.center;
                sph.radius = Mathf.Min(_colRadius, Mathf.Max(1e-6f, Mathf.Max(bb.extents.x, Mathf.Max(bb.extents.y, bb.extents.z))));
            }
        }

        /// <summary>Материал среза — как у слайса (кольца лука); нет — последний материал модели.</summary>
        private Material CapMaterial()
        {
            if (_slicePrefabs != null)
                foreach (GameObject g in _slicePrefabs)
                {
                    if (g == null) continue;
                    Renderer r = g.GetComponentInChildren<Renderer>(true);
                    if (r != null && r.sharedMaterial != null) return r.sharedMaterial;
                }
            return _fullMats != null && _fullMats.Length > 0 ? _fullMats[_fullMats.Length - 1] : null;
        }

        /// <summary>Оставить часть меша от «−» конца оси до доли keep01 длины; на срезе — крышка (отдельный сабмеш).</summary>
        private static Mesh ClipMesh(Mesh src, Vector3 axis, float keep01, bool breadCrust)
        {
            Vector3[] v = src.vertices;
            if (v == null || v.Length == 0) return null;
            Vector3[] nrm = src.normals; Vector2[] uv0 = src.uv;
            bool hasN = nrm != null && nrm.Length == v.Length, hasUV = uv0 != null && uv0.Length == v.Length;
            float minA = float.MaxValue, maxA = float.MinValue;
            foreach (Vector3 p in v) { float a = Vector3.Dot(p, axis); if (a < minA) minA = a; if (a > maxA) maxA = a; }
            float cut = Mathf.Lerp(minA, maxA, Mathf.Clamp01(keep01));

            var nv = new List<Vector3>(v.Length); var nn = new List<Vector3>(v.Length); var nuv = new List<Vector2>(v.Length);
            var map = new int[v.Length];
            for (int i = 0; i < map.Length; i++) map[i] = -1;
            var cross = new Dictionary<long, int>();
            var capPts = new List<Vector3>();
            float D(int i) => Vector3.Dot(v[i], axis) - cut;
            int Keep(int i)
            {
                if (map[i] < 0) { map[i] = nv.Count; nv.Add(v[i]); nn.Add(hasN ? nrm[i] : Vector3.up); nuv.Add(hasUV ? uv0[i] : Vector2.zero); }
                return map[i];
            }
            int Cross(int i, int j)
            {
                long key = i < j ? ((long)i << 32) | (uint)j : ((long)j << 32) | (uint)i;
                if (cross.TryGetValue(key, out int idx)) return idx;
                float di = D(i), dj = D(j);
                float t = Mathf.Clamp01(di / (di - dj));
                Vector3 p = Vector3.Lerp(v[i], v[j], t);
                idx = nv.Count;
                nv.Add(p);
                nn.Add(hasN ? Vector3.Lerp(nrm[i], nrm[j], t).normalized : Vector3.up);
                nuv.Add(hasUV ? Vector2.Lerp(uv0[i], uv0[j], t) : Vector2.zero);
                cross[key] = idx;
                capPts.Add(p);
                return idx;
            }

            int subs = src.subMeshCount;
            var outTris = new List<int>[subs];
            var poly = new List<int>(4);
            for (int s = 0; s < subs; s++)
            {
                int[] tr = src.GetTriangles(s);
                var o = new List<int>(tr.Length);
                for (int t = 0; t + 2 < tr.Length; t += 3)
                {
                    int a = tr[t], b = tr[t + 1], c = tr[t + 2];
                    bool ia = D(a) <= 0f, ib = D(b) <= 0f, ic = D(c) <= 0f;
                    if (ia && ib && ic) { o.Add(Keep(a)); o.Add(Keep(b)); o.Add(Keep(c)); continue; }
                    if (!ia && !ib && !ic) continue;
                    poly.Clear();
                    int[] tri = { a, b, c };
                    for (int e = 0; e < 3; e++)
                    {
                        int p = tri[e], q = tri[(e + 1) % 3];
                        bool ip = D(p) <= 0f, iq = D(q) <= 0f;
                        if (ip) poly.Add(Keep(p));
                        if (ip != iq) poly.Add(Cross(p, q));
                    }
                    for (int f = 1; f + 1 < poly.Count; f++) { o.Add(poly[0]); o.Add(poly[f]); o.Add(poly[f + 1]); }
                }
                outTris[s] = o;
            }

            // крышка на срезе: точки по кругу вокруг центра, веер; смотрит наружу (+ось)
            var cap = new List<int>();
            var rim = breadCrust ? new List<int>() : null;
            if (capPts.Count >= 3)
            {
                Vector3 centre = Vector3.zero;
                foreach (Vector3 p in capPts) centre += p;
                centre /= capPts.Count;
                Vector3 u = Vector3.Cross(axis, Mathf.Abs(axis.y) < 0.9f ? Vector3.up : Vector3.right).normalized, w = Vector3.Cross(axis, u);
                capPts.Sort((p1, p2) => Mathf.Atan2(Vector3.Dot(p1 - centre, w), Vector3.Dot(p1 - centre, u))
                                        .CompareTo(Mathf.Atan2(Vector3.Dot(p2 - centre, w), Vector3.Dot(p2 - centre, u))));
                float r = 1e-5f;
                foreach (Vector3 p in capPts) r = Mathf.Max(r, (p - centre).magnitude);
                int c0 = nv.Count;
                nv.Add(centre); nn.Add(axis); nuv.Add(new Vector2(0.5f, 0.5f));
                int outer = nv.Count;
                foreach (Vector3 p in capPts)
                {
                    Vector3 d = p - centre;
                    nv.Add(p); nn.Add(axis);
                    nuv.Add(new Vector2(0.5f + Vector3.Dot(d, u) / (2f * r), 0.5f + Vector3.Dot(d, w) / (2f * r)));
                }
                int n = capPts.Count;
                int first = outer;
                if (breadCrust)
                {
                    first = nv.Count;
                    for (int i = 0; i < n; i++)
                    {
                        nv.Add(Vector3.LerpUnclamped(centre, nv[outer + i], KvassBreadLook.CrumbInset));
                        nn.Add(axis);
                        nuv.Add(Vector2.LerpUnclamped(nuv[c0], nuv[outer + i], KvassBreadLook.CrumbInset));
                    }
                }
                // v171: порог — от размера среза. У луковицы меш в «сантиметрах ×500» (радиус 0.0005): раньше порог 1e-12
                // выкидывал ВСЕ треугольники крышки — оставалась пустая скорлупка («зелёный полумесяц»)
                float eps = r * r * r * r * 1e-10f;
                for (int i = 0; i < n; i++)
                {
                    int i0 = first + i, i1 = first + (i + 1) % n;
                    Vector3 crs = Vector3.Cross(nv[i0] - centre, nv[i1] - centre);
                    if (crs.sqrMagnitude <= eps) continue;
                    if (Vector3.Dot(crs, axis) < 0f) (i0, i1) = (i1, i0);
                    cap.Add(c0); cap.Add(i0); cap.Add(i1);
                    if (rim != null)
                    {
                        int o0 = outer + i0 - first, o1 = outer + i1 - first;
                        rim.Add(i0); rim.Add(o0); rim.Add(o1);
                        rim.Add(i0); rim.Add(o1); rim.Add(i1);
                    }
                }
            }

            var m = new Mesh { name = src.name + " (срез)" };
            if (nv.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.SetVertices(nv); m.SetNormals(nn); m.SetUVs(0, nuv);
            m.subMeshCount = subs + (cap.Count > 0 ? 1 : 0) + (rim != null && rim.Count > 0 ? 1 : 0);
            for (int s = 0; s < subs; s++) m.SetTriangles(outTris[s], s);
            if (cap.Count > 0) m.SetTriangles(cap, subs);
            if (rim != null && rim.Count > 0) m.SetTriangles(rim, subs + 1);
            if (breadCrust) m.RecalculateTangents();
            m.RecalculateBounds();
            return m;
        }

        private void OnDestroy()
        {
            foreach (Mesh m in _clipCache.Values) if (m != null) Destroy(m);
            _clipCache.Clear();
        }

        private Vector3 AxisWorld() => (_model != null ? _model : transform).TransformDirection(_axisL).normalized;

        private Vector3 EndPoint()
        {
            if (_model == null) return transform.position;
            RefreshBounds();
            MeshFilter mf = _model.GetComponent<MeshFilter>();
            Vector3 c = mf != null && mf.sharedMesh != null ? mf.sharedMesh.bounds.center : Vector3.zero;
            return _model.TransformPoint(c + _axisL * _halfLen);
        }

        /// <summary>Масштаб слайса — как у целой модели (до укорачивания), иначе слайсы сплющит.</summary>
        private Vector3 ScaleOf() => _ready ? _baseLossy : transform.lossyScale;

        private GameObject PickPrefab(int index)
        {
            if (_slicePrefabs == null || _slicePrefabs.Length == 0) return null;
            if (_orderedSlices && index < _slicePrefabs.Length) return _slicePrefabs[index];
            for (int tries = 0; tries < 6; tries++)
            {
                GameObject g = _slicePrefabs[Random.Range(0, _slicePrefabs.Length)];
                if (g != null) return g;
            }
            return null;
        }

        private bool RuleAllows()
        {
            FoodDatabase db = FoodDatabase.Instance;
            return db != null && db.CanApply(_food.ProductId, _food.State, _process);
        }

#if UNITY_EDITOR
        public void EditorSetup(GameObject[] slices, Transform model, int count)
        {
            if (slices != null) _slicePrefabs = slices;
            if (model != null) _model = model;
            if (count > 0) _sliceCount = count;
        }
#endif
    }
}
