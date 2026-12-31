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
    /// The DVRA Work Order for Chapter 4 (The Girder Line): one line per task with LATER / TO DO / DONE.
    /// Prints with Oversize Load when the chapter starts; reprints from "Print" on the owned Oversize Load row.
    /// </summary>
    internal static class WorkOrder4
    {
        public const string PrefabName = IronSpanLicenses.IdPrefix + "WorkOrder4";
        public const string RenderName = IronSpanLicenses.IdPrefix + "WorkOrder4Render";

        public static readonly OrderPaper Paper = new OrderPaper
        {
            Name = "Work Order 4",
            PrefabName = PrefabName,
            RenderName = RenderName,
            ItemKey = "ironspan/work_order4_item",
            License = () => IronSpanLicenses.OversizeLoad,
            Data = PageData,
            Relabel = s =>
                s.Contains("congratulation") || s.Contains("sample") ? "The Girder Line: girders for the viaduct" :
                s.Contains("cost") ? "Argon to Machine Factory:" :
                s.Contains("insurance") ? "Acetylene to Machine Factory:" :
                s.Contains("time bonus") || s.Contains("deadline") ? "Tools to Machine Factory:" :
                s.Contains("prerequisite") ? "" :
                s.Contains("note") ? "Pick up at the named station; a magenta pin marks a pickup and green pins mark feeder stations on your map. Lost this? Press Print on Oversize Load at any Career Manager." :
                null,
        };

        public static bool Available => Chapter4.IsStarted;

        public static void Build() => Paper.Build();
        public static GameObject Spawn(Vector3 position, Quaternion rotation, Transform parent, bool addToStorage) =>
            Paper.Spawn(position, rotation, parent, addToStorage);
        public static void RefreshAll() => Paper.RefreshAll();

        public static LicenseTemplatePaperData PageData()
        {
            var st = Chapter4.State ?? SaveGuard.Peek()?.Chapter4;
            var sb = new StringBuilder();
            // Only three value rows on the page: argon, acetylene and tools take them, so the stage leads the text (Keith, 2026-12-31).
            sb.AppendLine("Stage " + Chapter4.StageName(st));
            foreach (var line in Chapter4.OrderLines(st)) sb.AppendLine(line);
            return new LicenseTemplatePaperData(
                "Work Order",
                sb.ToString(),
                IronSpanLicenses.OversizeLoad.Color,
                Chapter4.TonnesLine(Chapter4.Argon, st ?? new Chapter4State()),
                Chapter4.TonnesLine(Chapter4.Acetylene, st ?? new Chapter4State()),
                Chapter4.TonnesLine(Chapter4.Tools, st ?? new Chapter4State()),
                IronSpanLicenses.OversizeLoad.Type.icon,
                null);
        }
    }
}
