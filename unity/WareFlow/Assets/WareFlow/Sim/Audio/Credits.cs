using System.Collections.Generic;

namespace WareFlow.Sim.Audio
{
    /// <summary>One recording a sample is made from.</summary>
    public sealed class SoundSource
    {
        public string title;
        public string author;
        public string license;
        public string link;

        public SoundSource(string title, string author, string license, string link)
        {
            this.title = title;
            this.author = author;
            this.license = license;
            this.link = link;
        }
    }

    /// <summary>A sample file, its own licence and the recordings it is made from.</summary>
    public sealed class SoundCredit
    {
        /// <summary>Sample file name without extension.</summary>
        public string file;
        /// <summary>Licence of the sample file itself.</summary>
        public string license;
        public IReadOnlyList<SoundSource> sources;

        public SoundCredit(string file, string license, params SoundSource[] sources)
        {
            this.file = file;
            this.license = license;
            this.sources = sources;
        }
    }

    /// <summary>
    /// Where every sound sample comes from and its licence (the original `audio/credits.ts`, generated there by
    /// scripts/build-audio.py; Resources/Audio/CREDITS.md has the edits). Keep the two in step with the original's.
    /// </summary>
    public static class Credits
    {
        const string KENNEY = "https://kenney.nl/assets/interface-sounds";
        const string ADAFRUIT = "https://github.com/adafruit/Adafruit-Sound-Samples";
        const string BELL = "https://freesound.org/people/AlaskaRobotics/sounds/221515/";

        public static readonly IReadOnlyList<SoundCredit> SOUND_CREDITS = new[]
        {
            new SoundCredit("click", "CC0 1.0", new SoundSource("Interface Sounds: click_005", "Kenney", "CC0 1.0", KENNEY)),
            new SoundCredit("chime", "CC0 1.0", new SoundSource("Bell (Sonic Pi sample perc_bell)", "AlaskaRobotics", "CC0 1.0", BELL)),
            new SoundCredit("success", "CC0 1.0", new SoundSource("Bell (Sonic Pi sample perc_bell)", "AlaskaRobotics", "CC0 1.0", BELL)),
            new SoundCredit("warning", "CC0 1.0", new SoundSource("Interface Sounds: error_006", "Kenney", "CC0 1.0", KENNEY)),
            new SoundCredit("cash", "CC0 1.0", new SoundSource("Cash register (Sonic Pi sample perc_till)", "Zott820", "CC0 1.0", "https://freesound.org/people/Zott820/sounds/209578/")),
            new SoundCredit("load-clunk", "CC0 1.0", new SoundSource("Warehouse: pallet", "Adafruit Industries", "CC0 1.0", ADAFRUIT)),
            new SoundCredit("reverse-beep", "CC BY-SA 4.0", new SoundSource("Reversing beeper (Freesound #459993)", "florianreichelt", "CC0 1.0", "https://freesound.org/people/florianreichelt/sounds/459993/")),
            new SoundCredit("dock-door", "CC0 1.0", new SoundSource("A drawer rolling (sounds of adafruit: drawer_roll)", "Adafruit Industries", "CC0 1.0", ADAFRUIT)),
            new SoundCredit("fork-lift", "CC0 1.0", new SoundSource("A lift motor (sounds of adafruit: elevator)", "Adafruit Industries", "CC0 1.0", ADAFRUIT)),
            new SoundCredit("scan", "CC0 1.0",
                new SoundSource("Interface Sounds: confirmation_001", "Kenney", "CC0 1.0", KENNEY),
                new SoundSource("Shipping: label print", "Adafruit Industries", "CC0 1.0", ADAFRUIT)),
            new SoundCredit("rack-clunk", "CC0 1.0", new SoundSource("Warehouse: wire deck", "Adafruit Industries", "CC0 1.0", ADAFRUIT)),
            new SoundCredit("breakdown", "CC0 1.0", new SoundSource("Car breaks down", "m1a2t3z4", "CC0 1.0", "https://freesound.org/people/m1a2t3z4/sounds/112212/")),
            new SoundCredit("engine-idle", "CC0 1.0", new SoundSource("Truck engine", "Joseph Sardin (BigSoundBank)", "CC0 1.0", "https://bigsoundbank.com/detail-1145-truck-engine.html")),
            new SoundCredit("forklift-motor", "CC0 1.0", new SoundSource("Industrial/Factory Fans", "IanStarGem", "CC0 1.0", "https://freesound.org/people/IanStarGem/sounds/269594/")),
            new SoundCredit("yard-ambience", "CC BY-SA 4.0",
                new SoundSource("Outdoor ambience, cloudy autumn day (Freesound #128940)", "Apostolinkyyti", "CC0 1.0", "https://freesound.org/people/Apostolinkyyti/sounds/128940/"),
                new SoundSource("AMBLM air conditioner rumble loop", "LudwigMueller", "CC0 1.0", "https://freesound.org/people/LudwigMueller/sounds/202517/")),
            // the site's life (scripts/build-audio-life.py; cut for CC-Sounds, whose collection is CC BY-SA 4.0)
            new SoundCredit("birds-day", "CC BY-SA 4.0", new SoundSource("Sunny spring day, birdsong (Freesound #574108)", "Modding", "CC0 1.0", "https://freesound.org/people/Modding/sounds/574108/")),
            new SoundCredit("night-ambience", "CC BY-SA 4.0", new SoundSource("Cloudy night outdoors (Freesound #259987)", "beambot", "CC0 1.0", "https://freesound.org/people/beambot/sounds/259987/")),
            new SoundCredit("cab-door", "CC BY-SA 4.0", new SoundSource("Closing a car door (Freesound #208695)", "monotraum", "CC0 1.0", "https://freesound.org/people/monotraum/sounds/208695/")),
            // the road's traffic (scripts/build-audio-traffic.py; BigSoundBank's recordings are CC0)
            new SoundCredit("car-pass", "CC0 1.0", new SoundSource("Car passing 50km/h #3 (BigSoundBank #2987)", "Joseph Sardin (BigSoundBank)", "CC0 1.0", "https://bigsoundbank.com/car-passing-50km-h-3-s2987.html")),
            new SoundCredit("car-pass-2", "CC0 1.0", new SoundSource("Car passing 50km/h #12 (BigSoundBank #2996)", "Joseph Sardin (BigSoundBank)", "CC0 1.0", "https://bigsoundbank.com/car-passing-50km-h-12-s2996.html")),
            new SoundCredit("lorry-pass", "CC0 1.0", new SoundSource("Truck, passage 50km/h #1 (BigSoundBank #2999)", "Joseph Sardin (BigSoundBank)", "CC0 1.0", "https://bigsoundbank.com/truck-passage-50km-h-1-s2999.html")),
            new SoundCredit("road-distant", "CC0 1.0", new SoundSource("Highway (BigSoundBank #0122)", "Joseph Sardin (BigSoundBank)", "CC0 1.0", "https://bigsoundbank.com/highway-s0122.html")),
            // world pass 5 (scripts/build-audio-world5.py; BigSoundBank's recordings are CC0)
            new SoundCredit("gulls", "CC0 1.0", new SoundSource("Gulls on the Harbor (BigSoundBank #2573)", "Joseph Sardin (BigSoundBank)", "CC0 1.0", "https://bigsoundbank.com/gulls-on-the-harbor-s2573.html")),
            new SoundCredit("break-chatter", "CC0 1.0", new SoundSource("Small Restaurant Conversations (BigSoundBank #3542)", "Joseph Sardin & Axeline T. (BigSoundBank)", "CC0 1.0", "https://bigsoundbank.com/small-restaurant-conversations-s3542.html")),
        };
    }
}
