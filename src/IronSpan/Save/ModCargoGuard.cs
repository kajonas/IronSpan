using System;
using System.Collections.Generic;
using System.Linq;
using DV.ThingTypes;
using DV.Utils;
using IronSpan.Cargo;
using IronSpan.Core;
using Newtonsoft.Json.Linq;

namespace IronSpan.Save
{
    /// <summary>One vanilla car carrying Iron Span cargo, as remembered in the ironSpan save key.</summary>
    [Serializable]
    public class ModCargoRecord
    {
        public string CarGuid;
        public string CargoId;
        public float Amount;
    }

    /// <summary>
    /// Keeps Iron Span cargo out of the vanilla car data.
    ///
    /// Why: vanilla saves a car's cargo as a number. On load it drops any car whose number it doesn't
    /// recognise, so if Iron Span (or Custom Cargo) were removed, every car carrying our cargo would vanish.
    /// So when the game saves, we write those cars as empty in the vanilla data and remember their cargo
    /// in our own key. When the save loads, the cars spawn empty and we load the cargo back in by car GUID.
    /// </summary>
    internal static class ModCargoGuard
    {
        private const string CarsDataKey = "carsData";
        private const string CarGuidKey = "carGuid";
        private const string LoadedCargoKey = "loadedCargo";
        private const string LoadedCargoModelKey = "loadedCargoModel";

        /// <summary>Called while the game builds a save: strip mod cargo from vanilla car data, return what was stripped.</summary>
        public static List<ModCargoRecord> StripFromVanillaSave(SaveGameData data)
        {
            var records = new List<ModCargoRecord>();
            // The vanilla key is "Cars#<track hash>", not "Cars": always ask the game for it.
            string carsKey = SaveGameKeys.Cars;
            JObject cars = data.GetJObject(carsKey);
            if (cars == null) Log.Warn($"No vanilla car data under '{carsKey}'; nothing to strip.");
            if (cars?[CarsDataKey] is not JArray carsData) return records;

            var liveByGuid = SingletonBehaviour<CarSpawner>.Instance.AllCars
                .Where(c => c != null && c.logicCar != null)
                .GroupBy(c => c.CarGUID)
                .ToDictionary(g => g.Key, g => g.First());

            foreach (var token in carsData)
            {
                if (token is not JObject car) continue;
                int? cargoValue = car.Value<int?>(LoadedCargoKey);
                if (cargoValue == null || cargoValue.Value == 0) continue;

                var cargo = IronSpanCargo.Find((CargoType)cargoValue.Value);
                if (!IronSpanCargo.IsModCargo(cargo)) continue;

                string guid = car.Value<string>(CarGuidKey);
                float amount = liveByGuid.TryGetValue(guid ?? "", out var live) ? live.logicCar.LoadedCargoAmount : 1f;

                car[LoadedCargoKey] = 0;
                car.Remove(LoadedCargoModelKey);
                records.Add(new ModCargoRecord { CarGuid = guid, CargoId = cargo.id, Amount = amount });
            }

            // Write the cleaned array back so the change is definitely in the save.
            data.SetJObject(carsKey, cars);
            return records;
        }

        /// <summary>Called once the save's cars have spawned: put mod cargo back into its cars.</summary>
        public static void RestoreIntoCars(List<ModCargoRecord> records)
        {
            if (records == null || records.Count == 0) return;
            IronSpanCargo.EnsurePlaceholderVisuals();
            GirderLook.EnsureVisuals(); // before any girder car is loaded, or the game shows it empty

            var byGuid = SingletonBehaviour<CarSpawner>.Instance.AllCars
                .Where(c => c != null && c.logicCar != null)
                .GroupBy(c => c.CarGUID)
                .ToDictionary(g => g.Key, g => g.First());

            int restored = 0;
            foreach (var r in records)
            {
                var cargo = IronSpanCargo.Find(r.CargoId);
                if (cargo == null)
                {
                    Log.Warn($"Cargo '{r.CargoId}' is not registered (is Custom Cargo installed?); car {r.CarGuid} stays empty.");
                    continue;
                }
                if (r.CarGuid == null || !byGuid.TryGetValue(r.CarGuid, out var car))
                {
                    Log.Warn($"Car {r.CarGuid} with {r.CargoId} no longer exists; dropping that cargo record.");
                    continue;
                }
                if (car.logicCar.CurrentCargoTypeInCar != CargoType.None)
                {
                    Log.Warn($"Car {car.ID} already holds {car.logicCar.CurrentCargoTypeInCar}; not restoring {r.CargoId}.");
                    continue;
                }
                if (!cargo.IsLoadableOnCarType(car.carLivery.parentType))
                {
                    Log.Warn($"Car {car.ID} can't carry {r.CargoId}; not restoring.");
                    continue;
                }

                float amount = r.Amount > 0 ? Math.Min(r.Amount, car.cargoCapacity) : car.cargoCapacity;
                try { car.logicCar.LoadCargo(amount, cargo.v1); }
                catch (Exception e) { Log.Warn($"Car {car.ID}: loading {r.CargoId} raised {e.GetType().Name} ({e.Message}); the cargo is in, its look may be missing."); }
                restored++;
            }
            Log.Info($"Restored mod cargo into {restored} of {records.Count} car(s).");
        }

        /// <summary>Unload every Iron Span cargo from every car in the world (Prepare for removal).</summary>
        public static int UnloadAllModCargo()
        {
            int count = 0;
            foreach (var car in SingletonBehaviour<CarSpawner>.Instance.AllCars.ToList())
            {
                if (car == null || car.logicCar == null) continue;
                var type = car.logicCar.CurrentCargoTypeInCar;
                if (!IronSpanCargo.IsModCargo(type)) continue;
                car.logicCar.UnloadCargo(car.logicCar.LoadedCargoAmount, type);
                count++;
            }
            return count;
        }
    }
}
