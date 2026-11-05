using WareFlow.Sim;
using WareFlow.Sim.Data;
using Xunit;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The C# RNG and hashes draw the same numbers as the TypeScript game: the expected values come from running the
    /// original functions in Node (scratch scripts rng.mjs and people.mjs), printed to 17 significant digits.
    /// </summary>
    public class RngTests
    {
        [Theory]
        [InlineData(20481, -1895486529, new[] { 0.78983923094347119, 0.22376155178062618, 0.21108766249381006, 0.95407644053921103, 0.60419318405911326, 0.26759155793115497 })]
        [InlineData(0, -1895507010, new[] { 0.26642920868471265, 0.00032974570058286190, 0.22327202744781971, 0.14620214793831110, 0.46732782293111086, 0.54504908272065222 })]
        [InlineData(-1, -1895507011, new[] { 0.89642261411063373, 0.18947825673967600, 0.71565267816185951, 0.94405990932136774, 0.84523643157444894, 0.53913999884389341 })]
        [InlineData(2147483647, 251976637, new[] { 0.42909808852709830, 0.12713524978607893, 0.38527749828062952, 0.39639189024455845, 0.11962746665813029, 0.95318759698420763 })]
        [InlineData(99, -1895506911, new[] { 0.26046581240370870, 0.80482276552356780, 0.54087153496220708, 0.69024342577904463, 0.0011387083213776350, 0.81754308775998652 })]
        public void Mulberry32MatchesTheTypeScriptGame(int seed, int stateAfter, double[] expected)
        {
            var s = new GameState { rng = seed };
            for (int i = 0; i < expected.Length; i++) Assert.Equal(expected[i], Rng.NextRandom(s));
            Assert.Equal(stateAfter, s.rng);
        }

        [Fact]
        public void StandaloneStreamDrawsTheSameNumbers()
        {
            int rng = 20481;
            Assert.Equal(0.78983923094347119, Rng.Next(ref rng));
            Assert.Equal(0.22376155178062618, Rng.Next(ref rng));
        }

        [Theory]
        [InlineData(20481, 1, 4133557286u, "Wen Quinn")]
        [InlineData(20481, 2, 3181201331u, "Tess Zhou")]
        [InlineData(20481, 37, 2584611762u, "Kofi Santos")]
        [InlineData(0, 0, 2091450183u, "Yara Patel")]
        [InlineData(-5, 999, 595922614u, "Malik Andersen")]
        [InlineData(2147483647, 2147483647, 1612142047u, "Rosa Kowal")]
        public void PersonHashAndStaffNamesMatch(int a, int b, uint hash, string name)
        {
            Assert.Equal(hash, People.PersonHash(a, b));
            Assert.Equal(name, People.StaffName(a, b));
        }

        [Fact]
        public void PickAndWeightedPickFollowTheStream()
        {
            var s = new GameState { rng = 20481 };
            var items = new[] { "a", "b", "c", "d" };
            // first draw 0.7898… → index 3
            Assert.Equal("d", Rng.Pick(s, items));
            // second draw 0.2237… × total weight 10 = 2.237 → first item (weight 5) is not exhausted
            Assert.Equal("a", Rng.WeightedPick(s, items, x => x == "a" ? 5 : x == "b" ? 3 : 1));
            // floor(5 + 4 × 0.7898…) = 8
            Assert.Equal(8, Rng.RandInt(new GameState { rng = 20481 }, 5, 8));
        }
    }
}
