using System;
using System.Collections.Generic;
using System.Linq;
using DV;
using DV.Logic.Job;
using DV.ThingTypes;
using DV.ThingTypes.TransitionHelpers;
using DV.Utils;
using IronSpan.Core;
using IronSpan.Save;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace IronSpan.Story
{
    /// <summary>
    /// Jobs that Iron Span creates for its story tasks. They are ordinary vanilla haul jobs (same booklets,
    /// validation and pay) built the way the station job generator builds them, with freshly spawned cars.
    ///
    /// Save handling: when the game saves, each of our job chains is taken out of the vanilla job list and
    /// kept, exactly as vanilla wrote it, in the ironSpan key. On load we hand it back to the game's own
    /// chain loader. So a save made with Iron Span holds none of our jobs in its vanilla data: removing the
    /// mod leaves only their (empty) cars, which the game clears away as unused.
    /// </summary>
    internal static class ModJobs
    {
        private static readonly Dictionary<string, JobChainController> Live = new Dictionary<string, JobChainController>();

        /// <summary>Called with the task id when a job's cars reach their destination and the job is completed.</summary>
        public static Action<string, List<Car>> Delivered;

        /// <summary>The job being handed in while <see cref="Delivered"/> runs.</summary>
        public static Job CompletingJob { get; private set; }

        public static IEnumerable<string> LiveTaskIds => Live.Where(kv => IsAlive(kv.Value)).Select(kv => kv.Key);

        private static bool IsAlive(JobChainController c) =>
            c != null && c.jobChainGO != null && c.currentJobInChain != null &&
            (c.currentJobInChain.State == JobState.Available || c.currentJobInChain.State == JobState.InProgress);

        public static bool Has(string taskId) => Live.TryGetValue(taskId, out var c) && IsAlive(c);

        /// <summary>True when the player has taken this job (it is in progress).</summary>
        /// <summary>Keith (2026-12-30): every Iron Span job pays double the vanilla rate.</summary>
        public const float PayMultiplier = 2f;

        public static bool IsTaken(string taskId) => JobFor(taskId)?.State == JobState.InProgress;

        public static Job JobFor(string taskId) => Has(taskId) ? Live[taskId].currentJobInChain : null;

        public static string TaskFor(Job job) => job == null ? null : Live.FirstOrDefault(kv => kv.Value?.currentJobInChain == job).Key;

        public static string TaskForId(string jobId)
        {
            if (jobId == null) return null;
            var t = Live.FirstOrDefault(kv => kv.Value?.currentJobInChain?.ID == jobId).Key;
            return t ?? (Restoring.TryGetValue(jobId, out var r) ? r : null);
        }

        /// <summary>
        /// Job id -> task id while a saved job is being loaded. The game draws a taken job's booklet inside LoadJobChain,
        /// before the mod knows the job (bug, Keith 2 Jan: order A's booklet came back with the game's own pages after a reload).
        /// </summary>
        private static readonly Dictionary<string, string> Restoring = new Dictionary<string, string>();
        /// <summary>For a paper preview: treat this job id as the task's job while its papers are drawn.</summary>
        public static void MarkPreview(string jobId, string taskId) { if (taskId == null) Restoring.Remove(jobId); else Restoring[jobId] = taskId; }

        /// <summary>Supply Priority task ids: sp_ (Chapter 2), sp3_ (Chapter 3), sp4_ (Chapter 4) and later spN_.</summary>
        public static bool IsSupplyPriority(string taskId) =>
            taskId != null && taskId.StartsWith("sp") && taskId.Length > 3 && (taskId[2] == '_' || (char.IsDigit(taskId[2]) && taskId[3] == '_'));

        /// <summary>Car ids of Iron Span jobs that expired or were abandoned this session (for diagnostics).</summary>
        private static readonly HashSet<string> GoneCarIds = new HashSet<string>();

        public static bool IsModJobCar(Car car) =>
            car != null && (GoneCarIds.Contains(car.ID) || Live.Values.Any(c => c?.carsForJobChain != null && c.carsForJobChain.Contains(car)));

        public static bool IsOurJob(Job job) => job != null && Live.Values.Any(c => c?.currentJobInChain == job);

        // ---------------- creating ----------------

        /// <summary>
        /// Spawns <paramref name="carCount"/> loaded cars on a free outbound track at <paramref name="src"/> and
        /// offers a haul job to <paramref name="destTrack"/> (or a free inbound track at <paramref name="dst"/>).
        /// Returns null on success, otherwise why it couldn't.
        /// </summary>

        private static readonly List<string> Preferred = new List<string> { "SM-B6O", "SM-B8S", "SM-A7L" };
        private const float GapEndMargin = 8f, GapCarMargin = 4f;

        /// <summary>Spawns the cars in the first gap on <paramref name="track"/> long enough for them (clear of its ends
        /// and of the cars already there), or returns null.</summary>
        private static List<TrainCar> SpawnInGap(Track track, List<TrainCarLivery> liveries, float length)
        {
            var rail = track?.RailTrack();
            var ps = rail?.GetKinkedPointSet();
            if (ps?.points == null || ps.points.Length < 2) return null;
            double span = ps.span;
            var used = new List<(double a, double b)>();
            foreach (var c in SingletonBehaviour<CarSpawner>.Instance.AllCars)
            {
                if (c == null || c.logicCar == null) continue;
                if (c.logicCar.CurrentTrack != track && c.logicCar.FrontBogieTrack != track && c.logicCar.RearBogieTrack != track) continue;
                double s = NearestSpan(ps, c.transform.position - IronSpan.Story.SiteMarkers.CurrentMove());
                double half = c.Bounds.size.z / 2.0;
                used.Add((s - half - GapCarMargin, s + half + GapCarMargin));
            }
            used.Sort((x, y) => x.a.CompareTo(y.a));
            double from = GapEndMargin;
            foreach (var (a, b) in used.Concat(new[] { (span - GapEndMargin, double.MaxValue) }))
            {
                if (a - from >= length)
                {
                    double start = from + (a - from - length) / 2.0;
                    var cars = SingletonBehaviour<CarSpawner>.Instance.SpawnCarTypesOnTrackStrict(liveries, rail, preventAutoCoupleOnLastcars: true,
                        applyHandbrakeOnLastCars: true, startSpan: start, randomCarOrientation: true);
                    if (cars != null && cars.Count == liveries.Count)
                    {
                        Log.Info($"Placed {cars.Count} cars in a {a - from:F0} m gap on {track.ID.FullDisplayID} (from {start:F0} m of {span:F0} m; reserved there {YardTracksOrganizer.Instance.GetReservedSpace(track):F0} m).");
                        return cars;
                    }
                    if (cars != null) SingletonBehaviour<CarSpawner>.Instance.DeleteTrainCars(cars, forceInstantDestroy: true);
                }
                from = Math.Max(from, b);
            }
            return null;
        }

        private static double NearestSpan(DV.PointSet.EquiPointSet ps, Vector3 p)
        {
            double best = double.MaxValue, at = 0;
            foreach (var pt in ps.points)
            {
                double d = ((Vector3)pt.position - p).sqrMagnitude;
                if (d < best) { best = d; at = pt.span; }
            }
            return at;
        }

        public static string Create(string taskId, StationController src, StationController dst, Track destTrack,
            CargoType cargo, int carCount, JobLicenses extraLicenses)
        {
            if (Has(taskId)) return null;
            if (src == null || dst == null) return "station not found";
            var cargoV2 = cargo.ToV2();
            var carType = Globals.G.Types.CargoToLoadableCarTypes.TryGetValue(cargoV2, out var types)
                ? types.FirstOrDefault(t => t.liveries != null && t.liveries.Count > 0) : null;
            if (carType == null) return $"no car type can carry {cargoV2?.id}";
            var liveries = Enumerable.Repeat(carType.liveries[0], carCount).ToList();

            var spawner = SingletonBehaviour<CarSpawner>.Instance;
            var yto = YardTracksOrganizer.Instance;
            float length = spawner.GetTotalCarLiveriesLength(liveries, includeSeparationBetweenCars: true);

            // Pick the destination before spawning anything, so a train that can't be delivered is never made.
            var dstYard = dst.logicStation.yard;
            destTrack = destTrack
                ?? PickTrack(yto, dstYard.TransferInTracks, length, onlyEmpty: false)
                ?? PickTrack(yto, dstYard.StorageTracks, length, onlyEmpty: false)
                ?? PickTrack(yto, dstYard.TransferOutTracks, length, onlyEmpty: false); // long trains (e.g. SM-B4O/B6O)
            if (destTrack == null) return $"no track with room for {carCount} cars at {dst.stationInfo.YardID}";

            var yard = src.logicStation.yard;
            var startTrack = PickTrack(yto, yard.TransferOutTracks, length) ?? PickTrack(yto, yard.StorageTracks, length)
                ?? PickTrack(yto, yard.TransferInTracks, length) // a busy yard (e.g. SM) may have every outbound track taken
                ?? PickTrack(yto, yard.WarehouseMachines?.Select(m => m.WarehouseTrack).Where(t => t != null).Distinct().ToList(), length); // loading tracks
            List<TrainCar> gapCars = null;
            if (startTrack == null)
            {
                // Every track has cars on it: put the train in a long enough gap on a partly used track (Keith, 2026-12-30:
                // at SM, B6O and B8S have room for 6 cars and A7L for 10 to 17).
                var tracks = yard.TransferOutTracks.Concat(yard.StorageTracks)
                    .Concat(yard.WarehouseMachines?.Select(m => m.WarehouseTrack).Where(t => t != null) ?? Enumerable.Empty<Track>())
                    .Concat(yard.TransferInTracks).Distinct()
                    // Keith (2026-12-30): never take a vanilla job's reservation away; prefer tracks whose room isn't
                    // reserved (free space after reservations still fits the train), then the least reserved. Our cars
                    // then count as occupying the track, so vanilla jobs leave that room alone.
                    .OrderBy(t => yto.GetFreeSpaceOnTrack(t) >= length ? 0 : 1)
                    .ThenBy(t => Preferred.IndexOf(t.ID.FullDisplayID) is int i && i >= 0 ? i : 99)
                    .ThenBy(t => yto.GetReservedSpace(t)).ToList();
                foreach (var t in tracks)
                {
                    gapCars = SpawnInGap(t, liveries, length);
                    if (gapCars != null) { startTrack = t; break; }
                }
            }
            if (startTrack == null) return $"no free track for {carCount} cars at {src.stationInfo.YardID}";

            var rail = startTrack.RailTrack();
            var trainCars = gapCars ?? spawner.SpawnCarTypesOnTrackRandomOrientation(liveries, rail, preventAutoCoupleOnLastCars: true, applyHandbrakeOnLastCars: true);
            if (trainCars == null || trainCars.Count == 0) return $"cars could not be placed on {startTrack.ID?.FullDisplayID}";
            var why = Offer(taskId, src, dst, startTrack, destTrack, trainCars, cargo, extraLicenses, forceCargo: true, wageScale: 1f);
            if (why != null) spawner.DeleteTrainCars(trainCars, forceInstantDestroy: true);
            return why;
        }

        /// <summary>
        /// Offers a haul job at <paramref name="src"/> for cars that already exist (e.g. a kept shuttle set). The
        /// cars keep whatever they carry; the job names <paramref name="cargo"/> and pays for it.
        /// </summary>
        public static string CreateForCars(string taskId, StationController src, Track startTrack, Track destTrack,
            List<TrainCar> trainCars, CargoType cargo, JobLicenses extraLicenses, float wageScale = 1f, bool emptyHaul = false, int payCars = 0, float payShare = 1f)
        {
            if (Has(taskId)) return null;
            if (src == null || startTrack == null || destTrack == null) return "station or track not found";
            if (trainCars == null || trainCars.Count == 0 || trainCars.Any(c => c == null)) return "cars missing";
            return Offer(taskId, src, src, startTrack, destTrack, trainCars, cargo, extraLicenses, forceCargo: false, wageScale: wageScale, emptyHaul: emptyHaul, payCars: payCars, payShare: payShare);
        }

        /// <summary>Like CreateForCars, but delivered to another station; the destination track is picked there if not given.</summary>
        public static string CreateForCarsTo(string taskId, StationController src, StationController dst, Track startTrack, Track destTrack,
            List<TrainCar> trainCars, CargoType cargo, JobLicenses extraLicenses, float wageScale = 1f)
        {
            if (Has(taskId)) return null;
            if (src == null || dst == null || startTrack == null) return "station or track not found";
            if (trainCars == null || trainCars.Count == 0 || trainCars.Any(c => c == null)) return "cars missing";
            if (destTrack == null)
            {
                var yto = YardTracksOrganizer.Instance;
                float length = SingletonBehaviour<CarSpawner>.Instance.GetTotalCarLiveriesLength(trainCars.Select(c => c.carLivery).ToList(), includeSeparationBetweenCars: true);
                var y = dst.logicStation.yard;
                destTrack = PickTrack(yto, y.TransferInTracks, length, onlyEmpty: false) ?? PickTrack(yto, y.StorageTracks, length, onlyEmpty: false)
                    ?? PickTrack(yto, y.TransferOutTracks, length, onlyEmpty: false);
                if (destTrack == null) return $"no track with room for {trainCars.Count} cars at {dst.stationInfo.YardID}";
            }
            return Offer(taskId, src, dst, startTrack, destTrack, trainCars, cargo, extraLicenses, forceCargo: false, wageScale: wageScale);
        }

        private static string Offer(string taskId, StationController src, StationController dst, Track startTrack, Track destTrack,
            List<TrainCar> trainCars, CargoType cargo, JobLicenses extraLicenses, bool forceCargo, float wageScale, bool emptyHaul = false, int payCars = 0, float payShare = 1f)
        {
            var cars = TrainCar.ExtractLogicCars(trainCars);
            int carCount = cars.Count;
            var livery = trainCars[0].carLivery;

            var go = new GameObject($"ChainJob[Transport]: {src.stationInfo.YardID} - {dst.stationInfo.YardID} (Iron Span {taskId})");
            go.transform.SetParent(src.transform);
            var chain = new JobChainController(go) { carsForJobChain = cars };

            var lm = SingletonBehaviour<LicenseManager>.Instance;
            var licenses = new HashSet<JobLicenseType_v2>(lm.GetRequiredLicensesForCargoTypes(new[] { cargo }));
            licenses.UnionWith(lm.GetRequiredLicensesForJobType(emptyHaul ? JobType.EmptyHaul : JobType.Transport));
            var forLength = lm.GetRequiredLicenseForNumberOfTransportedCars(carCount);
            if (forLength != null) licenses.Add(forLength);
            var flags = JobLicenseType_v2.ListToFlags(licenses) | extraLicenses;

            float distance = src == dst ? 1000f : JobPaymentCalculator.GetDistanceBetweenStations(src, dst);
            var pay = new PaymentCalculationData(
                new Dictionary<TrainCarLivery, int> { [livery] = payCars > 0 ? payCars : carCount },
                new Dictionary<CargoType, int> { [cargo] = payCars > 0 ? payCars : carCount });
            // payCars/payShare: a share of a larger job's pay (Keith, 2027-01-02: orders A and B split the old 12-car pay evenly).
            float wage = Mathf.Round(JobPaymentCalculator.CalculateJobPayment(JobType.Transport, distance, pay) * wageScale * PayMultiplier * payShare);
            float bonusTime = JobPaymentCalculator.CalculateHaulBonusTimeLimit(distance);

            StaticJobDefinition def;
            if (emptyHaul)
            {
                // The cars start empty (the game won't make a transport job for empty cars); the cargo is
                // loaded during the job, and the job only checks that the cars reach the destination.
                var eh = go.AddComponent<StaticEmptyHaulJobDefinition>();
                eh.PopulateBaseJobDefinition(src.logicStation, bonusTime, wage, new StationsChainData(src.stationInfo.YardID, dst.stationInfo.YardID), flags);
                eh.startingTrack = startTrack;
                eh.destinationTrack = destTrack;
                eh.carsToTransport = cars;
                def = eh;
            }
            else
            {
                var tr = go.AddComponent<StaticTransportJobDefinition>();
                tr.PopulateBaseJobDefinition(src.logicStation, bonusTime, wage, new StationsChainData(src.stationInfo.YardID, dst.stationInfo.YardID), flags);
                tr.startingTrack = startTrack;
                tr.destinationTrack = destTrack;
                tr.carsToTransport = cars;
                tr.transportedCargoPerCar = Enumerable.Repeat(cargo, carCount).ToList();
                tr.cargoAmountPerCar = Enumerable.Repeat(1f, carCount).ToList();
                tr.forceCorrectCargoStateOnCars = forceCargo;
                def = tr;
            }

            try
            {
                chain.AddJobDefinitionToChain(def);
                chain.FinalizeSetupAndGenerateFirstJob();
            }
            catch (Exception e)
            {
                Log.Warn($"The game threw while creating the job for '{taskId}': {e}");
                // The job may already be on the station board when the game throws (it did for the caboose, v0.7.4-0.7.6):
                // take it off again, or every retry leaves another copy on the table.
                var made = def.job ?? chain.currentJobInChain;
                if (made != null) RemoveJob(made);
                DropFromStations(chain);
                try { chain.DestroyChain(); } catch { }
                return "the game refused the job: " + e.Message;
            }
            Track(taskId, chain);
            Log.Info($"Created job {chain.currentJobInChain?.ID} for task '{taskId}': {carCount} x {cargo.ToV2()?.id} " +
                     $"{startTrack.ID?.FullDisplayID} -> {destTrack.ID?.FullDisplayID}, pay {wage:0}.");
            return null;
        }

        private static Track PickTrack(YardTracksOrganizer yto, List<Track> tracks, float length, bool onlyEmpty = true)
        {
            if (tracks == null || tracks.Count == 0) return null;
            var list = onlyEmpty ? yto.FilterOutOccupiedTracks(tracks) : tracks;
            list = yto.FilterOutTracksWithoutRequiredFreeSpace(list, length);
            return list.OrderByDescending(t => yto.GetFreeSpaceOnTrack(t)).FirstOrDefault();
        }

        /// <summary>
        /// Takes a chain out of every station's chain list. A destroyed chain left in that list makes the game's job save
        /// throw ("Uninitialized chain controller!"), and then the WHOLE save fails, Iron Span's data included (v0.7.4-0.7.6).
        /// </summary>
        public static void DropFromStations(JobChainController chain)
        {
            if (chain == null) return;
            foreach (var s in StationController.allStations ?? new List<StationController>())
            {
                try { if (s?.ProceduralJobsController?.GetCurrentJobChains()?.Contains(chain) == true) s.ProceduralJobsController.RemoveJobChainController(chain); }
                catch (Exception e) { Log.Warn($"Dropping a job chain from {s?.stationInfo?.YardID}: {e.Message}"); }
            }
        }

        /// <summary>Removes destroyed chains from every station's list, so the game can save. Returns how many.</summary>
        public static int PurgeDeadChains()
        {
            int n = 0;
            foreach (var s in StationController.allStations ?? new List<StationController>())
            {
                var list = s?.ProceduralJobsController?.GetCurrentJobChains();
                if (list == null) continue;
                foreach (var c in list.Where(c => c == null || c.jobChainGO == null).ToList())
                {
                    try { if (c != null) s.ProceduralJobsController.RemoveJobChainController(c); else list.Remove(c); n++; }
                    catch (Exception e) { Log.Warn($"Purging a dead job chain at {s.stationInfo?.YardID}: {e.Message}"); }
                }
            }
            if (n > 0) Log.Warn($"Removed {n} destroyed job chain(s) from station lists (they would make every save fail).");
            return n;
        }

        /// <summary>Takes one job off the board: its booklet, the station list, then expires it. Never throws.</summary>
        public static void RemoveJob(Job job)
        {
            if (job == null) return;
            try
            {
                foreach (var overview in UnityEngine.Object.FindObjectsOfType<JobOverview>())
                    if (overview != null && overview.job == job) overview.DestroyJobOverview();
                foreach (var s in StationController.allStations ?? new List<StationController>())
                    s?.logicStation?.availableJobs?.Remove(job);
            }
            catch (Exception e) { Log.Warn($"Removing job {job.ID} from the board: {e.Message}"); }
            try { if (job.State == JobState.Available) job.ExpireJob(); }
            catch (Exception e) { Log.Warn($"Expiring job {job.ID}: {e.Message}"); }
        }

        /// <summary>
        /// Jobs on a station's board that hold any of these cars but that no live mod chain owns (left behind by a failed
        /// offer, or loaded from such a save). Removes them and returns how many.
        /// </summary>
        public static int RemoveOrphanJobs(string yardId, HashSet<string> carGuids)
        {
            var st = StationController.GetStationByYardID(yardId);
            var jobs = st?.logicStation?.availableJobs;
            if (jobs == null || carGuids == null || carGuids.Count == 0) return 0;
            var owned = new HashSet<Job>(Live.Values.Where(IsAlive).Select(c => c.currentJobInChain));
            var orphans = jobs.Where(j => j != null && !owned.Contains(j) && j.tasks != null &&
                                          j.tasks.Any(t => t?.GetTaskData()?.cars?.Any(c => c != null && carGuids.Contains(c.carGuid)) == true)).ToList();
            foreach (var j in orphans) { Log.Info($"Removing orphan job {j.ID} (holds Iron Span cars, no mod chain)."); RemoveJob(j); }
            return orphans.Count;
        }

        /// <summary>The chain the mod holds for a task, alive or not (for diagnostics).</summary>
        public static JobChainController ChainFor(string taskId) => Live.TryGetValue(taskId, out var c) ? c : null;

        /// <summary>Why a held chain no longer counts as alive.</summary>
        public static string Describe(JobChainController c) =>
            c == null ? "none" : $"chain GO {(c.jobChainGO != null ? "ok" : "gone")}, job {c.currentJobInChain?.ID ?? "none"} state {c.currentJobInChain?.State.ToString() ?? "-"}";

        /// <summary>Every live job chain in any station (on the board or taken) that holds any of these cars.</summary>
        public static List<JobChainController> ChainsWithCars(HashSet<string> carGuids)
        {
            var list = new List<JobChainController>();
            if (carGuids == null || carGuids.Count == 0) return list;
            foreach (var s in StationController.allStations ?? new List<StationController>())
            {
                var chains = s?.ProceduralJobsController?.GetCurrentJobChains();
                if (chains == null) continue;
                foreach (var c in chains)
                    if (IsAlive(c) && !list.Contains(c) && c.carsForJobChain != null && c.carsForJobChain.Any(car => car != null && carGuids.Contains(car.carGuid)))
                        list.Add(c);
            }
            foreach (var c in Live.Values) // chains the mod holds even if no station lists them
                if (IsAlive(c) && !list.Contains(c) && c.carsForJobChain != null && c.carsForJobChain.Any(car => car != null && carGuids.Contains(car.carGuid)))
                    list.Add(c);
            return list;
        }

        /// <summary>Takes a live chain back under a task (it had dropped out of the mod's list).</summary>
        public static void Adopt(string taskId, JobChainController chain) => Track(taskId, chain);

        /// <summary>Removes a stray chain that isn't the task's own: off the board if available, abandoned if taken. Cars are kept.</summary>
        public static void WithdrawStray(JobChainController chain)
        {
            if (chain == null || Live.Values.Contains(chain) || !IsAlive(chain)) return;
            var job = chain.currentJobInChain;
            try
            {
                if (job != null && job.State == JobState.InProgress) SingletonBehaviour<JobsManager>.Instance.AbandonJob(job);
                else if (job != null && job.State == JobState.Available)
                {
                    foreach (var overview in UnityEngine.Object.FindObjectsOfType<JobOverview>())
                        if (overview != null && overview.job == job) overview.DestroyJobOverview();
                    StationController.allStations.FirstOrDefault(s => s.logicStation?.availableJobs?.Contains(job) == true)
                        ?.logicStation.availableJobs.Remove(job);
                    job.ExpireJob();
                }
                Log.Info($"Removed stray job {job?.ID} that held Iron Span cars.");
            }
            catch (Exception e) { Log.Warn($"Removing stray job {job?.ID}: {e.Message}"); }
        }

        private static void Track(string taskId, JobChainController chain)
        {
            if (Live.TryGetValue(taskId, out var old) && old != null && old != chain) Unhook(old);
            Live[taskId] = chain;
            chain.JobChainCompleted += OnCompleted;
            chain.JobOfChainExpired += OnGone;
            chain.JobOfChainAbandoned += OnGone;
        }

        private static void Unhook(JobChainController chain)
        {
            chain.JobChainCompleted -= OnCompleted;
            chain.JobOfChainExpired -= OnGone;
            chain.JobOfChainAbandoned -= OnGone;
        }

        private static string TaskOf(JobChainController chain) => Live.FirstOrDefault(kv => kv.Value == chain).Key;

        private static void OnCompleted(JobChainController chain)
        {
            string task = TaskOf(chain);
            Unhook(chain);
            if (task == null) return;
            Live.Remove(task);
            Log.Info($"Job for task '{task}' completed.");
            CompletingJob = chain.currentJobInChain;
            try { Delivered?.Invoke(task, chain.carsForJobChain); }
            catch (Exception e) { Log.Error($"Handling delivery of '{task}' failed.", e); }
            finally { CompletingJob = null; }
        }

        private static void OnGone(JobChainController chain)
        {
            string task = TaskOf(chain);
            Unhook(chain);
            if (task == null) return;
            Live.Remove(task);
            foreach (var c in chain.carsForJobChain ?? new List<Car>()) if (c != null) GoneCarIds.Add(c.ID);
            Log.Info($"Job for task '{task}' expired or was abandoned; a new one is offered next time you visit.");
        }

        // ---------------- save and load ----------------

        /// <summary>While the game saves: take our job chains out of the vanilla job list and return them.</summary>
        public static List<ModJobRecord> StripFromVanillaSave(SaveGameData data)
        {
            var records = new List<ModJobRecord>();
            var byJobId = Live.Where(kv => IsAlive(kv.Value)).ToDictionary(kv => kv.Value.currentJobInChain.ID, kv => kv.Key);
            if (byJobId.Count == 0) return records;

            string key = SaveGameKeys.Jobs;
            // The game stores its job list as a JSON string (SetObject), not as a JSON object.
            string raw = data.GetString(key);
            JObject jobs = null;
            try { jobs = string.IsNullOrEmpty(raw) ? data.GetJObject(key) : JObject.Parse(raw); } catch (Exception e) { Log.Warn($"Reading the vanilla job list failed: {e.Message}"); }
            // With the game's serializer settings an array can come wrapped as {"$type": ..., "$values": [...]}.
            var token = jobs?["jobChains"];
            var chains = token as JArray ?? (token as JObject)?["$values"] as JArray;
            if (chains == null)
            {
                string shape = raw != null ? raw.Substring(0, Math.Min(300, raw.Length)) : $"token type {data.GetJObject(key)?.Type.ToString() ?? "missing"}";
                Log.Warn($"No vanilla job list under '{key}'. It starts: {shape}");
                return records;
            }
            for (int i = chains.Count - 1; i >= 0; i--)
            {
                string id = chains[i]?.Value<string>("firstJobId");
                if (id == null || !byJobId.TryGetValue(id, out var task)) continue;
                records.Add(new ModJobRecord { TaskId = task, JobId = id, ChainJson = chains[i].ToString(Formatting.None) });
                chains.RemoveAt(i);
            }
            if (!string.IsNullOrEmpty(raw)) data.SetString(key, jobs.ToString(Formatting.None));
            else data.SetJObject(key, jobs);
            return records;
        }

        /// <summary>After the save's cars, cargo and vanilla jobs are back: recreate our jobs with the game's own loader.</summary>
        public static void Restore(List<ModJobRecord> records)
        {
            if (records == null || records.Count == 0) return;
            var manager = SingletonBehaviour<JobSaveManager>.Instance;
            // The game finds a saved job's tracks only in the yard track list; our parking spur (SM-Z2P) isn't in
            // it, so the load would skip the job. Make sure every track a saved job names can be found.
            try
            {
                var yto = SingletonBehaviour<YardTracksOrganizer>.Instance;
                foreach (var t in RailTrackRegistry.LogicToRailTrack.Keys)
                {
                    string full = t?.ID?.FullID;
                    if (string.IsNullOrEmpty(full) || yto.yardTrackIdToTrack.ContainsKey(full)) continue;
                    if (records.Any(r => r.ChainJson != null && r.ChainJson.Contains("\"" + full + "\""))) { yto.yardTrackIdToTrack[full] = t; Log.Info($"Made track {full} findable for saved jobs."); }
                }
            }
            catch (Exception e) { Log.Warn($"Preparing tracks for saved jobs: {e.Message}"); }
            int ok = 0;
            foreach (var r in records)
            {
                try
                {
                    var save = JsonConvert.DeserializeObject<JobChainSaveData>(r.ChainJson, JobSaveManager.serializeSettings);
                    if (!string.IsNullOrEmpty(r.JobId)) Restoring[r.JobId] = r.TaskId;
                    GameObject go;
                    try { go = save == null ? null : manager.LoadJobChain(save, new List<JobBooklet>()); }
                    finally { if (!string.IsNullOrEmpty(r.JobId)) Restoring.Remove(r.JobId); }
                    if (go == null) { Log.Warn($"Job {r.JobId} for task '{r.TaskId}' could not be restored; a new one will be offered."); continue; }
                    var chain = StationController.allStations
                        .SelectMany(s => s.ProceduralJobsController?.GetCurrentJobChains() ?? new List<JobChainController>())
                        .FirstOrDefault(c => c.jobChainGO == go);
                    if (chain == null) { Log.Warn($"Restored job {r.JobId} but could not find its chain."); continue; }
                    Track(r.TaskId, chain);
                    // Vanilla marked every car without a vanilla job as unused right after loading: take ours back.
                    var trainCars = chain.carsForJobChain?.Select(c => c.TrainCar()).Where(t => t != null).ToList();
                    if (trainCars != null) SingletonBehaviour<UnusedTrainCarDeleter>.Instance?.UnmarkFromDeleteList(trainCars);
                    ok++;
                }
                catch (Exception e) { Log.Error($"Restoring job {r.JobId} for task '{r.TaskId}' failed.", e); }
            }
            Log.Info($"Restored {ok} of {records.Count} Iron Span job(s).");
        }

        /// <summary>Session end: forget the chains (the game destroys them with the world).</summary>
        public static void Clear()
        {
            foreach (var c in Live.Values) if (c != null) Unhook(c);
            Live.Clear();
        }

        /// <summary>Prepare for removal: abandon or withdraw every Iron Span job and delete its cars.</summary>
        public static int RemoveAll()
        {
            int n = 0;
            foreach (var task in Live.Keys.ToList()) if (Withdraw(task)) n++;
            Live.Clear();
            return n;
        }

        /// <summary>Abandons (if taken) or withdraws (if on the board) one task's job, and deletes its cars.</summary>
        public static bool Withdraw(string taskId, bool keepCars = false)
        {
            if (!Live.TryGetValue(taskId, out var chain)) return false;
            Live.Remove(taskId);
            if (chain == null) return false;
            var jm = SingletonBehaviour<JobsManager>.Instance;
            Unhook(chain);
            var job = chain.currentJobInChain;
            var cars = chain.carsForJobChain?.Select(c => c.TrainCar()).Where(t => t != null).ToList() ?? new List<TrainCar>();
            try
            {
                if (job != null && job.State == JobState.InProgress) jm.AbandonJob(job);
                else if (job != null && job.State == JobState.Available)
                {
                    foreach (var overview in UnityEngine.Object.FindObjectsOfType<JobOverview>())
                        if (overview != null && overview.job == job) overview.DestroyJobOverview();
                    StationController.allStations.FirstOrDefault(s => s.logicStation?.availableJobs?.Contains(job) == true)
                        ?.logicStation.availableJobs.Remove(job);
                    job.ExpireJob();
                }
            }
            catch (Exception e) { Log.Warn($"Withdrawing job for '{taskId}': {e.Message}"); }
            if (keepCars) { Log.Info($"Withdrew the job for task '{taskId}' and kept its {cars.Count} car(s)."); return true; }
            if (cars.Count > 0) SingletonBehaviour<CarSpawner>.Instance.DeleteTrainCars(cars, forceInstantDestroy: true);
            Log.Info($"Withdrew the job for task '{taskId}' and deleted its {cars.Count} car(s).");
            return true;
        }
    }
}
