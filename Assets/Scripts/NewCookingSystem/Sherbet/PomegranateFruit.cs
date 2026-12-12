using System.Collections.Generic;
using FishNet.Connection;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food
{
    public sealed class PomegranateFruit : FoodPiece, IFoodPutHandler, ICuttable
    {
        internal static readonly HashSet<PomegranateFruit> SpawnedFruit = new();
        [SerializeField] private Mesh _crackedMesh;
        [SerializeField] private PomegranateFruit _firstHalf;
        [SerializeField] private PomegranateFruit _secondHalf;
        [SerializeField, Min(1)] private int _juiceYield = SherbetAssets.JuicePerFruit;
        private MeshFilter _shell;
        private Mesh _wholeMesh;
        private Collider _pressCollider;

        // Одна и та же тара у хоста, у HUD и у инструмента удалённого игрока.
        private readonly SyncVar<NetworkBehaviour> _loadedIn = new();
        internal Cookware LoadedIn => _loadedIn.Value as Cookware;
        private readonly SyncVar<int> _juiceLeft = new();
        private int JuiceForNextHit => Mathf.CeilToInt((float)_juiceLeft.Value / Mathf.Max(1, Count));
        internal int SpaceForNextHit => JuiceForNextHit + (Count == 1 ? 1 : 0);
        public override void OnStartServer()
        {
            base.OnStartServer();
            _juiceLeft.Value = JuiceYield;
        }

        private float _nextLocate;
        private float _lastLanding = -10f;

        internal int JuiceYield => _juiceYield > 0 ? _juiceYield : SherbetAssets.JuicePerFruit;
        internal bool CanBePressed => isActiveAndEnabled && !IsConsumed && !IsHeld && !IsStacked &&
            (IsServerInitialized || !IsHeldNet) && Count > 0;
        internal Vector3 PressCenter
        {
            get
            {
                if (_pressCollider == null) _pressCollider = GetComponentInChildren<Collider>();
                return _pressCollider != null && _pressCollider.enabled ? _pressCollider.bounds.center : transform.position;
            }
        }
        public bool CanCut => _firstHalf != null && _secondHalf != null && !IsConsumed && !IsStacked &&
            Count == SherbetAssets.FruitHits;
        public float SecondsPerCut => 0f;
        public bool ClampWhileCutting => false;
        public string CutLabel => IsConsumed ? "гранат распилен пополам" : "гранат · один распил";
        public Color CrumbColor => Def != null ? Def.CrumbColor : new Color(.71f, .13f, .19f);

        public override void OnStartNetwork()
        {
            base.OnStartNetwork();
            SpawnedFruit.Add(this);
        }

        public override void OnStopNetwork()
        {
            SpawnedFruit.Remove(this);
            base.OnStopNetwork();
        }

        public void ConfigureSplit(Mesh crackedMesh, PomegranateFruit first, PomegranateFruit second, int juice)
        {
            _crackedMesh = crackedMesh;
            _firstHalf = first;
            _secondHalf = second;
            _juiceYield = juice;
        }

        public Vector3 CutPoint() => transform.position;

        public void ServerSetClamped(bool value) { }

        public void ServerCutOne(ProcessDef cutProcess, float quality01)
        {
            if (!IsServerInitialized || !CanCut || Def is not ProductDef product) return;
            Vector3 place = transform.position;
            Vector3 scale = transform.lossyScale;
            float width = Mathf.Max(.25f, Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z)));
            Vector3 side = Vector3.ProjectOnPlane(transform.right, Vector3.up).normalized;
            if (side.sqrMagnitude < .01f) side = Vector3.right;
            Quaternion rotation = Quaternion.LookRotation(Vector3.Cross(side, Vector3.up));
            Vector3 center = place + Vector3.up * (.11f * width);
            byte form = (byte)Mathf.RoundToInt(FormScore * Mathf.Clamp01(quality01));

            if (ServerHolder != null && ServerHolder.HeldItem == this) ServerHolder.ServerDrop(Vector3.zero);
            if (!ServerTryConsume()) return;

            float separation = .31f * width;
            SpawnHalf(_firstHalf, center + side * separation, rotation, scale, side, product, form);
            SpawnHalf(_secondHalf, center - side * separation, rotation * Quaternion.Euler(0, 180f, 0), scale, -side, product, form);
            NetworkObject.Despawn();
        }

        private void SpawnHalf(PomegranateFruit prefab, Vector3 position, Quaternion rotation, Vector3 scale,
            Vector3 direction, ProductDef product, byte form)
        {
            PomegranateFruit half = Instantiate(prefab, position, rotation);
            half.transform.localScale = scale;
            half.ServerPreset(product, FoodState.Pieces, Clean, Cook, form);
            Spawn(half.gameObject);
            if (half.TryGetComponent(out Rigidbody body) && !body.isKinematic)
                body.linearVelocity = direction * .48f + Vector3.up * .22f;
        }

        public bool ServerHandlePut(Cookware vessel, out bool accepted)
        {
            accepted = vessel != null && vessel.IsServerInitialized && CanBePressed &&
                (LoadedIn == vessel || Fits(vessel));
            if (accepted) ServerRegister(vessel);
            return true;
        }

        private void ServerRegister(Cookware vessel)
        {
            if (LoadedIn != vessel)
            {
                if (LoadedIn != null) LoadedIn.ServerDropLoose(this);
                _loadedIn.Value = vessel;
                if (vessel != null) Debug.Log($"[Шербет] {name} в таре «{vessel.name}», осталось ударов {Count}", this);
            }
            if (vessel != null) vessel.ServerAdoptLoose(this);
        }

        public override void ServerOnPickup(PlayerHand hand)
        {
            base.ServerOnPickup(hand);
            ServerRegister(null);
        }

        private void FixedUpdate()
        {
            if (!IsServerInitialized || Time.time < _nextLocate) return;
            _nextLocate = Time.time + .12f;
            if (!CanBePressed) { if (LoadedIn != null) ServerRegister(null); return; }

            // Проверяем опору даже у спящего Rigidbody и при отпускании уже внутри тары.
            // Луч из центра не попадает в собственный выпуклый коллайдер.
            Vector3 center = PressCenter;
            float reach = _pressCollider != null ? _pressCollider.bounds.extents.y + .16f : .45f;
            if (Physics.Raycast(center, Vector3.down, out RaycastHit hit, reach, ~0, QueryTriggerInteraction.Ignore) &&
                hit.normal.y > .18f && hit.collider.GetComponentInParent<Cookware>() is Cookware support &&
                support.IsServerInitialized && Eligible(support) && center.y <= support.MouthPoint.y + .38f)
            {
                ServerRegister(support);
                return;
            }

            if (LoadedIn != null && Fits(LoadedIn)) { ServerRegister(LoadedIn); return; }
            Cookware best = null;
            float nearest = float.PositiveInfinity;
            foreach (Cookware candidate in Cookware.All)
            {
                if (candidate == null || !candidate.IsServerInitialized || !Fits(candidate)) continue;
                float distance = (candidate.MouthPoint - center).sqrMagnitude;
                if (distance < nearest) { best = candidate; nearest = distance; }
            }
            ServerRegister(best);
        }

        private static bool Eligible(Cookware vessel) => vessel != null && vessel.isActiveAndEnabled &&
            (vessel.Def != null || vessel.TryGetComponent<RyumkaGate>(out _)) &&
            !(vessel.TryGetComponent(out PotLidSocket lid) && lid.HasLid) &&
            !(vessel.TryGetComponent(out RyumkaGate gate) && gate.State != RyumkaGate.GateState.Closed);

        internal bool IsInVessel(Cookware vessel)
        {
            if (!CanBePressed || !Eligible(vessel)) return false;
            if (LoadedIn != null) return LoadedIn == vessel;
            if (vessel.TryGetComponent(out SherbetPress press) && press.HasRegistered(this)) return true;
            return Fits(vessel);
        }

        private bool Fits(Cookware vessel)
        {
            if (!Eligible(vessel)) return false;
            if (vessel.TryGetComponent(out SherbetPress press) && press.ContainsFruit(this)) return true;

            if (vessel.IsBankaTray && vessel.TryGetComponent(out MeshFilter filter) && filter.sharedMesh != null)
            {
                Transform frame = filter.transform;
                Bounds shell = filter.sharedMesh.bounds;
                Vector3 centerLocal = frame.InverseTransformPoint(PressCenter);
                // Внутренность модели, с малым допуском у бортика. Не включаем ручки и предметы снаружи.
                Vector3 inner = shell.extents * .96f;
                Vector3 delta = centerLocal - shell.center;
                Vector3 up = frame.InverseTransformDirection(Vector3.up);
                int vertical = Mathf.Abs(up.x) > Mathf.Abs(up.y) ? 0 : 1;
                if (Mathf.Abs(up.z) > Mathf.Abs(up[vertical])) vertical = 2;
                inner[vertical] = shell.extents[vertical] + .16f / Mathf.Max(.001f, Mathf.Abs(frame.lossyScale[vertical]));
                if (Mathf.Abs(delta.x) <= inner.x && Mathf.Abs(delta.y) <= inner.y && Mathf.Abs(delta.z) <= inner.z)
                    return true;
            }
            Collider volume = vessel.InsideVolume;
            if (volume == null || !volume.enabled || !volume.gameObject.activeInHierarchy) return false;

            // У части корыт Receive начинается выше дна. Разрешаем плод у дна и
            // вдоль стенок, проверяя сам коллайдер в его мировом положении.
            Bounds bounds = volume.bounds;
            Vector3 center = PressCenter;
            if (center.y < bounds.min.y - .30f || center.y > Mathf.Max(bounds.max.y, vessel.MouthPoint.y) + .24f)
                return false;
            center.y = Mathf.Clamp(center.y, bounds.min.y, bounds.max.y);
            Vector3 closest = volume is MeshCollider mesh && !mesh.convex
                ? bounds.ClosestPoint(center) : volume.ClosestPoint(center);
            Vector3 side = center - closest;
            side.y = 0f;
            return side.sqrMagnitude <= .20f * .20f;
        }

        internal static PomegranateFruit NearestIn(Cookware vessel, Vector3 at)
        {
            if (!Eligible(vessel)) return null;

            PomegranateFruit best = null;
            float distance = float.PositiveInfinity;
            // Тот же список физических кусков, который использует давка клюквы.
            foreach (FoodPiece piece in vessel.Loose)
            {
                if (piece is not PomegranateFruit fruit || !fruit.CanBePressed ||
                    (fruit.LoadedIn != null && fruit.LoadedIn != vessel)) continue;
                Vector3 delta = fruit.PressCenter - at;
                delta.y *= .3f;
                if (delta.sqrMagnitude >= distance) continue;
                distance = delta.sqrMagnitude;
                best = fruit;
            }
            if (best == null && vessel.TryGetComponent(out SherbetPress press)) best = press.NearestFruit(at);
            return best;
        }

        internal bool WithinReach(Vector3 point, float radius)
        {
            Vector3 offset = point - PressCenter;
            return Mathf.Abs(offset.y) <= .85f && offset.x * offset.x + offset.z * offset.z <= radius * radius;
        }

        internal static PomegranateFruit AtToolTip(Vector3 tip, float radius, out Cookware vessel)
        {
            vessel = null;
            PomegranateFruit nearest = null;
            float best = radius * radius;
            foreach (PomegranateFruit fruit in SpawnedFruit)
            {
                if (fruit == null || !fruit.CanBePressed) continue;
                Vector3 center = fruit.PressCenter;
                Collider col = fruit._pressCollider;
                Vector3 closest = col != null && col.enabled ? col.ClosestPoint(tip) : center;
                float distance = (closest - tip).sqrMagnitude;
                if (distance > best) continue;
                Cookware candidate = fruit.LoadedIn;
                if (candidate == null)
                {
                    float cost = float.PositiveInfinity;
                    foreach (Cookware pot in Cookware.All)
                    {
                        if (pot == null || !fruit.Fits(pot)) continue;
                        float d = (pot.MouthPoint - center).sqrMagnitude;
                        if (d < cost) { cost = d; candidate = pot; }
                    }
                }
                if (!Eligible(candidate)) continue;
                vessel = candidate;
                nearest = fruit;
                best = distance;
            }
            return nearest;
        }

        internal static PomegranateFruit NearLoaded(Vector3 point, float radius)
        {
            PomegranateFruit nearest = null;
            float best = float.PositiveInfinity;
            foreach (PomegranateFruit f in SpawnedFruit)
            {
                if (f == null || f.LoadedIn == null || !f.IsInVessel(f.LoadedIn) || !f.WithinReach(point, radius)) continue;
                float d = (f.PressCenter - point).sqrMagnitude;
                if (d < best) { best = d; nearest = f; }
            }
            return nearest;
        }

        [ServerRpc(RequireOwnership = false)]
        internal void CmdFootPress(Vector3 feet, NetworkConnection sender = null)
        {
            if (sender == null || LoadedIn == null || Time.time - _lastLanding < .15f ||
                !WithinReach(feet, .92f)) return;
            foreach (NetworkObject obj in sender.Objects)
            {
                if (obj == null || !obj.TryGetComponent<FirstPersonController>(out _) ||
                    (obj.transform.position - feet).sqrMagnitude > 3f * 3f) continue;
                _lastLanding = Time.time;
                ServerPressInto(LoadedIn, 1);
                return;
            }
        }

        internal int ServerPressInto(Cookware vessel, int strength)
        {
            if (!IsServerInitialized || vessel == null || !vessel.IsServerInitialized || strength <= 0 ||
                !CanBePressed || !Eligible(vessel) || (LoadedIn != null && LoadedIn != vessel) ||
                SherbetAssets.Get is not SherbetAssets art || art.Juice == null || art.Pomace == null) return 0;

            SherbetPress press = vessel.GetComponent<SherbetPress>();
            if (!IsInVessel(vessel))
            {
                bool found = false;
                foreach (FoodPiece piece in vessel.Loose)
                    if (piece == this) { found = true; break; }
                if (!found) return 0;
            }

            int hits = Mathf.Min(strength, Count);
            int done = 0;
            while (done < hits)
            {
                bool last = Count == 1;
                int juice = JuiceForNextHit;
                int peel = last ? 1 : 0;
                if (press == null && vessel.FreeSpace < juice + peel) break;
                if (last && !ServerTryConsume()) break;

                _juiceLeft.Value -= juice;
                if (!last) ServerSetCount(Count - 1);
                if (press != null) press.ServerCollect(art, juice, peel);
                else
                {
                    if (juice > 0) vessel.ServerAddContent(art.Juice.Id, FoodState.Poured, juice, 0, false);
                    if (last) vessel.ServerAddContent(art.Pomace.Id, FoodState.Pieces, 1, 0, false);
                }
                done++;
                if (last)
                {
                    if (LoadedIn == vessel) ServerRegister(null);
                    else vessel.ServerDropLoose(this);
                    if (NetworkObject != null && NetworkObject.IsSpawned) NetworkObject.Despawn();
                    break;
                }
            }
            if (done > 0) vessel.ServerAgitate(.62f);
            return done;
        }

        private void LateUpdate()
        {
            if (!IsClientInitialized || _crackedMesh == null) return;
            if (_shell == null)
            {
                _shell = GetComponent<MeshFilter>();
                if (_shell == null) return;
                _wholeMesh = _shell.sharedMesh;
            }
            Mesh next = Count < SherbetAssets.FruitHits ? _crackedMesh : _wholeMesh;
            if (_shell.sharedMesh != next) _shell.sharedMesh = next;
        }
    }
}
