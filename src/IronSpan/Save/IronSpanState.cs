using System;
using System.Collections.Generic;

namespace IronSpan.Save
{
    /// <summary>
    /// Everything Iron Span remembers about one career save. Serialized as JSON under a
    /// single mod-owned key in the vanilla save. Vanilla never reads this key.
    /// Add fields freely; bump <see cref="CurrentSchema"/> and migrate in SaveGuard when a change isn't additive.
    /// </summary>
    [Serializable]
    public class IronSpanState
    {
        public const int CurrentSchema = 1;

        public int SchemaVersion = CurrentSchema;
        public string CreatedUtc = DateTime.UtcNow.ToString("u");

        // Spike bookkeeping: proves the key round-trips through save and load.
        public int LoadCount;
        public int SaveCount;
        public int TestCounter;

        // Campaign progress (filled in by later milestones).
        public List<string> Licenses = new List<string>();
        public int Chapter;

        // Vanilla cars carrying Iron Span cargo. Their vanilla save entry is written as empty.
        public List<ModCargoRecord> ModCargo = new List<ModCargoRecord>();

        public Chapter1State Chapter1 = new Chapter1State();
    }

    /// <summary>Chapter 1, The Survey.</summary>
    public class Chapter1State
    {
        public bool Started;
        public bool Complete;
        /// <summary>Car GUID of the vanilla caboose playing the Survey Caboose role.</summary>
        public string SurveyCabooseGuid;
        /// <summary>The caboose's car number and the City West track it was delivered to, for the license booklet.</summary>
        public string SurveyCabooseNumber;
        public string SurveyCabooseTrack;
        /// <summary>Site ids with a recorded reading.</summary>
        public List<string> Readings = new List<string>();
    }
}
