using FishNet.Connection;
using FishNet.Object;
using UnityEngine;
namespace CatCooks.Food
{
    public sealed class BaklavaNut : FoodPiece, Tools.IHammerTarget
    {
        public ProductDef Shell, Kernel;
        public Mesh ShellMesh, KernelMesh, Husk;
        public Material ShellPaint, KernelPaint;
        private int _shown = -1;
        public bool Closed => Shell != null && ProductId == Shell.Id;
        public void ServerHammerHit(Vector3 point, Vector3 dir)
        {
            if (!IsServerInitialized || !Closed || Kernel == null || IsHeld || IsConsumed) return;
            ServerSetProductState(Kernel, FoodState.Raw);
            if (TryGetComponent<Rigidbody>(out var rb) && !rb.isKinematic)
                rb.linearVelocity = Vector3.up * .74f;
        }
        private static int _aimFrame = -1;
        private static float _lastSwing = -1f;

        // One local aim test per click for all spawned walnuts.
        private void CheckHammer()
        {
            if (!IsClientInitialized || !Closed || _aimFrame == Time.frameCount) return;
            _aimFrame = Time.frameCount;
            if (!Input.GetMouseButtonDown(0) || Time.time - _lastSwing < .32f ||
                Cursor.lockState != CursorLockMode.Locked) return;
            Camera cam = Camera.main;
            if (cam == null) return;
            PlayerHand hand = cam.GetComponentInParent<PlayerHand>();
            if (hand == null || !hand.IsOwner)
            {
                hand = null;
                foreach (var candidate in Object.FindObjectsByType<PlayerHand>(FindObjectsSortMode.None))
                    if (candidate.IsOwner) { hand = candidate; break; }
            }
            var hammer = hand != null ? hand.HeldItem : null;
            if (hammer == null || hammer.GetType().Name != "HammerItem") return;
            var hits = Physics.RaycastAll(cam.transform.position, cam.transform.forward, 1.8f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float best = float.PositiveInfinity;
            BaklavaNut target = null;
            foreach (var hit in hits)
            {
                if (hit.distance >= best || hit.collider.transform.IsChildOf(hammer.transform) ||
                    hit.collider.GetComponentInParent<PlayerHand>() == hand) continue;
                best = hit.distance;
                target = hit.collider.GetComponentInParent<BaklavaNut>();
            }
            if (target == null || !target.Closed || target.IsHeld || !target.IsSpawned) return;
            _lastSwing = Time.time;
            target.CmdTapWalnut(hand.NetworkObject);
        }

        [ServerRpc(RequireOwnership = false)]
        private void CmdTapWalnut(NetworkObject player, NetworkConnection sender = null)
        {
            if (!Closed || IsConsumed || IsHeld || sender == null || player == null ||
                player.Owner != sender || !player.TryGetComponent<PlayerHand>(out var hand)) return;
            var hammer = hand.HeldItem;
            if (hammer == null || hammer.GetType().Name != "HammerItem" || hammer.ServerHolder != hand) return;
            Vector3 from = hand.transform.position + Vector3.up * 1.35f;
            Vector3 delta = transform.position - from;
            if (delta.sqrMagnitude > 2.7f * 2.7f) return;
            foreach (var hit in Physics.RaycastAll(from, delta.normalized, delta.magnitude,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider.transform.IsChildOf(transform) || hit.collider.transform.IsChildOf(hammer.transform) ||
                    hit.collider.GetComponentInParent<PlayerHand>() == hand) continue;
                if (hit.collider.attachedRigidbody == null && hit.distance > .05f) return;
            }
            ServerHammerHit(transform.position, delta.normalized);
        }

        private void LateUpdate()
        {
            CheckHammer();
            if (_shown == ProductId || ProductId == 0) return;
            bool crack = Shell != null && _shown == Shell.Id && !Closed;
            _shown = ProductId;
            var mesh = Closed ? ShellMesh : KernelMesh;
            if (mesh == null) return;
            GetComponent<MeshFilter>().sharedMesh = mesh;
            GetComponent<MeshRenderer>().sharedMaterial = Closed ? ShellPaint : KernelPaint;
            GetComponent<SphereCollider>().radius = mesh.bounds.extents.x;
            if (!crack || Application.isBatchMode || !IsClientInitialized) return;
            CCPowderFx.Hit(transform.position,Vector3.up,Shell.BaseColor,.105f,.45f,.55f);
            if (Husk == null) return;
            for (int i = -1; i <= 1; i += 2)
            {
                var go = new GameObject("Скорлупа");
                go.transform.SetPositionAndRotation(transform.position,transform.rotation * Quaternion.Euler(0,0,i*90));
                go.AddComponent<MeshFilter>().sharedMesh = Husk;
                go.AddComponent<MeshRenderer>().sharedMaterial = ShellPaint;
                var rb = go.AddComponent<Rigidbody>();
                rb.linearVelocity = Vector3.up * 1.4f + Vector3.right * (i * 1.1f);
                rb.angularVelocity = Vector3.forward * (i * 6f);
                Destroy(go,.42f);
            }
        }
    }
}
