using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace CatCooks.Food
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Cookware), typeof(RyumkaGate))]
    public sealed class SherbetPress : MonoBehaviour
    {
        private static readonly Color JuiceTint = new(.43f, .028f, .075f);
        private readonly Collider[] _intakeHits = new Collider[96];
        private readonly List<PomegranateFruit> _fruitInBowl = new();
        private readonly HashSet<PomegranateFruit> _intakeCandidates = new();
        private int _fruitScanFrame = -1;
        private int _bowlFrame = -1;
        private Bowl _bowl;
        private Bowl _modelBowl;
        private Cookware _vessel;
        private RyumkaGate _gate;
        private CookwareCavity _cavity;
        private Renderer _bowlRenderer;
        private LineRenderer _stream;
        private Material _streamMaterial;
        private Transform _juiceSurface;
        private readonly PomegranatePeels _peels = new();
        private void OnDisable()
        {
            _peels.Hide();
            if (_juiceSurface != null) _juiceSurface.gameObject.SetActive(false);
        }
        private Mesh _juiceDisc;
        private Material _fallbackJuice;
        private CookwareLiquidVisual _nativeLiquid;
        private Vector3 _juiceCenter, _juiceUp;
        private bool _hasPool;
        private int _levelCount = -1, _levelCapacity;
        private float _level;
        private float _scanAt, _drainWork;

        internal bool CanLoad => isActiveAndEnabled && _gate != null && _gate.State == RyumkaGate.GateState.Closed;

        private void Awake()
        {
            _vessel = GetComponent<Cookware>();
            _gate = GetComponent<RyumkaGate>();
            _cavity = GetComponent<CookwareCavity>();
            _nativeLiquid = GetComponentInChildren<CookwareLiquidVisual>(true);
            _bowlRenderer = transform.Find("Circle.001")?.GetComponent<Renderer>();
        }

        private readonly struct Bowl
        {
            public readonly Vector3 Bottom;
            public readonly Quaternion Frame;
            public readonly float Depth;
            public readonly Vector2 RimHalf;
            public readonly Vector2 RimShift;
            public readonly Vector2 BottomHalf;

            public Bowl(Quaternion frame, Vector3 origin, Bounds bounds)
            {
                Frame = frame;
                Bottom = origin + frame * new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
                Depth = bounds.size.y;
                RimHalf = new Vector2(bounds.extents.x, bounds.extents.z);
                RimShift = Vector2.zero;
                BottomHalf = RimHalf * .25f;
            }

            public Bowl(CookwareCavity cavity)
            {
                Frame = cavity.FrameWorld;
                Bottom = cavity.BottomWorld;
                Depth = Vector3.Dot(cavity.PointAt(1f, 0f, 0f) - Bottom, Frame * Vector3.up);
                RimHalf = cavity.HalfAt(1f);
                RimShift = cavity.CenterAt(1f);
                BottomHalf = cavity.HalfAt(0f);
            }

            public bool IsValid => Depth > .05f && RimHalf.x > .05f && RimHalf.y > .05f &&
                Vector3.Dot(Frame * Vector3.up, Vector3.up) >= .82f;

            public Vector3 Project(Vector3 world) => Quaternion.Inverse(Frame) * (world - Bottom);

            public bool ContainsFruit(Vector3 world, bool seated)
            {
                Vector3 p = Project(world);
                if (p.y < -.16f || p.y > Depth + .42f) return false;
                if (seated) return WithinRim(p, RimShift, RimHalf, .20f);
                // Сужаем только нижнюю зону у затвора. Над ней ловим по всей ширине чаши.
                float t = Mathf.Clamp01((p.y + .20f) / Mathf.Min(.50f, Depth * .45f));
                return WithinRim(p, RimShift * t, Vector2.Lerp(BottomHalf, RimHalf, t), .18f);
            }

            public bool ContainsWorkPoint(Vector3 world)
            {
                Vector3 p = Project(world);
                return p.y >= -.24f && p.y <= Depth + .70f && WithinRim(p, RimShift, RimHalf, .28f);
            }

            private static bool WithinRim(Vector3 p, Vector2 axis, Vector2 half, float margin)
            {
                Vector2 offset = new((p.x - axis.x) / (half.x + margin), (p.z - axis.y) / (half.y + margin));
                return offset.sqrMagnitude <= 1f;
            }
        }

        private bool TryGetBowl(out Bowl bowl)
        {
            if (_bowlFrame != Time.frameCount)
            {
                _bowlFrame = Time.frameCount;
                _modelBowl = default;
                if (_bowlRenderer != null && _bowlRenderer.isPartOfStaticBatch)
                    _modelBowl = new Bowl(Quaternion.identity, Vector3.zero, _bowlRenderer.bounds);
                else if (_bowlRenderer != null)
                {
                    // Приёмный триггер и профиль жидкости могут быть смещены относительно меша чаши.
                    Quaternion frame = transform.rotation;
                    Vector3 origin = transform.position;
                    Bounds mesh = _bowlRenderer.localBounds;
                    Matrix4x4 toBowl = Matrix4x4.TRS(origin, frame, Vector3.one).inverse * _bowlRenderer.localToWorldMatrix;
                    Bounds outline = new(toBowl.MultiplyPoint3x4(mesh.min), Vector3.zero);
                    for (int i = 1; i < 8; i++)
                    {
                        Vector3 corner = new((i & 1) != 0 ? mesh.max.x : mesh.min.x,
                            (i & 2) != 0 ? mesh.max.y : mesh.min.y, (i & 4) != 0 ? mesh.max.z : mesh.min.z);
                        outline.Encapsulate(toBowl.MultiplyPoint3x4(corner));
                    }
                    _modelBowl = new Bowl(frame, origin, outline);
                }
                if (_cavity != null) _bowl = new Bowl(_cavity);
                else _bowl = new Bowl(Quaternion.identity, Vector3.zero, _vessel.InsideVolume != null ? _vessel.InsideVolume.bounds : default);
                if (!_bowl.IsValid) _bowl = _modelBowl;
            }
            bowl = _bowl;
            return bowl.IsValid;
        }

        internal bool ContainsWorkPoint(Vector3 world) =>
            CanLoad && TryGetBowl(out Bowl bowl) && (bowl.ContainsWorkPoint(world) ||
                (_modelBowl.IsValid && _modelBowl.ContainsWorkPoint(world)));

        internal bool ContainsFruit(PomegranateFruit fruit) =>
            fruit != null && fruit.CanBePressed && TryGetBowl(out Bowl bowl) &&
            FruitInBowl(fruit.PressCenter, bowl, _fruitInBowl.Contains(fruit));

        private bool FruitInBowl(Vector3 center, Bowl bowl, bool seated) => bowl.ContainsFruit(center, seated) ||
            (_modelBowl.IsValid && _modelBowl.ContainsFruit(center, seated));

        internal bool ServerTryLoad(PomegranateFruit fruit)
        {
            if (!_vessel.IsServerInitialized || !CanLoad || !ContainsFruit(fruit)) return false;
            RegisterFruit(fruit);
            PublishLoad();
            return true;
        }

        private void RegisterFruit(PomegranateFruit fruit)
        {
            if (!_fruitInBowl.Contains(fruit)) _fruitInBowl.Add(fruit);
            if (_vessel.IsServerInitialized) _vessel.ServerAdoptLoose(fruit);
        }

        private void OnCollisionEnter(Collision collision) => CaptureSupportedFruit(collision);
        private void OnCollisionStay(Collision collision) => CaptureSupportedFruit(collision);

        private void CaptureSupportedFruit(Collision collision)
        {
            if (!_vessel.IsServerInitialized || collision.collider == null || collision.collider.GetComponentInParent<PomegranateFruit>() is not PomegranateFruit fruit ||
                !fruit.CanBePressed || _fruitInBowl.Contains(fruit) || !TryGetBowl(out Bowl bowl)) return;
            Vector3 center = fruit.PressCenter;
            if (!FruitInBowl(center, bowl, true)) return;
            Vector3 localCenter = bowl.Project(center);
            for (int i = 0; i < collision.contactCount; i++)
            {
                Vector3 contact = bowl.Project(collision.GetContact(i).point);
                Vector2 towardAxis = new(-contact.x, -contact.z);
                Vector2 towardFruit = new(localCenter.x - contact.x, localCenter.z - contact.z);
                if (localCenter.y < contact.y - .06f || Vector2.Dot(towardAxis.normalized, towardFruit) < -.07f) continue;
                RegisterFruit(fruit);
                PublishLoad();
                return;
            }
        }

        internal PomegranateFruit NearestFruit(Vector3 at)
        {
            if (!CanLoad || !TryGetBowl(out Bowl bowl)) return null;
            ScanFruit(bowl);
            PomegranateFruit best = null;
            float bestDistance = float.PositiveInfinity;
            foreach (PomegranateFruit fruit in _fruitInBowl)
            {
                if (fruit == null || !fruit.CanBePressed) continue;
                Vector3 delta = fruit.PressCenter - at;
                delta.y *= .3f;
                if (delta.sqrMagnitude >= bestDistance) continue;
                bestDistance = delta.sqrMagnitude;
                best = fruit;
            }
            return best;
        }

        internal bool HasRegistered(PomegranateFruit fruit) => CanLoad && _fruitInBowl.Contains(fruit);

        internal void ServerCollect(SherbetAssets art, int juice, int peel)
        {
            _gate.ServerChangeSieve(juice, peel);
            StoreSieveOutput(art);
        }

        private void StoreSieveOutput(SherbetAssets art)
        {
            if (_vessel.FreeSpace <= 0) return;
            int peel = Mathf.Min(_gate.SievePeel, _vessel.FreeSpace);
            if (peel > 0) _gate.ServerChangeSieve(0, -_vessel.ServerAddContent(art.Pomace.Id, FoodState.Pieces, peel, 0, false));
            int juice = Mathf.Min(_gate.SieveJuice, _vessel.FreeSpace);
            if (juice > 0) _gate.ServerChangeSieve(-_vessel.ServerAddContent(art.Juice.Id, FoodState.Poured, juice, 0, false), 0);
        }

        internal int ServerCrush(PomegranateFruit fruit, int strength)
        {
            if (fruit == null || !CanLoad) return 0;
            int hit = fruit.ServerPressInto(_vessel, strength);
            if (hit > 0)
            {
                if (fruit == null || fruit.IsConsumed) _fruitInBowl.Remove(fruit);
                PublishLoad();
            }
            return hit;
        }

        private void Update()
        {
            if (_vessel.IsServerInitialized && Time.time >= _scanAt)
            {
                _scanAt = Time.time + .12f;
                if (TryGetBowl(out Bowl bowl))
                {
                    ScanFruit(bowl);
                    foreach (PomegranateFruit fruit in _fruitInBowl) _vessel.ServerAdoptLoose(fruit);
                }
                else _fruitInBowl.Clear();
                PublishLoad();
            }

            if (SherbetAssets.Get is not SherbetAssets a || a.Juice == null || a.Pomace == null) return;

            if (_vessel.IsServerInitialized && (_gate.SievePeel > 0 || _gate.SieveJuice > 0)) StoreSieveOutput(a);
            int juice = _vessel.CountOf(a.Juice.Id) + _gate.SieveJuice;
            Cookware receiver = _gate.State != RyumkaGate.GateState.Closed && juice > 0 ? Receiver() : null;
            bool flowing = receiver != null && receiver.FreeSpace > 0;
            if (_vessel.IsServerInitialized)
            {
                if (!flowing) _drainWork = 0f;
                else
                {
                    float rate = _gate.State == RyumkaGate.GateState.Half ? 2f : 4f;
                    _drainWork += Time.deltaTime * rate;
                    int move = Mathf.Min(juice, Mathf.FloorToInt(_drainWork));
                    if (move > 0)
                    {
                        _drainWork -= move;
                        int put = receiver.ServerAddContent(a.Juice.Id, FoodState.Poured, move, 0, false);
                        if (put > 0)
                        {
                            int fromSieve = Mathf.Min(put, _gate.SieveJuice);
                            _gate.ServerChangeSieve(-fromSieve, 0);
                            if (put > fromSieve) _vessel.ServerTake(a.Juice.Id, put - fromSieve);
                        }
                    }
                }
            }

            if (_vessel.IsClientInitialized && !Application.isBatchMode)
            {
                DrawJuice(a, juice);
                DrawStream(flowing, receiver);
                DrawPomace(a, _vessel.CountOf(a.Pomace.Id) + _gate.SievePeel);
            }
        }

        private void ScanFruit(Bowl bowl)
        {
            if (_fruitScanFrame == Time.frameCount) return;
            _fruitScanFrame = Time.frameCount;
            for (int i = _fruitInBowl.Count - 1; i >= 0; i--)
            {
                PomegranateFruit fruit = _fruitInBowl[i];
                if (fruit != null && fruit.CanBePressed && (fruit.LoadedIn == _vessel ||
                    (fruit.LoadedIn == null && FruitInBowl(fruit.PressCenter, bowl, true)))) continue;
                _fruitInBowl.RemoveAt(i);
                if (fruit != null && _vessel.IsServerInitialized) _vessel.ServerDropLoose(fruit);
            }

            _intakeCandidates.Clear();
            foreach (PomegranateFruit fruit in PomegranateFruit.SpawnedFruit)
                if (fruit != null) _intakeCandidates.Add(fruit);
            FindIntakeColliders(bowl);
            if (_modelBowl.IsValid && (Vector3.Distance(bowl.Bottom, _modelBowl.Bottom) > .12f ||
                Vector2.Distance(bowl.RimHalf, _modelBowl.RimHalf) > .12f)) FindIntakeColliders(_modelBowl);
            foreach (PomegranateFruit fruit in _intakeCandidates)
                if (fruit.CanBePressed && (fruit.LoadedIn == _vessel ||
                    (fruit.LoadedIn == null && FruitInBowl(fruit.PressCenter, bowl, false)))) RegisterFruit(fruit);
        }

        private void FindIntakeColliders(Bowl bowl)
        {
            Vector3 center = bowl.Bottom + bowl.Frame * new Vector3(0f, bowl.Depth * .5f + .12f, 0f);
            Vector3 half = new(bowl.RimHalf.x + Mathf.Abs(bowl.RimShift.x) + .25f, bowl.Depth * .5f + .34f,
                bowl.RimHalf.y + Mathf.Abs(bowl.RimShift.y) + .25f);
            int count = Physics.OverlapBoxNonAlloc(center, half, _intakeHits, bowl.Frame, ~0, QueryTriggerInteraction.Collide);
            Collider[] hits = _intakeHits;
            if (count == hits.Length)
            {
                hits = Physics.OverlapBox(center, half, bowl.Frame, ~0, QueryTriggerInteraction.Collide);
                count = hits.Length;
            }
            for (int i = 0; i < count; i++)
                if (hits[i] != null && hits[i].GetComponentInParent<PomegranateFruit>() is PomegranateFruit fruit)
                    _intakeCandidates.Add(fruit);
        }

        private void PublishLoad()
        {
            int count = 0, hits = 0;
            foreach (PomegranateFruit fruit in _fruitInBowl)
            {
                if (fruit == null || !fruit.CanBePressed) continue;
                count++;
                hits += fruit.Count;
            }
            _gate.ServerSetPomegranateLoad(count, hits);
        }

        private Cookware Receiver()
        {
            Vector3 outlet = _gate.Outlet;
            Cookware nearest = null;
            float best = float.PositiveInfinity;
            foreach (Cookware candidate in Cookware.All)
            {
                if (candidate == null || !candidate.isActiveAndEnabled || candidate == _vessel ||
                    candidate.Def == null || !candidate.Def.Absorbs || candidate.FreeSpace <= 0 ||
                    candidate.transform.IsChildOf(transform) || candidate.GetComponent<RyumkaGate>() != null ||
                    (candidate.TryGetComponent(out PotLidSocket lid) && lid.HasLid)) continue;
                Vector3 delta = candidate.MouthPoint - outlet;
                if (delta.y > .14f || delta.y < -6f) continue;
                delta.y = 0f;
                float radius = .43f;
                if (candidate.InsideVolume != null)
                {
                    Vector3 size = candidate.InsideVolume.bounds.extents;
                    radius = Mathf.Clamp(Mathf.Max(size.x, size.z) + .12f, .35f, 1.4f);
                }
                float distance = delta.sqrMagnitude;
                if (distance > radius * radius) continue;
                float rank = distance + (outlet.y - candidate.MouthPoint.y) * .12f;
                if (rank < best) { best = rank; nearest = candidate; }
            }
            return nearest;
        }

        private void DrawStream(bool flowing, Cookware receiver)
        {
            if (!flowing)
            {
                if (_stream != null) _stream.enabled = false;
                return;
            }
            if (_stream == null)
            {
                var obj = new GameObject("Струя гранатового сока");
                obj.transform.SetParent(transform, false);
                _stream = obj.AddComponent<LineRenderer>();
                _stream.positionCount = 3;
                _stream.widthMultiplier = .045f;
                _stream.shadowCastingMode = ShadowCastingMode.Off;
                Shader shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
                if (shader != null)
                {
                    _streamMaterial = new Material(shader);
                    if (_streamMaterial.HasProperty("_BaseColor")) _streamMaterial.SetColor("_BaseColor", JuiceTint);
                    else _streamMaterial.color = JuiceTint;
                    _stream.sharedMaterial = _streamMaterial;
                }
            }

            _stream.enabled = true;
            Vector3 source = _gate.Outlet, target = receiver.MouthPoint;
            _stream.SetPosition(0, source);
            _stream.SetPosition(1, Vector3.Lerp(source, target, .54f) + transform.right * (.018f * Mathf.Sin(Time.time * 8f)));
            _stream.SetPosition(2, target);
        }

        // Объём слоя в конической чаше пропорционален площади его сечения.
        private float FillHeight(Bowl bowl, float fraction)
        {
            const int bands = 24;
            float total = 0f;
            for (int i = 0; i < bands; i++)
            {
                Vector2 half = PoolHalf(bowl, (i + .5f) / bands);
                total += half.x * half.y;
            }
            float remaining = total * fraction;
            for (int i = 0; i < bands; i++)
            {
                Vector2 half = PoolHalf(bowl, (i + .5f) / bands);
                float area = half.x * half.y;
                if (remaining <= area) return (i + remaining / Mathf.Max(.0001f, area)) / bands;
                remaining -= area;
            }
            return 1f;
        }

        private Vector2 PoolHalf(Bowl bowl, float t) =>
            _cavity != null ? _cavity.HalfAt(t) : Vector2.Lerp(bowl.BottomHalf, bowl.RimHalf, t);

        private void DrawJuice(SherbetAssets art, int count)
        {
            _hasPool = count > 0 && TryGetBowl(out _);
            if (!_hasPool)
            {
                if (_juiceSurface != null) _juiceSurface.gameObject.SetActive(false);
                return;
            }
            Bowl bowl = _bowl;
            int capacity = _vessel.Capacity > 1 ? _vessel.Capacity : 3 * FoodUnits.Bucket;
            if (count != _levelCount || capacity != _levelCapacity)
            {
                _levelCount = count;
                _levelCapacity = capacity;
                _level = FillHeight(bowl, Mathf.Clamp((float)count / capacity, .003f, .97f));
            }
            Vector2 half = PoolHalf(bowl, _level);
            Vector2 shift = _cavity != null ? _cavity.CenterAt(_level) : bowl.RimShift * _level;
            _juiceUp = bowl.Frame * Vector3.up;
            _juiceCenter = bowl.Bottom + bowl.Frame * new Vector3(shift.x, bowl.Depth * _level + .008f, shift.y);
            // Обычная поверхность уже отражает весь сок в основном объёме. В сите он учитывается отдельно.
            if (_gate.SieveJuice == 0 && _nativeLiquid != null && _nativeLiquid.isActiveAndEnabled &&
                _nativeLiquid.TryGetSurfaceY(_juiceCenter, out float nativeY) &&
                Mathf.Abs(nativeY - _juiceCenter.y) < .035f && _nativeLiquid.GetComponentInChildren<MeshRenderer>() is MeshRenderer native &&
                native.enabled && native.gameObject.activeInHierarchy && native.sharedMaterial == art.JuiceSurface)
            {
                _juiceCenter.y = nativeY;
                if (_juiceSurface != null) _juiceSurface.gameObject.SetActive(false);
                return;
            }
            if (_juiceSurface == null)
            {
                var obj = new GameObject("Гранатовый сок в чаше");
                _juiceSurface = obj.transform;
                _juiceSurface.SetParent(transform, false);
                _juiceDisc = JuiceDisc();
                obj.AddComponent<MeshFilter>().sharedMesh = _juiceDisc;
                var renderer = obj.AddComponent<MeshRenderer>();
                Material surface = art.JuiceSurface;
                if (surface == null)
                {
                    Shader shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
                    if (shader != null)
                    {
                        _fallbackJuice = new Material(shader);
                        _fallbackJuice.color = JuiceTint;
                        surface = _fallbackJuice;
                    }
                }
                renderer.sharedMaterial = surface;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
            }
            _juiceSurface.gameObject.SetActive(true);
            _juiceSurface.SetPositionAndRotation(_juiceCenter, bowl.Frame);
            WorldScale(_juiceSurface, new Vector3(half.x * .985f, 1f, half.y * .985f));
        }

        private static void WorldScale(Transform child, Vector3 size)
        {
            child.localScale = Vector3.one;
            Vector3 scale = child.lossyScale;
            child.localScale = new Vector3(size.x / Mathf.Max(.00001f, Mathf.Abs(scale.x)),
                size.y / Mathf.Max(.00001f, Mathf.Abs(scale.y)), size.z / Mathf.Max(.00001f, Mathf.Abs(scale.z)));
        }

        private static Mesh JuiceDisc()
        {
            const int sides = 64;
            var vertices = new Vector3[sides + 1];
            var uv = new Vector2[vertices.Length];
            var triangles = new int[sides * 3];
            for (int i = 0; i < sides; i++)
            {
                float angle = 2f * Mathf.PI * i / sides;
                vertices[i + 1] = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                uv[i + 1] = new Vector2(1f, 0f);
                triangles[i * 3 + 1] = (i + 1) % sides + 1;
                triangles[i * 3 + 2] = i + 1;
            }
            var mesh = new Mesh { name = "Поверхность гранатового сока", vertices = vertices, uv = uv, triangles = triangles };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private void DrawPomace(SherbetAssets art, int count)
        {
            if (count <= 0 || !TryGetBowl(out Bowl bowl)) { _peels.Hide(); return; }
            _peels.Draw(transform, art, count, _hasPool ? _juiceCenter : bowl.Bottom,
                bowl.Frame, _hasPool ? PoolHalf(bowl, _level) : bowl.BottomHalf, _hasPool);
        }

        internal string DescribeGate()
        {
            if (!_gate.IsClientInitialized) return null;
            int count = _gate.PomegranateLoad;
            if (SherbetAssets.Get is not SherbetAssets a || a.Juice == null || a.Pomace == null)
                return count > 0 ? $"Гранаты в чаше: {count} · рецепт шербета не установлен" : null;
            int juice = _vessel.CountOf(a.Juice.Id) + _gate.SieveJuice, pulp = _vessel.CountOf(a.Pomace.Id) + _gate.SievePeel;
            if (count == 0 && juice + pulp == 0) return null;
            string status = $"Гранат · сок {juice} порц. · жмых {pulp} порц.";
            if (count > 0)
            {
                status += $" · в чаше {count} · осталось ударов {_gate.PomegranateHits}";
                if (_gate.State == RyumkaGate.GateState.Closed) return $"{status} · прыгай или дави отбойником";
                if (juice == 0 && _gate.State != RyumkaGate.GateState.Closed) return $"{status} · переключи затвор до закрытия";
            }
            if (juice > 0)
                return _gate.State == RyumkaGate.GateState.Closed ? $"{status} · F — открыть слив" : $"{status} · подставь тару";
            if (_gate.SievePeel > 0) return $"{status} · открой затвор полностью и выбей корки кувалдой";
            return $"{status} · мастерком убрать корки";
        }

        private void OnDestroy()
        {
            if (_streamMaterial != null) Destroy(_streamMaterial);
            if (_juiceDisc != null) Destroy(_juiceDisc);
            if (_fallbackJuice != null) Destroy(_fallbackJuice);
        }
    }

    // Visuals only. Slot positions and scale never depend on the total quantity.
    internal sealed class PomegranatePeels
    {
        private readonly List<Transform> _pieces = new();
        private static readonly Mesh[] Models = new Mesh[3];
        private int _visible;
        private readonly List<Vector2> _drift = new();

        // Coordinates in the surface plane, in metres. Only visual objects move.
        private void Drift(int count, Vector2 half, float width, int capacity, bool wet)
        {
            while (_drift.Count < count) _drift.Add(Vector2.zero);
            if (!wet) return;
            float time = Time.time;
            Vector2 bounds = new Vector2(Mathf.Max(0, half.x * .82f - width * .59f),
                                         Mathf.Max(0, half.y * .82f - width * .59f));
            for (int i = 0; i < count; i++)
            {
                float phase = i * 2.399963f;
                float theta = phase + time * .197f + .28f * Mathf.Sin(time * .31f + phase);
                float r = .69f + .26f * Mathf.Sin(.33f * time + i * 1.73f);
                _drift[i] = new Vector2(bounds.x * r * Mathf.Cos(theta),
                    bounds.y * (.72f + .23f * Mathf.Cos(time * .29f + i * 1.36f)) * Mathf.Sin(theta));
            }
            // Separate neighbours on the same layer; no rigidbodies or network traffic.
            float gap = width * 1.05f;
            for (int pass = 0; pass < 4; pass++)
            for (int i = 0; i < count; i++)
            {
                for (int j = i - i % capacity; j < i; j++)
                {
                    Vector2 delta = _drift[i] - _drift[j];
                    if (delta.sqrMagnitude >= gap * gap) continue;
                    float length = delta.magnitude;
                    Vector2 push = (length > .0001f ? delta / length : Vector2.right) * ((gap - length) * .5f);
                    _drift[i] = Vector2.Max(-bounds, Vector2.Min(bounds, _drift[i] + push));
                    _drift[j] = Vector2.Max(-bounds, Vector2.Min(bounds, _drift[j] - push));
                }
            }
        }

        public void Hide() => Trim(0);

        private void Trim(int count)
        {
            while (_visible > count)
                _pieces[--_visible].gameObject.SetActive(false);
        }

        public void Draw(Transform anchor, SherbetAssets art, int count, Vector3 center,
                         Quaternion frame, Vector2 half, bool wet, CookwareLiquidVisual liquid = null)
        {
            if (count <= 0 || art.PomaceMaterial == null) { Hide(); return; }
            Trim(count);
            float extent = Mathf.Max(.05f, Mathf.Min(half.x, half.y));
            float width = Mathf.Min(.34f, extent * .67f);
            int rings = Mathf.Max(1, Mathf.FloorToInt(extent / width - .42f));
            int capacity = 2 * rings * (rings + 1);
            Drift(count, half, width, capacity, wet);
            for (int i = 0; i < count; i++)
            {
                if (i == _pieces.Count)
                {
                    int variant = i % Models.Length;
                    if (Models[variant] == null)
                    {
                        var loaded = Resources.LoadAll<Mesh>("Sherbet/Models/PomegranatePeel" + "ABC"[variant]);
                        if (loaded.Length == 0) { Debug.LogError("Missing pomegranate peel " + variant); return; }
                        Models[variant] = loaded[0];
                    }
                    var piece = new GameObject("Pomegranate peel " + (i + 1));
                    piece.layer = anchor.gameObject.layer;
                    piece.transform.SetParent(anchor, false);
                    piece.AddComponent<MeshFilter>().sharedMesh = Models[variant];
                    piece.AddComponent<MeshRenderer>().sharedMaterial = art.PomaceMaterial;
                    _pieces.Add(piece.transform);
                }
                Transform t = _pieces[i];
                if (i >= _visible) { t.gameObject.SetActive(true); _visible++; }
                int slot = i % capacity, layer = i / capacity, ring = 1;
                while (slot >= ring * 4) { slot -= ring * 4; ring++; }
                float angle = .42f + slot * Mathf.PI / (2 * ring) + layer * 2.4f + ring * .36f;
                float radius = width * (ring - .24f);
                Vector2 xy = wet ? _drift[i] : new Vector2(Mathf.Cos(angle)*radius, Mathf.Sin(angle)*radius);
                Vector3 pos = center + frame * new Vector3(xy.x, 0, xy.y);
                if (wet && liquid != null && liquid.TryGetSurfaceY(pos, out float y)) pos.y = y;
                float wave = Time.time * 1.45f + i * 2.17f;
                float bob = wet ? Mathf.Sin(wave) : 0f;
                float spin = wet ? Time.time * (i % 2 == 0 ? 6f : -5f) + 10f * Mathf.Sin(wave * .38f) : 0f;
                pos += frame * Vector3.up * (width * layer * .27f + (wet ? -.023f + .007f * bob : .012f));
                t.SetPositionAndRotation(pos, frame * Quaternion.Euler(3f * bob, 137.5f * i + spin,
                    wet ? 3.5f * Mathf.Cos(wave * .85f) : 0f));
                t.localScale = Vector3.one;
                Vector3 scale = t.lossyScale;
                float size = width / Mathf.Max(.001f, Models[i % 3].bounds.size.x);
                t.localScale = new Vector3(size / Mathf.Max(.00001f, Mathf.Abs(scale.x)),
                    size / Mathf.Max(.00001f, Mathf.Abs(scale.y)), size / Mathf.Max(.00001f, Mathf.Abs(scale.z)));
            }
        }
    }
}
