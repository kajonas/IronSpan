using System;
using UnityModManagerNet;

namespace IronSpan.Core
{
    /// <summary>Writes to the UMM log (Mods tab and DerailValley_Data/Managed/UnityModManager/Log.txt).</summary>
    internal static class Log
    {
        private static UnityModManager.ModEntry.ModLogger _logger;

        private static string _file;

        /// <summary>Also keeps a copy of Iron Span's own log lines in Mods/IronSpan/ironspan_log.txt (started fresh each game start).</summary>
        public static void Init(UnityModManager.ModEntry.ModLogger logger, string modPath = null)
        {
            _logger = logger;
            if (modPath == null) return;
            try { _file = System.IO.Path.Combine(modPath, "ironspan_log.txt"); System.IO.File.WriteAllText(_file, $"Iron Span log started {DateTime.Now:yyyy-MM-dd HH:mm:ss}\n"); }
            catch { _file = null; }
        }

        private static void ToFile(string level, string message)
        {
            if (_file == null) return;
            try
            {
                if (new System.IO.FileInfo(_file).Length > 4_000_000) return;
                System.IO.File.AppendAllText(_file, $"{DateTime.Now:HH:mm:ss} {level} {message}\n");
            }
            catch { }
        }

        public static void Info(string message) { _logger?.Log(message); ToFile("INFO", message); }

        public static void Warn(string message) { _logger?.Warning(message); ToFile("WARN", message); }

        public static void Error(string message, Exception e = null)
        {
            _logger?.Error(message); ToFile("ERROR", message);
            if (e != null) { _logger?.LogException(e); ToFile("ERROR", e.ToString()); }
        }
    }
}
