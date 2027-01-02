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
        public Chapter2State Chapter2 = new Chapter2State();
        public Chapter3State Chapter3 = new Chapter3State();
        public Chapter4State Chapter4 = new Chapter4State();

        /// <summary>Jobs Iron Span created. They're kept out of the vanilla job list and recreated on load.</summary>
        public List<ModJobRecord> ModJobs = new List<ModJobRecord>();
    }

    /// <summary>Chapter 2, Breaking Ground.</summary>
    public class Chapter2State
    {
        public bool Started;
        public bool Complete;
        /// <summary>The demolition charges were delivered and the slide blasted.</summary>
        public bool Blasted;
        /// <summary>Task ids delivered (charges, machinery).</summary>
        public List<string> TasksDone = new List<string>();
        /// <summary>Tonnes delivered to the Steel Mill since the chute was cleared.</summary>
        public float OreTonnes;
        public float CoalTonnes;
    }

    /// <summary>Chapter 3, Fire in the Furnace.</summary>
    public class Chapter3State
    {
        public bool Started;
        public bool Complete;
        /// <summary>Task ids delivered (brick).</summary>
        public List<string> TasksDone = new List<string>();
        /// <summary>Tonnes delivered to the Steel Mill since the furnace was relined.</summary>
        public float OxygenTonnes;
        public float ScrapTonnes;
        /// <summary>Torpedo runs delivered (round 2).</summary>
        public int RunsDone;
        public float SlabTonnes;
        public float BilletTonnes;
        /// <summary>The kept shuttle set of hoppers (car GUIDs).</summary>
        public List<string> ShuttleCars = new List<string>();
        /// <summary>The current run: 0 empty, 1 hot (poured, cooling), 2 poured off in time, 3 cooled (failed).</summary>
        public int RunPhase;
        /// <summary>Seconds of cooling left while the run is hot.</summary>
        public float CoolingLeft;
        /// <summary>Spills on the current run (each takes 10% off its pay).</summary>
        public int Spills;

        /// <summary>Which spur layout the shuttle set was placed for (2 = the spur lengthened by one hopper).</summary>
        public int ShuttleLayout;
    }

    /// <summary>Chapter 4, The Girder Line.</summary>
    public class Chapter4State
    {
        public bool Started;
        public bool Complete;
        /// <summary>Task ids delivered (crane parts).</summary>
        public List<string> TasksDone = new List<string>();
        /// <summary>Tonnes delivered to the Machine Factory since the crane parts arrived.</summary>
        public float ArgonTonnes;
        public float AcetyleneTonnes;
        public float ToolsTonnes;
        /// <summary>Girder loads delivered to the Goods Factory (round 2).</summary>
        public int GirderLoadsDone;
        /// <summary>The girder set's car GUIDs: the caboose first, then the six flatcars.</summary>
        public List<string> SetCars = new List<string>();
        /// <summary>0 empty, 1 loaded with girders.</summary>
        public int GirderPhase;
        /// <summary>Seconds the loaded set has run over the oversize limit on this load.</summary>
        public float OverSeconds;
        /// <summary>2 = the 12-car plan (Keith, 2027-01-01): SetCars holds only the six crane flatcars, the caboose waits on the
        /// girder loop, and loaded flatcars parked there are in StagedCars. Older saves are reset to this once.</summary>
        public int GirderLayout;
        public string CabooseGuid;
        public List<string> StagedCars = new List<string>();
        /// <summary>3 = the train build job (Keith, 2027-01-01): SetCars holds all twelve flatcars (six at the crane, six
        /// on MF D3 with the caboose) until the build job is handed in; then they move to StagedCars for the haul.</summary>
        public bool BuildSpawned;
        public bool BuildNoticeShown;
        public bool FirstSetParked;
        /// <summary>Train build orders handed in (Keith, 2027-01-02: order A from D3P, order B from D5P).</summary>
        public List<string> BuildsHandedIn = new List<string>();
    }

    /// <summary>One Iron Span job: which task it serves and the job chain exactly as vanilla would save it.</summary>
    public class ModJobRecord
    {
        public string TaskId;
        public string JobId;
        /// <summary>Vanilla JobChainSaveData as JSON (vanilla's serializer settings), taken out of the vanilla job list.</summary>
        public string ChainJson;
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
