using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using IronSpan.Core;
using UnityEngine;

namespace IronSpan.Story
{
    /// <summary>
    /// Chapter 3 groundwork, test only. Writes Mods/IronSpan/area_survey.txt with: every Steel Mill track and its
    /// length (loading tracks included) with each loading machine's track, scene objects near the Steel Mill whose
    /// names suggest a blast furnace or steel shop, and what the vegetation around the player is made of (terrain
    /// trees, terrain detail, or scene objects), so we know how to clear it along the new spurs.
    /// </summary>
    internal static class AreaSurvey
    {
        private static string FilePath => Path.Combine(Main.Mod.Path, "area_survey.txt");

        private static readonly string[] BuildingWords = { "furnace", "blast", "smelt", "stove", "cast", "steel", "mill", "shop", "stack", "chimney", "foundry", "ladle", "torpedo", "industr" };
        private static readonly string[] PlantWords = { "tree", "bush", "shrub", "pine", "spruce", "fir", "birch", "oak", "beech", "veg", "foliage", "grass", "plant", "fern", "brush", "forest" };

        public static string Run()
        {
            var player = PlayerManager.PlayerTransform;
            if (player == null) return "Load a career first.";
            var sb = new StringBuilder();
            sb.AppendLine($"Iron Span area survey, {DateTime.Now:yyyy-MM-dd HH:mm}");
            Vector3 abs = player.position - SiteMarkers.CurrentMove();
            sb.AppendLine($"Player at absolute {abs.x:0.0}, {abs.y:0.0}, {abs.z:0.0}");
            Section(sb, "Steel Mill tracks", SteelMillTracks);
            Section(sb, "Buildings near the Steel Mill", BuildingsNearMill);
            Section(sb, "Vegetation within 60 m of the player", () => Vegetation(player.position));
            File.WriteAllText(FilePath, sb.ToString());
            Log.Info("Area survey written to area_survey.txt.");
            return "Area survey written. Tell Claude it's done.";
        }

        private static void Section(StringBuilder sb, string title, Func<string> body)
        {
            sb.AppendLine().AppendLine("== " + title + " ==");
            try { sb.Append(body()); }
            catch (Exception e) { sb.AppendLine("failed: " + e.Message); }
        }

        private static string SteelMillTracks()
        {
            var sb = new StringBuilder();
            var yard = StationController.GetStationByYardID("SM")?.logicStation?.yard;
            string Role(DV.Logic.Job.Track t) =>
                yard == null ? "" : yard.TransferInTracks.Contains(t) ? "in" : yard.TransferOutTracks.Contains(t) ? "out" : yard.StorageTracks.Contains(t) ? "storage" : "other";
            var tracks = RailTrackRegistry.LogicToRailTrack.Keys.Where(t => t?.ID != null && t.ID.yardId == "SM").OrderBy(t => t.ID.FullDisplayID);
            foreach (var t in tracks)
            {
                var rt = RailTrackRegistry.LogicToRailTrack[t];
                Vector3 a = rt != null ? rt.transform.position - SiteMarkers.CurrentMove() : Vector3.zero;
                sb.AppendLine($"  {t.ID.FullDisplayID,-9} {t.length,6:0} m  ({Mathf.FloorToInt((float)t.length / 18.5f),2} hoppers)  {Role(t),-7} at {a.x:0},{a.z:0}");
            }
            foreach (var m in WarehouseMachineController.allControllers.Where(m => m?.warehouseMachine?.WarehouseTrack?.ID?.yardId == "SM"))
            {
                var wt = m.warehouseMachine.WarehouseTrack;
                var cargos = m.warehouseMachine.SupportedCargoTypes == null ? "" : string.Join(", ", m.warehouseMachine.SupportedCargoTypes);
                Vector3 a = m.transform.position - SiteMarkers.CurrentMove();
                sb.AppendLine($"  loading machine on {wt.ID.FullDisplayID} ({wt.length:0} m) at {a.x:0},{a.z:0}: {cargos}");
            }
            return sb.ToString();
        }

        private static string BuildingsNearMill()
        {
            var sb = new StringBuilder();
            var st = StationController.GetStationByYardID("SM");
            if (st == null) return "Steel Mill not found.\n";
            Vector3 c = st.transform.position;
            var seen = new Dictionary<string, (int n, float d, Vector3 p, float h)>();
            foreach (var r in UnityEngine.Object.FindObjectsOfType<MeshRenderer>())
            {
                if (r == null) continue;
                float d = Vector3.Distance(r.transform.position, c);
                if (d > 700f) continue;
                string name = r.gameObject.name;
                string path = r.transform.parent != null ? r.transform.parent.name + "/" + name : name;
                string low = path.ToLowerInvariant();
                if (!BuildingWords.Any(low.Contains)) continue;
                float h = r.bounds.size.y;
                if (seen.TryGetValue(path, out var v)) seen[path] = (v.n + 1, Mathf.Min(v.d, d), v.p, Mathf.Max(v.h, h));
                else seen[path] = (1, d, r.transform.position - SiteMarkers.CurrentMove(), h);
            }
            foreach (var kv in seen.OrderBy(k => k.Value.d).Take(120))
                sb.AppendLine($"  {kv.Key}  x{kv.Value.n}  {kv.Value.d:0} m from station  height {kv.Value.h:0.0} m  at {kv.Value.p.x:0},{kv.Value.p.z:0}");
            if (seen.Count == 0) sb.AppendLine("  none matched");
            return sb.ToString();
        }

        private static string Vegetation(Vector3 at)
        {
            var sb = new StringBuilder();
            const float R = 60f;
            foreach (var t in Terrain.activeTerrains)
            {
                if (t == null || t.terrainData == null) continue;
                var td = t.terrainData;
                Vector3 o = t.transform.position, s = td.size;
                bool under = at.x >= o.x && at.x <= o.x + s.x && at.z >= o.z && at.z <= o.z + s.z;
                if (!under) continue;
                int near = 0;
                foreach (var ti in td.treeInstances)
                {
                    Vector3 wp = Vector3.Scale(ti.position, s) + o;
                    if ((wp - at).sqrMagnitude < R * R) near++;
                }
                sb.AppendLine($"  terrain {t.name}: {td.treeInstanceCount} tree instances ({near} within {R:0} m), {td.treePrototypes.Length} tree prototypes, {td.detailPrototypes.Length} detail prototypes, drawTrees {t.drawTreesAndFoliage}");
                foreach (var dp in td.detailPrototypes)
                    sb.AppendLine($"    detail: {(dp.prototype != null ? dp.prototype.name : dp.prototypeTexture != null ? dp.prototypeTexture.name : "?")}");
            }
            var groups = new Dictionary<string, (int n, string comps)>();
            foreach (var r in UnityEngine.Object.FindObjectsOfType<Renderer>())
            {
                if (r == null || (r.transform.position - at).sqrMagnitude > R * R) continue;
                string name = r.gameObject.name;
                string key = new string(name.TakeWhile(ch => !char.IsDigit(ch) && ch != '(' ).ToArray()).Trim();
                if (key.Length == 0) key = name;
                string parent = r.transform.parent != null ? r.transform.parent.name : "-";
                key = $"{key}  [parent {parent}] {r.GetType().Name}";
                if (groups.TryGetValue(key, out var g)) groups[key] = (g.n + 1, g.comps);
                else groups[key] = (1, string.Join(",", r.GetComponents<Component>().Select(x => x.GetType().Name).Distinct().Take(8)));
            }
            sb.AppendLine($"  scene renderers within {R:0} m, grouped by name:");
            foreach (var kv in groups.OrderByDescending(k => k.Value.n).Take(80))
            {
                bool plant = PlantWords.Any(kv.Key.ToLowerInvariant().Contains);
                sb.AppendLine($"    {(plant ? "*" : " ")} {kv.Value.n,4} x {kv.Key}  ({kv.Value.comps})");
            }
            // Vegetation drawn by an instancing system has no renderer of its own; list behaviours with telling names.
            var systems = UnityEngine.Object.FindObjectsOfType<MonoBehaviour>()
                .Where(b => b != null && PlantWords.Concat(new[] { "instanc", "scatter", "detail", "lod" }).Any(w => b.GetType().Name.ToLowerInvariant().Contains(w)))
                .GroupBy(b => b.GetType().FullName).Select(g => $"{g.Key} x{g.Count()}");
            sb.AppendLine("  behaviours that may draw vegetation: " + string.Join("; ", systems));
            return sb.ToString();
        }
    }
}
