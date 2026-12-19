using System.Collections.Generic;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Crews
{
    /// <summary>
    /// РАБОЧИЙ КРАН БРИГАД (v106). Стоит у угла дома, мачта привязана к этажам. Подаёт материалы с земли на крышу:
    ///   поддоны на земле (CCMaterialStock, роль Ground, пополняются сами) → крюк → площадка на крыше (Pads, роль Delivery) →
    ///   дальше носильщики разносят по складам у дома.
    /// С котами: стропальщик (Rigger) на земле подходит к поддону и цепляет груз на крюк; приёмщик (Receiver) на крыше
    /// подходит к площадке и снимает груз. Нет кота / не дошёл за 8 с — кран работает сам (чтобы стройка не встала).
    ///
    /// Вид: МОДЕЛЬ (поля Slew/Trolley/RopeTop — ставит меню «6. Краны бригад из выделенных моделей») или, если их нет, —
    /// простые блоки. Крюк и трос — всегда свои. Сервер решает и двигает; угол поворота, вылет тележки, длина троса и груз —
    /// по сети, у клиентов плавно. Мачта — с коллайдером (игрок и коты в неё упираются).
    /// </summary>
    [DisallowMultipleComponent, RequireComponent(typeof(NetworkObject))]
    public sealed class CCWorkCrane : NetworkBehaviour
    {
        [Header("Размеры (м)")]
        [Min(4f)] public float MastHeight = 20f;
        [Min(3f)] public float JibLength = 14f;
        [Min(1f)] public float CounterJib = 4f;
        [Min(0.5f)] public float MinRadius = 2f;

        [Header("Работа")]
        [Tooltip("Поддоны на земле (роль Ground): откуда кран берёт")]
        public List<CCMaterialStock> Pallets = new List<CCMaterialStock>();
        [Tooltip("Площадка на крыше (роль Delivery): куда кран кладёт; отсюда носильщики разносят по складам")]
        public List<CCMaterialStock> Pads = new List<CCMaterialStock>();
        [Tooltip("Кот-стропальщик на земле (цепляет груз)")]
        public CCCrewCat Rigger;
        [Tooltip("v112: возить материал на склад деталей наверху (выкл — только монтаж: деталь с поддона прямо к месту)")]
        public bool FeedPads = true;
        [Tooltip("Кот-приёмщик на крыше (снимает груз)")]
        public CCCrewCat Receiver;
        [Range(1, 8)] public int LoadUnits = 3;
        public float SlewSpeed = 28f;
        public float TrolleySpeed = 2.5f;
        public float HoistSpeed = 3f;
        public float HookSeconds = 2f;
        public float UnhookSeconds = 1.6f;
        [Tooltip("Ждать кота у крюка не дольше, с")]
        public float WaitCat = 8f;

        [Header("Модель (пусто — кран из блоков)")]
        [Tooltip("Поворотная часть модели (вращается вокруг вертикали)")]
        public Transform Slew;
        [Tooltip("Каретка (ездит вдоль стрелы)")]
        public Transform Trolley;
        [Tooltip("Точка, откуда свисает трос (низ роликов каретки)")]
        public Transform RopeTop;
        [Tooltip("Направление стрелы в осях поворотной части")]
        public Vector3 JibLocalDir = Vector3.forward;
        [Tooltip("Ход каретки от оси башни, м (мир): x — ближе всего, y — дальше всего")]
        public Vector2 TrolleyRange = new Vector2(2f, 14f);

        [Header("Монтаж (v110)")]
        [Tooltip("Стройка, детали которой кран подаёт к месту (пусто — ближайшая)")]
        public CCHouseBuild Site;
        [Tooltip("Над местом монтажа кран ждёт котов на такой высоте над деталью, м")]
        public float HoverUp = 1.6f;
        [Tooltip("Медленное опускание на место: доля обычной скорости троса")]
        [Range(0.05f, 1f)] public float SlowFactor = 0.22f;

        [Header("Вид")]
        public Color Paint = new Color(1f, 0.72f, 0.08f);
        [Tooltip("Точки крепления мачты к дому (мир) — по этажам; ставит сборка")]
        public List<Vector3> Ties = new List<Vector3>();
        public bool Log = true;

        private readonly SyncVar<float> _slew = new SyncVar<float>(0f);
        private readonly SyncVar<float> _trolley = new SyncVar<float>(4f);
        private readonly SyncVar<float> _rope = new SyncVar<float>(3f);
        private readonly SyncVar<byte> _cargo = new SyncVar<byte>((byte)CCCargo.None);
        private readonly SyncVar<byte> _units = new SyncVar<byte>(0);
        private readonly SyncVar<int> _instPiece = new SyncVar<int>(-1);      // деталь на крюке (монтаж) — у всех копия детали

        private enum St : byte { Idle, ToPallet, LowerPallet, Hooking, RaisePallet, ToPad, LowerPad, Unhooking, RaisePad,
                                 InstToPiece, InstDown, InstHover, InstLower, InstDocked,
                                 CustomToPick, CustomLowerPick, CustomRaisePick, CustomToDrop, CustomLowerDrop, CustomHoldAtDrop }

        /// <summary>Монтаж: где кран сейчас (для котов-монтажников).</summary>
        public enum InstallState { None, Fetching, Coming, Hover, Lowering, Docked }
        public InstallState Install { get; private set; }
        private bool _installing, _instGo, _instRelease;
        private int _instIdx = -1;
        private CCHouseBuild _instSite;
        private float _instTopY, _holdUntil, _instWait;
        private Transform _clone;
        private int _shownPiece = -1;
        private float _cloneDrop;

        // v181: перенос внешнего груза (рюмка бетона или сменный бетоновоз на TruckSwapZone) — не мешает монтажникам!
        private bool _customActive, _customCarried, _customHoldAtDrop;
        private Transform _customObj;
        private Vector3 _customAttachLocal;
        private Vector3 _customDropWorld;
        private float _customTravelClearY;
        private Quaternion _customSavedRot;

        public bool CustomActive => _customActive;
        public bool CustomCarrying => _customActive && _customCarried;
        public bool CustomAtDrop => _customActive && _st == St.CustomHoldAtDrop;
        public Vector3 HookWorldPos => _hookT != null ? _hookT.position : transform.position;

        public static readonly List<CCWorkCrane> All = new List<CCWorkCrane>();
        private void OnEnable() { if (!All.Contains(this)) All.Add(this); }
        private void OnDisable() { All.Remove(this); }
        private St _st;
        private float _t, _wait, _next;
        private CCMaterialStock _from, _to;
        private int _n;
        private bool _catWorking;
        private Vector3 _riggerHome, _receiverHome;
        private bool _homes;

        // вид
        private Transform _slewT, _trolleyT, _hookT, _loadT;
        private bool _model;
        private float _yaw0, _t0;
        private Quaternion _slewRot0;
        private Vector3 _jibWorld0, _trolleyLocal0;
        private LineRenderer _cable;
        private float _dSlew, _dTrolley, _dRope;
        private byte _shownCargo = 255, _shownUnits = 255;
        private static readonly Dictionary<Color, Material> s_mats = new Dictionary<Color, Material>();

        private Vector3 Pivot => _model ? Slew.position : transform.position + Vector3.up * MastHeight;
        /// <summary>Ось поворота крана (верх башни), мир.</summary>
        public Vector3 Tower => Pivot;
        /// <summary>Высота верха троса (выше крюк не поднимется), мир.</summary>
        public float HookTopY => RopeTopY;
        private float RMin => _model ? TrolleyRange.x : MinRadius;
        private float RMax => _model ? TrolleyRange.y : JibLength;
        private float RopeTopY => _model ? RopeTop.position.y : (_trolleyT != null ? _trolleyT.position.y : Pivot.y);

        // ───────── сеть ─────────

        private void Awake()
        {
            _model = Slew != null && Trolley != null && RopeTop != null;
            if (_model)
            {
                _jibWorld0 = Slew.TransformDirection(JibLocalDir); _jibWorld0.y = 0f; _jibWorld0.Normalize();
                _yaw0 = Mathf.Atan2(_jibWorld0.x, _jibWorld0.z) * Mathf.Rad2Deg;
                _slewRot0 = Slew.rotation;
                _trolleyLocal0 = Slew.InverseTransformPoint(Trolley.position);
                Vector3 t = Trolley.position - Slew.position; t.y = 0f;
                _t0 = Vector3.Dot(t, _jibWorld0);
                _dSlew = _yaw0; _dTrolley = _t0;
                Transform old = transform.Find("Крюк бригад");
                if (old != null) Destroy(old.gameObject);
                var root = new GameObject("Крюк бригад").transform;
                root.SetParent(transform, false);
                Vector3 ls = transform.lossyScale;                                   // модель может быть уменьшена — крюк и крепления в метрах
                root.localScale = new Vector3(1f / Mathf.Max(1e-4f, ls.x), 1f / Mathf.Max(1e-4f, ls.y), 1f / Mathf.Max(1e-4f, ls.z));
                root.rotation = Quaternion.identity;
                BuildHook(root);
                BuildTies(root);
            }
            else BuildLook();
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            _st = St.Idle; _next = Time.time + 1f;
            if (_model) { _slew.Value = _yaw0; _trolley.Value = _t0; }
            if (Pads.Count > 0 && Pads[0] != null) { Aim(Pads[0].transform.position, out float s0, out float r0, out _); _slew.Value = s0; _trolley.Value = r0; }
            _rope.Value = TravelRope();
        }

        private void Update()
        {
            if (IsServerInitialized) ServerStep();
            Show();
        }

        // ───────── сервер: работа ─────────

        private float TravelRope()
        {
            float top = transform.position.y;
            foreach (CCMaterialStock p in Pads) if (p != null) top = Mathf.Max(top, p.transform.position.y);
            if (_installing) top = Mathf.Max(top, _instTopY + 1f);
            if (_customActive) top = Mathf.Max(top, _customTravelClearY);
            return Mathf.Max(1.5f, RopeTopY - (top + 3.5f));
        }

        private float RopeTo(CCMaterialStock s) => Mathf.Max(1f, RopeTopY - (s.transform.position.y + 0.9f));

        private bool Aim(Vector3 p, out float slew, out float trolley, out bool inReach)
        {
            Vector3 v = p - Pivot; v.y = 0f;
            slew = Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg;
            float d = v.magnitude;
            inReach = d <= RMax + 0.5f;
            trolley = Mathf.Clamp(d, RMin, RMax);
            return inReach;
        }

        private bool Move(float slew, float trolley, float rope, bool ropeFirst)
        {
            float dt = Time.deltaTime;
            float travel = TravelRope();
            if (ropeFirst && _rope.Value > travel + 0.05f)
            {
                _rope.Value = Mathf.MoveTowards(_rope.Value, travel, HoistSpeed * dt);
                return false;
            }
            _slew.Value = Mathf.MoveTowardsAngle(_slew.Value, slew, SlewSpeed * dt);
            _trolley.Value = Mathf.MoveTowards(_trolley.Value, trolley, TrolleySpeed * dt);
            _rope.Value = Mathf.MoveTowards(_rope.Value, rope, HoistSpeed * dt);
            return Mathf.Abs(Mathf.DeltaAngle(_slew.Value, slew)) < 0.3f && Mathf.Abs(_trolley.Value - trolley) < 0.03f && Mathf.Abs(_rope.Value - rope) < 0.03f;
        }

        private void ServerStep()
        {
            if (!_homes)
            {
                _homes = true;
                if (Rigger != null) { _riggerHome = Rigger.transform.position; Rigger.ServerSetBrigade(2); Rigger.Status = "стропальщик крана"; }
                if (Receiver != null) { _receiverHome = Receiver.transform.position; Receiver.ServerSetBrigade(2); Receiver.Status = "приёмщик крана"; }
            }
            switch (_st)
            {
                case St.Idle:
                    if (Time.time < _next || Time.time < _holdUntil) return;
                    _next = Time.time + 1f;
                    if (FeedPads) TryStartJob();
                    break;
                case St.ToPallet:
                    if (!Alive()) return;
                    Aim(_from.transform.position, out float s1, out float t1, out _);
                    if (Move(s1, t1, TravelRope(), true)) { _st = St.LowerPallet; }
                    break;
                case St.LowerPallet:
                    if (!Alive()) return;
                    if (Move(_slew.Value, _trolley.Value, RopeTo(_from), false)) { _st = St.Hooking; _wait = Time.time + WaitCat; _catWorking = false; }
                    break;
                case St.Hooking:
                    if (!Alive()) return;
                    if (CatStep(Rigger, CCCrewActivity.CraneHook, HookSeconds))
                    {
                        int want = _n, got = 0;
                        for (int i = 0; i < want; i++) if (_from.ServerTake()) got++;
                        if (got < want) CancelPut(want - got);
                        _n = got;
                        if (_n == 0) { if (_installing) EndInstall(); _st = St.RaisePad; break; }
                        if (_installing) _instPiece.Value = _instIdx;                      // на крюке — сама деталь
                        else { _cargo.Value = (byte)_from.Cargo; _units.Value = (byte)_n; }
                        Wave(Rigger);
                        _st = St.RaisePallet;
                    }
                    break;
                case St.RaisePallet:
                    if (Move(_slew.Value, _trolley.Value, TravelRope(), false)) { if (_installing) { _st = St.InstToPiece; Install = InstallState.Coming; } else _st = St.ToPad; }
                    break;
                case St.InstToPiece:
                {
                    if (!InstAlive()) return;
                    CCHouseBuild.Piece p = _instSite.Pieces[_instIdx];
                    Aim(p.Bounds.center, out float s3, out float t3, out _);
                    if (Move(s3, t3, TravelRope(), true)) _st = St.InstDown;
                    break;
                }
                case St.InstDown:
                    if (!InstAlive()) return;
                    if (Move(_slew.Value, _trolley.Value, Mathf.Max(0.5f, DockRope() - HoverUp), false)) { _st = St.InstHover; Install = InstallState.Hover; _instWait = Time.time + 180f; }   // v113: ждёт котов (не опускает сам)
                    break;
                case St.InstHover:
                    if (!InstAlive()) return;
                    if (_instGo || Time.time > _instWait) { _st = St.InstLower; Install = InstallState.Lowering; }
                    break;
                case St.InstLower:
                {
                    if (!InstAlive()) return;
                    float dock = DockRope();
                    _rope.Value = Mathf.MoveTowards(_rope.Value, dock, HoistSpeed * SlowFactor * Time.deltaTime);
                    if (Mathf.Abs(_rope.Value - dock) < 0.01f) { _st = St.InstDocked; Install = InstallState.Docked; _instWait = Time.time + 120f; }
                    break;
                }
                case St.InstDocked:
                    if (_instRelease) { EndInstall(); _st = St.RaisePad; break; }      // коты отцепили — деталь уже стоит
                    // v123: деталь уже «построена» котами (пристыковали) — это не отмена: ждать, пока отцепят крюк
                    if (_instSite != null && _instIdx >= 0 && _instIdx < _instSite.Pieces.Count && _instSite.Pieces[_instIdx].Built)
                    { if (Time.time > _instWait) { EndInstall(); _st = St.RaisePad; } break; }
                    if (!InstAlive()) return;
                    if (Time.time > _instWait)
                    {
                        if (!_instRelease && _from != null) _from.ServerPut();           // никто не принял — деталь «вернулась» на поддон
                        EndInstall();
                        _st = St.RaisePad;
                    }
                    break;
                case St.ToPad:
                    if (_to == null) { Drop(); return; }
                    Aim(_to.transform.position, out float s2, out float t2, out _);
                    if (Receiver != null && !Receiver.Busy && _st == St.ToPad && !_catWorking) { Receiver.GoTo(_to.ApproachPoint(Receiver.Position, 1)); _catWorking = true; }
                    if (Move(s2, t2, TravelRope(), true)) { _st = St.LowerPad; _catWorking = false; }
                    break;
                case St.LowerPad:
                    if (_to == null) { Drop(); return; }
                    if (Move(_slew.Value, _trolley.Value, RopeTo(_to), false)) { _st = St.Unhooking; _wait = Time.time + WaitCat; _catWorking = false; }
                    break;
                case St.Unhooking:
                    if (_to == null) { Drop(); return; }
                    if (CatStep(Receiver, CCCrewActivity.CraneUnhook, UnhookSeconds))
                    {
                        int put = 0;
                        for (int i = 0; i < _n; i++) if (_to.ServerPut()) put++;
                        if (Log) Debug.Log($"[Кран] «{name}»: поднял {CCCrew.Name((CCCargo)_cargo.Value)} ×{put} на крышу", this);
                        _cargo.Value = (byte)CCCargo.None; _units.Value = 0; _n = 0;
                        Wave(Receiver);
                        _st = St.RaisePad;
                    }
                    break;
                case St.RaisePad:
                    if (Move(_slew.Value, _trolley.Value, TravelRope(), false)) { _st = St.Idle; _next = Time.time + 0.5f; }
                    break;

                // ───────── v181: Перенос внешнего груза (рюмка бетона / сменный бетоновоз) ─────────
                case St.CustomToPick:
                    if (_customObj == null) { ServerCustomRelease(); break; }
                    Aim(_customObj.TransformPoint(_customAttachLocal), out float cs1, out float ct1, out _);
                    if (Move(cs1, ct1, TravelRope(), true)) _st = St.CustomLowerPick;
                    break;
                case St.CustomLowerPick:
                {
                    if (_customObj == null) { ServerCustomRelease(); break; }
                    Vector3 pickPt = _customObj.TransformPoint(_customAttachLocal);
                    float pickRope = Mathf.Max(1.0f, RopeTopY - (pickPt.y + 0.35f));
                    if (Move(_slew.Value, _trolley.Value, pickRope, false))
                    {
                        _customCarried = true;
                        _customSavedRot = _customObj.rotation;
                        _st = St.CustomRaisePick;
                    }
                    break;
                }
                case St.CustomRaisePick:
                    if (_customObj == null) { ServerCustomRelease(); break; }
                    if (Move(_slew.Value, _trolley.Value, TravelRope(), false)) _st = St.CustomToDrop;
                    break;
                case St.CustomToDrop:
                    if (_customObj == null) { ServerCustomRelease(); break; }
                    Aim(_customDropWorld, out float cs2, out float ct2, out _);
                    if (Move(cs2, ct2, TravelRope(), true)) _st = St.CustomLowerDrop;
                    break;
                case St.CustomLowerDrop:
                {
                    if (_customObj == null) { ServerCustomRelease(); break; }
                    float dropRope = Mathf.Max(1.0f, RopeTopY - (_customDropWorld.y + 0.35f));
                    if (Move(_slew.Value, _trolley.Value, dropRope, false) && Mathf.Abs(_dRope - dropRope) < 0.18f)
                    {
                        if (_customHoldAtDrop) _st = St.CustomHoldAtDrop;
                        else ServerCustomRelease();
                    }
                    break;
                }
                case St.CustomHoldAtDrop:
                    // держим груз в точке (например, рюмка льёт бетон над опалубкой или смена бетоновоза!)
                    if (_customObj == null) ServerCustomRelease();
                    break;
            }
        }

        private void TryStartJob()
        {
            CCMaterialStock bestPad = null, bestPallet = null; float bestNeed = 0f;
            foreach (CCMaterialStock pad in Pads)
            {
                if (pad == null || !pad.IsServerInitialized || pad.Room <= 0) continue;
                if (!Aim(pad.transform.position, out _, out _, out bool padReach) || !padReach) continue;
                float need = 1f - pad.Count / (float)Mathf.Max(1, pad.Max);
                if (need <= bestNeed) continue;
                foreach (CCMaterialStock pal in Pallets)
                {
                    if (pal == null || !pal.IsServerInitialized || pal.Cargo != pad.Cargo || pal.Available <= 0) continue;
                    if (!Aim(pal.transform.position, out _, out _, out bool palReach) || !palReach) continue;
                    bestNeed = need; bestPad = pad; bestPallet = pal; break;
                }
            }
            if (bestPad == null) return;
            int n = Mathf.Min(LoadUnits, Mathf.Min(bestPad.Room, bestPallet.Available));
            int took = 0, put = 0;
            for (int i = 0; i < n; i++) { if (bestPallet.ServerReserveTake()) took++; }
            for (int i = 0; i < took; i++) { if (bestPad.ServerReservePut()) put++; }
            for (int i = put; i < took; i++) bestPallet.ServerCancelTake();
            if (put == 0) return;
            _from = bestPallet; _to = bestPad; _n = put;
            _st = St.ToPallet;
            if (Rigger != null && !Rigger.Busy) { Rigger.GoTo(_from.ApproachPoint(Rigger.Position, 0)); Rigger.Status = "идёт к поддону"; }
        }

        /// <summary>Кот у крюка: ждём, пока дойдёт (или WaitCat), потом он работает seconds. true — готово.</summary>
        private bool CatStep(CCCrewCat cat, CCCrewActivity act, float seconds)
        {
            bool canUse = cat != null && cat.IsServerInitialized && !cat.LostPath;
            if (!_catWorking)
            {
                bool ready = !canUse || cat.Arrived || Time.time > _wait;
                if (!ready) { if (canUse && cat.Arrived == false && !cat.Busy) cat.Status = "спешит к крюку"; return false; }
                _catWorking = true;
                _t = Time.time + seconds;
                if (canUse && cat.Arrived) { cat.FaceTo(_hookT != null ? _hookT.position : transform.position); cat.ServerSetActivity(act); cat.Status = CCCrew.ActivityName(act); }
                return false;
            }
            if (Time.time < _t) return false;
            _catWorking = false;
            return true;
        }

        private void Wave(CCCrewCat cat)
        {
            if (cat == null || !cat.IsServerInitialized) return;
            cat.ServerSetActivity(CCCrewActivity.Signal);
            cat.Status = "машет крановщику";
            Vector3 home = cat == Rigger ? _riggerHome : _receiverHome;
            StartCoroutine(BackHome(cat, home));
        }

        private System.Collections.IEnumerator BackHome(CCCrewCat cat, Vector3 home)
        {
            yield return new WaitForSeconds(1f);
            if (cat == null) yield break;
            cat.ServerSetActivity(CCCrewActivity.Idle);
            if ((cat.Position - home).sqrMagnitude > 1f && !cat.Busy) cat.GoTo(home);
            cat.Status = cat == Rigger ? "стропальщик крана" : "приёмщик крана";
        }

        private bool Alive()
        {
            if (_from != null && (_to != null || _installing)) return true;
            Drop();
            return false;
        }

        private void CancelPut(int n) { if (_to != null) for (int i = 0; i < n; i++) _to.ServerCancelPut(); }

        // ───────── монтаж: сервер, API для прораба ─────────

        /// <summary>Свободен для монтажа (не возит материал, не монтирует и не занят спецпереносом).</summary>
        public bool InstallFree => IsServerInitialized && _st == St.Idle && !_installing && !_customActive;
        /// <summary>v140: кран чем-то занят (везёт груз, монтирует, возвращается).</summary>
        public bool Busy => _st != St.Idle || _installing || _customActive;

        /// <summary>v181: начать перенос реального объекта сцены (рюмка бетона / сменный бетоновоз) башенным краном.</summary>
        public bool ServerBeginCustomCarry(Transform targetObj, Vector3 attachLocalPoint, Vector3 dropAttachWorldPos, float travelClearY, bool holdAtDrop)
        {
            if (!InstallFree || targetObj == null) return false;
            if (!Reaches(targetObj.position, 1.0f) || !Reaches(dropAttachWorldPos, 1.0f)) return false;
            _customActive = true;
            _customCarried = false;
            _customObj = targetObj;
            _customAttachLocal = attachLocalPoint;
            _customDropWorld = dropAttachWorldPos;
            _customTravelClearY = travelClearY;
            _customHoldAtDrop = holdAtDrop;
            _st = St.CustomToPick;
            if (Log) Debug.Log($"[Кран] «{name}»: спецперенос «{targetObj.name}»", this);
            return true;
        }

        /// <summary>v181: перенаправить уже висящий на крюке объект в следующую точку (например, вернуть пустую рюмку или привезти свежий бетоновоз).</summary>
        public void ServerCustomMoveTo(Vector3 nextDropAttachWorldPos, bool holdThere)
        {
            if (!_customActive || !_customCarried) return;
            _customDropWorld = nextDropAttachWorldPos;
            _customHoldAtDrop = holdThere;
            _st = St.CustomRaisePick;
        }

        /// <summary>v181: отцепить внешний объект и вернуть крюк вверх в режим Idle.</summary>
        public void ServerCustomRelease()
        {
            _customActive = false;
            _customCarried = false;
            _customObj = null;
            _customHoldAtDrop = false;
            _st = St.RaisePad;
        }

        /// <summary>v140: можно ли привезти груз этого вида к точке (есть поддон с ним и стрела достаёт до точки).</summary>
        public bool CanDeliver(CCCargo c, Vector3 at)
        {
            if (!IsServerInitialized || c == CCCargo.None) return false;
            if (!Aim(at, out _, out _, out bool reach) || !reach) return false;
            foreach (CCMaterialStock x in Pallets)
                if (x != null && x.IsServerInitialized && x.Cargo == c && Reaches(x.transform.position, 0.5f)) return true;
            return false;
        }

        /// <summary>v140: сейчас опускает груз в эту кучу (коты могут принять с крюка).</summary>
        public bool LowersTo(CCMaterialStock s) => s != null && !_installing && _to == s && (_st == St.ToPad || _st == St.LowerPad || _st == St.Unhooking);

        /// <summary>v140: заказ из очереди — привезти units единиц с поддона внизу в кучу to (кирпич, раствор) у места работы.</summary>
        public bool ServerBeginDeliver(CCMaterialStock to, int units)
        {
            if (!InstallFree || to == null || !to.IsServerInitialized) return false;
            if (!Aim(to.transform.position, out _, out _, out bool reach) || !reach) return false;
            CCMaterialStock pal = null;
            foreach (CCMaterialStock x in Pallets)
                if (x != null && x.IsServerInitialized && x.Cargo == to.Cargo && x.Available > 0 && Reaches(x.transform.position, 0.5f)) { pal = x; break; }
            if (pal == null) return false;
            int n = Mathf.Min(Mathf.Max(1, units), Mathf.Min(Mathf.Max(1, LoadUnits), Mathf.Min(to.Room, pal.Available)));
            if (n <= 0) return false;
            int took = 0, put = 0;
            for (int i = 0; i < n; i++) if (pal.ServerReserveTake()) took++;
            for (int i = 0; i < took; i++) if (to.ServerReservePut()) put++;
            for (int i = put; i < took; i++) pal.ServerCancelTake();
            if (put == 0) return false;
            _from = pal; _to = to; _n = put;
            _st = St.ToPallet;
            if (Rigger != null && !Rigger.Busy) { Rigger.GoTo(_from.ApproachPoint(Rigger.Position, 0)); Rigger.Status = "цепляет: " + CCCrew.Name(to.Cargo); }
            if (Log) Debug.Log($"[Кран] «{name}»: везёт {CCCrew.Name(to.Cargo)} ×{put} к месту работы", this);
            return true;
        }

        /// <summary>v139: какую деталь сейчас монтирует (−1 — никакую) и на какой стройке.</summary>
        public int InstallPiece => _installing ? _instIdx : -1;
        public CCHouseBuild InstallSite => _installing ? _instSite : null;

        /// <summary>Подержать кран свободным (прораб собирается дать монтаж) — материал не начинать.</summary>
        public void ServerHold(float seconds) { _holdUntil = Mathf.Max(_holdUntil, Time.time + seconds); }

        /// <summary>Достаёт ли стрела до точки и хватит ли высоты над ней.</summary>
        public bool Reaches(Vector3 p, float above = 1.5f)
        {
            Vector3 v = p - Pivot; v.y = 0f;
            float d = v.magnitude;
            return d >= RMin - 0.3f && d <= RMax + 0.3f && RopeTopY > p.y + above + 1f;
        }

        public bool HasPallet(CCCargo c)
        {
            foreach (CCMaterialStock pal in Pallets)
                if (pal != null && pal.IsServerInitialized && pal.Cargo == c && pal.Available > 0 && Reaches(pal.transform.position, 0.5f)) return true;
            return false;
        }

        /// <summary>Начать монтаж детали: взять её с поддона и принести к месту. false — не может.</summary>
        public bool ServerBeginInstall(CCHouseBuild site, int piece)
        {
            if (!InstallFree || site == null || piece < 0 || piece >= site.Pieces.Count) return false;
            CCHouseBuild.Piece p = site.Pieces[piece];
            CCMaterialStock pal = null;
            foreach (CCMaterialStock x in Pallets)
                if (x != null && x.IsServerInitialized && x.Cargo == p.Cargo && x.Available > 0 && Reaches(x.transform.position, 0.5f)) { pal = x; break; }
            if (pal == null || !pal.ServerReserveTake()) return false;
            _from = pal; _to = null; _n = 1;
            _installing = true; _instSite = site; _instIdx = piece; _instGo = _instRelease = false;
            _instTopY = p.Bounds.max.y;
            Install = InstallState.Fetching;
            _st = St.ToPallet;
            if (Rigger != null && !Rigger.Busy) { Rigger.GoTo(_from.ApproachPoint(Rigger.Position, 0)); Rigger.Status = "цепляет деталь: " + p.Label; }
            if (Log) Debug.Log($"[Кран] «{name}»: монтаж {p.Label}", this);
            return true;
        }

        /// <summary>Коты на месте — опускать медленно.</summary>
        public void ServerInstallGo() { if (_installing) _instGo = true; }
        /// <summary>Коты отцепили — кран свободен (деталь построена прорабом).</summary>
        public void ServerInstallRelease() { if (_installing) _instRelease = true; }

        /// <summary>Отмена монтажа (деталь — обратно на поддон, крюк вверх).</summary>
        public void ServerInstallAbort()
        {
            if (!_installing) return;
            if (_from != null)
            {
                if (_instPiece.Value >= 0) _from.ServerPut(); else _from.ServerCancelTake();
            }
            EndInstall();
            _st = St.RaisePad;
        }

        private void EndInstall()
        {
            _installing = false; _instIdx = -1; _instSite = null; _instGo = _instRelease = false;
            _instPiece.Value = -1; _n = 0;
            Install = InstallState.None;
        }

        private bool InstAlive()
        {
            if (_installing && _instSite != null && _instIdx >= 0 && _instIdx < _instSite.Pieces.Count && !_instSite.Pieces[_instIdx].Built) return true;
            if (_installing) { if (_from != null && _instPiece.Value >= 0) _from.ServerPut(); EndInstall(); }
            _st = St.RaisePad;
            return false;
        }

        /// <summary>Длина троса, при которой деталь на крюке стоит ровно на своём месте.</summary>
        private float DockRope()
        {
            CCHouseBuild.Piece p = _instSite.Pieces[_instIdx];
            float hookY = p.Bounds.center.y + p.Bounds.extents.y + 0.35f;
            return Mathf.Max(0.5f, RopeTopY - hookY);
        }

        /// <summary>Что-то пропало (склад удалили) — снять брони, крюк вверх.</summary>
        private void Drop()
        {
            if (_from != null && _cargo.Value == (byte)CCCargo.None) for (int i = 0; i < _n; i++) _from.ServerCancelTake();
            CancelPut(_n);
            _n = 0; _cargo.Value = (byte)CCCargo.None; _units.Value = 0;
            _st = St.RaisePad;
        }

        // ───────── вид (у всех) ─────────

        private static Material Mat(Color c)
        {
            if (s_mats.TryGetValue(c, out Material m) && m != null) return m;
            var tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            m = new Material(tmp.GetComponent<Renderer>().sharedMaterial) { color = c };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (Application.isPlaying) Destroy(tmp); else DestroyImmediate(tmp);
            s_mats[c] = m;
            return m;
        }

        private Transform Box(string n, Transform parent, Vector3 center, Vector3 size, Color c, bool collider = false)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            g.name = n;
            if (!collider) Destroy(g.GetComponent<Collider>());
            g.transform.SetParent(parent, false);
            g.transform.localPosition = center;
            g.transform.localScale = size;
            g.GetComponent<Renderer>().sharedMaterial = Mat(c);
            return g.transform;
        }

        private void BuildLook()
        {
            Transform old = transform.Find("Вид крана");
            if (old != null) Destroy(old.gameObject);
            var root = new GameObject("Вид крана").transform;
            root.SetParent(transform, false);
            Color dark = new Color(0.18f, 0.18f, 0.2f);
            float H = MastHeight;
            Box("Мачта", root, new Vector3(0f, H * 0.5f, 0f), new Vector3(0.9f, H, 0.9f), Paint, true);
            for (float y = 1.5f; y < H - 0.5f; y += 2f) Box("Пояс", root, new Vector3(0f, y, 0f), new Vector3(1f, 0.12f, 1f), dark);
            Box("Опора", root, new Vector3(0f, 0.2f, 0f), new Vector3(2.4f, 0.4f, 2.4f), dark, true);
            BuildTies(root);
            _slewT = new GameObject("Поворот").transform;
            _slewT.SetParent(root, false);
            _slewT.localPosition = new Vector3(0f, H, 0f);
            Box("Стрела", _slewT, new Vector3(0f, 0.3f, JibLength * 0.5f), new Vector3(0.55f, 0.6f, JibLength), Paint);
            Box("Контрстрела", _slewT, new Vector3(0f, 0.25f, -CounterJib * 0.5f), new Vector3(0.5f, 0.5f, CounterJib), Paint);
            Box("Противовес", _slewT, new Vector3(0f, -0.35f, -CounterJib + 0.7f), new Vector3(1.4f, 1.2f, 1.3f), dark);
            Box("Кабина", _slewT, new Vector3(0.95f, -0.6f, 0.5f), new Vector3(1.2f, 1.2f, 1.3f), new Color(0.55f, 0.8f, 0.95f));
            Box("Оголовок", _slewT, new Vector3(0f, 1.6f, 0f), new Vector3(0.45f, 3.2f, 0.45f), Paint);
            _trolleyT = Box("Тележка", _slewT, new Vector3(0f, -0.1f, 4f), new Vector3(0.9f, 0.35f, 0.9f), dark);
            BuildHook(root);
        }

        /// <summary>Крепления мачты к этажам: от оси башни до точки на доме.</summary>
        private void BuildTies(Transform root)
        {
            Color dark = new Color(0.18f, 0.18f, 0.2f);
            Vector3 axis = _model ? Slew.position : transform.position;
            foreach (Vector3 w in Ties)
            {
                Vector3 a = new Vector3(axis.x, w.y, axis.z);
                Vector3 d = w - a;
                if (d.sqrMagnitude < 0.01f) continue;
                var t = Box("Крепление к этажу", root, Vector3.zero, new Vector3(0.22f, 0.22f, d.magnitude), dark);
                t.position = a + d * 0.5f;
                t.rotation = Quaternion.LookRotation(d);
            }
        }

        private void BuildHook(Transform root)
        {
            Color dark = new Color(0.18f, 0.18f, 0.2f);
            _hookT = new GameObject("Крюк").transform;
            _hookT.SetParent(root, false);
            Box("Обойма", _hookT, new Vector3(0f, 0.25f, 0f), new Vector3(0.45f, 0.5f, 0.3f), dark);
            Box("Крюк", _hookT, new Vector3(0f, -0.1f, 0f), new Vector3(0.12f, 0.35f, 0.12f), new Color(0.95f, 0.3f, 0.1f));
            _loadT = new GameObject("Груз").transform;
            _loadT.SetParent(_hookT, false);
            _loadT.localPosition = new Vector3(0f, -0.35f, 0f);
            _cable = _hookT.gameObject.AddComponent<LineRenderer>();
            _cable.positionCount = 2;
            _cable.useWorldSpace = true;
            _cable.startWidth = _cable.endWidth = 0.05f;
            _cable.sharedMaterial = Mat(dark);
            _cable.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        private void Show()
        {
            if (_hookT == null || (!_model && _slewT == null)) return;
            float k = 1f - Mathf.Exp(-12f * Time.deltaTime);
            _dSlew = Mathf.LerpAngle(_dSlew, _slew.Value, k);
            _dTrolley = Mathf.Lerp(_dTrolley, _trolley.Value, k);
            _dRope = Mathf.Lerp(_dRope, _rope.Value, k);
            Vector3 top;
            if (_model)
            {
                Quaternion yaw = Quaternion.Euler(0f, _dSlew - _yaw0, 0f);
                Slew.rotation = yaw * _slewRot0;
                Trolley.position = Slew.TransformPoint(_trolleyLocal0) + (yaw * _jibWorld0) * (_dTrolley - _t0);
                top = RopeTop.position;
            }
            else
            {
                _slewT.rotation = Quaternion.Euler(0f, _dSlew, 0f);
                _trolleyT.localPosition = new Vector3(0f, -0.1f, _dTrolley);
                top = _trolleyT.position;
            }
            _hookT.position = top + Vector3.down * _dRope;
            _hookT.rotation = Quaternion.Euler(0f, _dSlew, 0f);
            _cable.SetPosition(0, top);
            _cable.SetPosition(1, _hookT.position + Vector3.up * 0.5f);
            if (_shownPiece != _instPiece.Value) ShowClone();
            if (_clone != null && _shownPiece >= 0)                                               // v136: деталь уже стоит — копию с крюка убрать сразу (без двойной детали)
            {
                CCHouseBuild cs = SiteForClone();
                if (cs != null && _shownPiece < cs.Pieces.Count && cs.Pieces[_shownPiece].Built) { Destroy(_clone.gameObject); _clone = null; }
            }
            if (_clone != null) _clone.position = _hookT.position + Vector3.down * _cloneDrop;
            if (IsServerInitialized && _customActive && _customCarried && _customObj != null)
            {
                Vector3 attachOffWorld = _customSavedRot * Vector3.Scale(_customAttachLocal, _customObj.lossyScale);
                _customObj.position = _hookT.position + Vector3.down * 0.35f - attachOffWorld;
                _customObj.rotation = _customSavedRot;
            }
            if (_shownCargo != _cargo.Value || _shownUnits != _units.Value) ShowLoad();
        }

        private CCHouseBuild SiteForClone()
        {
            if (Site != null) return Site;
            CCHouseBuild best = null; float bd = float.MaxValue;
            foreach (CCHouseBuild b in CCHouseBuild.All)
            {
                if (b == null) continue;
                float d = (b.transform.position - transform.position).sqrMagnitude;
                if (d < bd) { bd = d; best = b; }
            }
            return best;
        }

        /// <summary>Копия детали на крюке (у всех): ровно та деталь чертежа, повернута как будет стоять.</summary>
        private void ShowClone()
        {
            _shownPiece = _instPiece.Value;
            if (_clone != null) Destroy(_clone.gameObject);
            _clone = null;
            if (_shownPiece < 0) return;
            CCHouseBuild site = SiteForClone();
            if (site == null || _shownPiece >= site.PiecesNow.Count) return;
            CCHouseBuild.Piece p = site.Pieces[_shownPiece];
            _clone = CCPartProps.ClonePiece(p, _hookT.parent);
            _cloneDrop = p.Bounds.extents.y + 0.35f;
        }

        private void ShowLoad()
        {
            _shownCargo = _cargo.Value; _shownUnits = _units.Value;
            for (int i = _loadT.childCount - 1; i >= 0; i--) Destroy(_loadT.GetChild(i).gameObject);
            var c = (CCCargo)_cargo.Value;
            if (c == CCCargo.None) return;
            Vector3 size = CCCrew.PropSize(c);
            for (int i = 0; i < _units.Value; i++)
            {
                GameObject g = CCCrew.MakeProp(c, _loadT, "Груз " + (i + 1));
                g.transform.localPosition = new Vector3(0f, -size.y * (0.5f + i * 1.05f), 0f);
            }
        }

        // в редакторе кран — контур (сам кран собирается из блоков при запуске)
        private void OnDrawGizmos()
        {
            Gizmos.color = Paint;
            Gizmos.DrawWireCube(transform.position + Vector3.up * MastHeight * 0.5f, new Vector3(0.9f, MastHeight, 0.9f));
            Gizmos.DrawLine(transform.position + Vector3.up * MastHeight, transform.position + Vector3.up * MastHeight + Vector3.forward * JibLength);
            Gizmos.color = new Color(0.2f, 0.2f, 0.2f, 0.8f);
            foreach (Vector3 w in Ties) Gizmos.DrawLine(new Vector3(transform.position.x, w.y, transform.position.z), w);
        }

        private void OnDrawGizmosSelected()
        {
            // v113: зона досягаемости — кольцо от мин. до макс. вылета у самой стрелы и внизу (куда ставить поддоны доставки)
            bool model = Slew != null;
            Vector3 p = model ? Slew.position : transform.position + Vector3.up * MastHeight;
            float rMin = model ? TrolleyRange.x : MinRadius, rMax = model ? TrolleyRange.y : JibLength;
            Vector3 g = new Vector3(p.x, transform.position.y + 0.1f, p.z);
            Gizmos.color = new Color(1f, 0.75f, 0.1f, 0.7f);
            Ring(p, rMax); Ring(g, rMax);
            Gizmos.color = new Color(1f, 0.3f, 0.1f, 0.6f);
            Ring(p, rMin); Ring(g, rMin);
            Gizmos.DrawLine(g, p);
        }

        private static void Ring(Vector3 c, float r)
        {
            const int seg = 64;
            for (int i = 0; i < seg; i++)
            {
                float a0 = i * Mathf.PI * 2f / seg, a1 = (i + 1) * Mathf.PI * 2f / seg;
                Gizmos.DrawLine(c + new Vector3(Mathf.Sin(a0), 0f, Mathf.Cos(a0)) * r, c + new Vector3(Mathf.Sin(a1), 0f, Mathf.Cos(a1)) * r);
            }
        }
    }
}
