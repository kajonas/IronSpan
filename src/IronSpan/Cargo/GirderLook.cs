using System.Collections.Generic;
using System.Linq;
using DV;
using DV.ThingTypes;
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
        public const float Depth = 3.5f, FlangeWidth = 0.9f, FlangeThick = 0.09f, WebThick = 0.04f;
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

        /// <summary>A girder object under <paramref name="parent"/> with its base centre at <paramref name="localPos"/>.</summary>
        public static GameObject Make(Transform parent, Vector3 localPos, float yaw = 0f, string name = "IronSpan_Girder")
        {
            var g = new GameObject(name);
            g.transform.SetParent(parent, false);
            g.transform.localPosition = localPos;
            g.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            g.AddComponent<MeshFilter>().sharedMesh = Mesh;
            g.AddComponent<MeshRenderer>().sharedMaterial = Primer;
            return g;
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
            if (changed) { Globals.G.Types.RecalculateCaches(); Log.Info($"Girder cargo uses the {Length:0.0} m plate girder look."); }
            _patched = true;
        }

        private static GameObject BuildPrefab(GameObject sample, TrainCarType_v2 carType)
        {
            if (_holder == null)
            {
                _holder = new GameObject("IronSpan_GirderLoads");
                _holder.SetActive(false);
                Object.DontDestroyOnLoad(_holder);
            }
            float deck = 1.25f;
            GameObject p;
            if (sample != null)
            {
                p = Object.Instantiate(sample, _holder.transform);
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
                foreach (Transform t in p.transform.Cast<Transform>().ToList()) Object.DestroyImmediate(t.gameObject);
                foreach (var c in p.GetComponents<Component>())
                    if (!(c is Transform) && !(c.GetType().Name.Contains("Cargo"))) Object.DestroyImmediate(c);
            }
            else p = new GameObject();
            // Fit the section to the car: about the deck length, never longer than 14 m.
            var car = carType?.liveries?.FirstOrDefault()?.prefab?.GetComponent<TrainCar>();
            if (car != null) Length = Mathf.Min(14f, car.Bounds.size.z - 1.2f);
            _mesh = null;
            p.name = "IronSpan_GirderLoad_" + carType?.id;
            Make(p.transform, new Vector3(0f, deck, 0f));
            Log.Info($"Girder load for {carType?.id}: deck at {deck:0.00} m, section {Length:0.0} m{(sample != null ? $" (placed like {sample.name})" : "")}.");
            return p;
        }
    }
}
