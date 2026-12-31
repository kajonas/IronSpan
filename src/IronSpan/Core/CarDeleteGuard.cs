using System;
using System.Linq;
using HarmonyLib;
using IronSpan.Story;

namespace IronSpan.Core
{
    /// <summary>
    /// 2026-12-31: a fast travel hung on the loading screen because vanilla's car clean-up threw a
    /// NullReferenceException in CarSpawner.PrepareTrainCarForDeleting (FastTravelWithoutLocomotive's coroutine died).
    /// This logs which car it was (and whether it was an Iron Span job car), finishes the remaining clean-up steps,
    /// and swallows the error so the deletion and the fast travel carry on.
    /// </summary>
    [HarmonyPatch(typeof(CarSpawner), "PrepareTrainCarForDeleting")]
    internal static class CarDeleteGuard
    {
        private static Exception Finalizer(CarSpawner __instance, TrainCar trainCar, Exception __exception)
        {
            if (__exception == null) return null;
            try
            {
                string hoses = trainCar?.couplers == null ? "-" : string.Join(", ", trainCar.couplers.Select(c =>
                    c == null ? "null" : $"{(c.isFrontCoupler ? "front" : "rear")} coupled {c.IsCoupled()}"));
                bool ours = trainCar?.logicCar != null && ModJobs.IsModJobCar(trainCar.logicCar);
                Log.Warn($"Vanilla car clean-up failed on car {trainCar?.ID ?? "null"} ({trainCar?.carLivery?.id ?? "-"}), logic car {(trainCar?.logicCar != null ? "ok" : "null")}, " +
                         $"Iron Span job car {ours}, couplers [{hoses}]: {__exception.GetType().Name} {__exception.Message}. Finishing the clean-up so the game carries on.");
                try { trainCar?.logicCar?.ClearTracks(); } catch { }
                try { if (trainCar != null) AccessTools.Method(typeof(CarSpawner), "FireCarAboutToBeDeleted")?.Invoke(__instance, new object[] { trainCar }); } catch { }
            }
            catch { }
            return null;
        }
    }
}
