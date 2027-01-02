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
            ["ironspan/work_order3_item"] = "DVRA Work Order: Fire in the Furnace",
            ["ironspan/work_order4_item"] = "DVRA Work Order: The Girder Line",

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

            ["ironspan/license_hotmetal"] = "Hot Metal",
            ["ironspan/license_hotmetal_desc"] = "Operation Iron Span. Crew the Steel Mill's hot-metal line: torpedo cars of molten iron " +
                "from the blast furnace to the steel shop. Available after Chapter 2 (Breaking Ground). Requires Heavy Industry.",
            ["ironspan/license_hotmetal_item"] = "Hot Metal License",
            ["ironspan/license_hotmetal_info"] = "Hot Metal License Info",
            ["ironspan/license_oversize"] = "Oversize Load",
            ["ironspan/license_oversize_desc"] = "Operation Iron Span. Move girders and bridge spans too big for ordinary freight: " +
                "the Machine Factory's girder line (Chapter 4). Available after Chapter 3 (Fire in the Furnace). Requires Hot Metal and Long Trains 2.",
            ["ironspan/license_oversize_item"] = "Oversize Load License",
            ["ironspan/license_oversize_info"] = "Oversize Load License Info",
            ["ironspan/license_logistics"] = "Protective Coatings",
            ["ironspan/license_logistics_desc"] = "Operation Iron Span. Protect the viaduct girders: bring in the zinc and sodium hydroxide, coat the girders at the Goods Factory " +
                "and haul them to the gorge (Chapter 5). Available after Chapter 4 (The Girder Line). Requires Hot Metal and Logistical Haul.",
            ["ironspan/license_logistics_item"] = "Protective Coatings License",
            ["ironspan/license_logistics_info"] = "Protective Coatings License Info",
        };

        /// <summary>Adds or replaces one of our texts at runtime.</summary>
        public static void Set(string key, string value) => English[key] = value;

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

        /// <summary>Marks a text that is a whole sentence for the Career Manager's "must own ... first" line.</summary>
        public const char Sentence = '\u200B';

        private static bool Prefix(string translationKey, string[] paramValues, ref string __result)
        {
            // The Career Manager's refusal ("You must own X first"): our story steps replace the whole line.
            if (translationKey == "carman/need_to_own" && paramValues != null && paramValues.Length > 0
                && paramValues[0] != null && paramValues[0].Length > 0 && paramValues[0][0] == Sentence)
            {
                __result = paramValues[0].Substring(1);
                return false;
            }
            if (!TryGet(translationKey, out var text)) return true;
            __result = text;
            return false;
        }
    }
}
