using System;
using System.Collections.Generic;
using System.Linq;
using DV;
using DV.Booklets.Rendered;
using DV.RenderTextureSystem.BookletRender;
using DV.ThingTypes;
using DV.ThingTypes.TransitionHelpers;
using DV.Utils;
using IronSpan.Core;
using UnityEngine;

namespace IronSpan.Licenses
{
    /// <summary>One Iron Span license: data, plus the runtime objects built for it.</summary>
    internal sealed class IronSpanLicense
    {
        public string Id;
        public JobLicenses Flag;
        public string TextKey;           // "ironspan/license_x" (+ "_desc", "_item", "_info")
        public float Price;
        public Color Color;
        public JobLicenses IconFrom;     // vanilla license whose icon we borrow for now
        public JobLicenses ShownRequirement; // vanilla license named when the Career Manager refuses
        public Func<bool> Gate;          // extra condition (chapter progress, vanilla licenses owned)
        public string StoryStep;         // what the Career Manager names when only the story step is missing

        public JobLicenseType_v2 Type;
        public string BookletPrefabName => Id + "_License";
        public string InfoPrefabName => Id + "_LicenseInfo";
        public GameObject BookletRender;
        public GameObject InfoRender;
        public string BookletRenderName => Id + "_LicenseRender";
        public string InfoRenderName => Id + "_LicenseInfoRender";
    }

    /// <summary>
    /// Iron Span's licenses, registered as real job licenses so the vanilla Career Manager sells them
    /// and prints their booklets. Ownership is kept out of the vanilla save by the Save Guard (stored
    /// under the "ironSpan" key and re-granted on load), so removing the mod leaves no license behind.
    ///
    /// Booklet and render prefab cloning follows Passenger Jobs (katycat5e/DVPassengerJobs, MIT).
    /// </summary>
    internal static class IronSpanLicenses
    {
        public const string IdPrefix = "IronSpan_";

        public static readonly IronSpanLicense Surveyor = new IronSpanLicense
        {
            Id = IdPrefix + "Surveyor",
            StoryStep = "every vanilla license",
            Flag = (JobLicenses)(1 << 20),
            TextKey = "ironspan/license_surveyor",
            Price = 50_000f,
            Color = new Color(0.55f, 0.42f, 0.25f),
            IconFrom = JobLicenses.FreightHaul,
            ShownRequirement = JobLicenses.Military3,
            Gate = () => OwnsAllVanillaLicenses(),
        };

        public static readonly IronSpanLicense HeavyIndustry = new IronSpanLicense
        {
            Id = IdPrefix + "HeavyIndustry",
            StoryStep = "Chapter 1 (The Survey) completed, and the Surveyor license",
            Flag = (JobLicenses)(1 << 21),
            TextKey = "ironspan/license_heavy",
            Price = 200_000f,
            Color = new Color(0.45f, 0.45f, 0.5f),
            IconFrom = JobLicenses.TrainLength2,
            ShownRequirement = JobLicenses.Hazmat1,
            Gate = () => Story.Chapter1.IsComplete && Owns(Surveyor) && Owns(JobLicenses.Hazmat1),
        };

        public static readonly IronSpanLicense BlastingCertificate = new IronSpanLicense
        {
            Id = IdPrefix + "BlastingCertificate",
            StoryStep = "Chapter 1 (The Survey) completed, and the Surveyor license",
            Flag = (JobLicenses)(1 << 22),
            TextKey = "ironspan/license_blasting",
            Price = 150_000f,
            Color = new Color(0.75f, 0.3f, 0.2f),
            IconFrom = JobLicenses.Hazmat2,
            ShownRequirement = JobLicenses.Hazmat2,
            Gate = () => Story.Chapter1.IsComplete && Owns(Surveyor) && Owns(JobLicenses.Hazmat2),
        };

        public static readonly IronSpanLicense HotMetal = new IronSpanLicense
        {
            Id = IdPrefix + "HotMetal",
            StoryStep = "Chapter 2 (Breaking Ground) completed, and the Heavy Industry license",
            Flag = (JobLicenses)(1 << 23),
            TextKey = "ironspan/license_hotmetal",
            Price = 200_000f,
            Color = new Color(0.9f, 0.45f, 0.15f),
            IconFrom = JobLicenses.Hazmat3,
            ShownRequirement = JobLicenses.Hazmat1,
            Gate = () => Story.Chapter2.IsComplete && Owns(HeavyIndustry),
        };

        public static readonly IronSpanLicense OversizeLoad = new IronSpanLicense
        {
            Id = IdPrefix + "OversizeLoad",
            StoryStep = "Chapter 3 (Fire in the Furnace) completed, and the Hot Metal license",
            Flag = (JobLicenses)(1 << 24),
            TextKey = "ironspan/license_oversize",
            Price = 250_000f,
            Color = new Color(0.9f, 0.75f, 0.2f),
            IconFrom = JobLicenses.TrainLength2,
            ShownRequirement = JobLicenses.TrainLength2,
            Gate = () => Story.Chapter3.IsComplete && Owns(HotMetal) && Owns(JobLicenses.TrainLength2),
        };

        public static readonly IronSpanLicense LogisticsCoordinator = new IronSpanLicense
        {
            Id = IdPrefix + "LogisticsCoordinator",
            StoryStep = "Chapter 3 (Fire in the Furnace) completed, and the Hot Metal license",
            Flag = (JobLicenses)(1 << 25),
            TextKey = "ironspan/license_logistics",
            Price = 250_000f,
            Color = new Color(0.33f, 0.59f, 0.84f),
            IconFrom = JobLicenses.LogisticalHaul,
            ShownRequirement = JobLicenses.LogisticalHaul,
            Gate = () => Story.Chapter3.IsComplete && Owns(HotMetal) && Owns(JobLicenses.LogisticalHaul),
        };

        public static readonly IronSpanLicense[] All = { Surveyor, HeavyIndustry, BlastingCertificate, HotMetal, OversizeLoad, LogisticsCoordinator };

        // Vanilla job license flags as shipped (other mods may add more to the enum at runtime).
        private static readonly JobLicenses[] VanillaJobLicenses =
        {
            JobLicenses.Hazmat1, JobLicenses.Hazmat2, JobLicenses.Hazmat3,
            JobLicenses.Military1, JobLicenses.Military2, JobLicenses.Military3,
            JobLicenses.FreightHaul, JobLicenses.Shunting, JobLicenses.LogisticalHaul,
            JobLicenses.TrainLength1, JobLicenses.TrainLength2, JobLicenses.Fragile,
        };

        public static bool Registered { get; private set; }

        public static bool IsOurs(string id) => id != null && id.StartsWith(IdPrefix);
        public static IronSpanLicense ById(string id) => All.FirstOrDefault(l => l.Id == id);
        public static IronSpanLicense ByType(JobLicenseType_v2 t) => t == null ? null : All.FirstOrDefault(l => l.Type == t);
        public static IronSpanLicense ByPrefabName(string name, out bool isInfo)
        {
            isInfo = false;
            foreach (var l in All)
            {
                if (name == l.BookletPrefabName) return l;
                if (name == l.InfoPrefabName) { isInfo = true; return l; }
            }
            return null;
        }

        /// <summary>Creates the license types and adds them to the game's license list. Call once at mod load.</summary>
        public static bool Register()
        {
            if (Registered) return true;
            try
            {
                var template = JobLicenses.Hazmat1.ToV2();
                foreach (var l in All)
                {
                    var t = ScriptableObject.CreateInstance<JobLicenseType_v2>();
                    t.id = t.name = l.Id;
                    t.v1 = l.Flag;
                    t.localizationKey = l.TextKey;
                    t.localizationKeysDescription = new[] { l.TextKey + "_desc" };
                    t.color = l.Color;
                    t.price = l.Price;
                    t.icon = LoadIcon(l.Id.Substring(IdPrefix.Length)) ?? l.IconFrom.ToV2().icon;
                    t.insuranceFeeQuotaIncrease = 0f;
                    t.bonusTimeDecreasePercentage = 0f;
                    t.requiredJobLicense = l.ShownRequirement.ToV2();
                    l.Type = t;
                    BuildPrefabs(l, template);
                    Globals.G.Types.jobLicenses.Add(t);
                }
                SurveyOrder.Build();
                WorkOrder.Build();
                WorkOrder3.Build();
                Registered = true;
                Log.Info($"Registered {All.Length} Iron Span licenses: {string.Join(", ", All.Select(l => l.Id))}");
                return true;
            }
            catch (Exception e)
            {
                Log.Error("Registering Iron Span licenses failed.", e);
                return false;
            }
        }

        /// <summary>Our own license icon, embedded in the DLL (Assets/Icons/&lt;name&gt;.png); null if missing.</summary>
        private static Sprite LoadIcon(string name)
        {
            try
            {
                using (var stream = typeof(IronSpanLicenses).Assembly.GetManifestResourceStream($"IronSpan.Icons.{name}.png"))
                {
                    if (stream == null) return null;
                    var bytes = new byte[stream.Length];
                    stream.Read(bytes, 0, bytes.Length);
                    var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    if (!ImageConversion.LoadImage(tex, bytes)) return null;
                    tex.name = "IronSpan_Icon_" + name;
                    UnityEngine.Object.DontDestroyOnLoad(tex);
                    return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
                }
            }
            catch (Exception e) { Log.Warn($"Icon {name} not loaded: {e.Message}"); return null; }
        }

        private static void BuildPrefabs(IronSpanLicense l, JobLicenseType_v2 template)
        {
            l.Type.licensePrefab = MockPrefab(template.licensePrefab, l.BookletPrefabName);
            var book = l.Type.licensePrefab.GetComponent<RuntimeRenderedStaticTextureBooklet>();
            l.BookletRender = MockPrefab(Resources.Load<GameObject>(book.renderPrefabName), l.BookletRenderName);
            book.renderPrefabName = l.BookletRenderName;
            l.BookletRender.GetComponent<StaticLicenseBookletRender>().jobLicense = l.Type;

            l.Type.licenseInfoPrefab = MockPrefab(template.licenseInfoPrefab, l.InfoPrefabName);
            var info = l.Type.licenseInfoPrefab.GetComponent<RuntimeRenderedStaticTextureBooklet>();
            l.InfoRender = MockPrefab(Resources.Load<GameObject>(info.renderPrefabName), l.InfoRenderName);
            info.renderPrefabName = l.InfoRenderName;
            l.InfoRender.GetComponent<StaticLicenseBookletRender>().jobLicense = l.Type;
        }

        /// <summary>An inactive, persistent copy of a prefab to use as our own prefab.</summary>
        internal static GameObject MockPrefab(GameObject source, string name)
        {
            bool wasActive = source.activeSelf;
            source.SetActive(false);
            var copy = UnityEngine.Object.Instantiate(source);
            source.SetActive(wasActive);
            UnityEngine.Object.DontDestroyOnLoad(copy);
            copy.name = name;
            return copy;
        }

        /// <summary>Names a freshly created license booklet so it's saved, shown and restored as ours.</summary>
        public static void DressBooklet(GameObject booklet, IronSpanLicense l, bool isInfo)
        {
            if (booklet == null || OrderPaper.ByPrefabName(booklet.name) != null) return;
            string prefab = isInfo ? l.InfoPrefabName : l.BookletPrefabName;
            booklet.name = prefab;
            var spec = booklet.GetComponent<InventoryItemSpec>();
            if (spec != null)
            {
                spec.localizationKeyName = l.TextKey + (isInfo ? "_info" : "_item");
                HarmonyLib.AccessTools.Field(typeof(InventoryItemSpec), "itemPrefabName")?.SetValue(spec, prefab);
            }
            // Our prefabs are kept inactive, so each copy starts hidden until switched on.
            booklet.SetActive(true);
        }

        // ---------------- ownership ----------------

        private static LicenseManager Manager => SingletonBehaviour<LicenseManager>.Instance;

        public static bool Owns(IronSpanLicense l) => l?.Type != null && Manager != null && Manager.IsJobLicenseAcquired(l.Type);
        public static bool Owns(JobLicenses vanilla) => Manager != null && Manager.IsJobLicenseAcquired(vanilla.ToV2());

        public static bool OwnsAllVanillaLicenses()
        {
            var m = Manager;
            if (m == null) return false;
            if (VanillaJobLicenses.Any(f => !m.IsJobLicenseAcquired(f.ToV2()))) return false;
            return Globals.G.Types.generalLicenses.All(g => m.IsGeneralLicenseAcquired(g));
        }

        public static List<string> OwnedIds() => All.Where(Owns).Select(l => l.Id).ToList();

        /// <summary>Re-grants licenses saved under the Iron Span key (vanilla's own list never holds them).</summary>
        public static void Regrant(IEnumerable<string> ids)
        {
            if (ids == null || Manager == null) return;
            foreach (var id in ids)
            {
                var l = ById(id);
                if (l == null) { Log.Warn($"Saved Iron Span license '{id}' is unknown; skipped."); continue; }
                if (!Owns(l)) Manager.AcquireJobLicense(l.Type);
            }
        }

        /// <summary>Removes every Iron Span license from the player (used by Prepare for removal).</summary>
        public static List<string> RevokeAll()
        {
            var owned = All.Where(Owns).ToList();
            if (owned.Count > 0) Manager.RemoveJobLicense(owned.Select(l => l.Type));
            // Booklets are left alone: without Iron Span the game skips their unknown prefab on load.
            return owned.Select(l => l.Id).ToList();
        }

        /// <summary>Takes Iron Span ids out of the vanilla license list in a save being written.</summary>
        public static int StripFromVanillaSave(SaveGameData data)
        {
            var ids = data.GetStringArray("Licenses_Jobs");
            if (ids == null) return 0;
            var kept = ids.Where(id => !IsOurs(id)).ToArray();
            if (kept.Length != ids.Length) data.SetStringArray("Licenses_Jobs", kept);
            return ids.Length - kept.Length;
        }
    }

    /// <summary>Development switches (not saved).</summary>
    internal static class DevSettings
    {
        /// <summary>Licenses that may be bought without their requirements (story progress, vanilla licenses).</summary>
        public static readonly HashSet<string> SkipRequirements = new HashSet<string>();
        public static bool Skips(IronSpanLicense l) => SkipRequirements.Contains(l.Id);
    }
}
