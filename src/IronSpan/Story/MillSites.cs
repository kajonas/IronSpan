using System;
using System.Collections.Generic;
using System.Linq;
using DV.CabControls;
using IronSpan.Cargo;
using IronSpan.Core;
using IronSpan.World;
using UnityEngine;

namespace IronSpan.Story
{
    /// <summary>
    /// The blast furnace at the end of the furnace spur (SM-Z1O) and the steel shop at the end of the steel shop
    /// spur (SM-Z2P), each with a control panel the player presses. Built at runtime from simple shapes, parented
    /// to the spur's rail track (so they move with the world), never saved, removed with the mod.
    /// </summary>
    internal static class MillSites
    {
        public sealed class Site
        {
            public string TrackId;
            public string Name;
            public GameObject Root;
            public Transform Panel;
            public Action Pressed;
            public bool ButtonWorks;
            public GamePanel Game;
            public float RetryAt;
            // Ground levelled under the building: target height (site frame), area, and the original heights.
            public float? LevelY; public Rect LevelArea; public float LevelClipX; public float NextLevelCheck;
            public readonly List<(TerrainData data, int x, int y, float[,] heights)> LevelUndo = new List<(TerrainData, int, int, float[,])>();
            // Lit (working) or dormant look: window materials, glowing metal shapes and lights (Keith, 2026-12-30).
            public readonly List<(MeshRenderer mr, Material[] dark, Material[] lit)> Windows = new List<(MeshRenderer, Material[], Material[])>();
            public readonly List<Renderer> HotShapes = new List<Renderer>();
            public readonly List<Light> Lights = new List<Light>();
            public bool Lit;
        }

        private static Site _building; // the site being built, for GlowWindows

        public static readonly Site Furnace = new Site { TrackId = Chapter3.FurnaceTrackId, Name = "blast furnace" };
        public static readonly Site Shop = new Site { TrackId = Chapter3.ShopTrackId, Name = "steel shop" };
        private static readonly Site[] Sites = { Furnace, Shop };

        private static Material _brick, _steel, _rust, _concrete, _roof, _glow, _panelMat, _buttonMat;

        public static void Update(bool wanted)
        {
            foreach (var s in Sites)
            {
                if (!wanted) { Clear(s); continue; }
                if (s.Root != null) { KeepLevel(s); continue; }
                if (Time.time < s.RetryAt) continue;
                s.RetryAt = Time.time + 20f;
                try { Build(s); }
                catch (Exception e) { Log.Warn($"Building the {s.Name} failed: {e.Message}"); Clear(s); }
            }
        }

        public static void ClearAll() { foreach (var s in Sites) Clear(s); }

        /// <summary>Working (glowing windows, molten metal, lights) or dormant (dark and cold) look.</summary>
        public static void SetLit(Site s, bool lit)
        {
            if (s.Lit == lit) return;
            s.Lit = lit;
            ApplyLit(s, force: false);
        }

        private static void ApplyLit(Site s, bool force)
        {
            if (s.Root == null) return;
            foreach (var w in s.Windows) if (w.mr != null) w.mr.sharedMaterials = s.Lit ? w.lit : w.dark;
            foreach (var r in s.HotShapes) if (r != null) r.enabled = s.Lit;
            foreach (var l in s.Lights) if (l != null) l.enabled = s.Lit;
            SetDisplay(s, IdleText(s));
        }

        /// <summary>Test: tear down and rebuild both buildings now (re-reads the game models).</summary>
        public static string DevRebuild()
        {
            ClearAll();
            GameModels.ResetLookups();
            foreach (var s in Sites) s.RetryAt = 0f;
            Update(true);
            return $"Rebuilt: furnace {(Furnace.Root != null ? "OK" : "not built")}, steel shop {(Shop.Root != null ? "OK" : "not built")}. " +
                   string.Join(" | ", GameModels.Report.Skip(Math.Max(0, GameModels.Report.Count - 4)));
        }

        private static void Clear(Site s)
        {
            if (s.Root != null) UnityEngine.Object.Destroy(s.Root);
            UndoLevel(s);
            s.Root = null; s.Panel = null; s.ButtonWorks = false; s.Game = null;
        }

        /// <summary>Distance from the player to a site's panel, or infinity.</summary>
        public static float PlayerDistance(Site s)
        {
            var p = PlayerManager.PlayerTransform;
            return p == null || s.Panel == null ? float.PositiveInfinity : Vector3.Distance(p.position, s.Panel.position);
        }

        // ---------------- building ----------------

        private static void Build(Site s)
        {
            var track = Chapter3.TrackById(s.TrackId);
            if (track == null || !RailTrackRegistry.LogicToRailTrack.TryGetValue(track, out var rail) || rail == null) return;
            var ps = rail.GetKinkedPointSet();
            if (ps?.points == null || ps.points.Length < 2) return;
            // The buffer end is the end of the spur away from the switch (the switch end has a junction).
            bool endIsLast = rail.outJunction == null;
            var end = endIsLast ? ps.points[ps.points.Length - 1] : ps.points[0];
            Vector3 endPos = (Vector3)end.position + SiteMarkers.CurrentMove();
            Vector3 fwd = Vector3.ProjectOnPlane(endIsLast ? end.forward : -end.forward, Vector3.up).normalized; // pointing into the buffer
            if (!TerrainUnder(endPos)) return; // wait until the ground there is loaded, so things sit on it
            var root = new GameObject("IronSpan_" + (s == Furnace ? "BlastFurnace" : "SteelShop"));
            root.transform.SetParent(rail.transform, true);
            root.transform.position = endPos;
            root.transform.rotation = Quaternion.LookRotation(fwd, Vector3.up);
            s.Root = root;
            // Local frame: +z along the track toward the buffer, +x to the right, origin at the buffer on the rail top.
            s.Windows.Clear(); s.HotShapes.Clear(); s.Lights.Clear();
            _building = s;
            try { if (s == Furnace) BuildFurnace(root.transform, s); else BuildShop(root.transform, s); }
            finally { _building = null; }
            s.Lights.AddRange(root.GetComponentsInChildren<Light>(true));
            s.HotShapes.AddRange(root.GetComponentsInChildren<Renderer>(true).Where(x => x.sharedMaterial != null && x.sharedMaterial == Glow));
            ApplyLit(s, force: true);
            Log.Info($"Built the {s.Name} at the end of {s.TrackId} ({(s.ButtonWorks ? "panel button ready" : "panel works by standing at it")}).");
        }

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

        /// <summary>The game model used for the steel shop (Keith's pick).</summary>
        public static string ShopModel = "Factory_Old";

        private static Material Mat(string game, Material fallback) => GameModels.GetMaterial(game) ?? fallback;

        private static void BuildFurnace(Transform r, Site s)
        {
            // Game models: the refinery's distillation tower as the furnace shaft, the old factory as the furnace
            // works behind it, the power plant chimney as the stack.
            if (!GameModels.Has("DistillationTower_LOD0")) { Log.Warn("Game models unavailable; using the simple furnace."); BuildFurnaceSimple(r, s); return; }
            var concrete = Mat("MB_ConcreteRough", Concrete);
            var rusty = Mat("MB_TrimMetalRusty", Steel);
            var sheets = Mat("MB_SheetsHorRustyWhite", Roof);
            const float runnerZ = -24f;
            // The old factory (furnace works) right beside the cast house. In the model its main hall runs from
            // z -40 to +6 with walls at x +-16.8; the wider back block (with its two tall stacks) sits beyond the
            // buffer, where it can't reach over the track.
            const float hallHalfWidth = 16.8f, hallSouth = -40f;
            float worksEast = -8f;
            var worksAt = new Vector3(worksEast - hallHalfWidth, 0f, -5f);
            var works = PlaceModel(r, "Factory_Old", worksAt, 0f, 1f, concrete, padMaxX: worksEast);
            GlowWindows(works); // Keith (2026-12-30): same hot-metal glow as the steel shop
            // The tower (furnace shaft) in front of the factory's south end, against its wall, near the track.
            var tower = GameModels.GetMesh("DistillationTower_LOD0");
            float towerHalf = tower != null ? tower.bounds.size.z / 2f : 6.5f;
            float towerHalfX = tower != null ? tower.bounds.size.x / 2f : 6.5f;
            PlaceModel(r, "DistillationTower_LOD0", new Vector3(worksEast - towerHalfX - 0.5f, 0f, worksAt.z + hallSouth - towerHalf), 0f, 1f, concrete);
            // Cast house: a roof on steel columns over the last 30 m of track, open on the right.
            float len = 30f, width = 14f, height = 10.5f, roofT = 0.4f;
            float roofUnder = height - roofT / 2f;
            for (int i = 0; i <= 3; i++)
            {
                float z = -len + i * (len / 3f);
                Column(r, "ColL" + i, -width / 2f, z, roofUnder + 0.05f, rusty);
                Column(r, "ColR" + i, width / 2f, z, roofUnder + 0.05f, rusty);
            }
            NoCollider(Box(r, "CastRoof", new Vector3(0f, height, -len / 2f), new Vector3(width + 1f, roofT, len + 1f), sheets));
            NoCollider(Box(r, "RoofBeamL", new Vector3(-width / 2f, roofUnder - 0.2f, -len / 2f), new Vector3(0.4f, 0.4f, len + 0.5f), rusty));
            NoCollider(Box(r, "RoofBeamR", new Vector3(width / 2f, roofUnder - 0.2f, -len / 2f), new Vector3(0.4f, 0.4f, len + 0.5f), rusty));
            Box(r, "CastWall", new Vector3(-width / 2f, height * 0.7f, -len / 2f), new Vector3(0.25f, height * 0.6f, len), sheets);
            // The glowing iron runner from the furnace works' wall to the spout over the cars, on steel trestles.
            // No colliders over the track: the game won't place cars where something overlaps them.
            float runLen = -worksEast + 0.5f; // into the factory wall
            NoCollider(Box(r, "Runner", new Vector3(-runLen / 2f, 6.4f, runnerZ), new Vector3(runLen, 0.5f, 1.2f), Glow));
            NoCollider(Box(r, "RunnerTrough", new Vector3(-runLen / 2f, 6.05f, runnerZ), new Vector3(runLen + 0.2f, 0.3f, 1.6f), rusty));
            NoCollider(Box(r, "Spout", new Vector3(0f, 5.8f, runnerZ), new Vector3(1.2f, 1.4f, 1.2f), Glow));
            var light = new GameObject("TapGlow").AddComponent<Light>();
            light.transform.SetParent(r, false);
            light.transform.localPosition = new Vector3(0f, 4.5f, runnerZ);
            light.type = LightType.Point; light.range = 22f; light.intensity = 3f; light.color = new Color(1f, 0.55f, 0.2f);
            Panel(r, s, new Vector3(3.6f, 0f, -len - 3f), "POUR");
        }

        // ---------------- standing things on the ground ----------------

        /// <summary>Height of the ground under a point, in the site's local frame, or null if no terrain is loaded there.</summary>
        private static float? GroundLocalY(Transform r, Vector3 local)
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
            return null;
        }

        private static float Ground(Transform r, Vector3 local, float fallback = -0.6f) => GroundLocalY(r, local) ?? fallback;

        /// <summary>A steel column from the ground up to <paramref name="top"/>.</summary>
        private static void Column(Transform r, string name, float x, float z, float top, Material m)
        {
            float bottom = Ground(r, new Vector3(x, 0f, z)) - 0.3f;
            Box(r, name, new Vector3(x, (top + bottom) / 2f, z), new Vector3(0.5f, top - bottom, 0.5f), m);
        }

        /// <summary>Places a game model with its base on the lowest ground under its footprint, on a concrete pad.</summary>
        private static GameObject PlaceModel(Transform r, string mesh, Vector3 at, float yaw, float scale, Material pad, float padMaxX = float.MaxValue)
        {
            var m = GameModels.GetMesh(mesh);
            if (m == null) return null;
            var half = new Vector3(m.bounds.size.x, 0f, m.bounds.size.z) * (scale / 2f);
            float y = float.MaxValue;
            foreach (var c in new[] { Vector3.zero, new Vector3(half.x, 0, half.z), new Vector3(-half.x, 0, half.z), new Vector3(half.x, 0, -half.z), new Vector3(-half.x, 0, -half.z) })
                y = Math.Min(y, Ground(r, at + c, -0.5f));
            y -= 0.15f;
            float padMin = at.x - half.x - 1.5f, padMax = Math.Min(at.x + half.x + 1.5f, padMaxX);
            Box(r, mesh + "_Pad", new Vector3((padMin + padMax) / 2f, y - 3f, at.z), new Vector3(padMax - padMin, 6f, half.z * 2f + 3f), pad);
            return GameModels.Spawn(mesh, r, new Vector3(at.x, y, at.z), yaw, scale);
        }

        // ---------------- levelling the ground (runtime only, never saved) ----------------

        private const float LevelFalloff = 12f;

        /// <summary>Flattens the terrain over <paramref name="area"/> (site frame x/z) to the area's median height,
        /// blending back to the natural ground over a margin. Nothing past <paramref name="clipX"/> (towards the track)
        /// is touched.</summary>
        private static void Level(Transform r, Site s, Rect area, float clipX)
        {
            var samples = new List<float>();
            for (int i = 0; i <= 4; i++)
                for (int j = 0; j <= 4; j++)
                {
                    var g = GroundLocalY(r, new Vector3(area.xMin + area.width * i / 4f, 0f, area.yMin + area.height * j / 4f));
                    if (g.HasValue) samples.Add(g.Value);
                }
            if (samples.Count == 0) return;
            samples.Sort();
            s.LevelY = samples[samples.Count / 2];
            s.LevelArea = area; s.LevelClipX = clipX;
            ApplyLevel(r, s);
            Log.Info($"Levelled the ground under the {s.Name} to {s.LevelY:0.0} m (natural ground {samples[0]:0.0} to {samples[samples.Count - 1]:0.0} m).");
        }

        private static void ApplyLevel(Transform r, Site s)
        {
            if (!s.LevelY.HasValue) return;
            UndoLevel(s, keepTarget: true);
            var area = s.LevelArea; float target = s.LevelY.Value;
            // World-space box around the area plus its margin.
            var wmin = new Vector3(float.MaxValue, 0, float.MaxValue); var wmax = new Vector3(float.MinValue, 0, float.MinValue);
            foreach (var c in new[] { new Vector2(area.xMin - LevelFalloff, area.yMin - LevelFalloff), new Vector2(area.xMax + LevelFalloff, area.yMin - LevelFalloff),
                                      new Vector2(area.xMin - LevelFalloff, area.yMax + LevelFalloff), new Vector2(area.xMax + LevelFalloff, area.yMax + LevelFalloff) })
            {
                var w = r.TransformPoint(new Vector3(c.x, 0f, c.y));
                wmin = Vector3.Min(wmin, w); wmax = Vector3.Max(wmax, w);
            }
            foreach (var t in Terrain.activeTerrains)
            {
                if (t == null || t.terrainData == null) continue;
                var td = t.terrainData; var tp = t.transform.position; var size = td.size; int res = td.heightmapResolution;
                int x0 = Mathf.Clamp(Mathf.FloorToInt((wmin.x - tp.x) / size.x * (res - 1)), 0, res - 1);
                int x1 = Mathf.Clamp(Mathf.CeilToInt((wmax.x - tp.x) / size.x * (res - 1)), 0, res - 1);
                int y0 = Mathf.Clamp(Mathf.FloorToInt((wmin.z - tp.z) / size.z * (res - 1)), 0, res - 1);
                int y1 = Mathf.Clamp(Mathf.CeilToInt((wmax.z - tp.z) / size.z * (res - 1)), 0, res - 1);
                if (x1 <= x0 || y1 <= y0) continue;
                int w = x1 - x0 + 1, h = y1 - y0 + 1;
                var orig = td.GetHeights(x0, y0, w, h);
                var heights = (float[,])orig.Clone();
                bool changed = false;
                for (int iy = 0; iy < h; iy++)
                    for (int ix = 0; ix < w; ix++)
                    {
                        float wx = tp.x + (x0 + ix) / (float)(res - 1) * size.x;
                        float wz = tp.z + (y0 + iy) / (float)(res - 1) * size.z;
                        float natural = tp.y + orig[iy, ix] * size.y;
                        var l = r.InverseTransformPoint(new Vector3(wx, natural, wz));
                        float dx = Mathf.Max(area.xMin - l.x, 0f, l.x - area.xMax);
                        float dz = Mathf.Max(area.yMin - l.z, 0f, l.z - area.yMax);
                        float d = Mathf.Sqrt(dx * dx + dz * dz);
                        float k = 1f - Mathf.SmoothStep(0f, 1f, d / LevelFalloff);
                        // Fade out before the track bed.
                        k *= 1f - Mathf.SmoothStep(0f, 1f, (l.x - (s.LevelClipX - 2f)) / 2f);
                        if (k <= 0f) continue;
                        // Target height in world space at this point.
                        float wantY = r.TransformPoint(new Vector3(l.x, target, l.z)).y;
                        heights[iy, ix] = Mathf.Lerp(orig[iy, ix], (wantY - tp.y) / size.y, k);
                        changed = true;
                    }
                if (!changed) continue;
                td.SetHeights(x0, y0, heights);
                s.LevelUndo.Add((td, x0, y0, orig));
            }
        }

        private static void UndoLevel(Site s, bool keepTarget = false)
        {
            for (int i = s.LevelUndo.Count - 1; i >= 0; i--)
            {
                var u = s.LevelUndo[i];
                try { if (u.data != null) u.data.SetHeights(u.x, u.y, u.heights); } catch { }
            }
            s.LevelUndo.Clear();
            if (!keepTarget) s.LevelY = null;
        }

        /// <summary>Terrain tiles stream in and out: if the levelled ground came back natural, level it again.</summary>
        private static void KeepLevel(Site s)
        {
            if (!s.LevelY.HasValue || Time.time < s.NextLevelCheck || s.Root == null) return;
            s.NextLevelCheck = Time.time + 5f;
            var r = s.Root.transform;
            var c = s.LevelArea.center;
            var g = GroundLocalY(r, new Vector3(c.x, 0f, c.y));
            if (g.HasValue && Mathf.Abs(g.Value - s.LevelY.Value) > 0.3f)
            {
                s.LevelUndo.Clear(); // those tiles were reloaded; their old copies are gone
                ApplyLevel(r, s);
            }
        }

        /// <summary>Molten-metal glow behind the building's windows.</summary>
        private static void GlowWindows(GameObject building)
        {
            if (building == null) return;
            foreach (var mr in building.GetComponentsInChildren<MeshRenderer>())
            {
                var mats = mr.sharedMaterials; bool any = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    var m = mats[i];
                    if (m == null || m.name.IndexOf("Window", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    var g = new Material(m) { name = m.name + "_HotGlow" };
                    g.EnableKeyword("_EMISSION");
                    g.SetTexture("_EmissionMap", m.GetTexture("_MainTex")); // bright glass glows, dark frames don't
                    g.SetColor("_EmissionColor", new Color(1f, 0.42f, 0.1f) * 3.5f);
                    g.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                    mats[i] = g; any = true;
                }
                if (any)
                {
                    if (_building != null) _building.Windows.Add((mr, mr.sharedMaterials, mats));
                    else mr.sharedMaterials = mats;
                }
            }
        }

        private static void BuildShop(Transform r, Site s)
        {
            var mesh = GameModels.GetMesh(ShopModel);
            if (mesh == null) { Log.Warn("Game models unavailable; using the simple steel shop."); BuildShopSimple(r, s); return; }
            var size = mesh.bounds.size;
            float x = -(size.x / 2f + 5f), z = -(size.z / 2f) + 4f;
            // Level the ground under the shop (and a margin) so the slope doesn't bury one side of it.
            var area = new Rect(x - size.x / 2f - 4f, z - size.z / 2f - 4f, size.x + 8f, size.z + 8f);
            Level(r, s, area, clipX: -3.5f);
            var shop = PlaceModel(r, ShopModel, new Vector3(x, 0f, z), 0f, 1f, Mat("MB_ConcreteRough", Concrete));
            GlowWindows(shop);
            var light = new GameObject("ShopGlow").AddComponent<Light>();
            light.transform.SetParent(r, false);
            light.transform.localPosition = new Vector3(-4f, 4f, -20f);
            light.type = LightType.Point; light.range = 16f; light.intensity = 1.5f; light.color = new Color(1f, 0.55f, 0.2f);
            Panel(r, s, new Vector3(3.6f, 0f, -20f), "POUR OFF");
        }

        private static void BuildFurnaceSimple(Transform r, Site s)
        {
            const float side = -1f; // the furnace stands to the left of the track
            float bx = side * 22f, bz = -14f;
            // Foundation pad, deep enough that uneven ground never shows a gap.
            Box(r, "Pad", new Vector3(side * 20f, -3.8f, -14f), new Vector3(34f, 6f, 44f), Concrete);
            // Blast furnace: hearth, tapering shaft, top, with a glowing tap hole.
            Cyl(r, "Hearth", new Vector3(bx, 3f, bz), 11f, 6f, Steel);
            Cyl(r, "Bosh", new Vector3(bx, 8f, bz), 11.5f, 4f, Rust);
            Cone(r, "Shaft", new Vector3(bx, 10f, bz), 10.5f, 7f, 22f, Brick);
            Cyl(r, "Throat", new Vector3(bx, 33f, bz), 7.5f, 4f, Steel);
            Cone(r, "Top", new Vector3(bx, 37f, bz), 7.5f, 3f, 5f, Rust);
            for (int i = 0; i < 4; i++)
            {
                float a = i * 90f + 45f;
                var off = Quaternion.Euler(0f, a, 0f) * new Vector3(3.2f, 0f, 0f);
                Cyl(r, "Uptake" + i, new Vector3(bx, 46f, bz) + off, 1.1f, 9f, Steel);
            }
            // Bustle ring and tuyere stand-ins.
            Cyl(r, "Bustle", new Vector3(bx, 9.5f, bz), 13.5f, 1.4f, Steel);
            // Downcomer to the dust catcher.
            Pipe(r, "Downcomer", new Vector3(bx, 46f, bz), new Vector3(bx + side * 14f, 26f, bz - 14f), 1.4f, Steel);
            Cyl(r, "DustCatcher", new Vector3(bx + side * 14f, 12f, bz - 14f), 7f, 16f, Rust);
            Cone(r, "DustCatcherTop", new Vector3(bx + side * 14f, 28f, bz - 14f), 7f, 1.5f, 4f, Rust);
            // Three hot-blast stoves in a row behind the furnace.
            for (int i = 0; i < 3; i++)
            {
                var p = new Vector3(bx + side * 16f, 0f, bz + 10f + i * 9.5f);
                Cyl(r, "Stove" + i, p + Vector3.up * 14f, 8f, 28f, Steel);
                Dome(r, "StoveDome" + i, p + Vector3.up * 28f, 8f, Steel);
            }
            Pipe(r, "HotBlastMain", new Vector3(bx + side * 16f, 18f, bz + 10f), new Vector3(bx, 11f, bz), 1.2f, Rust);
            // Cast house over the track at the buffer end: a roof on columns the cars stand under.
            float len = 30f, width = 16f, height = 11f;
            for (int i = 0; i <= 3; i++)
            {
                float z = -len + i * (len / 3f);
                Box(r, "ColL" + i, new Vector3(-width / 2f, height / 2f - 0.5f, z), new Vector3(0.6f, height, 0.6f), Steel);
                Box(r, "ColR" + i, new Vector3(width / 2f, height / 2f - 0.5f, z), new Vector3(0.6f, height, 0.6f), Steel);
            }
            Box(r, "CastRoof", new Vector3(0f, height, -len / 2f), new Vector3(width + 2f, 0.6f, len + 2f), Roof);
            Box(r, "CastWall", new Vector3(side * width / 2f, height * 0.7f, -len / 2f), new Vector3(0.3f, height * 0.6f, len), Rust);
            // The iron runner from the tap hole over the cars, glowing.
            NoCollider(Box(r, "Runner", new Vector3(side * 8f, 6.2f, -14f), new Vector3(12f, 0.5f, 1.2f), Glow));
            NoCollider(Box(r, "Spout", new Vector3(0f, 5.6f, -14f), new Vector3(1.2f, 1.2f, 1.2f), Glow));
            Box(r, "TapHole", new Vector3(bx - side * 11f, 2.5f, bz), new Vector3(0.6f, 1.5f, 2f), Glow);
            var light = new GameObject("TapGlow").AddComponent<Light>();
            light.transform.SetParent(r, false);
            light.transform.localPosition = new Vector3(0f, 4.5f, -14f);
            light.type = LightType.Point; light.range = 22f; light.intensity = 3f; light.color = new Color(1f, 0.55f, 0.2f);
            // Panel beside the track, outside the cast house, on the right.
            Panel(r, s, new Vector3(3.6f, 0f, -len - 3f), "POUR");
        }

        private static void BuildShopSimple(Transform r, Site s)
        {
            const float side = -1f;
            float len = 46f, width = 26f, height = 18f;
            // A long shed the track runs into, with the bulk of the building to the left.
            Box(r, "Pad", new Vector3(side * 6f, -3.9f, -len / 2f + 3f), new Vector3(width + 10f, 6f, len + 12f), Concrete);
            float cx = side * 5f;
            Box(r, "WallL", new Vector3(cx - width / 2f, height / 2f, -len / 2f + 2f), new Vector3(0.5f, height, len), Rust);
            Box(r, "WallR", new Vector3(cx + width / 2f, height / 2f, -len / 2f + 2f), new Vector3(0.5f, height, len), Rust);
            Box(r, "WallBack", new Vector3(cx, height / 2f, 2f), new Vector3(width, height, 0.5f), Rust);
            // The front wall has an opening over the track.
            float openL = -2.6f, openR = 2.6f, openH = 7f;
            Box(r, "FrontL", new Vector3((cx - width / 2f + openL) / 2f, height / 2f, -len + 2f), new Vector3(openL - (cx - width / 2f), height, 0.5f), Rust);
            Box(r, "FrontR", new Vector3((openR + cx + width / 2f) / 2f, height / 2f, -len + 2f), new Vector3(cx + width / 2f - openR, height, 0.5f), Rust);
            Box(r, "FrontTop", new Vector3(0f, (openH + height) / 2f, -len + 2f), new Vector3(openR - openL, height - openH, 0.5f), Rust);
            // Pitched roof.
            for (int k = -1; k <= 1; k += 2)
            {
                var roof = Box(r, "Roof" + k, new Vector3(cx + k * width / 4f, height + 2.2f, -len / 2f + 2f), new Vector3(width / 2f + 1.2f, 0.4f, len + 1f), Roof);
                roof.transform.localRotation = Quaternion.Euler(0f, 0f, -k * 18f);
            }
            // Converter stand-in and a stack.
            Cyl(r, "Converter", new Vector3(cx - 7f, 5f, -18f), 6f, 8f, Steel);
            Cyl(r, "Stack", new Vector3(cx - 9f, 22f, -6f), 3f, 44f, Brick);
            // Inside glow from the ladle pit.
            Box(r, "PitGlow", new Vector3(0f, -0.2f, -12f), new Vector3(3f, 0.2f, 8f), Glow);
            var light = new GameObject("ShopGlow").AddComponent<Light>();
            light.transform.SetParent(r, false);
            light.transform.localPosition = new Vector3(0f, 5f, -14f);
            light.type = LightType.Point; light.range = 26f; light.intensity = 2.5f; light.color = new Color(1f, 0.55f, 0.2f);
            Panel(r, s, new Vector3(3.6f, 0f, -len - 1f), "POUR OFF");
        }

        // ---------------- the panel ----------------

        /// <summary>Shows text on a site's panel screen (the copied game panel only).</summary>
        public static void SetDisplay(Site s, string body) { if (s?.Game != null) s.Game.SetBody(body); }

        public static string IdleText(Site s) => !s.Lit
            ? (s == Furnace ? "BLAST FURNACE COLD\n\nIt has to be relined and\ncharged before it can be\ntapped. See your Work Order\n(Hot Metal)."
                            : "STEEL SHOP IDLE\n\nWaiting for molten iron from\nthe blast furnace.")
            : s == Furnace
            ? "THIS MACHINE LOADS:\nMOLTEN IRON\n\nSix shuttle hoppers on this spur,\nstopped, then pull the lever\nto LOAD to tap the furnace."
            : "THIS MACHINE UNLOADS:\nMOLTEN IRON\n\nSix full hoppers on this spur,\nstopped, then pull the lever\nto UNLOAD to pour off.";

        private static void Panel(Transform r, Site s, Vector3 at, string label)
        {
            at.y = Ground(r, at, 0f);
            try
            {
                bool load = s == Furnace;
                var gp = GamePanel.Create(r, at, load, load ? "BLAST FURNACE" : "STEEL SHOP", s.TrackId.Replace("SM-", ""), IdleText(s));
                if (gp != null)
                {
                    gp.Pulled = () => { try { s.Pressed?.Invoke(); } catch (Exception e) { Log.Warn($"{s.Name} panel: {e.Message}"); } };
                    s.Game = gp;
                    s.Panel = gp.transform;
                    s.ButtonWorks = true;
                    return;
                }
                Log.Warn("No game Cargo Transfer panel to copy yet; using the simple panel.");
            }
            catch (Exception e) { Log.Warn($"Copying the game's panel failed ({e.Message}); using the simple panel."); }
            var post = Box(r, "PanelPost", at + new Vector3(0f, 0.75f, 0f), new Vector3(0.5f, 1.5f, 0.35f), PanelMat);
            var head = Box(r, "PanelHead", at + new Vector3(0f, 1.55f, 0f), new Vector3(0.8f, 0.6f, 0.45f), PanelMat);
            s.Panel = head.transform;
            var text = new GameObject("PanelText").AddComponent<TextMesh>();
            text.transform.SetParent(r, false);
            text.transform.localPosition = at + new Vector3(0f, 2.05f, -0.24f);
            text.text = label; text.characterSize = 0.06f; text.fontSize = 60; text.anchor = TextAnchor.MiddleCenter; text.color = Color.white;
            // The press button: a real game button (works with the mouse and in VR), red mushroom head.
            var button = new GameObject("IronSpan_PanelButton");
            button.SetActive(false);
            button.transform.SetParent(r, false);
            button.transform.localPosition = at + new Vector3(0f, 1.55f, -0.27f);
            var cap = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            cap.name = "ButtonCap";
            cap.transform.SetParent(button.transform, false);
            cap.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            cap.transform.localScale = new Vector3(0.18f, 0.04f, 0.18f);
            cap.GetComponent<Renderer>().sharedMaterial = ButtonMat;
            try
            {
                int layer = LayerMask.NameToLayer("Interactable");
                if (layer >= 0) { button.layer = layer; cap.layer = layer; }
                var spec = button.AddComponent<DV.CabControls.Spec.Button>();
                spec.createRigidbody = false;
                spec.useJoints = false;
                spec.colliderGameObjects = new[] { cap };
                button.SetActive(true);
                var impl = button.GetComponent<ControlImplBase>();
                if (impl != null)
                {
                    impl.Used += () => { try { s.Pressed?.Invoke(); } catch (Exception e) { Log.Warn($"{s.Name} panel: {e.Message}"); } };
                    s.ButtonWorks = true;
                }
            }
            catch (Exception e) { Log.Warn($"The {s.Name} panel button couldn't be made ({e.Message}); standing at the panel works instead."); button.SetActive(true); }
        }

        // ---------------- shapes and looks ----------------

        private static GameObject NoCollider(GameObject g)
        {
            var c = g.GetComponent<Collider>();
            if (c != null) UnityEngine.Object.Destroy(c);
            return g;
        }

        private static GameObject Box(Transform r, string name, Vector3 pos, Vector3 size, Material m)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            g.name = name; g.transform.SetParent(r, false); g.transform.localPosition = pos; g.transform.localScale = size;
            g.GetComponent<Renderer>().sharedMaterial = m;
            return g;
        }

        private static GameObject Cyl(Transform r, string name, Vector3 centre, float radius, float height, Material m)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            g.name = name; g.transform.SetParent(r, false); g.transform.localPosition = centre;
            g.transform.localScale = new Vector3(radius * 2f, height / 2f, radius * 2f);
            g.GetComponent<Renderer>().sharedMaterial = m;
            return g;
        }

        private static GameObject Dome(Transform r, string name, Vector3 centre, float radius, Material m)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            g.name = name; g.transform.SetParent(r, false); g.transform.localPosition = centre;
            g.transform.localScale = new Vector3(radius * 2f, radius * 1.2f, radius * 2f);
            g.GetComponent<Renderer>().sharedMaterial = m;
            return g;
        }

        /// <summary>A truncated cone from base radius r0 (at the bottom) to r1, height h.</summary>
        private static GameObject Cone(Transform r, string name, Vector3 bottom, float r0, float r1, float h, Material m)
        {
            var g = new GameObject(name);
            g.transform.SetParent(r, false); g.transform.localPosition = bottom;
            const int n = 32;
            var verts = new List<Vector3>(); var tris = new List<int>(); var uv = new List<Vector2>();
            for (int i = 0; i <= n; i++)
            {
                float a = i * Mathf.PI * 2f / n;
                var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                verts.Add(dir * r0); verts.Add(dir * r1 + Vector3.up * h);
                uv.Add(new Vector2((float)i / n * 4f, 0f)); uv.Add(new Vector2((float)i / n * 4f, h / 6f));
            }
            for (int i = 0; i < n; i++) { int k = i * 2; tris.AddRange(new[] { k, k + 1, k + 2, k + 1, k + 3, k + 2 }); }
            var mesh = new Mesh { name = name };
            mesh.SetVertices(verts); mesh.SetTriangles(tris, 0); mesh.SetUVs(0, uv); mesh.RecalculateNormals(); mesh.RecalculateBounds();
            g.AddComponent<MeshFilter>().sharedMesh = mesh;
            g.AddComponent<MeshRenderer>().sharedMaterial = m;
            g.AddComponent<MeshCollider>().sharedMesh = mesh;
            return g;
        }

        private static GameObject Pipe(Transform r, string name, Vector3 a, Vector3 b, float radius, Material m)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            g.name = name; g.transform.SetParent(r, false);
            g.transform.localPosition = (a + b) / 2f;
            g.transform.localRotation = Quaternion.FromToRotation(Vector3.up, (b - a).normalized);
            g.transform.localScale = new Vector3(radius * 2f, Vector3.Distance(a, b) / 2f, radius * 2f);
            g.GetComponent<Renderer>().sharedMaterial = m;
            return g;
        }

        private static Material Brick => _brick ?? (_brick = Look("Brick", new Color(0.42f, 0.2f, 0.14f), new Color(0.3f, 0.15f, 0.11f), bricks: true));
        private static Material Steel => _steel ?? (_steel = Look("Steel", new Color(0.32f, 0.33f, 0.35f), new Color(0.25f, 0.26f, 0.28f), metallic: 0.5f));
        private static Material Rust => _rust ?? (_rust = Look("Rust", new Color(0.45f, 0.26f, 0.16f), new Color(0.3f, 0.18f, 0.12f)));
        private static Material Concrete => _concrete ?? (_concrete = Look("Concrete", new Color(0.55f, 0.54f, 0.5f), new Color(0.47f, 0.46f, 0.43f)));
        private static Material Roof => _roof ?? (_roof = Look("Roof", new Color(0.3f, 0.3f, 0.3f), new Color(0.22f, 0.22f, 0.22f)));
        private static Material PanelMat => _panelMat ?? (_panelMat = Look("Panel", new Color(0.15f, 0.45f, 0.38f), new Color(0.12f, 0.38f, 0.32f)));
        private static Material ButtonMat => _buttonMat ?? (_buttonMat = Look("Button", new Color(0.8f, 0.08f, 0.05f), new Color(0.7f, 0.05f, 0.03f)));
        private static Material Glow => _glow ?? (_glow = MoltenLook.Material);

        private static Material Look(string name, Color a, Color b, bool bricks = false, float metallic = 0.1f)
        {
            var shader = Shader.Find("Standard") ?? Shader.Find("Legacy Shaders/Diffuse");
            var m = new Material(shader) { name = "IronSpan_" + name };
            const int size = 128;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat };
            var rng = new System.Random(name.GetHashCode());
            var px = new Color[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float n = (float)rng.NextDouble() * 0.35f + 0.5f * Mathf.PerlinNoise(x * 0.08f, y * 0.08f);
                    var c = Color.Lerp(a, b, n);
                    if (bricks)
                    {
                        int row = y / 8, off = row % 2 == 0 ? 0 : 8;
                        if (y % 8 == 0 || (x + off) % 16 == 0) c = new Color(0.55f, 0.52f, 0.48f);
                    }
                    px[y * size + x] = c;
                }
            tex.SetPixels(px); tex.Apply(true);
            m.mainTexture = tex;
            m.mainTextureScale = new Vector2(6f, 6f);
            m.SetFloat("_Metallic", metallic);
            m.SetFloat("_Glossiness", 0.2f);
            return m;
        }
    }
}
