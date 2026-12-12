using CatCooks.Food.Supply;
using CatCooks.Food.Tools;
using FishNet;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food
{
    [RequireComponent(typeof(Rigidbody))]
    public sealed class CodWhole : PickupItem, IHammerTarget, ICuttable
    {
        [SerializeField] private bool _frame;
        private readonly SyncVar<bool> _stunned = new(false);
        private readonly SyncVar<int> _flops = new(0);
        private static readonly int Bend = Shader.PropertyToID("_FishBend");
        private Renderer _visual;
        private MaterialPropertyBlock _properties;
        private float _nextFlop, _flopAt = -10f;
        private float _escapeUntil;
        private Vector3 _hopDirection;
        private SupplyCrate _deliveryCrate;
        private int _seenFlops;
        private bool _cut, _drawnMotion;

        public bool CanCut => !_frame && !_cut && !IsHeldNet;
        internal bool CanBeStunned => CanCut && !_stunned.Value;
        public float SecondsPerCut => .73f;
        public bool ClampWhileCutting => true;
        public string CutLabel => "Треска · два филе";
        public Color CrumbColor => new(.75f, .82f, .74f);
        public Vector3 CutPoint() => transform.TransformPoint(new Vector3(.26f, .19f, 0f));

        protected override void Awake()
        {
            base.Awake();
            _visual = GetComponentInChildren<MeshRenderer>();
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            _nextFlop = Time.time + Random.Range(.35f, 1.4f);
            _hopDirection = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Vector3.forward;
        }

        internal void ServerStartDeliveryHops(Vector3 center, SupplyCrate crate = null)
        {
            if (!IsServerInitialized || !CanBeStunned) return;
            Vector3 outward = Vector3.ProjectOnPlane(transform.position - center, Vector3.up);
            if (outward.sqrMagnitude > .04f) _hopDirection = outward.normalized;
            _deliveryCrate = crate;
            // Let the delivery's initial settling finish before applying a hop.
            _nextFlop = Time.time + Random.Range(2.6f, 4f);
            _escapeUntil = _nextFlop + 12f;
        }

        private void FixedUpdate()
        {
            if (!IsServerInitialized || !CanBeStunned || _rb.isKinematic || Time.time < _nextFlop) return;
            _nextFlop = Time.time + Random.Range(.22f, .43f);
            Bounds bounds = _col.bounds;
            if (_rb.linearVelocity.sqrMagnitude > 1.2f ||
                !Physics.Raycast(bounds.center, Vector3.down, bounds.extents.y + .15f, ~0, QueryTriggerInteraction.Ignore)) return;

            bool escaping = Time.time < _escapeUntil;
            bool inCrate = escaping && IsInsideDeliveryCrate(bounds.center);
            float turn = escaping ? 16f : 48f;
            Vector3 heading = Quaternion.Euler(0f, Random.Range(-turn, turn), 0f) * _hopDirection;
            Vector3 step = SupportedHop(heading, bounds.center, inCrate);
            if (step == Vector3.zero)
            {
                _hopDirection = Quaternion.Euler(0f, Random.Range(95f, 185f), 0f) * _hopDirection;
            }
            else _hopDirection = step;

            _nextFlop = Time.time + (escaping ? Random.Range(.85f, 1.65f) : Random.Range(2.3f, 4.1f));
            float lift = inCrate ? Random.Range(4.3f, 4.8f) : Random.Range(2.6f, 3.25f);
            float speed = escaping ? Random.Range(1.6f, 2.25f) : Random.Range(.8f, 1.35f);
            _flops.Value++;
            _rb.WakeUp();
            _rb.AddForce(Vector3.up * lift + step * speed, ForceMode.VelocityChange);
            float roll = _flops.Value % 2 == 0 ? 2.1f : -2.1f;
            _rb.AddTorque(transform.right * roll + Vector3.up * Random.Range(-.55f, .55f), ForceMode.VelocityChange);
        }

        private bool IsInsideDeliveryCrate(Vector3 center)
        {
            if (_deliveryCrate == null) return false;
            Vector3 local = _deliveryCrate.transform.InverseTransformPoint(center) - _deliveryCrate.InnerBottom;
            Vector3 half = _deliveryCrate.Outer * .5f;
            if (Mathf.Abs(local.x) <= half.x && Mathf.Abs(local.z) <= half.z &&
                local.y <= _deliveryCrate.InnerSize.y + .3f) return true;
            _deliveryCrate = null;
            return false;
        }

        private static Vector3 SupportedHop(Vector3 direction, Vector3 center, bool clearingCrate)
        {
            // A crate floor or the deck counts as support. A drop into an open storey doesn't.
            for (int i = 0; i < 3; i++)
            {
                Vector3 landing = center + direction * 1.05f + Vector3.up * .1f;
                bool blocked = !clearingCrate && Physics.Raycast(center, direction, .95f, ~0, QueryTriggerInteraction.Ignore);
                if (!blocked && Physics.Raycast(landing, Vector3.down, 1.85f, ~0, QueryTriggerInteraction.Ignore))
                    return direction;
                direction = Quaternion.Euler(0f, 95f, 0f) * direction;
            }
            return Vector3.zero;
        }

        private void LateUpdate()
        {
            if (_visual == null || !IsClientInitialized) return;
            if (_flops.Value != _seenFlops) { _seenFlops = _flops.Value; _flopAt = Time.time; }
            float age = Time.time - _flopAt;
            const float duration = .62f;
            bool moving = !_frame && !_stunned.Value && !IsHeldNet && age >= 0f && age < duration;
            if (!moving && !_drawnMotion) return;
            _drawnMotion = moving;
            _properties ??= new MaterialPropertyBlock();
            _properties.SetFloat(Bend, moving ? Mathf.Sin(age * 21f) * (1f - age / duration) * .64f : 0f);
            _visual.SetPropertyBlock(_properties);
        }

        public void ServerHammerHit(Vector3 point, Vector3 direction)
        {
            if (!IsServerInitialized || !CanBeStunned) return;
            _stunned.Value = true;
            if (_rb.isKinematic) return;
            Vector3 horizontal = Vector3.ProjectOnPlane(direction, Vector3.up).normalized;
            _rb.linearVelocity = Vector3.ClampMagnitude(_rb.linearVelocity, 1.1f);
            _rb.AddForce(Vector3.up * .8f + horizontal * .48f, ForceMode.VelocityChange);
            _rb.AddTorque(transform.right * .75f, ForceMode.VelocityChange);
        }

        public void ServerSetClamped(bool value)
        {
            if (!IsServerInitialized || _frame || _cut || IsHeldNet) return;
            if (value) _stunned.Value = true;
            _rb.isKinematic = value;
            _rb.useGravity = !value;
        }

        [Server]
        public void ServerCutOne(ProcessDef process, float quality)
        {
            var assets = CodAssets.Get;
            if (!CanCut || assets?.FilletPrefab == null || assets.FramePrefab == null || InstanceFinder.ServerManager == null) return;
            _cut = _stunned.Value = true;
            Vector3 center = transform.position;
            Quaternion flat = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
            for (int side = -1; side <= 1; side += 2)
            {
                CodFillet fillet = Instantiate(assets.FilletPrefab,
                    center + flat * new Vector3(.08f, .17f, side * .60f), flat);
                InstanceFinder.ServerManager.Spawn(fillet.gameObject);
            }
            var frame = Instantiate(assets.FramePrefab, center + Vector3.up * .05f, flat);
            InstanceFinder.ServerManager.Spawn(frame.gameObject);
            NetworkObject.Despawn();
        }

        internal string Hint() => _frame ? "Остов трески · голова, хребет и хвост" :
            _stunned.Value ? "Треска оглушена · пила или бензопила даст 2 филе" :
            "Живая треска · оглуши лопатой или кувалдой либо начни пилить";
    }
}
