using System;
using System.Collections.Generic;
using System.Linq;
using IronSpan.Core;
using UnityEngine;
using UnityEngine.Audio;

namespace IronSpan.World
{
    /// <summary>
    /// A loud burst of steam, borrowed from the game's own loaded sounds (steam locomotive valves and blowdowns).
    /// Nothing is shipped; if no steam sound is loaded, nothing plays.
    /// </summary>
    internal sealed class FadeOut : MonoBehaviour
    {
        private float _end, _fade = 0.35f;
        public void Begin(float seconds) { _end = Time.time + seconds; }
        private void Update()
        {
            float left = _end - Time.time;
            if (left <= 0f) { Destroy(gameObject); return; }
            if (left < _fade) foreach (var a in GetComponents<AudioSource>()) a.volume = left / _fade;
        }
    }

    internal static class SteamSound
    {
        // Best first: a short, loud release of steam.
        private static readonly string[] Preferred = { "steamrelease", "safety", "blowdown", "blow_down", "cylindercock", "cylinder_cock", "cock", "release", "vent", "hiss", "steam" };
        private const int Loudness = 3;
        private static AudioClip _clip;
        private static AudioMixerGroup _mixer;
        private static bool _looked;

        public static void Play(Vector3 at, float seconds = 6f)
        {
            try
            {
                if (_clip == null) Find();
                if (_clip == null) return;
                var go = new GameObject("IronSpan_SteamBurst");
                go.transform.position = at;
                float len = Mathf.Min(_clip.length, seconds);
                // Loud: three copies of the burst together, full volume within 60 m.
                for (int i = 0; i < Loudness; i++)
                {
                    var a = go.AddComponent<AudioSource>();
                    a.clip = _clip;
                    a.outputAudioMixerGroup = _mixer;
                    a.volume = 1f;
                    a.spatialBlend = 1f;
                    a.rolloffMode = AudioRolloffMode.Logarithmic;
                    a.minDistance = 60f;
                    a.maxDistance = 400f;
                    a.dopplerLevel = 0f;
                    a.priority = 8;
                    a.Play();
                }
                go.AddComponent<FadeOut>().Begin(len);
            }
            catch (Exception e) { Log.Warn($"Steam sound: {e.Message}"); }
        }

        private static void Find()
        {
            var clips = Resources.FindObjectsOfTypeAll<AudioClip>().Where(c => c != null && !string.IsNullOrEmpty(c.name)).ToList();
            var steamy = clips.Where(c => Preferred.Any(k => c.name.ToLowerInvariant().Contains(k))).ToList();
            if (!_looked)
            {
                _looked = true;
                Log.Info($"Steam sound candidates ({steamy.Count} of {clips.Count} loaded clips): " +
                         string.Join(", ", steamy.Take(40).Select(c => $"{c.name} ({c.length:F1} s)")));
            }
            foreach (var k in Preferred)
            {
                _clip = steamy.Where(c => c.name.ToLowerInvariant().Contains(k) && c.length >= 0.8f)
                              .OrderByDescending(c => c.length).FirstOrDefault();
                if (_clip != null) break;
            }
            if (_clip == null) { Log.Warn("No steam sound is loaded in the game right now; the pour plays silently."); _looked = false; return; }
            // Play through the same mixer the game's world sounds use, so the game's volume settings apply.
            var groups = Resources.FindObjectsOfTypeAll<AudioSource>().Where(x => x != null && x.outputAudioMixerGroup != null)
                .Select(x => x.outputAudioMixerGroup).Distinct().ToList();
            _mixer = groups.FirstOrDefault(g => g.name == "Outdoors") ?? groups.FirstOrDefault(g => g.name.IndexOf("Outdoor", StringComparison.OrdinalIgnoreCase) >= 0)
                     ?? groups.FirstOrDefault(g => g.name.IndexOf("World", StringComparison.OrdinalIgnoreCase) >= 0);
            Log.Info($"Steam sound: {_clip.name} ({_clip.length:F1} s), mixer {(_mixer != null ? _mixer.name : "none")}.");
        }
    }
}
