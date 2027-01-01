using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DV;
using HarmonyLib;
using IronSpan.Core;
using IronSpan.Save;
using Newtonsoft.Json;
using UnityEngine;

namespace IronSpan.Story
{
    /// <summary>
    /// Survey site markers: an orange pin on every world map and a DVRA sign beside the track at each site
    /// that still needs a reading. Both are built at runtime and never saved; a site's markers go once its
    /// reading is recorded, and all of them go when the session ends or the mod is prepared for removal.
    /// </summary>
    internal static class SiteMarkers
    {
        private const string PinPrefix = "IronSpan_Pin_";
        private static readonly Dictionary<string, GameObject> Signs = new Dictionary<string, GameObject>();
        private static readonly Color Orange = new Color(1f, 0.45f, 0.05f);
        private static readonly Dictionary<string, float> RetryAt = new Dictionary<string, float>();
        private static float _nextPinCheck;
        private static Material _material;

        /// <summary>A map pin: a unique id and where it goes (scene position this frame, or null if unknown).</summary>
        public struct Pin
        {
            public string Id;
            public Func<Vector3?> Position;
            public Color? Color;   // null = the magenta pickup colour
            public Pin(string id, Func<Vector3?> position, Color? color = null) { Id = id; Position = position; Color = color; }
        }

        /// <summary>Pins from later chapters (set by the chapter); drawn with the survey pins.</summary>
        public static Func<IEnumerable<Pin>> ExtraPins;

        // ---------- origin shift (the world moves around the player; absolute = scene - currentMove) ----------

        private static Func<Vector3> _currentMove;
        public static Vector3 CurrentMove()
        {
            if (_currentMove == null)
            {
                var prop = AccessTools.Property(AccessTools.TypeByName("DV.OriginShift.OriginShift"), "currentMove");
                _currentMove = prop != null ? (Func<Vector3>)(() => (Vector3)prop.GetValue(null)) : () => Vector3.zero;
            }
            return _currentMove();
        }

        // ---------- per-tick update ----------

        public static void Update(Chapter1State st)
        {
            bool active = st != null && st.Started && !st.Complete;
            foreach (var site in Chapter1.Sites)
            {
                bool want = active && !st.Readings.Contains(site.Id);
                Signs.TryGetValue(site.Id, out var sign);
                if (want && sign == null)
                {
                    if (RetryAt.TryGetValue(site.Id, out var at) && Time.time < at) continue;
                    sign = BuildSign(site);
                    if (sign != null) Signs[site.Id] = sign; else RetryAt[site.Id] = Time.time + 15f;
                }
                else if (!want && sign != null) { UnityEngine.Object.Destroy(sign); Signs.Remove(site.Id); }
            }
            if (Time.time >= _nextPinCheck)
            {
                _nextPinCheck = Time.time + 2f;
                var pins = (active ? Chapter1.Sites.Where(s => !st.Readings.Contains(s.Id)) : Enumerable.Empty<SurveySite>())
                    .Select(s => new Pin(s.Id, s.Position)).ToList();
                try { if (ExtraPins != null) pins.AddRange(ExtraPins()); }
                catch (Exception e) { Log.Warn($"Chapter pins: {e.Message}"); }
                UpdatePins(pins);
            }
        }

        /// <summary>Forgets one site's sign and pins so they're rebuilt (after its position changed).</summary>
        public static void Rebuild(string id)
        {
            if (Signs.TryGetValue(id, out var s) && s != null) UnityEngine.Object.Destroy(s);
            Signs.Remove(id);
            RetryAt.Remove(id);
            foreach (var ctrl in Resources.FindObjectsOfTypeAll<MapMarkersController>())
            {
                var pin = ctrl != null ? ctrl.transform.Find(PinPrefix + id) : null;
                if (pin != null) UnityEngine.Object.Destroy(pin.gameObject);
            }
            _nextPinCheck = 0f;
        }

        public static void ClearAll()
        {
            foreach (var s in Signs.Values) if (s != null) UnityEngine.Object.Destroy(s);
            Signs.Clear();
            try { UpdatePins(new List<Pin>()); } catch { }
        }

        // ---------- signs ----------

        /// <summary>Where the sign stands, its facing, and what to parent it to (something that moves with the world).</summary>
        private static bool SignSpot(SurveySite site, out Vector3 pos, out Quaternion rot, out Transform parent)
        {
            pos = default; rot = Quaternion.identity; parent = null;
            bool fixedSpot = DevSites.TryGet(site.Id, out var abs);
            if (!fixedSpot && site.AbsPos.HasValue) { abs = site.AbsPos.Value; fixedSpot = true; }
            if (fixedSpot)
            {
                pos = abs + CurrentMove();
                parent = StationController.GetStationByYardID(site.YardId)?.transform;
                return true;
            }
            var machine = site.AtDock ? site.Machine() : null;
            if (machine != null)
            {
                var track = machine.warehouseMachine?.WarehouseTrack;
                if (track != null && RailTrackRegistry.LogicToRailTrack.TryGetValue(track, out var rail) && rail != null)
                {
                    var hit = RailTrack.GetClosestPoint(rail, machine.transform.position);
                    if (hit.closestPoint.HasValue)
                    {
                        var p = hit.closestPoint.Value;
                        Vector3 centre = (Vector3)p.position + CurrentMove();
                        Vector3 fwd = Vector3.ProjectOnPlane(p.forward, Vector3.up).normalized;
                        Vector3 side = Vector3.Cross(Vector3.up, fwd).normalized;
                        // Stand on the far side from the warehouse machine, clear of the loading area.
                        if (Vector3.Dot(machine.transform.position - centre, side) > 0) side = -side;
                        pos = centre + side * 3.2f;
                        rot = Quaternion.LookRotation(fwd, Vector3.up);
                        parent = rail.transform;
                        return true;
                    }
                }
            }
            var station = StationController.GetStationByYardID(site.YardId);
            if (station == null) return false;
            pos = station.transform.position;
            parent = station.transform;
            return true;
        }

        private static GameObject BuildSign(SurveySite site)
        {
            try
            {
                if (!SignSpot(site, out var pos, out var rot, out var parent)) return null;
                var root = new GameObject("IronSpan_SurveySign_" + site.Id);
                root.transform.SetParent(parent, true);
                root.transform.position = pos;
                root.transform.rotation = rot;

                Part(root, PrimitiveType.Cylinder, new Vector3(0f, 1.25f, 0f), new Vector3(0.1f, 1.25f, 0.1f), new Color(0.25f, 0.25f, 0.25f));
                Part(root, PrimitiveType.Cube, new Vector3(0f, 2.75f, 0f), new Vector3(1.3f, 0.9f, 0.06f), Orange);
                Label(root, new Vector3(0f, 2.75f, -0.04f), Quaternion.identity);
                Label(root, new Vector3(0f, 2.75f, 0.04f), Quaternion.Euler(0f, 180f, 0f));
                Log.Info($"Survey sign placed at {site.Name}.");
                return root;
            }
            catch (Exception e) { Log.Warn($"Survey sign at {site.Name} failed: {e.Message}"); return null; }
        }

        private static void Part(GameObject root, PrimitiveType type, Vector3 localPos, Vector3 scale, Color color)
        {
            var go = GameObject.CreatePrimitive(type);
            var col = go.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.Destroy(col);
            go.transform.SetParent(root.transform, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            var r = go.GetComponent<Renderer>();
            if (r != null)
            {
                if (Mat() != null) r.material = Mat();
                r.material.color = color;
            }
        }

        private static Material Mat()
        {
            if (_material != null) return _material;
            var shader = Shader.Find("Standard") ?? Shader.Find("Legacy Shaders/Diffuse") ?? Shader.Find("Unlit/Color");
            if (shader != null) _material = new Material(shader);
            return _material;
        }

        /// <summary>
        /// One face of the board's text. TextMeshPro, not TextMesh: the built-in TextMesh shader draws through
        /// everything, so the back face showed mirrored through the board. The font is borrowed from the game.
        /// </summary>
        private static void Label(GameObject root, Vector3 localPos, Quaternion localRot)
        {
            var go = new GameObject("Text");
            go.transform.SetParent(root.transform, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            var tmp = go.AddComponent<TMPro.TextMeshPro>();
            var font = TMPro.TMP_Settings.defaultFontAsset ?? Resources.FindObjectsOfTypeAll<TMPro.TMP_FontAsset>().FirstOrDefault();
            if (font != null) tmp.font = font;
            tmp.text = "DVRA SURVEY\nSTOP HERE\n60 SECONDS";
            tmp.alignment = TMPro.TextAlignmentOptions.Center;
            tmp.color = Color.black;
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = 0.5f;
            tmp.fontSizeMax = 3f;
            tmp.fontStyle = TMPro.FontStyles.Bold;
            tmp.rectTransform.sizeDelta = new Vector2(1.15f, 0.75f);
        }

        // ---------- world map pins ----------

        private static void UpdatePins(List<Pin> wanted)
        {
            var wantedIds = new HashSet<string>(wanted.Select(s => s.Id));
            foreach (var ctrl in Resources.FindObjectsOfTypeAll<MapMarkersController>())
            {
                if (ctrl == null || !ctrl.gameObject.scene.IsValid()) continue;
                var t = ctrl.transform;
                for (int i = t.childCount - 1; i >= 0; i--)
                {
                    var c = t.GetChild(i);
                    if (c.name.StartsWith(PinPrefix) && !wantedIds.Contains(c.name.Substring(PinPrefix.Length)))
                        UnityEngine.Object.Destroy(c.gameObject);
                }
                foreach (var pin in wanted)
                    if (t.Find(PinPrefix + pin.Id) == null) AddPin(ctrl, pin);
            }
        }

        private static void AddPin(MapMarkersController ctrl, Pin site)
        {
            var scenePos = site.Position?.Invoke();
            if (scenePos == null) return;
            Vector3 abs = scenePos.Value - CurrentMove();
            var bounds = (Vector2)AccessTools.Field(typeof(MapMarkersController), "mapBounds").GetValue(ctrl);
            float yOff = (float)AccessTools.Field(typeof(MapMarkersController), "dynamicMarkerYOffset").GetValue(ctrl);
            if (bounds.x <= 0f) return; // not awake yet; try again next check
            Vector3 size = LevelInfo.WorldSize, offset = LevelInfo.WorldOffset;
            float nx = Mathf.InverseLerp(0f, size.x, abs.x - offset.x);
            float nz = Mathf.InverseLerp(0f, size.z, abs.z - offset.z);

            float d = bounds.x * 2f * 0.018f; // about 2% of the map's width
            var pin = new GameObject(PinPrefix + site.Id);
            pin.transform.SetParent(ctrl.transform, false);
            pin.transform.localPosition = new Vector3(Mathf.Lerp(-bounds.x, bounds.x, nx), yOff, Mathf.Lerp(-bounds.y, bounds.y, nz));
            // A magenta dot in a white ring: no vanilla marker uses either colour, so it stands out on the map.
            PinDisc(pin.transform, d * 1.35f, d * 0.12f, Color.white);
            PinDisc(pin.transform, d, d * 0.2f, site.Color ?? PinColor);
        }

        private static readonly Color PinColor = new Color(1f, 0f, 0.8f);
        /// <summary>Lime green: feeder stations (Chapter 2 stockpile).</summary>
        public static readonly Color FeederColor = new Color(0.55f, 1f, 0.1f);

        private static void PinDisc(Transform parent, float diameter, float height, Color color)
        {
            var dot = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            var col = dot.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.Destroy(col);
            dot.transform.SetParent(parent, false);
            dot.transform.localScale = new Vector3(diameter, height * 0.5f, diameter);
            dot.transform.localPosition = new Vector3(0f, height * 0.5f, 0f);
            var r = dot.GetComponent<Renderer>();
            var shader = Shader.Find("Unlit/Color");
            if (shader != null) r.material = new Material(shader);
            else if (Mat() != null) r.material = Mat();
            r.material.color = color;
        }

    }

    /// <summary>
    /// Test-only site positions picked in game ("Set viaduct site here"), kept in Mods/IronSpan/dev_sites.json
    /// as absolute world positions. Claude turns a picked spot into the permanent one.
    /// </summary>
    internal static class DevSites
    {
        private static Dictionary<string, float[]> _sites;
        private static string FilePath => Path.Combine(Main.Mod.Path, "dev_sites.json");

        private static Dictionary<string, float[]> Sites
        {
            get
            {
                if (_sites != null) return _sites;
                try { _sites = File.Exists(FilePath) ? JsonConvert.DeserializeObject<Dictionary<string, float[]>>(File.ReadAllText(FilePath)) : null; }
                catch (Exception e) { Log.Warn($"dev_sites.json unreadable: {e.Message}"); }
                return _sites ?? (_sites = new Dictionary<string, float[]>());
            }
        }

        public static bool TryGet(string id, out Vector3 abs)
        {
            abs = default;
            if (!Sites.TryGetValue(id, out var v) || v == null || v.Length < 3) return false;
            abs = new Vector3(v[0], v[1], v[2]);
            return true;
        }

        public static string SetHere(string id, string label = "Viaduct site")
        {
            var player = PlayerManager.PlayerTransform;
            if (player == null) return "Load a career first.";
            Vector3 abs = player.position - SiteMarkers.CurrentMove();
            Sites[id] = new[] { abs.x, abs.y, abs.z };
            File.WriteAllText(FilePath, JsonConvert.SerializeObject(Sites, Formatting.Indented));
            Log.Info($"Dev site '{id}' set to absolute {abs} (saved in dev_sites.json).");
            SiteMarkers.Rebuild(id);
            return $"{label} set here: {abs.x:0.0}, {abs.y:0.0}, {abs.z:0.0}. Tell Claude when you're happy with it.";
        }

        /// <summary>
        /// Keith (2027-01-01): marks one end of a planned spur or loop at the player's position, shows it on screen with
        /// the nearest station and, once both ends are marked, the straight-line distance between them. Lays no track.
        /// </summary>
        public static string MarkPair(string id, string otherId, string label, string otherLabel)
        {
            var player = PlayerManager.PlayerTransform;
            if (player == null) return "Load a career first.";
            Vector3 abs = player.position - SiteMarkers.CurrentMove();
            Sites[id] = new[] { abs.x, abs.y, abs.z };
            File.WriteAllText(FilePath, JsonConvert.SerializeObject(Sites, Formatting.Indented));
            string near = "";
            try
            {
                var st = UnityEngine.Object.FindObjectsOfType<StationController>().Where(s => s?.stationInfo != null)
                    .OrderBy(s => Vector3.Distance(s.transform.position, player.position)).FirstOrDefault();
                if (st != null) near = $" near {st.stationInfo.YardID} ({Vector3.Distance(st.transform.position, player.position):0} m from its office)";
            }
            catch { }
            string dist = TryGet(otherId, out var other)
                ? $" Straight line to the {otherLabel}: {Vector2.Distance(new Vector2(abs.x, abs.z), new Vector2(other.x, other.z)):0} m (track will be a little longer if it bends; the 18-flatcar girder train with caboose is 344 m)."
                : $" Now mark the {otherLabel}.";
            string msg = $"{label} marked{near}.{dist} Press again to re-mark.";
            Log.Info($"Track spot '{id}' marked at absolute {abs.x:0.00}, {abs.y:0.00}, {abs.z:0.00}{near}.{dist}");
            IronSpan.Core.Notify.Show(msg, 15f);
            return msg;
        }
    }
}
