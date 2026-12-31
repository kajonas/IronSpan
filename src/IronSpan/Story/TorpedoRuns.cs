using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DV;
using DV.Logic.Job;
using DV.ThingTypes;
using DV.ThingTypes.TransitionHelpers;
using DV.Utils;
using HarmonyLib;
using IronSpan.Cargo;
using IronSpan.Core;
using IronSpan.Licenses;
using IronSpan.Save;
using UnityEngine;

namespace IronSpan.Story
{
    /// <summary>
    /// Chapter 3 stage 3, the relight: three torpedo runs with a kept shuttle set of six hoppers. Each run is its own
    /// job at the Steel Mill office (furnace spur SM-Z1O to steel shop spur SM-Z2P). The player takes the job, presses
    /// POUR at the furnace panel (fills the six cars with Molten Iron), then has 15 minutes to get them to the steel shop
    /// and press POUR OFF. Harsh braking (over 0.5 m/s²) spills metal: each spill takes 10% off the run's pay. If the
    /// metal cools first, the cars are emptied, the run pays nothing and is offered again.
    /// </summary>
    internal static class TorpedoRuns
    {
        public const int RunsNeeded = 3;
        public const int ShuttleSize = 6;
        public const float CoolSeconds = 15f * 60f;
        public const float SpillDecel = 0.5f;
        private const float PourSecondsPerCar = 4f;
        private const float SpillCooldown = 4f;
        public const string RunPrefix = "c3_run";

        public const int PhaseEmpty = 0, PhaseHot = 1, PhasePouredOff = 2, PhaseCooled = 3;

        private static Chapter3State State => Chapter3.State;
        public static void EmptyCarPublic(TrainCar c) => EmptyCar(c);
        public static bool RunsComplete => State != null && State.RunsDone >= RunsNeeded;
        private static bool _busy;               // a pour or pour-off is running
        private static bool _warned5, _warned1;
        private static readonly Dictionary<string, float> SettledPay = new Dictionary<string, float>();
        private static float _nextOffer, _nextSpawn, _nextBlockedNote;
        private static int _shortChecks;

        public static bool IsOpen(Chapter3State st) => st != null && st.Started && !st.Complete && Chapter3.Charged(st) && st.RunsDone < RunsNeeded;
        public static string RunTask(Chapter3State st) => RunPrefix + Math.Min(st.RunsDone + 1, RunsNeeded);
        private static CargoType Molten => IronSpanCargo.Find(IronSpanCargo.MoltenIron)?.v1 ?? CargoType.None;

        // ---------------- session ----------------

        public static void OnSessionStart()
        {
            _busy = false;
            SettledPay.Clear();
            _nextOffer = _nextSpawn = 0f;
            var st = State;
            _warned5 = st != null && st.CoolingLeft <= 300f;
            _warned1 = st != null && st.CoolingLeft <= 60f;
            MillSites.Furnace.Pressed = PressPour;
            MillSites.Shop.Pressed = PressPourOff;
        }

        public static void OnSessionEnd()
        {
            _busy = false;
            MillSites.ClearAll();
        }

        // ---------------- the shuttle set ----------------

        public static List<TrainCar> ShuttleCars(Chapter3State st)
        {
            if (st?.ShuttleCars == null || st.ShuttleCars.Count == 0) return new List<TrainCar>();
            var all = SingletonBehaviour<CarSpawner>.Instance?.AllCars;
            if (all == null) return new List<TrainCar>();
            var byGuid = new Dictionary<string, TrainCar>();
            foreach (var c in all) if (c != null && c.logicCar != null && st.ShuttleCars.Contains(c.CarGUID)) byGuid[c.CarGUID] = c;
            return st.ShuttleCars.Where(byGuid.ContainsKey).Select(g => byGuid[g]).ToList();
        }

        private const int CurrentLayout = 2;

        private static void KeepShuttle(Chapter3State st)
        {
            var cars = ShuttleCars(st);
            foreach (var c in cars) c.preventDelete = true; // never cleared away as unused
            if (cars.Count == ShuttleSize && st.ShuttleLayout < CurrentLayout && st.RunPhase == PhaseEmpty && !ModJobs.IsTaken(RunTask(st)))
            {
                // The spur got longer: an idle, empty set is replaced so it stands against the buffer again.
                Log.Info("The furnace spur is longer now: replacing the idle shuttle set so it stands at the buffer.");
                ModJobs.Withdraw(RunTask(st));
                SingletonBehaviour<CarSpawner>.Instance.DeleteTrainCars(cars, forceInstantDestroy: true);
                st.ShuttleCars.Clear();
                st.ShuttleLayout = CurrentLayout;
                _nextSpawn = Time.time + 2f;
                return;
            }
            if (cars.Count == ShuttleSize) { _shortChecks = 0; return; }
            if (Time.time < _nextSpawn) return;
            _nextSpawn = Time.time + 30f;
            if (st.RunPhase == PhaseHot || ModJobs.IsTaken(RunTask(st))) return; // don't swap cars mid-run
            // Missing cars (deleted or never made): make a fresh set of six on the furnace spur.
            var track = Chapter3.TrackById(Chapter3.FurnaceTrackId);
            if (track == null) return;
            var rail = track.RailTrack();
            if (cars.Count > 0 && ++_shortChecks < 3) { Log.Warn($"Only {cars.Count} of the {ShuttleSize} shuttle hoppers found; checking again in 30 s."); return; }
            if (cars.Count > 0)
            {
                _shortChecks = 0;
                ModJobs.Withdraw(RunTask(st));
                SingletonBehaviour<CarSpawner>.Instance.DeleteTrainCars(cars, forceInstantDestroy: true);
                st.ShuttleCars.Clear();
                return; // spawn a fresh set on the next try, once the old cars are gone
            }
            if (CarsOn(track) > 0)
            {
                var names = SingletonBehaviour<CarSpawner>.Instance.AllCars.Where(c => c != null && c.logicCar != null &&
                    (c.logicCar.CurrentTrack == track || c.logicCar.FrontBogieTrack == track || c.logicCar.RearBogieTrack == track)).Select(c => c.ID).ToList();
                Log.Warn($"The furnace spur has other cars on it ({string.Join(", ", names)}); the shuttle set waits until it's clear.");
                if (Time.time >= _nextBlockedNote)
                {
                    _nextBlockedNote = Time.time + 300f;
                    Notify.Show($"The six torpedo hoppers can't be placed: the furnace spur (SM-Z1O) has other cars on it ({string.Join(", ", names)}). Move them off the spur and the hoppers appear within 30 seconds.");
                }
                return;
            }
            var molten = IronSpanCargo.Find(IronSpanCargo.MoltenIron);
            if (molten == null || !Globals.G.Types.CargoToLoadableCarTypes.TryGetValue(molten, out var types)) { Log.Warn("Molten Iron isn't registered (is Custom Cargo on?)."); return; }
            var type = types.FirstOrDefault(t => t.liveries != null && t.liveries.Count > 0);
            if (type == null) return;
            // The game's own placement keeps 15 m clear of the switch at each end, and six hoppers don't fit on the
            // spur that way. Place them ourselves: against the buffer end, 2.5 m short of it.
            var liveries = Enumerable.Repeat(type.liveries[0], ShuttleSize).ToList();
            float trainLen = liveries.Sum(l => l.prefab.GetComponent<TrainCar>().Bounds.size.z);
            double span = rail.GetKinkedPointSet().span;
            bool switchAtStart = rail.inBranch != null && rail.inBranch.track != null;
            double start = switchAtStart ? span - 2.5 - trainLen : 2.5;
            if (start < 0) start = 0;
            var spawned = SingletonBehaviour<CarSpawner>.Instance.SpawnCarTypesOnTrackStrict(
                liveries, rail, preventAutoCoupleOnLastcars: false, applyHandbrakeOnLastCars: true, startSpan: start, randomCarOrientation: true);
            if (spawned == null || spawned.Count != ShuttleSize)
            {
                if (spawned != null) SingletonBehaviour<CarSpawner>.Instance.DeleteTrainCars(spawned, forceInstantDestroy: true);
                Log.Warn($"Couldn't place the six shuttle hoppers on the furnace spur (track {span:0.0} m, train {trainLen:0.0} m, start {start:0.0} m; the game's reason is just above in the log); trying again in 30 s.");
                return;
            }
            st.ShuttleCars = spawned.Select(c => c.CarGUID).ToList();
            st.RunPhase = PhaseEmpty; st.Spills = 0; st.CoolingLeft = 0f; st.ShuttleLayout = CurrentLayout;
            foreach (var c in spawned) c.preventDelete = true;
            Log.Info($"Spawned the torpedo shuttle set on {Chapter3.FurnaceTrackId}: {string.Join(", ", spawned.Select(c => c.ID))}.");
            Notify.Show("Six empty hoppers, your torpedo shuttle set, stand at the blast furnace on the furnace spur (SM-Z1O). " +
                        "Take the Hot Metal job (a Logistical Haul) at the Steel Mill office, then pull the furnace panel's lever to Load.", 15f);
        }

        /// <summary>Cars that keep the shuttle set from being placed (none once the set stands on the spur).
        /// Calling this also counts as telling the player, so the 5-minute blocked reminder starts from now.</summary>
        public static List<string> SpurBlockersForMessage(Chapter3State st)
        {
            var none = new List<string>();
            if (st == null || ShuttleCars(st).Count == ShuttleSize) { _nextBlockedNote = 0f; return none; }
            var track = Chapter3.TrackById(Chapter3.FurnaceTrackId);
            if (track == null) return none;
            var names = SingletonBehaviour<CarSpawner>.Instance.AllCars.Where(c => c != null && c.logicCar != null &&
                (c.logicCar.CurrentTrack == track || c.logicCar.FrontBogieTrack == track || c.logicCar.RearBogieTrack == track)).Select(c => c.ID).ToList();
            _nextBlockedNote = names.Count > 0 ? Time.time + 300f : 0f;
            return names;
        }

        private static int CarsOn(Track track) =>
            SingletonBehaviour<CarSpawner>.Instance.AllCars.Count(c => c != null && c.logicCar != null &&
                (c.logicCar.CurrentTrack == track || c.logicCar.FrontBogieTrack == track || c.logicCar.RearBogieTrack == track));

        // ---------------- tick (once a second, from Chapter 3) ----------------

        public static void Tick(Chapter3State st)
        {
            bool open = IsOpen(st);
            // Keith (2026-12-30): both buildings always stand; they look dormant until their part of the story.
            MillSites.Update(true);
            bool done = st != null && st.Complete;
            MillSites.SetLit(MillSites.Furnace, done || Chapter3.Charged(st));
            MillSites.SetLit(MillSites.Shop, done || Chapter3.Charged(st)); // it takes the metal from the first run on
            if (!open) return;
            KeepShuttle(st);
            string task = RunTask(st);
            if (st.RunPhase == PhaseCooled)
            {
                // A cooled run pays nothing and the cars may be anywhere, so cancel its job here (keeping the shuttle cars);
                // the run is then offered again at the office.
                if (ModJobs.Has(task)) ModJobs.Withdraw(task, keepCars: true);
                st.RunPhase = PhaseEmpty;
                _nextOffer = 0f;
            }
            if (!ModJobs.Has(task) && Time.time >= _nextOffer) Offer(st, task);
            if (st.RunPhase == PhaseHot && !_busy) Cool(st, 1f);
            // If the game button couldn't be made, standing at a panel presses it.
            foreach (var site in new[] { MillSites.Furnace, MillSites.Shop })
                if (site.Root != null && !site.ButtonWorks && MillSites.PlayerDistance(site) < 2.5f && Time.time >= _nextProximity)
                {
                    _nextProximity = Time.time + 15f;
                    site.Pressed?.Invoke();
                }
        }
        private static float _nextProximity;

        private static string Offer(Chapter3State st, string task)
        {
            _nextOffer = Time.time + 30f;
            var cars = ShuttleCars(st);
            if (cars.Count != ShuttleSize) return "the shuttle set isn't complete";
            var mill = StationController.GetStationByYardID(Chapter3.MillYard);
            var why = ModJobs.CreateForCars(task, mill, Chapter3.TrackById(Chapter3.FurnaceTrackId), Chapter3.TrackById(Chapter3.ShopTrackId),
                cars, Molten, IronSpanLicenses.HotMetal.Flag, wageScale: 4f, emptyHaul: true);
            if (why != null) Log.Warn($"Could not offer torpedo run {st.RunsDone + 1}: {why}. Trying again in 30 s.");
            return why;
        }

        private static void Cool(Chapter3State st, float seconds)
        {
            st.CoolingLeft -= seconds;
            if (!_warned5 && st.CoolingLeft <= 300f && st.CoolingLeft > 60f) { _warned5 = true; Notify.Show("Torpedo run: 5 minutes before the molten iron cools. Get it to the steel shop (SM-Z2P) and pull the panel lever to Unload.", 10f); }
            if (!_warned1 && st.CoolingLeft <= 60f && st.CoolingLeft > 0f) { _warned1 = true; Notify.Show("Torpedo run: 1 minute before the molten iron cools!", 10f); }
            if (st.CoolingLeft > 0f) return;
            st.CoolingLeft = 0f;
            st.RunPhase = PhaseCooled;
            foreach (var c in ShuttleCars(st)) EmptyCar(c);
            Log.Info($"Torpedo run {st.RunsDone + 1}: the metal cooled before pour-off.");
            Notify.Show("The molten iron has cooled and set in the torpedo cars; they've been dug out empty. This run pays nothing: " +
                        "its Hot Metal job has been cancelled (throw the old papers away). Take the new copy at the Steel Mill office and bring the shuttle set back to the furnace spur (SM-Z1O).", 15f);
            WorkOrder3.RefreshAll();
        }

        // ---------------- the panels ----------------

        /// <summary>Why the shuttle set can't be worked at this spur right now, or null.</summary>
        private static string CheckSet(Chapter3State st, string trackId, out List<TrainCar> cars)
        {
            cars = ShuttleCars(st);
            if (cars.Count != ShuttleSize) return "The shuttle set isn't complete; a new one is being prepared on the furnace spur.";
            var track = Chapter3.TrackById(trackId);
            int on = cars.Count(c => c.logicCar.CurrentTrack == track || c.logicCar.FrontBogieTrack == track || c.logicCar.RearBogieTrack == track);
            if (on < ShuttleSize) return $"Only {on} of the {ShuttleSize} shuttle hoppers are on {trackId}. Bring all six in.";
            if (cars.Any(c => c.GetAbsSpeed() > 0.3f)) return "Stop the train first.";
            return null;
        }

        public static void PressPour()
        {
            var st = State;
            if (!IsOpen(st)) { Notify.Show(st != null && st.RunsDone >= RunsNeeded ? "The furnace is relit; no more torpedo runs are needed." : "The furnace isn't ready to tap yet.", 6f); return; }
            if (_busy) return;
            if (st.RunPhase == PhaseHot) { Notify.Show("These cars are already full of molten iron. Run them to the steel shop (SM-Z2P).", 6f); return; }
            if (st.RunPhase == PhasePouredOff) { Notify.Show("This run is poured off. Hand in the Hot Metal job at the Steel Mill office.", 6f); return; }
            if (st.RunPhase == PhaseCooled) { Notify.Show("This run cooled. Take the new Hot Metal job at the Steel Mill office.", 6f); return; }
            if (!ModJobs.IsTaken(RunTask(st))) { Notify.Show("Take the Hot Metal job (a Logistical Haul) at the Steel Mill office first: the metal starts cooling as soon as it's poured.", 8f); return; }
            var why = CheckSet(st, Chapter3.FurnaceTrackId, out var cars);
            if (why != null) { Notify.Show(why, 6f); return; }
            Runner.Instance.StartCoroutine(Pour(st, cars));
        }

        private static IEnumerator Pour(Chapter3State st, List<TrainCar> cars)
        {
            _busy = true;
            IronSpanCargo.EnsurePlaceholderVisuals(); // the glowing load model, set up once per game start
            MillSites.SetDisplay(MillSites.Furnace, "TAPPING THE FURNACE\n\nKeep the train still.");
            Notify.Show($"Tapping the blast furnace: pouring molten iron into {ShuttleSize} cars, about {PourSecondsPerCar:0} s each. Keep the train still.", 8f);
            int i = 0;
            foreach (var c in cars)
            {
                i++;
                if (c == null) continue;
                if (c.logicCar.CurrentCargoTypeInCar != CargoType.None && c.logicCar.CurrentCargoTypeInCar != Molten) EmptyCar(c);
                if (c.logicCar.CurrentCargoTypeInCar == Molten) continue;
                IronSpan.World.SteamSound.Play(c.transform.position + Vector3.up * 3f, 2f);
                yield return new WaitForSeconds(PourSecondsPerCar);
                if (c == null || cars.Any(x => x != null && x.GetAbsSpeed() > 0.3f))
                {
                    _busy = false;
                    Notify.Show("The train moved: the pour stopped. Bring it back still under the cast house and pull the lever to Load again.", 8f);
                    yield break;
                }
                try { c.logicCar.LoadCargo(c.cargoCapacity, Molten); } catch (Exception e) { Log.Warn($"Pouring into {c.ID}: {e.Message}"); }
                MillSites.SetDisplay(MillSites.Furnace, $"POURING MOLTEN IRON\n\nCar {i} of {cars.Count} full");
                if (i < cars.Count) Notify.Show($"Poured car {i} of {cars.Count}.", 3f);
            }
            st.RunPhase = PhaseHot;
            st.CoolingLeft = CoolSeconds;
            st.Spills = 0;
            _warned5 = _warned1 = false;
            _busy = false;
            Log.Info($"Torpedo run {st.RunsDone + 1}: poured.");
            MillSites.SetDisplay(MillSites.Furnace, $"ALL {cars.Count} CARS FULL\n\nRun them to the steel shop\n(SM-Z2P) within 15 minutes.\nBrake gently.");
            Notify.Show($"All {cars.Count} torpedo cars are full. You have 15 minutes to get them to the steel shop (SM-Z2P) and pull the steel shop panel's lever to Unload. " +
                        "Brake gently: harsh braking spills metal and costs 10% of the pay each time.", 15f);
            Runner.Instance.StartCoroutine(SpillWatch(st));
            WorkOrder3.RefreshAll();
        }

        public static void PressPourOff()
        {
            var st = State;
            if (!IsOpen(st)) { Notify.Show("The steel shop isn't taking metal right now.", 6f); return; }
            if (_busy) return;
            if (st.RunPhase == PhaseEmpty) { Notify.Show("These cars are empty. Fill them at the blast furnace on the furnace spur (SM-Z1O) first.", 6f); return; }
            if (st.RunPhase == PhasePouredOff) { Notify.Show("Already poured off. Hand in the Hot Metal job at the Steel Mill office.", 6f); return; }
            if (st.RunPhase == PhaseCooled) { Notify.Show("The metal cooled before it got here. Take the new Hot Metal job at the Steel Mill office and go back to the furnace spur (SM-Z1O).", 8f); return; }
            var why = CheckSet(st, Chapter3.ShopTrackId, out var cars);
            if (why != null) { Notify.Show(why, 6f); return; }
            Runner.Instance.StartCoroutine(PourOff(st, cars));
        }

        private static IEnumerator PourOff(Chapter3State st, List<TrainCar> cars)
        {
            _busy = true; // the cooling clock stops while the steel shop takes the metal
            MillSites.SetDisplay(MillSites.Shop, "TAKING MOLTEN IRON\n\nKeep the train still.");
            Notify.Show("The steel shop is taking the molten iron. Keep the train still.", 6f);
            int i = 0;
            foreach (var c in cars)
            {
                i++;
                if (c == null || c.logicCar.CurrentCargoTypeInCar == CargoType.None) continue;
                IronSpan.World.SteamSound.Play(c.transform.position + Vector3.up * 3f, 2f);
                yield return new WaitForSeconds(PourSecondsPerCar);
                if (c == null || cars.Any(x => x != null && x.GetAbsSpeed() > 0.3f))
                {
                    _busy = false;
                    Notify.Show("The train moved: pour-off stopped (the metal is cooling again). Stop on the steel shop spur and pull the lever to Unload again.", 8f);
                    yield break;
                }
                EmptyCar(c);
                MillSites.SetDisplay(MillSites.Shop, $"TAKING MOLTEN IRON\n\nCar {i} of {cars.Count} empty");
            }
            st.RunPhase = PhasePouredOff;
            MillSites.SetDisplay(MillSites.Shop, "RUN POURED OFF\n\nSet handbrakes and hand in\nthe job at the office.");
            MillSites.SetDisplay(MillSites.Furnace, MillSites.IdleText(MillSites.Furnace));
            _busy = false;
            int pct = Mathf.RoundToInt(SpillFactor(st) * 100f);
            var left = TimeSpan.FromSeconds(Math.Max(0f, st.CoolingLeft));
            Log.Info($"Torpedo run {st.RunsDone + 1}: poured off with {left:m\\:ss} left, {st.Spills} spill(s), hardest braking {_peakDecel:F2} m/s².");
            Notify.Show($"Poured off with {left:m\\:ss} to spare" + (st.Spills > 0 ? $" ({st.Spills} spill{(st.Spills > 1 ? "s" : "")}, pay {pct}%)" : ", no spills") +
                        $". Hardest braking this run: {_peakDecel:F2} m/s² (spill limit {SpillDecel:F1}). Set the handbrakes and hand in the Hot Metal job at the Steel Mill office.", 12f);
            WorkOrder3.RefreshAll();
        }

        private static void EmptyCar(TrainCar c)
        {
            try
            {
                var l = c?.logicCar;
                if (l != null && l.CurrentCargoTypeInCar != CargoType.None) l.UnloadCargo(l.LoadedCargoAmount, l.CurrentCargoTypeInCar);
            }
            catch (Exception e) { Log.Warn($"Emptying {c?.ID}: {e.Message}"); }
        }

        // ---------------- harsh braking ----------------

        private static float _peakDecel;

        private static IEnumerator SpillWatch(Chapter3State st)
        {
            const float window = 0.25f;
            var samples = new Queue<KeyValuePair<float, float>>();
            float quietUntil = 0f;
            _peakDecel = 0f;
            while (State == st && st.RunPhase == PhaseHot)
            {
                yield return null;
                var lead = ShuttleCars(st).FirstOrDefault();
                if (lead == null) continue;
                float now = Time.time, v = lead.GetAbsSpeed();
                samples.Enqueue(new KeyValuePair<float, float>(now, v));
                while (samples.Count > 1 && now - samples.Peek().Key > window) samples.Dequeue();
                var first = samples.Peek();
                float dt = now - first.Key;
                if (dt < window * 0.8f || now < quietUntil) continue;
                float decel = (first.Value - v) / dt;
                if (first.Value >= 0.5f && decel > _peakDecel) _peakDecel = decel;
                if (decel <= SpillDecel || first.Value < 0.5f) continue;
                quietUntil = now + SpillCooldown;
                st.Spills++;
                int pct = Mathf.RoundToInt(SpillFactor(st) * 100f);
                Log.Info($"Torpedo run spill #{st.Spills}: deceleration {decel:F1} m/s² at {first.Value * 3.6f:F0} km/h.");
                Notify.Show($"Molten iron spilled! You braked at {decel:F1} m/s² (the limit is {SpillDecel:F1}). This run now pays {pct}%.", 8f);
            }
        }

        public static float SpillFactor(Chapter3State st) => Mathf.Max(0f, 1f - 0.1f * (st?.Spills ?? 0));

        // ---------------- hand-in and pay ----------------

        /// <summary>Pay multiplier for a job (1 for anything that isn't a torpedo run).</summary>
        public static float PayFactor(Job job)
        {
            if (job == null) return 1f;
            if (SettledPay.TryGetValue(job.ID, out var settled)) return settled;
            var task = ModJobs.TaskFor(job);
            if (task == null || !task.StartsWith(RunPrefix)) return 1f;
            var st = State;
            if (st == null) return 1f;
            return st.RunPhase == PhaseCooled ? 0f : SpillFactor(st);
        }

        /// <summary>A torpedo run job was handed in (called before the game prints the pay).</summary>
        public static void OnDelivered(string taskId, Job job)
        {
            var st = State;
            if (st == null || taskId == null || !taskId.StartsWith(RunPrefix)) return;
            bool counts = st.RunPhase == PhasePouredOff;
            float factor = counts ? SpillFactor(st) : 0f;
            if (job != null) SettledPay[job.ID] = factor;
            st.RunPhase = PhaseEmpty; st.CoolingLeft = 0f; st.Spills = 0;
            _nextOffer = 0f;
            if (!counts)
            {
                foreach (var c in ShuttleCars(st)) EmptyCar(c);
                Log.Info($"Torpedo run job {job?.ID} handed in without a hot pour-off: pays nothing, offered again.");
                Notify.Progress("Hot Metal", "That Hot Metal job doesn't count (the metal wasn't poured off hot at the steel shop), so it pays nothing. " +
                            "The same Hot Metal job is available again at the Steel Mill office.", 12f);
                WorkOrder3.RefreshAll();
                return;
            }
            st.RunsDone++;
            MillSites.SetDisplay(MillSites.Shop, MillSites.IdleText(MillSites.Shop));
            Log.Info($"Torpedo run {st.RunsDone} of {RunsNeeded} done (pay {factor:P0}).");
            if (st.RunsDone < RunsNeeded)
                Notify.Progress("Hot Metal", $"Hot Metal job {st.RunsDone} of {RunsNeeded} has been completed. Hot Metal job {st.RunsDone + 1} of {RunsNeeded} " +
                            "is now available at the Steel Mill office. Take the shuttle set back to the furnace spur (SM-Z1O).", 15f);
            else
                Chapter3.OnRelit();
            WorkOrder3.RefreshAll();
        }

        // ---------------- order text ----------------

        public static string OrderLine(Chapter3State st)
        {
            string mark = st != null && st.RunsDone >= RunsNeeded ? "DONE " : Chapter3.Charged(st) ? "TO DO" : "LATER";
            string now = "";
            if (IsOpen(st))
            {
                now = st.RunPhase == PhaseHot ? $", run {st.RunsDone + 1} is HOT ({Math.Max(0, (int)st.CoolingLeft / 60)} min left)"
                    : st.RunPhase == PhasePouredOff ? $", run {st.RunsDone + 1} poured off: hand in the job"
                    : st.RunPhase == PhaseCooled ? $", run {st.RunsDone + 1} cooled: take the new job to redo it" : "";
            }
            return $"{mark}  Relight: {RunsNeeded} torpedo runs, furnace ({Chapter3.FurnaceTrackId}) to steel shop ({Chapter3.ShopTrackId}): {Math.Min(st?.RunsDone ?? 0, RunsNeeded)} of {RunsNeeded} done{now}";
        }

        // ---------------- test buttons ----------------

        public static string DevStartRun()
        {
            var st = State;
            if (st == null || !st.Started) return "Chapter 3 hasn't started.";
            if (!Chapter3.Charged(st)) return "The furnace isn't charged yet (use the add-100-t buttons first).";
            if (st.RunsDone >= RunsNeeded) return "All torpedo runs are done.";
            _nextOffer = 0f; _nextSpawn = 0f;
            KeepShuttle(st);
            var task = RunTask(st);
            var why = ModJobs.Has(task) ? null : Offer(st, task);
            var j = ModJobs.JobFor(task);
            return why == null ? $"Torpedo run {st.RunsDone + 1}: job {j?.ID} is on the board at the Steel Mill office; shuttle set: {ShuttleCars(st).Count} of {ShuttleSize} cars."
                               : $"Couldn't offer the run: {why}.";
        }

        /// <summary>Test: for 60 s, measure the hardest braking of the train the player is on (or last drove), the
        /// same way the spill check does, and report it. Changes nothing.</summary>
        public static string DevMeasureBraking()
        {
            var car = PlayerManager.Car ?? PlayerManager.LastLoco;
            if (car == null) return "Get on a train first.";
            Runner.Instance.StartCoroutine(MeasureBraking(car));
            Notify.Show("Braking meter on for 60 s: get up to speed and brake. (Spill limit " + SpillDecel.ToString("F1") + " m/s².)", 6f);
            return "Measuring braking for 60 s.";
        }

        private static IEnumerator MeasureBraking(TrainCar car)
        {
            const float window = 0.25f;
            var samples = new Queue<KeyValuePair<float, float>>();
            float end = Time.time + 60f, peak = 0f, peakAt = 0f;
            while (Time.time < end && car != null)
            {
                yield return null;
                float now = Time.time, v = car.GetAbsSpeed();
                samples.Enqueue(new KeyValuePair<float, float>(now, v));
                while (samples.Count > 1 && now - samples.Peek().Key > window) samples.Dequeue();
                var first = samples.Peek(); float dt = now - first.Key;
                if (dt < window * 0.8f || first.Value < 0.5f) continue;
                float decel = (first.Value - v) / dt;
                if (decel > peak) { peak = decel; peakAt = first.Value * 3.6f; }
            }
            Log.Info($"Braking meter: hardest braking {peak:F2} m/s² at {peakAt:F0} km/h.");
            Notify.Show($"Braking meter: hardest braking {peak:F2} m/s² at {peakAt:F0} km/h (spill limit {SpillDecel:F1}).", 15f);
        }

        public static string DevCoolNow()
        {
            var st = State;
            if (st == null || st.RunPhase != PhaseHot) return "No run is hot right now (pull the furnace panel lever to Load first).";
            if (st.CoolingLeft > 61f) { st.CoolingLeft = 61f; _warned5 = true; return "The metal now has 1 minute left (the 1-minute message comes next)."; }
            Cool(st, st.CoolingLeft + 1f);
            return "The metal cooled.";
        }

        public static string DevPourHere()
        {
            var st = State;
            if (st == null) return "Load a career first.";
            float f = MillSites.PlayerDistance(MillSites.Furnace), s = MillSites.PlayerDistance(MillSites.Shop);
            if (Math.Min(f, s) > 40f) return "Stand within 40 m of the furnace or steel shop panel.";
            if (f < s) PressPour(); else PressPourOff();
            return "Pressed the nearest panel.";
        }

        public static string DevCompleteRun()
        {
            var st = State;
            if (!IsOpen(st)) return "No torpedo run is open.";
            var task = RunTask(st);
            var job = ModJobs.JobFor(task);
            ModJobs.Withdraw(task, keepCars: true); // the shuttle set stays
            st.RunPhase = PhasePouredOff;
            foreach (var c in ShuttleCars(st)) EmptyCar(c);
            OnDelivered(task, job);
            return $"Counted torpedo run {st.RunsDone} as done.";
        }

        public static string Status()
        {
            var st = State;
            if (st == null) return "-";
            string phase = st.RunPhase == PhaseHot ? $"HOT, {TimeSpan.FromSeconds(Math.Max(0f, st.CoolingLeft)):m\\:ss} left, {st.Spills} spill(s)"
                : st.RunPhase == PhasePouredOff ? "poured off" : st.RunPhase == PhaseCooled ? "cooled" : "empty";
            return $"Runs {st.RunsDone} of {RunsNeeded} · shuttle {ShuttleCars(st).Count} of {ShuttleSize} cars · {phase} · " +
                   $"furnace panel {(MillSites.Furnace.Root == null ? "not built" : MillSites.Furnace.ButtonWorks ? "button" : "no button")}, " +
                   $"shop panel {(MillSites.Shop.Root == null ? "not built" : MillSites.Shop.ButtonWorks ? "button" : "no button")}";
        }
    }

    /// <summary>Torpedo run pay: spills take 10% each; a run that cooled or wasn't poured off pays nothing.</summary>
    [HarmonyPatch(typeof(Job), nameof(Job.GetBasePaymentForTheJob))]
    internal static class TorpedoPayPatch
    {
        [HarmonyPriority(Priority.Low)]
        private static void Postfix(Job __instance, ref float __result)
        {
            try { __result *= TorpedoRuns.PayFactor(__instance); } catch { }
        }
    }
}

namespace IronSpan.Story
{
    /// <summary>The job papers say "Haul hot metal" on our torpedo run jobs, not the game's "Haul empty cars".</summary>
    [HarmonyLib.HarmonyPatch(typeof(DV.Booklets.C), nameof(DV.Booklets.C.GetJobDescription))]
    internal static class TorpedoJobTextPatch
    {
        private static void Postfix(DV.Booklets.Job_data job, ref string __result)
        {
            try
            {
                if (job == null || job.type != DV.ThingTypes.JobType.EmptyHaul || string.IsNullOrEmpty(job.ID)) return;
                var task = ModJobs.TaskForId(job.ID);
                if (task != null && task.StartsWith(TorpedoRuns.RunPrefix))
                    __result = "Haul hot metal: fill the cars with molten iron at the blast furnace, then pour off at the steel shop.";
            }
            catch { }
        }
    }
}
