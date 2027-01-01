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

            // The hover part ("SignAnchor") is only the plate: the post is a sibling under the sign's own root, so copy
            // the smallest ancestor that still is just this sign (no track, station or other sign in it, under 8 m).
            Transform root = template.transform;
            var chain = new List<string> { root.name };
            while (root.parent != null)
            {
                var up = root.parent;
                if (up.GetComponentInChildren<RailTrack>(true) != null || up.GetComponentInParent<StationController>() != null && up.GetComponent<StationController>() != null) break;
                if (up.GetComponentsInChildren<TrackSignHover>(true).Length > 1) break;
                var rs = up.GetComponentsInChildren<Renderer>(true);
                if (rs.Length == 0 || rs.Length > 12) break;
                var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
                if (b.size.magnitude > 12f) break;
                root = up; chain.Add(up.name);
            }
            int rcount = root.GetComponentsInChildren<Renderer>(true).Length;
            Log.Info($"MF track sign copy root: {string.Join(" <- ", chain)} ({rcount} renderer(s): {string.Join(", ", root.GetComponentsInChildren<Renderer>(true).Select(r => r.name))}).");

            // If the post isn't part of what we copy (a separate or shared object), copy the vanilla post meshes that stand
            // right under the plate, keeping their pose relative to the plate.
            var extra = new List<(Mesh mesh, Material[] mats, Vector3 lp, Quaternion lr, Vector3 ls)>();
            var rootRs = root.GetComponentsInChildren<Renderer>(true);
            float rootMinY = rootRs.Length > 0 ? rootRs.Min(r => r.bounds.min.y) : root.position.y;
            Vector3 anchorW = template.transform.position;
            if (rootMinY > anchorW.y - 1.0f)
            {
                foreach (var mr in UnityEngine.Object.FindObjectsOfType<MeshRenderer>())
                {
                    if (mr == null || mr.transform.IsChildOf(root)) continue;
                    var bb = mr.bounds;
                    if (new Vector2(bb.center.x - anchorW.x, bb.center.z - anchorW.z).magnitude > 1.0f) continue;
                    if (bb.min.y > anchorW.y - 1.0f || bb.max.y < anchorW.y - 1.0f || bb.size.y > 6f || bb.size.x > 1.5f || bb.size.z > 1.5f) continue;
                    var mf = mr.GetComponent<MeshFilter>();
                    if (mf == null || mf.sharedMesh == null) continue;
                    extra.Add((mf.sharedMesh, mr.sharedMaterials, root.InverseTransformPoint(mr.transform.position), Quaternion.Inverse(root.rotation) * mr.transform.rotation, mr.transform.lossyScale));
                }
                Log.Info($"MF track sign post: not part of the copied sign; copying {extra.Count} post mesh(es) found under it: {string.Join(", ", extra.Select(e => e.mesh.name))}.");
            }

            // How the vanilla sign stands by its own track.
            Vector3 tAbs = root.position - move;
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
            Vector3 tf = Vector3.ProjectOnPlane(root.forward, Vector3.up).normalized;
            float yaw = Vector3.SignedAngle(tan, tf, Vector3.up);
            float tSide = Mathf.Sign(Vector3.Dot(tAbs - own.pts[k], right));
            Log.Info($"MF track sign template '{template.name}' ({template.subYardID?.text}|{template.trackID?.text}) by {own.rt.name}: {lat:0.0} m to the side, {inFrom:0.0} m in from the end, {dy:0.0} m up, facing {yaw:0} deg.");

            // Keith (2027-01-01): the track between D2 and D4 has no station name in the game; it gets a "D 3" sign so
            // players can find it (it's the planned second staging track).
            var entries = dTracks.Select(kv => (rt: kv.Value, id: kv.Key.ID.FullDisplayID, sub: kv.Key.ID.SignIDSubYardPart, part: kv.Key.ID.SignIDTrackPart, key: kv.Key.ID.TrackPartOnly)).ToList();
            var d2 = dTracks.FirstOrDefault(kv => kv.Key.ID.FullDisplayID.StartsWith("MF-D2")).Value;
            var d4 = dTracks.FirstOrDefault(kv => kv.Key.ID.FullDisplayID.StartsWith("MF-D4")).Value;
            if (d2 != null && d4 != null)
            {
                var p2 = Points(d2); var p4 = Points(d4);
                var m2 = p2[p2.Length / 2]; var mid = (m2 + p4.OrderBy(q => Flat(q - m2)).First()) / 2f;
                var dTrackSet = new HashSet<RailTrack>(dTracks.Select(kv => kv.Value));
                var m4 = p4.OrderBy(q => Flat(q - m2)).First();
                RailTrack Near(Vector3 at) => all.Where(a => !dTrackSet.Contains(a.rt) && !a.rt.isJunctionTrack && a.rt.name != "[track through]" && a.rt.name != "[track diverging]" && Along(a.pts, a.pts.Length - 1) > 80f)
                            .Select(a => (a.rt, d: a.pts.Min(q => Flat(q - at)))).Where(a => a.d < 3f).OrderBy(a => a.d).Select(a => a.rt).FirstOrDefault();
                // D3 halfway between D2 and D4; D5 (Keith, 2027-01-01) the same spacing beyond D4, away from D2.
                foreach (var (num, at) in new[] { ("3", mid), ("5", m4 + (m4 - mid)) })
                {
                    // Keith (2027-01-01): D3/D5 now get ids MF-D3P/MF-D5P from the track scene and sign as "3P"/"5P" like 2LP/4SP.
                    if (entries.Any(e => e.id.StartsWith("MF-D" + num))) continue;
                    var t = Near(at);
                    if (t != null && entries.All(e => e.rt != t)) { entries.Add((t, $"D{num} ({t.name}, no station id)", "D", num + "P", num + "P")); Log.Info($"MF unnamed track signed as D {num}: '{t.name}', {Along(Points(t), Points(t).Length - 1):0} m."); }
                    else Log.Warn($"No unnamed track found for D {num} (looked at {at.x:0},{at.z:0}).");
                }
            }

            var placed = new List<string>();
            foreach (var en in entries)
            {
                var rt = en.rt; var pts = Points(rt);
                float len = Along(pts, pts.Length - 1);
                int spots = len > 300f ? 3 : 2;
                for (int end = 0; end < spots; end++)
                {
                    float d = Mathf.Min(inFrom, len / 3f);
                    int i = IndexAt(pts, end == 0 ? d : end == 1 ? len - d : len / 2f);
                    Vector3 p = pts[i];
                    Vector3 inward = Tangent(pts, i) * (end == 1 ? -1f : 1f);
                    Vector3 r = Vector3.Cross(Vector3.up, inward);
                    // Keith (2027-01-01): posts stood inside the track. The copied sign's pivot isn't at its post, so
                    // place by the POST: 2.0-2.6 m from our track centre, at least 2.0 m from any other track, and short
                    // of any wall or fence (raycast) on that side.
                    float best = -1f, side = 1f, lat2 = 2.3f;
                    foreach (var sd in new[] { tSide, -tSide })
                        for (float l = 2.6f; l >= 1.99f; l -= 0.1f)
                        {
                            Vector3 at = p + r * (sd * l);
                            float dO = all.Where(a => a.rt != rt).Select(a => a.pts.Min(q => Flat(q - at))).DefaultIfEmpty(99f).Min();
                            if (dO < 2.0f) continue;
                            if (Physics.Raycast(p + move + Vector3.up * 1.2f, r * sd, out var hit, l + 0.4f) && hit.collider != null && hit.collider.GetComponentInParent<TrainCar>() == null) continue;
                            float score = Mathf.Min(l, dO) + (sd == tSide ? 0.05f : 0f);
                            if (score > best) { best = score; side = sd; lat2 = l; }
                        }
                    if (best < 0f) { Log.Warn($"No room beside {en.id} ({(end == 0 ? "start" : end == 1 ? "end" : "middle")}) for a sign; skipped."); continue; }
                    Vector3 postAbs = p + r * (side * lat2);
                    float y = side == tSide ? yaw : -yaw;
                    var rot = Quaternion.LookRotation(Quaternion.AngleAxis(y, Vector3.up) * inward, Vector3.up);
                    var go = UnityEngine.Object.Instantiate(root.gameObject, postAbs + Vector3.up * dy + move, rot, rt.transform);
                    var poleR = go.GetComponentsInChildren<Renderer>(true).FirstOrDefault(x => x.name == "SignPole") ?? go.GetComponentsInChildren<Renderer>(true).FirstOrDefault(x => x.name == "Cylinder");
                    if (poleR != null)
                    {
                        var c = poleR.bounds.center; var want = postAbs + move;
                        go.transform.position += new Vector3(want.x - c.x, 0f, want.z - c.z);
                    }
                    Vector3 posAbs = go.transform.position - move;
                    if (extra.Count == 0 && rootMinY > anchorW.y - 1.0f)
                    {
                        // No vanilla post found: stand the plate on a copy of the game's "Pole" mesh, down to the ground.
                        var pole = Resources.FindObjectsOfTypeAll<MeshFilter>().FirstOrDefault(m => m != null && m.sharedMesh != null && m.sharedMesh.name == "Pole" && m.GetComponent<MeshRenderer>() != null);
                        float ph = Mathf.Max(0.5f, rootMinY - move.y - p.y);
                        var post = new GameObject("Post");
                        post.transform.SetParent(go.transform, false);
                        if (pole != null)
                        {
                            var pb = pole.sharedMesh.bounds;
                            post.transform.position = new Vector3(go.transform.position.x, p.y + move.y, go.transform.position.z);
                            post.transform.rotation = go.transform.rotation;
                            post.transform.localScale = new Vector3(1f, ph / Mathf.Max(0.1f, pb.size.y), 1f);
                            var body = new GameObject("Pole"); body.transform.SetParent(post.transform, false);
                            body.transform.localPosition = new Vector3(-pb.center.x, -pb.min.y, -pb.center.z);
                            body.AddComponent<MeshFilter>().sharedMesh = pole.sharedMesh;
                            body.AddComponent<MeshRenderer>().sharedMaterials = pole.GetComponent<MeshRenderer>().sharedMaterials;
                        }
                    }
                    foreach (var e in extra)
                    {
                        var post = new GameObject("Post_" + e.mesh.name);
                        post.transform.SetParent(go.transform, false);
                        post.transform.localPosition = e.lp; post.transform.localRotation = e.lr;
                        post.transform.localScale = new Vector3(e.ls.x / go.transform.lossyScale.x, e.ls.y / go.transform.lossyScale.y, e.ls.z / go.transform.lossyScale.z);
                        post.AddComponent<MeshFilter>().sharedMesh = e.mesh;
                        post.AddComponent<MeshRenderer>().sharedMaterials = e.mats;
                    }
                    go.name = $"IronSpan_TrackSign_{en.key}_{(end == 0 ? "a" : end == 1 ? "b" : "mid")}";
                    var h = go.GetComponentInChildren<TrackSignHover>(true);
                    if (h != null)
                    {
                        if (h.subYardID != null) h.subYardID.text = en.sub;
                        if (h.trackID != null) h.trackID.text = en.part;
                    }
                    foreach (var st in go.GetComponentsInChildren<SignText>(true)) st.enabled = false; // keep our texts
                    _signs.Add(go);
                    placed.Add($"{en.id} {(end == 0 ? "start" : end == 1 ? "end" : "middle")} post at {postAbs.x:0.0},{postAbs.z:0.0} ({(side > 0 ? "right" : "left")} of the track looking in, post {lat2:0.0} m from its centre, {best:0.0} m score)");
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
