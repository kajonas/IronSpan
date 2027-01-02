using System;
using System.Linq;
using DV.Utils;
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
            Log.Init(modEntry.Logger, modEntry.Path);

            try
            {
                SaveGuard = new SaveGuard();
                modEntry.OnToggle = OnToggle;
                modEntry.OnGUI = OnGUI;
                modEntry.OnUnload = OnUnload;
                IronSpan.Licenses.IronSpanLicenses.Register();
                _harmony = new HarmonyLib.Harmony(modEntry.Info.Id);
                _harmony.PatchAll(typeof(Main).Assembly);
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

        private static void DrawChapter1()
        {
            GUILayout.Label("<b>Chapter 1: The Survey</b>");
            var lic = IronSpan.Licenses.IronSpanLicenses.All
                .Select(l => $"{l.Id.Substring(IronSpan.Licenses.IronSpanLicenses.IdPrefix.Length)}: " +
                             (IronSpan.Licenses.IronSpanLicenses.Owns(l) ? "owned" : SingletonBehaviour<LicenseManager>.Instance != null && SingletonBehaviour<LicenseManager>.Instance.IsJobLicenseObtainable(l.Type) ? "for sale" : "locked"));
            GUILayout.Label("Licenses: " + string.Join(" · ", lic));
            GUILayout.Label("Test: put a license on sale without its requirements (not saved; resets on restart):");
            GUILayout.BeginHorizontal();
            foreach (var l in IronSpan.Licenses.IronSpanLicenses.All)
            {
                var skips = IronSpan.Licenses.DevSettings.SkipRequirements;
                bool on = skips.Contains(l.Id);
                bool now = GUILayout.Toggle(on, " " + IronSpan.Core.Text.Get(l.TextKey) + "   ");
                if (now && !on) skips.Add(l.Id); else if (!now && on) skips.Remove(l.Id);
            }
            GUILayout.EndHorizontal();
            // Keith (2027-01-01): take a license back to test buying it again (throwaway test career).
            var owned = IronSpan.Licenses.IronSpanLicenses.All.Where(IronSpan.Licenses.IronSpanLicenses.Owns).ToList();
            if (owned.Count > 0)
            {
                // Keith (2 Jan): three to a row so none runs off the right edge (names unchanged).
                GUILayout.Label("Test: take back");
                for (int i = 0; i < owned.Count; i += 3)
                {
                    GUILayout.BeginHorizontal();
                    foreach (var l in owned.Skip(i).Take(3))
                        if (GUILayout.Button(IronSpan.Core.Text.Get(l.TextKey), GUILayout.Width(200)))
                            _statusLine = IronSpan.Story.TestLicenses.TakeBack(l);
                    GUILayout.EndHorizontal();
                }
            }

            if (!IronSpan.Story.Chapter1.IsStarted)
                GUILayout.Label("Not started. Buy the Surveyor license at the Career Manager.");
            else
            {
                var car = IronSpan.Story.Chapter1.FindCaboose();
                GUILayout.Label($"Readings {IronSpan.Story.Chapter1.ReadingCount} of {IronSpan.Story.Chapter1.Sites.Length}" +
                                (IronSpan.Story.Chapter1.IsComplete ? " · chapter complete" : "") +
                                (car == null ? " · Survey Caboose not found" : $" · Survey Caboose {car.ID} on {car.logicCar?.CurrentTrack?.ID?.FullDisplayID ?? "no track"}"));
                foreach (var site in IronSpan.Story.Chapter1.Sites)
                {
                    bool done = SaveGuard.State.Chapter1.Readings.Contains(site.Id);
                    float d = IronSpan.Story.Chapter1.DistanceTo(site, car);
                    GUILayout.Label($"   {(done ? "[x]" : "[ ]")} {site.Name}{(site.Placeholder ? " (placeholder spot)" : "")}" +
                                    (car != null && !done ? $" · caboose {d / 1000f:0.0} km away" : ""));
                }
                if (IronSpan.Story.Chapter1.MeasuringSite != null)
                    GUILayout.Label($"Measuring at {IronSpan.Story.Chapter1.MeasuringSite}: {IronSpan.Story.Chapter1.MeasuringSeconds:0} of {IronSpan.Story.Chapter1.ReadingSeconds:0} s");
            }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Respawn Survey Caboose", GUILayout.Width(220)))
                _statusLine = IronSpan.Story.Chapter1.RespawnCaboose();
            if (GUILayout.Button("Test: record next reading", GUILayout.Width(220)))
                _statusLine = IronSpan.Story.Chapter1.DevRecordNext();
            if (GUILayout.Button("Test: skip Chapter 1", GUILayout.Width(220)))
                _statusLine = IronSpan.Story.Chapter1.DevSkip();
            if (GUILayout.Button("Test: set viaduct site here", GUILayout.Width(220)))
                _statusLine = IronSpan.Story.DevSites.SetHere("viaduct");
            GUILayout.EndHorizontal();
            // Keith (2027-01-01): spot picker for new track (test only; lays nothing).
            GUILayout.Label("<b>Track spot picker</b> (stand on the spot, press; press again to re-mark)");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Mark spur start switch", GUILayout.Width(220)))
                _statusLine = IronSpan.Story.DevSites.MarkPair("spur_switch", "spur_end", "Spur start switch", "spur end");
            if (GUILayout.Button("Mark spur end", GUILayout.Width(220)))
                _statusLine = IronSpan.Story.DevSites.MarkPair("spur_end", "spur_switch", "Spur end", "spur start switch");
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Mark loop start switch", GUILayout.Width(220)))
                _statusLine = IronSpan.Story.DevSites.MarkPair("loop_switch", "loop_end", "Loop start switch", "loop end switch");
            if (GUILayout.Button("Mark loop end switch", GUILayout.Width(220)))
                _statusLine = IronSpan.Story.DevSites.MarkPair("loop_end", "loop_switch", "Loop end switch", "loop start switch");
            GUILayout.EndHorizontal();
        }

        private static void DrawChapter2()
        {
            GUILayout.Label("<b>Chapter 2: Breaking Ground</b>");
            var st = SaveGuard.State.Chapter2;
            if (!st.Started)
                GUILayout.Label("Not started. Finish Chapter 1 and buy Blasting Certificate.");
            else
            {
                GUILayout.Label($"Stage {IronSpan.Story.Chapter2.StageName(st)}" + (st.Complete ? " · chapter complete" : ""));
                foreach (var t in IronSpan.Story.Chapter2.Tasks)
                {
                    bool done = st.TasksDone.Contains(t.Id);
                    bool open = IronSpan.Story.Chapter2.IsOpen(t, st);
                    var job = IronSpan.Story.ModJobs.JobFor(t.Id);
                    string state = done ? "[x]" : open ? "[ ]" : "[later]";
                    string jobText = job == null ? (open ? " · no job yet (offered when you're at the pickup station)" : "")
                        : $" · job {job.ID} {(job.State == DV.ThingTypes.JobState.InProgress ? "taken" : "on the board")}";
                    GUILayout.Label($"   {state} {t.OrderLine()}{jobText}");
                }
                GUILayout.Label("   " + IronSpan.Story.Chapter2.StockpileLine(st));
                GUILayout.Label($"   Iron ore {IronSpan.Story.Chapter2.TonnesLine(st.OreTonnes, IronSpan.Story.Chapter2.OreTarget, st)} · " +
                                $"coal {IronSpan.Story.Chapter2.TonnesLine(st.CoalTonnes, IronSpan.Story.Chapter2.CoalTarget, st)}");
            }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Test: offer job here now", GUILayout.Width(220)))
                _statusLine = IronSpan.Story.Chapter2.DevOfferHere();
            if (GUILayout.Button("Test: complete next task", GUILayout.Width(220)))
                _statusLine = IronSpan.Story.Chapter2.DevCompleteNext();
            if (GUILayout.Button("Test: reset Chapter 2", GUILayout.Width(220)))
                _statusLine = IronSpan.Story.Chapter2.DevReset();
            if (GUILayout.Button("Test: skip Chapter 2", GUILayout.Width(220)))
                _statusLine = IronSpan.Story.Chapter2.DevSkip();
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Test: add 500 t ore", GUILayout.Width(220)))
                _statusLine = IronSpan.Story.Chapter2.DevAddTonnes(500f, 0f);
            if (GUILayout.Button("Test: add 500 t coal", GUILayout.Width(220)))
                _statusLine = IronSpan.Story.Chapter2.DevAddTonnes(0f, 500f);
            if (GUILayout.Button("Test: offer unit train here", GUILayout.Width(220)))
                _statusLine = IronSpan.Story.Chapter2.DevOfferUnitTrain();
            GUILayout.EndHorizontal();
        }

        private static void DrawChapter3()
        {
            GUILayout.Label("<b>Chapter 3: Fire in the Furnace</b>");
            var st = SaveGuard.State.Chapter3;
            if (!st.Started)
                GUILayout.Label("Not started. Finish Chapter 2 and buy Hot Metal.");
            else
            {
                GUILayout.Label($"Stage {IronSpan.Story.Chapter3.StageName(st)}" + (st.Complete ? " · chapter complete" : ""));
                foreach (var line in IronSpan.Story.Chapter3.OrderLines(st)) GUILayout.Label("   " + line);
                var job = IronSpan.Story.ModJobs.JobFor(IronSpan.Story.Chapter3.Brick.Id);
                if (job != null) GUILayout.Label($"   brick job {job.ID} {(job.State == DV.ThingTypes.JobState.InProgress ? "taken" : "on the board")}");
                GUILayout.Label($"   Cryo oxygen {IronSpan.Story.Chapter3.TonnesLine(st.OxygenTonnes, IronSpan.Story.Chapter3.OxygenTarget, st)} · " +
                                $"scrap metal {IronSpan.Story.Chapter3.TonnesLine(st.ScrapTonnes, IronSpan.Story.Chapter3.ScrapTarget, st)}");
                if (IronSpan.Story.Chapter3.Relit(st))
                    GUILayout.Label($"   Steel slabs {System.Math.Min(st.SlabTonnes, IronSpan.Story.Chapter3.SlabTarget):N0} of {IronSpan.Story.Chapter3.SlabTarget:N0} t · " +
                                    $"steel billets {System.Math.Min(st.BilletTonnes, IronSpan.Story.Chapter3.BilletTarget):N0} of {IronSpan.Story.Chapter3.BilletTarget:N0} t");
            }
            GUILayout.Label("   " + IronSpan.Story.Chapter3.SpurStatus());
            // Only the buttons for the current stage are shown (Keith, 2026-12-30).
            bool started = st.Started && !st.Complete;
            bool stock = IronSpan.Story.Chapter3.StockpileOpen(st);
            bool runs = IronSpan.Story.TorpedoRuns.IsOpen(st);
            bool steel = IronSpan.Story.Chapter3.SteelOpen(st);
            GUILayout.BeginHorizontal();
            if (started && !IronSpan.Story.Chapter3.Charged(st) && GUILayout.Button("Test: offer task job here", GUILayout.Width(220)))
                _statusLine = IronSpan.Story.Chapter3.DevOfferHere();
            if (started && GUILayout.Button("Test: complete next task", GUILayout.Width(220)))
                _statusLine = IronSpan.Story.Chapter3.DevCompleteNext();
            if (GUILayout.Button("Test: reset Chapter 3", GUILayout.Width(220)))
                _statusLine = IronSpan.Story.Chapter3.DevReset();
            if (GUILayout.Button("Test: skip Chapter 3", GUILayout.Width(220)))
                _statusLine = IronSpan.Story.Chapter3.DevSkip();
            GUILayout.EndHorizontal();
            if (stock || steel)
            {
                GUILayout.BeginHorizontal();
                if (stock && GUILayout.Button("Test: add 100 t cryo oxygen", GUILayout.Width(220)))
                    _statusLine = IronSpan.Story.Chapter3.DevAddTonnes(100f, 0f);
                if (stock && GUILayout.Button("Test: add 100 t scrap metal", GUILayout.Width(220)))
                    _statusLine = IronSpan.Story.Chapter3.DevAddTonnes(0f, 100f);
                if (steel && GUILayout.Button("Test: add 100 t steel slabs", GUILayout.Width(220)))
                    _statusLine = IronSpan.Story.Chapter3.DevAddSteel(100f, 0f);
                if (steel && GUILayout.Button("Test: add 100 t steel billets", GUILayout.Width(220)))
                    _statusLine = IronSpan.Story.Chapter3.DevAddSteel(0f, 100f);
                if (GUILayout.Button("Test: offer Supply Priority job here", GUILayout.Width(220)))
                    _statusLine = IronSpan.Story.Chapter3.DevSupplyHere();
                GUILayout.EndHorizontal();
            }
            if (st.Started && IronSpan.Story.Chapter3.Charged(st))
            {
                GUILayout.Label("   Torpedo runs: " + IronSpan.Story.TorpedoRuns.Status());
                GUILayout.BeginHorizontal();
                if (runs && GUILayout.Button("Test: start torpedo run here", GUILayout.Width(220)))
                    _statusLine = IronSpan.Story.TorpedoRuns.DevStartRun();
                if (runs && GUILayout.Button("Test: press nearest panel", GUILayout.Width(220)))
                    _statusLine = IronSpan.Story.TorpedoRuns.DevPourHere();
                if (runs && GUILayout.Button("Test: cool the metal now", GUILayout.Width(220)))
                    _statusLine = IronSpan.Story.TorpedoRuns.DevCoolNow();
                if (runs && GUILayout.Button("Test: complete torpedo run", GUILayout.Width(220)))
                    _statusLine = IronSpan.Story.TorpedoRuns.DevCompleteRun();
                if (started && !runs && GUILayout.Button("Test: redo the torpedo runs", GUILayout.Width(220)))
                    _statusLine = IronSpan.Story.Chapter3.DevRedoRuns();
                GUILayout.EndHorizontal();
            }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Test: braking meter (60 s)", GUILayout.Width(220)))
                _statusLine = IronSpan.Story.TorpedoRuns.DevMeasureBraking();
            if (GUILayout.Button("Test: rebuild furnace and shop", GUILayout.Width(220)))
                _statusLine = IronSpan.Story.MillSites.DevRebuild();
            GUILayout.EndHorizontal();
        }

        private static void DrawChapter4()
        {
            GUILayout.Label("<b>Chapter 4: The Girder Line</b>");
            var st = SaveGuard.State.Chapter4;
            if (!st.Started)
                GUILayout.Label("Not started. Finish Chapter 3 and buy Oversize Load.");
            else
            {
                GUILayout.Label($"Stage {IronSpan.Story.Chapter4.StageName(st)}" + (st.Complete ? " · chapter complete" : ""));
                foreach (var line in IronSpan.Story.Chapter4.OrderLines(st)) GUILayout.Label("   " + line);
                var job = IronSpan.Story.ModJobs.JobFor(IronSpan.Story.Chapter4.CraneParts.Id);
                if (job != null) GUILayout.Label($"   crane parts job {job.ID} {(job.State == DV.ThingTypes.JobState.InProgress ? "taken" : "on the board")}");
                GUILayout.Label("   " + string.Join(" · ", IronSpan.Story.Chapter4.Stocks.Select(s => $"{s.Label} {IronSpan.Story.Chapter4.TonnesLine(s, st)}")));
            }
            bool started = st.Started && !st.Complete;
            bool stock = IronSpan.Story.Chapter4.StockpileOpen(st);
            GUILayout.BeginHorizontal();
            if (started && !IronSpan.Story.Chapter4.CraneRepaired(st) && GUILayout.Button("Test: offer task job here", GUILayout.Width(220)))
                _statusLine = IronSpan.Story.Chapter4.DevOfferHere();
            if (started && GUILayout.Button("Test: complete next task", GUILayout.Width(220)))
                _statusLine = IronSpan.Story.Chapter4.DevCompleteNext();
            if (GUILayout.Button("Test: reset Chapter 4", GUILayout.Width(220)))
                _statusLine = IronSpan.Story.Chapter4.DevReset();
            GUILayout.EndHorizontal();
            if (stock)
            {
                GUILayout.BeginHorizontal();
                foreach (var s in IronSpan.Story.Chapter4.Stocks)
                    if (GUILayout.Button($"Test: add 100 t {s.Label}", GUILayout.Width(220)))
                        _statusLine = IronSpan.Story.Chapter4.DevAddTonnes(s, 100f);
                if (GUILayout.Button("Test: offer Supply Priority job here", GUILayout.Width(220)))
                    _statusLine = IronSpan.Story.Chapter4.DevSupplyHere();
                GUILayout.EndHorizontal();
            }
            GUILayout.Label("   " + IronSpan.Story.GirderLine.Status());
            GUILayout.BeginHorizontal();
            if (IronSpan.Story.Chapter4.GirdersOpen(st))
            {
                if (GUILayout.Button("Test: load girders now", GUILayout.Width(220)))
                    _statusLine = IronSpan.Story.GirderLine.DevLoadNow();
                if (GUILayout.Button("Test: place girder cars now", GUILayout.Width(220)))
                    _statusLine = IronSpan.Story.GirderLine.DevSpawnSet();
                if (GUILayout.Button("Test: add 10 s overspeed", GUILayout.Width(220)))
                    _statusLine = IronSpan.Story.GirderLine.DevOverspeed();
                if (GUILayout.Button("Test: complete girder job", GUILayout.Width(220)))
                    _statusLine = IronSpan.Story.GirderLine.DevCompleteLoad();
                if (GUILayout.Button("Test: girder haul done at GF", GUILayout.Width(220)))
                    _statusLine = IronSpan.Story.GirderLine.DevDeliverHaul();
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Test: print order A papers", GUILayout.Width(220)))
                    _statusLine = IronSpan.Story.GirderLine.DevPrintOrderPapers(IronSpan.Story.GirderLine.BuildTaskA);
                if (GUILayout.Button("Test: print order B papers", GUILayout.Width(220)))
                    _statusLine = IronSpan.Story.GirderLine.DevPrintOrderPapers(IronSpan.Story.GirderLine.BuildTaskB);
                GUILayout.EndHorizontal();
            }
            if (GUILayout.Button("Test: write track survey", GUILayout.Width(220)))
                _statusLine = IronSpan.Story.TrackSurvey.Run();
            if (GUILayout.Button("Test: rebuild girder crane", GUILayout.Width(220)))
                _statusLine = IronSpan.World.CraneSite.DevRebuild();
            GUILayout.EndHorizontal();
        }

        private static bool _showSpikes;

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
                var left = SaveGuard.PrepareForRemoval();
                _statusLine = left.Count == 0
                    ? "Iron Span cargo unloaded and Iron Span data removed from this session. Save the game now, then you can uninstall the mod."
                    : $"Iron Span data removed, but these cars are still on Iron Span track (furnace or steel shop spur): {string.Join(", ", left)}. Move them off, then save and uninstall.";
                IronSpan.Core.Notify.Show(_statusLine);
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(8);
            DrawChapter1();

            GUILayout.Space(8);
            DrawChapter2();

            GUILayout.Space(8);
            DrawChapter3();

            GUILayout.Space(8);
            DrawChapter4();

            GUILayout.Space(8);
            _showSpikes = GUILayout.Toggle(_showSpikes, " Show spike test tools");
            if (_showSpikes) DrawSpikes();

            if (SaveGuard.RemovalPrepared)
                GUILayout.Label("<color=orange>Removal prepared: Iron Span will not write to this save again until it is reloaded.</color>");

            if (!string.IsNullOrEmpty(_statusLine))
                GUILayout.Label(_statusLine);
        }

        private static void DrawSpikes()
        {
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
        }
    }
}
