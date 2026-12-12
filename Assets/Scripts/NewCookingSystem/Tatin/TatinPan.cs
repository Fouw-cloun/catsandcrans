using FishNet;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food
{
    [RequireComponent(typeof(Cookware))]
    public sealed class TatinPan : NetworkBehaviour
    {
        [SerializeField] private Vector3 _center, _localUp = Vector3.up;
        [SerializeField, Min(.15f)] private float _radius = .61f;
        [SerializeField, Min(.02f)] private float _depth = .12f;
        [SerializeField] private bool _canCover, _canBake, _canServe;

        private readonly SyncVar<int> _apples = new(0), _cats = new(0);
        private readonly SyncVar<int> _stewTenths = new(0);
        private readonly SyncList<int> _addedAt = new();
        private readonly SyncVar<byte> _stew = new(0), _bake = new(0), _tucks = new(0);
        private readonly SyncVar<ulong> _rim = new(0);
        private readonly SyncVar<float> _doughThickness = new(0f);
        private Cookware _pan;
        private Vector3 _rimCenterLocal;
        private TatinArt.PanProfile _innerWall;
        private CookwareHeat _heat;
        private CookwareLiquidVisual _liquid;
        private PotLidSocket _lid;
        private float _stewSeconds, _bakeSeconds, _overheat, _drawAt;
        private byte _doughStars;
        private Transform _visuals;
        private TatinAppleFan _appleFan;
        private GameObject _crust;
        private Mesh _crustMesh;
        private readonly TatinArt.SheetBuffers _sheetBuffers = new();
        private int _drawnSignature = int.MinValue;

        internal float Radius => _radius;
        internal bool HasSheet => _rim.Value != 0;
        internal bool WantsTuck => HasSheet && _tucks.Value != byte.MaxValue;
        internal bool HasFilling => _apples.Value > 0;
        private int Cats => _cats.Value > 0 ? _cats.Value : TatinRules.Cats();
        private int Target => Cats * TatinRules.ApplesPerCat;
        private Vector3 Up => transform.TransformDirection(_localUp).normalized;
        private Vector3 Center => transform.TransformPoint(_rimCenterLocal);
        private Vector3 FillingBase
        {
            get
            {
                Vector3 center = Center;
                float height = center.y - _depth * .58f;
                if (_liquid != null && _liquid.TryGetSurfaceY(center, out float liquidY)) height = liquidY;
                return center + Up * (height - center.y);
            }
        }

        private Quaternion Frame
        {
            get
            {
                Vector3 up = Up;
                Vector3 f = Vector3.ProjectOnPlane(transform.forward, up);
                if (f.sqrMagnitude < .01f) f = Vector3.ProjectOnPlane(transform.right, up);
                return Quaternion.LookRotation(f, up);
            }
        }

        private bool CanTake => _canServe && _canBake && HasSheet && !WantsTuck &&
            (_bake.Value >= 75 || (_heat != null && _heat.TemperatureC < 110f && !_pan.HeatOn && _pan.ExternalTemperatureC <= 0f));

        private void Awake()
        {
            _pan = GetComponent<Cookware>();
            _heat = GetComponent<CookwareHeat>();
            _liquid = GetComponentInChildren<CookwareLiquidVisual>(true);
            _lid = GetComponent<PotLidSocket>();
            FitInnerWall();
        }

        private void FitInnerWall()
        {
            _rimCenterLocal = _center;
            Vector3 up = Up;
            Quaternion worldToPan = Quaternion.Inverse(Frame);
            foreach (MeshFilter filter in GetComponentsInChildren<MeshFilter>(true))
            {
                Mesh mesh = filter.sharedMesh;
                if (mesh == null || (!string.Equals(mesh.name, "pan", System.StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(filter.name, "pan", System.StringComparison.OrdinalIgnoreCase))) continue;
                Transform part = filter.transform;
                Vector3 localUp = part.InverseTransformDirection(up);
                int vertical = 0;
                for (int i = 1; i < 3; i++)
                    if (Mathf.Abs(localUp[i]) > Mathf.Abs(localUp[vertical])) vertical = i;
                int x = (vertical + 1) % 3, z = (vertical + 2) % 3;
                Bounds bounds = mesh.bounds;
                Vector3 a = Vector3.zero, b = Vector3.zero, v = Vector3.zero;
                a[x] = bounds.size[x]; b[z] = bounds.size[z]; v[vertical] = bounds.size[vertical];
                Vector3 across = worldToPan * part.TransformVector(a);
                float width = across.magnitude, length = part.TransformVector(b).magnitude;
                float height = part.TransformVector(v).magnitude;
                if (Mathf.Min(width, length) < .05f || height <= .005f || height > Mathf.Min(width, length) * .36f) continue;

                // Dimensions of the inner wall of the supplied pan, relative to its mesh bounds.
                const float innerToOuterRim = .1396318f / .1407062f;
                const float floorToRim = .110f / .1396318f;
                const float innerToTotalDepth = .04982694f / .05088044f;
                _rimCenterLocal = transform.InverseTransformPoint(part.TransformPoint(bounds.center) + up * height * .5f);
                _innerWall = new TatinArt.PanProfile(width * .5f * innerToOuterRim, length * .5f * innerToOuterRim,
                    floorToRim, height * innerToTotalDepth, Mathf.Atan2(across.z, across.x), true);
                return;
            }

            Vector2 lip = _liquid != null ? _liquid.RimHalfSizeWorld : Vector2.one * _radius;
            float radius = Mathf.Max(.05f, Mathf.Min(lip.x, lip.y));
            _innerWall = new TatinArt.PanProfile(radius, radius, Mathf.Clamp(_radius / radius, .65f, 1f),
                Mathf.Max(.035f, _depth), 0f, false);
        }

        internal static float NearestRadius(Vector3 p)
        {
            float best = float.MaxValue, radius = .61f;
            foreach (Cookware cw in Cookware.All)
            {
                if (cw == null || !cw.TryGetComponent(out TatinPan pan) || !pan.isActiveAndEnabled) continue;
                float distance = (pan.Center - p).sqrMagnitude;
                if (distance < best) { best = distance; radius = pan.Radius; }
            }
            return radius;
        }

        internal static TatinPan AimedEdge(Ray ray, float reach, out Vector3 world)
        {
            world = default;
            TatinPan nearest = null;
            foreach (Cookware cw in Cookware.All)
            {
                if (cw == null || !cw.TryGetComponent(out TatinPan pan) || !pan.WantsTuck) continue;
                Vector3 normal = pan.Up;
                float across = Vector3.Dot(ray.direction, normal);
                if (Mathf.Abs(across) < .02f) continue;
                Vector3 center = pan.Center + normal * pan._innerWall.Top(.93f, pan._doughThickness.Value, .35f);
                float distance = Vector3.Dot(center - ray.origin, normal) / across;
                if (distance < .05f || distance >= reach) continue;
                Vector3 point = ray.GetPoint(distance);
                if (!pan.TryTuckSector(point, out _)) continue;
                reach = distance;
                world = point;
                nearest = pan;
            }
            return nearest;
        }

        private void ReadCaramel(out int normal, out int burnt)
        {
            TatinAssets a = TatinAssets.Get;
            normal = a != null ? TatinRules.Count(_pan, a.Caramel) : 0;
            burnt = a != null ? TatinRules.Count(_pan, a.BurntCaramel) : 0;
        }

        internal bool ServerCatchApple(FoodPiece fruit, out bool accepted)
        {
            accepted = false;
            if (!IsAppleSlice(fruit.ProductId)) return false;
            int slices = Mathf.Max(1, fruit.Count);
            if (AppleSpace(fruit.State) < slices || !fruit.ServerTryConsume()) return true;
            AddApples(slices);
            fruit.ServerStopWork();
            if (fruit.NetworkObject != null && fruit.NetworkObject.IsSpawned) fruit.NetworkObject.Despawn();
            return accepted = true;
        }

        internal bool ServerCatchApples(ushort product, FoodState state, int count, out int accepted)
        {
            accepted = 0;
            if (!IsAppleSlice(product)) return false;
            accepted = Mathf.Min(count, AppleSpace(state));
            if (accepted > 0) AddApples(accepted);
            return true;
        }

        private static bool IsAppleSlice(ushort product) => TatinAssets.Get?.Apple != null && product == TatinAssets.Get.Apple.Id;

        private int AppleSpace(FoodState state)
        {
            if (!IsServerInitialized || HasSheet || FoodStateInfo.IsSpoiled(state)) return 0;
            ReadCaramel(out int normal, out int burnt);
            return normal + burnt > 0 ? Mathf.Max(0, Mathf.CeilToInt(Target * 1.65f) - _apples.Value) : 0;
        }

        private void AddApples(int slices)
        {
            if (_cats.Value == 0) _cats.Value = TatinRules.Cats();
            for (int i = 0; i < slices; i++) _addedAt.Add(_stewTenths.Value);
            _apples.Value += slices;
            if (_heat != null) _heat.ServerCoolBy(slices * .22f, 20f);
        }

        internal string ServerLay(TatinDough sheet)
        {
            if (!_canCover) return "Сначала настрой этап раскатки и укладки.";
            ReadCaramel(out int normal, out int burnt);
            if (HasSheet) return "Тесто уже в сковороде.";
            if (normal + burnt <= 0 || _apples.Value < Mathf.CeilToInt(Target * .5f))
                return $"Сначала карамель и яблоки. Цель {Target} слайсов.";
            if (!sheet.ReadyToLay) return "Раскатай тесто катком примерно в круг размером со сковороду.";

            Quaternion toSheet = Quaternion.Inverse(Quaternion.Euler(0f, sheet.transform.eulerAngles.y, 0f)) * Frame;
            ulong profile = 0;
            byte tucked = 0;
            float total = 0f, smallest = float.MaxValue;
            for (int i = 0; i < TatinArt.RimSectors; i++)
            {
                float angle = TatinArt.RimAngle(i);
                Vector3 direction = toSheet * new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                float ratio = sheet.RadiusAt(Mathf.Atan2(direction.z, direction.x)) / _radius;
                total += ratio;
                smallest = Mathf.Min(ratio, smallest);
                int encoded = Mathf.Clamp(Mathf.RoundToInt(ratio * 100f), 1, 255);
                profile |= (ulong)encoded << (i * 8);
                if (encoded <= 102) tucked |= (byte)(1 << i);
            }
            float size = total / TatinArt.RimSectors;
            if (size < .87f || smallest < .71f)
                return $"Диаметр листа {size * 100f:0}% от сковороды. Раскатай шире там, где он короткий.";
            if (size > 1.38f)
                return $"Лист слишком большой для этой сковороды (Ø {size * 100f:0}%).";

            _doughThickness.Value = Mathf.Clamp(sheet.SheetThickness, .033f, _radius * .20f);
            int expectedDough = TatinRules.DoughForCats(Cats);
            _doughStars = (byte)Mathf.Min(sheet.Stars, TatinRules.Band(sheet.Portions, expectedDough));
            _tucks.Value = tucked;
            _rim.Value = profile;
            return null;
        }

        private bool TryTuckSector(Vector3 point, out int sector)
        {
            Vector3 local = Quaternion.Inverse(Frame) * (point - Center);
            float angle = Mathf.Atan2(local.z, local.x);
            sector = TatinArt.RimSector(angle);
            if ((_tucks.Value & (1 << sector)) != 0) return false;
            float radius = new Vector2(local.x, local.z).magnitude / _innerWall.InnerRadius(angle, 0f);
            return radius >= .83f && radius <= 1.10f;
        }

        internal void ServerTuck(Vector3 world)
        {
            if (IsServerInitialized && WantsTuck && TryTuckSector(world, out int sector))
                _tucks.Value = (byte)(_tucks.Value | (1 << sector));
        }

        private void Update()
        {
            if (IsServerInitialized) TickServer(Mathf.Min(Time.deltaTime, .10f));
            if (Application.isBatchMode || Time.time < _drawAt || !IsClientInitialized) return;
            _drawAt = Time.time + .16f;
            Draw();
        }

        private void TickServer(float dt)
        {
            if (_apples.Value == 0) return;
            ReadCaramel(out int normal, out int burnt);
            if (normal + burnt == 0) { ResetBatch(); return; }
            if (_heat == null) return;
            float temp = _heat.TemperatureC;
            if (!HasSheet)
            {
                if (temp >= 108f && _heat.FireC > 0f)
                    _stewSeconds += dt * (temp >= 193f ? 1.5f : 1f);
                _stewTenths.Value = Mathf.RoundToInt(_stewSeconds * 10f);
                int latest = _addedAt.Count > 0 ? _addedAt[_addedAt.Count - 1] : 0;
                _stew.Value = (byte)Mathf.Clamp(Mathf.RoundToInt((_stewTenths.Value - latest) /
                    (TatinRules.StewSeconds * .1f)), 0, 180);
            }
            if (!_canBake || !HasSheet || WantsTuck || (_lid != null && _lid.HasLid)) return;

            if (temp >= TatinRules.BakeMinC)
                _bakeSeconds += dt * (temp > TatinRules.BakeMaxC ? 1.25f : 1f);
            else if (temp >= 123f) _bakeSeconds += dt * .34f;
            if (temp >= TatinRules.BurnC) _overheat += dt;
            _bake.Value = (byte)(_overheat >= 8f ? 180 : Mathf.Min(180, Mathf.RoundToInt(_bakeSeconds / TatinRules.BakeSeconds * 100f)));
        }

        private void Grade(out FoodState state, out byte stars)
        {
            ReadCaramel(out int caramel, out int burnt);
            byte filling = TatinRules.Band(_apples.Value, Target);
            byte sauce = TatinRules.Band(caramel + burnt, CaramelTarget);
            stars = (byte)Mathf.Min(filling, sauce, _doughStars);
            if (stars == 0) { state = FoodState.Spoiled; return; }
            if (_bake.Value > 150) { state = FoodState.Burnt; stars = 0; return; }
            if (_bake.Value < 75)
            {
                state = FoodState.Undercooked;
                stars = (byte)(_bake.Value < 50 ? 0 : Mathf.Min(stars, 2));
            }
            else if (_bake.Value > 125) { state = FoodState.Overcooked; stars = (byte)Mathf.Min(stars, 3); }
            else { state = FoodState.Baked; }
            float oldestStew = _stewTenths.Value / (TatinRules.StewSeconds * .1f);
            if (_stew.Value < 75 || oldestStew > 125) stars = (byte)Mathf.Min(stars, _stew.Value < 50 || oldestStew > 150 ? 2 : 3);
            if (burnt > 0) stars = (byte)Mathf.Min(stars, 1);
        }

        internal static bool ServerPawUse(PlayerHand hand, Ray ray, float reach, RaycastHit solid)
        {
            if (solid.collider != null && solid.collider.GetComponentInParent<TatinPan>() is TatinPan hit && hit.CanTake)
                return hit.ServerTakeTart(hand);

            float limit = solid.collider != null ? solid.distance : reach;
            TatinPan nearest = null;
            foreach (Cookware vessel in Cookware.All)
            {
                if (vessel == null || !vessel.TryGetComponent(out TatinPan pan) || !pan.CanTake) continue;
                float down = Vector3.Dot(ray.direction, pan.Up);
                if (Mathf.Abs(down) < .02f) continue;
                Vector3 top = pan.Center + pan.Up * pan._innerWall.Top(0f, pan._doughThickness.Value, 0f);
                float distance = Vector3.Dot(top - ray.origin, pan.Up) / down;
                if (distance < .05f || distance >= limit) continue;
                Vector3 at = Quaternion.Inverse(pan.Frame) * (ray.GetPoint(distance) - pan.Center);
                if (new Vector2(at.x, at.z).magnitude > pan._innerWall.InnerRadius(Mathf.Atan2(at.z, at.x), 0f)) continue;
                limit = distance;
                nearest = pan;
            }
            return nearest != null && nearest.ServerTakeTart(hand);
        }

        private bool ServerTakeTart(PlayerHand hand)
        {
            TatinAssets assets = TatinAssets.Get;
            if (!IsServerInitialized || !CanTake || hand == null || hand.HasItem || assets?.TartPrefab == null ||
                assets.Portion == null || assets.PortionPrefab == null || InstanceFinder.ServerManager == null) return false;

            Grade(out FoodState state, out byte stars);
            Quaternion upright = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
            var tart = Instantiate(assets.TartPrefab, Center + Up * .10f, upright);
            float radius = Mathf.Min(_innerWall.InnerRadius(0f, 0f), _innerWall.InnerRadius(Mathf.PI * .5f, 0f)) * .97f;
            float body = _doughThickness.Value + .20f * TatinArt.FillingHeight(Target, _apples.Value, _radius);
            tart.Preset(Cats, _apples.Value, state, stars, radius, body, _bake.Value);
            InstanceFinder.ServerManager.Spawn(tart.gameObject);
            if (!hand.ServerTryHold(tart))
            {
                tart.NetworkObject.Despawn();
                return false;
            }

            ReadCaramel(out int normal, out int burnt);
            if (normal > 0) _pan.ServerTake(assets.Caramel.Id, normal);
            if (burnt > 0) _pan.ServerTake(assets.BurntCaramel.Id, burnt);
            ResetBatch();
            return true;
        }

        private int CaramelTarget => Mathf.Max(1, Mathf.RoundToInt(Cats * .5f));

        private void ResetBatch()
        {
            _apples.Value = _cats.Value = 0;
            _stew.Value = _bake.Value = _tucks.Value = 0;
            _stewTenths.Value = 0;
            _addedAt.Clear();
            _rim.Value = 0;
            _doughThickness.Value = _stewSeconds = _bakeSeconds = _overheat = 0;
            _doughStars = 0;
        }

        internal string Hint()
        {
            ReadCaramel(out int caramel, out int burnt);
            if (caramel + burnt == 0 && !HasFilling) return null;
            if (!HasSheet)
            {
                string layer = _apples.Value == 0 ? "Добавь яблочные слайсы, они сложатся веером." :
                    _stew.Value < 75 ? $"Тушение {_stew.Value}%" :
                    _stewTenths.Value > TatinRules.StewSeconds * 12.5f ? "Часть яблок перетушена · накрой тестом" : "Начинка готова · накрой тестом";
                return $"<b>Тарт Татен · яблоки {_apples.Value}/{Target}</b>\n{layer}" +
                    $"\nКарамель для тарта · {caramel + burnt}/{CaramelTarget} порц." +
                    (burnt > 0 ? "\nКарамель сгорела · не выше 1★" : "");
            }
            if (WantsTuck)
            {
                int remaining = 0;
                for (int i = 0; i < TatinArt.RimSectors; i++)
                    if ((_tucks.Value & (1 << i)) == 0) remaining++;
                return $"Тарт Татен · выступающих участков {remaining}\nЛКМ пустой лопатой или мастерком по краю теста";
            }
            if (!_canBake) return "Тарт Татен · включи этап 5 «Выпечка в открытой сковороде».";
            if (_heat == null) return "Тарт Татен · у сковороды нет CookwareHeat.";
            if (_lid != null && _lid.HasLid) return "Тарт Татен · сними крышку, чтобы продолжить выпечку.";
            string stage = _bake.Value > 150 ? "сгорел" : _bake.Value > 125 ? "перепёкся" :
                _bake.Value >= 75 ? "пропёкся" : "сырой";
            string instruction = CanTake ? "ЛКМ пустой лапой снять тарт · ЛКМ поставить яблоками вверх." :
                _bake.Value >= 75 ? "Для снятия и нарезки примени этап 6." :
                _heat.TemperatureC < 123f ? $"Нагрей до {TatinRules.BakeMinC:0}–{TatinRules.BakeMaxC:0} °C." :
                $"Пеки без крышки при {TatinRules.BakeMinC:0}–{TatinRules.BakeMaxC:0} °C.";
            string warning = TatinRules.Band(caramel + burnt, CaramelTarget) == 0 ?
                $"\nКарамель вне допуска · {caramel + burnt}/{CaramelTarget} порц." : "";
            return $"Тарт Татен · {stage} · выпечка {_bake.Value}%\n{instruction}{warning}";
        }

        private void Draw()
        {
            TatinAssets a = TatinAssets.Get;
            if (a == null) return;
            if (_visuals == null)
            {
                if (!HasFilling && !HasSheet) return;
                _visuals = new GameObject("Tatin visuals") { hideFlags = HideFlags.DontSave }.transform;
                _visuals.SetParent(transform, false);
            }
            Vector3 fillingBase = FillingBase;
            _visuals.SetPositionAndRotation(fillingBase, Frame);
            float rimAboveBase = Vector3.Dot(Center - fillingBase, Up);
            if (_crust != null) _crust.transform.localPosition = Vector3.up * rimAboveBase;
            Vector3 scale = transform.lossyScale;
            _visuals.localScale = new Vector3(1f / Mathf.Max(.001f, Mathf.Abs(scale.x)),
                1f / Mathf.Max(.001f, Mathf.Abs(scale.y)), 1f / Mathf.Max(.001f, Mathf.Abs(scale.z)));
            if (_appleFan == null && HasFilling && a.AppleFan != null && a.Slices != null && a.Slices.Length > 2)
                _appleFan = new TatinAppleFan(a, _visuals);
            _appleFan?.Refresh(_apples.Value, Target, _radius, _stewTenths.Value, _addedAt);

            int sig = System.HashCode.Combine(_apples.Value, _cats.Value, _bake.Value, _tucks.Value, _rim.Value, _doughThickness.Value);
            if (sig == _drawnSignature) return;
            _drawnSignature = sig;

            if (HasSheet && a.Pastry != null)
            {
                if (_crust == null)
                {
                    _crustMesh = TatinArt.MakeMesh("Tatin crust");
                    _crust = NewVisual("Tatin crust", _crustMesh, a.Pastry);
                }
                _crust.SetActive(true);
                _crust.transform.localPosition = Vector3.up * rimAboveBase;
                TatinArt.PanCrust(_crustMesh, _innerWall, _doughThickness.Value,
                    Mathf.Clamp01(_bake.Value / 145f), _rim.Value, _tucks.Value, _sheetBuffers);
            }
            else if (_crust != null) _crust.SetActive(false);

        }

        private GameObject NewVisual(string title, Mesh mesh, Material material)
        {
            var obj = new GameObject(title) { hideFlags = HideFlags.DontSave };
            obj.transform.SetParent(_visuals, false);
            obj.AddComponent<MeshFilter>().sharedMesh = mesh;
            obj.AddComponent<MeshRenderer>().sharedMaterial = material;
            return obj;
        }

        private void OnDestroy()
        {
            _appleFan?.Destroy();
            if (_crustMesh != null) SafeDestroy.Kill(_crustMesh);
            if (_visuals != null) SafeDestroy.Kill(_visuals.gameObject);
        }
    }
}
