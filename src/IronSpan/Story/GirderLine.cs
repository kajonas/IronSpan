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
        /// <summary>The single train build job of v0.7.1 to v0.7.11 (replaced by orders A and B; still withdrawn from old saves).</summary>
        public const string BuildTask = TaskPrefix + "build";
        /// <summary>Keith (2027-01-02): two train build orders on the MF table together. A: the D3P six (with the caboose), B: the D5P six.</summary>
        public const string BuildTaskA = TaskPrefix + "buildA", BuildTaskB = TaskPrefix + "buildB";
        public static readonly string[] BuildTasks = { BuildTaskA, BuildTaskB };
        public static bool IsBuild(string task) => task == BuildTaskA || task == BuildTaskB;
        public static string Letter(string task) => task == BuildTaskA ? "A" : "B";
        private static string Other(string task) => task == BuildTaskA ? BuildTaskB : BuildTaskA;
        private static string StartName(string task) => task == BuildTaskA ? "D3P" : "D5P";
        public static bool HandedIn(Chapter4State st, string task) => st?.BuildsHandedIn != null && st.BuildsHandedIn.Contains(task);
        /// <summary>The girder siding's bumper (absolute, from the track layout).</summary>
        private static readonly Vector2 SidingBumper = new Vector2(2557.62f, 10374.96f);
        public const string LoopTrackId = "MF-Z2P";
        public const int Layout = 8; // 8: orders A/B re-offered at the split pay (v0.7.13); 7: two train build orders A and B (v0.7.12); 6: same as 5 with the D3 caboose at the north end (v0.7.5); 5: the cars wait on MF-D3P (six + caboose) and MF-D5P (six); none at the crane
        public const int Flats = 6;
        public const float SpeedLimitKmh = 40f, CountAboveKmh = 45f, LoadSecondsPerCar = 16f;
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
        /// <summary>An order's six flatcars: A = the first six placed (D3P), B = the next six (D5P).</summary>
        public static List<TrainCar> OrderCars(Chapter4State st, string task)
        {
            var g = st?.SetCars ?? new List<string>();
            return ByGuids(task == BuildTaskA ? g.Take(Flats) : g.Skip(Flats).Take(Flats));
        }
        private static HashSet<string> OrderGuids(Chapter4State st, string task)
        {
            var g = st?.SetCars ?? new List<string>();
            var set = new HashSet<string>(task == BuildTaskA ? g.Take(Flats) : g.Skip(Flats).Take(Flats));
            if (task == BuildTaskA && !string.IsNullOrEmpty(st?.CabooseGuid)) set.Add(st.CabooseGuid);
            return set;
        }
        private static bool AnyBuildTaken() => BuildTasks.Any(ModJobs.IsTaken) || ModJobs.IsTaken(BuildTask);
        private static void WithdrawBuilds()
        {
            foreach (var t in BuildTasks.Concat(new[] { BuildTask })) if (ModJobs.Has(t)) ModJobs.Withdraw(t, keepCars: true);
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

        /// <summary>After Chapter 4: the delivered girder flatcars wait, loaded, at the Goods Factory (Keith, 2027-01-02).</summary>
        private static void KeepDelivered(Chapter4State st)
        {
            foreach (var c in StagedCars(st)) if (c != null) c.preventDelete = true;
            if (!ReferenceEquals(_carsCheckedFor, st)) { _carsCheckedFor = st; EnsureCarVisuals(st); }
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
                if (AnyBuildTaken()) { if (_shortChecks++ == 0) Log.Warn($"Train build: only {flats.Count} of {TotalFlats} flatcars{(cab == null ? " and no caboose" : "")} found while the job is taken; abandon the job to get a fresh set."); return; }
                if (++_shortChecks < 3) { Log.Warn($"Train build: only {flats.Count} of {TotalFlats} flatcars{(cab == null ? " and no caboose" : "")} found; checking again in 30 s."); return; }
                _shortChecks = 0;
                Log.Warn($"Train build: cars are missing ({flats.Count} of {TotalFlats} flatcars, caboose {(cab != null ? cab.ID : "missing")}); replacing them with a fresh set.");
                WithdrawBuilds();
                DeleteCars(flats.Concat(cab != null ? new[] { cab } : new TrainCar[0]));
                st.SetCars.Clear(); st.CabooseGuid = null; st.BuildSpawned = false; st.BuildsHandedIn = new List<string>();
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
                st.BuildSpawned = true; st.FirstSetParked = false; st.BuildsHandedIn = new List<string>(); _nextBuildOffer = 0f; _blocked = null;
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
            if (st != null && st.Complete && st.StagedCars != null && st.StagedCars.Count > 0) KeepDelivered(st);
            if (!Chapter4.GirdersOpen(st)) return;
            WatchOrderLine(st);
            if (st.GirderLayout == 5) FixBackwardSet(st);
            if (st.GirderLayout == 6) UpgradeToTwoOrders(st);
            if (st.GirderLayout == 7) RepriceOrders(st);
            else if (st.GirderLayout < Layout && !Migrate(st)) return;
            KeepSet(st);
            if (!ReferenceEquals(_carsCheckedFor, st)) { _carsCheckedFor = st; EnsureCarVisuals(st); }
            if (!HaulReady(st))
            {
                if (st.BuildSpawned) GuardBuildJobs(st);
                if (st.BuildSpawned && Time.time >= _nextBuildOffer) OfferBuilds(st);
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
            st.GirderLayout = 6; // then on to the two orders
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
            WithdrawBuilds();
            foreach (var c in chains) ModJobs.WithdrawStray(c);
            DeleteCars(flats.Concat(new[] { cab }));
            st.SetCars.Clear(); st.CabooseGuid = null; st.BuildSpawned = false;
            _nextSpawn = Time.time + 3f; _nextBuildOffer = 0f;
            Log.Info($"Girder cars: removed the back-to-front set ({flats.Count} flatcars, caboose) and {chains.Count} job(s); placing them again with the caboose at the north end of MF-D3P.");
        }

        /// <summary>Once, for saves from earlier girder plans: clear the old cars and jobs, and start the train build.</summary>
        private static bool Migrate(Chapter4State st)
        {
            if (ModJobs.IsTaken(Task(st)) || AnyBuildTaken()) return false; // a girder job is running: wait until it's done or abandoned
            if (ModJobs.Has(Task(st))) ModJobs.Withdraw(Task(st));
            foreach (var t in BuildTasks.Concat(new[] { BuildTask })) if (ModJobs.Has(t)) ModJobs.Withdraw(t);
            var old = SetCars(st).Concat(StagedCars(st)).Concat(Caboose(st) != null ? new[] { Caboose(st) } : new TrainCar[0]).ToList();
            DeleteCars(old);
            st.SetCars.Clear(); st.StagedCars = new List<string>(); st.CabooseGuid = null; st.BuildSpawned = false; st.BuildsHandedIn = new List<string>();
            st.GirderLoadsDone = 0; st.GirderPhase = PhaseEmpty; st.OverSeconds = 0f;
            st.GirderLayout = Layout;
            _nextSpawn = Time.time + 2f;
            Log.Info($"Girder line moved to the train build job: removed the old cars ({old.Count}); six flatcars go on the crane spur, six and the caboose on MF D3.");
            return true;
        }

        private static float _nextParkNote, _nextPurge;

        /// <summary>
        /// Once, for careers from v0.7.4 to v0.7.11 (Keith, 2027-01-02): the single train build job is replaced by orders A
        /// and B. The old job is withdrawn (taken or not); the cars stay where they are, loaded or not.
        /// </summary>
        private static void UpgradeToTwoOrders(Chapter4State st)
        {
            st.GirderLayout = Layout;
            if (HaulReady(st)) return;
            bool wasTaken = ModJobs.IsTaken(BuildTask);
            bool had = ModJobs.Has(BuildTask);
            if (had) ModJobs.Withdraw(BuildTask, keepCars: true);
            var all = new HashSet<string>(st.SetCars ?? new List<string>());
            if (!string.IsNullOrEmpty(st.CabooseGuid)) all.Add(st.CabooseGuid);
            int strays = 0;
            foreach (var c in ModJobs.ChainsWithCars(all)) { ModJobs.WithdrawStray(c); strays++; }
            st.BuildsHandedIn = new List<string>();
            st.BuildNoticeShown = false;
            _nextBuildOffer = Time.time + 2f;
            Log.Info($"Girder line: the single train build job is replaced by orders A and B (old job {(had ? (wasTaken ? "taken, withdrawn" : "on the board, withdrawn") : "none")}, {strays} other job(s) removed); the cars stay where they are.");
            if (wasTaken)
                Notify.Show("The train build job is replaced by two orders, A and B, on the Machine Factory office table. The old job's booklet is void: throw it away.");
        }

        /// <summary>Once, for v0.7.12 careers: orders A and B still on the table are offered again at the split pay (half the old 12-car job each).</summary>
        private static void RepriceOrders(Chapter4State st)
        {
            st.GirderLayout = Layout;
            foreach (var t in BuildTasks)
                if (ModJobs.Has(t) && !ModJobs.IsTaken(t)) { ModJobs.Withdraw(t, keepCars: true); Log.Info($"Train build order {Letter(t)}: offered again at the split pay."); }
            _nextBuildOffer = Time.time + 2f;
        }

        private static float _nextGuard;
        private static JobChainController _heldBuild;

        /// <summary>
        /// Bug fix (v0.7.5, Keith 1 Jan), for both orders: if the mod lost track of an order's job but a live job holds
        /// exactly that order's cars, take it back instead of offering a new one; remove every other job holding build cars.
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
            var keep = new HashSet<JobChainController>();
            foreach (var task in BuildTasks)
            {
                if (HandedIn(st, task)) continue;
                var own = OrderGuids(st, task);
                if (!ModJobs.Has(task))
                {
                    var pick = chains.Where(c => c.carsForJobChain.All(car => car != null && own.Contains(car.carGuid)))
                        .OrderByDescending(c => c.currentJobInChain.State == JobState.InProgress).FirstOrDefault();
                    if (pick != null)
                    {
                        Log.Warn($"Train build order {Letter(task)} dropped out of the mod's list; taking job {pick.currentJobInChain.ID} back instead of offering a new one.");
                        ModJobs.Adopt(task, pick);
                    }
                }
                if (ModJobs.Has(task)) keep.Add(ModJobs.ChainFor(task));
            }
            int removed = 0;
            foreach (var c in chains) if (!keep.Contains(c)) { ModJobs.WithdrawStray(c); removed++; }
            if (removed > 0) { Log.Warn($"Removed {removed} extra train build job(s)."); Chapter4.RefreshOrders(); }
        }

        /// <summary>True when a job holds any of the train build cars (used to stop a stray copy being handed in).</summary>
        private static bool HoldsBuildCars(Chapter4State st, Job job)
        {
            var guids = new HashSet<string>(st.SetCars ?? new List<string>());
            if (!string.IsNullOrEmpty(st.CabooseGuid)) guids.Add(st.CabooseGuid);
            return ModJobs.ChainsWithCars(guids).Any(c => c.currentJobInChain == job);
        }

        /// <summary>Offers every train build order that isn't on the table, taken or handed in.</summary>
        private static void OfferBuilds(Chapter4State st)
        {
            _nextBuildOffer = Time.time + 30f;
            if (SetCars(st).Count != TotalFlats || Caboose(st) == null) return;
            var mf = StationController.GetStationByYardID(Chapter4.FactoryYard);
            bool any = false;
            foreach (var task in BuildTasks)
            {
                if (HandedIn(st, task) || ModJobs.Has(task)) continue;
                // The caboose is never a job car: the game counts cabooses as service cars and its debt controller throws on
                // them after the job is on the board (the cause of the repeated offers, v0.7.7).
                var cars = OrderCars(st, task);
                if (cars.Count != Flats) { Log.Warn($"Train build order {Letter(task)}: only {cars.Count} of {Flats} flatcars found."); continue; }
                var rail = task == BuildTaskA ? D3Rail() : D5Rail();
                var startTrack = rail != null && RailTrackRegistry.RailTrackToLogicTrack.TryGetValue(rail, out var lt) ? lt : Spur;
                var why = ModJobs.CreateForCars(task, mf, startTrack, Loop, cars, Girders, IronSpanLicenses.OversizeLoad.Flag, wageScale: 4f, emptyHaul: true, payCars: TotalFlats, payShare: 1f / BuildTasks.Length);
                if (why != null) { Log.Warn($"Could not offer train build order {Letter(task)}: {why}. Trying again in 30 s."); continue; }
                any = true;
                Log.Info($"Train build order {Letter(task)} offered at MF: {cars.Count} flatcars {startTrack?.ID?.FullDisplayID} -> {LoopTrackId}, job {ModJobs.JobFor(task)?.ID}.");
            }
            if (!any) return;
            if (!st.BuildNoticeShown && BuildTasks.All(t => HandedIn(st, t) || ModJobs.Has(t)))
            {
                st.BuildNoticeShown = true;
                Notify.Show($"Two train build orders are waiting at the Machine Factory office: order A for the flatcars and caboose on MF-D3P, order B for the flatcars on MF-D5P. " +
                            $"Each should be loaded at the gantry crane ({CraneSite.TrackId}) and delivered to the girder siding ({LoopTrackId}). Check your Work Order ({Chapter4.LicenseName}) for progress.");
            }
            Chapter4.RefreshOrders();
        }

        private static Vector2 Abs(TrainCar c) { var p = c.transform.position - SiteMarkers.CurrentMove(); return new Vector2(p.x, p.z); }

        /// <summary>True when the caboose stands nearer the siding bumper than every girder flatcar (the back of the train leaving south).</summary>
        private static bool CabooseAtBack(Chapter4State st)
        {
            var cab = Caboose(st); var flats = SetCars(st);
            if (cab == null || flats.Count == 0) return false;
            Vector2 bumper = SidingBumper;
            try
            {
                var rail = Loop != null && RailTrackRegistry.LogicToRailTrack.TryGetValue(Loop, out var rt) ? rt : null;
                if (rail != null)
                {
                    var pts = rail.GetKinkedPointSet().points;
                    var a = (Vector3)pts[0].position; var b = (Vector3)pts[pts.Length - 1].position;
                    var va = new Vector2(a.x, a.z); var vb = new Vector2(b.x, b.z);
                    bumper = Vector2.Distance(va, SidingBumper) < Vector2.Distance(vb, SidingBumper) ? va : vb;
                }
            }
            catch { }
            float dc = Vector2.Distance(Abs(cab), bumper);
            return flats.All(f => Vector2.Distance(Abs(f), bumper) > dc);
        }

        /// <summary>
        /// Keith (2027-01-02): what stops an order being handed in, as lines for the printed report (empty = fine). The first
        /// order handed in needs only its own six loaded (the game checks the siding, the coupling and a handbrake). The second
        /// needs the whole train: all twelve loaded, all thirteen cars on the siding, coupled, and the caboose at the back.
        /// </summary>
        public static List<string> BuildProblems(Chapter4State st, string task)
        {
            var list = new List<string>();
            var g = Girders;
            var own = OrderCars(st, task);
            if (own.Count != Flats) { list.Add("Some of this order's flatcars are missing"); return list; }
            if (own.Any(c => c.logicCar.CurrentCargoTypeInCar != g)) list.Add($"Load all {Flats} flatcars at the crane ({CraneSite.TrackId.Substring(3)})");
            if (!HandedIn(st, Other(task))) return list;
            var flats = SetCars(st); var cab = Caboose(st); var loop = Loop;
            if (flats.Count != TotalFlats || cab == null) { list.Add("Some of the girder train's cars are missing"); return list; }
            int loaded = LoadedFlats(st);
            if (loaded < TotalFlats && !list.Any()) list.Add($"All {TotalFlats} flatcars must carry girders ({loaded} do)");
            if (flats.Any(c => !OnTrack(c, loop)) || !OnTrack(cab, loop)) list.Add($"All {TotalFlats} flatcars and the caboose must stand on {LoopTrackId.Substring(3)}");
            else
            {
                if (cab.trainset == null || flats.Any(c => c.trainset != cab.trainset)) list.Add($"The caboose and all {TotalFlats} flatcars must be coupled together");
                if (!CabooseAtBack(st)) list.Add("Caboose must be shunted to the back of the train");
            }
            return list;
        }

        /// <summary>Why the whole train isn't ready for the second hand-in, or null (used by the Work Order line).</summary>
        public static string BuildNotReady(Chapter4State st)
        {
            var open = BuildTasks.FirstOrDefault(t => !HandedIn(st, t));
            if (open == null) return null;
            var p = BuildProblems(st, open);
            return p.Count == 0 ? null : p[0];
        }

        /// <summary>Hand-in check: called by the job patches for the train build orders.</summary>
        public static bool BuildHandInAllowed(Job job, bool tell)
        {
            var st = State;
            if (st == null) return true;
            var task = ModJobs.TaskFor(job);
            if (!IsBuild(task))
            {
                if (task != null || HaulReady(st) || !HoldsBuildCars(st, job)) return true;
                if (tell) Notify.Show("This is a stray copy of a train build order and can't be handed in. It will be removed; use the orders on the MF table.");
                return false; // a stray copy holding the build cars never pays
            }
            return BuildProblems(st, task).Count == 0;
        }

        /// <summary>An order is handed in: the first gets a message, the second makes the train (the haul is offered).</summary>
        private static void OnOrderHandedIn(Chapter4State st, string task)
        {
            if (st.BuildsHandedIn == null) st.BuildsHandedIn = new List<string>();
            if (!st.BuildsHandedIn.Contains(task)) st.BuildsHandedIn.Add(task);
            Log.Info($"Train build order {Letter(task)} handed in ({st.BuildsHandedIn.Count} of {BuildTasks.Length}).");
            if (BuildTasks.All(t => HandedIn(st, t))) { OnBuilt(st); return; }
            Notify.Progress(Chapter4.LicenseName, $"Train build order {Letter(task)} is handed in: its six girder flatcars stand on the girder siding ({LoopTrackId}).");
            Chapter4.RefreshOrders();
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
                    ? $"Both orders' flatcars carry girders. Deliver them to the girder siding ({LoopTrackId}) and hand in the orders at the Machine Factory office."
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
            // Keith (2027-01-02): count per order, the six under the crane, not all twelve.
            var touched = BuildTasks.Where(t => OrderGuids(st, t).Overlaps(flats.Where(c => c != null).Select(c => c.CarGUID))).ToList();
            if (touched.Count == 0) touched = BuildTasks.ToList();
            var parts = touched.Select(t => (t, n: OrderCars(st, t).Count(c => c.logicCar.CurrentCargoTypeInCar == girders))).ToList();
            CraneSite.SetDisplay(string.Join("\n", parts.Select(p => $"ORDER {Letter(p.t)}: {p.n} OF {Flats} LOADED")) + $"\n\nDeliver them to the\ngirder siding ({LoopTrackId}).");
            Notify.Show(string.Join(" ", parts.Select(p => p.n >= Flats
                ? $"Order {Letter(p.t)}: all {Flats} flatcars carry bridge girders. Deliver them to the girder siding ({LoopTrackId}) and hand in the order at the Machine Factory office."
                : $"Order {Letter(p.t)}: {p.n} of {Flats} flatcars carry bridge girders; bring the rest under the crane.")) + " Keep it gentle: girders are oversize.", 12f);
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
            if (task == null || !task.StartsWith(TaskPrefix) || task == BuildTask || IsBuild(task)) return 1f;
            var st = State;
            return st == null ? 1f : SpeedFactor(st) * (PilotWithTrain(st) ? 1f : 0.5f);
        }

        // ---------------- hand-in ----------------

        public static void OnDelivered(string taskId, Job job)
        {
            var st = State;
            if (st == null || taskId == null || !taskId.StartsWith(TaskPrefix)) return;
            if (taskId == BuildTask) { OnBuilt(st); return; }
            if (IsBuild(taskId)) { OnOrderHandedIn(st, taskId); return; }
            bool pilot = PilotWithTrain(st);
            float speed = SpeedFactor(st);
            float factor = speed * (pilot ? 1f : 0.5f);
            if (job != null) SettledPay[job.ID] = factor;
            // Keith (2027-01-02): the 12 flatcars stay loaded on GF-D5I, held by the mod, for the coating in Chapter 5.
            // Only the pilot caboose is let go.
            foreach (var c in StagedCars(st)) if (c != null) c.preventDelete = true;
            if (Caboose(st) != null) Caboose(st).preventDelete = false;
            st.CabooseGuid = null;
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

        /// <summary>All the girder lines' live status together (the Work Order redraws when it changes).</summary>
        public static string Now(Chapter4State st) =>
            !Chapter4.GirdersOpen(st) ? "" : string.Join("|", BuildTasks.Select(t => OrderStatus(st, t))) + "|" + HaulStatus(st);

        /// <summary>Keith (2027-01-02): one Work Order line per order; this is its live status after the route.</summary>
        public static string OrderStatus(Chapter4State st, string task)
        {
            if (st == null || !Chapter4.GirdersOpen(st) || HandedIn(st, task) || HaulReady(st)) return "";
            if (!st.BuildSpawned) return ": flatcars being placed at MF";
            if (!ModJobs.Has(task)) return ": order being set up at the MF office";
            int loaded = OrderCars(st, task).Count(c => c.logicCar.CurrentCargoTypeInCar == Girders);
            if (!ModJobs.IsTaken(task)) return $": on the MF office table, {loaded} of {Flats} loaded";
            string ready = loaded >= Flats && BuildProblems(st, task).Count == 0 && OrderCars(st, task).All(c => OnTrack(c, Loop)) ? ", ready to hand in" : "";
            return $": taken, {loaded} of {Flats} loaded{ready}";
        }

        public static string HaulStatus(Chapter4State st)
        {
            if (st == null || !Chapter4.GirdersOpen(st) || !HaulReady(st)) return "";
            if (!ModJobs.IsTaken(Task(st))) return ": take the haul job at the MF office";
            return $": under way (pay {Mathf.RoundToInt(SpeedFactor(st) * 100f)}%)";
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
                WithdrawBuilds();
                st.BuildsHandedIn = new List<string>(BuildTasks);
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
                WithdrawBuilds();
                st.BuildsHandedIn = new List<string>(BuildTasks);
                OnBuilt(st);
                built = true;
            }
            var task = Task(st);
            var job = ModJobs.JobFor(task);
            if (ModJobs.Has(task)) ModJobs.Withdraw(task, keepCars: true);
            var cars = Caboose(st) != null ? new List<TrainCar> { Caboose(st) } : new List<TrainCar>();
            OnDelivered(task, job);
            DeleteCars(cars);
            return (built ? "Counted the train build as handed in, then " : "Counted ") +
                   $"the girder haul as delivered at GF (caboose removed, the {StagedCars(st).Count} loaded flatcars stay where they are, no job pay). Chapter 4's girder task is done.";
        }

        /// <summary>
        /// Test (Keith 2 Jan): print a look-only copy of a train build order's papers (the table sheet and the booklet) in
        /// front of the player, whatever stage the chapter is at. No job is made: the papers belong to no job, can't be
        /// validated, and are gone after a reload. The cars are only read for the pictures.
        /// </summary>
        public static string DevPrintOrderPapers(string task)
        {
            var st = State;
            if (st == null) return "Load a career first.";
            var guids = st.SetCars != null && st.SetCars.Count >= TotalFlats ? st.SetCars : st.StagedCars;
            var g = guids ?? new List<string>();
            var cars = ByGuids(task == BuildTaskA ? g.Take(Flats) : g.Skip(Flats).Take(Flats));
            if (cars.Count != Flats) return $"Order {Letter(task)}'s six flatcars aren't around (found {cars.Count}).";
            var cam = PlayerManager.PlayerTransform;
            var mf = StationController.GetStationByYardID(Chapter4.FactoryYard);
            var rail = task == BuildTaskA ? D3Rail() : D5Rail();
            var start = rail != null && RailTrackRegistry.RailTrackToLogicTrack.TryGetValue(rail, out var lt) ? lt : Spur;
            if (cam == null || mf == null || Loop == null || start == null) return "The player, MF or its tracks aren't ready.";
            string id = $"MF-PREVIEW-{Letter(task)}";
            try
            {
                ModJobs.MarkPreview(id, task);
                var t = new TransportTask(TrainCar.ExtractLogicCars(cars), Loop, start);
                var job = new Job(t, JobType.EmptyHaul, 600f, 33220f, new StationsChainData(Chapter4.FactoryYard, Chapter4.FactoryYard), id, IronSpanLicenses.OversizeLoad.Flag);
                var data = new DV.Booklets.Job_data(job);
                var pos = cam.position + cam.forward * 0.8f + Vector3.up * 1.2f;
                var rot = Quaternion.LookRotation(-cam.forward);
                DV.Booklets.BookletCreator_JobOverview.Create(data, pos, rot, GameObject.Find("origin_shift_parent")?.transform);
                DV.Booklets.BookletCreator_Job.Create(data, pos + cam.right * 0.4f, rot, GameObject.Find("origin_shift_parent")?.transform);
                try { SingletonBehaviour<IdGenerator>.Instance.UnregisterJobId(id); } catch { }
            }
            catch (Exception e) { Log.Warn("Printing the order papers failed: " + e); return "Printing failed: " + e.Message; }
            finally { ModJobs.MarkPreview(id, null); }
            return $"Printed a look-only copy of order {Letter(task)}'s table sheet and booklet in front of you (no job; gone after a reload).";
        }

        public static string Status()
        {
            var st = State;
            if (st == null) return "-";
            var job = string.Join(", ", BuildTasks.Select(t => Letter(t) + " " + (HandedIn(st, t) ? "handed in" : ModJobs.Has(t) ? (ModJobs.IsTaken(t) ? "taken" : "on the board") : "none")));
            return (HaulReady(st)
                       ? $"Train built · HAUL {StagedCars(st).Count} flatcars, {st.OverSeconds:0} s over, pilot {(PilotWithTrain(st) ? "with train" : "not with train")}"
                       : $"Train build: {LoadedFlats(st)} of {TotalFlats} loaded, {SetCars(st).Count} of {TotalFlats} flatcars, orders {job}" + (st.BuildSpawned && BuildNotReady(st) is string w ? $" (not ready: {w})" : "")) +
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
                if (task == GirderLine.BuildTaskA)
                    __result = $"TRAIN BUILD A: Pick up at D3P, load at Z1P, deliver to Z2P.";
                else if (task == GirderLine.BuildTaskB)
                    __result = $"TRAIN BUILD B: Pick up at D5P, load at Z1P, deliver to Z2P.";
                else if (task != null && task.StartsWith(GirderLine.TaskPrefix))
                    __result = $"OVERSIZE LOAD: bridge girders. Max {GirderLine.SpeedLimitKmh:0} km/h; keep the caboose in the train as the pilot car. " + __result;
            }
            catch { }
        }
    }

    /// <summary>
    /// Keith (2027-01-02): each train build order's booklet shows Couple, Load at the crane (Z1P), Uncouple at Z2P.
    /// The vanilla empty-haul booklet's Haul page is swapped for a Load page; page count and numbering stay the same.
    /// Only the printed pages change; the job's tasks and hand-in checks don't.
    /// </summary>
    [HarmonyPatch(typeof(DV.Booklets.BookletCreator_Job), "InitializeEmptyHaulJobBooklet")]
    internal static class GirderBuildBookletPatch
    {
        /// <summary>The Load page shows only the flatcars: order A's drawn caboose is left off it (it carries no girder).</summary>
        private static List<DV.Booklets.Car_data> LoadCars(List<DV.Booklets.Car_data> cars)
        {
            var cab = GirderLine.Caboose(Chapter4.State)?.logicCar?.ID;
            return cab == null ? cars : cars.Where(c => c.ID != cab).ToList();
        }

        private static void Postfix(DV.Logic.Job.EmptyHaulJobData data, List<DV.RenderTextureSystem.BookletRender.TemplatePaperData> __result)
        {
            try
            {
                if (data?.job == null || __result == null || !GirderLine.IsBuild(ModJobs.TaskForId(data.job.ID))) return;
                int i = __result.FindIndex(p => p is DV.RenderTextureSystem.BookletRender.TaskTemplatePaperData t && t.taskType == DV.Localization.LocalizationAPI.L("job/task_type_haul"));
                if (i < 0) { Log.Warn("Train build booklet: no Haul page found; left as it is."); return; }
                var old = (DV.RenderTextureSystem.BookletRender.TaskTemplatePaperData)__result[i];
                var origin = data.job.chainOriginStationInfo;
                __result[i] = new DV.RenderTextureSystem.BookletRender.TaskTemplatePaperData(
                    old.stepNum, DV.Localization.LocalizationAPI.L("job/task_type_load"), DV.Localization.LocalizationAPI.L("job/task_desc_load"),
                    origin.YardID, origin.StationColor, CraneSite.TrackId.Substring(CraneSite.TrackId.LastIndexOf('-') + 1), DV.Booklets.C.TRACK_COLOR,
                    "", "", DV.RenderTextureSystem.BookletRender.TemplatePaperData.NOT_USED_COLOR,
                    LoadCars(data.transportingCars), null, old.pageNumber, old.totalPages);
                Log.Info($"Train build booklet for {data.job.ID}: Haul page replaced by Load at {CraneSite.TrackId}.");
            }
            catch (Exception e) { Log.Warn("Train build booklet change failed: " + e.Message); }
        }
    }

    /// <summary>
    /// Keith (2027-01-02): a refused train build order's printed job report lists what's wrong, e.g. "Caboose must be shunted
    /// to the back of the train", as warning lines under the game's own ones.
    /// </summary>
    [HarmonyPatch(typeof(DV.Booklets.BookletCreator_JobReport), "GetReportTemplateData")]
    internal static class GirderBuildReportPatch
    {
        [ThreadStatic] internal static string ReportJobId;
        private static void Prefix(DV.Booklets.Job_data data) { ReportJobId = data?.ID; }
        private static void Postfix() { ReportJobId = null; }
    }

    [HarmonyPatch(typeof(DV.Booklets.BookletCreator_JobReport), "ExtractTaskInfo")]
    internal static class GirderBuildReportLinesPatch
    {
        private static void Postfix(List<DV.RenderTextureSystem.BookletRender.JobReportTasksTemplatePaperData.JobReportEntry> __result)
        {
            try
            {
                var id = GirderBuildReportPatch.ReportJobId;
                if (id == null || __result == null) return;
                GirderBuildReportPatch.ReportJobId = null; // once per report (the method also runs for nested tasks)
                var task = ModJobs.TaskForId(id);
                var st = Chapter4.State;
                if (!GirderLine.IsBuild(task) || st == null || GirderLine.HandedIn(st, task)) return;
                foreach (var line in GirderLine.BuildProblems(st, task))
                    __result.Insert(0, new DV.RenderTextureSystem.BookletRender.JobReportTasksTemplatePaperData.JobReportEntry(line, string.Empty,
                        DV.RenderTextureSystem.BookletRender.JobReportTasksTemplatePaperData.EntryState.WARNING));
            }
            catch (Exception e) { Log.Warn("Train build report lines failed: " + e.Message); }
        }
    }

    /// <summary>
    /// Keith (2027-01-02): order A's paperwork (table sheet and booklet) draws the caboose at the end of its six flatcars.
    /// Pictures only: the caboose stays out of the job's cars (a caboose as a job car breaks the game's job debt code).
    /// </summary>
    [HarmonyPatch(typeof(DV.Logic.Job.JobDataExtractor), nameof(DV.Logic.Job.JobDataExtractor.ExtractEmptyHaulJobData))]
    internal static class GirderBuildCabooseDrawPatch
    {
        private static void Postfix(DV.Booklets.Job_data job, ref DV.Logic.Job.EmptyHaulJobData __result)
        {
            try
            {
                if (job == null || __result?.transportingCars == null || ModJobs.TaskForId(job.ID) != GirderLine.BuildTaskA) return;
                var cab = GirderLine.Caboose(Chapter4.State);
                if (cab?.logicCar == null || __result.transportingCars.Any(c => c.ID == cab.logicCar.ID)) return;
                var cars = new List<DV.Booklets.Car_data>(__result.transportingCars) { new DV.Booklets.Car_data(cab.logicCar, false) };
                __result = new DV.Logic.Job.EmptyHaulJobData(__result.job, __result.startingTrack, __result.destinationTrack, cars);
            }
            catch (Exception e) { Log.Warn("Drawing the caboose on order A's papers failed: " + e.Message); }
        }
    }
}
