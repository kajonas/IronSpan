# Spike 3: job destination on TrackPlacer track

Goal: prove that track we add with TrackPlacer can be part of vanilla jobs, so the Kestrel
Gorge Viaduct and Site K-7 can have real job destinations.

Good news from reading TrackPlacer's code: it already supports this. In the editor you can
register a new track at a station as Storage (S), Inbound (I), Outbound (O) or Loading (L),
and the vanilla job generator then uses it like any other yard track. Track Placer Play applies
those registrations when it builds a scene. This test checks that it really works in your game.

## Setup
1. From the TrackPlacer Nexus page (mods/1811, Files tab) install the **editor** (it shows as
   *TrackPlacerEditor* in Ctrl+F10). It needs CommsRadioAPI, which you already have.
   While the editor is on, Track Placer Play stays passive. That's expected.
2. Use your test career. Iron Span v0.0.5 is installed and adds a **TrackPlacer spike** section
   to its panel with two buttons.

## G. Build a test spur (editor)
Pick a quiet station yard with room beside it. Any station works; somewhere near the Steel Mill
is a good rehearsal for the story.

**Using the editor menu:** on the comms radio, cycle modes until the screen says **3D Editor**
(the other TrackPlacer mode, **Inspector**, isn't needed here). 3D Editor is the top of the menu:
press the radio's select button to open it. Inside are **Track building**, **Switches**,
**Track objects**, **Machines**, **Bridges** and more. Move with the radio's up/down buttons or
the mouse wheel, click to open an item, and use the back entry to go up a level. Paths below
like "Switches → Lay switches" mean: open 3D Editor, then Switches, then Lay switches.

1. **Switches → Lay switches**. Put a new switch on a yard track.
2. **Track building → Lay tracks → Single track → Ballast**: lay a straight spur of about
   150 to 200 m from the switch's diverging end.
3. **Track objects → Buffer stop** at the far end.
4. **Track building → Track ID**: register the spur at that station as **Outbound (O)**, with
   any free number the editor offers.
5. Optional, makes the test stronger: lay a second spur the same way and register it as **Inbound (I)**.
6. In the Iron Span panel, click **List TrackPlacer tracks**. Expect your spur(s) with a station
   track ID such as `SM-C-3-O`, not "(not linked to a station)".

## H. Export and play with Track Placer Play
1. Ctrl+F10, TrackPlacerEditor, **Export scene**. Name it `IronSpanSpike3`. It makes a zip in
   `Mods\TrackPlacer\Exports\`.
2. Install that zip through Unity Mod Manager (Mods tab, Install Mod), untick TrackPlacerEditor,
   restart the game.
3. In Ctrl+F10, TrackPlacerPlay should report 1 scene loaded. Load the career and check the spur
   is there and the switch throws.
4. Click **List TrackPlacer tracks** again. Same IDs as in G6 expected.

## I. Jobs use the new track
1. Stand at that station for a while (jobs generate when you're in the station area). Look at the
   job board for jobs whose start track is your Outbound spur. Wait a few in-game minutes or
   take a couple of jobs to let the board refresh if needed.
2. Click **Find jobs on TrackPlacer tracks**. It lists every current job that starts or ends on
   TrackPlacer track. Expect at least one.
3. Take one of those jobs. Its cars should be spawned on your spur. Couple up and drive it to the
   destination; validate and complete the job as normal.
4. If you made an Inbound spur: visit stations that send freight to this station, then use the
   button again and look for jobs that **end on** your Inbound spur.

Report: pass or fail for G, H, I, the track IDs shown, the job IDs found, and the
`[IronSpan]` / `[TrackPlacerPlay]` lines from Log.txt.
