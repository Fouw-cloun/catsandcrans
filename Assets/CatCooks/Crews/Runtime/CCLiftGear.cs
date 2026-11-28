using System.Collections.Generic;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Crews
{
    /// <summary>
    /// СТРЕМЯНКА / НОЖНИЧНЫЙ ПОДЪЁМНИК БРИГАД (v110). Объект сцены (NetworkObject), лежит/стоит где оставили.
    /// Кот, которому надо работать на высоте:
    ///   стремянка (до MaxHeight) — подходит, берёт на плечо, несёт к месту, ставит, лезет наверх; уходя — слезает, стремянка остаётся;
    ///   подъёмник — подходит, ведёт его перед собой к месту, встаёт на площадку, площадка едет вверх; потом — вниз, кот сходит.
    /// Положение, поворот и высота площадки — с сервера, у всех плавно. Вид — из блоков (у стремянки можно модель в наборе инструментов).
    /// </summary>
    [DisallowMultipleComponent, RequireComponent(typeof(NetworkObject))]
    public sealed class CCLiftGear : NetworkBehaviour
    {
        public enum GearKind : byte { Ladder = 0, Scissor = 1 }

        public GearKind Kind = GearKind.Ladder;
        [Tooltip("Наибольшая высота, на которую поднимает (стремянка — высота ступени наверху; подъёмник — пол площадки), м")]
        [Min(0.5f)] public float MaxHeight = 2f;
        [Tooltip("Скорость площадки подъёмника, м/с")]
        public float LiftSpeed = 0.8f;

        private readonly SyncVar<Vector3> _pos = new SyncVar<Vector3>();
        private readonly SyncVar<float> _yaw = new SyncVar<float>();
        private readonly SyncVar<float> _h = new SyncVar<float>(0f);
        private readonly SyncVar<bool> _carried = new SyncVar<bool>(false);

        private CCCrewCat _holder, _carrier, _rider;
        private float _hTarget;
        private Transform _look, _platform, _scissor;
        private float _dh;
        private bool _placed;

        public static readonly List<CCLiftGear> All = new List<CCLiftGear>();
        private void OnEnable() { if (!All.Contains(this)) All.Add(this); }
        private void OnDisable() { All.Remove(this); }

        public bool Free => _holder == null || !_holder.IsServerInitialized;
        public CCCrewCat Holder => _holder;
        /// <summary>Точка, куда встаёт кот на подъёмнике (пол площадки) — мир.</summary>
        public Vector3 PlatformPoint => transform.position + Vector3.up * (PlatformBase + _h.Value);
        public float Height => _h.Value;
        /// <summary>Площадка подъёмника (кот «стоит» на ней, пока едет).</summary>
        public Transform PlatformT => _platform != null ? _platform : transform;
        public bool AtTarget => Mathf.Abs(_h.Value - _hTarget) < 0.02f;
        private float PlatformBase => Kind == GearKind.Scissor ? 0.45f : 0f;

        private void Awake() { BuildLook(); }

        public override void OnStartServer()
        {
            base.OnStartServer();
            _pos.Value = transform.position;
            _yaw.Value = transform.eulerAngles.y;
            _h.Value = 0f; _hTarget = 0f;
        }

        public override void OnStartNetwork()
        {
            base.OnStartNetwork();
            _placed = false;
        }

        // ───────── сервер ─────────

        public static CCLiftGear Nearest(float needHeight, Vector3 p, float maxDist = 60f)
        {
            CCLiftGear best = null; float bd = maxDist * maxDist;
            foreach (CCLiftGear g in All)
            {
                if (g == null || !g.IsServerInitialized || !g.Free || g.MaxHeight < needHeight) continue;
                float d = (g.transform.position - p).sqrMagnitude;
                // стремянка — на низкое, подъёмник — на высокое: чуть приоритет подходящей
                if (g.Kind == GearKind.Scissor && needHeight <= 2.2f) d *= 2.5f;
                if (d < bd) { bd = d; best = g; }
            }
            return best;
        }

        public bool ServerReserve(CCCrewCat cat)
        {
            if (!IsServerInitialized || !Free) return false;
            _holder = cat; return true;
        }

        /// <summary>Отпустить: стремянка остаётся стоять, подъёмник опускается (кот сходит, если стоял).</summary>
        public void ServerRelease(CCCrewCat cat)
        {
            if (_holder != cat) return;
            _carrier = null; _carried.Value = false;
            if (Kind == GearKind.Scissor) _hTarget = 0f;
            _holder = null;
        }

        public Vector3 GrabPoint(Vector3 from)
        {
            Vector3 d = Vector3.ProjectOnPlane(from - transform.position, Vector3.up);
            if (d.sqrMagnitude < 0.01f) d = -transform.forward;
            return transform.position + d.normalized * (Kind == GearKind.Scissor ? 1.3f : 0.7f);
        }

        /// <summary>Кот взял (стремянку — на плечо, подъёмник — ведёт перед собой).</summary>
        public void ServerCarry(CCCrewCat cat)
        {
            if (_holder != cat) return;
            _carrier = cat; _carried.Value = Kind == GearKind.Ladder; _hTarget = 0f;
        }

        /// <summary>Поставить у места работы: низ в at, «лицом» к face.</summary>
        public void ServerSetDown(Vector3 at, Vector3 face)
        {
            _carrier = null; _carried.Value = false;
            Vector3 f = Vector3.ProjectOnPlane(face - at, Vector3.up);
            _pos.Value = at;
            if (f.sqrMagnitude > 0.001f) _yaw.Value = Quaternion.LookRotation(f).eulerAngles.y;
        }

        public void ServerRaise(float h) { _hTarget = Mathf.Clamp(h, 0f, MaxHeight); }
        public void ServerRide(CCCrewCat cat) { _rider = cat; }

        private void Update()
        {
            if (IsServerInitialized) ServerStep();
            Show();
        }

        private void ServerStep()
        {
            if (_carrier != null)
            {
                if (!_carrier) { _carrier = null; _carried.Value = false; }
                else
                {
                    Transform c = _carrier.transform;
                    Vector3 fwd = Vector3.ProjectOnPlane(c.forward, Vector3.up).normalized;
                    _pos.Value = Kind == GearKind.Scissor ? c.position + fwd * 1.1f : c.position;
                    _yaw.Value = c.eulerAngles.y;
                }
            }
            if (Kind == GearKind.Scissor && Mathf.Abs(_h.Value - _hTarget) > 0.001f)
                _h.Value = Mathf.MoveTowards(_h.Value, _hTarget, LiftSpeed * Time.deltaTime);
            if (_rider != null)
            {
                if (!_rider || (_holder != _rider && _h.Value <= 0.01f)) { if (_rider) _rider.ServerDetach(); _rider = null; }
            }
        }

        // ───────── вид (у всех) ─────────

        private void Show()
        {
            float k = 1f - Mathf.Exp(-14f * Time.deltaTime);
            Vector3 p = _pos.Value;
            if (!_placed && IsClientInitialized == false && !IsServerInitialized) return;
            if (!_placed) { transform.position = p; _placed = true; }
            transform.position = Vector3.Lerp(transform.position, p, k);
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.Euler(0f, _yaw.Value, 0f), k);
            _dh = Mathf.Lerp(_dh, _h.Value, k);
            if (_look == null) return;
            if (Kind == GearKind.Ladder)
            {
                // на плече: лёжа, над землёй; стоит — стоймя
                Quaternion want = _carried.Value ? Quaternion.Euler(90f, 0f, 0f) : Quaternion.identity;
                _look.localRotation = Quaternion.Slerp(_look.localRotation, want, k);
                _look.localPosition = Vector3.Lerp(_look.localPosition, _carried.Value ? new Vector3(0.15f, 0.55f, -MaxHeight * 0.45f) : Vector3.zero, k);
            }
            else if (_platform != null)
            {
                _platform.localPosition = new Vector3(0f, PlatformBase + _dh, 0f);
                if (_scissor != null) _scissor.localScale = new Vector3(1f, Mathf.Max(0.02f, _dh + 0.05f), 1f);
            }
        }

        private void BuildLook()
        {
            Transform old = transform.Find("Вид");
            if (old != null) Destroy(old.gameObject);
            _look = new GameObject("Вид").transform;
            _look.SetParent(transform, false);
            if (Kind == GearKind.Ladder)
            {
                CCToolKit kit = CCToolKit.Active;
                if (kit != null && kit.Ladder != null)
                {
                    GameObject m = Instantiate(kit.Ladder, _look, false);
                    foreach (Collider c in m.GetComponentsInChildren<Collider>(true)) Destroy(c);
                    foreach (Rigidbody rb in m.GetComponentsInChildren<Rigidbody>(true)) Destroy(rb);
                    return;
                }
                Color al = new Color(0.78f, 0.8f, 0.83f), orange = new Color(1f, 0.5f, 0.1f);
                float H = MaxHeight + 0.4f, w = 0.5f, spread = 0.35f;
                for (int s = -1; s <= 1; s += 2)
                {
                    CCToolKit.Block(_look, PrimitiveType.Cube, new Vector3(s * w * 0.5f, H * 0.5f, -spread * 0.5f), new Vector3(0.05f, H, 0.05f), al, new Vector3(-8f, 0f, 0f));
                    CCToolKit.Block(_look, PrimitiveType.Cube, new Vector3(s * w * 0.5f, H * 0.5f, spread * 0.5f), new Vector3(0.05f, H, 0.05f), al, new Vector3(8f, 0f, 0f));
                }
                for (float y = 0.3f; y < H - 0.2f; y += 0.3f)
                    CCToolKit.Block(_look, PrimitiveType.Cube, new Vector3(0f, y, -spread * 0.5f + (y / H) * spread * 0.5f), new Vector3(w, 0.03f, 0.08f), al);
                CCToolKit.Block(_look, PrimitiveType.Cube, new Vector3(0f, H, 0f), new Vector3(w + 0.06f, 0.05f, 0.25f), orange);
            }
            else
            {
                Color yel = new Color(1f, 0.72f, 0.05f), dark = new Color(0.15f, 0.15f, 0.17f), grey = new Color(0.5f, 0.52f, 0.55f);
                CCToolKit.Block(_look, PrimitiveType.Cube, new Vector3(0f, 0.25f, 0f), new Vector3(0.9f, 0.3f, 1.8f), yel);
                for (int i = 0; i < 4; i++)
                    CCToolKit.Block(_look, PrimitiveType.Cylinder, new Vector3((i & 1) == 0 ? -0.42f : 0.42f, 0.12f, (i & 2) == 0 ? -0.65f : 0.65f), new Vector3(0.24f, 0.05f, 0.24f), dark, new Vector3(0f, 0f, 90f));
                _scissor = new GameObject("Ножницы").transform;
                _scissor.SetParent(_look, false);
                _scissor.localPosition = new Vector3(0f, 0.4f, 0f);
                for (int s = -1; s <= 1; s += 2)
                {
                    CCToolKit.Block(_scissor, PrimitiveType.Cube, new Vector3(s * 0.38f, 0.5f, 0f), new Vector3(0.05f, 1.1f, 0.06f), grey, new Vector3(55f, 0f, 0f));
                    CCToolKit.Block(_scissor, PrimitiveType.Cube, new Vector3(s * 0.38f, 0.5f, 0f), new Vector3(0.05f, 1.1f, 0.06f), grey, new Vector3(-55f, 0f, 0f));
                }
                _platform = new GameObject("Площадка").transform;
                _platform.SetParent(_look, false);
                _platform.localPosition = new Vector3(0f, PlatformBase, 0f);
                CCToolKit.Block(_platform, PrimitiveType.Cube, new Vector3(0f, 0.03f, 0f), new Vector3(0.95f, 0.06f, 1.85f), dark);
                for (int s = -1; s <= 1; s += 2)
                {
                    CCToolKit.Block(_platform, PrimitiveType.Cube, new Vector3(s * 0.46f, 0.55f, 0f), new Vector3(0.04f, 0.04f, 1.85f), yel);
                    CCToolKit.Block(_platform, PrimitiveType.Cube, new Vector3(0f, 0.55f, s * 0.9f), new Vector3(0.95f, 0.04f, 0.04f), yel);
                }
                CCToolKit.Block(_platform, PrimitiveType.Cube, new Vector3(0.3f, 0.45f, 0.8f), new Vector3(0.25f, 0.3f, 0.12f), dark);
            }
        }

        private void OnDrawGizmos()
        {
            Gizmos.color = Kind == GearKind.Ladder ? new Color(0.8f, 0.8f, 0.85f) : new Color(1f, 0.72f, 0.05f);
            Gizmos.DrawWireCube(transform.position + Vector3.up * (Kind == GearKind.Ladder ? 1.1f : 0.4f),
                Kind == GearKind.Ladder ? new Vector3(0.5f, 2.2f, 0.4f) : new Vector3(0.9f, 0.8f, 1.8f));
        }
    }
}
