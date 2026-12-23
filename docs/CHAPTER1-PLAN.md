# Chapter 1 "The Survey": build plan (vertical slice)

From the storyline: an old inspection caboose sits at City West. The player buys the
**Surveyor** license, hauls the **Survey Caboose** to five marked sites (Kestrel Gorge Viaduct,
Iron Ore Mine East loading dock, Steel Mill rolling-mill dock, Machine Factory heavy crane,
Goods Factory coating shed) and stops 60 s at each to record a reading. Finishing makes
**Heavy Industry** (needs Hazmat 1) and **Blasting Certificate** (needs Hazmat 2) purchasable.

The slice builds the parts every later chapter reuses: mod licenses, a mod-owned car role,
chapter progress, and removal for all of them.

## Steps

1. **Mod licenses in the Career Manager.** Register Surveyor, Heavy Industry and Blasting
   Certificate as real job licenses (cloned from a vanilla license for the booklet, icon and
   prefabs), so they are bought at the vanilla Career Manager like any other license.
   - Gates: Surveyor is purchasable once every vanilla license is owned; the two Chapter 1
     licenses once Chapter 1 is complete and Hazmat 1 / Hazmat 2 is owned. A dev switch in the
     panel skips the "all vanilla licenses" gate for testing.
   - Save: the Save Guard strips Iron Span license ids from the vanilla license list on every
     save and keeps them under the `ironSpan` key, then re-grants them on load (same pattern as
     Molten Iron cargo). Vanilla ignores unknown license ids anyway, so removal stays clean.
   - Prices from the storyline: Surveyor 50k, Heavy Industry 200k, Blasting Certificate 150k.
2. **Survey Caboose.** When Surveyor is bought, spawn a vanilla caboose at City West and record
   its car id as the "Survey Caboose" role in the save. The role is a data mapping, so a custom
   car can replace the vanilla caboose later. (Reskin comes later.)
3. **Survey sites and readings.** Five sites, each a point and radius on the map. A reading is
   recorded when the Survey Caboose stands still within the site radius for 60 s. A short
   on-screen message confirms each reading. Progress (for example 2 of 5) shows in the panel.
   - The four station sites use spots at those stations. The **viaduct site location is a
     placeholder** until we pick the exact gap near the Military Base.
4. **Chapter complete.** At 5 of 5, Chapter 1 is marked complete, a message says Heavy Industry
   and Blasting Certificate are now available, and they become purchasable.
5. **Prepare for removal** grows to cover this: take back Iron Span licenses, delete the Survey
   Caboose if Iron Span spawned it, and keep the track rule from the removal check.

## Not in this slice (later)
- Career Manager letters and printed work orders at station offices.
- The Infrastructure Survey map overlay (broken sites on the station and world maps).
- Caboose reskin, and the license abilities themselves (Unit Train, Supply Priority,
  Demolition Charges), which belong to Chapter 2.

## Testing
A test plan (docs/TESTING-Chapter1.md) comes with the build: buy Surveyor, find the caboose at
City West, record readings, finish the chapter, buy a Chapter 1 license, save and reload, then
Prepare for removal.
