using System.Collections.Generic;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;
using Food = CatCooks.Food;

/// <summary>
/// v29.9: КРЫСА — первый моб.
///
/// Бегает по стройке куда попало, иногда садится на задние лапы и озирается, иногда подпрыгивает.
/// Чует кипящую тару (кастрюля, сковорода на огне) и тару с переработанной едой (фарш, пюре, тёртое,
/// кусочки) — бежит к ней, запрыгивает внутрь и портит порции, пока сидит.
/// Игрок с ПУСТОЙ лапой бьёт ЛКМ (шлепок как у кота) — крыса оглушена, отлетает кувырком и исчезает,
/// через Respawn Delay появляется снова где-то на стройке.
///
/// Логика — только сервер; позицию раздаёт NetworkTransform. Анимация (бег, сидит, прыжок,
/// оглушена, ест) — у каждого игрока сама, процедурно, по костям модели из меню
/// «CatCooks → Мобы → Крыса».
/// </summary>
public sealed class CCRatMob : NetworkBehaviour
{
    public enum RatState : byte { Run = 0, Sit = 1, Jump = 2, Stunned = 3, Hidden = 4, InDish = 5 }

    public static readonly List<CCRatMob> All = new();

    [Header("Бег")]
    [Tooltip("Скорость бега, м/с")] public float runSpeed = 2.6f;
    [Tooltip("Бегает в этом радиусе от точки появления, м")] public float wanderRadius = 14f;
    [Tooltip("Слои земли (по ним бегает)")] public LayerMask groundMask = ~0;

    [Header("Пакости")]
    [Tooltip("Чует тару в этом радиусе, м")] public float smellRadius = 22f;
    [Tooltip("Раз в столько секунд (± половина) думает, не залезть ли в тару")] public float mischiefEvery = 10f;
    [Tooltip("Сколько сидит в таре, с")] public float dishTime = 8f;
    [Tooltip("Сколько порций портит в секунду, пока сидит в таре")] public int spoilPerSecond = 2;
    [Tooltip("С какого расстояния прыгает в тару, м")] public float jumpReach = 1.6f;

    [Header("Удар игрока")]
    [Tooltip("Через сколько секунд после удара появляется снова")] public float respawnDelay = 25f;
    public float knockSpeed = 7f;
    public float knockUp = 5f;

    [Header("Отладка")] public bool log = true;

    // ───── сеть ─────
    private readonly SyncVar<byte> _state = new(0);
    public RatState State => (RatState)_state.Value;

    // ───── сервер ─────
    private Vector3 _home, _goal;
    private float _stateUntil, _nextThink, _nextMischief, _stuckCheck, _spoilAcc;
    private Vector3 _stuckPos;
    private Food.Cookware _dish;
    private Vector3 _dishLocal;
    private Vector3 _jumpA, _jumpB;
    private float _jumpT0, _jumpDur, _jumpH;
    private bool _jumpIntoDish;
    private Vector3 _vel, _spinAxis;
    private readonly RaycastHit[] _hits = new RaycastHit[16];

    // ───── вид ─────
    private Transform _model, _body, _head, _earL, _earR, _stars;
    private Transform[] _legs = new Transform[4];                 // FL FR BL BR
    private readonly List<Transform> _tail = new();
    private readonly Dictionary<Transform, Quaternion> _rest = new();
    private Vector3 _bodyRestPos;
    private Renderer[] _renderers;
    private Vector3 _lastPos;
    private float _speedSmooth, _phase, _stateT, _vy;
    private RatState _shownState;

    private void Awake()
    {
        _model = transform.Find("Model");
        if (_model == null) return;
        _body = Deep(_model, "Body"); _head = Deep(_model, "Head");
        _earL = Deep(_model, "EarL"); _earR = Deep(_model, "EarR");
        _stars = Deep(_model, "Stars");
        _legs[0] = Deep(_model, "LegFL"); _legs[1] = Deep(_model, "LegFR");
        _legs[2] = Deep(_model, "LegBL"); _legs[3] = Deep(_model, "LegBR");
        for (int i = 0; i < 12; i++) { Transform t = Deep(_model, "Tail" + i); if (t == null) break; _tail.Add(t); }
        foreach (Transform t in new[] { _body, _head, _earL, _earR, _legs[0], _legs[1], _legs[2], _legs[3] })
            if (t != null) _rest[t] = t.localRotation;
        foreach (Transform t in _tail) _rest[t] = t.localRotation;
        if (_body != null) _bodyRestPos = _body.localPosition;
        _renderers = GetComponentsInChildren<Renderer>(true);
        _lastPos = transform.position;
    }

    private static Transform Deep(Transform root, string name)
    {
        if (root.name == name) return root;
        foreach (Transform c in root) { Transform r = Deep(c, name); if (r != null) return r; }
        return null;
    }

    private void OnEnable() { if (!All.Contains(this)) All.Add(this); }
    private void OnDisable() => All.Remove(this);

    public override void OnStartServer()
    {
        base.OnStartServer();
        _home = transform.position;
        Snap(ref _home);
        transform.position = _home;
        NewGoal();
        _nextMischief = Time.time + Random.Range(4f, mischiefEvery);
    }

    public override void OnStartClient()
    {
        base.OnStartClient();
        _state.OnChange += (a, b, s) => { _stateT = 0f; ApplyHidden(); };
        ApplyHidden();
    }

    // ═════════════════════════ УДАР ИГРОКА ═════════════════════════

    /// <summary>Кот шлёпнул лапой. Сервер. true — попал.</summary>
    [Server]
    public bool ServerKnock(Vector3 dir, Vector3 from)
    {
        RatState s = State;
        if (s == RatState.Stunned || s == RatState.Hidden) return false;
        dir = Vector3.ProjectOnPlane(dir, Vector3.up).normalized;
        if (dir.sqrMagnitude < .01f) dir = (transform.position - from).normalized;
        _vel = dir * knockSpeed + Vector3.up * knockUp;
        _spinAxis = Vector3.Cross(Vector3.up, dir).normalized;
        if (_spinAxis.sqrMagnitude < .01f) _spinAxis = Vector3.right;
        _dish = null;
        Set(RatState.Stunned, 2.2f);
        if (log) Debug.Log("[Крыса] получила лапой — летит!", this);
        return true;
    }

    // ═════════════════════════ СЕРВЕР: ПОВЕДЕНИЕ ═════════════════════════

    private void Set(RatState s, float seconds)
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
            case RatState.Run: Run(dt); break;
            case RatState.Sit:
                if (Time.time >= _stateUntil) { NewGoal(); Set(RatState.Run, 99f); }
                break;
            case RatState.Jump: JumpTick(); break;
            case RatState.InDish: DishTick(dt); break;
            case RatState.Stunned: FlyTick(dt); break;
            case RatState.Hidden:
                if (Time.time >= _stateUntil) Respawn();
                break;
        }
    }

    private void Run(float dt)
    {
        // пакость: тара рядом?
        if (Time.time >= _nextMischief)
        {
            _nextMischief = Time.time + mischiefEvery * Random.Range(.5f, 1.5f);
            Food.Cookware target = FindDish();
            if (target != null)
            {
                _dish = target;
                if (log) Debug.Log($"[Крыса] учуяла «{target.Def?.Title}» — бежит туда", this);
            }
        }

        Vector3 pos = transform.position;
        if (_dish != null)
        {
            if (!Tempting(_dish)) _dish = null;
            else
            {
                Vector3 mouth = _dish.MouthPoint;
                Vector3 flat = mouth - pos; flat.y = 0f;
                if (flat.magnitude <= jumpReach) { StartJump(pos, mouth + Vector3.down * .05f, true); return; }
                _goal = mouth;
            }
        }

        Vector3 to = _goal - pos; to.y = 0f;
        if (_dish == null && to.magnitude < .3f)
        {
            // добежала — что дальше: сесть, подпрыгнуть или бежать дальше
            float r = Random.value;
            if (r < .35f) { Set(RatState.Sit, Random.Range(1.2f, 3f)); return; }
            if (r < .55f) { Vector3 b = pos + transform.forward * Random.Range(.5f, 1.2f); Snap(ref b); StartJump(pos, b, false); return; }
            NewGoal();
            return;
        }

        Vector3 dir = to.normalized;
        // препятствие впереди — новая цель
        if (Physics.Raycast(pos + Vector3.up * .15f, dir, out RaycastHit wall, .45f, groundMask, QueryTriggerInteraction.Ignore)
            && wall.normal.y < .55f && !Ignore(wall.collider))
        {
            if (_dish != null) { Vector3 m = _dish.MouthPoint; Vector3 f = m - pos; f.y = 0; if (f.magnitude < jumpReach * 2f) { StartJump(pos, m + Vector3.down * .05f, true); return; } }
            NewGoal();
            return;
        }

        Quaternion look = Quaternion.LookRotation(dir, Vector3.up);
        transform.rotation = Quaternion.RotateTowards(transform.rotation, look, 540f * dt);
        Vector3 step = transform.forward * runSpeed * dt;
        Vector3 next = pos + step;
        if (!Snap(ref next) || next.y - pos.y > .35f) { NewGoal(); return; }   // обрыв / стенка
        transform.position = next;

        // застряла
        if (Time.time >= _stuckCheck)
        {
            if ((transform.position - _stuckPos).sqrMagnitude < .04f) { NewGoal(); if (_dish != null && Random.value < .5f) _dish = null; }
            _stuckPos = transform.position;
            _stuckCheck = Time.time + 1.5f;
        }
    }

    private void StartJump(Vector3 a, Vector3 b, bool intoDish)
    {
        _jumpA = a; _jumpB = b;
        float d = Vector3.Distance(new Vector3(a.x, 0, a.z), new Vector3(b.x, 0, b.z));
        _jumpDur = Mathf.Clamp(.35f + d * .25f, .35f, 1.1f);
        _jumpH = Mathf.Max(0f, b.y - a.y) + .35f + d * .15f;
        _jumpT0 = Time.time;
        _jumpIntoDish = intoDish;
        Vector3 f = b - a; f.y = 0f;
        if (f.sqrMagnitude > .001f) transform.rotation = Quaternion.LookRotation(f.normalized, Vector3.up);
        Set(RatState.Jump, _jumpDur + .1f);
    }

    private void JumpTick()
    {
        float t = Mathf.Clamp01((Time.time - _jumpT0) / _jumpDur);
        Vector3 b = _jumpIntoDish && _dish != null ? _dish.MouthPoint + Vector3.down * .05f : _jumpB;
        Vector3 p = Vector3.Lerp(_jumpA, b, t);
        float baseY = Mathf.Lerp(_jumpA.y, b.y, t);
        p.y = baseY + _jumpH * 4f * t * (1f - t);
        transform.position = p;
        if (t < 1f) return;

        if (_jumpIntoDish && _dish != null)
        {
            _dishLocal = _dish.transform.InverseTransformPoint(transform.position);
            _spoilAcc = 0f;
            Set(RatState.InDish, dishTime);
            if (log) Debug.Log($"[Крыса] запрыгнула в «{_dish.Def?.Title}» — портит еду! Шлёпни её (ЛКМ пустой лапой)", this);
            return;
        }
        _jumpIntoDish = false;
        NewGoal();
        Set(RatState.Run, 99f);
    }

    private void DishTick(float dt)
    {
        if (_dish == null) { NewGoal(); Set(RatState.Run, 99f); return; }
        transform.position = _dish.transform.TransformPoint(_dishLocal);
        transform.Rotate(0f, 40f * dt, 0f, Space.World);
        _spoilAcc += dt * spoilPerSecond;
        if (_spoilAcc >= 1f)
        {
            int n = Mathf.FloorToInt(_spoilAcc);
            _spoilAcc -= n;
            _dish.ServerSpoilPortions(n);
        }
        if (Time.time < _stateUntil && Tempting(_dish, true)) return;

        // выпрыгивает наружу
        Vector3 from = transform.position;
        Vector3 away = from + Quaternion.Euler(0, Random.Range(0f, 360f), 0) * Vector3.forward * Random.Range(1.8f, 3f);
        Snap(ref away);
        Food.Cookware was = _dish;
        _dish = null;
        _nextMischief = Time.time + mischiefEvery;
        if (log) Debug.Log($"[Крыса] наелась в «{was.Def?.Title}», убегает", this);
        StartJump(from, away, false);
    }

    private void FlyTick(float dt)
    {
        _vel += Vector3.down * 18f * dt;
        Vector3 p = transform.position + _vel * dt;
        transform.position = p;
        transform.Rotate(_spinAxis, 900f * dt, Space.World);
        bool landed = false;
        if (_vel.y < 0f && Physics.Raycast(p + Vector3.up * .3f, Vector3.down, out RaycastHit h, .35f, groundMask, QueryTriggerInteraction.Ignore) && !Ignore(h.collider))
            landed = true;
        if (landed || Time.time >= _stateUntil)
        {
            Set(RatState.Hidden, respawnDelay);
            if (log) Debug.Log($"[Крыса] обезврежена — вернётся через {respawnDelay:0} с", this);
        }
    }

    private void Respawn()
    {
        for (int i = 0; i < 12; i++)
        {
            Vector2 c = Random.insideUnitCircle * wanderRadius;
            Vector3 p = _home + new Vector3(c.x, 0f, c.y);
            if (!Snap(ref p)) continue;
            transform.SetPositionAndRotation(p, Quaternion.Euler(0, Random.Range(0f, 360f), 0));
            break;
        }
        NewGoal();
        _nextMischief = Time.time + mischiefEvery;
        Set(RatState.Run, 99f);
        if (log) Debug.Log("[Крыса] снова на стройке", this);
    }

    private void NewGoal()
    {
        for (int i = 0; i < 8; i++)
        {
            Vector2 c = Random.insideUnitCircle * wanderRadius;
            Vector3 p = _home + new Vector3(c.x, 0f, c.y);
            if (Snap(ref p)) { _goal = p; return; }
        }
        _goal = _home;
    }

    /// <summary>Поставить точку на землю (луч сверху вниз). false — земли нет.</summary>
    private bool Snap(ref Vector3 p)
    {
        int n = Physics.RaycastNonAlloc(p + Vector3.up * 1.2f, Vector3.down, _hits, 6f, groundMask, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue; bool ok = false; float y = p.y;
        for (int i = 0; i < n; i++)
        {
            if (Ignore(_hits[i].collider) || _hits[i].normal.y < .5f) continue;
            if (_hits[i].distance < best) { best = _hits[i].distance; y = _hits[i].point.y; ok = true; }
        }
        if (ok) p.y = y;
        return ok;
    }

    private bool Ignore(Collider c)
    {
        if (c == null) return true;
        if (c.transform.IsChildOf(transform)) return true;
        if (c.GetComponentInParent<PlayerInteractor>() != null) return true;
        if (c.GetComponentInParent<Food.FoodPiece>() != null) return true;
        if (c.GetComponentInParent<CCRatMob>() != null) return true;
        return false;
    }

    // ───── что манит ─────

    private Food.Cookware FindDish()
    {
        Food.Cookware best = null; float bd = smellRadius * smellRadius;
        foreach (Food.Cookware c in Food.Cookware.All)
        {
            if (c == null || !c.IsServerInitialized || !Tempting(c)) continue;
            bool taken = false;
            foreach (CCRatMob r in All) if (r != this && r._dish == c) { taken = true; break; }
            if (taken) continue;
            float d = (c.MouthPoint - transform.position).sqrMagnitude;
            if (d < bd) { bd = d; best = c; }
        }
        return best;
    }

    private static bool Tempting(Food.Cookware c, bool inside = false)
    {
        if (c == null || c.TotalCount <= 0) return false;
        if (c.GetComponentInParent<NetworkVehicle>() != null) return false;            // ковши техники — не тара для крысы
        if (c.IsHeating) return true;                                                  // кипит / жарится
        for (int i = 0; i < c.ViewCount; i++)
        {
            Food.FoodState s = c.GetView(i).State;
            if (s == Food.FoodState.Minced || s == Food.FoodState.Puree || s == Food.FoodState.Grated || s == Food.FoodState.Pieces)
                return true;                                                           // переработанная еда
        }
        return inside && c.TotalCount > 0;
    }

    // ═════════════════════════ ВИД (у всех) ═════════════════════════

    private void ApplyHidden()
    {
        bool hide = State == RatState.Hidden;
        if (_renderers != null) foreach (Renderer r in _renderers) if (r != null) r.enabled = !hide;
        if (_stars != null) _stars.gameObject.SetActive(State == RatState.Stunned);
    }

    private void Animate(float dt)
    {
        if (_model == null) return;
        if (_shownState != State) { _shownState = State; _stateT = 0f; ApplyHidden(); }
        _stateT += dt;

        Vector3 pos = transform.position;
        Vector3 d = pos - _lastPos; _lastPos = pos;
        float vy = dt > 0f ? d.y / dt : 0f;
        _vy = Mathf.Lerp(_vy, vy, 10f * dt);
        d.y = 0f;
        float speed = dt > 0f ? d.magnitude / dt : 0f;
        _speedSmooth = Mathf.Lerp(_speedSmooth, Mathf.Min(speed, 6f), 8f * dt);

        float t = Time.time;
        float body = 0f, bodyY = 0f, head = 0f, headYaw = 0f, ear = 0f;
        float fl = 0f, fr = 0f, bl = 0f, br = 0f, tailWave = 0f, tailLift = 0f;

        switch (State)
        {
            case RatState.Run:
            {
                float k = Mathf.Clamp01(_speedSmooth / 2f);
                _phase += dt * (6f + _speedSmooth * 5f);
                float s = Mathf.Sin(_phase), c = Mathf.Cos(_phase);
                fl = fr = s * 45f * k; bl = br = -s * 50f * k;                    // галоп: передние вместе, задние вместе
                fr += 8f * k; br -= 8f * k;
                body = c * 6f * k; bodyY = Mathf.Abs(c) * .02f * k;
                head = -c * 5f * k;
                tailWave = Mathf.Sin(_phase * .5f) * 18f; tailLift = 5f;
                ear = -15f * k;
                break;
            }
            case RatState.Sit:
            case RatState.InDish:
            {
                float up = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(_stateT * 4f));
                body = -55f * up; bodyY = .07f * up;
                bl = br = 55f * up;                                                   // задние лапы под себя
                fl = fr = -70f * up + Mathf.Sin(t * (State == RatState.InDish ? 22f : 3f)) * (State == RatState.InDish ? 18f : 4f);
                head = 40f * up + (State == RatState.InDish ? Mathf.Sin(t * 22f) * 8f : 0f);
                headYaw = State == RatState.Sit ? Mathf.Sin(t * 1.7f) * 35f : 0f;   // озирается
                ear = Mathf.Sin(t * 9f) > .9f ? 25f : 0f;                            // дёрнула ухом
                tailWave = Mathf.Sin(t * 1.3f) * 25f; tailLift = -10f;
                break;
            }
            case RatState.Jump:
            {
                float stretch = Mathf.Clamp(_vy * .12f, -1f, 1f);
                body = -stretch * 25f;
                fl = fr = 55f * Mathf.Abs(stretch) + 20f; bl = br = -60f;            // вытянулась в прыжке
                head = stretch * 15f;
                tailWave = 0f; tailLift = 15f * stretch;
                ear = -30f;
                break;
            }
            case RatState.Stunned:
            {
                float f = t * 28f;
                fl = Mathf.Sin(f) * 60f; fr = Mathf.Sin(f + 1.7f) * 60f;            // лапы болтаются
                bl = Mathf.Sin(f + 3.1f) * 60f; br = Mathf.Sin(f + 4.4f) * 60f;
                head = Mathf.Sin(t * 13f) * 20f; headYaw = Mathf.Sin(t * 9f) * 30f;
                tailWave = Mathf.Sin(t * 20f) * 40f;
                ear = 35f;
                if (_stars != null) _stars.Rotate(0f, 360f * dt, 0f, Space.Self);
                break;
            }
        }

        Rot(_body, Quaternion.Euler(body, 0f, 0f));
        if (_body != null) _body.localPosition = _bodyRestPos + Vector3.up * bodyY;
        Rot(_head, Quaternion.Euler(head, headYaw, 0f));
        Rot(_earL, Quaternion.Euler(0f, 0f, ear));
        Rot(_earR, Quaternion.Euler(0f, 0f, -ear));
        Rot(_legs[0], Quaternion.Euler(fl, 0f, 0f));
        Rot(_legs[1], Quaternion.Euler(fr, 0f, 0f));
        Rot(_legs[2], Quaternion.Euler(bl, 0f, 0f));
        Rot(_legs[3], Quaternion.Euler(br, 0f, 0f));
        for (int i = 0; i < _tail.Count; i++)
            Rot(_tail[i], Quaternion.Euler(tailLift / (i + 1), Mathf.Sin(t * 4f - i * .7f) * tailWave * .35f + (i == 0 ? tailWave * .3f : 0f), 0f));
    }

    private void Rot(Transform tr, Quaternion add)
    {
        if (tr == null || !_rest.TryGetValue(tr, out Quaternion r)) return;
        tr.localRotation = Quaternion.Slerp(tr.localRotation, r * add, 0.35f);
    }
}
