using System.Linq;
using DV;
using DV.ThingTypes;
using IronSpan.Core;

namespace IronSpan.Cargo
{
    /// <summary>
    /// Iron Span's custom cargos. They are defined as Custom Cargo packs (cargo.json files under
    /// Mods/IronSpan/Cargo/); Custom Cargo registers them when Iron Span loads. This class looks them up
    /// and tells mod cargo apart from vanilla cargo.
    /// </summary>
    internal static class IronSpanCargo
    {
        /// <summary>Every Iron Span cargo id starts with this, so the Save Guard can recognise mod cargo by id alone.</summary>
        public const string IdPrefix = "IronSpan_";

        public const string MoltenIron = IdPrefix + "MoltenIron";
        public const string DemolitionCharges = IdPrefix + "DemolitionCharges";
        public const string RefractoryBrick = IdPrefix + "RefractoryBrick";

        private static bool _visualsPatched;

        public static bool IsModCargo(CargoType_v2 cargo) => cargo != null && cargo.id != null && cargo.id.StartsWith(IdPrefix);

        public static bool IsModCargo(CargoType cargo)
        {
            if (cargo == CargoType.None) return false;
            return IsModCargo(Find(cargo));
        }

        public static CargoType_v2 Find(string id) => Globals.G.Types.cargos.FirstOrDefault(c => c.id == id);

        public static CargoType_v2 Find(CargoType v1) => Globals.G.Types.cargos.FirstOrDefault(c => c.v1 == v1);

        /// <summary>
        /// Spike stand-in for real models: until we have a molten-metal model bundle, show the vanilla
        /// iron ore load on hoppers so a loaded car is visibly loaded. Runs once per game start.
        /// </summary>
        public static void EnsurePlaceholderVisuals()
        {
            if (_visualsPatched) return;
            var molten = Find(MoltenIron);
            var ore = Find("IronOre");
            if (molten == null || ore == null || molten.loadableCarTypes == null) return;

            bool changed = false;
            foreach (var info in molten.loadableCarTypes)
            {
                if (info.cargoPrefabVariants != null && info.cargoPrefabVariants.Length > 0) continue;
                var orePrefabs = ore.GetCargoPrefabsForCarType(info.carType);
                if (orePrefabs == null || orePrefabs.Length == 0) continue;
                info.cargoPrefabVariants = orePrefabs;
                changed = true;
            }

            if (changed)
            {
                Globals.G.Types.RecalculateCaches();
                Log.Info("Molten iron uses the iron ore model as a placeholder.");
            }
            _visualsPatched = true;
        }
    }
}
