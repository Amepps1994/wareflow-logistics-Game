/** A colour scaled by `f` (below 1 darker, above 1 lighter): panel seams, the shaded side of a tree's crown. */
export function shade(hex: string, f: number): string {
  const n = parseInt(hex.slice(1), 16);
  const c = (v: number) => Math.max(0, Math.min(255, Math.round(v * f)));
  return `#${((c(n >> 16) << 16) | (c((n >> 8) & 255) << 8) | c(n & 255)).toString(16).padStart(6, '0')}`;
}

/**
 * World colours (sRGB hex), after a bright industrial park in clean daylight: pale clad sheds with a charcoal
 * base and slate roofs, grey asphalt yards with crisp paint, concrete aprons and floors, lawns and hedges round the
 * edges, teal racking and conveyors (after the reference image Andrew chose them from), orange forklifts. WareFlow's
 * own blue stays for the brand (signs, the fascia stripe, the office band). Kept separate from the UI tokens.
 */
export const P = {
  background: '#eef0ee',
  /** Open land beyond the site. */
  ground: '#d9ddcf',
  /** The yard: asphalt, with the driving lanes a shade darker. */
  sitePaving: '#a7abae',
  apron: '#999ea3',
  /** Concrete slabs in front of the dock doors. */
  dockApron: '#c6c7c2',
  road: '#8e9399',
  roadEdge: '#7f848a',
  sidewalk: '#d3d4cf',
  curb: '#c2c3be',
  grass: '#9fc585',
  grassDark: '#86b06c',
  laneWhite: '#f4f4ef',
  laneYellow: '#f2c230',
  stallLine: '#ecbc3c',
  /** Footpaths: pale concrete with white edges. */
  footpath: '#cfd1cc',
  zoneBlue: '#c9d8ff',

  /** WareFlow's blue: signs, the fascia stripe, the office band, the roof logo. */
  wallBlue: '#2f5fd0',
  wallBlueDark: '#2449a8',
  wallBlueLight: '#5d84f6',
  /** Cladding: pale profiled sheet, its ribs catching the light, a charcoal base band. */
  clad: '#e2e5e6',
  cladRib: '#f1f2f2',
  cladBase: '#4a5059',
  coping: '#eef0f0',
  /** The empty end of a building the company has not grown into yet. */
  wallGrey: '#b9bdc1',
  wallGreyDark: '#878d94',
  wallGreyLight: '#c9ccce',
  roofGrey: '#a9afb6',
  roofTrimGrey: '#8d949b',
  trimNavy: '#2f353e',
  /** The roof: slate profiled sheet with lighter ribs and a white edge. */
  roof: '#7b8592',
  roofRib: '#8f99a5',
  roofEdge: '#d9e0ec',
  roofTrim: '#eceeee',
  hvac: '#d3d6d8',
  hvacDark: '#9aa0a6',
  skylight: '#a3b3c0',
  slab: '#b6b8b4',
  floor: '#c7c9c6',
  floorLine: '#f2c230',
  door: '#e2e7ef',
  doorDark: '#c3cad6',
  /** Dock doors: dark portals round grey roll-up doors. */
  doorSlat: '#9aa1a8',
  shelter: '#2c3138',
  bumper: '#1d2025',
  leveler: '#8e959d',

  /** Teal racking: deep uprights and bracing, slightly lighter beams (they stand apart from blue and brown cartons). */
  rackUpright: '#1d6b62',
  rackBeam: '#2a8f80',
  rackDeck: '#b8bdc3',
  charger: '#f4f6fa',
  chargerScreen: '#1f9d62',
  coldWall: '#f2f4f5',
  coldDoor: '#7aa2ff',
  hazard: '#f2c230',
  hazardDark: '#2b2f3a',
  /** The sorting area's sorter loop, the same teal as the conveyor lines. */
  conveyor: '#24786d',
  /** Floor paint: walkways, the charging bay, the break area. */
  walkway: '#a8d4b3',
  floorWhite: '#f4f4ef',

  fencePost: '#a7acb1',
  fenceMesh: '#c3c7cb',
  trunk: '#7a6552',
  tree: '#5f9c48',
  treeLight: '#7bb35a',
  treeDark: '#4a8a3c',
  hedge: '#4f8f3f',
  hedgeLight: '#67a44e',
  planter: '#b9b6ad',
  office: '#eceeee',
  officeTrim: '#c9cdd0',
  /** Tinted glazing, green-grey by day (lit windows glow warm after dark). */
  window: '#4f7f86',
  windowDark: '#2f5a62',
  container1: '#16a596',
  container2: '#2c58e0',
  container3: '#e9edf5',
  cityBlock: '#eceeed',
  cityWindow: '#b6c4cc',
  water: '#a9caf2',
  waterDeep: '#93b9ec',
  quay: '#d2d4d0',
  quayEdge: '#b4b7b3',
  hull: '#2b3a63',
  hullRed: '#c8473d',
  craneBlue: '#2c58e0',
  craneWhite: '#eef2f9',
  trailerWhite: '#f3f5f9',
  highway: '#999ea4',
  barrier: '#e2e4e3',

  truckWhite: '#f7f8fb',
  truckGrey: '#cfd3d8',
  truckDark: '#2b313d',
  glass: '#1d2533',
  /** A cab's tinted glass: green-grey like the office glazing, dark enough to read as glass in daylight. */
  cabGlass: '#2e4a52',
  /** A mirror's face. */
  mirror: '#9fb3bf',
  tyre: '#262b35',
  /** The steel wheel rim, between the tyre and the hub cap. */
  rim: '#8f98a8',
  hub: '#b9c0cc',
  headlight: '#fff6d6',
  taillight: '#e2483e',
  /** Indicators and side marker lights. */
  amber: '#ffb020',
  plate: '#fbfcfe',

  tractorOrange: '#f07f1d',
  tractorOrangeDark: '#c75f14',
  bayPaint: '#f2c230',

  /** Forklift paintwork: safety orange, a deeper orange trim, graphite chassis and mast. */
  forkliftBody: '#f08a1c',
  forkliftTrim: '#d06d12',
  forkliftDark: '#2a2e35',
  forkliftSeat: '#3a414f',
  fork: '#4a5161',

  palletWood: '#c99a63',
  palletWoodDark: '#a87c4b',
  carton: '#d6a96d',
  cartonTape: '#b88a50',
  crate: '#2f60e6',
  crateRim: '#5d85f0',
  wrap: '#a9cdf2',
  bottleCap: '#2f60e6',
  drum: '#8e98ab',
  frozen: '#eef4fb',
  frozenBand: '#3b78e7',

  select: '#2f6bff',
  selectFill: '#2f6bff',
  hover: '#8fb1ff',
  route: '#2f6bff',
  pinBlue: '#2f6bff',
  pinAmber: '#f0a020',
  pinRed: '#e0483e',
};
