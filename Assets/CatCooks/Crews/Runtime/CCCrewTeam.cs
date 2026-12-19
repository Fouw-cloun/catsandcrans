using System;
using System.Collections.Generic;
using System.Text;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;
using UnityEngine.AI;

namespace CatCooks.Crews
{
    /// <summary>
    /// v150. СЦЕНАРИЙ КОТА для бригад (бетонщики, электрики, сантехники, леса, начальство, подсобники):
    /// очередь шагов «подойти — поработать — подождать — сделать». Каждый шаг ограничен по времени — сценарий не зависает.
    /// </summary>
    public sealed class CCRoutine
    {
        private enum K : byte { Go, Act, Do, Wait, Climb, Step, Beam }

        private struct S
        {
            public K Kind;
            public Vector3 P, Q;
            public CCCrewActivity A;
            public CCTool T;
            public float Sec, R;
            public string Say;
            public Action Fn;
            public Func<bool> Cond;
            public bool Face, Exact;
        }

        private readonly Queue<S> _q = new Queue<S>();
        private bool _has;
        private S _cur;
        private float _until;

        /// <summary>Шагов осталось (с текущим).</summary>
        public int Count => _q.Count + (_has ? 1 : 0);
        public bool Empty => Count == 0;
        public void Clear() { _q.Clear(); _has = false; }

        /// <summary>Подойти к точке (по навмешу; занято — рядом). act — поза в пути (с грузом — Carry/CarryPair).</summary>
        public CCRoutine Go(Vector3 p, string say = null, CCCrewActivity act = CCCrewActivity.Walk, float near = 1.6f)
        { _q.Enqueue(new S { Kind = K.Go, P = p, Say = say, A = act, R = near }); return this; }

        /// <summary>Подойти ровно в точку (без поиска свободного места рядом; занято другим — шаг пропускается).</summary>
        public CCRoutine GoExact(Vector3 p, string say = null, CCCrewActivity act = CCCrewActivity.Walk)
        { _q.Enqueue(new S { Kind = K.Go, P = p, Say = say, A = act, R = 0.8f, Exact = true }); return this; }

        /// <summary>Поработать: поза, инструмент в лапе, сколько секунд, лицом к face.</summary>
        public CCRoutine Act(CCCrewActivity a, CCTool t, float sec, Vector3 face, string say = null)
        { _q.Enqueue(new S { Kind = K.Act, A = a, T = t, Sec = sec, Q = face, Face = true, Say = say }); return this; }

        /// <summary>То же, не поворачиваясь.</summary>
        public CCRoutine Pose(CCCrewActivity a, CCTool t, float sec, string say = null)
        { _q.Enqueue(new S { Kind = K.Act, A = a, T = t, Sec = sec, Say = say }); return this; }

        /// <summary>Сделать сразу (взять груз, поменять реквизит…).</summary>
        public CCRoutine Do(Action fn, string say = null) { _q.Enqueue(new S { Kind = K.Do, Fn = fn, Say = say }); return this; }

        /// <summary>Ждать условия не дольше timeout (поза a, лицом к face).</summary>
        public CCRoutine Wait(Func<bool> cond, float timeout, CCCrewActivity a, Vector3 face, string say = null)
        { _q.Enqueue(new S { Kind = K.Wait, Cond = cond, Sec = timeout, A = a, Q = face, Face = true, Say = say }); return this; }

        /// <summary>Залезть наверх (леса, столб): от основания basePt вверх и шагнуть на top.</summary>
        public CCRoutine Climb(Vector3 top, Vector3 basePt, string say = null) { _q.Enqueue(new S { Kind = K.Climb, P = top, Q = basePt, Say = say }); return this; }

        /// <summary>Шагнуть вплотную к точке (с края навмеша, к детали).</summary>
        public CCRoutine Step(Vector3 p, string say = null) { _q.Enqueue(new S { Kind = K.Step, P = p, Say = say }); return this; }

        /// <summary>Пройти по настилу / балке на той же высоте.</summary>
        public CCRoutine Beam(Vector3 p, string say = null) { _q.Enqueue(new S { Kind = K.Beam, P = p, Say = say }); return this; }

        /// <summary>Шаг сценария. true — сценарий кончился.</summary>
        public bool Tick(CCCrewTeam team, CCCrewCat c, float now)
        {
            if (c == null) return true;
            if (!_has)
            {
                // мгновенные шаги — подряд, не больше 8 за кадр
                for (int guard = 0; guard < 8; guard++)
                {
                    if (_q.Count == 0) return true;
                    _cur = _q.Dequeue(); _has = true;
                    if (!string.IsNullOrEmpty(_cur.Say)) c.Status = _cur.Say;
                    if (_cur.Kind == K.Do) { _has = false; _cur.Fn?.Invoke(); continue; }
                    if (Start(team, c, now)) break;
                    _has = false;                                                       // шаг не нужен (уже там / некуда) — следующий
                }
                return false;
            }
            switch (_cur.Kind)
            {
                case K.Go:
                case K.Climb:
                case K.Step:
                case K.Beam:
                    if (_cur.Kind == K.Go && _cur.A != CCCrewActivity.Walk) c.ServerSetActivity(_cur.A);
                    if (c.Arrived || c.LostPath || now > _until)
                    {
                        if (c.LostPath) team.NoteLost(c);
                        else if (now > _until) { c.Stop(); team.NoteLost(c); }
                        else team.NoteArrived(c);
                        _has = false;
                    }
                    break;
                case K.Act:
                    if (_cur.Face) c.FaceTo(_cur.Q);
                    c.ServerSetActivity(_cur.A);                                                     // рефлекс мог перебить позу
                    if (now >= _until) _has = false;
                    break;
                case K.Wait:
                    if (_cur.Face) c.FaceTo(_cur.Q);
                    c.ServerSetActivity(_cur.A);
                    bool ok;
                    try { ok = _cur.Cond == null || _cur.Cond(); }
                    catch (Exception e) { Debug.LogWarning("[Бригады] условие ожидания: " + e.Message); ok = true; }
                    if (ok || now >= _until) _has = false;
                    break;
            }
            return false;
        }

        private bool Start(CCCrewTeam team, CCCrewCat c, float now)
        {
            switch (_cur.Kind)
            {
                case K.Go:
                {
                    Vector3 to;
                    if (_cur.Exact)
                    {
                        if (!team.OnLevel(_cur.P, 1.2f, out to)) return false;
                        if (CCCrewCat.AnyNear(to, 0.55f, c)) return false;
                    }
                    else if (!team.FreeSpot(_cur.P, c, _cur.R, out to)) return false;
                    Vector3 d = c.Position - to; d.y = 0f;
                    if (d.sqrMagnitude < 0.12f && Mathf.Abs(c.Position.y - to.y) < 0.5f) return false;
                    c.GoTo(to);
                    c.ServerSetActivity(_cur.A);
                    _until = now + 12f + d.magnitude * 1.6f;
                    return true;
                }
                case K.Act:
                    if (c.Tool != _cur.T) c.ServerSetTool(_cur.T);
                    if (_cur.Face) c.FaceTo(_cur.Q);
                    c.ServerSetActivity(_cur.A);
                    _until = now + Mathf.Max(0.1f, _cur.Sec / Mathf.Max(0.3f, team.Pace));
                    return true;
                case K.Wait:
                    if (_cur.Face) c.FaceTo(_cur.Q);
                    c.ServerSetActivity(_cur.A);
                    _until = now + Mathf.Max(0.2f, _cur.Sec);
                    return true;
                case K.Climb:
                    c.ServerClimbTo(_cur.P, _cur.Q);
                    _until = now + 8f + Mathf.Abs(_cur.P.y - c.Position.y) * 2f + Vector3.Distance(c.Position, _cur.Q);
                    return true;
                case K.Step:
                {
                    Vector3 d = _cur.P - c.Position; d.y = 0f;
                    if (d.sqrMagnitude < 0.02f) return false;
                    if (CCCrewCat.AnyNear(_cur.P, 0.55f, c)) return false;
                    c.ServerStepTo(_cur.P);
                    c.ServerSetActivity(CCCrewActivity.Walk);
                    _until = now + 3f + d.magnitude * 1.5f;
                    return true;
                }
                case K.Beam:
                {
                    Vector3 d = _cur.P - c.Position;
                    if (d.sqrMagnitude < 0.02f) return false;
                    if (CCCrewCat.AnyNear(_cur.P, 0.55f, c)) return false;
                    c.ServerBeamTo(_cur.P);
                    _until = now + 4f + d.magnitude * 2f;
                    return true;
                }
            }
            return false;
        }
    }

    /// <summary>
    /// v150. БРИГАДА (база): свои коты, своя площадка (крыша дома или свой навмеш), точки работ, реквизит (виден всем),
    /// сценарии котов, сторож (кот застрял / выпал из навмеша — переставить; бригада стоит 3 мин — начать цикл заново).
    /// Коты бригады — не прорабские: прораб ими не командует. Уступают дорогу, держат дистанцию (CCCrewCat).
    /// </summary>
    public abstract class CCCrewTeam : NetworkBehaviour
    {
        public static readonly List<CCCrewTeam> All = new List<CCCrewTeam>();

        public enum ZoneMode : byte
        {
            [InspectorName("Сам: крыша дома, если площадка на крыше")] Auto = 0,
            [InspectorName("Крыша дома (по навмешу прораба)")] Roof = 1,
            [InspectorName("Своя площадка (свой навмеш)")] Own = 2
        }

        [Header("Бригада (v150)")]
        public string TeamName = "Бригада";
        public List<CCCrewCat> Cats = new List<CCCrewCat>();
        [Tooltip("Цвет каски (номер цвета бригады 0..5)")]
        [Range(0, 5)] public int HatColor = 2;
        [Tooltip("Где работает: крыша дома (рядом с монтажом) или своя площадка с навмешем в коробке")]
        public ZoneMode Zone = ZoneMode.Auto;
        [Tooltip("Размер площадки, м (центр — этот объект). Своя площадка: навмеш строится в этой коробке по коллайдерам")]
        public Vector3 ZoneSize = new Vector3(26f, 8f, 26f);
        [Tooltip("Точки работ (локально к объекту бригады). Выдели бригаду — в сцене их можно двигать ручками")]
        public List<Vector3> Points = new List<Vector3>();
        [Tooltip("Модели проекта для реквизита (копии «только вид»). Нет — рисуется из блоков")]
        public List<CCTeamModel> Models = new List<CCTeamModel>();
        [Tooltip("Темп работ: 1 — обычный, больше — быстрее")]
        [Range(0.3f, 3f)] public float Pace = 1f;
        [Tooltip("Подписи над котами (хост)")]
        public bool Labels = true;
        public bool Log = true;

        // ───────── реквизит: сервер → все (три списка Vector4, по предмету в каждом) ─────────
        private readonly SyncList<Vector4> _pa = new SyncList<Vector4>();   // P.xyz, Yaw
        private readonly SyncList<Vector4> _pb = new SyncList<Vector4>();   // Q.xyz, A
        private readonly SyncList<Vector4> _pc = new SyncList<Vector4>();   // Kind, B, Cat
        private readonly List<CCTeamPropState> _props = new List<CCTeamPropState>();
        private readonly List<bool> _dirty = new List<bool>();
        private bool _anyDirty;
        private float _flushAt;
        private readonly List<CCTeamLook.View> _views = new List<CCTeamLook.View>();
        private Transform _viewRoot;

        // ───────── сервер: коты ─────────
        protected sealed class Rec
        {
            public CCRoutine R;
            public Vector3 Home, LastPos;
            public float LastMove, OffSince = -1f, FollowLost = -1f;
            public int Lost;
        }
        private readonly Dictionary<CCCrewCat, Rec> _rec = new Dictionary<CCCrewCat, Rec>();
        private readonly Dictionary<CCCrewCat, CCCrewCat> _pairs = new Dictionary<CCCrewCat, CCCrewCat>();
        private bool _begun;
        private float _beginAt, _lastProgress, _nextWatch, _nextMesh, _errLogAt, _resetLogAt;
        private string _phase = "", _lastWhy = "";

        /// <summary>Работает на крыше дома (навмеш прораба), а не на своей площадке.</summary>
        public bool OnRoof { get; private set; }
        /// <summary>Высота пола площадки.</summary>
        public float FloorY { get; private set; }
        /// <summary>Стройка (дом) рядом.</summary>
        protected CCHouseBuild Site { get; private set; }

        protected virtual void Awake() { }

        private void OnEnable() { if (!All.Contains(this)) All.Add(this); }
        private void OnDisable() { All.Remove(this); }

        public override void OnStartServer()
        {
            base.OnStartServer();
            _begun = false;
            _beginAt = Time.time + 1.5f;                                                     // навмеш прораба и стройка — в первом кадре
        }

        public override void OnStopServer()
        {
            ClearZoneMesh();
            base.OnStopServer();
        }

        private void OnDestroy()
        {
            ClearZoneMesh();
            foreach (CCTeamLook.View v in _views) if (v != null && v.Go != null) Destroy(v.Go);
            _views.Clear();
            if (_viewRoot != null) Destroy(_viewRoot.gameObject);
        }

        // ───────── для наследников ─────────

        /// <summary>Один раз при старте сервера (площадка готова): поставить реквизит.</summary>
        protected abstract void OnBegin();
        /// <summary>Каждый кадр (сервер): общая логика бригады (фазы).</summary>
        protected abstract void TeamTick(float now);
        /// <summary>Кот i закончил сценарий: дать следующий (null — постоять).</summary>
        protected abstract CCRoutine NextFor(int i, CCCrewCat c, float now);
        /// <summary>Бригада стояла слишком долго или сценарий сломался: вернуть всё в начало цикла.</summary>
        protected abstract void OnReset();
        /// <summary>Что делает бригада (панель F9).</summary>
        protected virtual string PhaseText() => _phase;
        /// <summary>Где сейчас главное место работы бригады (начальство подходит посмотреть).</summary>
        public virtual bool TryFocus(out Vector3 p) { p = transform.position; return _begun; }
        /// <summary>Крыша поднялась на dy (бригада на крыше): реквизит уже сдвинут, поправить свои запомненные точки.</summary>
        protected virtual void OnLevelChanged(float dy) { }
        /// <summary>Сколько секунд бригада может стоять без продвижения, прежде чем сторож начнёт цикл заново.</summary>
        protected virtual float StallSeconds => 180f;
        /// <summary>Важность котов: 0 — им уступают все, 2 — уступают всем.</summary>
        protected virtual int RankOf(int i) => 1;

        /// <summary>Текст для панели F9 (не считается продвижением — для этого Progress).</summary>
        protected void Phase(string text) { _phase = text; }
        private float _phaseAt;
        /// <summary>Пора обновить текст панели (раз в полсекунды).</summary>
        protected bool PhaseDue(float now) { if (now < _phaseAt) return false; _phaseAt = now + 0.5f; return true; }
        /// <summary>Бригада продвинулась (сторож не тронет ещё StallSeconds).</summary>
        protected void Progress() { _lastProgress = Time.time; }
        public string CurrentPhase => _phase;

        protected void Say(string msg) { if (Log) Debug.Log("[" + TeamName + "] " + msg, this); }

        /// <summary>Кот бригады (null — нет такого или не в игре).</summary>
        protected CCCrewCat Cat(int i) => i >= 0 && i < Cats.Count && Cats[i] != null && Cats[i].IsServerInitialized ? Cats[i] : null;

        protected bool Idle(int i)
        {
            CCCrewCat c = Cat(i);
            return c != null && _rec.TryGetValue(c, out Rec r) && (r.R == null || r.R.Empty);
        }

        /// <summary>Сценарий кота i (прервать — Clear).</summary>
        protected CCRoutine RoutineOf(int i)
        {
            CCCrewCat c = Cat(i);
            return c != null && _rec.TryGetValue(c, out Rec r) ? r.R : null;
        }

        /// <summary>Прервать сценарий кота (следующий спросится в этом же кадре).</summary>
        protected void Interrupt(int i)
        {
            CCCrewCat c = Cat(i);
            if (c != null && _rec.TryGetValue(c, out Rec r)) { r.R = null; c.Stop(); }
        }

        protected Vector3 HomeOf(int i)
        {
            CCCrewCat c = Cat(i);
            return c != null && _rec.TryGetValue(c, out Rec r) ? r.Home : transform.position;
        }

        protected float Sec(float s) => s / Mathf.Max(0.3f, Pace);

        /// <summary>Мировая точка по локальной (на крыше — на высоте пола крыши).</summary>
        protected Vector3 W(Vector3 local)
        {
            Vector3 w = transform.TransformPoint(local);
            if (OnRoof) w.y = FloorY;
            return w;
        }

        protected Vector3 WP(int i) => Points.Count == 0 ? W(Vector3.zero) : W(Points[Mathf.Clamp(i, 0, Points.Count - 1)]);

        protected static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

        /// <summary>Точка по кругу (slot — номер места) радиуса r.</summary>
        protected static Vector3 Around(Vector3 c, int slot, float r, float phase = 0f)
        {
            float a = phase + slot * 2.39996f;                                                 // «золотой угол» — места не совпадают
            return c + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r;
        }

        /// <summary>Точка навмеша на уровне площадки около p (не выше/ниже чем на dy).</summary>
        public bool OnLevel(Vector3 p, float dy, out Vector3 at)
        {
            at = p;
            if (!NavMesh.SamplePosition(p + Vector3.up * 0.2f, out NavMeshHit h, 1.6f, NavMesh.AllAreas)) return false;
            if (Mathf.Abs(h.position.y - p.y) > dy) return false;
            at = h.position;
            return true;
        }

        /// <summary>Свободное место у точки p (никто не стоит ближе 0.6 м), на навмеше площадки, не дальше r.</summary>
        public bool FreeSpot(Vector3 p, CCCrewCat who, float r, out Vector3 at)
        {
            at = p;
            if (OnLevel(p, 1.2f, out Vector3 q) && !CCCrewCat.AnyNear(q, 0.6f, who)) { at = q; return true; }
            for (int k = 0; k < 10; k++)
            {
                float rr = Mathf.Lerp(0.7f, Mathf.Max(0.8f, r), k / 9f);
                Vector3 w = Around(p, k, rr, (who != null ? who.GetInstanceID() & 7 : 0) * 0.7f);
                if (!OnLevel(w, 1.2f, out q) || CCCrewCat.AnyNear(q, 0.6f, who)) continue;
                at = q; return true;
            }
            if (OnLevel(p, 1.2f, out q)) { at = q; return true; }                               // всё занято — к самой точке (расступятся)
            return false;
        }

        /// <summary>Точка на полу площадки под/около p (для реквизита).</summary>
        protected Vector3 Ground(Vector3 p)
        {
            if (NavMesh.SamplePosition(p + Vector3.up * 0.3f, out NavMeshHit h, 2.5f, NavMesh.AllAreas) && Mathf.Abs(h.position.y - p.y) < 2f)
                return new Vector3(p.x, h.position.y, p.z);
            if (Physics.Raycast(p + Vector3.up * 2f, Vector3.down, out RaycastHit rh, 5f, ~0, QueryTriggerInteraction.Ignore)) return new Vector3(p.x, rh.point.y, p.z);
            return p;
        }

        // ───────── пары (несут вдвоём) ─────────

        /// <summary>Взять груз вдвоём: ведущий держит, помощник идёт следом (offset — в осях ведущего).</summary>
        protected void PairUp(CCCrewCat lead, CCCrewCat help, CCCargo cargo)
        {
            if (lead == null) return;
            lead.ServerSetCargo(cargo, help != null);
            lead.ServerSetActivity(help != null ? CCCrewActivity.CarryPair : CCCrewActivity.Carry);
            if (help == null) return;
            help.Follow(lead, new Vector3(0f, 0f, -CCCrew.PairGap(cargo)));
            help.ServerSetActivity(CCCrewActivity.CarryPair);
            _pairs[help] = lead;
        }

        /// <summary>Положили: помощник отпускает.</summary>
        protected void PairDown(CCCrewCat lead, CCCrewCat help)
        {
            if (lead != null) lead.ServerSetCargo(CCCargo.None, false);
            if (help == null) return;
            _pairs.Remove(help);
            help.StopFollow();
        }

        // ───────── реквизит ─────────

        /// <summary>Поставить предмет (сервер). Возвращает номер.</summary>
        protected int AddProp(CCTeamProp kind, Vector3 p, float yaw = 0f, float a = 0f, float b = 0f)
        {
            var s = new CCTeamPropState { Kind = kind, P = p, Q = p, Yaw = yaw, A = a, B = b, Cat = -1 };
            for (int i = 0; i < _props.Count; i++)
                if (_props[i].Kind == CCTeamProp.None) { _props[i] = s; MarkDirty(i); return i; }
            _props.Add(s); _dirty.Add(true); _anyDirty = true;
            return _props.Count - 1;
        }

        protected bool HasProp(int i) => i >= 0 && i < _props.Count && _props[i].Kind != CCTeamProp.None;
        protected CCTeamPropState GetProp(int i) => i >= 0 && i < _props.Count ? _props[i] : default;

        protected void SetProp(int i, CCTeamPropState s)
        {
            if (i < 0 || i >= _props.Count) return;
            _props[i] = s; MarkDirty(i);
        }

        protected void PropA(int i, float a) { if (!HasProp(i)) return; CCTeamPropState s = _props[i]; if (Mathf.Abs(s.A - a) < 0.0005f) return; s.A = a; SetProp(i, s); }
        protected void PropB(int i, float b) { if (!HasProp(i)) return; CCTeamPropState s = _props[i]; if (Mathf.Abs(s.B - b) < 0.0005f) return; s.B = b; SetProp(i, s); }
        protected void PropP(int i, Vector3 p) { if (!HasProp(i)) return; CCTeamPropState s = _props[i]; s.P = p; SetProp(i, s); }
        protected void PropQ(int i, Vector3 q) { if (!HasProp(i)) return; CCTeamPropState s = _props[i]; s.Q = q; SetProp(i, s); }
        protected void PropYaw(int i, float y) { if (!HasProp(i)) return; CCTeamPropState s = _props[i]; s.Yaw = y; SetProp(i, s); }
        /// <summary>Конец шланга / провода — в лапе кота бригады (номер), -1 — в точке Q.</summary>
        protected void PropCat(int i, int cat) { if (!HasProp(i)) return; CCTeamPropState s = _props[i]; if (s.Cat == cat) return; s.Cat = cat; SetProp(i, s); }
        protected void RemoveProp(int i) { if (!HasProp(i)) return; SetProp(i, new CCTeamPropState { Kind = CCTeamProp.None, Cat = -1 }); }

        /// <summary>Убрать весь реквизит (сброс бригады).</summary>
        protected void RemoveAllProps() { for (int i = 0; i < _props.Count; i++) RemoveProp(i); }

        private void MarkDirty(int i) { if (i < _dirty.Count) _dirty[i] = true; _anyDirty = true; }

        private static float Yaw(Vector3 dir) { dir.y = 0f; return dir.sqrMagnitude < 1e-4f ? 0f : Quaternion.LookRotation(dir).eulerAngles.y; }
        protected static float YawOf(Vector3 dir) => Yaw(dir);

        private void Flush()
        {
            if (!_anyDirty || Time.time < _flushAt) return;
            _flushAt = Time.time + 0.15f;
            _anyDirty = false;
            for (int i = 0; i < _props.Count; i++)
            {
                if (!_dirty[i]) continue;
                _dirty[i] = false;
                CCTeamPropState s = _props[i];
                var a = new Vector4(s.P.x, s.P.y, s.P.z, s.Yaw);
                var b = new Vector4(s.Q.x, s.Q.y, s.Q.z, s.A);
                var c = new Vector4((float)s.Kind, s.B, s.Cat, 0f);
                if (i < _pa.Count) { _pa[i] = a; _pb[i] = b; _pc[i] = c; }
                else { _pa.Add(a); _pb.Add(b); _pc.Add(c); }
            }
        }

        // ───────── вид (у всех) ─────────

        private void LateUpdate()
        {
            if (!IsClientInitialized && !IsServerInitialized) return;
            int n = Mathf.Min(_pa.Count, Mathf.Min(_pb.Count, _pc.Count));
            if (_viewRoot == null)
            {
                _viewRoot = new GameObject("Реквизит бригады «" + TeamName + "»").transform;     // в корне сцены: масштаб бригады не трогает
            }
            float dt = Time.deltaTime;
            for (int i = 0; i < n; i++)
            {
                Vector4 a = _pa[i], b = _pb[i], c = _pc[i];
                var s = new CCTeamPropState
                {
                    Kind = (CCTeamProp)Mathf.Clamp(Mathf.RoundToInt(c.x), 0, 255),
                    P = new Vector3(a.x, a.y, a.z), Yaw = a.w,
                    Q = new Vector3(b.x, b.y, b.z), A = b.w,
                    B = c.y, Cat = Mathf.RoundToInt(c.z)
                };
                while (_views.Count <= i) _views.Add(null);
                CCTeamLook.View v = _views[i];
                if (v != null && (v.Kind != s.Kind || v.Go == null))
                {
                    if (v.Go != null) Destroy(v.Go);
                    v = null; _views[i] = null;
                }
                if (s.Kind == CCTeamProp.None) continue;
                if (v == null) { v = CCTeamLook.Make(s.Kind, _viewRoot, Models, i + GetInstanceID()); _views[i] = v; }
                CCTeamLook.Pose(v, s, Cats, dt);
            }
            for (int i = n; i < _views.Count; i++)
                if (_views[i] != null) { if (_views[i].Go != null) Destroy(_views[i].Go); _views[i] = null; }
        }

        // ───────── сервер ─────────

        private void Update()
        {
            if (!IsServerInitialized) return;
            float now = Time.time;
            if (!_begun)
            {
                if (now < _beginAt) return;
                Begin(now);
                if (!_begun) return;
            }
            if (now >= _nextMesh) { _nextMesh = now + 2f; RefreshLevel(); }
            try
            {
                TeamTick(now);
                for (int i = 0; i < Cats.Count; i++)
                {
                    CCCrewCat c = Cat(i);
                    if (c == null || !_rec.TryGetValue(c, out Rec r)) continue;
                    if (r.R == null || r.R.Tick(this, c, now))
                    {
                        r.R = NextFor(i, c, now);
                        if (r.R == null) { if (c.Activity == CCCrewActivity.Walk && c.Arrived) c.ServerSetActivity(CCCrewActivity.Idle); }
                    }
                }
                if (now >= _nextWatch) { _nextWatch = now + 1f; Watch(now); }
            }
            catch (Exception e)
            {
                if (now >= _errLogAt) { _errLogAt = now + 10f; Debug.LogError("[" + TeamName + "] ошибка в сценарии — бригада начнёт цикл заново: " + e.Message + "\n" + e.StackTrace, this); }
                ResetAll("ошибка");
            }
            Flush();
        }

        private void Begin(float now)
        {
            Site = null;
            float bd = float.MaxValue;
            foreach (CCHouseBuild b in CCHouseBuild.All)
            {
                if (b == null) continue;
                float d = (b.transform.position - transform.position).sqrMagnitude;
                if (d < bd) { bd = d; Site = b; }
            }
            DecideZone();
            if (!OnRoof) BuildZoneMesh(false);
            _begun = true;
            _lastProgress = now;
            for (int i = 0; i < Cats.Count; i++)
            {
                CCCrewCat c = Cat(i);
                if (c == null) continue;
                c.SimpleMove = true;                                                             // только по навмешу (лазают — нарочно)
                c.HopItems = true;                                                               // v158: перепрыгивают/обходят физ. предметы, отталкивают мелочь лапой
                c.ServerSetBrigade(HatColor);
                c.ServerSetRank(RankOf(i));
                c.BigTool = CCTool.None; c.Kit = 0;
                Vector3 home = Home(i);
                _rec[c] = new Rec { Home = home, LastPos = c.Position, LastMove = now };
                if (!c.OnMesh && OnLevel(home, 3f, out Vector3 h)) c.ServerPlace(h);
            }
            try { OnBegin(); }
            catch (Exception e) { Debug.LogError("[" + TeamName + "] не смог расставить реквизит: " + e.Message + "\n" + e.StackTrace, this); }
            Say($"начали ({(OnRoof ? "на крыше дома" : "своя площадка")}, котов {_rec.Count}, точек {Points.Count})");
        }

        /// <summary>Место кота «по умолчанию» (сбор, отдых).</summary>
        protected virtual Vector3 Home(int i) => Around(W(Vector3.zero), i, 1.6f);

        private void DecideZone()
        {
            float roofY = 0f; bool roof = false;
            if (Site != null && Site.Arena.Ok) { roofY = Site.Arena.Rest.y; roof = true; }
            if (Zone == ZoneMode.Roof) OnRoof = roof;
            else if (Zone == ZoneMode.Own) OnRoof = false;
            else
            {
                OnRoof = false;
                if (roof && Mathf.Abs(transform.position.y - roofY) < 4f)
                {
                    CCCrewNavMesh nm = FindFirstObjectByType<CCCrewNavMesh>();
                    if (nm != null)
                    {
                        Vector3 d = transform.position - nm.transform.position;
                        OnRoof = Mathf.Abs(d.x) < nm.Size.x * 0.5f && Mathf.Abs(d.z) < nm.Size.z * 0.5f;
                    }
                }
            }
            FloorY = OnRoof ? roofY : transform.position.y;
        }

        private void RefreshLevel()
        {
            if (OnRoof && Site != null && Site.Arena.Ok)
            {
                float y = Site.Arena.Rest.y;
                float dy = y - FloorY;
                FloorY = y;
                if (Mathf.Abs(dy) > 0.5f)
                {
                    // крыша поднялась (этаж готов): реквизит и места котов — на новый уровень
                    for (int i = 0; i < _props.Count; i++)
                    {
                        if (_props[i].Kind == CCTeamProp.None) continue;
                        CCTeamPropState st = _props[i];
                        st.P.y += dy; st.Q.y += dy;
                        SetProp(i, st);
                    }
                    foreach (var kv in _rec) kv.Value.Home.y += dy;
                    try { OnLevelChanged(dy); }
                    catch (Exception e) { Debug.LogError("[" + TeamName + "] смена уровня: " + e.Message, this); }
                    Say($"крыша сменилась ({dy:+0.0;-0.0} м) — бригада переходит на новый уровень");
                }
            }
            if (!OnRoof && _nm != null && (_nmOp == null || _nmOp.isDone) && Time.time >= _nmRefresh) { _nmRefresh = Time.time + 30f; BuildZoneMesh(true); }
        }

        // ───────── сторож ─────────

        internal void NoteLost(CCCrewCat c) { if (_rec.TryGetValue(c, out Rec r)) r.Lost++; }
        internal void NoteArrived(CCCrewCat c) { if (_rec.TryGetValue(c, out Rec r)) r.Lost = 0; }

        private void Watch(float now)
        {
            foreach (var kv in _rec)
            {
                CCCrewCat c = kv.Key; Rec r = kv.Value;
                if (c == null) continue;
                if ((c.Position - r.LastPos).sqrMagnitude > 0.09f) { r.LastPos = c.Position; r.LastMove = now; }
                // помощник «несёт вдвоём», а ведущий уже без груза — отпустить
                if (c.Following)
                {
                    bool bad = !_pairs.TryGetValue(c, out CCCrewCat lead) || lead == null || lead.Cargo == CCCargo.None;
                    if (bad) { if (r.FollowLost < 0f) r.FollowLost = now; else if (now - r.FollowLost > 3f) { c.StopFollow(); _pairs.Remove(c); r.FollowLost = -1f; } }
                    else r.FollowLost = -1f;
                    r.OffSince = -1f;
                    continue;
                }
                r.FollowLost = -1f;
                bool off = !c.OnMesh && !c.HeldOffMesh && !c.OnBeam && !c.Attached && !c.Busy;
                if (off) { if (r.OffSince < 0f) r.OffSince = now; }
                else r.OffSince = -1f;
                if ((off && now - r.OffSince > 6f) || r.Lost >= 3) Rescue(c, r, off ? "выпал из навмеша" : "не может дойти");
            }
            if (now - _lastProgress > StallSeconds) ResetAll("бригада стоит " + Mathf.RoundToInt(StallSeconds) + " с");
        }

        private void Rescue(CCCrewCat c, Rec r, string why)
        {
            r.Lost = 0; r.OffSince = -1f;
            Vector3 home = r.Home;
            if (OnRoof) home.y = FloorY;
            Vector3 p;
            if (!OnLevel(c.Position, 1.0f, out p) && !FreeSpot(home, c, 3f, out p)) return;
            if (_pairs.ContainsKey(c)) { _pairs.Remove(c); c.StopFollow(); }
            c.ServerPlace(p);
            if (Log) Debug.Log($"[{TeamName}] {c.name} {why} — переставлен на площадку", this);
        }

        /// <summary>Сбросить бригаду: сценарии, грузы, пары — и начать цикл заново.</summary>
        protected void ResetAll(string why)
        {
            _lastProgress = Time.time;
            if (_lastWhy != why || Time.time >= _resetLogAt) { _resetLogAt = Time.time + 10f; Debug.LogWarning($"[{TeamName}] сброс: {why} (фаза «{_phase}»)", this); }
            _lastWhy = why;
            foreach (var kv in _rec)
            {
                CCCrewCat c = kv.Key;
                if (c == null) continue;
                kv.Value.R = null;
                if (c.Following) c.StopFollow();
                c.ServerSetCargo(CCCargo.None, false);
                c.ServerSetTool(CCTool.None);
                c.ServerSetActivity(CCCrewActivity.Idle);
                if (c.HeldOffMesh || c.Attached) c.GoTo(kv.Value.Home);
            }
            _pairs.Clear();
            try { OnReset(); }
            catch (Exception e) { Debug.LogError("[" + TeamName + "] сброс: " + e.Message, this); }
        }

        // ───────── своя площадка: навмеш ─────────

        private NavMeshData _nm;
        private NavMeshDataInstance _nmi;
        private AsyncOperation _nmOp;
        private float _nmRefresh;

        private void BuildZoneMesh(bool async)
        {
            var bounds = new Bounds(transform.position, ZoneSize);
            var sources = new List<NavMeshBuildSource>();
            NavMeshBuilder.CollectSources(bounds, ~0, NavMeshCollectGeometry.PhysicsColliders, 0, new List<NavMeshBuildMarkup>(), sources);
            for (int i = sources.Count - 1; i >= 0; i--)
            {
                Component c = sources[i].component;
                if (c == null) continue;
                if (c is Collider col && col.isTrigger) { sources.RemoveAt(i); continue; }
                if (c is CharacterController || c.GetComponentInParent<CCCrewCat>() != null) { sources.RemoveAt(i); continue; }
                // v158: техника и краны/подъёмники не должны впекаться намертво в навмеш своей площадки
                NetworkVehicle veh = c.GetComponentInParent<NetworkVehicle>();
                if (veh != null && (veh.GetComponent<Rigidbody>() != null || veh.GetComponentInParent<Rigidbody>() != null)) { sources.RemoveAt(i); continue; }
                if (c.GetComponentInParent<CCWorkCrane>() != null || c.GetComponentInParent<CCLiftGear>() != null) { sources.RemoveAt(i); continue; }
                Rigidbody rb = c.GetComponentInParent<Rigidbody>();
                if (rb != null && !rb.isKinematic) { sources.RemoveAt(i); continue; }
                NavMeshBuildSource src = sources[i];
                if (src.shape == NavMeshBuildSourceShape.Mesh && src.sourceObject is Mesh m && !m.isReadable)
                {
                    if (!(c is Collider cc)) { sources.RemoveAt(i); continue; }
                    Bounds bb = cc.bounds;
                    src.shape = NavMeshBuildSourceShape.Box;
                    src.sourceObject = null;
                    src.transform = Matrix4x4.TRS(bb.center, Quaternion.identity, Vector3.one);
                    src.size = bb.size;
                    sources[i] = src;
                }
            }
            NavMeshBuildSettings st = NavMesh.GetSettingsByID(0);
            st.agentRadius = 0.25f; st.agentHeight = 1.0f; st.agentClimb = 0.45f; st.agentSlope = 40f;
            if (_nm == null)
            {
                _nm = new NavMeshData(st.agentTypeID) { position = transform.position, rotation = Quaternion.identity };
                _nmi = NavMesh.AddNavMeshData(_nm);
            }
            var local = new Bounds(bounds.center - _nm.position, bounds.size);
            if (async) _nmOp = NavMeshBuilder.UpdateNavMeshDataAsync(_nm, st, sources, local);
            else NavMeshBuilder.UpdateNavMeshData(_nm, st, sources, local);
            _nmRefresh = Time.time + 30f + (Mathf.Abs(GetInstanceID()) % 7);
            if (!async && Log) Debug.Log($"[{TeamName}] своя площадка: навмеш {ZoneSize.x:0}×{ZoneSize.z:0} м, источников {sources.Count}", this);
        }

        private void ClearZoneMesh()
        {
            if (_nmi.valid) NavMesh.RemoveNavMeshData(_nmi);
            _nm = null; _nmOp = null;
        }

        // ───────── панель и подписи ─────────

        /// <summary>Строки для панели F9 прораба.</summary>
        public static string PanelText()
        {
            var sb = new StringBuilder();
            foreach (CCCrewTeam t in All)
            {
                if (t == null || !t.IsServerInitialized) continue;
                sb.Append("■ ").Append(t.TeamName).Append(t.OnRoof ? " (крыша)" : " (своя площадка)").Append(": ").Append(t.PhaseText()).Append('\n');
                foreach (CCCrewCat c in t.Cats)
                    if (c != null) sb.Append("   ").Append(c.name).Append(": ").Append(c.Status).Append(c.LostPath ? " ⚠ не может дойти" : "").Append('\n');
            }
            return sb.ToString();
        }

        private void OnGUI()
        {
            if (!Labels || !IsServerInitialized) return;
            Camera cam = Camera.main;
            if (cam == null) return;
            var style = new GUIStyle(GUI.skin.label) { fontSize = 12, alignment = TextAnchor.MiddleCenter };
            Color col = CCCrewCat.BrigadeColors[Mathf.Abs(HatColor) % CCCrewCat.BrigadeColors.Length];
            foreach (CCCrewCat c in Cats)
            {
                if (c == null) continue;
                Vector3 sp = cam.WorldToScreenPoint(c.transform.position + Vector3.up * 1.6f);
                if (sp.z <= 0f || sp.z > 60f) continue;
                var r = new Rect(sp.x - 120f, Screen.height - sp.y - 10f, 240f, 20f);
                string text = c.name + ": " + c.Status;
                GUI.color = new Color(0f, 0f, 0f, 0.6f); GUI.Label(new Rect(r.x + 1, r.y + 1, r.width, r.height), text, style);
                GUI.color = col; GUI.Label(r, text, style);
            }
            GUI.color = Color.white;
        }

        protected virtual void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(0.3f, 0.9f, 1f, 0.6f);
            Gizmos.DrawWireCube(transform.position, ZoneSize);
            Gizmos.color = new Color(1f, 0.6f, 0.1f, 0.9f);
            for (int i = 0; i < Points.Count; i++)
            {
                Vector3 p = transform.TransformPoint(Points[i]);
                Gizmos.DrawSphere(p, 0.25f);
                if (i > 0) Gizmos.DrawLine(transform.TransformPoint(Points[i - 1]), p);
            }
        }
    }
}
