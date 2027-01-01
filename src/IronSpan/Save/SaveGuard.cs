using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DV.Utils;
using IronSpan.Core;
using IronSpan.Licenses;
using IronSpan.Story;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace IronSpan.Save
{
    /// <summary>
    /// Keeps Iron Span's data in the vanilla save under one key, and nowhere else.
    ///
    /// How it hooks in (no Harmony patches needed):
    ///  - Load: when the world finishes loading, read <see cref="SaveKey"/> from SaveGameManager.data.
    ///  - Save: SaveGameManager raises OnInternalDataUpdate while it builds the save; we write our key then.
    ///    Vanilla itself stores extra top-level keys this way (e.g. GenericSwitch persistence keys),
    ///    and it keeps keys it doesn't know about, so an unread key is inert.
    ///  - Removal: PrepareForRemoval deletes the key from the in-memory save and stops writing it,
    ///    so the player's next save is pure vanilla.
    /// </summary>
    internal class SaveGuard
    {
        public const string SaveKey = "ironSpan";

        private SaveGameManager _subscribedTo;
        private bool _attached;

        public IronSpanState State { get; private set; }
        public bool HasSession => State != null;
        public bool FoundKeyOnLoad { get; private set; }
        public bool RemovalPrepared { get; private set; }

        /// <summary>True from world load until saved mod cargo has been put back into its cars.</summary>
        public bool CargoRestorePending { get; private set; }

        private Coroutine _restoreRoutine;

        public void Attach()
        {
            if (_attached) return;
            _attached = true;
            WorldStreamingInit.LoadingFinished += OnWorldLoaded;
            UnloadWatcher.UnloadRequested -= OnUnloadRequested; // may still be subscribed after Suspend
            UnloadWatcher.UnloadRequested += OnUnloadRequested;

            // Turned back on after Suspend in the same session: the session never stopped, just resume.
            if (State != null) return;

            // Enabled mid-session (from the UMM menu): pick up the session that's already running.
            // WorldStreamingInit only exists in the game world (not the main menu); check it first,
            // because SaveGameManager auto-creates itself on access.
            if (SingletonBehaviour<WorldStreamingInit>.Instance != null && WorldStreamingInit.IsLoaded)
                OnWorldLoaded();
        }

        /// <summary>
        /// Mod turned off from the UMM menu mid-game. Stop starting new sessions, but keep guarding the
        /// current one until the world unloads: otherwise a save made now would write mod cargo into the
        /// vanilla car list, and the game deletes those cars once the cargo is no longer registered.
        /// </summary>
        public void Suspend()
        {
            if (!_attached) return;
            _attached = false;
            WorldStreamingInit.LoadingFinished -= OnWorldLoaded;
            if (State == null) UnloadWatcher.UnloadRequested -= OnUnloadRequested;
            else Log.Info("Turned off mid-game: saves stay guarded until you leave this session.");
        }

        public void Detach()
        {
            _attached = false;
            WorldStreamingInit.LoadingFinished -= OnWorldLoaded;
            UnloadWatcher.UnloadRequested -= OnUnloadRequested;
            EndSession();
        }

        private void OnWorldLoaded()
        {
            try
            {
                EndSession();
                var manager = SaveGameManager.Instance;
                var data = manager?.data;
                if (data == null)
                {
                    Log.Warn("World loaded but there is no save data; Iron Span is idle.");
                    return;
                }

                State = Read(data, out bool found);
                FoundKeyOnLoad = found;
                RemovalPrepared = false;
                State.LoadCount++;

                manager.OnInternalDataUpdate += OnSaving;
                _subscribedTo = manager;

                CargoRestorePending = true;
                _restoreRoutine = Runner.Instance.StartCoroutine(RestoreCargoWhenCarsLoaded());
                Log.Info(found
                    ? $"Save key '{SaveKey}' found: schema v{State.SchemaVersion}, loads {State.LoadCount}, saves {State.SaveCount}, test counter {State.TestCounter}"
                    : $"Save key '{SaveKey}' not present; starting fresh Iron Span state.");
            }
            catch (Exception e)
            {
                Log.Error("Reading Iron Span save data failed; Iron Span is idle for this session and will not write to the save.", e);
                EndSession();
            }
        }

        private IEnumerator RestoreCargoWhenCarsLoaded()
        {
            // Vanilla spawns saved cars in a background routine that can finish after LoadingFinished.
            while (!AStartGameData.carsAndJobsLoadingFinished) yield return null;
            yield return null;
            try
            {
                ModCargoGuard.RestoreIntoCars(State?.ModCargo);
            }
            catch (Exception e)
            {
                Log.Error("Restoring mod cargo failed.", e);
            }
            try
            {
                IronSpanLicenses.Regrant(State?.Licenses);
                if (State?.Licenses?.Count > 0) Log.Info($"Re-granted Iron Span licenses: {string.Join(", ", State.Licenses)}");
            }
            catch (Exception e)
            {
                Log.Error("Re-granting Iron Span licenses failed.", e);
            }
            try { ModJobs.Restore(State?.ModJobs); }
            catch (Exception e) { Log.Error("Restoring Iron Span jobs failed.", e); }
            CargoRestorePending = false;
            try { Chapter1.OnSessionStart(); }
            catch (Exception e) { Log.Error("Starting the story failed.", e); }
            try { Chapter2.OnSessionStart(); }
            catch (Exception e) { Log.Error("Starting Chapter 2 failed.", e); }
            try { Chapter3.OnSessionStart(); }
            catch (Exception e) { Log.Error("Starting Chapter 3 failed.", e); }
            try { Chapter4.OnSessionStart(); }
            catch (Exception e) { Log.Error("Starting Chapter 4 failed.", e); }
            try { IronSpan.World.TrackSigns.OnSessionStart(); } catch (Exception e) { Log.Warn("Track signs: " + e.Message); }
            try { IronSpan.World.SwitchStand.OnSessionStart(); }
            catch (Exception e) { Log.Error("Starting the switch stand mover failed.", e); }
            _restoreRoutine = null;
        }

        private void OnSaving(SaveGameData data)
        {
            if (State == null) return;

            // Always keep mod cargo out of the vanilla car data, even after Prepare for removal.
            List<ModCargoRecord> stripped;
            try
            {
                stripped = ModCargoGuard.StripFromVanillaSave(data);
            }
            catch (Exception e)
            {
                Log.Error("Stripping mod cargo from the save failed.", e);
                stripped = new List<ModCargoRecord>();
            }

            // Iron Span jobs never stay in the vanilla job list.
            List<ModJobRecord> jobs;
            try { jobs = ModJobs.StripFromVanillaSave(data); }
            catch (Exception e)
            {
                Log.Error("Stripping Iron Span jobs from the save failed.", e);
                jobs = new List<ModJobRecord>();
            }

            // Iron Span licenses never go into the vanilla license list.
            try { IronSpanLicenses.StripFromVanillaSave(data); }
            catch (Exception e) { Log.Error("Stripping Iron Span licenses from the save failed.", e); }

            if (RemovalPrepared)
            {
                try { RemovalScrub.ScrubDebts(data); }
                catch (Exception e) { Log.Error("Cleaning Iron Span cargo out of car debts failed.", e); }
                return;
            }
            try
            {
                // Saved before the cars were refilled: keep the records we loaded with.
                if (CargoRestorePending && State.ModCargo != null) stripped.AddRange(State.ModCargo);
                State.ModCargo = stripped;
                // Saved before our jobs were recreated: keep the ones we loaded with.
                State.ModJobs = CargoRestorePending && State.ModJobs != null ? State.ModJobs : jobs;
                if (!CargoRestorePending) State.Licenses = IronSpanLicenses.OwnedIds();

                State.SaveCount++;
                State.SchemaVersion = IronSpanState.CurrentSchema;
                data.SetJObject(SaveKey, JObject.FromObject(State));
                Log.Info($"Wrote '{SaveKey}' to save (saves {State.SaveCount}, test counter {State.TestCounter}, mod cargo cars {State.ModCargo.Count}, jobs {State.ModJobs.Count}).");
            }
            catch (Exception e)
            {
                // Never let a mod error break a vanilla save.
                Log.Error("Writing Iron Span save data failed; the vanilla save is unaffected.", e);
            }
        }

        private void OnUnloadRequested()
        {
            EndSession();
            if (!_attached) UnloadWatcher.UnloadRequested -= OnUnloadRequested;
        }

        private void EndSession()
        {
            Chapter4.OnSessionEnd();
            Chapter3.OnSessionEnd();
            IronSpan.World.SwitchStand.OnSessionEnd();
            IronSpan.World.TrackSigns.OnSessionEnd();
            Chapter2.OnSessionEnd();
            Chapter1.OnSessionEnd();
            ModJobs.Clear();
            if (_restoreRoutine != null && Runner.Exists) Runner.Instance.StopCoroutine(_restoreRoutine);
            _restoreRoutine = null;
            CargoRestorePending = false;
            if (_subscribedTo != null)
            {
                _subscribedTo.OnInternalDataUpdate -= OnSaving;
                _subscribedTo = null;
            }
            State = null;
            FoundKeyOnLoad = false;
        }

        /// <summary>Returns the IDs of other cars still standing on Iron Span track: the player must move them off before saving.</summary>
        public List<string> PrepareForRemoval()
        {
            var stillOnModTrack = new List<string>();
            try
            {
                int jobs = ModJobs.RemoveAll();
                if (jobs > 0) Log.Info($"Withdrew {jobs} Iron Span job(s) and deleted their cars.");
                // Stop every chapter's timers first, so nothing (e.g. the torpedo shuttle set) is made again afterwards.
                Chapter4.OnSessionEnd();
                Chapter3.OnSessionEnd(); // also removes the furnace and steel shop props and undoes the ground levelling
                IronSpan.World.SwitchStand.OnSessionEnd();
            IronSpan.World.TrackSigns.OnSessionEnd();
                Chapter2.OnSessionEnd(); // removes the rockslide
            }
            catch (Exception e) { Log.Error("Withdrawing Iron Span jobs failed.", e); }

            try
            {
                var st = State?.Chapter3;
                var shuttle = st != null ? TorpedoRuns.ShuttleCars(st) : new List<TrainCar>();
                if (shuttle.Count > 0)
                {
                    foreach (var c in shuttle) c.preventDelete = false;
                    SingletonBehaviour<CarSpawner>.Instance.DeleteTrainCars(shuttle, forceInstantDestroy: true);
                    Log.Info($"Deleted the {shuttle.Count} torpedo shuttle hoppers.");
                }
                int girderSet = GirderLine.DeleteSet();
                if (girderSet > 0) Log.Info($"Deleted the {girderSet} girder set cars.");
                var modTracks = new[] { Chapter3.FurnaceTrackId, Chapter3.ShopTrackId, IronSpan.World.CraneSite.TrackId }.Select(Chapter3.TrackById).Where(t => t != null).ToList();
                foreach (var c in SingletonBehaviour<CarSpawner>.Instance.AllCars)
                {
                    if (c == null || c.logicCar == null || shuttle.Contains(c)) continue;
                    var lc = c.logicCar;
                    if (modTracks.Any(t => lc.CurrentTrack == t || lc.FrontBogieTrack == t || lc.RearBogieTrack == t)) stillOnModTrack.Add(c.ID);
                }
                if (stillOnModTrack.Count > 0) Log.Warn($"Cars still on Iron Span track: {string.Join(", ", stillOnModTrack)}. Move them off before saving.");
            }
            catch (Exception e) { Log.Error("Clearing Iron Span track failed.", e); }

            int unloaded = 0;
            try { unloaded = ModCargoGuard.UnloadAllModCargo(); }
            catch (Exception e) { Log.Error("Unloading mod cargo failed.", e); }
            if (unloaded > 0) Log.Info($"Unloaded Iron Span cargo from {unloaded} car(s).");

            try
            {
                Chapter1.OnSessionEnd(); // stops its timers, so the caboose isn't made again
                if (Chapter1.RemoveCaboose()) Log.Info("Deleted the Survey Caboose.");
                SiteMarkers.ClearAll();
            }
            catch (Exception e) { Log.Error("Deleting the Survey Caboose failed.", e); }

            try
            {
                var revoked = IronSpanLicenses.RevokeAll();
                double refund = revoked.Sum(id => (double)IronSpanLicenses.ById(id).Price);
                if (refund > 0) SingletonBehaviour<DV.InventorySystem.Inventory>.Instance?.AddMoney(refund);
                if (revoked.Count > 0) Log.Info($"Removed Iron Span licenses {string.Join(", ", revoked)} and refunded ${refund:N0}.");
            }
            catch (Exception e) { Log.Error("Removing Iron Span licenses failed.", e); }

            var data = SaveGameManager.Instance?.data;
            if (data != null) IronSpanLicenses.StripFromVanillaSave(data);
            bool removed = data != null && data.RemoveData(SaveKey);
            RemovalPrepared = true;
            Log.Info(removed
                ? $"Removed '{SaveKey}' from the in-memory save. The next save will contain no Iron Span data."
                : $"No '{SaveKey}' key in the in-memory save; nothing to remove. Iron Span will not write again this session.");

            return stillOnModTrack;
        }

        /// <summary>Reads Iron Span data straight from the loaded save, for things drawn before the world finishes loading.</summary>
        public static IronSpanState Peek()
        {
            try
            {
                var data = SaveGameManager.Instance?.data;
                return data == null ? null : Read(data, out _);
            }
            catch { return null; }
        }

        private static IronSpanState Read(SaveGameData data, out bool found)
        {
            JObject obj = data.GetJObject(SaveKey);
            found = obj != null;
            if (!found) return new IronSpanState();

            var state = obj.ToObject<IronSpanState>() ?? new IronSpanState();
            if (state.SchemaVersion > IronSpanState.CurrentSchema)
                Log.Warn($"Save was written by a newer Iron Span (schema v{state.SchemaVersion}); unknown fields will be dropped on save.");
            return state;
        }
    }
}
