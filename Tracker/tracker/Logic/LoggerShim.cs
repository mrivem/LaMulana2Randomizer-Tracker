using System;

namespace LaMulana2Randomizer.Utils
{
    /// <summary>Reemplaza al Logger upstream (usa MessageBox de WPF). Mismo API, a consola.</summary>
    public static class Logger
    {
        public static void Log(string message) => Console.Error.WriteLine("[rando] " + message);
        public static void Flush() { }
        public static void LogAndFlush(string message) => Log(message);
    }
}
