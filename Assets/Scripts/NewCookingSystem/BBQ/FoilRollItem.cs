using FishNet.Object;
using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// РУЛОН ПЕНОФОЛА (фольгированный утеплитель со стройки) — вместо фольги для брискета.
    ///   ЛКМ ДЕРЖАТЬ на брискете ~1.5 с — заворачиваешь (полоска прогресса):
    ///     1-й раз — «лодочка»: дно и бортики, верх открыт (томится и коптится, корочка растёт);
    ///     2-й раз — полностью (когда корочка почти чёрная): доходит до готовности, отдыхает.
    ///   ПКМ по брискету — развернуть (после отдыха — и резать).
    ///   v178: РЕШЁТКА ДУХОВКИ (KroshkaOvenNests): ЛКМ держать ~1.5 с на месте решётки — гнездо-лодочка из пенофола;
    ///         ещё раз ЛКМ по гнезду — закрыть сверху; v179: ЛКМ по закрытому — открыть. ПКМ: закрытое → открыть, открытое → снять.
    /// ═══ НА КОРНЕ ═══ NetworkObject · NetworkTransform · Rigidbody · коллайдер · этот компонент.
    /// Модель — любая (меню CatCooks → Брискет → 3 сделает рулон, если ничего не выделено).
    /// </summary>
    public sealed class FoilRollItem : PickupItem
    {
        [SerializeField] private float _reach = 3f;
        [Tooltip("Сколько секунд держать ЛКМ, чтобы завернуть")]
        [SerializeField] private float _holdSeconds = 1.5f;
        [Tooltip("Рулон (дочерний) — крутится, пока заворачиваешь")]
        [SerializeField] private Transform _spin;
        [SerializeField] private bool _log = true;

        private readonly HeldToolLook _look = new HeldToolLook();
        private RibsRack _target;
        private KroshkaOvenNests _nestTarget;                                   // v177: гнездо крошки-картошки
        private int _nestIdx = -1;
        private float _t;
        private bool _waitRelease;
        private Vector3 _aimPoint;
        private static GUIStyle _style;

        protected override void Awake()
        {
            base.Awake();
            _canPickup = true;
            if (_spin == null) _spin = transform.Find("Roll");
        }

        private RibsRack Aim(Camera cam, out RaycastHit hit)
        {
            hit = default(RaycastHit);
            if (cam == null || !ToolRay.Cast(cam, _reach, transform, out hit)) return null;
            if (hit.collider == null) return null;
            return hit.collider.GetComponentInParent<RibsRack>();
        }

        private void Update()
        {
            if (!base.IsOwner || !_look.Held) { _target = null; _nestTarget = null; _t = 0f; return; }
            Camera cam = Camera.main;
            if (cam == null) return;
            if (_waitRelease) { if (!Input.GetMouseButton(0)) _waitRelease = false; return; }

            if (Input.GetMouseButtonDown(1))
            {
                if((Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) &&
                   KroshkaOvenNests.AimCup(new Ray(cam.transform.position,cam.transform.forward),ToolRay.Reach(_reach),
                        cam.transform.root,transform,out _,out _,out _,out _))
                {
                    CmdClearCream(cam.transform.position,cam.transform.forward);
                    return;
                }
                RibsRack r = Aim(cam, out RaycastHit h1);
                if (r != null && r.IsBrisket) CmdUnwrap(r.NetworkObject);
                else if (AimNest(h1, out KroshkaOvenNests k1, out int i1) && k1.StateOf(i1) != KroshkaOvenNests.None) CmdUnwrapNest(k1.NetworkObject, (byte)i1);
                else if (_log) Debug.Log("[Пенофол] ПКМ по брискету или гнезду с картошкой в духовке — развернуть", this);
                return;
            }

            if (Input.GetMouseButton(0))
            {
                RibsRack r = Aim(cam, out RaycastHit h);
                // v177: гнездо с картошкой в духовке
                if ((r == null || !r.IsBrisket) && AimNest(h, out KroshkaOvenNests k, out int ni))
                {
                    _target = null;
                    if (k != _nestTarget || ni != _nestIdx) { _nestTarget = k; _nestIdx = ni; _t = 0f; }
                    _aimPoint = h.point;
                    _t += Time.deltaTime;
                    if (_t >= _holdSeconds)
                    {
                        CmdWrapNest(k.NetworkObject, (byte)ni, Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift));
                        _t = 0f; _nestTarget = null; _waitRelease = true;
                    }
                    return;
                }
                _nestTarget = null;
                if (r == null || !r.IsBrisket)
                {
                    if (Input.GetMouseButtonDown(0) && _log) Debug.Log("[Пенофол] держи ЛКМ на брискете — завернуть (1-й раз лодочкой, 2-й — полностью)", this);
                    _target = null; _t = 0f;
                    return;
                }
                if (r != _target) { _target = r; _t = 0f; }
                _aimPoint = h.point;
                _t += Time.deltaTime;
                if (_t >= _holdSeconds)
                {
                    CmdWrap(r.NetworkObject);
                    _t = 0f; _target = null; _waitRelease = true;
                }
            }
            else { _target = null; _nestTarget = null; _t = 0f; }
        }

        /// <summary>v177: луч попал в гнездо крошки-картошки (в духовке) или в картошку в нём.</summary>
        private static bool AimNest(RaycastHit h, out KroshkaOvenNests k, out int index)
        {
            k = null; index = -1;
            if (h.collider == null) return false;
            return KroshkaOvenNests.Pick(h.point, out k, out index);
        }

        [ServerRpc(RequireOwnership = true)]
        private void CmdWrapNest(NetworkObject nests, byte index, bool dessert)
        {
            if (nests == null) return;
            KroshkaOvenNests k = nests.GetComponent<KroshkaOvenNests>();
            if (k == null || (k.transform.position - transform.position).sqrMagnitude > 36f) return;
            if(!ServerHolder || ServerHolder.HeldItem!=this)return;
            if(dessert || k.Bath(index)>0){k.FoldBath(index,dessert);return;}
            k.ServerFoil(index, out string hint);
            if (_log && hint != null) Debug.Log("[Пенофол] " + hint, this);
        }

        [ServerRpc(RequireOwnership = true)]
        private void CmdClearCream(Vector3 from,Vector3 dir)
        {
            if(!ServerHolder || ServerHolder.HeldItem!=this || !(Vector3.Distance(from,ServerHolder.transform.position)<3f))return;
            if(KroshkaOvenNests.AimCup(new Ray(from,dir),ToolRay.Reach(_reach),ServerHolder.transform,transform,
                out var rack,out int row,out int cup,out _))rack.ClearCup(row,cup);
        }
        [ServerRpc(RequireOwnership = true)]
        private void CmdUnwrapNest(NetworkObject nests, byte index)
        {
            if (nests == null) return;
            KroshkaOvenNests k = nests.GetComponent<KroshkaOvenNests>();
            if (k == null || (k.transform.position - transform.position).sqrMagnitude > 36f) return;
            if(!ServerHolder || ServerHolder.HeldItem!=this)return;
            if(k.Bath(index)>0){k.UndoBath(index);return;}
            k.ServerUnfoil(index, out string hint);
            if (_log && hint != null) Debug.Log("[Пенофол] " + hint, this);
        }

        [ServerRpc(RequireOwnership = true)]
        private void CmdWrap(NetworkObject rack)
        {
            if (rack == null) return;
            RibsRack r = rack.GetComponent<RibsRack>();
            if (r == null || (r.transform.position - transform.position).sqrMagnitude > 36f) return;
            bool ok = r.ServerWrap(out string hint);
            if (_log && hint != null) Debug.Log("[Пенофол] " + hint, this);
            if (_log && ok) Debug.Log($"[Пенофол] «{r.name}»: {(r.Wrap == 1 ? "лодочка — верх открыт" : "завёрнут полностью")}", this);
        }

        [ServerRpc(RequireOwnership = true)]
        private void CmdUnwrap(NetworkObject rack)
        {
            if (rack == null) return;
            RibsRack r = rack.GetComponent<RibsRack>();
            if (r == null || (r.transform.position - transform.position).sqrMagnitude > 36f) return;
            r.ServerUnwrap(out string hint);
            if (_log && hint != null) Debug.Log("[Пенофол] " + hint, this);
        }

        public override void UpdateHeldPose(Transform handAnchor)
        {
            _look.Pose(handAnchor);
            base.UpdateHeldPose(handAnchor);
            if ((_target != null || _nestTarget != null) && base.IsOwner)
            {
                // рулон тянется к куску и катится — «заворачиваю»
                transform.position = Vector3.Lerp(transform.position, _aimPoint + Vector3.up * 0.06f, 0.5f);
                if (_spin != null) _spin.Rotate(Vector3.up, 540f * Time.deltaTime, Space.Self);
            }
        }

        private void LateUpdate()
        {
            if (base.IsOwner) _look.Late(false, false);
        }

        public override void ServerOnDrop(PlayerHand hand, Vector3 tossDirection, float force = 0f)
        {
            _look.Release();
            base.ServerOnDrop(hand, tossDirection, force);
        }

        private void OnGUI()
        {
            if (!base.IsOwner || !_look.Held || Event.current.type != EventType.Repaint) return;
            if (_style == null) _style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 15, fontStyle = FontStyle.Bold };
            float cx = Screen.width * 0.5f, y = Screen.height * 0.66f;
            string line = "Пенофол · ЛКМ — завернуть или сделать форму · Shift + ЛКМ — баня · ПКМ — снять";
            GUI.Label(new Rect(cx - 380f, y, 760f, 24f), line, _style);
            if (_target == null && _nestTarget == null) return;
            float k = Mathf.Clamp01(_t / Mathf.Max(0.1f, _holdSeconds));
            int nst = _nestTarget != null ? _nestTarget.StateOf(_nestIdx) : 0;
            string what = _nestTarget != null ? (nst == KroshkaOvenNests.None ? $"кладу гнездо из пенофола на место {_nestIdx + 1}…"
                                                : nst == KroshkaOvenNests.Open ? $"закрываю гнездо {_nestIdx + 1} пенофолом…" : $"открываю гнездо {_nestIdx + 1}…")
                        : _target.Wrap == 0 ? "заворачиваю лодочкой…" : _target.Wrap == 1 ? "заворачиваю полностью…" : "уже завёрнут";
            GUI.Label(new Rect(cx - 200f, y + 26f, 400f, 22f), what, _style);
            Color old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.55f); GUI.DrawTexture(new Rect(cx - 121f, y + 50f, 242f, 12f), Texture2D.whiteTexture);
            GUI.color = new Color(0.8f, 0.85f, 0.9f); GUI.DrawTexture(new Rect(cx - 120f, y + 51f, 240f * k, 10f), Texture2D.whiteTexture);
            GUI.color = old;
        }

#if UNITY_EDITOR
        public void EditorSetup(Transform spin) { _spin = spin; UnityEditor.EditorUtility.SetDirty(this); }
#endif
    }
}
