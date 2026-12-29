# Chapter 2, round 2 tests (v0.4.0)

Install happens while the game is closed; then one session covers everything. Start from a save where stage 3 (stockpile) is open, e.g. your current retest after test Z. Ctrl+F10 opens the panel.

## AA. Panel and pins (PASSED 2026-12-27)
1. The Chapter 2 panel shows a new line "Iron ore 0 of 1,200 t · coal 0 of 800 t" and two new buttons, "Test: add 500 t ore" and "Test: add 500 t coal".
2. Handheld map: lime green pins (white ring) on the four feeder stations: Iron Ore Mine East and West (ore), Coal Mine South and East (coal). No magenta pins.
3. The Hot Metal row appears in the test boxes list (one box per Iron Span license).

## AB. Supply Priority (passed on 10-car jobs; 17-car version carried to Chapter 3 testing)
1. Go to a feeder station (IME is easiest). Within a few seconds of arriving, if no ore job to the Steel Mill is on the board already, Iron Span adds one: 17 hopper cars of iron ore to the Steel Mill (the longest train that fits, down to 10), paying the Unit Train bonus at 17 or more. IME's longest track may fit only 16. Log: "Supply Priority: added a IronOre job at IME".
2. Do the same at a coal mine if you're nearby (optional).

## AC. Real haul counts (PASSED 2026-12-27)
1. Take any iron ore or coal job to the Steel Mill (the Supply Priority one, or a vanilla one) and complete it.
2. Message: "Steel Mill stockpile: N t of iron ore (N of 1,200 t)". The Work Order in your hotbar updates its ore line.

## AD. Unit Train (PASSED 2026-12-27)
1. At a feeder station (IME, IMW, CMS or CME), press "Test: offer unit train here" (17 cars; v0.4.8). The panel shows the job ID and its pay; the log shows the pay before and after the +25% bonus (17 or more cars of one cargo). The booklet on the board shows the higher number.

## AE. Targets and completion (PASSED 2026-12-27)
1. Press "Test: add 500 t ore" three times. After the third: message "The iron ore target is met; only coal is needed now". The ore feeder pins (IME, IMW) go; coal pins stay. Any untaken Supply Priority ore job is withdrawn.
2. Press "Test: add 500 t coal" twice. Message: "Chapter 2 complete ... The Hot Metal license is now on sale at the Career Manager." All green pins are gone. Work Order stage reads "complete".

## AF. Hot Metal (PASSED 2026-12-27)
1. At a Career Manager, Hot Metal (200,000) is on sale, with its IRON HM icon. Buy it.
2. Its license booklet prints. (Its own order and the torpedo jobs come with Chapter 3.)
3. Reload the save: Hot Metal is still owned.

"Test: reset Chapter 2" starts the chapter over if you need to repeat anything.
