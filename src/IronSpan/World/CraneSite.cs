using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DV.ThingTypes;
using DV.ThingTypes.TransitionHelpers;
using IronSpan.Cargo;
using IronSpan.Core;
using IronSpan.Story;
using UnityEngine;

namespace IronSpan.World
{
    /// <summary>
    /// Chapter 4: the girder crane at the end of the girder spur (MF-Z1P). A copy of the game's harbor gantry crane
    /// straddles the spur with its boom over the girder stack on the open (left) side. Broken: the boom-up model,
    /// hook on the ground, gearbox crate, red lamps and an OUT OF SERVICE sign. Repaired: the boom-down model with
    /// trolley and hook, amber beacons and floodlights. Working (the girder line is open): welding sparks and stacked
    /// steel plate as well. Built at runtime, parented to the spur's rail track, never saved, removed with the mod.
    /// </summary>
    internal static class CraneSite
    {
        public const string TrackId = "MF-Z1P";
        public enum Look { Broken, Repaired, Working }

        public static GameObject Root;          // site frame: origin at the buffer, +z toward the buffer, +x right
        public static Transform Crane;          // moves along the spur; its frame: +z along the track, legs at x +-7
        public static GamePanel Panel;
        public static Action Pulled;
        private static GameObject _broken, _working, _trolley, _hook, _cable, _load, _crate, _sign, _plates, _sparks;
        private static readonly List<GameObject> RedLamps = new List<GameObject>(), Beacons = new List<GameObject>();
        private static readonly List<Light> Floods = new List<Light>();
        private static float _retryAt;
        private static Look _look = Look.Broken;
        private static float _boomSide = -1f;   // -1: the boom reaches to the crane's left (-x)
        private static Material _red, _amber, _crateMat, _steel, _wood, _signMat;

        public static float TrolleyY = 22.5f, HookHeight = 1.4f;
        public const float StackX = -24.5f, ParkZ = -40f;

        public static bool Built => Root != null;

        private static Func<float> _clock;
        private static bool _clockLogged;
        /// <summary>Game time of day, 0..1 (0.25 = 6am), from the weather driver; -1 if it can't be read.</summary>
        public static float TimeOfDay()
        {
            try
            {
                if (_clock == null)
                {
                    var wd = HarmonyLib.AccessTools.TypeByName("WeatherDriver") ?? HarmonyLib.AccessTools.AllTypes().FirstOrDefault(t => t.Name == "WeatherDriver");
                    var inst = wd == null ? null : HarmonyLib.AccessTools.Property(wd, "Instance");
                    var mgrField = wd == null ? null : HarmonyLib.AccessTools.Field(wd, "manager");
                    if (inst == null || mgrField == null) { _clock = () => -1f; Log.Warn("Game clock not found; the welders work around the clock."); }
                    else
                    {
                        System.Reflection.MemberInfo tod = null;
                        _clock = () =>
                        {
                            var d = inst.GetValue(null); var m = d == null ? null : mgrField.GetValue(d);
                            if (m == null) return -1f;
                            if (tod == null) tod = (System.Reflection.MemberInfo)HarmonyLib.AccessTools.Field(m.GetType(), "timeOfDay") ?? HarmonyLib.AccessTools.Property(m.GetType(), "timeOfDay")
                                ?? (System.Reflection.MemberInfo)HarmonyLib.AccessTools.Property(m.GetType(), "DateTime");
                            object v = tod is System.Reflection.FieldInfo f ? f.GetValue(m) : (tod as System.Reflection.PropertyInfo)?.GetValue(m);
                            if (v is float x) return x;
                            if (v is DateTime dt) return (float)(dt.TimeOfDay.TotalHours / 24.0);
                            return -1f;
                        };
                    }
                }
                return _clock();
            }
            catch { return -1f; }
        }

        /// <summary>6am to midnight game time (or always, if the clock can't be read).</summary>
        public static bool WorkHours()
        {
            float t = TimeOfDay();
            if (!_clockLogged && t >= 0f) { _clockLogged = true; Log.Info($"Game clock read: {(int)(t * 24f):00}:{(int)(t * 1440f) % 60:00}; the welders work 06:00 to midnight."); }
            return t < 0f || (t >= 6f / 24f && t < 24f / 24f);
        }

        public static void Update(Look look)
        {
            if (Root == null)
            {
                if (Time.time < _retryAt) return;
                _retryAt = Time.time + 20f;
                try { Build(); }
                catch (Exception e) { Log.Warn($"Building the girder crane failed: {e.Message}"); Clear(); return; }
                if (Root == null) return;
                _look = look; Apply();
                return;
            }
            if (_look != look) { _look = look; Apply(); }
            // Keith (2027-01-02): the welders work 6am to midnight on the game clock (midnight: Keith, same day).
            if (_sparks != null) { bool weld = _look == Look.Working && WorkHours(); if (_sparks.activeSelf != weld) _sparks.SetActive(weld); }
        }

        public static void Clear()
        {
            if (Root != null) UnityEngine.Object.Destroy(Root);
            Root = null; Crane = null; Panel = null;
            RedLamps.Clear(); Beacons.Clear(); Floods.Clear();
            _retryAt = 0f;
        }

        public static string DevRebuild()
        {
            Clear();
            GameModels.ResetLookups();
            Update(_look);
            return Root != null ? $"Rebuilt the girder crane ({_look})." : "The girder crane couldn't be built yet (is MF-Z1P loaded nearby?). " + string.Join(" | ", GameModels.Report.Skip(Math.Max(0, GameModels.Report.Count - 3)));
        }

        public static float PlayerDistanceToPanel()
        {
            var p = PlayerManager.PlayerTransform;
            return p == null || Panel == null ? float.PositiveInfinity : Vector3.Distance(p.position, Panel.transform.position);
        }

        public static void SetDisplay(string body) { if (Panel != null) Panel.SetBody(body); }

        // ---------------- building ----------------

        private static void Build()
        {
            var track = Chapter3.TrackById(TrackId);
            if (track == null || !RailTrackRegistry.LogicToRailTrack.TryGetValue(track, out var rail) || rail == null) return;
            var ps = rail.GetKinkedPointSet();
            if (ps?.points == null || ps.points.Length < 2) return;
            bool endIsLast = rail.outJunction == null;
            var end = endIsLast ? ps.points[ps.points.Length - 1] : ps.points[0];
            Vector3 endPos = (Vector3)end.position + SiteMarkers.CurrentMove();
            Vector3 fwd = Vector3.ProjectOnPlane(endIsLast ? end.forward : -end.forward, Vector3.up).normalized;
            if (!TerrainUnder(endPos)) return;
            if (!GameModels.Has("Gantry_Crane_1") || !GameModels.Has("Gantry_Crane_2")) { Log.Warn("The gantry crane model can't be read from the game files; no crane yet."); _retryAt = Time.time + 300f; return; }

            Root = new GameObject("IronSpan_GirderCrane");
            Root.transform.SetParent(rail.transform, true);
            Root.transform.position = endPos;
            Root.transform.rotation = Quaternion.LookRotation(fwd, Vector3.up);
            var r = Root.transform;

            // The crane itself, parked over the middle of the straight. No colliders: nothing may overlap the cars.
            var craneGo = new GameObject("Crane");
            Crane = craneGo.transform;
            Crane.SetParent(r, false);
            PlaceCrane(ParkZ);
            var m1 = GameModels.GetMesh("Gantry_Crane_1");
            _boomSide = m1 != null && m1.bounds.center.x > 0f ? 1f : -1f;
            var model = new GameObject("Model").transform;
            model.SetParent(Crane, false);
            if (_boomSide > 0f) model.localRotation = Quaternion.Euler(0f, 180f, 0f); // turn the crane so the boom reaches left
            _working = SpawnCentred("Gantry_Crane_1", model);
            _broken = SpawnCentred("Gantry_Crane_2", model);
            LowerHook(_broken); // Keith (2026-12-31): out of order, the hook rests on the ground

            // Trolley, cable and hook block (repaired look); they ride under the boom.
            TakeGear(_working);
            if (_trolley == null)
            {
                _trolley = Box(Crane, "Trolley", new Vector3(0f, TrolleyY, 0f), new Vector3(3.2f, 1.6f, 4.2f), Steel);
                _hook = new GameObject("HookBlock");
                _hook.transform.SetParent(Crane, false);
                Box(_hook.transform, "Spreader", new Vector3(0f, -0.2f, 0f), new Vector3(0.4f, 0.25f, 10f), Steel);
            }
            _cable = Box(Crane, "Cables", Vector3.zero, new Vector3(0.12f, 1f, 0.12f), Steel);
            _load = GirderLook.Make(_hook.transform, Vector3.zero, 0f, "HookGirder");
            _load.transform.localPosition = new Vector3(0f, -HookHeight - GirderLook.Depth - 0.2f, 0f); // Depth is known once the truss look is built
            _load.SetActive(false);
            SetTrolley(StackX * 0.6f, 12f);

            // Broken look: the gearbox crate, red lamps and the OUT OF ORDER sign. (The crane model has its own hook.)
            _crate = Box(r, "GearboxCrate", new Vector3(-9f, Ground(r, new Vector3(-9f, 0f, ParkZ - 14f)) + 0.9f, ParkZ - 14f), new Vector3(2.4f, 1.8f, 3.2f), CrateMat);
            Label(_crate.transform, "GEARBOX\nHOIST No.1", new Vector3(0.51f, 0.1f, 0f), Quaternion.Euler(0f, -90f, 0f), 0.4f);
            // Lamps sit on the model itself: on the highest point and the far ends, so none floats in the air.
            foreach (var p in TopPoints(_broken, Crane, boomTip: false))
                RedLamps.Add(Lamp(_broken != null ? _broken.transform : Crane, "RedLamp", p, Red, new Color(1f, 0.1f, 0.05f), Crane));
            _sign = BuildSign(Crane, new Vector3(-4.9f, Ground(r, Crane.localPosition + new Vector3(-4.9f, 0f, -12f)) - Crane.localPosition.y, -12f)); // in front of the crane, toward the switch

            // Repaired look: amber beacons on the top, the boom tip and the back end; floodlights under the boom.
            foreach (var p in TopPoints(_working, Crane, boomTip: true))
                Beacons.Add(Lamp(_working != null ? _working.transform : Crane, "Beacon", p, Amber, new Color(1f, 0.6f, 0.1f), Crane));
            foreach (var x in new[] { -2f, -14f, -26f })
            {
                var l = new GameObject("Flood").AddComponent<Light>();
                l.transform.SetParent(Crane, false);
                l.transform.localPosition = new Vector3(x, 22f, 0f);
                l.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                l.type = LightType.Spot; l.spotAngle = 80f; l.range = 40f; l.intensity = 2.2f; l.color = new Color(1f, 0.93f, 0.8f);
                Floods.Add(l);
            }
            Crane.gameObject.AddComponent<Blinker>().Init(RedLamps, Beacons);

            // The girder stack under the boom on the open side: 3 abreast, 2 tiers, 3 lengths along the spur.
            var stack = new GameObject("GirderStack").transform;
            stack.SetParent(r, false);
            float len = GirderLook.Length;
            GirderLook.Make(stack, Vector3.zero, 0f, "Probe").SetActive(false); // builds the truss look (sets Depth and Width)
            float w = GirderLook.Width + 0.5f;
            for (int k = 0; k < 3; k++)
            {
                float z = -22f - k * (len + 2.5f); // House_02 stands left of the last 10 m
                float gy = Ground(r, new Vector3(StackX, 0f, z)) + 0.25f;
                foreach (var dz in new[] { -len / 2f + 1f, len / 2f - 1f })
                {
                    Box(stack, "Dunnage", new Vector3(StackX, gy - 0.12f, z + dz), new Vector3(3f * w + 0.6f, 0.25f, 0.3f), Wood);
                    Box(stack, "Dunnage", new Vector3(StackX, gy + GirderLook.Depth + 0.12f, z + dz), new Vector3(3f * w + 0.6f, 0.25f, 0.3f), Wood);
                }
                for (int i = 0; i < 3; i++)
                    for (int t = 0; t < 2; t++)
                        GirderLook.Make(stack, new Vector3(StackX + (i - 1) * w, gy + t * (GirderLook.Depth + 0.25f), z), 0f, "StackGirder");
            }

            StackNearZ = -22f + len / 2f - 2f; StackFarZ = -22f - 2f * (len + 2.5f) - len / 2f + 2f;

            // Working extras (Keith, 2026-12-31), only once the line is open: the game's steel slab loads on dunnage,
            // a workshop to their left and the DE2's traction motor sparks by its door.
            _plates = new GameObject("SteelAndWorkshop");
            _plates.transform.SetParent(r, false);
            // Keith (2027-01-01): easy to see from the spur, so past the girder stack (toward the switch), close to the track.
            const float SlabX = -11f, ShopX = -23f, ShopZ = -80f;
            foreach (var z in new[] { -69f, -81f, -93f })
            {
                float gy = Ground(r, new Vector3(SlabX, 0f, z));
                Box(_plates.transform, "Skid", new Vector3(SlabX, gy + 0.1f, z - 3f), new Vector3(3f, 0.2f, 0.3f), Wood);
                Box(_plates.transform, "Skid", new Vector3(SlabX, gy + 0.1f, z + 3f), new Vector3(3f, 0.2f, 0.3f), Wood);
                var slab = GirderLook.PlaceLoad(CargoType.SteelSlabs, _plates.transform, new Vector3(SlabX, gy + 0.2f, z), 0f, "SteelSlabs")
                           ?? GirderLook.PlaceLoad(CargoType.SteelBillets, _plates.transform, new Vector3(SlabX, gy + 0.2f, z), 0f, "SteelBillets");
                if (slab == null)
                    for (int i = 0; i < 10; i++)
                        Box(_plates.transform, "Slab", new Vector3(SlabX, gy + 0.3f + i * 0.22f, z), new Vector3(1.9f, 0.2f, 8f), Steel);
            }
            // The workshop: the game's rusty storage shed (same materials as the buildings at the Machine Factory).
            string shopName = null;
            var shopParent = new GameObject("Workshop").transform; // Keith (2027-01-01): the shop stands from the start
            shopParent.SetParent(r, false);
            var shop = BuildShop(shopParent, r, ShopX - 3f, ShopZ);
            if (shop != null) shopName = "Storage_Shed x2 (gable)";
            else { shop = GameModels.Spawn("garage_02_LOD0", shopParent, new Vector3(ShopX, Ground(r, new Vector3(ShopX, 0f, ShopZ)) - 0.1f, ShopZ), 90f, 1f, collider: false); if (shop != null) shopName = "garage_02_LOD0"; }
            float doorX = shop != null ? GirderLook.LocalBounds(shop.transform, r).max.x + 0.8f : ShopX + 5f;
            _sparks = new GameObject("WeldingSparks");
            _sparks.transform.SetParent(r, false);
            foreach (var (z, h) in new[] { (ShopZ - 8f, 0.9f), (ShopZ - 2f, 1.6f), (ShopZ + 4f, 0.8f), (ShopZ + 9f, 1.3f) })
                Sparks(_sparks.transform, new Vector3(doorX, Ground(r, new Vector3(doorX, 0f, z)) + h, z));
            Log.Info($"Girder crane extras: workshop {shopName ?? "none loaded (left out)"}, sparks {(SparkPrefab() != null ? "from the DE2 traction motors" : "built-in")}, slabs {(GirderLook.FirstLoadPrefab(CargoType.SteelSlabs, out _) != null ? "game steel slab load" : "simple shapes")}.");

            // The CRANE panel by the loco end of the set, on the open side (a copy of the game's Cargo Transfer panel).
            float trainLen = GirderLine.ExpectedSetLength() + 14f; // the caboose stands against the bumper too (Keith, 2027-01-01)
            var pose = TrackPose(-trainLen - 6f); // the spur curves there: follow the track
            var holderPos = pose.pos + pose.rot * new Vector3(-4.2f, 0f, 0f);
            holderPos.y = Ground(r, holderPos, pose.pos.y);
            var holder = new GameObject("PanelHolder").transform;
            holder.SetParent(r, false);
            holder.localPosition = holderPos;
            holder.localRotation = pose.rot * Quaternion.Euler(0f, 180f, 0f); // the panel's own frame faces its +x side: turn it to the left side
            try
            {
                Panel = GamePanel.Create(holder, Vector3.zero, true, "GIRDER CRANE", TrackId.Replace("MF-", ""), "");
                if (Panel != null) Panel.Pulled = () => { try { Pulled?.Invoke(); } catch (Exception e) { Log.Warn($"Crane panel: {e.Message}"); } };
            }
            catch (Exception e) { Log.Warn($"Copying the game's panel for the crane failed: {e.Message}"); }
            Log.Info($"Built the girder crane on {TrackId} (boom side {(_boomSide < 0 ? "model left" : "model right, turned")}, panel {(Panel != null ? "ready" : "missing; stand at the crane and use the test button")}).");
        }


        /// <summary>Keith (2027-01-01): a complete building. The game's storage shed is a lean-to, so two of them stand
        /// back to back along their tall walls, which makes one shed with a full gable roof, centred on (x, z).</summary>
        private static GameObject BuildShop(Transform parent, Transform r, float x, float z)
        {
            var mesh = GameModels.GetMesh("Storage_Shed");
            if (mesh == null) return null;
            // Which side is the tall wall? The highest vertices sit there.
            var v = mesh.vertices;
            float maxY = v.Max(p => p.y);
            float tallX = v.Where(p => p.y > maxY - 0.3f).Average(p => p.x) - mesh.bounds.center.x;
            float side = tallX >= 0f ? 1f : -1f, half = mesh.bounds.extents.x;
            var shop = new GameObject("GableShed").transform;
            shop.SetParent(parent, false);
            float gy = Ground(r, new Vector3(x, 0f, z)) - 0.1f;
            shop.localPosition = new Vector3(x, gy, z);
            // Copy A's tall wall at the shop's centre line; copy B turned 180 degrees meets it there.
            GameModels.Spawn("Storage_Shed", shop, new Vector3(-side * half, 0f, 0f), 0f, 1f, collider: false);
            GameModels.Spawn("Storage_Shed", shop, new Vector3(side * half, 0f, 0f), 180f, 1f, collider: false);
            return shop.gameObject;
        }

        private static GameObject SpawnCentred(string mesh, Transform parent)
        {
            // GameModels centres the footprint on localPos; put the crane's own origin (between the legs) at 0.
            var m = GameModels.GetMesh(mesh);
            var at = m != null ? new Vector3(m.bounds.center.x, 0f, m.bounds.center.z) : Vector3.zero;
            float gy = Root != null ? Ground(Root.transform, Crane.localPosition) - Crane.localPosition.y : 0f;
            return GameModels.Spawn(mesh, parent, new Vector3(at.x, gy - 0.1f, at.z), 0f, 1f, collider: false);
        }

        private static void Apply()
        {
            bool broken = _look == Look.Broken, working = _look == Look.Working;
            if (_broken != null) _broken.SetActive(broken);
            if (_working != null) _working.SetActive(!broken);
            SetGear(!broken); // the working crane's own trolley and hook (cut out of the model) are the moving parts
            foreach (var g in new[] { _crate, _sign }) if (g != null) g.SetActive(broken);
                                    foreach (var l in Floods) if (l != null) l.enabled = !broken;
            if (_plates != null) _plates.SetActive(working || Chapter3.IsComplete || Chapter4.IsStarted); // the slabs came from the Chapter 3 steel deliveries
            if (_sparks != null) _sparks.SetActive(working && WorkHours());
            SetDisplay(IdleText());
        }

        /// <summary>The steel slabs show once Chapter 3's steel reached MF (Chapter 3 complete or Chapter 4 running).</summary>
        public static void RefreshSlabs()
        {
            if (_plates == null) return;
            bool on = _look == Look.Working || Chapter3.IsComplete || Chapter4.IsStarted;
            if (_plates.activeSelf != on) _plates.SetActive(on);
        }

        public static string IdleText() => _look == Look.Broken
            ? "GIRDER CRANE\nOUT OF SERVICE\n\nHoist gearbox failed. Crane\nparts are on order: see your\nWork Order (Oversize Load)."
            : _look == Look.Repaired
            ? "GIRDER CRANE REPAIRED\n\nThe welding shop needs argon,\nacetylene and tools before\nthe first girders are ready."
            : "THIS MACHINE LOADS:\nBRIDGE GIRDERS\n\nSix girder flatcars on\nthis spur, stopped, then\npull the lever to LOAD.";

        // ---------------- moving the crane (loading) ----------------

        /// <summary>Puts the crane over the spur at <paramref name="z"/> (site frame), following the track's heading there.</summary>
        public static float CraneTrackZ = ParkZ;

        /// <summary>Where a world position lies along the spur, as PlaceCrane's z (distance from the buffer, negative).</summary>
        public static float TrackZ(Vector3 world)
        {
            var track = Chapter3.TrackById(TrackId);
            if (track == null || !RailTrackRegistry.LogicToRailTrack.TryGetValue(track, out var rail)) return SiteZ(world);
            var ps = rail.GetKinkedPointSet();
            bool endIsLast = rail.outJunction == null;
            var move = SiteMarkers.CurrentMove();
            var best = ps.points.OrderBy(p => ((Vector3)p.position + move - world).sqrMagnitude).First();
            return endIsLast ? (float)(best.span - ps.span) : (float)-best.span;
        }

        public static void PlaceCrane(float z)
        {
            if (Crane == null || Root == null) return;
            CraneTrackZ = z;
            var pose = TrackPose(z);
            Crane.localPosition = pose.pos;
            Crane.localRotation = pose.rot;
        }

        /// <summary>A point on the spur (site frame) and its heading, <paramref name="z"/> metres from the buffer (negative).</summary>
        public static (Vector3 pos, Quaternion rot) TrackPose(float z)
        {
            var track = Chapter3.TrackById(TrackId);
            if (track == null || Root == null || !RailTrackRegistry.LogicToRailTrack.TryGetValue(track, out var rail)) return (new Vector3(0f, 0f, z), Quaternion.identity);
            var ps = rail.GetKinkedPointSet();
            bool endIsLast = rail.outJunction == null;
            double target = endIsLast ? ps.span + z : -z;
            var best = ps.points.OrderBy(p => Math.Abs(p.span - target)).First();
            var w = (Vector3)best.position + SiteMarkers.CurrentMove();
            var f = Vector3.ProjectOnPlane(endIsLast ? (Vector3)best.forward : -(Vector3)best.forward, Vector3.up).normalized;
            var r = Root.transform;
            return (r.InverseTransformPoint(w), Quaternion.Inverse(r.rotation) * Quaternion.LookRotation(f, Vector3.up));
        }

        /// <summary>Site-frame z of a world position on the spur.</summary>
        public static float SiteZ(Vector3 world) => Root == null ? 0f : Root.transform.InverseTransformPoint(world).z;

        /// <summary>Trolley at <paramref name="x"/> along the boom (crane frame), hook <paramref name="drop"/> m below it.</summary>
        public static void SetTrolley(float x, float drop)
        {
            if (_trolley == null) return;
            _trolley.transform.localPosition = new Vector3(x, TrolleyY, 0f);
            _hook.transform.localPosition = new Vector3(x, TrolleyY - drop, 0f);
            _cable.transform.localPosition = new Vector3(x, TrolleyY - drop / 2f, 0f);
            _cable.transform.localScale = new Vector3(0.08f, Mathf.Max(0.1f, drop), 0.08f);
        }

        public static void ShowLoad(bool on) { if (_load != null) _load.SetActive(on); }

        /// <summary>Height of the ground under the crane (crane frame y) at its current place.</summary>
        public static float CraneGround() => Crane == null || Root == null ? 0f : Ground(Root.transform, Crane.localPosition) - Crane.localPosition.y;

        /// <summary>The stretch of spur beside the girder stack (PlaceCrane z): the crane picks girders there.</summary>
        public static float StackNearZ = -19f, StackFarZ = -58f;

        private static IEnumerator Travel(float toZ, float speed)
        {
            float from = CraneTrackZ;
            float secs = Mathf.Clamp(Mathf.Abs(toZ - from) / speed, 0.3f, 12f);
            for (float t = 0f; t < secs; t += Time.deltaTime) { PlaceCrane(Mathf.Lerp(from, toZ, Smooth(t / secs))); yield return null; }
            PlaceCrane(toZ);
        }

        private static IEnumerator MoveGear(float x0, float d0, float x1, float d1, float secs)
        {
            for (float t = 0f; t < secs; t += Time.deltaTime) { float k = Smooth(t / secs); SetTrolley(Mathf.Lerp(x0, x1, k), Mathf.Lerp(d0, d1, k)); yield return null; }
            SetTrolley(x1, d1);
        }

        /// <summary>One crane load (Keith, 2027-01-01): travel to the girder stack, lower the hook onto a girder, lift it,
        /// travel over the car and set it down on the deck.</summary>
        public static IEnumerator LoadOne(Vector3 carWorld, float carDeckWorldY, float seconds, Action touchDown = null)
        {
            if (Crane == null) yield break;
            // Keith (2027-01-02): the crane works at half its first speed (every move takes twice as long).
            const float Slow = 2f, CraneSpeed = 12f / Slow, Up = 4f; // m/s along the spur; hook drop when carrying
            float carZ = TrackZ(carWorld);
            float pickZ = Mathf.Clamp(carZ, StackFarZ, StackNearZ);
            // To the stack, trolley out over it while travelling.
            float x0 = _trolley != null ? _trolley.transform.localPosition.x : 0f;
            var gear = MoveGear(x0, Up, StackX, Up, 1.2f * Slow);
            var trip = Travel(pickZ, CraneSpeed);
            while (true) { bool a = gear.MoveNext(), b = trip.MoveNext(); if (!a && !b) break; yield return null; }
            // Down onto the top girder, grab it, up.
            float g = CraneGround();
            float stackTop = g + GirderLook.Depth * 2f + 0.6f;
            float down = TrolleyY - stackTop - HookHeight - 0.2f;
            yield return MoveGear(StackX, Up, StackX, down, 1.3f * Slow);
            ShowLoad(true);
            Clank.Play(Crane.TransformPoint(new Vector3(StackX, stackTop, 0f)));
            yield return MoveGear(StackX, down, StackX, Up, 1.1f * Slow);
            // Over the car, trolley back in over the track while travelling.
            gear = MoveGear(StackX, Up, 0f, Up, 1.4f * Slow);
            trip = Travel(carZ, CraneSpeed);
            while (true) { bool a = gear.MoveNext(), b = trip.MoveNext(); if (!a && !b) break; yield return null; }
            // Down onto the deck.
            float deck = Crane.InverseTransformPoint(new Vector3(Crane.position.x, carDeckWorldY, Crane.position.z)).y;
            float setDrop = TrolleyY - (deck + GirderLook.Depth + HookHeight + 0.25f);
            yield return MoveGear(0f, Up, 0f, setDrop, 1.3f * Slow);
            // Keith (2027-01-01): no gap. The car's own girder appears first, then the one on the hook goes.
            try { touchDown?.Invoke(); } catch (Exception e) { Log.Warn("Setting the girder on the car: " + e); }
            yield return null; yield return null;
            ShowLoad(false);
            Clank.Play(carWorld + Vector3.up * 2f);
            yield return MoveGear(0f, setDrop, 0f, Up, 0.8f * Slow);
        }

        public static IEnumerator Park()
        {
            if (Crane == null) yield break;
            float from = CraneTrackZ;
            for (float t = 0f; t < 2f; t += Time.deltaTime) { PlaceCrane(Mathf.Lerp(from, ParkZ, Smooth(t / 2f))); SetTrolley(Mathf.Lerp(0f, StackX * 0.6f, t / 2f), Mathf.Lerp(4f, 12f, t / 2f)); yield return null; }
            PlaceCrane(ParkZ); SetTrolley(StackX * 0.6f, 12f);
        }

        private static void SetGear(bool on) { foreach (var g in new[] { _trolley, _hook, _cable }) if (g != null) g.SetActive(on); }

        private static float Smooth(float k) { k = Mathf.Clamp01(k); return k * k * (3f - 2f * k); }



        private const int Yellow = 3; // the crane models' yellow part: trolley (y 22-25) and hook (y 11.5-16)

        /// <summary>
        /// Both crane models have their trolley and hook baked in. Cuts them (and the hook's two cables) out of a copy of
        /// the model's mesh. Returns the hook and trolley as separate meshes in the model's own frame (null if not found).
        /// </summary>
        private static (Mesh hook, Mesh trolley, Material mat) CutGear(GameObject model, bool takeTrolley)
        {
            var mf = model != null ? model.GetComponentInChildren<MeshFilter>(true) : null;
            var src = mf != null ? mf.sharedMesh : null;
            if (src == null || !src.isReadable || src.subMeshCount <= Yellow) return (null, null, null);
            var v = src.vertices;
            var keep = new List<int>[src.subMeshCount];
            var hook = new List<int>(); var trolley = new List<int>();
            for (int s = 0; s < src.subMeshCount; s++)
            {
                keep[s] = new List<int>();
                var tri = src.GetTriangles(s);
                for (int i = 0; i + 2 < tri.Length; i += 3)
                {
                    var c = (v[tri[i]] + v[tri[i + 1]] + v[tri[i + 2]]) / 3f;
                    var t3 = new[] { tri[i], tri[i + 1], tri[i + 2] };
                    if (s == Yellow && c.y < 18f) hook.AddRange(t3);
                    else if (s == Yellow && takeTrolley && c.x > -3f && c.x < 2f) trolley.AddRange(t3);
                    else if (s != Yellow && c.x > -2.6f && c.x < 1.6f && Mathf.Abs(c.z) < 5f && c.y > 15.5f && c.y < 21.5f) { } // cables
                    else keep[s].AddRange(t3);
                }
            }
            if (hook.Count == 0) return (null, null, null);
            var cut = UnityEngine.Object.Instantiate(src);
            cut.name = src.name + "_NoGear";
            for (int s = 0; s < keep.Length; s++) cut.SetTriangles(keep[s], s);
            mf.sharedMesh = cut;
            var mats = mf.GetComponent<MeshRenderer>().sharedMaterials;
            return (Part(src, hook, "_Hook"), trolley.Count > 0 ? Part(src, trolley, "_Trolley") : null, mats.Length > Yellow ? mats[Yellow] : mats[0]);
        }

        /// <summary>A small mesh of only the given triangles' vertices (so its bounds are its own).</summary>
        private static Mesh Part(Mesh src, List<int> tris, string suffix)
        {
            var v = src.vertices; var n = src.normals; var uv = src.uv;
            var map = new Dictionary<int, int>();
            var pv = new List<Vector3>(); var pn = new List<Vector3>(); var puv = new List<Vector2>(); var pt = new List<int>();
            foreach (var idx in tris)
            {
                if (!map.TryGetValue(idx, out var ni))
                {
                    ni = pv.Count; map[idx] = ni; pv.Add(v[idx]);
                    if (n != null && n.Length == v.Length) pn.Add(n[idx]);
                    if (uv != null && uv.Length == v.Length) puv.Add(uv[idx]);
                }
                pt.Add(ni);
            }
            var m = new Mesh { name = src.name + suffix };
            m.SetVertices(pv);
            if (pn.Count == pv.Count) m.SetNormals(pn);
            if (puv.Count == pv.Count) m.SetUVs(0, puv);
            m.SetTriangles(pt, 0);
            m.RecalculateBounds();
            if (pn.Count != pv.Count) m.RecalculateNormals();
            return m;
        }

        /// <summary>A holder under <paramref name="parent"/> showing <paramref name="mesh"/> with the mesh point <paramref name="pivot"/> at the holder's origin.</summary>
        private static GameObject MeshPart(Transform parent, string name, Mesh mesh, Material mat, Vector3 pivot)
        {
            var holder = new GameObject(name);
            holder.transform.SetParent(parent, false);
            var body = new GameObject(name + "Mesh");
            body.transform.SetParent(holder.transform, false);
            body.transform.localPosition = -pivot;
            body.AddComponent<MeshFilter>().sharedMesh = mesh;
            body.AddComponent<MeshRenderer>().sharedMaterial = mat;
            return holder;
        }

        /// <summary>Out of order (Keith, 2026-12-31): the boom-up crane's hook rests on the ground just left of the track,
        /// with two slack cables up to the trolley.</summary>
        private static void LowerHook(GameObject model)
        {
            try
            {
                var mf = model != null ? model.GetComponentInChildren<MeshFilter>(true) : null;
                var gear = CutGear(model, takeTrolley: false);
                if (gear.hook == null) { Log.Warn("The crane's hook wasn't found in its model; it stays up."); return; }
                var hb = gear.hook.bounds; // model frame: about x -2..1, y 11.5..16
                const float HookX = -3.9f;
                var spot = mf.transform.TransformPoint(new Vector3(HookX, 0f, hb.center.z));
                float groundY = mf.transform.InverseTransformPoint(new Vector3(spot.x, GroundWorld(spot, spot.y), spot.z)).y;
                var g = MeshPart(mf.transform, "HookOnGround", gear.hook, gear.mat, new Vector3(hb.center.x, hb.min.y, hb.center.z));
                g.transform.localPosition = new Vector3(HookX, groundY + 0.05f, hb.center.z);
                foreach (var dz in new[] { -1.0f, 1.0f })
                {
                    var top = new Vector3(hb.center.x, 21.8f, hb.center.z + dz);
                    var bottom = new Vector3(HookX, groundY + 0.05f + hb.size.y, hb.center.z + dz);
                    var cable = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    UnityEngine.Object.Destroy(cable.GetComponent<Collider>());
                    cable.name = "Cable";
                    cable.transform.SetParent(mf.transform, false);
                    cable.transform.localPosition = (top + bottom) / 2f;
                    cable.transform.localRotation = Quaternion.FromToRotation(Vector3.up, top - bottom);
                    cable.transform.localScale = new Vector3(0.06f, (top - bottom).magnitude, 0.06f);
                    cable.GetComponent<Renderer>().sharedMaterial = Steel;
                }
                Log.Info($"Crane hook (broken): bounds {hb.min} to {hb.max} in the model frame, set on the ground at y {groundY:0.00}.");
            }
            catch (Exception e) { Log.Warn("Lowering the crane hook failed: " + e.Message); }
        }

        /// <summary>The working crane's own trolley and hook become the moving parts (one hook, the game's).</summary>
        private static void TakeGear(GameObject model)
        {
            var mf = model != null ? model.GetComponentInChildren<MeshFilter>(true) : null;
            var gear = CutGear(model, takeTrolley: true);
            if (gear.hook == null || gear.trolley == null) { Log.Warn("The working crane's trolley and hook weren't found; using simple shapes."); return; }
            var tb = gear.trolley.bounds; var hb = gear.hook.bounds;
            var rot = Quaternion.Inverse(Crane.rotation) * mf.transform.rotation;
            _trolley = MeshPart(Crane, "Trolley", gear.trolley, gear.mat, new Vector3(tb.center.x, tb.min.y, tb.center.z));
            _trolley.transform.localRotation = rot;
            _hook = new GameObject("HookBlock");
            _hook.transform.SetParent(Crane, false);
            var hookMesh = MeshPart(_hook.transform, "Hook", gear.hook, gear.mat, new Vector3(hb.center.x, hb.max.y, hb.center.z));
            hookMesh.transform.localRotation = rot;
            TrolleyY = Crane.InverseTransformPoint(mf.transform.TransformPoint(new Vector3(tb.center.x, tb.min.y, tb.center.z))).y;
            HookHeight = hb.size.y;
            Log.Info($"Crane trolley and hook taken from the model: trolley bottom at {TrolleyY:0.0} m, hook {HookHeight:0.0} m tall.");
        }

        private static float GroundWorld(Vector3 w, float fallback)
        {
            foreach (var t in Terrain.activeTerrains)
            {
                if (t == null || t.terrainData == null) continue;
                var tp = t.transform.position; var size = t.terrainData.size;
                if (w.x < tp.x || w.z < tp.z || w.x > tp.x + size.x || w.z > tp.z + size.z) continue;
                return t.SampleHeight(w) + tp.y;
            }
            return fallback;
        }

        // ---------------- game models found at runtime ----------------

        /// <summary>Lamp spots on a crane model (in <paramref name="frame"/>): its highest point, plus its far ends at the top.</summary>
        private static List<Vector3> TopPoints(GameObject model, Transform frame, bool boomTip)
        {
            var pts = new List<Vector3>();
            var mf = model != null ? model.GetComponentInChildren<MeshFilter>(true) : null;
            var mesh = mf != null ? mf.sharedMesh : null;
            if (mesh == null || !mesh.isReadable) return pts;
            var v = mesh.vertices.Select(x => frame.InverseTransformPoint(mf.transform.TransformPoint(x))).ToList();
            var top = v.OrderByDescending(x => x.y).First();
            pts.Add(top + Vector3.up * 0.4f);
            // The far ends along the boom axis (x): the highest vertex within 1.5 m of each end.
            float minX = v.Min(x => x.x), maxX = v.Max(x => x.x);
            var back = v.Where(x => x.x > maxX - 1.5f).OrderByDescending(x => x.y).First();
            if (Vector3.Distance(back, top) > 6f) pts.Add(back + Vector3.up * 0.4f);
            if (boomTip)
            {
                var tip = v.Where(x => x.x < minX + 1.5f).OrderByDescending(x => x.y).First();
                if (Vector3.Distance(tip, top) > 6f) pts.Add(tip + Vector3.up * 0.4f);
            }
            return pts;
        }

        private static readonly string[] WorkshopModels = { "garage_02_LOD0", "garage_01_LOD0", "GarageSmall", "ToolShed_Exterior_LOD0", "Warehouse_SmallSlant", "Warehouse_SmallFlat", "Warehouse_MediumFlat" };

        /// <summary>A copy of the first of <paramref name="names"/> that the game has loaded (mesh and its own materials),
        /// standing with its footprint centred on <paramref name="localPos"/>.</summary>
        private static GameObject CopyLoadedModel(string[] names, Transform parent, Vector3 localPos, float yaw, out string used)
        {
            used = null;
            var all = Resources.FindObjectsOfTypeAll<MeshFilter>();
            foreach (var n in names)
            {
                var mf = all.FirstOrDefault(m => m != null && m.sharedMesh != null && m.sharedMesh.name == n && m.GetComponent<MeshRenderer>() != null);
                if (mf == null) continue;
                var root = new GameObject("IronSpan_" + n);
                root.transform.SetParent(parent, false);
                root.transform.localPosition = localPos;
                root.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
                var body = new GameObject(n);
                body.transform.SetParent(root.transform, false);
                var b = mf.sharedMesh.bounds;
                body.transform.localPosition = new Vector3(-b.center.x, -b.min.y, -b.center.z);
                body.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                body.AddComponent<MeshRenderer>().sharedMaterials = mf.GetComponent<MeshRenderer>().sharedMaterials;
                used = n;
                return root;
            }
            var near = all.Where(m => m != null && m.sharedMesh != null && System.Text.RegularExpressions.Regex.IsMatch(m.sharedMesh.name, "garage|shed|warehouse|workshop", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                .Select(m => m.sharedMesh.name).Distinct().Take(30);
            Log.Info("No workshop model is loaded right now. Loaded candidates: " + string.Join(", ", near));
            return null;
        }

        /// <summary>The OUT OF ORDER sign (Keith, 2026-12-31): the game's wide track sign, scaled up on two posts and
        /// painted dull white, standing under the crane facing the switch.</summary>
        private static GameObject BuildSign(Transform parent, Vector3 at)
        {
            var sign = new GameObject("OutOfOrderSign");
            sign.transform.SetParent(parent, false);
            sign.transform.localPosition = at;
            const float W = 3.6f, H = 1.6f, Bottom = 1.4f;
            var board = CopyLoadedModel(new[] { "SignRectWide_White", "SignRect_White" }, sign.transform, new Vector3(0f, Bottom, 0f), 180f, out string used);
            if (board != null)
            {
                var b = GirderLook.LocalBounds(board.transform, board.transform);
                board.transform.localScale = new Vector3(W / Mathf.Max(0.05f, b.size.x), H / Mathf.Max(0.05f, b.size.y), 2.5f);
                foreach (var rr in board.GetComponentsInChildren<Renderer>()) rr.sharedMaterials = Enumerable.Repeat(SignMat, Math.Max(1, rr.sharedMaterials.Length)).ToArray();
            }
            else Box(sign.transform, "Board", new Vector3(0f, Bottom + H / 2f, 0f), new Vector3(W, H, 0.12f), SignMat);
            foreach (var x in new[] { -W / 2f + 0.3f, W / 2f - 0.3f })
            {
                var post = CopyLoadedModel(new[] { "Pole" }, sign.transform, new Vector3(x, 0f, 0.12f), 0f, out _);
                if (post != null)
                {
                    var pb = GirderLook.LocalBounds(post.transform, post.transform);
                    post.transform.localScale = new Vector3(2.5f, (Bottom + H) / Mathf.Max(0.1f, pb.size.y), 2.5f);
                }
                else Box(sign.transform, "Post", new Vector3(x, (Bottom + H) / 2f, 0.12f), new Vector3(0.1f, Bottom + H, 0.1f), Steel);
            }
            // Unscaled text, just in front of the board (the side facing the switch, -z).
            var t = new GameObject("Text").AddComponent<TextMesh>();
            t.transform.SetParent(sign.transform, false);
            t.transform.localPosition = new Vector3(0f, Bottom + H / 2f, -0.2f);
            t.text = "OUT OF\nORDER"; t.fontSize = 100; t.characterSize = 0.065f; t.fontStyle = FontStyle.Bold;
            t.anchor = TextAnchor.MiddleCenter; t.alignment = TextAlignment.Center; t.color = new Color(0.02f, 0.02f, 0.02f);
            // A lamp above the sign shines on it, so it reads at night.
            var lamp = new GameObject("SignLamp").AddComponent<Light>();
            lamp.transform.SetParent(sign.transform, false);
            lamp.transform.localPosition = new Vector3(0f, Bottom + H + 1.6f, -2.2f);
            lamp.transform.LookAt(sign.transform.TransformPoint(new Vector3(0f, Bottom + H / 2f, 0f)));
            lamp.type = LightType.Spot; lamp.spotAngle = 70f; lamp.range = 9f; lamp.intensity = 2.2f; lamp.color = new Color(1f, 0.95f, 0.85f);
            Box(sign.transform, "LampArm", new Vector3(0f, Bottom + H + 0.8f, -1.1f), new Vector3(0.06f, 0.06f, 2.7f), Steel).transform.localRotation = Quaternion.Euler(36f, 0f, 0f);
            Box(sign.transform, "LampHead", new Vector3(0f, Bottom + H + 1.6f, -2.2f), new Vector3(0.35f, 0.2f, 0.35f), Steel);
            Log.Info($"Out of order sign: {(used != null ? "game sign " + used : "simple board")}.");
            return sign;
        }

        private static GameObject _sparkPrefab; private static bool _sparkLooked;
        /// <summary>The sparks the DE2 throws when a traction motor dies (DeadTractionMotorsController.sparksPrefab).</summary>
        private static GameObject SparkPrefab()
        {
            if (_sparkLooked) return _sparkPrefab;
            _sparkLooked = true;
            try
            {
                var de2 = TrainCarType.LocoShunter.ToV2()?.prefab;
                var all = new List<MonoBehaviour>();
                if (de2 != null) all.AddRange(de2.GetComponentsInChildren<MonoBehaviour>(true));
                all.AddRange(Resources.FindObjectsOfTypeAll<MonoBehaviour>().Where(m => m != null && m.GetType().Name == "DeadTractionMotorsController"));
                foreach (var m in all.Where(m => m != null && m.GetType().Name == "DeadTractionMotorsController"))
                {
                    foreach (var field in new[] { "sparksPrefab", "tmBlowPrefab" })
                    {
                        var g = m.GetType().GetField(field)?.GetValue(m) as GameObject;
                        if (g != null) { _sparkPrefab = g; Log.Info($"Welding sparks: the DE2's {field} ({g.name})."); return g; }
                    }
                }
                Log.Warn("The DE2 traction motor sparks weren't found; using built-in sparks.");
            }
            catch (Exception e) { Log.Warn("Looking for the DE2 sparks: " + e.Message); }
            return null;
        }

        // ---------------- helpers ----------------

        private static bool TerrainUnder(Vector3 w)
        {
            foreach (var t in Terrain.activeTerrains)
            {
                if (t == null || t.terrainData == null) continue;
                var tp = t.transform.position; var size = t.terrainData.size;
                if (w.x >= tp.x && w.z >= tp.z && w.x <= tp.x + size.x && w.z <= tp.z + size.z) return true;
            }
            return false;
        }

        private static float Ground(Transform r, Vector3 local, float fallback = -0.6f)
        {
            var w = r.TransformPoint(new Vector3(local.x, 0f, local.z));
            foreach (var t in Terrain.activeTerrains)
            {
                if (t == null || t.terrainData == null) continue;
                var tp = t.transform.position; var size = t.terrainData.size;
                if (w.x < tp.x || w.z < tp.z || w.x > tp.x + size.x || w.z > tp.z + size.z) continue;
                float h = t.SampleHeight(w) + tp.y;
                return r.InverseTransformPoint(new Vector3(w.x, h, w.z)).y;
            }
            return fallback;
        }

        private static GameObject Box(Transform parent, string name, Vector3 pos, Vector3 size, Material m)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            g.name = name; g.transform.SetParent(parent, false); g.transform.localPosition = pos; g.transform.localScale = size;
            g.GetComponent<Renderer>().sharedMaterial = m;
            UnityEngine.Object.Destroy(g.GetComponent<Collider>());
            return g;
        }

        private static GameObject Lamp(Transform parent, string name, Vector3 pos, Material m, Color c, Transform posFrame = null)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            g.name = name; g.transform.SetParent(parent, false);
            g.transform.position = (posFrame ?? parent).TransformPoint(pos);
            g.transform.localScale = Vector3.one * 0.7f;
            var ls = parent.lossyScale; g.transform.localScale = new Vector3(0.7f / ls.x, 0.7f / ls.y, 0.7f / ls.z);
            g.GetComponent<Renderer>().sharedMaterial = m;
            UnityEngine.Object.Destroy(g.GetComponent<Collider>());
            var l = new GameObject("Light").AddComponent<Light>();
            l.transform.SetParent(g.transform, false);
            l.type = LightType.Point; l.range = 18f; l.intensity = 2.5f; l.color = c;
            return g;
        }

        private static void Label(Transform parent, string text, Vector3 pos, Quaternion rot, float size, Color? color = null)
        {
            var t = new GameObject("Text").AddComponent<TextMesh>();
            t.transform.SetParent(parent, false);
            t.transform.localPosition = pos; t.transform.localRotation = rot;
            var ls = parent.lossyScale;
            t.transform.localScale = new Vector3(1f / Mathf.Max(0.01f, ls.x), 1f / Mathf.Max(0.01f, ls.y), 1f / Mathf.Max(0.01f, ls.z)) * 0.1f;
            t.text = text; t.characterSize = size; t.fontSize = 48; t.anchor = TextAnchor.MiddleCenter; t.alignment = TextAlignment.Center;
            t.color = color ?? Color.black;
        }

        /// <summary>
        /// One welding spot (Keith, 2027-01-01): the DE2's dead traction motor sparks (the bolts), the game's wheelslip
        /// sparks turned up to pop and fly, a burst of hot sparks that fall, a flickering arc light and the soldering
        /// gun's sound, louder than in the game. All switch on and off together, like a welder working.
        /// </summary>
        private static void Sparks(Transform parent, Vector3 at)
        {
            var spot = new GameObject("WeldSpot");
            spot.transform.SetParent(parent, false);
            spot.transform.localPosition = at;
            var systems = new List<ParticleSystem>();
            var bolts = SparkPrefab();
            if (bolts != null)
            {
                var fx = UnityEngine.Object.Instantiate(bolts, spot.transform, false);
                fx.name = "DE2Sparks";
                fx.transform.localPosition = Vector3.zero;
                foreach (var comp in fx.GetComponentsInChildren<MonoBehaviour>(true)) UnityEngine.Object.Destroy(comp); // effect only: no fire starting
                foreach (var c in fx.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.Destroy(c);
                fx.SetActive(true);
                systems.AddRange(fx.GetComponentsInChildren<ParticleSystem>(true));
            }
            var slip = WheelslipPrefab();
            if (slip != null)
            {
                foreach (var yaw in new[] { 60f, 180f, 300f })
                {
                    var fx = UnityEngine.Object.Instantiate(slip, spot.transform, false);
                    fx.name = "FlyingSparks";
                    fx.transform.localPosition = Vector3.zero;
                    fx.transform.localRotation = Quaternion.Euler(-35f, yaw, 0f); // up and outward
                    foreach (var comp in fx.GetComponentsInChildren<MonoBehaviour>(true)) UnityEngine.Object.Destroy(comp);
                    fx.SetActive(true);
                    foreach (var p in fx.GetComponentsInChildren<ParticleSystem>(true))
                    {
                        var em = p.emission; em.rateOverTimeMultiplier = Mathf.Max(em.rateOverTimeMultiplier, 60f) * 1.5f;
                        systems.Add(p);
                    }
                }
            }
            systems.Add(HotSparks(spot.transform));
            foreach (var p in systems) { var pm = p.main; pm.loop = true; pm.stopAction = ParticleSystemStopAction.None; }
            var arc = new GameObject("ArcLight").AddComponent<Light>();
            arc.transform.SetParent(spot.transform, false);
            arc.type = LightType.Point; arc.range = 5f; arc.intensity = 1f; arc.color = new Color(0.75f, 0.85f, 1f);
            AudioSource buzz = null;
            var clip = SolderClip();
            if (clip != null)
            {
                buzz = spot.AddComponent<AudioSource>();
                buzz.clip = clip; buzz.loop = true; buzz.playOnAwake = false;
                buzz.outputAudioMixerGroup = _solderMixer ?? WorldMixer();
                // Keith (2027-01-01): welding half as loud (volume 0.5 on both layers).
                buzz.volume = 0.5f; buzz.spatialBlend = 1f; buzz.dopplerLevel = 0f; buzz.priority = 16;
                FadeWithDistance(buzz);
                // A hand tool's sound is quiet: a second copy in step doubles it (Keith, 2027-01-01: couldn't hear it from the track).
                var twin = spot.AddComponent<AudioSource>();
                twin.clip = clip; twin.loop = true; twin.playOnAwake = false; twin.outputAudioMixerGroup = buzz.outputAudioMixerGroup;
                twin.volume = 0.5f; twin.spatialBlend = 1f; twin.dopplerLevel = 0f; twin.priority = 16;
                FadeWithDistance(twin);
            }
            spot.AddComponent<ArcFlicker>().Init(systems.ToArray(), arc, buzz);
        }

        /// <summary>
        /// Keith (2027-01-01): the welding was as loud far away as close by. Unity's logarithmic roll-off never reaches
        /// zero (past maxDistance it holds minDistance/maxDistance of full volume, ~19% here, and the clip is amplified),
        /// so the sound now follows our own curve: full volume within 25 m, fading out to silence at 150 m.
        /// </summary>
        internal static void FadeWithDistance(AudioSource a, float full = 25f, float silent = 150f)
        {
            a.rolloffMode = AudioRolloffMode.Custom;
            a.minDistance = 1f; a.maxDistance = silent;
            float f = full / silent;
            a.SetCustomCurve(AudioSourceCurveType.CustomRolloff, new AnimationCurve(
                new Keyframe(0f, 1f), new Keyframe(f, 1f), new Keyframe(f + (1f - f) * 0.35f, 0.35f), new Keyframe(f + (1f - f) * 0.7f, 0.08f), new Keyframe(1f, 0f)));
        }

        /// <summary>Hot sparks that burst out and fall (built here).</summary>
        private static ParticleSystem HotSparks(Transform parent)
        {
            var go = new GameObject("HotSparks");
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.4f, 1.2f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(2.5f, 7f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.04f, 0.1f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.9f, 0.5f), new Color(1f, 0.55f, 0.15f));
            main.gravityModifier = 1.4f;
            main.maxParticles = 600;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = ps.emission;
            em.rateOverTime = 40f;
            em.SetBursts(new[] { new ParticleSystem.Burst(0f, 40, 80, 50, 0.12f) });
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Hemisphere; shape.radius = 0.08f;
            go.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Stretch; r.velocityScale = 0.06f; r.lengthScale = 1.5f;
            var sh = Shader.Find("Legacy Shaders/Particles/Additive") ?? Shader.Find("Particles/Additive") ?? Shader.Find("Sprites/Default");
            r.sharedMaterial = new Material(sh) { name = "IronSpan_Spark", color = new Color(1f, 0.75f, 0.35f) };
            return ps;
        }

        private static GameObject _slip; private static bool _slipLooked;
        private static GameObject WheelslipPrefab()
        {
            if (_slipLooked) return _slip;
            _slipLooked = true;
            try { _slip = Resources.Load("WheelslipSparks", typeof(GameObject)) as GameObject; } catch { }
            Log.Info(_slip != null ? "Welding sparks: adding the game's wheelslip sparks." : "The game's wheelslip sparks weren't found.");
            return _slip;
        }

        private static AudioClip _solder; private static bool _solderLooked;
        /// <summary>The soldering gun's working sound (GadgetSolderingTool.soundSoldering), else any loaded clip named like it.</summary>
        private static AudioClip SolderClip()
        {
            if (_solderLooked) return _solder;
            _solderLooked = true;
            try
            {
                foreach (var m in Resources.FindObjectsOfTypeAll<MonoBehaviour>().Where(x => x != null && x.GetType().Name == "GadgetSolderingTool"))
                {
                    var src = m.GetType().GetField("soundSoldering")?.GetValue(m) as AudioSource;
                    if (src != null && src.clip != null) { _solder = src.clip; _solderMixer = src.outputAudioMixerGroup; break; }
                }
                if (_solder == null)
                    _solder = Resources.FindObjectsOfTypeAll<AudioClip>().FirstOrDefault(c => c != null && c.name != null &&
                        (c.name.IndexOf("solder", StringComparison.OrdinalIgnoreCase) >= 0 || c.name.IndexOf("weld", StringComparison.OrdinalIgnoreCase) >= 0));
                Log.Info(_solder != null ? $"Welding sound: {_solder.name} ({_solder.length:F1} s)." : "No soldering sound is loaded; the welding is silent.");
                if (_solder != null) _solder = Amplified(_solder);
            }
            catch (Exception e) { Log.Warn("Looking for the soldering sound: " + e.Message); }
            return _solder;
        }

        private static UnityEngine.Audio.AudioMixerGroup _solderMixer;

        /// <summary>Keith (2027-01-01): the soldering gun is far too quiet for a welding shop. A louder copy of the clip:
        /// normalised, then driven about 4x harder through a soft limiter (tanh), so it's loud without harsh clipping.</summary>
        private static AudioClip Amplified(AudioClip clip)
        {
            try
            {
                if (clip.loadState != AudioDataLoadState.Loaded) clip.LoadAudioData();
                var data = new float[clip.samples * clip.channels];
                if (!clip.GetData(data, 0)) { Log.Warn("The soldering sound's samples can't be read; it plays at its own volume, layered."); return clip; }
                float peak = 0f;
                foreach (var x in data) peak = Mathf.Max(peak, Mathf.Abs(x));
                if (peak < 1e-4f) return clip;
                float drive = Mathf.Min(4f / peak, 16f), norm = 0.97f / (float)Math.Tanh(drive * peak);
                for (int i = 0; i < data.Length; i++) data[i] = norm * (float)Math.Tanh(data[i] * drive);
                var loud = AudioClip.Create(clip.name + "_IronSpanLoud", clip.samples, clip.channels, clip.frequency, false);
                loud.SetData(data, 0);
                Log.Info($"Welding sound amplified: peak was {peak:0.000}, drive {drive:0.0}x, soft-limited.");
                return loud;
            }
            catch (Exception e) { Log.Warn("Amplifying the soldering sound failed: " + e.Message); return clip; }
        }

        private static UnityEngine.Audio.AudioMixerGroup _mixer; private static bool _mixerLooked;
        private static UnityEngine.Audio.AudioMixerGroup WorldMixer()
        {
            if (_mixerLooked) return _mixer;
            _mixerLooked = true;
            var groups = Resources.FindObjectsOfTypeAll<AudioSource>().Where(x => x != null && x.outputAudioMixerGroup != null).Select(x => x.outputAudioMixerGroup).Distinct().ToList();
            _mixer = groups.FirstOrDefault(g => g.name == "Outdoors") ?? groups.FirstOrDefault(g => g.name.IndexOf("Outdoor", StringComparison.OrdinalIgnoreCase) >= 0);
            return _mixer;
        }

        private static Material Emissive(string name, Color c, float glow)
        {
            var m = new Material(Shader.Find("Standard")) { name = "IronSpan_" + name, color = c };
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", c * glow);
            return m;
        }

        private static Material Plain(string name, Color c, float gloss = 0.2f, float metal = 0f)
        {
            var m = new Material(Shader.Find("Standard")) { name = "IronSpan_" + name, color = c };
            m.SetFloat("_Glossiness", gloss); m.SetFloat("_Metallic", metal);
            return m;
        }

        private static Material Red => _red ?? (_red = Emissive("CraneRed", new Color(1f, 0.08f, 0.05f), 3f));
        private static Material Amber => _amber ?? (_amber = Emissive("CraneAmber", new Color(1f, 0.6f, 0.08f), 2.5f));
        private static Material CrateMat => _crateMat ?? (_crateMat = Plain("Crate", new Color(0.55f, 0.42f, 0.25f)));
        private static Material Steel => _steel ?? (_steel = GameModels.GetMaterial("MB_TrimMetal") ?? Plain("CraneSteel", new Color(0.3f, 0.31f, 0.33f), 0.4f, 0.6f));
        private static Material Wood => _wood ?? (_wood = Plain("Dunnage", new Color(0.36f, 0.26f, 0.16f)));
        private static Material SignMat => _signMat ?? (_signMat = Plain("SignDullWhite", new Color(0.78f, 0.78f, 0.74f), 0.08f));
    }

    /// <summary>Red lamps glow steadily-ish (slow pulse); amber beacons flash.</summary>
    internal sealed class Blinker : MonoBehaviour
    {
        private List<GameObject> _red, _amber;
        public void Init(List<GameObject> red, List<GameObject> amber) { _red = red; _amber = amber; }
        private void Update()
        {
            bool flash = (Time.time % 1.2f) < 0.6f;
            if (_amber != null) foreach (var g in _amber) if (g != null && g.activeSelf) { var l = g.GetComponentInChildren<Light>(); if (l != null) l.enabled = flash; }
            if (_red != null) foreach (var g in _red) if (g != null && g.activeSelf) { var l = g.GetComponentInChildren<Light>(); if (l != null) l.intensity = 1.8f + Mathf.Sin(Time.time * 2f); }
        }
    }

    /// <summary>A welding arc: bursts of sparks with a flickering blue-white light, with short pauses.</summary>
    internal sealed class ArcFlicker : MonoBehaviour
    {
        private ParticleSystem[] _ps; private Light _light; private AudioSource _audio; private float _next; private bool _on;
        public void Init(ParticleSystem[] ps, Light l, AudioSource a = null) { _ps = ps; _light = l; _audio = a; _next = Time.time + UnityEngine.Random.Range(0f, 2f); }
        private void OnDisable() { foreach (var a in GetComponents<AudioSource>()) a.Stop(); }
        private void Update()
        {
            if (Time.time >= _next) { _on = !_on; _next = Time.time + (_on ? UnityEngine.Random.Range(3f, 7f) : UnityEngine.Random.Range(0.5f, 1.5f)); }
            if (_ps != null) foreach (var p in _ps) { if (p == null) continue; if (_on && !p.isPlaying) p.Play(); else if (!_on && p.isPlaying) p.Stop(); }
            if (_light != null) _light.intensity = _on ? UnityEngine.Random.Range(0.5f, 1.4f) : 0f;
            if (_audio != null)
            {
                if (_on && !_audio.isPlaying) { float t0 = UnityEngine.Random.Range(0f, Mathf.Max(0f, _audio.clip.length - 0.5f)); foreach (var a in GetComponents<AudioSource>()) { a.time = t0; a.Play(); } }
                else if (!_on && _audio.isPlaying) foreach (var a in GetComponents<AudioSource>()) a.Stop();
            }
        }
    }

    /// <summary>A metal clank, borrowed from the game's loaded sounds (couplers, impacts); silent if none is loaded.</summary>
    internal static class Clank
    {
        private static readonly string[] Preferred = { "coupl", "clank", "impact", "metal_hit", "hit_metal", "metal" };
        private static AudioClip _clip; private static bool _looked;
        public static void Play(Vector3 at)
        {
            try
            {
                if (_clip == null && !_looked)
                {
                    _looked = true;
                    var clips = Resources.FindObjectsOfTypeAll<AudioClip>().Where(c => c != null && !string.IsNullOrEmpty(c.name)).ToList();
                    foreach (var k in Preferred)
                    {
                        _clip = clips.Where(c => c.name.ToLowerInvariant().Contains(k) && c.length > 0.2f && c.length < 4f).OrderBy(c => c.length).FirstOrDefault();
                        if (_clip != null) break;
                    }
                    Log.Info(_clip != null ? $"Crane clank sound: {_clip.name} ({_clip.length:F1} s)." : "No clank sound is loaded; the crane sets girders down silently.");
                }
                if (_clip == null) return;
                AudioSource.PlayClipAtPoint(_clip, at, 1f);
            }
            catch (Exception e) { Log.Warn("Clank: " + e.Message); }
        }
    }
}
