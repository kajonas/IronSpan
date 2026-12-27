using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using IronSpan.Core;
using UnityEngine;

namespace IronSpan.Story
{
    /// <summary>
    /// The rockslide at the Iron Ore Mine East chute: a heap of boulders over the loading dock panel while
    /// Chapter 2 waits for the blast. Built at runtime, never saved; the blast plays the game's tank car
    /// explosion and removes it. While the heap stands, the buried panel's lever does nothing.
    /// </summary>
    internal static class Rubble
    {
        private static GameObject _heap;
        private static float _retryAt;
        private static float _nextBuriedNote;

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

        /// <summary>True while this loader is under the rockslide.</summary>
        public static bool Buries(WarehouseMachineController m)
        {
            if (_heap == null || m == null || m != DockMachine()) return false;
            if (Time.time >= _nextBuriedNote)
            {
                Notify.Show("The loading dock controls are buried under the rockslide. Blast it clear first.", 6f);
                _nextBuriedNote = Time.time + 10f;
            }
            return true;
        }

        // ---------------- the blast ----------------

        /// <summary>The blast: the game's tank car explosion, scaled up, with its own sound made loud; then the heap is gone.</summary>
        public static void Explode()
        {
            if (_heap == null) _heap = Build();
            if (_heap == null) return;
            var at = _heap.transform.TransformPoint(new Vector3(4.5f, 1.5f, 0f));
            var parent = _heap.transform.parent;
            Clear();
            var fx = TankerExplosion(at, parent);
            Runner.Instance.StartCoroutine(Flash(at, parent));
            if (fx == null) Runner.Instance.StartCoroutine(FallbackFireball(at, parent));
            PlayBang(at, fx);
        }

        /// <summary>Finds the explosion effect of a tank car (ResourceExplosionBase), else any vehicle explosion.</summary>
        private static GameObject ExplosionPrefab()
        {
            var tank = Resources.FindObjectsOfTypeAll<ResourceExplosionBase>()
                .Where(x => x != null)
                .Select(x => new { x.gameObject.name, prefab = Traverse.Create(x).Field("explosionPrefab").GetValue<GameObject>() })
                .Where(x => x.prefab != null)
                .OrderByDescending(x => x.name.IndexOf("tank", StringComparison.OrdinalIgnoreCase) >= 0)
                .FirstOrDefault();
            if (tank != null) { Log.Info($"Blast effect: '{tank.prefab.name}' from {tank.name}."); return tank.prefab; }
            var other = Resources.FindObjectsOfTypeAll<DV.Simulation.Controllers.ExplosionActivationOnSignal>()
                .Select(x => x != null ? x.explosionPrefab : null).FirstOrDefault(x => x != null);
            if (other != null) Log.Info($"No tank car explosion loaded; blast effect: '{other.name}'.");
            return other;
        }

        private static GameObject TankerExplosion(Vector3 at, Transform parent)
        {
            try
            {
                var prefab = ExplosionPrefab();
                if (prefab == null) { Log.Info("No vanilla explosion effect found; using the mod's fireball."); return null; }
                var fx = UnityEngine.Object.Instantiate(prefab, at, Quaternion.identity, parent);
                fx.name = "IronSpan_BlastFx";
                fx.transform.localScale = Vector3.one * 3f;
                foreach (var ps in fx.GetComponentsInChildren<ParticleSystem>(true))
                {
                    var main = ps.main;
                    main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                }
                UnityEngine.Object.Destroy(fx, 12f);
                return fx;
            }
            catch (Exception e) { Log.Warn($"Vanilla explosion effect failed: {e.Message}"); return null; }
        }

        /// <summary>
        /// The bang. Uses the explosion effect's own sound (the tank car's), loud near the dock and fading slowly
        /// out to 3 km, layered with a deeper copy. Plays through the game's own audio mixer group.
        /// </summary>
        private static void PlayBang(Vector3 at, GameObject fx)
        {
            try
            {
                var sources = fx != null ? fx.GetComponentsInChildren<AudioSource>(true).Where(a => a.clip != null).ToList() : new List<AudioSource>();
                AudioClip clip = sources.OrderByDescending(a => a.clip.length).Select(a => a.clip).FirstOrDefault();
                var group = sources.Select(a => a.outputAudioMixerGroup).FirstOrDefault(g => g != null);
                foreach (var a in sources) a.enabled = false; // replaced by the louder copies below
                if (clip == null)
                {
                    var all = Resources.FindObjectsOfTypeAll<AudioClip>().Where(c => c != null).ToList();
                    clip = all.FirstOrDefault(c => c.name == "ExplosionNear_01") ?? all.FirstOrDefault(c => c.name == "Steam_BoilerExplosion_01")
                        ?? all.FirstOrDefault(c => c.name.IndexOf("explo", StringComparison.OrdinalIgnoreCase) >= 0);
                }
                if (group == null)
                    group = Resources.FindObjectsOfTypeAll<AudioSource>()
                        .Where(a => a != null && a.clip != null && a.clip.name.IndexOf("explo", StringComparison.OrdinalIgnoreCase) >= 0)
                        .Select(a => a.outputAudioMixerGroup).FirstOrDefault(g => g != null);
                if (clip == null) { Log.Info("No explosion sound found in the game; blast is silent."); return; }
                foreach (var pitch in new[] { 1f, 1f, 0.75f })
                {
                    var go = new GameObject("IronSpan_BlastSound");
                    go.transform.position = at;
                    var a = go.AddComponent<AudioSource>();
                    a.clip = clip;
                    if (group != null) a.outputAudioMixerGroup = group;
                    a.volume = 1f;
                    a.pitch = pitch;
                    a.spatialBlend = 1f;
                    a.rolloffMode = AudioRolloffMode.Logarithmic;
                    a.minDistance = 80f;
                    a.maxDistance = 3000f;
                    a.dopplerLevel = 0f;
                    a.priority = 0;
                    a.Play();
                    UnityEngine.Object.Destroy(go, clip.length / pitch + 0.5f);
                }
                Log.Info($"Blast sound: {clip.name} ({clip.length:F1} s, mixer {(group != null ? group.name : "none")}).");
            }
            catch (Exception e) { Log.Warn($"Blast sound failed: {e.Message}"); }
        }

        /// <summary>A bright orange flash lighting up the dock for a moment.</summary>
        private static IEnumerator Flash(Vector3 at, Transform parent)
        {
            var go = new GameObject("IronSpan_BlastLight");
            go.transform.SetParent(parent, true);
            go.transform.position = at + Vector3.up * 3f;
            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1f, 0.6f, 0.25f);
            light.range = 150f;
            float t = 0f;
            while (t < 1.5f && go != null)
            {
                t += Time.deltaTime;
                light.intensity = Mathf.Lerp(14f, 0f, t / 1.5f);
                yield return null;
            }
            if (go != null) UnityEngine.Object.Destroy(go);
        }

        /// <summary>Only if the game's explosion effect can't be found: a smooth glowing fireball.</summary>
        private static IEnumerator FallbackFireball(Vector3 at, Transform parent)
        {
            var ball = new GameObject("IronSpan_Fireball");
            ball.transform.SetParent(parent, true);
            ball.transform.position = at;
            ball.AddComponent<MeshFilter>().sharedMesh = RockMesh(99, roughness: 0.15f);
            var r = ball.AddComponent<MeshRenderer>();
            var shader = Shader.Find("Standard");
            if (shader != null) { r.material = new Material(shader); r.material.EnableKeyword("_EMISSION"); }
            float t = 0f, dur = 2.2f;
            while (t < dur && ball != null)
            {
                t += Time.deltaTime;
                float k = Mathf.Clamp01(t / dur), grow = 1f - (1f - k) * (1f - k) * (1f - k);
                ball.transform.localScale = Vector3.one * Mathf.Lerp(1f, 16f, grow);
                ball.transform.position = at + Vector3.up * (grow * 5f);
                Color c = Color.Lerp(new Color(1f, 0.8f, 0.3f), new Color(0.3f, 0.12f, 0.05f), k);
                if (r.material != null) { r.material.color = c; r.material.SetColor("_EmissionColor", c * Mathf.Lerp(6f, 0f, k)); }
                yield return null;
            }
            if (ball != null) UnityEngine.Object.Destroy(ball);
        }

        // ---------------- the heap ----------------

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
                Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;
                bool flip = Vector3.Dot(machine.transform.position - centre, right) < 0; // +x must point at the loader

                var root = new GameObject("IronSpan_Rockslide_IME");
                root.transform.SetParent(rail.transform, true);
                root.transform.position = centre;
                root.transform.rotation = Quaternion.LookRotation(flip ? -fwd : fwd, Vector3.up);
                var look = RockLook();
                var rng = new System.Random(2026);
                // Big rocks low and wide over the panel, smaller ones stacked higher against the building.
                // Inner edges stay at least 2.2 m from the track centre, so passing cars never clip a rock.
                for (int i = 0; i < 16; i++)
                {
                    bool upper = i >= 10;
                    float along = (float)(rng.NextDouble() * 16 - 8);
                    float size = upper ? 1.5f + (float)rng.NextDouble() * 1.5f : 2.5f + (float)rng.NextDouble() * 2.5f;
                    float across = 2.2f + size * 0.5f + (float)rng.NextDouble() * (upper ? 2f : 3f);
                    float height = upper ? 2f + (float)rng.NextDouble() * 2.5f : size * 0.25f;
                    var rock = new GameObject("IronSpan_Rock");
                    rock.transform.SetParent(root.transform, false);
                    rock.transform.localPosition = new Vector3(across, height, along);
                    rock.transform.localRotation = Quaternion.Euler(rng.Next(-25, 25), rng.Next(0, 360), rng.Next(-25, 25));
                    rock.transform.localScale = new Vector3(size, size * (0.55f + (float)rng.NextDouble() * 0.25f), size * (0.85f + (float)rng.NextDouble() * 0.3f)) * 0.5f;
                    rock.AddComponent<MeshFilter>().sharedMesh = RockMesh(i % 5, roughness: 0.35f);
                    rock.AddComponent<MeshRenderer>().sharedMaterial = look;
                }
                int loaders = WarehouseMachineController.allControllers.Count(m => m != null && m.warehouseMachine?.WarehouseTrack?.ID?.yardId == "IME");
                Log.Info($"Rockslide placed at the Iron Ore Mine East chute (16 rocks; IME has {loaders} loading machine(s), the one on {TrackName()} is buried).");
                return root;
            }
            catch (Exception e) { Log.Warn($"Rockslide at IME failed: {e.Message}"); return null; }
        }

        private static readonly Dictionary<int, Mesh> _meshes = new Dictionary<int, Mesh>();
        private static Material _rockMat;

        /// <summary>
        /// A smooth, irregular boulder: a finely divided sphere (about 5,000 faces) pushed in and out by layered
        /// noise, with a few flat fracture faces. Each seed gives a different stone.
        /// </summary>
        private static Mesh RockMesh(int seed, float roughness)
        {
            if (_meshes.TryGetValue(seed * 1000 + (int)(roughness * 100), out var cached) && cached != null) return cached;
            var verts = new List<Vector3>();
            var tris = new List<int>();
            Icosphere(4, verts, tris);
            var rng = new System.Random(seed + 11);
            var off = new Vector3((float)rng.NextDouble() * 50f, (float)rng.NextDouble() * 50f, (float)rng.NextDouble() * 50f);
            var cuts = Enumerable.Range(0, 4).Select(_ => new Vector3((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f).normalized).ToArray();
            var cutDepth = cuts.Select(_ => 0.75f + (float)rng.NextDouble() * 0.15f).ToArray();
            var uvs = new Vector2[verts.Count];
            for (int i = 0; i < verts.Count; i++)
            {
                var d = verts[i];
                float n = Fbm(d * 1.6f + off) * roughness;
                var v = d * (1f + n);
                for (int c = 0; c < cuts.Length; c++)
                {
                    float over = Vector3.Dot(v, cuts[c]) - cutDepth[c];
                    if (over > 0) v -= cuts[c] * over; // flatten: a broken face
                }
                verts[i] = v;
                uvs[i] = new Vector2(Mathf.Atan2(d.z, d.x) / (2 * Mathf.PI) + 0.5f, d.y * 0.5f + 0.5f) * 2f;
            }
            var mesh = new Mesh { name = "IronSpan_Rock" + seed };
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.uv = uvs;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            _meshes[seed * 1000 + (int)(roughness * 100)] = mesh;
            return mesh;
        }

        private static float Fbm(Vector3 p)
        {
            float sum = 0f, amp = 1f, freq = 1f;
            for (int o = 0; o < 4; o++)
            {
                var q = p * freq;
                float n = (Mathf.PerlinNoise(q.x, q.y) + Mathf.PerlinNoise(q.y + 31f, q.z) + Mathf.PerlinNoise(q.z + 17f, q.x + 5f)) / 3f;
                sum += (n - 0.5f) * 2f * amp;
                amp *= 0.5f; freq *= 2.1f;
            }
            return sum;
        }

        private static void Icosphere(int subdivisions, List<Vector3> verts, List<int> tris)
        {
            float t = (1f + Mathf.Sqrt(5f)) / 2f;
            foreach (var v in new[] { new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
                                      new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
                                      new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1) })
                verts.Add(v.normalized);
            tris.AddRange(new[] { 0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11, 1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
                                  3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9, 4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1 });
            for (int s = 0; s < subdivisions; s++)
            {
                var mid = new Dictionary<long, int>();
                var next = new List<int>();
                int Mid(int a, int b)
                {
                    long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                    if (mid.TryGetValue(key, out int idx)) return idx;
                    verts.Add(((verts[a] + verts[b]) * 0.5f).normalized);
                    mid[key] = verts.Count - 1;
                    return verts.Count - 1;
                }
                for (int i = 0; i < tris.Count; i += 3)
                {
                    int a = tris[i], b = tris[i + 1], c = tris[i + 2];
                    int ab = Mid(a, b), bc = Mid(b, c), ca = Mid(c, a);
                    next.AddRange(new[] { a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca });
                }
                tris.Clear(); tris.AddRange(next);
            }
        }

        /// <summary>A granite-like material: grey-brown with darker veins and light speckles, matte.</summary>
        private static Material RockLook()
        {
            if (_rockMat != null) return _rockMat;
            const int size = 512;
            var tex = new Texture2D(size, size, TextureFormat.RGB24, true) { name = "IronSpan_RockTex", wrapMode = TextureWrapMode.Repeat };
            var px = new Color32[size * size];
            var rng = new System.Random(7);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size * 8f, v = y / (float)size * 8f;
                    float n = Mathf.PerlinNoise(u, v) * 0.55f + Mathf.PerlinNoise(u * 3f + 9f, v * 3f) * 0.3f + Mathf.PerlinNoise(u * 9f, v * 9f + 4f) * 0.15f;
                    float vein = Mathf.Abs(Mathf.PerlinNoise(u * 1.5f + 20f, v * 0.6f) - 0.5f) < 0.03f ? 0.7f : 1f;
                    float speck = rng.NextDouble() < 0.04 ? 1.25f : 1f;
                    float g = (0.32f + n * 0.3f) * vein * speck;
                    px[y * size + x] = new Color(g * 1.05f, g * 1.0f, g * 0.92f);
                }
            tex.SetPixels32(px);
            tex.Apply(true);
            var shader = Shader.Find("Standard") ?? Shader.Find("Legacy Shaders/Diffuse");
            _rockMat = new Material(shader) { name = "IronSpan_Rock", mainTexture = tex };
            if (_rockMat.HasProperty("_Glossiness")) _rockMat.SetFloat("_Glossiness", 0.08f);
            return _rockMat;
        }
    }

    /// <summary>While the rockslide covers the IME loading dock panel, its lever does nothing.</summary>
    [HarmonyPatch(typeof(WarehouseMachineController), "StartLoadSequence")]
    internal static class BuriedLoadPatch
    {
        private static bool Prefix(WarehouseMachineController __instance) => !Rubble.Buries(__instance);
    }

    [HarmonyPatch(typeof(WarehouseMachineController), "StartUnloadSequence")]
    internal static class BuriedUnloadPatch
    {
        private static bool Prefix(WarehouseMachineController __instance) => !Rubble.Buries(__instance);
    }

    [HarmonyPatch(typeof(WarehouseMachineController), nameof(WarehouseMachineController.ActivateExternally))]
    internal static class BuriedRemotePatch
    {
        private static bool Prefix(WarehouseMachineController __instance) => !Rubble.Buries(__instance);
    }
}
