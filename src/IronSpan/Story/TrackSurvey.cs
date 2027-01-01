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
    }
}
