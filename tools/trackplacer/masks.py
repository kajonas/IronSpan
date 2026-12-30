"""Adds square vegetation masks along the Iron Span spurs (SM-Z1O, SM-Z2P) and around the furnace and steel shop."""
import json, math, sys, uuid
src, dst = sys.argv[1], sys.argv[2]
d = json.load(open(src))
def bez(p0, c0, c1, p1, t):
    u = 1 - t
    return [u**3*p0[i] + 3*u*u*t*c0[i] + 3*u*t*t*c1[i] + t**3*p1[i] for i in range(3)]
def samples(track, step):
    a = track['anchors']; pts = []
    for i in range(len(a) - 1):
        p0 = a[i]['p']; p1 = a[i+1]['p']
        c0 = [p0[k] + a[i]['h2'][k] for k in range(3)]; c1 = [p1[k] + a[i+1]['h1'][k] for k in range(3)]
        for j in range(200): pts.append(bez(p0, c0, c1, p1, j/200))
    pts.append(a[-1]['p'])
    out = [pts[0]]; acc = 0
    for i in range(1, len(pts)):
        acc += math.dist(pts[i][::2], pts[i-1][::2])
        if acc >= step: out.append(pts[i]); acc = 0
    if out[-1] is not pts[-1]: out.append(pts[-1])
    return out
def heading(a, b): return math.degrees(math.atan2(b[0]-a[0], b[2]-a[2]))
TAG = 'ironspan_clear_'
masks = [m for m in d['vegetationMasks'] if not m['id'].startswith(TAG)]
def add(name, p, r, yaw):
    masks.append({'id': TAG + name, 'position': [round(p[0], 3), round(p[1], 3), round(p[2], 3)], 'radius': r, 'yaw': round(yaw, 2)})
spurs = {'z1o': '815095335b5f4f1bb20389e6b12c0bc2', 'z2p': 'aed1e79123ab4238b5432f9f8b152632'}
for name, tid in spurs.items():
    t = next(x for x in d['tracks'] if x['id'] == tid)
    s = samples(t, 10.0)
    for i, p in enumerate(s):
        q = s[min(i+1, len(s)-1)] if i < len(s)-1 else s[i-1]
        h = heading(p, q) if i < len(s)-1 else heading(q, p)
        add(f'{name}_{i:02d}', p, 11.0, h)
# Building clearings, in the buffer's frame: fwd = into the buffer, right = +x.
def local(buf, x, z):
    h = math.radians(buf['yaw'] + 180.0)   # buffer yaw points back into the track
    fx, fz = math.sin(h), math.cos(h); rx, rz = math.cos(h), -math.sin(h)
    p = buf['position']
    return [p[0] + rx*x + fx*z, p[1], p[2] + rz*x + fz*z], buf['yaw'] + 180.0
bufs = {round(b['position'][0]): b for b in d['buffers']}
fb = bufs[7607]; sb = bufs[8065]
p, y = local(fb, -26.0, -4.0); add('furnace', p, 50.0, y)
p, y = local(fb, -15.0, -52.0); add('furnace_tower', p, 12.0, y)
p, y = local(sb, -30.0, -36.0); add('shop', p, 44.0, y)
# Around the furnace spur switch and the vanilla switch just before it (Keith, 2026-12-30: a shrub there hid our stand).
fsw = next((s for s in d['switches'] if abs(s['position'][0] - 7559.64) < 1 and abs(s['position'][2] - 6981.22) < 1), None)
if fsw:
    a = math.radians(fsw['yaw'])
    for name, back, r in (('furnace_switch', 0.0, 10.0), ('furnace_switch_vanilla', 14.0, 12.0)):
        add(name, [fsw['position'][0] - back*math.sin(a), fsw['position'][1], fsw['position'][2] - back*math.cos(a)], r, fsw['yaw'])
# Around the steel shop switch (the main line there and the spur's start).
sw = next((s for s in d['switches'] if abs(s['position'][0] - 8003.6) < 1 and abs(s['position'][2] - 7483.0) < 1), None)
if sw: add('shop_switch', [sw['position'][0] + 9*math.sin(math.radians(sw['yaw'])), sw['position'][1], sw['position'][2] + 9*math.cos(math.radians(sw['yaw']))], 14.0, sw['yaw'])
d['vegetationMasks'] = masks
json.dump(d, open(dst, 'w'), indent=2)
print(len([m for m in masks if m['id'].startswith(TAG)]), 'masks;', 'switch found' if sw else 'switch NOT found')
