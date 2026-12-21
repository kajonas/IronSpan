using System;
using UnityModManagerNet;

namespace IronSpan.Core
{
    /// <summary>Writes to the UMM log (Mods tab and DerailValley_Data/Managed/UnityModManager/Log.txt).</summary>
    internal static class Log
    {
        private static UnityModManager.ModEntry.ModLogger _logger;

        public static void Init(UnityModManager.ModEntry.ModLogger logger) => _logger = logger;

        public static void Info(string message) => _logger?.Log(message);

        public static void Warn(string message) => _logger?.Warning(message);

        public static void Error(string message, Exception e = null)
        {
            _logger?.Error(message);
            if (e != null) _logger?.LogException(e);
        }
    }
}
