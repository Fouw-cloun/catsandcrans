using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// v76. ПЕНА В БЕТОНОМЕШАЛКЕ (этап 4б морса). Пока кипит — пена растёт, если огонь сильный (горелка жарит без перерыва),
    /// и оседает, если огонь умеренный. Дошла до края — УБЕГАЕТ из воронки: содержимое теряется (лужа/пенная кучка у машины).
    /// Лечится одним — убавить огонь (держать горелку с перерывами). Вращение барабана пену не гасит.
    /// Вешается на тару барабана (рядом с Cookware) — меню CatCooks → Морс → 4.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Cookware))]
    public sealed class MixerFoam : NetworkBehaviour
    {
        [Tooltip("Огонь (°C от горелки/костра), выше которого кипящее пенится. Ниже — пена оседает")]
        [SerializeField] private float _calmFireC = 170f;
        [Tooltip("Скорость роста пены на каждые +100 °C огня сверх спокойного (доля шкалы в секунду)")]
        [SerializeField] private float _riseRate = 0.12f;
        [Tooltip("Оседание пены (доля шкалы в секунду) при спокойном огне / без кипения")]
        [SerializeField] private float _settleRate = 0.18f;
        [Tooltip("Убегает: порций в секунду, пока пена выше края")]
        [SerializeField] private float _overflowRate = 1.5f;
        [SerializeField] private Color _foamColor = new Color(1f, 0.82f, 0.86f);
        [SerializeField] private bool _log = true;

        [Header("v77: горловина (куда заливать) и крышка")]
        [Tooltip("Точка горловины-трубы (верх дыры). Ставит меню Морс → 4")]
        [SerializeField] private Transform _opening;
        [SerializeField] private float _openingRadius = 0.35f;
        [Tooltip("Показывать кольцо на горловине — видно, куда лить/кидать")]
        [SerializeField] private bool _showRing = true;
        [Tooltip("Рост давления под крышкой на каждые +100 °C огня сверх спокойного (доля шкалы в секунду)")]
        [SerializeField] private float _pressureRate = 0.1f;
        [SerializeField] private float _pressureRelease = 0.2f;
        [Tooltip("Доля содержимого, которая вылетает фонтаном при выстреле крышки")]
        [Range(0f, 1f)][SerializeField] private float _blastShare = 0.33f;
        [Tooltip("Радиус, в котором выстрел отбрасывает котов, м")]
        [SerializeField] private float _blastRadius = 4.5f;

        public static readonly System.Collections.Generic.List<MixerFoam> All = new System.Collections.Generic.List<MixerFoam>();
        private readonly SyncVar<float> _pressure = new SyncVar<float>();
        // v78: крышка — на петле у горловины (часть машины). F по трубе — открыть/закрыть.
        private readonly SyncVar<bool> _lidClosed = new SyncVar<bool>();
        private bool LidOn => _lidClosed.Value;
        [Tooltip("Меш крышки (ставит меню Морс → 4)")]
        [SerializeField] private Mesh _lidMesh;
        [SerializeField] private Material _lidMat;
        [Tooltip("Насколько открывается крышка на петле, градусы")]
        [SerializeField] private float _lidOpenAngle = 115f;
        private Transform _lidHinge, _lidVis;
        private KvassPressureMesh _lidPressure;
        private float _lidAngle = float.NaN;
        private LineRenderer _ring;
        private CCConcreteTruckVehicle _truck;
        private float _kvassSwelling;

        public float Pressure => _pressure.Value;
        public bool LidClosed => _lidClosed.Value;
        public Transform Opening => _opening;
        public float OpeningRadius => _openingRadius;
        public Vector3 OpeningPoint => _opening != null ? _opening.position : (_cw != null ? _cw.MouthPoint : transform.position);

        private void OnEnable() { if (!All.Contains(this)) All.Add(this); }
        private void OnDisable() { All.Remove(this); }

        /// <summary>Открыть/закрыть крышку (F по трубе). Сервер.</summary>
        public void ServerToggleLid() => ServerSetLid(!_lidClosed.Value);

        public void ServerSetLid(bool closed)
        {
            bool opened = _lidClosed.Value && !closed;
            _lidClosed.Value = closed;
            if (_cw != null) _cw.PutFilter = closed ? (System.Predicate<FoodPiece>)(_ => false) : null;   // под крышкой куски не лезут
            if (!closed && _pressure.Value > 0.05f && _pressure.Value < 1f)
            {
                // открыл под давлением — пар со свистом (без выстрела), давление сброшено
                RpcHiss(OpeningPoint);
            }
            if (!closed) _pressure.Value = 0f;
            if (opened && _truck != null) _truck.ServerVentKvass(false);
            if (_log)
            {
                string text = "открыта";
                if (closed) text = _cw != null && CookRecipeBook.Kvass.HasKvassLiquid(_cw)
                    ? "ЗАКРЫТА — можно сбраживать сусло" : "ЗАКРЫТА — пена не убежит, следи за давлением";
                Debug.Log($"[Крышка] «{name}»: {text}", this);
            }
        }

        [ObserversRpc]
        private void RpcHiss(Vector3 at) => LiquidFx.Splash(at + Vector3.up * 0.2f, Vector3.up, new Color(1f, 1f, 1f, 0.8f), 30, 0.06f, 4f);

        private readonly SyncVar<float> _foam = new SyncVar<float>();
        private Cookware _cw;
        private CookwareHeat _heat;
        private SurfaceHeatGlow _glow;
        private float _acc, _logAt;
        private Transform _blob;
        private Material _blobMat;
        private static GUIStyle _style;

        /// <summary>0 — нет пены, 1 — у края, больше — убегает.</summary>
        public float Foam => _foam.Value;

        private void Awake()
        {
            _cw = GetComponent<Cookware>();
            _heat = GetComponent<CookwareHeat>();
            _glow = GetComponent<SurfaceHeatGlow>();
            _truck = GetComponentInParent<CCConcreteTruckVehicle>();
            if (_truck != null && _truck.cookware != _cw) _truck = null;
        }

        private float FireC
        {
            get
            {
                float f = _glow != null ? _glow.ContentFireC : 0f;
                if (_cw != null) f = Mathf.Max(f, _cw.ExternalTemperatureC);
                return f;
            }
        }

        private void Update()
        {
            if (IsServerInitialized) ServerTick(Time.deltaTime);
            Visual();
        }

        private void ServerTick(float dt)
        {
            if (_cw == null) return;
            if (CookRecipeBook.Kvass.HasKvassLiquid(_cw))
            {
                _foam.Value = 0f;
                _pressure.Value = 0f;
                _acc = 0f;
                return;
            }
            bool boiling = _heat != null && _heat.IsBoiling && !_cw.IsEmpty;
            float f = _foam.Value;
            float fire = FireC;
            if (boiling && fire > _calmFireC) f += dt * _riseRate * (fire - _calmFireC) / 100f;
            else f -= dt * _settleRate;
            f = Mathf.Clamp(f, 0f, LidOn ? 1f : 1.25f);                 // под крышкой пене некуда убегать
            // давление: под крышкой и кипит на сильном огне — растёт; иначе стравливается
            float pr = _pressure.Value;
            if (LidOn && boiling && fire > _calmFireC) pr += dt * _pressureRate * (fire - _calmFireC) / 100f * (0.6f + f);
            else pr -= dt * _pressureRelease;
            pr = Mathf.Clamp(pr, 0f, 1f);
            if (Mathf.Abs(pr - _pressure.Value) > 0.004f || (pr == 0f && _pressure.Value != 0f)) _pressure.Value = pr;
            if (LidOn && pr >= 1f) { ServerBlast(); f = 0.3f; }
            if (Mathf.Abs(f - _foam.Value) > 0.004f || (f == 0f && _foam.Value != 0f)) _foam.Value = f;

            if (f >= 1f && !LidOn)
            {
                _acc += dt * _overflowRate * (1f + (f - 1f) * 4f);
                while (_acc >= 1f)
                {
                    _acc -= 1f;
                    int taken = _cw.ServerTakeTop(1, out ushort product, out FoodState state, out byte cook);
                    if (taken <= 0) break;
                    Vector3 m = OpeningPoint;
                    Vector3 land = Floor(m);
                    _cw.ServerSpillOverAt(product, state, taken, cook, m, Vector3.down, land);
                }
                if (_log && Time.time >= _logAt) { _logAt = Time.time + 3f; Debug.Log($"[Пена] «{name}»: УБЕГАЕТ! огонь {fire:0} °C — убавь (горелку с перерывами)", this); }
            }
            else _acc = 0f;
        }

        /// <summary>ВЫСТРЕЛ: крышку вверх, треть содержимого фонтаном вокруг, котов рядом отбросить.</summary>
        private void ServerBlast()
        {
            Vector3 o = OpeningPoint;
            Vector3 up = _opening != null ? _opening.up : Vector3.up;
            _pressure.Value = 0f;
            ServerSetLid(false);                                                 // крышку срывает — распахивается с грохотом
            int total = _cw.TotalCount, out_ = Mathf.RoundToInt(total * _blastShare), guard = 64;
            while (out_ > 0 && guard-- > 0)
            {
                int take = Mathf.Min(out_, Mathf.Max(1, total / 8));
                int got = _cw.ServerTakeTop(take, out ushort product, out FoodState state, out byte cook);
                if (got <= 0) break;
                out_ -= got;
                Vector2 rnd = Random.insideUnitCircle.normalized * Random.Range(1.2f, 3.5f);
                Vector3 land = Floor(o + new Vector3(rnd.x, 0f, rnd.y));
                _cw.ServerSpillOverAt(product, state, got, cook, o, (land - o).normalized, land);
            }
            foreach (FirstPersonController p in Object.FindObjectsByType<FirstPersonController>(FindObjectsSortMode.None))
            {
                if (p == null) continue;
                Vector3 d = p.transform.position - o;
                float dist = d.magnitude;
                if (dist > _blastRadius) continue;
                Vector3 flat = Vector3.ProjectOnPlane(d, Vector3.up).normalized;
                float k = 1f - dist / _blastRadius;
                p.ServerApplyKnockback(flat * (6f + 8f * k) + Vector3.up * (4f + 5f * k));
            }
            RpcBlast(o);
            if (_log) Debug.Log($"[Крышка] «{name}»: БАХ! давление сорвало крышку, фонтаном вылетело ~{Mathf.RoundToInt(total * _blastShare)} порц.", this);
        }

        [ObserversRpc]
        private void RpcBlast(Vector3 at)
        {
            LiquidFx.Splash(at + Vector3.up * 0.3f, Vector3.up, _foamColor, 60, 0.09f, 6f);
            LiquidFx.Splash(at + Vector3.up * 0.3f, Vector3.up, new Color(0.8f, 0.1f, 0.18f), 50, 0.07f, 7f);
        }

        private Vector3 Floor(Vector3 from)
        {
            Transform root = transform.root;
            foreach (RaycastHit h in Physics.RaycastAll(from + Vector3.up * 0.2f, Vector3.down, 12f, ~0, QueryTriggerInteraction.Ignore))
                if (!h.collider.transform.IsChildOf(root)) return h.point;
            return from + Vector3.down * 2f;
        }

        // ───────────────────────── ВИД ─────────────────────────

        private void Visual()
        {
            if (_cw == null) return;
            Ring();
            LidVisual();
            float f = _foam.Value;
            if (f < 0.15f || LidOn) { if (_blob != null) _blob.gameObject.SetActive(false); return; }
            if (_blob == null)
            {
                GameObject g = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                g.name = "Foam (auto)";
                g.hideFlags = HideFlags.DontSave;
                Object.Destroy(g.GetComponent<Collider>());
                Shader sh = Shader.Find("Universal Render Pipeline/Lit");
                if (sh == null) sh = Shader.Find("Standard");
                _blobMat = new Material(sh);
                if (_blobMat.HasProperty("_BaseColor")) _blobMat.SetColor("_BaseColor", _foamColor);
                _blobMat.color = _foamColor;
                if (_blobMat.HasProperty("_Smoothness")) _blobMat.SetFloat("_Smoothness", 0.35f);
                g.GetComponent<MeshRenderer>().sharedMaterial = _blobMat;
                g.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _blob = g.transform;
            }
            _blob.gameObject.SetActive(true);
            Vector3 m = OpeningPoint;
            float wob = 1f + Mathf.Sin(Time.time * 6f) * 0.06f;
            float size = Mathf.Lerp(0.15f, 0.9f, Mathf.Clamp01(f)) * wob;
            _blob.position = m + Vector3.up * (Mathf.Clamp01(f) - 0.7f) * 0.6f;
            _blob.localScale = new Vector3(size * 1.3f, size * 0.7f, size * 1.3f);
            if (f >= 0.85f && Random.value < Time.deltaTime * (f >= 1f ? 14f : 4f))
                LiquidFx.Splash(m + Vector3.up * 0.15f, Vector3.up, _foamColor, f >= 1f ? 14 : 5, 0.05f, f >= 1f ? 2.2f : 1.2f);
        }

        /// <summary>Крышка на петле: петля — на краю горловины (сзади), закрыта — лежит на дыре, открыта — откинута.</summary>
        private void LidVisual()
        {
            if (_opening == null || _lidMesh == null) return;
            if (_lidHinge == null)
            {
                var h = new GameObject("Lid Hinge (auto)") { hideFlags = HideFlags.DontSave };
                _lidHinge = h.transform;
                _lidHinge.SetParent(_opening, false);
                Vector3 ls = _opening.lossyScale;
                _lidHinge.localScale = new Vector3(1f / Mathf.Max(1e-4f, Mathf.Abs(ls.x)), 1f / Mathf.Max(1e-4f, Mathf.Abs(ls.y)), 1f / Mathf.Max(1e-4f, Mathf.Abs(ls.z)));
                float r = _openingRadius + 0.07f;                                   // петля — у заднего края дыры (в метрах)
                _lidHinge.localPosition = new Vector3(0f, 0.03f / Mathf.Max(1e-4f, Mathf.Abs(ls.y)), -r / Mathf.Max(1e-4f, Mathf.Abs(ls.z)));
                var v = new GameObject("Lid (auto)") { hideFlags = HideFlags.DontSave };
                _lidVis = v.transform;
                _lidVis.SetParent(_lidHinge, false);
                _lidVis.localPosition = new Vector3(0f, 0f, r);
                var filter = v.AddComponent<MeshFilter>();
                filter.sharedMesh = _lidMesh;
                if (_truck != null) _lidPressure = KvassPressureMesh.Bind(filter, _lidVis, true);
                MeshRenderer mr = v.AddComponent<MeshRenderer>();
                mr.sharedMaterial = _lidMat;
            }
            int kvassPressure = _truck != null ? _truck.KvassPressureStage : 0;
            bool burst = _truck != null && _truck.KvassBurstVisual;
            bool closed = LidOn && !burst;
            float swell = closed ? (kvassPressure == 2 ? 1f : kvassPressure == 1 ? .57f : 0f) : 0f;
            _kvassSwelling = Mathf.MoveTowards(_kvassSwelling, swell, Time.deltaTime * 6f);
            float flex = _kvassSwelling * (closed && kvassPressure == 2 ? 1f + .09f * Mathf.Sin(Time.time * 16f) : 1f);
            if (_lidPressure != null) _lidPressure.Apply(flex);
            else _lidVis.localScale = Vector3.one + new Vector3(.15f, .55f, .15f) * flex;
            float target = closed ? (_lidPressure == null ? -11f * _kvassSwelling : 0f) : -_lidOpenAngle;
            if (float.IsNaN(_lidAngle)) _lidAngle = target;
            _lidAngle = Mathf.MoveTowards(_lidAngle, target, Time.deltaTime * (burst ? 1450f : closed ? 260f : 420f));
            float p = _pressure.Value;
            float jig = LidOn && p > 0.45f ? Mathf.Abs(Mathf.Sin(Time.time * (14f + p * 18f))) * (p - 0.45f) * 10f : 0f;
            if (closed && kvassPressure == 2) jig += Mathf.Abs(Mathf.Sin(Time.time * 29f)) * 8.5f;
            _lidHinge.localRotation = Quaternion.Euler(_lidAngle - jig, 0f, 0f);
            ClientWhistle(LidOn ? p : 0f);
        }

        private AudioSource _whistle;
        private static AudioClip _clip;

        private void ClientWhistle(float p)
        {
            if (p < 0.4f) { if (_whistle != null && _whistle.isPlaying) _whistle.Stop(); return; }
            if (_whistle == null)
            {
                _whistle = _opening.gameObject.AddComponent<AudioSource>();
                _whistle.clip = WhistleClip();
                _whistle.loop = true; _whistle.spatialBlend = 1f;
                _whistle.minDistance = 2f; _whistle.maxDistance = 30f; _whistle.playOnAwake = false;
            }
            if (!_whistle.isPlaying) _whistle.Play();
            _whistle.volume = Mathf.Clamp01((p - 0.4f) * 1.6f) * 0.5f;
            _whistle.pitch = 0.8f + p * 0.9f + Mathf.Sin(Time.time * 7f) * 0.03f;
        }

        private static AudioClip WhistleClip()
        {
            if (_clip != null) return _clip;
            const int rate = 22050;
            var data = new float[rate];
            var rnd = new System.Random(7);
            for (int i = 0; i < rate; i++)
            {
                float t = i / (float)rate;
                data[i] = (Mathf.Sin(2f * Mathf.PI * 1760f * t) * 0.55f + Mathf.Sin(2f * Mathf.PI * 2640f * t) * 0.15f + ((float)rnd.NextDouble() * 2f - 1f) * 0.25f) * 0.6f;
            }
            _clip = AudioClip.Create("Kettle Whistle (auto)", rate, 1, rate, false);
            _clip.SetData(data, 0);
            return _clip;
        }

        private void Ring()
        {
            if (!_showRing || _opening == null) { if (_ring != null) _ring.enabled = false; return; }
            if (_ring == null)
            {
                var g = new GameObject("Opening Ring (auto)") { hideFlags = HideFlags.DontSave };
                g.transform.SetParent(_opening, false);
                _ring = g.AddComponent<LineRenderer>();
                _ring.loop = true; _ring.useWorldSpace = false; _ring.positionCount = 32;
                _ring.widthMultiplier = 0.035f;
                Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
                if (sh == null) sh = Shader.Find("Sprites/Default");
                var m = new Material(sh);
                Color c = new Color(1f, 0.85f, 0.2f, 1f);
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
                m.color = c;
                _ring.sharedMaterial = m;
                _ring.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                float r = _openingRadius / Mathf.Max(1e-4f, _opening.lossyScale.x);
                for (int i = 0; i < 32; i++) { float a = i / 32f * Mathf.PI * 2f; _ring.SetPosition(i, new Vector3(Mathf.Cos(a) * r, 0.02f, Mathf.Sin(a) * r)); }
            }
            _ring.enabled = !LidOn;
        }

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint || _cw == null) return;
            float f = Mathf.Max(_foam.Value, _pressure.Value > 0.3f ? _pressure.Value : 0f);
            if (f < 0.3f) return;
            Camera cam = Camera.main;
            if (cam == null) return;
            Vector3 w = OpeningPoint + Vector3.up * 0.9f;
            if ((w - cam.transform.position).sqrMagnitude > 14f * 14f) return;
            Vector3 sp = cam.WorldToScreenPoint(w);
            if (sp.z <= 0f) return;
            int bars = Mathf.Clamp(Mathf.RoundToInt(f * 10f), 0, 12);
            bool lid = LidOn && _pressure.Value > 0.3f;
            string text = (lid ? (_pressure.Value >= 0.8f ? "<color=#FF6A6A>ДАВЛЕНИЕ! крышку сорвёт — убавь огонь!</color>  " : "Давление под крышкой  ")
                               : f >= 1f ? "<color=#FF6A6A>ПЕНА УБЕГАЕТ — убавь огонь!</color>  " : f >= 0.7f ? "Пена у края — убавь огонь  " : "Пена  ")
                          + new string('▓', Mathf.Min(bars, 10)) + new string('░', Mathf.Max(0, 10 - bars));
            if (_style == null) _style = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.MiddleCenter, fontSize = 14, richText = true };
            Vector2 size = _style.CalcSize(new GUIContent(text));
            GUI.Box(new Rect(sp.x - size.x * 0.5f - 4f, Screen.height - sp.y - size.y, size.x + 8f, size.y + 4f), text, _style);
        }

#if UNITY_EDITOR
        public void EditorSetOpening(Transform t, float radius) { _opening = t; _openingRadius = radius; UnityEditor.EditorUtility.SetDirty(this); }
        public void EditorSetLid(Mesh m, Material mat) { _lidMesh = m; _lidMat = mat; UnityEditor.EditorUtility.SetDirty(this); }
#endif

        private void OnDestroy()
        {
            if (_ring != null) Destroy(_ring.gameObject);
            if (_lidHinge != null) Destroy(_lidHinge.gameObject);
            if (_blob != null) Destroy(_blob.gameObject);
            if (_blobMat != null) Destroy(_blobMat);
        }
    }
}
