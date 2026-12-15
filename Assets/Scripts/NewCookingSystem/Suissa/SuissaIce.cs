using UnityEngine;

namespace CatCooks.Food
{
    internal static class SuissaIce
    {
        internal static int FrozenWater(Cookware vessel)
        {
            SuissaAssets a = SuissaAssets.Get;
            var water=a && a.Water?a.Water:AsianPrep.Get?.Water;
            var ice=a && a.Ice?a.Ice:AsianPrep.Get?.Ice;
            if (!water || !ice || vessel == null || vessel.TotalCount == 0 || vessel.HasLoosePieces) return 0;
            int total = vessel.TotalCount;
            int frozen = 0;
            for (int i = 0; i < vessel.ViewCount; i++)
            {
                BagView view = vessel.GetView(i);
                if (view.Product == water.Id && view.State == FoodState.Frozen) frozen += view.Count;
            }
            return frozen == total ? frozen : 0;
        }

        internal static bool ServerShatter(Cookware vessel)
        {
            int frozen = FrozenWater(vessel);
            if (frozen <= 0 || !vessel.IsServerInitialized) return false;
            SuissaAssets a = SuissaAssets.Get;
            var water=a && a.Water?a.Water:AsianPrep.Get?.Water;
            var crushed=a && a.Ice?a.Ice:AsianPrep.Get?.Ice;
            int ice = vessel.ServerTake(water.Id, frozen);
            return ice > 0 && vessel.ServerAddPinch(crushed.Id, FoodState.Pieces, ice, 0, false) == ice;
        }
    }
}
