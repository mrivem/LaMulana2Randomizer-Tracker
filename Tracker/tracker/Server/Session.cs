using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LaMulana2Randomizer;
using LaMulana2RandomizerShared;
using LM2Tracker.Logic;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;

namespace LM2Tracker.Server
{
    /// <summary>
    /// Estado vivo del tracker: engine del seed actual + progreso + posicion del jugador.
    /// Todo cambio pasa por el lock y termina en Changed (lo escuchan los WebSocket).
    /// </summary>
    public sealed class Session
    {
        private readonly object gate = new object();
        private readonly string randomizerDir, cacheDir;
        private readonly StaticData data;
        private TrackerEngine engine;
        private Progress progress = new Progress();
        private DateTime seedStamp;
        private List<string> warnings = new List<string>();
        private string loadError;

        public bool GameConnected { get; private set; }
        public bool InGame { get; private set; }
        public JObject Pos { get; private set; }

        /// <summary>(tipo, payload) -> "state" (todo) o "pos" (solo la posicion)</summary>
        public event Action<string> Changed;

        private static readonly JsonSerializerSettings Json = new JsonSerializerSettings
        {
            Converters = { new StringEnumConverter() },
            Formatting = Formatting.Indented,
        };

        private readonly bool captureEnabled;

        public Session(string randomizerDir, string dataDir, string cacheDir)
        {
            this.randomizerDir = randomizerDir;
            this.cacheDir = cacheDir;
            // las capturas crudas solo existen con el capturador de desarrollo (tools/maps/capture.py)
            captureEnabled = Directory.Exists(Path.Combine(dataDir, "..", "maps", "captures"));
            data = new StaticData(dataDir);
            Directory.CreateDirectory(cacheDir);
            Reload();
        }

        private string SeedPath => Path.Combine(randomizerDir, "Seed", "seed.lm2r");
        private string ProgressPath => engine == null ? null : Path.Combine(cacheDir, $"progress-{engine.Seed.Hash}.json");

        private void Reload()
        {
            lock (gate)
            {
                try
                {
                    seedStamp = File.GetLastWriteTimeUtc(SeedPath);
                    engine = TrackerEngine.Load(randomizerDir, out warnings);
                    progress = File.Exists(ProgressPath)
                        ? JsonConvert.DeserializeObject<Progress>(File.ReadAllText(ProgressPath), Json) ?? new Progress()
                        : new Progress();
                    loadError = null;
                    Console.WriteLine($"seed {engine.Seed.Hash}: {engine.Checks.Count} checks, starts in {engine.R.StartingArea.Name}" +
                                      (warnings.Count > 0 ? $", {warnings.Count} replay warnings" : ""));
                }
                catch (Exception ex)
                {
                    engine = null;
                    loadError = ex.Message;
                    Console.Error.WriteLine("could not load the seed: " + ex);
                }
            }
        }

        /// <summary>Recarga si se genero un seed nuevo (el randomizer reescribe seed.lm2r).</summary>
        public Task WatchSeed(CancellationToken ct) => Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try { await Task.Delay(3000, ct); } catch (OperationCanceledException) { break; }
                DateTime stamp;
                try { stamp = File.GetLastWriteTimeUtc(SeedPath); } catch (Exception) { continue; }
                if (stamp != seedStamp)
                {
                    await Task.Delay(500, ct); // el randomizer escribe en varias pasadas
                    Reload();
                    Changed?.Invoke("state");
                }
            }
        }, ct);

        private void Save()
        {
            if (ProgressPath == null) return;
            string tmp = ProgressPath + ".tmp";
            File.WriteAllText(tmp, JsonConvert.SerializeObject(progress, Json));
            File.Move(tmp, ProgressPath, true);
        }

        private (int, int, int)? Here() =>
            Pos == null ? null : ((int)Pos["field"], (int)Pos["vx"], (int)Pos["vy"]);

        // ---- mensajes del juego

        public void OnConnection(bool connected)
        {
            GameConnected = connected;
            if (!connected) InGame = false;
            Changed?.Invoke("state");
        }

        public void OnGameMessage(JObject msg)
        {
            string t = (string)msg["t"];
            string changed = null;
            lock (gate)
            {
                switch (t)
                {
                    case "menu":
                        InGame = false;
                        changed = "state";
                        break;
                    case "pos":
                        bool wasIn = InGame;
                        InGame = true;
                        Pos = msg;
                        changed = wasIn ? "pos" : "state";
                        break;
                    case "items":
                        if (engine == null) break;
                        var ids = new HashSet<ItemID>(msg["ids"].Select(i => (ItemID)(int)i));
                        if (!ids.SetEquals(progress.Obtained))
                        {
                            progress.Obtained = ids;
                            engine.UpdateProgressive(progress, Here(), data.Cell);
                            Save();
                            changed = "state";
                        }
                        break;
                    case "shop":
                        if (engine == null) break;
                        var cell = ((int)msg["field"], (int)msg["vx"], (int)msg["vy"]);
                        int before = progress.ShopsSeen.Count;
                        foreach (var c in engine.Checks.Where(c => c.LocationType == LocationType.Shop && data.Cell(c.ID) == cell))
                            progress.ShopsSeen.Add(c.ID);
                        if (progress.ShopsSeen.Count != before)
                        {
                            Save();
                            changed = "state";
                        }
                        break;
                }
            }
            if (changed != null) Changed?.Invoke(changed);
        }

        // ---- acciones de la UI

        public void Toggle(LocationID id)
        {
            lock (gate)
            {
                if (engine == null) return;
                var current = engine.Evaluate(progress).FirstOrDefault(c => c.Id == id);
                if (current == null) return;
                // si el estado actual viene del juego, el toggle lo fuerza a no-revisado y viceversa;
                // un segundo toggle sobre una marca manual la borra (vuelve a lo que diga el juego)
                if (progress.Manual.ContainsKey(id))
                    progress.Manual.Remove(id);
                else
                    progress.Manual[id] = current.Status != CheckStatus.Checked;
                Save();
            }
            Changed?.Invoke("state");
        }

        public void ResetProgress()
        {
            lock (gate)
            {
                progress = new Progress();
                Save();
            }
            Changed?.Invoke("state");
        }

        // ---- explicacion de un check (que falta para desbloquearlo)

        private string whyKey;
        private readonly Dictionary<LocationID, string> whyCache = new Dictionary<LocationID, string>();

        public string WhyJson(LocationID id)
        {
            lock (gate)
            {
                if (engine == null) return null;
                string key = engine.Seed.Hash + JsonConvert.SerializeObject(progress);
                if (key != whyKey) { whyCache.Clear(); whyKey = key; }
                if (whyCache.TryGetValue(id, out string hit)) return hit;
                var ex = engine.Explain(progress, id);
                if (ex == null) return null;
                string json = new JObject
                {
                    ["id"] = id.ToString(),
                    ["status"] = ex.Status,
                    ["area"] = ex.Area,
                    ["rule"] = ex.Rule,
                    ["unreachable"] = ex.Unreachable,
                    ["needed"] = new JArray(ex.Needed.Select(n => new JObject { ["item"] = n.item, ["count"] = n.count })),
                    ["tree"] = ex.Tree == null ? null : JToken.FromObject(ex.Tree, JsonSerializer.Create(new JsonSerializerSettings
                    {
                        NullValueHandling = NullValueHandling.Ignore,
                        ContractResolver = new Newtonsoft.Json.Serialization.CamelCasePropertyNamesContractResolver(),
                    })),
                }.ToString(Formatting.None);
                whyCache[id] = json;
                return json;
            }
        }

        // ---- snapshots para la UI

        public string PosJson()
        {
            lock (gate)
                return new JObject { ["t"] = "pos", ["pos"] = Pos }.ToString(Formatting.None);
        }

        public string StateJson()
        {
            lock (gate)
            {
                var o = new JObject
                {
                    ["t"] = "state",
                    ["game"] = new JObject { ["connected"] = GameConnected, ["inGame"] = InGame },
                    ["pos"] = Pos,
                    ["capture"] = captureEnabled,
                };
                if (engine == null)
                {
                    o["error"] = loadError ?? "no seed found";
                    return o.ToString(Formatting.None);
                }
                var states = engine.Evaluate(progress);
                o["seed"] = new JObject
                {
                    ["hash"] = engine.Seed.Hash,
                    ["startArea"] = engine.R.StartingArea.Name,
                    ["startWeapon"] = engine.R.StartingWeapon.Name,
                    ["warnings"] = new JArray(warnings),
                };
                o["checks"] = new JArray(states.Select(s => new JObject
                {
                    ["id"] = s.Id.ToString(),
                    ["name"] = s.Name,
                    ["type"] = s.Type.ToString(),
                    ["area"] = s.Area.ToString(),
                    ["status"] = s.Status.ToString().ToLowerInvariant(),
                    ["reason"] = s.Reason,
                    ["item"] = s.Item,
                    ["manual"] = progress.Manual.ContainsKey(s.Id),
                }));
                return o.ToString(Formatting.None);
            }
        }
    }
}
