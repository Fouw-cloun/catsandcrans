using System.Collections.Generic;
using CatCooks.Food.Tools;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// v171: РАМА ДЛЯ ШАМПУРОВ ИЗ АРМАТУРЫ (набор 1, шаг 3 — жарка). Стоит на колоннах костра (BonfirePit), над огнём.
    ///
    ///   Квадратная рама, две зоны (как на рисунке): в каждой по 3 шампура поперёк зоны — ручка снаружи рамы, остриё к середине.
    ///   • ЛКМ шампуром (с мясом) по раме — положить в ближайшее свободное место зоны, куда смотришь.
    ///   • R, глядя на раму, — повернуть ВЕСЬ РЯД этой зоны на четверть оборота (вниз — следующая сторона).
    ///   • F по шампуру на раме — снять (в руку). F по самой раме — взять раму (только пустую), поставить на другой костёр:
    ///     отпустил рядом с колоннами — сама встаёт ровно на колонны.
    ///   Жар — от костра под рамой (температура над колоннами BonfirePit.PotTemperatureC: без раздува ≈140 °C, шинами — до 240).
    ///   Жарит сторону, что внизу; середина куска греется сама. Готовность — щупом (термощуп: ЛКМ зажать, ткнуть в мясо).
    ///
    /// ═══ НА КОРНЕ ═══ NetworkObject · NetworkTransform · Rigidbody · коллайдеры арматуры · этот компонент. Модель — «RackModel».
    /// Собирает меню CatCooks → Шашлык → 7 (сразу ставит на костёр в сцене). Сервер решает всё, по сети — позы шампуров (их NetworkTransform).
    /// </summary>
    public sealed class ShashlikGrillRack : PickupItem
    {
        public static readonly List<ShashlikGrillRack> All = new List<ShashlikGrillRack>();

        [Header("Рама (ставит меню Шашлык → 7)")]
        [Tooltip("Шампуров в одной зоне")]
        [Range(1, 6)][SerializeField] private int _perZone = 3;
        [Tooltip("Шаг между шампурами вдоль рамы (X), м")]
        [SerializeField] private float _slotStep = 0.4f;
        [Tooltip("Ручка шампура (его X = 0) — на этом расстоянии от центра рамы по Z, м")]
        [SerializeField] private float _rootZ = 1.2f;
        [Tooltip("Высота оси шампура над низом рамы (корнем), м")]
        [SerializeField] private float _skewerY = 0.12f;
        [Tooltip("Размер решётки (X — ширина, Y — длина по Z) — для прицела, м")]
        [SerializeField] private Vector2 _grid = new Vector2(1.4f, 2.6f);
        [Tooltip("На сколько корень рамы выше точки кастрюли костра (Pot Dock) — верх колонн, м")]
        [SerializeField] private float _seatLift = 0f;

        [Header("Работа")]
        [Tooltip("Отпустил раму ближе этого к центру костра (по горизонтали) — встаёт на колонны, м")]
        [SerializeField] private float _seatRadius = 2f;
        [Tooltip("Поворот шампура при R, градусов в секунду (плавно)")]
        [SerializeField] private float _turnSpeed = 540f;
        [SerializeField] private float _reach = 5f;
        [SerializeField] private bool _hud = true;
        [SerializeField] private bool _log = true;

        private readonly SyncVar<short> _tempC = new SyncVar<short>(20);
        private readonly SyncVar<bool> _seatedNet = new SyncVar<bool>(false);

        private ShashlikSkewer[] _slots;                     // сервер
        private BonfirePit _pit;
        private bool _seated;
        private Vector3 _seatPos;
        private Quaternion _seatRot;
        private float _tickAt, _seatTryAt;
        private string _hint = "";
        private float _hintUntil;

        public int Slots => _perZone * 2;
        public float TemperatureC => _tempC.Value;
        public bool Seated => _seatedNet.Value;

        protected override void Awake()
        {
            base.Awake();
            _canPickup = true;
            _slots = new ShashlikSkewer[Slots];
        }

        private void OnEnable() { if (!All.Contains(this)) All.Add(this); }
        private void OnDisable() { All.Remove(this); }

        public override void OnStartServer()
        {
            base.OnStartServer();
            _seatTryAt = 0f;
            ServerTrySeat(true);
        }

        // ───────────────────────── места ─────────────────────────

        /// <summary>Место шампура (локально): позиция ручки (X шампура = 0) и поворот «остриём к середине».</summary>
        private void SlotLocal(int idx, out Vector3 pos, out float yaw)
        {
            int zone = idx / _perZone, i = idx % _perZone;
            float x = (i - (_perZone - 1) * 0.5f) * _slotStep;
            pos = new Vector3(x, _skewerY, zone == 0 ? _rootZ : -_rootZ);
            yaw = zone == 0 ? 90f : -90f;                   // +X шампура → к середине рамы
        }

        private Quaternion SlotRot(int idx, int turn)
        {
            SlotLocal(idx, out _, out float yaw);
            return transform.rotation * Quaternion.Euler(0f, yaw, 0f) * Quaternion.AngleAxis(turn * 90f, Vector3.right);
        }

        private Vector3 SlotPos(int idx)
        {
            SlotLocal(idx, out Vector3 p, out _);
            return transform.TransformPoint(p);
        }

        /// <summary>
        /// Рама, на которую смотрят (луч из камеры/лапы): по плоскости решётки — попал в прямоугольник рамы (с запасом).
        /// at — точка на решётке. null — ни в одну.
        /// </summary>
        public static ShashlikGrillRack AimedBy(Vector3 origin, Vector3 dir, float reach, out Vector3 at)
        {
            at = Vector3.zero;
            if (dir.sqrMagnitude < 1e-6f) return null;
            dir.Normalize();
            ShashlikGrillRack best = null; float bd = float.MaxValue;
            for (int i = 0; i < All.Count; i++)
            {
                ShashlikGrillRack r = All[i];
                if (r == null || r.IsHeldNet) continue;
                Vector3 up = r.transform.up;
                Vector3 c = r.transform.TransformPoint(new Vector3(0f, r._skewerY, 0f));
                float den = Vector3.Dot(dir, up);
                if (Mathf.Abs(den) < 1e-4f) continue;
                float t = Vector3.Dot(c - origin, up) / den;
                if (t < 0f || t > Mathf.Max(reach, r._reach) || t >= bd) continue;
                Vector3 p = origin + dir * t;
                Vector3 l = r.transform.InverseTransformPoint(p);
                if (Mathf.Abs(l.x) > r._grid.x * 0.5f + 0.25f || Mathf.Abs(l.z) > r._grid.y * 0.5f + 0.25f) continue;
                bd = t; best = r; at = p;
            }
            return best;
        }

        // ───────────────────────── шампуры (сервер) ─────────────────────────

        /// <summary>Положить шампур из руки на раму — в свободное место зоны, куда смотрят (ближайшее). false — места нет.</summary>
        [Server]
        public bool ServerPlaceSkewer(ShashlikSkewer sk, Vector3 at)
        {
            if (sk == null) return false;
            Validate();
            Vector3 l = transform.InverseTransformPoint(at);
            int zone = l.z >= 0f ? 0 : 1;
            int idx = FreeIn(zone, l.x);
            if (idx < 0) idx = FreeIn(1 - zone, l.x);
            if (idx < 0) return false;

            PlayerHand h = sk.ServerHolder;
            if (h != null) h.ServerDrop(Vector3.zero, 0f);
            NetworkObject nob = sk.NetworkObject;
            if (nob != null && nob.Owner.IsValid) nob.RemoveOwnership();
            Rigidbody rb = sk.GetComponent<Rigidbody>();
            Vector3 pos = SlotPos(idx);
            Quaternion rot = SlotRot(idx, sk.Turn);
            if (rb != null)
            {
                if (!rb.isKinematic) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
                rb.isKinematic = true;
                rb.position = pos; rb.rotation = rot;
            }
            sk.transform.SetPositionAndRotation(pos, rot);
            _slots[idx] = sk;
            sk.ServerSetRack(this);
            Say($"шампур на раме: зона {idx / _perZone + 1}, место {idx % _perZone + 1} · {(_seated ? $"над огнём {_tempC.Value} °C" : "рама не на костре — не жарится")} · R — повернуть ряд");
            return true;
        }

        private int FreeIn(int zone, float x)
        {
            int best = -1; float bd = float.MaxValue;
            for (int i = 0; i < _perZone; i++)
            {
                int idx = zone * _perZone + i;
                if (_slots[idx] != null) continue;
                SlotLocal(idx, out Vector3 p, out _);
                float d = Mathf.Abs(p.x - x);
                if (d < bd) { bd = d; best = idx; }
            }
            return best;
        }

        /// <summary>Шампур взяли в руку / пропал — место свободно.</summary>
        private void Validate()
        {
            for (int i = 0; i < _slots.Length; i++)
            {
                ShashlikSkewer sk = _slots[i];
                if (sk == null) continue;
                bool gone = sk.NetworkObject == null || !sk.NetworkObject.IsSpawned || sk.ServerHolder != null || sk.ServerRack != this ||
                            (sk.transform.position - SlotPos(i)).sqrMagnitude > 0.25f;
                if (!gone) continue;
                if (sk != null && sk.ServerRack == this) sk.ServerSetRack(null);
                _slots[i] = null;
            }
        }

        public int Count { get { int n = 0; if (_slots != null) foreach (ShashlikSkewer s in _slots) if (s != null) n++; return n; } }

        [ServerRpc(RequireOwnership = false)]
        private void CmdTurn(int zone)
        {
            if (zone < 0 || zone > 1) return;
            Validate();
            int n = 0;
            for (int i = 0; i < _perZone; i++)
            {
                ShashlikSkewer sk = _slots[zone * _perZone + i];
                if (sk == null) continue;
                sk.ServerTurnStep();
                n++;
            }
            Say(n > 0 ? $"повернул ряд {zone + 1} ({n} шамп.) — вниз сторона {_slots[FirstIn(zone)].Turn + 1} из 4" : $"в ряду {zone + 1} нет шампуров");
        }

        private int FirstIn(int zone)
        {
            for (int i = 0; i < _perZone; i++) if (_slots[zone * _perZone + i] != null) return zone * _perZone + i;
            return zone * _perZone;
        }

        // ───────────────────────── на костёр (сервер) ─────────────────────────

        /// <summary>
        /// F по раме: на ней шампуры — в руку тот, на который смотрят (раму с шампурами не взять);
        /// пустая — взять саму раму.
        /// </summary>
        public override void ServerInteract(PlayerInteractor interactor)
        {
            Validate();
            if (Count > 0)
            {
                if (interactor == null || interactor.Hand == null) return;
                PlayerHand hand = interactor.Hand;
                Vector3 o, d;
                if (hand.ServerAimFresh) { o = hand.ServerAimOrigin; d = hand.ServerAimDir; }
                else { o = interactor.AimOrigin.position; d = interactor.AimOrigin.forward; }
                d.Normalize();
                int best = -1; float bd = float.MaxValue;
                for (int i = 0; i < _slots.Length; i++)
                {
                    ShashlikSkewer sk = _slots[i];
                    if (sk == null) continue;
                    // середина шампура (там мясо) — насколько близко к лучу
                    Vector3 mid = sk.transform.TransformPoint(new Vector3(_rootZ * 0.5f, 0f, 0f));
                    float t = Mathf.Max(0f, Vector3.Dot(mid - o, d));
                    float dist = (o + d * t - mid).magnitude;
                    if (dist < bd) { bd = dist; best = i; }
                }
                if (best < 0) return;
                ShashlikSkewer pick = _slots[best];
                _slots[best] = null;
                pick.ServerSetRack(null);
                if (!hand.ServerTryHold(pick)) { _slots[best] = pick; pick.ServerSetRack(this); Say("рука занята"); return; }
                Say($"снял шампур (зона {best / _perZone + 1}, место {best % _perZone + 1})");
                return;
            }
            base.ServerInteract(interactor);
        }

        public override void ServerOnPickup(PlayerHand hand)
        {
            base.ServerOnPickup(hand);
            if (_seated) { _seated = false; _seatedNet.Value = false; _pit = null; if (_log) Debug.Log($"[Рама] «{name}» сняли с костра", this); }
        }

        public override void ServerOnDrop(PlayerHand hand, Vector3 tossDirection, float force = 0f)
        {
            base.ServerOnDrop(hand, tossDirection, force);
            _seatTryAt = 0f;
            ServerTrySeat(false);
        }

        /// <summary>Рама рядом с костром и не в руке — встать на колонны ровно (кинематика, держится сама).</summary>
        private void ServerTrySeat(bool silentFail)
        {
            if (_seated || ServerHolder != null || Time.time < _seatTryAt) return;
            _seatTryAt = Time.time + 0.4f;
            BonfirePit best = null; float bd = float.MaxValue;
            foreach (BonfirePit pit in BonfirePit.All)
            {
                if (pit == null) continue;
                Vector3 seat = pit.PotDock != null ? pit.PotDock.transform.position : pit.transform.position;
                Vector3 d = transform.position - seat;
                if (d.y < -2.5f || d.y > 3f) continue;
                float h = new Vector2(d.x, d.z).magnitude;
                if (h > _seatRadius || h >= bd) continue;
                bd = h; best = pit;
            }
            if (best == null)
            {
                if (!silentFail && _log) Debug.Log($"[Рама] «{name}»: рядом нет костра (ближе {_seatRadius:0.0} м к центру) — лежит где бросили", this);
                return;
            }
            Transform dock = best.PotDock != null ? best.PotDock.transform : best.transform;
            float pitYaw = best.transform.eulerAngles.y;
            float yaw = pitYaw + 90f * Mathf.Round(Mathf.DeltaAngle(pitYaw, transform.eulerAngles.y) / 90f);
            _seatPos = dock.position + Vector3.up * _seatLift;
            _seatRot = Quaternion.Euler(0f, yaw, 0f);
            NetworkObject nob = base.NetworkObject;
            if (nob != null && nob.Owner.IsValid) nob.RemoveOwnership();
            if (_rb != null)
            {
                if (!_rb.isKinematic) { _rb.linearVelocity = Vector3.zero; _rb.angularVelocity = Vector3.zero; }
                _rb.isKinematic = true;
                _rb.position = _seatPos; _rb.rotation = _seatRot;
            }
            transform.SetPositionAndRotation(_seatPos, _seatRot);
            _seated = true; _seatedNet.Value = true; _pit = best;
            if (_log) Debug.Log($"[Рама] «{name}» встала на колонны костра «{best.name}» ({_seatPos:F2}), поворот {yaw:0}°", this);
        }

        private float HeatNow()
        {
            if (!_seated || _pit == null) return 20f;
            return _pit.PotTemperatureC;
        }

        // ───────────────────────── каждый кадр ─────────────────────────

        private void Update()
        {
            if (base.IsServerInitialized) ServerUpdate(Time.deltaTime);
            if (base.IsClientInitialized) ClientInput();
        }

        private void ServerUpdate(float dt)
        {
            if (!_seated) { if (ServerHolder == null) ServerTrySeat(true); }
            else if (_rb != null && (!_rb.isKinematic || (transform.position - _seatPos).sqrMagnitude > 0.0004f))
            {
                // стоит на костре — держим на месте (что-то толкнуло / включило физику)
                _rb.isKinematic = true;
                _rb.position = _seatPos; _rb.rotation = _seatRot;
                transform.SetPositionAndRotation(_seatPos, _seatRot);
            }

            // повороты шампуров — плавно к своей стороне
            for (int i = 0; i < _slots.Length; i++)
            {
                ShashlikSkewer sk = _slots[i];
                if (sk == null || sk.ServerHolder != null || sk.ServerRack != this) continue;
                Quaternion want = SlotRot(i, sk.Turn);
                Quaternion now = sk.transform.rotation;
                Vector3 pos = SlotPos(i);
                if (Quaternion.Angle(now, want) < 0.05f && (sk.transform.position - pos).sqrMagnitude < 1e-6f) continue;
                Quaternion r = Quaternion.RotateTowards(now, want, _turnSpeed * dt);
                Rigidbody rb = sk.GetComponent<Rigidbody>();
                if (rb != null) { rb.isKinematic = true; rb.position = pos; rb.rotation = r; }
                sk.transform.SetPositionAndRotation(pos, r);
            }

            if (Time.time < _tickAt) return;
            const float Tick = 0.2f;
            _tickAt = Time.time + Tick;
            Validate();
            float t = HeatNow();
            short tc = (short)Mathf.RoundToInt(t);
            if (Mathf.Abs(tc - _tempC.Value) >= 2) _tempC.Value = tc;
            for (int i = 0; i < _slots.Length; i++)
                if (_slots[i] != null) _slots[i].ServerGrill(Tick, t);
        }

        // ───────────────────────── R — повернуть ряд (у того, кто смотрит) ─────────────────────────

        private void ClientInput()
        {
            if (!Input.GetKeyDown(KeyCode.R) || UiModal.AnyOpen) return;
            Camera cam = Camera.main;
            if (cam == null) return;
            ShashlikGrillRack r = AimedBy(cam.transform.position, cam.transform.forward, _reach, out Vector3 at);
            if (r != this) return;
            Vector3 l = transform.InverseTransformPoint(at);
            CmdTurn(l.z >= 0f ? 0 : 1);
        }

        // ───────────────────────── подсказки ─────────────────────────

        private void Say(string s)
        {
            if (_log) Debug.Log($"[Рама] «{name}»: {s}", this);
            ObsHint(s);
        }

        [ObserversRpc]
        private void ObsHint(string s)
        {
            _hint = s;
            _hintUntil = Time.time + 3.5f;
        }

        private static GUIStyle _style;

        private void OnGUI()
        {
            if (!_hud || Event.current.type != EventType.Repaint || !base.IsClientInitialized) return;
            Camera cam = Camera.main;
            if (cam == null) return;
            Vector3 w = transform.TransformPoint(new Vector3(0f, _skewerY + 0.5f, 0f));
            if ((w - cam.transform.position).sqrMagnitude > 64f) return;
            ShashlikGrillRack aimed = AimedBy(cam.transform.position, cam.transform.forward, _reach, out _);
            bool hint = Time.time < _hintUntil && !string.IsNullOrEmpty(_hint);
            if (aimed != this && !hint) return;
            Vector3 sp = cam.WorldToScreenPoint(w);
            if (sp.z <= 0f) return;
            if (_style == null) _style = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.MiddleCenter, fontSize = 13, wordWrap = false, richText = true };
            int n = 0;
            for (int i = 0; i < ShashlikSkewer.All.Count; i++)
            {
                ShashlikSkewer sk = ShashlikSkewer.All[i];
                if (sk == null || sk.IsHeldNet) continue;
                Vector3 l = transform.InverseTransformPoint(sk.transform.position);
                if (Mathf.Abs(l.x) <= _grid.x * 0.5f + 0.1f && Mathf.Abs(Mathf.Abs(l.z) - _rootZ) < 0.15f && Mathf.Abs(l.y - _skewerY) < 0.2f) n++;
            }
            string fire = !Seated ? "<color=#FF8A6A>не на костре</color>" : _tempC.Value < 90 ? $"<color=#9CC8FF>{_tempC.Value} °C — костёр не горит / слабый</color>"
                        : _tempC.Value < 180 ? $"<color=#FFD36A>{_tempC.Value} °C</color>" : $"<color=#FF9A5A>{_tempC.Value} °C — жарко</color>";
            string text = hint ? _hint
                : $"Рама для шампуров · {fire} · шампуров {n}/{Slots}\n<size=12>ЛКМ шампуром — положить · R — повернуть ряд · F по шампуру — снять · щуп — готовность внутри</size>";
            Vector2 size = _style.CalcSize(new GUIContent(text));
            GUI.Box(new Rect(sp.x - size.x * 0.5f - 4f, Screen.height - sp.y - size.y, size.x + 8f, size.y + 4f), text, _style);
        }

#if UNITY_EDITOR
        public void EditorSetup(int perZone, float slotStep, float rootZ, float skewerY, Vector2 grid, float seatLift)
        {
            _perZone = Mathf.Clamp(perZone, 1, 6); _slotStep = slotStep; _rootZ = rootZ; _skewerY = skewerY; _grid = grid; _seatLift = seatLift;
            UnityEditor.EditorUtility.SetDirty(this);
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = new Color(1f, 0.6f, 0.1f, 0.8f);
            Gizmos.DrawWireCube(new Vector3(0f, _skewerY, 0f), new Vector3(_grid.x, 0.01f, _grid.y));
            for (int i = 0; i < _perZone * 2; i++)
            {
                SlotLocal(i, out Vector3 p, out float yaw);
                Gizmos.DrawLine(p, p + Quaternion.Euler(0f, yaw, 0f) * Vector3.right * 0.5f);
            }
        }
#endif
    }
}
