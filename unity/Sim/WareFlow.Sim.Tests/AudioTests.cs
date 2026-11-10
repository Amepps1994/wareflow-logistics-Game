using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using WareFlow.Sim.Audio;
using WareFlow.Sim.Layout;
using Xunit;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The sound's pure half (Sim/Audio: the soundscape, the samples table and the credits), as the original
    /// tests/audio.test.ts checks it: what is heard where, the voices, panning, rain and roof, the conveyors, the loop
    /// windows, and that every sample is in Resources/Audio with its credits.
    /// </summary>
    public class AudioTests
    {
        static T Clone<T>(T value) => Json.Parse<T>(Json.Stringify(value));

        static GameState Opening(int seed = 7, bool unit = false) => InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = seed, unit = unit });

        static Truck Template() => Opening().trucks.Values.First();

        /// <summary>A state with no vehicles, plus one truck (status, centre) if asked.</summary>
        static GameState Scene(TruckStatus? status = null, double x = 0, double z = 0)
        {
            var s = Opening();
            var template = s.trucks.Values.First();
            s.trucks = new OrderedMap<Truck>();
            s.forklifts = new OrderedMap<Forklift>();
            if (status != null)
            {
                var t = Clone(template);
                t.id = "TRK-T";
                t.spawned = true;
                t.status = status.Value;
                t.pts = new List<Vec2> { new Vec2(x + 2, z), new Vec2(x - 2, z) };
                s.trucks[t.id] = t;
            }
            return s;
        }

        static ListenerView View(double x = 0, double z = 0, double zoom = 1.12) => new ListenerView { x = x, z = z, zoom = zoom };

        /// <summary>A scene with several trucks at given places and statuses.</summary>
        static GameState Fleet(params (TruckStatus status, double x, double z, double speed)[] trucks)
        {
            var s = Scene();
            var template = Template();
            for (int i = 0; i < trucks.Length; i++)
            {
                var t = Clone(template);
                t.id = $"TRK-{i}";
                t.spawned = true;
                t.status = trucks[i].status;
                t.speed = trucks[i].speed;
                t.pts = new List<Vec2> { new Vec2(trucks[i].x + 2, trucks[i].z), new Vec2(trucks[i].x - 2, trucks[i].z) };
                s.trucks[t.id] = t;
            }
            return s;
        }

        [Fact]
        public void AnEmptyYardHasOnlyTheBackgroundAmbience()
        {
            var lv = Soundscape.LoopLevels(Scene(), View(), false);
            Assert.Equal(0, lv.engine);
            Assert.Equal(0, lv.forklift);
            Assert.True(lv.ambience > 0.3 && lv.ambience <= 1);
        }

        [Fact]
        public void ATruckIdlingAtTheLookAtPointIsClearlyHeardOneFarAwayIsNot()
        {
            var near = Soundscape.LoopLevels(Scene(TruckStatus.waitingAtGate, 0, 0), View(), false);
            Assert.True(near.engine > 0.45, $"near {near.engine}");
            var far = Soundscape.LoopLevels(Scene(TruckStatus.waitingAtGate, 120, 0), View(), false);
            Assert.Equal(0, far.engine);
            var moving = Soundscape.LoopLevels(Scene(TruckStatus.movingToDock, 0, 0), View(), false);
            Assert.True(moving.engine > near.engine, "a moving truck is louder than an idling one");
            var gone = Soundscape.LoopLevels(Scene(TruckStatus.scheduled, 0, 0), View(), false);
            Assert.Equal(0, gone.engine);
        }

        [Fact]
        public void EngineLevelFallsOffSteadilyWithDistance()
        {
            double prev = double.PositiveInfinity;
            for (int d = 0; d <= 90; d += 5)
            {
                double lv = Soundscape.LoopLevels(Scene(TruckStatus.approaching, d, 0), View(), false).engine;
                Assert.True(lv <= prev + 1e-12, $"not monotonic at {d} m");
                prev = lv;
            }
            Assert.Equal(1, Soundscape.Falloff(0));
            Assert.Equal(1, Soundscape.Falloff(15));
            Assert.Equal(0, Soundscape.Falloff(70));
            Assert.True(Soundscape.Falloff(40) > 0 && Soundscape.Falloff(40) < 1);
        }

        [Fact]
        public void ZoomingInMakesNearbyVehiclesLouderAndTheBackgroundQuieter()
        {
            var s = Scene(TruckStatus.queued, 10, 5);
            var wide = Soundscape.LoopLevels(s, View(0, 0, 0.5), false);
            var close = Soundscape.LoopLevels(s, View(0, 0, 2.4), false);
            Assert.True(close.engine > wide.engine);
            Assert.True(wide.ambience > close.ambience);
            Assert.True(Soundscape.ZoomGain(3.4) > Soundscape.ZoomGain(1.1) && Soundscape.ZoomGain(1.1) > Soundscape.ZoomGain(0.42));
        }

        static GameState Forklifts()
        {
            var s = Opening();
            s.trucks = new OrderedMap<Truck>();
            foreach (var f in s.forklifts.Values)
            {
                f.speed = 0;
                f.prevFork = f.fork;
            }
            return s;
        }

        [Fact]
        public void MovingForkliftsAreHeardParkedOnesAreNot()
        {
            var s = Forklifts();
            var f0 = s.forklifts.Values.First();
            var at = View(f0.x, f0.z, 1.8);
            Assert.Equal(0, Soundscape.LoopLevels(s, at, false).forklift);
            f0.speed = 3;
            Assert.True(Soundscape.LoopLevels(s, at, false).forklift > 0.4);
        }

        [Fact]
        public void PausingSilencesEnginesAndForkliftsButKeepsTheAmbience()
        {
            var lv = Soundscape.LoopLevels(Scene(TruckStatus.movingToDock, 0, 0), View(), true);
            Assert.Equal(0, lv.engine);
            Assert.Equal(0, lv.forklift);
            Assert.True(lv.ambience > 0);
        }

        [Fact]
        public void LevelsNeverLeaveZeroToOneHoweverBusyTheYard()
        {
            var s = Scene();
            var template = Template();
            for (int i = 0; i < 40; i++)
            {
                var t = Clone(template);
                t.id = $"TRK-{i}";
                t.spawned = true;
                t.status = TruckStatus.movingToDock;
                t.pts = new List<Vec2> { new Vec2(i * 0.1, 0) };
                s.trucks[t.id] = t;
            }
            var lv = Soundscape.LoopLevels(s, View(0, 0, 3.4), false);
            foreach (var ch in Samples.LOOP_CHANNELS) Assert.True(lv[ch] >= 0 && lv[ch] <= 1, $"{ch} {lv[ch]}");
        }

        [Fact]
        public void ASoundIsPannedToWhereItIsAcrossTheScreenForTheCamerasYawAndNeverPastTheEdges()
        {
            var v = new ListenerView { x = 0, z = 0, zoom = 1, yaw = Math.PI / 4 };
            // screen-right on the ground is (sin yaw, -cos yaw): east of the look-at point is right, south of it is left
            Assert.True(Soundscape.PanOf(10, 0, v) > 0.1, "east: right");
            Assert.True(Soundscape.PanOf(0, 10, v) < -0.1, "south: left");
            Assert.Equal(0, Soundscape.PanOf(0, 0, v));
            Assert.True(Math.Abs(Soundscape.PanOf(10, 10, v)) < 1e-9, "straight ahead: centre");
            Assert.Equal(1, Soundscape.PanOf(500, 0, v));
            Assert.Equal(-1, Soundscape.PanOf(0, 500, v));
            // turned a quarter, the same point lands the other way across the screen
            Assert.True(Soundscape.PanOf(10, 0, new ListenerView { x = 0, z = 0, zoom = 1, yaw = Math.PI / 4 + Math.PI }) < 0);
            // zoomed in, the stereo field is narrower, so the same offset sits further out
            Assert.True(Math.Abs(Soundscape.PanOf(8, 0, new ListenerView { x = 0, z = 0, zoom = 3, yaw = Math.PI / 4 })) > Math.Abs(Soundscape.PanOf(8, 0, v)));
        }

        [Fact]
        public void TheNearestFewVehiclesGetVoicesOfTheirOwnPannedAndPitchedAndCountForLessInTheBed()
        {
            var s = Fleet(
                (TruckStatus.movingToDock, 4, 0, 6),
                (TruckStatus.queued, -8, 2, 0),
                (TruckStatus.approaching, 30, 0, 9),
                (TruckStatus.leaving, 50, 10, 8),
                (TruckStatus.movingToDock, 55, 0, 4));
            var sc = Soundscape.Of(s, View(0, 0, 1.12), false);
            var engines = sc.voices.Where(v => v.kind == VoiceKind.engine).ToList();
            Assert.Equal(SOUNDSCAPE.voices, engines.Count);
            Assert.Equal("TRK-0", engines[0].id);
            for (int i = 1; i < engines.Count; i++) Assert.True(engines[i].gain <= engines[i - 1].gain, "in falling order of gain");
            Assert.All(engines, v => Assert.True(v.gain > 0 && v.gain <= 1 && v.pan >= -1 && v.pan <= 1));
            var moving = engines.First(v => v.id == "TRK-0");
            var idling = engines.First(v => v.id == "TRK-1");
            Assert.True(moving.pitch > idling.pitch, "a moving engine runs higher than an idling one");
            Assert.True(Soundscape.EnginePitch(TruckStatus.approaching, 9) > Soundscape.EnginePitch(TruckStatus.approaching, 2), "faster is higher");
            Assert.True(Soundscape.ForkliftPitch(3, false) > Soundscape.ForkliftPitch(0, true) && Soundscape.ForkliftPitch(0, false) == 1);
            // the bed keeps the distant mass but turns down what has a voice
            var bed = Soundscape.LoopLevels(s, View(0, 0, 1.12), false);
            Assert.True(sc.levels.engine > 0 && sc.levels.engine < bed.engine, $"bed {sc.levels.engine} under {bed.engine}");
            Assert.Equal(bed.ambience, sc.levels.ambience);
            // far trucks and paused games have no voices
            Assert.Empty(Soundscape.Of(Fleet((TruckStatus.approaching, 120, 0, 9)), View(), false).voices);
            Assert.Empty(Soundscape.Of(s, View(), true).voices);
            Assert.Equal(0, Soundscape.Of(s, View(), true).levels.engine);
        }

        [Fact]
        public void AForkliftAtWorkGetsAVoiceAtItsOwnPlaceAndAParkedOneNone()
        {
            var s = Forklifts();
            var f0 = s.forklifts.Values.First();
            var at = View(f0.x, f0.z, 1.8);
            Assert.Empty(Soundscape.Of(s, at, false).voices);
            f0.speed = 2.5;
            var voices = Soundscape.Of(s, at, false).voices;
            Assert.NotEmpty(voices);
            var v = voices[0];
            Assert.True(v.kind == VoiceKind.forklift && v.id == f0.id && v.gain > 0.4 && v.pitch > 1, $"voice {v.kind} {v.id} {v.gain} {v.pitch}");
            Assert.Equal(0, v.pan);
        }

        /// <summary>The Unity project's sounds folder, found from the test's own folder upwards.</summary>
        static string AudioDir()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var p = Path.Combine(dir.FullName, "unity", "WareFlow", "Assets", "WareFlow", "Resources", "Audio");
                if (Directory.Exists(p)) return p;
                dir = dir.Parent;
            }
            throw new Xunit.Sdk.XunitException("Resources/Audio not found above " + AppContext.BaseDirectory);
        }

        [Fact]
        public void EverySoundAndLoopHasASampleFileInResourcesAudio()
        {
            foreach (SoundId id in Enum.GetValues(typeof(SoundId))) Assert.True(Samples.SOUND_FILES.ContainsKey(id), $"no file for {id}");
            foreach (var ch in Samples.LOOP_CHANNELS) Assert.True(Samples.LOOP_SECONDS[ch] > 0);
            var dir = AudioDir();
            foreach (var f in Samples.SampleFiles())
            {
                var p = Path.Combine(dir, f + ".mp3");
                Assert.True(File.Exists(p), $"missing {p}");
                Assert.True(new FileInfo(p).Length > 500, $"{p} looks empty");
            }
        }

        static readonly Regex LICENCE = new Regex(@"^(CC0 1\.0|CC BY(-SA)? \d\.\d)$");

        [Fact]
        public void EverySampleCreditsItsRecordingsWithLicencesAndLinks()
        {
            Assert.Equal(Samples.SampleFiles().OrderBy(f => f, StringComparer.Ordinal), Credits.SOUND_CREDITS.Select(c => c.file).OrderBy(f => f, StringComparer.Ordinal));
            foreach (var c in Credits.SOUND_CREDITS)
            {
                Assert.Matches(LICENCE, c.license);
                Assert.NotEmpty(c.sources);
                foreach (var s in c.sources)
                {
                    Assert.False(string.IsNullOrEmpty(s.title) || string.IsNullOrEmpty(s.author), $"{c.file}: source without title or author");
                    Assert.Matches(LICENCE, s.license);
                    Assert.StartsWith("https://", s.link);
                }
            }
            var md = File.ReadAllText(Path.Combine(AudioDir(), "CREDITS.md"));
            foreach (var c in Credits.SOUND_CREDITS) Assert.True(md.Contains($"## {c.file}.mp3 ({c.license})"), $"CREDITS.md lacks {c.file}");
        }

        [Fact]
        public void TheSitesLifeLoopsAreAsLongAsTheirBuildCutsThemAndEveryLifeFileIsCredited()
        {
            // scripts/build-audio-life.py makes the birdsong, the night and the cab door (realism pass)
            var dir = new DirectoryInfo(AudioDir());
            string py = null;
            for (var d = dir; d != null; d = d.Parent)
            {
                var p = Path.Combine(d.FullName, "scripts", "build-audio-life.py");
                if (File.Exists(p))
                {
                    py = File.ReadAllText(p);
                    break;
                }
            }
            foreach (var f in Samples.LIFE_FILES) Assert.Contains(f, Samples.SampleFiles());
            foreach (var f in Samples.LIFE_LOOP_SECONDS.Keys) Assert.Contains(f, Samples.LIFE_FILES);
            if (py == null) return;
            var m = Regex.Match(py, @"^LOOP = \{([^}]*)\}", RegexOptions.Multiline);
            Assert.True(m.Success, "LOOP not found in scripts/build-audio-life.py");
            var built = new Dictionary<string, double>();
            foreach (Match g in Regex.Matches(m.Groups[1].Value, @"'(\w+)': ([\d.]+)")) built[g.Groups[1].Value] = double.Parse(g.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal(built["birds"], Samples.LIFE_LOOP_SECONDS["birds-day"]);
            Assert.Equal(built["night"], Samples.LIFE_LOOP_SECONDS["night-ambience"]);
        }

        [Fact]
        public void TheRoadsTrafficSoundsAreCutAsTheGamePlaysThem()
        {
            // scripts/build-audio-traffic.py makes the pass-bys and the distant road (world pass)
            string py = null;
            for (var d = new DirectoryInfo(AudioDir()); d != null; d = d.Parent)
            {
                var p = Path.Combine(d.FullName, "scripts", "build-audio-traffic.py");
                if (File.Exists(p))
                {
                    py = File.ReadAllText(p);
                    break;
                }
            }
            foreach (var f in Samples.TRAFFIC_FILES) Assert.Contains(f, Samples.SampleFiles());
            foreach (var f in Samples.TRAFFIC_LOOP_SECONDS.Keys) Assert.Contains(f, Samples.TRAFFIC_FILES);
            foreach (var f in Samples.TRAFFIC_PASS_PEAK.Keys) Assert.Contains(f, Samples.TRAFFIC_FILES);
            if (py == null) return;
            Dictionary<string, double> Read(string name)
            {
                var m = Regex.Match(py, $@"^{name} = \{{([^}}]*)\}}", RegexOptions.Multiline);
                Assert.True(m.Success, $"{name} not found in scripts/build-audio-traffic.py");
                var o = new Dictionary<string, double>();
                foreach (Match g in Regex.Matches(m.Groups[1].Value, @"'([\w-]+)': ([\d.]+)")) o[g.Groups[1].Value] = double.Parse(g.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
                return o;
            }
            var peak = Read("PEAK");
            Assert.Equal(peak.Count, Samples.TRAFFIC_PASS_PEAK.Count);
            foreach (var kv in Samples.TRAFFIC_PASS_PEAK) Assert.Equal(peak[kv.Key], kv.Value);
            Assert.Equal(Read("LOOP")["road"], Samples.TRAFFIC_LOOP_SECONDS["road-distant"]);
        }

        [Fact]
        public void WorldPassFiveLoopsAreCutAsTheGamePlaysThemAndCredited()
        {
            // scripts/build-audio-world5.py makes the gulls and the break area's talk (world pass 5)
            string py = null;
            for (var d = new DirectoryInfo(AudioDir()); d != null; d = d.Parent)
            {
                var p = Path.Combine(d.FullName, "scripts", "build-audio-world5.py");
                if (File.Exists(p))
                {
                    py = File.ReadAllText(p);
                    break;
                }
            }
            foreach (var f in Samples.WORLD5_FILES)
            {
                Assert.Contains(f, Samples.SampleFiles());
                Assert.Contains(Credits.SOUND_CREDITS, c => c.file == f);
            }
            foreach (var f in Samples.WORLD5_LOOP_SECONDS.Keys) Assert.Contains(f, Samples.WORLD5_FILES);
            if (py == null) return;
            var m = Regex.Match(py, @"^LOOP = \{([^}]*)\}", RegexOptions.Multiline);
            Assert.True(m.Success, "LOOP not found in scripts/build-audio-world5.py");
            var built = new Dictionary<string, double>();
            foreach (Match g in Regex.Matches(m.Groups[1].Value, @"'(\w+)': ([\d.]+)")) built[g.Groups[1].Value] = double.Parse(g.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal(built["gulls"], Samples.WORLD5_LOOP_SECONDS["gulls"]);
            Assert.Equal(built["chatter"], Samples.WORLD5_LOOP_SECONDS["break-chatter"]);
        }

        [Fact]
        public void LoopLengthsMatchWhatTheAudioBuildCuts()
        {
            // the original's scripts/build-audio.py, beside unity/ in the repository
            var dir = new DirectoryInfo(AudioDir());
            string py = null;
            for (var d = dir; d != null; d = d.Parent)
            {
                var p = Path.Combine(d.FullName, "scripts", "build-audio.py");
                if (File.Exists(p))
                {
                    py = File.ReadAllText(p);
                    break;
                }
            }
            if (py == null) return; // a copy of unity/ on its own: nothing to check against
            var m = Regex.Match(py, @"^LOOP = \{([^}]*)\}", RegexOptions.Multiline);
            Assert.True(m.Success, "LOOP not found in scripts/build-audio.py");
            var built = new Dictionary<string, double>();
            foreach (Match g in Regex.Matches(m.Groups[1].Value, @"'(\w+)': ([\d.]+)")) built[g.Groups[1].Value] = double.Parse(g.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
            // the rain, the roof and the conveyor are made in the game (Game/SoundSynth.cs), not cut from a recording
            var recorded = new Dictionary<string, double>();
            foreach (var ch in Samples.LOOP_CHANNELS) if (Samples.LOOP_FILES[ch] != null) recorded[ch.ToString()] = Samples.LOOP_SECONDS[ch];
            Assert.Equal(recorded.OrderBy(p => p.Key), built.OrderBy(p => p.Key));
            Assert.Null(Samples.LOOP_FILES[LoopChannel.rain]);
            Assert.DoesNotContain(Samples.SampleFiles(), f => f.Contains("rain"));
        }

        [Fact]
        public void LoopWindowsSkipMp3PrimingAndPaddingOnlyWhenTheyAreThere()
        {
            Assert.Null(Samples.LoopWindow(3, 3, false)); // gapless decode: loop the whole buffer
            var pad = Samples.LoopWindow(3.03, 3, false).Value; // padding at the end only
            Assert.Equal(0, pad.start);
            Assert.Equal(3, pad.end);
            var w = Samples.LoopWindow(3.055, 3, true).Value; // priming at the start too
            Assert.True(Math.Abs(w.start - Samples.MP3_PRIMING) < 1e-9 && Math.Abs(w.end - (Samples.MP3_PRIMING + 3)) < 1e-9);
            Assert.Null(Samples.LoopWindow(7.5, 3, true)); // a replaced recording of another length loops whole
        }

        [Fact]
        public void AQuietHeadIsToldFromALoudOne()
        {
            const int rate = 44100;
            // a second of stereo, interleaved, whose first 1105 frames (the MP3 priming) are near-silence
            var data = new float[rate * 2];
            for (int i = 0; i < data.Length; i++) data[i] = i < 2 * 1105 ? 0.0005f * (float)Math.Sin(i) : 0.5f * (float)Math.Sin(i * 0.05);
            Assert.True(Samples.QuietHead(data, 2, rate));
            for (int i = 0; i < 2 * 1105; i++) data[i] = 0.5f * (float)Math.Sin(i * 0.05);
            Assert.False(Samples.QuietHead(data, 2, rate));
        }

        [Fact]
        public void RainOnTheYardGivesWayToTheDrummingOnTheRoofAsTheViewGoesInsideAndAPauseDoesNotStopTheSky()
        {
            var s = Opening(20481);
            ListenerView V(double indoor) => new ListenerView { x = 0, z = 0, zoom = 1, indoor = indoor };
            var outside = Soundscape.LoopLevels(s, V(0), false, 1);
            var inside = Soundscape.LoopLevels(s, V(1), false, 1);
            Assert.True(outside.rain > inside.rain, "less of the yard rain inside");
            Assert.True(inside.roof > outside.roof, "more of the roof inside");
            Assert.True(Math.Abs(outside.roof - SOUNDSCAPE.roofOutdoor) < 1e-9, "a little of the roof from outside");
            Assert.True(Math.Abs(inside.rain - 0.9 * SOUNDSCAPE.rainIndoor) < 1e-9, "and a little of the yard from inside");
            // halfway in, halfway between
            var half = Soundscape.LoopLevels(s, V(0.5), false, 1);
            Assert.True(half.roof > outside.roof && half.roof < inside.roof && half.rain < outside.rain && half.rain > inside.rain);
            // no rain, no roof; paused, the rain carries on
            var dry = Soundscape.LoopLevels(s, V(1), false, 0);
            Assert.Equal(0, dry.rain);
            Assert.Equal(0, dry.roof);
            var paused = Soundscape.LoopLevels(s, V(1), true, 1);
            Assert.Equal(inside.roof, paused.roof);
            Assert.Equal(0, paused.conveyor);
        }

        [Fact]
        public void TheConveyorLoopFollowsLoadsMovingOnTheLinesNearTheViewNeverLouderThanItsCapSilentWhenTheyStand()
        {
            var s = Opening(20481, unit: true);
            var docks = Conveyors.ConveyorDocks(s.docks);
            Assert.NotEmpty(docks);
            var net = Conveyors.ConveyorNetOf(Site.GetLayout(s), docks);
            var seg = net.segments[net.feeder[docks[0]]];
            var sku = s.pallets.Values.First().sku;
            var where = Conveyors.PointAt(seg, 2);
            var view = new ListenerView { x = where.x, z = where.z, zoom = 1.4 };
            Assert.Equal(0, Soundscape.ConveyorLevel(s, view));
            PalletOnConveyor On(double at, double was) => new PalletOnConveyor { dockId = docks[0], seg = seg.id, s = at, ps = was, lane = null, held = 0 };
            var p = Factories.CreatePallet(s, sku, On(2.05, 2));
            double one = Soundscape.ConveyorLevel(s, view);
            Assert.True(one > 0, "a moving load is heard");
            p.loc = On(2.05, 2.05);
            Assert.Equal(0, Soundscape.ConveyorLevel(s, view));
            // a hub's worth of moving loads: louder, but held to the cap
            for (int k = 0; k < 60; k++) Factories.CreatePallet(s, sku, On(1 + k * 0.01 + 0.05, 1 + k * 0.01));
            double many = Soundscape.ConveyorLevel(s, view);
            Assert.True(many > one && many <= SOUNDSCAPE.conveyorMax + 1e-9, $"capped ({many:0.00})");
            Assert.Equal(0, Soundscape.ConveyorLevel(s, new ListenerView { x = where.x + 200, z = where.z, zoom = 1 }));
            Assert.Null(Samples.LOOP_FILES[LoopChannel.roof]);
            Assert.Null(Samples.LOOP_FILES[LoopChannel.conveyor]);
            Assert.DoesNotContain(Samples.SampleFiles(), f => f.Contains("roof") || f.Contains("conveyor"));
        }
    }
}
