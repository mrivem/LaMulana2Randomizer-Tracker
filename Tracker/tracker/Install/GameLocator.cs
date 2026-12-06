using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace LM2Tracker.Install
{
    /// <summary>
    /// Ubica la carpeta de La-Mulana 2 (la que tiene LaMulana2.exe), en este orden:
    ///   1. variable de entorno LM2_GAME
    ///   2. una carpeta padre del exe (instalacion normal: Game/LaMulana2Randomizer/Tracker/LM2Tracker.exe)
    ///   3. las bibliotecas de Steam (registro + steamapps/libraryfolders.vdf)
    /// </summary>
    public static class GameLocator
    {
        public const string GameExe = "LaMulana2.exe";
        public const string SteamFolder = "La-Mulana 2";

        public static bool IsGameDir(string dir) => !string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, GameExe));

        public static string Find(out string how)
        {
            string env = Environment.GetEnvironmentVariable("LM2_GAME");
            if (IsGameDir(env)) { how = "from LM2_GAME / --game"; return Path.GetFullPath(env); }

            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
                if (IsGameDir(d.FullName)) { how = "found next to the tracker"; return d.FullName; }

            foreach (string lib in SteamLibraries())
            {
                string dir = Path.Combine(lib, "steamapps", "common", SteamFolder);
                if (IsGameDir(dir)) { how = "found in the Steam library"; return dir; }
            }
            how = null;
            return null;
        }

        private static IEnumerable<string> SteamLibraries()
        {
            var roots = new List<string>();
            if (OperatingSystem.IsWindows())
            {
                foreach (var (hive, key, value) in new[]
                {
                    (Microsoft.Win32.Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath"),
                    (Microsoft.Win32.Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"),
                    (Microsoft.Win32.Registry.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath"),
                })
                {
                    try
                    {
                        using var k = hive.OpenSubKey(key);
                        if (k?.GetValue(value) is string p && Directory.Exists(p)) roots.Add(p.Replace('/', '\\'));
                    }
                    catch (Exception) { /* sin permiso o sin Steam */ }
                }
            }
            roots.Add(@"C:\Program Files (x86)\Steam");
            var libs = new List<string>();
            foreach (string root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                libs.Add(root);
                string vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
                if (!File.Exists(vdf)) continue;
                foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                    libs.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
            }
            return libs.Distinct(StringComparer.OrdinalIgnoreCase);
        }
    }
}
