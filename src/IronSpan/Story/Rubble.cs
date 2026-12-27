using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using IronSpan.Core;
using UnityEngine;

namespace IronSpan.Story
{
    /// <summary>
    /// The rockslide at the Iron Ore Mine East chute: a heap of boulders beside the loading dock while
    /// Chapter 2 waits for the blast. Built at runtime from plain shapes, never saved; the blast throws up a
    /// dust cloud and removes it. Story prop only: vanilla jobs at IME are not affected.
    /// </summary>
    internal static class Rubble
    {
        private static GameObject _heap;
        private static float _retryAt;
        private static Material _material;

        public static void Update(bool wanted)
        {
            if (!wanted) { Clear(); return; }
            if (_heap != null || Time.time < _retryAt) return;
            _heap = Build();
            if (_heap == null) _retryAt = Time.time + 15f;
        }

        public static void Clear()
        {
            if (_heap != null) UnityEngine.Object.Destroy(_heap);
            _heap = null;
        }

        /// <summary>The blast: a dust cloud and a bang where the heap stood, then the heap is gone.</summary>
        public static void Explode()
        {
            if (_heap == null) _heap = Build();
            if (_heap == null) return;
            var at = _heap.transform.position;
            var parent = _heap.transform.parent;
            Clear();
            Runner.Instance.StartCoroutine(Dust(at, parent));
            try
            {
                var clip = Resources.FindObjectsOfTypeAll<AudioClip>()
                    .FirstOrDefault(c => c != null && c.name.IndexOf("explo", StringComparison.OrdinalIgnoreCase) >= 0);
                if (clip != null) AudioSource.PlayClipAtPoint(clip, at, 1f);
                Log.Info(clip != null ? $"Blast sound: {clip.name}." : "No explosion sound found in the game; blast is silent.");
            }
            catch (Exception e) { Log.Warn($"Blast sound failed: {e.Message}"); }
        }

        private static IEnumerator Dust(Vector3 at, Transform parent)
        {
            var cloud = Rock(null, Vector3.zero, Vector3.one, new Color(0.55f, 0.5f, 0.45f));
            cloud.name = "IronSpan_BlastDust";
            cloud.transform.SetParent(parent, true);
            cloud.transform.position = at + Vector3.up * 2f;
            var r = cloud.GetComponent<Renderer>();
            float t = 0f;
            while (t < 2.5f && cloud != null)
            {
                t += Time.deltaTime;
                float k = t / 2.5f;
                cloud.transform.localScale = Vector3.one * Mathf.Lerp(2f, 22f, k);
                if (r != null) r.material.color = new Color(0.55f, 0.5f, 0.45f, 1f - k);
                yield return null;
            }
            if (cloud != null) UnityEngine.Object.Destroy(cloud);
        }

        private static GameObject Build()
        {
            try
            {
                var machine = Chapter1.Sites.First(s => s.Id == "ime_dock").Machine();
                var track = machine?.warehouseMachine?.WarehouseTrack;
                if (machine == null || track == null || !RailTrackRegistry.LogicToRailTrack.TryGetValue(track, out var rail) || rail == null) return null;
                var hit = RailTrack.GetClosestPoint(rail, machine.transform.position);
                if (!hit.closestPoint.HasValue) return null;
                var p = hit.closestPoint.Value;
                Vector3 centre = (Vector3)p.position + SiteMarkers.CurrentMove();
                Vector3 fwd = Vector3.ProjectOnPlane(p.forward, Vector3.up).normalized;
                Vector3 side = Vector3.Cross(Vector3.up, fwd).normalized;
                // On the chute side (toward the loading machine), clear of the rails.
                if (Vector3.Dot(machine.transform.position - centre, side) < 0) side = -side;

                var root = new GameObject("IronSpan_Rockslide_IME");
                root.transform.SetParent(rail.transform, true);
                // Origin at the track centre opposite the loader; +x points toward the loader and chute.
                root.transform.position = centre;
                root.transform.rotation = Quaternion.LookRotation(fwd, Vector3.up) * Quaternion.Euler(0f, Vector3.SignedAngle(Vector3.Cross(Vector3.up, fwd), side, Vector3.up) > 90f ? 180f : 0f, 0f);
                var shapes = RockShapes();
                var rng = new System.Random(2026);
                // A heap that covers the loader panel and climbs the chute: big rocks low and wide, smaller ones
                // stacked higher against the structure. Kept clear of the rails (cars are about 1.6 m either side).
                int rocksMade = 0;
                for (int i = 0; i < 16; i++, rocksMade++)
                {
                    bool upper = i >= 10;
                    float along = (float)(rng.NextDouble() * 16 - 8);
                    float size = upper ? 1.5f + (float)rng.NextDouble() * 1.5f : 2.5f + (float)rng.NextDouble() * 2.5f;
                    // Inner edge stays at least 2.2 m from the track centre, so passing cars never clip a rock.
                    float across = 2.2f + size * 0.5f + (float)rng.NextDouble() * (upper ? 2f : 3f);
                    float height = upper ? 2f + (float)rng.NextDouble() * 2.5f : size * 0.25f;
                    var rock = Rock(root.transform, shapes.Count > 0 ? (Shape?)shapes[i % shapes.Count] : null,
                        new Vector3(across, height, along), size, new Color(0.42f, 0.38f, 0.33f));
                    rock.transform.localRotation = Quaternion.Euler(rng.Next(-25, 25), rng.Next(0, 360), rng.Next(-25, 25));
                }
                LogSurroundings(machine.transform.position);
                Log.Info($"Rockslide placed at the Iron Ore Mine East chute ({rocksMade} rocks).");
                return root;
            }
            catch (Exception e) { Log.Warn($"Rockslide at IME failed: {e.Message}"); return null; }
        }

        private struct Shape { public Mesh Mesh; public Material[] Materials; }
        private static List<Shape> _shapes;

        /// <summary>
        /// Borrows the game's own rock meshes (the boulders lying around the hills) so the slide looks like real
        /// stone. Only the mesh and its materials are reused; nothing in the world is changed.
        /// </summary>
        private static List<Shape> RockShapes()
        {
            if (_shapes != null && _shapes.All(x => x.Mesh != null)) return _shapes;
            _shapes = new List<Shape>();
            try
            {
                var found = Resources.FindObjectsOfTypeAll<MeshFilter>()
                    .Where(f => f != null && f.sharedMesh != null && f.gameObject.scene.IsValid() && LooksLikeRock(f.gameObject.name + " " + f.sharedMesh.name))
                    .Select(f => new { f, r = f.GetComponent<MeshRenderer>() })
                    .Where(x => x.r != null && x.r.sharedMaterials != null && x.r.sharedMaterials.Length > 0 && x.r.sharedMaterials.All(m => m != null))
                    .Where(x => { var e = x.f.sharedMesh.bounds.size; float m = Mathf.Max(e.x, Mathf.Max(e.y, e.z)); return m > 0.5f && m < 40f; })
                    .GroupBy(x => x.f.sharedMesh).Select(g => g.First())
                    .Take(6).ToList();
                foreach (var x in found) _shapes.Add(new Shape { Mesh = x.f.sharedMesh, Materials = x.r.sharedMaterials });
                Log.Info(found.Count > 0
                    ? $"Rockslide uses the game's rock meshes: {string.Join(", ", found.Select(x => x.f.sharedMesh.name))}."
                    : "No rock meshes found in the world; the rockslide uses plain shapes.");
            }
            catch (Exception e) { Log.Warn($"Looking for rock meshes failed: {e.Message}"); }
            return _shapes;
        }

        private static bool LooksLikeRock(string name)
        {
            string n = name.ToLowerInvariant();
            return (n.Contains("rock") || n.Contains("boulder") || n.Contains("stone") || n.Contains("cliff")) &&
                   !n.Contains("rocket") && !n.Contains("lod1") && !n.Contains("lod2") && !n.Contains("lod3") && !n.Contains("collider");
        }

        private static GameObject Rock(Transform parent, Shape? shape, Vector3 localPos, float size, Color color)
        {
            if (shape.HasValue && shape.Value.Mesh != null)
            {
                var go = new GameObject("Rock");
                go.transform.SetParent(parent, false);
                go.transform.localPosition = localPos;
                var e = shape.Value.Mesh.bounds.size;
                float m = Mathf.Max(e.x, Mathf.Max(e.y, e.z));
                go.transform.localScale = Vector3.one * (size / Mathf.Max(m, 0.01f));
                go.AddComponent<MeshFilter>().sharedMesh = shape.Value.Mesh;
                go.AddComponent<MeshRenderer>().sharedMaterials = shape.Value.Materials;
                return go;
            }
            var j = Rock(parent, localPos, new Vector3(size, size * 0.7f, size * 1.1f), color);
            var mf = j.GetComponent<MeshFilter>();
            if (mf != null) mf.sharedMesh = JaggedMesh(mf.sharedMesh);
            return j;
        }

        private static Mesh _jagged;

        /// <summary>A lumpy, faceted stone made from the sphere by pushing its points in and out.</summary>
        private static Mesh JaggedMesh(Mesh sphere)
        {
            if (_jagged != null) return _jagged;
            var v = sphere.vertices;
            var tris = sphere.triangles;
            var outV = new Vector3[tris.Length];
            var outT = new int[tris.Length];
            for (int i = 0; i < tris.Length; i++)
            {
                var q = v[tris[i]];
                // Same displacement for the same point, so seams stay closed; flat faces give hard rock edges.
                float n = Mathf.PerlinNoise(q.x * 3.1f + 7f, q.z * 3.1f + q.y * 2.3f + 3f);
                float flat = Mathf.Abs(q.y) > 0.3f ? 0.75f : 1f;
                outV[i] = new Vector3(q.x, q.y * flat, q.z) * (0.7f + 0.6f * n);
                outT[i] = i;
            }
            _jagged = new Mesh { name = "IronSpan_Rock", vertices = outV, triangles = outT };
            _jagged.RecalculateNormals();
            _jagged.RecalculateBounds();
            return _jagged;
        }

        /// <summary>Lists what stands near the loader, so the heap can be aimed at the chute.</summary>
        private static void LogSurroundings(Vector3 at)
        {
            try
            {
                var names = Resources.FindObjectsOfTypeAll<MeshRenderer>()
                    .Where(r => r != null && r.gameObject.scene.IsValid() && r.gameObject.activeInHierarchy)
                    .Select(r => new { r.gameObject.name, d = Vector3.Distance(r.bounds.center, at), r.bounds })
                    .Where(x => x.d < 20f && !x.name.StartsWith("Rock") && !x.name.StartsWith("IronSpan"))
                    .OrderBy(x => x.d).Take(25)
                    .Select(x => $"{x.name} ({x.d:F1} m, size {x.bounds.size.x:F0}x{x.bounds.size.y:F0}x{x.bounds.size.z:F0})");
                Log.Info("Near the IME loader: " + string.Join("; ", names));
            }
            catch (Exception e) { Log.Warn($"Listing IME surroundings failed: {e.Message}"); }
        }

        private static GameObject Rock(Transform parent, Vector3 localPos, Vector3 scale, Color color)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            var col = go.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.Destroy(col);
            if (parent != null) go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            var r = go.GetComponent<Renderer>();
            if (r != null)
            {
                if (_material == null)
                {
                    var shader = Shader.Find("Standard") ?? Shader.Find("Legacy Shaders/Diffuse");
                    if (shader != null) _material = new Material(shader);
                }
                if (_material != null) r.material = _material;
                r.material.color = color;
            }
            return go;
        }
    }
}
