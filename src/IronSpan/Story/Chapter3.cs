using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DV.Logic.Job;
using DV.ThingTypes;
using DV.ThingTypes.TransitionHelpers;
using DV.Utils;
using IronSpan.Cargo;
using IronSpan.Core;
using IronSpan.Licenses;
using IronSpan.Save;
using UnityEngine;

namespace IronSpan.Story
{
    /// <summary>
    /// Chapter 3, Fire in the Furnace. Starts once Chapter 2 is complete and Hot Metal is owned.
    /// Round 1: Work Order 3, the refractory brick haul from the Harbor (reline), then stockpiling cryo oxygen
    /// and scrap metal at the Steel Mill (charge). Round 2 adds the torpedo runs between the furnace spur
    /// (SM-Z1O) and the steel shop spur (SM-Z2P), steel shipping to the Machine Factory and completion.
    /// </summary>
    internal static class Chapter3
    {
        public const string MillYard = "SM";
        public const float OxygenTarget = 200f;
        public const float ScrapTarget = 600f;
        public const string FurnaceTrackId = "SM-Z1O";
        public const string ShopTrackId = "SM-Z2P";
        public const string SteelDestYard = "MF";
        public const float SlabTarget = 600f;
        public const float BilletTarget = 400f;

        public static readonly HaulTask Brick = new HaulTask
        {
            Id = "c3_brick", Label = "Refractory brick", Stage = 1, SourceYard = "HB", DestYard = MillYard,
            Cars = 3, ModCargoId = IronSpanCargo.RefractoryBrick,
        };
        public static readonly HaulTask[] Tasks = { Brick };

        private static SaveGuard Guard => Main.SaveGuard;
        internal static Chapter3State State => Guard?.State?.Chapter3;

        public static bool IsStarted => State?.Started == true;
        public static bool IsComplete => State?.Complete == true;

        private static Coroutine _tick;
        private static LicenseManager _licenses;
        private static readonly Dictionary<string, float> RetryAt = new Dictionary<string, float>();

        // ---------------- session ----------------

        public static void OnSessionStart()
        {
            OnSessionEnd();
            _licenses = SingletonBehaviour<LicenseManager>.Instance;
            if (_licenses != null) _licenses.JobLicenseAcquired += OnLicenseAcquired;
            _tick = Runner.Instance.StartCoroutine(Tick());
            KeepVanillaOffOurTracks(log: true);
            TorpedoRuns.OnSessionStart();
            LogFeeders();
            var st = State;
            if (st != null && !st.Started && Chapter2.IsComplete && IronSpanLicenses.Owns(IronSpanLicenses.HotMetal))
                Start(printedWithLicense: false);
            WorkOrder3.RefreshAll();
        }

        public static void OnSessionEnd()
        {
            if (_licenses != null) _licenses.JobLicenseAcquired -= OnLicenseAcquired;
            _licenses = null;
            if (_tick != null && Runner.Exists) Runner.Instance.StopCoroutine(_tick);
            _tick = null;
            RetryAt.Clear();
            TorpedoRuns.OnSessionEnd();
        }

        private static void OnLicenseAcquired(JobLicenseType_v2 license)
        {
            if (license != IronSpanLicenses.HotMetal.Type || State == null || State.Started || !Chapter2.IsComplete) return;
            Start(printedWithLicense: true);
        }

        private static void Start(bool printedWithLicense)
        {
            State.Started = true;
            Guard.State.Chapter = Math.Max(Guard.State.Chapter, 3);
            Log.Info("Chapter 3 (Fire in the Furnace) started.");
            Notify.Show("Chapter 3: Fire in the Furnace. The Steel Mill's blast furnace is cold and its lining is worn out. " +
                        "First, haul refractory brick from the Harbor to reline it." +
                        (printedWithLicense ? "" : " Press Print on Hot Metal at a Career Manager for your Work Order."), 30f);
        }

        // ---------------- state and order text ----------------

        public static bool IsOpen(HaulTask t, Chapter3State st) =>
            st != null && st.Started && !st.Complete && !st.TasksDone.Contains(t.Id);

        public static bool Relined(Chapter3State st) => st != null && st.TasksDone.Contains(Brick.Id);

        public static bool Charged(Chapter3State st) =>
            st != null && Relined(st) && st.OxygenTonnes >= OxygenTarget && st.ScrapTonnes >= ScrapTarget;

        public static bool Relit(Chapter3State st) => st != null && Charged(st) && st.RunsDone >= TorpedoRuns.RunsNeeded;

        public static bool SteelOpen(Chapter3State st) => st != null && st.Started && !st.Complete && Relit(st);

        public static bool StockpileOpen(Chapter3State st) => st != null && st.Started && !st.Complete && Relined(st) && !Charged(st);

        public static string StageName(Chapter3State st)
        {
            if (st == null || !st.Started) return "-";
            if (st.Complete) return "complete";
            if (!Relined(st)) return "1 of 4, reline the furnace";
            if (!Charged(st)) return "2 of 4, charge the furnace";
            if (!Relit(st)) return "3 of 4, relight: torpedo runs";
            return "4 of 4, first steel";
        }

        /// <summary>Stations that send this cargo to the Steel Mill; failing that, any station that ships it.</summary>
        public static List<string> Feeders(CargoType cargo)
        {
            var f = Chapter2.Feeders(cargo);
            if (f.Count > 0) return f;
            return (StationController.allStations ?? new List<StationController>())
                .Where(s => s?.stationInfo != null && s.stationInfo.YardID != MillYard && s.proceduralJobsRuleset?.outputCargoGroups != null &&
                            s.proceduralJobsRuleset.outputCargoGroups.Any(g => g.cargoTypes != null && g.cargoTypes.Contains(cargo)))
                .Select(s => s.stationInfo.YardID).Distinct().ToList();
        }

        private static string FeederText(CargoType cargo)
        {
            var f = Feeders(cargo);
            return f.Count == 0 ? "any station" : string.Join(" or ", f.Select(y => $"{Chapter2.StationName(y)} ({y})"));
        }

        public static string StockpileLine(Chapter3State st)
        {
            if (!Relined(st)) return "LATER  Charge the furnace: opens when the brick is delivered";
            string mark = Charged(st) ? "DONE " : "TO DO";
            return $"{mark}  Charge the furnace at the Steel Mill: cryo oxygen from {FeederText(CargoType.CryoOxygen)}; scrap metal from {FeederText(CargoType.ScrapMetal)}";
        }

        public static string TonnesLine(float have, float target, Chapter3State st) =>
            Relined(st) ? $"{Math.Min(have, target):N0} of {target:N0} t" : $"later ({target:N0} t)";

        public static IEnumerable<string> OrderLines(Chapter3State st)
        {
            foreach (var t in Tasks)
            {
                bool done = st?.TasksDone?.Contains(t.Id) == true;
                yield return $"{(done ? "DONE " : st != null && IsOpen(t, st) ? "TO DO" : "LATER")}  {t.OrderLine()}";
            }
            yield return StockpileLine(st);
            yield return TorpedoRuns.OrderLine(st);
            string steelMark = st?.Complete == true ? "DONE " : Relit(st) ? "TO DO" : "LATER";
            yield return $"{steelMark}  First steel: steel slabs and steel billets from the Steel Mill (SM) to the Machine Factory (MF)";
        }

        private static void LogFeeders()
        {
            try
            {
                Log.Info($"Chapter 3 feeders: cryo oxygen from [{string.Join(", ", Feeders(CargoType.CryoOxygen))}]" +
                         $"{(Chapter2.Feeders(CargoType.CryoOxygen).Count == 0 ? " (no station sends it to SM in vanilla; using stations that ship it)" : "")}, " +
                         $"scrap metal from [{string.Join(", ", Feeders(CargoType.ScrapMetal))}]" +
                         $"{(Chapter2.Feeders(CargoType.ScrapMetal).Count == 0 ? " (no station sends it to SM in vanilla; using stations that ship it)" : "")}.");
            }
            catch (Exception e) { Log.Warn($"Listing Chapter 3 feeders failed: {e.Message}"); }
        }

        // ---------------- our spurs stay ours ----------------

        /// <summary>
        /// The furnace spur is registered as a Steel Mill outbound track by its TrackPlacer scene, so vanilla
        /// could start jobs there. Take it out of the job generator's lists (the steel shop spur is a parking
        /// track and never in them). Runtime only: removing the mod leaves the lists as the scene sets them.
        /// </summary>
        private static void KeepVanillaOffOurTracks(bool log)
        {
            var yard = StationController.GetStationByYardID(MillYard)?.logicStation?.yard;
            if (yard == null) return;
            foreach (var list in new[] { yard.TransferOutTracks, yard.TransferInTracks, yard.StorageTracks })
            {
                int n = list.RemoveAll(t => t?.ID != null && (t.ID.FullDisplayID == FurnaceTrackId || t.ID.FullDisplayID == ShopTrackId));
                if (n > 0 || log) { if (n > 0) Log.Info($"Took {n} Iron Span spur(s) out of the Steel Mill's vanilla job lists."); }
            }
        }

        public static Track TrackById(string id) =>
            RailTrackRegistry.LogicToRailTrack.Keys.FirstOrDefault(t => t?.ID?.FullDisplayID == id);

        // ---------------- offering jobs ----------------

        private static IEnumerator Tick()
        {
            var wait = new WaitForSeconds(1f);
            int n = 0;
            while (true)
            {
                yield return wait;
                try
                {
                    if (++n % 30 == 0) KeepVanillaOffOurTracks(log: false);
                    var st = State;
                    if (st == null || !st.Started || st.Complete) { TorpedoRuns.Tick(st); continue; }
                    TorpedoRuns.Tick(st);
                    foreach (var t in Tasks)
                        if (IsOpen(t, st) && !ModJobs.Has(t.Id) && PlayerNear(t.SourceYard)) TryOffer(t);
                    SupplyPriority(st, station: null);
                    SteelSupply(st, station: null);
                }
                catch (Exception e) { Log.Error("Chapter 3 tick failed.", e); }
            }
        }

        public static void OnStationGenerating(StationController station)
        {
            KeepVanillaOffOurTracks(log: false);
            var st = State;
            if (st == null || !st.Started || st.Complete || station?.stationInfo == null) return;
            foreach (var t in Tasks)
                if (t.SourceYard == station.stationInfo.YardID && IsOpen(t, st) && !ModJobs.Has(t.Id)) TryOffer(t);
            SupplyPriority(st, station);
            SteelSupply(st, station);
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
            var why = ModJobs.Create(t.Id, StationController.GetStationByYardID(t.SourceYard), StationController.GetStationByYardID(t.DestYard),
                null, t.Cargo, t.Cars, IronSpanLicenses.HotMetal.Flag);
            if (why != null) Log.Warn($"Could not offer the '{t.Id}' job at {t.SourceYard}: {why}. Trying again in 30 s.");
            return why;
        }

        // ---------------- deliveries ----------------

        public static void OnDelivered(string taskId, List<Car> cars)
        {
            if (taskId != null && taskId.StartsWith(TorpedoRuns.RunPrefix)) { TorpedoRuns.OnDelivered(taskId, ModJobs.CompletingJob); return; }
            var st = State;
            var t = Tasks.FirstOrDefault(x => x.Id == taskId);
            if (st == null || t == null || st.TasksDone.Contains(taskId)) return;
            st.TasksDone.Add(taskId);
            Log.Info($"Chapter 3 task '{taskId}' done.");
            if (t == Brick)
            {
                // The brick goes into the furnace lining: empty the boxcars.
                foreach (var car in cars ?? new List<Car>())
                    if (car != null && IronSpanCargo.IsModCargo(car.CurrentCargoTypeInCar)) car.UnloadCargo(car.LoadedCargoAmount, car.CurrentCargoTypeInCar);
                Notify.Progress("Hot Metal", $"The refractory brick is at the Steel Mill and the furnace is relined. Next: charge it with {OxygenTarget:N0} t of cryo oxygen " +
                            $"and {ScrapTarget:N0} t of scrap metal. Your Work Order lists the feeder stations; green pins mark them on your map.", 15f);
            }
            WorkOrder3.RefreshAll();
        }

        // ---------------- map pins ----------------

        public static IEnumerable<SiteMarkers.Pin> Pins()
        {
            var st = State;
            if (st == null || !st.Started || st.Complete) yield break;
            foreach (var yard in Tasks.Where(t => IsOpen(t, st)).Select(t => t.SourceYard).Distinct())
            {
                string y = yard;
                yield return new SiteMarkers.Pin("c3_" + y, () => StationController.GetStationByYardID(y)?.transform.position);
            }
            if (TorpedoRuns.IsOpen(st))
                yield return new SiteMarkers.Pin("c3_furnace", () => MillSites.Furnace.Panel != null ? MillSites.Furnace.Panel.position
                    : (Vector3?)StationController.GetStationByYardID(MillYard)?.transform.position);
            if (SteelOpen(st))
                yield return new SiteMarkers.Pin("c3_steel_" + MillYard, () => StationController.GetStationByYardID(MillYard)?.transform.position);
            if (!StockpileOpen(st)) yield break;
            foreach (var yard in OpenStockpileCargos(st).SelectMany(c => Feeders(c)).Distinct())
            {
                string y = yard;
                yield return new SiteMarkers.Pin("c3f_" + y, () => StationController.GetStationByYardID(y)?.transform.position, SiteMarkers.FeederColor);
            }
        }

        // ---------------- stage 2: charge the furnace ----------------

        public static IEnumerable<CargoType> OpenStockpileCargos(Chapter3State st)
        {
            if (!StockpileOpen(st)) yield break;
            if (st.OxygenTonnes < OxygenTarget) yield return CargoType.CryoOxygen;
            if (st.ScrapTonnes < ScrapTarget) yield return CargoType.ScrapMetal;
        }

        public static void OnJobCompleted(Job job)
        {
            var st = State;
            if (SteelOpen(st) && job != null) CountSteel(st, job);
            if (!StockpileOpen(st) || job == null) return;
            float ox = 0f, scrap = 0f;
            foreach (var d in JobCargo.Transports(job))
            {
                if (d.destinationTrack?.ID?.yardId != MillYard || d.cargoTypePerCar == null) continue;
                foreach (var c in d.cargoTypePerCar)
                {
                    if (c != CargoType.CryoOxygen && c != CargoType.ScrapMetal) continue;
                    float amount = d.cars != null && d.cars.Count > 0 ? d.totalCargoAmount / d.cars.Count : 1f;
                    float tonnes = c.ToV2().massPerUnit * amount / 1000f;
                    if (c == CargoType.CryoOxygen) ox += tonnes; else scrap += tonnes;
                }
            }
            if (ox > 0f || scrap > 0f) AddTonnes(st, ox, scrap, $"job {job.ID}");
        }

        private static void AddTonnes(Chapter3State st, float ox, float scrap, string from)
        {
            bool oxWasOpen = st.OxygenTonnes < OxygenTarget, scrapWasOpen = st.ScrapTonnes < ScrapTarget;
            st.OxygenTonnes += ox;
            st.ScrapTonnes += scrap;
            Log.Info($"Furnace charge +{ox:F0} t cryo oxygen, +{scrap:F0} t scrap from {from}: now {st.OxygenTonnes:F0} t oxygen, {st.ScrapTonnes:F0} t scrap.");
            if (Charged(st))
            {
                foreach (var id in SupplyJobIds()) if (!ModJobs.IsTaken(id)) ModJobs.Withdraw(id);
                var blockers = TorpedoRuns.SpurBlockersForMessage(st);
                string shuttle = blockers.Count == 0
                    ? "Your shuttle set of six hoppers is waiting at the furnace."
                    : $"Your shuttle set of six hoppers can't be placed yet: the furnace spur has other cars on it ({string.Join(", ", blockers)}). Move them off the spur and the hoppers appear within 30 seconds.";
                Notify.Progress("Hot Metal", "The blast furnace is charged: the Steel Mill has its cryo oxygen and scrap metal. Next, relight it: three torpedo runs of molten iron " +
                            "from the blast furnace (furnace spur SM-Z1O) to the steel shop (SM-Z2P). " + shuttle, 15f);
                WorkOrder3.RefreshAll();
                return;
            }
            var parts = new List<string>();
            if (ox > 0f) parts.Add($"{ox:N0} t of cryo oxygen ({Math.Min(st.OxygenTonnes, OxygenTarget):N0} of {OxygenTarget:N0} t)");
            if (scrap > 0f) parts.Add($"{scrap:N0} t of scrap metal ({Math.Min(st.ScrapTonnes, ScrapTarget):N0} of {ScrapTarget:N0} t)");
            bool oxMet = oxWasOpen && st.OxygenTonnes >= OxygenTarget, scrapMet = scrapWasOpen && st.ScrapTonnes >= ScrapTarget;
            string msg = "Furnace charge: " + string.Join(" and ", parts) + ".";
            if (oxMet) msg += " The cryo oxygen target is met; only scrap metal is needed now.";
            if (scrapMet) msg += " The scrap metal target is met; only cryo oxygen is needed now.";
            Notify.Progress("Hot Metal", msg, 10f);
            if (oxMet || scrapMet)
                foreach (var id in SupplyJobIds())
                    if (!ModJobs.IsTaken(id) && !OpenStockpileCargos(st).Any(c => id.StartsWith(SupplyPrefix(c)))) ModJobs.Withdraw(id);
            WorkOrder3.RefreshAll();
        }

        // Supply Priority (Heavy Industry): each feeder offers at least one job for a cargo still needed.
        private const int SupplyCarsMin = 6;
        private static string SupplyPrefix(CargoType c) => "sp3_" + (c == CargoType.CryoOxygen ? "ox" : "scrap") + "_";
        private static IEnumerable<string> SupplyJobIds() =>
            new[] { CargoType.CryoOxygen, CargoType.ScrapMetal }.SelectMany(c => Feeders(c).Select(y => SupplyPrefix(c) + y)).ToList();

        private static void SupplyPriority(Chapter3State st, StationController station)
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
                    string why = null;
                    for (int n = UnitTrainPatch.MinCars; n >= SupplyCarsMin; n--)
                        if ((why = ModJobs.Create(id, src, mill, null, cargo, n, (JobLicenses)0)) == null) break;
                    Log.Info(why == null ? $"Supply Priority: added a {cargo} job at {yard} for the Steel Mill."
                                         : $"Supply Priority couldn't add a {cargo} job at {yard}: {why}. Trying again in 30 s.");
                }
        }

        private static bool OffersCargoTo(StationController src, CargoType cargo, string destYard) =>
            src.logicStation.availableJobs.Any(j => JobCargo.Transports(j).Any(d =>
                d.destinationTrack?.ID?.yardId == destYard && d.cargoTypePerCar != null && d.cargoTypePerCar.Contains(cargo)));

        // ---------------- stage 3 ends: the furnace is relit ----------------

        public static void OnRelit()
        {
            Log.Info("Chapter 3: the blast furnace is relit (3 torpedo runs).");
            Notify.Progress("Hot Metal", $"Hot Metal job {TorpedoRuns.RunsNeeded} of {TorpedoRuns.RunsNeeded} has been completed. The blast furnace is relit and the steel shop is pouring again. Last step: ship the first steel to the Machine Factory (MF), " +
                        $"{SlabTarget:N0} t of steel slabs and {BilletTarget:N0} t of steel billets. Any job from the Steel Mill to MF counts, and the Steel Mill office always offers one for each.", 30f);
            WorkOrder3.RefreshAll();
        }

        // ---------------- stage 4: first steel ----------------

        public static IEnumerable<CargoType> OpenSteelCargos(Chapter3State st)
        {
            if (!SteelOpen(st)) yield break;
            if (st.SlabTonnes < SlabTarget) yield return CargoType.SteelSlabs;
            if (st.BilletTonnes < BilletTarget) yield return CargoType.SteelBillets;
        }

        private static void CountSteel(Chapter3State st, Job job)
        {
            float slabs = 0f, billets = 0f;
            foreach (var d in JobCargo.Transports(job))
            {
                if (d.destinationTrack?.ID?.yardId != SteelDestYard || d.startTrack?.ID?.yardId != MillYard || d.cargoTypePerCar == null) continue;
                foreach (var c in d.cargoTypePerCar)
                {
                    if (c != CargoType.SteelSlabs && c != CargoType.SteelBillets) continue;
                    float amount = d.cars != null && d.cars.Count > 0 ? d.totalCargoAmount / d.cars.Count : 1f;
                    float tonnes = c.ToV2().massPerUnit * amount / 1000f;
                    if (c == CargoType.SteelSlabs) slabs += tonnes; else billets += tonnes;
                }
            }
            if (slabs > 0f || billets > 0f) AddSteel(st, slabs, billets, $"job {job.ID}");
        }

        private static void AddSteel(Chapter3State st, float slabs, float billets, string from)
        {
            bool slabWasOpen = st.SlabTonnes < SlabTarget, billetWasOpen = st.BilletTonnes < BilletTarget;
            st.SlabTonnes += slabs;
            st.BilletTonnes += billets;
            Log.Info($"First steel +{slabs:F0} t slabs, +{billets:F0} t billets from {from}: now {st.SlabTonnes:F0} t slabs, {st.BilletTonnes:F0} t billets.");
            if (st.SlabTonnes >= SlabTarget && st.BilletTonnes >= BilletTarget) { Complete(st); return; }
            var parts = new List<string>();
            if (slabs > 0f) parts.Add($"{slabs:N0} t of steel slabs ({Math.Min(st.SlabTonnes, SlabTarget):N0} of {SlabTarget:N0} t)");
            if (billets > 0f) parts.Add($"{billets:N0} t of steel billets ({Math.Min(st.BilletTonnes, BilletTarget):N0} of {BilletTarget:N0} t)");
            string msg = "First steel at the Machine Factory: " + string.Join(" and ", parts) + ".";
            if (slabWasOpen && st.SlabTonnes >= SlabTarget) msg += " The slab target is met; only billets are needed now.";
            if (billetWasOpen && st.BilletTonnes >= BilletTarget) msg += " The billet target is met; only slabs are needed now.";
            Notify.Progress("Hot Metal", msg, 10f);
            foreach (var id in SteelJobIds())
                if (!ModJobs.IsTaken(id) && !OpenSteelCargos(st).Any(c => id == SteelJobId(c))) ModJobs.Withdraw(id);
            WorkOrder3.RefreshAll();
        }

        internal static void Complete(Chapter3State st)
        {
            st.Complete = true;
            Guard.State.Chapter = Math.Max(Guard.State.Chapter, 4);
            foreach (var id in SteelJobIds()) if (!ModJobs.IsTaken(id)) ModJobs.Withdraw(id);
            MillSites.ClearAll();
            Log.Info("Chapter 3 (Fire in the Furnace) complete.");
            Notify.Show("Chapter 3 complete: the Steel Mill is making steel again and the first slabs and billets are at the Machine Factory. " +
                        "Two new licenses are on sale at the Career Manager: Oversize Load and Logistics Coordinator.", 30f);
            WorkOrder3.RefreshAll();
        }

        // Supply Priority for steel: the Steel Mill always offers a job for each steel cargo still needed.
        private static string SteelJobId(CargoType c) => "sp3_" + (c == CargoType.SteelSlabs ? "slab" : "billet") + "_" + MillYard;
        private static IEnumerable<string> SteelJobIds() => new[] { SteelJobId(CargoType.SteelSlabs), SteelJobId(CargoType.SteelBillets) };

        private static void SteelSupply(Chapter3State st, StationController station)
        {
            if (!SteelOpen(st) || !IronSpanLicenses.Owns(IronSpanLicenses.HeavyIndustry)) return;
            if (station != null ? station.stationInfo?.YardID != MillYard : !PlayerNear(MillYard)) return;
            var src = StationController.GetStationByYardID(MillYard);
            var dst = StationController.GetStationByYardID(SteelDestYard);
            if (src?.logicStation == null || dst == null) return;
            foreach (var cargo in OpenSteelCargos(st).ToList())
                OfferSteel(cargo, src, dst, force: false);
        }

        private static string OfferSteel(CargoType cargo, StationController src, StationController dst, bool force)
        {
            string id = SteelJobId(cargo);
            if (ModJobs.Has(id)) return null;
            if (!force && RetryAt.TryGetValue(id, out var at) && Time.time < at) return null;
            RetryAt[id] = Time.time + 30f;
            if (!force && OffersCargoTo(src, cargo, SteelDestYard)) return null;
            string why = null;
            for (int n = UnitTrainPatch.MinCars; n >= SupplyCarsMin; n--)
                if ((why = ModJobs.Create(id, src, dst, null, cargo, n, (JobLicenses)0)) == null) break;
            Log.Info(why == null ? $"Supply Priority: added a {cargo} job at the Steel Mill for the Machine Factory."
                                 : $"Supply Priority couldn't add a {cargo} job at the Steel Mill: {why}. Trying again in 30 s.");
            return why;
        }

        // ---------------- test buttons ----------------

        /// <summary>Test: offer a Supply Priority job for whatever this chapter needs from the station you're at.</summary>
        public static string DevSupplyHere()
        {
            var st = State;
            if (st == null || !st.Started) return "Chapter 3 hasn't started.";
            // Station job zones overlap (HMB and HB), so take a feeder among every zone you're in, else the nearest one.
            var wanted = new HashSet<string>((StockpileOpen(st) ? OpenStockpileCargos(st).SelectMany(Feeders) : Enumerable.Empty<string>()).Concat(new[] { MillYard }));
            var here = (StationController.allStations ?? new List<StationController>())
                .Where(s => s?.stationInfo != null && PlayerNear(s.stationInfo.YardID))
                .OrderBy(s => wanted.Contains(s.stationInfo.YardID) ? 0 : 1)
                .ThenBy(s => PlayerManager.PlayerTransform != null ? (s.transform.position - PlayerManager.PlayerTransform.position).sqrMagnitude : 0f)
                .FirstOrDefault();
            if (here == null) return "Stand in a station's job area first.";
            string yard = here.stationInfo.YardID;
            if (!IronSpanLicenses.Owns(IronSpanLicenses.HeavyIndustry)) return "Supply Priority needs the Heavy Industry license.";
            var mill = StationController.GetStationByYardID(MillYard);
            var results = new List<string>();
            if (StockpileOpen(st))
                foreach (var cargo in OpenStockpileCargos(st).Where(c => Feeders(c).Contains(yard)).ToList())
                {
                    string id = SupplyPrefix(cargo) + yard;
                    ModJobs.Withdraw(id);
                    string why = null;
                    for (int n = UnitTrainPatch.MinCars; n >= SupplyCarsMin; n--)
                        if ((why = ModJobs.Create(id, here, mill, null, cargo, n, (JobLicenses)0)) == null) break;
                    var j = ModJobs.JobFor(id);
                    results.Add(why == null ? $"{cargo}: job {j?.ID}, {j?.tasks?.Count} task(s) to the Steel Mill" : $"{cargo}: {why}");
                }
            if (SteelOpen(st) && yard == MillYard)
                foreach (var cargo in OpenSteelCargos(st).ToList())
                {
                    ModJobs.Withdraw(SteelJobId(cargo));
                    var why = OfferSteel(cargo, here, StationController.GetStationByYardID(SteelDestYard), force: true);
                    var j = ModJobs.JobFor(SteelJobId(cargo));
                    results.Add(why == null ? $"{cargo}: job {j?.ID} to the Machine Factory" : $"{cargo}: {why}");
                }
            if (results.Count == 0)
                return StockpileOpen(st) ? $"{yard} isn't a feeder for a cargo still needed. Feeders: cryo oxygen [{string.Join(", ", Feeders(CargoType.CryoOxygen))}], scrap [{string.Join(", ", Feeders(CargoType.ScrapMetal))}]."
                     : SteelOpen(st) ? "Steel ships from the Steel Mill (SM); stand there." : "No Supply Priority cargo is open in this stage.";
            return "Offered: " + string.Join("; ", results) + ".";
        }

        public static string DevAddSteel(float slabs, float billets)
        {
            var st = State;
            if (st == null) return "Load a career first.";
            if (!SteelOpen(st)) return st.Complete ? "Chapter 3 is already complete." : "Steel shipping opens after the three torpedo runs.";
            AddSteel(st, slabs, billets, "the test button");
            return $"Added {slabs + billets:N0} t.";
        }

        public static string DevOfferHere()
        {
            var st = State;
            if (st == null || !st.Started) return "Chapter 3 hasn't started (Chapter 2 complete and Hot Metal owned).";
            var t = Tasks.FirstOrDefault(x => IsOpen(x, st) && !ModJobs.Has(x.Id) && PlayerNear(x.SourceYard));
            if (t == null) return "No open Chapter 3 task picks up at a station you're at (or its job is already on the board).";
            var why = TryOffer(t, force: true);
            return why == null ? $"Offered the '{t.Label}' job at {t.SourceYard}." : $"Could not offer '{t.Label}': {why}.";
        }

        public static string DevCompleteNext()
        {
            var st = State;
            if (st == null || !st.Started) return "Chapter 3 hasn't started (Chapter 2 complete and Hot Metal owned).";
            var t = Tasks.FirstOrDefault(x => IsOpen(x, st));
            if (t == null) return Charged(st) ? "The furnace is charged. Use the torpedo run test buttons." : "The brick is in. Haul oxygen and scrap, or use the add-100-t buttons.";
            ModJobs.Withdraw(t.Id);
            OnDelivered(t.Id, null);
            return $"Marked '{t.Label}' as delivered.";
        }

        public static string DevAddTonnes(float ox, float scrap)
        {
            var st = State;
            if (st == null) return "Load a career first.";
            if (!StockpileOpen(st)) return Charged(st) ? "The furnace is already charged." : "The furnace charge isn't open yet (deliver the brick first).";
            AddTonnes(st, ox, scrap, "the test button");
            return $"Added {ox + scrap:N0} t.";
        }

        /// <summary>Test: count the torpedo runs back to zero (keeps the charge and steel tonnes) so runs can be retested.</summary>
        public static string DevRedoRuns()
        {
            var st = State;
            if (st == null || !st.Started || st.Complete) return "Chapter 3 isn't in progress.";
            if (!Charged(st)) return "The furnace isn't charged yet.";
            foreach (var id in SteelJobIds()) if (!ModJobs.IsTaken(id)) ModJobs.Withdraw(id);
            for (int i = 1; i <= TorpedoRuns.RunsNeeded; i++) ModJobs.Withdraw(TorpedoRuns.RunPrefix + i, keepCars: true);
            st.RunsDone = 0; st.RunPhase = TorpedoRuns.PhaseEmpty; st.Spills = 0; st.CoolingLeft = 0f;
            foreach (var c in TorpedoRuns.ShuttleCars(st)) TorpedoRuns.EmptyCarPublic(c);
            WorkOrder3.RefreshAll();
            return "Torpedo runs set back to 0 of 3; run 1 is offered at the Steel Mill office shortly. Bring the six hoppers to the furnace spur.";
        }

        /// <summary>Test (Keith, 2027-01-01): mark Chapter 3 complete (brick, charge, torpedo runs and steel done).</summary>
        public static string DevSkip()
        {
            var st = State;
            if (st == null) return "Load a career first.";
            if (st.Complete) return "Chapter 3 is already complete.";
            foreach (var t in Tasks) ModJobs.Withdraw(t.Id);
            foreach (var id in SupplyJobIds()) ModJobs.Withdraw(id);
            foreach (var id in SteelJobIds()) ModJobs.Withdraw(id);
            for (int i = 1; i <= TorpedoRuns.RunsNeeded; i++) ModJobs.Withdraw(TorpedoRuns.RunPrefix + i);
            var shuttle = TorpedoRuns.ShuttleCars(st);
            foreach (var c in shuttle) c.preventDelete = false;
            if (shuttle.Count > 0) SingletonBehaviour<CarSpawner>.Instance.DeleteTrainCars(shuttle, forceInstantDestroy: true);
            st.ShuttleCars.Clear();
            st.Started = true;
            foreach (var t in Tasks) if (!st.TasksDone.Contains(t.Id)) st.TasksDone.Add(t.Id);
            st.OxygenTonnes = Math.Max(st.OxygenTonnes, OxygenTarget); st.ScrapTonnes = Math.Max(st.ScrapTonnes, ScrapTarget);
            st.RunsDone = Math.Max(st.RunsDone, TorpedoRuns.RunsNeeded);
            st.SlabTonnes = Math.Max(st.SlabTonnes, SlabTarget); st.BilletTonnes = Math.Max(st.BilletTonnes, BilletTarget);
            Log.Info("Chapter 3 skipped with the test button.");
            Complete(st);
            return "Chapter 3 marked complete (brick, charge, 3 torpedo runs and steel done).";
        }

        public static string DevReset()
        {
            var st = State;
            if (st == null) return "Load a career first.";
            foreach (var t in Tasks) ModJobs.Withdraw(t.Id);
            foreach (var id in SupplyJobIds()) ModJobs.Withdraw(id);
            foreach (var id in SteelJobIds()) ModJobs.Withdraw(id);
            for (int i = 1; i <= TorpedoRuns.RunsNeeded; i++) ModJobs.Withdraw(TorpedoRuns.RunPrefix + i);
            var shuttle = TorpedoRuns.ShuttleCars(st);
            if (shuttle.Count > 0) SingletonBehaviour<CarSpawner>.Instance.DeleteTrainCars(shuttle, forceInstantDestroy: true);
            MillSites.ClearAll();
            Guard.State.Chapter3 = new Chapter3State();
            RetryAt.Clear();
            if (Chapter2.IsComplete && IronSpanLicenses.Owns(IronSpanLicenses.HotMetal)) Start(printedWithLicense: false);
            WorkOrder3.RefreshAll();
            return "Chapter 3 reset to its start.";
        }

        public static string SpurStatus()
        {
            var yard = StationController.GetStationByYardID(MillYard)?.logicStation?.yard;
            var z1 = TrackById(FurnaceTrackId);
            var z2 = TrackById(ShopTrackId);
            bool inLists = yard != null && yard.GetAllYardTracks().Any(t => t == z1 || t == z2);
            return $"Furnace spur {FurnaceTrackId}: {(z1 == null ? "not found" : $"{z1.length:0} m")} · steel shop spur {ShopTrackId}: {(z2 == null ? "not found" : $"{z2.length:0} m")} · " +
                   (inLists ? "STILL in vanilla job lists" : "kept out of vanilla jobs");
        }
    }
}
