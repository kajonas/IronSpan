using System;
using DV.Utils;
using IronSpan.Core;
using Newtonsoft.Json.Linq;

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

        public void Attach()
        {
            if (_attached) return;
            _attached = true;
            WorldStreamingInit.LoadingFinished += OnWorldLoaded;
            UnloadWatcher.UnloadRequested += OnUnloadRequested;

            // Enabled mid-session (from the UMM menu): pick up the session that's already running.
            // WorldStreamingInit only exists in the game world (not the main menu); check it first,
            // because SaveGameManager auto-creates itself on access.
            if (SingletonBehaviour<WorldStreamingInit>.Instance != null && WorldStreamingInit.IsLoaded)
                OnWorldLoaded();
        }

        public void Detach()
        {
            if (!_attached) return;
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

        private void OnSaving(SaveGameData data)
        {
            if (State == null || RemovalPrepared) return;
            try
            {
                State.SaveCount++;
                State.SchemaVersion = IronSpanState.CurrentSchema;
                data.SetJObject(SaveKey, JObject.FromObject(State));
                Log.Info($"Wrote '{SaveKey}' to save (saves {State.SaveCount}, test counter {State.TestCounter}).");
            }
            catch (Exception e)
            {
                // Never let a mod error break a vanilla save.
                Log.Error("Writing Iron Span save data failed; the vanilla save is unaffected.", e);
            }
        }

        private void OnUnloadRequested() => EndSession();

        private void EndSession()
        {
            if (_subscribedTo != null)
            {
                _subscribedTo.OnInternalDataUpdate -= OnSaving;
                _subscribedTo = null;
            }
            State = null;
            FoundKeyOnLoad = false;
        }

        public void PrepareForRemoval()
        {
            var data = SaveGameManager.Instance?.data;
            bool removed = data != null && data.RemoveData(SaveKey);
            RemovalPrepared = true;
            Log.Info(removed
                ? $"Removed '{SaveKey}' from the in-memory save. The next save will contain no Iron Span data."
                : $"No '{SaveKey}' key in the in-memory save; nothing to remove. Iron Span will not write again this session.");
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
