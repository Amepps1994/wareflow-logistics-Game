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
            ["engine-idle"] = "Truck engines",
            ["forklift-motor"] = "Forklift motors",
            ["yard-ambience"] = "Yard ambience",
        };

        public static VisualElement Build()
        {
            var box = new Foldout { text = "Sound credits", value = false };
            box.style.marginTop = 6;
            box.style.marginBottom = 2;
            box.style.color = Ui.Muted;
            box.style.fontSize = 12;
            var toggle = box.Q<Toggle>();
            if (toggle != null)
            {
                toggle.style.unityFontStyleAndWeight = FontStyle.Bold;
                toggle.style.marginLeft = 0;
            }
            var list = box.contentContainer;
            list.style.marginLeft = 0;
            list.style.maxWidth = 300;
            string linkHex = "#" + ColorUtility.ToHtmlStringRGB(Ui.ToneColor(Tone.info));
            foreach (var c in Credits.SOUND_CREDITS)
            {
                var li = new VisualElement();
                li.style.marginTop = 6;
                li.Add(Ui.T(SOUND_LABEL.TryGetValue(c.file, out var label) ? label : c.file, 11, Ui.Ink, true));
                foreach (var src in c.sources)
                {
                    // the author is a link to where the recording is published
                    var line = Ui.T($"{src.title} by <link=\"{src.link}\"><color={linkHex}><u>{src.author}</u></color></link> ({src.license})", 11, Ui.Muted);
                    line.enableRichText = true;
                    line.RegisterCallback<UnityEngine.UIElements.Experimental.PointerUpLinkTagEvent>(e => Application.OpenURL(e.linkID));
                    li.Add(line);
                }
                if (c.license != "CC0 1.0") li.Add(Ui.T($"This sample: {c.license}", 10, Ui.Faint));
                list.Add(li);
            }
            return box;
        }
    }
}
