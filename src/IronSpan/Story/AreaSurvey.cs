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
            Section(sb, "Vegetation masks near the player", () => VegetationMasks(player.position));
            if (DevSites.TryGet("shop_switch", out var sw)) Section(sb, "Track geometry within 250 m of the steel shop switch spot", () => TrackGeometry(sw, 250f));
            Section(sb, "Track geometry within 120 m of SM-Z1O's buffer end", () => TrackGeometry(new Vector3(7574f, 0f, 7000f), 120f));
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

        /// <summary>Called once after loading: writes the steel shop spur geometry without a button press.</summary>
        /// <summary>Chapter 4: track geometry around the girder crane spur spots Keith picks at the Machine Factory.</summary>
        public static string WriteCraneGeometry()
        {
            try
            {
                if (!DevSites.TryGet("crane_switch", out var sw)) return "Set the girder spur switch spot first.";
                var sb = new StringBuilder();
                Section(sb, "Track geometry within 300 m of the girder spur switch spot", () => TrackGeometry(sw, 300f));
                if (DevSites.TryGet("crane_end", out var end))
                    Section(sb, "Track geometry within 150 m of the girder spur end spot", () => TrackGeometry(end, 150f));
                Section(sb, "Vegetation masks near the girder spur switch spot", () => VegetationMasks(sw + SiteMarkers.CurrentMove()));
                // Keith (2026-12-31): the bumper stood against a house; list buildings near the spur's end (absolute x/z bounds).
                Section(sb, "Objects taller than 2.5 m within 90 m of the girder spur bumper", () => ObjectsNear(new Vector3(2244.24f, 0f, 10489.01f), 90f));
                if (DevSites.TryGet("crane_end", out var mark))
                    Section(sb, "Objects taller than 2.5 m within 60 m of the girder spur end mark", () => ObjectsNear(mark, 60f));
                File.WriteAllText(Path.Combine(Main.Mod.Path, "crane_geometry.txt"), sb.ToString());
                Log.Info("Girder spur geometry written to crane_geometry.txt.");
                return null;
            }
            catch (Exception e) { Log.Warn("Girder spur geometry failed: " + e.Message); return e.Message; }
        }

        /// <summary>Mesh renderers (not track, terrain or plants) whose bounds reach within the radius: name, height and x/z bounds, absolute.</summary>
        private static string ObjectsNear(Vector3 absCentre, float radius)
        {
            var sb = new StringBuilder();
            var move = SiteMarkers.CurrentMove();
            var rows = new List<(float d, string line)>();
            foreach (var r in UnityEngine.Object.FindObjectsOfType<MeshRenderer>())
            {
                if (r == null || !r.enabled) continue;
                var b = r.bounds;
                if (b.size.y < 2.5f || b.size.x > 150f || b.size.z > 150f) continue;
                Vector3 min = b.min - move, max = b.max - move;
                float dx = Mathf.Max(0f, Mathf.Max(min.x - absCentre.x, absCentre.x - max.x));
                float dz = Mathf.Max(0f, Mathf.Max(min.z - absCentre.z, absCentre.z - max.z));
                float d = Mathf.Sqrt(dx * dx + dz * dz);
                if (d > radius) continue;
                string path = (r.transform.parent != null ? r.transform.parent.name + "/" : "") + r.gameObject.name;
                string low = path.ToLowerInvariant();
                if (low.Contains("track") || low.Contains("rail") || low.Contains("tree") || low.Contains("bush") || low.Contains("veg")) continue;
                rows.Add((d, $"  {path}  {d:0.0} m away  height {b.size.y:0.0}  x {min.x:0.0}..{max.x:0.0}  z {min.z:0.0}..{max.z:0.0}"));
            }
            foreach (var row in rows.OrderBy(x => x.d).Take(60)) sb.AppendLine(row.line);
            if (rows.Count == 0) sb.AppendLine("  none");
            return sb.ToString();
        }

        public static void WriteGeometryOnLoad()
        {
            WriteCraneGeometry();
            WriteRouteSurvey();
            try
            {
                if (!DevSites.TryGet("shop_switch", out var sw)) return;
                var sb = new StringBuilder();
                Section(sb, "Track geometry within 250 m of the steel shop switch spot", () => TrackGeometry(sw, 250f));
                Section(sb, "Vegetation masks near the steel shop switch spot", () => VegetationMasks(sw + SiteMarkers.CurrentMove()));
                File.WriteAllText(Path.Combine(Main.Mod.Path, "track_geometry.txt"), sb.ToString());
                Log.Info("Steel shop spur geometry written to track_geometry.txt.");
            }
            catch (Exception e) { Log.Warn("Track geometry failed: " + e.Message); }
        }

        /// <summary>
        /// Chapter 4 design help (Keith, 2027-01-01, test only): rail distance from the girder spur (MF-Z1P) to GF and CP,
        /// and CP to GF, along the track network (switch legs only, no reversing), plus straight-line distance between the
        /// station offices, and every CP and GF track with its length and free room. Writes route_survey.txt.
        /// </summary>
        public static void WriteRouteSurvey()
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine($"Iron Span route survey, {DateTime.Now:yyyy-MM-dd HH:mm}");
                sb.AppendLine("Yards: " + string.Join(", ", RailTrackRegistry.LogicToRailTrack.Keys.Select(t => t?.ID?.yardId).Where(y => y != null).Distinct().OrderBy(y => y)));
                var logicOf = RailTrackRegistry.RailTrackToLogicTrack;
                var all = RailTrackRegistry.LogicToRailTrack.Values.Where(t => t != null).Distinct().ToList();
                foreach (var t in UnityEngine.Object.FindObjectsOfType<RailTrack>()) if (!all.Contains(t)) all.Add(t);
                // Graph nodes: (track, end) with end 0 = start, 1 = end.
                var adj = new Dictionary<(RailTrack, int), List<((RailTrack, int), double)>>();
                void Edge((RailTrack, int) a, (RailTrack, int) b, double w)
                {
                    if (a.Item1 == null || b.Item1 == null) return;
                    if (!adj.TryGetValue(a, out var la)) adj[a] = la = new List<((RailTrack, int), double)>();
                    if (!adj.TryGetValue(b, out var lb)) adj[b] = lb = new List<((RailTrack, int), double)>();
                    la.Add((b, w)); lb.Add((a, w));
                }
                var len = new Dictionary<RailTrack, double>();
                foreach (var t in all)
                {
                    double l = t.GetKinkedPointSet().span;
                    len[t] = l;
                    Edge((t, 0), (t, 1), l);
                    if (t.inJunction == null && t.inBranch?.track != null) Edge((t, 0), (t.inBranch.track, t.inBranch.first ? 0 : 1), 0);
                    if (t.outJunction == null && t.outBranch?.track != null) Edge((t, 1), (t.outBranch.track, t.outBranch.first ? 0 : 1), 0);
                }
                foreach (var j in UnityEngine.Object.FindObjectsOfType<Junction>())
                {
                    if (j.inBranch?.track == null || j.outBranches == null) continue;
                    var trunk = (j.inBranch.track, j.inBranch.first ? 0 : 1);
                    foreach (var b in j.outBranches) if (b?.track != null) Edge(trunk, (b.track, b.first ? 0 : 1), 0);
                }
                string Yard(RailTrack t) => logicOf.TryGetValue(t, out var lt) ? lt?.ID?.yardId : null;
                Dictionary<(RailTrack, int), double> Dijkstra(IEnumerable<RailTrack> from)
                {
                    var dist = new Dictionary<(RailTrack, int), double>();
                    var open = new SortedSet<(double, int, (RailTrack, int))>(Comparer<(double, int, (RailTrack, int))>.Create((x, y) => x.Item1 != y.Item1 ? x.Item1.CompareTo(y.Item1) : x.Item2.CompareTo(y.Item2)));
                    int seq = 0;
                    foreach (var t in from) foreach (var e in new[] { 0, 1 }) { dist[(t, e)] = 0; open.Add((0, seq++, (t, e))); }
                    while (open.Count > 0)
                    {
                        var cur = open.Min; open.Remove(cur);
                        if (cur.Item1 > dist[cur.Item3]) continue;
                        if (!adj.TryGetValue(cur.Item3, out var nb)) continue;
                        foreach (var (n, w) in nb)
                        {
                            double d = cur.Item1 + w;
                            if (!dist.TryGetValue(n, out var old) || d < old - 1e-6) { dist[n] = d; open.Add((d, seq++, n)); }
                        }
                    }
                    return dist;
                }
                string Route(string name, IEnumerable<RailTrack> from, string toYard)
                {
                    var d = Dijkstra(from);
                    var best = d.Where(kv => Yard(kv.Key.Item1) == toYard).OrderBy(kv => kv.Value).FirstOrDefault();
                    if (best.Key.Item1 == null) return $"  {name}: no route found\n";
                    // farthest track of the destination yard too, for a feel of the yard size
                    return $"  {name}: {best.Value / 1000.0:0.0} km by rail to the first {toYard} track ({logicOf[best.Key.Item1]?.ID?.FullDisplayID})\n";
                }
                var mfSpur = all.Where(t => logicOf.TryGetValue(t, out var lt) && lt?.ID?.FullDisplayID == "MF-Z1P").ToList();
                var cp = all.Where(t => Yard(t) == "CP").ToList();
                sb.AppendLine().AppendLine("== Rail distances ==");
                sb.Append(Route("MF girder spur -> GF", mfSpur, "GF"));
                sb.Append(Route("MF girder spur -> CP", mfSpur, "CP"));
                sb.Append(Route("CP -> GF", cp, "GF"));
                sb.AppendLine().AppendLine("== Straight line between station offices ==");
                Vector3? Pos(string id) { var s2 = StationController.GetStationByYardID(id); return s2 != null ? s2.transform.position : (Vector3?)null; }
                foreach (var (a, b) in new[] { ("MF", "GF"), ("MF", "CP"), ("CP", "GF") })
                {
                    var pa = Pos(a); var pb = Pos(b);
                    sb.AppendLine(pa == null || pb == null ? $"  {a}-{b}: station missing" : $"  {a}-{b}: {Vector3.Distance(pa.Value, pb.Value) / 1000f:0.0} km");
                }
                var org = YardTracksOrganizer.Instance;
                foreach (var yid in new[] { "CP", "GF" })
                {
                    sb.AppendLine().AppendLine($"== {yid} tracks (length / free room now) ==");
                    var yard = StationController.GetStationByYardID(yid)?.logicStation?.yard;
                    string Role(DV.Logic.Job.Track t) => yard == null ? "" : yard.TransferInTracks.Contains(t) ? "in" : yard.TransferOutTracks.Contains(t) ? "out" : yard.StorageTracks.Contains(t) ? "storage" : "other";
                    foreach (var lt in RailTrackRegistry.LogicToRailTrack.Keys.Where(t => t?.ID?.yardId == yid).OrderBy(t => t.ID.FullDisplayID))
                    {
                        string free = "";
                        try { free = org != null && org.IsTrackManagedByOrganizer(lt) ? $"{org.GetFreeSpaceOnTrack(lt),6:0} m free" : "not a job track"; } catch { }
                        sb.AppendLine($"  {lt.ID.FullDisplayID,-9} {lt.length,6:0} m  {Role(lt),-7} {free}");
                    }
                }
                var set = GirderLine.SetCarsPublic();
                if (set.Count > 0) sb.AppendLine().AppendLine($"Girder set length (caboose + flatcars, coupler to coupler): {set.Sum(c => c.InterCouplerDistance):0.0} m ({set.Count} cars).");
                File.WriteAllText(Path.Combine(Main.Mod.Path, "route_survey.txt"), sb.ToString());
                Log.Info("Route survey written to route_survey.txt.");
            }
            catch (Exception e) { Log.Warn("Route survey failed: " + e); }
        }

        /// <summary>Every rail track with a point within the radius (absolute x/z): ends, junctions, and points every ~8 m.</summary>
        private static string TrackGeometry(Vector3 absCentre, float radius)
        {
            var sb = new StringBuilder();
            foreach (var rt in UnityEngine.Object.FindObjectsOfType<RailTrack>())
            {
                if (rt == null) continue;
                var ps = rt.GetKinkedPointSet();
                if (ps?.points == null || ps.points.Length == 0) continue;
                bool near = ps.points.Any(p => { var v = (Vector3)p.position; return new Vector2(v.x - absCentre.x, v.z - absCentre.z).sqrMagnitude < radius * radius; });
                if (!near) continue;
                RailTrackRegistry.RailTrackToLogicTrack.TryGetValue(rt, out var logic);
                sb.AppendLine($"  track '{rt.name}' id {logic?.ID?.FullDisplayID ?? "-"} length {ps.span:0.0} m, inJunction {(rt.inJunction != null ? rt.inJunction.name : "-")}, outJunction {(rt.outJunction != null ? rt.outJunction.name : "-")}");
                double next = 0;
                for (int i = 0; i < ps.points.Length; i++)
                {
                    var p = ps.points[i];
                    if (p.span < next && i != ps.points.Length - 1) continue;
                    next = p.span + 8.0;
                    var v = (Vector3)p.position;
                    float yaw = Mathf.Atan2(p.forward.x, p.forward.z) * Mathf.Rad2Deg;
                    sb.AppendLine($"     s {p.span,6:0.0}  {v.x:0.00}, {v.y:0.00}, {v.z:0.00}  yaw {yaw:0.00}");
                }
            }
            foreach (var j in UnityEngine.Object.FindObjectsOfType<Junction>())
            {
                if (j == null) continue;
                Vector3 a = j.transform.position - SiteMarkers.CurrentMove();
                if (new Vector2(a.x - absCentre.x, a.z - absCentre.z).sqrMagnitude > radius * radius) continue;
                sb.AppendLine($"  junction '{j.name}' at {a.x:0.00}, {a.y:0.00}, {a.z:0.00} yaw {j.transform.eulerAngles.y:0.00}, in '{j.inBranch?.track?.name}', out [{string.Join(", ", j.outBranches?.Select(b => b?.track?.name) ?? new string[0])}]");
            }
            return sb.ToString();
        }

        /// <summary>The vegetation system's masks near a point: type, position and public settings, to copy for our spurs.</summary>
        private static string VegetationMasks(Vector3 at)
        {
            var sb = new StringBuilder();
            int shown = 0;
            foreach (var b in UnityEngine.Object.FindObjectsOfType<MonoBehaviour>())
            {
                if (b == null) continue;
                var type = b.GetType();
                if (!type.FullName.StartsWith("AwesomeTechnologies") || !type.Name.Contains("Mask")) continue;
                if ((b.transform.position - at).sqrMagnitude > 200f * 200f) continue;
                if (shown++ >= 6) break;
                Vector3 a = b.transform.position - SiteMarkers.CurrentMove();
                sb.AppendLine($"  {type.FullName} on '{b.gameObject.name}' (parent {(b.transform.parent != null ? b.transform.parent.name : "-")}) at {a.x:0},{a.z:0}, assembly {type.Assembly.GetName().Name}");
                foreach (var f in type.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
                {
                    object v; try { v = f.GetValue(b); } catch { continue; }
                    string text = v is System.Collections.ICollection c ? $"{f.FieldType.Name} count {c.Count}" : (v?.ToString() ?? "null");
                    if (text.Length > 120) text = text.Substring(0, 120);
                    sb.AppendLine($"     {f.Name} = {text}");
                }
            }
            if (shown == 0) sb.AppendLine("  none within 200 m");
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
