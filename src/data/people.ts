/**
 * Names for warehouse staff. People are named from these lists with a hash of
 * the site seed and their staff number, so a site always has the same crew
 * and naming never disturbs the simulation's random stream.
 */
export const FIRST_NAMES = [
  'Alex', 'Amara', 'Ben', 'Bianca', 'Carlos', 'Chen', 'Dana', 'Dev', 'Elif', 'Emma', 'Farah', 'Felix',
  'Gabriel', 'Hana', 'Ibrahim', 'Isla', 'Jamal', 'Jana', 'Kofi', 'Lara', 'Leo', 'Lucia', 'Malik', 'Maria',
  'Mateo', 'Mei', 'Nikhil', 'Nora', 'Olu', 'Paula', 'Quinn', 'Rosa', 'Sam', 'Sana', 'Tariq', 'Tess',
  'Uma', 'Victor', 'Wen', 'Yara', 'Zoe', 'Hugo', 'Ines', 'Jonah', 'Kira', 'Marta', 'Noah', 'Rhea',
];

export const LAST_NAMES = [
  'Abbott', 'Afolabi', 'Andersen', 'Baker', 'Bauer', 'Castillo', 'Chowdhury', 'Costa', 'Dubois', 'Evans',
  'Fischer', 'Garcia', 'Gill', 'Hughes', 'Ibarra', 'Jensen', 'Kaur', 'Kowal', 'Lambert', 'Lopez', 'Mensah',
  'Moreau', 'Murphy', 'Nakamura', 'Nguyen', "O'Brien", 'Osei', 'Patel', 'Quinn', 'Reyes', 'Rossi', 'Santos',
  'Schmidt', 'Silva', 'Singh', 'Sokolov', 'Tanaka', 'Torres', 'Usman', 'Varga', 'Walker', 'Wright', 'Yilmaz', 'Zhou',
];

/** A well-mixed 32-bit hash of two numbers (a site seed and a staff number). */
export function personHash(a: number, b: number): number {
  let h = (Math.imul(a ^ 0x9e3779b9, 0x85ebca6b) ^ Math.imul(b + 0x632be5ab, 0xc2b2ae35)) >>> 0;
  h ^= h >>> 15;
  h = Math.imul(h, 0x2c1b3c6d) >>> 0;
  h ^= h >>> 12;
  return h >>> 0;
}

/** The name of staff member number `n` at a site with `seed`. */
export function staffName(seed: number, n: number): string {
  const h = personHash(seed, n);
  return `${FIRST_NAMES[h % FIRST_NAMES.length]!} ${LAST_NAMES[(h >>> 8) % LAST_NAMES.length]!}`;
}
