using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;
using KR = CatCooks.Food.CookRecipeBook.Kroshka;

namespace CatCooks.Food
{
    /// <summary>
    /// v179: КРОШКА-КАРТОШКА — НАДРЕЗ СВЕРХУ (шаг 4). Компонент на префабе целой картошки (рядом с Food Piece и Food Sliceable).
    ///
    ///   • Пока картошка сырая/мытая — пила режет её как раньше, кружками (Food Sliceable).
    ///   • ПЕЧЁНАЯ картошка (Запечённое, Недоготовлено, Сгорело) — пила НЕ режет кружками, а делает НАДРЕЗ сверху вдоль:
    ///     каждый штрих ножовки (или Notch Seconds работы пилы-зоны) углубляет надрез на Notch Step.
    ///     Глубина CutMin..CutMax (50–80 % клубня) — «надрезана» (можно раскрывать, шаг 5).
    ///     Меньше — «мелко», дорежь. Глубже CutMax — НАСКВОЗЬ: «Картошка развалилась» (ошибка повара, потолок 3★).
    ///   • Взгляд на печёную картошку — шкала глубины надреза (зелёная зона — отпусти пилу).
    ///   • Вид: тёмная щель сверху вдоль картошки, глубже — шире; насквозь — широкий разлом.
    /// Состояние — SyncVar (глубина, стадия): видят все и опоздавшие. Логика — на сервере.
    /// </summary>
    public sealed class KroshkaPotato : NetworkBehaviour
    {
        /// <summary>Стадия картошки после печи.</summary>
        public const byte Whole = 0, Shallow = 1, Notched = 2, Broken = 3;

        [SerializeField] private bool _log = true;

        private readonly SyncVar<byte> _depth = new SyncVar<byte>(0);          // глубина × 200
        private readonly SyncVar<byte> _stage = new SyncVar<byte>(Whole);

        private FoodPiece _food;
        private Vector3 _lc, _le;                // габарит модели в осях корня: центр и полуразмеры
        private bool _alongX;                    // длинная сторона — X (иначе Z)
        private bool _measured;
        private Transform _slit;
        private Renderer _slitR;
        private MaterialPropertyBlock _mpb;
        private byte _shownDepth = 255, _shownStage = 255;
        private float _acc;

        private static KroshkaPotato s_aim;
        private static int s_frame = -1;
        private static float s_aimAt;
        private static GUIStyle s_style;

        public float Depth01 => _depth.Value / 200f;
        public byte Stage => _stage.Value;
        public bool IsNotched => _stage.Value == Notched;
        public bool IsBroken => _stage.Value == Broken;

        /// <summary>Пила режет НАДРЕЗ (а не кружки): картошка печёная.</summary>
        public bool WantsCut
        {
            get
            {
                if (_food == null || _food.IsConsumed) return false;
                FoodState s = _food.State;
                return s == FoodState.Baked || s == FoodState.Undercooked || s == FoodState.Burnt || s == FoodState.Overcooked;
            }
        }

        /// <summary>Ещё можно резать (насквозь — уже нечего).</summary>
        public bool CanNotch => WantsCut && _stage.Value != Broken;
        public float SecondsPerStep => KR.NotchSeconds;
        public string CutLabel => $"надрез {Depth01 * 100f:0}% (нужно {KR.CutMin * 100f:0}–{KR.CutMax * 100f:0}%)";

        private void Awake()
        {
            _food = GetComponent<FoodPiece>();
            Measure();
        }

        public override void OnStartNetwork()
        {
            base.OnStartNetwork();
            RefreshLook();
        }

        // ───────────────────────── сервер: надрез ─────────────────────────

        /// <summary>Один штрих пилы. Сервер.</summary>
        [Server]
        public void ServerNotchStep()
        {
            if (!CanNotch) return;
            float d = Mathf.Min(1.27f, Depth01 + KR.NotchStep);
            _depth.Value = (byte)Mathf.RoundToInt(d * 200f);
            byte was = _stage.Value;
            byte now = d > KR.CutMax ? Broken : d >= KR.CutMin ? Notched : Shallow;
            if (now != was)
            {
                _stage.Value = now;
                if (_log)
                    Debug.Log(now == Broken ? $"[Крошка-картошка] ✖ прорезал НАСКВОЗЬ ({d * 100f:0}%) — «{KR.Broken}» (развалилась на половинки)"
                            : now == Notched ? $"[Крошка-картошка] ✔ надрезана на {d * 100f:0}% — хватит, отпусти пилу (дальше — насквозь)"
                            : $"[Крошка-картошка] надрез {d * 100f:0}% — мелко, ещё", this);
            }
            RefreshLook();
        }

        /// <summary>Работа пилы-зоны (FoodTool): секунды → штрихи. Сервер.</summary>
        [Server]
        public void ServerNotchWork(float seconds)
        {
            _acc += seconds;
            while (_acc >= KR.NotchSeconds && CanNotch)
            {
                _acc -= KR.NotchSeconds;
                ServerNotchStep();
            }
        }

        public void ServerStopWork() => _acc = 0f;

        /// <summary>Где пилить: верх картошки посередине.</summary>
        public Vector3 CutPoint() => transform.TransformPoint(_lc + Vector3.up * _le.y);

        // ───────────────────────── вид: щель сверху ─────────────────────────

        private void Measure()
        {
            Vector3 mn = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue), mx = -mn;
            bool any = false;
            foreach (MeshFilter mf in GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf == null || mf.sharedMesh == null || mf.transform == _slit) continue;
                Bounds b = mf.sharedMesh.bounds;
                for (int k = 0; k < 8; k++)
                {
                    Vector3 p = b.center + Vector3.Scale(b.extents, new Vector3((k & 1) == 0 ? -1f : 1f, (k & 2) == 0 ? -1f : 1f, (k & 4) == 0 ? -1f : 1f));
                    Vector3 l = transform.InverseTransformPoint(mf.transform.TransformPoint(p));
                    mn = Vector3.Min(mn, l); mx = Vector3.Max(mx, l);
                }
                any = true;
            }
            if (!any) { _lc = Vector3.zero; _le = new Vector3(0.04f, 0.035f, 0.06f); }
            else { _lc = (mn + mx) * 0.5f; _le = (mx - mn) * 0.5f; }
            _alongX = _le.x > _le.z;
            _measured = true;
        }

        private void Update()
        {
            if (_shownDepth != _depth.Value || _shownStage != _stage.Value) RefreshLook();
            if (base.IsClientInitialized) AimOnce();
        }

        private void RefreshLook()
        {
            _shownDepth = _depth.Value; _shownStage = _stage.Value;
            float d = Depth01;
            if (d <= 0.001f) { if (_slit != null) _slit.gameObject.SetActive(false); return; }
            if (!_measured) Measure();
            if (_slit == null)
            {
                GameObject g = GameObject.CreatePrimitive(PrimitiveType.Cube);
                g.name = "Надрез";
                Collider c = g.GetComponent<Collider>();
                if (c != null) Destroy(c);
                g.layer = gameObject.layer;
                g.transform.SetParent(transform, false);
                _slit = g.transform;
                _slitR = g.GetComponent<Renderer>();
                Renderer body = null;
                foreach (Renderer r in GetComponentsInChildren<Renderer>())
                    if (r != null && r != _slitR) { body = r; break; }
                if (body != null && body.sharedMaterial != null) _slitR.sharedMaterial = body.sharedMaterial;
                _mpb = new MaterialPropertyBlock();
                _mpb.SetColor("_BaseColor", new Color(0.16f, 0.10f, 0.06f));
                _mpb.SetColor("_Color", new Color(0.16f, 0.10f, 0.06f));
                _slitR.SetPropertyBlock(_mpb);
            }
            _slit.gameObject.SetActive(true);
            bool broken = _stage.Value == Broken;
            float len = (_alongX ? _le.x : _le.z) * 2f * (broken ? 0.95f : 0.72f);
            float across = (_alongX ? _le.z : _le.x) * 2f;
            float wid = broken ? across * 0.38f : across * Mathf.Lerp(0.05f, 0.16f, Mathf.Clamp01(d));
            float h = _le.y * 2f * Mathf.Clamp01(broken ? 1.02f : d);
            _slit.localPosition = new Vector3(_lc.x, _lc.y + _le.y - h * 0.5f + _le.y * 0.04f, _lc.z);
            _slit.localRotation = Quaternion.identity;
            _slit.localScale = _alongX ? new Vector3(len, h, wid) : new Vector3(wid, h, len);
        }

        // ───────────────────────── шкала надреза у себя ─────────────────────────

        /// <summary>Один луч на кадр на всех картошек: на какую смотрит игрок.</summary>
        private static void AimOnce()
        {
            if (s_frame == Time.frameCount || Time.time < s_aimAt) return;
            s_frame = Time.frameCount;
            s_aimAt = Time.time + 0.12f;
            s_aim = null;
            Camera cam = Camera.main;
            if (cam == null) return;
            if (Physics.Raycast(cam.transform.position, cam.transform.forward, out RaycastHit hit, 4f, ~0, QueryTriggerInteraction.Ignore))
                s_aim = hit.collider != null ? hit.collider.GetComponentInParent<KroshkaPotato>() : null;
        }

        private void OnGUI()
        {
            if (s_aim != this || Event.current.type != EventType.Repaint) return;
            if (!WantsCut && Depth01 <= 0f) return;
            if (s_style == null) s_style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 15, fontStyle = FontStyle.Bold };
            float d = Depth01;
            float cx = Screen.width * 0.5f, y = Screen.height * 0.66f;
            const float W = 360f, H = 14f;
            string title = _stage.Value == Broken ? $"✖ прорезал насквозь — «{KR.Broken}»"
                         : _stage.Value == Notched ? "✔ надрезана — ОТПУСТИ пилу (дальше насквозь)"
                         : d > 0f ? "надрез мелкий — ещё штрих пилой"
                         : "печёная картошка: пилой сверху вдоль — надрез (не насквозь!)";
            Label(new Rect(cx - 400f, y, 800f, 22f), title, _stage.Value == Notched ? new Color(0.7f, 1f, 0.6f) : _stage.Value == Broken ? new Color(1f, 0.55f, 0.5f) : Color.white);
            const float Max = 1.1f;                                               // шкала до 110 %
            Rect bar = new Rect(cx - W * 0.5f, y + 24f, W, H);
            Color old = GUI.color;
            Fill(new Rect(bar.x - 2f, bar.y - 2f, W + 4f, H + 4f), new Color(0f, 0f, 0f, 0.65f));
            Fill(new Rect(bar.x, bar.y, W * KR.CutMin / Max, H), new Color(0.55f, 0.5f, 0.42f));
            Fill(new Rect(bar.x + W * KR.CutMin / Max, bar.y, W * (KR.CutMax - KR.CutMin) / Max, H), new Color(0.45f, 0.8f, 0.3f));
            Fill(new Rect(bar.x + W * KR.CutMax / Max, bar.y, W * (1f - KR.CutMax / Max), H), new Color(0.8f, 0.2f, 0.15f));
            Fill(new Rect(bar.x + W * Mathf.Clamp01(d / Max) - 2f, bar.y - 4f, 4f, H + 8f), Color.white);
            GUI.color = old;
            Label(new Rect(cx - 400f, bar.y + H + 3f, 800f, 20f), $"глубина {d * 100f:0}% · нужно {KR.CutMin * 100f:0}–{KR.CutMax * 100f:0}%", Color.white);
        }

        private static void Fill(Rect r, Color c) { GUI.color = c; GUI.DrawTexture(r, Texture2D.whiteTexture); }

        private static void Label(Rect r, string text, Color c)
        {
            Color old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.7f);
            GUI.Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), text, s_style);
            GUI.color = c;
            GUI.Label(r, text, s_style);
            GUI.color = old;
        }
    }
}
