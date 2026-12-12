using UnityEngine;

namespace CatCooks.Food
{
    public sealed class PlovPlateLook : MonoBehaviour
    {
        private Transform _mound;
        private Material _rice, _meat, _carrot;
        private Mesh[] _meatShapes;

        internal void Draw(Cookware plate, bool visible)
        {
            if (_mound != null) { _mound.gameObject.SetActive(visible); return; }
            if (!visible) return;
            _mound = new GameObject("Плов на тарелке").transform;
            _mound.SetParent(transform, true);
            _mound.SetPositionAndRotation(plate.MouthPoint, transform.rotation);
            _rice = PlovPotLook.MakeRiceMaterial(true);
            PlovPotLook.SetRiceCooked(_rice, true);
            _meat = PlovPotLook.MakeMeatMaterial();
            PlovPotLook.SetMeatBrowning(_meat, 1f);
            _meatShapes = new[] { PlovPotLook.MakeMeatChunk(0), PlovPotLook.MakeMeatChunk(1), PlovPotLook.MakeMeatChunk(2) };
            _carrot = PlovPotLook.MakeColor(new Color(.95f,.48f,.10f));
            Vector3 side = transform.right, forward = transform.forward, up = transform.up;
            float radius = .32f;
            Collider plateCollider = plate.GetComponent<Collider>();
            if (plateCollider != null) radius = Mathf.Clamp(Mathf.Min(plateCollider.bounds.extents.x, plateCollider.bounds.extents.z) * .55f, .20f, 1.2f);
            Place(PlovPotLook.Primitive(PrimitiveType.Sphere, _rice, _mound),
                up * radius * .14f, new Vector3(1.75f,.48f,1.58f));
            for (int i = 0; i < 10; i++)
            {
                float a = i * 2.399963f;
                float r = .61f * Mathf.Sqrt(i / 10f);
                Vector3 center = side * Mathf.Cos(a) * radius * r + forward * Mathf.Sin(a) * radius * r +
                    up * radius * (.39f - .17f * r);
                if (i % 3 == 0)
                    Place(PlovPotLook.MeshChunk(_meatShapes[(i / 3) % _meatShapes.Length], _meat, _mound, "Говядина"),
                        center, new Vector3(.44f,.24f,.32f), i * 37f);
                else
                    Place(PlovPotLook.Primitive(PrimitiveType.Cylinder, _carrot, _mound),
                        center, new Vector3(.30f,.051f,.24f), i * 27f);
            }

            void Place(Transform item, Vector3 offset, Vector3 scale, float yaw = 0f)
            {
                item.SetPositionAndRotation(_mound.position + offset, transform.rotation * Quaternion.Euler(0, yaw, 0));
                PlovPotLook.SetWorldScale(item, scale * radius);
            }
        }

        private void OnDestroy()
        {
            if (_rice != null) Destroy(_rice);
            if (_meat != null) Destroy(_meat);
            if (_meatShapes != null) foreach (Mesh mesh in _meatShapes) Destroy(mesh);
            if (_carrot != null) Destroy(_carrot);
        }
    }
}
