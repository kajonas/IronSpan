using System;
using DV.UI;
using DV.UIFramework;
using DV.Utils;

namespace IronSpan.Core
{
    /// <summary>Short on-screen messages using the game's own notification panel.</summary>
    internal static class Notify
    {
        /// <summary>Keith (2026-12-30): every message stays up until the player presses E (like some vanilla
        /// messages). A safety limit clears a forgotten one after 1 minute (e.g. for VR, which has no keyboard).</summary>
        public const float SafetySeconds = 60f;
        private const float IgnoreKeyFor = 1f; // an E press that comes with the message (e.g. using a lever) doesn't close it

        private static readonly System.Collections.Generic.List<UnityEngine.GameObject> Open = new System.Collections.Generic.List<UnityEngine.GameObject>();
        private static float _shownAt;

        public static void Show(string text, float seconds = SafetySeconds)
        {
            Log.Info("Message: " + text);
            try
            {
                var canvas = SingletonBehaviour<ACanvasController<CanvasController.ElementType>>.Instance;
                var go = canvas?.NotificationManager?.ShowNotification(text + "\n<size=70%>(Press E to close)</size>", null, SafetySeconds, clearExisting: false, localize: false);
                if (go != null) { Open.Add(go); _shownAt = UnityEngine.Time.time; Runner.Instance.Watch(); }
            }
            catch (Exception e)
            {
                Log.Warn("Could not show a message on screen: " + e.Message);
            }
        }
    

        /// <summary>A message after a job that counts toward a Work Order is handed in: adds a pointer to that Work
        /// Order (Keith, 2026-12-30), named by the license that prints it.</summary>
        public static void Progress(string license, string text, float seconds = SafetySeconds) =>
            Show(text.TrimEnd() + $" Check your Work Order ({license}) for progress.", seconds);

        /// <summary>Called every frame while messages are open: E closes all of them.</summary>
        internal static bool Poll()
        {
            Open.RemoveAll(g => g == null);
            if (Open.Count == 0) return false;
            if (UnityEngine.Time.time - _shownAt < IgnoreKeyFor || !UnityEngine.Input.GetKeyDown(UnityEngine.KeyCode.E)) return true;
            try
            {
                var nm = SingletonBehaviour<ACanvasController<CanvasController.ElementType>>.Instance?.NotificationManager;
                foreach (var g in Open) if (g != null) nm?.ClearNotification(g);
            }
            catch (Exception e) { Log.Warn("Could not close a message: " + e.Message); }
            Open.Clear();
            return false;
        }
    }
}
