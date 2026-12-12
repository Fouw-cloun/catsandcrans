using CatCooks.Food.Tools;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(LiquidDoseJarItem), typeof(BoxCollider))]
    public sealed class CondensedMilkCan : NetworkBehaviour
    {
        [SerializeField] private Transform _body;
        [SerializeField] private GameObject _puncture;
        [SerializeField] private Transform _outlet;
        private readonly SyncVar<byte> _state = new(0);
        private readonly SyncVar<byte> _swell = new(0);
        private LiquidDoseJarItem _jar;
        private BoxCollider _box;
        private Vector3 _bodyScale;
        private float _nextHeat, _warmth, _vanish;
        private static readonly RaycastHit[] AimHits = new RaycastHit[24];
        private static readonly Color MilkColor = new(.97f, .85f, .61f);
        internal bool CanPour => _state.Value == 1;
        internal string Hint => _state.Value == 0 ? (_swell.Value >= 40 ? "Банка вздувается!" :
            "Запаянная сгущёнка · ЛКМ молотком, мастерком или лопатой · пробить крышку.") :
            (_state.Value == 2 ? "Банку разорвало." : $"Сгущёнка · {_jar.CanContents} порц. · ПКМ над тарой · вылить.");

        private void Awake()
        {
            _jar = GetComponent<LiquidDoseJarItem>();
            _box = GetComponent<BoxCollider>();
            if (_body != null) _bodyScale = _body.localScale;
        }

        internal static CondensedMilkCan Aim(Ray ray, float reach, Transform tool, out Vector3 point)
        {
            point = default;
            int count = Physics.RaycastNonAlloc(ray, AimHits, reach, ~0, QueryTriggerInteraction.Ignore);
            CondensedMilkCan found = null;
            float best = reach;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = AimHits[i];
                Collider c = hit.collider;
                if (c == null || hit.distance >= best || c.transform.IsChildOf(tool) || c.GetComponentInParent<PlayerInteractor>() != null) continue;
                best = hit.distance;
                point = hit.point;
                found = c.GetComponentInParent<CondensedMilkCan>();
            }
            return found != null && found.IsSpawned && !found._jar.IsHeldNet ? found : null;
        }

        internal bool ServerTap(Vector3 point, bool heavy)
        {
            if (!IsServerInitialized || _state.Value != 0 || _jar.ServerHolder != null || _box.bounds.SqrDistance(point) > .36f)
                return false;
            if (heavy) { ServerBurst(); return true; }
            _state.Value = 1;
            _swell.Value = 0;
            Vector3 at = Outlet;
            if (Random.value < .18f)
            {
                Vector3 side = Random.onUnitSphere;
                side.y = Mathf.Abs(side.y) * .30f + .12f;
                int splashed = _jar.ServerTakeFromCan(1);
                Spill(at, side.normalized, splashed);
                RpcJet(at, side.normalized, false);
            }
            else RpcJet(at, transform.up, false);
            return true;
        }

        private Vector3 Outlet => _outlet != null ? _outlet.position : _box.bounds.center + transform.up * _box.bounds.extents.y;

        private void Update()
        {
            if (IsServerInitialized)
            {
                if (_state.Value == 2 && Time.time >= _vanish) { NetworkObject.Despawn(); return; }
                if (_state.Value == 0 && Time.time >= _nextHeat)
                {
                    _nextHeat = Time.time + .10f;
                    _warmth = Mathf.Clamp01(_warmth + (InTorchJet() ? .065f : -.035f));
                    byte visual = (byte)Mathf.RoundToInt(_warmth * 255f);
                    if (_swell.Value != visual) _swell.Value = visual;
                    if (_warmth >= 1f) ServerBurst();
                }
            }
            if (Application.isBatchMode || _body == null) return;
            if (_puncture != null && _puncture.activeSelf != CanPour) _puncture.SetActive(CanPour);
            float grow = _state.Value == 2 ? 0f : 1f + _swell.Value / 255f * .19f;
            _body.localScale = Vector3.Lerp(_body.localScale, _bodyScale * grow, 1f - Mathf.Exp(-Time.deltaTime * 18f));
        }

        private bool InTorchJet()
        {
            foreach (IHeatJet jet in HeatJets.All)
            {
                if (!(jet is BlowTorchItem torch) || torch == null || !jet.JetActive) continue;
                Bounds box = _box.bounds;
                box.Expand(jet.JetRadius * 2f);
                Ray ray = new(jet.JetOrigin, jet.JetDirection);
                if (!box.IntersectRay(ray, out float distance) || distance > jet.JetLength) continue;
                if (Physics.Raycast(ray, out RaycastHit hit, distance, ~0, QueryTriggerInteraction.Ignore) &&
                    !hit.transform.IsChildOf(transform) && !hit.transform.IsChildOf(jet.JetRoot)) continue;
                return true;
            }
            return false;
        }

        private void ServerBurst()
        {
            if (_state.Value != 0) return;
            _state.Value = 2;
            _vanish = Time.time + .35f;
            Vector3 at = Outlet;
            int stock = _jar.ServerTakeFromCan(_jar.CanContents);
            for (int i = 0; i < stock; i++)
            {
                float angle = Random.Range(0f, 360f) * Mathf.Deg2Rad;
                Spill(at, new Vector3(Mathf.Cos(angle), .08f, Mathf.Sin(angle)), 1);
            }
            RpcJet(at, Vector3.up, true);
        }

        private void Spill(Vector3 start, Vector3 direction, int count)
        {
            SuissaAssets a = SuissaAssets.Get;
            if (a == null || count <= 0) return;
            Vector3 at = start + direction * .22f;
            if (Physics.Raycast(at, direction, out RaycastHit direct, 3f, ~0, QueryTriggerInteraction.Ignore))
            {
                Cookware vessel = direct.collider.GetComponentInParent<Cookware>();
                if (vessel != null && vessel.IsServerInitialized && !vessel.IsFull)
                {
                    vessel.ServerAddContent(a.Milk.Id, FoodState.Poured, count, 0, true);
                    return;
                }
                at = direct.point;
            }
            else at += direction * 2f;
            LiquidPuddle puddle = LiquidPuddle.DefaultPrefab;
            if (puddle != null && Physics.Raycast(at + Vector3.up * .32f, Vector3.down, out RaycastHit hit, 5f, ~0, QueryTriggerInteraction.Ignore))
                LiquidPuddle.ServerAddAt(puddle, a.Milk.Id, hit.point, count);
        }

        [ObserversRpc]
        private void RpcJet(Vector3 at, Vector3 direction, bool burst)
        {
            LiquidFx.Splash(at, direction, MilkColor, burst ? 42 : 10, burst ? .085f : .042f, burst ? 4.1f : 2.8f);
            if (!burst) return;
            for (int i = 0; i < 6; i++)
            {
                float angle = i * 1.0472f;
                Vector3 side = new(Mathf.Cos(angle), .5f, Mathf.Sin(angle));
                LiquidFx.Splash(at, side.normalized, MilkColor, 7, .055f, 3.1f);
            }
        }
    }
}
