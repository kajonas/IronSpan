# Spike 1: save key test

Goal: prove that Iron Span can keep its data under one key (`ironSpan`) in a vanilla
career save, that the data survives save and load, and that the save stays healthy when
the mod is off or removed.

Open the Iron Span panel with **Ctrl+F10** (Unity Mod Manager), then **Mods** tab, then
click **Operation Iron Span** to expand it. Messages also go to
`DerailValley_Data\Managed\UnityModManager\Log.txt` (lines start with `[IronSpan]`).

**Before you start:** back up your saves, or start a throwaway career for testing.
Saves live in `%USERPROFILE%\AppData\LocalLow\Altfuture\Derail Valley\`.

## A. Round trip
1. Start the game, load a career save (or start a new one).
2. Open the panel. Expect: *not in this save (new state)*, loads 1.
3. Click **Bump test counter** three times (counter 3). Save the game from the pause menu.
4. Quit to the main menu, load the same save again.
5. Expect: *found in this save*, loads 2, saves 1, test counter 3.

## B. Mod turned off (vanilla with our key in the save)
1. In the UMM Mods tab, untick Iron Span (or delete `Mods\IronSpan`) and restart the game.
2. Load the save from A. Drive a little, take a job, save, quit to menu, load again.
3. Expect: everything behaves normally. No errors in Log.txt that mention ironSpan.
4. Turn Iron Span back on, restart, load the save.
5. Expect: *found in this save*, test counter still 3 (vanilla kept our key untouched).

## C. Prepare for removal
1. With Iron Span on, load the save. Click **Prepare for removal**, then save the game.
2. Quit to the menu and load the save again.
3. Expect: *not in this save (new state)*. The save now holds no Iron Span data.

Report back: pass or fail for A, B and C, plus any `[IronSpan]` or red error lines from Log.txt.
