using System;
using System.Collections;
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
                root.transform.position = centre + side * 4.5f;
                root.transform.rotation = Quaternion.LookRotation(fwd, Vector3.up);
                var rng = new System.Random(2026);
                for (int i = 0; i < 9; i++)
                {
                    float along = (float)(rng.NextDouble() * 10 - 5);
                    float across = (float)(rng.NextDouble() * 3);
                    float size = 1.2f + (float)rng.NextDouble() * 1.8f;
                    var rock = Rock(root.transform, new Vector3(across, size * 0.35f, along),
                        new Vector3(size, size * 0.7f, size * 1.1f), new Color(0.42f, 0.38f, 0.33f));
                    rock.transform.localRotation = Quaternion.Euler(rng.Next(0, 40), rng.Next(0, 360), rng.Next(0, 40));
                }
                Log.Info("Rockslide placed at the Iron Ore Mine East chute.");
                return root;
            }
            catch (Exception e) { Log.Warn($"Rockslide at IME failed: {e.Message}"); return null; }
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
