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
    /// Chapter 4, stage 3: the girder line (Keith 2027-01-01). Six empty stake flatcars coupled to the pilot caboose (at
    /// their north end) wait on MF-D3P, six more on MF-D5P (both vanilla MF platform tracks given ids by the track scene).
    /// One paid train build job at the MF office: take the D3 set into the crane spur MF-Z1P (caboose first), load, push it
    /// into the girder siding MF-Z2P (caboose first, to the bumper); then the D5 six: crane, load, couple on in the siding.
    /// The hand-in is refused until all twelve carry girders (vanilla checks the coupling, the siding and a
    /// handbrake). Handing it in issues the oversize haul MF-Z2P to GF-D5I: 40 km/h (counted above 45 km/h, 10% of the pay
    /// for every 10 s over) and the caboose must run with the train as the pilot car (otherwise half pay).
    /// </summary>
    internal static class GirderLine
    {
        public const string TaskPrefix = "c4_girder";
        public const string BuildTask = TaskPrefix + "build";
        public const string LoopTrackId = "MF-Z2P";
        public const int Layout = 6; // 6: same as 5 with the D3 caboose at the north end (v0.7.5); 5: the cars wait on MF-D3P (six + caboose) and MF-D5P (six); none at the crane
        public const int Flats = 6;
        public const float SpeedLimitKmh = 40f, CountAboveKmh = 45f, LoadSecondsPerCar = 12f;
        public const int PhaseEmpty = 0, PhaseLoaded = 1;
        /// <summary>MF track D3: no station id in the game. Found by its name and where its middle lies.</summary>
        public const string D3Name = "[Y]_[MF]_[--]";
        private static readonly Vector2 D3Mid = new Vector2(2302.5f, 10864f);
        public const string D3Text = "MF-D3P (the track between D2LP and D4SP)";
        public const string D5Name = "[Y]_[MF]-[--]";
        private static readonly Vector2 D5Mid = new Vector2(2311f, 10833f);
        public const string D5Text = "MF-D5P (east of D4SP, by the wall)";

        private static Chapter4State State => Chapter4.State;
        private static bool _busy;
        private static float _nextSpawn, _nextBlockedNote, _nextOffer, _nextSpeedNote, _overRun, _nextBuildOffer, _nextRefuseNote;
        private static int _shortChecks;
        private static RailTrack _d3;
        private static readonly Dictionary<string, float> SettledPay = new Dictionary<string, float>();

        public static string Task(Chapter4State st) => TaskPrefix + "1"; // the haul of all twelve
        public static bool HaulReady(Chapter4State st) => st != null && st.GirderLoadsDone >= Chapter4.GirderLoadsNeeded;
        public static int TotalFlats => Flats * Chapter4.GirderLoadsNeeded;
        private static Track Loop => Chapter3.TrackById(LoopTrackId);
        private static CargoType Girders => IronSpanCargo.Find(IronSpanCargo.Girders)?.v1 ?? CargoType.None;
        private static Track Spur => Chapter3.TrackById(CraneSite.TrackId);

        public static void OnSessionStart()
        {
            _busy = false; SettledPay.Clear(); _d3 = null; _d5 = null; _blocked = null; _idsLogged = false; _heldBuild = null; _nextGuard = 0f; _nextParkNote = 0f; _nextPurge = 0f; _lastNow = null; _nextNowCheck = 0f;
            _nextSpawn = _nextOffer = _nextBuildOffer = 0f;
            CraneSite.Pulled = Press;
        }

        public static void OnSessionEnd()
        {
            _busy = false; _d3 = null; _d5 = null;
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

        /// <summary>MF track D3, found once per session by name and position.</summary>
        public static RailTrack D3Rail()
        {
            if (_d3 != null) return _d3;
            try
            {
                _d3 = RailTrackRegistry.LogicToRailTrack.Values.Where(rt => rt != null && rt.name == D3Name).Distinct()
                    .Select(rt => { var pts = rt.GetKinkedPointSet().points; var m = (Vector3)pts[pts.Length / 2].position; return (rt, d: Vector2.Distance(new Vector2(m.x, m.z), D3Mid)); })
                    .Where(x => x.d < 25f).OrderBy(x => x.d).Select(x => x.rt).FirstOrDefault();
            }
            catch (Exception e) { Log.Warn($"Looking for MF track D3 failed: {e.Message}"); }
            return _d3;
        }

        private static bool _idsLogged;
        /// <summary>Once per session: the ids and midpoints of D3/D5 (the track scene names them by midpoint, within 4 m).</summary>
        private static void LogPlatformIds()
        {
            foreach (var (n, rt) in new[] { ("D3", D3Rail()), ("D5", D5Rail()) })
            {
                if (rt == null) { Log.Warn($"MF {n}: track not found."); continue; }
                var pts = rt.GetKinkedPointSet().points; var m = (Vector3)pts[pts.Length / 2].position;
                RailTrackRegistry.RailTrackToLogicTrack.TryGetValue(rt, out var lt);
                Log.Info($"MF {n}: id {lt?.ID?.FullDisplayID ?? "none"}, midpoint ({m.x:0.00}, {m.y:0.00}, {m.z:0.00}).");
            }
        }

        /// <summary>MF track D5 (by the wall east of D4SP), found once per session by name and position.</summary>
        public static RailTrack D5Rail()
        {
            if (_d5 != null) return _d5;
            try
            {
                _d5 = RailTrackRegistry.LogicToRailTrack.Values.Where(rt => rt != null && rt.name == D5Name).Distinct()
                    .Select(rt => { var pts = rt.GetKinkedPointSet().points; var m = (Vector3)pts[pts.Length / 2].position; return (rt, d: Vector2.Distance(new Vector2(m.x, m.z), D5Mid)); })
                    .Where(x => x.d < 25f).OrderBy(x => x.d).Select(x => x.rt).FirstOrDefault();
            }
            catch (Exception e) { Log.Warn($"Looking for MF track D5 failed: {e.Message}"); }
            return _d5;
        }
        private static RailTrack _d5;

        // ---------------- the cars ----------------

        /// <summary>The twelve build flatcars in saved order: the six for the crane first, then the six from D3.</summary>
        public static List<TrainCar> SetCars(Chapter4State st) => ByGuids(st?.SetCars);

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
        public static List<TrainCar> FlatCars(Chapter4State st) => SetCars(st);
        public static List<TrainCar> StagedCars(Chapter4State st) => ByGuids(st?.StagedCars);
        public static int LoadedFlats(Chapter4State st) { var g = Girders; return SetCars(st).Count(c => c.logicCar.CurrentCargoTypeInCar == g); }

        private static bool OnTrack(TrainCar c, Track t) => c?.logicCar != null && t != null && (c.logicCar.CurrentTrack == t || c.logicCar.FrontBogieTrack == t || c.logicCar.RearBogieTrack == t);

        private static List<string> CarsOnSpur(IEnumerable<TrainCar> except)
        {
            var track = Spur;
            var skip = new HashSet<TrainCar>(except ?? Enumerable.Empty<TrainCar>());
            if (track == null) return new List<string>();
            return SingletonBehaviour<CarSpawner>.Instance.AllCars.Where(c => c != null && !skip.Contains(c) && OnTrack(c, track)).Select(c => c.ID).ToList();
        }

        private static float Len(TrainCarLivery l) { try { return l.prefab.GetComponent<TrainCar>().Bounds.size.z; } catch { return l.v1 == TrainCarType.CabooseRed ? 13.1f : 18.1f; } }

        private static void DeleteCars(IEnumerable<TrainCar> cars)
        {
            var list = cars.Where(c => c != null).Distinct().ToList();
            foreach (var c in list) c.preventDelete = false;
            if (list.Count > 0) SingletonBehaviour<CarSpawner>.Instance.DeleteTrainCars(list, forceInstantDestroy: true);
        }

        private static void KeepSet(Chapter4State st)
        {
            var flats = SetCars(st);
            foreach (var c in flats) c.preventDelete = true;
            foreach (var c in StagedCars(st)) c.preventDelete = true;
            var cab = Caboose(st);
            if (cab != null) cab.preventDelete = true;
            if (HaulReady(st)) return; // the train is built: the haul keeps its cars
            if (Time.time < _nextSpawn) return;
            if (st.BuildSpawned)
            {
                if (flats.Count == TotalFlats && cab != null) { _shortChecks = 0; return; }
                _nextSpawn = Time.time + 30f;
                if (ModJobs.IsTaken(BuildTask)) { if (_shortChecks++ == 0) Log.Warn($"Train build: only {flats.Count} of {TotalFlats} flatcars{(cab == null ? " and no caboose" : "")} found while the job is taken; abandon the job to get a fresh set."); return; }
                if (++_shortChecks < 3) { Log.Warn($"Train build: only {flats.Count} of {TotalFlats} flatcars{(cab == null ? " and no caboose" : "")} found; checking again in 30 s."); return; }
                _shortChecks = 0;
                Log.Warn($"Train build: cars are missing ({flats.Count} of {TotalFlats} flatcars, caboose {(cab != null ? cab.ID : "missing")}); replacing them with a fresh set.");
                if (ModJobs.Has(BuildTask)) ModJobs.Withdraw(BuildTask, keepCars: true);
                DeleteCars(flats.Concat(cab != null ? new[] { cab } : new TrainCar[0]));
                st.SetCars.Clear(); st.CabooseGuid = null; st.BuildSpawned = false;
                _nextSpawn = Time.time + 3f;
                return;
            }
            _nextSpawn = Time.time + 30f;
            if (flats.Count != 0 && flats.Count != Flats && flats.Count != TotalFlats)
            {
                Log.Warn($"Train build: {flats.Count} flatcars found while placing the set; starting the set again.");
                DeleteCars(flats); st.SetCars.Clear(); _nextSpawn = Time.time + 3f; return;
            }
            if (flats.Count == 0 && !SpawnOn(st, D3Rail(), "MF-D3P", withCaboose: true)) return;
            if (SetCars(st).Count == Flats && Caboose(st) == null)
            {
                Log.Warn("Train build: the D3 set has no caboose; starting the set again.");
                DeleteCars(SetCars(st)); st.SetCars.Clear(); _nextSpawn = Time.time + 3f; return;
            }
            if (SetCars(st).Count == Flats && !SpawnOn(st, D5Rail(), "MF-D5P", withCaboose: false)) return;
            if (SetCars(st).Count == TotalFlats && Caboose(st) != null)
            {
                st.BuildSpawned = true; st.FirstSetParked = false; _nextBuildOffer = 0f; _blocked = null;
                CraneSite.SetDisplay(CraneSite.IdleText());
                Log.Info($"Train build cars placed: {Flats} flatcars and the caboose on MF-D3P, {Flats} flatcars on MF-D5P.");
            }
        }

        private static string _blocked;

        /// <summary>
        /// Keith (2027-01-01): the girder flatcars wait at the MF platform tracks, nothing appears at the crane. D3 gets six
        /// flatcars coupled to the caboose at their north end (so the caboose goes into the crane spur and the siding first and
        /// ends as the tail toward GF); D5 gets six flatcars. Both near the south end, where the loco comes in.
        /// </summary>
        private static bool SpawnOn(Chapter4State st, RailTrack rail, string name, bool withCaboose)
        {
            if (rail == null) { _blocked = $"{name} wasn't found"; Log.Warn($"Train build: {name} wasn't found; the girder cars wait."); return false; }
            var pts = rail.GetKinkedPointSet();
            double span = pts.span;
            bool southAtStart = pts.points[0].position.z < pts.points[pts.points.Length - 1].position.z;
            var liveries = SetLiveries();
            if (withCaboose) liveries.Add(TrainCarType.CabooseRed.ToV2()); // north end
            float len = liveries.Sum(Len) + 0.3f * liveries.Count;
            const double inset = 22.0; // clear of the south switch (D3 loses 17 m there, D5 14 m)
            // The game's strict spawner reverses the list: the first livery ends at the FAR (high span) end (fixed v0.7.5).
            if (southAtStart) liveries.Reverse();
            double start = southAtStart ? inset : span - inset - len;
            if (start < 0) start = 0;
            var spawned = SingletonBehaviour<CarSpawner>.Instance.SpawnCarTypesOnTrackStrict(
                liveries, rail, preventAutoCoupleOnLastcars: true, applyHandbrakeOnLastCars: true, startSpan: start, randomCarOrientation: false);
            if (spawned == null || spawned.Count != liveries.Count)
            {
                if (spawned != null) SingletonBehaviour<CarSpawner>.Instance.DeleteTrainCars(spawned, forceInstantDestroy: true);
                _blocked = $"something stands on {name}";
                Log.Warn($"Couldn't place the girder cars on {name} ({rail.name}, track {span:0.0} m, set {len:0.0} m, start {start:0.0} m); trying again in 30 s.");
                if (Time.time >= _nextBlockedNote)
                {
                    _nextBlockedNote = Time.time + 300f;
                    Notify.Show($"The girder train's cars can't be placed on {name} at the Machine Factory: something stands in the way. Move any cars off it and they appear within 30 seconds.");
                }
                return false;
            }
            foreach (var c in spawned) c.preventDelete = true;
            var cab = spawned.FirstOrDefault(c => c.carLivery?.v1 == TrainCarType.CabooseRed);
            if (cab != null) st.CabooseGuid = cab.CarGUID;
            var fl = spawned.Where(c => c != cab).ToList();
            fl = fl.OrderBy(c => c.transform.position.z).ToList(); // south first
            st.SetCars.AddRange(fl.Select(c => c.CarGUID));
            Log.Info($"Placed {fl.Count} girder flatcars{(cab != null ? " and the caboose (north end)" : "")} on {name} ({rail.name}): {string.Join(", ", spawned.Select(c => c.ID))}.");
            return true;
        }

        /// <summary>Why the girder cars aren't placed yet, or null.</summary>
        public static string BlockedText()
        {
            var st = State;
            if (st == null || HaulReady(st) || st.BuildSpawned) return null;
            return _blocked == null ? null : $"Girder cars not placed: {_blocked}; trying again every 30 s.";
        }

        // ---------------- tick (once a second, from Chapter 4) ----------------

        public static void Tick(Chapter4State st)
        {
            // Keith (2026-12-30): mod buildings always stand, dormant until the story lights them.
            var look = st == null || !st.Started || !Chapter4.CraneRepaired(st) ? CraneSite.Look.Broken
                : Chapter4.Stocked(st) || st.Complete ? CraneSite.Look.Working : CraneSite.Look.Repaired;
            CraneSite.Update(look);
            CraneSite.RefreshSlabs();
            if (!_idsLogged) { _idsLogged = true; LogPlatformIds(); }
            if (Time.time >= _nextPurge) { _nextPurge = Time.time + 5f; ModJobs.PurgeDeadChains(); } // keeps saving possible
            if (!Chapter4.GirdersOpen(st)) return;
            WatchOrderLine(st);
            if (st.GirderLayout == 5) FixBackwardSet(st);
            else if (st.GirderLayout < Layout && !Migrate(st)) return;
            KeepSet(st);
            if (!ReferenceEquals(_carsCheckedFor, st)) { _carsCheckedFor = st; EnsureCarVisuals(st); }
            if (!HaulReady(st))
            {
                if (st.BuildSpawned) GuardBuildJobs(st);
                if (st.BuildSpawned) WatchFirstPark(st);
                if (st.BuildSpawned && !ModJobs.Has(BuildTask) && Time.time >= _nextBuildOffer) OfferBuild(st);
                return;
            }
            if (!ModJobs.Has(Task(st)) && Time.time >= _nextOffer) Offer(st);
            if (ModJobs.IsTaken(Task(st))) WatchSpeed(st);
        }

        /// <summary>
        /// Once, for v0.7.4 careers (Keith 1 Jan): the D3 set was placed with the caboose at the south end. If the set is
        /// untouched (no job taken, nothing loaded, caboose still on D3), remove it and its jobs so it is placed again the right way round.
        /// </summary>
        private static void FixBackwardSet(Chapter4State st)
        {
            st.GirderLayout = Layout;
            if (!st.BuildSpawned) return;
            var flats = SetCars(st); var cab = Caboose(st);
            var guids = new HashSet<string>(st.SetCars ?? new List<string>());
            if (!string.IsNullOrEmpty(st.CabooseGuid)) guids.Add(st.CabooseGuid);
            var chains = ModJobs.ChainsWithCars(guids);
            var d3 = D3Rail(); Track d3t = null;
            if (d3 != null) RailTrackRegistry.RailTrackToLogicTrack.TryGetValue(d3, out d3t);
            bool taken = chains.Any(c => c.currentJobInChain.State == JobState.InProgress);
            if (taken || LoadedFlats(st) > 0 || cab == null || d3t == null || !OnTrack(cab, d3t))
            {
                Log.Info("Girder cars: the set has been used already, so it stays as placed (caboose end not changed).");
                return;
            }
            if (ModJobs.Has(BuildTask)) ModJobs.Withdraw(BuildTask, keepCars: true);
            foreach (var c in chains) ModJobs.WithdrawStray(c);
            DeleteCars(flats.Concat(new[] { cab }));
            st.SetCars.Clear(); st.CabooseGuid = null; st.BuildSpawned = false;
            _nextSpawn = Time.time + 3f; _nextBuildOffer = 0f;
            Log.Info($"Girder cars: removed the back-to-front set ({flats.Count} flatcars, caboose) and {chains.Count} job(s); placing them again with the caboose at the north end of MF-D3P.");
        }

        /// <summary>Once, for saves from earlier girder plans: clear the old cars and jobs, and start the train build.</summary>
        private static bool Migrate(Chapter4State st)
        {
            if (ModJobs.IsTaken(Task(st)) || ModJobs.IsTaken(BuildTask)) return false; // a girder job is running: wait until it's done or abandoned
            if (ModJobs.Has(Task(st))) ModJobs.Withdraw(Task(st));
            if (ModJobs.Has(BuildTask)) ModJobs.Withdraw(BuildTask);
            var old = SetCars(st).Concat(StagedCars(st)).Concat(Caboose(st) != null ? new[] { Caboose(st) } : new TrainCar[0]).ToList();
            DeleteCars(old);
            st.SetCars.Clear(); st.StagedCars = new List<string>(); st.CabooseGuid = null; st.BuildSpawned = false;
            st.GirderLoadsDone = 0; st.GirderPhase = PhaseEmpty; st.OverSeconds = 0f;
            st.GirderLayout = Layout;
            _nextSpawn = Time.time + 2f;
            Log.Info($"Girder line moved to the train build job: removed the old cars ({old.Count}); six flatcars go on the crane spur, six and the caboose on MF D3.");
            return true;
        }

        private static float _nextParkNote, _nextPurge;

        /// <summary>
        /// Keith (1 Jan): the first loaded six only count as parked on the girder siding with a handbrake set. Once they stand
        /// there with the caboose, uncoupled from the loco: a handbrake gives the "parked" message; without one, a reminder
        /// every 2 minutes.
        /// </summary>
        private static void WatchFirstPark(Chapter4State st)
        {
            if (st.FirstSetParked) return;
            var cab = Caboose(st); var loop = Loop;
            if (cab == null || loop == null || cab.trainset == null || !OnTrack(cab, loop)) return;
            var g = Girders;
            var set = SetCars(st);
            if (set.Count(c => c.logicCar.CurrentCargoTypeInCar == g && OnTrack(c, loop)) < Flats) return;
            var ours = new HashSet<TrainCar>(set) { cab };
            var cars = cab.trainset.cars;
            if (cars == null || !cars.All(c => ours.Contains(c))) return; // the loco is still coupled
            if (cars.Any(c => c?.brakeSystem != null && c.brakeSystem.handbrakePosition >= 0.75f))
            {
                st.FirstSetParked = true;
                Log.Info("Train build: the first six are parked on the girder siding with a handbrake set.");
                Notify.Show($"The first six girder flatcars are parked on the girder siding ({LoopTrackId}) with the handbrake set. Next: take the six flatcars from MF-D5P to the crane, load them and couple them on here. " +
                            $"Check your Work Order ({Chapter4.LicenseName}) for progress.");
                Chapter4.RefreshOrders();
                return;
            }
            if (Time.time < _nextParkNote) return;
            _nextParkNote = Time.time + 120f;
            Notify.Show($"Set a handbrake on the girder cars on the girder siding ({LoopTrackId}). They only count as parked with a handbrake on.");
        }

        private static float _nextGuard;
        private static JobChainController _heldBuild;

        /// <summary>
        /// Bug fix (v0.7.5, Keith 1 Jan): the train build job kept being offered again, piling copies on the MF table.
        /// Every 3 s: if the mod lost track of its build job but a live job still holds the build cars, take that job back
        /// instead of offering a new one; remove every other job holding those cars (cars are kept).
        /// </summary>
        private static void GuardBuildJobs(Chapter4State st)
        {
            if (Time.time < _nextGuard) return;
            _nextGuard = Time.time + 3f;
            var guids = new HashSet<string>(st.SetCars ?? new List<string>());
            if (!string.IsNullOrEmpty(st.CabooseGuid)) guids.Add(st.CabooseGuid);
            if (guids.Count == 0) return;
            int orphans = ModJobs.RemoveOrphanJobs(Chapter4.FactoryYard, guids);
            if (orphans > 0) { Log.Warn($"Removed {orphans} leftover train build job(s) from the MF board."); Chapter4.RefreshOrders(); }
            var chains = ModJobs.ChainsWithCars(guids);
            if (!ModJobs.Has(BuildTask) && chains.Count > 0)
            {
                var held = ModJobs.ChainFor(BuildTask) ?? _heldBuild;
                var pick = chains.FirstOrDefault(c => c.currentJobInChain.State == JobState.InProgress) ?? chains[0];
                Log.Warn($"Train build job dropped out of the mod's list (held: {ModJobs.Describe(held)}); taking job {pick.currentJobInChain.ID} back instead of offering a new one.");
                ModJobs.Adopt(BuildTask, pick);
            }
            var mine = ModJobs.ChainFor(BuildTask);
            if (ModJobs.Has(BuildTask)) _heldBuild = mine;
            int removed = 0;
            foreach (var c in chains) if (c != mine) { ModJobs.WithdrawStray(c); removed++; }
            if (removed > 0) { Log.Warn($"Removed {removed} extra train build job(s); kept {mine?.currentJobInChain?.ID}."); Chapter4.RefreshOrders(); }
        }

        /// <summary>True when a job holds any of the train build cars (used to stop a stray copy being handed in).</summary>
        private static bool HoldsBuildCars(Chapter4State st, Job job)
        {
            var guids = new HashSet<string>(st.SetCars ?? new List<string>());
            if (!string.IsNullOrEmpty(st.CabooseGuid)) guids.Add(st.CabooseGuid);
            return ModJobs.ChainsWithCars(guids).Any(c => c.currentJobInChain == job);
        }

        /// <summary>The train build job: all twelve flatcars and the caboose, from the crane spur to the girder siding.</summary>
        private static string OfferBuild(Chapter4State st)
        {
            _nextBuildOffer = Time.time + 30f;
            var flats = SetCars(st); var cab = Caboose(st);
            if (flats.Count != TotalFlats || cab == null) return "cars missing";
            var mf = StationController.GetStationByYardID(Chapter4.FactoryYard);
            // The caboose is not a job car: the game counts cabooses as service cars with no debt tracker and its debt
            // controller throws on them after the job is already on the board (the cause of the repeated offers, v0.7.7).
            // The hand-in check still needs the caboose coupled on the siding.
            var cars = flats.ToList();
            var d3 = D3Rail(); var startTrack = d3 != null && RailTrackRegistry.RailTrackToLogicTrack.TryGetValue(d3, out var d3t) ? d3t : Spur;
            var why = ModJobs.CreateForCars(BuildTask, mf, startTrack, Loop, cars, Girders, IronSpanLicenses.OversizeLoad.Flag, wageScale: 4f, emptyHaul: true);
            if (why != null) { Log.Warn($"Could not offer the train build job: {why}. Trying again in 30 s."); return why; }
            Log.Info($"Train build job offered at MF: {cars.Count} cars {startTrack?.ID?.FullDisplayID} -> {LoopTrackId}, job {ModJobs.JobFor(BuildTask)?.ID}.");
            if (!st.BuildNoticeShown)
            {
                st.BuildNoticeShown = true;
                Notify.Show($"A train build job is waiting at the Machine Factory office: load twelve flatcars of girders at the gantry crane and make up the girder train on the girder siding ({LoopTrackId}), with the caboose against the bumper. " +
                            $"Check your Work Order ({Chapter4.LicenseName}) for the steps.");
            }
            Chapter4.RefreshOrders();
            return null;
        }

        /// <summary>Why the train build can't be handed in yet, or null when the twelve flatcars carry girders and the caboose is coupled.</summary>
        public static string BuildNotReady(Chapter4State st)
        {
            var flats = SetCars(st); var cab = Caboose(st); var loop = Loop;
            if (flats.Count != TotalFlats || cab == null) return "some of the girder train's cars are missing";
            int loaded = LoadedFlats(st);
            if (loaded < TotalFlats) return $"only {loaded} of the {TotalFlats} flatcars carry girders";
            int on = flats.Count(c => OnTrack(c, loop)) + (OnTrack(cab, loop) ? 1 : 0);
            if (on < TotalFlats + 1) return $"only {on} of the {TotalFlats + 1} cars stand on the girder siding ({LoopTrackId})";
            if (cab.trainset == null || flats.Any(c => c.trainset != cab.trainset)) return "the caboose and all twelve flatcars must be coupled together";
            return null;
        }

        /// <summary>Hand-in check: called by the job patches for the train build job.</summary>
        public static bool BuildHandInAllowed(Job job, bool tell)
        {
            var st = State;
            if (st == null) return true;
            var task = ModJobs.TaskFor(job);
            if (task != BuildTask)
            {
                if (task != null || HaulReady(st) || !HoldsBuildCars(st, job)) return true;
                if (tell) Notify.Show("This is a stray copy of the train build job and can't be handed in. It will be removed; use the train build job on the MF table.");
                return false; // a stray copy holding the build cars never pays
            }
            var why = BuildNotReady(st);
            if (why == null) return true;
            if (tell && Time.time >= _nextRefuseNote)
            {
                _nextRefuseNote = Time.time + 3f;
                Notify.Show($"The train build isn't finished: {why}. All {TotalFlats} flatcars need girders, coupled to the caboose on the girder siding ({LoopTrackId}), with a handbrake set.");
            }
            return false;
        }

        /// <summary>The build job is handed in: the twelve flatcars become the haul, offered on the next tick.</summary>
        private static void OnBuilt(Chapter4State st)
        {
            st.StagedCars = new List<string>(st.SetCars);
            st.SetCars.Clear();
            st.GirderLoadsDone = Chapter4.GirderLoadsNeeded; st.GirderPhase = PhaseEmpty; st.OverSeconds = 0f;
            _nextOffer = Time.time + 3f;
            Log.Info($"Train build handed in: {st.StagedCars.Count} flatcars and the caboose stand on the girder siding {LoopTrackId}.");
            CraneSite.SetDisplay(CraneSite.IdleText());
            Notify.Progress(Chapter4.LicenseName, $"The girder train is built. A new job is on the board at the Machine Factory office: haul all {TotalFlats} girder flatcars from the girder siding ({LoopTrackId}) to the Goods Factory ({GirderDestTrack}). " +
                $"Oversize rules: no faster than {SpeedLimitKmh:0} km/h (10% of the pay for every 10 s over), and the caboose runs with the train as the pilot car, or the job pays half.", 20f);
            Chapter4.RefreshOrders();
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
            if (HaulReady(st)) { Notify.Show($"The girder train is built. Take the girder haul at the Machine Factory office and run it from the girder siding ({LoopTrackId}) to the Goods Factory.", 8f); return; }
            if (!st.BuildSpawned) { Notify.Show("The girder flatcars aren't placed yet. " + (BlockedText() ?? "They're being placed; try again in 30 seconds."), 8f); return; }
            var girders = Girders;
            var track = Spur;
            var flats = SetCars(st).Where(c => OnTrack(c, track) && c.logicCar.CurrentCargoTypeInCar != girders).ToList();
            if (flats.Count == 0)
            {
                Notify.Show(LoadedFlats(st) >= TotalFlats
                    ? $"All {TotalFlats} flatcars carry girders. Couple them to the caboose on the girder siding ({LoopTrackId}), set a handbrake, and hand in the train build job at the Machine Factory office."
                    : $"No empty girder flatcars stand under the crane. Bring six of them onto the girder spur ({CraneSite.TrackId}): six wait with the caboose on {D3Text}, six on {D5Text}.", 10f);
                return;
            }
            if (flats.Any(c => c.GetAbsSpeed() > 0.3f)) { Notify.Show("Stop the train first.", 5f); return; }
            Runner.Instance.StartCoroutine(Load(st, flats));
        }

        private static IEnumerator Load(Chapter4State st, List<TrainCar> flats)
        {
            _busy = true;
            GirderLook.EnsureVisuals();
            var girders = Girders;
            var spur = Spur;
            int n = flats.Count;
            CraneSite.SetDisplay("LOADING GIRDERS\n\nKeep the train still.");
            Notify.Show($"The gantry crane is loading girders onto {n} flatcar{(n == 1 ? "" : "s")}, about {LoadSecondsPerCar:0} s each, fetching each girder from the stack. Keep the train still.", 8f);
            var order = flats.OrderByDescending(c => CraneSite.SiteZ(c.transform.position)).ToList(); // bumper end first
            int i = 0;
            foreach (var c in order)
            {
                i++;
                if (c == null) continue;
                if (c.logicCar.CurrentCargoTypeInCar == girders) continue;
                if (c.logicCar.CurrentCargoTypeInCar != CargoType.None) TorpedoRuns.EmptyCarPublic(c);
                // Keith (2027-01-01): one pull loads them all. If the cars move, the crane waits for them to stop and
                // then carries on (no new pull); it gives up only if the flatcars leave the spur.
                bool waited = false;
                while (flats.Any(x => x != null && x.GetAbsSpeed() > 0.3f))
                {
                    if (!waited) { waited = true; CraneSite.SetDisplay("CRANE WAITING\n\nStop the train to\ncarry on loading."); Notify.Show("The flatcars are moving: the crane waits and carries on loading once they stop.", 8f); }
                    if (flats.Count(x => OnTrack(x, spur)) < n) break;
                    yield return new WaitForSeconds(0.5f);
                }
                if (c == null || flats.Count(x => OnTrack(x, spur)) < n)
                {
                    _busy = false;
                    Runner.Instance.StartCoroutine(CraneSite.Park());
                    CraneSite.SetDisplay(CraneSite.IdleText());
                    Notify.Show("The flatcars left the girder spur, so the crane stopped. Bring them back under the crane and pull the lever to load the rest.", 8f);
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
                    Log.Warn($"Girder not set on {c?.ID} ({i} of {n}).");
                    yield break;
                }
                Log.Info($"Girder set on {c.ID} ({i} of {n}).");
                CraneSite.SetDisplay($"LOADING GIRDERS\n\nCar {i} of {n} loaded");
            }
            yield return CraneSite.Park();
            EnsureCarVisuals(st);
            _busy = false;
            int done = LoadedFlats(st);
            Log.Info($"Girders loaded: {done} of {TotalFlats} build flatcars now carry girders.");
            if (done < TotalFlats)
            {
                CraneSite.SetDisplay($"{done} OF {TotalFlats} LOADED\n\nPark them on the\ngirder siding ({LoopTrackId}).");
                Notify.Show($"{n} flatcars carry bridge girders ({done} of {TotalFlats}). Park them on the girder siding ({LoopTrackId}), east of the main line just south of the Machine Factory: " +
                            "pull them south past the siding switch, then push them north into the siding (caboose first, up to the bumper), stop, set a handbrake and uncouple. " +
                            $"Then fetch the six flatcars from {D5Text}, load them here and couple them on. Keep it gentle: girders are oversize.", 20f);
            }
            else
            {
                CraneSite.SetDisplay($"ALL {TotalFlats} CARS LOADED\n\nCouple them on the\ngirder siding ({LoopTrackId}).");
                Notify.Show($"All {TotalFlats} flatcars carry bridge girders. Couple them to the caboose on the girder siding ({LoopTrackId}), " +
                            "set a handbrake, and hand in the train build job at the Machine Factory office.", 20f);
            }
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
            foreach (var c in SetCars(st).Concat(StagedCars(st)))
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
            if (task == null || !task.StartsWith(TaskPrefix) || task == BuildTask) return 1f;
            var st = State;
            return st == null ? 1f : SpeedFactor(st) * (PilotWithTrain(st) ? 1f : 0.5f);
        }

        // ---------------- hand-in ----------------

        public static void OnDelivered(string taskId, Job job)
        {
            var st = State;
            if (st == null || taskId == null || !taskId.StartsWith(TaskPrefix)) return;
            if (taskId == BuildTask) { OnBuilt(st); return; }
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
            if (HaulReady(st))
            {
                if (!ModJobs.IsTaken(Task(st))) return ": train built, take the haul job at the MF office";
                return $": haul under way to {GirderDestTrack} (pay {Mathf.RoundToInt(SpeedFactor(st) * 100f)}%)";
            }
            if (!st.BuildSpawned) return ": girder flatcars being placed at MF";
            if (!ModJobs.Has(BuildTask)) return ": build job being set up at the MF office";
            int loaded = LoadedFlats(st);
            if (loaded >= TotalFlats && BuildNotReady(st) == null) return $": {TotalFlats} of {TotalFlats} loaded and coupled, set a handbrake and hand in the build job at MF";
            if (!ModJobs.IsTaken(BuildTask)) return ": build job on the MF office table";
            var cab = Caboose(st);
            string cabText = st.FirstSetParked ? ", first six parked in the siding" : cab != null && OnTrack(cab, Loop) ? ", caboose in the siding (set a handbrake to park)" : "";
            return $": build job taken, {loaded} of {TotalFlats} flatcars loaded{cabText}";
        }

        private static string _lastNow;
        private static float _nextNowCheck;

        /// <summary>Redraws the Work Order when its girder line would read differently (job taken, cars coupled, pay dropping).</summary>
        private static void WatchOrderLine(Chapter4State st)
        {
            if (Time.time < _nextNowCheck) return;
            _nextNowCheck = Time.time + 3f;
            string now;
            try { now = Now(st); } catch { return; }
            if (_lastNow == null) { _lastNow = now; return; }
            if (now == _lastNow) return;
            _lastNow = now;
            Chapter4.RefreshOrders();
        }

        // ---------------- removal ----------------

        public static int DeleteSet()
        {
            var st = State;
            if (st == null) return 0;
            var cars = SetCars(st).Concat(StagedCars(st)).Concat(Caboose(st) != null ? new[] { Caboose(st) } : new TrainCar[0]).Where(c => c != null).Distinct().ToList();
            st.SetCars.Clear(); st.StagedCars = new List<string>(); st.CabooseGuid = null; st.BuildSpawned = false;
            st.GirderPhase = PhaseEmpty;
            DeleteCars(cars);
            return cars.Count;
        }

        public static void ForgetSet(Chapter4State st) { foreach (var c in SetCars(st).Concat(StagedCars(st))) c.preventDelete = false; if (Caboose(st) != null) Caboose(st).preventDelete = false; }

        // ---------------- test buttons ----------------

        public static string DevLoadNow()
        {
            var st = State;
            if (!Chapter4.GirdersOpen(st)) return "The girder line isn't open (stock the welding shop first: add-100-t buttons).";
            if (HaulReady(st)) return "The train is already built.";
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
            return $"Train build cars: {SetCars(st).Count} of {TotalFlats} flatcars, caboose {(Caboose(st) != null ? Caboose(st).ID : "missing")}, D3 {(D3Rail() != null ? "found" : "NOT found")}, D5 {(D5Rail() != null ? "found" : "NOT found")}." +
                   (SetCars(st).Count == 0 ? " " + (BlockedText() ?? "See the log.") : "");
        }

        public static string DevOverspeed()
        {
            var st = State;
            if (st == null || !HaulReady(st)) return "The girder haul hasn't started (hand in the train build first).";
            st.OverSeconds += 10f;
            return $"Added 10 s over the limit: the girder job now pays {Mathf.RoundToInt(SpeedFactor(st) * 100f)}% (before the pilot caboose check).";
        }

        /// <summary>Test: loads any empty build flatcars where they stand and counts the build as handed in; or, once built, the haul as delivered.</summary>
        public static string DevCompleteLoad()
        {
            var st = State;
            if (!Chapter4.GirdersOpen(st)) return "The girder line isn't open.";
            if (!HaulReady(st))
            {
                if (!st.BuildSpawned) return "The train build cars aren't placed yet.";
                GirderLook.EnsureVisuals();
                var g = Girders;
                foreach (var c in SetCars(st)) if (c.logicCar.CurrentCargoTypeInCar != g) { if (c.logicCar.CurrentCargoTypeInCar != CargoType.None) TorpedoRuns.EmptyCarPublic(c); c.logicCar.LoadCargo(c.cargoCapacity, g); }
                EnsureCarVisuals(st);
                if (ModJobs.Has(BuildTask)) ModJobs.Withdraw(BuildTask, keepCars: true);
                OnBuilt(st);
                return "Loaded all twelve flatcars where they stand and counted the train build as handed in; the haul job appears at MF shortly.";
            }
            var task = Task(st);
            var job = ModJobs.JobFor(task);
            ModJobs.Withdraw(task, keepCars: true);
            OnDelivered(task, job);
            return "Counted the girder haul as delivered.";
        }

        /// <summary>
        /// Test (Keith 1 Jan): the girder haul counted as delivered at GF without driving it. Does the train build first if it
        /// isn't handed in yet. Whatever haul job is on the board or taken is withdrawn (no pay); the flatcars and the caboose
        /// are removed from the girder siding, as if they had gone to GF.
        /// </summary>
        public static string DevDeliverHaul()
        {
            var st = State;
            if (!Chapter4.GirdersOpen(st)) return "The girder line isn't open.";
            bool built = false;
            if (!HaulReady(st))
            {
                if (!st.BuildSpawned) return "The train build cars aren't placed yet.";
                if (ModJobs.Has(BuildTask)) ModJobs.Withdraw(BuildTask, keepCars: true);
                GuardBuildJobs(st);
                OnBuilt(st);
                built = true;
            }
            var task = Task(st);
            var job = ModJobs.JobFor(task);
            if (ModJobs.Has(task)) ModJobs.Withdraw(task, keepCars: true);
            var cars = StagedCars(st).Concat(Caboose(st) != null ? new[] { Caboose(st) } : new TrainCar[0]).ToList();
            OnDelivered(task, job);
            DeleteCars(cars);
            return (built ? "Counted the train build as handed in, then " : "Counted ") +
                   $"the girder haul as delivered at GF ({cars.Count} cars removed, no job pay). Chapter 4's girder task is done.";
        }

        public static string Status()
        {
            var st = State;
            if (st == null) return "-";
            var job = ModJobs.Has(BuildTask) ? (ModJobs.IsTaken(BuildTask) ? "taken" : "on the board") : "none";
            return (HaulReady(st)
                       ? $"Train built · HAUL {StagedCars(st).Count} flatcars, {st.OverSeconds:0} s over, pilot {(PilotWithTrain(st) ? "with train" : "not with train")}"
                       : $"Train build: {LoadedFlats(st)} of {TotalFlats} loaded, {SetCars(st).Count} of {TotalFlats} flatcars, job {job}" + (st.BuildSpawned && BuildNotReady(st) is string w ? $" (not ready: {w})" : "")) +
                   $" · caboose {(Caboose(st) != null ? Caboose(st).ID : "none")} · D3/D5 {(D3Rail() != null ? "found" : "missing")}/{(D5Rail() != null ? "found" : "missing")} · crane {(CraneSite.Built ? "built" : "not built")}, panel {(CraneSite.Panel != null ? "ready" : "missing")}" +
                   (BlockedText() is string b ? " · " + b : "");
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

    /// <summary>Keith (2027-01-01): the train build job can't be handed in until all twelve flatcars carry girders.</summary>
    [HarmonyPatch(typeof(Job), nameof(Job.ValidateJobFinished))]
    internal static class GirderBuildFinishedPatch
    {
        private static void Postfix(Job __instance, ref bool __result)
        {
            try { if (__result && __instance.State == JobState.InProgress && !GirderLine.BuildHandInAllowed(__instance, tell: false)) __result = false; } catch { }
        }
    }

    /// <summary>Tells the player why the train build hand-in was refused at the validator.</summary>
    [HarmonyPatch(typeof(JobsManager), nameof(JobsManager.TryToCompleteAJob))]
    internal static class GirderBuildHandInPatch
    {
        private static void Prefix(Job job)
        {
            try { if (job != null && job.State == JobState.InProgress) GirderLine.BuildHandInAllowed(job, tell: true); } catch { }
        }
    }

    /// <summary>The job papers describe the train build and the oversize girder run.</summary>
    [HarmonyPatch(typeof(DV.Booklets.C), nameof(DV.Booklets.C.GetJobDescription))]
    internal static class GirderJobTextPatch
    {
        private static void Postfix(DV.Booklets.Job_data job, ref string __result)
        {
            try
            {
                if (job == null || string.IsNullOrEmpty(job.ID)) return;
                var task = ModJobs.TaskForId(job.ID);
                if (task == GirderLine.BuildTask)
                    __result = $"TRAIN BUILD: 1) Load the cars from D3P and D5P at the crane (Z1P). 2) Couple all {GirderLine.TotalFlats} and the caboose on Z2P. 3) Set a handbrake and hand in here.";
                else if (task != null && task.StartsWith(GirderLine.TaskPrefix))
                    __result = $"OVERSIZE LOAD: bridge girders. Max {GirderLine.SpeedLimitKmh:0} km/h; keep the caboose in the train as the pilot car. " + __result;
            }
            catch { }
        }
    }

    /// <summary>
    /// Keith (2027-01-02): the train build job's booklet shows Couple, Load at the crane (Z1P), Uncouple at Z2P.
    /// The vanilla empty-haul booklet's Haul page is swapped for a Load page; page count and numbering stay the same.
    /// Only the printed pages change; the job's tasks and hand-in checks don't.
    /// </summary>
    [HarmonyPatch(typeof(DV.Booklets.BookletCreator_Job), "InitializeEmptyHaulJobBooklet")]
    internal static class GirderBuildBookletPatch
    {
        private static void Postfix(DV.Logic.Job.EmptyHaulJobData data, List<DV.RenderTextureSystem.BookletRender.TemplatePaperData> __result)
        {
            try
            {
                if (data?.job == null || __result == null || ModJobs.TaskForId(data.job.ID) != GirderLine.BuildTask) return;
                int i = __result.FindIndex(p => p is DV.RenderTextureSystem.BookletRender.TaskTemplatePaperData t && t.taskType == DV.Localization.LocalizationAPI.L("job/task_type_haul"));
                if (i < 0) { Log.Warn("Train build booklet: no Haul page found; left as it is."); return; }
                var old = (DV.RenderTextureSystem.BookletRender.TaskTemplatePaperData)__result[i];
                var origin = data.job.chainOriginStationInfo;
                __result[i] = new DV.RenderTextureSystem.BookletRender.TaskTemplatePaperData(
                    old.stepNum, DV.Localization.LocalizationAPI.L("job/task_type_load"), DV.Localization.LocalizationAPI.L("job/task_desc_load"),
                    origin.YardID, origin.StationColor, CraneSite.TrackId.Substring(CraneSite.TrackId.LastIndexOf('-') + 1), DV.Booklets.C.TRACK_COLOR,
                    "", "", DV.RenderTextureSystem.BookletRender.TemplatePaperData.NOT_USED_COLOR,
                    data.transportingCars, null, old.pageNumber, old.totalPages);
                Log.Info($"Train build booklet for {data.job.ID}: Haul page replaced by Load at {CraneSite.TrackId}.");
            }
            catch (Exception e) { Log.Warn("Train build booklet change failed: " + e.Message); }
        }
    }
}
