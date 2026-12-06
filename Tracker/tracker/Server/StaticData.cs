using System.Collections.Generic;
using System.IO;
using System.Linq;
using LaMulana2RandomizerShared;
using Newtonsoft.Json.Linq;

namespace LM2Tracker.Server
{
    /// <summary>Posiciones de los checks en el mapa (data/locations.json, generado desde las escenas).</summary>
    public sealed class StaticData
    {
        public sealed class Pos
        {
            public int Field, K, J;
            public double Fx, Fy;
            public string Cell;
        }

        public readonly Dictionary<LocationID, Pos> Positions = new Dictionary<LocationID, Pos>();

        public StaticData(string dataDir)
        {
            foreach (JObject l in JArray.Parse(File.ReadAllText(Path.Combine(dataDir, "locations.json"))).Cast<JObject>())
            {
                if (l["cell"] == null || !System.Enum.TryParse((string)l["id"], out LocationID id)) continue;
                Positions[id] = new Pos
                {
                    Field = (int)l["field"], K = (int)l["k"], J = (int)l["j"],
                    Fx = (double)l["fx"], Fy = (double)l["fy"], Cell = (string)l["cell"],
                };
            }
        }

        public (int field, int k, int j)? Cell(LocationID id) =>
            Positions.TryGetValue(id, out Pos p) ? (p.Field, p.K, p.J) : null;
    }
}
