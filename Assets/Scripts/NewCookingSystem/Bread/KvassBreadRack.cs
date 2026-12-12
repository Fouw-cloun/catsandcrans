using FishNet.Component.Transforming;
using UnityEngine;

namespace CatCooks.Food
{
    internal static class KvassBreadRack
    {
        private const float Edge = 0.025f;
        private const float Gap = 0.035f;
        private const float Lift = 0.004f;
        private static readonly Collider[] Occupants = new Collider[48];

        private readonly struct Rack
        {
            public readonly BakeOven Oven;
            public readonly Collider Grill;
            public readonly KroshkaOvenNests Nests;
            public readonly Vector3 Top;
            public readonly Quaternion Rotation;
            public readonly Vector2 Half;

            public Rack(BakeOven oven, Collider grill)
            {
                Oven = oven;
                Grill = grill;
                Nests = oven.GetComponentInChildren<KroshkaOvenNests>();
                if (grill is BoxCollider box)
                {
                    Rotation = box.transform.rotation;
                    Top = box.transform.TransformPoint(box.center + Vector3.up * (box.size.y * 0.5f));
                    Vector3 size = Vector3.Scale(box.size, Abs(box.transform.lossyScale));
                    Half = new Vector2(size.x, size.z) * 0.5f;
                }
                else
                {
                    Rotation = Quaternion.identity;
                    Bounds bounds = grill.bounds;
                    Top = new Vector3(bounds.center.x, bounds.max.y, bounds.center.z);
                    Half = new Vector2(bounds.extents.x, bounds.extents.z);
                }
            }

            public Vector3 World(Vector3 point) => Top + Rotation * point;
            public Vector3 Local(Vector3 point) => Quaternion.Inverse(Rotation) * (point - Top);
        }

        /// <summary>Сервер выбирает места по фактическим габаритам. Остаток стопки остаётся в руке.</summary>
        internal static bool TryPlaceHeld(PlayerHand hand, float reach, out string hint)
        {
            hint = null;
            if (hand.HeldItem is not FoodPiece bread || !bread.TryGetComponent<KvassBreadLook>(out _) ||
                !TryGetRack(hand, bread, reach, out Rack rack, out Vector3 aim))
                return false;

            bool placedAny = false;
            while (true)
            {
                FoodPiece piece = bread.TopStackPiece ?? bread;
                if (!TryFindPose(rack, piece, aim, out Vector3 position, out Quaternion rotation))
                {
                    hint = placedAny ? "Свободные места закончились. Остальной хлеб в руке."
                                     : "На решётке нет свободного места для этого хлеба.";
                    return true;
                }

                if (piece == bread) hand.ServerDrop(hand.ServerAimDir);
                else if (!bread.ServerReleaseStackPiece(piece)) return true;

                Place(piece, position, rotation);
                if (piece == bread) return true;
                placedAny = true;
            }
        }

        private static bool TryGetRack(PlayerHand hand, FoodPiece held, float reach, out Rack rack, out Vector3 aim)
        {
            rack = default;
            aim = default;
            if (!hand.ServerAimFresh) return false;

            RaycastHit first = default;
            float closest = float.PositiveInfinity;
            foreach (RaycastHit hit in Physics.RaycastAll(hand.ServerAimOrigin, hand.ServerAimDir, reach, ~0,
                         QueryTriggerInteraction.Ignore))
            {
                Transform target = hit.collider.transform;
                if (hit.distance >= closest || target.IsChildOf(hand.transform) || target.IsChildOf(held.transform))
                    continue;
                BakeOven hitOven = hit.collider.GetComponentInParent<BakeOven>();
                if (hitOven != null && hitOven.IsChamberCollider(hit.collider)) continue;
                first = hit;
                closest = hit.distance;
            }
            if (first.collider == null) return false;

            foreach (BakeOven oven in BakeOven.All)
            {
                if (oven == null || !oven.IsServerInitialized || (oven.HingedLid != null && !oven.DoorOpen) ||
                    !oven.TryGetGrill(out Collider grill)) continue;
                if (first.collider != grill && !oven.IsInside(first.point)) continue;
                Rack candidate = new Rack(oven, grill);
                Vector3 point = candidate.Local(first.point);
                if (Mathf.Abs(point.x) > candidate.Half.x + Edge ||
                    Mathf.Abs(point.z) > candidate.Half.y + Edge || point.y < -0.035f)
                    continue;
                rack = candidate;
                aim = point;
                return true;
            }
            return false;
        }

        private static bool TryFindPose(Rack rack, FoodPiece piece, Vector3 aim, out Vector3 position, out Quaternion rotation)
        {
            position = default;
            rotation = default;
            if (!piece.TryGetComponent(out BoxCollider box) || !TryGetOrientation(piece, box, out Quaternion flat, out bool whole))
                return false;

            bool alongX = whole && rack.Half.x > rack.Half.y;
            Quaternion first = alongX ? Quaternion.Euler(0f, 90f, 0f) * flat : flat;
            Quaternion turned = Quaternion.Euler(0f, 90f, 0f) * first;
            Vector3 scale = piece.transform.lossyScale;
            Vector3 center = Vector3.Scale(box.center, scale);
            Vector3 half = Vector3.Scale(box.size * 0.5f, Abs(scale));

            return TryGrid(rack, first, center, half, aim, false, out position, out rotation) ||
                   TryGrid(rack, turned, center, half, aim, false, out position, out rotation) ||
                   TryGrid(rack, first, center, half, aim, true, out position, out rotation) ||
                   TryGrid(rack, turned, center, half, aim, true, out position, out rotation);
        }

        private static bool TryGetOrientation(FoodPiece piece, BoxCollider box, out Quaternion flat, out bool whole)
        {
            whole = piece.TryGetComponent<FoodWholeSlicer>(out _);
            if (whole)
            {
                Vector3 length = box.size.x > box.size.z ? Vector3.right : Vector3.forward;
                flat = Quaternion.Inverse(Quaternion.LookRotation(length, Vector3.up));
                return true;
            }

            flat = default;
            if (!piece.TryGetComponent(out MeshFilter filter)) return false;
            Mesh mesh = filter.sharedMesh;
            if (mesh == null || !mesh.isReadable || mesh.subMeshCount < 2) return false;
            // Первый треугольник мякиша у горбушки лежит на её внутренней стороне.
            int[] face = mesh.GetTriangles(0);
            if (face.Length < 3) return false;
            Vector3[] vertices = mesh.vertices;
            Vector3 crumbUp = Vector3.Cross(vertices[face[1]] - vertices[face[0]], vertices[face[2]] - vertices[face[0]]);
            if (crumbUp.sqrMagnitude < 1e-14f) return false;
            flat = Quaternion.Inverse(Quaternion.LookRotation(Vector3.up, crumbUp.normalized));
            return true;
        }

        private static Vector3 RotateExtents(Quaternion rotation, Vector3 half) =>
            Abs(rotation * Vector3.right) * half.x +
            Abs(rotation * Vector3.up) * half.y +
            Abs(rotation * Vector3.forward) * half.z;

        private static bool TryGrid(Rack rack, Quaternion relative, Vector3 localCenter, Vector3 localHalf,
            Vector3 aim, bool fillGaps, out Vector3 position, out Quaternion rotation)
        {
            position = default;
            rotation = rack.Rotation * relative;
            Vector3 half = RotateExtents(relative, localHalf);
            float xSpan = rack.Half.x - half.x - Edge, zSpan = rack.Half.y - half.z - Edge;
            if (xSpan < 0f || zSpan < 0f) return false;
            float dx = half.x * 2f + Gap, dz = half.z * 2f + Gap;
            int nx = Mathf.FloorToInt(xSpan * 2f / dx);
            int nz = Mathf.FloorToInt(zSpan * 2f / dz);
            if (fillGaps)
            {
                nx = Mathf.CeilToInt(xSpan * 4f / dx);
                nz = Mathf.CeilToInt(zSpan * 4f / dz);
                dx = xSpan * 2f / Mathf.Max(1, nx);
                dz = zSpan * 2f / Mathf.Max(1, nz);
            }
            float best = float.PositiveInfinity;
            Vector3 offset = relative * localCenter;
            for (int x = 0; x <= nx; x++)
            for (int z = 0; z <= nz; z++)
            {
                var center = new Vector3((x - nx * 0.5f) * dx, half.y + Lift, (z - nz * 0.5f) * dz);
                float distance = (center.x - aim.x) * (center.x - aim.x) + (center.z - aim.z) * (center.z - aim.z);
                if (distance >= best) continue;
                Vector3 pivot = rack.World(center - offset);
                if (!Free(rack, center, half, pivot)) continue;
                best = distance;
                position = pivot;
            }
            return best < float.PositiveInfinity;
        }

        private static bool Free(Rack rack, Vector3 center, Vector3 half, Vector3 pivot)
        {
            // Духовка проверяет точку привязки продукта при выпечке. Центр высокого хлеба может быть выше.
            if (!rack.Oven.IsInside(pivot)) return false;
            Vector3 world = rack.World(center);
            float margin = Gap * 0.45f;
            Vector3 probe = half + new Vector3(margin, 0f, margin);
            if (rack.Nests != null && rack.Nests.OverlapsFoil(world, rack.Rotation * (Vector3.right * probe.x),
                                                                    rack.Rotation * (Vector3.forward * probe.z)))
                return false;
            if (rack.Grill is not BoxCollider &&
                !rack.Grill.Raycast(new Ray(world, rack.Rotation * Vector3.down), out _, half.y + Lift + 0.01f))
                return false;
            int count = Physics.OverlapBoxNonAlloc(world, probe, Occupants, rack.Rotation, ~0, QueryTriggerInteraction.Ignore);
            // В кухонной сцене Chamber может быть обычным коллайдером и пересекать все места.
            for (int i = 0; i < count; i++)
                if (Occupants[i] != rack.Grill && !rack.Oven.IsChamberCollider(Occupants[i])) return false;
            return count < Occupants.Length;
        }

        private static void Place(FoodPiece piece, Vector3 position, Quaternion rotation)
        {
            if (piece.TryGetComponent(out Rigidbody body))
            {
                if (!body.isKinematic)
                {
                    body.linearVelocity = Vector3.zero;
                    body.angularVelocity = Vector3.zero;
                }
                body.position = position;
                body.rotation = rotation;
            }
            piece.transform.SetPositionAndRotation(position, rotation);
            if (piece.TryGetComponent(out NetworkTransform net)) net.Teleport();
            Physics.SyncTransforms();
        }

        private static Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));
    }
}
