# Chapter 1 test plan (v0.1.4)

Use your test career. Track Placer Play and IronSpanSpike3 can stay on; the editor stays off.
The Iron Span panel (Ctrl+F10, Operation Iron Span, sliders icon) now has a **Chapter 1: The
Survey** section.

Your test career doesn't own every vanilla license, so for testing tick
**Surveyor** under "Test: put a license on sale without its requirements" (v0.1.11: one box per
Iron Span license; tick Heavy Industry or Blasting Certificate the same way if you lack Hazmat 1/2). Give yourself
money with DV Utilities if needed (Surveyor costs $50,000).

## J. Buy Surveyor at the Career Manager
1. Go to any Career Manager (station office). Open **Licenses** and scroll to the end.
   Expect three new licenses: **Surveyor** (for sale), **Heavy Industry** and
   **Blasting Certificate** (locked).
2. Press print on Surveyor: the info booklet should print with its name and description.
3. Buy Surveyor. Expect the license booklet to print, and a message on screen saying an old
   inspection caboose waits at City West, with its track.
4. In the panel: Surveyor shows **owned**, Chapter 1 shows **Readings 0 of 5** and the Survey
   Caboose's car number.

## K. Save, reload, licenses kept
1. Save and exit, restart the game and load.
2. Expect Surveyor still owned (panel and Career Manager), the booklet still where you left it,
   and Chapter 1 still at 0 of 5 with the same caboose.

## L. Record a real reading
1. Fetch the Survey Caboose from City West with a loco.
2. The panel lists each site with the caboose's distance. Take it to the nearest one (they're
   at the loading docks of Iron Ore Mine East, Steel Mill, Machine Factory, Goods Factory, and
   a placeholder spot at the Military Base for the viaduct).
3. Stop within about 100 m of the site and wait. A message says to hold still; after 60 s,
   "Reading recorded ... 1 of 5". Messages at 40 and 20 seconds left show it is still recording; moving the caboose shows "Reading interrupted".

## M. Finish the chapter (shortcut)
1. Press **"Test: record next reading"** until 5 of 5. On the last one, a message says the survey
   is complete.
2. At the Career Manager, Heavy Industry is for sale if you own Hazmat 1, and Blasting
   Certificate if you own Hazmat 2. Buy one. Save and reload: still owned.

## N. Prepare for removal
1. Press **Prepare for removal**. Expect: the Survey Caboose deleted, Iron Span licenses removed
   and their price refunded, then save.
2. Untick Operation Iron Span, restart, load. The Career Manager shows only vanilla licenses,
   nothing missing or broken; money includes the refund.
3. Tick Iron Span back on afterwards (the career starts Chapter 1 fresh, which is expected).

Report pass or fail for J to N, and anything that looks odd (wrong text, missing booklet, errors).

## O. DVRA Survey Order (v0.1.4)
1. At a Career Manager, select **Surveyor** (owned) and press **Print**. Expect a **Survey Order**
   paper instead of the info sample: caboose number, "Delivered to: City West, track ...",
   "Readings: n of 5", and the five sites marked DONE or OPEN.
2. Record a reading (or use the test button). The order you're holding should redraw with the new
   DONE line. If it doesn't, it will after a reload; tell me which.
3. Save and reload: the order is still there and correct.
4. On a fresh career, buying Surveyor prints the order together with the license.
