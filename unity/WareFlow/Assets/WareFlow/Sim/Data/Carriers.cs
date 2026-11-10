using System.Collections.Generic;

namespace WareFlow.Sim.Data
{
    /// <summary>Fictional carriers, people and places used to dress up generated work (the original `data/carriers.ts`).</summary>
    public enum CabColour { white, accent }

    public sealed class Carrier
    {
        public string id;
        public string name;
        /// <summary>Accent colour used on the trailer band and UI chips.</summary>
        public string accent;
        /// <summary>Cab colour: either white or the accent.</summary>
        public CabColour cab;
    }

    public sealed class Destination
    {
        public string customer;
        public string place;
        /// <summary>Off-site transit time in game minutes.</summary>
        public double transit;
    }

    public static class Carriers
    {
        static Carrier C(string id, string name, string accent, CabColour cab) => new Carrier { id = id, name = name, accent = accent, cab = cab };

        public static readonly List<Carrier> CARRIERS = new List<Carrier>
        {
            C("atlas", "Atlas Freight", "#2554e8", CabColour.accent),
            C("northline", "Northline Haulage", "#11a58c", CabColour.white),
            C("meridian", "Meridian Transport", "#f08a24", CabColour.white),
            C("kestrel", "Kestrel Express", "#6d5ce0", CabColour.white),
            C("pinecrest", "Pinecrest Carriers", "#37a24b", CabColour.accent),
            C("redwing", "Redwing Logistics", "#e14b3f", CabColour.white),
            // the company's own trucks: white cabs, its blue on the box (Graphics 2.0, after the reference: blue cabs read as toys)
            C("wareflow", "WareFlow Fleet", "#2554e8", CabColour.white),
        };

        public static readonly Dictionary<string, Carrier> CARRIER_BY_ID = Index();

        static Dictionary<string, Carrier> Index()
        {
            var d = new Dictionary<string, Carrier>();
            foreach (var c in CARRIERS) d[c.id] = c;
            return d;
        }

        public static Carrier Carrier(string id) => id != null && CARRIER_BY_ID.TryGetValue(id, out var c) ? c : CARRIERS[0];

        public static readonly string[] DRIVERS =
        {
            "Maya Okafor", "Luis Ortega", "Priya Nair", "Tom Becker", "Aiden Walsh", "Nadia Petrova", "Kenji Mori", "Grace Lin",
            "Omar Haddad", "Ruth Adeyemi", "Ivan Kowalski", "Chloe Martin", "Diego Santos", "Hana Kim", "Marcus Hill", "Elena Rossi",
            "Femi Bello", "Jonas Berg", "Ava Thompson", "Rafael Cruz",
        };

        public static readonly string[] OPERATORS = { "Dana Brooks", "Leo Park", "Mia Novak", "Arjun Rao", "Kai Turner", "Sofia Lund", "Ben Carter", "Lina Haddad" };

        public static readonly string[] FORKLIFT_MODELS = { "Vector E18 electric", "Vector E20 electric", "Torque LX25 electric" };

        static Destination D(string customer, string place, double transit) => new Destination { customer = customer, place = place, transit = transit };

        /// <summary>Outbound customers and where they are, with off-site transit time in game minutes.</summary>
        public static readonly List<Destination> DESTINATIONS = new List<Destination>
        {
            D("Riverside Hub", "Riverside Hub", 40),
            D("Oakridge Market", "Oakridge", 55),
            D("Harbor & Co.", "Eastport", 70),
            D("Sunvale Grocers", "Sunvale", 45),
            D("Northgate Retail", "Northgate", 60),
            D("Metro Builders", "Metro City", 50),
            D("Clearwater Clinic", "Clearwater", 35),
            D("Lakeview Hardware", "Lakeview", 65),
            D("Summit Electronics", "Summit Park", 75),
        };

        /// <summary>Inbound suppliers by product category.</summary>
        public static readonly Dictionary<string, string[]> SUPPLIERS = new Dictionary<string, string[]>
        {
            ["Packaging"] = new[] { "Kingsport Packaging", "Polyform Plastics" },
            ["Beverages"] = new[] { "Clearspring Waters" },
            ["PPE"] = new[] { "SafeHands Supply" },
            ["Electronics"] = new[] { "Brightline Components" },
            ["Industrial"] = new[] { "Ironworks Supply" },
            ["Frozen food"] = new[] { "Polar Farms" },
            ["Chemicals"] = new[] { "Chemco Solutions" },
            // mail and parcels come in from the post's own sorting offices and the couriers' depots
            ["Mail"] = new[] { "Larkspur Post" },
            ["Parcels"] = new[] { "Parcelway Couriers", "Larkspur Post" },
            // round 5: the specialist clients' own plants and import depots (Config/Accreditation)
            ["Automotive"] = new[] { "Castlegate Parts Plant" },
            ["Confectionery"] = new[] { "Crestwood Confectionery" },
            ["Mobile phones"] = new[] { "Apex Mobile Import Hub" },
            ["Pharmaceuticals"] = new[] { "Meridian Pharma" },
            ["Batteries"] = new[] { "Voltcell Energy" },
        };
    }
}
