using System.Collections.Generic;
using System.Linq;
using DV;
using DV.ThingTypes;
using DV.ThingTypes.TransitionHelpers;
using IronSpan.Core;
using UnityEngine;

namespace IronSpan.Cargo
{
    /// <summary>
    /// The bridge girder: a plate girder section about 14 m long and 3.5 m deep (two make one 28 m girder), with top
    /// and bottom flanges, a web and stiffeners, in red-oxide primer. Built at runtime from boxes; the same mesh is the
    /// load on a stake flatcar, the stack beside the crane and the piece on the crane's hook.
    /// </summary>
    internal static class GirderLook
    {
        public static float Depth = 3.5f, Width = 0.9f;
        public const float FlangeWidth = 0.9f, FlangeThick = 0.09f, WebThick = 0.04f;
        public static float Length = 14f;

        private static Material _primer;
        private static Mesh _mesh;
        private static GameObject _holder;
        private static bool _patched;

        public static Material Primer
        {
            get
            {
                if (_primer != null) return _primer;
                _primer = new Material(Shader.Find("Standard")) { name = "IronSpan_RedOxidePrimer", color = new Color(0.42f, 0.14f, 0.09f) };
                _primer.SetFloat("_Glossiness", 0.18f);
                _primer.SetFloat("_Metallic", 0.05f);
                return _primer;
            }
        }

        /// <summary>The girder mesh: base at y 0, centred on x and z, length along z.</summary>
        public static Mesh Mesh
        {
            get
            {
                if (_mesh != null) return _mesh;
                var parts = new List<(Vector3 c, Vector3 s)>
                {
                    (new Vector3(0f, FlangeThick / 2f, 0f), new Vector3(FlangeWidth, FlangeThick, Length)),               // bottom flange
                    (new Vector3(0f, Depth - FlangeThick / 2f, 0f), new Vector3(FlangeWidth, FlangeThick, Length)),       // top flange
                    (new Vector3(0f, Depth / 2f, 0f), new Vector3(WebThick, Depth - 2f * FlangeThick, Length)),           // web
                };
                // Stiffeners on both sides of the web every ~1.4 m, plus end plates.
                int n = Mathf.Max(2, Mathf.RoundToInt(Length / 1.4f));
                for (int i = 0; i <= n; i++)
                {
                    float z = -Length / 2f + 0.06f + (Length - 0.12f) * i / n;
                    float w = (FlangeWidth - WebThick) / 2f - 0.02f;
                    parts.Add((new Vector3(WebThick / 2f + w / 2f, Depth / 2f, z), new Vector3(w, Depth - 2f * FlangeThick, i == 0 || i == n ? 0.04f : 0.025f)));
                    parts.Add((new Vector3(-WebThick / 2f - w / 2f, Depth / 2f, z), new Vector3(w, Depth - 2f * FlangeThick, i == 0 || i == n ? 0.04f : 0.025f)));
                }
                var cube = CubeMesh();
                var combine = parts.Select(p => new CombineInstance { mesh = cube, transform = Matrix4x4.TRS(p.c, Quaternion.identity, p.s) }).ToArray();
                _mesh = new Mesh { name = "IronSpan_Girder" };
                _mesh.CombineMeshes(combine, true, true);
                _mesh.RecalculateBounds();
                return _mesh;
            }
        }

        private static Mesh _cube;
        private static Mesh CubeMesh()
        {
            if (_cube != null) return _cube;
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _cube = g.GetComponent<MeshFilter>().sharedMesh;
            Object.Destroy(g);
            return _cube;
        }

        /// <summary>A girder object under <paramref name="parent"/> with its base centre at <paramref name="localPos"/>.
        /// Keith (2026-12-31): girders look like trusses, so this is the game's crane parts load, scaled up and painted red;
        /// the plate girder is only a fallback.</summary>
        public static GameObject Make(Transform parent, Vector3 localPos, float yaw = 0f, string name = "IronSpan_Girder")
        {
            var truss = Truss();
            GameObject g;
            if (truss != null)
            {
                g = Object.Instantiate(truss, parent, false);
                g.name = name;
                g.SetActive(true);
            }
            else
            {
                g = new GameObject(name);
                g.transform.SetParent(parent, false);
                g.AddComponent<MeshFilter>().sharedMesh = Mesh;
                g.AddComponent<MeshRenderer>().sharedMaterial = Primer;
            }
            g.transform.localPosition = localPos;
            g.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            return g;
        }

        private static GameObject _truss;
        private static bool _trussTried;

        private static GameObject Holder
        {
            get
            {
                if (_holder != null) return _holder;
                _holder = new GameObject("IronSpan_GirderLoads");
                _holder.SetActive(false);
                Object.DontDestroyOnLoad(_holder);
                return _holder;
            }
        }

        /// <summary>The truss girder template (inactive): base centre at 0, length along z.</summary>
        private static GameObject Truss()
        {
            if (_trussTried) return _truss;
            _trussTried = true;
            try
            {
                var stakes = TrainCarType.FlatbedStakes.ToV2()?.prefab?.GetComponent<TrainCar>();
                if (stakes != null) Length = Mathf.Min(14f, stakes.Bounds.size.z - 1.2f);
                var src = FirstLoadPrefab(CargoType.CraneParts, out var srcCar);
                if (src == null) { Log.Warn("No crane parts load model found; girders use the plate girder shape."); return null; }
                var copy = StrippedCopy(src, Holder.transform);
                Repaint(copy);
                var b = LocalBounds(copy.transform, copy.transform);
                if (b.size.z < 0.5f) { Object.Destroy(copy); return null; }
                float sz = Length / b.size.z;
                float sx = Mathf.Min(Mathf.Max(1f, sz * 0.8f), 2.8f / Mathf.Max(0.3f, b.size.x)); // never wider than the car
                float sy = Mathf.Clamp(sz, 1f, 1.7f);
                var root = new GameObject("IronSpan_TrussGirder");
                root.transform.SetParent(Holder.transform, false);
                copy.transform.SetParent(root.transform, false);
                var scale = new Vector3(sx, sy, sz);
                copy.transform.localScale = scale;
                copy.transform.localPosition = Vector3.Scale(new Vector3(-b.center.x, -b.min.y, -b.center.z), scale);
                copy.SetActive(true);
                Depth = b.size.y * sy; Width = b.size.x * sx;
                _truss = root;
                Log.Info($"Girders use the crane parts load ({src.name}, from {srcCar}) painted red: {b.size.x * sx:0.0} x {Depth:0.0} x {Length:0.0} m (scale {sx:0.00}/{sy:0.00}/{sz:0.00}).");
            }
            catch (System.Exception e) { Log.Warn("Building the truss girder failed: " + e.Message); _truss = null; }
            return _truss;
        }

        /// <summary>The first load model the game has for <paramref name="cargo"/>, on any car type.</summary>
        public static GameObject FirstLoadPrefab(CargoType cargo, out string carType)
        {
            carType = null;
            var c = IronSpanCargo.Find(cargo);
            if (c?.loadableCarTypes == null) return null;
            foreach (var info in c.loadableCarTypes)
            {
                var v = info?.cargoPrefabVariants;
                if (v == null) continue;
                foreach (var p in v) if (p != null) { carType = info.carType?.id; return p; }
            }
            return null;
        }

        /// <summary>A copy of a game load model with only its visible parts (no colliders or scripts), under <paramref name="parent"/>.</summary>
        public static GameObject StrippedCopy(GameObject src, Transform parent)
        {
            var copy = Object.Instantiate(src, parent, false);
            copy.name = src.name;
            for (int pass = 0; pass < 3; pass++)
                foreach (var comp in copy.GetComponentsInChildren<Component>(true))
                {
                    if (comp == null || comp is Transform || comp is MeshFilter || comp is MeshRenderer || comp is LODGroup) continue;
                    try { Object.DestroyImmediate(comp); } catch { }
                }
            return copy;
        }

        /// <summary>A stripped copy of the game's load model for <paramref name="cargo"/>, standing with its base centre at <paramref name="localPos"/>.</summary>
        public static GameObject PlaceLoad(CargoType cargo, Transform parent, Vector3 localPos, float yaw, string name)
        {
            var src = FirstLoadPrefab(cargo, out _);
            if (src == null) return null;
            var root = new GameObject(name);
            root.transform.SetParent(parent, false);
            root.transform.localPosition = localPos;
            root.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            var copy = StrippedCopy(src, root.transform);
            var b = LocalBounds(copy.transform, copy.transform);
            copy.transform.localPosition = new Vector3(-b.center.x, -b.min.y, -b.center.z);
            copy.SetActive(true);
            return root;
        }

        private static readonly Dictionary<Material, Material> Painted = new Dictionary<Material, Material>();
        private static void Repaint(GameObject g)
        {
            foreach (var r in g.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    var m = mats[i];
                    if (m == null) continue;
                    if (!Painted.TryGetValue(m, out var p))
                    {
                        p = new Material(m) { name = m.name + "_IronSpanRed" };
                        if (p.HasProperty("_MainTex")) p.SetTexture("_MainTex", null);
                        if (p.HasProperty("_Color")) p.SetColor("_Color", new Color(0.55f, 0.11f, 0.07f));
                        if (p.HasProperty("_DetailAlbedoMap")) p.SetTexture("_DetailAlbedoMap", null);
                        Painted[m] = p;
                    }
                    mats[i] = p;
                }
                r.sharedMaterials = mats;
            }
        }

        /// <summary>Bounds of the meshes under <paramref name="root"/>, in <paramref name="frame"/>'s local space.</summary>
        public static Bounds LocalBounds(Transform root, Transform frame)
        {
            bool any = false; var bounds = new Bounds();
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                var b = mf.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var w = frame.InverseTransformPoint(mf.transform.TransformPoint(corner));
                    if (!any) { bounds = new Bounds(w, Vector3.zero); any = true; } else bounds.Encapsulate(w);
                }
            }
            return bounds;
        }

        /// <summary>
        /// Gives the girder cargo its look on stake flatcars: a copy of a vanilla load prefab for that car (for its place
        /// on the deck) with its shapes replaced by one girder section. Runs once per game start.
        /// </summary>
        public static void EnsureVisuals()
        {
            if (_patched) return;
            var girders = IronSpanCargo.Find(IronSpanCargo.Girders);
            if (girders?.loadableCarTypes == null) return;
            bool changed = false;
            foreach (var info in girders.loadableCarTypes)
            {
                // Any vanilla cargo that loads on this car type shows where the deck is.
                GameObject sample = null;
                foreach (var c in Globals.G.Types.cargos)
                {
                    if (c == null || IronSpanCargo.IsModCargo(c)) continue;
                    var p = c.GetCargoPrefabsForCarType(info.carType);
                    if (p != null && p.Length > 0 && p[0] != null) { sample = p[0]; break; }
                }
                var prefab = BuildPrefab(sample, info.carType);
                if (prefab == null) continue;
                info.cargoPrefabVariants = new[] { prefab };
                changed = true;
            }
            if (changed) { IronSpanCargo.ResetPrefabCache(girders); Globals.G.Types.RecalculateCaches(); Log.Info($"Girder cargo uses the {Length:0.0} m plate girder look."); }
            _patched = true;
        }

        private static GameObject BuildPrefab(GameObject sample, TrainCarType_v2 carType)
        {
            var holder = Holder;
            float deck = 1.25f;
            GameObject p;
            if (sample != null)
            {
                p = Object.Instantiate(sample, holder.transform);
                var rs = p.GetComponentsInChildren<Renderer>(true);
                if (rs.Length > 0)
                {
                    // Lowest point of the sample load, in the prefab's own frame, is the deck top.
                    float min = float.MaxValue;
                    foreach (var r in rs)
                    {
                        var mf = r.GetComponent<MeshFilter>();
                        if (mf == null || mf.sharedMesh == null) continue;
                        var b = mf.sharedMesh.bounds;
                        for (int i = 0; i < 8; i++)
                        {
                            var corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                            var w = p.transform.InverseTransformPoint(r.transform.TransformPoint(corner));
                            min = Mathf.Min(min, w.y);
                        }
                    }
                    if (min < float.MaxValue) deck = min;
                }
                // Keep the sample's "[colliders]" child: the game's cargo set-up (TrainCarColliders.SetupCargo) needs
                // "[colliders]/[collision]" on every load model and throws without it. The log load's collision box
                // sits on the same deck, so it serves the girder too.
                foreach (Transform t in p.transform.Cast<Transform>().ToList())
                    if (t.name != "[colliders]") Object.DestroyImmediate(t.gameObject);
                foreach (var c in p.GetComponents<Component>())
                    if (!(c is Transform) && !(c.GetType().Name.Contains("Cargo"))) Object.DestroyImmediate(c);
            }
            else p = new GameObject();
            var cols = p.transform.Find("[colliders]");
            if (cols == null) { cols = new GameObject("[colliders]").transform; cols.SetParent(p.transform, false); }
            if (cols.Find("[collision]") == null) new GameObject("[collision]").transform.SetParent(cols, false);
            // Fit the section to the car: about the deck length, never longer than 14 m.
            Truss(); // sets the length from the stake flatcar
            p.name = "IronSpan_GirderLoad_" + carType?.id;
            Make(p.transform, new Vector3(0f, deck, 0f));
            Log.Info($"Girder load for {carType?.id}: deck at {deck:0.00} m, section {Length:0.0} m{(sample != null ? $" (placed like {sample.name})" : "")}.");
            return p;
        }
    }
}
