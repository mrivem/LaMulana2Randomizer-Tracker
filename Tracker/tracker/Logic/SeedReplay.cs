using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LaMulana2RandomizerShared;
using LM2Tracker.Logic;
using Newtonsoft.Json;

namespace LaMulana2Randomizer
{
    /// <summary>
    /// Reconstruye el Randomiser de una partida ya generada, repitiendo el flujo de
    /// MainViewModel (Setup -> PlaceEntrances -> FixAnkhLogic -> FixFDCLogic -> PlaceItems)
    /// pero reemplazando cada decision aleatoria por lo que dice seed.lm2r. Lo deterministico
    /// (tiendas/mantras/research originales, Nibiru, FDC, Ankh) se llama tal cual al upstream.
    ///
    /// Las diferencias con el seed se juntan en ReplayWarnings en vez de tirar excepcion: el
    /// tracker igual sirve aunque algun detalle no calce, y el self-test las muestra.
    /// </summary>
    public partial class Randomiser
    {
        public readonly List<string> ReplayWarnings = new List<string>();

        public static Randomiser FromSeed(Settings settings, SeedFile seed, string dataDir)
        {
            var r = new Randomiser(settings, 0);
            r.ReplaySetup(seed, dataDir);
            r.ReplayEntrances(seed);
            r.FixAnkhLogic();
            r.FixFDCLogic();
            r.ReplayItems(seed, dataDir);
            return r;
        }

        private static T LoadJson<T>(string path)
        {
            using var sr = File.OpenText(path);
            return (T)new JsonSerializer().Deserialize(sr, typeof(T));
        }

        // == Setup(), sin RandomiseCurses / ChooseStartingArea / ChooseStartingWeapon / ChooseEchidnaType
        private void ReplaySetup(SeedFile seed, string dataDir)
        {
            Items = new ItemPool(LoadJson<List<Item>>(Path.Combine(dataDir, "Items.json")));
            worldData = LoadJson<List<JsonArea>>(Path.Combine(dataDir, "World.json"));

            foreach (JsonArea areaData in worldData)
            {
                Area area = new Area(areaData);
                foreach (JsonLocation locationData in areaData.Locations)
                {
                    Location location = new Location(locationData, area.ID);
                    if (Settings.HardBosses && (location.LocationType == LocationType.Guardian ||
                                                location.LocationType == LocationType.Miniboss))
                        location.UseHardLogic();
                    location.BuildLogicTree();
                    locations.Add(location.ID, location);
                    area.Locations.Add(location);
                }
                areas.Add(area.ID, area);
            }

            // RandomiseCurses: los cofres malditos vienen del seed
            foreach (LocationID id in seed.Cursed)
            {
                Location location = GetLocation(id);
                location.AppendLogicString("and Has(Mulana Talisman)");
                CursedLocations.Add(location);
            }

            // ChooseStartingArea: area del seed + tienda inicial si no es la aldea
            StartingArea = GetArea(seed.StartingArea);
            if (StartingArea.ID != AreaID.VoD)
            {
                for (int i = 1; i <= 3; i++)
                {
                    var id = (LocationID)((int)LocationID.StartingShop1 + i - 1);
                    var location = new Location($"Starting Shop {i}", id, LocationType.Shop, "True", StartingArea.ID);
                    location.BuildLogicTree();
                    locations.Add(id, location);
                    StartingArea.Locations.Add(location);
                }
            }

            // ChooseStartingWeapon
            StartingWeapon = Items.GetAndRemove(seed.StartingWeapon);

            CheckStartingItems();
            PlaceStartingShopItems();
            PlaceOriginalMantras();
            PlaceOriginalShops();
            PlaceOriginalResearch();
            PlaceOriginalDissonance();
            RemoveItems();
            FixNibiruLogic();

            // ChooseEchidnaType
            Settings.ChosenEchidna = (EchidnaType)seed.Echidna;

            var mine = StartingItems.Select(i => i.ID).OrderBy(i => i).ToList();
            var theirs = seed.StartingItems.OrderBy(i => i).ToList();
            if (!mine.SequenceEqual(theirs))
                ReplayWarnings.Add($"starting items differ: settings={string.Join(",", mine)} seed={string.Join(",", theirs)}");
        }

        // == PlaceEntrances(), con las parejas del seed en vez de las Randomise*Entrances
        private void ReplayEntrances(SeedFile seed)
        {
            foreach (JsonArea areaData in worldData)
            {
                Area area = GetArea(areaData.ID);
                foreach (JsonExit exitData in areaData.Exits)
                {
                    Exit exit = new Exit(exitData, area.ID);
                    exit.BuildLogicTree();
                    area.Exits.Add(exit);
                    exits.Add(exit);
                }
            }
            var byId = exits.Where(e => e.ID != ExitID.None).GroupBy(e => e.ID).ToDictionary(g => g.Key, g => g.First());

            foreach (var (a, b) in seed.Entrances)
            {
                if (!byId.TryGetValue(a, out Exit e1) || !byId.TryGetValue(b, out Exit e2))
                {
                    ReplayWarnings.Add($"unknown entrance in the seed: {a} <-> {b}");
                    continue;
                }
                e1.ConnectingAreaID = e2.ParentAreaID;
                e2.ConnectingAreaID = e1.ParentAreaID;
                EntrancePairs.Add((e1, e2));
            }

            // misma secuencia que RandomiseSoulGateEntrances, en el orden en que se escribieron
            foreach (var (a, b, souls) in seed.SoulGates)
            {
                if (!byId.TryGetValue(a, out Exit gate1) || !byId.TryGetValue(b, out Exit gate2))
                {
                    ReplayWarnings.Add($"unknown soul gate in the seed: {a} <-> {b}");
                    continue;
                }
                bool vanillaNine = !Settings.IncludeNineGates && souls == 9 &&
                    new[] { ExitID.f03GateN9, ExitID.f13GateN9 }.All(id => id == a || id == b);
                if (vanillaNine)
                {
                    SoulGatePairs.Add((gate1, gate2, 9));
                    continue;
                }
                gate1.AppendLogicString($" and GuardianKills({souls})");
                gate2.AppendLogicString($" and GuardianKills({souls})");
                FixSoulGateLogic(gate1, gate2);
                FixSoulGateLogic(gate2, gate1);
                gate1.ConnectingAreaID = gate2.ParentAreaID;
                gate2.ConnectingAreaID = gate1.ParentAreaID;
                SoulGatePairs.Add((gate1, gate2, souls));
                if (gate1.ID == ExitID.f14GateN6 || gate2.ID == ExitID.f14GateN6)
                {
                    Exit toHel = exits.Find(exit => exit.ConnectingAreaID == AreaID.EPDHel);
                    if (gate1.ID == ExitID.f04GateN6 || gate2.ID == ExitID.f04GateN6)
                        toHel.AppendLogicString($" and IsDead(Vidofnir) and GuardianKills({souls})");
                    else
                        toHel.AppendLogicString($" and GuardianKills({souls})");
                }
            }

            // cola de PlaceEntrances, igual al upstream
            foreach (Area area in areas.Values)
                foreach (Exit exit in area.Exits)
                    GetArea(exit.ConnectingAreaID).Entrances.Add(exit);

            var spiralGate = GetExitsOfType(ExitType.SpiralGate).First();
            if (Settings.RandomDissonance)
                spiralGate.AppendLogicString($" and GuardianKills(5)");
            else
                spiralGate.AppendLogicString($" and IsDead(Anu)");
        }

        // == PlaceItems() + FixEmptyLocations(): cada location del seed recibe su item
        private void ReplayItems(SeedFile seed, string dataDir)
        {
            // items por ID desde el pool completo (no el que queda tras Setup: ahi ya se sacaron
            // los iniciales). Los IDs de relleno (ChestWeightXX, FakeItemXX...) no estan en Items.json.
            var all = LoadJson<List<Item>>(Path.Combine(dataDir, "Items.json"));
            var byId = new Dictionary<ItemID, Item>();
            foreach (Item i in all)
                byId.TryAdd(i.ID, i);

            Item Resolve(ItemID id) => byId.TryGetValue(id, out Item it) ? it.DeepCopy() : new Item(FillerName(id), id, false);

            foreach (var (loc, itemId) in seed.Items.Concat(seed.ShopItems.Select(s => (s.loc, s.item))))
            {
                if (!locations.TryGetValue(loc, out Location location))
                {
                    ReplayWarnings.Add($"seed location missing from World.json: {loc}");
                    continue;
                }
                if (location.Item != null)
                {
                    if (location.Item.ID != itemId)
                        ReplayWarnings.Add($"{loc}: el setup puso {location.Item.ID} y el seed dice {itemId}");
                    continue;
                }
                location.PlaceItem(Resolve(itemId), true);
            }
        }

        public static string FillerName(ItemID id)
        {
            string n = id.ToString();
            if (n.StartsWith("ChestWeight")) return "Weight";
            if (n.StartsWith("FakeItem")) return "Fake Item";
            if (n.StartsWith("FakeScan")) return "Nothing";
            if (n.StartsWith("NPCMoney")) return "Money";
            return n;
        }

        public IEnumerable<Area> AllAreas => areas.Values;
        public IEnumerable<Exit> AllExits => exits;
    }
}
