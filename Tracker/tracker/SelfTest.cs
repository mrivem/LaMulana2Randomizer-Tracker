using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LaMulana2Randomizer;
using LaMulana2RandomizerShared;
using LM2Tracker.Logic;
using Newtonsoft.Json.Linq;

namespace LM2Tracker
{
    /// <summary>
    /// Valida el replay del seed y la logica del tracker contra el spoiler log del generador.
    /// Exit 0 = todo ok. Cada chequeo imprime OK/FALLA con el detalle.
    /// </summary>
    public static class SelfTest
    {
        public static int Run(string randomizerDir, string dataDir)
        {
            int fails = 0;
            void Check(bool ok, string what, string detail = "")
            {
                Console.WriteLine($"{(ok ? "OK   " : "FALLA")} {what}{(detail.Length > 0 ? " -> " + detail : "")}");
                if (!ok) fails++;
            }

            var engine = TrackerEngine.Load(randomizerDir, out var warnings);
            Check(warnings.Count == 0, "replay sin diferencias con el seed", string.Join("; ", warnings));
            var R = engine.R;

            // 1. items por location vs spoiler
            var spoiler = JObject.Parse(File.ReadAllText(Path.Combine(randomizerDir, "Seed", "Spoilers.json")));
            var spoilerLocs = ((JObject)spoiler["Locations"]).Properties().ToDictionary(p => p.Name, p => (string)p.Value);
            var mismatch = new List<string>();
            foreach (var (name, item) in spoilerLocs)
            {
                var loc = R.GetLocations().FirstOrDefault(l => l.Name == name);
                if (loc?.Item == null || loc.Item.Name != item)
                    mismatch.Add($"{name}: spoiler={item} replay={loc?.Item?.Name ?? "-"}");
            }
            Check(mismatch.Count == 0, $"{spoilerLocs.Count} locations del spoiler con el mismo item", string.Join("; ", mismatch.Take(8)));
            Check((string)spoiler["Starting Area"] == R.StartingArea.Name, "area inicial", $"{spoiler["Starting Area"]} vs {R.StartingArea.Name}");
            Check((string)spoiler["Starting Weapon"] == R.StartingWeapon.Name, "arma inicial", $"{spoiler["Starting Weapon"]} vs {R.StartingWeapon.Name}");

            // 2. el seed se puede terminar con la logica reconstruida
            Check(PlayerState.CanBeatGame(R), "CanBeatGame con todo colocado");
            Check(PlayerState.AnkhSoftlockCheck(R), "AnkhSoftlockCheck");

            // 3. playthrough del generador esfera por esfera
            var checkIds = new HashSet<string>(engine.Checks.Select(c => c.Name));
            var progress = new Progress();
            var spheres = ((JObject)spoiler["Playthrough"]).Properties().OrderBy(p => int.Parse(p.Name)).ToList();
            var sphereFails = new List<string>();
            foreach (var sphere in spheres)
            {
                var states = engine.Evaluate(progress).ToDictionary(s => s.Name);
                foreach (var loc in ((JObject)sphere.Value).Properties().Select(p => p.Name).Where(checkIds.Contains))
                    if (states[loc].Status == CheckStatus.Blocked)
                        sphereFails.Add($"esfera {sphere.Name}: {loc} bloqueado");
                foreach (var loc in ((JObject)sphere.Value).Properties().Select(p => p.Name).Where(checkIds.Contains))
                    progress.Manual[states[loc].Id] = true;
            }
            Check(sphereFails.Count == 0, $"playthrough de {spheres.Count} esferas alcanzable en orden", string.Join("; ", sphereFails.Take(8)));

            // 4. con todos los checks revisados, ninguno queda bloqueado (AllAccessible lo garantiza)
            var all = new Progress();
            foreach (var c in engine.Checks) all.Manual[c.ID] = true;
            var free = new Progress();
            var start = engine.Evaluate(free);
            Check(start.Count(s => s.Status == CheckStatus.Reachable) > 0, "hay checks alcanzables al empezar",
                  $"{start.Count(s => s.Status == CheckStatus.Reachable)}/{start.Count} alcanzables");
            if (R.Settings.AllAccessible)
            {
                // todos los items menos el check evaluado: cada check debe ser alcanzable
                var blocked = new List<string>();
                foreach (var c in engine.Checks)
                {
                    all.Manual[c.ID] = false;
                    var st = engine.Evaluate(all).First(s => s.Id == c.ID);
                    if (st.Status == CheckStatus.Blocked) blocked.Add(c.Name);
                    all.Manual[c.ID] = true;
                }
                Check(blocked.Count == 0, "AllAccessible: cada check alcanzable con el resto de los items", string.Join(", ", blocked.Take(10)));
            }

            // 4b. tienda vista sin comprar -> Seen (con item visible); comprada -> Checked
            var shopSlot = engine.Checks.First(c => c.LocationType == LocationType.Shop && FlagTrackedItems.All.Contains(c.Item.ID)
                                                     && !new[] { ItemID.Whip1, ItemID.Whip2, ItemID.Whip3, ItemID.Shield1, ItemID.Shield2, ItemID.Shield3 }.Contains(c.Item.ID));
            var sp = new Progress();
            sp.ShopsSeen.Add(shopSlot.ID);
            var seenSt = engine.Evaluate(sp).First(s => s.Id == shopSlot.ID);
            sp.Obtained.Add(shopSlot.Item.ID);
            var boughtSt = engine.Evaluate(sp).First(s => s.Id == shopSlot.ID);
            Check(seenSt.Status == CheckStatus.Seen && seenSt.Item == shopSlot.Item.Name && boughtSt.Status == CheckStatus.Checked,
                  $"tienda: vista sin comprar = Seen, comprada = Checked ({shopSlot.Name})", $"vista={seenSt.Status} comprada={boughtSt.Status}");

            // 4c. explicacion de bloqueados al empezar: cada uno con items faltantes, y rapido
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var blockedStart = start.Where(s => s.Status == CheckStatus.Blocked).ToList();
            var whyFails = new List<string>();
            int maxNeeded = 0; string sample = null;
            foreach (var b in blockedStart)
            {
                var ex = engine.Explain(free, b.Id);
                if (ex.Unreachable || ex.Needed.Count == 0) whyFails.Add($"{b.Name}: unreachable={ex.Unreachable} needed={ex.Needed.Count}");
                if (ex.Needed.Count > maxNeeded) maxNeeded = ex.Needed.Count;
                sample ??= $"{b.Name} <- {string.Join(", ", ex.Needed.Select(n => n.count > 1 ? $"{n.item} x{n.count}" : n.item))} | regla: {ex.Rule} | arbol: {Flat(ex.Tree)}";
            }
            sw.Stop();
            Check(whyFails.Count == 0, $"explicacion de {blockedStart.Count} bloqueados al empezar",
                  $"{sw.ElapsedMilliseconds / Math.Max(1, blockedStart.Count)} ms/check, max {maxNeeded} items; ej: {sample}; " + string.Join("; ", whyFails.Take(5)));

            // 5. cobertura de posiciones: cada check del engine tiene celda en data/locations.json
            var locs = JArray.Parse(File.ReadAllText(Path.Combine(dataDir, "locations.json")));
            var placed = new HashSet<string>(locs.Where(l => l["cell"] != null).Select(l => (string)l["id"]));
            var noPos = engine.Checks.Where(c => !placed.Contains(c.ID.ToString())).Select(c => c.Name).ToList();
            Check(noPos.Count == 0, $"{engine.Checks.Count} checks con posicion en el mapa", string.Join(", ", noPos));

            static string Flat(TrackerEngine.RuleNode n) => n == null ? "-" : n.Op == "leaf" ? (n.Ok ? "+" : "!") + n.Text
                : "(" + string.Join(n.Op == "and" ? " Y " : " O ", n.Items.Select(Flat)) + ")";
            Console.WriteLine(fails == 0 ? "\nselftest OK" : $"\nselftest: {fails} fallas");
            return fails == 0 ? 0 : 1;
        }
    }
}
