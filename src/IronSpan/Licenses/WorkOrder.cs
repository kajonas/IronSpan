using System.Linq;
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
    /// The DVRA Work Order for Chapter 2 (Breaking Ground): each task with its pickup and delivery stations
    /// and TO DO / DONE, then the Steel Mill stockpile. Prints with Blasting Certificate when the chapter
    /// starts; reprints from "Print" on the owned Heavy Industry row.
    /// </summary>
    internal static class WorkOrder
    {
        public const string PrefabName = IronSpanLicenses.IdPrefix + "WorkOrder2";
        public const string RenderName = IronSpanLicenses.IdPrefix + "WorkOrder2Render";

        public static readonly OrderPaper Paper = new OrderPaper
        {
            Name = "Work Order",
            PrefabName = PrefabName,
            RenderName = RenderName,
            ItemKey = "ironspan/work_order_item",
            License = () => IronSpanLicenses.HeavyIndustry,
            Data = PageData,
            Relabel = s =>
                s.Contains("congratulation") || s.Contains("sample") ? "Breaking Ground: reopen the IME ore chute" :
                s.Contains("cost") ? "Iron ore to Steel Mill:" :
                s.Contains("insurance") ? "Coal to Steel Mill:" :
                s.Contains("time bonus") || s.Contains("deadline") ? "Stage:" :
                s.Contains("prerequisite") ? "" :
                s.Contains("note") ? "Pick up at the named station; its job is on the board there and a magenta pin marks it on your map. Lost this? Press Print on Heavy Industry at any Career Manager." :
                null,
        };

        public static bool Available => Chapter2.IsStarted;

        public static void Build() => Paper.Build();
        public static GameObject Spawn(Vector3 position, Quaternion rotation, Transform parent, bool addToStorage) =>
            Paper.Spawn(position, rotation, parent, addToStorage);
        public static void RefreshAll() => Paper.RefreshAll();

        public static LicenseTemplatePaperData PageData()
        {
            var st = Chapter2.State ?? SaveGuard.Peek()?.Chapter2;
            var sb = new StringBuilder();
            string[] headings = { "Stage 1: blast the slide", "Stage 2: bring the machinery" };
            for (int stage = 1; stage <= 2; stage++)
            {
                sb.AppendLine(headings[stage - 1]);
                foreach (var task in Chapter2.Tasks.Where(t => t.Stage == stage))
                {
                    bool done = st?.TasksDone?.Contains(task.Id) == true;
                    bool open = st != null && Chapter2.IsOpen(task, st);
                    string mark = done ? "DONE " : open ? "TO DO" : "LATER";
                    sb.AppendLine($"   {mark}  {task.OrderLine()}");
                }
            }
            sb.AppendLine("Stage 3: stockpile at the Steel Mill");
            foreach (var line in Chapter2.StockpileLines(st)) sb.AppendLine("   " + line);
            var l = IronSpanLicenses.HeavyIndustry;
            return new LicenseTemplatePaperData(
                "Work Order",
                sb.ToString(),
                IronSpanLicenses.BlastingCertificate.Color,
                Chapter2.TonnesLine(st?.OreTonnes ?? 0f, Chapter2.OreTarget, st),
                Chapter2.TonnesLine(st?.CoalTonnes ?? 0f, Chapter2.CoalTarget, st),
                Chapter2.StageName(st),
                l.Type.icon,
                null);
        }
    }
}
