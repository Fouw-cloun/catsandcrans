using System.Collections.Generic;
using UnityEngine;

namespace CatCooks.Food
{
    public static partial class CookRecipeBook
    {
        public static class Kvass
        {
            public const string Title = "Квас";
            public const string Loaf = "Буханка", Baguette = "Багет", Yeast = "Дрожжи";
            public const string Rusks = "Сухари для кваса", Wort = "Квасное сусло", BadWort = "Квасное сусло с ошибкой";
            public const string Fermented = "Сброженное сусло", BadFermented = "Сброженное сусло с ошибкой";
            public const string BadDrink = "Квас с ошибкой";
            public const int BreadPortions = 6, MugPortions = Mors.MugPortions;
            public const float RusksPerWater = 1f / 5f, SugarPerWater = 1f / 10f, YeastPerWater = 1f / 20f;
            public const float DrySeconds = 9f, BurnSeconds = 18f, MixSeconds = 6f, Tolerance = 0.25f, BadTolerance = 0.50f;
            public const int FermentMinC = 28, FermentMaxC = 38, RestMaxC = 32;
            public const float FermentSeconds = 25f, RestSeconds = 18f;
            public const float OpenHeatSpoilSeconds = 2f;
            public const float ReadySeconds = 25f, OverfermentSeconds = 15f, CriticalSeconds = 6f;

            private static ProductDef _rusks, _wort, _badWort, _fermented, _badFermented, _drink, _badDrink, _slop, _legacySlop;

            internal static bool IsDrum(Cookware cw)
            {
                if (cw == null) return false;
                CCConcreteTruckVehicle truck = cw.GetComponentInParent<CCConcreteTruckVehicle>();
                return truck != null && truck.cookware == cw;
            }

            internal static bool IsMixRecipe(CookRecipeDef recipe) =>
                recipe.Steps.Count > 0 && recipe.Steps[0].Kind == CookStepKind.KvassMix;

            internal static bool TryRuskPortions(Cookware cw, FoodPiece bread, out ProductDef product, out int portions)
            {
                product = null;
                portions = 0;
                if (bread.State != FoodState.Dried) return false;
                ProductDef def = bread.Def;
                if (def == null || (def.Title != Loaf && def.Title != Baguette) || !IsDrum(cw)) return false;
                Ensure();
                if (_rusks == null) return false;
                FoodWholeSlicer slicer = bread.GetComponent<FoodWholeSlicer>();
                product = _rusks;
                portions = slicer != null ? slicer.Left : bread.Count;
                return portions > 0;
            }

            internal static bool HasRusks(Cookware cw) => _rusks != null && cw.CountOf(_rusks.Id) > 0;

            private static bool Is(ushort id, ProductDef product) => product != null && product.Id == id;
            private static bool IsWort(ushort id) => Is(id, _wort) || Is(id, _badWort);
            private static bool IsFermented(ushort id) => Is(id, _fermented) || Is(id, _badFermented);
            private static bool IsDrink(ushort id) => Is(id, _drink) || Is(id, _badDrink);

            internal static int DrinkStars(BagView liquid)
            {
                Ensure();
                if (!IsDrink(liquid.Product)) return 0;
                return liquid.Cook == 0 ? (Is(liquid.Product, _badDrink) ? 4 : 5)
                                       : Mathf.Clamp(Mathf.RoundToInt(liquid.Cook / 51f), 1, 5);
            }

            internal static bool HasKvassLiquid(Cookware cw)
            {
                Ensure();
                for (int i = 0; i < cw.ViewCount; i++)
                {
                    BagView view = cw.GetView(i);
                    if (view.Count > 0 && (IsWort(view.Product) || IsFermented(view.Product) ||
                                          IsDrink(view.Product) || Is(view.Product, _slop)))
                        return true;
                }
                return false;
            }

            internal static bool UsesDrumHeat(Cookware cw)
            {
                if (cw.ViewCount != 1) return false;
                Ensure();
                ushort id = cw.GetView(0).Product;
                return (IsWort(id) || IsFermented(id) || IsDrink(id)) && IsDrum(cw);
            }

            public static bool ServerMix(Cookware cw, float dt)
            {
                if (HasKvassLiquid(cw)) return true;
                if (!HasRusks(cw)) return false;
                ServerProcess(cw, CookStepKind.KvassMix, dt);
                return true;
            }

            internal enum Stage : byte { None, Wort, Rest, Ready, OpenHeating, Spoiled, Overfermented, Critical }

            internal sealed class Batch
            {
                private ushort _product;
                private int _count;
                private float _seconds, _openHeatSeconds;
                private bool _spoiledByLid;
                private float _sealedSeconds;
                private int _pressurePenalty;
                private bool _vented;
                private int _lostToBurst = -1;
                internal Stage CurrentStage { get; private set; }
                internal byte Progress { get; private set; }
                internal bool BurstDue => CurrentStage == Stage.Critical &&
                    _sealedSeconds >= ReadySeconds + OverfermentSeconds + CriticalSeconds;

                internal string Tick(Cookware cw, MixerFoam lid, CookwareHeat heat, bool rotating, bool stopped, bool drainOpen, float dt)
                {
                    CurrentStage = Stage.None;
                    Progress = 0;
                    if (!cw.IsServerInitialized) return string.Empty;
                    Ensure();
                    if (cw.ViewCount != 1)
                    {
                        Reset(0, 0);
                        return HasKvassLiquid(cw) ? "Убери лишнее" : string.Empty;
                    }

                    BagView liquid = cw.GetView(0);
                    bool ready = IsDrink(liquid.Product);
                    if (liquid.Product != _product || (!ready && liquid.Count != _count)) Reset(liquid.Product, liquid.Count);
                    if (Is(liquid.Product, _legacySlop) && _slop != null)
                    {
                        // Содержимое барабана старой версии получало общий продукт для блюд.
                        Convert(cw, liquid, _slop, FoodState.Poured, 0);
                    }
                    if (Is(_product, _slop) || Is(_product, _legacySlop))
                    {
                        CurrentStage = Stage.Spoiled;
                        return _spoiledByLid ? "Нагрев с открытой крышкой. Освободи барабан." : "Освободи барабан";
                    }
                    bool ferment = IsWort(liquid.Product);
                    if (!ferment && !ready && !IsFermented(liquid.Product)) return string.Empty;
                    if (lid != null && !lid.LidClosed && heat != null && heat.KvassHeating)
                    {
                        _openHeatSeconds += dt;
                        if (_openHeatSeconds < OpenHeatSpoilSeconds)
                        {
                            CurrentStage = Stage.OpenHeating;
                            Progress = (byte)Mathf.Min(99, Mathf.FloorToInt(_openHeatSeconds / OpenHeatSpoilSeconds * 100f));
                            return "Закрой крышку (F) или убери горелку";
                        }
                        if (_slop == null) return $"В базе нет продукта «{LiquidSlop}»";
                        Convert(cw, liquid, _slop, FoodState.Poured, 0);
                        _spoiledByLid = true;
                        CurrentStage = Stage.Spoiled;
                        return $"{LiquidSlop}: нагревали с открытой крышкой";
                    }
                    _openHeatSeconds = 0f;
                    if (ready) return TickReady(cw, liquid, lid != null && lid.LidClosed, drainOpen, dt);
                    CurrentStage = ferment ? Stage.Wort : Stage.Rest;
                    float duration = ferment ? FermentSeconds : RestSeconds;
                    Progress = ProgressOf(duration);
                    if (lid == null) return "Нет крышки";
                    if (heat == null) return "Нет нагрева";
                    if (!lid.LidClosed) return "Закрой крышку (F)";

                    int temp = Mathf.RoundToInt(heat.TemperatureC);
                    ProductDef result;
                    if (ferment)
                    {
                        if (!rotating) return "Крути барабан";
                        if (temp < FermentMinC) return "Подогрей барабан";
                        if (temp > FermentMaxC) return "Остуди барабан";
                        result = Is(liquid.Product, _badWort) ? _badFermented : _fermented;
                    }
                    else
                    {
                        if (!stopped) return "Стоп барабан";
                        if (heat.KvassHeating) return "Убери горелку";
                        if (temp > RestMaxC) return "Дай остыть";
                        result = Is(liquid.Product, _badFermented) ? _badDrink : _drink;
                    }
                    if (result == null) return "Настрой шаг 3";
                    _seconds += dt;
                    if (_seconds < duration)
                    {
                        Progress = ProgressOf(duration);
                        return string.Empty;
                    }

                    int baseStars = Is(liquid.Product, _badFermented) ? 4 : 5;
                    if (liquid.Cook > 0) baseStars = Mathf.Min(baseStars, Mathf.Max(1, Mathf.RoundToInt(liquid.Cook / 51f)));
                    byte quality = ferment ? liquid.Cook : (byte)(51 * baseStars);
                    Convert(cw, liquid, result, FoodState.Poured, quality);
                    CurrentStage = ferment ? Stage.Rest : Stage.Ready;
                    Progress = 0;
                    return ferment ? "Стоп барабан" : "Рычаг слива (F)";
                }

                private string TickReady(Cookware cw, BagView liquid, bool closed, bool drainOpen, float dt)
                {
                    if (!closed || drainOpen) _vented = true;
                    if (_vented)
                    {
                        CurrentStage = Stage.Ready;
                        Progress = 100;
                        if (_lostToBurst >= 0) return $"Крышку сорвало. Потеряно {_lostToBurst} порц. Остаток можно разлить.";
                        if (_pressurePenalty > 0) return "Пена сброшена. Рычаг слива (F).";
                        return "Рычаг слива (F)";
                    }

                    _sealedSeconds += dt;
                    float criticalAt = ReadySeconds + OverfermentSeconds;
                    int penalty = _sealedSeconds >= criticalAt ? 2 : _sealedSeconds >= ReadySeconds ? 1 : 0;
                    if (penalty > _pressurePenalty)
                    {
                        byte cook = (byte)(51 * Mathf.Max(1, DrinkStars(liquid) - (penalty - _pressurePenalty)));
                        int count = cw.ServerTake(liquid.Product, liquid.Count);
                        cw.ServerAddPinch(liquid.Product, liquid.State, count, cook, false);
                        _pressurePenalty = penalty;
                    }
                    if (penalty == 2)
                    {
                        CurrentStage = Stage.Critical;
                        Progress = Percent(_sealedSeconds - criticalAt, CriticalSeconds);
                        return "Крышку вот-вот сорвёт";
                    }
                    if (penalty == 1)
                    {
                        CurrentStage = Stage.Overfermented;
                        Progress = Percent(_sealedSeconds - ReadySeconds, OverfermentSeconds);
                        return "Открой крышку или слив (F), чтобы сбросить пену";
                    }
                    CurrentStage = Stage.Ready;
                    Progress = Percent(_sealedSeconds, ReadySeconds);
                    return "Разлей или открой крышку, пока не перебродил";
                }

                internal int Vent(Cookware cw, out ushort spilled, out int lost)
                {
                    spilled = 0;
                    lost = 0;
                    if (_vented || cw.ViewCount != 1) return 0;
                    BagView liquid = cw.GetView(0);
                    if (liquid.Product != _product || !IsDrink(liquid.Product)) return 0;
                    _vented = true;
                    int pressure = _pressurePenalty;
                    if (pressure == 2)
                    {
                        spilled = liquid.Product;
                        lost = cw.ServerTake(spilled, liquid.Count / 2);
                        _lostToBurst = lost;
                    }
                    CurrentStage = Stage.Ready;
                    Progress = 100;
                    return pressure;
                }

                private static byte Percent(float seconds, float duration) =>
                    (byte)Mathf.Min(100, Mathf.FloorToInt(seconds * 100f / duration));

                private byte ProgressOf(float duration) => (byte)Mathf.Min(99, Mathf.FloorToInt(_seconds / duration * 100f));

                private void Convert(Cookware cw, BagView liquid, ProductDef result, FoodState state, byte? cook = null)
                {
                    int count = cw.ServerTake(liquid.Product, liquid.Count);
                    byte quality = cook ?? liquid.Cook;
                    if (result == _slop) cw.ServerAddContent(result.Id, state, count, quality, true);
                    else cw.ServerAddPinch(result.Id, state, count, quality, false);
                    Reset(result.Id, cw.CountOf(result.Id));
                }

                private void Reset(ushort product, int count)
                {
                    _product = product;
                    _count = count;
                    _seconds = _openHeatSeconds = 0f;
                    _sealedSeconds = 0f;
                    _pressurePenalty = 0;
                    _vented = false;
                    _lostToBurst = -1;
                    if (!Is(product, _slop)) _spoiledByLid = false;
                }
            }

            internal static void Build(List<CookRecipeDef> list)
            {
                FoodDatabase db = Db();
                _rusks = _wort = _badWort = _fermented = _badFermented = _drink = _badDrink = _slop = _legacySlop = null;
                if (db == null || db.Table == null) return;
                _rusks = FindExact(db, Rusks.ToLowerInvariant());
                _wort = FindExact(db, Wort.ToLowerInvariant());
                _badWort = FindExact(db, BadWort.ToLowerInvariant());
                _fermented = FindExact(db, Fermented.ToLowerInvariant());
                _badFermented = FindExact(db, BadFermented.ToLowerInvariant());
                _drink = FindExact(db, Title.ToLowerInvariant());
                _badDrink = FindExact(db, BadDrink.ToLowerInvariant());
                _slop = FindExact(db, LiquidSlop.ToLowerInvariant());
                _legacySlop = FindExact(db, Slop.ToLowerInvariant());
                ProductDef water = FindExact(db, "вода"), sugar = FindExact(db, "сахар");
                ProductDef yeast = FindExact(db, Yeast.ToLowerInvariant());
                if (_rusks == null || _wort == null || _badWort == null || water == null || sugar == null || yeast == null) return;
                AddAuto(list, Title, r => MixRecipe(r, Title, water, sugar, yeast, _wort, false));
                AddAuto(list, BadWort, r => MixRecipe(r, BadWort, water, sugar, yeast, _badWort, true));
            }

            private static CookRecipeDef MixRecipe(CookRecipeDef recipe, string title, ProductDef water, ProductDef sugar,
                ProductDef yeast, ProductDef output, bool bad)
            {
                Plain(recipe, title, water, 1f, CookUnit.Portion, bad ? BadTolerance : Tolerance);
                recipe.Ingredients.Add(new CookRecipeDef.Ingredient { Product = _rusks, Amount = RusksPerWater, Unit = CookUnit.Portion, MinPortions = 1 });
                recipe.Ingredients.Add(new CookRecipeDef.Ingredient { Product = sugar, Amount = SugarPerWater, Unit = CookUnit.Portion, MinPortions = 1 });
                recipe.Ingredients.Add(new CookRecipeDef.Ingredient { Product = yeast, Amount = YeastPerWater, Unit = CookUnit.Dose, MinPortions = 1 });
                recipe.IsMistake = bad;
                recipe.FailsToSlop = !bad;
                recipe.Result = output;
                recipe.Steps.Add(new CookRecipeDef.Step { Kind = CookStepKind.KvassMix, Seconds = MixSeconds, VolumeK = 1f });
                return recipe;
            }
        }

        private static void BuildKvassDefaults(List<CookRecipeDef> list) => Kvass.Build(list);
    }
}
