using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using LaMulana2RandomizerShared;

namespace LM2Tracker.Logic
{
    /// <summary>
    /// Seed/seed.lm2r. Formato = FileUtils.WriteSeedFile (randomizer) = L2Rando.LoadSeedFile (mod).
    /// </summary>
    public sealed class SeedFile
    {
        public ItemID StartingWeapon;
        public AreaID StartingArea;
        public bool RandomDissonance;
        public int RequiredGuardians;
        public int RequiredSkulls;
        public bool RemoveITStatue;
        public int Echidna;
        public bool AutoScanTablets;
        public bool AutoPlaceSkulls;
        public int StartingMoney;
        public int StartingWeights;
        public int ItemChestColour;
        public int WeightChestColour;
        public readonly List<ItemID> StartingItems = new List<ItemID>();
        public readonly List<(LocationID loc, ItemID item)> Items = new List<(LocationID, ItemID)>();
        public readonly List<(LocationID loc, ItemID item, int mult)> ShopItems = new List<(LocationID, ItemID, int)>();
        public readonly List<LocationID> Cursed = new List<LocationID>();
        public readonly List<(ExitID a, ExitID b)> Entrances = new List<(ExitID, ExitID)>();
        public readonly List<(ExitID a, ExitID b, int souls)> SoulGates = new List<(ExitID, ExitID, int)>();
        /// <summary>sha1 del archivo: identifica la partida para guardar el progreso del tracker</summary>
        public string Hash;

        public static SeedFile Load(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            var s = new SeedFile { Hash = System.Convert.ToHexString(SHA1.HashData(bytes)).ToLowerInvariant()[..12] };
            using var br = new BinaryReader(new MemoryStream(bytes));
            s.StartingWeapon = (ItemID)br.ReadInt32();
            s.StartingArea = (AreaID)br.ReadInt32();
            s.RandomDissonance = br.ReadBoolean();
            s.RequiredGuardians = br.ReadInt32();
            s.RequiredSkulls = br.ReadInt32();
            s.RemoveITStatue = br.ReadBoolean();
            s.Echidna = br.ReadInt32();
            s.AutoScanTablets = br.ReadBoolean();
            s.AutoPlaceSkulls = br.ReadBoolean();
            s.StartingMoney = br.ReadInt32();
            s.StartingWeights = br.ReadInt32();
            s.ItemChestColour = br.ReadInt32();
            s.WeightChestColour = br.ReadInt32();
            for (int i = 0, n = br.ReadInt32(); i < n; i++) s.StartingItems.Add((ItemID)br.ReadInt32());
            for (int i = 0, n = br.ReadInt32(); i < n; i++) s.Items.Add(((LocationID)br.ReadInt32(), (ItemID)br.ReadInt32()));
            for (int i = 0, n = br.ReadInt32(); i < n; i++) s.ShopItems.Add(((LocationID)br.ReadInt32(), (ItemID)br.ReadInt32(), br.ReadInt32()));
            for (int i = 0, n = br.ReadInt32(); i < n; i++) s.Cursed.Add((LocationID)br.ReadInt32());
            for (int i = 0, n = br.ReadInt32(); i < n; i++) s.Entrances.Add(((ExitID)br.ReadInt32(), (ExitID)br.ReadInt32()));
            for (int i = 0, n = br.ReadInt32(); i < n; i++) s.SoulGates.Add(((ExitID)br.ReadInt32(), (ExitID)br.ReadInt32(), br.ReadInt32()));
            if (br.BaseStream.Position != br.BaseStream.Length)
                throw new InvalidDataException($"seed.lm2r: {br.BaseStream.Length - br.BaseStream.Position} extra bytes, unexpected format");
            return s;
        }
    }
}
