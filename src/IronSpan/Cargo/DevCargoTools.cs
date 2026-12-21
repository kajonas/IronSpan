using System.Linq;
using DV.ThingTypes;
using DV.Utils;
using UnityEngine;

namespace IronSpan.Cargo
{
    /// <summary>Development-only helpers for the cargo spike (buttons in the mod panel).</summary>
    internal static class DevCargoTools
    {
        private const float SearchRadius = 30f;

        public static string LoadMoltenIronIntoNearestHopper()
        {
            var cargo = IronSpanCargo.Find(IronSpanCargo.MoltenIron);
            if (cargo == null) return "Molten Iron isn't registered. Check that Custom Cargo is installed and on.";
            IronSpanCargo.EnsurePlaceholderVisuals();

            var car = NearestCar(c => c.logicCar.CurrentCargoTypeInCar == CargoType.None
                                      && cargo.IsLoadableOnCarType(c.carLivery.parentType));
            if (car == null) return $"No empty hopper within {SearchRadius:0} m of you.";

            car.logicCar.LoadCargo(car.cargoCapacity, cargo.v1);
            return $"Loaded Molten Iron into {car.ID}.";
        }

        public static string UnloadNearestModCargo()
        {
            var car = NearestCar(c => IronSpanCargo.IsModCargo(c.logicCar.CurrentCargoTypeInCar));
            if (car == null) return $"No car with Iron Span cargo within {SearchRadius:0} m of you.";
            car.logicCar.UnloadCargo(car.logicCar.LoadedCargoAmount, car.logicCar.CurrentCargoTypeInCar);
            return $"Unloaded {car.ID}.";
        }

        public static int CountCarsWithModCargo() =>
            SingletonBehaviour<CarSpawner>.Instance.AllCars.Count(c => c != null && c.logicCar != null
                && IronSpanCargo.IsModCargo(c.logicCar.CurrentCargoTypeInCar));

        private static TrainCar NearestCar(System.Func<TrainCar, bool> filter)
        {
            var player = PlayerManager.PlayerTransform;
            if (player == null) return null;
            return SingletonBehaviour<CarSpawner>.Instance.AllCars
                .Where(c => c != null && c.logicCar != null && filter(c))
                .Select(c => (car: c, dist: Vector3.Distance(c.transform.position, player.position)))
                .Where(x => x.dist <= SearchRadius)
                .OrderBy(x => x.dist)
                .Select(x => x.car)
                .FirstOrDefault();
        }
    }
}
