using System;
using System.Linq;
using DV;
using HarmonyLib;
using IronSpan.Cargo;
using IronSpan.Core;
using Newtonsoft.Json.Linq;

namespace IronSpan.Save
{
    /// <summary>
    /// The game saves the hazmat map with a count of all cargo types, and refuses the whole map on load when that
    /// count is higher than the game knows. Iron Span's cargos only exist while Iron Span is installed, so the count
    /// is always written without them (they never spill onto the hazmat map). Found by Keith's removal test 2026-12-30.
    /// </summary>
    [HarmonyPatch(typeof(HazmatTileManager), nameof(HazmatTileManager.Serialize))]
    internal static class HazmatCountPatch
    {
        // Layout: 2-byte magic, version byte, tile count (int), cargo type count (int).
        private const int CountOffset = 7;

        private static void Postfix(byte[] __result)
        {
            try
            {
                if (__result == null || __result.Length < CountOffset + 4) return;
                int ours = Globals.G.Types.cargos.Count(IronSpanCargo.IsModCargo);
                if (ours == 0) return;
                int count = BitConverter.ToInt32(__result, CountOffset);
                byte[] fixedCount = BitConverter.GetBytes(Math.Max(0, count - ours));
                Array.Copy(fixedCount, 0, __result, CountOffset, 4);
            }
            catch (Exception e) { Log.Warn("Could not adjust the hazmat cargo count: " + e.Message); }
        }
    }

    internal static class RemovalScrub
    {
        /// <summary>After Prepare for removal: unpaid car debts keep their money but lose the Iron Span cargo type,
        /// which the game can't read once Iron Span is gone (it would skip the whole debt).</summary>
        public static int ScrubDebts(SaveGameData data)
        {
            var ours = Globals.G.Types.cargos.Where(IronSpanCargo.IsModCargo).Select(c => (int)c.v1).ToHashSet();
            if (ours.Count == 0) return 0;
            int n = 0;
            foreach (var key in new[] { "Debt_existing_jobs", "Debt_staged_jobs", "Debt_existing_jobless_cars", "Debt_deleted_jobless_cars", "Debt_deleted_owned_cars" })
            {
                var asArray = data.GetJObjectArray(key);
                JToken root = asArray != null ? (JToken)new JArray(asArray) : data.GetJObject(key);
                if (root == null) continue;
                var hits = root.SelectTokens("$..cargoType").Where(t => t.Type == JTokenType.Integer && ours.Contains((int)t)).ToList();
                if (hits.Count == 0) continue;
                foreach (var t in hits) (t.Parent as JProperty)?.Remove();
                n += hits.Count;
                if (root is JArray arr) data.SetJObjectArray(key, arr.Children<JObject>().ToArray());
                else data.SetJObject(key, (JObject)root);
            }
            if (n > 0) Log.Info($"Removed the Iron Span cargo type from {n} unpaid car debt(s); the debts themselves are kept.");
            return n;
        }
    }
}
