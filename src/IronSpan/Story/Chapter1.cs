using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DV.Logic.Job;
using DV.ThingTypes;
using DV.ThingTypes.TransitionHelpers;
using DV.Utils;
using IronSpan.Core;
using IronSpan.Licenses;
using IronSpan.Save;
using UnityEngine;

namespace IronSpan.Story
{
    /// <summary>A place where the Survey Caboose records a reading.</summary>
    internal sealed class SurveySite
    {
        public string Id;
        public string Name;
        public string Station;   // where to drive, as on the station signs
        public string Spot;      // what to stop at there
        public string YardId;
        /// <summary>True: the site is the station's loading dock (first warehouse machine). False: station centre.</summary>
        public bool AtDock;
        public float Radius;
        public bool Placeholder;
        public Vector3? AbsPos;  // a fixed spot (absolute world position) instead of a station or dock

        public WarehouseMachineController Machine() => WarehouseMachineController.allControllers.FirstOrDefault(m =>
            m != null && m.warehouseMachine?.WarehouseTrack?.ID?.yardId == YardId);

        /// <summary>World position this frame, or null if the station isn't found.</summary>
        public Vector3? Position()
        {
            if (DevSites.TryGet(Id, out var abs)) return abs + SiteMarkers.CurrentMove();
            if (AbsPos.HasValue) return AbsPos.Value + SiteMarkers.CurrentMove();
            var station = StationController.GetStationByYardID(YardId);
            if (station == null) return null;
            if (AtDock)
            {
                var machine = Machine();
                if (machine != null) return machine.transform.position;
            }
            return station.transform.position;
        }
    }

    /// <summary>
    /// Chapter 1, The Survey. Buying Surveyor starts it: a vanilla caboose at City West becomes the Survey
    /// Caboose. Standing it still at a survey site for 60 s records a reading; five readings complete the
    /// chapter and open Heavy Industry and Blasting Certificate.
    /// </summary>
    internal static class Chapter1
    {
        public const float ReadingSeconds = 60f;
        public const float StillSpeed = 0.3f; // m/s, about 1 km/h
        public const string CabooseYard = "CW";

        public static readonly SurveySite[] Sites =
        {
            new SurveySite { Id = "viaduct", Name = "Kestrel Gorge Viaduct", Station = "Military Base", Spot = "the broken viaduct nearby", YardId = "MB", AtDock = false, Radius = 250f,
                // Picked by Keith in game on 2026-12-23 (near edge of the gorge).
                AbsPos = new Vector3(12797.70f, 170.76f, 14859.59f) },
            new SurveySite { Id = "ime_dock", Name = "Iron Ore Mine East loading dock", Station = "Iron Ore Mine East", Spot = "loading dock", YardId = "IME", AtDock = true, Radius = 120f },
            new SurveySite { Id = "sm_dock", Name = "Steel Mill rolling-mill dock", Station = "Steel Mill", Spot = "rolling-mill dock", YardId = "SM", AtDock = true, Radius = 120f },
            new SurveySite { Id = "mf_crane", Name = "Machine Factory heavy crane", Station = "Machine Factory", Spot = "heavy crane", YardId = "MF", AtDock = true, Radius = 120f },
            new SurveySite { Id = "gf_shed", Name = "Goods Factory coating shed", Station = "Goods Factory", Spot = "coating shed", YardId = "GF", AtDock = true, Radius = 120f },
        };

        private static SaveGuard Guard => Main.SaveGuard;
        internal static Chapter1State State => Guard?.State?.Chapter1;

        public static bool IsComplete => State?.Complete == true;
        public static bool IsStarted => State?.Started == true;
        public static int ReadingCount => State?.Readings?.Count ?? 0;

        /// <summary>Site currently being measured and seconds so far (for the panel).</summary>
        public static string MeasuringSite { get; private set; }
        public static float MeasuringSeconds { get; private set; }

        private static Coroutine _tick;
        private static LicenseManager _licenses;

        /// <summary>Called by the Save Guard once cars, jobs and Iron Span licenses are back after a load.</summary>
        public static void OnSessionStart()
        {
            OnSessionEnd();
            _licenses = SingletonBehaviour<LicenseManager>.Instance;
            if (_licenses != null) _licenses.JobLicenseAcquired += OnLicenseAcquired;
            _tick = Runner.Instance.StartCoroutine(Tick());
            // Careers from v0.1.2 and earlier didn't record the caboose's number and track.
            var found = State != null && State.Started && string.IsNullOrEmpty(State.SurveyCabooseNumber) ? FindCaboose() : null;
            if (found != null)
            {
                State.SurveyCabooseNumber = found.ID;
                State.SurveyCabooseTrack = found.logicCar?.CurrentTrack?.ID?.FullDisplayID;
            }
            // Orders kept in the save are recreated before our save data loads, so they first draw blank.
            Licenses.SurveyOrder.RefreshAll();
            if (State != null && State.Started && !State.Complete && FindCaboose() == null)
                Log.Warn("Chapter 1 is running but the Survey Caboose wasn't found. Use 'Respawn Survey Caboose' in the panel.");
            LogSites();
        }

        public static void OnSessionEnd()
        {
            if (_licenses != null) _licenses.JobLicenseAcquired -= OnLicenseAcquired;
            _licenses = null;
            if (_tick != null && Runner.Exists) Runner.Instance.StopCoroutine(_tick);
            _tick = null;
            MeasuringSite = null;
            MeasuringSeconds = 0f;
            SiteMarkers.ClearAll();
        }

        private static void OnLicenseAcquired(JobLicenseType_v2 license)
        {
            if (license != IronSpanLicenses.Surveyor.Type || State == null || State.Started) return;
            Start();
        }

        private static void Start()
        {
            State.Started = true;
            Guard.State.Chapter = Math.Max(Guard.State.Chapter, 1);
            Log.Info("Chapter 1 (The Survey) started.");
            var car = SpawnCaboose(out string where);
            Notify.Show(car != null
                ? $"Operation Iron Span. The DVRA has hired you. An old inspection caboose waits at City West ({where}). Haul it to the five survey sites and stop for 60 seconds at each."
                : "Operation Iron Span. The Survey Caboose could not be placed at City West. Open the Iron Span panel and use 'Respawn Survey Caboose'.", 30f);
        }

        // ---------------- Survey Caboose ----------------

        /// <summary>Surveyor booklet text once the chapter has started: names the caboose and where it was left.
        /// Booklets render their text when printed or reloaded, so this is read at that moment.</summary>
        public static string SurveyorBookletText()
        {
            var st = State;
            if (st == null || !st.Started || string.IsNullOrEmpty(st.SurveyCabooseNumber)) return null;
            return $"Operation Iron Span. Your Survey Caboose is {st.SurveyCabooseNumber}, delivered to City West, " +
                   $"track {st.SurveyCabooseTrack}. Take it to the five survey sites and stop for 60 seconds at each.";
        }

        public static TrainCar FindCaboose()
        {
            string guid = State?.SurveyCabooseGuid;
            if (string.IsNullOrEmpty(guid)) return null;
            return SingletonBehaviour<CarSpawner>.Instance?.AllCars?.FirstOrDefault(c => c != null && c.CarGUID == guid);
        }

        /// <summary>Spawns a vanilla caboose on a free City West storage track and records it as the Survey Caboose.</summary>
        public static TrainCar SpawnCaboose(out string where)
        {
            where = "";
            var station = StationController.GetStationByYardID(CabooseYard);
            var yard = station?.logicStation?.yard;
            var yto = YardTracksOrganizer.Instance;
            if (yard == null || yto == null) { Log.Warn($"Station {CabooseYard} not found; cannot spawn the Survey Caboose."); return null; }

            var livery = TrainCarType.CabooseRed.ToV2();
            var candidates = yard.StorageTracks.Concat(yard.TransferInTracks).Concat(yard.TransferOutTracks)
                .Where(t => yto.IsTrackManagedByOrganizer(t) && yto.GetFreeSpaceOnTrack(t) > 30.0)
                // An empty track first, so the caboose is never boxed in between other cars.
                .OrderByDescending(t => t.OccupiedLength <= 0.01f && (t.GetCarsPartiallyOnTrack()?.Count ?? 0) == 0)
                .ThenByDescending(t => yto.GetFreeSpaceOnTrack(t));
            foreach (var track in candidates)
            {
                if (!RailTrackRegistry.LogicToRailTrack.TryGetValue(track, out var rail) || rail == null) continue;
                var car = SpawnAtTrackEnd(livery, rail, track.length);
                if (car == null) continue;
                State.SurveyCabooseGuid = car.CarGUID;
                State.SurveyCabooseNumber = car.ID;
                State.SurveyCabooseTrack = track.ID?.FullDisplayID;
                where = "track " + track.ID?.FullDisplayID;
                Log.Info($"Survey Caboose spawned: {car.ID} ({car.CarGUID}) on {track.ID?.FullDisplayID}.");
                return car;
            }
            Log.Warn("No free track at City West for the Survey Caboose.");
            return null;
        }

        /// <summary>
        /// Places the caboose near one end of the track, so it's never boxed in between other cars:
        /// on an empty track that's simply an end; on an occupied one it lands beyond the last car.
        /// The game refuses a spot that overlaps a car, so each end is tried in turn.
        /// </summary>
        private static TrainCar SpawnAtTrackEnd(TrainCarLivery livery, RailTrack rail, double length)
        {
            const double EndMargin = 15.0, CarRoom = 14.0;
            var spawner = SingletonBehaviour<CarSpawner>.Instance;
            foreach (double span in new[] { EndMargin, length - EndMargin - CarRoom })
            {
                if (span < 0 || span + CarRoom > length) continue;
                var cars = spawner.SpawnCarTypesOnTrackStrict(new List<TrainCarLivery> { livery }, rail,
                    preventAutoCoupleOnLastcars: true, applyHandbrakeOnLastCars: true, startSpan: span, playerSpawnedCars: true);
                var car = cars?.FirstOrDefault();
                if (car != null) return car;
            }
            return null;
        }

        /// <summary>Panel button: put a new Survey Caboose at City West (removes the old one if it still exists).</summary>
        public static string RespawnCaboose()
        {
            if (State == null) return "Load a career first.";
            if (!State.Started) return "Chapter 1 hasn't started. Buy the Surveyor license first.";
            var old = FindCaboose();
            if (old != null) SingletonBehaviour<CarSpawner>.Instance.DeleteCar(old);
            var car = SpawnCaboose(out string where);
            return car != null ? $"Survey Caboose {car.ID} placed at City West, {where}." : "Could not place the Survey Caboose. Details in Log.txt.";
        }

        // ---------------- readings ----------------

        private static IEnumerator Tick()
        {
            var wait = new WaitForSeconds(0.5f);
            string site = null;
            float seconds = 0f;
            float last = Time.time;
            while (true)
            {
                yield return wait;
                try { SiteMarkers.Update(State); }
                catch (Exception e) { Log.Warn($"Site markers: {e.Message}"); }
                float dt = Time.time - last;
                last = Time.time;
                try
                {
                    var st = State;
                    if (st == null || !st.Started || st.Complete) { site = null; seconds = 0f; continue; }
                    var car = FindCaboose();
                    SurveySite here = null;
                    if (car != null && car.GetAbsSpeed() < StillSpeed)
                        here = Sites.FirstOrDefault(s => !st.Readings.Contains(s.Id) && DistanceTo(s, car) <= s.Radius);
                    if (here == null)
                    {
                        if (site != null && seconds >= 2f)
                            Notify.Show("Reading interrupted: the Survey Caboose moved or left the site. Stop again to restart the 60 seconds.", 6f);
                        site = null;
                        seconds = 0f;
                    }
                    else
                    {
                        if (site != here.Id)
                        {
                            site = here.Id;
                            seconds = 0f;
                            Notify.Show($"Survey Caboose at {here.Name}. Hold still for {ReadingSeconds:0} seconds to record a reading.", 6f);
                        }
                        float before = seconds;
                        seconds += dt;
                        foreach (float mark in new[] { 20f, 40f })
                            if (before < mark && seconds >= mark && seconds < ReadingSeconds)
                                Notify.Show($"Recording reading at {here.Name}: {ReadingSeconds - mark:0} seconds left. Keep the caboose still.", 4f);
                        if (seconds >= ReadingSeconds)
                        {
                            Record(here);
                            site = null;
                            seconds = 0f;
                        }
                    }
                    MeasuringSite = site == null ? null : Sites.First(s => s.Id == site).Name;
                    MeasuringSeconds = seconds;
                }
                catch (Exception e)
                {
                    Log.Error("Survey tick failed.", e);
                }
            }
        }

        public static float DistanceTo(SurveySite s, TrainCar car)
        {
            var p = s.Position();
            return p == null || car == null ? float.MaxValue : Vector3.Distance(p.Value, car.transform.position);
        }

        private static void Record(SurveySite site)
        {
            var st = State;
            st.Readings.Add(site.Id);
            Log.Info($"Survey reading recorded: {site.Id} ({st.Readings.Count}/{Sites.Length}).");
            Licenses.SurveyOrder.RefreshAll();
            if (st.Readings.Count < Sites.Length)
            {
                Notify.Show($"Reading recorded: {site.Name}. {st.Readings.Count} of {Sites.Length} sites surveyed.", 10f);
                return;
            }
            st.Complete = true;
            Guard.State.Chapter = Math.Max(Guard.State.Chapter, 2);
            Log.Info("Chapter 1 (The Survey) complete.");
            Notify.Show("Survey complete. The DVRA has its damage report: the collapsed Kestrel Gorge Viaduct, and the docks, crane and shed need to be rebuilt. Heavy Industry and Blasting Certificate are now for sale at the Career Manager.", 15f);
        }

        /// <summary>Test (Keith, 2027-01-01): mark Chapter 1 complete, also on a brand-new career.</summary>
        public static string DevSkip()
        {
            var st = State;
            if (st == null) return "Load a career first.";
            if (st.Complete) return "Chapter 1 is already complete.";
            st.Started = true;
            foreach (var s in Sites) if (!st.Readings.Contains(s.Id)) st.Readings.Add(s.Id);
            st.Complete = true;
            Guard.State.Chapter = Math.Max(Guard.State.Chapter, 2);
            Log.Info("Chapter 1 skipped with the test button (marked complete).");
            Licenses.SurveyOrder.RefreshAll();
            return "Chapter 1 marked complete (all five readings).";
        }

        /// <summary>Test: Chapter 1 back to not started (used when Surveyor is taken back).</summary>
        public static void DevUnstart() { if (Guard?.State != null) { Guard.State.Chapter1 = new Chapter1State(); Licenses.SurveyOrder.RefreshAll(); } }

        /// <summary>Dev: record the next missing reading without driving there.</summary>
        public static string DevRecordNext()
        {
            if (State == null) return "Load a career first.";
            if (!State.Started) return "Chapter 1 hasn't started. Buy the Surveyor license first.";
            var next = Sites.FirstOrDefault(s => !State.Readings.Contains(s.Id));
            if (next == null) return "All readings are already recorded.";
            Record(next);
            return $"Recorded {next.Name} ({ReadingCount}/{Sites.Length}).";
        }

        private static void LogSites()
        {
            var lines = Sites.Select(s =>
            {
                var p = s.Position();
                return $"  {s.Id}: {s.Name} at {s.YardId}{(s.Placeholder ? " (placeholder)" : "")} -> " +
                       (p == null ? "STATION NOT FOUND" : $"world {p.Value} r {s.Radius:0} m");
            });
            Log.Info("Survey sites:\n" + string.Join("\n", lines));
            // How far the fixed spots are from the nearest track: the caboose has to get within the radius.
            foreach (var s in Sites.Where(x => x.AbsPos.HasValue || DevSites.TryGet(x.Id, out _)))
            {
                try
                {
                    var p = s.Position();
                    if (p == null) continue;
                    // Skip road splines (named "Road ..."): only rail a train can use counts.
                    var all = new HashSet<RailTrack>(SingletonBehaviour<RailTrackRegistryBase>.Instance.AllTracks
                        .Where(t => t != null && !t.name.StartsWith("Road", StringComparison.OrdinalIgnoreCase)));
                    var near = RailTrack.GetClosest(p.Value, 0f, all);
                    float d = near.Item2.HasValue ? Vector3.Distance(p.Value, (Vector3)near.Item2.Value.position + SiteMarkers.CurrentMove()) : -1f;
                    Log.Info($"  {s.Id}: nearest rail track {near.Item1?.name} at {d:0} m (reading radius {s.Radius:0} m).");
                }
                catch (Exception e) { Log.Warn($"Nearest track for {s.Id}: {e.Message}"); }
            }
        }

        /// <summary>Prepare for removal: deletes the Survey Caboose. Returns true if one was deleted.</summary>
        public static bool RemoveCaboose()
        {
            var car = FindCaboose();
            if (car == null) return false;
            SingletonBehaviour<CarSpawner>.Instance.DeleteCar(car);
            return true;
        }
    }
}
