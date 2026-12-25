using System;
using System.Collections.Generic;
using System.Linq;
using DV.Booklets;
using DV.Booklets.Rendered;
using DV.InventorySystem;
using DV.RenderTextureSystem.BookletRender;
using DV.Utils;
using HarmonyLib;
using IronSpan.Core;
using TMPro;
using UnityEngine;

namespace IronSpan.Licenses
{
    /// <summary>
    /// A one-page DVRA order (Survey Order, Work Order): a copy of a license booklet with its own text and
    /// labels. It prints with its license, reprints from "Print" on the owned license row, is kept in the
    /// save like a license booklet, and redraws when the story changes.
    /// </summary>
    internal sealed class OrderPaper
    {
        public string Name;          // "Survey Order", for the log
        public string PrefabName;
        public string RenderName;
        public string ItemKey;       // inventory name text key
        public Func<IronSpanLicense> License;
        public Func<LicenseTemplatePaperData> Data;
        /// <summary>Given a printed label's lower-case text, returns its replacement, or null to keep it.</summary>
        public Func<string, string> Relabel;

        public GameObject Prefab;
        public GameObject RenderPrefab;
        private bool _loggedLabels;

        public static readonly List<OrderPaper> All = new List<OrderPaper>();

        public static OrderPaper ByPrefabName(string name) => All.FirstOrDefault(o => o.PrefabName == name);
        public static OrderPaper ByRenderName(string name) => All.FirstOrDefault(o => o.RenderName == name);
        public static OrderPaper ByRender(Component c) =>
            c == null ? null : All.FirstOrDefault(o => c.transform.root.name.StartsWith(o.RenderName));

        /// <summary>Builds the prefabs from the license's (already built) prefabs. Called from Register.</summary>
        public void Build()
        {
            var l = License();
            Prefab = IronSpanLicenses.MockPrefab(l.Type.licensePrefab, PrefabName);
            RenderPrefab = IronSpanLicenses.MockPrefab(l.BookletRender, RenderName);
            Prefab.GetComponent<RuntimeRenderedStaticTextureBooklet>().renderPrefabName = RenderName;
            Dress(Prefab);
            if (!All.Contains(this)) All.Add(this);
        }

        private void Dress(GameObject booklet)
        {
            booklet.name = PrefabName;
            var spec = booklet.GetComponent<InventoryItemSpec>();
            if (spec != null)
            {
                spec.localizationKeyName = ItemKey;
                AccessTools.Field(typeof(InventoryItemSpec), "itemPrefabName")?.SetValue(spec, PrefabName);
            }
        }

        /// <summary>Prints an order at a spot (the Career Manager's printer or a restore spot).</summary>
        public GameObject Spawn(Vector3 position, Quaternion rotation, Transform parent, bool addToStorage)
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
            Log.Info($"Printed a {Name}.");
            return go;
        }

        /// <summary>Redraws every copy of this order in the world, so changes show without a reload.</summary>
        public void RefreshAll()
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
                Log.Info($"Redrew {n} {Name}(s).");
            }
            catch (Exception e) { Log.Warn($"Redrawing the {Name} failed: {e.Message}"); }
        }

        /// <summary>
        /// Draws the page again and swaps the new texture onto the existing page. The game builds a booklet's
        /// pages only once (it throws away its page template), so a second normal render can't be shown.
        /// </summary>
        private void Redraw(GameObject booklet)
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

        /// <summary>Swaps the license page's printed labels for the order's own.</summary>
        public void ApplyLabels(LicenseTemplatePaper paper)
        {
            var dataFields = new HashSet<TextMeshProUGUI> { paper.licenseName, paper.description, paper.cost, paper.insuranceParticipation, paper.timeBonusDecrease };
            foreach (var t in paper.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                if (t == null || dataFields.Contains(t)) continue;
                if (!_loggedLabels) Log.Info($"{Name} label '{t.name}': '{t.text}'");
                string s = (t.text ?? "").ToLowerInvariant();
                string replacement = Relabel(s);
                if (replacement != null) t.text = replacement;
            }
            _loggedLabels = true;
            if (paper.description != null)
            {
                paper.description.enableAutoSizing = true;
                paper.description.fontSizeMin = 7f;
                paper.description.fontSizeMax = Math.Max(paper.description.fontSize, 7f);
            }
        }
    }

    [HarmonyPatch(typeof(StaticLicenseBookletRender), "GetStaticTemplatePaperData")]
    internal static class OrderDataPatch
    {
        private static bool Prefix(StaticLicenseBookletRender __instance, ref TemplatePaperData[] __result)
        {
            var order = OrderPaper.ByRender(__instance);
            if (order == null) return true;
            __result = new TemplatePaperData[] { order.Data() };
            return false;
        }
    }

    [HarmonyPatch(typeof(LicenseTemplatePaper), nameof(LicenseTemplatePaper.FillInData))]
    internal static class OrderLabelsPatch
    {
        private static void Postfix(LicenseTemplatePaper __instance)
        {
            var order = OrderPaper.ByRender(__instance);
            if (order == null) return;
            try { order.ApplyLabels(__instance); }
            catch (Exception e) { Log.Warn($"Relabelling the {order.Name} failed: {e.Message}"); }
        }
    }
}
