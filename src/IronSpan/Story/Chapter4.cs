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
    /// <summary>
    /// Chapter 4, The Girder Line. Starts once Chapter 3 is complete and Oversize Load is owned.
    /// Round 1: Work Order 4, crane parts from the Harbor to the Machine Factory (repairs the gantry crane), then
    /// stockpiling argon, acetylene and tools at the Machine Factory. Round 2 adds the girder crane spur, girder
    /// loading, girder hauls to the Goods Factory under the oversize rules, and completion.
    /// </summary>
    internal static class Chapter4
    {
        public const string FactoryYard = "MF";
        public const string GirderDestYard = "GF";
        public const string LicenseName = "Oversize Load";
        public const int GirderLoadsNeeded = 2; // Keith (2027-01-01): two crane loads of 6, made up behind the caboose on the girder siding, then one 12-car haul

        /// <summary>One stockpile line: a group of cargo types counted together toward one target.</summary>
        public sealed class Stock
        {
            public string Key;
            public string Label;
            public CargoType[] Cargos;
            public float Target;
            public Func<Chapter4State, float> Get;
            public Action<Chapter4State, float> Add;
        }

        public static readonly Stock Argon = new Stock
        {
            Key = "argon", Label = "argon", Cargos = new[] { CargoType.Argon }, Target = 100f,
            Get = s => s.ArgonTonnes, Add = (s, t) => s.ArgonTonnes += t,
        };
        public static readonly Stock Acetylene = new Stock
        {
            Key = "acet", Label = "acetylene", Cargos = new[] { CargoType.Acetylene }, Target = 100f,
            Get = s => s.AcetyleneTonnes, Add = (s, t) => s.AcetyleneTonnes += t,
        };
        public static readonly Stock Tools = new Stock
        {
            Key = "tools", Label = "tools",
            Cargos = new[] { CargoType.ToolsIskar, CargoType.ToolsBrohm, CargoType.ToolsAAG, CargoType.ToolsNovae, CargoType.ToolsTraeg },
            Target = 60f, Get = s => s.ToolsTonnes, Add = (s, t) => s.ToolsTonnes += t,
        };
        public static readonly Stock[] Stocks = { Argon, Acetylene, Tools };

        public static readonly HaulTask CraneParts = new HaulTask
        {
            Id = "c4_crane", Label = "Crane parts", Stage = 1, SourceYard = "HB", DestYard = FactoryYard,
            Cars = 4, VanillaCargo = CargoType.CraneParts,
        };
        public static readonly HaulTask[] Tasks = { CraneParts };

        private static SaveGuard Guard => Main.SaveGuard;
        internal static Chapter4State State => Guard?.State?.Chapter4;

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
            GirderLine.OnSessionStart();
            LogFeeders();
            TrackSurvey.RunAfterLoad(); // test only
            var st = State;
            if (st != null && !st.Started && Chapter3.IsComplete && IronSpanLicenses.Owns(IronSpanLicenses.OversizeLoad))
                Start(printedWithLicense: false);
            WorkOrder4.RefreshAll();
        }

        public static void OnSessionEnd()
        {
            if (_licenses != null) _licenses.JobLicenseAcquired -= OnLicenseAcquired;
            _licenses = null;
            if (_tick != null && Runner.Exists) Runner.Instance.StopCoroutine(_tick);
            _tick = null;
            RetryAt.Clear();
            GirderLine.OnSessionEnd();
        }

        private static void OnLicenseAcquired(JobLicenseType_v2 license)
        {
            if (license != IronSpanLicenses.OversizeLoad.Type || State == null || State.Started || !Chapter3.IsComplete) return;
            Start(printedWithLicense: true);
        }

        private static void Start(bool printedWithLicense)
        {
            State.Started = true;
            Guard.State.Chapter = Math.Max(Guard.State.Chapter, 4);
            Log.Info("Chapter 4 (The Girder Line) started.");
            Notify.Show("Chapter 4: The Girder Line. The Machine Factory can roll and weld the bridge girders, but its 80-tonne gantry crane " +
                        "lost its hoist gearbox, and the factory can't make crane parts without a working crane. " +
                        "First, import crane parts from the Harbor (HB) to the Machine Factory (MF)." +
                        (printedWithLicense ? "" : " Press Print on Oversize Load at a Career Manager for your Work Order."), 30f);
        }

        // ---------------- state and order text ----------------

        public static bool IsOpen(HaulTask t, Chapter4State st) =>
            st != null && st.Started && !st.Complete && !st.TasksDone.Contains(t.Id);

        public static bool CraneRepaired(Chapter4State st) => st != null && st.TasksDone.Contains(CraneParts.Id);

        public static bool Stocked(Chapter4State st) => st != null && CraneRepaired(st) && Stocks.All(s => s.Get(st) >= s.Target);

        public static bool StockpileOpen(Chapter4State st) => st != null && st.Started && !st.Complete && CraneRepaired(st) && !Stocked(st);

        public static bool GirdersOpen(Chapter4State st) => st != null && st.Started && !st.Complete && Stocked(st);

        public static string StageName(Chapter4State st)
        {
            if (st == null || !st.Started) return "-";
            if (st.Complete) return "complete";
            if (!CraneRepaired(st)) return "1 of 3, repair the crane";
            if (!Stocked(st)) return "2 of 3, welding gases and tools";
            return "3 of 3, the girder line";
        }

        /// <summary>Stations that send any of these cargos to the Machine Factory; failing that, any station that ships one.</summary>
        public static List<string> Feeders(Stock s)
        {
            var all = StationController.allStations ?? new List<StationController>();
            var to = all.Where(st => st?.stationInfo != null && st.stationInfo.YardID != FactoryYard && st.proceduralJobsRuleset?.outputCargoGroups != null &&
                    st.proceduralJobsRuleset.outputCargoGroups.Any(g => g.cargoTypes != null && g.cargoTypes.Any(c => s.Cargos.Contains(c)) &&
                        g.stations != null && g.stations.Any(d => d?.stationInfo?.YardID == FactoryYard)))
                .Select(st => st.stationInfo.YardID).Distinct().ToList();
            if (to.Count > 0) return to;
            return all.Where(st => st?.stationInfo != null && st.stationInfo.YardID != FactoryYard && st.proceduralJobsRuleset?.outputCargoGroups != null &&
                    st.proceduralJobsRuleset.outputCargoGroups.Any(g => g.cargoTypes != null && g.cargoTypes.Any(c => s.Cargos.Contains(c))))
                .Select(st => st.stationInfo.YardID).Distinct().ToList();
        }

        /// <summary>The cargo of this group that a feeder ships (for Supply Priority jobs).</summary>
        private static CargoType CargoAt(Stock s, StationController src) =>
            src?.proceduralJobsRuleset?.outputCargoGroups?.SelectMany(g => g.cargoTypes ?? new List<CargoType>()).FirstOrDefault(c => s.Cargos.Contains(c)) ?? CargoType.None;

        private static string FeederText(Stock s)
        {
            var f = Feeders(s);
            return f.Count == 0 ? "any station" : string.Join(" or ", f.Select(y => $"{Chapter2.StationName(y)} ({y})"));
        }

        public static string StockpileLine(Chapter4State st)
        {
            if (!CraneRepaired(st)) return "LATER  Welding gases and tools: opens when the crane parts are delivered";
            string mark = Stocked(st) ? "DONE " : "TO DO";
            return $"{mark}  Welding gases and tools to the Machine Factory (MF): argon from {FeederText(Argon)}; acetylene from {FeederText(Acetylene)}; tools from {FeederText(Tools)}";
        }

        /// <summary>Keith (2027-01-02): the girder line as three Work Order lines: order A, order B, the haul.</summary>
        public static IEnumerable<string> GirderOrderLines(Chapter4State st)
        {
            bool open = Stocked(st);
            bool built = st?.Complete == true || GirderLine.HaulReady(st);
            foreach (var t in GirderLine.BuildTasks)
            {
                string mark = built || GirderLine.HandedIn(st, t) ? "DONE " : open ? "TO DO" : "LATER";
                string from = t == GirderLine.BuildTaskA ? "6 flatcars and the caboose from MF-D3P" : "6 flatcars from MF-D5P";
                string route = t == GirderLine.BuildTaskA ? $"load at the gantry crane ({IronSpan.World.CraneSite.TrackId}), deliver to the girder siding ({GirderLine.LoopTrackId})" : $"load at {IronSpan.World.CraneSite.TrackId}, deliver to {GirderLine.LoopTrackId}";
                yield return $"{mark}  Train build order {GirderLine.Letter(t)}: {from}; {route}{GirderLine.OrderStatus(st, t)}";
            }
            string hm = st?.Complete == true ? "DONE " : built ? "TO DO" : "LATER";
            yield return $"{hm}  Oversize haul: all {GirderLine.TotalFlats} flatcars and the caboose, {GirderLine.LoopTrackId} to the Goods Factory ({GirderLine.GirderDestTrack}){GirderLine.HaulStatus(st)}";
        }

        public static string TonnesLine(Stock s, Chapter4State st) =>
            CraneRepaired(st) ? $"{Math.Min(s.Get(st), s.Target):N0} of {s.Target:N0} t" : $"later ({s.Target:N0} t)";

        public static IEnumerable<string> OrderLines(Chapter4State st)
        {
            foreach (var t in Tasks)
            {
                bool done = st?.TasksDone?.Contains(t.Id) == true;
                yield return $"{(done ? "DONE " : st != null && IsOpen(t, st) ? "TO DO" : "LATER")}  {t.OrderLine()} (repairs the gantry crane)";
            }
            yield return StockpileLine(st);
            foreach (var l in GirderOrderLines(st)) yield return l;
        }

        private static void LogFeeders()
        {
            try
            {
                Log.Info("Chapter 4 feeders to MF: " + string.Join(", ", Stocks.Select(s => $"{s.Label} from [{string.Join(", ", Feeders(s))}]")) + ".");
                var hb = StationController.GetStationByYardID(CraneParts.SourceYard);
                bool ships = hb?.proceduralJobsRuleset?.outputCargoGroups?.Any(g => g.cargoTypes != null && g.cargoTypes.Contains(CargoType.CraneParts)) == true;
                Log.Info($"  task {CraneParts.Id}: {CraneParts.Cars} x CraneParts from {CraneParts.SourceYard}{(ships ? "" : " (station doesn't ship it in vanilla; Iron Span spawns the cars)")} to {FactoryYard}.");
            }
            catch (Exception e) { Log.Warn($"Listing Chapter 4 feeders failed: {e.Message}"); }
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
                    if (st != null && !st.Started && Chapter3.IsComplete && IronSpanLicenses.Owns(IronSpanLicenses.OversizeLoad))
                    {
                        Start(printedWithLicense: false);
                        WorkOrder4.RefreshAll();
                    }
                    GirderLine.Tick(st); // the crane stands from the start, out of service until repaired
                    if (st == null || !st.Started || st.Complete) continue;
                    foreach (var t in Tasks)
                        if (IsOpen(t, st) && !ModJobs.Has(t.Id) && PlayerNear(t.SourceYard)) TryOffer(t);
                    SupplyPriority(st, station: null);
                }
                catch (Exception e) { Log.Error("Chapter 4 tick failed.", e); }
            }
        }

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
            var why = ModJobs.Create(t.Id, StationController.GetStationByYardID(t.SourceYard), StationController.GetStationByYardID(t.DestYard),
                null, t.Cargo, t.Cars, IronSpanLicenses.OversizeLoad.Flag);
            if (why != null) Log.Warn($"Could not offer the '{t.Id}' job at {t.SourceYard}: {why}. Trying again in 30 s.");
            return why;
        }

        // ---------------- deliveries ----------------

        public static void OnDelivered(string taskId, List<Car> cars)
        {
            var st = State;
            if (taskId != null && taskId.StartsWith(GirderLine.TaskPrefix)) { GirderLine.OnDelivered(taskId, ModJobs.CompletingJob); WorkOrder4.RefreshAll(); return; }
            var t = Tasks.FirstOrDefault(x => x.Id == taskId);
            if (st == null || t == null || st.TasksDone.Contains(taskId)) return;
            st.TasksDone.Add(taskId);
            Log.Info($"Chapter 4 task '{taskId}' done.");
            if (t == CraneParts)
            {
                // The parts go into the crane: empty the flatcars.
                foreach (var car in cars ?? new List<Car>())
                    if (car != null && car.CurrentCargoTypeInCar == CargoType.CraneParts) car.UnloadCargo(car.LoadedCargoAmount, car.CurrentCargoTypeInCar);
                Notify.Progress(LicenseName, "The crane parts are at the Machine Factory and the gantry crane has its new hoist gearbox. " +
                    $"Next: stock the welding shop with {Argon.Target:N0} t of argon, {Acetylene.Target:N0} t of acetylene and {Tools.Target:N0} t of tools. " +
                    "Your Work Order lists the feeder stations; green pins mark them on your map.");
            }
            WorkOrder4.RefreshAll();
        }

        // ---------------- map pins ----------------

        public static IEnumerable<SiteMarkers.Pin> Pins()
        {
            var st = State;
            if (st == null || !st.Started || st.Complete) yield break;
            foreach (var yard in Tasks.Where(t => IsOpen(t, st)).Select(t => t.SourceYard).Distinct())
            {
                string y = yard;
                yield return new SiteMarkers.Pin("c4_" + y, () => StationController.GetStationByYardID(y)?.transform.position);
            }
            if (!StockpileOpen(st)) yield break;
            foreach (var yard in OpenStocks(st).SelectMany(Feeders).Distinct())
            {
                string y = yard;
                yield return new SiteMarkers.Pin("c4f_" + y, () => StationController.GetStationByYardID(y)?.transform.position, SiteMarkers.FeederColor);
            }
        }

        // ---------------- stage 2: welding gases and tools ----------------

        public static IEnumerable<Stock> OpenStocks(Chapter4State st)
        {
            if (!StockpileOpen(st)) yield break;
            foreach (var s in Stocks) if (s.Get(st) < s.Target) yield return s;
        }

        public static void OnJobCompleted(Job job)
        {
            var st = State;
            if (!StockpileOpen(st) || job == null) return;
            var got = new Dictionary<Stock, float>();
            foreach (var d in JobCargo.Transports(job))
            {
                if (d.destinationTrack?.ID?.yardId != FactoryYard || d.cargoTypePerCar == null) continue;
                foreach (var c in d.cargoTypePerCar)
                {
                    var s = Stocks.FirstOrDefault(x => x.Cargos.Contains(c));
                    if (s == null) continue;
                    float amount = d.cars != null && d.cars.Count > 0 ? d.totalCargoAmount / d.cars.Count : 1f;
                    float tonnes = c.ToV2().massPerUnit * amount / 1000f;
                    got[s] = (got.TryGetValue(s, out var v) ? v : 0f) + tonnes;
                }
            }
            if (got.Count > 0) AddTonnes(st, got, $"job {job.ID}");
        }

        private static void AddTonnes(Chapter4State st, Dictionary<Stock, float> got, string from)
        {
            var wasOpen = Stocks.Where(s => s.Get(st) < s.Target).ToList();
            foreach (var kv in got) kv.Key.Add(st, kv.Value);
            Log.Info($"Machine Factory welding stock from {from}: " + string.Join(", ", got.Select(kv => $"+{kv.Value:F0} t {kv.Key.Label}")) +
                     "; now " + string.Join(", ", Stocks.Select(s => $"{s.Get(st):F0} t {s.Label}")) + ".");
            if (Stocked(st))
            {
                foreach (var id in SupplyJobIds()) if (!ModJobs.IsTaken(id)) ModJobs.Withdraw(id);
                Notify.Progress(LicenseName, "The Machine Factory has its welding gases and tools, and the repaired crane is ready. " +
                    $"Next: the girder line. A train build job is waiting at the Machine Factory office: load twelve flatcars of girders at the crane and make up the girder train on the girder siding ({GirderLine.LoopTrackId}) behind the caboose, then haul all {GirderLine.TotalFlats} to the Goods Factory (GF) under the oversize rules.");
                st.BuildNoticeShown = true;
                WorkOrder4.RefreshAll();
                return;
            }
            var parts = got.Select(kv => $"{kv.Value:N0} t of {kv.Key.Label} ({Math.Min(kv.Key.Get(st), kv.Key.Target):N0} of {kv.Key.Target:N0} t)");
            string msg = "Welding shop at the Machine Factory: " + string.Join(" and ", parts) + ".";
            var met = wasOpen.Where(s => s.Get(st) >= s.Target).ToList();
            if (met.Count > 0)
                msg += $" The {string.Join(" and ", met.Select(s => s.Label))} target{(met.Count > 1 ? "s are" : " is")} met; still needed: {string.Join(", ", OpenStocks(st).Select(s => s.Label))}.";
            Notify.Progress(LicenseName, msg);
            if (met.Count > 0)
                foreach (var s in met)
                    foreach (var y in Feeders(s)) if (!ModJobs.IsTaken(SupplyId(s, y))) ModJobs.Withdraw(SupplyId(s, y));
            WorkOrder4.RefreshAll();
        }

        // Supply Priority (Heavy Industry): each feeder offers at least one job for a cargo still needed.
        private const int SupplyCarsMin = 6;
        private static string SupplyId(Stock s, string yard) => "sp4_" + s.Key + "_" + yard;
        private static IEnumerable<string> SupplyJobIds() => Stocks.SelectMany(s => Feeders(s).Select(y => SupplyId(s, y))).ToList();

        private static void SupplyPriority(Chapter4State st, StationController station)
        {
            if (!StockpileOpen(st) || !IronSpanLicenses.Owns(IronSpanLicenses.HeavyIndustry)) return;
            var mf = StationController.GetStationByYardID(FactoryYard);
            if (mf == null) return;
            foreach (var s in OpenStocks(st).ToList())
                foreach (var yard in Feeders(s))
                {
                    if (station != null ? station.stationInfo?.YardID != yard : !PlayerNear(yard)) continue;
                    OfferSupply(s, yard, mf, force: false);
                }
        }

        private static string OfferSupply(Stock s, string yard, StationController mf, bool force)
        {
            string id = SupplyId(s, yard);
            if (ModJobs.Has(id)) return null;
            if (!force && RetryAt.TryGetValue(id, out var at) && Time.time < at) return null;
            RetryAt[id] = Time.time + 30f;
            var src = StationController.GetStationByYardID(yard);
            if (src?.logicStation == null) return "station not found";
            if (!force && OffersCargoTo(src, s, FactoryYard)) return null;
            var cargo = CargoAt(s, src);
            if (cargo == CargoType.None) cargo = s.Cargos[0];
            string why = null;
            for (int n = UnitTrainPatch.MinCars; n >= SupplyCarsMin; n--)
                if ((why = ModJobs.Create(id, src, mf, null, cargo, n, (JobLicenses)0)) == null) break;
            Log.Info(why == null ? $"Supply Priority: added a {cargo} job at {yard} for the Machine Factory."
                                 : $"Supply Priority couldn't add a {cargo} job at {yard}: {why}. Trying again in 30 s.");
            return why;
        }

        private static bool OffersCargoTo(StationController src, Stock s, string destYard) =>
            src.logicStation.availableJobs.Any(j => JobCargo.Transports(j).Any(d =>
                d.destinationTrack?.ID?.yardId == destYard && d.cargoTypePerCar != null && d.cargoTypePerCar.Any(c => s.Cargos.Contains(c))));

        // ---------------- test buttons ----------------

        public static string DevSupplyHere()
        {
            var st = State;
            if (st == null || !st.Started) return "Chapter 4 hasn't started.";
            if (!StockpileOpen(st)) return "The welding gases and tools stage isn't open.";
            if (!IronSpanLicenses.Owns(IronSpanLicenses.HeavyIndustry)) return "Supply Priority needs the Heavy Industry license.";
            // Station job zones overlap (HMB and HB), so take a feeder among every zone you're in, else the nearest one.
            var wanted = new HashSet<string>(OpenStocks(st).SelectMany(Feeders));
            var here = (StationController.allStations ?? new List<StationController>())
                .Where(s => s?.stationInfo != null && PlayerNear(s.stationInfo.YardID))
                .OrderBy(s => wanted.Contains(s.stationInfo.YardID) ? 0 : 1)
                .ThenBy(s => PlayerManager.PlayerTransform != null ? (s.transform.position - PlayerManager.PlayerTransform.position).sqrMagnitude : 0f)
                .FirstOrDefault();
            if (here == null) return "Stand in a station's job area first.";
            string yard = here.stationInfo.YardID;
            var mf = StationController.GetStationByYardID(FactoryYard);
            var results = new List<string>();
            foreach (var s in OpenStocks(st).Where(s => Feeders(s).Contains(yard)).ToList())
            {
                ModJobs.Withdraw(SupplyId(s, yard));
                var why = OfferSupply(s, yard, mf, force: true);
                var j = ModJobs.JobFor(SupplyId(s, yard));
                results.Add(why == null ? $"{s.Label}: job {j?.ID} to the Machine Factory" : $"{s.Label}: {why}");
            }
            if (results.Count == 0)
                return $"{yard} isn't a feeder for a cargo still needed. Feeders: " + string.Join("; ", OpenStocks(st).Select(s => $"{s.Label} [{string.Join(", ", Feeders(s))}]")) + ".";
            return "Offered: " + string.Join("; ", results) + ".";
        }

        public static string DevOfferHere()
        {
            var st = State;
            if (st == null || !st.Started) return "Chapter 4 hasn't started (Chapter 3 complete and Oversize Load owned).";
            var t = Tasks.FirstOrDefault(x => IsOpen(x, st) && !ModJobs.Has(x.Id) && PlayerNear(x.SourceYard));
            if (t == null) return "No open Chapter 4 task picks up at a station you're at (or its job is already on the board).";
            var why = TryOffer(t, force: true);
            return why == null ? $"Offered the '{t.Label}' job at {t.SourceYard}." : $"Could not offer '{t.Label}': {why}.";
        }

        public static string DevCompleteNext()
        {
            var st = State;
            if (st == null || !st.Started) return "Chapter 4 hasn't started (Chapter 3 complete and Oversize Load owned).";
            var t = Tasks.FirstOrDefault(x => IsOpen(x, st));
            if (t == null) return Stocked(st) ? "The welding shop is stocked: use the girder buttons below." : "The crane is repaired. Haul gases and tools, or use the add-100-t buttons.";
            ModJobs.Withdraw(t.Id);
            OnDelivered(t.Id, null);
            return $"Marked '{t.Label}' as delivered.";
        }

        public static string DevAddTonnes(Stock s, float tonnes)
        {
            var st = State;
            if (st == null) return "Load a career first.";
            if (!StockpileOpen(st)) return Stocked(st) ? "The welding shop is already stocked." : "The welding stock isn't open yet (deliver the crane parts first).";
            AddTonnes(st, new Dictionary<Stock, float> { { s, tonnes } }, "the test button");
            return $"Added {tonnes:N0} t of {s.Label}.";
        }

        public static string DevReset()
        {
            var st = State;
            if (st == null) return "Load a career first.";
            foreach (var t in Tasks) ModJobs.Withdraw(t.Id);
            foreach (var id in SupplyJobIds()) ModJobs.Withdraw(id);
            for (int n = 1; n <= GirderLoadsNeeded; n++) ModJobs.Withdraw(GirderLine.TaskPrefix + n, keepCars: true);
            ModJobs.Withdraw(GirderLine.BuildTask, keepCars: true);
            foreach (var t in GirderLine.BuildTasks) ModJobs.Withdraw(t, keepCars: true);
            GirderLine.DeleteSet();
            Guard.State.Chapter4 = new Chapter4State();
            RetryAt.Clear();
            if (Chapter3.IsComplete && IronSpanLicenses.Owns(IronSpanLicenses.OversizeLoad)) Start(printedWithLicense: false);
            WorkOrder4.RefreshAll();
            return "Chapter 4 reset to its start.";
        }
    
        public static void RefreshOrders() => WorkOrder4.RefreshAll();

        /// <summary>The girder haul is at the Goods Factory: Chapter 4 is complete.</summary>
        public static void OnGirdersDone(string pay)
        {
            var st = State;
            if (st == null || st.Complete) return;
            st.Complete = true;
            Log.Info("Chapter 4 (The Girder Line) complete.");
            Notify.Progress(LicenseName, $"The girder train is at the Goods Factory ({pay}). All {GirderLine.TotalFlats} flatcars of bridge girders are delivered: " +
                "Chapter 4, The Girder Line, is complete. The girders wait at the Goods Factory for their protective coating. " +
                "A new license is on sale at the Career Manager: Logistics Coordinator.", 30f);
            WorkOrder4.RefreshAll();
        }
    }
}
