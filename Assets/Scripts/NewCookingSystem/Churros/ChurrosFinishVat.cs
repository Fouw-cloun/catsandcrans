using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Cookware))]
    public sealed class ChurrosFinishVat : NetworkBehaviour
    {
        public const int SugarPerCinnamon = 8;
        public const int BaseChocolate = 4;
        public const int MilkPerChocolate = 2;
        public const float StarchMaxC = 50f;
        public const float ChocolateMinC = 72f;

        private readonly SyncVar<byte> _progress = new(0);
        private readonly SyncVar<bool> _lumpy = new(false);
        private Cookware _vessel;
        private CookwareHeat _heat;
        private PotLidSocket _lid;
        private ChurrosDoughPot _doughPot;
        private float _seconds;
        private Batch _last;

        private struct Batch
        {
            internal int Sugar, Cinnamon, Seasoning, Chocolate, Milk, Starch, Dip, BadDip;
            internal bool Extra;
            internal bool SugarMix => Cinnamon > 0 && Chocolate + Milk + Starch + Dip + BadDip == 0;
            internal bool ChocolateMix => Sugar + Cinnamon + Seasoning == 0 &&
                (Chocolate > 0 && Milk + Starch > 0 || Milk > 0 && Starch > 0);
            internal bool SugarReady => SugarMix && Sugar >= SugarPerCinnamon - 1 &&
                Sugar <= Cinnamon * (SugarPerCinnamon + 1) && Cinnamon <= MaxCinnamonFor(Sugar);
            internal bool ChocolateReady => ChocolateMix && Chocolate >= BaseChocolate - 1 &&
                Mathf.Abs(Milk - MilkFor(Chocolate)) <= MilkSlack(Chocolate) &&
                Starch >= MinStarch(StarchFor(Chocolate)) && Starch <= MaxStarch(StarchFor(Chocolate));
            internal bool Finished => Seasoning + Dip + BadDip > 0;
            internal bool Matches(Batch next) => Sugar == next.Sugar && Cinnamon == next.Cinnamon &&
                Chocolate == next.Chocolate && Milk == next.Milk && Starch == next.Starch && Extra == next.Extra &&
                Seasoning == next.Seasoning && Dip == next.Dip && BadDip == next.BadDip;
        }

        public static int MilkFor(int chocolate) => chocolate * MilkPerChocolate;
        public static int StarchFor(int chocolate) => Mathf.Max(1, (chocolate + BaseChocolate / 2) / BaseChocolate);
        private static int MilkSlack(int chocolate) => Mathf.Max(1, chocolate / 4);
        private static int StarchSlack(int target) => Mathf.Max(FoodUnits.Trowel - 1, target / 4);
        private static int MinStarch(int target) => Mathf.Max(1, target - StarchSlack(target));
        private static int MaxStarch(int target) => target + StarchSlack(target);
        private static int CinnamonFor(int sugar) => Mathf.Max(1, (sugar + SugarPerCinnamon / 2) / SugarPerCinnamon);
        private static int MaxCinnamonFor(int sugar) => Mathf.Max(1, sugar / (SugarPerCinnamon / 2));

        private void Awake()
        {
            _vessel = GetComponent<Cookware>();
            _heat = GetComponent<CookwareHeat>();
            _lid = GetComponent<PotLidSocket>();
            _doughPot = GetComponent<ChurrosDoughPot>();
        }

        private bool Closed => _lid != null && _lid.HasLid;

        private Batch Read(ChurrosFinishAssets assets)
        {
            Batch b = new()
            {
                Sugar = Count(assets.Sugar), Cinnamon = Count(assets.Cinnamon), Seasoning = Count(assets.CinnamonSugar),
                Chocolate = Count(assets.ChocolateMass), Milk = Count(assets.Milk), Starch = Count(assets.Starch),
                Dip = Count(assets.Dip), BadDip = Count(assets.LumpyDip)
            };
            b.Extra = _vessel.TotalCount > b.Sugar + b.Cinnamon + b.Seasoning + b.Chocolate + b.Milk + b.Starch + b.Dip + b.BadDip ||
                _vessel.HasLoosePieces;
            return b;
        }

        private int Count(ProductDef product) => product != null ? _vessel.CountOf(product.Id) : 0;

        private void OnEnable()
        {
            if (_vessel != null) _vessel.ContentsChanged += OnContentsChanged;
        }

        private void OnDisable()
        {
            if (_vessel != null) _vessel.ContentsChanged -= OnContentsChanged;
        }

        private void OnContentsChanged()
        {
            if (!IsServerInitialized) return;
            var assets = ChurrosFinishAssets.Get;
            if (assets != null) Observe(Read(assets));
        }

        private void Observe(Batch now)
        {
            if (!_last.Matches(now))
            {
                _seconds = 0f;
                _progress.Value = 0;
            }
            if (now.Starch == 0) _lumpy.Value = false;
            else if (now.Starch > _last.Starch && _heat != null && _heat.TemperatureC >= StarchMaxC) _lumpy.Value = true;
            _last = now;
        }

        internal bool ClaimsRecipe()
        {
            var assets = ChurrosFinishAssets.Get;
            if (!isActiveAndEnabled || assets == null || _vessel == null) return false;
            Batch b = Read(assets);
            return b.SugarMix || b.ChocolateMix || (b.Finished && !b.Extra);
        }

        internal bool WantsStir()
        {
            var assets = ChurrosFinishAssets.Get;
            if (!isActiveAndEnabled || assets == null || _vessel == null || Closed) return false;
            Batch b = Read(assets);
            return !b.Extra && !b.Finished && (b.SugarReady || (b.ChocolateReady && _heat != null));
        }

        internal bool ServerStir(float seconds)
        {
            var assets = ChurrosFinishAssets.Get;
            if (!IsServerInitialized || assets == null || !isActiveAndEnabled) return false;
            Batch b = Read(assets);
            if (!b.SugarMix && !b.ChocolateMix) return b.Finished && !b.Extra;
            Observe(b);
            if (b.Extra || b.Finished || Closed) return true;
            bool sugar = b.SugarMix;
            if (sugar ? !b.SugarReady : !b.ChocolateReady || _heat == null) return true;

            float work = Mathf.Clamp(seconds, 0f, .45f);
            if (work <= 0f) return true;
            _vessel.ServerAgitate(.48f);
            if (!sugar && _heat.TemperatureC < ChocolateMinC) return true;
            float goal = sugar ? 3f : 6f;
            _seconds += work;
            if (_seconds < goal)
            {
                _progress.Value = (byte)(Mathf.FloorToInt(_seconds * 20f / goal) * 5);
                return true;
            }

            bool lumpy = _lumpy.Value;
            ProductDef result = sugar ? assets.CinnamonSugar : lumpy ? assets.LumpyDip : assets.Dip;
            if (result == null) return true;
            if (sugar)
            {
                _vessel.ServerTake(assets.Sugar.Id, b.Sugar);
                _vessel.ServerTake(assets.Cinnamon.Id, b.Cinnamon);
                _vessel.ServerAddPinch(result.Id, FoodState.Dust, b.Sugar + b.Cinnamon, 255, false);
            }
            else
            {
                _vessel.ServerTake(assets.ChocolateMass.Id, b.Chocolate);
                _vessel.ServerTake(assets.Milk.Id, b.Milk);
                _vessel.ServerTake(assets.Starch.Id, b.Starch);
                _vessel.ServerAddPinch(result.Id, FoodState.Kneaded, b.Chocolate + b.Milk, (byte)(lumpy ? 102 : 255), false);
            }
            Observe(Read(assets));
            return true;
        }

        internal string Hint()
        {
            var assets = ChurrosFinishAssets.Get;
            if (!isActiveAndEnabled || assets == null || _vessel == null) return null;
            Batch b = Read(assets);
            if (b.Seasoning > 0) return $"Сахар с корицей · {b.Seasoning} порц.\nЛКМ пустым мастерком · набрать для подачи.";
            if (b.Dip + b.BadDip > 0)
                return $"{(b.BadDip > 0 ? ChurrosFinishAssets.LumpyTitle : ChurrosFinishAssets.DipTitle)} · {b.Dip + b.BadDip} порц.\nЛКМ пустым мастерком · набрать для подачи.";
            if (b.SugarMix)
            {
                string header = $"Сахар с корицей · сахар {b.Sugar} порц. · корица {b.Cinnamon} доз.";
                string next = b.Extra ? "Убери посторонние продукты." : Closed ? "Сними крышку." :
                    b.SugarReady ? $"ЛКМ миксером или несколько раз пустой лопатой · замес {_progress.Value}%." :
                    b.Sugar > b.Cinnamon * (SugarPerCinnamon + 1)
                        ? $"Добавь {Mathf.Max(1, CinnamonFor(b.Sugar) - b.Cinnamon)} доз. молотой корицы."
                        : $"Досыпь {b.Cinnamon * SugarPerCinnamon - b.Sugar} порц. сахара.";
                return header + "\n" + next;
            }

            if (b.ChocolateMix)
            {
                int chocolate = b.Chocolate >= BaseChocolate - 1 ? b.Chocolate : BaseChocolate;
                int milk = MilkFor(chocolate);
                int starch = StarchFor(chocolate);
                float temp = _heat != null ? _heat.TemperatureC : 20f;
                string header = $"Густой шоколад · {temp:0} °C\nШоколадная масса {b.Chocolate}/{chocolate} · молоко {b.Milk}/{milk} · крахмал {b.Starch}/{starch} порц.";
                string next = b.Extra ? "Убери посторонние продукты." : Closed ? "Сними крышку." :
                    b.Chocolate < BaseChocolate - 1 ? $"Добавь {chocolate - b.Chocolate} порц. шоколадной массы." :
                    b.Milk < milk - MilkSlack(chocolate) ? $"Долей {milk - b.Milk} порц. молока." :
                    b.Milk > milk + MilkSlack(chocolate) ? "Молока много. Добавь шоколадную массу до пропорции 1 : 2." :
                    b.Starch < MinStarch(starch) ? (temp >= StarchMaxC ? "Дай остыть перед добавлением крахмала." : $"Всыпь {starch - b.Starch} порц. крахмала в холодную смесь.") :
                    b.Starch > MaxStarch(starch) ? "Крахмала много. Добавь шоколад и молоко для большего замеса." :
                    _heat == null ? "Перелей смесь в тару с нагревом." :
                    temp < ChocolateMinC ? $"Поставь тару на огонь, нагрей до {ChocolateMinC:0} °C и мешай." :
                    $"Мешай миксером или пустой лопатой · {_progress.Value}%.";
                return header + "\n" + next + (_lumpy.Value ? "\nКрахмал попал в горячую смесь · будут комки." : "");
            }
            return _vessel.IsEmpty && _heat != null && _doughPot == null ?
                "Сахар с корицей · 8 порц. сахара и 1 доза корицы.\nГустой шоколад · 4 порц. массы, 8 молока, 1 крахмала в холодную смесь." : null;
        }
    }
}
