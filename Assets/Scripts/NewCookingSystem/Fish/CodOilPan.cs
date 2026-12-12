using System.Text;
using CatCooks.Food.Supply;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food
{
    [RequireComponent(typeof(Cookware), typeof(CookwareHeat))]
    public sealed partial class CodOilPan : NetworkBehaviour
    {
        public const float EntryTemperature = 145f;
        public const float TargetFrom = 175f;
        public const float TargetTo = 190f;
        internal const float SmokeTemperature = 202f;
        private const float ButterMeltingTemperature = 45f;
        private const string ButterHint = "Сбей молоко в сливки, затем в масло. Переложи масло в сковороду и растопи.";

        private readonly SyncVar<bool> _sizzling = new(false);
        private readonly CodFillet[] _slots = new CodFillet[2];
        private Cookware _vessel;
        private CookwareHeat _heat;
        private CookwareLiquidVisual _liquid;
        private PotLidSocket _lid;

        private int Oil
        {
            get
            {
                FoodDatabase db = FoodDatabase.Instance;
                if (_vessel == null || db == null) return 0;
                int count = 0;
                for (int i = 0; i < _vessel.ViewCount; i++)
                {
                    BagView view = _vessel.GetView(i);
                    if (IsFryingFat(db.Get(view.Product), view.State)) count += view.Count;
                }
                return count;
            }
        }

        internal static bool IsFryingFat(ProductDef product, FoodState state) =>
            state != FoodState.Frozen && !FoodStateInfo.IsSpoiled(state) &&
            (SupplyIngredients.IsButter(product) ? state == FoodState.Melted : CodAssets.IsVegetableOil(product));

        private bool TryGetUnmeltedButter(out BagView butter)
        {
            butter = default;
            FoodDatabase db = FoodDatabase.Instance;
            if (db == null || _vessel == null) return false;
            for (int i = 0; i < _vessel.ViewCount; i++)
            {
                BagView view = _vessel.GetView(i);
                if (view.State == FoodState.Melted || FoodStateInfo.IsSpoiled(view.State) ||
                    !SupplyIngredients.IsButter(db.Get(view.Product))) continue;
                butter = view;
                return true;
            }
            return false;
        }

        private void ServerLoseFat(int portions)
        {
            FoodDatabase db = FoodDatabase.Instance;
            if (db == null) return;
            while (portions > 0)
            {
                int removed = 0;
                for (int i = _vessel.ViewCount - 1; i >= 0; i--)
                {
                    BagView view = _vessel.GetView(i);
                    if (!IsFryingFat(db.Get(view.Product), view.State)) continue;
                    removed = _vessel.ServerTake(view.Product, portions);
                    break;
                }
                if (removed <= 0) return;
                portions -= removed;
            }
        }
        public static int MinimumOilFor(int capacity) => Mathf.Max(FoodUnits.Bucket, Mathf.CeilToInt(capacity * .12f));
        public static int DefaultLargePanOilMinimum => MinimumOilFor(32 * FoodUnits.Bucket);
        private static int OilLostOnSplash => Mathf.Max(1, FoodUnits.Trowel);
        public static int DeliveryBuckets(int minimum, int fillets)
        {
            int bucket = FoodUnits.Bucket;
            return Mathf.CeilToInt((minimum + fillets * OilLostOnSplash + bucket) / (float)bucket);
        }

        private int Minimum => MinimumOilFor(_vessel.Def.Capacity);
        internal int MinimumForDelivery => _vessel != null && _vessel.Def != null ? Minimum : 0;
        private Vector3 Center => _liquid != null ? _liquid.transform.position : _vessel.MouthPoint;
        private Transform Axes => _liquid != null ? _liquid.transform : transform;
        private bool Closed => _lid != null && _lid.HasLid;
        internal bool CanLift => !Closed;
        private bool IsPureOil(int oil) => oil > 0 && oil == _vessel.TotalCount && !_vessel.HasLooseOtherThanFries;
        internal bool HasPureOil => IsPureOil(Oil);
        internal bool Sizzling => _sizzling.Value;
        internal Quaternion FloatingRotation => Quaternion.Euler(0f, Axes.eulerAngles.y, 0f);

        private void Awake()
        {
            _vessel = GetComponent<Cookware>();
            _heat = GetComponent<CookwareHeat>();
            _liquid = GetComponentInChildren<CookwareLiquidVisual>(true);
            _lid = GetComponent<PotLidSocket>();
        }

        private bool CanAdd(CodFillet fish, out string reason)
        {
            reason = null;
            int oil = Oil;
            if (!IsServerInitialized || _vessel.Def == null || fish == null || !fish.InBatter)
                reason = "Сначала покрой филе кляром.";
            else if (Closed)
                reason = "Сначала открой сковороду.";
            else if (HasChurros)
                reason = "Сначала вынь чуррос пустой лопатой.";
            else if (!IsPureOil(oil) || oil < Minimum)
                reason = $"В сковороде нужно чистое масло · {FoodUnits.Describe(Minimum, CookUnit.Bucket)}.";
            else if (HasFries || _vessel.RawFries > 0)
                reason = "Сначала вылови картошку лопатой.";
            else if (_heat.TemperatureC < EntryTemperature)
                reason = $"Масло ещё холодное · разогрей хотя бы до {EntryTemperature:0} °C.";
            else if (_slots[0] != null && _slots[1] != null)
                reason = "Сковорода занята · вылови филе клещами.";
            else if (_liquid != null && Mathf.Min(_liquid.RimHalfSizeWorld.x, _liquid.RimHalfSizeWorld.y) < .82f)
                reason = "Для большого филе нужна широкая сковорода.";
            return reason == null;
        }

        internal CodFillet ServerAimAtFillet(UseContext ctx, RaycastHit hit, float reach)
        {
            if (!IsServerInitialized || Closed) return null;
            Vector3 direction = ctx.Direction.normalized;
            Vector3 point = hit.point;
            if (direction.y < -.08f)
            {
                float depth = (FloatingPoint(0).y - ctx.Origin.y) / direction.y;
                if (depth >= hit.distance - .45f && depth <= Mathf.Min(reach, hit.distance + .9f))
                    point = ctx.Origin + direction * depth;
            }
            CodFillet result = null;
            float closest = .85f * .85f;
            foreach (CodFillet fish in _slots)
            {
                if (fish == null) continue;
                float distance = (fish.transform.position - point).sqrMagnitude;
                if (distance >= closest) continue;
                closest = distance;
                result = fish;
            }
            return result;
        }

        internal bool ServerAdd(CodFillet fish, out string reason)
        {
            if (!CanAdd(fish, out reason)) return false;
            int slot = _slots[0] == null ? 0 : 1;
            _slots[slot] = fish;
            bool splash = fish.IsWet;
            if (splash)
            {
                ServerLoseFat(OilLostOnSplash);
                Flash(FloatingPoint(slot));
            }
            fish.ServerEnterOil(this, slot, splash);
            return true;
        }

        internal void ServerRemove(CodFillet fish)
        {
            for (int i = 0; i < _slots.Length; i++)
                if (_slots[i] == fish) _slots[i] = null;
        }

        internal Vector3 FloatingPoint(int slot)
        {
            float half = _liquid != null ? _liquid.RimHalfSizeWorld.y : 1.2f;
            Vector3 at = Center + FloatingRotation * Vector3.forward * ((slot == 0 ? -.38f : .38f) * half);
            return CodAssets.Surface(_vessel, _liquid, at, .16f) - Vector3.up * .035f;
        }

        internal void Ripple(Vector3 at)
        {
            if (_liquid != null) _liquid.Ripple(at);
        }

        private void Update()
        {
            if (IsServerInitialized && _heat != null && _vessel.Def != null)
            {
                float temp = _heat.TemperatureC;
                if (temp >= ButterMeltingTemperature)
                    while (TryGetUnmeltedButter(out BagView butter))
                        if (_vessel.ServerRestate(butter.Product, butter.State, FoodState.Melted) <= 0) break;
                ServerCollectFriesFromPan();
                int oil = Oil;
                bool full = oil >= Mathf.CeilToInt(Minimum * .76f) && IsPureOil(oil);
                bool active = full && HasFries && temp >= FriesRecipe.FryMin;
                ServerFryPotatoes(temp, Mathf.Min(Time.deltaTime, .1f));
                active |= ServerFryChurros(temp, Mathf.Min(Time.deltaTime, .1f));
                for (int i = 0; i < _slots.Length; i++)
                {
                    CodFillet fish = _slots[i];
                    if (fish == null) continue;
                    if (!fish.IsInOil(this)) { _slots[i] = null; continue; }
                    if (!full) { fish.ServerRelease(); continue; }
                    active = true;
                    fish.ServerFry(temp, Mathf.Min(Time.deltaTime, .1f));
                }
                bool sizzle = active && temp >= 118f;
                if (_sizzling.Value != sizzle) _sizzling.Value = sizzle;
            }

            if (!IsClientInitialized || Application.isBatchMode) return;
            DrawFries();
            DrawChurros();
        }

        [ObserversRpc]
        private void Flash(Vector3 point)
        {
            if (!Application.isBatchMode)
                CCRuntimeParticles.Burst(point + Vector3.up * .25f, Vector3.up,
                    new Color(1f, .56f, .10f), new Color(1f, .20f, .035f), 18,
                    CCRuntimeParticles.Look.Gunk.Scaled(1.4f));
        }

        internal string Hint(bool forFries = false, bool showPour = true)
        {
            if (_vessel == null || _vessel.Def == null || _heat == null) return null;
            string churros = ChurrosFryHint();
            if (churros != null && !forFries) return churros;
            int oil = Oil;
            string currentFries = FriesHint();
            int looseSticks = _vessel.RawFries;
            bool fries = forFries || currentFries != null || looseSticks > 0;
            bool melting = TryGetUnmeltedButter(out _);
            if (!fries && oil == 0 && !_vessel.IsEmpty && !melting) return null;

            string name = fries ? "Картофель фри" : "Треска";
            var hint = new StringBuilder($"{name} · масло {FoodUnits.Describe(oil, CookUnit.Bucket)} · минимум {FoodUnits.Describe(Minimum, CookUnit.Bucket)}");
            float temp = _heat.TemperatureC;
            float from = fries ? FriesRecipe.IdealFrom : TargetFrom;
            float to = fries ? FriesRecipe.IdealTo : TargetTo;
            hint.Append($"\nМасло {temp:0} °C · цель {from:0}–{to:0} °C");
            if (fries)
            {
                if (currentFries != null) hint.Append('\n').Append(currentFries);
                if (looseSticks > 0)
                {
                    hint.Append($"\nВ сковороде ещё {looseSticks} брусков.");
                    string why = FriesPourRestriction();
                    if (why != null) hint.Append(' ').Append(why);
                    else if (FriesPanFull) hint.Append(" Освободи место лопатой.");
                    else if (looseSticks < FriesRecipe.SticksPerShovel)
                        hint.Append($" Добавь ещё {FriesRecipe.SticksPerShovel - looseSticks} для партии.");
                }
                if (forFries && looseSticks == 0)
                {
                    string why = FriesPourRestriction();
                    if (why != null) hint.Append('\n').Append(why);
                    else if (FriesPanFull) hint.Append("\nСковорода полна · освободи место лопатой.");
                    else if (showPour) hint.Append($"\nУдерживай ЛКМ ведром · жарка начинается от {FriesRecipe.FryMin:0} °C.");
                }
                return hint.ToString();
            }

            if (melting) hint.Append("\nНагрей сковороду, чтобы растопить сливочное масло.");
            else if (oil > 0 && !IsPureOil(oil)) hint.Append("\nЗамени масло · в сковороде примесь.");
            else if (oil < Minimum) hint.Append('\n').Append(ButterHint);
            else if (Closed) hint.Append("\nОткрой крышку для клещей.");
            else if (temp < EntryTemperature) hint.Append($"\nРазогрей масло · филе можно опустить с {EntryTemperature:0} °C.");
            else
            {
                if (temp >= SmokeTemperature) hint.Append("\nМасло дымит · филе быстро сгорит.");
                hint.Append("\nЛКМ клещами опустить · ПКМ вынуть.");
            }
            if (FriesAssets.Get != null && FriesPourRestriction() == null)
                hint.Append($"\nФри · ЛКМ ведром высыпать · жарится от {FriesRecipe.FryMin:0} °C.");
            foreach (CodFillet fish in CodFillet.All)
            {
                if (fish == null || !fish.IsInOil(this)) continue;
                hint.Append($"\nФиле {fish.OilSlot + 1} · {fish.FryStatus()}");
            }
            return hint.ToString();
        }
    }
}
