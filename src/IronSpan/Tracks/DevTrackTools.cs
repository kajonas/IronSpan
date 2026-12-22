using System.Collections.Generic;
using System.Linq;
using System.Text;
using DV.Logic.Job;
using IronSpan.Core;

namespace IronSpan.Tracks
{
    /// <summary>
    /// Development-only helpers for spike 3: find TrackPlacer track in the world and the jobs that use it.
    /// TrackPlacer names every track it builds with the prefix "[TP]_".
    /// </summary>
    internal static class DevTrackTools
    {
        private const string TrackPlacerPrefix = "[TP]_";

        public static bool IsTrackPlacerTrack(Track logic)
        {
            if (logic == null) return false;
            return RailTrackRegistry.LogicToRailTrack.TryGetValue(logic, out var rail)
                   && rail != null && rail.name.StartsWith(TrackPlacerPrefix);
        }

        /// <summary>Logs every TrackPlacer track and its station track ID (e.g. SM-C1I). Returns a short summary.</summary>
        public static string ListTrackPlacerTracks()
        {
            var sb = new StringBuilder();
            int total = 0, linked = 0;
            foreach (var pair in RailTrackRegistry.LogicToRailTrack)
            {
                var rail = pair.Value;
                if (rail == null || !rail.name.StartsWith(TrackPlacerPrefix)) continue;
                total++;
                string id = pair.Key.ID?.FullID ?? "";
                bool isYard = !string.IsNullOrEmpty(pair.Key.ID?.yardId);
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
                                  + string.Join(", ", own.Select(t => $"{t.role} {t.track.ID?.FullID}").Distinct()));
                }
            }
            Log.Info($"Jobs scanned: {jobs}, using TrackPlacer track: {hits}\n{sb}");
            return $"{hits} of {jobs} current job(s) use TrackPlacer track. Details in Log.txt.";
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
