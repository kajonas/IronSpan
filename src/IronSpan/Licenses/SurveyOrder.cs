using System.Text;
using DV.Booklets;
using DV.Booklets.Rendered;
using DV.RenderTextureSystem.BookletRender;
using IronSpan.Save;
using IronSpan.Story;
using UnityEngine;

namespace IronSpan.Licenses
{
    /// <summary>
    /// The DVRA Survey Order: lists the Survey Caboose, where it was delivered and the five survey sites
    /// with their state. Prints with the Surveyor license; reprints from "Print" on the owned Surveyor row.
    /// </summary>
    internal static class SurveyOrder
    {
        public const string PrefabName = IronSpanLicenses.IdPrefix + "SurveyOrder";
        public const string RenderName = IronSpanLicenses.IdPrefix + "SurveyOrderRender";

        public static readonly OrderPaper Paper = new OrderPaper
        {
            Name = "Survey Order",
            PrefabName = PrefabName,
            RenderName = RenderName,
            ItemKey = "ironspan/survey_order_item",
            License = () => IronSpanLicenses.Surveyor,
            Data = PageData,
            Relabel = s =>
                s.Contains("congratulation") || s.Contains("sample") ? "Bring the Survey Caboose to:" :
                s.Contains("cost") ? "Survey Caboose:" :
                s.Contains("insurance") ? "Delivered to:" :
                s.Contains("time bonus") || s.Contains("deadline") ? "Readings:" :
                s.Contains("prerequisite") ? "" :
                s.Contains("note") ? "At each place, stop within 100 m and hold still for 60 seconds. Lost this? Press Print on Surveyor at any Career Manager." :
                null,
        };

        public static bool Available => Chapter1.IsStarted;

        public static void Build() => Paper.Build();
        public static GameObject Spawn(Vector3 position, Quaternion rotation, Transform parent, bool addToStorage) =>
            Paper.Spawn(position, rotation, parent, addToStorage);
        public static void RefreshAll() => Paper.RefreshAll();

        public static LicenseTemplatePaperData PageData()
        {
            // Saved orders are recreated before Iron Span reads its save data: read it directly then.
            var st = Chapter1.State ?? SaveGuard.Peek()?.Chapter1;
            var sb = new StringBuilder();
            foreach (var site in Chapter1.Sites)
            {
                bool done = st?.Readings?.Contains(site.Id) == true;
                sb.AppendLine($"{(done ? "DONE" : "TO DO")}   {site.Station} ({site.YardId}), {site.Spot}");
            }
            var l = IronSpanLicenses.Surveyor;
            return new LicenseTemplatePaperData(
                "Survey Order",
                sb.ToString(),
                l.Color,
                st?.SurveyCabooseNumber ?? "-",
                "City West, " + (st?.SurveyCabooseTrack ?? "-"),
                $"{st?.Readings?.Count ?? 0} of {Chapter1.Sites.Length}" + (st?.Complete == true ? ", complete" : ""),
                l.Type.icon,
                null);
        }
    }
}
