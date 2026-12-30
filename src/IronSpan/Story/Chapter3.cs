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
                        (printedWithLicense ? "" : " Press Print on Hot Metal at a Career Manager for your Work Order."), 25f);
        }

        // ---------------- state and order text ----------------

        public static bool IsOpen(HaulTask t, Chapter3State st) =>
            st != null && st.Started && !st.Complete && !st.TasksDone.Contains(t.Id);

        public static bool Relined(Chapter3State st) => st != null && st.TasksDone.Contains(Brick.Id);

        public static bool Charged(Chapter3State st) =>
            st != null && Relined(st) && st.OxygenTonnes >= OxygenTarget && st.ScrapTonnes >= ScrapTarget;

        private static bool StockpileOpen(Chapter3State st) => st != null && st.Started && !st.Complete && Relined(st) && !Charged(st);

        public static string StageName(Chapter3State st)
        {
            if (st == null || !st.Started) return "-";
            if (st.Complete) return "complete";
            if (!Relined(st)) return "1 of 4, reline the furnace";
            if (!Charged(st)) return "2 of 4, charge the furnace";
            return "3 of 4, torpedo runs (next build)";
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
            yield return $"{(Charged(st) ? "TO DO" : "LATER")}  Relight: 3 torpedo runs, furnace ({FurnaceTrackId}) to steel shop ({ShopTrackId})";
            yield return "LATER  First steel: slabs and billets to the Machine Factory (MF)";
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
                    if (st == null || !st.Started || st.Complete) continue;
                    foreach (var t in Tasks)
                        if (IsOpen(t, st) && !ModJobs.Has(t.Id) && PlayerNear(t.SourceYard)) TryOffer(t);
                    SupplyPriority(st, station: null);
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
                Notify.Show($"The refractory brick is at the Steel Mill and the furnace is relined. Next: charge it with {OxygenTarget:N0} t of cryo oxygen " +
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
                Notify.Show("The blast furnace is charged: the Steel Mill has its cryo oxygen and scrap metal. Next comes the relight with " +
                            "torpedo runs of molten iron from the furnace spur to the steel shop (coming in the next Iron Span build).", 15f);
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
            Notify.Show(msg, 10f);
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

        // ---------------- test buttons ----------------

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
            if (t == null) return Charged(st) ? "The furnace is charged. Torpedo runs come in the next build." : "The brick is in. Haul oxygen and scrap, or use the add-100-t buttons.";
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

        public static string DevReset()
        {
            var st = State;
            if (st == null) return "Load a career first.";
            foreach (var t in Tasks) ModJobs.Withdraw(t.Id);
            foreach (var id in SupplyJobIds()) ModJobs.Withdraw(id);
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
