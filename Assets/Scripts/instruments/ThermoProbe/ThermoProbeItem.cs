using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food.Tools
{
    /// <summary>
    /// v38. ТЕРМОЩУП: в правой лапе — щуп с иглой, в левой — коробочка с цифрами, между ними провод.
    ///
    ///   F — взять. ЛКМ ЗАЖАТЬ, глядя на котлету / сковороду / кастрюлю / кусок — игла втыкается туда,
    ///   цифры на экране ползут к настоящей температуре (как у живого термометра, ~1 с), устоялись — галочка.
    ///   Отпустил — игла вынулась, цифры медленно остывают. G — положить.
    ///
    ///   Что меряет: котлета — середину (CutletPatty.CoreC, готова с 71 °C); v171: шашлык на шампуре — середину мяса
    ///   (ShashlikSkewer.CoreC, готов 72–90 °C) и сколько сторон с корочкой; тара с CookwareHeat — содержимое
    ///   (масло в сковороде, вода в кастрюле); кусок в таре — тару; остальное — комнатные 20 °C.
    ///   Цвет экрана: синий — холодное, жёлтый — тёплое (меньше 71), зелёный — готово (71–85), красный — перегрето.
    ///
    /// Модель собирает меню CatCooks → Котлеты → 9 (Probe, Tip, Display, Digits заполняются само).
    /// Требует: NetworkObject, NetworkTransform (Client Authoritative), Rigidbody, коллайдер.
    /// </summary>
    [DefaultExecutionOrder(10000)]                      // поза частей — после того, как рука поставила предмет
    public sealed class ThermoProbeItem : PickupItem
    {
        [Header("Части модели (меню Котлеты → 9)")]
        [SerializeField] private Transform _probe;
        [SerializeField] private Transform _tip;
        [SerializeField] private Transform _display;
        [SerializeField] private TextMesh _digits;
        [SerializeField] private Renderer _screen;
        [SerializeField] private Material _cableMat;

        [Header("Щуп")]
        [Tooltip("Дальше этого (м от лапы) не дотянуться — игла тычется в воздух")]
        [SerializeField] private float _reach = 2.6f;
        [Tooltip("На сколько игла входит внутрь, м")]
        [SerializeField] private float _depth = 0.06f;
        [Tooltip("Цифры догоняют настоящую температуру за столько секунд (инерция термометра)")]
        [Range(0.1f, 5f)][SerializeField] private float _lag = 0.9f;
        [SerializeField] private bool _hud = true;
        [SerializeField] private bool _log = true;

        // сеть: тычем ли, куда, что показывает
        private readonly SyncVar<bool> _poking = new SyncVar<bool>(false);
        private readonly SyncVar<Vector3> _pokeAt = new SyncVar<Vector3>(Vector3.zero);
        private readonly SyncVar<short> _readC10 = new SyncVar<short>(200);
        private readonly SyncVar<byte> _what = new SyncVar<byte>(0);     // 0 воздух, 1 котлета, 2 тара, 3 кусок

        private Vector3 _probeLocalPos, _displayLocalPos;
        private Quaternion _probeLocalRot, _displayLocalRot;
        private bool _restCached;
        private float _pokeBlend;
        private float _shown = 20f;
        private LineRenderer _cable;
        private MaterialPropertyBlock _mpb;
        private Vector3 _sentAt;
        private float _sendAt, _readAt;
        private bool _lmbWas;
        private string _whatName = "";
        private readonly SyncVar<string> _whatNet = new SyncVar<string>("");

        public override bool CapturesMouse => true;          // в лапах ЛКМ — тыкать, а не бросать

        protected override void Awake()
        {
            base.Awake();
            _canPickup = true;
            CacheRest();
        }

        private void CacheRest()
        {
            if (_restCached) return;
            if (_probe != null) { _probeLocalPos = _probe.localPosition; _probeLocalRot = _probe.localRotation; }
            if (_display != null) { _displayLocalPos = _display.localPosition; _displayLocalRot = _display.localRotation; }
            _restCached = true;
        }

        // ───────────────────────── ВВОД (у того, кто держит) ─────────────────────────

        private void Update()
        {
            if (base.IsOwner && base.IsClientInitialized && IsHeldByMe()) OwnerInput();
            else _lmbWas = false;                                           // выпустил из лап — сервер сам вынул иглу (ServerOnDrop)
            if (base.IsServerInitialized) ServerRead();
            UpdateDigits();
        }

        private bool IsHeldByMe() => CCHands.HeldByLocal(this);

        private void OwnerInput()
        {
            bool lmb = Input.GetMouseButton(0) && !UiModal.AnyOpen;
            Camera cam = Camera.main;
            if (cam == null) return;
            Vector3 at = cam.transform.position + cam.transform.forward * _reach;
            float hitD = float.MaxValue;
            if (Physics.Raycast(cam.transform.position, cam.transform.forward, out RaycastHit h, _reach + 1f, ~0, QueryTriggerInteraction.Ignore)
                && !h.transform.IsChildOf(transform))
            { at = h.point; hitD = h.distance; }
            // v171: мясо на шампуре — без коллайдеров; луч проходит рядом с куском — игла в кусок
            if (ShashlikSkewer.RayHitMeat(cam.transform.position, cam.transform.forward, Mathf.Min(hitD, _reach + 1f), out Vector3 meatAt)) at = meatAt;
            if (lmb != _lmbWas)
            {
                _lmbWas = lmb;
                _sentAt = at; _sendAt = Time.time + 0.1f;
                CmdPoke(lmb, at);
                return;
            }
            if (lmb && Time.time >= _sendAt && (at - _sentAt).sqrMagnitude > 0.0025f)
            {
                _sentAt = at; _sendAt = Time.time + 0.1f;
                CmdPoke(true, at);
            }
        }

        [ServerRpc(RequireOwnership = true)]
        private void CmdPoke(bool on, Vector3 at)
        {
            if (on && (at - transform.position).sqrMagnitude > (_reach + 2f) * (_reach + 2f)) at = transform.position + transform.forward * _reach;
            _poking.Value = on;
            if (on) _pokeAt.Value = at;
            _readAt = 0f;
        }

        public override void ServerOnDrop(PlayerHand hand, Vector3 tossDirection, float force = 0f)
        {
            _poking.Value = false;
            base.ServerOnDrop(hand, tossDirection, force);
        }

        // ───────────────────────── СЕРВЕР: ЧТО ПОД ИГЛОЙ ─────────────────────────

        private void ServerRead()
        {
            if (!_poking.Value || Time.time < _readAt) return;
            _readAt = Time.time + 0.15f;
            Vector3 p = _pokeAt.Value;
            float t = 20f; byte what = 0; string name = "воздух";

            // v171: шашлык на шампуре (на раме или в руке) — середина мяса
            ShashlikSkewer sk = ShashlikSkewer.ProbeAt(p);
            if (sk != null) { t = sk.CoreC; what = 4; name = sk.ProbeLabel(); }

            // котлета — середина
            CutletPatty best = null; float bd = float.MaxValue;
            if (sk == null)
            foreach (CutletPatty cp in Object.FindObjectsByType<CutletPatty>(FindObjectsSortMode.None))
            {
                if (cp == null) continue;
                Collider c = cp.GetComponent<Collider>();
                Bounds b = c != null ? c.bounds : new Bounds(cp.transform.position, Vector3.one * 0.3f);
                b.Expand(0.12f);
                if (!b.Contains(p)) continue;
                float d = (b.center - p).sqrMagnitude;
                if (d < bd) { bd = d; best = cp; }
            }
            if (best != null) { t = best.CoreC; what = 1; name = "котлета"; }
            else if (sk == null)
            {
                // тара: то, что внутри
                Cookware cwBest = null; float cd = float.MaxValue;
                foreach (Cookware cw in Cookware.All)
                {
                    if (cw == null) continue;
                    Collider iv = cw.InsideVolume != null ? cw.InsideVolume : cw.GetComponent<Collider>();
                    if (iv == null) continue;
                    Bounds b = iv.bounds; b.Expand(new Vector3(0.05f, 0.15f, 0.05f));
                    if (!b.Contains(p)) continue;
                    float d = (b.center - p).sqrMagnitude;
                    if (d < cd) { cd = d; cwBest = cw; }
                }
                if (cwBest != null)
                {
                    CookwareHeat heat = cwBest.GetComponent<CookwareHeat>();
                    t = heat != null ? heat.TemperatureC : 20f;
                    what = 2; name = cwBest.Def != null ? cwBest.Def.Title : cwBest.name;
                    if (cwBest.TotalCount <= 0) name += " (пустая)";
                }
                else
                {
                    Collider[] near = Physics.OverlapSphere(p, 0.12f, ~0, QueryTriggerInteraction.Ignore);
                    foreach (Collider c in near)
                    {
                        FoodPiece fp = c.GetComponentInParent<FoodPiece>();
                        if (fp == null || fp.IsHeld) continue;
                        t = 20f; what = 3; name = fp.Def != null ? fp.Def.Title : fp.name;
                        break;
                    }
                }
            }
            short v = (short)Mathf.RoundToInt(t * 10f);
            if (v != _readC10.Value) _readC10.Value = v;
            if (what != _what.Value) _what.Value = what;
            if (name != _whatNet.Value)
            {
                _whatNet.Value = name;
                if (_log) Debug.Log($"[Термощуп] игла в «{name}»: {t:0.0} °C", this);
            }
        }

        // ───────────────────────── ВИД ─────────────────────────

        private void UpdateDigits()
        {
            float target = _poking.Value ? _readC10.Value / 10f : 20f;
            float lag = _poking.Value ? _lag : _lag * 4f;                      // вынул — остывает медленно
            _shown = Mathf.Lerp(_shown, target, 1f - Mathf.Exp(-Time.deltaTime / Mathf.Max(0.05f, lag)));
            bool stable = _poking.Value && Mathf.Abs(_shown - target) < 0.4f;
            if (_digits != null)
            {
                string s = _shown.ToString("0.0") + "°";
                if (stable) s += "\n✔";
                else if (_poking.Value) s += "\n…";
                else s += "\n ";
                if (_digits.text != s) _digits.text = s;
            }
            if (_screen != null)
            {
                Color c = ScreenColor(_shown);
                if (_mpb == null) _mpb = new MaterialPropertyBlock();
                _screen.GetPropertyBlock(_mpb);
                _mpb.SetColor("_BaseColor", c); _mpb.SetColor("_Color", c);
                _screen.SetPropertyBlock(_mpb);
            }
        }

        /// <summary>Подсветка экрана: синяя — холодное, жёлтая — тёплое, зелёная — котлета готова, красная — перегрето.</summary>
        private Color ScreenColor(float t)
        {
            if (_what.Value == 4)                                               // v171: шашлык — готов 72–90 °C
            {
                if (t < 50f) return new Color(0.55f, 0.72f, 0.95f);
                if (t < ShashlikSkewer.CoreDoneC) return new Color(0.98f, 0.86f, 0.45f);
                if (t <= ShashlikSkewer.CoreDryC) return new Color(0.55f, 0.95f, 0.5f);
                return new Color(1f, 0.5f, 0.4f);
            }
            if (_what.Value != 1) return new Color(0.62f, 0.74f, 0.62f);       // не котлета — обычная зеленоватая подсветка
            if (t < 50f) return new Color(0.55f, 0.72f, 0.95f);
            if (t < CutletPatty.CoreDoneC) return new Color(0.98f, 0.86f, 0.45f);
            if (t < CutletPatty.CoreDryC - 7f) return new Color(0.55f, 0.95f, 0.5f);
            return new Color(1f, 0.5f, 0.4f);
        }

        private void LateUpdate()
        {
            CacheRest();
            float want = _poking.Value ? 1f : 0f;
            _pokeBlend = Mathf.MoveTowards(_pokeBlend, want, Time.deltaTime * 7f);
            if (_probe != null)
            {
                Vector3 restPos = transform.TransformPoint(_probeLocalPos);
                Quaternion restRot = transform.rotation * _probeLocalRot;
                if (_pokeBlend > 0.001f)
                {
                    Vector3 from = restPos;
                    Vector3 at = _pokeAt.Value;
                    Vector3 dir = at - from;
                    if (dir.sqrMagnitude < 1e-4f) dir = transform.forward;
                    float len = dir.magnitude;
                    dir /= len;
                    if (len > _reach) at = from + dir * _reach;
                    Quaternion rot = Quaternion.LookRotation(dir, transform.up);
                    float needle = _tip != null ? Mathf.Abs(_probe.InverseTransformPoint(_tip.position).z) * _probe.lossyScale.z : 0.3f;
                    Vector3 pos = at + dir * _depth - rot * Vector3.forward * needle;
                    _probe.SetPositionAndRotation(Vector3.Lerp(restPos, pos, _pokeBlend), Quaternion.Slerp(restRot, rot, _pokeBlend));
                }
                else _probe.SetPositionAndRotation(restPos, restRot);
            }
            UpdateCable();
        }

        /// <summary>Провод от коробочки к ручке щупа — провисает дугой.</summary>
        private void UpdateCable()
        {
            if (_probe == null || _display == null) return;
            if (_cable == null)
            {
                var go = new GameObject("Cable (auto)") { hideFlags = HideFlags.DontSave };
                go.transform.SetParent(transform, false);
                _cable = go.AddComponent<LineRenderer>();
                _cable.useWorldSpace = true;
                _cable.positionCount = 14;
                float w = 0.012f * Mathf.Max(0.25f, MeatCutSettings.WorldScale) / 4f;
                _cable.startWidth = w; _cable.endWidth = w;
                _cable.numCapVertices = 2;
                _cable.sharedMaterial = _cableMat != null ? _cableMat : new Material(Shader.Find("Sprites/Default")) { color = new Color(0.1f, 0.1f, 0.1f) };
                _cable.startColor = _cable.endColor = new Color(0.12f, 0.12f, 0.12f);
            }
            Bounds db = new Bounds(_display.position, Vector3.zero);
            Renderer dr = _display.GetComponentInChildren<Renderer>();
            if (dr != null) db = dr.bounds;
            Vector3 a = new Vector3(db.center.x, db.min.y, db.center.z);
            Vector3 b = _probe.position;
            float sag = Mathf.Max(0.08f, Vector3.Distance(a, b) * 0.35f);
            for (int i = 0; i < 14; i++)
            {
                float k = i / 13f;
                Vector3 p = Vector3.Lerp(a, b, k) + Vector3.down * (Mathf.Sin(k * Mathf.PI) * sag);
                _cable.SetPosition(i, p);
            }
        }

        private static GUIStyle _style;

        private void OnGUI()
        {
            if (!_hud || Event.current.type != EventType.Repaint || !base.IsOwner || !IsHeldByMe()) return;
            if (_style == null) { _style = new GUIStyle(GUI.skin.label) { fontSize = 17, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, richText = true }; }
            string t = _poking.Value
                ? $"{_whatNet.Value}: <color=#{ColorUtility.ToHtmlStringRGB(ScreenColor(_shown))}>{_shown:0.0} °C</color>" + (Mathf.Abs(_shown - _readC10.Value / 10f) < 0.4f ? "  ✔" : "  …") +
                  (_what.Value == 4 ? (_shown < ShashlikSkewer.CoreDoneC ? "  <size=13>— ещё жарить (готов 72–90)</size>" : _shown <= ShashlikSkewer.CoreDryC ? "  <size=13>— внутри готов, снимай</size>" : "  <size=13>— пересушен</size>") : "")
                : "<size=14>Термощуп: ЛКМ зажать — воткнуть в котлету / сковороду / шашлык на шампуре</size>";
            GUI.Label(new Rect(Screen.width * 0.5f - 250f, Screen.height * 0.5f + 40f, 500f, 30f), t, _style);
        }

#if UNITY_EDITOR
        public void EditorBind(Transform probe, Transform tip, Transform display, TextMesh digits, Renderer screen, Material cable)
        {
            _probe = probe; _tip = tip; _display = display; _digits = digits; _screen = screen; _cableMat = cable;
        }
#endif
    }
}
