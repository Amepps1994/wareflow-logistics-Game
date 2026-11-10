using System.Collections.Generic;

namespace WareFlow.Game
{
    /// <summary>
    /// What a part of a model is made of, for the shader's surface detail (SurfaceTextures, VertexLit): each kind has its
    /// own layer of fine texture (the grain of concrete, the stones in asphalt, the ribs of a wall sheet, the orange peel of
    /// paint, the grain of a pallet's boards, a tyre's rubber...) that shades the part's own vertex colour, tips its normal
    /// and varies its gloss, plus the dirt and wear that kind of surface collects. The colour stays the part's: the detail
    /// only shades it, so the palette reads as chosen.
    ///
    /// The kind travels with the part's vertices (GeoBuilder writes it into the mesh's first UV channel), so one merged mesh
    /// can hold concrete, steel and rubber at no extra draw call. A part gets its kind from, in order: its PartOpts.surface,
    /// the builder's <see cref="GeoBuilder.surface"/> for everything added after it is set, or the table below by its
    /// palette colour (so the world's parts are mostly right without a word from the model code). <see cref="None"/> draws
    /// the part as before, flat: status colours, markers, floor words and anything whose colour must stay exactly as it is.
    /// </summary>
    public enum Surface : byte
    {
        /// <summary>No detail (as before): markers, status lamps, signs' faces, anything that must keep a flat colour.</summary>
        None = 0,
        /// <summary>Power-floated or broom-finished concrete: floors, aprons, kerbs, plinths, slabs.</summary>
        Concrete = 1,
        /// <summary>Asphalt with its stones showing: roads and the yard.</summary>
        Asphalt = 2,
        /// <summary>Profiled steel wall sheets with a painted finish: the sheds' cladding and their trims.</summary>
        Cladding = 3,
        /// <summary>Roof sheets: a chalkier painted coil, streaked by the weather.</summary>
        Roof = 4,
        /// <summary>Painted steel: racking, machinery, forklift bodies, truck cabs, doors, bollards.</summary>
        Paint = 5,
        /// <summary>Rubber: tyres, bumpers, seals, dock shelters' curtains.</summary>
        Rubber = 6,
        /// <summary>Sawn timber: pallets and crates of wood, trunks.</summary>
        Wood = 7,
        /// <summary>Corrugated cardboard: cartons.</summary>
        Cardboard = 8,
        /// <summary>Moulded plastic and shrink wrap: crates, barriers, drums, wrap.</summary>
        Plastic = 9,
        /// <summary>Glass: windows, windscreens, screens (smooth; only a faint smear).</summary>
        Glass = 10,
        /// <summary>Bare, galvanised or brushed steel: forks, rails, rims, chrome, fence posts, rack decks.</summary>
        Metal = 11,
        /// <summary>Grass and leaves: lawns, verges, hedges, tree crowns.</summary>
        Grass = 12,
        /// <summary>Cloth: work clothes and vests.</summary>
        Fabric = 13,
        /// <summary>Brick and block: town buildings, low walls.</summary>
        Masonry = 14,
        /// <summary>Gravel and bare earth: planters, verges' edges, rough ground.</summary>
        Gravel = 15,
        /// <summary>
        /// Line paint on floors and roads: lanes, bays, walkways. Worn where wheels cross it and scuffed dull, but its colour
        /// is kept (the wear only darkens it a little), so the markings still read as they did.
        /// </summary>
        Marking = 16,
    }

    public static class Surfaces
    {
        /// <summary>The number of kinds (the texture array's layers).</summary>
        public const int COUNT = 17;

        /// <summary>
        /// The kind a palette colour is made of when the model code does not say (GeoBuilder, when neither the part nor the
        /// builder sets one). Exact palette values only (P.cs): a shade made with P.Shade is a different string and gets
        /// <see cref="Surface.None"/> unless the model code names its kind. Colours that carry meaning (lane paint, status,
        /// selection, the brand stripe, glow parts) are left out on purpose.
        /// </summary>
        static readonly Dictionary<string, Surface> byColour = new Dictionary<string, Surface>
        {
            // ground and yard
            [P.ground] = Surface.Grass,
            [P.sitePaving] = Surface.Concrete,
            [P.apron] = Surface.Asphalt,
            [P.dockApron] = Surface.Concrete,
            [P.road] = Surface.Asphalt,
            [P.roadEdge] = Surface.Asphalt,
            [P.sidewalk] = Surface.Concrete,
            [P.curb] = Surface.Concrete,
            [P.grass] = Surface.Grass,
            [P.grassDark] = Surface.Grass,
            [P.footpath] = Surface.Concrete,
            [P.highway] = Surface.Asphalt,
            [P.quay] = Surface.Concrete,
            [P.quayEdge] = Surface.Concrete,
            // building
            [P.clad] = Surface.Cladding,
            [P.cladRib] = Surface.Cladding,
            [P.cladBase] = Surface.Cladding,
            [P.coping] = Surface.Paint,
            [P.wallGrey] = Surface.Cladding,
            [P.wallGreyDark] = Surface.Cladding,
            [P.wallGreyLight] = Surface.Cladding,
            [P.roofGrey] = Surface.Roof,
            [P.roofTrimGrey] = Surface.Roof,
            [P.trimNavy] = Surface.Paint,
            [P.roof] = Surface.Roof,
            [P.roofRib] = Surface.Roof,
            [P.roofEdge] = Surface.Paint,
            [P.roofTrim] = Surface.Paint,
            [P.hvac] = Surface.Paint,
            [P.hvacDark] = Surface.Metal,
            [P.slab] = Surface.Concrete,
            [P.floor] = Surface.Concrete,
            [P.door] = Surface.Paint,
            [P.doorDark] = Surface.Paint,
            [P.doorSlat] = Surface.Paint,
            [P.shelter] = Surface.Rubber,
            [P.bumper] = Surface.Rubber,
            [P.leveler] = Surface.Metal,
            [P.coldWall] = Surface.Paint,
            [P.office] = Surface.Cladding,
            [P.officeTrim] = Surface.Paint,
            [P.cityBlock] = Surface.Masonry,
            // markings (worn and scuffed, colour kept)
            [P.laneWhite] = Surface.Marking,
            [P.laneYellow] = Surface.Marking,
            [P.stallLine] = Surface.Marking,
            [P.walkway] = Surface.Marking,
            // storage, equipment, fences
            [P.rackUpright] = Surface.Paint,
            [P.rackBeam] = Surface.Paint,
            [P.rackDeck] = Surface.Metal,
            [P.charger] = Surface.Paint,
            [P.conveyor] = Surface.Paint,
            [P.fencePost] = Surface.Metal,
            [P.fenceMesh] = Surface.Metal,
            [P.barrier] = Surface.Concrete,
            [P.container3] = Surface.Paint,
            // planting
            [P.trunk] = Surface.Wood,
            [P.tree] = Surface.Grass,
            [P.treeLight] = Surface.Grass,
            [P.treeDark] = Surface.Grass,
            [P.hedge] = Surface.Grass,
            [P.hedgeLight] = Surface.Grass,
            [P.planter] = Surface.Gravel,
            // vehicles
            [P.trailerWhite] = Surface.Paint,
            [P.truckWhite] = Surface.Paint,
            [P.truckGrey] = Surface.Paint,
            [P.truckDark] = Surface.Paint,
            [P.glass] = Surface.Glass,
            [P.cabGlass] = Surface.Glass,
            [P.window] = Surface.Glass,
            [P.windowDark] = Surface.Glass,
            [P.mirror] = Surface.Glass,
            [P.tyre] = Surface.Rubber,
            [P.rim] = Surface.Metal,
            [P.hub] = Surface.Metal,
            [P.tractorOrange] = Surface.Paint,
            [P.tractorOrangeDark] = Surface.Paint,
            [P.forkliftBody] = Surface.Paint,
            [P.forkliftTrim] = Surface.Paint,
            [P.forkliftDark] = Surface.Paint,
            [P.forkliftSeat] = Surface.Fabric,
            [P.fork] = Surface.Metal,
            [P.hull] = Surface.Paint,
            [P.hullRed] = Surface.Paint,
            [P.craneWhite] = Surface.Paint,
            // cargo
            [P.palletWood] = Surface.Wood,
            [P.palletWoodDark] = Surface.Wood,
            [P.carton] = Surface.Cardboard,
            [P.cartonTape] = Surface.Plastic,
            [P.wrap] = Surface.Plastic,
            [P.drum] = Surface.Plastic,
            [P.frozen] = Surface.Cardboard,
        };

        /// <summary>The kind of a palette colour (see byColour), or None.</summary>
        public static Surface Of(string hex) => hex != null && byColour.TryGetValue(hex, out var s) ? s : Surface.None;
    }
}
