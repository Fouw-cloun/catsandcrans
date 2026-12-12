using UnityEngine;
using UnityEngine.Rendering;

namespace CatCooks.Food
{
    internal sealed class KvassBurstFx : MonoBehaviour
    {
        private const int Rings = 20, Sides = 14;
        private const float JetTime = .65f, FlightTime = .84f, JetSpeed = 13f;
        private static Material _foamMaterial;
        private static readonly Color FoamCream = new Color(1f, .94f, .77f);
        private static readonly Color FoamHoney = new Color(.93f, .75f, .46f);

        private ParticleSystem _foam;
        private Mesh _jet;
        private MeshRenderer _jetRenderer;
        private Vector3[] _vertices;
        private Vector3 _direction, _right, _across;
        private float _start, _aperture;
        private bool _burst, _followUp;

        internal static void Play(Vector3 at, Vector3 direction, float aperture, bool burst)
        {
            if (Application.isBatchMode) return;
            var go = new GameObject("Kvass foam eruption") { hideFlags = HideFlags.DontSave };
            go.transform.position = at;
            var fx = go.AddComponent<KvassBurstFx>();
            fx._start = Time.time;
            fx._aperture = Mathf.Clamp(aperture, .18f, .95f);
            fx._direction = direction.normalized;
            Vector3 axis = Mathf.Abs(fx._direction.y) > .85f ? Vector3.forward : Vector3.up;
            fx._right = Vector3.Cross(fx._direction, axis).normalized;
            fx._across = Vector3.Cross(fx._direction, fx._right);
            fx._burst = burst;
            fx._foam = fx.CreateFoam();
            fx.EmitFoam(burst ? 85 : 46, false);
            if (burst)
            {
                fx.CreateJet();
                fx.EmitDrops(125);
            }
            Destroy(go, 3.2f);
        }

        private ParticleSystem CreateFoam()
        {
            if (_foamMaterial == null)
            {
                Shader shader = Shader.Find("CatCooks/Toon Poof");
                if (shader == null) shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
                if (shader == null) return null;
                _foamMaterial = new Material(shader) { name = "Kvass cream foam", hideFlags = HideFlags.HideAndDontSave };
                if (_foamMaterial.HasProperty("_ShadowTint"))
                    _foamMaterial.SetColor("_ShadowTint", new Color(.90f, .73f, .49f));
            }
            var go = new GameObject("Volume foam") { hideFlags = HideFlags.DontSave };
            go.SetActive(false);
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.maxParticles = 160;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startRotation3D = true;
            main.startRotationX = new ParticleSystem.MinMaxCurve(0f, 6.28f);
            main.startRotationY = main.startRotationX;
            main.startRotationZ = main.startRotationX;
            main.gravityModifier = _burst ? .79f : .63f;
            var emission = ps.emission;
            emission.enabled = false;
            var shape = ps.shape;
            shape.enabled = false;

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, .58f), new Keyframe(.12f, 1.1f), new Keyframe(.56f, .91f),
                new Keyframe(.86f, .49f), new Keyframe(1f, 0f)));
            var tumble = ps.rotationOverLifetime;
            tumble.enabled = true;
            tumble.separateAxes = true;
            tumble.x = new ParticleSystem.MinMaxCurve(-1.3f, 1.3f);
            tumble.y = new ParticleSystem.MinMaxCurve(-1.4f, 1.4f);
            tumble.z = new ParticleSystem.MinMaxCurve(-1.3f, 1.3f);

            var renderer = ps.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = _foamMaterial;
            renderer.renderMode = ParticleSystemRenderMode.Mesh;
            renderer.alignment = ParticleSystemRenderSpace.World;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.enableGPUInstancing = false;
            Mesh[] meshes = LiquidFx.PoofMeshes;
            renderer.SetMeshes(meshes, meshes.Length);
            go.SetActive(true);
            ps.Play();
            return ps;
        }

        private void EmitFoam(int count, bool followUp)
        {
            if (_foam == null) return;
            float scale = Mathf.Lerp(.68f, 1.12f, Mathf.InverseLerp(.25f, .66f, _aperture));
            for (int i = 0; i < count; i++)
            {
                Vector2 spread = Random.insideUnitCircle;
                Vector3 side = _right * spread.x + _across * spread.y;
                float speed = _burst ? Random.Range(4.5f, 12.4f) : Random.Range(2.6f, 6.1f) * scale;
                if (followUp) speed *= .81f;
                _foam.Emit(new ParticleSystem.EmitParams
                {
                    position = transform.position + _direction * .08f + side * (_aperture * .78f),
                    velocity = _direction * speed + side * (_burst ? 5.3f : 2.7f * scale),
                    startSize = _burst ? Random.Range(.32f, 1.18f) : Random.Range(.17f, .57f) * scale,
                    startLifetime = _burst ? Random.Range(.85f, 2.2f) : Random.Range(.68f, 1.47f),
                    startColor = Color.Lerp(FoamCream, FoamHoney, Random.Range(0f, .68f))
                }, 1);
            }
        }

        private void EmitDrops(int count)
        {
            CCRuntimeParticles.Burst(transform.position + _direction * .13f, _direction,
                new Color(.34f, .125f, .035f), new Color(.70f, .32f, .082f), count,
                new CCRuntimeParticles.Look
                {
                    Lifetime = new Vector2(.72f, 1.64f),
                    Speed = new Vector2(6.7f, 14.3f),
                    Size = new Vector2(.12f, .32f),
                    Gravity = 1.1f, ConeAngle = 36f, Stretch = 1.2f, Drag = .48f
                }, LiquidFx.DropMaterial);
        }

        private void CreateJet()
        {
            var go = new GameObject("Kvass jet") { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(transform, false);
            _jetRenderer = go.AddComponent<MeshRenderer>();
            _jetRenderer.sharedMaterial = MorsArt.Paint(MorsLook.Kvass);
            _jetRenderer.shadowCastingMode = ShadowCastingMode.Off;
            _jetRenderer.enabled = false;
            _jet = new Mesh { name = "Kvass jet", hideFlags = HideFlags.DontSave };
            _jet.MarkDynamic();
            go.AddComponent<MeshFilter>().sharedMesh = _jet;
            _vertices = new Vector3[(Rings + 1) * Sides];
            var indices = new int[Rings * Sides * 6];
            int i = 0;
            for (int ring = 0; ring < Rings; ring++)
            for (int side = 0; side < Sides; side++)
            {
                int a = ring * Sides + side, b = ring * Sides + (side + 1) % Sides;
                int c = a + Sides, d = b + Sides;
                indices[i++] = a; indices[i++] = b; indices[i++] = c;
                indices[i++] = b; indices[i++] = d; indices[i++] = c;
            }
            _jet.vertices = _vertices;
            _jet.triangles = indices;
        }

        private void Update()
        {
            float age = Time.time - _start;
            if (!_followUp && age >= .16f)
            {
                _followUp = true;
                EmitFoam(_burst ? 54 : 18, true);
                if (_burst) EmitDrops(78);
            }
            if (_jet == null) return;

            float from = Mathf.Max(0f, age - JetTime);
            float to = Mathf.Min(age, FlightTime);
            if (to <= from)
            {
                _jetRenderer.enabled = false;
                return;
            }
            for (int ring = 0; ring <= Rings; ring++)
            {
                float u = ring / (float)Rings;
                float a = Mathf.Lerp(from, to, u);
                Vector3 p = _direction * (JetSpeed * a) + Physics.gravity * (.5f * a * a);
                p += _right * (.32f * a * Mathf.Sin(a * 14f + age * 10f));
                p += _across * (.54f * a * Mathf.Cos(a * 10f + age * 11f));
                Vector3 tangent = _direction * JetSpeed + Physics.gravity * a;
                Vector3 normal = Vector3.Cross(tangent, _right).normalized;
                float tail = from > 0f ? Mathf.Lerp(.075f, 1f, Mathf.SmoothStep(0f, 1f, u * 5f)) : 1f;
                float tip = Mathf.Lerp(1f, .04f, Mathf.SmoothStep(0f, 1f, (u - .76f) / .24f));
                float radius = _aperture * .84f * (1f - .51f * a / FlightTime) * tail * tip;
                for (int side = 0; side < Sides; side++)
                {
                    float s = side * Mathf.PI * 2f / Sides;
                    float rib = 1f + .16f * Mathf.Sin(s * 3f + a * 16f - age * 8f);
                    _vertices[ring * Sides + side] = p + (_right * Mathf.Cos(s) + normal * Mathf.Sin(s)) * (radius * rib);
                }
            }
            _jet.vertices = _vertices;
            _jet.RecalculateNormals();
            _jet.RecalculateBounds();
            _jetRenderer.enabled = true;
        }

        private void OnDestroy()
        {
            if (_jet != null) SafeDestroy.Kill(_jet);
        }
    }
}
