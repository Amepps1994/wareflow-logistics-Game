using UnityEngine;
using UnityEngine.UIElements;
using WareFlow.Sim.UiModel;

namespace WareFlow.Game
{
    /// <summary>
    /// The original HUD's design tokens (src/styles/tokens.css and ui/primitives.module.css): light glass panels, ink-blue
    /// text, the blue that matches the warehouse cladding, the status colours, radii, the type scale by role, and the
    /// Barlow typefaces at their weights. Every HUD colour, size and font comes from here.
    /// </summary>
    public static class Theme
    {
        static Color H(string hex) => Palette.Hex(hex);

        // ---- ink (text and lines) ---------------------------------------------------------------------------------------
        public static readonly Color Ink900 = H("#14203b");
        public static readonly Color Ink800 = H("#1e2a4a");
        public static readonly Color Ink700 = H("#2d3a5c");
        public static readonly Color Ink600 = H("#45527a");
        public static readonly Color Ink500 = H("#5b6785");
        /// <summary>Secondary text: 4.5:1 or more on white and on every panel tint down to Ink100.</summary>
        public static readonly Color Ink400 = H("#606b89");
        public static readonly Color Ink300 = H("#a7b0c6");
        public static readonly Color Ink200 = H("#d4dae8");
        public static readonly Color Ink150 = H("#e1e6f0");
        public static readonly Color Ink100 = H("#e9edf5");
        public static readonly Color Ink50 = H("#f4f6fb");

        // ---- paper ------------------------------------------------------------------------------------------------------
        public static readonly Color Paper = Color.white;
        /// <summary>The panels' glass: white at 94 %.</summary>
        public static readonly Color PaperGlass = new Color(1, 1, 1, 0.94f);
        public static readonly Color WorldBg = H("#eef0ee");
        /// <summary>The hairline round panels and cards: ink at 8 %.</summary>
        public static readonly Color Hairline = new Color(20 / 255f, 32 / 255f, 59 / 255f, 0.08f);
        /// <summary>The dim behind a dialog.</summary>
        public static readonly Color Scrim = new Color(20 / 255f, 32 / 255f, 59 / 255f, 0.32f);

        // ---- blue (the interface's own colour) --------------------------------------------------------------------------
        public static readonly Color Blue800 = H("#15308f");
        public static readonly Color Blue700 = H("#1a3cb0");
        public static readonly Color Blue600 = H("#2554e8");
        public static readonly Color Blue500 = H("#3b6cf0");
        public static readonly Color Blue300 = H("#8fb1ff");
        public static readonly Color Blue200 = H("#c4d3ff");
        public static readonly Color Blue100 = H("#e7edff");
        public static readonly Color Blue50 = H("#f3f6ff");

        // ---- status ------------------------------------------------------------------------------------------------------
        public static readonly Color Green800 = H("#0d5c3a");
        public static readonly Color Green700 = H("#11744a");
        public static readonly Color Green600 = H("#178a57");
        public static readonly Color Green500 = H("#1f9d62");
        public static readonly Color Green100 = H("#ddf3e7");
        public static readonly Color Green50 = H("#f0faf4");

        public static readonly Color Amber700 = H("#915400");
        public static readonly Color Amber600 = H("#b56a00");
        public static readonly Color Amber500 = H("#f0a020");
        public static readonly Color Amber100 = H("#fff0d4");
        public static readonly Color Amber50 = H("#fff9ec");

        public static readonly Color Red700 = H("#a82a21");
        public static readonly Color Red500 = H("#e0483e");
        public static readonly Color Red100 = H("#fde5e2");
        public static readonly Color Red50 = H("#fff3f1");

        public static readonly Color Violet700 = H("#5f4fd1");
        public static readonly Color Violet500 = H("#6d5ce0");
        public static readonly Color Violet100 = H("#ece9ff");

        /// <summary>A tone's text colour (primitives' .text-* and the chips' ink): readable on white and on its soft tint.</summary>
        public static Color ToneInk(Tone t)
        {
            switch (t)
            {
                case Tone.good: return Green700;
                case Tone.info: return Blue700;
                case Tone.warn: return Amber700;
                case Tone.bad: return Red700;
                case Tone.accent: return H("#4b3db8");
                default: return Ink600;
            }
        }

        /// <summary>A tone's fill: progress bars, dots and sparklines (primitives' .fill-* and .dot-*).</summary>
        public static Color ToneFill(Tone t)
        {
            switch (t)
            {
                case Tone.good: return Green500;
                case Tone.info: return Blue600;
                case Tone.warn: return Amber500;
                case Tone.bad: return Red500;
                case Tone.accent: return Violet500;
                default: return Ink300;
            }
        }

        /// <summary>A tone's soft background: chips, notices and highlighted cards (primitives' .tone-*).</summary>
        public static Color ToneSoft(Tone t)
        {
            switch (t)
            {
                case Tone.good: return Green100;
                case Tone.info: return Blue100;
                case Tone.warn: return Amber100;
                case Tone.bad: return Red100;
                case Tone.accent: return Violet100;
                default: return Ink100;
            }
        }

        /// <summary>A tone's palest wash, for a card that needs a look (Panel.module.css .tileWarn, .tileBad).</summary>
        public static Color ToneWash(Tone t)
        {
            switch (t)
            {
                case Tone.good: return Green50;
                case Tone.info: return Blue50;
                case Tone.warn: return Amber50;
                case Tone.bad: return Red50;
                case Tone.accent: return H("#f6f4ff");
                default: return Ink50;
            }
        }

        // ---- radii -------------------------------------------------------------------------------------------------------
        public const float RadiusXl = 16, RadiusLg = 13, RadiusMd = 10, RadiusSm = 7, RadiusXs = 5;

        // ---- type scale by role (px at the Standard interface size; the panel's scale does the rest) ----------------------
        /// <summary>Overlines, badges, chart ticks.</summary>
        public const int FsXs = 11;
        /// <summary>Secondary meta: sublabels, hints, chips.</summary>
        public const int FsCaption = 12;
        /// <summary>Compact labels, table cells, small controls.</summary>
        public const int FsMeta = 13;
        /// <summary>Body, buttons and other interactive labels.</summary>
        public const int FsBody = 14;
        /// <summary>Card titles.</summary>
        public const int FsSub = 16;
        /// <summary>Panel titles, metric values.</summary>
        public const int FsH2 = 17;
        /// <summary>Dialog titles.</summary>
        public const int FsH1 = 20;
        /// <summary>KPI values.</summary>
        public const int FsKpi = 21;
        /// <summary>Money.</summary>
        public const int FsDisplay = 24;
        /// <summary>The title screen.</summary>
        public const int FsHero = 34;

        // ---- fonts ---------------------------------------------------------------------------------------------------------
        static Font Load(string name)
        {
            var f = Resources.Load<Font>("Fonts/" + name);
            if (f == null) Debug.LogWarning($"WareFlow: the font Resources/Fonts/{name} is missing; the HUD falls back to the theme's.");
            return f;
        }

        static Font regular, medium, semiBold, bold, extraBold, condMedium, condSemiBold, condBold;
        public static Font Regular => regular ? regular : regular = Load("Barlow-Regular");
        public static Font Medium => medium ? medium : medium = Load("Barlow-Medium");
        public static Font SemiBold => semiBold ? semiBold : semiBold = Load("Barlow-SemiBold");
        public static Font Bold => bold ? bold : bold = Load("Barlow-Bold");
        public static Font ExtraBold => extraBold ? extraBold : extraBold = Load("Barlow-ExtraBold");
        public static Font CondMedium => condMedium ? condMedium : condMedium = Load("BarlowSemiCondensed-Medium");
        public static Font CondSemiBold => condSemiBold ? condSemiBold : condSemiBold = Load("BarlowSemiCondensed-SemiBold");
        public static Font CondBold => condBold ? condBold : condBold = Load("BarlowSemiCondensed-Bold");

        /// <summary>The Barlow face for a CSS font-weight (400, 500, 600, 700, 800), or the semi-condensed one.</summary>
        public static Font FontFor(int weight, bool condensed = false)
        {
            if (condensed) return weight >= 700 ? CondBold : weight >= 600 ? CondSemiBold : CondMedium;
            return weight >= 800 ? ExtraBold : weight >= 700 ? Bold : weight >= 600 ? SemiBold : weight >= 500 ? Medium : Regular;
        }

        /// <summary>Set an element's text to a Barlow weight (its children inherit it). Unity's own bold is not used: it
        /// would thicken the regular face where Barlow has real weights.</summary>
        public static T Weight<T>(T e, int weight, bool condensed = false) where T : VisualElement
        {
            var f = FontFor(weight, condensed);
            if (f != null)
            {
                e.style.unityFontDefinition = FontDefinition.FromFont(f);
                e.style.unityFontStyleAndWeight = FontStyle.Normal;
            }
            else e.style.unityFontStyleAndWeight = weight >= 600 ? FontStyle.Bold : FontStyle.Normal;
            return e;
        }

        /// <summary>The HUD's root: Barlow regular for everything under it, in ink.</summary>
        public static void ApplyRoot(VisualElement root)
        {
            if (Regular != null) root.style.unityFontDefinition = FontDefinition.FromFont(Regular);
            root.style.color = Ink900;
        }

        /// <summary>A 1 px border all round.</summary>
        public static void Border(VisualElement e, Color c, float w = 1)
        {
            e.style.borderTopWidth = e.style.borderBottomWidth = e.style.borderLeftWidth = e.style.borderRightWidth = w;
            e.style.borderTopColor = e.style.borderBottomColor = e.style.borderLeftColor = e.style.borderRightColor = c;
        }

        /// <summary>A full pill (CSS border-radius: 999px). UI Toolkit scales radii that pass half a side down together, which
        /// turns a wide box into an oval; this keeps the radius at half the laid-out height instead.</summary>
        public static void Pill(VisualElement e)
        {
            Ui.Round(e, 10);
            e.RegisterCallback<GeometryChangedEvent>(_ =>
            {
                float h = e.resolvedStyle.height;
                if (float.IsNaN(h) || h <= 0) return;
                Ui.Round(e, Mathf.Floor(h / 2));
            });
        }

        /// <summary>A panel's frame: the glass, the hairline and the extra-large radius (RightPanel.module.css .panel).</summary>
        public static void PanelFrame(VisualElement e, float radius = RadiusXl)
        {
            e.style.backgroundColor = PaperGlass;
            Border(e, Hairline);
            Ui.Round(e, radius);
        }

        /// <summary>A pop-over's frame (menus, the tooltip's cousin): white, a stronger line, a large radius.</summary>
        public static void PopFrame(VisualElement e, float radius = RadiusLg)
        {
            e.style.backgroundColor = Paper;
            Border(e, Ink150);
            Ui.Round(e, radius);
        }
    }
}
