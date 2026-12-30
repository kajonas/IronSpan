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
        }

        public static readonly Site Furnace = new Site { TrackId = Chapter3.FurnaceTrackId, Name = "blast furnace" };
        public static readonly Site Shop = new Site { TrackId = Chapter3.ShopTrackId, Name = "steel shop" };
        private static readonly Site[] Sites = { Furnace, Shop };

        private static Material _brick, _steel, _rust, _concrete, _roof, _glow, _panelMat, _buttonMat;

        public static void Update(bool wanted)
        {
            foreach (var s in Sites)
            {
                if (!wanted) { Clear(s); continue; }
                if (s.Root != null || Time.time < s.RetryAt) continue;
                s.RetryAt = Time.time + 20f;
                try { Build(s); }
                catch (Exception e) { Log.Warn($"Building the {s.Name} failed: {e.Message}"); Clear(s); }
            }
        }

        public static void ClearAll() { foreach (var s in Sites) Clear(s); }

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
            var root = new GameObject("IronSpan_" + (s == Furnace ? "BlastFurnace" : "SteelShop"));
            root.transform.SetParent(rail.transform, true);
            root.transform.position = endPos;
            root.transform.rotation = Quaternion.LookRotation(fwd, Vector3.up);
            s.Root = root;
            // Local frame: +z along the track toward the buffer, +x to the right, origin at the buffer on the rail top.
            if (s == Furnace) BuildFurnace(root.transform, s); else BuildShop(root.transform, s);
            Log.Info($"Built the {s.Name} at the end of {s.TrackId} ({(s.ButtonWorks ? "panel button ready" : "panel works by standing at it")}).");
        }

        /// <summary>The game model used for the steel shop (Keith's pick).</summary>
        public static string ShopModel = "Factory_Old";

        private static Material Mat(string game, Material fallback) => GameModels.GetMaterial(game) ?? fallback;

        private static void BuildFurnace(Transform r, Site s)
        {
            // Game models: the refinery's distillation tower as the furnace shaft, Silo_Giant's three tall
            // cylinders as the hot-blast stoves, the power plant chimney as the stack.
            if (!GameModels.Has("DistillationTower_LOD0")) { Log.Warn("Game models unavailable; using the simple furnace."); BuildFurnaceSimple(r, s); return; }
            var concrete = Mat("MB_ConcreteRough", Concrete);
            var rusty = Mat("MB_TrimMetalRusty", Steel);
            var sheets = Mat("MB_SheetsHorRustyWhite", Roof);
            Box(r, "Pad", new Vector3(-20f, -3.8f, -10f), new Vector3(36f, 6f, 52f), concrete);
            GameModels.Spawn("DistillationTower_LOD0", r, new Vector3(-15.5f, -0.4f, -15f), 0f);
            GameModels.Spawn("Silo_Giant", r, new Vector3(-29f, -0.4f, -12f), 0f);
            GameModels.Spawn("ThermalPowerPlant_Chimney_LOD0", r, new Vector3(-28f, -0.4f, 9f), 0f, 0.8f);
            // Cast house: a roof on steel columns over the last 30 m of track, open on the right.
            float len = 30f, width = 14f, height = 10.5f;
            for (int i = 0; i <= 3; i++)
            {
                float z = -len + i * (len / 3f);
                Box(r, "ColL" + i, new Vector3(-width / 2f, height / 2f - 0.5f, z), new Vector3(0.5f, height, 0.5f), rusty);
                Box(r, "ColR" + i, new Vector3(width / 2f, height / 2f - 0.5f, z), new Vector3(0.5f, height, 0.5f), rusty);
            }
            NoCollider(Box(r, "CastRoof", new Vector3(0f, height, -len / 2f), new Vector3(width + 2f, 0.4f, len + 2f), sheets));
            Box(r, "CastWall", new Vector3(-width / 2f, height * 0.7f, -len / 2f), new Vector3(0.25f, height * 0.6f, len), sheets);
            // The glowing iron runner from the tap hole to the spout over the cars.
            // No colliders over the track: the game won't place cars where something overlaps them.
            NoCollider(Box(r, "Runner", new Vector3(-5f, 6.4f, -15f), new Vector3(10f, 0.5f, 1.2f), Glow));
            NoCollider(Box(r, "RunnerTrough", new Vector3(-5f, 6.05f, -15f), new Vector3(10.2f, 0.3f, 1.6f), rusty));
            NoCollider(Box(r, "Spout", new Vector3(0f, 5.8f, -15f), new Vector3(1.2f, 1.4f, 1.2f), Glow));
            var light = new GameObject("TapGlow").AddComponent<Light>();
            light.transform.SetParent(r, false);
            light.transform.localPosition = new Vector3(0f, 4.5f, -15f);
            light.type = LightType.Point; light.range = 22f; light.intensity = 3f; light.color = new Color(1f, 0.55f, 0.2f);
            Panel(r, s, new Vector3(3.6f, 0f, -len - 3f), "POUR");
        }

        private static void BuildShop(Transform r, Site s)
        {
            var mesh = GameModels.GetMesh(ShopModel);
            if (mesh == null) { Log.Warn("Game models unavailable; using the simple steel shop."); BuildShopSimple(r, s); return; }
            var size = mesh.bounds.size;
            float x = -(size.x / 2f + 5f), z = -(size.z / 2f) + 4f;
            Box(r, "Pad", new Vector3(x + 2f, -3.9f, z), new Vector3(size.x + 10f, 6f, size.z + 8f), Mat("MB_ConcreteRough", Concrete));
            GameModels.Spawn(ShopModel, r, new Vector3(x, -0.4f, z), 0f);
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

        public static string IdleText(Site s) => s == Furnace
            ? "THIS MACHINE LOADS:\nMOLTEN IRON\n\nSix shuttle hoppers on this spur,\nstopped, then pull the lever\nto LOAD to tap the furnace."
            : "THIS MACHINE UNLOADS:\nMOLTEN IRON\n\nSix full hoppers on this spur,\nstopped, then pull the lever\nto UNLOAD to pour off.";

        private static void Panel(Transform r, Site s, Vector3 at, string label)
        {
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
