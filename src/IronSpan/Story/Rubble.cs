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

        private static WarehouseMachineController DockMachine() => Chapter1.Sites.First(s => s.Id == "ime_dock").Machine();

        /// <summary>The green loading dock control panel at the chute.</summary>
        public static Transform Panel() => DockMachine()?.transform;

        public static string TrackName() => DockMachine()?.warehouseMachine?.WarehouseTrack?.ID?.FullDisplayID ?? "IME-A1L";

        /// <summary>The blast: a fireball, a bang, a dust cloud; then the heap is gone.</summary>
        public static void Explode()
        {
            if (_heap == null) _heap = Build();
            if (_heap == null) return;
            var at = _heap.transform.TransformPoint(new Vector3(4.5f, 1.5f, 0f));
            var parent = _heap.transform.parent;
            Clear();
            bool vanilla = VanillaExplosion(at, parent);
            Runner.Instance.StartCoroutine(Fireball(at, parent, small: vanilla));
            Runner.Instance.StartCoroutine(Dust(at, parent));
            PlayBang(at);
        }

        /// <summary>The game's own tank car explosion effect (fire and smoke), scaled up. False if none is loaded.</summary>
        private static bool VanillaExplosion(Vector3 at, Transform parent)
        {
            try
            {
                GameObject prefab = Resources.FindObjectsOfTypeAll<DV.Simulation.Controllers.ExplosionActivationOnSignal>()
                    .Select(x => x != null ? x.explosionPrefab : null).FirstOrDefault(x => x != null);
                if (prefab == null)
                    prefab = Resources.FindObjectsOfTypeAll<ResourceExplosionBase>()
                        .Select(x => x != null ? HarmonyLib.Traverse.Create(x).Field("explosionPrefab").GetValue<GameObject>() : null)
                        .FirstOrDefault(x => x != null);
                if (prefab == null) { Log.Info("No vanilla explosion effect found; using the mod's fireball."); return false; }
                var fx = UnityEngine.Object.Instantiate(prefab, at, Quaternion.identity, parent);
                fx.name = "IronSpan_BlastFx";
                fx.transform.localScale = Vector3.one * 3f;
                foreach (var ps in fx.GetComponentsInChildren<ParticleSystem>(true))
                {
                    var main = ps.main;
                    main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                }
                // Our own bang plays instead, louder and carrying further.
                foreach (var a in fx.GetComponentsInChildren<AudioSource>(true)) a.enabled = false;
                UnityEngine.Object.Destroy(fx, 10f);
                Log.Info($"Blast uses the vanilla explosion effect '{prefab.name}'.");
                return true;
            }
            catch (Exception e) { Log.Warn($"Vanilla explosion effect failed: {e.Message}"); return false; }
        }

        private static Material _fireMat;

        /// <summary>An expanding orange-yellow fireball with a flash of light, fading to dark smoke.</summary>
        private static IEnumerator Fireball(Vector3 at, Transform parent, bool small)
        {
            var ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            ball.name = "IronSpan_Fireball";
            var col = ball.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.Destroy(col);
            ball.transform.SetParent(parent, true);
            ball.transform.position = at;
            var mf = ball.GetComponent<MeshFilter>();
            if (mf != null) mf.sharedMesh = JaggedMesh(mf.sharedMesh);
            var r = ball.GetComponent<Renderer>();
            if (_fireMat == null)
            {
                var shader = Shader.Find("Standard");
                if (shader != null)
                {
                    _fireMat = new Material(shader);
                    _fireMat.EnableKeyword("_EMISSION");
                    // Transparent mode, so it can fade out.
                    _fireMat.SetFloat("_Mode", 3f);
                    _fireMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.One);
                    _fireMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                    _fireMat.SetInt("_ZWrite", 0);
                    _fireMat.EnableKeyword("_ALPHAPREMULTIPLY_ON");
                    _fireMat.renderQueue = 3000;
                }
            }
            if (r != null && _fireMat != null) r.material = _fireMat;
            var light = new GameObject("IronSpan_BlastLight").AddComponent<Light>();
            light.transform.SetParent(ball.transform, false);
            light.type = LightType.Point;
            light.color = new Color(1f, 0.6f, 0.25f);
            light.range = 120f;
            float maxSize = small ? 12f : 20f, dur = 2.2f, t = 0f;
            while (t < dur && ball != null)
            {
                t += Time.deltaTime;
                float k = Mathf.Clamp01(t / dur);
                float grow = 1f - (1f - k) * (1f - k) * (1f - k); // fast burst, slowing as it spreads
                ball.transform.localScale = Vector3.one * Mathf.Lerp(1f, maxSize, grow);
                ball.transform.position = at + Vector3.up * (grow * maxSize * 0.35f);
                ball.transform.Rotate(0f, 90f * Time.deltaTime, 0f);
                // White-yellow core, to orange, to dark red smoke.
                Color c = k < 0.3f ? Color.Lerp(new Color(1f, 0.95f, 0.6f), new Color(1f, 0.5f, 0.1f), k / 0.3f)
                                   : Color.Lerp(new Color(1f, 0.5f, 0.1f), new Color(0.25f, 0.12f, 0.08f), (k - 0.3f) / 0.7f);
                float alpha = k < 0.6f ? 0.95f : Mathf.Lerp(0.95f, 0f, (k - 0.6f) / 0.4f);
                if (r != null)
                {
                    r.material.color = new Color(c.r * alpha, c.g * alpha, c.b * alpha, alpha);
                    r.material.SetColor("_EmissionColor", c * Mathf.Lerp(6f, 0f, k));
                }
                light.intensity = Mathf.Lerp(12f, 0f, k * 1.4f);
                yield return null;
            }
            if (ball != null) UnityEngine.Object.Destroy(ball);
        }

        /// <summary>
        /// The bang: loud, and it carries. Full volume within 40 m, then fades slowly out to 2 km.
        /// Two layered plays of the clip, the second a little lower in pitch for a deeper boom.
        /// </summary>
        private static void PlayBang(Vector3 at)
        {
            try
            {
                var clips = Resources.FindObjectsOfTypeAll<AudioClip>()
                    .Where(c => c != null && c.name.IndexOf("explo", StringComparison.OrdinalIgnoreCase) >= 0)
                    .OrderByDescending(c => c.length).ToList();
                var clip = clips.FirstOrDefault();
                if (clip == null) { Log.Info("No explosion sound found in the game; blast is silent."); return; }
                foreach (var pitch in new[] { 1f, 0.7f })
                {
                    var go = new GameObject("IronSpan_BlastSound");
                    go.transform.position = at;
                    var a = go.AddComponent<AudioSource>();
                    a.clip = clip;
                    a.volume = 1f;
                    a.pitch = pitch;
                    a.spatialBlend = 1f;
                    a.rolloffMode = AudioRolloffMode.Logarithmic;
                    a.minDistance = 40f;
                    a.maxDistance = 2000f;
                    a.dopplerLevel = 0f;
                    a.priority = 0;
                    a.Play();
                    UnityEngine.Object.Destroy(go, clip.length / pitch + 0.5f);
                }
                Log.Info($"Blast sound: {clip.name} ({clip.length:F1} s; candidates {string.Join(", ", clips.Select(c => c.name))}).");
            }
            catch (Exception e) { Log.Warn($"Blast sound failed: {e.Message}"); }
        }

        private static IEnumerator Dust(Vector3 at, Transform parent)
        {
            yield return new WaitForSeconds(0.8f);
            var cloud = Rock(null, Vector3.zero, Vector3.one, new Color(0.55f, 0.5f, 0.45f));
            cloud.name = "IronSpan_BlastDust";
            var mf = cloud.GetComponent<MeshFilter>();
            if (mf != null) mf.sharedMesh = JaggedMesh(mf.sharedMesh);
            cloud.transform.SetParent(parent, true);
            cloud.transform.position = at + Vector3.up * 2f;
            var r = cloud.GetComponent<Renderer>();
            if (r != null && _fireMat != null) r.material = _fireMat;
            float t = 0f, dur = 5f;
            while (t < dur && cloud != null)
            {
                t += Time.deltaTime;
                float k = t / dur;
                cloud.transform.localScale = Vector3.one * Mathf.Lerp(6f, 26f, Mathf.Sqrt(k));
                cloud.transform.position = at + Vector3.up * Mathf.Lerp(2f, 9f, k);
                float a = Mathf.Lerp(0.6f, 0f, k);
                if (r != null) { r.material.color = new Color(0.5f * a, 0.45f * a, 0.4f * a, a); r.material.SetColor("_EmissionColor", Color.black); }
                yield return null;
            }
            if (cloud != null) UnityEngine.Object.Destroy(cloud);
        }

        private static GameObject Build()
        {
            try
            {
                var machine = DockMachine();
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
