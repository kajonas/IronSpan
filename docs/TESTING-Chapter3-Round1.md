# Iron Span: Chapter 3 round 1 tests (v0.5.0): PASSED 30 Dec except AK (moved to round 2)

Install while the game is closed, then test in one running session. The mod panel (Ctrl+F10) has a
**Chapter 3: Fire in the Furnace** section with test buttons.

Before you start: Chapter 2 complete. If you don't own Hot Metal yet, buying it is test AG. If you already
own it, Chapter 3 starts as soon as the save loads.

## AG. Chapter 3 starts and Work Order 3 prints (PASSED 30 Dec, v0.5.0)
1. Load the save.
   - If you already own Hot Metal: a "Chapter 3: Fire in the Furnace" message appears and asks you to press Print on Hot Metal.
   - If not: buy Hot Metal at a Career Manager. The license, a Work Order and a message print together.
2. At a Career Manager, press **Print** on the owned Hot Metal row. Only the Work Order prints (no info sheet, no message).
3. The Work Order shows, one line each:
   - TO DO Refractory brick: Harbor (HB) to Steel Mill (SM)
   - LATER Charge the furnace (opens when the brick is delivered)
   - LATER Relight: 3 torpedo runs, furnace (SM-Z1O) to steel shop (SM-Z2P)
   - LATER First steel: slabs and billets to the Machine Factory (MF)
   - Top fields: Cryo oxygen and Scrap metal "later", Stage "1 of 4, reline the furnace".

## AH. Our spurs stay ours (PASSED 30 Dec, v0.5.0)
1. The panel's Chapter 3 section shows: furnace spur SM-Z1O about 124 m, steel shop spur SM-Z2P about 125 m,
   "kept out of vanilla jobs".
2. Optional: the spike tool "Check station job track pools" no longer lists SM-Z1O in the Steel Mill's pools.

## AI. Reline: the brick job (PASSED 30 Dec, v0.5.0)
1. The handheld map shows a magenta pin on the Harbor.
2. At the Harbor, a job for 3 boxcars of **Refractory Brick** to the Steel Mill is on the board (needs Hot Metal).
   Shortcut: "Test: offer job here now" while at HB.
3. Haul it to the Steel Mill and hand it in. It pays like a normal haul.
4. A message says the furnace is relined and asks for cryo oxygen and scrap metal. The Work Order shows the brick
   DONE and "Charge the furnace" TO DO. The Harbor pin is gone.
   Shortcut instead of hauling: "Test: complete next task".

## AJ. Charge: oxygen and scrap stockpile (PASSED 30 Dec, v0.5.0)
1. Lime green pins mark the cryo oxygen and scrap metal feeder stations (the Work Order names them).
2. Any completed job (vanilla or mod) delivering cryo oxygen or scrap metal to the Steel Mill adds to the count:
   a message shows the tonnes, the panel and Work Order update.
3. Shortcut: "Test: add 100 t cryo oxygen" / "Test: add 100 t scrap metal".
4. When one target is met, a message says only the other cargo is needed, and that cargo's pins stay while the met cargo's go.

## AK. Supply Priority for the furnace charge (SKIPPED: moved to round 2 with a clearer test, Keith 30 Dec)
1. With Heavy Industry owned, go to a feeder station that has no oxygen or scrap job to the Steel Mill on its board.
2. Within a few seconds a job appears: the longest train that fits, from 17 cars down to 6.
3. If it has 17 or more cars, its pay includes the Unit Train bonus (the log shows "Unit Train: job ...").
   This is the 17-car check carried over from Chapter 2.

## AL. Furnace charged (PASSED 30 Dec, v0.5.0)
1. Reach 200 t cryo oxygen and 600 t scrap metal (or use the add buttons).
2. A message says the furnace is charged and the torpedo runs come in the next build.
3. Green pins go, untaken Supply Priority jobs are withdrawn, the Work Order shows "Relight" TO DO and Stage "3 of 4".

## Carried over
- Prepare for removal with Iron Span jobs active: still to test once, at a point where losing Iron Span progress is acceptable.
