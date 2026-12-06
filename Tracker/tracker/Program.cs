using System;
using System.IO;

namespace LM2Tracker
{
    public static class Program
    {
        public static string GameDir = Environment.GetEnvironmentVariable("LM2_GAME") ?? @"D:\Steam\steamapps\common\La-Mulana 2";
        public static string RandomizerDir => Path.Combine(GameDir, "LaMulana2Randomizer");
        public static string RepoDir = FindRepo();

        private static string FindRepo()
        {
            var d = new DirectoryInfo(AppContext.BaseDirectory);
            while (d != null && !File.Exists(Path.Combine(d.FullName, "data", "locations.json")))
                d = d.Parent;
            return d?.FullName ?? Directory.GetCurrentDirectory();
        }

        public static int Main(string[] args)
        {
            string cmd = args.Length > 0 ? args[0] : "serve";
            switch (cmd)
            {
                case "selftest": return SelfTest.Run(RandomizerDir, Path.Combine(RepoDir, "data"));
                case "serve": return Server.WebHost.Run(RepoDir, RandomizerDir, Array.IndexOf(args, "--open") >= 0).GetAwaiter().GetResult();
                default:
                    Console.Error.WriteLine("uso: LM2Tracker [serve [--open]|selftest]");
                    return 2;
            }
        }
    }
}
