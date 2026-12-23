# Removal check: what happens to a save when the track mod is removed

Goal: Iron Span must be removable with no impact on vanilla. Its track ships as a separate
TrackPlacer scene mod (like `IronSpanSpike3`). This test finds out what a player's save looks
like after they remove that scene mod, and what **Prepare for removal** must do about track.

## Results (2026-12-23)

| Test | Result |
|---|---|
| R1. Remove everything, no cars on mod track | **Passed**: spur and switch gone, original main line back and drivable, all cars kept. Log: "Rail track hashes match". (A taken but unvalidated job was missing, which is normal vanilla behaviour: such jobs aren't saved.) |
| R2. Car on spur, Track Placer Play kept | **As predicted**: only the car on the spur was lost; all other cars kept. |
| R3. Car on spur, everything removed | **As predicted (the danger is real)**: log "Exception occurred while trying to load cars. Deleting all cars/jobs so game state is clean!" (IndexOutOfRange in InstantiateCarFromSavegame). The game showed "your ongoing order had to be cancelled" and moved the player to the nearest station. Restored from backup. |

**Rule for Iron Span:** before removal, **no car may stand on Iron Span track**, or the
player can lose every car and job. Prepare for removal must therefore:
1. abandon all Iron Span jobs;
2. find every car on Iron Span track (TrackPlacer track of the Iron Span scene) and either
   move it to a free vanilla track nearby or, for cars that exist only for Iron Span, delete it;
3. refuse to finish (and say which cars are left) if any car can't be moved;
4. save.
The uninstall note must say: run Prepare for removal, then remove Iron Span, its track scene mod,
and Track Placer Play if nothing else needs it. Removing only the scene mod while keeping Track
Placer Play is forgiving (only cars on mod track are lost), but we shouldn't rely on it.

## What the game code says (read before testing)
- Vanilla saves every car under a key tied to a fingerprint of all track (`Cars#<hash>`). If the
  fingerprint changed, vanilla would load **no cars at all**. TrackPlacer avoids that: it takes
  the fingerprint before adding its own track, so the fingerprint is the same with or without
  the scene. Expected: no problem for cars on vanilla track.
- A car standing **on mod track** is saved with a track number that only exists while the scene
  is loaded. Without it:
  - if **Track Placer Play is still installed**, it skips just that car (a safety patch of its own);
  - if Track Placer Play is **also removed**, vanilla hits an error, and its fallback is to
    **delete all cars and all jobs** in the save.
- So the likely rule for us: before removal, no car may stand on Iron Span track. That's what
  this test confirms.

## Before you start: back up the career
1. Exit the game.
2. Copy the folder `C:\Users\jonas\AppData\LocalLow\Altfuture\Derail Valley\Users` to your
   Desktop (name it `Users-backup`). Test R3 will damage the save on purpose, and this copy
   puts it back.

Start each test with the game closed. "Tick" and "untick" mean the On/Off box in Ctrl+F10;
after changing ticks, exit and restart the game.

## R1. Remove everything, no cars on mod track (the normal case)
1. Ticks: TrackPlacerPlay **on**, IronSpanSpike3 **on**, TrackPlacerEditor **off**. Load the career.
2. Make sure nothing stands on our spur or on the main line between the two vanilla switches
   around our switch. Leave a few cars elsewhere, and take one job and leave it taken.
3. Note what you have (for example "DE2 at the Steel Mill office, 3 flatcars on SM-B4O, job
   SM-XX-01 taken"). Save and exit.
4. Untick **IronSpanSpike3** and **TrackPlacerPlay**. Restart and load.
5. Check: the spur and our switch are gone, the original main line is back and drivable, and
   all your cars and the taken job are still there.
6. Tick both back on, restart, load. The spur should be back.

## R2. Car on mod track, Track Placer Play still installed
1. Ticks as in R1 step 1. Load. Park a car (any car, or the DE2) on the spur and walk away.
   Save and exit.
2. Untick **IronSpanSpike3** only (keep TrackPlacerPlay on). Restart and load.
3. Check: the car that was on the spur is gone, and every other car and the taken job are
   still there.

## R3. Car on mod track, everything removed (the dangerous case)
1. Restore your backup first (exit the game, delete the `Users` folder, copy `Users-backup`
   back and rename it `Users`), so the car from R2 is on the spur again. Or repeat R2 step 1.
2. Untick **IronSpanSpike3** and **TrackPlacerPlay**. Restart and load.
3. Check: expected result is that **all** cars and jobs are gone. Look, then exit.
4. Restore your backup again, as in step 1, and tick both mods back on.

Report: what you saw in R1, R2 and R3 (just "cars and job still there" or "gone" is enough).
After each load, tell me, and I'll read the log myself.

## What the results decide
- **Prepare for removal** must make sure no car stands on Iron Span track: move vanilla cars to
  a vanilla track (or delete cars that only exist for Iron Span jobs), abandon Iron Span jobs,
  then save.
- The mod's uninstall note must say: run Prepare for removal first, then remove Iron Span, its
  scene mod, and Track Placer Play if no other mod needs it.
