"""MF girder staging spur (Chapter 4, Keith 2027-01-01): replaces the girder loop. Switch on the main line south of MF at
Keith's spur start mark (main 'Road 14' s 245, heading north), diverging EAST (right, heading north); R200 right curve,
then straight to a bumper at Keith's end mark. Track ID MF-Z2P (type P). Built from the installed layout: the loop and its
two switches go, the three main-line pieces become two, and track slots/ids are kept where possible."""
import json, math, uuid, re
src = open('build_base.py').read()
exec(src)
EN = (2558.63965, 159.1894, 10376.0645)   # Keith's spur end mark (ground)
SS = 245.0                                # Keith's spur start mark on the main line (3.8 m off the centre)
R = 200.0; NP = 3
x0, y0, z0, ys = at(SS); yn = (ys + 180) % 360; g = -grade_at(SS)      # heading north, grade going north
T, D, dyaw = junction_ends((x0, y0, z0), yn, g, left=False)           # right = east when heading north
def arcpt(deg):   # right-hand curve from D, heading dyaw -> dyaw+deg
    c = (D[0] + right(dyaw)[0] * R, D[2] + right(dyaw)[1] * R)
    r = right(dyaw + deg); return (c[0] - r[0] * R, c[1] - r[1] * R)
def miss(t):
    P = arcpt(t); f = fwd(dyaw + t); v = (EN[0] - P[0], EN[2] - P[1]); return v[0] * f[1] - v[1] * f[0]
lo, hi = 0.0, 80.0
for _ in range(60):
    mid = (lo + hi) / 2
    if (miss(lo) > 0) == (miss(mid) > 0): lo = mid
    else: hi = mid
turn = (lo + hi) / 2; y2 = dyaw + turn; P2 = arcpt(turn); f2 = fwd(y2)
Ls = (EN[0] - P2[0]) * f2[0] + (EN[2] - P2[1]) * f2[1]
BUF = 1.5                                  # bumper this far short of the mark
Ls -= BUF
P3 = (P2[0] + f2[0] * Ls, P2[1] + f2[1] * Ls)
arcL = R * math.radians(turn); total = arcL + Ls
yD = D[1]; yE = EN[1]; gs = (yE - yD) / total
def yat(d): return yD + gs * d
piece = turn / NP; k = 4.0 / 3.0 * math.tan(math.radians(piece) / 4) * R
anc = []
for i in range(NP + 1):
    p = arcpt(piece * i); d = R * math.radians(piece * i); h = dyaw + piece * i
    gi = g if i == 0 else gs
    anc.append(anchor((p[0], yat(d), p[1]), h, 0.3 if i == 0 else k, h, k if i < NP else Ls / 3, gi, gi))
anc.append(anchor((P3[0], yat(total), P3[1]), y2, Ls / 3, y2, 0.3, gs, gs))
tS, pS = track(anc, terrain=True, terrainMaxHeight=3.0, terrainWidth=3.5, yardId="MF", subYard="Z", number="02", trackType="P")
tN, pN = main_piece(0.0, s_of(T), p1=T)          # main north of the switch (through leg end -> MF)
tSo, pSo = main_piece(SS, LEN, p0=(x0, y0, z0))  # main south of the switch
# checks
hs = [math.degrees(math.atan2(q[0]-p[0], q[2]-p[2])) for p, q in zip(pS[::3], pS[3::3])]
ds = [math.dist((p[0], p[2]), (q[0], q[2])) for p, q in zip(pS[::3], pS[3::3])]
rmin = min(d / math.radians(abs(b - a)) if abs(b - a) > 1e-6 else 1e9 for a, b, d in zip(hs, hs[1:], ds))
main_xz = [(p[0], p[2]) for p in pN + pSo]
sep = [min(math.dist((p[0], p[2]), q) for q in main_xz[::2]) for p in pS]
acc = 0.0; clear_from = None
for i, (p, sd) in enumerate(zip(pS, sep)):
    if i: acc += math.dist(pS[i-1], p)
    if clear_from is None and sd >= 3.6: clear_from = acc
print("switch at main s %.1f (%.2f, %.2f, %.2f) heading %.2f, grade %.4f (junc-right)" % (SS, x0, y0, z0, yn, g))
print("spur: R%.0f right %.1f deg (%.0f m) then straight %.0f m; spur track %.1f m, +24 m switch leg = %.1f m from the switch" % (R, turn, arcL, Ls, tS["length"], tS["length"] + 24))
print("clear of the main (3.6 m) %.1f m into the spur track -> standing room %.1f m (bumper margin 2 m)" % (clear_from, tS["length"] - clear_from - 2))
print("grade %.2f%% rising to the bumper (%.2f -> %.2f); tightest radius %.0f m; bumper (%.2f, %.2f) yaw %.2f" % (gs*100, yD, yE, rmin, P3[0], P3[1], (y2+180) % 360))
print("main pieces: north %.1f m, south %.1f m; leg gaps T %.3f D %.3f" % (tN["length"], tSo["length"], math.dist(T, tN["b"]), math.dist(D, tS["a"])))
dev = max(min(math.dist((q[1], q[3]), (p[0], p[2])) for p in pN + pSo) for q in pts if not (SS - 24 < q[0] < SS))
print("max deviation of rebuilt main from vanilla: %.3f m" % dev)

live = json.load(open('live.json'))
ids = {t["id"]: i for i, t in enumerate(live["tracks"])}
A, B, C, L = "804bbe43", "a6bd794a", "d11d6d65", "efe567a5"
slot = {p: next(i for t, i in ids.items() if t.startswith(p)) for p in (A, B, C, L)}
def put(p, t, keep_id_from):
    old = live["tracks"][slot[p]]; t = dict(t); t["id"] = [x for x in ids if x.startswith(keep_id_from)][0]; t["created"] = old["created"]; live["tracks"][slot[p]] = t
put(A, tN, A); put(B, tSo, B); put(C, tS, L)
del live["tracks"][slot[L]]
assert slot[L] == len(live["tracks"])      # the loop was the last track, so no other slot moves
# switches: drop the loop's two, add the spur switch; bumper; vegetation masks along the spur
old_sw = [s for s in live["switches"] if (abs(s["position"][0] - 2316.38) < 0.5 and abs(s["position"][2] - 10256.63) < 0.5) or (abs(s["position"][0] - 2376.98) < 0.5 and abs(s["position"][2] - 9907.91) < 0.5)]
assert len(old_sw) == 2
live["switches"] = [s for s in live["switches"] if s not in old_sw]
live["switches"].append({"id": uuid.uuid4().hex, "prefab": "junc-right", "position": [round(x0, 4), round(y0, 4), round(z0, 4)], "yaw": round(yn, 2),
                         "grade": round(g, 5), "selectedBranch": 0, "age": -1.0, "covered": False, "switchId": "", "terrain": False,
                         "terrainWidth": 3.5, "terrainSlope": 10.0, "terrainMaxHeight": 8.0, "leverSkin": 0})
live["buffers"].append({"id": uuid.uuid4().hex, "position": [round(P3[0], 4), round(yat(total), 4), round(P3[1], 4)], "yaw": round((y2 + 180) % 360, 2)})
TAG = "ironspan_clear_spur_"
live["vegetationMasks"] = [m for m in live["vegetationMasks"] if not m["id"].startswith(TAG) and not m["id"].startswith("ironspan_clear_loop_")]
acc = 0.0; n = 0
for a, b in zip(pS, pS[1:]):
    acc += math.dist(a, b)
    if acc >= 10.0:
        acc = 0.0; n += 1
        live["vegetationMasks"].append({"id": "%s%02d" % (TAG, n), "position": [round(b[0], 3), round(b[1], 3), round(b[2], 3)], "radius": 9.0,
                                        "yaw": round(math.degrees(math.atan2(b[0]-a[0], b[2]-a[2])), 2)})
live["vegetationMasks"].append({"id": TAG + "bumper", "position": [round(P3[0], 3), round(yat(total), 3), round(P3[1], 3)], "radius": 14.0, "yaw": round(y2, 2)})
json.dump(live, open('layout-with-spur.json', 'w'), indent=2)
print(n + 1, "masks; tracks", len(live["tracks"]), "switches", len(live["switches"]), "buffers", len(live["buffers"]))

# Keith (2027-01-01): D3 and D5 get real track ids (parking, no vanilla jobs): MF-D3P, MF-D5P.
live = json.load(open('layout-with-spur.json'))
live["vanillaTrackIds"] = [x for x in live["vanillaTrackIds"] if not (x.get("yardId") == "MF" and x.get("subYard") == "D")] + [
    {"name": "[Y]_[MF]_[--]", "mid": [2302.5, 159.38, 10864.0], "yardId": "MF", "subYard": "D", "number": "3", "trackType": "P"},
    {"name": "[Y]_[MF]-[--]", "mid": [2311.0, 159.38, 10833.0], "yardId": "MF", "subYard": "D", "number": "5", "trackType": "P"}]
json.dump(live, open('layout-final.json', 'w'), indent=2)
