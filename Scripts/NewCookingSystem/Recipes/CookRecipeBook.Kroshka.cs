using UnityEngine;

namespace CatCooks.Food
{
    /// <summary>
    /// КРОШКА-КАРТОШКА С МАСЛОМ И СЫРОМ (набор 1 «Шашлычная смена», гарнир к шашлыку). v174 — шаг 1: расчёт сырья.
    ///
    /// 1 порция ужина = 1 крупная картофелина. Картошку не чистят: моют и запекают целиком в кожуре.
    ///   1. Помыть (брандспойт или ведро с водой)                  → «Картофель чистый»
    ///        ✖ не помыл — «Картошка с песком» (хрустит, потолок 2★)
    ///   2. Завернуть в пенофол → духовка-бочка ~1 игровой час → развернуть → «Картофель печёный» (прут входит мягко)
    ///        ✖ достал рано — «Картошка сырая» (прут не входит, мять нельзя) · без пенофола или передержал — «Картошка-уголь» (потолок 3★)
    ///   3. Надрезать СВЕРХУ вдоль, не до конца (пилой/болгаркой: отпустить, пока полоска глубины в зелёном, ~⅔ клубня)
    ///                                                              → «Картошка надрезанная»
    ///        ✖ прорезал насквозь — две отдельные половинки «Картошка развалилась» (начинить можно, потолок 3★)
    ///   4. Раздвинуть лапами (ПКМ) две «скорлупки» — видна мякоть  → «Картошка раскрытая»
    ///   0. МАСЛО — СВОЁ: сливки в ведро → взбить вибратором 30 с → «Сливочное масло» (рецепт книги, как в пюре).
    ///      Из 1 порции сливок — 1 порция масла. В доставке едут сливки (бидон), а не масло.
    ///   5. В мякоть: сливочное масло 1 порция → размять (отбойник носиком, как пюре) → тёртый сыр 1 порция → перемешать
    ///      + соль (1 доза на 10 картофелин) · укроп (1 доза на 10 — ДЕТАЛЬ С ЧЕРТЕЖА)   → «Крошка-картошка»
    ///        ✖ не размял — «Картошка комом» (потолок 4★) · масла больше 2 порций — «Картошка в масле» (плывёт, потолок 3★)
    ///        ✖ начинял остывшую — сыр не плавится, «Сыр не расплавился» (потолок 4★): начинять горячей, сразу из духовки.
    /// Сыр — головка, пилой на дольки, дольку в измельчитель → тёртый. Здесь только числа (доставка и подсказки);
    /// продукты, механики и карточки рецептов — следующие шаги.
    /// </summary>
    public static partial class CookRecipeBook
    {
        public static class Kroshka
        {
            // ── сырьё (продукты базы) ──
            public const string Potato = "Картофель", Butter = "Сливочное масло", Cream = "Сливки", Cheese = "Сыр твёрдый";
            public const string Salt = "Соль", Dill = "Укроп";

            // ── полуфабрикаты, результат и ошибки (продукты появятся в шаге 2) ──
            public const string Clean = "Картофель чистый", Baked = "Картофель печёный", Notched = "Картошка надрезанная";
            public const string Opened = "Картошка раскрытая", Done = "Крошка-картошка";
            public const string Sandy = "Картошка с песком", RawInside = "Картошка сырая", Coal = "Картошка-уголь";
            public const string Broken = "Картошка развалилась", Lumpy = "Картошка комом", Oily = "Картошка в масле";
            public const string ColdCheese = "Сыр не расплавился";

            // ── пропорции ──
            /// <summary>Картофелин на порцию ужина.</summary>
            public const int PotatoesPerServing = 1;
            /// <summary>Порций масла и тёртого сыра в одну картофелину. Масла больше MaxButter — «в масле».</summary>
            public const float ButterPerPotato = 1f, CheesePerPotato = 1f, MaxButter = 2f;
            /// <summary>Доз соли и укропа на картофелину (1 на 10), не меньше 1.</summary>
            public const float SaltPerPotato = 0.1f, DillPerPotato = 0.1f;
            /// <summary>v175: запекать в духовке-бочке — 1 игровой час (при полном жаре), окно ±35 %: раньше — «недопечено», позже — уголь.</summary>
            public const float BakeSeconds = 109f, BakeWindow = 0.35f;
            /// <summary>v176: сливок на порцию масла (вибратор: ведро сливок → столько же масла).</summary>
            public const float CreamPerButter = 1f;
            /// <summary>Глубина надреза (доля высоты клубня): зелёная зона; глубже CutMax — насквозь.</summary>
            public const float CutMin = 0.5f, CutMax = 0.8f;
            /// <summary>v179: на сколько углубляется надрез за один штрих пилы (и за NotchSeconds работы FoodTool-зоны):
            /// 0.11 → зелёное на 5–7 штрихе, насквозь на 8-м.</summary>
            public const float NotchStep = 0.11f, NotchSeconds = 0.35f;

            /// <summary>Сколько нужно на servings порций — ровно по рецепту, без запаса.</summary>
            public struct Plan
            {
                public int Servings, Potatoes, Butter, Cream, Cheese, Salt, Dill;
                public override string ToString() =>
                    $"{Servings} порц.: картофель {Potatoes} шт. · масло {Butter} порц. (из сливок {Cream}) · сыр тёртый {Cheese} порц. · " +
                    $"соль {Salt} доз · укроп {Dill} доз";
            }

            public static Plan For(int servings)
            {
                var p = new Plan { Servings = Mathf.Max(1, servings) };
                p.Potatoes = p.Servings * PotatoesPerServing;
                p.Butter = Mathf.CeilToInt(p.Potatoes * ButterPerPotato - 0.001f);
                p.Cream = Mathf.CeilToInt(p.Butter * CreamPerButter - 0.001f);
                p.Cheese = Mathf.CeilToInt(p.Potatoes * CheesePerPotato - 0.001f);
                p.Salt = Mathf.Max(1, Mathf.CeilToInt(p.Potatoes * SaltPerPotato - 0.001f));
                p.Dill = Mathf.Max(1, Mathf.CeilToInt(p.Potatoes * DillPerPotato - 0.001f));
                return p;
            }
        }
    }
}
