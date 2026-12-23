using System;
using IronSpan.Cargo;
using IronSpan.Core;
using IronSpan.Tracks;
using IronSpan.Save;
using UnityEngine;
using UnityModManagerNet;

namespace IronSpan
{
    /// <summary>
    /// Unity Mod Manager entry point. Kept deliberately thin: it wires the mod's
    /// systems up and down, and draws the settings panel (Ctrl+F10 in game).
    /// </summary>
    public static class Main
    {
        public static UnityModManager.ModEntry Mod { get; private set; }

        internal static SaveGuard SaveGuard { get; private set; }

        private static string _statusLine = "";
        private static HarmonyLib.Harmony _harmony;

        // UMM calls this once at game start.
        public static bool Load(UnityModManager.ModEntry modEntry)
        {
            Mod = modEntry;
            Log.Init(modEntry.Logger);

            try
            {
                SaveGuard = new SaveGuard();
                modEntry.OnToggle = OnToggle;
                modEntry.OnGUI = OnGUI;
                modEntry.OnUnload = OnUnload;
                _harmony = new HarmonyLib.Harmony(modEntry.Info.Id);
                _harmony.CreateClassProcessor(typeof(DevJobForcing)).Patch();
                Log.Info($"Loaded v{modEntry.Info.Version}");
                return true;
            }
            catch (Exception e)
            {
                Log.Error("Failed to load", e);
                return false;
            }
        }

        private static bool OnToggle(UnityModManager.ModEntry modEntry, bool enabled)
        {
            if (enabled) SaveGuard.Attach();
            else SaveGuard.Suspend();
            Log.Info(enabled ? "Enabled" : "Disabled");
            return true;
        }

        private static bool OnUnload(UnityModManager.ModEntry modEntry)
        {
            SaveGuard.Detach();
            _harmony?.UnpatchAll(_harmony.Id);
            Runner.DestroyInstance();
            return true;
        }

        private static void OnGUI(UnityModManager.ModEntry modEntry)
        {
            GUILayout.Label("<b>Operation Iron Span</b>  (development build)");

            if (!SaveGuard.HasSession)
            {
                GUILayout.Label("Load a career save to see Iron Span data.");
                return;
            }

            var s = SaveGuard.State;
            GUILayout.Label($"Save key '{SaveGuard.SaveKey}': {(SaveGuard.FoundKeyOnLoad ? "found in this save" : "not in this save (new state)")}");
            GUILayout.Label($"Schema v{s.SchemaVersion} · created {s.CreatedUtc} · loads {s.LoadCount} · saves {s.SaveCount} · test counter {s.TestCounter}");

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Bump test counter", GUILayout.Width(200)))
            {
                s.TestCounter++;
                _statusLine = $"Test counter is now {s.TestCounter}. Save the game to keep it.";
            }
            if (GUILayout.Button("Prepare for removal", GUILayout.Width(200)))
            {
                SaveGuard.PrepareForRemoval();
                _statusLine = "Iron Span cargo unloaded and Iron Span data removed from this session. Save the game now, then you can uninstall the mod.";
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(8);
            GUILayout.Label("<b>Cargo spike</b>");
            var molten = IronSpanCargo.Find(IronSpanCargo.MoltenIron);
            GUILayout.Label(molten == null
                ? "<color=red>Molten Iron is NOT registered. Is Custom Cargo installed and on?</color>"
                : $"Molten Iron registered (id {molten.id}, value {(int)molten.v1}). Cars carrying Iron Span cargo: {DevCargoTools.CountCarsWithModCargo()}"
                  + (SaveGuard.CargoRestorePending ? " (restoring saved cargo...)" : ""));
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Load Molten Iron into nearest empty hopper", GUILayout.Width(320)))
                _statusLine = DevCargoTools.LoadMoltenIronIntoNearestHopper();
            if (GUILayout.Button("Unload nearest Iron Span cargo", GUILayout.Width(240)))
                _statusLine = DevCargoTools.UnloadNearestModCargo();
            GUILayout.EndHorizontal();

            GUILayout.Space(8);
            GUILayout.Label("<b>TrackPlacer spike</b>");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("List TrackPlacer tracks", GUILayout.Width(240)))
                _statusLine = DevTrackTools.ListTrackPlacerTracks();
            if (GUILayout.Button("Find jobs on TrackPlacer tracks", GUILayout.Width(260)))
                _statusLine = DevTrackTools.ListJobsOnTrackPlacerTracks();
            if (GUILayout.Button("Check station job track pools", GUILayout.Width(260)))
                _statusLine = DevTrackTools.CheckStationTrackPools();
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Generate jobs on our track (test)", GUILayout.Width(260)))
                _statusLine = DevJobForcing.ForceJobsAtStationsWithOwnTrack();
            if (GUILayout.Button("Abandon my active jobs (test)", GUILayout.Width(260)))
                _statusLine = DevJobForcing.AbandonMyJobs();
            GUILayout.EndHorizontal();

            if (SaveGuard.RemovalPrepared)
                GUILayout.Label("<color=orange>Removal prepared: Iron Span will not write to this save again until it is reloaded.</color>");

            if (!string.IsNullOrEmpty(_statusLine))
                GUILayout.Label(_statusLine);
        }
    }
}
