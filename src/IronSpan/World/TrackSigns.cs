using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DV.Signs;
using IronSpan.Core;
using IronSpan.Story;
using TMPro;
using UnityEngine;

namespace IronSpan.World
{
    /// <summary>
    /// Keith (2027-01-01): the MF D tracks have no track ID signs. Iron Span copies a vanilla MF yard track sign at runtime
    /// and stands one at each end of every MF D track, placed like the vanilla sign stands by its own track (same side
    /// distance, same distance in from the end, same height), on the side with the most room. Runtime only: nothing is
    /// saved, and without the mod the signs are gone.
    /// </summary>
    internal static class TrackSigns
    {
        private const string Yard = "MF", SubYard = "D";
        private static Coroutine _tick;
        private static readonly List<GameObject> _signs = new List<GameObject>();
        private static bool _done, _gaveUp;

        public static void OnSessionStart()
        {
            OnSessionEnd();
            _tick = Runner.Instance.StartCoroutine(Tick());
        }

        public static void OnSessionEnd()
        {
            if (_tick != null && Runner.Exists) Runner.Instance.StopCoroutine(_tick);
            _tick = null;
            foreach (var s in _signs) if (s != null) UnityEngine.Object.Destroy(s);
            _signs.Clear(); _done = false; _gaveUp = false;
        }

        private static IEnumerator Tick()
        {
            var wait = new WaitForSeconds(5f);
            while (true)
            {
                yield return wait;
                if (_gaveUp) continue;
                if (_done && _signs.All(s => s != null)) continue;
                try { Build(); }
                catch (Exception e) { Log.Warn("MF D track signs: " + e); _gaveUp = true; }
            }
        }

        private static Vector3[] Points(RailTrack rt) => rt.GetKinkedPointSet().points.Select(p => (Vector3)p.position).ToArray(); // absolute

        private static void Build()
        {
            foreach (var s in _signs) if (s != null) UnityEngine.Object.Destroy(s);
            _signs.Clear(); _done = false;
            var move = SiteMarkers.CurrentMove();
            var tracks = RailTrackRegistry.LogicToRailTrack.Where(kv => kv.Key?.ID?.yardId == Yard).ToList();
            var dTracks = tracks.Where(kv => kv.Key.ID.SignIDSubYardPart == SubYard).ToList();
            if (dTracks.Count == 0) return;
            var centre = Points(dTracks[0].Value).First();
            // Template: a vanilla MF track sign (not one of ours), nearest to the D tracks.
            var template = UnityEngine.Object.FindObjectsOfType<TrackSignHover>()
                .Where(h => h != null && h.trackID != null && !h.name.StartsWith("IronSpan") && ((h.transform.position - move) - centre).sqrMagnitude < 1500f * 1500f)
                .OrderBy(h => ((h.transform.position - move) - centre).sqrMagnitude).FirstOrDefault();
            if (template == null) return; // station not streamed in yet
            var all = RailTrackRegistry.LogicToRailTrack.Values.Distinct().Select(rt => (rt, pts: Points(rt))).ToList();

            // How the vanilla sign stands by its own track.
            Vector3 tAbs = template.transform.position - move;
            var own = all.OrderBy(a => a.pts.Min(p => Flat(p - tAbs))).First();
            int k = Enumerable.Range(0, own.pts.Length).OrderBy(i => Flat(own.pts[i] - tAbs)).First();
            float along = Along(own.pts, k);
            float total = Along(own.pts, own.pts.Length - 1);
            bool fromStart = along < total - along;
            float inFrom = Mathf.Clamp(fromStart ? along : total - along, 3f, 30f);
            Vector3 tan = Tangent(own.pts, k) * (fromStart ? 1f : -1f); // pointing into the track from its nearer end
            Vector3 right = Vector3.Cross(Vector3.up, tan);
            float lat = Mathf.Clamp(Mathf.Abs(Vector3.Dot(tAbs - own.pts[k], right)), 2.5f, 6f);
            float dy = tAbs.y - own.pts[k].y;
            Vector3 tf = Vector3.ProjectOnPlane(template.transform.forward, Vector3.up).normalized;
            float yaw = Vector3.SignedAngle(tan, tf, Vector3.up);
            float tSide = Mathf.Sign(Vector3.Dot(tAbs - own.pts[k], right));
            Log.Info($"MF track sign template '{template.name}' ({template.subYardID?.text}|{template.trackID?.text}) by {own.rt.name}: {lat:0.0} m to the side, {inFrom:0.0} m in from the end, {dy:0.0} m up, facing {yaw:0} deg.");

            var placed = new List<string>();
            foreach (var kv in dTracks)
            {
                var lt = kv.Key; var rt = kv.Value; var pts = Points(rt);
                float len = Along(pts, pts.Length - 1);
                for (int end = 0; end < 2; end++)
                {
                    float d = Mathf.Min(inFrom, len / 3f);
                    int i = IndexAt(pts, end == 0 ? d : len - d);
                    Vector3 p = pts[i];
                    Vector3 inward = Tangent(pts, i) * (end == 0 ? 1f : -1f);
                    Vector3 r = Vector3.Cross(Vector3.up, inward);
                    float best = -1f, side = 1f;
                    foreach (var s in new[] { tSide, -tSide })
                    {
                        Vector3 at = p + r * (s * lat);
                        float clear = all.Where(a => a.rt != rt).Select(a => a.pts.Min(q => Flat(q - at))).DefaultIfEmpty(99f).Min();
                        if (clear > best + 0.5f) { best = clear; side = s; }
                    }
                    if (best < 2.2f) { Log.Warn($"No room beside {lt.ID.FullDisplayID} ({(end == 0 ? "start" : "end")}) for a sign; skipped."); continue; }
                    Vector3 posAbs = p + r * (side * lat) + Vector3.up * dy;
                    float y = side == tSide ? yaw : -yaw;
                    var rot = Quaternion.LookRotation(Quaternion.AngleAxis(y, Vector3.up) * inward, Vector3.up);
                    var go = UnityEngine.Object.Instantiate(template.gameObject, posAbs + move, rot, rt.transform);
                    go.name = $"IronSpan_TrackSign_{lt.ID.TrackPartOnly}_{(end == 0 ? "a" : "b")}";
                    var h = go.GetComponent<TrackSignHover>();
                    if (h != null)
                    {
                        if (h.subYardID != null) h.subYardID.text = lt.ID.SignIDSubYardPart;
                        if (h.trackID != null) h.trackID.text = lt.ID.SignIDTrackPart;
                    }
                    foreach (var st in go.GetComponentsInChildren<SignText>(true)) st.enabled = false; // keep our texts
                    _signs.Add(go);
                    placed.Add($"{lt.ID.FullDisplayID} {(end == 0 ? "start" : "end")} at {posAbs.x:0},{posAbs.z:0} ({(side > 0 ? "right" : "left")} of the track looking in, clearance {best:0.0} m)");
                }
            }
            _done = true;
            Log.Info($"MF D track signs placed: {string.Join("; ", placed)}.");
        }

        private static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;
        private static float Along(Vector3[] pts, int k) { float s = 0; for (int i = 1; i <= k && i < pts.Length; i++) s += Vector3.Distance(pts[i - 1], pts[i]); return s; }
        private static int IndexAt(Vector3[] pts, float s) { float acc = 0; for (int i = 1; i < pts.Length; i++) { acc += Vector3.Distance(pts[i - 1], pts[i]); if (acc >= s) return i; } return pts.Length - 1; }
        private static Vector3 Tangent(Vector3[] pts, int i)
        {
            int a = Mathf.Max(0, i - 1), b = Mathf.Min(pts.Length - 1, i + 1);
            return Vector3.ProjectOnPlane(pts[b] - pts[a], Vector3.up).normalized;
        }
    }
}
