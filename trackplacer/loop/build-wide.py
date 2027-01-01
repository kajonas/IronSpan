"""MF girder passing loop (Chapter 4, Keith 2027-01-01): vanilla 'Road 14' (1176 m main line south of MF) is replaced by
placed track with a junc-left at Keith's loop start mark (s 27, heading south) and a junc-right at his loop end mark
(s 381, heading north), and a loop 4.5 m EAST of the main line (left looking south). Nothing goes past the end mark."""
import json, math, uuid, re
pts = []; on = False
for line in open('crane_geometry.txt'):
    if re.search(r"track 'Road 14' id", line): on = True; continue
    if on and re.match(r"  (track|junction)", line): break
    m = re.match(r"\s+s\s+([\d.]+)\s+([\d.-]+), ([\d.-]+), ([\d.-]+)\s+yaw ([\d.-]+)", line)
    if on and m: pts.append(tuple(map(float, m.groups())))
# unwrap yaw so interpolation never crosses the +-180 seam
for i in range(1, len(pts)):
    y = pts[i][4]
    while y - pts[i-1][4] > 180: y -= 360
    while y - pts[i-1][4] < -180: y += 360
    pts[i] = pts[i][:4] + (y,)
LEN = pts[-1][0]
def fwd(y): return (math.sin(math.radians(y)), math.cos(math.radians(y)))
def right(y): return (math.cos(math.radians(y)), -math.sin(math.radians(y)))
def at(s):
    for a, b in zip(pts, pts[1:]):
        if a[0] <= s <= b[0]:
            f = (s - a[0]) / (b[0] - a[0]); return [a[i] + f * (b[i] - a[i]) for i in range(1, 5)]
    raise ValueError(s)
def grade_at(s, d=4.0): return (at(min(LEN, s + d))[1] - at(max(0, s - d))[1]) / (2 * d)   # dy/ds going south
def anchor(p, yin, lin, yout, lout, gin=0.0, gout=0.0):
    fi = fwd(yin); fo = fwd(yout)
    return {"p": [round(p[0], 4), round(p[1], 4), round(p[2], 4)],
            "h1": [round(-fi[0] * lin, 4), round(-gin * lin, 4), round(-fi[1] * lin, 4)],
            "h2": [round(fo[0] * lout, 4), round(gout * lout, 4), round(fo[1] * lout, 4)]}
def bez(anchors, n=60):
    out = []
    for a, b in zip(anchors, anchors[1:]):
        P0 = a["p"]; P1 = [a["p"][i] + a["h2"][i] for i in range(3)]; P3 = b["p"]; P2 = [b["p"][i] + b["h1"][i] for i in range(3)]
        for k in range(n + 1):
            t = k / n; out.append([(1-t)**3*P0[i] + 3*(1-t)**2*t*P1[i] + 3*(1-t)*t*t*P2[i] + t**3*P3[i] for i in range(3)])
    return out
def track(anchors, **kw):
    p = bez(anchors); L = sum(math.dist(a, b) for a, b in zip(p, p[1:]))
    a = [p[0][0], p[0][2]]; b = [p[-1][0], p[-1][2]]; c = math.dist(a, b); mid = p[len(p)//2]
    dx, dz = b[0]-a[0], b[1]-a[1]; sag = -((mid[0]-a[0])*dz-(mid[2]-a[1])*dx)/c if c > 0 else 0
    R = (c*c/4 + sag*sag)/(2*abs(sag)) if abs(sag) > 1e-4 else 100000.0
    t = {"id": uuid.uuid4().hex, "created": "2027-01-01T05:40:00.0000000Z", "a": anchors[0]["p"], "b": anchors[-1]["p"],
         "sagitta": round(sag, 5), "radius": round(min(R, 100000.0), 3), "length": round(L, 4), "railType": "Rail_050", "baseType": "Gravel_050",
         "style": "ballast", "age": 0.0, "overlay": "", "overlayWidth": 0.0, "clearVegetation": True, "yardId": "", "subYard": "", "number": "", "trackType": "",
         "anchors": anchors, "bump": 0.0, "cantMm": 0.0, "handle": 0.3333, "terrain": False, "terrainWidth": 3.5, "terrainSlope": 10.0, "terrainMaxHeight": 8.0}
    t.update(kw); return t, p
def main_piece(s0, s1, p0=None, p1=None, step=8.0):
    """Main line from s0 to s1 (south), following the vanilla points; p0/p1 override the exact end positions."""
    ss = [s0]
    while ss[-1] + step < s1 - step / 2: ss.append(ss[-1] + step)
    ss.append(s1)
    anc = []
    for i, s in enumerate(ss):
        x, y, z, yaw = at(s); g = grade_at(s)
        if i == 0 and p0: x, y, z = p0
        if i == len(ss) - 1 and p1: x, y, z = p1
        lin = (s - ss[i-1]) / 3 if i > 0 else 0.3; lout = (ss[i+1] - s) / 3 if i < len(ss) - 1 else 0.3
        anc.append(anchor((x, y, z), yaw, lin, yaw, lout, g, g))
    return track(anc)

def junction_ends(pos, yaw, grade, left):
    """Through and diverge leg ends of a TrackPlacer junction (24 m legs, diverge 1.833 m at 7.58 deg)."""
    p = -math.atan(max(-0.1, min(0.1, grade)))
    def tr(lx, lz):
        y = -lz * math.sin(p); z = lz * math.cos(p)  # pitch about local x
        f = fwd(yaw); r = right(yaw)
        return (pos[0] + r[0]*lx + f[0]*z, pos[1] + y, pos[2] + r[1]*lx + f[1]*z)
    return tr(0, 24.0), tr(-1.833 if left else 1.833, 24.0), (yaw - 7.58 if left else yaw + 7.58)

S1, S2 = 27.0, 381.0           # loop start switch (Keith's start mark) and far switch points (Keith's end mark)
x1, y1, z1, yaw1 = at(S1); g1 = grade_at(S1)
x2, y2, z2, yawS2 = at(S2); yaw2 = (yawS2 + 180) % 360; g2 = -grade_at(S2)
T1, D1, dy1 = junction_ends((x1, y1, z1), yaw1, g1, left=True)          # heading south, loop to the east (left)
T2, D2, dy2 = junction_ends((x2, y2, z2), yaw2, g2, left=False)         # heading north, loop to the east (right)
print("start switch", [round(v, 2) for v in (x1, y1, z1)], "yaw", round(yaw1, 2), "grade %.4f" % g1)
print("far switch", [round(v, 2) for v in (x2, y2, z2)], "yaw", round(yaw2, 2), "grade %.4f" % g2)

def s_of(p):
    best = min(range(len(pts)), key=lambda i: math.dist((pts[i][1], pts[i][3]), (p[0], p[2])))
    a = pts[max(0, best-1)]; b = pts[min(len(pts)-1, best+1)]
    fx, fz = b[1]-a[1], b[3]-a[3]; L = math.hypot(fx, fz)
    return a[0] + ((p[0]-a[1])*fx + (p[2]-a[3])*fz)/L * (b[0]-a[0])/L
def offset_pt(s, off):
    x, y, z, yaw = at(s); r = right(yaw)
    return (x - r[0]*off, y, z - r[1]*off)          # minus right = left = east (looking south)
SP = 10.0                       # Keith (2027-01-01): bend the loop out further east, as room provides
TH = math.radians(7.58); RC = 250.0
LC = RC * TH                     # easing curve back to parallel (angle falls linearly over LC)
GC = sum(math.tan(TH * (1 - (k + 0.5) / 200)) * LC / 200 for k in range(200))   # offset gained on the easing curve
sD1 = s_of(D1); sD2 = s_of(D2)
LS = (SP - 1.833 - GC) / math.tan(TH)                                          # straight run at 7.58 deg after the switch
def off(s):
    """Lateral offset east of the main at main station s (rises from the start switch, falls to the far switch)."""
    def rise(u):                 # u = metres past the diverge leg end
        if u <= 0: return 1.833 + u * math.tan(TH)
        if u <= LS: return 1.833 + u * math.tan(TH)
        if u <= LS + LC:
            n = 100; v = u - LS; return 1.833 + LS * math.tan(TH) + sum(math.tan(TH * (1 - (k + 0.5) / n * v / LC)) * v / n for k in range(n))
        return SP
    return min(rise(s - sD1), rise(sD2 - s))
ss = [sD1]
while ss[-1] + 6 < sD2 - 3: ss.append(ss[-1] + 6)
ss.append(sD2)
P = [offset_pt(s, off(s)) for s in ss]
P[0] = D1; P[-1] = D2
def hd(i):
    if i == 0: return dy1
    if i == len(P) - 1: return (dy2 + 180) % 360
    a, b = offset_pt(ss[i] - 0.5, off(ss[i] - 0.5)), offset_pt(ss[i] + 0.5, off(ss[i] + 0.5)); return math.degrees(math.atan2(b[0]-a[0], b[2]-a[2]))
loop_anc = []
for i in range(len(P)):
    g = g1 if i == 0 else (-g2 if i == len(P)-1 else grade_at(ss[i]))
    lin = math.dist(P[i], P[i-1]) / 3 if i > 0 else 0.3; lout = math.dist(P[i], P[i+1]) / 3 if i < len(P) - 1 else 0.3
    loop_anc.append(anchor(P[i], hd(i), lin, hd(i), lout, g, g))
print("transition: straight %.1f m, easing %.1f m (gain %.2f m); parallel from s %.1f to %.1f" % (LS, LC, GC, sD1 + LS + LC, sD2 - LS - LC))
tL, pL = track(loop_anc, terrain=True, terrainMaxHeight=3.0, terrainWidth=3.5, yardId="MF", subYard="Z", number="02", trackType="P")
tA, pA = main_piece(0.0, S1, p1=(x1, y1, z1))
tB, pB = main_piece(s_of(T1), s_of(T2), p0=T1, p1=T2)
tC, pC = main_piece(S2, LEN, p0=(x2, y2, z2))

# checks: tightest radius and clearance of the loop from the main
hs = [math.degrees(math.atan2(q[0]-p[0], q[2]-p[2])) for p, q in zip(pL[::3], pL[3::3])]
ds = [math.dist((p[0], p[2]), (q[0], q[2])) for p, q in zip(pL[::3], pL[3::3])]
rmin = min(d / math.radians(abs(b - a)) if abs(b - a) > 1e-6 else 1e9 for a, b, d in zip(hs, hs[1:], ds))
main_xz = [(p[0], p[2]) for p in pA + pB + pC]
sep = [min(math.dist((p[0], p[2]), q) for q in main_xz[::2]) for p in pL]
clear = [s_of(p) for p, d in zip(pL, sep) if d >= 3.6]
print("loop length %.1f m, tightest radius %.0f m, clear of the main (3.6 m) from s %.1f to %.1f = %.1f m" % (tL["length"], rmin, min(clear), max(clear), max(clear) - min(clear)))
print("A %.1f  B %.1f  C %.1f (vanilla %.1f)" % (tA["length"], tB["length"], tC["length"], LEN))
dev = max(min(math.dist((q[1], q[3]), (p[0], p[2])) for p in pA + pB + pC) for q in pts if not (S1 < q[0] < S1 + 24 or S2 - 24 < q[0] < S2))
print("max deviation of rebuilt main from vanilla Road 14: %.3f m" % dev)
devy = max(abs(min(pA + pB + pC, key=lambda p: math.dist((q[1], q[3]), (p[0], p[2])))[1] - q[2]) for q in pts)
print("max height deviation: %.3f m" % devy)
print("C end", tC["b"], "vanilla end", pts[-1][1:4], "A start", tA["a"], "vanilla start", pts[0][1:4])
print("leg gaps: T1->B %.3f  T2->B %.3f  D1->loop %.3f  D2->loop %.3f" % (math.dist(T1, tB["a"]), math.dist(T2, tB["b"]), math.dist(D1, tL["a"]), math.dist(D2, tL["b"])))

lay = json.load(open('layout-before-loop.json'))
lay["tracks"] += [tA, tB, tC, tL]
for pos, yaw, g, prefab in (((x1, y1, z1), yaw1, g1, "junc-left"), ((x2, y2, z2), yaw2, g2, "junc-right")):
    lay["switches"].append({"id": uuid.uuid4().hex, "prefab": prefab, "position": [round(pos[0], 4), round(pos[1], 4), round(pos[2], 4)], "yaw": round(yaw, 2),
                            "grade": round(g, 5), "selectedBranch": 0, "age": -1.0, "covered": False, "switchId": "", "terrain": False,
                            "terrainWidth": 3.5, "terrainSlope": 10.0, "terrainMaxHeight": 8.0, "leverSkin": 0})
mid = at(LEN / 2)
lay["removedVanilla"].append({"id": uuid.uuid4().hex, "name": "Road 14", "mid": [round(mid[0], 3), round(mid[1], 4), round(mid[2], 3)]})
TAG = "ironspan_clear_loop_"
lay["vegetationMasks"] = [m for m in lay["vegetationMasks"] if not m["id"].startswith(TAG)]
acc = 0.0; n = 0
for a, b in zip(pL, pL[1:]):
    acc += math.dist(a, b)
    if acc >= 10.0:
        acc = 0.0; n += 1
        h = math.degrees(math.atan2(b[0]-a[0], b[2]-a[2]))
        lay["vegetationMasks"].append({"id": "%s%02d" % (TAG, n), "position": [round(b[0], 3), round(b[1], 3), round(b[2], 3)], "radius": 9.0, "yaw": round(h, 2)})
print(n, "vegetation masks along the loop")
json.dump(lay, open('layout-with-wide-loop.json', 'w'), indent=2)
print("loop track id", tL["id"], "tracks", len(lay["tracks"]))
worst = sorted(((min(math.dist((q[1], q[3]), (p[0], p[2])) for p in pA + pB + pC), q[0]) for q in pts), reverse=True)[:6]
print("worst deviations (m, s):", [(round(d, 3), s) for d, s in worst])
rs = []
for i,(a,b,d) in enumerate(zip(hs, hs[1:], ds)):
    r = d / math.radians(abs(b - a)) if abs(b - a) > 1e-6 else 1e9
    rs.append((r, round(s_of(pL[i*3]),1)))
print(sorted(rs)[:8])
# main line radius near there

# Keep every track/switch id of the installed layout: replace only the loop's shape and add the loop masks.
live = json.load(open('live.json'))
lt = [t for t in live["tracks"] if t.get("yardId") == "MF" and t.get("subYard") == "Z" and t.get("number") == "02"]
assert len(lt) == 1, len(lt)
keep = {k: lt[0][k] for k in ("id", "created")}
lt[0].update(tL); lt[0].update(keep)
live["vegetationMasks"] = [m for m in live["vegetationMasks"] if not m["id"].startswith(TAG)] + [m for m in lay["vegetationMasks"] if m["id"].startswith(TAG)]
json.dump(live, open('layout-with-wide-loop.json', 'w'), indent=2)
print("kept loop id", keep["id"], "masks", len(live["vegetationMasks"]))
