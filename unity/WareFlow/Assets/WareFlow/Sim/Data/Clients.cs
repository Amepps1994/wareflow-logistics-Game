using System.Collections.Generic;

namespace WareFlow.Sim.Data
{
    /// <summary>Leaning of a client's contracts: more express orders, bigger trucks, tighter windows.</summary>
    public enum ClientStyle { steady, express, bulk }

    /// <summary>
    /// A fictional client that stores its goods in WareFlow warehouses: what it stocks, where its orders go and how it
    /// likes to work (the original `data/clients.ts`). Contract offers and the sites' opening contracts are drawn from
    /// this list.
    /// </summary>
    public sealed class ClientDef
    {
        public string name;
        /// <summary>Line of business shown on contract cards.</summary>
        public string category;
        /// <summary>Products it stores with us (the first is its main line).</summary>
        public string[] skus;
        /// <summary>Places its orders go (DESTINATIONS).</summary>
        public string[] destinations;
        /// <summary>Network level from which it offers contracts.</summary>
        public int minLevel;
        public ClientStyle style;
    }

    public static class Clients
    {
        static ClientDef C(string name, string category, string[] skus, string[] destinations, int minLevel, ClientStyle style) =>
            new ClientDef { name = name, category = category, skus = skus, destinations = destinations, minLevel = minLevel, style = style };

        public static readonly List<ClientDef> CLIENTS = new List<ClientDef>
        {
            C("Northgate Retail", "Retail", new[] { "WTR-24", "BX-M", "PLC-40" }, new[] { "Northgate", "Sunvale", "Oakridge" }, 1, ClientStyle.steady),
            C("Metro Builders", "Construction", new[] { "GLV-N", "HLM-Y", "TPE-48" }, new[] { "Metro City", "Lakeview" }, 1, ClientStyle.steady),
            C("Kingsport Packaging", "Packaging", new[] { "BX-M", "TPE-48", "PLC-40" }, new[] { "Metro City", "Northgate", "Oakridge" }, 1, ClientStyle.bulk),
            C("Sunvale Grocers", "Grocery", new[] { "WTR-24", "PLC-40" }, new[] { "Sunvale", "Oakridge" }, 1, ClientStyle.express),
            C("Clearwater Clinic", "Healthcare", new[] { "GLV-N", "BX-M" }, new[] { "Clearwater", "Lakeview" }, 1, ClientStyle.express),
            C("Oakridge Market", "Retail", new[] { "WTR-24", "TPE-48", "BX-M" }, new[] { "Oakridge", "Sunvale" }, 1, ClientStyle.steady),
            C("Summit Electronics", "Electronics", new[] { "ELC-T", "BX-M" }, new[] { "Summit Park", "Metro City" }, 2, ClientStyle.express),
            C("Lakeview Hardware", "Hardware", new[] { "MCH-P", "TPE-48", "GLV-N" }, new[] { "Lakeview", "Metro City" }, 2, ClientStyle.bulk),
            C("Brightline Components", "Electronics", new[] { "ELC-T", "PLC-40", "MCH-P" }, new[] { "Summit Park", "Northgate" }, 2, ClientStyle.steady),
            C("Ironworks Supply", "Industrial", new[] { "MCH-P", "HLM-Y" }, new[] { "Metro City", "Lakeview" }, 2, ClientStyle.bulk),
            C("Polar Farms", "Frozen food", new[] { "PEA-F", "WTR-24" }, new[] { "Eastport", "Sunvale", "Oakridge" }, 3, ClientStyle.express),
            C("Harbor & Co.", "Food service", new[] { "PEA-F", "BX-M", "PLC-40" }, new[] { "Eastport", "Clearwater" }, 3, ClientStyle.steady),
            C("Chemco Solutions", "Chemicals", new[] { "SLV-H", "PLC-40" }, new[] { "Metro City", "Northgate" }, 4, ClientStyle.bulk),
            C("Riverside Pharma", "Healthcare", new[] { "GLV-N", "SLV-H", "BX-M" }, new[] { "Riverside Hub", "Clearwater" }, 4, ClientStyle.express),
            // the post and the parcel carriers: their deliveries are sacks of mail and parcels in roll cages, not pallets of goods
            C("Larkspur Post", "Mail & parcels", new[] { "MAIL-B", "PCL-M" }, new[] { "Northgate", "Sunvale", "Metro City", "Clearwater" }, 1, ClientStyle.express),
            C("Parcelway Couriers", "Parcels", new[] { "PCL-M", "BX-M", "TPE-48" }, new[] { "Oakridge", "Lakeview", "Metro City" }, 1, ClientStyle.steady),
            // round 5: specialist clients, each offering work only to a site holding its accreditation (Config/Accreditation
            // SchemeDef.client); appended, and kept out of every other site's pool, so no other offer's draw moves
            C("Castlegate Motors", "Automotive", new[] { "AUT-P", "PLC-40" }, new[] { "Metro City", "Lakeview", "Northgate" }, 1, ClientStyle.express),
            C("Crestwood Confectionery", "Confectionery", new[] { "CNF-S", "BX-M" }, new[] { "Sunvale", "Oakridge", "Clearwater" }, 2, ClientStyle.steady),
            C("Apex Mobile", "High-value electronics", new[] { "PHN-X", "ELC-T" }, new[] { "Summit Park", "Metro City" }, 2, ClientStyle.express),
            C("Meridian Pharma", "Pharmaceuticals", new[] { "VAC-F", "GLV-N" }, new[] { "Clearwater", "Riverside Hub", "Eastport" }, 3, ClientStyle.express),
            C("Voltcell Energy", "Dangerous goods", new[] { "BAT-L", "PLC-40" }, new[] { "Metro City", "Summit Park" }, 4, ClientStyle.bulk),
        };

        public static ClientDef ClientDef(string name)
        {
            foreach (var c in CLIENTS)
                if (c.name == name) return c;
            return null;
        }
    }
}
