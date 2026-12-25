using System.Collections.Generic;
using DV.Localization;
using HarmonyLib;

namespace IronSpan.Core
{
    /// <summary>
    /// Iron Span's player-facing text. Keys start with "ironspan/". The game looks text up through
    /// LocalizationAPI.L; a prefix answers our keys and leaves every other key to vanilla.
    /// English only for now.
    /// </summary>
    [HarmonyPatch(typeof(LocalizationAPI), nameof(LocalizationAPI.L), typeof(string), typeof(string[]))]
    internal static class Text
    {
        public const string KeyPrefix = "ironspan/";

        private static readonly Dictionary<string, string> English = new Dictionary<string, string>
        {
            ["ironspan/license_surveyor"] = "Surveyor",
            ["ironspan/license_surveyor_desc"] = "Operation Iron Span. Hire on with the Derail Valley Reconstruction Authority: " +
                "take the Survey Caboose from City West and record readings at five broken sites. " +
                "Requires every vanilla license.",
            ["ironspan/license_surveyor_item"] = "Surveyor License",
            ["ironspan/license_surveyor_info"] = "Surveyor License Info",

            ["ironspan/survey_order_item"] = "DVRA Survey Order",
            ["ironspan/work_order_item"] = "DVRA Work Order",

            ["ironspan/license_heavy"] = "Heavy Industry",
            ["ironspan/license_heavy_desc"] = "Operation Iron Span. Unit trains of ore and coal for the Steel Mill. " +
                "Available after Chapter 1 (The Survey). Requires Hazmat 1.",
            ["ironspan/license_heavy_item"] = "Heavy Industry License",
            ["ironspan/license_heavy_info"] = "Heavy Industry License Info",

            ["ironspan/license_blasting"] = "Blasting Certificate",
            ["ironspan/license_blasting_desc"] = "Operation Iron Span. Haul demolition charges to blast sites. " +
                "Available after Chapter 1 (The Survey). Requires Hazmat 2.",
            ["ironspan/license_blasting_item"] = "Blasting Certificate",
            ["ironspan/license_blasting_info"] = "Blasting Certificate Info",
        };

        /// <summary>Supplies the Surveyor description once the chapter has started (set by the story code).</summary>
        public static System.Func<string> LicenseOwnedHook = () => IronSpan.Story.Chapter1.SurveyorBookletText();

        public static bool TryGet(string key, out string text)
        {
            text = null;
            if (key == "ironspan/license_surveyor_desc" && LicenseOwnedHook != null)
            {
                text = LicenseOwnedHook();
                if (text != null) return true;
            }
            return key != null && key.StartsWith(KeyPrefix) && English.TryGetValue(key, out text);
        }

        public static string Get(string key) => TryGet(key, out var t) ? t : key;

        private static bool Prefix(string translationKey, ref string __result)
        {
            if (!TryGet(translationKey, out var text)) return true;
            __result = text;
            return false;
        }
    }
}
