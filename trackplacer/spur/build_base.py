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
    t = {"id": uuid.uuid4().hex, "created": "2027-01-01T05:10:00.0000000Z", "a": anchors[0]["p"], "b": anchors[-1]["p"],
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

def s_of(p):
    best = min(range(len(pts)), key=lambda i: math.dist((pts[i][1], pts[i][3]), (p[0], p[2])))
    a = pts[max(0, best-1)]; b = pts[min(len(pts)-1, best+1)]
    fx, fz = b[1]-a[1], b[3]-a[3]; L = math.hypot(fx, fz)
    return a[0] + ((p[0]-a[1])*fx + (p[2]-a[3])*fz)/L * (b[0]-a[0])/L
