using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DV.Logic.Job;
using DV.ThingTypes;
using DV.Utils;
using HarmonyLib;
using IronSpan.Cargo;
using IronSpan.Core;
using IronSpan.Licenses;
using IronSpan.Save;
using UnityEngine;

namespace IronSpan.Story
{
    /// <summary>One haul the Work Order asks for: a pickup station, a delivery station and a cargo.</summary>
    internal sealed class HaulTask
    {
        public string Id;
        public string Label;        // "Demolition charges"
        public int Stage;           // 1 = blast, 2 = machinery
        public string SourceYard;
        public string DestYard;
        public bool ToChute;        // deliver onto the IME loading dock track
        public int Cars;
        public CargoType VanillaCargo;
        public string ModCargoId;   // set for Iron Span cargo instead of VanillaCargo
        public bool NeedsBlasting;  // the job requires the Blasting Certificate

        public CargoType Cargo => ModCargoId != null ? IronSpanCargo.Find(ModCargoId)?.v1 ?? CargoType.None : VanillaCargo;

        public string OrderLine() =>
            $"{Label}: {Chapter2.StationName(SourceYard)} ({SourceYard}) to {Chapter2.StationName(DestYard)} ({DestYard})";
    }

    /// <summary>
    /// Chapter 2, Breaking Ground. Starts once Blasting Certificate is owned after the survey. Stage 1: haul
    /// demolition charges from the Harbor to the Iron Ore Mine East chute, which blasts the rockslide.
    /// Stage 2: bring excavators, mining trucks and crane parts to IME, which clears the chute. Stage 3
    /// (round 2): stockpile iron ore and coal at the Steel Mill, then Hot Metal goes on sale.
    /// </summary>
    internal static class Chapter2
    {
        public const float OreTarget = 1200f;
        public const float CoalTarget = 800f;
        public const string ChuteYard = "IME";
        public const string MillYard = "SM";
        private const float BlastCountdown = 10f;

        public static readonly HaulTask[] Tasks =
        {
            new HaulTask { Id = "charges", Label = "Demolition charges", Stage = 1, SourceYard = "HB", DestYard = ChuteYard, ToChute = true,
                Cars = 2, ModCargoId = IronSpanCargo.DemolitionCharges, NeedsBlasting = true },
            new HaulTask { Id = "excavators", Label = "Excavators", Stage = 2, SourceYard = "MF", DestYard = ChuteYard, Cars = 3, VanillaCargo = CargoType.Excavators },
            new HaulTask { Id = "trucks", Label = "Mining trucks", Stage = 2, SourceYard = "MF", DestYard = ChuteYard, Cars = 3, VanillaCargo = CargoType.MiningTrucks },
            new HaulTask { Id = "crane", Label = "Crane parts", Stage = 2, SourceYard = "HB", DestYard = ChuteYard, Cars = 2, VanillaCargo = CargoType.CraneParts },
        };

        private static SaveGuard Guard => Main.SaveGuard;
        internal static Chapter2State State => Guard?.State?.Chapter2;

        public static bool IsStarted => State?.Started == true;
        public static bool IsComplete => State?.Complete == true;
        /// <summary>True while the IME chute lies under the rockslide (Chapter 2 started, not yet blasted).</summary>
        public static bool ChuteBuried => State?.Started == true && !State.Blasted && !State.Complete;

        public static bool IsOpen(HaulTask t, Chapter2State st) =>
            st != null && st.Started && !st.Complete && !st.TasksDone.Contains(t.Id) && (t.Stage == 1 || st.Blasted);

        public static bool ChuteCleared(Chapter2State st) =>
            st != null && st.Blasted && Tasks.Where(t => t.Stage == 2).All(t => st.TasksDone.Contains(t.Id));

        private static Coroutine _tick;
        private static LicenseManager _licenses;
        private static readonly Dictionary<string, float> RetryAt = new Dictionary<string, float>();
        private static bool _blasting;

        // ---------------- session ----------------

        public static void OnSessionStart()
        {
            OnSessionEnd();
            _licenses = SingletonBehaviour<LicenseManager>.Instance;
            if (_licenses != null) _licenses.JobLicenseAcquired += OnLicenseAcquired;
            ModJobs.Delivered = OnDelivered;
            SiteMarkers.ExtraPins = Pins;
            _tick = Runner.Instance.StartCoroutine(Tick());
            LogFeeders();

            var st = State;
            if (st != null && !st.Started && Chapter1.IsComplete && IronSpanLicenses.Owns(IronSpanLicenses.BlastingCertificate))
                Start(printedWithLicense: false);
            else if (st != null && st.Started && !st.Blasted && st.TasksDone.Contains("charges"))
                Runner.Instance.StartCoroutine(Blast()); // charges delivered just before the last save
            WorkOrder.RefreshAll();
        }

        public static void OnSessionEnd()
        {
            if (_licenses != null) _licenses.JobLicenseAcquired -= OnLicenseAcquired;
            _licenses = null;
            if (_tick != null && Runner.Exists) Runner.Instance.StopCoroutine(_tick);
            _tick = null;
            _blasting = false;
            RetryAt.Clear();
            Rubble.Clear();
        }

        private static void OnLicenseAcquired(JobLicenseType_v2 license)
        {
            if (license != IronSpanLicenses.BlastingCertificate.Type || State == null || State.Started) return;
            Start(printedWithLicense: true);
        }

        private static void Start(bool printedWithLicense)
        {
            State.Started = true;
            Guard.State.Chapter = Math.Max(Guard.State.Chapter, 2);
            Log.Info("Chapter 2 (Breaking Ground) started.");
            Notify.Show("Chapter 2: Breaking Ground. A rockslide buried the ore chute at Iron Ore Mine East. " +
                        "The DVRA needs demolition charges hauled from the Harbor to blast it clear." +
                        (printedWithLicense ? "" : " Press Print on Heavy Industry at a Career Manager for your Work Order."), 15f);
        }

        // ---------------- names and order text ----------------

        public static string StationName(string yard) =>
            StationController.GetStationByYardID(yard)?.stationInfo?.Name ?? yard;

        /// <summary>Stations whose vanilla jobs carry this cargo to the Steel Mill, read from the game's own job rules.</summary>
        public static List<string> Feeders(CargoType cargo) =>
            (StationController.allStations ?? new List<StationController>())
                .Where(s => s?.proceduralJobsRuleset?.outputCargoGroups != null && s.proceduralJobsRuleset.outputCargoGroups.Any(g =>
                    g.cargoTypes != null && g.cargoTypes.Contains(cargo) && g.stations != null && g.stations.Any(d => d?.stationInfo?.YardID == MillYard)))
                .Select(s => s.stationInfo.YardID).Distinct().ToList();

        private static string FeederText(CargoType cargo)
        {
            var f = Feeders(cargo);
            return f.Count == 0 ? "any station" : string.Join(" or ", f.Select(y => $"{StationName(y)} ({y})"));
        }

        public static string StockpileLine(Chapter2State st)
        {
            if (!ChuteCleared(st)) return "LATER  Stockpile at the Steel Mill: opens when the chute is cleared";
            return $"Stockpile at the Steel Mill: iron ore from {FeederText(CargoType.IronOre)}; coal from {FeederText(CargoType.Coal)}";
        }

        public static string TonnesLine(float have, float target, Chapter2State st) =>
            ChuteCleared(st) ? $"{have:N0} of {target:N0} t" : $"later ({target:N0} t)";

        public static string StageName(Chapter2State st)
        {
            if (st == null || !st.Started) return "-";
            if (st.Complete) return "complete";
            if (!st.Blasted) return "1 of 3, blast the slide";
            if (!ChuteCleared(st)) return "2 of 3, bring the machinery";
            return "3 of 3, stockpile";
        }

        private static void LogFeeders()
        {
            try
            {
                Log.Info($"Steel Mill feeders: iron ore from [{string.Join(", ", Feeders(CargoType.IronOre))}], coal from [{string.Join(", ", Feeders(CargoType.Coal))}].");
                foreach (var t in Tasks)
                {
                    var src = StationController.GetStationByYardID(t.SourceYard);
                    bool ships = src?.proceduralJobsRuleset?.outputCargoGroups?.Any(g => g.cargoTypes != null && g.cargoTypes.Contains(t.Cargo)) == true;
                    Log.Info($"  task {t.Id}: {t.Cars} x {t.Cargo} from {t.SourceYard}{(src == null ? " (STATION NOT FOUND)" : ships ? "" : " (station doesn't ship it in vanilla; Iron Span spawns the cars)")} to {t.DestYard}.");
                }
            }
            catch (Exception e) { Log.Warn($"Listing feeders failed: {e.Message}"); }
        }

        // ---------------- offering jobs ----------------

        private static IEnumerator Tick()
        {
            var wait = new WaitForSeconds(1f);
            while (true)
            {
                yield return wait;
                try
                {
                    var st = State;
                    if (st == null || !st.Started || st.Complete) continue;
                    Rubble.Update(st.Started && !st.Blasted);
                    foreach (var t in Tasks)
                        if (IsOpen(t, st) && !ModJobs.Has(t.Id) && PlayerNear(t.SourceYard)) TryOffer(t);
                }
                catch (Exception e) { Log.Error("Chapter 2 tick failed.", e); }
            }
        }

        /// <summary>Called when the game generates jobs at a station (the player just arrived): offer ours first.</summary>
        public static void OnStationGenerating(StationController station)
        {
            var st = State;
            if (st == null || !st.Started || st.Complete || station?.stationInfo == null) return;
            foreach (var t in Tasks)
                if (t.SourceYard == station.stationInfo.YardID && IsOpen(t, st) && !ModJobs.Has(t.Id)) TryOffer(t);
        }

        private static bool PlayerNear(string yard)
        {
            var s = StationController.GetStationByYardID(yard);
            var range = s != null ? s.GetComponent<StationJobGenerationRange>() : null;
            return range != null && range.IsPlayerInJobGenerationZone(range.PlayerSqrDistanceFromStationCenter);
        }

        private static string TryOffer(HaulTask t, bool force = false)
        {
            if (!force && RetryAt.TryGetValue(t.Id, out var at) && Time.time < at) return null;
            RetryAt[t.Id] = Time.time + 30f;
            if (t.Cargo == CargoType.None) { Log.Warn($"Cargo {t.ModCargoId} isn't registered (is Custom Cargo on?); can't offer '{t.Id}'."); return "cargo not registered"; }
            var src = StationController.GetStationByYardID(t.SourceYard);
            var dst = StationController.GetStationByYardID(t.DestYard);
            Track destTrack = null;
            if (t.ToChute)
            {
                var chute = Chapter1.Sites.First(s => s.Id == "ime_dock").Machine()?.warehouseMachine?.WarehouseTrack;
                if (chute != null) destTrack = chute;
            }
            var why = ModJobs.Create(t.Id, src, dst, destTrack, t.Cargo, t.Cars,
                t.NeedsBlasting ? IronSpanLicenses.BlastingCertificate.Flag : (JobLicenses)0);
            if (why != null) Log.Warn($"Could not offer the '{t.Id}' job at {t.SourceYard}: {why}. Trying again in 30 s.");
            return why;
        }

        // ---------------- deliveries ----------------

        private static void OnDelivered(string taskId, List<Car> cars)
        {
            var st = State;
            var t = Tasks.FirstOrDefault(x => x.Id == taskId);
            if (st == null || t == null || st.TasksDone.Contains(taskId)) return;
            st.TasksDone.Add(taskId);
            Log.Info($"Chapter 2 task '{taskId}' done.");
            if (t.Id == "charges")
            {
                // The charges go into the slide: empty the boxcars.
                foreach (var car in cars ?? new List<Car>())
                    if (car != null && IronSpanCargo.IsModCargo(car.CurrentCargoTypeInCar)) car.UnloadCargo(car.LoadedCargoAmount, car.CurrentCargoTypeInCar);
                Runner.Instance.StartCoroutine(Blast());
            }
            else if (ChuteCleared(st))
            {
                Notify.Show("The machinery is at Iron Ore Mine East and the chute is clear. The loading dock is back in service. " +
                            "Next: stockpile 1,200 t of iron ore and 800 t of coal at the Steel Mill. Your Work Order lists the feeder stations.", 15f);
            }
            else
            {
                int left = Tasks.Count(x => x.Stage == 2 && !st.TasksDone.Contains(x.Id));
                Notify.Show($"{t.Label} delivered to Iron Ore Mine East. {left} machinery delivery(ies) to go.", 10f);
            }
            WorkOrder.RefreshAll();
        }

        /// <summary>How close the player must come to the dock's green control panel to set off the blast.</summary>
        private const float BlastTriggerDistance = 60f;

        private static IEnumerator Blast()
        {
            if (_blasting) yield break;
            _blasting = true;
            // Wait for the player at the dock, so the rockslide and the blast are seen.
            float nextReminder = 0f;
            int shown = 0;
            while (true)
            {
                var st0 = State;
                if (st0 == null || st0.Blasted) { _blasting = false; yield break; }
                var panel = Rubble.Panel();
                var player = PlayerManager.PlayerTransform;
                if (panel != null && player != null && Vector3.Distance(player.position, panel.position) <= BlastTriggerDistance) break;
                if (shown < 5 && Time.time >= nextReminder)
                {
                    Notify.Show($"The charges are at Iron Ore Mine East. Go to the green loading dock control panel on track {Rubble.TrackName()} " +
                                "to set off the blast.", 12f);
                    nextReminder = Time.time + 120f;
                    shown++;
                }
                yield return new WaitForSeconds(1f);
            }
            Notify.Show($"Charges set in the rockslide. Stand back: blasting in {BlastCountdown:0} seconds.", 6f);
            yield return new WaitForSeconds(BlastCountdown - 3f);
            Notify.Show("3... 2... 1...", 3f);
            yield return new WaitForSeconds(3f);
            Rubble.Explode();
            var st = State;
            if (st != null)
            {
                st.Blasted = true;
                Notify.Show("The rockslide is blasted. Now bring excavators and mining trucks from the Machine Factory and crane parts " +
                            "from the Harbor to clear the chute. The jobs wait on those stations' boards.", 15f);
                WorkOrder.RefreshAll();
            }
            _blasting = false;
        }

        // ---------------- map pins ----------------

        /// <summary>Pins on the pickup stations of open tasks (Keith's pickup rule).</summary>
        private static IEnumerable<SiteMarkers.Pin> Pins()
        {
            var st = State;
            if (st == null || !st.Started || st.Complete) yield break;
            foreach (var yard in Tasks.Where(t => IsOpen(t, st)).Select(t => t.SourceYard).Distinct())
            {
                string y = yard;
                yield return new SiteMarkers.Pin("c2_" + y, () => StationController.GetStationByYardID(y)?.transform.position);
            }
        }

        // ---------------- test buttons and removal ----------------

        /// <summary>Test: finish the next open task without hauling it.</summary>
        public static string DevCompleteNext()
        {
            var st = State;
            if (st == null) return "Load a career first.";
            if (!st.Started) return "Chapter 2 hasn't started. Own Blasting Certificate first (Chapter 1 complete).";
            var t = Tasks.FirstOrDefault(x => IsOpen(x, st));
            if (t == null) return st.Blasted ? "All hauls are done (stockpile comes in round 2)." : "Waiting for the blast to finish.";
            ModJobs.Withdraw(t.Id);
            OnDelivered(t.Id, null);
            return $"Marked '{t.Label}' as delivered.";
        }

        /// <summary>Test: start Chapter 2 over (withdraws its jobs, puts the rubble back).</summary>
        public static string DevReset()
        {
            var st = State;
            if (st == null) return "Load a career first.";
            foreach (var t in Tasks) ModJobs.Withdraw(t.Id);
            Guard.State.Chapter2 = new Chapter2State();
            RetryAt.Clear();
            if (Chapter1.IsComplete && IronSpanLicenses.Owns(IronSpanLicenses.BlastingCertificate)) Start(printedWithLicense: false);
            WorkOrder.RefreshAll();
            return "Chapter 2 reset to its start.";
        }

        /// <summary>Test: offer the next open task's job now if you're at its pickup station.</summary>
        public static string DevOfferHere()
        {
            var st = State;
            if (st == null || !st.Started) return "Chapter 2 hasn't started.";
            var t = Tasks.FirstOrDefault(x => IsOpen(x, st) && !ModJobs.Has(x.Id) && PlayerNear(x.SourceYard));
            if (t == null) return "No open task picks up at a station you're at (or its job is already on the board).";
            var why = TryOffer(t, force: true);
            return why == null ? $"Offered the '{t.Label}' job at {t.SourceYard}." : $"Could not offer '{t.Label}': {why}.";
        }
    }

    /// <summary>Offers Iron Span's jobs the moment a station generates its own, so ours get first pick of the tracks.</summary>
    [HarmonyPatch(typeof(StationProceduralJobsController), nameof(StationProceduralJobsController.TryToGenerateJobs))]
    internal static class StationJobsPatch
    {
        private static void Prefix(StationProceduralJobsController __instance)
        {
            try { Chapter2.OnStationGenerating(__instance.stationController); }
            catch (Exception e) { Log.Warn($"Offering Iron Span jobs failed: {e.Message}"); }
        }
    }

    /// <summary>
    /// While the IME chute is buried, Iron Ore Mine East offers no loading or unloading jobs: its only loader
    /// (on the dock under the rockslide) can't be used. Other job types and other stations are untouched.
    /// </summary>
    [HarmonyPatch(typeof(StationProceduralJobGenerator), nameof(StationProceduralJobGenerator.GenerateJobChain))]
    internal static class BuriedChuteJobsPatch
    {
        private static void Prefix(StationProceduralJobGenerator __instance, out bool[] __state)
        {
            __state = null;
            try
            {
                if (!Chapter2.ChuteBuried) return;
                var t = Traverse.Create(__instance);
                if (t.Field("stationController").GetValue<StationController>()?.stationInfo?.YardID != "IME") return;
                var rules = t.Field("generationRuleset").GetValue<StationProceduralJobsRuleset>();
                if (rules == null) return;
                __state = new[] { rules.loadStartingJobSupported, rules.unloadStartingJobSupported };
                rules.loadStartingJobSupported = false;
                rules.unloadStartingJobSupported = false;
            }
            catch (Exception e) { Log.Warn($"Holding IME loading jobs failed: {e.Message}"); __state = null; }
        }

        private static void Postfix(StationProceduralJobGenerator __instance, bool[] __state)
        {
            if (__state == null) return;
            try
            {
                var rules = Traverse.Create(__instance).Field("generationRuleset").GetValue<StationProceduralJobsRuleset>();
                if (rules == null) return;
                rules.loadStartingJobSupported = __state[0];
                rules.unloadStartingJobSupported = __state[1];
            }
            catch (Exception e) { Log.Warn($"Restoring IME job rules failed: {e.Message}"); }
        }
    }
}
