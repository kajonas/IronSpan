using System;
using DV.UI;
using DV.UIFramework;
using DV.Utils;

namespace IronSpan.Core
{
    /// <summary>Short on-screen messages using the game's own notification panel.</summary>
    internal static class Notify
    {
        public static void Show(string text, float seconds = 8f)
        {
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
