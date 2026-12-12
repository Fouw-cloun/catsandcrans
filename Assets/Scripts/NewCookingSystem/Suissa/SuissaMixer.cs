using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace CatCooks.Food
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Cookware))]
    public sealed class SuissaMixer : NetworkBehaviour
    {
        public const float ReadySeconds = 8f;
        public const float BitterSeconds = 15f;
        private const float FreshSeconds = 120f;
        private readonly SyncVar<string> _hint = new("");
        private Cookware _vessel;
        private int _lime, _water, _sugar, _milk;
        private float _mixed, _freshUntil;
        internal string Hint => _hint.Value;

        private void Awake() => _vessel = GetComponent<Cookware>();

        internal bool ServerTick(bool spinning, bool pouring, float dt)
        {
            SuissaAssets a = SuissaAssets.Get;
            if (!IsServerInitialized || _vessel == null || a == null) return false;
            int drink = a.In(_vessel);
            if (drink > 0)
            {
                if (_freshUntil == 0f) _freshUntil = Time.time + FreshSeconds;
                int fresh = _vessel.CountOf(a.Drink.Id);
                if (fresh > 0 && Time.time >= _freshUntil)
                    _vessel.ServerAddPinch(a.Stale.Id, FoodState.Poured, _vessel.ServerTake(a.Drink.Id, fresh), 153, false);
                string title = _vessel.CountOf(a.Bitter.Id) > 0 ? SuissaAssets.BitterTitle :
                    _vessel.CountOf(a.Stale.Id) > 0 ? SuissaAssets.StaleTitle : SuissaAssets.Title;
                _hint.Value = $"{title} · {drink} порц.\nСлей по жёлобу или набери мастерком. В стакан добавь лёд.";
                return true;
            }
            _freshUntil = 0f;
            int lime = _vessel.CountOf(a.Half.Id), whole = _vessel.CountOf(a.Lime.Id), milk = _vessel.CountOf(a.Milk.Id);
            int water = _vessel.CountOf(a.Water.Id), sugar = _vessel.CountOf(a.Sugar.Id), ice = _vessel.CountOf(a.Ice.Id);
            if (lime + whole + milk == 0)
            {
                _hint.Value = "";
                _mixed = 0f;
                return false;
            }
            if (_lime != lime || _milk != milk || _water != water || _sugar != sugar)
            {
                _lime = lime; _milk = milk; _water = water; _sugar = sugar;
                _mixed = 0f;
            }
            int baseLime = Mathf.Max(2, lime), waterTarget = baseLime * 4;
            int iceTarget = Mathf.Max(1, (baseLime + 1) / 2);
            string numbers = $"{SuissaAssets.Title} · половинки {lime} · вода {water}/{waterTarget} · сахар {sugar}/{baseLime} · сгущёнка {milk}/{baseLime} · лёд {ice}/{iceTarget} порц.";
            bool extra = _vessel.TotalCount != lime + water + sugar + milk + ice || _vessel.HasLoosePieces;
            string issue = whole > 0 ? "Лайм распили пополам." : extra ? "Убери постороннее из барабана." :
                lime < 2 ? "Положи две половинки лайма." :
                !Within(water, waterTarget, 2) ? "Вода · 4 порции на половинку лайма." :
                !Within(sugar, baseLime, 1) ? "Сахар · 1 порция на половинку лайма." :
                !Within(milk, baseLime, 1) ? "Сгущёнка · 1 порция на половинку лайма." : null;
            if (issue != null)
            {
                _mixed = 0f;
                _hint.Value = numbers + "\n" + issue;
                return true;
            }
            if (spinning) _mixed = Mathf.Min(BitterSeconds + 1f, _mixed + dt);
            if (_mixed < ReadySeconds)
            {
                _hint.Value = numbers + $"\nКрути барабан · {Mathf.FloorToInt(_mixed)}/{ReadySeconds:0} с.";
                return true;
            }
            bool bitter = _mixed >= BitterSeconds;
            if (ice < iceTarget)
            {
                _hint.Value = numbers + (bitter ? "\nПартия горчит. Добавь лёд, чтобы подать." : "\nСтоп барабан. Добавь дроблёный лёд.");
                return true;
            }
            if (spinning && !pouring)
            {
                _hint.Value = numbers + (bitter ? "\nПерекрутили · лимонад горчит. Останови барабан." :
                    $"\nГотово, стоп или сливай! До горечи {Mathf.CeilToInt(BitterSeconds - _mixed)} с.");
                return true;
            }
            _vessel.ServerTake(a.Half.Id, lime);
            _vessel.ServerTake(a.Water.Id, water);
            _vessel.ServerTake(a.Milk.Id, milk);
            _vessel.ServerTake(a.Sugar.Id, sugar);
            _vessel.ServerTake(a.Ice.Id, ice);
            ProductDef result = bitter ? a.Bitter : a.Drink;
            _vessel.ServerAddPinch(result.Id, FoodState.Poured, water + milk + sugar, (byte)(bitter ? 102 : 255), false);
            _freshUntil = Time.time + FreshSeconds;
            _mixed = 0f;
            _hint.Value = (bitter ? SuissaAssets.BitterTitle : SuissaAssets.Title) + " · слей или набери мастерком.";
            return true;
        }

        private static bool Within(int amount, int target, int minimumSlack) => amount > 0 &&
            Mathf.Abs(amount - target) <= Mathf.Max(minimumSlack, target / 4);

    }
}
