using System.Collections.Generic;
using CatCooks.Food.Tools;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// v61. ЗАТВОР РЮМКИ (этап 3 морса). Рычаг внизу — F (RyumkaGateLever):
    ///   ЗАКРЫТ → НАПОЛОВИНУ → ОТКРЫТ → закрыт…
    ///   • НАПОЛОВИНУ: из «Клюквы давленой» стекает «Сок клюквенный» (половина), в рюмке остаётся «Жмых клюквенный».
    ///     Сок льётся струёй вниз — в тару под затвором (банка, ведро, бетономешалка), мимо — лужа.
    ///   • ОТКРЫТ: сок течёт так же; удар КУВАЛДОЙ по рюмке — жмых отваливается комом вниз (в тару под затвором или кучкой на пол).
    ///     Лопатой из чаши жмых берётся всегда.
    /// Вешается на корень рюмки (рядом с Cookware) — меню CatCooks → Морс → 0.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class RyumkaGate : NetworkBehaviour, IHammerTarget
    {
        public enum GateState : byte { Closed = 0, Half = 1, Open = 2 }

        [Header("Детали")]
        [Tooltip("Створка затвора (вращается на пальцах)")]
        [SerializeField] private Transform _flap;
        [Tooltip("Рычаг (вращается на пальцах)")]
        [SerializeField] private Transform _lever;
        [Tooltip("Ось вращения — локальная у створки/рычага (у этой модели — Y, вдоль пальцев)")]
        [SerializeField] private Vector3 _axis = Vector3.up;
        [SerializeField] private float _flapHalf = 30f, _flapOpen = 75f;
        [SerializeField] private float _leverHalf = -30f, _leverOpen = -65f;
        [SerializeField] private float _animSpeed = 4f;

        [Header("Слив")]
        [Tooltip("Порций давленой клюквы в секунду, которые разделяются на сок и жмых")]
        [SerializeField] private float _drainRate = 3f;
        [Tooltip("Откуда льётся (пусто — под дном чаши)")]
        [SerializeField] private Transform _outlet;
        [SerializeField] private Color _juiceColor = new Color(0.70f, 0.03f, 0.13f);
        [Tooltip("v74: насколько мимо горловины тары под затвором ещё засчитывается попадание (м) — с крана точно не прицелишься")]
        [SerializeField] private float _catchRadius = 1.3f;
        [SerializeField] private bool _log = true;

        private readonly SyncVar<byte> _state = new SyncVar<byte>();
        private readonly SyncVar<bool> _flowing = new SyncVar<bool>();
        private readonly SyncVar<int> _pomegranateLoad = new SyncVar<int>();
        private readonly SyncVar<int> _pomegranateHits = new SyncVar<int>();

        // Выход из сита, которому пока нет места в основном объёме тары.
        private readonly SyncVar<int> _sieveJuice = new();
        private readonly SyncVar<int> _sievePeel = new();
        internal int SieveJuice => _sieveJuice.Value;
        internal int SievePeel => _sievePeel.Value;

        internal void ServerChangeSieve(int juice, int peel)
        {
            if (!IsServerInitialized) return;
            if (juice != 0) _sieveJuice.Value += juice;
            if (peel != 0) _sievePeel.Value += peel;
        }

        private Cookware _cw;
        private Quaternion _flapBase, _leverBase;
        private bool _based;
        private float _flapA, _leverA;
        private float _acc, _juiceAcc, _pulpAcc;
        private PlovRiceRinser _rinse;
        private MaterialPropertyBlock _streamTint;
        private LineRenderer _stream;
        private static ProductDef _juice, _pulp;

        public GateState State => (GateState)_state.Value;
        private Cookware Cw => _cw != null ? _cw : (_cw = GetComponent<Cookware>());
        internal int PomegranateLoad => _pomegranateLoad.Value;
        internal int PomegranateHits => _pomegranateHits.Value;

        public override void OnStartNetwork()
        {
            base.OnStartNetwork();
            _rinse = GetComponent<PlovRiceRinser>();
            if (Cw != null && !TryGetComponent<SherbetPress>(out _)) gameObject.AddComponent<SherbetPress>();
        }

        internal void ServerSetPomegranateLoad(int count, int hits)
        {
            if (!IsServerInitialized) return;
            if (_pomegranateLoad.Value != count)
            {
                _pomegranateLoad.Value = count;
                if (_log) Debug.Log($"[Шербет] гранатов в чаше: {count}, осталось ударов: {hits}", this);
            }
            if (_pomegranateHits.Value != hits) _pomegranateHits.Value = hits;
        }

        public Vector3 Outlet
        {
            get
            {
                if (_outlet != null) return _outlet.position;
                CookwareCavity cav = GetComponent<CookwareCavity>();
                Vector3 b = cav != null ? cav.BottomWorld : transform.position;
                return b - transform.up * 0.45f;
            }
        }

        private static ProductDef Find(ref ProductDef cache, string title)
        {
            if (cache != null) return cache;
            FoodDatabase db = FoodDatabase.Instance;
            if (db == null) return null;
            for (int id = 1; id < 4096; id++) { ProductDef d = db.Get((ushort)id); if (d != null && d.Title == title) { cache = d; break; } }
            return cache;
        }

        // ───────────────────────── РЫЧАГ ─────────────────────────

        /// <summary>v181: прямое серверное управление механическим затвором рюмки (для бригады монолитчиков).</summary>
        public void ServerSetGate(GateState target)
        {
            if (!IsServerInitialized) return;
            byte val = (byte)target;
            if (_state.Value == val) return;
            _state.Value = val;
            RpcClank(Outlet);
        }

        /// <summary>F по рычагу (через RyumkaGateLever). Сервер.</summary>
        public void ServerToggle()
        {
            if (_rinse != null && _rinse.isActiveAndEnabled && _rinse.HasRice)
            {
                _state.Value = (byte)(State == GateState.Closed ? GateState.Half : GateState.Closed);
                if (State == GateState.Closed)
                {
                    _rinse.OnGateClosed();
                    _flowing.Value = false;
                }
                RpcClank(Outlet);
                return;
            }
            byte next = (byte)((_state.Value + 1) % 3);
            _state.Value = next;
            if (_log) Debug.Log($"[Затвор рюмки] {(next == 0 ? "ЗАКРЫТ" : next == 1 ? "НАПОЛОВИНУ — стекает сок" : "ОТКРЫТ — бей кувалдой по рюмке, жмых упадёт")}", this);
            RpcClank(Outlet);
        }

        [ObserversRpc]
        private void RpcClank(Vector3 at) => CCPowderFx.Hit(at, Vector3.up, new Color(0.55f, 0.5f, 0.45f), 0.12f, 0.35f, 0.4f);

        // ───────────────────────── КУВАЛДА ─────────────────────────

        public void ServerHammerHit(Vector3 point, Vector3 dir)
        {
            Cookware cw = Cw;
            if (cw == null) return;
            if (State != GateState.Open)
            {
                RpcClank(point);
                if (_log) Debug.Log("[Затвор рюмки] бум! затвор не открыт — открой рычагом до конца (F ×2)", this);
                return;
            }
            ProductDef pulp = Find(ref _pulp, CookRecipeBook.Mors.Pulp);
            ProductDef crushed = MorsCrush.Crushed;
            int n = 0;
            ushort pid = 0; FoodState st = FoodState.None;
            if (pulp != null && cw.CountOf(pulp.Id) > 0) { pid = pulp.Id; st = pulp.StartState; n = cw.ServerTake(pulp.Id, cw.CountOf(pulp.Id)); }
            else if (crushed != null && cw.CountOf(crushed.Id) > 0) { pid = crushed.Id; st = crushed.StartState; n = cw.ServerTake(crushed.Id, cw.CountOf(crushed.Id)); }
            if (n == 0 && SherbetAssets.Get is SherbetAssets art && art.Pomace != null)
            {
                pid = art.Pomace.Id;
                st = FoodState.Pieces;
                n = cw.ServerTake(pid, cw.CountOf(pid));
                n += SievePeel;
                ServerChangeSieve(0, -SievePeel);
            }
            if (n <= 0) { RpcClank(point); if (_log) Debug.Log("[Затвор рюмки] бум! жмыха в рюмке нет", this); return; }
            Vector3 o = Outlet;
            Cookware below = TaraBelow(o);
            if (below != null)
            {
                int put = below.ServerAddContent(pid, st, n, 0, true);
                RpcDump(o, below.MouthPoint);
                if (_log) Debug.Log($"[Затвор рюмки] бум! жмых комом ({put} порц.) → «{below.Def?.Title ?? below.name}»", this);
            }
            else
            {
                Vector3 land = Floor(o);
                cw.ServerSpillOverAt(pid, st, n, 0, o, -transform.up, land);
                if (_log) Debug.Log($"[Затвор рюмки] бум! жмых комом ({n} порц.) на пол — подставь бетономешалку под затвор", this);
            }
            cw.ServerAgitate(1f);
        }

        [ObserversRpc]
        private void RpcDump(Vector3 from, Vector3 to)
        {
            LiquidFx.Splash(to + Vector3.up * 0.1f, Vector3.up, new Color(0.38f, 0.06f, 0.09f), 18, 0.06f, 2f);
            CCPowderFx.Hit(from, Vector3.down, new Color(0.38f, 0.06f, 0.09f), 0.25f, 1f, 0.6f);
        }

        // ───────────────────────── СЛИВ СОКА ─────────────────────────

        private void Update()
        {
            AnimateParts();
            DrawStream();
            if (IsServerInitialized) ServerTick(Time.deltaTime);
        }

        private void ServerTick(float dt)
        {
            Cookware cw = Cw;
            if (cw == null) return;
            if (_rinse != null && _rinse.isActiveAndEnabled && _rinse.HasRice)
            {
                _acc = 0f;
                bool draining = State != GateState.Closed && _rinse.Water > 0 && _rinse.CleanVessel;
                if (draining)
                {
                    int removed = _rinse.ServerDrain(dt, _drainRate, out ProductDef water);
                    if (removed > 0 && water != null) JuiceOut(cw, water, removed);
                }
                _flowing.Value = draining && _rinse.Water > 0;
                return;
            }
            bool flow = false;
            if (State != GateState.Closed)
            {
                ProductDef crushed = MorsCrush.Crushed;
                ProductDef juice = Find(ref _juice, CookRecipeBook.Mors.Juice);
                ProductDef pulp = Find(ref _pulp, CookRecipeBook.Mors.Pulp);
                if (juice != null && pulp != null)
                {
                    bool haveCrushed = crushed != null && cw.CountOf(crushed.Id) > 0;
                    bool haveJuice = cw.CountOf(juice.Id) > 0;
                    flow = haveCrushed || haveJuice;
                    if (flow)
                    {
                        _acc += dt * _drainRate;
                        while (_acc >= 1f)
                        {
                            _acc -= 1f;
                            if (crushed != null && cw.CountOf(crushed.Id) > 0)
                            {
                                cw.ServerTake(crushed.Id, 1);
                                _juiceAcc += CookRecipeBook.Mors.JuiceShare;
                                _pulpAcc += 1f - CookRecipeBook.Mors.JuiceShare;
                            }
                            else if (cw.CountOf(juice.Id) > 0) { cw.ServerTake(juice.Id, 1); _juiceAcc += 1f; }
                            else break;
                            int jp = Mathf.FloorToInt(_juiceAcc + 1e-4f);
                            if (jp > 0) { _juiceAcc -= jp; JuiceOut(cw, juice, jp); }
                            int pp = Mathf.FloorToInt(_pulpAcc + 1e-4f);
                            if (pp > 0) { _pulpAcc -= pp; cw.ServerAddContent(pulp.Id, pulp.StartState, pp, 0, false); }
                        }
                    }
                    else { _acc = 0f; }
                }
            }
            if (_flowing.Value != flow) _flowing.Value = flow;
        }

        private void JuiceOut(Cookware cw, ProductDef juice, int n)
        {
            Vector3 o = Outlet;
            Cookware below = TaraBelow(o);
            if (below != null && below != cw && below.IsServerInitialized && below.Def != null &&
                !(below.TryGetComponent(out PotLidSocket lid) && lid.HasLid))
            {
                n -= below.ServerAddContent(juice.Id, juice.StartState, n, 0, true);
                if (n <= 0) return;
            }
            CookwareSpill spill = cw.GetComponent<CookwareSpill>();
            LiquidPuddle prefab = spill != null ? spill.PuddlePrefab : LiquidPuddle.DefaultPrefab;
            if (prefab != null) LiquidPuddle.ServerAddAt(prefab, juice.Id, Floor(o), n);
        }

        private static readonly RaycastHit[] _down = new RaycastHit[48];

        /// <summary>
        /// v75: тара под затвором. Сначала — что РЕАЛЬНО под рюмкой: толстый луч вниз (радиус Catch Radius) ловит любую часть тары
        /// или машины с тарой (барабан бетоновоза, кузов, ведро) — попал в неё, значит в неё и льём/падает. Нет — по горловинам рядом.
        /// </summary>
        private Cookware TaraBelow(Vector3 o)
        {
            int n = Physics.SphereCastNonAlloc(o + Vector3.up * 0.3f, Mathf.Max(0.3f, _catchRadius * 0.6f), Vector3.down, _down, 10f, ~0, QueryTriggerInteraction.Collide);
            Cookware hitBest = null;
            float hitD = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                Collider col = _down[i].collider;
                if (col == null || col.transform.IsChildOf(transform)) continue;
                Cookware c = col.GetComponentInParent<Cookware>();
                if (c == null)
                {
                    CCConcreteTruckVehicle truck = col.GetComponentInParent<CCConcreteTruckVehicle>();
                    if (truck != null) c = truck.cookware;
                }
                if (c == null || c == Cw || c.transform.IsChildOf(transform) || c.Def == null) continue;
                if (c.GetComponent<FoodPiece>() != null) continue;
                float d = _down[i].distance;
                if (d < hitD) { hitD = d; hitBest = c; }
            }
            if (hitBest != null) return hitBest;
            return TaraByMouth(o);
        }

        private Cookware TaraByMouth(Vector3 o)
        {
            Cookware best = null;
            float bestY = float.MinValue;
            foreach (Cookware c in Cookware.All)
            {
                if (c == null || c == Cw || c.transform.IsChildOf(transform)) continue;
                Vector3 m = c.MouthPoint;
                if (m.y > o.y + 0.05f || m.y < o.y - 6f) continue;
                float r = _catchRadius;
                if (c.InsideVolume != null) { Bounds b = c.InsideVolume.bounds; r = Mathf.Max(r, Mathf.Max(b.extents.x, b.extents.z) * 1.5f); }
                if (new Vector2(m.x - o.x, m.z - o.z).magnitude > r) continue;
                if (m.y > bestY) { bestY = m.y; best = c; }
            }
            return best;
        }

        private Vector3 Floor(Vector3 o)
        {
            foreach (RaycastHit h in Physics.RaycastAll(o, Vector3.down, 8f, ~0, QueryTriggerInteraction.Ignore))
                if (!h.collider.transform.IsChildOf(transform)) return h.point;
            return o + Vector3.down * 1f;
        }

        // ───────────────────────── ВИД ─────────────────────────

        private void AnimateParts()
        {
            if (!_based)
            {
                _based = true;
                if (_flap != null) _flapBase = _flap.localRotation;
                if (_lever != null) _leverBase = _lever.localRotation;
            }
            float tf = State == GateState.Open ? _flapOpen : State == GateState.Half ? _flapHalf : 0f;
            float tl = State == GateState.Open ? _leverOpen : State == GateState.Half ? _leverHalf : 0f;
            float k = 1f - Mathf.Exp(-_animSpeed * Time.deltaTime);
            _flapA = Mathf.Lerp(_flapA, tf, k);
            _leverA = Mathf.Lerp(_leverA, tl, k);
            if (_flap != null) _flap.localRotation = _flapBase * Quaternion.AngleAxis(_flapA, _axis);
            if (_lever != null) _lever.localRotation = _leverBase * Quaternion.AngleAxis(_leverA, _axis);
        }

        private void DrawStream()
        {
            if (!_flowing.Value) { if (_stream != null) _stream.enabled = false; return; }
            if (_stream == null)
            {
                var go = new GameObject("Juice Stream (auto)");
                go.transform.SetParent(transform, false);
                _stream = go.AddComponent<LineRenderer>();
                _stream.useWorldSpace = true;
                _stream.positionCount = 4;
                _stream.generateLightingData = true;
                _stream.widthMultiplier = 0.07f;
                Material juice = MorsArt.StreamMaterial;
                if (juice != null) _stream.sharedMaterial = juice;
                else
                {
                    Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
                    if (sh == null) sh = Shader.Find("Sprites/Default");
                    var m = new Material(sh);
                    if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", _juiceColor);
                    m.color = _juiceColor;
                    _stream.sharedMaterial = m;
                }
                _stream.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            bool washing = _rinse != null && _rinse.HasRice;
            Color tint = washing ? Color.Lerp(new Color(.54f, .8f, .95f), Color.white, _rinse.Cloud) : _juiceColor;
            if (washing)
            {
                _streamTint ??= new MaterialPropertyBlock();
                _streamTint.SetColor("_BaseColor", tint);
                _streamTint.SetColor("_Color", tint);
                _stream.SetPropertyBlock(_streamTint);
            }
            else _stream.SetPropertyBlock(null);
            _stream.enabled = true;
            Vector3 o = Outlet;
            Cookware below = TaraBelow(o);
            Vector3 end = below != null ? below.MouthPoint : Floor(o);
            _stream.SetPosition(0, o);
            if (below != null)
            {
                var liquid = below.GetComponentInChildren<CookwareLiquidVisual>();
                if (liquid != null && liquid.TryGetSurfaceY(new Vector3(o.x,end.y,o.z),out float level))
                    end.y = level;
            }
            Vector3 landing=new Vector3(o.x,end.y,o.z);
            float taper=Mathf.Min(.011f,Vector3.Distance(o,landing)*.025f);
            _stream.SetPosition(1,Vector3.Lerp(o,landing,.38f)+transform.right*(Mathf.Sin(Time.time*6f)*taper));
            _stream.SetPosition(2,Vector3.Lerp(o,landing,.76f)+transform.right*(Mathf.Sin(Time.time*6f-.65f)*taper));
            _stream.SetPosition(3,landing);
            if (Random.value < Time.deltaTime * 6f) LiquidFx.Splash(new Vector3(o.x, end.y + 0.03f, o.z), Vector3.up, tint, 6, 0.03f, 1.2f);
        }

        // ───────────────────────── ПОДСКАЗКА ─────────────────────────

        private static GUIStyle _style;

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            Cookware cw = Cw;
            Camera cam = Camera.main;
            if (cw == null || cam == null) return;
            Vector3 w = Outlet + Vector3.up * 0.2f;
            if ((w - cam.transform.position).sqrMagnitude > 5f * 5f) return;
            Vector3 sp = cam.WorldToScreenPoint(w);
            if (sp.z <= 0f) return;
            ProductDef pulp = Find(ref _pulp, CookRecipeBook.Mors.Pulp), juice = Find(ref _juice, CookRecipeBook.Mors.Juice);
            ProductDef crushed = MorsCrush.Crushed;
            int nc = crushed != null ? cw.CountOf(crushed.Id) : 0, np = pulp != null ? cw.CountOf(pulp.Id) : 0, nj = juice != null ? cw.CountOf(juice.Id) : 0;
            string st = State == GateState.Closed ? "ЗАКРЫТ" : State == GateState.Half ? "НАПОЛОВИНУ" : "ОТКРЫТ";
            string next = State == GateState.Closed ? (nc > 0 ? "F — наполовину: стечёт сок" : "F — наполовину")
                        : State == GateState.Half ? (_flowing.Value ? "течёт сок…" : np > 0 ? "сок стёк — F ещё раз: открыть" : "F — открыть")
                        : (np > 0 || nc > 0 ? "бей КУВАЛДОЙ по рюмке — жмых упадёт" : "F — закрыть");
            string sherbet = cw.TryGetComponent(out SherbetPress press) ? press.DescribeGate() : null;
            string text = sherbet != null ? $"Затвор: {st} · {sherbet}" : $"Затвор: {st}  ·  давленая {nc} · сок {nj} · жмых {np}  ·  {next}";
            if (_rinse != null && _rinse.isActiveAndEnabled && _rinse.HasRice)
                text = $"Затвор: {st} · " + _rinse.Hint();
            if (_style == null) _style = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.MiddleCenter, fontSize = 13, richText = true };
            Vector2 size = _style.CalcSize(new GUIContent(text));
            GUI.Box(new Rect(sp.x - size.x * 0.5f - 4f, Screen.height - sp.y - size.y, size.x + 8f, size.y + 4f), text, _style);
        }

#if UNITY_EDITOR
        /// <summary>Меню рюмки: проставить детали.</summary>
        public void EditorSetParts(Transform flap, Transform lever)
        {
            _flap = flap; _lever = lever;
            UnityEditor.EditorUtility.SetDirty(this);
        }
#endif
    }
}
