using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DV.Logic.Job;
using DV.ThingTypes;
using DV.ThingTypes.TransitionHelpers;
using DV.Utils;
using HarmonyLib;
using IronSpan.Cargo;
using IronSpan.Core;
using IronSpan.Licenses;
using IronSpan.Save;
using IronSpan.World;
using UnityEngine;

namespace IronSpan.Story
{
    /// <summary>
    /// Chapter 4, stage 3: the girder line (12-car plan, Keith 2027-01-01). Six empty stake flatcars stand on the girder
    /// spur MF-Z1P; pulling the CRANE panel's lever has the gantry crane set a girder on each. The player parks the loaded
    /// six on the girder loop MF-Z2P (east of the main line south of MF) against the caboose waiting there; a fresh six
    /// appear at the crane. With two loads (12 flatcars) on the loop, ONE oversize girder job goes on the board at the MF
    /// office: MF-Z2P to GF-D5I. Oversize rules: 40 km/h (counted above 45 km/h, 10% of the pay for every 10 s over) and
    /// the caboose must run with the train as the pilot car (otherwise half pay).
    /// </summary>
    internal static class GirderLine
    {
        public const string TaskPrefix = "c4_girder";
        public const string LoopTrackId = "MF-Z2P";
        public const int Layout = 2;
        public const int Flats = 6;
        public const float SpeedLimitKmh = 40f, CountAboveKmh = 45f, LoadSecondsPerCar = 12f;
        public const int PhaseEmpty = 0, PhaseLoaded = 1;

        private static Chapter4State State => Chapter4.State;
        private static bool _busy;
        private static float _nextSpawn, _nextBlockedNote, _nextOffer, _nextSpeedNote, _overRun;
        private static int _shortChecks;
        private static int _flips;
        private static bool _flip = true; // the game places the list from the far end: v0.6.55 put the caboose at the switch end

        /// <summary>True when the caboose is farther from the bumper than the flatcars (the crane site must be built).</summary>
        private static bool CabooseAtSwitchEnd(List<TrainCar> cars)
        {
            if (!CraneSite.Built) return false;
            var cab = cars.FirstOrDefault(c => c.carLivery?.v1 == TrainCarType.CabooseRed);
            if (cab == null) return false;
            float zc = CraneSite.SiteZ(cab.transform.position);
            return cars.Where(c => c != cab).Any(c => CraneSite.SiteZ(c.transform.position) > zc);
        }
        private static readonly Dictionary<string, float> SettledPay = new Dictionary<string, float>();

        public static string Task(Chapter4State st) => TaskPrefix + "1"; // one haul of all the loads
        public static bool HaulReady(Chapter4State st) => st != null && st.GirderLoadsDone >= Chapter4.GirderLoadsNeeded;
        public static int TotalFlats => Flats * Chapter4.GirderLoadsNeeded;
        private static Track Loop => Chapter3.TrackById(LoopTrackId);
        private static CargoType Girders => IronSpanCargo.Find(IronSpanCargo.Girders)?.v1 ?? CargoType.None;
        private static Track Spur => Chapter3.TrackById(CraneSite.TrackId);

        public static void OnSessionStart()
        {
            _busy = false; SettledPay.Clear();
            _nextSpawn = _nextOffer = 0f;
            CraneSite.Pulled = Press;
        }

        public static void OnSessionEnd()
        {
            _busy = false;
            CraneSite.Clear();
        }

        /// <summary>Length of the six flatcars, for placing the panel by the loco end.</summary>
        public static float ExpectedSetLength()
        {
            try
            {
                return SetLiveries().Sum(l => l.prefab.GetComponent<TrainCar>().Bounds.size.z) + 0.6f * Flats;
            }
            catch { return 6 * 18.1f + 4f; }
        }

        private static List<TrainCarLivery> SetLiveries() => Enumerable.Repeat(TrainCarType.FlatbedStakes.ToV2(), Flats).ToList();

        // ---------------- the set ----------------

        /// <summary>The set's cars in saved order: the caboose first, then the flatcars.</summary>
        public static List<TrainCar> SetCars(Chapter4State st)
        {
            if (st?.SetCars == null || st.SetCars.Count == 0) return new List<TrainCar>();
            var all = SingletonBehaviour<CarSpawner>.Instance?.AllCars;
            if (all == null) return new List<TrainCar>();
            var byGuid = new Dictionary<string, TrainCar>();
            foreach (var c in all) if (c != null && c.logicCar != null && st.SetCars.Contains(c.CarGUID)) byGuid[c.CarGUID] = c;
            return st.SetCars.Where(byGuid.ContainsKey).Select(g => byGuid[g]).ToList();
        }

        private static List<TrainCar> ByGuids(IEnumerable<string> guids)
        {
            var list = guids?.ToList() ?? new List<string>();
            if (list.Count == 0) return new List<TrainCar>();
            var all = SingletonBehaviour<CarSpawner>.Instance?.AllCars;
            if (all == null) return new List<TrainCar>();
            var byGuid = new Dictionary<string, TrainCar>();
            foreach (var c in all) if (c != null && c.logicCar != null && list.Contains(c.CarGUID)) byGuid[c.CarGUID] = c;
            return list.Where(byGuid.ContainsKey).Select(g => byGuid[g]).ToList();
        }
        public static TrainCar Caboose(Chapter4State st) => string.IsNullOrEmpty(st?.CabooseGuid) ? null : ByGuids(new[] { st.CabooseGuid }).FirstOrDefault();
        public static List<TrainCar> FlatCars(Chapter4State st) => SetCars(st).Where(c => c.carLivery?.v1 != TrainCarType.CabooseRed).ToList();
        public static List<TrainCar> StagedCars(Chapter4State st) => ByGuids(st?.StagedCars);

        private static bool OnTrack(TrainCar c, Track t) => c?.logicCar != null && (c.logicCar.CurrentTrack == t || c.logicCar.FrontBogieTrack == t || c.logicCar.RearBogieTrack == t);

        private static List<string> CarsOnSpur(IEnumerable<TrainCar> except)
        {
            var track = Spur;
            var skip = new HashSet<TrainCar>(except ?? Enumerable.Empty<TrainCar>());
            if (track == null) return new List<string>();
            return SingletonBehaviour<CarSpawner>.Instance.AllCars.Where(c => c != null && !skip.Contains(c) && OnTrack(c, track)).Select(c => c.ID).ToList();
        }

        private static void KeepSet(Chapter4State st)
        {
            var cars = SetCars(st);
            foreach (var c in cars) c.preventDelete = true;
            foreach (var c in StagedCars(st)) c.preventDelete = true;
            KeepCaboose(st);
            if (cars.Count == Flats && st.GirderPhase == PhaseLoaded && TryStage(st, cars)) return;
            if (HaulReady(st)) return; // all loads are on the loop: no more sets at the crane
            if (cars.Count == Flats) { _shortChecks = 0; return; }
            if (Time.time < _nextSpawn) return;
            _nextSpawn = Time.time + 30f;
            if (ModJobs.IsTaken(Task(st))) return; // never swap cars during a run
            var track = Spur;
            if (track == null) return;
            // Keith (2027-01-01): a save came back with only 4 of the 7 set cars, LOADED, and the line stuck there.
            // A broken set that still stands on the spur with no job taken is now replaced by a fresh empty set.
            if ((st.GirderPhase == PhaseLoaded || ModJobs.Has(Task(st))) && (cars.Count == 0 || cars.Any(c => !OnTrack(c, track)))) return;
            if (cars.Count > 0 && ++_shortChecks < 3) { Log.Warn($"Only {cars.Count} of the {Flats} girder set flatcars found; checking again in 30 s."); return; }
            if (cars.Count > 0)
            {
                _shortChecks = 0;
                Log.Warn($"Only {cars.Count} of the {Flats} girder set flatcars are left ({string.Join(", ", cars.Select(c => c.ID))}, {(st.GirderPhase == PhaseLoaded ? "loaded" : "empty")}); replacing the set with a fresh empty one.");
                cars = SetCars(st);
                foreach (var c in cars) c.preventDelete = false;
                if (cars.Count > 0) SingletonBehaviour<CarSpawner>.Instance.DeleteTrainCars(cars, forceInstantDestroy: true);
                st.SetCars.Clear();
                st.GirderPhase = PhaseEmpty; st.OverSeconds = 0f;
                _nextSpawn = Time.time + 3f;
                return;
            }
            var blockers = CarsOnSpur(null);
            if (blockers.Count > 0)
            {
                Log.Warn($"The girder spur has other cars on it ({string.Join(", ", blockers)}); the girder set waits until it's clear.");
                CraneSite.SetDisplay($"SPUR BLOCKED\n\n{string.Join(", ", blockers)}\non the spur. Move off\nfor the girder set.");
                if (Time.time >= _nextBlockedNote)
                {
                    _nextBlockedNote = Time.time + 300f;
                    Notify.Show($"The girder set (six flatcars) can't be placed: the girder spur ({CraneSite.TrackId}) has other cars on it ({string.Join(", ", blockers)}). Move them off the spur and the set appears within 30 seconds.");
                }
                return;
            }
            var rail = track.RailTrack();
            double span = rail.GetKinkedPointSet().span;
            bool switchAtStart = rail.inBranch != null && rail.inBranch.track != null;
            var liveries = SetLiveries(); // against the bumper
            float trainLen = liveries.Sum(l => l.prefab.GetComponent<TrainCar>().Bounds.size.z) + 0.3f * liveries.Count;
            double start = switchAtStart ? span - 2.5 - trainLen : 2.5;
            if (start < 0) start = 0;
            var spawned = SingletonBehaviour<CarSpawner>.Instance.SpawnCarTypesOnTrackStrict(
                liveries, rail, preventAutoCoupleOnLastcars: false, applyHandbrakeOnLastCars: true, startSpan: start, randomCarOrientation: false);
            if (spawned == null || spawned.Count != liveries.Count)
            {
                if (spawned != null) SingletonBehaviour<CarSpawner>.Instance.DeleteTrainCars(spawned, forceInstantDestroy: true);
                Log.Warn($"Couldn't place the girder set on {CraneSite.TrackId} (track {span:0.0} m, set {trainLen:0.0} m, start {start:0.0} m); trying again in 30 s.");
                return;
            }
            st.SetCars = spawned.Select(c => c.CarGUID).ToList();
            st.GirderPhase = PhaseEmpty; st.OverSeconds = 0f;
            foreach (var c in spawned) c.preventDelete = true;
            CraneSite.SetDisplay(CraneSite.IdleText());
            Log.Info($"Spawned the girder set on {CraneSite.TrackId}: flatcars {string.Join(", ", spawned.Select(c => c.ID))}.");
            Notify.Show($"Six empty stake flatcars (girder load {st.GirderLoadsDone + 1} of {Chapter4.GirderLoadsNeeded}) stand under the gantry crane on the girder spur ({CraneSite.TrackId}). " +
                        "Couple up, keep the train still, and pull the CRANE panel's lever to load the girders.", 15f);
        }

        /// <summary>"Blocked by ..." naming the cars on the girder spur that keep the set from being placed, or null.</summary>
        public static string BlockedText()
        {
            var st = State;
            if (st == null || HaulReady(st) || SetCars(st).Count == Flats) return null;
            var names = CarsOnSpur(SetCars(st));
            return names.Count == 0 ? null : $"Blocked: {string.Join(", ", names)} on the girder spur ({CraneSite.TrackId}); move {(names.Count == 1 ? "it" : "them")} off and the set appears within 30 s.";
        }

        // ---------------- tick (once a second, from Chapter 4) ----------------

        public static void Tick(Chapter4State st)
        {
            // Keith (2026-12-30): mod buildings always stand, dormant until the story lights them.
            var look = st == null || !st.Started || !Chapter4.CraneRepaired(st) ? CraneSite.Look.Broken
                : Chapter4.Stocked(st) || st.Complete ? CraneSite.Look.Working : CraneSite.Look.Repaired;
            CraneSite.Update(look);
            CraneSite.RefreshSlabs();
            if (!Chapter4.GirdersOpen(st)) return;
            if (st.GirderLayout < Layout && !Migrate(st)) return;
            KeepSet(st);
            if (!ReferenceEquals(_carsCheckedFor, st)) { _carsCheckedFor = st; EnsureCarVisuals(st); }
            if (HaulReady(st))
            {
                if (!ModJobs.Has(Task(st)) && Time.time >= _nextOffer) Offer(st);
                if (ModJobs.IsTaken(Task(st))) WatchSpeed(st);
            }
        }

        /// <summary>Once, for saves from the three-load plan: clear the old set and job, and start the 12-car plan.</summary>
        private static bool Migrate(Chapter4State st)
        {
            if (ModJobs.IsTaken(Task(st))) return false; // an old girder job is running: wait until it's done or abandoned
            if (ModJobs.Has(Task(st))) ModJobs.Withdraw(Task(st));
            var old = SetCars(st).Concat(StagedCars(st)).Concat(Caboose(st) != null ? new[] { Caboose(st) } : new TrainCar[0]).Where(c => c != null).Distinct().ToList();
            foreach (var c in old) c.preventDelete = false;
            if (old.Count > 0) SingletonBehaviour<CarSpawner>.Instance.DeleteTrainCars(old, forceInstantDestroy: true);
            st.SetCars.Clear(); st.StagedCars = new List<string>(); st.CabooseGuid = null;
            st.GirderLoadsDone = 0; st.GirderPhase = PhaseEmpty; st.OverSeconds = 0f;
            st.GirderLayout = Layout;
            _nextSpawn = Time.time + 2f;
            Log.Info($"Girder line moved to the 12-car plan: removed the old set ({old.Count} car(s)); a fresh set goes on the spur and the caboose on the girder loop ({LoopTrackId}).");
            return true;
        }

        /// <summary>The pilot caboose waits at the north end of the girder loop, where the first load is pushed against it.</summary>
        private static void KeepCaboose(Chapter4State st)
        {
            var cab = Caboose(st);
            if (cab != null) { cab.preventDelete = true; return; }
            if (Time.time < _nextCaboose) return;
            _nextCaboose = Time.time + 30f;
            var loop = Loop;
            if (loop == null) { Log.Warn($"The girder loop {LoopTrackId} isn't in the game (is the Iron Span track scene installed?); the caboose waits."); return; }
            var rail = loop.RailTrack();
            var spawned = SingletonBehaviour<CarSpawner>.Instance.SpawnCarTypesOnTrackStrict(new List<TrainCarLivery> { TrainCarType.CabooseRed.ToV2() }, rail,
                preventAutoCoupleOnLastcars: true, applyHandbrakeOnLastCars: true, startSpan: CabooseSpan, randomCarOrientation: false);
            if (spawned == null || spawned.Count != 1)
            {
                if (spawned != null) SingletonBehaviour<CarSpawner>.Instance.DeleteTrainCars(spawned, forceInstantDestroy: true);
                Log.Warn($"Couldn't place the pilot caboose on the girder loop {LoopTrackId}; trying again in 30 s.");
                return;
            }
            st.CabooseGuid = spawned[0].CarGUID; spawned[0].preventDelete = true;
            Log.Info($"Pilot caboose {spawned[0].ID} placed at the north end of the girder loop {LoopTrackId}.");
        }
        /// <summary>Metres from the loop track's north end: just clear of the main line (measured 15.5 m).</summary>
        private const double CabooseSpan = 17.0;
        private static float _nextCaboose;

        /// <summary>A loaded six standing still on the girder loop is parked: it joins the staged cars.</summary>
        private static bool TryStage(Chapter4State st, List<TrainCar> cars)
        {
            var loop = Loop;
            if (loop == null || !cars.All(c => c.logicCar.CurrentCargoTypeInCar == Girders && OnTrack(c, loop) && c.GetAbsSpeed() < 0.1f)) return false;
            if (st.StagedCars == null) st.StagedCars = new List<string>();
            st.StagedCars.AddRange(cars.Select(c => c.CarGUID));
            st.SetCars.Clear();
            st.GirderPhase = PhaseEmpty;
            st.GirderLoadsDone++;
            _nextSpawn = Time.time + 5f; _nextOffer = 0f;
            Log.Info($"Girder load {st.GirderLoadsDone} of {Chapter4.GirderLoadsNeeded} parked on the girder loop {LoopTrackId} ({string.Join(", ", cars.Select(c => c.ID))}).");
            CraneSite.SetDisplay(CraneSite.IdleText());
            if (!HaulReady(st))
                Notify.Progress(Chapter4.LicenseName, $"Girder load {st.GirderLoadsDone} of {Chapter4.GirderLoadsNeeded} is parked on the girder loop ({LoopTrackId}). " +
                    $"Six fresh flatcars are waiting under the gantry crane on the girder spur ({CraneSite.TrackId}) for load {st.GirderLoadsDone + 1}.", 15f);
            else
            {
                var why = Offer(st);
                Notify.Progress(Chapter4.LicenseName, $"All {TotalFlats} girder flatcars are on the girder loop ({LoopTrackId}). Couple them up with the caboose at the rear, take the girder job at the Machine Factory office " +
                    $"and run them to the Goods Factory (GF). Oversize rules: no faster than {SpeedLimitKmh:0} km/h (10% of the pay for every 10 s over), and the caboose runs with the train as the pilot car, or the job pays half." +
                    (why != null ? " (The job appears on the board shortly.)" : ""), 20f);
            }
            Chapter4.RefreshOrders();
            return true;
        }

        /// <summary>The girder haul's destination: GF's arrival track D5I (324 m free for the 240 m train).</summary>
        public const string GirderDestTrack = "GF-D5I";

        private static string Offer(Chapter4State st)
        {
            _nextOffer = Time.time + 30f;
            var flats = StagedCars(st);
            if (flats.Count != TotalFlats) return $"only {flats.Count} of the {TotalFlats} girder flatcars are around";
            var mf = StationController.GetStationByYardID(Chapter4.FactoryYard);
            var gf = StationController.GetStationByYardID(Chapter4.GirderDestYard);
            var start = flats[0].logicCar.CurrentTrack ?? Loop ?? Spur;
            var dest = Chapter3.TrackById(GirderDestTrack);
            st.OverSeconds = 0f;
            var why = ModJobs.CreateForCarsTo(Task(st), mf, gf, start, dest, flats, Girders, IronSpanLicenses.OversizeLoad.Flag, wageScale: 1.5f);
            if (why != null) Log.Warn($"Could not offer the girder haul: {why}. Trying again in 30 s.");
            else Log.Info($"Girder haul offered: {flats.Count} flatcars {start?.ID?.FullDisplayID} -> {dest?.ID?.FullDisplayID ?? "GF"}, job {ModJobs.JobFor(Task(st))?.ID}.");
            return why;
        }

        // ---------------- the CRANE panel ----------------

        public static void Press()
        {
            var st = State;
            if (st == null || !st.Started) { Notify.Show("The girder crane is out of service.", 6f); return; }
            if (!Chapter4.CraneRepaired(st)) { Notify.Show("The girder crane is out of service: its hoist gearbox failed. Crane parts are on order (see your Work Order, Oversize Load).", 8f); return; }
            if (!Chapter4.GirdersOpen(st)) { Notify.Show(st.Complete ? "All the girders for the viaduct are delivered." : "The crane works, but the welding shop needs its argon, acetylene and tools before the first girders are ready.", 8f); return; }
            if (_busy) return;
            if (HaulReady(st)) { Notify.Show($"All {TotalFlats} girder flatcars are loaded. Take the girder job at the Machine Factory office and run the train from the girder loop ({LoopTrackId}) to the Goods Factory.", 8f); return; }
            if (st.GirderPhase == PhaseLoaded) { Notify.Show($"These flatcars are already loaded. Park them on the girder loop ({LoopTrackId}), pushed up against the caboose, and six fresh flatcars appear here.", 8f); return; }
            var cars = SetCars(st);
            if (cars.Count != Flats) { Notify.Show("The girder set isn't on the spur yet. " + (BlockedText() ?? "It's being placed; try again in 30 seconds."), 8f); return; }
            var track = Spur;
            var flats = FlatCars(st);
            int on = flats.Count(c => OnTrack(c, track));
            if (on < Flats) { Notify.Show($"Only {on} of the {Flats} flatcars are on the girder spur ({CraneSite.TrackId}). Bring all six under the crane.", 6f); return; }
            if (cars.Any(c => c.GetAbsSpeed() > 0.3f)) { Notify.Show("Stop the train first.", 5f); return; }
            Runner.Instance.StartCoroutine(Load(st, flats));
        }

        private static IEnumerator Load(Chapter4State st, List<TrainCar> flats)
        {
            _busy = true;
            GirderLook.EnsureVisuals();
            var girders = Girders;
            CraneSite.SetDisplay("LOADING GIRDERS\n\nKeep the train still.");
            Notify.Show($"The gantry crane is loading girders onto {Flats} flatcars, about {LoadSecondsPerCar:0} s each, fetching each girder from the stack. Keep the train still.", 8f);
            var order = flats.OrderByDescending(c => CraneSite.SiteZ(c.transform.position)).ToList(); // bumper end first
            int i = 0;
            foreach (var c in order)
            {
                i++;
                if (c == null) continue;
                if (c.logicCar.CurrentCargoTypeInCar == girders) continue;
                if (c.logicCar.CurrentCargoTypeInCar != CargoType.None) TorpedoRuns.EmptyCarPublic(c);
                // Keith (2027-01-01): one pull loads all six. If the set is moving, the crane waits for it to stop and
                // then carries on (no new pull); it gives up only if the flatcars leave the spur.
                bool waited = false;
                while (SetCars(st).Any(x => x != null && x.GetAbsSpeed() > 0.3f))
                {
                    if (!waited) { waited = true; CraneSite.SetDisplay("CRANE WAITING\n\nStop the train to\ncarry on loading."); Notify.Show("The girder set is moving: the crane waits and carries on loading once it stops.", 8f); }
                    if (FlatCars(st).Count(x => OnTrack(x, Spur)) < Flats) break;
                    yield return new WaitForSeconds(0.5f);
                }
                if (c == null || FlatCars(st).Count(x => OnTrack(x, Spur)) < Flats)
                {
                    _busy = false;
                    Runner.Instance.StartCoroutine(CraneSite.Park());
                    CraneSite.SetDisplay(CraneSite.IdleText());
                    Notify.Show("The flatcars left the girder spur, so the crane stopped. Bring all six back under the crane and pull the lever to load the rest.", 8f);
                    yield break;
                }
                bool loaded = false;
                var car = c;
                yield return CraneSite.LoadOne(c.transform.position, c.transform.position.y + 1.25f, LoadSecondsPerCar, () =>
                {
                    if (car == null) return;
                    car.logicCar.LoadCargo(car.cargoCapacity, girders);
                    loaded = true;
                });
                if (!loaded && c != null && c.logicCar.CurrentCargoTypeInCar == girders) loaded = true; // loaded, though a later step threw
                if (!loaded)
                {
                    _busy = false;
                    Runner.Instance.StartCoroutine(CraneSite.Park());
                    CraneSite.SetDisplay(CraneSite.IdleText());
                    Notify.Show("The crane couldn't set the girder on the car. Pull the lever to try again.", 8f);
                    Log.Warn($"Girder not set on {c?.ID} ({i} of {Flats}).");
                    yield break;
                }
                Log.Info($"Girder set on {c.ID} ({i} of {Flats}).");
                CraneSite.SetDisplay($"LOADING GIRDERS\n\nCar {i} of {Flats} loaded");
            }
            yield return CraneSite.Park();
            EnsureCarVisuals(st);
            st.GirderPhase = PhaseLoaded; st.OverSeconds = 0f;
            _overRun = 0f;
            _busy = false;
            Log.Info($"Girder load {st.GirderLoadsDone + 1} of {Chapter4.GirderLoadsNeeded}: loaded.");
            CraneSite.SetDisplay($"ALL {Flats} CARS LOADED\n\nPark them on the\ngirder loop ({LoopTrackId})\nagainst the caboose.");
            Notify.Show($"All {Flats} flatcars carry bridge girders (load {st.GirderLoadsDone + 1} of {Chapter4.GirderLoadsNeeded}). Park them on the girder loop ({LoopTrackId}), east of the main line just south of the Machine Factory: " +
                        "pull them south past the loop's far switch, then push them north into the loop " + (st.GirderLoadsDone == 0 ? "until they couple to the caboose" : "until they couple to the first load") + ", and stop. Keep it gentle: girders are oversize.", 20f);
            Chapter4.RefreshOrders();
        }

        // ---------------- the girders on the cars ----------------


        private static readonly System.Reflection.MethodInfo OnCargoLoadedM = typeof(CargoModelController).GetMethod("OnCargoLoaded", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        private static Chapter4State _carsCheckedFor; // once per loaded save

        /// <summary>
        /// Cause of the empty flatcars (2027-01-01): the game cached the girder cargo's (empty) model list before Iron Span
        /// set its truss, so loaded cars drew nothing. The cache is now reset (IronSpanCargo.ResetPrefabCache). This one-off
        /// check, once per session and after each crane load, redraws any girder car that still has no model, through the
        /// game's own cargo-model code.
        /// </summary>
        private static void EnsureCarVisuals(Chapter4State st)
        {
            var girders = Girders;
            if (girders == CargoType.None) return;
            GirderLook.EnsureVisuals();
            foreach (var c in FlatCars(st))
            {
                if (c == null || c.logicCar == null || c.CargoModelController == null) continue;
                if (c.logicCar.CurrentCargoTypeInCar != girders) continue;
                var old = c.transform.Find("IronSpan_GirderOnCar"); // v0.6.65 stand-in
                if (old != null) UnityEngine.Object.Destroy(old.gameObject);
                if (c.CargoModelController.GetCurrentCargoModel() != null) continue;
                try { OnCargoLoadedM?.Invoke(c.CargoModelController, new object[] { girders }); }
                catch (Exception e) { Log.Warn($"Couldn't redraw the girder on {c.ID}: {e.InnerException?.Message ?? e.Message}"); }
                var m = c.CargoModelController.GetCurrentCargoModel();
                Log.Info($"Girder on {c.ID} redrawn: {(m == null ? "still no model" : $"{m.GetComponentsInChildren<Renderer>().Length} renderer(s)")}.");
            }
        }

        // ---------------- oversize rules ----------------

        private static void WatchSpeed(Chapter4State st)
        {
            var flats = StagedCars(st).Where(c => c != null && c.logicCar.CurrentCargoTypeInCar == Girders).ToList();
            if (flats.Count == 0) return;
            float kmh = flats.Max(c => c.GetAbsSpeed()) * 3.6f;
            if (kmh <= CountAboveKmh) { _overRun = 0f; return; }
            st.OverSeconds += 1f;
            _overRun += 1f;
            int steps = Mathf.FloorToInt(st.OverSeconds / 10f);
            if (_overRun == 1f && Time.time >= _nextSpeedNote)
            {
                _nextSpeedNote = Time.time + 20f;
                Notify.Show($"Oversize load at {kmh:0} km/h! The limit is {SpeedLimitKmh:0} km/h. Every 10 s over costs 10% of the pay.", 8f);
            }
            else if (st.OverSeconds % 10f == 0f)
                Notify.Show($"Still over the oversize limit ({kmh:0} km/h). This girder job now pays {Mathf.RoundToInt(SpeedFactor(st) * 100f)}%.", 6f);
        }

        public static float SpeedFactor(Chapter4State st) => Mathf.Max(0f, 1f - 0.1f * Mathf.Floor((st?.OverSeconds ?? 0f) / 10f));

        /// <summary>The caboose runs in the same train as the girder flatcars.</summary>
        public static bool PilotWithTrain(Chapter4State st)
        {
            var cab = Caboose(st);
            var flat = StagedCars(st).FirstOrDefault() ?? FlatCars(st).FirstOrDefault();
            return cab != null && flat != null && cab.trainset != null && cab.trainset == flat.trainset;
        }

        public static float PayFactor(Job job)
        {
            if (job == null) return 1f;
            if (SettledPay.TryGetValue(job.ID, out var settled)) return settled;
            var task = ModJobs.TaskFor(job);
            if (task == null || !task.StartsWith(TaskPrefix)) return 1f;
            var st = State;
            return st == null ? 1f : SpeedFactor(st) * (PilotWithTrain(st) ? 1f : 0.5f);
        }

        // ---------------- hand-in ----------------

        public static void OnDelivered(string taskId, Job job)
        {
            var st = State;
            if (st == null || taskId == null || !taskId.StartsWith(TaskPrefix)) return;
            bool pilot = PilotWithTrain(st);
            float speed = SpeedFactor(st);
            float factor = speed * (pilot ? 1f : 0.5f);
            if (job != null) SettledPay[job.ID] = factor;
            // The girders stay at the Goods Factory: empty the flatcars and let them and the caboose go.
            var cars = StagedCars(st).Concat(Caboose(st) != null ? new[] { Caboose(st) } : new TrainCar[0]).ToList();
            foreach (var c in cars)
            {
                if (c == null) continue;
                if (c.logicCar.CurrentCargoTypeInCar != CargoType.None) TorpedoRuns.EmptyCarPublic(c);
                c.preventDelete = false;
            }
            st.StagedCars = new List<string>(); st.CabooseGuid = null;
            st.GirderPhase = PhaseEmpty;
            float over = st.OverSeconds;
            st.OverSeconds = 0f;
            Log.Info($"Girder haul delivered (pay {factor:P0}: speed {speed:P0}, over {over:0} s, pilot caboose {(pilot ? "with the train" : "missing")}).");
            string pay = factor >= 0.999f ? "full pay" : $"{Mathf.RoundToInt(factor * 100f)}% pay" +
                (speed < 0.999f ? $" ({over:0} s over the limit)" : "") + (!pilot ? " (no pilot caboose with the train: half pay)" : "");
            CraneSite.SetDisplay(CraneSite.IdleText());
            Chapter4.OnGirdersDone(pay);
        }

        // ---------------- order text ----------------

        public static string Now(Chapter4State st)
        {
            if (!Chapter4.GirdersOpen(st)) return "";
            if (HaulReady(st)) return $", all {TotalFlats} flatcars on the loop ({LoopTrackId}): run them to GF" + (st.OverSeconds >= 10f ? $" (pay {Mathf.RoundToInt(SpeedFactor(st) * 100f)}%)" : "");
            if (st.GirderPhase != PhaseLoaded) return $", load {st.GirderLoadsDone + 1} of {Chapter4.GirderLoadsNeeded}: load the flatcars at the crane ({CraneSite.TrackId})";
            return $", load {st.GirderLoadsDone + 1} of {Chapter4.GirderLoadsNeeded} is LOADED: park it on the loop ({LoopTrackId})";
        }

        // ---------------- removal ----------------

        public static int DeleteSet()
        {
            var st = State;
            if (st == null) return 0;
            var cars = SetCars(st).Concat(StagedCars(st)).Concat(Caboose(st) != null ? new[] { Caboose(st) } : new TrainCar[0]).Where(c => c != null).Distinct().ToList();
            st.SetCars.Clear(); st.StagedCars = new List<string>(); st.CabooseGuid = null;
            st.GirderPhase = PhaseEmpty;
            if (cars.Count == 0) return 0;
            foreach (var c in cars) c.preventDelete = false;
            SingletonBehaviour<CarSpawner>.Instance.DeleteTrainCars(cars, forceInstantDestroy: true);
            return cars.Count;
        }

        public static void ForgetSet(Chapter4State st) { foreach (var c in SetCars(st).Concat(StagedCars(st))) c.preventDelete = false; if (Caboose(st) != null) Caboose(st).preventDelete = false; }

        // ---------------- test buttons ----------------

        public static string DevLoadNow()
        {
            var st = State;
            if (!Chapter4.GirdersOpen(st)) return "The girder line isn't open (stock the welding shop first: add-100-t buttons).";
            if (st.GirderPhase == PhaseLoaded || HaulReady(st)) return "The set is already loaded.";
            if (CraneSite.PlayerDistanceToPanel() > 60f) return "Stand within 60 m of the CRANE panel (girder spur MF-Z1P).";
            Press();
            return "Pressed the CRANE panel.";
        }

        public static string DevSpawnSet()
        {
            var st = State;
            if (!Chapter4.GirdersOpen(st)) return "The girder line isn't open yet.";
            _nextSpawn = 0f; _shortChecks = 3;
            KeepSet(st);
            int n = SetCars(st).Count;
            return $"Girder set: {n} of {Flats} flatcars on {CraneSite.TrackId}." + (n < Flats ? " " + (BlockedText() ?? "The game refused the spot; see the log.") : "");
        }

        public static string DevOverspeed()
        {
            var st = State;
            if (st == null || !HaulReady(st)) return "The girder haul hasn't started (park both loads on the loop first).";
            st.OverSeconds += 10f;
            return $"Added 10 s over the limit: the girder job now pays {Mathf.RoundToInt(SpeedFactor(st) * 100f)}% (before the pilot caboose check).";
        }

        public static string DevCompleteLoad()
        {
            var st = State;
            if (!Chapter4.GirdersOpen(st)) return "The girder line isn't open.";
            var task = Task(st);
            if (!HaulReady(st))
            {
                // Test: count the set at the crane as parked on the loop (it stays where it is).
                if (st.GirderPhase != PhaseLoaded) return "Load the set at the crane first.";
                var set = SetCars(st);
                if (st.StagedCars == null) st.StagedCars = new List<string>();
                st.StagedCars.AddRange(set.Select(c => c.CarGUID)); st.SetCars.Clear(); st.GirderPhase = PhaseEmpty; st.GirderLoadsDone++;
                _nextSpawn = Time.time + 5f; _nextOffer = 0f;
                Chapter4.RefreshOrders();
                return $"Counted girder load {st.GirderLoadsDone} of {Chapter4.GirderLoadsNeeded} as parked on the loop (cars left where they are).";
            }
            var job = ModJobs.JobFor(task);
            ModJobs.Withdraw(task, keepCars: true);
            OnDelivered(task, job);
            return "Counted the girder haul as delivered.";
        }

        public static string Status()
        {
            var st = State;
            if (st == null) return "-";
            return $"Girder loads parked {st.GirderLoadsDone} of {Chapter4.GirderLoadsNeeded} ({StagedCars(st).Count} on the loop) · set {SetCars(st).Count} of {Flats} flatcars · caboose {(Caboose(st) != null ? Caboose(st).ID : "none")} · " +
                   $"{(HaulReady(st) ? $"HAUL, {st.OverSeconds:0} s over, pilot {(PilotWithTrain(st) ? "with train" : "not with train")}" : st.GirderPhase == PhaseLoaded ? "set LOADED" : "set empty")} · " +
                   $"crane {(CraneSite.Built ? "built" : "not built")}, panel {(CraneSite.Panel != null ? "ready" : "missing")}" +
                   (Chapter4.GirdersOpen(st) && SetCars(st).Count < Flats && BlockedText() is string b ? " · " + b : "");
        }
    }

    /// <summary>Girder job pay: 10% off per 10 s over the oversize limit; half pay without the pilot caboose.</summary>
    [HarmonyPatch(typeof(Job), nameof(Job.GetBasePaymentForTheJob))]
    internal static class GirderPayPatch
    {
        [HarmonyPriority(Priority.Low)]
        private static void Postfix(Job __instance, ref float __result)
        {
            try { __result *= GirderLine.PayFactor(__instance); } catch { }
        }
    }

    /// <summary>The job papers describe the oversize girder run.</summary>
    [HarmonyPatch(typeof(DV.Booklets.C), nameof(DV.Booklets.C.GetJobDescription))]
    internal static class GirderJobTextPatch
    {
        private static void Postfix(DV.Booklets.Job_data job, ref string __result)
        {
            try
            {
                if (job == null || string.IsNullOrEmpty(job.ID)) return;
                var task = ModJobs.TaskForId(job.ID);
                if (task != null && task.StartsWith(GirderLine.TaskPrefix))
                    __result = $"OVERSIZE LOAD: bridge girders. Max {GirderLine.SpeedLimitKmh:0} km/h; keep the caboose in the train as the pilot car. " + __result;
            }
            catch { }
        }
    }
}
