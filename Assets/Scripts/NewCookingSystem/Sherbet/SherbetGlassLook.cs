using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace CatCooks.Food
{
    internal sealed class SherbetGlassLook : MonoBehaviour
    {
        private readonly Transform[] _ice = new Transform[5];
        private Cookware _vessel;
        private CookwareLiquidVisual _liquid;
        private Material _material;
        private int _visible;

        internal static bool IsGlass(Cookware vessel)
        {
            string name = vessel.Def != null ? vessel.Def.Title : null;
            return !string.IsNullOrEmpty(name) &&
                (name.IndexOf("стакан", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 name.IndexOf("кружк", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 name.IndexOf("бокал", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        internal void Refresh(bool hasSherbet)
        {
            _visible = 0;
            if (hasSherbet && FoodDatabase.Instance is FoodDatabase db)
            {
                for (int i = 0; i < _vessel.ViewCount; i++)
                {
                    BagView view = _vessel.GetView(i);
                    if (view.Count > 0 && SherbetAssets.IsIce(db.Get(view.Product)))
                        _visible += view.Count + 1;
                }
            }

            _visible = Mathf.Min(_visible, _ice.Length);
            for (int i = 0; i < _ice.Length; i++)
                if (_ice[i] != null && i >= _visible) _ice[i].gameObject.SetActive(false);
        }

        private void Awake()
        {
            _vessel = GetComponent<Cookware>();
            _liquid = GetComponentInChildren<CookwareLiquidVisual>(true);
        }

        private void LateUpdate()
        {
            if (_visible == 0 || _liquid == null) return;
            Vector3 center = _liquid.transform.position;
            if (!_liquid.TryGetSurfaceY(center, out float waterY))
            {
                foreach (Transform piece in _ice) if (piece != null) piece.gameObject.SetActive(false);
                return;
            }
            float radius = Mathf.Clamp(_liquid.RadiusAtRimWorld, .06f, .52f);
            Vector3 parentScale = transform.lossyScale;
            for (int i = 0; i < _visible; i++)
            {
                if (_ice[i] == null) _ice[i] = MakeIce();
                float spin = Time.time * .18f + i * 2.4f;
                Vector3 p = center + new Vector3(Mathf.Cos(spin), 0f, Mathf.Sin(spin)) * (radius * (.36f + i % 2 * .12f));
                p.y = waterY + radius * (.025f + .035f * Mathf.Sin(spin * 2f));
                _ice[i].SetPositionAndRotation(p, Quaternion.Euler(16f + i * 9f, spin * Mathf.Rad2Deg, 21f - i * 6f));
                float size = radius * (.42f - i * .025f);
                _ice[i].localScale = new Vector3(size / Mathf.Max(.001f, Mathf.Abs(parentScale.x)),
                    size / Mathf.Max(.001f, Mathf.Abs(parentScale.y)), size / Mathf.Max(.001f, Mathf.Abs(parentScale.z)));
                _ice[i].gameObject.SetActive(true);
            }
        }

        private Transform MakeIce()
        {
            if (_material == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                _material = new Material(shader);
                _material.color = new Color(.73f, .87f, .94f);
                if (_material.HasProperty("_Smoothness")) _material.SetFloat("_Smoothness", .86f);
            }
            GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = "Лёд в шербете";
            cube.transform.SetParent(transform, false);
            Collider collision = cube.GetComponent<Collider>();
            collision.enabled = false;
            Destroy(collision);
            MeshRenderer renderer = cube.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = _material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            return cube.transform;
        }

        private void OnDestroy()
        {
            if (_material != null) Destroy(_material);
        }
    }
}
