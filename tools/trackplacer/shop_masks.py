"""Clear the bushes where the girder crane workshop, slabs and sparks stand (left of MF-Z1P, past the girder stack)."""
import json, math, sys
src, dst = sys.argv[1], sys.argv[2]
d = json.load(open(src))
B = (2224.0647, 10476.8926); Y = 159.38; yaw = -37.13
f = (math.sin(math.radians(yaw)), math.cos(math.radians(yaw))); r = (f[1], -f[0])
TAG = 'ironspan_clear_crane_shop_'
d['vegetationMasks'] = [m for m in d['vegetationMasks'] if not m['id'].startswith(TAG)]
i = 0
for x in (-10.0, -26.0):
    for z in (-58.0, -74.0, -90.0, -104.0):
        w = (B[0] + x*r[0] + z*f[0], B[1] + x*r[1] + z*f[1])
        d['vegetationMasks'].append({'id': f'{TAG}{i:02d}', 'position': [round(w[0],3), Y, round(w[1],3)], 'radius': 10.0, 'yaw': yaw}); i += 1
json.dump(d, open(dst, 'w'), indent=2)
print(i, 'shop masks')
