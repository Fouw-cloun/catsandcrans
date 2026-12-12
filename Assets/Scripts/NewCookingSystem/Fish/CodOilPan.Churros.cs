using FishNet;
using FishNet.Object.Synchronizing;
using CatCooks.Food.Tools;
using UnityEngine;

namespace CatCooks.Food
{
    public sealed partial class CodOilPan
    {
        internal const float ChurrosEntryC = 160f;
        private const float ChurroGoldenAt = 12f;
        private const float ChurroBurntAt = 29f;
        private const int ChurroSlots = 5;

        // The oil carries the geometry on each client. Only state changes and the initial pose cross the network.
        public struct OilChurro
        {
            public Vector2 Position;
            public float Yaw;
            public byte Shape, Length, Stage;
        }

        private readonly SyncList<OilChurro> _churros = new();
        private readonly float[] _churroHeat = new float[ChurroSlots];
        private readonly bool[] _churroOverheated = new bool[ChurroSlots];
        private readonly byte[] _churroGrade = new byte[ChurroSlots];
        private readonly MeshRenderer[] _churroVisual = new MeshRenderer[ChurroSlots];
        private readonly MeshFilter[] _churroMesh = new MeshFilter[ChurroSlots];
        private readonly float[] _churroAppear = new float[ChurroSlots];
        private readonly float[] _churroRipple = new float[ChurroSlots];

        internal bool HasChurros
        {
            get
            {
                for (int i = 0; i < _churros.Count; i++)
                    if (_churros[i].Stage > 0) return true;
                return false;
            }
        }

        private Vector2 ChurrosHalf => _liquid != null ? _liquid.BottomHalfSizeWorld : Vector2.zero;
        internal string ChurrosIssue()
        {
            if (!isActiveAndEnabled || _vessel == null || _vessel.Def == null || _liquid == null)
                return "Нужна сковорода с поверхностью масла.";
            if (ChurrosAssets.Get?.PiecePrefab == null) return "Включи этап 2 чурросов в редакторе.";
            if (Closed) return "Сними крышку.";
            if (HasFish || HasFriesInPan) return "Освободи сковороду от рыбы и картошки.";
            if (Oil < Minimum) return $"Долей масла до {FoodUnits.Describe(Minimum, CookUnit.Bucket)}.";
            if (!HasPureOil) return "Смени масло в сковороде.";
            if (_heat.TemperatureC < ChurrosEntryC) return $"Разогрей масло хотя бы до {ChurrosEntryC:0} °C.";
            Vector2 half = ChurrosHalf;
            if (Mathf.Min(half.x, half.y) < .68f) return "Нужна широкая сковорода.";
            if (!ChurrosUpright) return "Поставь сковороду ровно.";
            return FreeChurroSlot() < 0 ? "Вылови чуррос и освободи место." : null;
        }

        private bool ChurrosUpright => Vector3.Dot(transform.up, Vector3.up) > .93f;

        internal bool TryAimChurros(Ray ray, float reach, out float distance)
        {
            distance = 0f;
            if (_vessel == null || _liquid == null || ray.direction.y > -.08f || !ChurrosUpright) return false;
            float oilY = CodAssets.Surface(_vessel, _liquid, Center, .16f).y;
            distance = (oilY - ray.origin.y) / ray.direction.y;
            if (distance <= 0f || distance > reach) return false;
            return InsideChurrosOil(ChurrosLocal(ray.GetPoint(distance)), 0f);
        }

        internal Vector2 ChurrosLocal(Vector3 world)
        {
            Vector3 point = Quaternion.Inverse(FloatingRotation) * (world - Center);
            return new Vector2(point.x, point.z);
        }

        internal Vector3 ChurrosWorld(Vector2 point)
        {
            Vector3 at = Center + FloatingRotation * new Vector3(point.x, 0f, point.y);
            return CodAssets.Surface(_vessel, _liquid, at, .16f);
        }

        private bool InsideChurrosOil(Vector2 point, float inset)
        {
            Vector2 half = ChurrosHalf * .98f - Vector2.one * inset;
            return half.x > 0f && half.y > 0f &&
                point.x * point.x / (half.x * half.x) + point.y * point.y / (half.y * half.y) <= 1f;
        }

        internal bool ChurrosContains(Vector2 point) => InsideChurrosOil(point, 0f);

        internal Vector2 ClampChurrosCenter(Vector2 point)
        {
            Vector2 half = ChurrosHalf * .98f - Vector2.one * .61f;
            Vector2 normal = new Vector2(point.x / Mathf.Max(.01f, half.x), point.y / Mathf.Max(.01f, half.y));
            return Vector2.Scale(Vector2.ClampMagnitude(normal, .995f), half);
        }

        private int FreeChurroSlot()
        {
            for (int i = 0; i < _churros.Count; i++)
                if (_churros[i].Stage == 0) return i;
            return _churros.Count < ChurroSlots ? _churros.Count : -1;
        }

        internal string ServerDropChurro(Vector2 center, float yaw, byte shape, byte length, byte grade)
        {
            if (!IsServerInitialized) return "Сковорода пока недоступна.";
            string issue = ChurrosIssue();
            if (issue != null) return issue;
            issue = ChurroPlacementIssue(center, length);
            if (issue != null) return issue;

            int slot = FreeChurroSlot();
            if (slot < 0) return "В сковороде больше нет места.";
            var next = new OilChurro { Position = center, Yaw = yaw, Shape = shape, Length = length, Stage = 1 };
            _churroHeat[slot] = 0f;
            _churroOverheated[slot] = false;
            _churroGrade[slot] = grade;
            if (slot == _churros.Count) _churros.Add(next);
            else _churros[slot] = next;
            return null;
        }

        internal string ChurroPlacementIssue(Vector2 center, byte length)
        {
            float inset = .51f * ChurrosAssets.LengthScale(length) + .045f;
            if (!InsideChurrosOil(center, inset)) return "Отведи носик дальше от борта.";
            for (int i = 0; i < _churros.Count; i++)
            {
                OilChurro other = _churros[i];
                float clearance = .33f * (ChurrosAssets.LengthScale(length) + ChurrosAssets.LengthScale(other.Length));
                if (other.Stage > 0 && (other.Position - center).sqrMagnitude < clearance * clearance)
                    return "Найди свободное место между чурросами.";
            }
            return null;
        }

        private bool ServerFryChurros(float temperature, float seconds)
        {
            if (!HasChurros || !HasPureOil || Oil < Mathf.CeilToInt(Minimum * .76f) || temperature < 140f) return false;
            float rate = temperature < TargetFrom ? Mathf.Lerp(.25f, 1f, Mathf.InverseLerp(140f, TargetFrom, temperature)) :
                Mathf.Lerp(1f, 2.5f, Mathf.InverseLerp(TargetTo, 225f, temperature));
            for (int i = 0; i < _churros.Count; i++)
            {
                OilChurro churro = _churros[i];
                if (churro.Stage == 0 || churro.Stage == 3) continue;
                _churroHeat[i] += seconds * rate;
                if (temperature >= SmokeTemperature) _churroOverheated[i] = true;
                byte stage = _churroHeat[i] >= ChurroBurntAt ? (byte)3 : _churroHeat[i] >= ChurroGoldenAt ? (byte)2 : (byte)1;
                if (stage == churro.Stage) continue;
                churro.Stage = stage;
                _churros[i] = churro;
            }
            return true;
        }

        internal bool ServerLiftChurro(ScoopItem shovel, Vector3 hit, Vector3 player)
        {
            var assets = ChurrosAssets.Get;
            if (!IsServerInitialized || shovel == null || !shovel.CanLiftChurros || Closed || !ChurrosUpright || assets?.PiecePrefab == null ||
                assets.Churro == null || InstanceFinder.ServerManager == null) return false;
            Vector2 local = ChurrosLocal(hit);
            float nearest = .76f * .76f;
            int slot = -1;
            for (int i = 0; i < _churros.Count; i++)
            {
                OilChurro possible = _churros[i];
                if (possible.Stage == 0) continue;
                float distance = (possible.Position - local).sqrMagnitude;
                if (distance > nearest) continue;
                slot = i;
                nearest = distance;
            }
            if (slot < 0) return false;

            OilChurro churro = _churros[slot];
            FoodState state = StateOf(churro.Stage);
            byte grade = churro.Stage == 2 ? (byte)Mathf.Min(_churroOverheated[slot] ? 153 : 255, _churroGrade[slot]) : (byte)0;
            Vector2 localOut = ChurrosLocal(player);
            if (localOut.sqrMagnitude < .01f) localOut = Vector2.up;
            localOut.Normalize();
            Vector2 radius = Vector2.Max(_liquid.RimHalfSizeWorld, Vector2.one * .05f);
            float rim = 1f / Mathf.Sqrt(localOut.x * localOut.x / (radius.x * radius.x) +
                localOut.y * localOut.y / (radius.y * radius.y));
            Vector3 dir = FloatingRotation * new Vector3(localOut.x, 0f, localOut.y);
            Vector3 outlet = Center + dir * (rim + .64f);
            outlet.y = _vessel.MouthPoint.y + .08f;
            var piece = Instantiate(assets.PiecePrefab, outlet, FloatingRotation * Quaternion.Euler(0f, churro.Yaw, 0f));
            piece.Preset(churro.Shape, churro.Length);
            piece.GetComponent<FoodPiece>().ServerPreset(assets.Churro, state, 100, grade, 100);
            InstanceFinder.ServerManager.Spawn(piece.gameObject);
            if (!piece.IsSpawned) { Destroy(piece.gameObject); return false; }
            if (piece.TryGetComponent(out Rigidbody body)) body.linearVelocity = dir * .9f + Vector3.up * .45f;
            _churros[slot] = default;
            return true;
        }

        private static FoodState StateOf(byte stage) =>
            stage == 3 ? FoodState.Burnt : stage == 2 ? FoodState.Fried : FoodState.Undercooked;

        private string ChurrosFryHint()
        {
            int pale = 0, golden = 0, burnt = 0;
            for (int i = 0; i < _churros.Count; i++)
            {
                switch (_churros[i].Stage)
                {
                    case 1: pale++; break;
                    case 2: golden++; break;
                    case 3: burnt++; break;
                }
            }
            if (pale + golden + burnt == 0) return null;
            string heat = Oil < Mathf.CeilToInt(Minimum * .76f) || !HasPureOil || _heat.TemperatureC < 140f
                ? "\nЖарка на паузе. Проверь масло и нагрев." : "";
            return $"Чуррос · {pale} жарятся · {golden} золотистых · {burnt} сгорело\n" +
                $"Масло {_heat.TemperatureC:0} °C · цель {TargetFrom:0}–{TargetTo:0} °C\nЛКМ пустой лопатой по палочке · вынуть за борт.{heat}";
        }

        private void DrawChurros()
        {
            ChurrosAssets assets = ChurrosAssets.Get;
            if (assets == null || _liquid == null) return;
            for (int i = 0; i < _churros.Count; i++)
            {
                OilChurro churro = _churros[i];
                MeshRenderer renderer = _churroVisual[i];
                if (churro.Stage == 0)
                {
                    if (renderer != null) renderer.enabled = false;
                    continue;
                }

                if (renderer == null)
                {
                    var go = new GameObject("Чуррос в масле (auto)") { hideFlags = HideFlags.DontSave, layer = gameObject.layer };
                    go.transform.SetParent(transform, false);
                    _churroMesh[i] = go.AddComponent<MeshFilter>();
                    renderer = go.AddComponent<MeshRenderer>();
                    renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    renderer.enabled = false;
                    _churroVisual[i] = renderer;
                }
                MeshFilter filter = _churroMesh[i];
                Mesh mesh = assets.MeshFor(churro.Shape);
                if (!renderer.enabled || filter.sharedMesh != mesh)
                {
                    _churroAppear[i] = Time.time;
                    _churroRipple[i] = Time.time + .18f;
                    filter.sharedMesh = mesh;
                    renderer.enabled = true;
                }

                Material paint = assets.Paint(StateOf(churro.Stage));
                if (renderer.sharedMaterial != paint) renderer.sharedMaterial = paint;
                float t = Time.time;
                float age = Mathf.Clamp01((t - _churroAppear[i]) / .22f);
                float bob = Mathf.Sin(t * 2.6f + i * 1.27f);
                Vector3 point = ChurrosWorld(churro.Position) + Vector3.up * ((1f - age) * (1f - age) * .09f + bob * .012f);
                float yaw = churro.Yaw + Mathf.Sin(t * 1.7f + i) * 2.2f;
                Transform model = renderer.transform;
                model.SetPositionAndRotation(point, FloatingRotation * Quaternion.Euler(bob * 2f, yaw, 0f));
                Vector3 scale = transform.lossyScale;
                float length = ChurrosAssets.LengthScale(churro.Length);
                model.localScale = new Vector3(length / Mathf.Max(.001f, Mathf.Abs(scale.x)),
                    1f / Mathf.Max(.001f, Mathf.Abs(scale.y)), length / Mathf.Max(.001f, Mathf.Abs(scale.z)));

                if (t >= _churroRipple[i] && _heat.TemperatureC >= 145f && churro.Stage < 3)
                {
                    Ripple(point);
                    _churroRipple[i] = t + .85f + i * .14f;
                }
            }
        }

        public override void OnStopClient()
        {
            for (int i = 0; i < _churroVisual.Length; i++)
            {
                if (_churroVisual[i] != null) Destroy(_churroVisual[i].gameObject);
                _churroVisual[i] = null;
                _churroMesh[i] = null;
            }
            base.OnStopClient();
        }
    }
}
