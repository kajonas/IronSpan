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
        public const string Girders = IdPrefix + "Girders";

        private static bool _visualsPatched;

        public static bool IsModCargo(CargoType_v2 cargo) => cargo != null && cargo.id != null && cargo.id.StartsWith(IdPrefix);

        public static bool IsModCargo(CargoType cargo)
        {
            if (cargo == CargoType.None) return false;
            return IsModCargo(Find(cargo));
        }

        public static CargoType_v2 Find(string id) => Globals.G.Types.cargos.FirstOrDefault(c => c.id == id);

        public static CargoType_v2 Find(CargoType v1) => Globals.G.Types.cargos.FirstOrDefault(c => c.v1 == v1);

        private static readonly System.Reflection.FieldInfo PrefabCache = typeof(CargoType_v2).GetField("_trainCargoToCargoPrefabs", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        /// <summary>
        /// Each cargo keeps its own car-type-to-load-model table, built the first time the game asks for a model and never
        /// rebuilt (RecalculateCaches doesn't touch it). After changing cargoPrefabVariants, clear it so the game reads the new models.
        /// </summary>
        public static void ResetPrefabCache(CargoType_v2 cargo)
        {
            if (cargo == null) return;
            if (PrefabCache == null) { Log.Warn("CargoType_v2 has no _trainCargoToCargoPrefabs field; new load models may not show."); return; }
            PrefabCache.SetValue(cargo, null);
        }

        /// <summary>
        /// Molten Iron shows the hopper's bulk-load shape (from the iron ore load) re-skinned as glowing marbled
        /// metal (MoltenLook). Runs once per game start.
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
                var orePrefabs = ore.GetCargoPrefabsForCarType(info.carType);
                if (orePrefabs == null || orePrefabs.Length == 0) continue;
                info.cargoPrefabVariants = orePrefabs.Select(MoltenLook.CopyOf).Where(p => p != null).ToArray();
                changed = true;
            }

            if (changed)
            {
                ResetPrefabCache(molten);
                Globals.G.Types.RecalculateCaches();
                Log.Info("Molten iron uses a glowing marbled look on the hopper load.");
            }
            _visualsPatched = true;
        }
    }
}
