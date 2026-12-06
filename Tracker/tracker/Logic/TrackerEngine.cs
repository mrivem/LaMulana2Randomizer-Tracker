using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LaMulana2Randomizer;
using LaMulana2RandomizerShared;
using Newtonsoft.Json;

namespace LM2Tracker.Logic
{
    /// <summary>Seen = tienda abierta con ese slot a la vista, pero el item no esta en el inventario</summary>
    public enum CheckStatus { Blocked, Reachable, Seen, Checked }

    /// <summary>Lo que el tracker sabe de la partida, mas alla de la logica. Se persiste por seed.</summary>
    public sealed class Progress
    {
        /// <summary>ItemIDs que el mod reporta con flag > 0 (snapshot completo, no acumulativo)</summary>
        public HashSet<ItemID> Obtained = new HashSet<ItemID>();
        /// <summary>slots de tienda vistos (la tienda se abrio)</summary>
        public HashSet<LocationID> ShopsSeen = new HashSet<LocationID>();
        /// <summary>a que location se atribuyo cada progresivo encontrado (latigo/escudo)</summary>
        public List<LocationID> ProgressiveAssigned = new List<LocationID>();
        /// <summary>marcas a mano desde la UI: true = revisado, false = forzar no revisado</summary>
        public Dictionary<LocationID, bool> Manual = new Dictionary<LocationID, bool>();
    }

    public sealed class CheckState
    {
        public LocationID Id;
        public string Name;
        public LocationType Type;
        public AreaID Area;
        public CheckStatus Status;
        public string Reason; // por que quedo revisado: game | shop | manual | progressive
        public string Item;   // item del seed en ese check; solo se revela si ya se vio (Checked o Seen)
    }

    public sealed class TrackerEngine
    {
        private static readonly ItemID[][] ProgressiveGroups =
        {
            new[] { ItemID.Whip1, ItemID.Whip2, ItemID.Whip3 },
            new[] { ItemID.Shield1, ItemID.Shield2, ItemID.Shield3 },
        };
        private static readonly HashSet<LocationType> CheckTypes = new HashSet<LocationType>
            { LocationType.Chest, LocationType.FreeStanding, LocationType.Shop, LocationType.Dialogue, LocationType.Mural };

        public Randomiser R { get; }
        public SeedFile Seed { get; }
        public IReadOnlyList<Location> Checks { get; }
        private readonly List<Location> events;
        private readonly HashSet<ItemID> flagTracked; // items que el mod puede reportar (tienen flag)

        public TrackerEngine(Randomiser r, SeedFile seed, IEnumerable<ItemID> flagTrackedItems)
        {
            R = r;
            Seed = seed;
            flagTracked = new HashSet<ItemID>(flagTrackedItems);
            Checks = r.GetLocations()
                .Where(l => l.Item != null && l.ID != LocationID.None && l.ID < LocationID.Ratatoskr1 && CheckTypes.Contains(l.LocationType))
                .OrderBy(l => l.ID).ToList();
            var checkSet = new HashSet<Location>(Checks);
            events = r.GetLocations().Where(l => l.Item != null && !checkSet.Contains(l)).ToList();
        }

        public static TrackerEngine Load(string randomizerDir, out List<string> warnings)
        {
            // settings: los del spoiler (foto exacta al generar); Settings.json cambia si se toca la UI
            // del randomizer sin generar, asi que es solo el respaldo
            Settings settings = null;
            string spoiler = Path.Combine(randomizerDir, "Seed", "Spoilers.json");
            if (File.Exists(spoiler))
                settings = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(spoiler))["Settings"]?.ToObject<Settings>();
            settings ??= JsonConvert.DeserializeObject<Settings>(File.ReadAllText(Path.Combine(randomizerDir, "Settings.json")));
            var seed = SeedFile.Load(Path.Combine(randomizerDir, "Seed", "seed.lm2r"));
            var r = Randomiser.FromSeed(settings, seed, Path.Combine(randomizerDir, "Data"));
            warnings = r.ReplayWarnings;
            return new TrackerEngine(r, seed, FlagTrackedItems.All);
        }

        private static IEnumerable<ItemID> GroupOf(ItemID id) => ProgressiveGroups.FirstOrDefault(g => g.Contains(id)) ?? Array.Empty<ItemID>();

        /// <summary>
        /// Atribuye progresivos nuevos a una location: la del grupo en la celda actual del jugador,
        /// si no la del campo actual, si no la primera libre. posLookup(loc) -> (field, k, j) o null.
        /// </summary>
        public void UpdateProgressive(Progress p, (int field, int k, int j)? here, Func<LocationID, (int field, int k, int j)?> posLookup)
        {
            var starting = new HashSet<ItemID>(R.StartingItems.Select(i => i.ID)) { R.StartingWeapon.ID };
            foreach (var group in ProgressiveGroups)
            {
                int found = group.Count(id => p.Obtained.Contains(id)) - group.Count(starting.Contains);
                var holders = Checks.Where(l => group.Contains(l.Item.ID)).Select(l => l.ID).ToList();
                var assigned = p.ProgressiveAssigned.Where(holders.Contains).ToList();
                while (assigned.Count < found)
                {
                    var free = holders.Except(assigned).ToList();
                    if (free.Count == 0) break;
                    LocationID pick = free.FirstOrDefault(l => here.HasValue && posLookup(l) is var q && q.HasValue && q.Value == here.Value);
                    if (pick == LocationID.None)
                        pick = free.FirstOrDefault(l => here.HasValue && posLookup(l) is var q && q.HasValue && q.Value.field == here.Value.field);
                    if (pick == LocationID.None)
                        pick = free[0];
                    assigned.Add(pick);
                    p.ProgressiveAssigned.Add(pick);
                }
            }
        }

        public List<CheckState> Evaluate(Progress p)
        {
            var (isChecked, seenOnly) = Classify(p);
            var state = BuildState(Checks.Where(l => isChecked.ContainsKey(l.ID)).Select(l => l.Item));
            var result = new List<CheckState>(Checks.Count);
            foreach (Location l in Checks)
            {
                var cs = new CheckState { Id = l.ID, Name = l.Name, Type = l.LocationType, Area = l.ParentAreaID };
                if (isChecked.TryGetValue(l.ID, out string why))
                {
                    cs.Status = CheckStatus.Checked;
                    cs.Reason = why;
                    cs.Item = l.Item.Name;
                }
                else if (seenOnly.Contains(l.ID))
                {
                    cs.Status = CheckStatus.Seen;
                    cs.Item = l.Item.Name;
                }
                else
                {
                    cs.Status = l.CanReach(state) ? CheckStatus.Reachable : CheckStatus.Blocked;
                }
                result.Add(cs);
            }
            return result;
        }

        /// <summary>Que revisado/visto tiene cada check segun el progreso (antes de la logica).</summary>
        private (Dictionary<LocationID, string> isChecked, HashSet<LocationID> seenOnly) Classify(Progress p)
        {
            var isChecked = new Dictionary<LocationID, string>();
            var seenOnly = new HashSet<LocationID>(); // tienda vista, item sin comprar
            foreach (Location l in Checks)
            {
                string why = null;
                bool progressive = GroupOf(l.Item.ID).Any();
                if (p.Manual.TryGetValue(l.ID, out bool manual))
                    why = manual ? "manual" : null;
                else if (l.LocationType == LocationType.Shop)
                {
                    // comprado: el flag del item (o el progresivo atribuido a este slot). Si el item no
                    // tiene flag no hay forma de saberlo: abrir la tienda basta, como antes.
                    bool canTell = progressive || flagTracked.Contains(l.Item.ID);
                    bool bought = progressive ? p.ProgressiveAssigned.Contains(l.ID) : canTell && p.Obtained.Contains(l.Item.ID);
                    if (bought)
                        why = progressive ? "progressive" : "shop";
                    else if (p.ShopsSeen.Contains(l.ID))
                    {
                        if (canTell) seenOnly.Add(l.ID);
                        else why = "shop";
                    }
                }
                else if (progressive)
                    why = p.ProgressiveAssigned.Contains(l.ID) ? "progressive" : null;
                else if (p.Obtained.Contains(l.Item.ID))
                    why = "game";
                if (why != null)
                    isChecked[l.ID] = why;
            }
            return (isChecked, seenOnly);
        }

        /// <summary>Estado del jugador con esos items (lo visto sin comprar no cuenta) + los eventos alcanzables.</summary>
        private PlayerState BuildState(IEnumerable<Item> items)
        {
            var state = new PlayerState(R);
            foreach (Item item in items)
                state.CollectItem(item);

            // eventos (guardianes, minibosses, puzzles, hadas...): hechos si son alcanzables
            var done = new HashSet<Location>();
            bool progress;
            do
            {
                progress = false;
                foreach (Location e in events)
                {
                    if (done.Contains(e) || !e.CanReach(state)) continue;
                    state.CollectItem(e.Item);
                    done.Add(e);
                    progress = true;
                }
                state.RemoveFalseCheckedAreasAndEntrances();
            } while (progress);
            return state;
        }

        private static readonly System.Reflection.FieldInfo LogicStringField =
            typeof(Location).GetField("logicString", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        /// <summary>Que falta para un check: regla propia, area y un conjunto minimo de items.</summary>
        public sealed class Explanation
        {
            public string Status;          // blocked | reachable | seen | checked
            public string Area;            // area de la logica donde esta el check
            public string Rule;            // regla del randomizer para el check en si (sin la del area)
            public List<(string item, int count)> Needed = new List<(string, int)>();
            public bool Unreachable;       // ni con todos los items (marca manual rara, o seed sin AllAccessible)
            public RuleNode Tree;          // area + regla, simplificada, con cada condicion evaluada contra tu estado
        }

        /// <summary>Regla legible: op = and | or | leaf. Ok = se cumple con el estado actual.</summary>
        public sealed class RuleNode
        {
            public string Op;
            public string Text;
            public bool Ok;
            public List<RuleNode> Items;
        }

        private static readonly System.Reflection.FieldInfo LogicTreeField =
            typeof(Location).GetField("logicTree", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        private static string Describe(LaMulana2Randomizer.LogicParsing.Logic l)
        {
            string v = l.value;
            switch (l.logicType)
            {
                case LaMulana2Randomizer.LogicParsing.LogicType.Has: return v;
                case LaMulana2Randomizer.LogicParsing.LogicType.CanUse: return $"be able to use {v}";
                case LaMulana2Randomizer.LogicParsing.LogicType.CanReach: return $"reach {v}";
                case LaMulana2Randomizer.LogicParsing.LogicType.CanChant: return $"chant {v}";
                case LaMulana2Randomizer.LogicParsing.LogicType.CanWarp: return "warp (Holy Grail)";
                case LaMulana2Randomizer.LogicParsing.LogicType.CanSpinCorridor: return "spin the corridor";
                case LaMulana2Randomizer.LogicParsing.LogicType.CanStopTime: return "stop time";
                case LaMulana2Randomizer.LogicParsing.LogicType.CanSealCorridor: return "seal the corridor";
                case LaMulana2Randomizer.LogicParsing.LogicType.MeleeAttack: return "melee attack";
                case LaMulana2Randomizer.LogicParsing.LogicType.HorizontalAttack: return "horizontal attack";
                case LaMulana2Randomizer.LogicParsing.LogicType.IsDead: return $"defeat {v}";
                case LaMulana2Randomizer.LogicParsing.LogicType.CanKill: return $"be able to kill {v}";
                case LaMulana2Randomizer.LogicParsing.LogicType.OrbCount: return $"{v} Sacred Orbs";
                case LaMulana2Randomizer.LogicParsing.LogicType.GuardianKills: return $"{v} guardians defeated";
                case LaMulana2Randomizer.LogicParsing.LogicType.PuzzleFinished: return $"solve {v}";
                case LaMulana2Randomizer.LogicParsing.LogicType.AnkhCount: return $"{v} Ankh Jewels";
                case LaMulana2Randomizer.LogicParsing.LogicType.Dissonance: return $"{v} dissonances";
                case LaMulana2Randomizer.LogicParsing.LogicType.SkullCount: return $"{v} Crystal Skulls";
                default: return v == null ? l.logicType.ToString() : $"{l.logicType}({v})";
            }
        }

        /// <summary>
        /// Convierte el arbol del randomizer: settings/glitches/start son constantes y se podan
        /// (and con falso = falso, or con verdadero = verdadero); and/or anidados se aplanan.
        /// Devuelve null si el nodo es la constante verdadera, y un leaf "imposible" si es falsa.
        /// </summary>
        private static RuleNode Convert(LaMulana2Randomizer.LogicParsing.BinaryNode n, PlayerState st, out bool? constant)
        {
            constant = null;
            if (n is LaMulana2Randomizer.LogicParsing.LogicNode leaf)
            {
                var t = leaf.logic.logicType;
                if (t == LaMulana2Randomizer.LogicParsing.LogicType.Setting || t == LaMulana2Randomizer.LogicParsing.LogicType.Glitch
                    || t == LaMulana2Randomizer.LogicParsing.LogicType.Start || t == LaMulana2Randomizer.LogicParsing.LogicType.True
                    || t == LaMulana2Randomizer.LogicParsing.LogicType.False)
                {
                    constant = leaf.Evaluate(st);
                    return null;
                }
                return new RuleNode { Op = "leaf", Text = Describe(leaf.logic), Ok = leaf.Evaluate(st) };
            }
            bool isAnd = n is LaMulana2Randomizer.LogicParsing.AndNode;
            var kids = new List<RuleNode>();
            foreach (var child in new[] { n.left, n.right })
            {
                var c = Convert(child, st, out bool? k);
                if (k.HasValue)
                {
                    if (isAnd && !k.Value) { constant = false; return null; }
                    if (!isAnd && k.Value) { constant = true; return null; }
                    continue; // neutro: and con verdadero, or con falso
                }
                if (c.Op == (isAnd ? "and" : "or")) kids.AddRange(c.Items);
                else kids.Add(c);
            }
            if (kids.Count == 0) { constant = isAnd; return null; }
            if (kids.Count == 1) return kids[0];
            return new RuleNode { Op = isAnd ? "and" : "or", Items = kids, Ok = isAnd ? kids.All(k => k.Ok) : kids.Any(k => k.Ok) };
        }

        /// <summary>
        /// Items que faltan para alcanzar el check. Parte del inventario actual + todos los items
        /// requeridos que aun no tienes, y saca de a uno los que sobran (eliminacion hacia atras): el
        /// resultado es minimo en el sentido de que ninguno sobra. Saca primero los que estan en checks
        /// bloqueados, asi quedan preferentemente los que ya estan a tu alcance.
        /// </summary>
        public Explanation Explain(Progress p, LocationID id)
        {
            Location target = Checks.FirstOrDefault(l => l.ID == id);
            if (target == null) return null;
            var (isChecked, seenOnly) = Classify(p);
            var have = Checks.Where(l => isChecked.ContainsKey(l.ID)).Select(l => l.Item).ToList();
            var now = BuildState(have);
            var ex = new Explanation
            {
                Area = R.GetArea(target.ParentAreaID)?.Name ?? target.ParentAreaID.ToString(),
                Rule = LogicStringField?.GetValue(target) as string,
            };
            bool reach = target.CanReach(now);
            var areaLeaf = new RuleNode { Op = "leaf", Text = $"reach {ex.Area}", Ok = now.CanReach(target.ParentAreaID) };
            var rule = LogicTreeField?.GetValue(target) is LaMulana2Randomizer.LogicParsing.BinaryNode tree ? Convert(tree, now, out bool? konst) : null;
            ex.Tree = rule == null ? areaLeaf
                : new RuleNode { Op = "and", Items = rule.Op == "and" ? new[] { areaLeaf }.Concat(rule.Items).ToList() : new List<RuleNode> { areaLeaf, rule } };
            ex.Tree.Ok = ex.Tree.Op == "leaf" ? ex.Tree.Ok : ex.Tree.Items.All(k => k.Ok);
            ex.Status = isChecked.ContainsKey(id) ? "checked" : seenOnly.Contains(id) ? "seen" : reach ? "reachable" : "blocked";
            if (ex.Status != "blocked") return ex;

            // candidatos: items requeridos de checks no revisados (incluye lo visto sin comprar)
            var pending = Checks.Where(l => !isChecked.ContainsKey(l.ID) && l.Item.IsRequired).ToList();
            var reachableNow = new HashSet<LocationID>(pending.Where(l => seenOnly.Contains(l.ID) || l.CanReach(now)).Select(l => l.ID));
            var keep = pending.OrderBy(l => reachableNow.Contains(l.ID) ? 1 : 0).ToList();
            if (!target.CanReach(BuildState(have.Concat(keep.Select(l => l.Item)))))
            {
                ex.Unreachable = true;
                return ex;
            }
            for (int i = 0; i < keep.Count;)
            {
                var without = keep.Where((_, k) => k != i).Select(l => l.Item);
                if (target.CanReach(BuildState(have.Concat(without))))
                    keep.RemoveAt(i);
                else
                    i++;
            }
            ex.Needed = keep.GroupBy(l => l.Item.Name).Select(g => (g.Key, g.Count())).OrderBy(x => x.Key).ToList();
            return ex;
        }
    }
}
