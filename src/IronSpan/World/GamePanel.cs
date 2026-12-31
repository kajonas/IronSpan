using System;
using System.Collections;
using System.Linq;
using System.Text;
using DV.Utils;
using IronSpan.Core;
using TMPro;
using UnityEngine;

namespace IronSpan.World
{
    /// <summary>
    /// A copy of the game's own Cargo Transfer panel (the station load/unload machine), used as the control panel at
    /// the blast furnace and the steel shop. The copy has no station logic: its lever only moves to one side
    /// (Load at the furnace, Unload at the steel shop), the other side's label is hidden, and its screen shows our text.
    /// </summary>
    internal sealed class GamePanel : MonoBehaviour
    {
        public bool LoadSide;            // true: the lever moves only to Load; false: only to Unload
        public Action Pulled;
        public TextMeshPro Title, Body, TrackId, InRange;
        private bool _armed = true;

        /// <summary>Copies a loaded Cargo Transfer panel. Returns null if none is available yet.</summary>
        public static GamePanel Create(Transform parent, Vector3 localPos, bool loadSide, string title, string trackId, string body)
        {
            var src = WarehouseMachineController.allControllers.FirstOrDefault(c => c != null && c.warehouseTrack != null);
            if (src == null) return null;
            var srcGo = src.gameObject;

            // How the game stands its panel against its track: keep that pose relative to the track at our site.
            Quaternion rel = Quaternion.identity;
            try
            {
                var ps = src.warehouseTrack.GetKinkedPointSet();
                Vector3 p = srcGo.transform.position;
                int best = 0; float bd = float.MaxValue;
                for (int i = 0; i < ps.points.Length; i++)
                {
                    float d = ((Vector3)ps.points[i].position + SiteMarkersMove() - p).sqrMagnitude;
                    if (d < bd) { bd = d; best = i; }
                }
                var pt = ps.points[best];
                Vector3 tangent = Vector3.ProjectOnPlane((Vector3)pt.forward, Vector3.up).normalized;
                Vector3 right = Vector3.Cross(Vector3.up, tangent);
                float side = Mathf.Sign(Vector3.Dot(p - ((Vector3)pt.position + SiteMarkersMove()), right));
                var frame = Quaternion.LookRotation(side >= 0 ? tangent : -tangent, Vector3.up);
                rel = Quaternion.Inverse(frame) * srcGo.transform.rotation;
            }
            catch (Exception e) { Log.Warn("Panel pose: " + e.Message); }

            bool wasActive = srcGo.activeSelf;
            srcGo.SetActive(false);
            GameObject copy;
            try { copy = Instantiate(srcGo, parent, false); }
            finally { srcGo.SetActive(wasActive); }
            copy.name = "IronSpan_CargoPanel";
            copy.transform.localPosition = localPos;
            copy.transform.localRotation = rel;       // parent frame: +z along the track, +x the panel's side
            copy.transform.localScale = srcGo.transform.lossyScale;

            var ctrl = copy.GetComponent<WarehouseMachineController>();
            var panel = copy.AddComponent<GamePanel>();
            panel.LoadSide = loadSide;
            if (ctrl != null)
            {
                panel.Title = ctrl.displayTitleText; panel.Body = ctrl.displayText;
                panel.TrackId = ctrl.trackIdText; panel.InRange = ctrl.displayTrainInRangeText;
                DestroyImmediate(ctrl);
            }
            StripRuntimeControlParts(copy);
            HideOtherSide(copy, loadSide);
            panel.SetText(title, body, trackId);
            copy.SetActive(true);
            Log.Info($"Copied the game's Cargo Transfer panel from {srcGo.name} ({src.warehouseTrackName}). Parts: {Describe(copy)}");
            return panel;
        }

        private static Vector3 SiteMarkersMove() => IronSpan.Story.SiteMarkers.CurrentMove();

        private string _title, _body, _track;

        public void SetText(string title, string body, string trackId = null)
        {
            _title = title; _body = body; _track = trackId ?? _track;
            if (Title != null) Title.text = title;
            if (Body != null) Body.text = body;
            if (TrackId != null && trackId != null) TrackId.text = trackId;
            if (InRange != null) InRange.text = "";
        }

        public void SetBody(string body) { _body = body; if (Body != null) Body.text = body; }

        // The source panel's lever was already set up by the game (control, grab handler, rigidbody, hinge, ...).
        // Cloned, those parts block the game from setting up the copy, and the lever can't be grabbed. Remove them
        // so the game builds them fresh when the copy wakes up.
        private static readonly string[] RuntimeTypes =
            { "ControlImplBase", "AGrabHandler", "HingeJointAngleFix", "SteppedJoint", "LeverAudio", "RotaryAmplitudeChecker" };

        private static bool IsRuntimePart(Component c)
        {
            for (var t = c.GetType(); t != null && t != typeof(MonoBehaviour); t = t.BaseType)
                if (Array.IndexOf(RuntimeTypes, t.Name) >= 0) return true;
            return false;
        }

        private static void StripRuntimeControlParts(GameObject copy)
        {
            int removed = 0;
            foreach (var spec in copy.GetComponentsInChildren<DV.CabControls.Spec.ControlSpec>(true))
            {
                var go = spec.gameObject;
                foreach (var c in go.GetComponents<Component>())
                    if (c != null && IsRuntimePart(c)) { DestroyImmediate(c); removed++; }
                foreach (var j in go.GetComponents<Joint>()) { DestroyImmediate(j); removed++; }
                foreach (var rb in go.GetComponents<Rigidbody>()) { DestroyImmediate(rb); removed++; }
            }
            Log.Info($"Removed {removed} game-built control part(s) from the copied panel so its lever is set up fresh.");
        }

        private static void HideOtherSide(GameObject copy, bool loadSide)
        {
            string other = loadSide ? "unload" : "load";
            foreach (var t in copy.GetComponentsInChildren<TMP_Text>(true))
            {
                var s = (t.text ?? "").Trim().ToLowerInvariant();
                if (s == other) t.text = "";
            }
            foreach (var tr in copy.GetComponentsInChildren<Transform>(true))
            {
                var n = tr.name.ToLowerInvariant();
                // Only label meshes (names with "text"): "LoadMachine" is the panel's own body.
                bool isOther = n.Contains("text") && (loadSide ? n.Contains("unload") : (n.Contains("load") && !n.Contains("unload")));
                if (isOther && tr.GetComponent<Renderer>() != null && tr.childCount == 0) tr.gameObject.SetActive(false);
            }
        }

        private void OnEnable() { StartCoroutine(HookLever()); StartCoroutine(Reapply()); }

        // Localized labels can rewrite themselves when the copy wakes up: put our text back a moment later.
        private IEnumerator Reapply()
        {
            for (int i = 0; i < 3; i++)
            {
                yield return new WaitForSeconds(0.5f);
                HideOtherSide(gameObject, LoadSide);
                if (Title != null) Title.text = _title;
                if (Body != null) Body.text = _body;
                if (TrackId != null && _track != null) TrackId.text = _track;
                if (InRange != null) InRange.text = "";
            }
        }

        private IEnumerator HookLever()
        {
            HingeJointAngleFix fix;
            float give = Time.time + 30f;
            while ((fix = GetComponentInChildren<HingeJointAngleFix>()) == null)
            {
                if (Time.time > give) { Log.Warn("The copied panel's lever never appeared."); yield break; }
                yield return new WaitForSeconds(0.2f);
            }
            var joint = fix.GetComponent<HingeJoint>();
            if (joint != null)
            {
                // Only one side: Load is the joint's minimum end, Unload its maximum.
                var lim = joint.limits;
                float mid = (lim.min + lim.max) / 2f;
                if (LoadSide) lim.max = mid; else lim.min = mid;
                joint.limits = lim;
                joint.useLimits = true;
                // Spring the lever back to the middle when let go, so it never rests on Load/Unload: otherwise the
                // game reports it as pulled when the panel wakes up, and the next real pull only moves it back up.
                joint.spring = new JointSpring { spring = 4f, damper = 0.6f, targetPosition = mid };
                joint.useSpring = true;
            }
            var checker = fix.gameObject.GetComponent<RotaryAmplitudeChecker>() ?? fix.gameObject.AddComponent<RotaryAmplitudeChecker>();
            float range = joint != null ? Mathf.Abs(joint.limits.max - joint.limits.min) : 60f;
            checker.checkThreshold = range * 0.35f;
            checker.checkPeriod = 0.1f;
            checker.RotaryStateChanged -= OnLever;
            checker.RotaryStateChanged += OnLever;
            _hookedAt = Time.time;
            _armed = true;
        }

        private float _hookedAt;

        private void OnLever(int state)
        {
            if (state == RotaryAmplitudeChecker.NEUTRAL_REACHED) { _armed = true; return; }
            if (Time.time - _hookedAt < 2f) return; // the lever's starting position, reported as the panel wakes up
            bool wanted = LoadSide ? state == RotaryAmplitudeChecker.MIN_REACHED : state == RotaryAmplitudeChecker.MAX_REACHED;
            if (!wanted || !_armed) return;
            _armed = false;
            try { Pulled?.Invoke(); } catch (Exception e) { Log.Warn("Panel lever: " + e.Message); }
        }

        private static string Describe(GameObject go)
        {
            var sb = new StringBuilder();
            foreach (var t in go.GetComponentsInChildren<Transform>(true).Take(40))
            {
                var tmp = t.GetComponent<TMP_Text>();
                sb.Append(t.name);
                if (tmp != null) sb.Append($"[\"{tmp.text?.Replace("\n", " ")?.Substring(0, Math.Min(20, tmp.text?.Length ?? 0))}\"]");
                sb.Append("; ");
            }
            return sb.ToString();
        }
    }
}
