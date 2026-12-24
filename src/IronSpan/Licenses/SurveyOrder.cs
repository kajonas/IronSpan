using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using DV.Booklets;
using DV.Booklets.Rendered;
using DV.InventorySystem;
using DV.RenderTextureSystem.BookletRender;
using DV.Utils;
using HarmonyLib;
using IronSpan.Core;
using IronSpan.Story;
using IronSpan.Save;
using TMPro;
using UnityEngine;

namespace IronSpan.Licenses
{
    /// <summary>
    /// The DVRA Survey Order: a one-page paper that lists the Survey Caboose, where it was delivered and
    /// the five survey sites with their state. It's a copy of the Surveyor license booklet with its own
    /// text and labels. It prints with the Surveyor license, reprints from "Print" on the owned Surveyor
    /// row, is kept in the save like a license booklet, and redraws after each reading.
    /// </summary>
    internal static class SurveyOrder
    {
        public const string PrefabName = IronSpanLicenses.IdPrefix + "SurveyOrder";
        public const string RenderName = IronSpanLicenses.IdPrefix + "SurveyOrderRender";
        public static GameObject Prefab;
        public static GameObject RenderPrefab;
        private static bool _loggedLabels;

        public static bool Available => Chapter1.IsStarted;

        /// <summary>Builds the prefabs from Surveyor's (already built) license prefabs. Called from Register.</summary>
        public static void Build()
        {
            var l = IronSpanLicenses.Surveyor;
            Prefab = IronSpanLicenses.MockPrefab(l.Type.licensePrefab, PrefabName);
            RenderPrefab = IronSpanLicenses.MockPrefab(l.BookletRender, RenderName);
            Prefab.GetComponent<RuntimeRenderedStaticTextureBooklet>().renderPrefabName = RenderName;
            Dress(Prefab);
        }

        private static void Dress(GameObject booklet)
        {
            booklet.name = PrefabName;
            var spec = booklet.GetComponent<InventoryItemSpec>();
            if (spec != null)
            {
                spec.localizationKeyName = "ironspan/survey_order_item";
                AccessTools.Field(typeof(InventoryItemSpec), "itemPrefabName")?.SetValue(spec, PrefabName);
            }
        }

        /// <summary>Prints a Survey Order at a spot (the Career Manager's printer or a restore spot).</summary>
        public static GameObject Spawn(Vector3 position, Quaternion rotation, Transform parent, bool addToStorage)
        {
            if (Prefab == null) return null;
            var go = UnityEngine.Object.Instantiate(Prefab, position, rotation, parent);
            Dress(go);
            go.SetActive(true); // renders its page in Awake
            if (addToStorage)
            {
                var spec = go.GetComponent<InventoryItemSpec>();
                if (spec != null)
                {
                    spec.BelongsToPlayer = true;
                    SingletonBehaviour<StorageController>.Instance?.AddItemToWorldStorageAfterOneFrame(go);
                }
            }
            Log.Info("Printed a Survey Order.");
            return go;
        }

        /// <summary>Redraws every Survey Order in the world, so ticks show without a reload.</summary>
        public static void RefreshAll()
        {
            try
            {
                // Include inactive ones: a booklet in the inventory or hotbar is switched off.
                int n = 0;
                foreach (var b in Resources.FindObjectsOfTypeAll<RuntimeRenderedStaticTextureBooklet>())
                {
                    if (b == null || b.gameObject == Prefab || !b.gameObject.scene.IsValid() || b.gameObject.name != PrefabName) continue;
                    Redraw(b.gameObject);
                    n++;
                }
                Log.Info($"Redrew {n} Survey Order(s).");
            }
            catch (Exception e) { Log.Warn($"Redrawing the Survey Order failed: {e.Message}"); }
        }

        /// <summary>
        /// Draws the page again and swaps the new texture onto the existing page. The game builds a booklet's
        /// pages only once (it throws away its page template), so a second normal render can't be shown.
        /// </summary>
        private static void Redraw(GameObject booklet)
        {
            var pageBook = booklet.GetComponent<RenderedTexturesBooklet>()?.pageBook;
            if (pageBook == null || pageBook.pages.Count == 0)
            {
                // Pages not built yet: a normal render will build them with the current data.
                BookletCreator_StaticRenderBooklet.Render(booklet, RenderName);
                return;
            }
            var go = UnityEngine.Object.Instantiate(RenderPrefab, SingletonBehaviour<DV.RenderTextureSystem.RenderTextureSystem>.Instance.transform.position, Quaternion.identity);
            go.SetActive(true);
            var render = go.GetComponent<StaticTextureRenderBase>();
            Action<Texture[], BookletTextureRender> onDone = null;
            onDone = (textures, r) =>
            {
                r.TexturesGenerated -= onDone;
                if (pageBook == null || textures == null) return;
                for (int i = 0; i < pageBook.pages.Count && i < textures.Length; i++)
                {
                    var page = pageBook.pages[i];
                    if (page == null || page.renderer == null) continue;
                    page.renderer.material.mainTexture = textures[i];
                    if (page.pageMaterial != null) page.pageMaterial.mainTexture = textures[i];
                }
                pageBook.pageTextures = textures;
            };
            render.TexturesGenerated += onDone;
            render.GenerateStaticPagesTextures();
        }

        public static bool IsOrderRender(Component c) => c != null && c.transform.root.name.StartsWith(RenderName);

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

        /// <summary>Swaps the license page's printed labels for the order's own.</summary>
        public static void Relabel(LicenseTemplatePaper paper)
        {
            var dataFields = new HashSet<TextMeshProUGUI> { paper.licenseName, paper.description, paper.cost, paper.insuranceParticipation, paper.timeBonusDecrease };
            foreach (var t in paper.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                if (t == null || dataFields.Contains(t)) continue;
                string s = (t.text ?? "").ToLowerInvariant();
                if (!_loggedLabels) Log.Info($"Survey Order label '{t.name}': '{t.text}'");
                if (s.Contains("congratulation") || s.Contains("sample")) t.text = "Bring the Survey Caboose to:";
                else if (s.Contains("cost")) t.text = "Survey Caboose:";
                else if (s.Contains("insurance")) t.text = "Delivered to:";
                else if (s.Contains("time bonus") || s.Contains("deadline")) t.text = "Readings:";
                else if (s.Contains("prerequisite")) t.text = "";
                else if (s.Contains("note")) t.text = "At each place, stop within 100 m and hold still for 60 seconds. Lost this? Press Print on Surveyor at any Career Manager.";
            }
            _loggedLabels = true;
            if (paper.description != null)
            {
                paper.description.enableAutoSizing = true;
                paper.description.fontSizeMin = 8f;
                paper.description.fontSizeMax = Math.Max(paper.description.fontSize, 8f);
            }
        }
    }

    [HarmonyPatch(typeof(StaticLicenseBookletRender), "GetStaticTemplatePaperData")]
    internal static class SurveyOrderDataPatch
    {
        private static bool Prefix(StaticLicenseBookletRender __instance, ref TemplatePaperData[] __result)
        {
            if (!SurveyOrder.IsOrderRender(__instance)) return true;
            __result = new TemplatePaperData[] { SurveyOrder.PageData() };
            return false;
        }
    }

    [HarmonyPatch(typeof(LicenseTemplatePaper), nameof(LicenseTemplatePaper.FillInData))]
    internal static class SurveyOrderLabelsPatch
    {
        private static void Postfix(LicenseTemplatePaper __instance)
        {
            if (!SurveyOrder.IsOrderRender(__instance)) return;
            try { SurveyOrder.Relabel(__instance); }
            catch (Exception e) { Log.Warn($"Relabelling the Survey Order failed: {e.Message}"); }
        }
    }
}
