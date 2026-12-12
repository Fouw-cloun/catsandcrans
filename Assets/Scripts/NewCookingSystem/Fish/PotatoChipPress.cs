using System.Collections;
using System.Collections.Generic;
using CatCooks.Food.Tools;
using FishNet;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Rigidbody))]
    public sealed class PotatoChipPress : NetworkBehaviour, IHammerTarget
    {
        private const int SlotCount = 3;
        [SerializeField] private ProductDef _potato;
        [SerializeField] private FoodPiece _chipPrefab;
        [SerializeField] private Transform[] _slots;
        [SerializeField] private Transform _outlet;
        [SerializeField] private CookwareDock _receiverDock;
        [SerializeField] private Transform _striker;
        [SerializeField] private Renderer[] _slotLights;

        private readonly SyncVar<byte> _loadedMask = new(0);
        private readonly SyncVar<bool> _working = new(false), _receiverFull = new(false);
        private readonly FoodPiece[] _loaded = new FoodPiece[SlotCount];
        private readonly bool[] _hadGravity = new bool[SlotCount];
        private readonly byte[] _batchClean = new byte[SlotCount];
        private static readonly List<PotatoChipPress> Active = new();
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        private MaterialPropertyBlock _lightProperties;
        private Vector3 _strikerRest;
        private float _hitAt = -10f;
        private float _checkAt;
        private bool _animateHit;

        private void Awake()
        {
            if (_striker != null) _strikerRest = _striker.localPosition;
        }

        private void OnEnable()
        {
            Active.Add(this);
            if (_receiverDock != null) _receiverDock.CandidateFilter = FitsReceiver;
        }

        private void OnDisable()
        {
            Active.Remove(this);
            if (IsServerInitialized) ReleaseAll();
        }

        public override void OnStartClient()
        {
            base.OnStartClient();
            _loadedMask.OnChange += OnLoadChanged;
            DrawLights(_loadedMask.Value);
        }

        public override void OnStopClient()
        {
            _loadedMask.OnChange -= OnLoadChanged;
            base.OnStopClient();
        }

        public override void OnStopServer()
        {
            ReleaseAll();
            base.OnStopServer();
        }

        private void ReleaseAll()
        {
            StopAllCoroutines();
            for (int i = 0; i < _loaded.Length; i++)
            {
                FoodPiece potato = _loaded[i];
                _loaded[i] = null;
                if (potato == null || potato.IsConsumed || potato.IsHeld || potato.IsHeldNet) continue;
                if (potato.TryGetComponent(out Rigidbody body))
                {
                    body.isKinematic = false;
                    body.useGravity = _hadGravity[i];
                }
            }
            if (IsServerInitialized)
            {
                _loadedMask.Value = 0;
                _receiverFull.Value = false;
                _working.Value = false;
            }
        }

        private void OnTriggerEnter(Collider other) => TryLoad(other);
        private void OnTriggerStay(Collider other) => TryLoad(other);

        private bool CanTake(FoodPiece piece) => _potato != null && piece != null && piece.ProductId == _potato.Id &&
            (piece.State == FoodState.Raw || piece.State == FoodState.Dirty ||
             piece.State == FoodState.Washed || piece.State == FoodState.Peeled);

        private void TryLoad(Collider other)
        {
            if (!IsServerInitialized || _working.Value || _loadedMask.Value == 7 ||
                _slots == null || _slots.Length != SlotCount || other.isTrigger) return;
            Rigidbody body = other.attachedRigidbody;
            if (body == null || body.isKinematic || !body.TryGetComponent(out FoodPiece piece) ||
                !CanTake(piece) || piece.IsConsumed || piece.IsHeld || piece.IsHeldNet || !piece.IsSpawned) return;

            Bounds bounds = other.bounds;
            Vector3 local = transform.InverseTransformPoint(bounds.center);
            // A potato must enter the loading tray from above, not brush against its side.
            if (local.y < 1.43f || Mathf.Abs(local.x) > 1.35f || Mathf.Abs(local.z) > .52f) return;
            int slot = -1;
            float best = float.MaxValue;
            for (int i = 0; i < SlotCount; i++)
            {
                if (_loaded[i] != null || _slots[i] == null) continue;
                float d = (_slots[i].position - bounds.center).sqrMagnitude;
                if (d >= best) continue;
                slot = i;
                best = d;
            }
            if (slot < 0) return;

            _loaded[slot] = piece;
            _hadGravity[slot] = body.useGravity;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.useGravity = false;
            body.isKinematic = true;
            Vector3 bottom = new(bounds.center.x, bounds.min.y, bounds.center.z);
            Vector3 at = body.position + _slots[slot].position - bottom;
            body.position = at;
            piece.transform.position = at;
            _receiverFull.Value = false;
            RefreshLoaded();
        }

        private int RefreshLoaded()
        {
            byte mask = 0;
            int count = 0;
            for (int i = 0; i < SlotCount; i++)
            {
                FoodPiece piece = _loaded[i];
                if (piece == null || piece.IsConsumed || piece.IsHeld || piece.IsHeldNet || !piece.IsSpawned)
                {
                    _loaded[i] = null;
                    continue;
                }
                mask |= (byte)(1 << i);
                count++;
            }
            if (_loadedMask.Value != mask) _loadedMask.Value = mask;
            return count;
        }

        private bool IsTop(Vector3 point)
        {
            Vector3 p = transform.InverseTransformPoint(point);
            return p.y >= 1.36f && p.y <= 2.4f && Mathf.Abs(p.x) <= 1.52f && Mathf.Abs(p.z) <= .74f;
        }

        internal static PotatoChipPress AtInput(FoodPiece piece, Vector3 hit)
        {
            foreach (PotatoChipPress press in Active)
                if (press != null && press.CanTake(piece) && press.IsTop(hit)) return press;
            return null;
        }

        internal static bool ServerHitLoaded(FoodPiece piece)
        {
            if (piece == null || piece.IsHeld || piece.IsHeldNet) return false;
            foreach (PotatoChipPress press in Active)
            {
                if (press == null || !press.IsServerInitialized) continue;
                for (int i = 0; i < SlotCount; i++)
                {
                    if (press._loaded[i] != piece) continue;
                    press.ServerPress();
                    return true;
                }
            }
            return false;
        }

        public void ServerHammerHit(Vector3 point, Vector3 direction)
        {
            if (IsServerInitialized && IsTop(point)) ServerPress();
        }

        private void ServerPress()
        {
            if (_working.Value || _outlet == null || _chipPrefab == null || InstanceFinder.ServerManager == null) return;
            int count = RefreshLoaded();
            if (count == 0) return;
            Cookware vessel = FindReceiver();
            if (vessel == null) return;
            if (PotatoChipPiece.FreeSpace(vessel) < count * FoodMeasure.PotatoPortions)
            { _receiverFull.Value = true; return; }

            _working.Value = true;
            _receiverFull.Value = false;
            int batches = 0;
            for (int i = 0; i < SlotCount; i++)
            {
                FoodPiece piece = _loaded[i];
                _loaded[i] = null;
                if (piece == null || !piece.ServerTryConsume()) continue;
                _batchClean[batches++] = piece.Clean;
                piece.NetworkObject.Despawn();
            }
            _loadedMask.Value = 0;
            if (batches == 0) { _working.Value = false; return; }
            RpcPress();
            StartCoroutine(ServerDropChips(vessel, batches));
        }

        private Cookware FindReceiver()
        {
            if (_outlet == null) return null;
            Cookware nearest = null;
            float best = .32f * .32f;
            Vector3 outlet = transform.InverseTransformPoint(_outlet.position);
            foreach (Cookware vessel in Cookware.All)
            {
                if (!FitsReceiver(vessel)) continue;
                Vector3 mouth = transform.InverseTransformPoint(vessel.MouthPoint);
                float below = outlet.y - mouth.y;
                if (below < .075f || below > 1.12f) continue;
                float d = new Vector2(mouth.x - outlet.x, mouth.z - outlet.z).sqrMagnitude;
                if (d >= best) continue;
                nearest = vessel;
                best = d;
            }
            return nearest;
        }

        private bool FitsReceiver(Cookware vessel)
        {
            if (!isActiveAndEnabled || vessel == null || vessel.gameObject.scene != gameObject.scene || !vessel.isActiveAndEnabled ||
                vessel.Def == null || vessel.InsideVolume == null || !vessel.InsideVolume.enabled ||
                !vessel.InsideVolume.gameObject.activeInHierarchy ||
                (IsServerInitialized && !vessel.IsServerInitialized)) return false;
            if (vessel.GetComponentInParent<InteractableItem>() is InteractableItem item && item.IsHeldNet) return false;
            if (vessel.TryGetComponent(out PotLidSocket lid) && lid.HasLid) return false;
            Bounds size = vessel.InsideVolume.bounds;
            return Mathf.Max(size.size.x, size.size.z) <= 2.22f && Mathf.Min(size.size.x, size.size.z) >= .36f;
        }

        private IEnumerator ServerDropChips(Cookware vessel, int batches)
        {
            var interval = new WaitForSeconds(.073f);
            Vector3 initialMouth = vessel.MouthPoint;
            for (int batch = 0; batch < batches; batch++)
            for (int i = 0; i < FoodMeasure.PotatoPortions; i++)
            {
                Vector3 mouth = vessel != null ? vessel.MouthPoint : initialMouth;
                Vector3 correction = Vector3.ProjectOnPlane(mouth - _outlet.position, Vector3.up);
                if (correction.sqrMagnitude > .32f * .32f) correction = Vector3.zero;
                Vector2 spread = Random.insideUnitCircle * .084f;
                Vector3 at = _outlet.position + correction + transform.right * spread.x + transform.forward * spread.y;
                Quaternion rotation = Quaternion.Euler(0f, Random.Range(0f, 360f), Random.Range(65f, 105f));
                FoodPiece chip = Instantiate(_chipPrefab, at, rotation);
                chip.ServerPreset(null, FoodState.Pieces, _batchClean[batch], 0, 100);
                InstanceFinder.ServerManager.Spawn(chip.gameObject);
                if (chip.TryGetComponent(out Rigidbody body)) body.linearVelocity = Vector3.down * .6f;
                yield return interval;
            }
            yield return new WaitForSeconds(.32f);
            _working.Value = false;
        }

        [ObserversRpc]
        private void RpcPress()
        {
            if (Application.isBatchMode) return;
            _hitAt = Time.time;
            _animateHit = true;
            if (_striker != null)
                CCPowderFx.Hit(_striker.position + Vector3.up * .09f, Vector3.up,
                    new Color(.90f, .76f, .34f), .22f, .7f, .48f);
        }

        private void Update()
        {
            if (IsServerInitialized && !_working.Value && Time.time >= _checkAt)
            {
                _checkAt = Time.time + .18f;
                int count = RefreshLoaded();
                if (count > 0)
                {
                    Cookware vessel = FindReceiver();
                    _receiverFull.Value = vessel != null &&
                        PotatoChipPiece.FreeSpace(vessel) < count * FoodMeasure.PotatoPortions;
                }
                else _receiverFull.Value = false;
            }
            if (!_animateHit || _striker == null) return;
            float time = Time.time - _hitAt;
            float stroke = time < .09f ? time / .09f : 1f - (time - .09f) / .20f;
            _striker.localPosition = _strikerRest + Vector3.down * (.13f * Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(stroke)));
            if (stroke <= 0f && time >= .29f) _animateHit = false;
        }

        private void OnLoadChanged(byte _, byte mask, bool asServer)
        {
            if (!asServer) DrawLights(mask);
        }

        private void DrawLights(byte mask)
        {
            if (Application.isBatchMode || _slotLights == null) return;
            _lightProperties ??= new MaterialPropertyBlock();
            for (int i = 0; i < _slotLights.Length; i++)
            {
                Renderer light = _slotLights[i];
                if (light == null) continue;
                _lightProperties.SetColor(BaseColor, (mask & (1 << i)) != 0 ?
                    new Color(.30f, .86f, .30f) : new Color(.19f, .23f, .19f));
                light.SetPropertyBlock(_lightProperties);
            }
        }

        internal string Hint()
        {
            int count = (_loadedMask.Value & 1) + ((_loadedMask.Value >> 1) & 1) + ((_loadedMask.Value >> 2) & 1);
            string start = $"Картофельная решётка · {count}/{SlotCount}\n";
            Cookware receiver = FindReceiver();
            if (receiver != null)
                start += $"В ведре · {receiver.RawFries} брусков.\n";
            if (_working.Value) return start + "Бруски падают в тару.";
            if (count == 0)
                return start + "Положи 1–3 сырые картофелины сверху.\n" + FriesRecipe.Workflow;
            if (receiver == null)
                return start + "Поднеси открытое ведро под жёлоб и отпусти через G.";
            int free = IsServerInitialized ? PotatoChipPiece.FreeSpace(receiver) : receiver.FreeSpace - receiver.RawFries;
            if (free < count * FoodMeasure.PotatoPortions || _receiverFull.Value)
                return start + "В таре мало места · высыпь бруски или подставь пустое ведро.";
            return start + "ЛКМ кувалдой по бойку или картошке · один удар на всю партию.";
        }
    }
}
