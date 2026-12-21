# Spike 2: custom cargo on a vanilla hopper

Goal: prove that Iron Span can put its own cargo (Molten Iron, a Custom Cargo pack shipped
inside the mod) into a vanilla hopper, that the cargo comes back after save and load, and
that removing the mod never makes the hopper disappear from your save.

Why this matters: vanilla saves a car's cargo as a number and silently deletes any car whose
number it doesn't recognise. So Iron Span writes cargo-carrying cars as **empty** in the vanilla
car list and remembers their cargo in its own `ironSpan` key, then reloads the cargo after load.

Needs: Custom Cargo and Iron Span both on. Use your test career (back up saves first).
The panel is the same as before: Ctrl+F10, Mods, expand **Operation Iron Span**. There's a new
**Cargo spike** section.

## D. Load and round trip
1. Load the test career. In the panel, check the cargo line says **Molten Iron registered**.
   If it says NOT registered, stop and send me Log.txt.
2. Walk to an **empty open hopper** (the coal/ore type), within 30 m. Yard tracks at a coal
   or iron mine usually have some.
3. Click **Load Molten Iron into nearest empty hopper**. Expect a status line naming the car,
   and the hopper now shows a load (placeholder: it looks like iron ore for now). The car's
   cargo label or the remote should say **Molten Iron**. Panel: *Cars carrying Iron Span cargo: 1*.
4. Note the car number. Save. Log.txt must now show
   `[IronSpan] Wrote 'ironSpan' to save (... mod cargo cars 1).` If it says `mod cargo cars 0`, stop: that's a fail.
   Quit to the main menu, load the same save.
5. Expect: same car is loaded again, panel count is 1, and Log.txt has
   `[IronSpan] Restored mod cargo into 1 of 1 car(s).`

## E. Mod off: the hopper must survive
1. Untick Iron Span in Ctrl+F10 (Custom Cargo stays on). Restart the game.
   (Any save or autosave from here on is fine: since v0.0.3 Iron Span keeps guarding saves until you leave the session.)
2. Load the save. Go find the car from D.
3. Expect: **the hopper still exists, and it's empty.** (If the car is gone, that's a fail.)
4. Save, then turn Iron Span back on, restart, load.
5. Expect: the hopper is loaded with Molten Iron again (Iron Span remembered it).

## F. Prepare for removal
1. With Iron Span on and the save loaded, click **Prepare for removal**.
2. Expect: the hopper is emptied right away, panel count 0. Save.
3. Quit to menu and load again. Expect *not in this save*, count 0, hopper empty.

Report pass/fail for D, E, F, plus any `[IronSpan]` or `[DVCustomCargo]` lines and red errors from Log.txt.
