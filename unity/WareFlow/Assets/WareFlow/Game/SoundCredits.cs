using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using WareFlow.Sim.Audio;
using WareFlow.Sim.UiModel;

namespace WareFlow.Game
{
    /// <summary>
    /// Who recorded each sound, with licences (the original Settings card's SoundCredits; the files list their edits in
    /// Resources/Audio/CREDITS.md): a closed disclosure under the Sound settings, each sample with its recordings, their
    /// authors linked to the source pages, and the sample's own licence where it is not CC0.
    /// </summary>
    public static class SoundCreditsView
    {
        static readonly Dictionary<string, string> SOUND_LABEL = new Dictionary<string, string>
        {
            ["click"] = "Click",
            ["chime"] = "Chime",
            ["success"] = "Success",
            ["warning"] = "Warning",
            ["cash"] = "Cash register",
            ["load-clunk"] = "Pallet clunk",
            ["reverse-beep"] = "Reversing beeper",
            ["dock-door"] = "Dock doors",
            ["fork-lift"] = "Forklift mast",
            ["scan"] = "Scanner and label printer",
            ["rack-clunk"] = "Rack clunk",
            ["breakdown"] = "Forklift breakdown",
            ["engine-idle"] = "Truck engines",
            ["forklift-motor"] = "Forklift motors",
            ["yard-ambience"] = "Yard ambience",
        };

        public static VisualElement Build()
        {
            var box = Disclosure("Sound credits");
            var list = box.contentContainer;
            // .credits b (bold Ink800), its lines with the authors linked in Blue700, and small print in Ink400
            string linkHex = "#" + ColorUtility.ToHtmlStringRGB(Theme.Blue700);
            bool first = true;
            foreach (var c in Credits.SOUND_CREDITS)
            {
                var li = new VisualElement();
                if (!first) li.style.marginTop = 6;
                first = false;
                li.Add(Ui.T(SOUND_LABEL.TryGetValue(c.file, out var label) ? label : c.file, Theme.FsCaption, Theme.Ink800, true));
                foreach (var src in c.sources)
                {
                    // the author is a link to where the recording is published
                    var line = Ui.T($"{src.title} by <link=\"{src.link}\"><color={linkHex}><u>{src.author}</u></color></link> ({src.license})", Theme.FsCaption, Theme.Ink500);
                    line.enableRichText = true;
                    line.RegisterCallback<UnityEngine.UIElements.Experimental.PointerUpLinkTagEvent>(e => Application.OpenURL(e.linkID));
                    li.Add(line);
                }
                if (c.license != "CC0 1.0") li.Add(Ui.T($"This sample: {c.license}", Theme.FsXs, Theme.Ink400));
                list.Add(li);
            }
            return box;
        }

        /// <summary>A closed credits disclosure as the Settings card draws them (Sound credits, Upscaler credits), its list in contentContainer.</summary>
        public static Foldout Disclosure(string title)
        {
            // SettingsMenu .credits: 12 px Ink500 text under a disclosure whose summary is semibold Ink600, blue under the pointer
            var box = new Foldout { text = title, value = false };
            box.style.marginTop = 2;
            box.style.marginBottom = 2;
            box.style.color = Theme.Ink500;
            box.style.fontSize = Theme.FsCaption;
            var toggle = box.Q<Toggle>();
            if (toggle != null)
            {
                toggle.style.marginLeft = 0;
                toggle.style.marginRight = 0;
                toggle.style.marginTop = 0;
                toggle.style.marginBottom = 0;
                toggle.style.minHeight = 24;
                toggle.style.alignSelf = Align.FlexStart;
                var input = toggle.Q(className: Foldout.inputUssClassName);
                if (input != null) input.style.backgroundColor = Color.clear;
                var mark = toggle.Q(className: Foldout.checkmarkUssClassName);
                var text = toggle.Q(className: Foldout.textUssClassName);
                if (text != null)
                {
                    Theme.Weight(text, 600);
                    text.style.fontSize = Theme.FsCaption;
                }
                void Paint(bool hover)
                {
                    var ink = hover ? Theme.Blue700 : Theme.Ink600;
                    toggle.style.color = ink;
                    if (text != null) text.style.color = ink;
                    if (mark != null) mark.style.unityBackgroundImageTintColor = ink;
                }
                Paint(false);
                toggle.RegisterCallback<PointerEnterEvent>(_ => Paint(true));
                toggle.RegisterCallback<PointerLeaveEvent>(_ => Paint(false));
            }
            var list = box.contentContainer;
            list.style.marginLeft = 0;
            list.style.marginTop = 2;
            list.style.maxWidth = 300;
            return box;
        }
    }

    /// <summary>
    /// The upscalers' credits under the Upscaling settings, as the Sound credits are drawn: NVIDIA DLSS (whose licence
    /// asks games that use it to credit it), AMD FSR 2, and URP's own STP and FSR 1. Words only: NVIDIA's and AMD's
    /// logos need their owners' approval. The full notices are THIRD-PARTY-NOTICES.txt beside the exe (section 7).
    /// </summary>
    public static class UpscalerCreditsView
    {
        public static VisualElement Build()
        {
            var box = SoundCreditsView.Disclosure("Upscaler credits");
            var list = box.contentContainer;
            void Item(string name, string line, bool first = false)
            {
                var li = new VisualElement();
                if (!first) li.style.marginTop = 6;
                li.Add(Ui.T(name, Theme.FsCaption, Theme.Ink800, true));
                li.Add(Ui.T(line, Theme.FsCaption, Theme.Ink500));
                list.Add(li);
            }
            Item("NVIDIA DLSS", "Deep Learning Super Sampling 4.5, copyright NVIDIA Corporation, under the NVIDIA RTX SDKs licence. NVIDIA, GeForce RTX and DLSS are trademarks of NVIDIA Corporation.", true);
            Item("AMD FidelityFX Super Resolution 2", "Copyright Advanced Micro Devices, Inc., under the MIT licence. AMD, FidelityFX and FSR are trademarks of Advanced Micro Devices, Inc.");
            Item("Unity STP and AMD FSR 1", "Part of Unity's Universal Render Pipeline.");
            list.Add(Ui.T("The full notices are in THIRD-PARTY-NOTICES.txt beside WareFlow.exe.", Theme.FsXs, Theme.Ink400));
            return box;
        }
    }
}
