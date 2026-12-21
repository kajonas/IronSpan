using System;
using IronSpan.Core;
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
            else SaveGuard.Detach();
            Log.Info(enabled ? "Enabled" : "Disabled");
            return true;
        }

        private static bool OnUnload(UnityModManager.ModEntry modEntry)
        {
            SaveGuard.Detach();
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
                _statusLine = "Iron Span data removed from this session. Save the game now, then you can uninstall the mod.";
            }
            GUILayout.EndHorizontal();

            if (SaveGuard.RemovalPrepared)
                GUILayout.Label("<color=orange>Removal prepared: Iron Span will not write to this save again until it is reloaded.</color>");

            if (!string.IsNullOrEmpty(_statusLine))
                GUILayout.Label(_statusLine);
        }
    }
}
