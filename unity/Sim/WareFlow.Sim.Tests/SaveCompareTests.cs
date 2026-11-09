using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using WareFlow.Game;
using WareFlow.Sim.Commands;
using Xunit;
using Xunit.Sdk;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The save check's comparison (Game/SaveCompare.cs, what -wareflowSaveCheck holds a built player's saves to): the same
    /// career is the same text but for savedAt, compared as written, and the first reload may only drop references to
    /// things no longer on the site. And the check itself without Unity: the career the player's check plays, saved
    /// through slot 1 of a folder of its own as GameRunner saves it and read back as Continue reads it, at each of its points.
    /// </summary>
    public class SaveCompareTests : IDisposable
    {
        readonly string dir = Path.Combine(Path.GetTempPath(), "wareflow-savecheck-" + Guid.NewGuid().ToString("N"));

        public SaveCompareTests() => Directory.CreateDirectory(dir);

        public void Dispose()
        {
            try
            {
                Directory.Delete(dir, true);
            }
            catch (Exception)
            {
                // (a temp folder left behind is no failure of the code under test)
            }
        }

        const string A = "{\"version\":11,\"savedAt\":\"2026-11-09T10:00:00.000Z\",\"state\":{\"time\":1.5,\"economy\":{\"cash\":100.0,\"level\":2}},\"others\":[],\"settings\":{},\"selectedSite\":\"southfield\"}";

        [Fact]
        public void TwoSavesOfTheSameCareerDifferOnlyInTheirTime()
        {
            string b = A.Replace("10:00:00.000Z", "10:00:30.000Z");
            Assert.NotEqual(A, b);
            Assert.True(SaveCompare.Same(A, b));
            Assert.Empty(SaveCompare.Differences(A, b));
        }

        [Fact]
        public void AChangedValueIsNamedByItsPath()
        {
            string b = A.Replace("\"cash\":100.0", "\"cash\":100.5");
            Assert.False(SaveCompare.Same(A, b));
            var d = SaveCompare.Differences(A, b);
            Assert.Single(d);
            Assert.StartsWith("$.state.economy.cash: ", d[0]);
        }

        [Theory]
        [InlineData("\"cash\":100.0", "\"cash\":100.00000000000001", "$.state.economy.cash")]
        [InlineData("\"level\":2", "\"level\":2.0", "$.state.economy.level")]
        [InlineData("{\"cash\":100.0,\"level\":2}", "{\"level\":2,\"cash\":100.0}", "$.state.economy")]
        [InlineData("\"time\":1.5,", "\"time\":1.5,\"x\":null,", "$.state.x")]
        public void TheComparisonIsOfTheWrittenText(string from, string to, string path)
        {
            // a rounding apart, a whole number written as a decimal, members in another order, a null against a missing member
            string b = A.Replace(from, to);
            Assert.NotEqual(A, b);
            Assert.False(SaveCompare.Same(A, b));
            Assert.Contains(SaveCompare.Differences(A, b), x => x.StartsWith(path + ":", StringComparison.Ordinal));
        }

        [Fact]
        public void TextThatIsNotASaveIsADifferenceNotACrash()
        {
            Assert.False(SaveCompare.Same(A, "{\"version\":11,"));
            Assert.NotEmpty(SaveCompare.Differences(A, "{\"version\":11,"));
            Assert.NotEmpty(SaveCompare.Differences("", A));
        }

        /// <summary>A running game's save: a job still tied to a truck that has left, an order listing a pallet that left with it, and one at the other site.</summary>
        const string RUNNING = "{\"version\":11,\"savedAt\":\"t1\",\"state\":{\"trucks\":{\"TRK-3\":{\"id\":\"TRK-3\",\"note\":\"Unloading\"}},\"pallets\":{\"PAL-1\":{\"id\":\"PAL-1\",\"taskId\":\"T-4\"}},\"tasks\":{\"T-4\":{\"id\":\"T-4\",\"truckId\":\"TRK-9\",\"palletId\":\"PAL-1\"}},\"shipments\":{\"SHP-1\":{\"truckId\":\"TRK-3\",\"palletIds\":[\"PAL-1\",\"PAL-2\"]}}},\"others\":[{\"trucks\":{},\"pallets\":{},\"tasks\":{},\"shipments\":{\"SHP-9\":{\"palletIds\":[\"PAL-7\"]}}}]}";
        /// <summary>The same as loading gives it back: those three references dropped.</summary>
        const string LOADED = "{\"version\":11,\"savedAt\":\"t2\",\"state\":{\"trucks\":{\"TRK-3\":{\"id\":\"TRK-3\",\"note\":\"Unloading\"}},\"pallets\":{\"PAL-1\":{\"id\":\"PAL-1\",\"taskId\":\"T-4\"}},\"tasks\":{\"T-4\":{\"id\":\"T-4\",\"truckId\":null,\"palletId\":\"PAL-1\"}},\"shipments\":{\"SHP-1\":{\"truckId\":\"TRK-3\",\"palletIds\":[\"PAL-1\"]}}},\"others\":[{\"trucks\":{},\"pallets\":{},\"tasks\":{},\"shipments\":{\"SHP-9\":{\"palletIds\":[]}}}]}";

        [Fact]
        public void TheFirstReloadMayOnlyDropReferencesToWhatHasLeft()
        {
            Assert.False(SaveCompare.Same(RUNNING, LOADED));
            Assert.True(SaveCompare.Same(SaveCompare.AsLoaded(RUNNING, LOADED, out int dropped), LOADED));
            Assert.Equal(3, dropped);
            // a pallet still on site taken off its order is not loading's tidy
            string lost = LOADED.Replace("\"palletIds\":[\"PAL-1\"]", "\"palletIds\":[]");
            Assert.Contains(SaveCompare.Differences(SaveCompare.AsLoaded(RUNNING, lost, out _), lost), x => x.StartsWith("$.state.shipments.SHP-1.palletIds", StringComparison.Ordinal));
            // nor a truck still on site let go of
            string truck = LOADED.Replace("\"truckId\":\"TRK-3\"", "\"truckId\":null");
            Assert.Contains(SaveCompare.Differences(SaveCompare.AsLoaded(RUNNING, truck, out _), truck), x => x.StartsWith("$.state.shipments.SHP-1.truckId", StringComparison.Ordinal));
            // nor words that are no reference
            string words = LOADED.Replace("\"note\":\"Unloading\"", "\"note\":null");
            Assert.Contains(SaveCompare.Differences(SaveCompare.AsLoaded(RUNNING, words, out _), words), x => x.StartsWith("$.state.trucks.TRK-3.note", StringComparison.Ordinal));
        }

        [Fact]
        public void ARoundTripHoldsEachSaveToTheOneBefore()
        {
            var texts = new Queue<string>(new[] { RUNNING, LOADED, LOADED.Replace("\"t2\"", "\"t3\"") });
            int reloads = 0;
            var r = SaveCompare.RoundTrip(texts.Dequeue, () => reloads++);
            Assert.True(r.Ok);
            Assert.Equal(2, reloads);
            Assert.Equal(3, r.dropped);
            // the second reload has no tidy allowed: a reference coming back is a difference
            texts = new Queue<string>(new[] { RUNNING, LOADED, LOADED.Replace("\"palletIds\":[]", "\"palletIds\":[\"PAL-7\"]") });
            r = SaveCompare.RoundTrip(texts.Dequeue, () => { });
            Assert.Empty(r.reload);
            Assert.Contains(r.secondReload, x => x.StartsWith("$.others[0].shipments.SHP-9.palletIds", StringComparison.Ordinal));
        }

        /// <summary>
        /// The player's save check without Unity, at each of its points: the career it plays (SaveCompare.NewCareer, what
        /// GameRunner starts for it) saved through slot 1 of a folder of its own as GameRunner saves it (SlotStore.Save, the
        /// site on screen first), read back as Continue reads it (SlotStore.Read), saved, read and saved again. The first
        /// reload changes nothing but loading's tidy, the second nothing at all. A failure here is what the built player's
        /// check would find, without building it.
        /// </summary>
        [Fact]
        public void TheCheckedCareerLoadsBackAsItWasSavedAtEveryPoint()
        {
            var store = new SlotStore(dir);
            var settings = new JObject { ["labels"] = "all", ["volume"] = 0.25 };
            var net = SaveCompare.NewCareer();
            string Save()
            {
                var active = net.Active.state;
                string why = store.Save(1, active, net.States.FindAll(s => s != active), settings);
                if (why != null) throw new XunitException($"slot 1 could not be saved: {why}");
                return File.ReadAllText(store.PathOf(1));
            }
            void Reload() => net = store.Read(1, out _) ?? throw new XunitException("slot 1 could not be read back");
            void FastForward(int ticks)
            {
                for (int i = 0; i < ticks; i++)
                {
                    net.Tick();
                    if (i % 60 == 0) net.DrainEffects();
                }
            }
            var failures = new List<string>();
            foreach (var p in SaveCompare.POINTS)
            {
                string why = SaveCompare.Reach(p, net, new GameCommands(() => net.Active), FastForward, id => net.SwitchTo(id));
                if (why != null) throw new XunitException($"{p.name}: {why}");
                var r = SaveCompare.RoundTrip(Save, Reload);
                if (r.reload.Count > 0) failures.Add($"{p.name}, the first reload:\n    " + string.Join("\n    ", r.reload));
                if (r.secondReload.Count > 0) failures.Add($"{p.name}, the second reload:\n    " + string.Join("\n    ", r.secondReload));
            }
            Assert.Equal(2, net.States.Count);
            Assert.Equal(2, net.Active.state.day);
            if (failures.Count > 0) throw new XunitException(string.Join("\n", failures));
        }
    }
}
