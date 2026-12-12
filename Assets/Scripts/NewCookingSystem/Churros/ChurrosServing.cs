using System.Collections.Generic;
using UnityEngine;

namespace CatCooks.Food
{
    public static class ChurrosServing
    {
        public const int SticksPerServing = 3;
        internal const int SugarPerServing = 1;
        internal static int DipPerServing => FoodUnits.Trowel;

        public static bool IsPlate(Cookware vessel)
        {
            if (vessel == null || vessel.Def == null || vessel.GetComponent<CookwareStomp>() != null) return false;
            return vessel.GetComponent<DessertPlate>() != null || FishServingPlate.Accepts(vessel) ||
                (vessel.Def.Title ?? "").ToLowerInvariant().Contains("тарелка для десерт");
        }

        internal static bool Belongs(ChurroPieceLook stick, Cookware plate) =>
            stick != null && stick.Plate != null && plate != null && stick.Plate == plate.NetworkObject &&
            stick.Piece != null && !stick.Piece.IsHeld && !stick.Piece.IsHeldNet && !stick.Piece.IsConsumed;

        internal static int Count(Cookware plate)
        {
            int count = 0;
            foreach (ChurroPieceLook stick in ChurroPieceLook.All)
                if (Belongs(stick, plate)) count++;
            return count;
        }

        internal static bool IsFirst(ChurroPieceLook target, Cookware plate)
        {
            foreach (ChurroPieceLook stick in ChurroPieceLook.All)
                if (Belongs(stick, plate) && stick.Slot < target.Slot) return false;
            return true;
        }

        internal static void Collect(Cookware plate, List<FoodPiece> pieces)
        {
            foreach (ChurroPieceLook stick in ChurroPieceLook.All)
                if (Belongs(stick, plate) && !pieces.Contains(stick.Piece)) pieces.Add(stick.Piece);
        }

        internal static int SugarOn(Cookware plate) => plate != null && ChurrosFinishAssets.Get?.CinnamonSugar != null
            ? plate.CountOf(ChurrosFinishAssets.Get.CinnamonSugar.Id) : 0;
        internal static int LumpyOn(Cookware plate) => plate != null && ChurrosFinishAssets.Get?.LumpyDip != null
            ? plate.CountOf(ChurrosFinishAssets.Get.LumpyDip.Id) : 0;
        internal static int DipOn(Cookware plate) => plate != null && ChurrosFinishAssets.Get?.Dip != null
            ? plate.CountOf(ChurrosFinishAssets.Get.Dip.Id) + LumpyOn(plate) : 0;

        internal static bool Ready(Cookware plate) =>
            Count(plate) == SticksPerServing && SugarOn(plate) >= SugarPerServing && DipOn(plate) >= DipPerServing &&
            plate.TotalCount == SugarOn(plate) + DipOn(plate);

        internal static int Stars(Cookware plate)
        {
            int count = 0;
            float stars = 0f;
            foreach (ChurroPieceLook stick in ChurroPieceLook.All)
            {
                if (!Belongs(stick, plate)) continue;
                count++;
                FoodPiece piece = stick.Piece;
                if (piece.State == FoodState.Fried)
                    stars += Mathf.Lerp(1f, Mathf.Clamp(piece.Cook / 51f, 1f, 5f), piece.Clean / 100f);
                else if (piece.State != FoodState.Burnt) stars += 1f;
            }
            if (count <= 0) return 0;
            int score = Mathf.RoundToInt(stars / count);
            if (LumpyOn(plate) > 0) score = Mathf.Min(3, score);
            if (SugarOn(plate) == 0) score = Mathf.Min(3, score);
            if (DipOn(plate) < DipPerServing) score = Mathf.Min(2, score);
            return Mathf.Clamp(score, 0, 5);
        }

        internal static bool OwnsPlateCondiment(Cookware plate, ushort product)
        {
            var assets = ChurrosFinishAssets.Get;
            return assets != null && assets.IsCondiment(product) && IsPlate(plate);
        }

        internal static bool OwnPlateArt(Cookware plate) =>
            ChurrosFinishAssets.Get != null && plate != null && plate.TotalCount > 0 &&
            plate.TotalCount == SugarOn(plate) + DipOn(plate) && IsPlate(plate);

        internal static string PlacementIssue(Cookware plate)
        {
            if (!IsPlate(plate) || plate.NetworkObject == null || !plate.NetworkObject.IsSpawned)
                return "Наведи на обеденную или десертную тарелку.";
            if (plate.GetComponentInParent<InteractableItem>() is InteractableItem carrier && carrier.IsHeldNet)
                return "Сначала поставь тарелку на стол.";
            if (plate.TryGetComponent(out KroshkaPlate marker) && marker.InUse) return "Кот уже взял тарелку.";
            if (marker != null && marker.Count > 0 || plate.HasLoosePieces ||
                plate.TryGetComponent(out ShashlikPlate hot) && hot.Meat > 0 ||
                plate.TotalCount != SugarOn(plate) + DipOn(plate) ||
                FriesServingPortion.On(plate) != null || CodFillet.On(plate) != null)
                return "Нужна чистая тарелка для десерта.";
            foreach (TatinPortion tart in TatinPortion.All)
                if (tart != null && tart.Plate == plate.NetworkObject && tart.Piece != null && !tart.Piece.IsConsumed)
                    return "На тарелке уже есть десерт.";
            return null;
        }

        internal static int FreeSlot(Cookware plate)
        {
            int used = 0;
            foreach (ChurroPieceLook stick in ChurroPieceLook.All)
                if (Belongs(stick, plate)) used |= 1 << stick.Slot;
            for (int i = 0; i < SticksPerServing; i++)
                if ((used & (1 << i)) == 0) return i;
            return -1;
        }

        internal static int ServerTop(Cookware plate, ushort product, int offered, byte cook, out string issue)
        {
            issue = PlacementIssue(plate);
            if (issue != null || !plate.IsServerInitialized) return 0;
            var assets = ChurrosFinishAssets.Get;
            if (assets == null || !assets.IsCondiment(product)) return 0;
            if (Count(plate) != SticksPerServing)
            {
                issue = "Сначала положи три чурроса на тарелку.";
                return 0;
            }
            bool sugar = assets.CinnamonSugar.Id == product;
            if (sugar ? SugarOn(plate) >= SugarPerServing : DipOn(plate) >= DipPerServing)
            {
                issue = sugar ? "Корица с сахаром уже на чурросах." : "Шоколад уже на тарелке.";
                return 0;
            }
            return plate.ServerAddPinch(product, sugar ? FoodState.Dust : FoodState.Kneaded, offered, cook, false);
        }

        internal static void ClearIfEmpty(Cookware plate)
        {
            var assets = ChurrosFinishAssets.Get;
            if (plate == null || !plate.IsServerInitialized || assets == null || Count(plate) != 0) return;
            plate.ServerTake(assets.CinnamonSugar.Id, SugarOn(plate));
            plate.ServerTake(assets.Dip.Id, plate.CountOf(assets.Dip.Id));
            plate.ServerTake(assets.LumpyDip.Id, LumpyOn(plate));
        }

        internal static string Hint(Cookware plate)
        {
            int count = Count(plate);
            if (count <= 0) return null;
            int sugar = SugarOn(plate), dip = DipOn(plate);
            string header = $"Чуррос · {count}/{SticksPerServing} палочки · сахар с корицей {sugar}/{SugarPerServing} доз. · шоколад {dip}/{DipPerServing} порц.";
            if (plate.TotalCount != sugar + dip) return header + "\nНа тарелке лишние продукты.";
            if (count < SticksPerServing) return header + "\nПКМ с чурросом по тарелке · положить.";
            if (sugar < SugarPerServing) return header + "\nПКМ мастерком с сахаром и корицей · посыпать.";
            if (dip < DipPerServing) return header + "\nПКМ мастерком с густым шоколадом · выложить рядом.";
            return header + $"\nГотово · {Stars(plate)}★ · отнеси коту.";
        }
    }
}
