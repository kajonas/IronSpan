using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DV.Logic.Job;
using IronSpan.Core;

namespace IronSpan.Tracks
{
    /// <summary>
    /// Development-only helpers for spike 3: find TrackPlacer track in the world and the jobs that use it.
    /// TrackPlacer names every track it builds with the prefix "[TP]_", but renames a track it links to a
    /// station like a vanilla yard track ("[Y]_[SM]_[Z-01-O]"). Those names are read from TrackPlacer's layout
    /// files (the editor's working file and every scene mod's layout.json).
    /// </summary>
    internal static class DevTrackTools
    {
        private const string TrackPlacerPrefix = "[TP]_";

        private static HashSet<string> _linkedNames = new HashSet<string>();

        public static bool IsTrackPlacerTrack(Track logic)
        {
            if (logic == null) return false;
            return RailTrackRegistry.LogicToRailTrack.TryGetValue(logic, out var rail) && IsTrackPlacerRail(rail);
        }

        private static bool IsTrackPlacerRail(RailTrack rail) =>
            rail != null && (rail.name.StartsWith(TrackPlacerPrefix) || _linkedNames.Contains(rail.name));

        /// <summary>Reads the station-linked track names from TrackPlacer layout files under the Mods folder.</summary>
        private static void RefreshLinkedNames()
        {
            var names = new HashSet<string>();
            try
            {
                string modsDir = Path.GetDirectoryName(Main.Mod.Path.TrimEnd('/', '\\'));
                var files = new List<string>();
                string editorFile = Path.Combine(Path.Combine(modsDir, "TrackPlacer"), "placed_tracks.json");
                if (File.Exists(editorFile)) files.Add(editorFile);
                foreach (var dir in Directory.GetDirectories(modsDir))
                {
                    string layout = Path.Combine(dir, "layout.json");
                    if (File.Exists(layout)) files.Add(layout);
                }
                foreach (var file in files)
                {
                    var root = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(file));
                    if (!(root["tracks"] is Newtonsoft.Json.Linq.JArray tracks)) continue;
                    foreach (var t in tracks)
                    {
                        string yard = (string)t["yardId"] ?? "";
                        if (yard.Length == 0) continue;
                        string sub = (string)t["subYard"] ?? "", num = (string)t["number"] ?? "", type = (string)t["trackType"] ?? "";
                        if (int.TryParse(num, out int n)) num = n.ToString("D2");
                        names.Add(new TrackID(yard, sub, num, type).RailTrackGameObjectID);
                    }
                }
            }
            catch (Exception e)
            {
                Log.Warn($"Could not read TrackPlacer layout files: {e.Message}");
            }
            _linkedNames = names;
        }

        /// <summary>Logs every TrackPlacer track and its station track ID (e.g. SM-C1I). Returns a short summary.</summary>
        public static string ListTrackPlacerTracks()
        {
            var sb = new StringBuilder();
            int total = 0, linked = 0;
            RefreshLinkedNames();
            foreach (var pair in RailTrackRegistry.LogicToRailTrack)
            {
                var rail = pair.Value;
                if (!IsTrackPlacerRail(rail)) continue;
                total++;
                string id = pair.Key.ID?.FullDisplayID ?? "";
                bool isYard = pair.Key.ID != null && !pair.Key.ID.IsGeneric();
                if (isYard) linked++;
                sb.AppendLine($"  {rail.name}  ->  {(isYard ? id : "(not linked to a station)")}  length {pair.Key.length:0} m");
            }
            Log.Info($"TrackPlacer tracks: {total}, linked to a station: {linked}\n{sb}");
            return $"{total} TrackPlacer track(s), {linked} linked to a station. Details in Log.txt.";
        }

        /// <summary>Logs every currently generated job that starts or ends on TrackPlacer track. Returns a short summary.</summary>
        public static string ListJobsOnTrackPlacerTracks()
        {
            var sb = new StringBuilder();
            int jobs = 0, hits = 0;
            RefreshLinkedNames();
            foreach (var station in StationController.allStations)
            {
                if (station?.ProceduralJobsController == null) continue;
                foreach (var chain in station.ProceduralJobsController.GetCurrentJobChains())
                {
                    var job = chain?.currentJobInChain;
                    if (job == null) continue;
                    jobs++;
                    var tracks = new List<(string role, Track track)>();
                    foreach (var task in job.tasks) Collect(task, tracks);
                    var own = tracks.Where(t => IsTrackPlacerTrack(t.track)).ToList();
                    if (own.Count == 0) continue;
                    hits++;
                    sb.AppendLine($"  {job.ID} ({job.jobType}, {job.State}) {job.chainData?.chainOriginYardId} -> {job.chainData?.chainDestinationYardId}: "
                                  + string.Join(", ", own.Select(t => $"{t.role} {t.track.ID?.FullDisplayID}").Distinct()));
                }
            }
            Log.Info($"Jobs scanned: {jobs}, using TrackPlacer track: {hits}\n{sb}");
            return $"{hits} of {jobs} current job(s) use TrackPlacer track. Details in Log.txt.";
        }

        /// <summary>
        /// Logs, for each station that has a TrackPlacer track linked to it, the station's outbound and inbound
        /// track lists as the vanilla job generator sees them, with free space. Proves whether our track is
        /// in the pool the generator picks from at random.
        /// </summary>
        public static string CheckStationTrackPools()
        {
            RefreshLinkedNames();
            var yto = YardTracksOrganizer.Instance;
            var sb = new StringBuilder();
            int inPool = 0, ownLinked = 0;
            foreach (var station in StationController.allStations)
            {
                var yard = station?.logicStation?.yard;
                if (yard == null) continue;
                bool hasOwn = yard.GetAllYardTracks().Any(IsTrackPlacerTrack);
                var ownByName = RailTrackRegistry.LogicToRailTrack
                    .Where(p => IsTrackPlacerRail(p.Value) && p.Key.ID != null && p.Key.ID.yardId == station.stationInfo.YardID && !p.Key.ID.IsGeneric())
                    .Select(p => p.Key).ToList();
                if (!hasOwn && ownByName.Count == 0) continue;
                ownLinked += ownByName.Count;
                var rules = station.proceduralJobsRuleset;
                sb.AppendLine($"  {station.stationInfo.YardID}: cars per job {rules?.minCarsPerJob}-{rules?.maxCarsPerJob}, jobs now {station.logicStation.availableJobs.Count}/{rules?.jobsCapacity}");
                void Dump(string label, List<Track> tracks)
                {
                    sb.AppendLine($"    {label} ({tracks.Count}):");
                    foreach (var t in tracks)
                    {
                        bool own = IsTrackPlacerTrack(t);
                        if (own) inPool++;
                        string free = yto != null && yto.IsTrackManagedByOrganizer(t) ? $"{yto.GetFreeSpaceOnTrack(t):0}" : "not managed";
                        sb.AppendLine($"      {(own ? "*" : " ")} {t.ID?.FullDisplayID,-10} length {t.length,5:0} m, free {free}");
                    }
                }
                Dump("Outbound (O)", yard.TransferOutTracks);
                Dump("Inbound (I)", yard.TransferInTracks);
                foreach (var t in ownByName)
                    if (!yard.TransferOutTracks.Contains(t) && !yard.TransferInTracks.Contains(t) && !yard.StorageTracks.Contains(t))
                        sb.AppendLine($"    our track {t.ID.FullDisplayID} is NOT in any of this station's job lists");
            }
            Log.Info($"Station job track pools (* = TrackPlacer track): our linked tracks {ownLinked}, in a job pool {inPool}\n{sb}");
            return $"{inPool} of {ownLinked} linked TrackPlacer track(s) are in a station job pool. Details in Log.txt.";
        }

        private static void Collect(Task task, List<(string, Track)> into)
        {
            if (task == null) return;
            var data = task.GetTaskData();
            if (data.startTrack != null) into.Add(("starts on", data.startTrack));
            if (data.destinationTrack != null) into.Add(("ends on", data.destinationTrack));
            if (data.nestedTasks != null) foreach (var t in data.nestedTasks) Collect(t, into);
        }
    }
}
