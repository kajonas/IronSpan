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
    /// The DVRA Work Order for Chapter 3 (Fire in the Furnace): one line per task with LATER / TO DO / DONE.
    /// Prints with Hot Metal when the chapter starts; reprints from "Print" on the owned Hot Metal row.
    /// </summary>
    internal static class WorkOrder3
    {
        public const string PrefabName = IronSpanLicenses.IdPrefix + "WorkOrder3";
        public const string RenderName = IronSpanLicenses.IdPrefix + "WorkOrder3Render";

        public static readonly OrderPaper Paper = new OrderPaper
        {
            Name = "Work Order 3",
            PrefabName = PrefabName,
            RenderName = RenderName,
            ItemKey = "ironspan/work_order3_item",
            License = () => IronSpanLicenses.HotMetal,
            Data = PageData,
            Relabel = s =>
                s.Contains("congratulation") || s.Contains("sample") ? "Fire in the Furnace: relight the Steel Mill" :
                s.Contains("cost") ? (SteelStage ? "Steel slabs to Machine Factory:" : "Cryo oxygen to Steel Mill:") :
                s.Contains("insurance") ? (SteelStage ? "Steel billets to Machine Factory:" : "Scrap metal to Steel Mill:") :
                s.Contains("time bonus") || s.Contains("deadline") ? "Stage:" :
                s.Contains("prerequisite") ? "" :
                s.Contains("note") ? "Pick up at the named station; a magenta pin marks a pickup and green pins mark feeder stations on your map. Lost this? Press Print on Hot Metal at any Career Manager." :
                null,
        };

        public static bool Available => Chapter3.IsStarted;

        private static bool SteelStage => Chapter3.Relit(Chapter3.State ?? SaveGuard.Peek()?.Chapter3);

        public static void Build() => Paper.Build();
        public static GameObject Spawn(Vector3 position, Quaternion rotation, Transform parent, bool addToStorage) =>
            Paper.Spawn(position, rotation, parent, addToStorage);
        public static void RefreshAll() => Paper.RefreshAll();

        public static LicenseTemplatePaperData PageData()
        {
            var st = Chapter3.State ?? SaveGuard.Peek()?.Chapter3;
            var sb = new StringBuilder();
            foreach (var line in Chapter3.OrderLines(st)) sb.AppendLine(line);
            return new LicenseTemplatePaperData(
                "Work Order",
                sb.ToString(),
                IronSpanLicenses.HotMetal.Color,
                Chapter3.Relit(st) ? $"{System.Math.Min(st.SlabTonnes, Chapter3.SlabTarget):N0} of {Chapter3.SlabTarget:N0} t"
                                   : Chapter3.TonnesLine(st?.OxygenTonnes ?? 0f, Chapter3.OxygenTarget, st),
                Chapter3.Relit(st) ? $"{System.Math.Min(st.BilletTonnes, Chapter3.BilletTarget):N0} of {Chapter3.BilletTarget:N0} t"
                                   : Chapter3.TonnesLine(st?.ScrapTonnes ?? 0f, Chapter3.ScrapTarget, st),
                Chapter3.StageName(st),
                IronSpanLicenses.HotMetal.Type.icon,
                null);
        }
    }
}
