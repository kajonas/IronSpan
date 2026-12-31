using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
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
        private static GameObject _broken, _working, _trolley, _hook, _cable, _load, _groundHook, _crate, _sign, _plates, _sparks;
        private static readonly List<GameObject> RedLamps = new List<GameObject>(), Beacons = new List<GameObject>();
        private static readonly List<Light> Floods = new List<Light>();
        private static float _retryAt;
        private static Look _look = Look.Broken;
        private static float _boomSide = -1f;   // -1: the boom reaches to the crane's left (-x)
        private static Material _red, _amber, _crateMat, _steel, _wood, _signMat;

        public const float TrolleyY = 23.2f, StackX = -24.5f, ParkZ = -40f;

        public static bool Built => Root != null;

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

            // Trolley, cable and hook block (repaired look); they ride under the boom.
            _trolley = Box(Crane, "Trolley", new Vector3(0f, TrolleyY, 0f), new Vector3(3.2f, 1.6f, 4.2f), Steel);
            _hook = new GameObject("HookBlock");
            _hook.transform.SetParent(Crane, false);
            Box(_hook.transform, "Block", new Vector3(0f, 0.6f, 0f), new Vector3(1.2f, 1.2f, 0.7f), Amber);
            Box(_hook.transform, "Spreader", new Vector3(0f, 0f, 0f), new Vector3(0.4f, 0.25f, 10f), Steel);
            _cable = Box(Crane, "Cables", Vector3.zero, new Vector3(0.12f, 1f, 0.12f), Steel);
            _load = GirderLook.Make(_hook.transform, new Vector3(0f, -GirderLook.Depth - 0.3f, 0f), 0f, "HookGirder");
            _load.SetActive(false);
            SetTrolley(StackX * 0.6f, 12f);

            // Broken look: hook resting on the ground, the gearbox crate, red lamps and the sign.
            float g0 = Ground(r, new Vector3(0f, 0f, ParkZ));
            _groundHook = new GameObject("FallenHook");
            _groundHook.transform.SetParent(Crane, false);
            Box(_groundHook.transform, "Block", new Vector3(-9f, g0 + 0.35f, 2f), new Vector3(1.2f, 0.7f, 1.3f), Amber).transform.localRotation = Quaternion.Euler(0f, 0f, 80f);
            Box(_groundHook.transform, "SlackCable", new Vector3(-9f, g0 + 0.1f, 5f), new Vector3(0.12f, 0.12f, 6f), Steel);
            _crate = Box(r, "GearboxCrate", new Vector3(-9f, Ground(r, new Vector3(-9f, 0f, ParkZ - 14f)) + 0.9f, ParkZ - 14f), new Vector3(2.4f, 1.8f, 3.2f), CrateMat);
            Label(_crate.transform, "GEARBOX\nHOIST No.1", new Vector3(0.51f, 0.1f, 0f), Quaternion.Euler(0f, -90f, 0f), 0.4f);
            foreach (var p in new[] { new Vector3(-7f, 39.6f, 0f), new Vector3(7f, 39.6f, 0f) })
                RedLamps.Add(Lamp(Crane, "RedLamp", p, Red, new Color(1f, 0.1f, 0.05f)));
            _sign = new GameObject("OutOfServiceSign");
            _sign.transform.SetParent(Crane, false);
            var board = Box(_sign.transform, "Board", new Vector3(-6.2f, 3.2f, -6f), new Vector3(0.1f, 1.4f, 3.2f), SignMat);
            Label(board.transform, "OUT OF\nSERVICE", new Vector3(0.6f, 0f, 0f), Quaternion.Euler(0f, -90f, 0f), 1.2f, new Color(0.85f, 0.05f, 0.05f));

            // Repaired look: amber beacons on the portal and the boom tip, floodlights under the boom.
            foreach (var p in new[] { new Vector3(-7f, 39.6f, 0f), new Vector3(7f, 39.6f, 0f), new Vector3(-44f, 29.2f, 0f) })
                Beacons.Add(Lamp(Crane, "Beacon", p, Amber, new Color(1f, 0.6f, 0.1f)));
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

            // The girder stack under the boom on the open side: 4 abreast, 2 tiers, 3 lengths along the spur.
            var stack = new GameObject("GirderStack").transform;
            stack.SetParent(r, false);
            float len = GirderLook.Length;
            for (int k = 0; k < 3; k++)
            {
                float z = -22f - k * (len + 2.5f); // House_02 stands left of the last 10 m
                float gy = Ground(r, new Vector3(StackX, 0f, z)) + 0.25f;
                foreach (var dz in new[] { -len / 2f + 1f, 0f, len / 2f - 1f })
                {
                    Box(stack, "Dunnage", new Vector3(StackX, gy - 0.12f, z + dz), new Vector3(6f, 0.25f, 0.3f), Wood);
                    Box(stack, "Dunnage", new Vector3(StackX, gy + GirderLook.Depth + 0.12f, z + dz), new Vector3(6f, 0.25f, 0.3f), Wood);
                }
                for (int i = 0; i < 4; i++)
                    for (int t = 0; t < 2; t++)
                        GirderLook.Make(stack, new Vector3(StackX - 1.8f + i * 1.2f, gy + t * (GirderLook.Depth + 0.25f), z), 0f, "StackGirder");
            }

            // Working extras (Keith, 2026-12-31): stacked steel plate and welding sparks, only once the line is open.
            _plates = new GameObject("SteelPlates");
            _plates.transform.SetParent(r, false);
            foreach (var z in new[] { -26f, -44f })
            {
                float gy = Ground(r, new Vector3(-35f, 0f, z)) + 0.15f;
                Box(_plates.transform, "Skid", new Vector3(-35f, gy - 0.05f, z), new Vector3(2.8f, 0.2f, 9f), Wood);
                for (int i = 0; i < 14; i++)
                    Box(_plates.transform, "Plate", new Vector3(-35f + (i % 3 - 1) * 0.04f, gy + 0.08f + i * 0.07f, z + (i % 2) * 0.05f), new Vector3(2.5f, 0.06f, 8f), Steel);
            }
            _sparks = new GameObject("WeldingSparks");
            _sparks.transform.SetParent(r, false);
            Sparks(_sparks.transform, new Vector3(StackX - 2.6f, Ground(r, new Vector3(StackX, 0f, -24f)) + 2.2f, -24f));
            Sparks(_sparks.transform, new Vector3(StackX + 2.4f, Ground(r, new Vector3(StackX, 0f, -40f)) + 4.6f, -40f));
            Sparks(_sparks.transform, new Vector3(-33.5f, Ground(r, new Vector3(-35f, 0f, -44f)) + 1.2f, -44f));

            // The CRANE panel by the loco end of the set, on the open side (a copy of the game's Cargo Transfer panel).
            float trainLen = GirderLine.ExpectedSetLength();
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
            foreach (var g in new[] { _trolley, _hook, _cable }) if (g != null) g.SetActive(!broken);
            foreach (var g in new[] { _groundHook, _crate, _sign }) if (g != null) g.SetActive(broken);
            foreach (var g in RedLamps) if (g != null) g.SetActive(broken);
            foreach (var g in Beacons) if (g != null) g.SetActive(!broken);
            foreach (var l in Floods) if (l != null) l.enabled = !broken;
            if (_plates != null) _plates.SetActive(working);
            if (_sparks != null) _sparks.SetActive(working);
            SetDisplay(IdleText());
        }

        public static string IdleText() => _look == Look.Broken
            ? "GIRDER CRANE\nOUT OF SERVICE\n\nHoist gearbox failed. Crane\nparts are on order: see your\nWork Order (Oversize Load)."
            : _look == Look.Repaired
            ? "GIRDER CRANE REPAIRED\n\nThe welding shop needs argon,\nacetylene and tools before\nthe first girders are ready."
            : "THIS MACHINE LOADS:\nBRIDGE GIRDERS\n\nThe caboose and six flatcars\non this spur, stopped, then\npull the lever to LOAD.";

        // ---------------- moving the crane (loading) ----------------

        /// <summary>Puts the crane over the spur at <paramref name="z"/> (site frame), following the track's heading there.</summary>
        public static void PlaceCrane(float z)
        {
            if (Crane == null || Root == null) return;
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
            _cable.transform.localScale = new Vector3(0.12f, Mathf.Max(0.1f, drop), 0.12f);
        }

        public static void ShowLoad(bool on) { if (_load != null) _load.SetActive(on); }

        /// <summary>Height of the ground under the crane (crane frame y) at its current place.</summary>
        public static float CraneGround() => Crane == null || Root == null ? 0f : Ground(Root.transform, Crane.localPosition) - Crane.localPosition.y;

        /// <summary>One crane load: travel over the car, pick a girder off the stack, set it down on the car.</summary>
        public static IEnumerator LoadOne(Vector3 carWorld, float carDeckWorldY, float seconds)
        {
            if (Crane == null) yield break;
            float zFrom = Crane.localPosition.z, zTo = SiteZ(carWorld);
            float travel = seconds * 0.25f, pick = seconds * 0.35f, set = seconds * 0.4f;
            for (float t = 0f; t < travel; t += Time.deltaTime) { PlaceCrane(Mathf.Lerp(zFrom, zTo, Smooth(t / travel))); yield return null; }
            PlaceCrane(zTo);
            float g = CraneGround();
            float stackTop = g + GirderLook.Depth * 2f + 0.6f;
            // Over the stack, down, up with a girder.
            for (float t = 0f; t < pick; t += Time.deltaTime)
            {
                float k = t / pick;
                float x = Mathf.Lerp(0f, StackX, Smooth(Mathf.Min(1f, k * 2f)));
                float drop = TrolleyY - stackTop - 0.6f;
                float d = k < 0.5f ? 4f : Mathf.Lerp(4f, drop, Mathf.Sin((k - 0.5f) * 2f * Mathf.PI));
                SetTrolley(x, d);
                if (k > 0.75f) ShowLoad(true);
                yield return null;
            }
            ShowLoad(true);
            // Over the car and down onto its deck.
            float deck = Crane.InverseTransformPoint(new Vector3(Crane.position.x, carDeckWorldY, Crane.position.z)).y;
            float setDrop = TrolleyY - (deck + GirderLook.Depth + 0.3f);
            for (float t = 0f; t < set; t += Time.deltaTime)
            {
                float k = t / set;
                SetTrolley(Mathf.Lerp(StackX, 0f, Smooth(Mathf.Min(1f, k * 1.6f))), Mathf.Lerp(4f, setDrop, Smooth(Mathf.Max(0f, k - 0.5f) * 2f)));
                yield return null;
            }
            SetTrolley(0f, setDrop);
            ShowLoad(false);
            Clank.Play(carWorld + Vector3.up * 2f);
        }

        public static IEnumerator Park()
        {
            if (Crane == null) yield break;
            float from = Crane.localPosition.z;
            for (float t = 0f; t < 2f; t += Time.deltaTime) { PlaceCrane(Mathf.Lerp(from, ParkZ, Smooth(t / 2f))); SetTrolley(Mathf.Lerp(0f, StackX * 0.6f, t / 2f), Mathf.Lerp(4f, 12f, t / 2f)); yield return null; }
            PlaceCrane(ParkZ); SetTrolley(StackX * 0.6f, 12f);
        }

        private static float Smooth(float k) { k = Mathf.Clamp01(k); return k * k * (3f - 2f * k); }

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

        private static GameObject Lamp(Transform parent, string name, Vector3 pos, Material m, Color c)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            g.name = name; g.transform.SetParent(parent, false); g.transform.localPosition = pos; g.transform.localScale = Vector3.one * 0.7f;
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

        private static void Sparks(Transform parent, Vector3 at)
        {
            var go = new GameObject("Sparks");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = at;
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.25f, 0.7f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.5f, 4.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.07f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.85f, 0.4f), new Color(1f, 0.55f, 0.15f));
            main.gravityModifier = 1.2f;
            main.maxParticles = 300;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = ps.emission;
            em.rateOverTime = 0f;
            em.SetBursts(new[] { new ParticleSystem.Burst(0f, 25, 45, 50, 0.07f) });
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere; shape.radius = 0.05f;
            var r = go.GetComponent<ParticleSystemRenderer>();
            var sh = Shader.Find("Legacy Shaders/Particles/Additive") ?? Shader.Find("Particles/Additive") ?? Shader.Find("Sprites/Default");
            r.sharedMaterial = new Material(sh) { name = "IronSpan_Spark", color = new Color(1f, 0.75f, 0.35f) };
            var light = new GameObject("ArcLight").AddComponent<Light>();
            light.transform.SetParent(go.transform, false);
            light.type = LightType.Point; light.range = 7f; light.intensity = 2.5f; light.color = new Color(0.75f, 0.85f, 1f);
            go.AddComponent<ArcFlicker>().Init(ps, light);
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
        private static Material SignMat => _signMat ?? (_signMat = Plain("SignWhite", new Color(0.95f, 0.95f, 0.92f)));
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
        private ParticleSystem _ps; private Light _light; private float _next; private bool _on;
        public void Init(ParticleSystem ps, Light l) { _ps = ps; _light = l; }
        private void Update()
        {
            if (Time.time >= _next) { _on = !_on; _next = Time.time + (_on ? UnityEngine.Random.Range(2f, 5f) : UnityEngine.Random.Range(0.6f, 2f)); }
            if (_ps != null) { if (_on && !_ps.isPlaying) _ps.Play(); else if (!_on && _ps.isPlaying) _ps.Stop(); }
            if (_light != null) _light.intensity = _on ? UnityEngine.Random.Range(1.2f, 3.5f) : 0f;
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
