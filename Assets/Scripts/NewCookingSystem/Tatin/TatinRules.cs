using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using CatCooks.Food.Supply;
using UnityEngine;

namespace CatCooks.Food
{
    public static class TatinRules
    {
        public const int ApplesPerCat = 4;
        public const float BakeSeconds = 60f;
        public const float BakeMinC = 145f, BakeMaxC = 195f;
        internal const float StewSeconds = 30f, BurnC = 205f;
        internal const float WaterPerFlour = .25f, ButterPerFlour = .50f, MixSeconds = 8f;
        private const float FlourPerSaltDose = 12f;

        internal static int Cats()
        {
            var delivery = SupplyDelivery.Instance;
            return Mathf.Clamp(delivery != null ? (delivery.Cats > 0 ? delivery.Cats : delivery.CatsToFeed()) : 12, 1, 200);
        }

        internal static byte Band(float seen, float expected)
        {
            float error = Mathf.Abs(seen - expected) / Mathf.Max(expected, .001f);
            return error <= .25001f ? (byte)5 : error <= .50001f ? (byte)3 : (byte)0;
        }

        internal static int Count(Cookware vessel, ProductDef product) => product != null ? vessel.CountOf(product.Id) : 0;
        // A half portion rounds up for every batch size. The estimate and the mixer use the same targets.
        private static int TargetPortions(float portions) => Mathf.Max(1, Mathf.FloorToInt(portions + .5f));
        private static int ButterTarget(int flour) => TargetPortions(flour * ButterPerFlour);
        private static int WaterTarget(int flour) => TargetPortions(flour * WaterPerFlour);
        private static int SaltTarget(int flour) => TargetPortions(flour / FlourPerSaltDose) * FoodUnits.Dose;

        internal static int DoughForCats(int cats) => cats + ButterTarget(cats) + WaterTarget(cats) + SaltTarget(cats);

        internal readonly struct MixAmount
        {
            public readonly int Have, BestMin, BestMax, UsableMin, UsableMax;
            public readonly CookUnit Unit;

            public MixAmount(int have, int target, CookUnit unit)
            {
                Have = have;
                Unit = unit;
                bool seasoning = unit == CookUnit.Dose;
                int step = seasoning ? FoodUnits.Dose : FoodUnits.PortionsOf(CookUnit.Portion);
                int bestSlack = Mathf.Max(step, target / 4);
                int usableSlack = Mathf.Max(2 * step, target / 2);
                BestMin = Mathf.Max(step, target - bestSlack);
                BestMax = target + bestSlack;
                // Unsalted dough is still usable. Butter and water are required even for a small batch.
                UsableMin = seasoning ? 0 : Mathf.Max(step, target - usableSlack);
                UsableMax = target + usableSlack;
            }

            public byte Grade => Have < UsableMin || Have > UsableMax ? (byte)0 :
                Have < BestMin || Have > BestMax ? (byte)3 : (byte)5;
        }

        internal struct MixContents
        {
            public int Flour, Butter, Water, Salt;
            public ushort Extra;
            public int Dough;
            public byte DoughStars;
            public MixAmount ButterAmount => new MixAmount(Butter, ButterTarget(Flour), CookUnit.Portion);
            public MixAmount WaterAmount => new MixAmount(Water, WaterTarget(Flour), CookUnit.Bucket);
            public MixAmount SaltAmount => new MixAmount(Salt, SaltTarget(Flour), CookUnit.Dose);
            public byte Quality => Extra != 0 ? (byte)0 :
                Math.Min(ButterAmount.Grade, Math.Min(WaterAmount.Grade, SaltAmount.Grade));
        }

        private sealed class MixWork
        {
            internal float Seconds, Last;
            internal int Signature;
        }

        private const string MixTitle = "Песочное тесто";
        internal const float MixIdle = .65f;
        private static readonly ConditionalWeakTable<Cookware, MixWork> Mixing = new();

        // Муку и масло без воды или соли ещё можно использовать для «Ру».
        private static bool IsShortcrust(MixContents mix) =>
            mix.Flour > 0 && mix.Butter > 0 && (mix.Water > 0 || mix.Salt > 0);

        internal static bool TryReadMix(Cookware cw, out MixContents mix)
        {
            mix = default;
            var a = TatinAssets.Get;
            if (cw == null || cw.Def == null || cw.Capacity < FoodUnits.Bucket ||
                a == null || a.Dough == null || a.Flour == null || a.Water == null || a.Butter == null || a.Salt == null)
                return false;

            mix.Dough = Count(cw, a.Dough);
            if (mix.Dough > 0)
            {
                for (int i = 0; i < cw.ViewCount; i++)
                {
                    BagView e = cw.GetView(i);
                    if (e.Product == a.Dough.Id && e.Count > 0)
                    {
                        mix.DoughStars = (byte)Mathf.Clamp(Mathf.RoundToInt(e.Cook / 51f), 1, 5);
                        break;
                    }
                }
                return true;
            }

            mix.Flour = Count(cw, a.Flour);
            if (mix.Flour == 0) return false;
            uint loose = cw.IsServerInitialized ? ReadLoose(cw, a) : cw.TatinMixLoose;
            mix.Butter = Count(cw, a.Butter) + (int)(loose & 0xFFFF);
            if (mix.Butter == 0) return false;
            mix.Water = Count(cw, a.Water);
            mix.Salt = Count(cw, a.Salt);
            if (!IsShortcrust(mix)) return false;

            mix.Extra = (ushort)(loose >> 16);
            for (int i = 0; mix.Extra == 0 && i < cw.ViewCount; i++)
            {
                BagView e = cw.GetView(i);
                if (e.Count > 0 && e.Product != a.Flour.Id && e.Product != a.Water.Id &&
                    e.Product != a.Butter.Id && e.Product != a.Salt.Id)
                    mix.Extra = e.Product;
            }
            return true;
        }

        internal static uint LooseForMix(Cookware cw)
        {
            var a = TatinAssets.Get;
            return a != null && a.Dough != null && a.Butter != null && Count(cw, a.Flour) > 0 &&
                cw.Capacity >= FoodUnits.Bucket ? ReadLoose(cw, a) : 0u;
        }

        private static uint ReadLoose(Cookware cw, TatinAssets a)
        {
            if (!cw.HasLoosePieces) return 0u;
            int butter = 0;
            ushort extra = 0;
            foreach (FoodPiece p in cw.Loose)
            {
                if (p == null || p.IsConsumed || p.IsHeld) continue;
                if (p.ProductId == a.Butter.Id) butter += p.Count;
                else if (extra == 0) extra = p.ProductId;
            }
            return (uint)Mathf.Clamp(butter, 0, ushort.MaxValue) | ((uint)extra << 16);
        }

        internal static string MixHint(Cookware cw, MixContents mix)
        {
            int progress = cw.TatinMixProgress;
            if (mix.Dough > 0)
            {
                string take = "ЛКМ пустой лапой — отломить крупный кусок.";
                var truck = cw.GetComponentInParent<CCConcreteTruckVehicle>();
                if (truck != null && truck.cookware == cw) take += "\nВесь ком — через слив после остановки барабана.";
                string state = mix.DoughStars == 2 ? "перемешано слишком долго" : "готово";
                return $"<b>{MixTitle} · {state} · {mix.DoughStars}★</b>" +
                    (progress > 0 ? $"\nОстанови замес · перемес {progress}%." : "") + "\n" + take;
            }

            string flour = FoodUnits.Describe(mix.Flour, CookUnit.Trowel);
            string recipe = $"<b>{MixTitle}</b> · мука {flour} ({mix.Flour} порц.)\n" +
                "Сливочное масло: " + Amount(mix.ButterAmount) + "\n" +
                "Вода: " + Amount(mix.WaterAmount) + "\n" +
                "Соль: " + Amount(mix.SaltAmount);
            if (mix.Extra != 0)
                recipe += "\nЛишнее: " + (CookRecipeBook.Db()?.Get(mix.Extra)?.Title ?? $"#{mix.Extra}");
            if (progress > 0) recipe += $"\nЗамес {progress}%";
            byte quality = mix.Quality;
            if (mix.Water == 0) return recipe + "\nДобавь воду, чтобы начать замес.";
            if (quality == 0) return recipe + "\nИсправь состав, иначе получится бурда.";
            return progress > 0 ? recipe + $" · до {quality}★" : recipe + $"\nПеремешай без нагрева · до {quality}★.";
        }

        private static string Amount(MixAmount amount)
        {
            string now = FoodUnits.Describe(amount.Have, amount.Unit);
            string min = FoodUnits.Describe(amount.BestMin, amount.Unit);
            string max = FoodUnits.Describe(amount.BestMax, amount.Unit);
            string line = $"{now} · норма {min}–{max}";
            byte grade = amount.Grade;
            if (grade == 5) return line + " ✓";
            bool missing = amount.Have < amount.BestMin;
            int delta = missing ? amount.BestMin - amount.Have : amount.Have - amount.BestMax;
            string action = missing ? "добавить" : "убрать";
            return $"{line} · {action} {FoodUnits.Describe(delta, amount.Unit)}" +
                (grade == 3 ? " для 5★" : " перед замесом");
        }

        internal static ProductDef MixProblem(MixContents mix, out char badge)
        {
            var a = TatinAssets.Get;
            if (mix.Extra != 0)
            {
                badge = 'x';
                return CookRecipeBook.Db()?.Get(mix.Extra);
            }
            if (mix.WaterAmount.Grade == 0)
            {
                badge = mix.Water < mix.WaterAmount.UsableMin ? '+' : '-';
                return a.Water;
            }
            if (mix.ButterAmount.Grade == 0)
            {
                badge = mix.Butter < mix.ButterAmount.UsableMin ? '+' : '-';
                return a.Butter;
            }
            badge = '-'; // Only an excess of salt can make the mix unusable.
            return mix.SaltAmount.Grade == 0 ? a.Salt : null;
        }

        internal static void ServerMix(Cookware cw, CookwareJournal j, MixContents mix, float dt)
        {
            var a = TatinAssets.Get;
            var work = Mixing.GetValue(cw, _ => new MixWork());
            if (j.Recipe != null) j.ResetRecipe();
            if (mix.DoughStars == 2) return;

            int signature = HashCode.Combine(mix.Flour, mix.Butter, mix.Water, mix.Salt, mix.Extra, mix.Dough);
            if (signature != work.Signature || Time.time - work.Last > MixIdle)
            {
                work.Seconds = 0f;
                work.Signature = signature;
            }
            work.Last = Time.time;
            if (mix.Dough == 0 && mix.Water == 0)
            {
                cw.PublishTatinMixProgress(0);
                return;
            }

            work.Seconds += dt;
            if (work.Seconds < MixSeconds)
            {
                cw.PublishTatinMixProgress(Mathf.Clamp(Mathf.FloorToInt(work.Seconds / MixSeconds * 20f) * 5, 1, 95));
                return;
            }

            work.Seconds = 0f;
            cw.PublishTatinMixProgress(0);
            if (mix.Dough > 0)
            {
                int units = cw.ServerTake(a.Dough.Id, mix.Dough);
                if (units > 0) cw.ServerAddPinch(a.Dough.Id, FoodState.Kneaded, units, 2 * 51, false);
                j.LastResult = "Песочное тесто перемесили · не выше 2★";
                return;
            }

            int total = 0;
            while (cw.ViewCount > 0)
            {
                var entry = cw.GetView(cw.ViewCount - 1);
                int taken = cw.ServerTake(entry.Product, entry.Count);
                if (taken <= 0) break;
                total += taken;
            }
            var loose = new List<FoodPiece>();
            foreach (FoodPiece p in cw.Loose)
                if (p != null && !p.IsHeld && !p.IsConsumed) loose.Add(p);
            foreach (FoodPiece p in loose)
            {
                int count = p.Count;
                if (cw.ServerConsumeLoose(p)) total += count;
            }

            byte quality = mix.Quality;
            var result = quality > 0 ? a.Dough : a.Slop;
            if (result != null && total > 0)
                cw.ServerAddContent(result.Id, quality > 0 ? FoodState.Kneaded : result.StartState, total, (byte)(quality * 51), true);
            j.Sync();
            j.ResetRecipe();
            j.Hint = null;
            j.LastResult = quality > 0 ? $"Песочное тесто · {quality}★ · выключи миксер" : "Бурда · пропорции вне допустимого диапазона или лишнее в таре";
        }
    }
}
