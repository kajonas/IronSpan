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
        private static readonly List<(Transform, Vector3, Quaternion)> _parts = new List<(Transform, Vector3, Quaternion)>();
        private static Junction _junction;
        private static VisualSwitch _visual;
        private static bool _gaveUp;

        public static void OnSessionStart()
        {
            OnSessionEnd();
            _tick = Runner.Instance.StartCoroutine(Tick());
        }

        public static void OnSessionEnd()
        {
            if (_tick != null && Runner.Exists) Runner.Instance.StopCoroutine(_tick);
            _tick = null; _parts.Clear(); _junction = null; _gaveUp = false;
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
            if (_parts.Count > 0)
            {
                if (_junction == null) { _parts.Clear(); return; }
                foreach (var (t, lp, lr) in _parts)
                {
                    if (t == null) continue;
                    var want = _junction.transform.TransformPoint(lp);
                    if ((t.position - want).sqrMagnitude > 0.25f) { t.position = want; t.rotation = _junction.transform.rotation * lr; Replay(_visual); }
                }
                return;
            }
            Vector3 at = FurnaceSwitchAbs + SiteMarkers.CurrentMove();
            var vs = UnityEngine.Object.FindObjectsOfType<VisualSwitch>()
                .Where(v => v != null && v.junction != null && (v.junction.position - at).sqrMagnitude < 9f)
                .OrderBy(v => (v.junction.position - at).sqrMagnitude).FirstOrDefault();
            if (vs == null) return; // not loaded yet
            var junction = vs.junction;
            var trigger = vs.transform;
            Vector3 fwd = TrackDirection(junction) ?? Vector3.ProjectOnPlane(junction.transform.forward, Vector3.up).normalized;
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            Vector3 jp = junction.position, sp = trigger.position;
            float lateral = Vector3.Dot(sp - jp, right);
            Vector3 centre = jp + Vector3.Dot(sp - jp, fwd) * fwd; // on the track centre line beside the stand

            // The stand is several sibling objects under the switch's root (trigger, lever model, sign...): take every
            // sibling on the stand's side, near it, that holds no junction or track.
            var root = trigger.parent;
            var parts = new List<Transform> { trigger };
            var report = new List<string>();
            if (root != null)
                foreach (Transform c in root)
                {
                    if (c == trigger) continue;
                    float lat = Vector3.Dot(c.position - jp, right);
                    float d = Vector2.Distance(new Vector2(c.position.x, c.position.z), new Vector2(sp.x, sp.z));
                    bool track = c.GetComponentInChildren<Junction>(true) != null || c.GetComponentInChildren<RailTrack>(true) != null;
                    bool take = !track && d < 4f && Mathf.Sign(lat) == Mathf.Sign(lateral) && Mathf.Abs(lat) > 1.2f;
                    report.Add($"{c.name} (d {d:F1}, lat {lat:F1}{(track ? ", track" : "")}{(take ? ", MOVED" : "")})");
                    if (take) parts.Add(c);
                }
            // The stand's model lives under the switch's "Graphical" object (with the blades and sleepers): take each
            // piece there whose drawn shape sits beside the trigger, on the stand's side.
            var graphical = root != null ? root.Find("Graphical") : null;
            if (graphical != null) CollectNear(graphical, sp, jp, right, lateral, parts, report, 0);
            Log.Info($"Furnace spur switch '{Path(root)}': parts {string.Join("; ", report)}.");

            // Turn the stand half round about the track centre beside it: it ends up mirrored on the other side.
            var turn = Quaternion.AngleAxis(180f, Vector3.up);
            Vector3 np0 = centre + turn * (sp - centre);
            float dy = (Ground(np0) ?? sp.y) - (Ground(sp) ?? sp.y);
            _parts.Clear();
            foreach (var t in parts)
            {
                Vector3 np = centre + turn * (t.position - centre); np.y = t.position.y + dy;
                Quaternion nr = turn * t.rotation;
                t.position = np; t.rotation = nr;
                _parts.Add((t, junction.transform.InverseTransformPoint(np), Quaternion.Inverse(junction.transform.rotation) * nr));
            }
            _junction = junction; _visual = vs;
            Replay(vs);
            Log.Info($"Moved the furnace spur switch stand ({parts.Count} part(s)) to the other side of the track (lateral {lateral:F1} m, clearance there {Clearance(np0):F1} m).");
        }


        /// <summary>Adds the pieces under <paramref name="t"/> whose drawn shape is centred near the stand (beside the
        /// trigger, away from the track); descends into pieces that also cover the track.</summary>
        private static void CollectNear(Transform t, Vector3 sp, Vector3 jp, Vector3 right, float lateral, List<Transform> parts, List<string> report, int depth)
        {
            foreach (Transform c in t)
            {
                var rs = c.GetComponentsInChildren<Renderer>(true);
                if (rs.Length == 0) continue;
                var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
                float lat = Vector3.Dot(b.center - jp, right);
                float d = Vector2.Distance(new Vector2(b.center.x, b.center.z), new Vector2(sp.x, sp.z));
                bool near = d < 3f && Mathf.Sign(lat) == Mathf.Sign(lateral) && Mathf.Abs(lat) > 1.2f && b.size.x < 4f && b.size.z < 4f;
                report.Add($"{new string('>', depth + 1)}{c.name} (d {d:F1}, lat {lat:F1}, size {b.size.x:F1}x{b.size.z:F1}{(near ? ", MOVED" : "")})");
                if (near) { parts.Add(c); continue; }
                if (depth < 3 && c.childCount > 0 && b.size.magnitude > 4f) CollectNear(c, sp, jp, right, lateral, parts, report, depth + 1);
            }
        }

        /// <summary>Show the switch's lever and sign for its current setting again (they showed the other setting
        /// after the move until the first throw).</summary>
        private static void Replay(VisualSwitch vs)
        {
            if (vs == null) return;
            try
            {
                // Jump the stand's animation straight to the end for the junction's current branch (the game only
                // plays it when the switch is thrown, so a branch set at load can leave it showing the other one).
                var a = vs.animator; var j = vs.junction;
                if (a == null || j == null) return;
                bool forward = vs.invertDirection ? j.selectedBranch == 1 : j.selectedBranch == 0;
                a.enabled = true;
                a.SetFloat("speed", forward ? 2f : -2f);
                a.Play("junction", 0, forward ? 1f : 0f);
                a.Update(0f);
                Runner.Instance.StartCoroutine(DisableLater(a));
            }
            catch (Exception e) { Log.Warn($"Refreshing the switch stand's look: {e.Message}"); }
        }

        private static IEnumerator DisableLater(Animator a)
        {
            yield return new WaitForSeconds(2f);
            if (a != null) a.enabled = false;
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
