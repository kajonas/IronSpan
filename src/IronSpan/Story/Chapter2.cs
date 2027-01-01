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
            ModJobs.Delivered = (id, cars) => { OnDelivered(id, cars); Chapter3.OnDelivered(id, cars); Chapter4.OnDelivered(id, cars); };
            SiteMarkers.ExtraPins = () => Pins().Concat(Chapter3.Pins()).Concat(Chapter4.Pins());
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
                        (printedWithLicense ? "" : " Press Print on Heavy Industry at a Career Manager for your Work Order."), 30f);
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
            string mark = st.OreTonnes >= OreTarget && st.CoalTonnes >= CoalTarget ? "DONE " : "TO DO";
            return $"{mark}  Stockpile at the Steel Mill: iron ore from {FeederText(CargoType.IronOre)}; coal from {FeederText(CargoType.Coal)}";
        }

        /// <summary>Work Order lines for stage 3: one per cargo, with its feeder stations.</summary>
        public static IEnumerable<string> StockpileLines(Chapter2State st)
        {
            bool open = ChuteCleared(st);
            string Mark(float have, float target) => !open ? "LATER" : have >= target ? "DONE " : "TO DO";
            yield return $"{Mark(st?.OreTonnes ?? 0f, OreTarget)}  Iron ore, {OreTarget:N0} t: {FeederText(CargoType.IronOre)} to {StationName(MillYard)} ({MillYard})";
            yield return $"{Mark(st?.CoalTonnes ?? 0f, CoalTarget)}  Coal, {CoalTarget:N0} t: {FeederText(CargoType.Coal)} to {StationName(MillYard)} ({MillYard})";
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
                LogTrackRoom();
                AreaSurvey.WriteGeometryOnLoad();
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

        /// <summary>
        /// Logs each feeder station's (and the Steel Mill's) outbound, inbound and storage tracks with their
        /// length and how many cars of each stockpile cargo's car type would fit on them end to end.
        /// </summary>
        public static string LogTrackRoom()
        {
            var sb = new System.Text.StringBuilder();
            try
            {
                float CarLength(CargoType c)
                {
                    try
                    {
                    var t = Globals.G.Types.CargoToLoadableCarTypes.TryGetValue(c.ToV2(), out var types) ? types.FirstOrDefault(x => x.liveries?.Count > 0) : null;
                    var prefab = t?.liveries[0]?.prefab?.GetComponent<TrainCar>();
                    return prefab != null && prefab.InterCouplerDistance > 1f ? prefab.InterCouplerDistance : 13f;
                    }
                    catch { return 13f; }
                }
                float ore = CarLength(CargoType.IronOre), coal = CarLength(CargoType.Coal);
                sb.AppendLine($"car length incl. couplers: ore {ore:F1} m, coal {coal:F1} m");
                foreach (var yard in Feeders(CargoType.IronOre).Concat(Feeders(CargoType.Coal)).Concat(new[] { MillYard }).Distinct())
                {
                    var stc = StationController.GetStationByYardID(yard);
                    var y = stc?.logicStation?.yard;
                    if (y == null) continue;
                    var rules = stc.proceduralJobsRuleset;
                    sb.AppendLine($"  {yard}: vanilla cars per job {rules?.minCarsPerJob}-{rules?.maxCarsPerJob}");
                    void Dump(string label, List<Track> tracks)
                    {
                        foreach (var t in tracks.OrderByDescending(t => t.length))
                            sb.AppendLine($"    {label} {t.ID?.FullDisplayID,-9} {t.length,5:0} m = {Mathf.FloorToInt((float)t.length / ore),2} ore / {Mathf.FloorToInt((float)t.length / coal),2} coal cars");
                    }
                    Dump("out", y.TransferOutTracks);
                    Dump("in ", y.TransferInTracks);
                    Dump("sto", y.StorageTracks);
                }
                Log.Info("Track room at feeders and the Steel Mill:\n" + sb);
                return "Track room logged.";
            }
            catch (Exception e) { Log.Warn($"Logging track room failed: {e.Message}"); return "Failed: " + e.Message; }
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
                    SupplyPriority(st, station: null);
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
            SupplyPriority(st, station);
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
                Notify.Progress("Heavy Industry", "The machinery is at Iron Ore Mine East and the chute is clear. The loading dock is back in service. " +
                            "Next: stockpile 1,200 t of iron ore and 800 t of coal at the Steel Mill. Your Work Order lists the feeder stations.", 15f);
            }
            else
            {
                int left = Tasks.Count(x => x.Stage == 2 && !st.TasksDone.Contains(x.Id));
                Notify.Progress("Heavy Industry", $"{t.Label} delivered to Iron Ore Mine East. {left} machinery delivery(ies) to go.", 10f);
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
                    Notify.Progress("Heavy Industry", $"The charges are at Iron Ore Mine East. Go to the green loading dock control panel on track {Rubble.TrackName()} " +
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
                Notify.Progress("Heavy Industry", "The rockslide is blasted. Now bring excavators and mining trucks from the Machine Factory and crane parts " +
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
            // Stage 3: a green pin on each feeder station of a target not yet met.
            if (!ChuteCleared(st)) yield break;
            foreach (var yard in OpenStockpileCargos(st).SelectMany(c => Feeders(c)).Distinct())
            {
                string y = yard;
                yield return new SiteMarkers.Pin("c2f_" + y, () => StationController.GetStationByYardID(y)?.transform.position, SiteMarkers.FeederColor);
            }
        }


        // ---------------- stage 3: stockpile ----------------

        public static IEnumerable<CargoType> OpenStockpileCargos(Chapter2State st)
        {
            if (st == null || st.Complete) yield break;
            if (st.OreTonnes < OreTarget) yield return CargoType.IronOre;
            if (st.CoalTonnes < CoalTarget) yield return CargoType.Coal;
        }

        private static bool StockpileOpen(Chapter2State st) => st != null && st.Started && !st.Complete && ChuteCleared(st);

        /// <summary>Called for every completed job: counts iron ore and coal hauled into the Steel Mill.</summary>
        public static void OnJobCompleted(Job job)
        {
            var st = State;
            if (!StockpileOpen(st) || job == null) return;
            float ore = 0f, coal = 0f;
            foreach (var d in JobCargo.Transports(job))
            {
                if (d.destinationTrack?.ID?.yardId != MillYard || d.cargoTypePerCar == null) continue;
                for (int i = 0; i < d.cargoTypePerCar.Count; i++)
                {
                    var c = d.cargoTypePerCar[i];
                    if (c != CargoType.IronOre && c != CargoType.Coal) continue;
                    float amount = d.cars != null && d.cars.Count > 0 ? d.totalCargoAmount / d.cars.Count : 1f;
                    float tonnes = c.ToV2().massPerUnit * amount / 1000f;
                    if (c == CargoType.IronOre) ore += tonnes; else coal += tonnes;
                }
            }
            if (ore <= 0f && coal <= 0f) return;
            AddTonnes(st, ore, coal, $"job {job.ID}");
        }

        private static void AddTonnes(Chapter2State st, float ore, float coal, string from)
        {
            bool oreWasOpen = st.OreTonnes < OreTarget, coalWasOpen = st.CoalTonnes < CoalTarget;
            st.OreTonnes += ore;
            st.CoalTonnes += coal;
            Log.Info($"Stockpile +{ore:F0} t ore, +{coal:F0} t coal from {from}: now {st.OreTonnes:F0} t ore, {st.CoalTonnes:F0} t coal.");
            var parts = new List<string>();
            if (ore > 0f) parts.Add($"{ore:N0} t of iron ore ({Math.Min(st.OreTonnes, OreTarget):N0} of {OreTarget:N0} t)");
            if (coal > 0f) parts.Add($"{coal:N0} t of coal ({Math.Min(st.CoalTonnes, CoalTarget):N0} of {CoalTarget:N0} t)");
            bool oreMet = oreWasOpen && st.OreTonnes >= OreTarget, coalMet = coalWasOpen && st.CoalTonnes >= CoalTarget;
            if (st.OreTonnes >= OreTarget && st.CoalTonnes >= CoalTarget) { Complete(st); return; }
            string msg = "Steel Mill stockpile: " + string.Join(" and ", parts) + ".";
            if (oreMet) msg += " The iron ore target is met; only coal is needed now.";
            if (coalMet) msg += " The coal target is met; only iron ore is needed now.";
            Notify.Progress("Heavy Industry", msg, 10f);
            if (oreMet || coalMet) foreach (var id in SupplyJobIds()) if (!ModJobs.IsTaken(id) && !OpenStockpileCargos(st).Any(c => id.StartsWith(SupplyPrefix(c)))) ModJobs.Withdraw(id);
            WorkOrder.RefreshAll();
        }

        internal static void Complete(Chapter2State st)
        {
            st.Complete = true;
            Guard.State.Chapter = Math.Max(Guard.State.Chapter, 3);
            foreach (var id in SupplyJobIds()) if (!ModJobs.IsTaken(id)) ModJobs.Withdraw(id);
            Log.Info("Chapter 2 (Breaking Ground) complete.");
            Notify.Show("Chapter 2 complete: the Steel Mill has its 1,200 t of iron ore and 800 t of coal, and the Iron Ore Mine East dock " +
                        "is back in service. The mill is ready to relight. The Hot Metal license is now on sale at the Career Manager.", 20f);
            WorkOrder.RefreshAll();
        }

        // Supply Priority (Heavy Industry): a feeder station always offers at least one job for a cargo still needed.
        private const int SupplyCars = UnitTrainPatch.MinCars; // a unit train (Unit Train bonus)
        private const int SupplyCarsMin = 10;                  // shortest train offered when tracks are short
        private static string SupplyPrefix(CargoType c) => "sp_" + (c == CargoType.IronOre ? "ore" : "coal") + "_";
        private static IEnumerable<string> SupplyJobIds() =>
            new[] { CargoType.IronOre, CargoType.Coal }.SelectMany(c => Feeders(c).Select(y => SupplyPrefix(c) + y)).ToList();

        private static void SupplyPriority(Chapter2State st, StationController station)
        {
            if (!StockpileOpen(st) || !IronSpanLicenses.Owns(IronSpanLicenses.HeavyIndustry)) return;
            var mill = StationController.GetStationByYardID(MillYard);
            if (mill == null) return;
            foreach (var cargo in OpenStockpileCargos(st).ToList())
                foreach (var yard in Feeders(cargo))
                {
                    if (station != null ? station.stationInfo?.YardID != yard : !PlayerNear(yard)) continue;
                    string id = SupplyPrefix(cargo) + yard;
                    if (ModJobs.Has(id)) continue;
                    if (RetryAt.TryGetValue(id, out var at) && Time.time < at) continue;
                    RetryAt[id] = Time.time + 30f;
                    var src = StationController.GetStationByYardID(yard);
                    if (src?.logicStation == null || OffersCargoTo(src, cargo, MillYard)) continue;
                    // The longest train that fits both ends, from a unit train down to 10 cars.
                    string why = null;
                    for (int n = SupplyCars; n >= SupplyCarsMin; n--)
                        if ((why = ModJobs.Create(id, src, mill, null, cargo, n, (JobLicenses)0)) == null) break;
                    Log.Info(why == null ? $"Supply Priority: added a {cargo} job at {yard} for the Steel Mill."
                                         : $"Supply Priority couldn't add a {cargo} job at {yard}: {why}. Trying again in 30 s.");
                }
        }

        private static bool OffersCargoTo(StationController src, CargoType cargo, string destYard) =>
            src.logicStation.availableJobs.Any(j => JobCargo.Transports(j).Any(d =>
                d.destinationTrack?.ID?.yardId == destYard && d.cargoTypePerCar != null && d.cargoTypePerCar.Contains(cargo)));

        /// <summary>Test: offer a unit-train job of this feeder station's cargo to the Steel Mill (checks the Unit Train bonus).</summary>
        public static string DevOfferUnitTrain()
        {
            var st = State;
            if (st == null) return "Load a career first.";
            foreach (var cargo in new[] { CargoType.IronOre, CargoType.Coal })
                foreach (var yard in Feeders(cargo))
                {
                    if (!PlayerNear(yard)) continue;
                    var src = StationController.GetStationByYardID(yard);
                    var mill = StationController.GetStationByYardID(MillYard);
                    string id = "ut_test_" + yard;
                    ModJobs.Withdraw(id);
                    var why = ModJobs.Create(id, src, mill, null, cargo, UnitTrainPatch.MinCars, (JobLicenses)0);
                    if (why == null && ModJobs.JobFor(id) is Job j)
                        return $"Offered job {j.ID}: {UnitTrainPatch.MinCars} cars of {cargo} to the Steel Mill, pay {j.GetBasePaymentForTheJob():N0} " +
                               $"(includes the Unit Train bonus if you own Heavy Industry).";
                    return $"Couldn't offer a unit-train job at {yard}: {why}.";
                }
            return "Stand at an ore or coal feeder station (IME, IMW, CMS or CME) first.";
        }

        /// <summary>Test: add tonnes to the stockpile without hauling.</summary>
        public static string DevAddTonnes(float ore, float coal)
        {
            var st = State;
            if (st == null) return "Load a career first.";
            if (!StockpileOpen(st)) return "The stockpile isn't open (finish stages 1 and 2 first).";
            AddTonnes(st, ore, coal, "the test button");
            return $"Added {ore + coal:N0} t.";
        }

        // ---------------- test buttons and removal ----------------

        /// <summary>Test: finish the next open task without hauling it.</summary>
        public static string DevCompleteNext()
        {
            var st = State;
            if (st == null) return "Load a career first.";
            if (!st.Started) return "Chapter 2 hasn't started. Own Blasting Certificate first (Chapter 1 complete).";
            var t = Tasks.FirstOrDefault(x => IsOpen(x, st));
            if (t == null) return st.Blasted ? "All hauls are done. Haul ore and coal to the Steel Mill, or use the add-500-t buttons." : "Waiting for the blast to finish.";
            ModJobs.Withdraw(t.Id);
            OnDelivered(t.Id, null);
            return $"Marked '{t.Label}' as delivered.";
        }

        /// <summary>Test (Keith, 2027-01-01): mark Chapter 2 complete (blast done, hauls done, stockpile full), no drive to IME.</summary>
        public static string DevSkip()
        {
            var st = State;
            if (st == null) return "Load a career first.";
            if (st.Complete) return "Chapter 2 is already complete.";
            foreach (var t in Tasks) ModJobs.Withdraw(t.Id);
            foreach (var id in SupplyJobIds()) ModJobs.Withdraw(id);
            st.Started = true; st.Blasted = true;
            foreach (var t in Tasks) if (!st.TasksDone.Contains(t.Id)) st.TasksDone.Add(t.Id);
            st.OreTonnes = Math.Max(st.OreTonnes, OreTarget); st.CoalTonnes = Math.Max(st.CoalTonnes, CoalTarget);
            Log.Info("Chapter 2 skipped with the test button.");
            Complete(st);
            return "Chapter 2 marked complete (rubble cleared, hauls and stockpile done).";
        }

        /// <summary>Test: start Chapter 2 over (withdraws its jobs, puts the rubble back).</summary>
        public static string DevReset()
        {
            var st = State;
            if (st == null) return "Load a career first.";
            foreach (var t in Tasks) ModJobs.Withdraw(t.Id);
            foreach (var id in SupplyJobIds()) ModJobs.Withdraw(id);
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
            try { Chapter2.OnStationGenerating(__instance.stationController); Chapter3.OnStationGenerating(__instance.stationController); Chapter4.OnStationGenerating(__instance.stationController); }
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

    /// <summary>The transport legs of a job, nested tasks included.</summary>
    internal static class JobCargo
    {
        public static List<TaskData> Transports(Job job)
        {
            var list = new List<TaskData>();
            if (job?.tasks != null) foreach (var t in job.tasks) Collect(t, list);
            return list;
        }

        private static void Collect(Task t, List<TaskData> list)
        {
            if (t == null) return;
            var d = t.GetTaskData();
            if (d == null) return;
            if (d.type == TaskType.Transport) list.Add(d);
            if (d.nestedTasks != null) foreach (var n in d.nestedTasks) Collect(n, list);
        }

        /// <summary>Most cars of one cargo in any single transport leg.</summary>
        public static int LargestBlock(Job job) =>
            Transports(job).Where(d => d.cargoTypePerCar != null)
                .Select(d => d.cargoTypePerCar.GroupBy(c => c).Select(g => g.Count()).DefaultIfEmpty(0).Max())
                .DefaultIfEmpty(0).Max();
    }

    /// <summary>Counts completed jobs toward the Chapter 2 stockpile.</summary>
    [HarmonyPatch(typeof(Job), nameof(Job.CompleteJob))]
    internal static class JobCompletedPatch
    {
        private static void Postfix(Job __instance)
        {
            try { Chapter2.OnJobCompleted(__instance); Chapter3.OnJobCompleted(__instance); Chapter4.OnJobCompleted(__instance); }
            catch (Exception e) { Log.Warn($"Counting the stockpile failed: {e.Message}"); }
        }
    }

    /// <summary>
    /// Unit Train (Heavy Industry): a job moving 17 or more cars of one cargo pays 25% more. Applied to the base
    /// payment, so the job booklet shows it and the validator pays it.
    /// </summary>
    [HarmonyPatch(typeof(Job), nameof(Job.GetBasePaymentForTheJob))]
    internal static class UnitTrainPatch
    {
        public const int MinCars = 17;
        public const float Bonus = 0.25f;
        private static readonly HashSet<string> Logged = new HashSet<string>();

        private static void Postfix(Job __instance, ref float __result)
        {
            try
            {
                if (__result <= 0f || !IronSpanLicenses.Owns(IronSpanLicenses.HeavyIndustry)) return;
                int block = JobCargo.LargestBlock(__instance);
                // Keith (2026-12-31): every Supply Priority job earns the bonus whatever its length (free track decides that, not the player). Once, not twice.
                bool supply = ModJobs.IsSupplyPriority(ModJobs.TaskFor(__instance));
                if (block < MinCars && !supply) return;
                float before = __result;
                __result *= 1f + Bonus;
                if (Logged.Add(__instance.ID))
                    Log.Info($"Unit Train: job {__instance.ID} has {block} cars of one cargo{(supply ? " (Supply Priority)" : "")}; base pay {before:N0} -> {__result:N0} (+{Bonus:P0}).");
            }
            catch { }
        }
    }

    /// <summary>Keith (2026-12-31): a Supply Priority job's order reads "Supply Priority: Deliver ...".</summary>
    [HarmonyPatch(typeof(DV.Booklets.C), nameof(DV.Booklets.C.GetJobDescription))]
    internal static class SupplyPriorityDescriptionPatch
    {
        private static void Postfix(DV.Booklets.Job_data job, ref string __result)
        {
            try
            {
                if (job != null && ModJobs.IsSupplyPriority(ModJobs.TaskForId(job.ID)) && __result != null && !__result.StartsWith("Supply Priority"))
                    __result = "Supply Priority: " + __result;
            }
            catch { }
        }
    }
}
