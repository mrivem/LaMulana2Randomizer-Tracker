using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using Newtonsoft.Json;

namespace LM2Tracker.Install
{
    /// <summary>
    /// Instala el mod (randomizer + TrackerBridge) en el juego: lo mismo que los pasos manuales del README
    /// del randomizer (copiar Monomod/ a Managed/, pasar Assembly-CSharp.dll por MonoMod.exe, renombrar),
    /// pero partiendo SIEMPRE del Assembly-CSharp vanilla y con respaldo para desinstalar.
    ///
    /// El vanilla se reconoce por contenido (tiene L2Base.L2System y ningun tipo LM2RandomiserMod), no por
    /// nombre de archivo: se busca en Managed/Assembly-CSharp.dll, Managed/Original/, los .backup que sugiere
    /// el README original y nuestro propio respaldo. Si no aparece, Steam > Verificar archivos lo repone.
    ///
    /// Respaldo en Managed/LM2Tracker-backup/:
    ///   vanilla/Assembly-CSharp.dll   el original limpio (para reinstalar o actualizar)
    ///   previous/                     los archivos que habia ANTES de la primera instalacion + manifest
    /// </summary>
    public sealed class Installer
    {
        public const string BackupDirName = "LM2Tracker-backup";
        private const string Asm = "Assembly-CSharp.dll";
        private const string PatchDll = "Assembly-CSharp.mm.dll";

        public string GameDir { get; }
        public string Managed => Path.Combine(GameDir, "LaMulana2_Data", "Managed");
        public string BackupDir => Path.Combine(Managed, BackupDirName);
        public string MonomodDir { get; }

        private readonly Action<string> log;

        public Installer(string gameDir, string monomodDir, Action<string> log = null)
        {
            GameDir = gameDir;
            MonomodDir = monomodDir;
            this.log = log ?? Console.WriteLine;
        }

        /// <summary>Monomod/ del paquete: al lado del Tracker/ (instalado) o el build del repo (desarrollo).</summary>
        public static string FindMonomod(string trackerDir)
        {
            var candidates = new List<string> { Path.Combine(trackerDir, "..", "Monomod") };
            for (var d = new DirectoryInfo(trackerDir); d != null; d = d.Parent)
                candidates.Add(Path.Combine(d.FullName, "LaMulana2Randomizer", "bin", "Release", "Monomod"));
            return candidates.Select(Path.GetFullPath).FirstOrDefault(c => File.Exists(Path.Combine(c, PatchDll)) && File.Exists(Path.Combine(c, "MonoMod.exe")));
        }

        // ------------------------------------------------------------------ inspeccion

        public enum AsmKind { Missing, Vanilla, Randomizer, RandomizerWithTracker, Unknown }

        public static AsmKind Inspect(string path)
        {
            if (!File.Exists(path)) return AsmKind.Missing;
            try
            {
                using var fs = File.OpenRead(path);
                using var pe = new PEReader(fs);
                var md = pe.GetMetadataReader();
                bool game = false, mod = false, bridge = false;
                foreach (var h in md.TypeDefinitions)
                {
                    var t = md.GetTypeDefinition(h);
                    string ns = md.GetString(t.Namespace), name = md.GetString(t.Name);
                    if (ns == "L2Base" && name == "L2System") game = true;
                    if (ns == "LM2RandomiserMod") { mod = true; if (name == "TrackerBridge") bridge = true; }
                }
                if (!game) return AsmKind.Unknown;
                return bridge ? AsmKind.RandomizerWithTracker : mod ? AsmKind.Randomizer : AsmKind.Vanilla;
            }
            catch (Exception)
            {
                return AsmKind.Unknown;
            }
        }

        public static string Sha256(string path)
        {
            using var s = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(s));
        }

        /// <summary>Instalado y con el mismo parche que trae este paquete.</summary>
        public bool IsUpToDate(out string detail)
        {
            var kind = Inspect(Path.Combine(Managed, Asm));
            if (kind != AsmKind.RandomizerWithTracker) { detail = $"not installed (game has: {kind})"; return false; }
            string installed = Path.Combine(Managed, PatchDll);
            if (MonomodDir == null) { detail = "installed (no Monomod/ folder to compare versions)"; return true; }
            if (!File.Exists(installed) || Sha256(installed) != Sha256(Path.Combine(MonomodDir, PatchDll)))
            {
                detail = "installed, but a different version of the mod";
                return false;
            }
            detail = "installed and up to date";
            return true;
        }

        public static bool GameRunning() => Process.GetProcessesByName("LaMulana2").Length > 0;

        // ------------------------------------------------------------------ instalar

        public void Install()
        {
            if (MonomodDir == null) throw new InvalidOperationException("Monomod/ folder not found (it should be at LaMulana2Randomizer/Monomod).");
            if (GameRunning()) throw new InvalidOperationException("La-Mulana 2 is running: close it and try again.");
            if (!Directory.Exists(Managed)) throw new InvalidOperationException("Folder not found: " + Managed);

            string vanilla = EnsureVanillaBackup();
            SnapshotPrevious();

            string stage = Path.Combine(Path.GetTempPath(), "lm2tracker-install-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            try
            {
                foreach (string f in Directory.GetFiles(Managed, "*.dll"))
                    File.Copy(f, Path.Combine(stage, Path.GetFileName(f)), true);
                foreach (string f in Directory.GetFiles(MonomodDir))
                    File.Copy(f, Path.Combine(stage, Path.GetFileName(f)), true);
                File.Copy(vanilla, Path.Combine(stage, Asm), true);

                log("Patching the game with MonoMod...");
                var psi = new ProcessStartInfo(Path.Combine(stage, "MonoMod.exe"), Asm)
                {
                    WorkingDirectory = stage, UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true,
                };
                using (var p = Process.Start(psi))
                {
                    string output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                    p.WaitForExit();
                    string patched = Path.Combine(stage, "MONOMODDED_" + Asm);
                    if (p.ExitCode != 0 || !File.Exists(patched))
                        throw new InvalidOperationException("MonoMod failed (exit " + p.ExitCode + "):\n" + Tail(output));
                    if (Inspect(patched) != AsmKind.RandomizerWithTracker)
                        throw new InvalidOperationException("The patched DLL does not contain the expected mod; nothing was installed.");
                    File.Copy(patched, Path.Combine(stage, Asm), true);
                }

                // mismo set que el README del randomizer: todo Monomod/ a Managed/, mas el DLL parcheado
                foreach (string f in Directory.GetFiles(MonomodDir))
                    File.Copy(f, Path.Combine(Managed, Path.GetFileName(f)), true);
                File.Copy(Path.Combine(stage, Asm), Path.Combine(Managed, Asm), true);
                log("Mod installed in " + Managed);
            }
            finally
            {
                try { Directory.Delete(stage, true); } catch (Exception) { }
            }
        }

        private string EnsureVanillaBackup()
        {
            string dest = Path.Combine(BackupDir, "vanilla", Asm);
            if (Inspect(dest) == AsmKind.Vanilla) return dest;
            var candidates = new[]
            {
                Path.Combine(Managed, Asm),
                Path.Combine(Managed, "Original", Asm),
                Path.Combine(Managed, Asm + ".backup"),
                Path.Combine(Managed, "Assembly-CSharp.ddl.backup"), // asi lo escribe el README original
                Path.Combine(Managed, "lm2tracker-backup", "official", Asm),
            };
            string found = candidates.FirstOrDefault(c => Inspect(c) == AsmKind.Vanilla);
            if (found == null)
                throw new InvalidOperationException(
                    "Could not find the original Assembly-CSharp.dll of the game.\n" +
                    "In Steam: right click La-Mulana 2 > Properties > Installed Files > Verify integrity of game files,\n" +
                    "then run the installation again.");
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            File.Copy(found, dest, true);
            log("Backed up the original game DLL from " + found);
            return dest;
        }

        private sealed class Manifest
        {
            public DateTime Date;
            public List<string> Existed = new List<string>();
            public List<string> Created = new List<string>();
        }

        /// <summary>Foto de lo que habia antes de la PRIMERA instalacion (las siguientes no la pisan).</summary>
        private void SnapshotPrevious()
        {
            string dir = Path.Combine(BackupDir, "previous");
            if (File.Exists(Path.Combine(dir, "manifest.json"))) return;
            Directory.CreateDirectory(dir);
            var m = new Manifest { Date = DateTime.Now };
            foreach (string name in Directory.GetFiles(MonomodDir).Select(Path.GetFileName).Append(Asm).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string src = Path.Combine(Managed, name);
                if (File.Exists(src)) { File.Copy(src, Path.Combine(dir, name), true); m.Existed.Add(name); }
                else m.Created.Add(name);
            }
            File.WriteAllText(Path.Combine(dir, "manifest.json"), JsonConvert.SerializeObject(m, Formatting.Indented));
        }

        // ------------------------------------------------------------------ desinstalar

        /// <summary>Deja Managed/ como estaba antes de la primera instalacion (vanilla o el randomizer original).</summary>
        public void Uninstall()
        {
            if (GameRunning()) throw new InvalidOperationException("La-Mulana 2 is running: close it and try again.");
            string dir = Path.Combine(BackupDir, "previous");
            string manifestPath = Path.Combine(dir, "manifest.json");
            if (!File.Exists(manifestPath)) throw new InvalidOperationException("No installation backup found in " + BackupDir);
            var m = JsonConvert.DeserializeObject<Manifest>(File.ReadAllText(manifestPath));
            foreach (string name in m.Existed)
                File.Copy(Path.Combine(dir, name), Path.Combine(Managed, name), true);
            foreach (string name in m.Created)
            {
                string f = Path.Combine(Managed, name);
                if (File.Exists(f)) File.Delete(f);
            }
            Directory.Delete(BackupDir, true);
            log("Uninstalled: the game is back to how it was before installing (" + Inspect(Path.Combine(Managed, Asm)) + ").");
        }

        private static string Tail(string s) => s.Length > 2000 ? s.Substring(s.Length - 2000) : s;
    }
}
