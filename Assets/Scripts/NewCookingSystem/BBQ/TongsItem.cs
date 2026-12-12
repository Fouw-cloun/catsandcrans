using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// КЛЕЩИ — горячее руками не взять, клещами можно.
    ///   ЛКМ по рёбрам — перевернуть (любые, и горячие).
    ///   ПКМ по рёбрам — взять (повиснут на клещах); ещё раз ПКМ — отпустить.
    ///   Взятые: ЛКМ — поставить ровно (смотришь на решётку духовки или на стол).
    /// ═══ НА КОРНЕ ═══ NetworkObject · NetworkTransform · Rigidbody · коллайдер · этот компонент.
    /// Tip — дочерняя точка между губками (меню ставит на дальний конец модели).
    /// Jaw A / Jaw B — по желанию: губки, сходятся, когда что-то держишь.
    /// </summary>
    public sealed class TongsItem : PickupItem
    {
        [SerializeField] private Transform _tip;
        [Tooltip("Губки (по желанию) — сходятся (поворот вокруг своей Y), когда держишь")]
        [SerializeField] private Transform _jawA, _jawB;
        [SerializeField] private float _jawClose = 5f;
        [SerializeField] private float _reach = 3f;
        [SerializeField] private bool _log = true;

        private readonly SyncVar<NetworkObject> _holding = new SyncVar<NetworkObject>(null);
        private Quaternion _jawARest, _jawBRest;
        private float _jaw;
        private readonly SyncVar<string> _fishNotice = new(string.Empty);
        private CodFillet HeldFish() => _holding.Value != null ? _holding.Value.GetComponent<CodFillet>() : null;
        internal string CodHint()
        {
            var fish = HeldFish();
            return fish != null ? fish.Hint() + (string.IsNullOrEmpty(_fishNotice.Value) ? "" : "\n" + _fishNotice.Value) : null;
        }

        public Transform Tip => _tip != null ? _tip : transform;
        public bool Holding => _holding.Value != null;
        internal bool HoldingCod => HeldFish() != null;
        internal float FishReach => ToolRay.Reach(_reach);

        protected override void Awake()
        {
            base.Awake();
            _canPickup = true;
            if (_tip == null) _tip = transform.Find("Tip");
            if (_jawA != null) _jawARest = _jawA.localRotation;
            if (_jawB != null) _jawBRest = _jawB.localRotation;
        }

        private RibsRack AimRack(UseContext ctx)
        {
            Vector3 dir = ctx.Direction.sqrMagnitude > 1e-6f ? ctx.Direction.normalized : transform.forward;
            RaycastHit[] hits = Physics.RaycastAll(ctx.Origin, dir, _reach, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue; RibsRack res = null;
            foreach (RaycastHit h in hits)
            {
                if (h.collider == null || h.collider.transform.IsChildOf(transform) || h.distance >= best) continue;
                RibsRack r = h.collider.GetComponentInParent<RibsRack>();
                if (r == null) continue;
                best = h.distance; res = r;
            }
            return res;
        }

        /// <summary>ЛКМ: перевернуть рёбра / поставить взятые.</summary>
        public override void ServerPrimaryUse(UseContext ctx)
        {
            CodFillet fish = HeldFish();
            if (fish != null)
            {
                CodAssets.Aim(ctx, transform, FishReach, out RaycastHit target);
                Cookware plate = ctx.Hand != null && (ctx.Origin - ctx.Hand.transform.position).sqrMagnitude <= 16f &&
                    ctx.Direction.sqrMagnitude > .5f && fish.ReadyToPlate
                    ? FishServingPlate.Aim(new Ray(ctx.Origin, ctx.Direction.normalized), FishReach, transform, fish.transform)
                    : null;
                _fishNotice.Value = fish.ServerUseTongs(this, target, plate) ?? "";
                if (!fish.IsHeldBy(this)) _holding.Value = null;
                return;
            }
            RibsRack held = HeldRack();
            if (held != null)
            {
                if (GrillPlacement.Find(ctx, held.transform, _reach, out GrillPlacement.Spot spot))
                {
                    held.ServerRelease();
                    _holding.Value = null;
                    held.PlaceFlat(spot);
                    if (_log) Debug.Log($"[Клещи] поставил «{held.name}»" + (spot.Oven != null ? $" на решётку «{spot.Oven.name}»" : ""), this);
                }
                else if (_log) Debug.Log("[Клещи] некуда поставить — смотри на решётку духовки или на стол (ПКМ — просто отпустить)", this);
                return;
            }
            RibsRack r = AimRack(ctx);
            if (r == null) { if (_log) Debug.Log("[Клещи] ЛКМ по рёбрам — перевернуть, ПКМ — взять", this); return; }
            r.ServerFlip("клещами");
        }

        /// <summary>ПКМ: взять / отпустить.</summary>
        public override void ServerSecondaryUse(UseContext ctx)
        {
            CodFillet fish = HeldFish();
            if (fish != null)
            {
                fish.ServerRelease();
                _holding.Value = null;
                _fishNotice.Value = "";
                return;
            }
            if (!Holding && CodAssets.Aim(ctx, transform, FishReach, out RaycastHit target))
            {
                CodFillet aimed = target.collider.GetComponentInParent<CodFillet>();
                if (aimed == null && target.collider.GetComponentInParent<CodOilPan>() is CodOilPan pan)
                    aimed = pan.ServerAimAtFillet(ctx, target, FishReach);
                if (aimed != null)
                {
                    if (aimed.ServerGrab(this))
                    {
                        _holding.Value = aimed.NetworkObject;
                        _fishNotice.Value = "";
                    }
                    return;
                }
            }
            RibsRack held = HeldRack();
            if (held != null)
            {
                held.ServerRelease();
                _holding.Value = null;
                if (_log) Debug.Log($"[Клещи] отпустил «{held.name}»", this);
                return;
            }
            RibsRack r = AimRack(ctx);
            if (r == null) { if (_log) Debug.Log("[Клещи] ПКМ по рёбрам — взять (горячие тоже)", this); return; }
            if (r.ServerGrab(base.NetworkObject)) _holding.Value = r.NetworkObject;
        }

        private RibsRack HeldRack()
        {
            NetworkObject h = _holding.Value;
            if (h == null) return null;
            RibsRack r = h.GetComponent<RibsRack>();
            if (r == null || r.GrabbedBy != base.NetworkObject) { _holding.Value = null; return null; }
            return r;
        }

        public override void ServerOnDrop(PlayerHand hand, Vector3 tossDirection, float force = 0f)
        {
            ReleaseFish();
            RibsRack held = HeldRack();
            if (held != null) { held.ServerRelease(); _holding.Value = null; }
            base.ServerOnDrop(hand, tossDirection, force);
        }

        public override void ServerReleaseOrphan()
        {
            ReleaseFish();
            base.ServerReleaseOrphan();
        }

        private void ReleaseFish()
        {
            if (!(HeldFish() is CodFillet fish)) return;
            fish.ServerRelease();
            _holding.Value = null;
            _fishNotice.Value = "";
        }

        private void LateUpdate()
        {
            _jaw = Mathf.MoveTowards(_jaw, Holding ? 1f : 0f, Time.deltaTime * 6f);
            if (_jawA != null) _jawA.localRotation = _jawARest * Quaternion.Euler(0f, _jawClose * _jaw, 0f);
            if (_jawB != null) _jawB.localRotation = _jawBRest * Quaternion.Euler(0f, -_jawClose * _jaw, 0f);
        }

#if UNITY_EDITOR
        public void EditorSetup(Transform tip) { _tip = tip; UnityEditor.EditorUtility.SetDirty(this); }
#endif
    }
}
