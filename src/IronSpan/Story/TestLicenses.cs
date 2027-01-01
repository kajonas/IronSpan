using System.Linq;
using DV.Utils;
using IronSpan.Core;
using IronSpan.Licenses;

namespace IronSpan.Story
{
    /// <summary>
    /// Test (Keith, 2027-01-01): take an Iron Span license back so buying it can be tested again, e.g. on a throwaway
    /// career after DV Utilities' "all job licenses". If the license opens a chapter that has started but isn't complete,
    /// that chapter goes back to not started, so buying the license again starts it (and prints its order) as in play.
    /// </summary>
    internal static class TestLicenses
    {
        public static string TakeBack(IronSpanLicense l)
        {
            var m = SingletonBehaviour<LicenseManager>.Instance;
            if (m == null || l?.Type == null) return "Load a career first.";
            if (!IronSpanLicenses.Owns(l)) return $"You don't own {Text.Get(l.TextKey)}.";
            m.RemoveJobLicense(new[] { l.Type });
            string reset = "";
            if (l == IronSpanLicenses.Surveyor && Chapter1.State?.Started == true && !Chapter1.IsComplete) { Chapter1.DevUnstart(); reset = " Chapter 1 is back to not started."; }
            else if (l == IronSpanLicenses.BlastingCertificate && Chapter2.State?.Started == true && !Chapter2.IsComplete) { Chapter2.DevReset(); reset = " Chapter 2 is back to not started."; }
            else if (l == IronSpanLicenses.HotMetal && Chapter3.State?.Started == true && !Chapter3.IsComplete) { Chapter3.DevReset(); reset = " Chapter 3 is back to not started."; }
            else if (l == IronSpanLicenses.OversizeLoad && Chapter4.State?.Started == true && !Chapter4.IsComplete) { Chapter4.DevReset(); reset = " Chapter 4 is back to not started."; }
            Log.Info($"Test: took back the {l.Id} license.{reset}");
            return $"Took back {Text.Get(l.TextKey)}; buy it again at a Career Manager.{reset}";
        }
    }
}
