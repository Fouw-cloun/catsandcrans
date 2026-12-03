using System.Collections.Generic;
using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// ШАШЛЫК (набор 1 «Шашлычная смена»), шаг 1 — МАРИНАД.
    ///
    /// Всё считается от мяса: 1 порция «Свиная шея» = 1 партия рецепта.
    /// Свиная шея — ломти, отпиленные пилой от передней части свиной туши («лопатка с шеей»).
    /// Порций в ломте — по объёму (ShashlikDirector), как у весов и измельчителя.
    ///
    ///   1. В ведро (или ковш, тара до 3 вёдер — большая держит мясо куском, а не порциями):
    ///        свиная шея ●  ·  лук репчатый КОЛЬЦАМИ ½ на порцию мяса (нарезан пилой; целая луковица не в счёт)
    ///        соль 1 доза на 10 мяса · перец чёрный 1 доза на 20 мяса (детали с чертежа — как везде)
    ///        лимон ДОЛЬКАМИ 1 на 10 мяса — ДЕТАЛЬ С ЧЕРТЕЖА; уксус — можно вместо лимона.
    ///   2. Перемешать (миксер-вибратор или отбойник) 3 с → «Мясо в маринаде» (лук и специи вмешались, объём — как у мяса).
    ///   3. Выдержать 2 игровых часа (сам, по времени) → «Шашлык маринованный».
    ///   ✖ Забыл в таре ещё 8 игровых часов → «Шашлык перемаринован» (кислый, рыхлый). Ошибка повара.
    ///   «Мясо в маринаде» — это и есть «не промариновался»: нанизать можно, но потолок ниже (шаг 2).
    /// Мимо пропорций лук ±35 % — рецепт не идёт (подсказка над тарой ▲▼). Бурды нет: мясо не портится от мешания.
    /// </summary>
    public static partial class CookRecipeBook
    {
        public static class Shashlik
        {
            public const string Neck = "Свиная шея", Lemon = "Лимон";
            public const string InMarinade = "Мясо в маринаде", Marinated = "Шашлык маринованный", Over = "Шашлык перемаринован";
            /// <summary>Порций на 1 порцию мяса.</summary>
            public const float OnionPerMeat = 0.5f, LemonPerMeat = 0.1f, SaltDosesPerMeat = 0.1f, PepperDosesPerMeat = 0.05f;
            /// <summary>Допуск лука и рецепта: ±35 %.</summary>
            public const float Tolerance = 0.35f;
            public const float MixSeconds = 3f;
            /// <summary>Игровой час в секундах (день 08:00–19:00 ≈ 20 мин).</summary>
            public const float GameHour = 109f;
            /// <summary>Сколько маринуется (2 игровых часа). Для теста можно уменьшить прямо здесь.</summary>
            public static float MarinateSeconds = 2f * GameHour;
            /// <summary>Сколько ещё можно забыть в таре, пока не перемаринуется (8 игровых часов).</summary>
            public static float OverSeconds = 8f * GameHour;
            /// <summary>Долек в лимоне (FoodWholeSlicer).</summary>
            public const int LemonSlices = 6;
            /// <summary>Порций в ломте шеи — по объёму, но не больше (огромный кусок не заменяет пилу).</summary>
            public const int MaxPortionsPerSlice = 12;

            // ── РАСЧЁТ ПОРЦИЙ (доставка и подсказки) ──
            /// <summary>Порция ужина = 1 шампур. На шампуре 4 куска, кусок — ½ порции мяса → 2 порции шеи на кота.</summary>
            public const int SkewerPieces = 4, PiecesPerPortion = 2;
            public const float MeatPerServing = SkewerPieces / (float)PiecesPerPortion;
            /// <summary>Сколько мяса класть в одно ведро маринада (с луком и специями ведро полное на ~18 из 20).</summary>
            public const int MeatPerBucket = 10;
            /// <summary>Колец в луковице, если префаб не сказал (целая луковица — 4 порции).</summary>
            public const int OnionRingsDefault = 4;

            /// <summary>Сырьё на servings порций (шампуров) — ровно по рецепту маринада, без запаса.</summary>
            public struct Plan
            {
                public int Servings, Meat, Buckets, OnionPortions, Onions, LemonSlices, Lemons, Salt, Pepper;
                public override string ToString() =>
                    $"{Servings} шамп.: шея {Meat} порц. · вёдер маринада {Buckets} · лук {OnionPortions} колец ({Onions} шт.) · " +
                    $"лимон {LemonSlices} дол. ({Lemons} шт.) · соль {Salt} доз · перец {Pepper} доз";
            }

            /// <summary>
            /// Сколько всего нужно на servings шампуров. Соль, перец и лимон — не меньше 1 на ведро (минимум рецепта на тару).
            /// onionRings — колец из одной луковицы (у префаба лука; 0 — по умолчанию 4).
            /// </summary>
            public static Plan For(int servings, int onionRings = 0)
            {
                var p = new Plan { Servings = Mathf.Max(1, servings) };
                p.Meat = Mathf.CeilToInt(p.Servings * MeatPerServing);
                p.Buckets = Mathf.Max(1, Mathf.CeilToInt(p.Meat / (float)MeatPerBucket));
                p.OnionPortions = Mathf.CeilToInt(p.Meat * OnionPerMeat);
                int rings = onionRings > 0 ? onionRings : OnionRingsDefault;
                p.Onions = Mathf.CeilToInt(p.OnionPortions / (float)rings);
                p.LemonSlices = Mathf.Max(p.Buckets, Mathf.CeilToInt(p.Meat * LemonPerMeat));
                p.Lemons = Mathf.CeilToInt(p.LemonSlices / (float)LemonSlices);
                p.Salt = Mathf.Max(p.Buckets, Mathf.CeilToInt(p.Meat * SaltDosesPerMeat));
                p.Pepper = Mathf.Max(p.Buckets, Mathf.CeilToInt(p.Meat * PepperDosesPerMeat));
                return p;
            }
        }

        private static void BuildShashlikDefaults(List<CookRecipeDef> list)
        {
            FoodDatabase db = Db();
            if (db == null || db.Table == null) return;
            ProductDef neck = FindExact(db, Shashlik.Neck.ToLowerInvariant());
            ProductDef inMar = FindExact(db, Shashlik.InMarinade.ToLowerInvariant());
            ProductDef mar = FindExact(db, Shashlik.Marinated.ToLowerInvariant());
            if (neck == null || inMar == null || mar == null) return;                  // меню Шашлык → 1 ещё не нажимали
            ProductDef over = FindExact(db, Shashlik.Over.ToLowerInvariant());
            ProductDef onion = FindExact(db, "лук репчатый");
            if (onion == null) onion = Find(db, "лук репч");
            ProductDef salt = FindExact(db, "соль");
            ProductDef pepper = FindExact(db, "перец чёрный");
            if (pepper == null) pepper = FindExact(db, "перец черный");
            ProductDef lemon = FindExact(db, Shashlik.Lemon.ToLowerInvariant());
            ProductDef vinegar = FindExact(db, "уксус");
            if (vinegar == null) vinegar = Find(db, "уксус");
            if (onion == null)
            {
                if (Log) Debug.LogWarning("[Рецепты] шашлык — нет продукта «Лук репчатый», маринад не собран");
                return;
            }
            AddAuto(list, Shashlik.Marinated, r => ShashlikMarinade(r, neck, onion, salt, pepper, lemon, vinegar, inMar, mar));
            if (over != null) AddAuto(list, Shashlik.Over, r => ShashlikOver(r, mar, over));
            if (Log && (salt == null || pepper == null || lemon == null))
                Debug.LogWarning("[Рецепты] шашлык — без деталей: " + (salt == null ? "Соль " : "") + (pepper == null ? "Перец чёрный " : "") + (lemon == null ? "Лимон" : ""));
        }

        /// <summary>1–3. МАРИНАД: свиная шея + лук кольцами + соль + перец (+ лимон дольками) → перемешать 3 с → выдержать → «Шашлык маринованный».</summary>
        public static CookRecipeDef ShashlikMarinade(CookRecipeDef r, ProductDef neck, ProductDef onion, ProductDef salt, ProductDef pepper,
                                                     ProductDef lemon, ProductDef vinegar, ProductDef inMar, ProductDef mar)
        {
            Plain(r, Shashlik.Marinated, neck, 1f, CookUnit.Portion, Shashlik.Tolerance);
            r.Ingredients.Add(new CookRecipeDef.Ingredient { Product = onion, Amount = Shashlik.OnionPerMeat, Unit = CookUnit.Portion, State = FoodState.Pieces });
            float extra = Shashlik.OnionPerMeat;
            if (salt != null)
            {
                r.Ingredients.Add(new CookRecipeDef.Ingredient { Product = salt, Amount = Shashlik.SaltDosesPerMeat, Unit = CookUnit.Dose, MinPortions = 1, OwnTolerance = 0.5f, MinSlack = 1 });
                extra += Shashlik.SaltDosesPerMeat;
            }
            if (pepper != null)
            {
                r.Ingredients.Add(new CookRecipeDef.Ingredient { Product = pepper, Amount = Shashlik.PepperDosesPerMeat, Unit = CookUnit.Dose, MinPortions = 1, OwnTolerance = 0.5f, MinSlack = 1 });
                extra += Shashlik.PepperDosesPerMeat;
            }
            if (lemon != null)
            {
                // ДЕТАЛЬ С ЧЕРТЕЖА: лимон дольками (уксус — можно вместо). В подсказке не видно, без него рецепт идёт, оценка ниже.
                r.Ingredients.Add(new CookRecipeDef.Ingredient
                {
                    Product = lemon, Alt = vinegar, Amount = Shashlik.LemonPerMeat, Unit = CookUnit.Portion, State = FoodState.Pieces,
                    Secret = true, MinPortions = 1, OwnTolerance = 0.5f, MinSlack = 1,
                });
                extra += Shashlik.LemonPerMeat;
            }
            // лук, соль и лимон вмешиваются в мясо — «Мясо в маринаде» по объёму как мясо
            r.Steps.Add(new CookRecipeDef.Step { Kind = CookStepKind.Mix, Seconds = Shashlik.MixSeconds, Intermediate = inMar, VolumeK = 1f / (1f + extra) });
            r.Steps.Add(new CookRecipeDef.Step { Kind = CookStepKind.Rest, Seconds = Shashlik.MarinateSeconds, VolumeK = 1f });
            r.Result = mar;
            r.FailsToSlop = false;
            return r;
        }

        /// <summary>✖ ПЕРЕМАРИНОВАН — готовый шашлык забыли в таре ещё на 8 игровых часов. Ошибка повара.</summary>
        public static CookRecipeDef ShashlikOver(CookRecipeDef r, ProductDef mar, ProductDef over)
        {
            Plain(r, Shashlik.Over, mar, 1f, CookUnit.Portion, 0f);
            r.OnlyThese = false;
            r.IsMistake = true;
            r.Steps.Add(new CookRecipeDef.Step { Kind = CookStepKind.Rest, Seconds = Shashlik.OverSeconds, VolumeK = 1f });
            r.Result = over;
            return r;
        }
    }
}
