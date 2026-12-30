using System;
using DV.UI;
using DV.UIFramework;
using DV.Utils;

namespace IronSpan.Core
{
    /// <summary>Short on-screen messages using the game's own notification panel.</summary>
    internal static class Notify
    {
        /// <summary>Keith (2026-12-30): every message stays up 30 s unless he asks otherwise for a specific one.</summary>
        public const float DefaultSeconds = 30f;

        public static void Show(string text, float seconds = DefaultSeconds)
        {
            seconds = DefaultSeconds; // per-call durations are ignored on purpose (see above)
            Log.Info("Message: " + text);
            try
            {
                var canvas = SingletonBehaviour<ACanvasController<CanvasController.ElementType>>.Instance;
                canvas?.NotificationManager?.ShowNotification(text, null, seconds, clearExisting: false, localize: false);
            }
            catch (Exception e)
            {
                Log.Warn("Could not show a message on screen: " + e.Message);
            }
        }
    }
}
