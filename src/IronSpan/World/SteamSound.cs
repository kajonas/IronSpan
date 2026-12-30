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
    internal static class SteamSound
    {
        // Best first: a short, loud release of steam.
        private static readonly string[] Preferred = { "safety", "blowdown", "blow_down", "cylindercock", "cylinder_cock", "cock", "release", "vent", "hiss", "steam" };
        private static AudioClip _clip;
        private static AudioMixerGroup _mixer;
        private static bool _looked;

        public static void Play(Vector3 at)
        {
            try
            {
                if (_clip == null) Find();
                if (_clip == null) return;
                var go = new GameObject("IronSpan_SteamBurst");
                go.transform.position = at;
                var a = go.AddComponent<AudioSource>();
                a.clip = _clip;
                a.outputAudioMixerGroup = _mixer;
                a.volume = 1f;
                a.spatialBlend = 1f;
                a.rolloffMode = AudioRolloffMode.Logarithmic;
                a.minDistance = 12f;
                a.maxDistance = 250f;
                a.dopplerLevel = 0f;
                a.priority = 16;
                a.pitch = UnityEngine.Random.Range(0.95f, 1.05f);
                a.Play();
                float len = Mathf.Min(_clip.length, 6f);
                if (_clip.length > 6f) UnityEngine.Object.Destroy(a, 6f); // a long loop: cut it to a burst
                UnityEngine.Object.Destroy(go, len + 0.5f);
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
                              .OrderBy(c => Mathf.Abs(c.length - 3f)).FirstOrDefault();
                if (_clip != null) break;
            }
            if (_clip == null) { Log.Warn("No steam sound is loaded in the game right now; the pour plays silently."); _looked = false; return; }
            // Play through the same mixer the game's world sounds use, so the game's volume settings apply.
            _mixer = Resources.FindObjectsOfTypeAll<AudioSource>()
                .Where(s => s != null && s.outputAudioMixerGroup != null && s.clip == _clip).Select(s => s.outputAudioMixerGroup).FirstOrDefault()
                ?? Resources.FindObjectsOfTypeAll<AudioSource>()
                .Where(s => s != null && s.outputAudioMixerGroup != null)
                .GroupBy(s => s.outputAudioMixerGroup).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
            Log.Info($"Steam sound: {_clip.name} ({_clip.length:F1} s), mixer {(_mixer != null ? _mixer.name : "none")}.");
        }
    }
}
