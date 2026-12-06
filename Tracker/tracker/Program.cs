using System;
using System.IO;
using System.Linq;
using LM2Tracker.Install;

namespace LM2Tracker
{
    public static class Program
    {
        public static string GameDir;
        public static string RandomizerDir => Path.Combine(GameDir, "LaMulana2Randomizer");
        public static string RepoDir = FindRepo();

        /// <summary>Carpeta con data/ y web/: al lado del exe (paquete) o subiendo desde bin/ (desarrollo).</summary>
        private static string FindRepo()
        {
            var d = new DirectoryInfo(AppContext.BaseDirectory);
            while (d != null && !File.Exists(Path.Combine(d.FullName, "data", "locations.json")))
                d = d.Parent;
            return d?.FullName ?? Directory.GetCurrentDirectory();
        }

        private const string Usage =
            "LM2 Tracker\n" +
            "  LM2Tracker                 install the mod if needed, then start the tracker and open the browser\n" +
            "  LM2Tracker serve [--open]  start the tracker\n" +
            "  LM2Tracker install         patch the game with the randomizer mod + tracker bridge\n" +
            "  LM2Tracker uninstall       restore the game files as they were before installing\n" +
            "  LM2Tracker status          show what is installed\n" +
            "Options: --game <folder> (La-Mulana 2 folder, if it is not found automatically)";

        public static int Main(string[] args)
        {
            string cmd = args.Length > 0 && !args[0].StartsWith("--") ? args[0] : "auto";
            bool interactive = cmd == "auto";
            int exitWith = IntArg(args, "--exit-with");
            if (exitWith > 0)
                RedirectToLog(); // lanzado oculto desde el juego: la consola no se ve

            try
            {
                string gameArg = StrArg(args, "--game");
                if (gameArg != null) Environment.SetEnvironmentVariable("LM2_GAME", gameArg);
                GameDir = GameLocator.Find(out string how);
                if (GameDir == null && cmd != "help")
                    return Fail("La-Mulana 2 was not found. Put the LaMulana2Randomizer folder inside the game folder " +
                                "(next to LaMulana2.exe), or run with --game \"<game folder>\".", interactive);

                var installer = new Installer(GameDir, Installer.FindMonomod(AppContext.BaseDirectory));
                switch (cmd)
                {
                    case "auto":
                        Console.WriteLine($"Game: {GameDir} ({how})");
                        if (WebHostAlreadyRunning()) return 0;
                        if (!installer.IsUpToDate(out string detail))
                        {
                            Console.WriteLine("Mod: " + detail + ". Installing...");
                            installer.Install();
                        }
                        return Server.WebHost.Run(RepoDir, RandomizerDir, true).GetAwaiter().GetResult();
                    case "serve":
                        if (WebHostAlreadyRunning()) return 0;
                        return Server.WebHost.Run(RepoDir, RandomizerDir, args.Contains("--open"), exitWith).GetAwaiter().GetResult();
                    case "install":
                        installer.Install();
                        return 0;
                    case "uninstall":
                        installer.Uninstall();
                        return 0;
                    case "status":
                        installer.IsUpToDate(out string st);
                        Console.WriteLine($"Game:       {GameDir} ({how})");
                        Console.WriteLine($"Randomizer: {(Directory.Exists(RandomizerDir) ? RandomizerDir : "not found")}");
                        Console.WriteLine($"Mod:        {st}");
                        Console.WriteLine($"Package:    {installer.MonomodDir ?? "Monomod/ not found"}");
                        return 0;
                    case "selftest":
                        return SelfTest.Run(RandomizerDir, Path.Combine(RepoDir, "data"));
                    default:
                        Console.WriteLine(Usage);
                        return cmd == "help" ? 0 : 2;
                }
            }
            catch (Exception ex)
            {
                return Fail(ex.Message, interactive);
            }
        }

        /// <summary>Otra instancia ya sirve la UI: solo abrir el navegador.</summary>
        private static bool WebHostAlreadyRunning()
        {
            if (!Server.WebHost.AlreadyRunning()) return false;
            Console.WriteLine("The tracker is already running: opening the browser.");
            Server.WebHost.OpenBrowser();
            return true;
        }

        private static int Fail(string message, bool waitKey)
        {
            Console.Error.WriteLine();
            Console.Error.WriteLine("ERROR: " + message);
            if (waitKey && !Console.IsInputRedirected)
            {
                Console.Error.WriteLine("Press any key to close.");
                Console.ReadKey(true);
            }
            return 1;
        }

        private static void RedirectToLog()
        {
            try
            {
                string dir = Path.Combine(RepoDir, "data");
                Directory.CreateDirectory(dir);
                var w = new StreamWriter(Path.Combine(dir, "tracker.log"), append: false) { AutoFlush = true };
                Console.SetOut(w);
                Console.SetError(w);
            }
            catch (Exception) { /* sin log: sigue igual */ }
        }

        private static string StrArg(string[] args, string name)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        private static int IntArg(string[] args, string name) => int.TryParse(StrArg(args, name), out int v) ? v : 0;
    }
}
