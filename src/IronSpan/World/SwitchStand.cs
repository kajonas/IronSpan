using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using IronSpan.Core;
using IronSpan.Story;
using UnityEngine;

namespace IronSpan.World
{
    /// <summary>
    /// Moves the switch stand of the furnace spur switch (Keith, 2026-12-30): seen from the yard it hid behind the
    /// vanilla stand of the switch in front of it. The stand goes to the other side of the track when there is room
    /// (as clear of every track as it was where the game put it), else 3 m farther out on its own side. Runtime only:
    /// nothing is saved, the track files are unchanged, and without the mod the stand is back where it was.
    /// </summary>
    internal static class SwitchStand
    {
        // The furnace spur switch as placed in the TrackPlacer layout (absolute world position).
        private static readonly Vector3 FurnaceSwitchAbs = new Vector3(7559.64f, 131.98f, 6981.22f);
        private const float OutwardShift = 3f;

        private static Coroutine _tick;
        private static Transform _stand;
        private static Junction _junction;
        private static Vector3 _targetLocal; // relative to the junction
        private static Quaternion _targetRot;
        private static bool _gaveUp;

        public static void OnSessionStart()
        {
            OnSessionEnd();
            _tick = Runner.Instance.StartCoroutine(Tick());
        }

        public static void OnSessionEnd()
        {
            if (_tick != null && Runner.Exists) Runner.Instance.StopCoroutine(_tick);
            _tick = null; _stand = null; _junction = null; _gaveUp = false;
        }

        private static IEnumerator Tick()
        {
            var wait = new WaitForSeconds(5f);
            while (true)
            {
                yield return wait;
                if (_gaveUp) continue;
                try { Keep(); }
                catch (Exception e) { Log.Warn($"Moving the furnace spur switch stand: {e.Message}"); _gaveUp = true; }
            }
        }

        private static void Keep()
        {
            if (_stand != null)
            {
                var j = _junction;
                if (j == null) { _stand = null; return; }
                var want = j.transform.TransformPoint(_targetLocal);
                if ((_stand.position - want).sqrMagnitude > 0.25f) { _stand.position = want; _stand.rotation = j.transform.rotation * _targetRot; }
                return;
            }
            Vector3 at = FurnaceSwitchAbs + SiteMarkers.CurrentMove();
            var vs = UnityEngine.Object.FindObjectsOfType<VisualSwitch>()
                .Where(v => v != null && v.junction != null && (v.junction.position - at).sqrMagnitude < 9f)
                .OrderBy(v => (v.junction.position - at).sqrMagnitude).FirstOrDefault();
            if (vs == null) return; // not loaded yet
            var junction = vs.junction;
            // VisualSwitch sits on the stand's trigger; move the whole stand (its topmost part that isn't the junction
            // or something shared with the track).
            var stand = vs.transform;
            while (stand.parent != null && stand.parent != junction.transform && !junction.transform.IsChildOf(stand.parent)
                   && stand.parent.GetComponentsInChildren<VisualSwitch>(true).Length == 1 && stand.parent.GetComponent<RailTrack>() == null)
                stand = stand.parent;
            Log.Info($"Furnace spur switch stand: moving '{Path(stand)}' (trigger '{vs.name}', junction '{Path(junction.transform)}'); parts: " +
                     string.Join(", ", stand.GetComponentsInChildren<Transform>(true).Take(12).Select(t => t.name)));
            if (stand == junction.transform || junction.transform.IsChildOf(stand))
            {
                Log.Warn($"The furnace spur switch stand '{stand.name}' carries the junction itself; left where it is.");
                _gaveUp = true; return;
            }

            Vector3 fwd = TrackDirection(junction) ?? Vector3.ProjectOnPlane(junction.transform.forward, Vector3.up).normalized;
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            Vector3 jp = junction.position, sp = stand.position;
            float lateral = Vector3.Dot(sp - jp, right);
            float oldClear = Clearance(sp);

            Vector3 mirrored = sp - 2f * lateral * right;
            Vector3 outward = sp + Mathf.Sign(lateral) * OutwardShift * right;
            float mirClear = Clearance(mirrored), outClear = Clearance(outward);
            bool useMirror = mirClear >= 1.9f; // Keith (2026-12-30): there is room on the other side; keep it 1.9 m+ from any track centre
            Vector3 np = useMirror ? mirrored : outward;
            Quaternion nr = useMirror ? Quaternion.AngleAxis(180f, Vector3.up) * stand.rotation : stand.rotation;
            float dy = sp.y - (Ground(sp) ?? sp.y);
            np.y = (Ground(np) ?? sp.y) + dy;

            stand.position = np; stand.rotation = nr;
            _stand = stand; _junction = junction;
            _targetLocal = junction.transform.InverseTransformPoint(np);
            _targetRot = Quaternion.Inverse(junction.transform.rotation) * nr;
            Log.Info($"Moved the furnace spur switch stand '{stand.name}' {(useMirror ? "to the other side of the track" : $"{OutwardShift:F0} m farther out")}: " +
                     $"clearance was {oldClear:F1} m, other side {mirClear:F1} m, outward {outClear:F1} m (lateral {lateral:F1} m).");
        }

        private static string Path(Transform t) => t == null ? "-" : (t.parent == null ? t.name : Path(t.parent) + "/" + t.name);

        /// <summary>The direction of the track through the junction (from the in-branch track's nearest segment).</summary>
        private static Vector3? TrackDirection(Junction j)
        {
            var pts = j.inBranch?.track?.GetKinkedPointSet()?.points;
            if (pts == null || pts.Length < 2) return null;
            Vector3 jp = j.position; float best = float.MaxValue; Vector3? dir = null;
            for (int i = 1; i < pts.Length; i++)
            {
                Vector3 a = (Vector3)pts[i - 1].position + SiteMarkers.CurrentMove(), b = (Vector3)pts[i].position + SiteMarkers.CurrentMove();
                float d = DistXZ(jp, a, b);
                if (d < best) { best = d; dir = Vector3.ProjectOnPlane(b - a, Vector3.up).normalized; }
            }
            return dir;
        }

        /// <summary>Horizontal distance from a point to the nearest track centre line nearby.</summary>
        private static float Clearance(Vector3 p)
        {
            float best = float.MaxValue;
            foreach (var rail in RailTrackRegistry.LogicToRailTrack.Values)
            {
                if (rail == null) continue;
                var pts = rail.GetKinkedPointSet()?.points;
                if (pts == null || pts.Length < 2) continue;
                for (int i = 1; i < pts.Length; i++)
                {
                    Vector3 a = (Vector3)pts[i - 1].position + SiteMarkers.CurrentMove(), b = (Vector3)pts[i].position + SiteMarkers.CurrentMove();
                    best = Mathf.Min(best, DistXZ(p, a, b));
                }
            }
            return best;
        }

        private static float DistXZ(Vector3 p, Vector3 a, Vector3 b)
        {
            var p2 = new Vector2(p.x, p.z); var a2 = new Vector2(a.x, a.z); var b2 = new Vector2(b.x, b.z);
            var ab = b2 - a2; float t = ab.sqrMagnitude < 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(p2 - a2, ab) / ab.sqrMagnitude);
            return (p2 - (a2 + t * ab)).magnitude;
        }

        private static float? Ground(Vector3 w)
        {
            foreach (var t in Terrain.activeTerrains)
            {
                if (t == null || t.terrainData == null) continue;
                var tp = t.transform.position; var size = t.terrainData.size;
                if (w.x < tp.x || w.z < tp.z || w.x > tp.x + size.x || w.z > tp.z + size.z) continue;
                return t.SampleHeight(w) + tp.y;
            }
            return null;
        }
    }
}
