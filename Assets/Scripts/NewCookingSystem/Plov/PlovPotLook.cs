using System.Collections.Generic;
using CatCooks.Food.Supply;
using UnityEngine;
using UnityEngine.Rendering;

namespace CatCooks.Food
{
    [RequireComponent(typeof(PlovPot))]
    public sealed class PlovPotLook : MonoBehaviour
    {
        private struct Chunk
        {
            public Transform Object;
            public Vector2 Position;
            public float Height, Lift, Yaw;
        }

        private PlovPot _pot;
        private CookwareLiquidVisual _liquid;
        private Material _meat, _carrot, _onion, _fat, _rice, _slop, _inside;
        private Mesh[] _meatShapes;
        private Mesh _onionRing;
        private static readonly int BrowningId = Shader.PropertyToID("_Browning");
        private static readonly int CookedRiceId = Shader.PropertyToID("_CookedRice");
        private static readonly int RicePlanarId = Shader.PropertyToID("_RicePlanar");
        private readonly List<Chunk> _chunks = new();
        private readonly List<Transform> _fatLobes = new();
        private readonly List<Transform> _fatSlices = new();
        private MeshFilter _fatArt;
        private bool _searchedFatArt;
        private MeshRenderer _layerRenderer;
        private Mesh _layerMesh;
        private readonly Transform[] _holes = new Transform[3];
        private byte _lastFlip;
        private int _visualHash = -1;
        private float _nextSteam;
        private float _lastSplash;

        private void Awake()
        {
            _pot = GetComponent<PlovPot>();
            _liquid = GetComponentInChildren<CookwareLiquidVisual>(true);
        }

        private void LateUpdate()
        {
            if (Application.isBatchMode || !_pot.IsClientInitialized ||
                PlovKitchenAssets.Get is not PlovKitchenAssets ingredients) return;
            bool closed = _pot.Closed;
            if (closed)
            {
                if (_layerRenderer != null) _layerRenderer.enabled = false;
                foreach (Chunk chunk in _chunks) if (chunk.Object != null) chunk.Object.gameObject.SetActive(false);
                foreach (Transform fat in _fatLobes) fat.gameObject.SetActive(false);
                foreach (Transform fat in _fatSlices) fat.gameObject.SetActive(false);
                foreach (Transform hole in _holes) if (hole != null) hole.gameObject.SetActive(false);
                return;
            }

            var stage = _pot.Current;
            bool spoiled = stage == PlovPot.Stage.Failed;
            bool wet = _pot.Count(ingredients.Water) > 0;
            int rice = stage == PlovPot.Stage.Done ? _pot.Count(ingredients.Plov) : _pot.RiceCount;
            if (rice != 0 && stage == PlovPot.Stage.Fry) rice = 0;
            int layerCount = spoiled ? _pot.Vessel.TotalCount : rice;
            int meat = _pot.Meat(ingredients), carrot = _pot.Count(ingredients.Carrot);
            int onion = ingredients.OnionIn(_pot.Vessel);
            int hash = (((((int)stage * 31 + layerCount) * 31 + meat) * 31 + carrot) * 31 + onion) * 31 + _pot.Holes.Count;
            if (hash != _visualHash)
            {
                _visualHash = hash;
                RebuildChunks(stage, meat, carrot, onion, rice);
                RebuildLayer(layerCount, stage == PlovPot.Stage.Done, spoiled);
            }
            if (_layerRenderer != null) _layerRenderer.enabled = layerCount > 0;
            if (_meat != null) SetMeatBrowning(_meat, stage == PlovPot.Stage.Done ? 1f : _pot.Browning.Value / 255f);

            bool stroke = _lastFlip != _pot.FlipNumber.Value;
            _lastFlip = _pot.FlipNumber.Value;
            if (stroke && Time.time >= _lastSplash && _liquid != null)
            {
                _lastSplash = Time.time + .22f;
                _liquid.Ripple(PlovWorkArea.Point(_pot.Vessel, _pot.BladePoint.Value, .42f));
            }
            for (int i = 0; i < _chunks.Count; i++)
            {
                Chunk chunk = _chunks[i];
                if (stroke)
                {
                    Vector2 away = chunk.Position - _pot.BladePoint.Value;
                    if (away.sqrMagnitude < .32f * .32f)
                    {
                        chunk.Position = Vector2.ClampMagnitude(chunk.Position + away.normalized * .08f, .69f);
                        chunk.Lift = 1f;
                        chunk.Yaw += 23f;
                    }
                }
                chunk.Lift = Mathf.MoveTowards(chunk.Lift, 0f, Time.deltaTime * 2.4f);
                float depth = rice > 0 ? RiceDepth(rice) + .030f : .17f + i % 4 * .016f;
                Vector2 placement = rice > 0 ? chunk.Position : chunk.Position * (wet ? .91f : .72f);
                Vector3 position = PlovWorkArea.Point(_pot.Vessel, placement, depth);
                if (rice == 0 && _liquid != null && _liquid.TryGetSurfaceY(position, out float liquidY))
                    position.y = wet ? liquidY - chunk.Height * .14f : Mathf.Max(position.y, liquidY + chunk.Height * .10f);
                float lift = Mathf.Sin(Mathf.PI * chunk.Lift);
                float flip = (1f - chunk.Lift) * (i % 2 == 0 ? 360f : -360f);
                chunk.Object.SetPositionAndRotation(position + transform.up * (lift * chunk.Height * .47f),
                    transform.rotation * Quaternion.Euler(-9f + i % 5 * 4f + flip, chunk.Yaw, 7f - i % 4 * 5f));
                chunk.Object.gameObject.SetActive(true);
                _chunks[i] = chunk;
            }
            DrawFat(ingredients, layerCount);
            DrawHoles(rice);
        }

        private void RebuildChunks(PlovPot.Stage stage, int meat, int carrot, int onion, int rice)
        {
            foreach (Chunk chunk in _chunks) if (chunk.Object != null) Destroy(chunk.Object.gameObject);
            _chunks.Clear();
            if (stage == PlovPot.Stage.Failed || rice > 0 && stage != PlovPot.Stage.Done) return;
            if (stage == PlovPot.Stage.Done)
            {
                meat = Mathf.Clamp(rice / 3, 0, 10);
                carrot = Mathf.Clamp(rice / 4, 0, 9);
            }
            if (meat + carrot + onion == 0) return;
            float scale = IngredientScale();
            if (meat > 0)
            {
                if (_meat == null)
                {
                    _meat = MakeMeatMaterial();
                    _meatShapes = new[] { MakeMeatChunk(0), MakeMeatChunk(1), MakeMeatChunk(2) };
                }
                for (int i = 0; i < Mathf.Min(16, meat); i++)
                {
                    Vector3 size = new Vector3(.317f + (i % 3) * .029f, .182f + (i % 2) * .024f, .246f - (i % 3) * .015f);
                    AddChunk(MeshChunk(_meatShapes[i % _meatShapes.Length], _meat, transform, "Кусок говядины"), size * scale);
                }
            }
            if (carrot > 0)
            {
                _carrot ??= MakeColor(new Color(.97f,.50f,.12f));
                for (int i = 0; i < Mathf.Min(10, carrot); i++)
                    AddChunk(Primitive(PrimitiveType.Cylinder, _carrot, transform), new Vector3(.155f,.03f,.14f) * scale);
            }
            if (onion > 0)
            {
                _onion ??= MakeColor(new Color(.94f,.77f,.45f));
                _onionRing ??= MakeOnionRing();
                for (int i = 0; i < Mathf.Min(8, onion); i++)
                    AddChunk(MeshChunk(_onionRing, _onion, transform, "Кольцо лука"), new Vector3(.174f,.035f,.148f) * scale);
            }
        }

        private float IngredientScale() => Mathf.Clamp(Vector3.Distance(
            PlovWorkArea.Point(_pot.Vessel, Vector2.zero, .7f),
            PlovWorkArea.Point(_pot.Vessel, Vector2.right, .7f)), .24f, 4f);

        private void DrawFat(PlovKitchenAssets ingredients, int rice)
        {
            bool lastSliced = _pot.ReadFat(ingredients.Fat.Id, out int whole, out int sliced);
            float melt = _pot.FatMelt.Value / 255f;
            float scale = whole + sliced > 0 ? IngredientScale() : 1f;
            UpdateFatPieces(_fatLobes, ingredients, rice == 0 ? whole : 0, PlovPot.FatPerLobe,
                lastSliced ? 0f : melt, new Vector3(.33f,.18f,.25f) * scale, 0f);
            UpdateFatPieces(_fatSlices, ingredients, rice == 0 ? sliced : 0, PlovPot.FatPerSlice,
                lastSliced ? melt : 0f, new Vector3(.22f,.11f,.17f) * scale, 1.65f);
        }

        private void UpdateFatPieces(List<Transform> visuals, PlovKitchenAssets ingredients, int stock, int perPiece,
            float activeMelt, Vector3 size, float angleOffset)
        {
            int count = Mathf.Min(8, Mathf.CeilToInt(stock / (float)perPiece));
            while (visuals.Count > count)
            {
                Transform spent = visuals[visuals.Count - 1];
                spent.gameObject.SetActive(false);
                Destroy(spent.gameObject);
                visuals.RemoveAt(visuals.Count - 1);
            }
            while (visuals.Count < count) visuals.Add(CreateFatPiece(ingredients));

            for (int i = 0; i < count; i++)
            {
                Transform piece = visuals[i];
                int remaining = stock - i * perPiece;
                float melting = remaining <= perPiece ? activeMelt : 0f;
                float fraction = Mathf.Clamp01((Mathf.Min(remaining, perPiece) - melting) / perPiece);
                float width = Mathf.Pow(fraction, .38f);
                var target = new Vector3(size.x * width, size.y * Mathf.Sqrt(fraction), size.z * width);
                if (!piece.gameObject.activeSelf || piece.localScale == Vector3.one)
                    SetWorldScale(piece, target);
                else
                {
                    Vector3 current = piece.lossyScale;
                    SetWorldScale(piece, Vector3.Lerp(current, target, 1f - Mathf.Exp(-Time.deltaTime * 14f)));
                }
                float angle = angleOffset + i * 2.399963f;
                float radius = i == 0 && angleOffset == 0f ? .09f : .32f + (i % 3) * .10f;
                Vector2 spot = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle)) * radius;
                piece.SetPositionAndRotation(PlovWorkArea.Point(_pot.Vessel, spot, .076f + radius * .18f),
                    transform.rotation * Quaternion.Euler(0f, angle * Mathf.Rad2Deg + 22f, 0f));
                piece.gameObject.SetActive(true);
            }
        }

        private Transform CreateFatPiece(PlovKitchenAssets ingredients)
        {
            if (!_searchedFatArt)
            {
                _searchedFatArt = true;
                var catalog = SupplyCatalog.Instance;
                if (catalog != null)
                    foreach (var entry in catalog.For(ingredients.Fat))
                    {
                        if (entry.Prefab == null || !entry.Prefab.TryGetComponent<PlovFatCutter>(out _)) continue;
                        _fatArt = entry.Prefab.GetComponentInChildren<MeshFilter>(true);
                        if (_fatArt != null && _fatArt.sharedMesh != null) break;
                    }
            }
            var chunk = new GameObject("Курдюк в казане") { hideFlags = HideFlags.DontSave };
            chunk.transform.SetParent(transform, false);
            chunk.SetActive(false);
            if (_fatArt != null && _fatArt.sharedMesh != null && _fatArt.TryGetComponent(out MeshRenderer original))
            {
                var model = new GameObject("Кусок");
                model.transform.SetParent(chunk.transform, false);
                Mesh mesh = _fatArt.sharedMesh;
                model.AddComponent<MeshFilter>().sharedMesh = mesh;
                model.AddComponent<MeshRenderer>().sharedMaterials = original.sharedMaterials;
                Bounds bounds = mesh.bounds;
                Vector3 size = bounds.size;
                model.transform.localScale = new Vector3(1f / Mathf.Max(.001f, size.x),
                    1f / Mathf.Max(.001f, size.y), 1f / Mathf.Max(.001f, size.z));
                var baseCentre = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
                model.transform.localPosition = -Vector3.Scale(baseCentre, model.transform.localScale);
            }
            else
            {
                _fat ??= MakeColor(new Color(.98f,.85f,.67f));
                Transform lobe = Primitive(PrimitiveType.Sphere, _fat, chunk.transform);
                lobe.localPosition = Vector3.up * .5f;
            }
            return chunk.transform;
        }

        private void AddChunk(Transform visual, Vector3 size)
        {
            int k = _chunks.Count;
            float angle = k * 2.399963f;
            float radius = .68f * Mathf.Sqrt(Mathf.Repeat(k * .618f + .18f, 1f));
            size *= .84f + .073f * (k % 5);
            SetWorldScale(visual, size);
            _chunks.Add(new Chunk
            {
                Object = visual, Height = size.y, Yaw = angle * Mathf.Rad2Deg,
                Position = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius
            });
        }

        internal static Transform MeshChunk(Mesh mesh, Material material, Transform parent, string label)
        {
            var go = new GameObject(label) { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            return go.transform;
        }

        internal static Mesh MakeMeatChunk(int variant)
        {
            const int sides = 8;
            float[] heights = { -.44f, -.28f, .28f, .43f };
            float[] widths = { .81f, 1f, .93f, .78f };
            Vector2[] outline =
            {
                new(.50f, .32f), new(.32f, .50f), new(-.30f, .50f), new(-.50f, .30f),
                new(-.50f, -.27f), new(-.31f, -.50f), new(.31f, -.50f), new(.50f, -.32f)
            };
            var vertices = new List<Vector3>(sides * heights.Length + 2);
            var triangles = new List<int>();
            for (int ring = 0; ring < heights.Length; ring++)
            {
                for (int side = 0; side < sides; side++)
                {
                    float variation = side * 1.61f + variant * 2.07f;
                    Vector2 edge = outline[side] * widths[ring] * (1f + .12f * Mathf.Sin(variation + ring * .39f));
                    edge.x += heights[ring] * (.25f - variant * .19f);
                    edge.y += .061f * Mathf.Sin(ring + variant);
                    float y = heights[ring] + .061f * Mathf.Cos(variation + ring * .32f);
                    vertices.Add(new Vector3(edge.x, y, edge.y));
                }
            }
            AddRingWalls(triangles, sides, heights.Length, loop: false);
            int cap = vertices.Count, top = (heights.Length - 1) * sides;
            vertices.Add(new Vector3(-.04f, -.48f, 0f));
            vertices.Add(new Vector3(.07f, .47f, -.06f));
            for (int side = 0; side < sides; side++)
            {
                int next = (side + 1) % sides;
                triangles.AddRange(new[] { side, next, cap, top + side, cap + 1, top + next });
            }
            return BuildMesh("Говядина в казане", vertices, triangles);
        }

        private static Mesh MakeOnionRing()
        {
            const int sides = 26;
            float[] heights = { -.33f, .33f, .5f, .5f, .28f, -.28f, -.5f, -.5f };
            float[] widths = { .50f, .50f, .46f, .36f, .33f, .33f, .36f, .46f };
            var vertices = new List<Vector3>(sides * heights.Length);
            var triangles = new List<int>();
            for (int ring = 0; ring < heights.Length; ring++)
                for (int side = 0; side < sides; side++)
                {
                    float angle = side * Mathf.PI * 2f / sides;
                    float r = widths[ring] * (1f + .023f * Mathf.Cos(3f * angle));
                    vertices.Add(new Vector3(Mathf.Cos(angle) * r, heights[ring], Mathf.Sin(angle) * r));
                }
            AddRingWalls(triangles, sides, heights.Length, loop: true);
            return BuildMesh("Кольцо лука в казане", vertices, triangles);
        }

        private static void AddRingWalls(List<int> triangles, int sides, int rings, bool loop)
        {
            for (int ring = 0; ring < (loop ? rings : rings - 1); ring++)
                for (int side = 0; side < sides; side++)
                {
                    int next = (side + 1) % sides;
                    int low = ring * sides, high = (ring + 1) % rings * sides;
                    triangles.AddRange(new[] { low + side, high + side, low + next,
                        low + next, high + side, high + next });
                }
        }

        private static Mesh BuildMesh(string label, List<Vector3> vertices, List<int> triangles)
        {
            var mesh = new Mesh { name = label, hideFlags = HideFlags.DontSave };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            return mesh;
        }

        private void RebuildLayer(int count, bool cooked, bool spoiled)
        {
            if (count == 0) return;
            if (_layerRenderer == null)
            {
                var layer = new GameObject("Содержимое казана");
                layer.transform.SetParent(transform, false);
                _layerRenderer = layer.AddComponent<MeshRenderer>();
                _layerMesh = new Mesh { name = "Kazan Food Layer" };
                layer.AddComponent<MeshFilter>().sharedMesh = _layerMesh;
            }
            if (spoiled)
            {
                _slop ??= MakeColor(new Color(.37f, .25f, .12f));
                _layerRenderer.sharedMaterial = _slop;
            }
            else
            {
                _rice ??= MakeRiceMaterial(false);
                _layerRenderer.sharedMaterial = _rice;
                SetRiceCooked(_rice, cooked);
            }
            const int segments = 36, rings = 10;
            var vertices = new List<Vector3>(segments * (rings + 1));
            var uv = new List<Vector2>(vertices.Capacity);
            var triangles = new List<int>();
            float level = spoiled ? Mathf.Clamp(.17f + count * .005f, .20f, .43f) : RiceDepth(count);
            for (int ring = 0; ring <= rings; ring++)
                for (int arc = 0; arc < segments; arc++)
                {
                    float a = arc * 2f * Mathf.PI / segments;
                    float r = Mathf.Lerp(.006f, .96f, ring / (float)rings);
                    Vector2 p = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
                    float dip = 0f;
                    if (!cooked && !spoiled)
                        foreach (Vector2 hole in _pot.Holes) dip = Mathf.Max(dip, 1f - Mathf.Clamp01((hole - p).magnitude / .16f));
                    float texture = Mathf.PerlinNoise(p.x * (spoiled ? 7f : 36f) + 12.3f, p.y * (spoiled ? 7f : 35f) + 6.1f);
                    float depth = spoiled
                        ? level + (.025f + (1f - r) * .075f) * texture
                        : level - .13f * dip + (.038f - r * .006f) * texture + (cooked ? (1f - r) * .075f : 0f);
                    vertices.Add(transform.InverseTransformPoint(PlovWorkArea.Point(_pot.Vessel, p, depth)));
                    uv.Add(p * .5f + Vector2.one * .5f);
                    if (ring == 0) continue;
                    int inner = (ring - 1) * segments, outer = ring * segments, next = (arc + 1) % segments;
                    triangles.Add(inner + arc); triangles.Add(inner + next); triangles.Add(outer + arc);
                    triangles.Add(inner + next); triangles.Add(outer + next); triangles.Add(outer + arc);
                }
            _layerMesh.Clear();
            _layerMesh.SetVertices(vertices);
            _layerMesh.SetUVs(0, uv);
            _layerMesh.SetTriangles(triangles, 0);
            _layerMesh.RecalculateNormals();
        }

        private void DrawHoles(int rice)
        {
            bool show = rice > 0 && _pot.Current == PlovPot.Stage.Holes;
            bool emit = Time.time >= _nextSteam;
            if (emit) _nextSteam = Time.time + .48f;
            float level = RiceDepth(rice);
            for (int i = 0; i < _holes.Length; i++)
            {
                bool open = show && i < _pot.Holes.Count;
                if (_holes[i] != null) _holes[i].gameObject.SetActive(open);
                if (!open) continue;
                if (_holes[i] == null)
                {
                    _inside ??= MakeColor(new Color(.39f,.24f,.11f));
                    _holes[i] = Primitive(PrimitiveType.Cylinder, _inside, transform);
                }
                _holes[i].position = PlovWorkArea.Point(_pot.Vessel, _pot.Holes[i], level - .058f);
                SetWorldScale(_holes[i], new Vector3(.13f,.012f,.13f));
                if (emit)
                {
                    CCRuntimeParticles.Burst(_holes[i].position + Vector3.up * .10f, Vector3.up,
                        new Color(.85f,.81f,.71f,.55f), Color.white, 2, CCRuntimeParticles.Look.Dust.Scaled(1.5f));
                }
            }
        }

        private static float RiceDepth(int portions) => Mathf.Clamp(.32f + portions * .012f, .34f, .66f);

        internal static Material MakeMeatMaterial()
        {
            Shader shader = Shader.Find("CatCooks/Food/PlovBeef");
            return shader != null ? new Material(shader) { hideFlags = HideFlags.DontSave } :
                MakeColor(new Color(.62f,.27f,.15f));
        }

        internal static void SetMeatBrowning(Material material, float browning)
        {
            if (material.HasProperty(BrowningId)) material.SetFloat(BrowningId, browning);
            else material.color = Color.Lerp(new Color(.65f,.24f,.18f), new Color(.47f,.23f,.12f), browning);
        }

        internal static Material MakeRiceMaterial(bool planar)
        {
            Shader shader = Shader.Find("CatCooks/Food/PlovRice");
            if (shader == null) return MakeColor(new Color(.95f,.84f,.60f));
            var material = new Material(shader) { hideFlags = HideFlags.DontSave };
            material.SetFloat(RicePlanarId, planar ? 1f : 0f);
            return material;
        }

        internal static void SetRiceCooked(Material material, bool cooked)
        {
            if (material.HasProperty(CookedRiceId)) material.SetFloat(CookedRiceId, cooked ? 1f : 0f);
            else material.color = cooked ? new Color(.91f,.76f,.47f) : new Color(.95f,.89f,.72f);
        }

        internal static Material MakeColor(Color color)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            var material = new Material(shader) { hideFlags = HideFlags.DontSave };
            material.color = color;
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", .2f);
            return material;
        }

        internal static Transform Primitive(PrimitiveType shape, Material material, Transform parent)
        {
            GameObject go = GameObject.CreatePrimitive(shape);
            go.name = "Вид плова";
            go.transform.SetParent(parent, false);
            if (go.TryGetComponent(out Collider collision))
            {
                collision.enabled = false;
                Destroy(collision);
            }
            MeshRenderer renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            return go.transform;
        }

        internal static void SetWorldScale(Transform item, Vector3 size)
        {
            Vector3 scale = item.parent.lossyScale;
            item.localScale = new Vector3(size.x / Mathf.Max(.001f, Mathf.Abs(scale.x)),
                size.y / Mathf.Max(.001f, Mathf.Abs(scale.y)), size.z / Mathf.Max(.001f, Mathf.Abs(scale.z)));
        }

        private void OnDestroy()
        {
            if (_layerMesh != null) Destroy(_layerMesh);
            if (_meat != null) Destroy(_meat);
            if (_meatShapes != null) foreach (Mesh mesh in _meatShapes) Destroy(mesh);
            if (_onionRing != null) Destroy(_onionRing);
            if (_carrot != null) Destroy(_carrot);
            if (_onion != null) Destroy(_onion);
            if (_fat != null) Destroy(_fat);
            if (_rice != null) Destroy(_rice);
            if (_slop != null) Destroy(_slop);
            if (_inside != null) Destroy(_inside);
        }
    }
}
