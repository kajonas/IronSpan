using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DV;
using DV.Logic.Job;
using DV.ThingTypes;
using DV.ThingTypes.TransitionHelpers;
using DV.Utils;
using IronSpan.Core;
using UnityEngine;

namespace IronSpan.Story
{
    /// <summary>
    /// Test only (Keith, 2027-01-01): writes Mods/IronSpan/track_survey.txt with every MF and GF track (length, free
    /// room, cars on it, what each end connects to, vanilla job role) and the real length and weight of stake flatcars,
    /// the caboose and a DE6. Runs 15 s after a save loads, and from the panel button. Changes nothing in the game.
    /// </summary>
    internal static class TrackSurvey
    {
        private static string FilePath => Path.Combine(Main.Mod.Path, "track_survey.txt");

        public static void RunAfterLoad() => Runner.Instance.StartCoroutine(Delayed());

        private static IEnumerator Delayed()
        {
            yield return new WaitForSeconds(15f);
            Run();
        }

        public static string Run()
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine($"Iron Span track survey (test only), {DateTime.Now:yyyy-MM-dd HH:mm}");
                Cars(sb);
                foreach (var y in new[] { "MF", "GF" }) Yard(sb, y);
                try { Platforms(sb); } catch (Exception e) { sb.AppendLine("  MF platform survey failed: " + e); }
                File.WriteAllText(FilePath, sb.ToString());
                Log.Info("Track survey written to track_survey.txt.");
                return "Track survey written (track_survey.txt).";
            }
            catch (Exception e)
            {
                Log.Warn("TRACK SURVEY FAILED: " + e);
                return "Track survey failed: " + e.Message;
            }
        }

        private static void Cars(StringBuilder sb)
        {
            sb.AppendLine().AppendLine("== Car lengths and weights ==");
            var spawner = SingletonBehaviour<CarSpawner>.Instance;
            var girders = Globals.G.Types.cargos.FirstOrDefault(c => c.id == "IronSpan_Girders");
            foreach (var t in new[] { TrainCarType.FlatbedStakes, TrainCarType.CabooseRed, TrainCarType.LocoDiesel })
            {
                try
                {
                    var lv = t.ToV2();
                    var tc = lv.prefab.GetComponent<TrainCar>();
                    float one = spawner.GetTotalCarLiveriesLength(new List<TrainCarLivery> { lv }, includeSeparationBetweenCars: false);
                    float two = spawner.GetTotalCarLiveriesLength(new List<TrainCarLivery> { lv, lv }, includeSeparationBetweenCars: true);
                    float empty = lv.parentType.mass / 1000f;
                    string load = t == TrainCarType.FlatbedStakes && girders != null ? $", girders {girders.massPerUnit * tc.cargoCapacity / 1000f:0.0} t (capacity {tc.cargoCapacity} x {girders.massPerUnit / 1000f:0.0} t)" : "";
                    sb.AppendLine($"  {lv.id}: {one:0.00} m alone, {two - one:0.00} m per extra car in a train (couplers included); empty {empty:0.0} t{load}");
                }
                catch (Exception e) { sb.AppendLine($"  {t}: failed ({e.Message})"); }
            }
            try
            {
                var flat = TrainCarType.FlatbedStakes.ToV2();
                var list = Enumerable.Repeat(flat, 18).ToList(); list.Add(TrainCarType.CabooseRed.ToV2());
                float l19 = spawner.GetTotalCarLiveriesLength(list, includeSeparationBetweenCars: true);
                list.Insert(0, TrainCarType.LocoDiesel.ToV2());
                float l20 = spawner.GetTotalCarLiveriesLength(list, includeSeparationBetweenCars: true);
                sb.AppendLine($"  18 stake flatcars + caboose: {l19:0.0} m; with a DE6 in front: {l20:0.0} m");
            }
            catch (Exception e) { sb.AppendLine($"  train length failed ({e.Message})"); }
        }

        private static string End(RailTrack rt, bool start)
        {
            var j = start ? rt.inJunction : rt.outJunction;
            var b = start ? rt.inBranch : rt.outBranch;
            if (j != null) return $"switch '{j.name}' ({string.Join(" / ", new[] { j.inBranch?.track }.Concat(j.outBranches?.Select(x => x?.track) ?? Enumerable.Empty<RailTrack>()).Where(x => x != null && x != rt).Select(Name))})";
            if (b?.track != null) return Name(b.track);
            return "DEAD END";
        }

        private static string Name(RailTrack t)
        {
            if (t == null) return "-";
            return RailTrackRegistry.RailTrackToLogicTrack.TryGetValue(t, out var lt) && lt?.ID != null && !lt.ID.FullDisplayID.StartsWith("#") ? lt.ID.FullDisplayID : t.name;
        }

        private static void Yard(StringBuilder sb, string yardId)
        {
            sb.AppendLine().AppendLine($"== {yardId} tracks ==");
            var station = StationController.GetStationByYardID(yardId);
            var yard = station?.logicStation?.yard;
            if (yard == null) { sb.AppendLine("  station or yard not found"); return; }
            var wh = new HashSet<Track>(yard.WarehouseMachines?.Select(w => w.WarehouseTrack).Where(t => t != null) ?? Enumerable.Empty<Track>());
            string Role(Track t) => yard.TransferInTracks.Contains(t) ? "in (jobs arrive)" : yard.TransferOutTracks.Contains(t) ? "out (jobs start)" : yard.StorageTracks.Contains(t) ? "storage (jobs)" : wh.Contains(t) ? "loading (warehouse)" : "not in job lists";
            var org = YardTracksOrganizer.Instance;
            var cars = SingletonBehaviour<CarSpawner>.Instance.AllCars.Where(c => c?.logicCar != null).ToList();
            foreach (var lt in RailTrackRegistry.LogicToRailTrack.Keys.Where(t => t?.ID?.yardId == yardId).OrderBy(t => t.ID.FullDisplayID))
            {
                var rt = RailTrackRegistry.LogicToRailTrack[lt];
                string free = "";
                try { free = org != null && org.IsTrackManagedByOrganizer(lt) ? $"{org.GetFreeSpaceOnTrack(lt):0} m free" : "free room n/a"; } catch { free = "free room n/a"; }
                int on = cars.Count(c => c.logicCar.CurrentTrack == lt);
                bool loop = rt.inJunction != null || rt.inBranch?.track != null;
                bool loop2 = rt.outJunction != null || rt.outBranch?.track != null;
                sb.AppendLine($"  {lt.ID.FullDisplayID,-9} {lt.length,6:0} m  {Role(lt),-20} {free}, {on} car(s) on it, {(loop && loop2 ? "CONNECTED BOTH ENDS" : "dead end")}");
                sb.AppendLine($"      start -> {End(rt, true)}; end -> {End(rt, false)}");
            }
        }

        // ---------------- MF platform tracks (Keith, 2027-01-01: staging the girder train on two side tracks) ----------------

        private static List<Vector3> Pts(RailTrack rt, double step = 1.0)
        {
            var ps = rt.GetKinkedPointSet();
            var list = new List<Vector3>();
            if (ps?.points == null) return list;
            double next = 0;
            for (int i = 0; i < ps.points.Length; i++)
            {
                var p = ps.points[i];
                if (p.span < next && i != ps.points.Length - 1) continue;
                next = p.span + step;
                list.Add((Vector3)p.position);
            }
            return list;
        }

        private static float Len(RailTrack rt) => (float)(rt.GetKinkedPointSet()?.span ?? 0);
        private static bool IsLeg(RailTrack rt) => rt.isJunctionTrack || rt.name == "[track through]" || rt.name == "[track diverging]";
        private static string Yard(RailTrack rt) => RailTrackRegistry.RailTrackToLogicTrack.TryGetValue(rt, out var lt) ? lt?.ID?.yardId : null;
        private static string P(Vector3 v) => $"({v.x:0}, {v.z:0})";

        private static string Leg(RailTrack rt)
        {
            if (rt == null) return "-";
            if (!IsLeg(rt)) return Name(rt);
            var j = rt.inJunction ?? rt.outJunction;
            string kind = rt.name.Contains("diverging") ? "DIVERGING leg" : rt.name.Contains("through") ? "THROUGH leg" : "leg";
            var pos = j != null ? j.transform.position - SiteMarkers.CurrentMove() : Vector3.zero;
            string other = j == null ? "" : $"; switch at {P(pos)} joins '{Name(j.inBranch?.track)}' and '{string.Join("' / '", j.outBranches.Where(b => b?.track != null && b.track != rt).Select(b => Name(b.track)))}'";
            var far = rt.inJunction != null ? rt.GetAllOutBranches() : rt.GetAllInBranches();
            string beyond = far != null && far.Count > 0 ? $", then '{Name(far[0].track)}'" : "";
            return $"{kind}{beyond}{other}";
        }

        private static void Platforms(StringBuilder sb)
        {
            sb.AppendLine().AppendLine("== MF platform tracks (left to right looking SOUTH, i.e. east to west) ==");
            var all = SingletonBehaviour<RailTrackRegistryBase>.Instance.AllTracks.Where(t => t != null).ToList();
            var named = all.Where(t => Yard(t) == "MF" && (Name(t).StartsWith("MF-D"))).ToList();
            if (named.Count == 0) { sb.AppendLine("  no MF-D tracks found"); return; }
            var dPts = named.SelectMany(t => Pts(t, 10)).ToList();
            var pts = new Dictionary<RailTrack, List<Vector3>>();
            foreach (var t in all)
            {
                var coarse = Pts(t, 10.0);
                if (!coarse.Any(a => dPts.Any(d => new Vector2(a.x - d.x, a.z - d.z).sqrMagnitude < 70f * 70f))) continue;
                var pp = Pts(t, 1.0);
                if (pp.Count == 0) continue;
                if (pp.Any(a => dPts.Any(d => new Vector2(a.x - d.x, a.z - d.z).sqrMagnitude < 60f * 60f))) pts[t] = pp;
            }
            var d2 = named.FirstOrDefault(t => Name(t).StartsWith("MF-D2")) ?? named[0];
            var d2p = pts[d2];
            float zMid = d2p[d2p.Count / 2].z;
            sb.AppendLine($"  Reference line: z = {zMid:0} (middle of {Name(d2)}). Switch legs are listed under the tracks they join.");
            var cands = pts.Keys.Where(t => !IsLeg(t) && pts[t].Any(a => dPts.Any(d => new Vector2(a.x - d.x, a.z - d.z).sqrMagnitude < 25f * 25f))).ToList();
            var rows = new List<(float x, RailTrack t)>();
            foreach (var t in cands)
            {
                var near = pts[t].OrderBy(a => Mathf.Abs(a.z - zMid)).First();
                rows.Add((Mathf.Abs(near.z - zMid) < 3f ? near.x : float.NaN, t));
            }
            int n = 0;
            foreach (var r in rows.OrderBy(r => float.IsNaN(r.x) ? 1 : 0).ThenByDescending(r => r.x))
            {
                var t = r.t; var pp = pts[t];
                var linked = new HashSet<RailTrack> { t };
                foreach (var b in (t.GetAllInBranches() ?? new List<Junction.Branch>()).Concat(t.GetAllOutBranches() ?? new List<Junction.Branch>())) if (b?.track != null) linked.Add(b.track);
                var others = pts.Keys.Where(o => !linked.Contains(o)).ToList();
                var clear = pp.Select(a => others.All(o => pts[o].All(b => new Vector2(a.x - b.x, a.z - b.z).sqrMagnitude >= 3.6f * 3.6f))).ToList();
                int first = clear.IndexOf(true), last = clear.LastIndexOf(true);
                int best = 0, run = 0; foreach (var c in clear) { run = c ? run + 1 : 0; best = Math.Max(best, run); }
                float len = Len(t); float stepLen = pp.Count > 1 ? len / (pp.Count - 1) : 1f;
                string pos = float.IsNaN(r.x) ? "not at the reference line" : $"#{++n}, x {r.x:0}";
                sb.AppendLine($"  {pos}: '{Name(t)}' ({t.name}) {len:0} m, from {P(pp[0])} to {P(pp[pp.Count - 1])}, vanilla yard {Yard(t) ?? "-"}");
                if (first >= 0)
                    sb.AppendLine($"      clear of other tracks (3.6 m): from {first * stepLen:0} m to {last * stepLen:0} m = {(last - first) * stepLen:0} m (longest unbroken clear stretch {(best - 1) * stepLen:0} m); start end lost {first * stepLen:0} m, far end lost {(pp.Count - 1 - last) * stepLen:0} m");
                else sb.AppendLine("      never clear of other tracks");
                sb.AppendLine($"      start {P(pp[0])} -> {string.Join(" | ", (t.GetAllInBranches() ?? new List<Junction.Branch>()).Select(b => Leg(b.track)))}");
                sb.AppendLine($"      end {P(pp[pp.Count - 1])} -> {string.Join(" | ", (t.GetAllOutBranches() ?? new List<Junction.Branch>()).Select(b => Leg(b.track)))}");
            }
            var spur = all.FirstOrDefault(t => Name(t) == "MF-Z1P");
            sb.AppendLine().AppendLine("== Routes (fewest reversals, then shortest) ==");
            foreach (var t in named.Concat(cands.Where(c => !named.Contains(c))).Distinct())
            {
                if (spur != null && t != spur) sb.AppendLine($"  crane spur -> '{Name(t)}': {Route(spur, x => x == t)}");
            }
            foreach (var t in named.Concat(spur != null ? new[] { spur } : new RailTrack[0]))
                sb.AppendLine($"  '{Name(t)}' -> Goods Factory: {Route(t, x => Yard(x) == "GF" && !IsLeg(x))}");
        }

        /// <summary>Dijkstra over (track, direction); reversing costs a lot, so the fewest reversals win.</summary>
        private static string Route(RailTrack from, Func<RailTrack, bool> goal)
        {
            const float RevCost = 100000f;
            var dist = new Dictionary<(RailTrack, bool), float>();
            var prev = new Dictionary<(RailTrack, bool), (RailTrack, bool)>();
            var open = new SortedSet<(float, int, RailTrack, bool)>(Comparer<(float, int, RailTrack, bool)>.Create((a, b) => a.Item1 != b.Item1 ? a.Item1.CompareTo(b.Item1) : a.Item2.CompareTo(b.Item2)));
            int id = 0;
            void Push((RailTrack, bool) s, float d, (RailTrack, bool)? p)
            {
                if (dist.TryGetValue(s, out var old) && old <= d) return;
                dist[s] = d; if (p.HasValue) prev[s] = p.Value;
                open.Add((d, id++, s.Item1, s.Item2));
            }
            Push((from, true), 0, null); Push((from, false), 0, null);
            (RailTrack, bool)? hit = null;
            while (open.Count > 0)
            {
                var cur = open.Min; open.Remove(cur);
                var s = (cur.Item3, cur.Item4);
                if (dist[s] < cur.Item1) continue;
                if (s.Item1 != from && goal(s.Item1)) { hit = s; break; }
                if (cur.Item1 > 4 * RevCost) break;
                Push((s.Item1, !s.Item2), cur.Item1 + RevCost, s);
                var next = s.Item2 ? s.Item1.GetAllOutBranches() : s.Item1.GetAllInBranches();
                if (next == null) continue;
                foreach (var b in next) if (b?.track != null) Push((b.track, b.first), cur.Item1 + Len(b.track), s);
            }
            if (!hit.HasValue) return "no route found";
            var path = new List<(RailTrack, bool)>();
            for (var s = hit.Value; ; s = prev[s]) { path.Add(s); if (!prev.ContainsKey(s)) break; }
            path.Reverse();
            var words = new List<string>(); int revs = 0; float metres = 0;
            for (int i = 0; i < path.Count; i++)
            {
                var (t, fwd) = path[i];
                if (i > 0 && path[i - 1].Item1 == t) { revs++; words.Add($"REVERSE on '{Name(t)}'"); continue; }
                if (i > 0) metres += Len(t);
                if (IsLeg(t)) { words.Add(t.name.Contains("diverging") ? "(diverging)" : "(through)"); continue; }
                var pp = Pts(t, 50); if (pp.Count == 0) continue;
                var a = fwd ? pp[0] : pp[pp.Count - 1]; var e = fwd ? pp[pp.Count - 1] : pp[0];
                string dir = Mathf.Abs(e.z - a.z) >= Mathf.Abs(e.x - a.x) ? (e.z > a.z ? "north" : "south") : (e.x > a.x ? "east" : "west");
                words.Add(i == 0 ? $"leave '{Name(t)}' heading {dir} from {P(a)}" : $"'{Name(t)}' {dir}");
                if (words.Count > 40) { words.Add("..."); break; }
            }
            return $"{revs} reversal(s), {metres / 1000f:0.0} km: " + string.Join(", ", words);
        }
    }
}
