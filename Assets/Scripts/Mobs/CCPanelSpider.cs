using System.Collections.Generic;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

/// <summary>
/// v192: МИЛЫЙ ПАУК-ЭЛЕКТРИК НА ЩИТКЕ (в маленькой жёлтой каске, с большими глазками и перекуром!).
///
///  • Живёт на лицевой стороне существующего электрощитка (Панель приборов / CCPowerPanel) среди паутины;
///  • Ползает 8 лапками по щитку (CrawlPanel), отдыхает на паутине (IdleOnWeb),
///    спускается на белой нитке паутины вниз и подтягивается обратно (DangleSilk);
///  • Периодически устраивает ПЕРЕКУР (SmokeBreak): достаёт маленькую сигаретку в переднюю правую лапку,
///    подносит ко рту, затягивается (огонёк светится ярче!) и выпускает мягкие облачка дыма вверх!
///  • Точка расширения на будущее: ServerTriggerJumpScare(Transform player) при открытии щитка.
/// </summary>
public sealed class CCPanelSpider : NetworkBehaviour
{
    public enum SpiderState : byte { IdleOnWeb = 0, CrawlPanel = 1, DangleSilk = 2, SmokeBreak = 3 }

    public static readonly List<CCPanelSpider> All = new();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        All.Clear();
    }

    [Header("Привязка к щитку")]
    [Tooltip("Панель щитка (если пусто — найдёт CCPowerPanel автоматически)")]
    public Transform panelAnchor;
    [Tooltip("Локальная зона ползания по лицевой стороне (ширина по right, высота по up), м")]
    public Vector2 panelHalfSize = new Vector2(0.48f, 0.36f);
    [Tooltip("Отступ от центра панели по её forward (чтобы сидел строго снаружи обшивки), м")]
    public float frontOffset = 0.09f;
    [Tooltip("Скорость ползания по щитку, м/с")]
    public float crawlSpeed = 0.34f;
    [Tooltip("Макс. длина спуска на паутинке, м")]
    public float dangleLength = 0.60f;

    private readonly SyncVar<byte> _state = new(0);
    public SpiderState State => (SpiderState)_state.Value;

    // ───── сервер ─────
    private Vector3 _panelOrigin, _panelNormal, _panelRight, _panelUp;
    private Vector2 _uv, _uvGoal;
    private float _stateUntil;
    private float _dangleT0, _dangleDur;
    private Vector3 _dangleTop;
    private bool _didFirstSmoke;

    // ───── визуал (у всех) ─────
    private Transform _model, _body, _helmet, _cig, _cigTip;
    private readonly Transform[] _legsL = new Transform[4];
    private readonly Transform[] _legsR = new Transform[4];
    private readonly Quaternion[] _restL = new Quaternion[4];
    private readonly Quaternion[] _restR = new Quaternion[4];
    private LineRenderer _silk;
    private ParticleSystem _smoke;
    private Vector3 _lastPos;
    private float _gaitPhase, _stateT, _nextPuffAt;
    private SpiderState _shownState;

    private void Awake()
    {
        _model = transform.Find("Model");
        if (_model != null)
        {
            _body = _model.Find("Body");
            _helmet = Deep(_model, "Helmet");
            _cig = Deep(_model, "Cigarette");
            _cigTip = Deep(_model, "CigTip");
            for (int i = 0; i < 4; i++)
            {
                _legsL[i] = Deep(_model, "LegL" + i);
                _legsR[i] = Deep(_model, "LegR" + i);
                if (_legsL[i] != null) _restL[i] = _legsL[i].localRotation;
                if (_legsR[i] != null) _restR[i] = _legsR[i].localRotation;
            }
        }
        _silk = GetComponentInChildren<LineRenderer>(true);
        if (_silk != null) _silk.enabled = false;
        _smoke = GetComponentInChildren<ParticleSystem>(true);
        if (_cig != null) _cig.gameObject.SetActive(false);
        _lastPos = transform.position;
    }

    private static Transform Deep(Transform root, string name)
    {
        if (root == null) return null;
        if (root.name == name) return root;
        for (int i = 0; i < root.childCount; i++)
        {
            Transform r = Deep(root.GetChild(i), name);
            if (r != null) return r;
        }
        return null;
    }

    private void OnEnable()
    {
        if (!All.Contains(this)) All.Add(this);
    }

    private void OnDisable()
    {
        All.Remove(this);
    }

    public override void OnStartServer()
    {
        base.OnStartServer();
        ResolvePanelFrame();
        _uv = new Vector2(panelHalfSize.x * 0.45f, panelHalfSize.y * 0.48f);
        _uvGoal = _uv;
        PlaceOnPanel(_uv, Vector2.up);
        _didFirstSmoke = false;
        Set(SpiderState.IdleOnWeb, 2.5f);
    }

    private void ResolvePanelFrame()
    {
        if (panelAnchor == null)
        {
            var pp = Object.FindFirstObjectByType<CatCooks.SiteTools.CCPowerPanel>(FindObjectsInactive.Include);
            if (pp != null)
            {
                Transform meter = pp.transform.Find("Панель приборов");
                panelAnchor = meter != null ? meter : pp.transform;
            }
        }

        if (panelAnchor != null)
        {
            _panelNormal = panelAnchor.forward.normalized;
            _panelUp = Vector3.up;
            _panelRight = Vector3.Cross(_panelUp, _panelNormal).normalized;
            if (_panelRight.sqrMagnitude < 0.01f) _panelRight = panelAnchor.right;
            _panelOrigin = panelAnchor.position + _panelNormal * frontOffset;
        }
        else
        {
            _panelOrigin = transform.position;
            _panelNormal = transform.up;
            _panelUp = Vector3.up;
            _panelRight = transform.right;
        }
    }

    private void Set(SpiderState s, float seconds)
    {
        _state.Value = (byte)s;
        _stateUntil = Time.time + seconds;
    }

    private void Update()
    {
        if (IsServerInitialized) ServerTick(Time.deltaTime);
        if (IsClientInitialized || IsServerInitialized) Animate(Time.deltaTime);
    }

    private void ServerTick(float dt)
    {
        switch (State)
        {
            case SpiderState.IdleOnWeb:
                if (Time.time >= _stateUntil)
                {
                    // Первый перекур быстро, чтобы сразу поймать паучка-электрика с сигареткой!
                    if (!_didFirstSmoke)
                    {
                        _didFirstSmoke = true;
                        PlaceOnPanel(_uv, Vector2.up);
                        Set(SpiderState.SmokeBreak, 6.2f);
                        break;
                    }

                    float r = Random.value;
                    if (r < 0.36f)
                    {
                        PlaceOnPanel(_uv, Vector2.up);
                        Set(SpiderState.SmokeBreak, Random.Range(5.5f, 7.8f));
                    }
                    else if (r < 0.60f)
                    {
                        _dangleTop = SurfacePos(_uv) + _panelNormal * 0.14f;
                        _dangleT0 = Time.time;
                        _dangleDur = Random.Range(4.0f, 6.2f);
                        Set(SpiderState.DangleSilk, _dangleDur);
                    }
                    else
                    {
                        _uvGoal = new Vector2(
                            Random.Range(-panelHalfSize.x, panelHalfSize.x),
                            Random.Range(-panelHalfSize.y, panelHalfSize.y));
                        Set(SpiderState.CrawlPanel, 7f);
                    }
                }
                break;

            case SpiderState.CrawlPanel:
            {
                Vector2 delta = _uvGoal - _uv;
                float dist = delta.magnitude;
                if (dist < 0.03f || Time.time >= _stateUntil)
                {
                    Set(SpiderState.IdleOnWeb, Random.Range(1.8f, 3.8f));
                    break;
                }
                Vector2 dir = delta / dist;
                _uv += dir * Mathf.Min(dist, crawlSpeed * dt);
                PlaceOnPanel(_uv, dir);
                break;
            }

            case SpiderState.DangleSilk:
            {
                float t = Mathf.Clamp01((Time.time - _dangleT0) / Mathf.Max(0.5f, _dangleDur));
                float depth01 = t < 0.35f ? Mathf.SmoothStep(0f, 1f, t / 0.35f)
                              : t < 0.65f ? 1f
                              : Mathf.SmoothStep(1f, 0f, (t - 0.65f) / 0.35f);
                float sway = Mathf.Sin(Time.time * 2.6f) * 0.045f * depth01;
                Vector3 pos = _dangleTop + Vector3.down * (dangleLength * depth01) + _panelRight * sway;
                Quaternion rot = Quaternion.LookRotation(Vector3.down, _panelNormal);
                transform.SetPositionAndRotation(pos, rot);

                if (t >= 1f)
                {
                    PlaceOnPanel(_uv, Vector2.up);
                    Set(SpiderState.IdleOnWeb, Random.Range(2.0f, 4.0f));
                }
                break;
            }

            case SpiderState.SmokeBreak:
                if (Time.time >= _stateUntil)
                {
                    Set(SpiderState.IdleOnWeb, Random.Range(2.0f, 4.0f));
                }
                break;
        }
    }

    private Vector3 SurfacePos(Vector2 uv) =>
        _panelOrigin + _panelRight * uv.x + _panelUp * uv.y;

    private void PlaceOnPanel(Vector2 uv, Vector2 dir2D)
    {
        Vector3 pos = SurfacePos(uv);
        Vector3 worldDir = (_panelRight * dir2D.x + _panelUp * dir2D.y);
        if (worldDir.sqrMagnitude < 0.001f) worldDir = _panelUp;
        Quaternion rot = Quaternion.LookRotation(worldDir.normalized, _panelNormal);
        transform.SetPositionAndRotation(pos, rot);
    }

    private void Animate(float dt)
    {
        if (_model == null) return;
        if (_shownState != State) { _shownState = State; _stateT = 0f; _nextPuffAt = 0f; }
        _stateT += dt;

        float speed = dt > 0f ? (transform.position - _lastPos).magnitude / dt : 0f;
        _lastPos = transform.position;

        float t = Time.time;
        bool smoking = State == SpiderState.SmokeBreak;
        bool moving = State == SpiderState.CrawlPanel || speed > 0.04f;
        _gaitPhase += dt * (moving ? 24f : 3.4f);

        if (_cig != null) _cig.gameObject.SetActive(smoking);

        // Затяжка циклом каждые ~2.2 с: лапка R0 тянется ко рту → пауза → выдох дыма вверх!
        float puffCycle = smoking ? (Mathf.Sin(_stateT * 2.7f - 0.8f) * 0.5f + 0.5f) : 0f;
        if (smoking && _smoke != null && Time.time >= _nextPuffAt)
        {
            _nextPuffAt = Time.time + (puffCycle > 0.72f ? 0.22f : 0.65f);
            if (_cigTip != null) _smoke.transform.position = _cigTip.position;
            _smoke.Emit(puffCycle > 0.72f ? 3 : 1);
        }

        for (int i = 0; i < 4; i++)
        {
            float amp = moving ? 22f : 5f;
            float phaseL = _gaitPhase + (i % 2 == 0 ? 0f : Mathf.PI);
            float phaseR = _gaitPhase + (i % 2 == 0 ? Mathf.PI : 0f);
            if (_legsL[i] != null)
                _legsL[i].localRotation = _restL[i] * Quaternion.Euler(Mathf.Sin(phaseL) * amp, Mathf.Cos(phaseL) * amp * 0.5f, 0f);

            if (_legsR[i] != null)
            {
                if (smoking && i == 0)
                {
                    // Передняя правая лапка держит сигарету и вальяжно подносит ко рту!
                    float lift = Mathf.Lerp(18f, 52f, puffCycle);
                    float inward = Mathf.Lerp(-12f, -44f, puffCycle);
                    _legsR[0].localRotation = Quaternion.Slerp(_legsR[0].localRotation,
                        _restR[0] * Quaternion.Euler(-lift, inward, 26f), 10f * dt);
                }
                else
                {
                    _legsR[i].localRotation = _restR[i] * Quaternion.Euler(Mathf.Sin(phaseR) * amp, -Mathf.Cos(phaseR) * amp * 0.5f, 0f);
                }
            }
        }

        if (_body != null)
        {
            float bob = smoking ? Mathf.Sin(t * 2.4f) * 0.005f : Mathf.Sin(t * (moving ? 18f : 3f)) * 0.003f;
            _body.localPosition = new Vector3(0f, 0.042f + bob, 0f);
            _body.localRotation = Quaternion.Slerp(_body.localRotation,
                smoking ? Quaternion.Euler(-12f * puffCycle, 6f, 0f) : Quaternion.identity, 8f * dt);
        }

        if (_helmet != null)
        {
            // Милое лёгкое покачивание жёлтой каски на макушке
            _helmet.localRotation = Quaternion.Euler(Mathf.Sin(t * (moving ? 14f : 2.5f)) * 3.5f, 0f, Mathf.Cos(t * 2.1f) * 3f);
        }

        // Нитка паутины видна во время спуска DangleSilk
        if (_silk != null)
        {
            bool showSilk = State == SpiderState.DangleSilk;
            _silk.enabled = showSilk;
            if (showSilk)
            {
                _silk.positionCount = 2;
                Vector3 top = transform.position + Vector3.up * 0.72f;
                if (IsServerInitialized) top = _dangleTop;
                _silk.SetPosition(0, top);
                _silk.SetPosition(1, transform.position);
            }
        }
    }
}
