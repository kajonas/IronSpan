using System.Collections.Generic;
using System.Linq;
using DV.Logic.Job;
using HarmonyLib;
using IronSpan.Core;
using UnityEngine;

namespace IronSpan.Tracks
{
    /// <summary>
    /// Development-only: for a short window, makes the vanilla job generator prefer TrackPlacer track
    /// whenever one is among the tracks it may pick, then asks the station to fill its job board.
    /// Inert unless the dev button is pressed.
    /// </summary>
    [HarmonyPatch(typeof(YardTracksOrganizer), nameof(YardTracksOrganizer.FilterOutTracksWithoutRequiredFreeSpace))]
    internal static class DevJobForcing
    {
        private static float _activeUntil = -1f;
        private static int _forcedPicks;

        public static string ForceJobsAtStationsWithOwnTrack()
        {
            int stations = 0;
            foreach (var station in StationController.allStations)
            {
                var yard = station?.logicStation?.yard;
                if (yard == null || station.ProceduralJobsController == null) continue;
                if (!yard.TransferOutTracks.Any(DevTrackTools.IsTrackPlacerTrack)) continue;
                stations++;
                _activeUntil = Time.time + 30f;
                _forcedPicks = 0;
                station.ProceduralJobsController.TryToGenerateJobs();
                Log.Info($"Forcing job generation at {station.stationInfo.YardID} onto TrackPlacer track for 30 s " +
                         $"(jobs now {station.logicStation.availableJobs.Count}/{station.proceduralJobsRuleset?.jobsCapacity}).");
            }
            return stations == 0
                ? "No station has a TrackPlacer track in its outbound list. Try 'Check station job track pools'."
                : "Generating jobs now. Wait about 30 seconds, then press 'Find jobs on TrackPlacer tracks'.";
        }

        /// <summary>Dev only: abandons every job the player has taken, the same way the station waste bin does.</summary>
        public static string AbandonMyJobs()
        {
            var jm = DV.Utils.SingletonBehaviour<JobsManager>.Instance;
            if (jm == null) return "No jobs manager (load a career first).";
            var ids = jm.currentJobs.Select(j => j.ID).ToList();
            jm.AbandonAllJobs();
            Log.Info($"Abandoned {ids.Count} job(s): {string.Join(", ", ids)}");
            return ids.Count == 0 ? "You have no active jobs." : $"Abandoned: {string.Join(", ", ids)}";
        }

        private static void Postfix(ref List<Track> __result)
        {
            if (Time.time > _activeUntil || __result == null) return;
            var own = __result.Where(DevTrackTools.IsTrackPlacerTrack).ToList();
            if (own.Count == 0) return;
            __result = own;
            _forcedPicks++;
            Log.Info($"Job generator steered onto {own[0].ID?.FullDisplayID} (pick {_forcedPicks}).");
        }
    }
}
