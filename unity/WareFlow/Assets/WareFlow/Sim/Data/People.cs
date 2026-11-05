namespace WareFlow.Sim.Data
{
    /// <summary>
    /// Names for warehouse staff (the original `data/people.ts`). People are named from these lists with a hash of
    /// the site seed and their staff number, so a site always has the same crew and naming never disturbs the
    /// simulation's random stream.
    /// </summary>
    public static class People
    {
        public static readonly string[] FIRST_NAMES =
        {
            "Alex", "Amara", "Ben", "Bianca", "Carlos", "Chen", "Dana", "Dev", "Elif", "Emma", "Farah", "Felix",
            "Gabriel", "Hana", "Ibrahim", "Isla", "Jamal", "Jana", "Kofi", "Lara", "Leo", "Lucia", "Malik", "Maria",
            "Mateo", "Mei", "Nikhil", "Nora", "Olu", "Paula", "Quinn", "Rosa", "Sam", "Sana", "Tariq", "Tess",
            "Uma", "Victor", "Wen", "Yara", "Zoe", "Hugo", "Ines", "Jonah", "Kira", "Marta", "Noah", "Rhea",
        };

        public static readonly string[] LAST_NAMES =
        {
            "Abbott", "Afolabi", "Andersen", "Baker", "Bauer", "Castillo", "Chowdhury", "Costa", "Dubois", "Evans",
            "Fischer", "Garcia", "Gill", "Hughes", "Ibarra", "Jensen", "Kaur", "Kowal", "Lambert", "Lopez", "Mensah",
            "Moreau", "Murphy", "Nakamura", "Nguyen", "O'Brien", "Osei", "Patel", "Quinn", "Reyes", "Rossi", "Santos",
            "Schmidt", "Silva", "Singh", "Sokolov", "Tanaka", "Torres", "Usman", "Varga", "Walker", "Wright", "Yilmaz", "Zhou",
        };

        /// <summary>A well-mixed 32-bit hash of two numbers (a site seed and a staff number), the original's int32 maths step for step.</summary>
        public static uint PersonHash(int a, int b)
        {
            unchecked
            {
                int x = (a ^ (int)0x9e3779b9) * (int)0x85ebca6b;
                int y = (b + (int)0x632be5ab) * (int)0xc2b2ae35;
                uint h = (uint)(x ^ y);
                h ^= h >> 15;
                h = (uint)((int)h * 0x2c1b3c6d);
                h ^= h >> 12;
                return h;
            }
        }

        /// <summary>The name of staff member number `n` at a site with `seed`.</summary>
        public static string StaffName(int seed, int n)
        {
            uint h = PersonHash(seed, n);
            return $"{FIRST_NAMES[h % (uint)FIRST_NAMES.Length]} {LAST_NAMES[(h >> 8) % (uint)LAST_NAMES.Length]}";
        }
    }
}
