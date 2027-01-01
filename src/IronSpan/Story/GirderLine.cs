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
    /// Chapter 4, stage 3: the girder line. A set of a caboose (against the bumper) and six empty stake flatcars stands on
    /// the girder spur MF-Z1P. Stopped there, pulling the CRANE panel's lever has the gantry crane set a girder on each
    /// flatcar; then a girder job (Machine Factory to Goods Factory, oversize) goes on the board at the MF office.
    /// Oversize rules: 40 km/h with girders aboard (counted above 45 km/h, 10% of the pay for every 10 s over) and the
    /// caboose must run with the train as the pilot car (otherwise half pay). Three loads finish Chapter 4.
    /// </summary>
    internal static class GirderLine
    {
        public const string TaskPrefix = "c4_girder";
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

        public static string Task(Chapter4State st) => TaskPrefix + Math.Min((st?.GirderLoadsDone ?? 0) + 1, Chapter4.GirderLoadsNeeded);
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

        /// <summary>Length of the caboose and six flatcars, for placing the panel by the loco end.</summary>
        public static float ExpectedSetLength()
        {
            try
            {
                return SetLiveries(false).Sum(l => l.prefab.GetComponent<TrainCar>().Bounds.size.z) + 0.6f * Flats;
            }
            catch { return 6 * 14f + 9f; }
        }

        private static List<TrainCarLivery> SetLiveries(bool cabooseLast)
        {
            var flats = Enumerable.Repeat(TrainCarType.FlatbedStakes.ToV2(), Flats).ToList();
            var cab = TrainCarType.CabooseRed.ToV2();
            var list = new List<TrainCarLivery>();
            if (!cabooseLast) list.Add(cab);
            list.AddRange(flats);
            if (cabooseLast) list.Add(cab);
            return list;
        }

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

        public static TrainCar Caboose(Chapter4State st) => SetCars(st).FirstOrDefault(c => c.carLivery?.v1 == TrainCarType.CabooseRed);
        public static List<TrainCar> FlatCars(Chapter4State st) => SetCars(st).Where(c => c.carLivery?.v1 != TrainCarType.CabooseRed).ToList();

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
            if (cars.Count == Flats + 1 && _flips < 2 && CabooseAtSwitchEnd(cars) && st.GirderPhase == PhaseEmpty && !ModJobs.Has(Task(st)) && cars.All(c => c.GetAbsSpeed() < 0.1f))
            {
                // Keith (2027-01-01): the caboose belongs against the bumper. An idle set the wrong way round is replaced once.
                _flip = !_flip; _flips++;
                Log.Info($"The girder set's caboose stands at the switch end; replacing the set (car order flipped: {_flip}).");
                foreach (var c in cars) c.preventDelete = false;
                SingletonBehaviour<CarSpawner>.Instance.DeleteTrainCars(cars, forceInstantDestroy: true);
                st.SetCars.Clear();
                _nextSpawn = Time.time + 2f;
                return;
            }
            if (cars.Count == Flats + 1) { _shortChecks = 0; return; }
            if (Time.time < _nextSpawn) return;
            _nextSpawn = Time.time + 30f;
            if (ModJobs.IsTaken(Task(st))) return; // never swap cars during a run
            var track = Spur;
            if (track == null) return;
            // Keith (2027-01-01): a save came back with only 4 of the 7 set cars, LOADED, and the line stuck there.
            // A broken set that still stands on the spur with no job taken is now replaced by a fresh empty set.
            if ((st.GirderPhase == PhaseLoaded || ModJobs.Has(Task(st))) && (cars.Count == 0 || cars.Any(c => !OnTrack(c, track)))) return;
            if (cars.Count > 0 && ++_shortChecks < 3) { Log.Warn($"Only {cars.Count} of the {Flats + 1} girder set cars found; checking again in 30 s."); return; }
            if (cars.Count > 0)
            {
                _shortChecks = 0;
                Log.Warn($"Only {cars.Count} of the {Flats + 1} girder set cars are left ({string.Join(", ", cars.Select(c => c.ID))}, {(st.GirderPhase == PhaseLoaded ? "loaded" : "empty")}); replacing the set with a fresh empty one.");
                if (ModJobs.Has(Task(st))) ModJobs.Withdraw(Task(st));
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
                    Notify.Show($"The girder set (a caboose and six flatcars) can't be placed: the girder spur ({CraneSite.TrackId}) has other cars on it ({string.Join(", ", blockers)}). Move them off the spur and the set appears within 30 seconds.");
                }
                return;
            }
            var rail = track.RailTrack();
            double span = rail.GetKinkedPointSet().span;
            bool switchAtStart = rail.inBranch != null && rail.inBranch.track != null;
            var liveries = SetLiveries(cabooseLast: switchAtStart ^ _flip); // the caboose goes against the bumper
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
            var cab = spawned.First(c => c.carLivery?.v1 == TrainCarType.CabooseRed);
            st.SetCars = new[] { cab }.Concat(spawned.Where(c => c != cab)).Select(c => c.CarGUID).ToList();
            st.GirderPhase = PhaseEmpty; st.OverSeconds = 0f;
            foreach (var c in spawned) c.preventDelete = true;
            CraneSite.SetDisplay(CraneSite.IdleText());
            Log.Info($"Spawned the girder set on {CraneSite.TrackId}: caboose {cab.ID}, flatcars {string.Join(", ", spawned.Where(c => c != cab).Select(c => c.ID))}.");
            Notify.Show($"A caboose and six empty stake flatcars, the girder set, stand under the gantry crane on the girder spur ({CraneSite.TrackId}). " +
                        "Couple up, keep the train still, and pull the CRANE panel's lever to load the girders.", 15f);
        }

        /// <summary>"Blocked by ..." naming the cars on the girder spur that keep the set from being placed, or null.</summary>
        public static string BlockedText()
        {
            var st = State;
            if (st == null || SetCars(st).Count == Flats + 1) return null;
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
            KeepSet(st);
            if (!ReferenceEquals(_carsCheckedFor, st)) { _carsCheckedFor = st; EnsureCarVisuals(st); }
            if (st.GirderPhase == PhaseLoaded)
            {
                if (!ModJobs.Has(Task(st)) && Time.time >= _nextOffer) Offer(st);
                WatchSpeed(st);
            }
        }

        private static string Offer(Chapter4State st)
        {
            _nextOffer = Time.time + 30f;
            var flats = FlatCars(st);
            if (flats.Count != Flats) return "the set isn't complete";
            var mf = StationController.GetStationByYardID(Chapter4.FactoryYard);
            var gf = StationController.GetStationByYardID(Chapter4.GirderDestYard);
            var start = flats[0].logicCar.CurrentTrack ?? Spur;
            var why = ModJobs.CreateForCarsTo(Task(st), mf, gf, start, null, flats, Girders, IronSpanLicenses.OversizeLoad.Flag, wageScale: 1.5f);
            if (why != null) Log.Warn($"Could not offer girder load {st.GirderLoadsDone + 1}: {why}. Trying again in 30 s.");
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
            if (st.GirderPhase == PhaseLoaded) { Notify.Show("These flatcars are already loaded. Take the girder job at the Machine Factory office and run them to the Goods Factory (GF).", 8f); return; }
            var cars = SetCars(st);
            if (cars.Count != Flats + 1) { Notify.Show("The girder set isn't on the spur yet. " + (BlockedText() ?? "It's being placed; try again in 30 seconds."), 8f); return; }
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
            _nextOffer = 0f;
            var why = Offer(st);
            Log.Info($"Girder load {st.GirderLoadsDone + 1}: loaded{(why == null ? $", job {ModJobs.JobFor(Task(st))?.ID} offered" : $"; job not offered yet ({why})")}.");
            CraneSite.SetDisplay($"ALL {Flats} CARS LOADED\n\nOVERSIZE: 40 km/h max.\nCaboose runs with the train.\nTake the job at the MF office.");
            Notify.Show($"All {Flats} flatcars carry bridge girders. Take the girder job at the Machine Factory office and run them to the Goods Factory (GF). " +
                        $"Oversize rules: no faster than {SpeedLimitKmh:0} km/h (10% of the pay for every 10 s over), and keep the caboose in the train as the pilot car, or the job pays half.", 20f);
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
            var flats = FlatCars(st).Where(c => c != null && c.logicCar.CurrentCargoTypeInCar == Girders).ToList();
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
            var flat = FlatCars(st).FirstOrDefault();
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
            var cars = SetCars(st);
            // The girders stay at the Goods Factory: empty the flatcars and let the set go (a fresh set waits at the crane).
            foreach (var c in cars)
            {
                if (c == null) continue;
                if (c.logicCar.CurrentCargoTypeInCar != CargoType.None) TorpedoRuns.EmptyCarPublic(c);
                c.preventDelete = false;
            }
            st.SetCars.Clear();
            st.GirderPhase = PhaseEmpty;
            float over = st.OverSeconds;
            st.OverSeconds = 0f;
            st.GirderLoadsDone++;
            _nextSpawn = Time.time + 5f;
            Log.Info($"Girder load {st.GirderLoadsDone} of {Chapter4.GirderLoadsNeeded} delivered (pay {factor:P0}: speed {speed:P0}, over {over:0} s, pilot caboose {(pilot ? "with the train" : "missing")}).");
            string pay = factor >= 0.999f ? "full pay" : $"{Mathf.RoundToInt(factor * 100f)}% pay" +
                (speed < 0.999f ? $" ({over:0} s over the limit)" : "") + (!pilot ? " (no pilot caboose with the train: half pay)" : "");
            CraneSite.SetDisplay(CraneSite.IdleText());
            if (st.GirderLoadsDone < Chapter4.GirderLoadsNeeded)
                Notify.Progress(Chapter4.LicenseName, $"Girder load {st.GirderLoadsDone} of {Chapter4.GirderLoadsNeeded} is at the Goods Factory, {pay}. " +
                    $"A fresh caboose and six flatcars are waiting under the gantry crane on the girder spur ({CraneSite.TrackId}) for load {st.GirderLoadsDone + 1}.", 15f);
            else
                Chapter4.OnGirdersDone(pay);
        }

        // ---------------- order text ----------------

        public static string Now(Chapter4State st)
        {
            if (!Chapter4.GirdersOpen(st)) return "";
            if (st.GirderPhase != PhaseLoaded) return $", load {st.GirderLoadsDone + 1}: load the set at the crane ({CraneSite.TrackId})";
            return $", load {st.GirderLoadsDone + 1} is LOADED: run it to GF" + (st.OverSeconds >= 10f ? $" (pay {Mathf.RoundToInt(SpeedFactor(st) * 100f)}%)" : "");
        }

        // ---------------- removal ----------------

        public static int DeleteSet()
        {
            var st = State;
            var cars = SetCars(st);
            if (cars.Count == 0) return 0;
            foreach (var c in cars) c.preventDelete = false;
            SingletonBehaviour<CarSpawner>.Instance.DeleteTrainCars(cars, forceInstantDestroy: true);
            st.SetCars.Clear();
            st.GirderPhase = PhaseEmpty;
            return cars.Count;
        }

        public static void ForgetSet(Chapter4State st) { foreach (var c in SetCars(st)) c.preventDelete = false; }

        // ---------------- test buttons ----------------

        public static string DevLoadNow()
        {
            var st = State;
            if (!Chapter4.GirdersOpen(st)) return "The girder line isn't open (stock the welding shop first: add-100-t buttons).";
            if (st.GirderPhase == PhaseLoaded) return "The set is already loaded.";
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
            return $"Girder set: {n} of {Flats + 1} cars on {CraneSite.TrackId}." + (n < Flats + 1 ? " " + (BlockedText() ?? "The game refused the spot; see the log.") : "");
        }

        public static string DevOverspeed()
        {
            var st = State;
            if (st == null || st.GirderPhase != PhaseLoaded) return "No girder load is on its way (load the set first).";
            st.OverSeconds += 10f;
            return $"Added 10 s over the limit: the girder job now pays {Mathf.RoundToInt(SpeedFactor(st) * 100f)}% (before the pilot caboose check).";
        }

        public static string DevCompleteLoad()
        {
            var st = State;
            if (!Chapter4.GirdersOpen(st)) return "The girder line isn't open.";
            var task = Task(st);
            var job = ModJobs.JobFor(task);
            ModJobs.Withdraw(task, keepCars: true);
            OnDelivered(task, job);
            return $"Counted girder load {st.GirderLoadsDone} as delivered.";
        }

        public static string Status()
        {
            var st = State;
            if (st == null) return "-";
            return $"Girder loads {st.GirderLoadsDone} of {Chapter4.GirderLoadsNeeded} · set {SetCars(st).Count} of {Flats + 1} cars · " +
                   $"{(st.GirderPhase == PhaseLoaded ? $"LOADED, {st.OverSeconds:0} s over, pilot {(PilotWithTrain(st) ? "with train" : "not with train")}" : "empty")} · " +
                   $"crane {(CraneSite.Built ? "built" : "not built")}, panel {(CraneSite.Panel != null ? "ready" : "missing")}" +
                   (Chapter4.GirdersOpen(st) && SetCars(st).Count < Flats + 1 && BlockedText() is string b ? " · " + b : "");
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
