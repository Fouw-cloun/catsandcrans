using FishNet.Component.Transforming;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Cookware), typeof(CookwareHeat), typeof(PotLidSocket))]
    public sealed class PlovPot : NetworkBehaviour
    {
        internal enum Stage : byte { Fry, Broth, Rice, Evaporate, Holes, Steam, Done, Failed }

        private const float MeatSeconds = 13f;
        private const float VegetableSeconds = 9f;
        private const float BrothSeconds = 34f;
        private const float SteamSeconds = 48f;
        private const int TargetHoles = 3;
        internal const int FatPerLobe = 6;
        internal const int FatPerSlice = 2;
        private const int FatPerOil = 2;
        private const float RecipeTolerance = .25f;
        private const float SlopTolerance = .50f;
        [SerializeField, HideInInspector] private CookwareDock _startingDock;
        [SerializeField, HideInInspector] private MeshRenderer _bowl;
        private readonly SyncVar<byte> _stage = new();
        private readonly SyncVar<string> _hint = new("");
        internal readonly SyncList<Vector2> Holes = new();
        internal readonly SyncVar<Vector2> BladePoint = new();
        internal readonly SyncVar<byte> FlipNumber = new();
        internal readonly SyncVar<byte> Browning = new();
        internal readonly SyncVar<byte> FatMelt = new();
        private Cookware _vessel;
        private CookwareHeat _heat;
        private PotLidSocket _lid;
        private Rigidbody _body;
        private CookwareLiquidVisual _bowlInterior;
        private BoxCollider[] _reachColliders;
        private readonly Collider[] _vegetableHits = new Collider[64];
        private float _vegetableScanAt;
        private float _fatWork, _meatWork, _vegetableWork, _brothWork, _evaporation, _steamWork, _burn, _lastStroke, _acc;
        private float _slopWork;
        private string _slopReason;
        private int _batchMeat, _lastMeat, _lastVegetables, _waterMark;
        private int _fatRemainder;
        private bool _coldStart;
        private bool _releasedStartingDock;

        internal Cookware Vessel => _vessel;
        internal Stage Current => (Stage)_stage.Value;
        internal bool Closed => _lid != null && _lid.HasLid;
        internal bool CanStir => !Closed && (Current is Stage.Rice or Stage.Evaporate
            ? RiceCount > 0
            : Current == Stage.Fry && RiceCount == 0 && PlovKitchenAssets.Get is PlovKitchenAssets a &&
              Meat(a) + a.OnionIn(_vessel) + Count(a.Carrot) + Count(a.Fat) > 0);
        internal bool CanPoke => Current == Stage.Holes && !Closed;
        internal bool CanScoopDish => Current == Stage.Done && !Closed;
        internal bool IsCookingBatch => Current is Stage.Broth or Stage.Rice or Stage.Evaporate or Stage.Holes or Stage.Steam ||
            Current == Stage.Fry && _meatWork > 0f;
        internal string Hint => _hint.Value;
        internal int RiceCount => PlovKitchenAssets.Get is PlovKitchenAssets a ? Count(a.Rice) + Count(a.CleanRice) : 0;
        internal int Count(ProductDef product) => PlovKitchenAssets.Count(_vessel, product);
        internal int Meat(PlovKitchenAssets a) => Count(a.Beef) + Count(a.BeefStrips);
        internal float Temperature => _heat.TemperatureC;

        internal int DryFryingFat()
        {
            if (!isActiveAndEnabled || (Current != Stage.Fry && Current != Stage.Broth) ||
                PlovKitchenAssets.Get is not PlovKitchenAssets a || Count(a.Water) > 0) return -1;
            return Count(a.Oil) + Count(a.Butter);
        }

        internal Vector4 BrothStyle()
        {
            PlovKitchenAssets a = PlovKitchenAssets.Get;
            if (!isActiveAndEnabled || a == null || Current is Stage.Done or Stage.Failed) return Vector4.zero;
            int water = Count(a.Water);
            if (water == 0 || Meat(a) + Count(a.Carrot) + a.OnionIn(_vessel) == 0) return Vector4.zero;
            float concentration = 5f / Mathf.Max(5, water);
            return new Vector4(1f, Mathf.Clamp01(Count(a.Zira) * .6f * concentration),
                Mathf.Clamp01(Count(a.Barberry) * .46f * concentration),
                Mathf.Clamp01((Count(a.Oil) + Count(a.Butter)) * .24f * concentration));
        }

        internal bool ReadFat(ushort product, out int whole, out int sliced)
        {
            whole = sliced = 0;
            bool lastSliced = false;
            for (int i = 0; i < _vessel.ViewCount; i++)
            {
                BagView view = _vessel.GetView(i);
                if (view.Product != product || view.Count <= 0) continue;
                lastSliced = view.State == FoodState.Pieces;
                if (lastSliced) sliced += view.Count;
                else whole += view.Count;
            }
            return lastSliced;
        }

        private void Awake()
        {
            _vessel = GetComponent<Cookware>();
            _heat = GetComponent<CookwareHeat>();
            _lid = GetComponent<PotLidSocket>();
            _body = GetComponent<Rigidbody>();
            _bowlInterior = GetComponentInChildren<CookwareLiquidVisual>(true);
            _reachColliders = GetComponentsInChildren<BoxCollider>(true);
            if (_bowl == null)
                foreach (MeshRenderer renderer in GetComponentsInChildren<MeshRenderer>(true))
                    if (renderer.TryGetComponent(out MeshFilter mesh) && mesh.sharedMesh != null &&
                        (renderer.name == "Чаша казана" ||
                         string.Equals(renderer.name, "cauldron", System.StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(mesh.sharedMesh.name, "cauldron", System.StringComparison.OrdinalIgnoreCase)))
                    {
                        _bowl = renderer;
                        break;
                    }
            int cookwareLayer = LayerMask.NameToLayer("Cookware");
            if (cookwareLayer < 0) return;
            Transform solids = transform.Find("AutoColliders");
            if (solids != null)
                foreach (Collider collider in solids.GetComponentsInChildren<Collider>(true))
                    if (collider.gameObject.layer == 0 || collider.gameObject.layer == 2)
                        collider.gameObject.layer = cookwareLayer;
        }

        internal MeshRenderer Bowl => _bowl;

        internal bool CanSeatBowl(Rigidbody body, out string reason)
        {
            reason = null;
            if (body == null || NetworkObject == null || NetworkObject.gameObject != gameObject ||
                !TryGetComponent(out NetworkTransform sync) || !sync.enabled)
                reason = "на корне казана нужны Rigidbody, NetworkObject и включённый NetworkTransform";
            else if (_bowl == null)
                reason = "физическое тело казана не связано с видимой чашей. Выдели чашу и запусти «Плов → 2а»";
            else
            {
                if (!_bowl.enabled || !_bowl.gameObject.activeInHierarchy || !_bowl.transform.IsChildOf(transform))
                    reason = $"меш чаши «{_bowl.name}» выключен или находится вне корня казана";
                else if (_bowl.isPartOfStaticBatch)
                    reason = $"чаша «{_bowl.name}» в статическом батче. Пересобери казан через «Плов → 2а»";
                else
                    for (Transform part = _bowl.transform; part != transform; part = part.parent)
                        if (part.TryGetComponent<Rigidbody>(out _) || part.TryGetComponent<NetworkTransform>(out _) ||
                            part.TryGetComponent<NetworkObject>(out _))
                        {
                            reason = $"у дочернего объекта «{part.name}» свой Rigidbody или сетевой контроллер";
                            break;
                        }
            }
            return reason == null;
        }

        internal bool CanReachBody(Vector3 origin, float reach)
        {
            if (_body == null || !_body.detectCollisions) return false;
            float limit = reach * reach;
            foreach (BoxCollider collider in _reachColliders)
                if (collider != null && collider.enabled && collider.gameObject.activeInHierarchy &&
                    !collider.isTrigger && collider.attachedRigidbody == _body &&
                    collider.bounds.SqrDistance(origin) <= limit &&
                    (collider.ClosestPoint(origin) - origin).sqrMagnitude <= limit) return true;
            return false;
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            _releasedStartingDock = false;
            if (_startingDock != null && TryGetComponent(out Rigidbody body) && body.isKinematic)
            {
                body.isKinematic = false;
                body.useGravity = true;
            }
        }

        internal bool IsSeatedAt(CookwareDock dock)
        {
            if (dock == null || !TryGetComponent(out Rigidbody body)) return false;
            if (dock.HasCraneClaim(body)) return true;
            if (_releasedStartingDock || dock != _startingDock || !body.isKinematic) return false;
            dock.GetPlacementPose(_vessel, out Vector3 position, out _);
            return (body.position - position).sqrMagnitude < .36f;
        }

        internal CookwareDock FindSeatedDock()
        {
            if (!TryGetComponent(out Rigidbody body)) return null;
            foreach (CookwareDock dock in FindObjectsByType<CookwareDock>(FindObjectsSortMode.None))
                if (dock.gameObject.scene == gameObject.scene && dock.HasCraneClaim(body)) return dock;
            return IsSeatedAt(_startingDock) ? _startingDock : null;
        }

        private void ReleaseFireDock(Rigidbody body, CookwareDock dock)
        {
            if (dock != null) dock.ReleaseForPickup(_vessel, body);
            _releasedStartingDock = true;
        }

        public bool TryRemoveFromFire(out string message, float clearance = 0f)
        {
            if (!IsServerInitialized || !TryGetComponent(out Rigidbody body))
            {
                message = "Снять казан с костра можно на запущенном хосте.";
                return false;
            }
            var pickup = GetComponent<InteractableItem>();
            if (pickup != null && (pickup.ServerHolder != null || pickup.IsHeldNet))
            {
                message = "Казан уже в руках.";
                return false;
            }
            CookwareDock dock = FindSeatedDock();
            if (dock == null)
            {
                message = "Казан уже снят с костра.";
                return false;
            }

            PhysicsStability.MeasureItem(this, out _, out float radius, out _);
            float distance = Mathf.Max(dock.MagnetRadius + .6f, radius * 2.15f, clearance);
            Vector3 side = Vector3.ProjectOnPlane(dock.transform.right, Vector3.up).normalized;
            if (side.sqrMagnitude < .01f) side = Vector3.right;
            Vector3 position = CookwareDock.FindParkingSpot(_vessel, dock.transform.position, side, distance);
            Vector3 from = _bowl != null ? _bowl.bounds.center : body.position;
            ReleaseFireDock(body, dock);
            if (NetworkObject.Owner.IsValid) NetworkObject.RemoveOwnership();
            body.isKinematic = false;
            body.useGravity = true;
            body.position = position;
            transform.position = position;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.WakeUp();
            Physics.SyncTransforms();
            PublishReleasePose();
            Vector3 to = _bowl != null ? _bowl.bounds.center : body.position;
            message = $"Казан снят с {dock.name} · «{name}» #{_vessel.GetInstanceID()} · " +
                      $"{(_bowl != null ? _bowl.name : "корень")} {from:F2} → {to:F2}.";
            return true;
        }

        internal void PublishReleasePose()
        {
            if (TryGetComponent(out ItemBodyGuard guard)) guard.ServerRememberReleasePose();
            if (TryGetComponent(out NetworkTransform sync)) sync.Teleport();
        }

        public bool TryPlaceOnFire(CookwareDock dock, bool closeLid, out string message)
        {
            if (!IsServerInitialized)
            {
                message = "Казан ещё не запущен на сервере. Для расстановки сцены выйди из Play Mode.";
                return false;
            }
            if (dock == null || !dock.isActiveAndEnabled)
            {
                message = "Подставка костра выключена или отсутствует.";
                return false;
            }
            if (dock.HasOtherClaim(_vessel) || BakeOven.SeatedAt(dock.transform.position))
            {
                message = "Подставка занята. Сними с неё другую посуду.";
                return false;
            }
            var pickup = GetComponent<InteractableItem>();
            if (pickup != null && (pickup.ServerHolder != null || pickup.IsHeldNet))
            {
                message = "Казан в руках. Положи его и нажми кнопку снова.";
                return false;
            }
            PotLidItem lid = _lid.AssignedLid;
            bool needsLid = closeLid && !_lid.HasLid;
            if (TryGetComponent(out Rigidbody body))
                foreach (CookwareDock previous in FindObjectsByType<CookwareDock>(FindObjectsSortMode.None))
                    if (previous != dock && previous.HasCraneClaim(body)) previous.ReleaseForCrane(body);
            if (!dock.ServerPlace(_vessel, out string failure, reportPlacement: true))
            {
                message = failure;
                return false;
            }
            if (needsLid)
            {
                if (lid == null || !lid.IsSpawned || lid.IsAttached || lid.IsHeldNet)
                {
                    message = "Казан на костре. Его крышка сейчас недоступна.";
                    return true;
                }
                if (!_lid.ServerAttach(lid))
                {
                    message = "Казан на костре. Крышку не удалось закрепить.";
                    return false;
                }
                _lid.GetLidPose(lid, out Vector3 position, out Quaternion rotation);
                lid.transform.SetPositionAndRotation(position, rotation);
            }
            message = closeLid ? "Казан на костре под крышкой." : "Казан на костре.";
            return true;
        }

        private void Update()
        {
            if (!IsServerInitialized || PlovKitchenAssets.Get is not PlovKitchenAssets a) return;
            _acc += Time.deltaTime;
            if (_acc < .10f) return;
            float dt = Mathf.Min(.25f, _acc);
            _acc = 0f;
            if (_vessel == null || _vessel.Def == null || _heat == null)
            {
                _hint.Value = "Казан не настроен · проверь Cookware, Def и нагрев.";
                return;
            }
            RecoverVegetables(a);
            if (_vessel.IsEmpty)
            {
                if (Current != Stage.Fry || _meatWork > 0f || _lastMeat > 0 || _fatWork > 0f || _fatRemainder > 0)
                    ResetBatch();
                _hint.Value = "Плов · поднеси казан к свободной подставке и поставь на ЛКМ. Нарежь курдюк и вытопи жир.";
                return;
            }
            if (Current == Stage.Done)
            {
                if (Count(a.Plov) == 0) ResetBatch();
                else _hint.Value = Closed ? "Плов готов · сними крышку." :
                    $"Плов готов · {Count(a.Plov) / PlovKitchenAssets.PlatePortions} тарелок.\nЛКМ лопатой набрать порцию · ПКМ по чистой тарелке.";
                return;
            }
            if (Current == Stage.Failed)
            {
                _hint.Value = SlopHint();
                return;
            }

            int meat = Meat(a), fat = Count(a.Fat), oil = Count(a.Oil), butter = Count(a.Butter);
            int onion = a.OnionIn(_vessel), carrot = Count(a.Carrot), water = Count(a.Water), rice = RiceCount;
            int garlic = Count(a.Garlic), zira = Count(a.Zira), berries = Count(a.Barberry), salt = Count(a.Salt);
            float temperature = _heat.TemperatureC;
            string Title(int renderedOil) => $"Плов · казан {temperature:0} °C · вытопленный жир {renderedOil}\n" +
                $"Мясо {meat} · морковь {carrot} · лук {onion} · рис {rice} · вода {water}";
            bool foreign = _vessel.TotalCount != meat + fat + oil + butter + onion + carrot + water + rice + garlic + zira + berries + salt ||
                _vessel.HasLoosePieces;
            if (foreign)
            {
                _slopWork = 0f;
                _slopReason = null;
                _hint.Value = Title(oil) + "\nПроверь, что упало в казан. Готовка приостановлена, пока в нём примесь.";
                return;
            }
            // A ladle can remove the base even after the holes have been made.
            if (Current is Stage.Holes or Stage.Steam)
            {
                bool shortRice = rice < Mathf.Max(4, DoseLow(RiceTarget(meat)));
                if (meat < 4 || shortRice || water > Mathf.Max(2, rice / 5) + 2)
                {
                    Holes.Clear();
                    _steamWork = _evaporation = 0f;
                    _stage.Value = (byte)(meat < 4 || shortRice ? Stage.Rice : Stage.Evaporate);
                    _hint.Value = Title(oil) + "\nСостав изменился · сними крышку и проверь мясо, рис и воду.";
                    return;
                }
            }
            string mistake = FindMistake(meat, rice, water, salt, zira, temperature);
            if (mistake != null)
            {
                if (_slopReason != mistake)
                {
                    _slopWork = 0f;
                    _slopReason = mistake;
                }
                if (temperature >= 89f || Time.time - _lastStroke < .24f)
                    _slopWork += dt;
                else
                    _slopWork = 0f;
                _hint.Value = Title(oil) + $"\n{mistake} · до бурды {Mathf.Clamp01(_slopWork / CookRecipeBook.SlopSeconds):P0}.";
                if (_slopWork >= CookRecipeBook.SlopSeconds) MakeSlop(mistake);
                return;
            }
            _slopWork = 0f;
            _slopReason = null;
            oil += RenderFat(a, fat, temperature, dt);
            string next;
            switch (Current)
            {
                case Stage.Fry:
                    next = Fry(dt, temperature, meat, Count(a.Fat), oil + butter, onion, carrot, water, rice);
                    break;
                case Stage.Broth:
                    next = Simmer(dt, temperature, meat, water, zira, salt, rice);
                    break;
                case Stage.Rice:
                    next = AddRice(meat, rice, water);
                    break;
                case Stage.Evaporate:
                    next = Evaporate(a, dt, temperature, water, rice);
                    break;
                case Stage.Holes:
                    next = HoleStep(water);
                    break;
                default:
                    next = Steam(a, dt, temperature, meat, rice, carrot, garlic, salt, zira);
                    break;
            }
            _hint.Value = Title(oil) + "\n" + next;
        }

        private void RecoverVegetables(PlovKitchenAssets ingredients)
        {
            if (Time.time < _vegetableScanAt || Closed || Current is Stage.Done or Stage.Failed ||
                _body == null || !_body.detectCollisions || _bowlInterior == null || !_bowlInterior.isActiveAndEnabled)
                return;
            _vegetableScanAt = Time.time + .18f;
            if (TryGetComponent(out InteractableItem holder) && (holder.ServerHolder != null || holder.IsHeldNet))
                return;

            Transform axis = _bowlInterior.transform;
            if (Vector3.Dot(axis.up, Vector3.up) < .94f) return;
            float height = _bowlInterior.RimHeightWorld;
            float radius = _bowlInterior.RadiusAtRimWorld * 1.16f;
            int hits = Physics.OverlapBoxNonAlloc(axis.position + axis.up * (.5f * height),
                new Vector3(radius, .5f * height, radius), _vegetableHits, axis.rotation, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits; i++)
            {
                Collider contact = _vegetableHits[i];
                if (contact == null || contact.attachedRigidbody == null || contact.attachedRigidbody == _body ||
                    contact.attachedRigidbody.linearVelocity.sqrMagnitude > 4f) continue;
                FoodPiece piece = contact.GetComponentInParent<FoodPiece>();
                if (piece == null || !piece.IsSpawned || piece.IsConsumed || piece.IsHeld ||
                    (piece.ProductId != ingredients.Carrot.Id && !ingredients.IsOnion(piece.Def))) continue;
                if (_bowlInterior.ContainsKazanVegetable(contact.bounds.center)) _vessel.ServerPut(piece);
            }
        }

        private string Fry(float dt, float temperature, int meat, int rawFat, int fat, int onion, int carrot, int water, int rice)
        {
            if (Closed) return "Сними крышку для обжарки.";
            if (rice > 0) return "Сначала зирвак. Вынь рис лопатой и отложи.";
            if (fat < 2)
                return rawFat > 0
                    ? $"Дай курдюку вытопиться · жир {fat}/2 порц. Курдюка осталось {rawFat} порц."
                    : $"Добавь курдюк или сливочное масло · жир {fat}/2 порц.";
            if (meat < 4) return $"Доведи казан до 118 °C, затем добавь говядину кусочками · мясо {meat}/4 порц.";

            int vegetables = onion + carrot;
            if (meat > _lastMeat && _lastMeat > 0) _meatWork *= _lastMeat / (float)meat;
            if (vegetables > _lastVegetables && _lastVegetables > 0)
                _vegetableWork *= _lastVegetables / (float)vegetables;
            if (_lastMeat == 0)
            {
                _coldStart = temperature < 118f || water > 0;
                _lastStroke = Time.time;
            }
            _lastMeat = meat;
            _lastVegetables = vegetables;

            float target = water > 0 ? 88f : 118f;
            if (temperature < target) return $"Разогрей казан до {target:0} °C.";
            float sinceStroke = Time.time - _lastStroke;
            bool moving = sinceStroke < 2.6f;
            float heatWork = moving ? 1f : .20f;
            if (water > 0) heatWork *= .70f;
            if (sinceStroke > 5f && water == 0) _burn += dt * (temperature > 175f ? 1.25f : .65f);
            _meatWork = Mathf.Min(MeatSeconds, _meatWork + dt * heatWork);
            Browning.Value = (byte)Mathf.RoundToInt(_meatWork * 255f / MeatSeconds);
            if (vegetables > 0 && _meatWork > MeatSeconds * .40f)
                _vegetableWork = Mathf.Min(VegetableSeconds, _vegetableWork + dt * heatWork);
            if (_meatWork < MeatSeconds)
                return $"Обжарь мясо · {_meatWork / MeatSeconds:P0}. ЛКМ удерживать, води лопатой по дну."
                    + (sinceStroke > 5f ? "\nКуски начинают прихватываться." : "");
            if (onion < 2 || carrot < 4)
                return $"Добавь нарезанный лук {onion}/2 и морковь кружками {carrot}/4 порц. Чеснок понадобится позже.";
            if (_vegetableWork < VegetableSeconds)
                return $"Обжарь овощи · {_vegetableWork / VegetableSeconds:P0}. Переворачивай лопатой.";
            _stage.Value = (byte)Stage.Broth;
            return "Овощи обжарены · добавь зиру, соль, барбарис и воду.";
        }

        private string Simmer(float dt, float temperature, int meat, int water, int zira, int salt, int rice)
        {
            if (rice > 0) return "Сначала протоми зирвак. Временно вынь рис лопатой.";
            if (meat < 4) return "В зирваке мало мяса.";
            if (zira == 0 || salt == 0) return "Добавь зиру и соль. Барбарис можно бросить ягодами.";
            int brothWater = BrothWater(meat);
            if (water < DoseLow(brothWater))
                return $"Долей воду для зирвака · {water} порц. · норма {DoseBand(brothWater)}.";
            if (temperature >= 89f) _brothWork += dt;
            if (_brothWork < BrothSeconds) return $"Томи зирвак · {_brothWork:0}/{BrothSeconds:0} с.";

            _batchMeat = meat;
            _vessel.ServerTake(PlovKitchenAssets.Get.Water.Id, Mathf.Max(0, water - Mathf.CeilToInt(meat * .26f)));
            _stage.Value = (byte)Stage.Rice;
            return "Зирвак готов · разложи рис сверху и положи целый чеснок.";
        }

        private string AddRice(int meat, int rice, int water)
        {
            if (Closed) return "Сними крышку, чтобы выложить рис.";
            if (meat < 4) return "В зирваке мало мяса · верни говядину в казан.";
            int target = RiceTarget(meat);
            if (rice < Mathf.Max(4, DoseLow(target)))
                return $"Рис поверх зирвака · {rice} порц. · норма {Mathf.Max(4, DoseLow(target))}–{DoseHigh(target)}. Не мешай.";
            _waterMark = RiceWater(rice);
            if (water < DoseLow(_waterMark)) return $"Долей воду по стенке · {water} порц. · норма {DoseBand(_waterMark)}. Не мешай.";
            _stage.Value = (byte)Stage.Evaporate;
            return "Выпари воду с открытой крышкой. Слой риса оставь сверху.";
        }

        private string Evaporate(PlovKitchenAssets a, float dt, float temperature, int water, int rice)
        {
            _waterMark = RiceWater(rice);
            if (Meat(a) < 4 || rice < Mathf.Max(4, DoseLow(RiceTarget(Meat(a)))))
            {
                _stage.Value = (byte)Stage.Rice;
                return "Проверь количество мяса и риса.";
            }
            if (Closed) return "Сними крышку, чтобы выпарить воду.";
            if (temperature < 92f) return "Дай воде закипеть. Рис оставь сверху.";
            int finishWater = Mathf.Max(2, rice / 5);
            if (water > finishWater)
            {
                _evaporation += dt * Mathf.Clamp(_waterMark / 17f, .7f, 3f);
                int evaporated = Mathf.FloorToInt(_evaporation);
                if (evaporated > 0)
                {
                    _evaporation -= evaporated;
                    _vessel.ServerTake(a.Water.Id, Mathf.Min(evaporated, water - finishWater));
                }
                return $"Выпари воду с открытым казаном · осталось {water} порц.";
            }
            _stage.Value = (byte)Stage.Holes;
            return "На рисе нужна вентиляция · ЛКМ кончиком лопаты, три отверстия.";
        }

        private string HoleStep(int water)
        {
            int limit = Mathf.Max(2, RiceCount / 5);
            if (water > limit + 2)
            {
                Holes.Clear();
                _stage.Value = (byte)Stage.Evaporate;
                return "Появилась лишняя вода. Сними крышку и выпари её.";
            }
            if (Holes.Count < TargetHoles)
                return Closed ? "Сними крышку для проколов." : $"ЛКМ лопатой по разным точкам · отверстия {Holes.Count}/{TargetHoles}.";
            if (!Closed) return "Три отверстия готовы · накрой казан и убавь огонь.";
            _stage.Value = (byte)Stage.Steam;
            return "Томи под крышкой на умеренном жаре.";
        }

        private string Steam(PlovKitchenAssets a, float dt, float temperature, int meat,
            int rice, int carrots, int garlic, int salt, int zira)
        {
            if (!Closed) return $"Прикрой казан · томление {_steamWork:0}/{SteamSeconds:0} с.";
            if (temperature > 125f || _heat.FireC > 208f)
            {
                _burn += dt * .65f;
                return "Жар слишком сильный. Убавь огонь или сдвинь казан с костра.";
            }
            if (temperature < 74f) return "Казан остыл. Нужен слабый огонь.";
            _steamWork += dt;
            if (_steamWork < SteamSeconds) return $"Плов доходит под крышкой · {_steamWork:0}/{SteamSeconds:0} с.";

            int cleanRice = Count(a.CleanRice);
            int plates = Mathf.Min(meat, rice);
            if (plates <= 0) { ResetBatch(); return "Для плова нужны рис и мясо."; }
            int stars = 5;
            if (rice - cleanRice > Mathf.Max(1, rice / 4)) stars -= 2;
            else if (cleanRice < rice) stars--;
            if (_coldStart) stars--;
            if (carrots < Mathf.Max(4, DoseLow(Mathf.CeilToInt(meat * .66f))) || garlic == 0 ||
                salt > DoseHigh(SaltTarget(meat)) || zira > DoseHigh(ZiraTarget(meat)) ||
                rice > DoseHigh(RiceTarget(meat))) stars--;
            if (_burn >= 4f) stars -= Mathf.Clamp(Mathf.FloorToInt(_burn / 4f), 1, 3);
            int servings = Mathf.Min(plates, _vessel.Capacity / PlovKitchenAssets.PlatePortions);
            if (!_vessel.ServerReplaceContents(a.Plov, FoodState.Boiled, servings * PlovKitchenAssets.PlatePortions,
                    (byte)(Mathf.Max(1, stars) * 51)))
                return "Проверь вместимость казана и продукт «Плов в казане».";
            _stage.Value = (byte)Stage.Done;
            return "Плов готов · сними крышку и раскладывай по тарелкам.";
        }

        internal void ServerStir(Vector2 point, float distance)
        {
            if (!IsServerInitialized || !CanStir || distance < .025f) return;
            _lastStroke = Time.time;
            BladePoint.Value = point;
            unchecked { FlipNumber.Value++; }
            _vessel.ServerAgitate(.42f);
        }

        private int RiceTarget(int meat) => Mathf.Max(4, _batchMeat > 0 ? _batchMeat : meat);
        private static int BrothWater(int meat) => Mathf.Max(5, Mathf.CeilToInt(meat * .66f));
        private static int RiceWater(int rice) => Mathf.Max(5, Mathf.CeilToInt(rice * .95f));
        private static int SaltTarget(int meat) => Mathf.Max(1, Mathf.CeilToInt(meat / 6f));
        private static int ZiraTarget(int meat) => Mathf.Max(1, Mathf.CeilToInt(meat / 12f));
        private static int DoseLow(int target) => Mathf.Max(1, target - Mathf.Max(1, Mathf.FloorToInt(target * RecipeTolerance)));
        private static int DoseHigh(int target) => target + Mathf.Max(1, Mathf.FloorToInt(target * RecipeTolerance));
        private static int SlopHigh(int target) => target + Mathf.Max(2, Mathf.FloorToInt(target * SlopTolerance));
        private static string DoseBand(int target) => $"{DoseLow(target)}–{DoseHigh(target)}";

        private string FindMistake(int meat, int rice, int water, int salt, int zira, float temperature)
        {
            if ((Current is Stage.Rice or Stage.Evaporate) && rice > 0 && Time.time - _lastStroke < .24f)
                return "Рис размешивается · отпусти лопату";
            if (meat < 4 || Current == Stage.Fry && _meatWork <= 0f) return null;
            if (_burn >= 18f && temperature >= 190f && Time.time - _lastStroke > 5f)
                return "Казан перегрет · убавь огонь";
            if (salt > SlopHigh(SaltTarget(meat)) || zira > SlopHigh(ZiraTarget(meat)))
                return "Сильно пересыпал специи · разбавь основу";
            if (Current == Stage.Fry) return null;
            if (Current == Stage.Broth && water > SlopHigh(BrothWater(meat)))
                return "Слишком много воды в зирваке · слей лишнее";
            if (Current is not (Stage.Rice or Stage.Evaporate) || rice < 4) return null;
            if (rice > SlopHigh(RiceTarget(meat))) return "Слишком много риса · убери часть";
            return water > SlopHigh(RiceWater(rice)) ? "Рис залит · слей лишнюю воду" : null;
        }

        private void MakeSlop(string reason)
        {
            FoodDatabase db = FoodDatabase.Instance;
            ProductDef slop = db != null ? MacaronTitles.Find(db, CookRecipeBook.Slop) : null;
            if (slop == null)
            {
                _hint.Value = "В базе кухни нужен продукт «Бурда».";
                return;
            }
            int portions = _vessel.TotalCount;
            if (!_vessel.ServerReplaceContents(slop, slop.StartState, portions))
            {
                _hint.Value = "Не удалось записать «Бурду». Содержимое казана сохранено.";
                return;
            }
            _stage.Value = (byte)Stage.Failed;
            _hint.Value = SlopHint();
            Debug.Log($"[Плов] «{name}»: {reason}. Получилась «Бурда» · {portions} порц.", this);
        }

        private string SlopHint() => $"Бурда · {_vessel.TotalCount} порц. · " +
            (Closed ? "сними крышку." : "вычисти казан, чтобы начать новую партию.");

        internal void ServerPoke(Vector2 point)
        {
            if (!IsServerInitialized || !CanPoke || Holes.Count >= TargetHoles) return;
            foreach (Vector2 hole in Holes)
                if ((hole - point).sqrMagnitude < .24f * .24f) return;
            Holes.Add(point);
        }

        private int RenderFat(PlovKitchenAssets a, int fat, float temperature, float dt)
        {
            if (fat <= 0)
            {
                _fatWork = 0f;
                FatMelt.Value = 0;
                return 0;
            }
            if (temperature < 53f || (Current != Stage.Fry && Current != Stage.Broth)) return 0;
            bool sliced = ReadFat(a.Fat.Id, out _, out _);
            float secondsPerPortion = sliced ? 3f / FatPerLobe : 7f / FatPerLobe;
            _fatWork += dt * Mathf.Lerp(.65f, 1.15f, Mathf.InverseLerp(53f, 155f, temperature)) / secondsPerPortion;
            int oil = 0;
            if (_fatWork >= 1f)
            {
                int rendered = _vessel.ServerTake(a.Fat.Id, 1);
                _fatWork = fat > rendered ? _fatWork - 1f : 0f;
                _fatRemainder += rendered;
                oil = _fatRemainder / FatPerOil;
                _fatRemainder %= FatPerOil;
                if (oil > 0) _vessel.ServerAddPinch(a.Oil.Id, FoodState.Melted, oil, 0, false);
            }
            FatMelt.Value = (byte)Mathf.RoundToInt(Mathf.Clamp01(_fatWork) * 255f);
            return oil;
        }

        private void ResetBatch()
        {
            _stage.Value = (byte)Stage.Fry;
            Browning.Value = 0;
            FatMelt.Value = 0;
            Holes.Clear();
            _fatWork = _meatWork = _vegetableWork = _brothWork = _evaporation = _steamWork = _burn = _lastStroke = 0f;
            _slopWork = 0f;
            _slopReason = null;
            _batchMeat = _lastMeat = _lastVegetables = _waterMark = _fatRemainder = 0;
            _coldStart = false;
        }
    }
}
