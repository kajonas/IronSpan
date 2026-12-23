# Spike 3: job destination on TrackPlacer track

Goal: prove that track we add with TrackPlacer can be part of vanilla jobs, so the Kestrel
Gorge Viaduct and Site K-7 can have real job destinations.

## Status (2026-12-23)

| Test | Result |
|---|---|
| G. Build a test spur | **Passed** (built by Claude by editing the layout file, see below) |
| I. Jobs can use the new track | **Passed** (2026-12-23): vanilla job SM-SL-24 (Shunting Load, SM to HB) ended on SM-Z1O; Keith loaded the cars, parked them on the spur, and the job completed and paid |
| H. Run it as a scene mod without the editor | **Passed** (2026-12-23): Track Placer Play loaded 1 scene (3 tracks, 1 switch, 1 removed vanilla track, terrain cache included); spur drivable, ground level, SM-Z1O still in the job pool |

### What we built
- **Where:** the Steel Mill's south-west entry, on the single line between the first two vanilla
  switches, with the spur branching **left** (facing north-east) into the open field.
- **How:** placing switches by hand in the editor was slow and confusing, so Claude wrote the
  track straight into TrackPlacer's working file, `Mods\TrackPlacer\placed_tracks.json`, while
  the game was closed. Keith's own cuts (split twice, middle removed) stayed as the starting point.
  The original file is backed up as `placed_tracks.before-ironspan-switch.json` in the same folder.
- **Pieces:**
  - a left-hand switch (`junc-left`, 24 m) about 10 m past the first vanilla switch;
  - the two short main-line pieces either side of it, reshaped so the line stays smooth
    (tightest curve about 250 m), because that stretch bends slightly;
  - a 124 m spur that curves 30° left (radius 160 m) away from the main line, then runs straight
    to a buffer stop. The ground under it is levelled by TrackPlacer.
- **Track ID:** the spur is registered at the Steel Mill as **SM-Z1O** (Outbound).
- **First try, fixed:** the first version put the switch right before the second vanilla switch,
  which also branches left, so our spur ran through it. Moving the switch back and curving the
  spur harder fixed it. Keith drove a DE2 both ways on the main line and up and down the spur
  with no problems.

### What the tests showed
- **List TrackPlacer tracks:** 3 TrackPlacer tracks; the spur shows as `SM-Z1O`, 124 m.
  (TrackPlacer renames a track once it's linked to a station, so v0.0.6 of the button now finds
  those too.)
- **Check station job track pools** (new in v0.0.7): the Steel Mill has 5 outbound tracks
  and SM-Z1O is one of them, so the vanilla job generator can pick it.
- **Find jobs on TrackPlacer tracks:** 0 of 11 jobs so far. That's expected rather than a fault.
  For each new job the game picks one outbound track at random and skips any track without
  enough free length for the whole train. Steel Mill jobs run 3 to 20 cars, and our spur is
  short, so it only wins with small trains and some luck.
- **Why that's good enough:** Iron Span's story jobs won't rely on that luck. The mod will create
  its own jobs aimed directly at its own tracks.

- **Forced test job (v0.0.8):** the dev button **Generate jobs on our track (test)** steers the
  generator onto our track for 30 seconds. It produced SM-SL-24, a shunting load job whose cars
  end on SM-Z1O. Keith ran it to completion: the game accepted our spur as the job's destination
  and paid out. v0.0.9 also adds **Abandon my active jobs (test)**.
- Tip: a job is abandoned by dropping its **booklet** (the one you get after validating) into a
  station office bin or dumpster. The loose job sheet doesn't count.

### Lessons for later track work
- Claude can write TrackPlacer layouts directly, which is much faster than the radio editor.
  Keith's part is: save and exit the game, let Claude write, start again and check it in game.
- TrackPlacer switches are 24 m long and have no curve, so they need a fairly straight stretch.
  Check which way the nearby vanilla switches branch before choosing a spot.

## Next steps

1. **Done: test H.** Keith exported the scene from the editor (`Mods\TrackPlacer\Exports\IronSpanSpike3.zip`, installed as `Mods\IronSpanSpike3`), which also carries the terrain cache. Original plan: Claude packages the spur as its own
   small scene mod (`IronSpanSpike3`: `Info.json`, `layout.json`, `map_manifest.json`) from
   the working file, so the export menu isn't needed. Keith then unticks TrackPlacerEditor in
   Ctrl+F10, restarts, and checks:
   - TrackPlacerPlay reports the scene loaded;
   - the switch and spur are there and drivable;
   - **List TrackPlacer tracks** and **Check station job track pools** still show SM-Z1O.

   Two things to watch: the editor saves a terrain cache when it exports, which a hand-built
   package won't have, so the ground under the spur may not be levelled. If so, Keith does one
   normal export from the editor instead. Also check that the vanilla piece TrackPlacer removed
   ("Road 19") stays removed when only Play is running.
2. **Removal check for track.** Vanilla saves car positions against a hash of all track
   (`Cars#<hash>`). With the scene mod removed, the hash changes. Test what happens to a save
   made with the spur installed and then loaded without it, with a car parked on the spur and
   with none. The result decides what **Prepare for removal** must do with track (for example,
   move vanilla cars off mod track first). This is required for the "removable with no impact"
   rule.
3. **Close Spike 3** and record it in the architecture doc: track as a separate TrackPlacer
   scene mod, station-linked Track IDs, Iron Span jobs aimed at its own tracks.
4. **Chapter 1 vertical slice.** With all three risky parts proven (save key, custom cargo,
   job track), start the first playable chapter (Survey): its story jobs created by the mod,
   and the licenses it unlocks at the end, using the patterns from the spikes.

---

## Original test plan (kept for reference)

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

1. Put a new switch into an existing track. TrackPlacer switches don't cut into track by
   themselves: they snap to a **free track end**. Placed in the middle of a track, a switch just
   sits on top of it. So first make a gap:
   - **Track building → Change tracks → Split track**: aim at the existing track and click. The
     radio says *Original track (gets converted)*; that's expected. Split it twice, about 40 m apart.
     Pick a plain lead or siding, not a numbered yard track, so you don't disturb vanilla track IDs.
   - **Remove**: aim at the short middle piece and click to delete it. You now have two free ends.
   - **Switches → Lay switches**, pick a type, aim at one free end. The radio shows
     *Snaps to: Switch start*; the mouse wheel cycles which end of the switch snaps. Click to place.
   - **Track building → Lay tracks → Single track → Ballast**: join the switch's through end to the
     other free end (both ends snap), so the original line is whole again.
   - If a switch lands on top of a track by mistake: **Remove**, aim at the new switch, click.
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
