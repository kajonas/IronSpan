# Chapter 2, round 1 tests (v0.3.1)

One game session, no restart needed after the first load. Exiting to the main menu and pressing Continue counts as a reload, not a restart.

## U. Load and panel (PASSED 2026-12-27)
1. Start the game and load your career.
2. You should see a message: "Chapter 2: Breaking Ground. A rockslide buried the ore chute at Iron Ore Mine East... Press Print on Heavy Industry at a Career Manager for your Work Order."
3. Press Ctrl+F10. The panel shows 0.3.0 and a new "Chapter 2: Breaking Ground" section: stage "1 of 3, blast the slide", Demolition charges `[ ]`, the three machinery lines `[later]`, and the stockpile line. The spike tools are now hidden behind "Show spike test tools".

## V. Work Order (PASSED 2026-12-27)
1. At any Career Manager, open Licenses, pick Heavy Industry and press Print.
2. Only the Work Order prints: no License Info sheet and no message.
3. The Work Order shows:
   - TO DO  Demolition charges: Harbor (HB) to Iron Ore Mine East (IME)
   - LATER  for Excavators and Mining trucks (from the Machine Factory) and Crane parts (from the Harbor)
   - LATER  Stockpile at the Steel Mill: opens when the chute is cleared
   - Iron ore and Coal lines say "later (1,200 t)" and "later (800 t)"; Stage says "1 of 3, blast the slide".
4. Keep the Work Order in your hotbar for the rest of the round.

## W. Map pin (PASSED 2026-12-27)
1. Open your handheld map. There's one magenta pin, on the Harbor. The survey pins are gone (the survey is complete).

## X. Charges job (PASSED 2026-12-27)
1. Go to the Harbor office. A job for 2 boxcars of Demolition Charges to IME should be on the board, needing Blasting Certificate.
   If it isn't there after a minute, press "Test: offer job here now" in the panel.
2. Take the job. The panel shows it as "taken".
3. Exit to the main menu, then Continue. The job booklet is back in your inventory (the game may hand you a fresh copy), the panel still shows the job as taken, and the two boxcars are still loaded.

## Y. Blast (PASSED 2026-12-27 on v0.3.7; tank car sound in v0.3.8 still to hear)
1. Before the blast: at IME-A1L, smooth granite boulders cover the green loader panel. Pulling its lever does nothing and shows "The loading dock controls are buried under the rockslide." The IME board offers no loading or unloading jobs.
2. Haul the charges to IME-A1L and turn the job in, or press "Test: complete next task". Message: "Go to the green loading dock control panel on track IME-A1L to set off the blast" (up to 5 times, 2 minutes apart).
3. Walk within about 60 m of the panel: "Stand back: blasting in 10 seconds", "3... 2... 1...", then the tank car explosion (fire and smoke), an orange flash, a loud bang that carries, and the boulders are gone.
4. Message: "The rockslide is blasted. Now bring excavators and mining trucks from the Machine Factory and crane parts from the Harbor..."
5. The Work Order in your hotbar updates by itself: charges DONE, the three machinery lines TO DO, Stage "2 of 3".
6. Handheld map: pins on the Machine Factory and the Harbor.

## Z. Machinery (PASSED 2026-12-27)
1. At the Machine Factory office, two jobs should be on the board: Excavators and Mining trucks to IME. At the Harbor, Crane parts to IME.
2. Haul one for real if you like, or use "Test: complete next task" for each.
3. After each, a message counts down the deliveries left. After the last: "The machinery is at Iron Ore Mine East and the chute is clear... Your Work Order lists the feeder stations."
4. The Work Order now lists the stockpile feeder stations, and the ore and coal lines read "0 of 1,200 t" and "0 of 800 t". Stage "3 of 3, stockpile". The pins are gone.

## Not in this round
Stockpile counting, Supply Priority, Unit Train, Hot Metal and its test box come in round 2. Prepare for removal with Chapter 2 jobs is also left for later, because it removes your career's Iron Span progress.

"Test: reset Chapter 2" puts Chapter 2 back to its start (rubble back, jobs withdrawn) if you want to run a step again.
