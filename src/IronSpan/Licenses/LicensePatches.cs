using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DV.Booklets;
using DV.Booklets.Rendered;
using DV.RenderTextureSystem.BookletRender;
using DV.ServicePenalty.UI;
using DV.ThingTypes;
using DV.ThingTypes.TransitionHelpers;
using DV.Utils;
using HarmonyLib;
using IronSpan.Core;
using UnityEngine;

namespace IronSpan.Licenses
{
    /// <summary>Adds Iron Span licenses to the end of the Career Manager's license list.</summary>
    [HarmonyPatch(typeof(CareerManagerLicensesScreen), "Awake")]
    internal static class LicensesScreenPatch
    {
        private static void Prefix(CareerManagerLicensesScreen __instance)
        {
            try
            {
                var list = (IList)AccessTools.Field(typeof(CareerManagerLicensesScreen), "licensesDisplayOrder").GetValue(__instance);
                var entryType = AccessTools.Inner(typeof(CareerManagerLicensesScreen), "GeneralOrJobLicense");
                var jobField = AccessTools.Field(entryType, "jobLicense");
                foreach (var l in IronSpanLicenses.All)
                {
                    bool present = false;
                    foreach (var e in list) if (jobField.GetValue(e) == (object)l.Type) present = true;
                    if (present) continue;
                    var entry = Activator.CreateInstance(entryType);
                    jobField.SetValue(entry, l.Type);
                    list.Add(entry);
                }
            }
            catch (Exception e) { Log.Error("Adding Iron Span licenses to the Career Manager failed.", e); }
        }
    }

    /// <summary>Gates: Iron Span licenses can only be bought when the story allows it.</summary>
    [HarmonyPatch(typeof(LicenseManager), nameof(LicenseManager.IsJobLicenseObtainable))]
    internal static class ObtainablePatch
    {
        private static void Postfix(JobLicenseType_v2 license, ref bool __result)
        {
            var l = IronSpanLicenses.ByType(license);
            if (l == null) return;
            bool gate;
            try { gate = DevSettings.Skips(l) || l.Gate(); } catch { gate = false; }
            __result = !IronSpanLicenses.Owns(l) && gate;
            // The Career Manager names the license in requiredJobLicense when it refuses. Name what is really
            // missing: the vanilla license, else the story step (Keith, 2026-12-30: "Train Length 2" was shown
            // although he owned it; the chapter wasn't complete).
            try
            {
                if (__result || IronSpanLicenses.Owns(l) || l.Type == null) return;
                if (!IronSpanLicenses.Owns(l.ShownRequirement)) { l.Type.requiredJobLicense = l.ShownRequirement.ToV2(); return; }
                if (!Steps.TryGetValue(l.Id, out var step))
                {
                    step = ScriptableObject.CreateInstance<JobLicenseType_v2>();
                    step.name = l.Id + "_Step";
                    step.localizationKey = "ironspan/req_" + l.Id;
                    Steps[l.Id] = step;
                }
                Text.Set(step.localizationKey, Text.Sentence + (l.StoryStep ?? "Finish the previous Iron Span chapter first."));
                l.Type.requiredJobLicense = step;
            }
            catch (Exception e) { Log.Warn("Naming a license requirement: " + e.Message); }
        }

        private static readonly System.Collections.Generic.Dictionary<string, JobLicenseType_v2> Steps = new System.Collections.Generic.Dictionary<string, JobLicenseType_v2>();
    }

    /// <summary>Keeps Iron Span ids out of the user's cross-career unlock list.</summary>
    [HarmonyPatch(typeof(UnlockablesManager), nameof(UnlockablesManager.UnlockJobLicense))]
    internal static class UnlockPatch
    {
        private static bool Prefix(string licenseId, ref bool __result)
        {
            if (!IronSpanLicenses.IsOurs(licenseId)) return true;
            __result = false;
            return false;
        }
    }

    /// <summary>Names our booklets when the Career Manager prints them.</summary>
    [HarmonyPatch(typeof(BookletCreator_Licenses))]
    internal static class BookletPatch
    {
        [HarmonyPatch(nameof(BookletCreator_Licenses.CreateLicense), typeof(JobLicenseType_v2), typeof(Vector3), typeof(Quaternion), typeof(Transform), typeof(bool))]
        [HarmonyPostfix]
        private static void License(JobLicenseType_v2 license, Vector3 position, Quaternion rotation, Transform parent, bool dontAddToStorage, GameObject __result)
        {
            var l = IronSpanLicenses.ByType(license);
            if (l == null) return;
            IronSpanLicenses.DressBooklet(__result, l, false);
            if (dontAddToStorage || __result == null) return;
            // Buying the license starts its chapter just before this booklet prints: print the order with it.
            var pos = position + rotation * new Vector3(0f, 0.01f, 0.05f);
            if (l == IronSpanLicenses.Surveyor && SurveyOrder.Available)
            {
                SurveyOrder.Spawn(pos, rotation, parent, true);
                Notify.Show("A Survey Order printed with your Surveyor license. It lists where to take the Survey Caboose. Pick up both pages from the printer.", 10f);
            }
            else if (l == IronSpanLicenses.BlastingCertificate && WorkOrder.Available)
            {
                WorkOrder.Spawn(pos, rotation, parent, true);
                Notify.Show("A Work Order printed with your Blasting Certificate. It lists the Chapter 2 jobs and where to pick them up. Pick up both pages from the printer.", 10f);
            }
            else if (l == IronSpanLicenses.HotMetal && WorkOrder3.Available)
            {
                WorkOrder3.Spawn(pos, rotation, parent, true);
                Notify.Show("A Work Order printed with your Hot Metal license. It lists the Chapter 3 jobs and where to pick them up. Pick up both pages from the printer.", 10f);
            }
            else if (l == IronSpanLicenses.OversizeLoad && WorkOrder4.Available)
            {
                WorkOrder4.Spawn(pos, rotation, parent, true);
                Notify.Show("A Work Order printed with your Oversize Load license. It lists the Chapter 4 jobs and where to pick them up. Pick up both pages from the printer.", 10f);
            }
        }

        [HarmonyPatch(nameof(BookletCreator_Licenses.CreateLicenseInfo), typeof(JobLicenseType_v2), typeof(Vector3), typeof(Quaternion), typeof(Transform), typeof(bool))]
        [HarmonyPrefix]
        private static bool ReprintOrder(JobLicenseType_v2 license, Vector3 position, Quaternion rotation, Transform parent, bool dontAddToStorage, ref GameObject __result)
        {
            // "Print" on an owned license that carries an order prints just the order (Keith's call): the
            // license itself printed once, when it was bought.
            if (license == null || dontAddToStorage) return true;
            var pos = position + rotation * new Vector3(0f, 0.01f, 0.05f);
            if (license == IronSpanLicenses.Surveyor.Type && IronSpanLicenses.Owns(IronSpanLicenses.Surveyor) && SurveyOrder.Available)
            {
                __result = SurveyOrder.Spawn(pos, rotation, parent, true);
                return __result == null;
            }
            if (license == IronSpanLicenses.HeavyIndustry.Type && IronSpanLicenses.Owns(IronSpanLicenses.HeavyIndustry) && WorkOrder.Available)
            {
                __result = WorkOrder.Spawn(pos, rotation, parent, true);
                return __result == null;
            }
            if (license == IronSpanLicenses.HotMetal.Type && IronSpanLicenses.Owns(IronSpanLicenses.HotMetal) && WorkOrder3.Available)
            {
                __result = WorkOrder3.Spawn(pos, rotation, parent, true);
                return __result == null;
            }
            if (license == IronSpanLicenses.OversizeLoad.Type && IronSpanLicenses.Owns(IronSpanLicenses.OversizeLoad) && WorkOrder4.Available)
            {
                __result = WorkOrder4.Spawn(pos, rotation, parent, true);
                return __result == null;
            }
            return true;
        }

        [HarmonyPatch(nameof(BookletCreator_Licenses.CreateLicenseInfo), typeof(JobLicenseType_v2), typeof(Vector3), typeof(Quaternion), typeof(Transform), typeof(bool))]
        [HarmonyPostfix]
        private static void Info(JobLicenseType_v2 license, GameObject __result)
        {
            var l = IronSpanLicenses.ByType(license);
            if (l != null) IronSpanLicenses.DressBooklet(__result, l, true);
        }
    }

    /// <summary>Our booklet render prefabs aren't in Resources; hand them over by name.</summary>
    [HarmonyPatch(typeof(BookletCreator_StaticRenderBooklet), nameof(BookletCreator_StaticRenderBooklet.Render))]
    internal static class RenderPatch
    {
        private static bool Prefix(GameObject existingBooklet, string renderPrefabName, ref RenderedTexturesBase __result)
        {
            GameObject prefab = OrderPaper.ByRenderName(renderPrefabName)?.RenderPrefab;
            foreach (var l in IronSpanLicenses.All)
            {
                if (renderPrefabName == l.BookletRenderName) prefab = l.BookletRender;
                else if (renderPrefabName == l.InfoRenderName) prefab = l.InfoRender;
            }
            if (prefab == null) return true;

            var go = UnityEngine.Object.Instantiate(prefab, SingletonBehaviour<DV.RenderTextureSystem.RenderTextureSystem>.Instance.transform.position, Quaternion.identity);
            go.SetActive(true);
            var render = go.GetComponent<StaticTextureRenderBase>();
            var textures = existingBooklet.GetComponent<RenderedTexturesBase>();
            textures.RegisterTexturesGeneratedEvent(render);
            render.GenerateStaticPagesTextures();
            __result = textures;
            return false;
        }
    }

    /// <summary>Restores our booklets from the save (their prefabs aren't in Resources).</summary>
    [HarmonyPatch(typeof(StartingItemsController), "InstantiateItem")]
    internal static class StartingItemsPatch
    {
        private static readonly Vector3 SafetyPosition = new Vector3(0f, 5000f, 0f);
        private static readonly Vector3 SafetyOffset = new Vector3(0f, 1.5f, 0f);

        private static bool Prefix(StartingItemsController __instance, StorageItemData itemData, ref GameObject __result)
        {
            string name = itemData?.itemPrefabName;
            if (string.IsNullOrEmpty(name) || !IronSpanLicenses.IsOurs(name)) return true;
            var order = OrderPaper.ByPrefabName(name);
            if (order != null)
            {
                var c = Traverse.Create(__instance).Field("instantiatedItemCount");
                int k = c.GetValue<int>();
                c.SetValue(k + 1);
                __result = order.Spawn(SafetyPosition + SafetyOffset * k, Quaternion.identity, null, false);
                return false;
            }
            var l = IronSpanLicenses.ByPrefabName(name, out bool isInfo);
            if (l == null) return true;
            try
            {
                var count = Traverse.Create(__instance).Field("instantiatedItemCount");
                int n = count.GetValue<int>();
                count.SetValue(n + 1);
                var pos = SafetyPosition + SafetyOffset * n;
                __result = isInfo
                    ? BookletCreator_Licenses.CreateLicenseInfo(l.Type, pos, Quaternion.identity)
                    : BookletCreator_Licenses.CreateLicense(l.Type, pos, Quaternion.identity);
            }
            catch (Exception e)
            {
                Log.Warn($"Could not restore booklet '{name}': {e.Message}");
                __result = null;
            }
            return false;
        }
    }

    /// <summary>Makes our license flags known to code that lists or converts JobLicenses values.</summary>
    [HarmonyPatch(typeof(Enum), nameof(Enum.GetValues))]
    internal static class EnumValuesPatch
    {
        private static void Postfix(Type enumType, ref Array __result)
        {
            if (enumType != typeof(JobLicenses) || !IronSpanLicenses.Registered) return;
            var values = __result.Cast<JobLicenses>().ToList();
            var add = IronSpanLicenses.All.Select(l => l.Flag).Where(f => !values.Contains(f)).ToList();
            if (add.Count == 0) return;
            var result = Array.CreateInstance(typeof(JobLicenses), values.Count + add.Count);
            for (int i = 0; i < values.Count; i++) result.SetValue(values[i], i);
            for (int i = 0; i < add.Count; i++) result.SetValue(add[i], values.Count + i);
            __result = result;
        }
    }

    [HarmonyPatch(typeof(JobLicenseType_v2), nameof(JobLicenseType_v2.ToV2List))]
    internal static class ToV2ListPatch
    {
        private static void Postfix(JobLicenses flags, ref List<JobLicenseType_v2> __result)
        {
            if (!IronSpanLicenses.Registered) return;
            foreach (var l in IronSpanLicenses.All)
                if ((flags & l.Flag) != 0 && !__result.Contains(l.Type)) __result.Add(l.Type);
        }
    }
}
