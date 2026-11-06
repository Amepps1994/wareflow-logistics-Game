using UnityEngine;
using UnityEngine.UIElements;
using WareFlow.Sim.UiModel;

namespace WareFlow.Game
{
    /// <summary>
    /// The original HUD's design tokens (src/styles/tokens.css and ui/primitives.module.css): light glass panels, ink-blue
    /// text, the blue that matches the warehouse cladding, the status colours, radii, the type scale by role, and the
    /// Barlow typefaces at their weights. Every HUD colour, size and font comes from here.
    ///
    /// Settings → Accessibility → High contrast swaps the colours for a stronger set when the HUD starts
    /// (<see cref="UseHighContrast"/>, from Hud.Awake): darker ink and lines, solid panels and a deeper blue. The status
    /// fills, the pale washes and the type stay as they are. The colours are read each time (properties, not copies), so
    /// whatever is built after the switch takes them.
    /// </summary>
    public static class Theme
    {
        static Color H(string hex) => Palette.Hex(hex);

        /// <summary>The stronger colours are in use (Settings → Accessibility → High contrast, as it was when the HUD started).</summary>
        public static bool HighContrast { get; private set; }

        static Theme() => Fill(false);

        /// <summary>Take the high contrast colours, or the standard ones (the HUD, before it builds anything).</summary>
        public static void UseHighContrast(bool on)
        {
            if (on == HighContrast) return;
            HighContrast = on;
            Fill(on);
        }

        /// <summary>Every colour token: the standard one, or with high contrast the stronger one beside it.</summary>
        static void Fill(bool strong)
        {
            Color C(string standard, string contrast) => H(strong && contrast != null ? contrast : standard);
            // ink: each step darker, the lines and tracks well clear of white
            Ink900 = C("#14203b", "#0a1226");
            Ink800 = C("#1e2a4a", "#111b36");
            Ink700 = C("#2d3a5c", "#1a2544");
            Ink600 = C("#45527a", "#24304f");
            Ink500 = C("#5b6785", "#2d3a5c");
            Ink400 = C("#606b89", "#3a4668");
            Ink300 = C("#a7b0c6", "#6b7694");
            Ink200 = C("#d4dae8", "#8d97b0");
            Ink150 = C("#e1e6f0", "#b8c0d2");
            Ink100 = C("#e9edf5", "#d4dae8");
            Ink50 = C("#f4f6fb", null);
            // paper: solid panels, a hairline you can see, a deeper dim behind a dialog
            Paper = Color.white;
            PaperGlass = strong ? Color.white : new Color(1, 1, 1, 0.94f);
            WorldBg = C("#eef0ee", null);
            Hairline = new Color(20 / 255f, 32 / 255f, 59 / 255f, strong ? 0.4f : 0.08f);
            Scrim = new Color(20 / 255f, 32 / 255f, 59 / 255f, strong ? 0.5f : 0.32f);
            // blue: a step deeper for links, buttons and the open tab
            Blue800 = C("#15308f", "#0f2470");
            Blue700 = C("#1a3cb0", "#15308f");
            Blue600 = C("#2554e8", "#1a3cb0");
            Blue500 = C("#3b6cf0", "#2554e8");
            Blue300 = C("#8fb1ff", "#5a7ff0");
            Blue200 = C("#c4d3ff", "#7d9cf5");
            Blue100 = C("#e7edff", null);
            Blue50 = C("#f3f6ff", null);
            Focus = C("#2554e8", "#0f2470");
            // status: the inks darker, the fills and washes as they are
            Green800 = C("#0d5c3a", "#094a2e");
            Green700 = C("#11744a", "#0d5c3a");
            Green600 = C("#178a57", "#11744a");
            Green500 = C("#1f9d62", null);
            Green100 = C("#ddf3e7", null);
            Green50 = C("#f0faf4", null);
            Amber700 = C("#915400", "#6e3f00");
            Amber600 = C("#b56a00", "#915400");
            Amber500 = C("#f0a020", null);
            Amber100 = C("#fff0d4", null);
            Amber50 = C("#fff9ec", null);
            Red700 = C("#a82a21", "#861f18");
            Red500 = C("#e0483e", null);
            Red100 = C("#fde5e2", null);
            Red50 = C("#fff3f1", null);
            Violet700 = C("#5f4fd1", "#4a3cb0");
            Violet500 = C("#6d5ce0", null);
            Violet100 = C("#ece9ff", null);
            accentInk = C("#4b3db8", "#3a2d9c");
        }

        // ---- ink (text and lines) ---------------------------------------------------------------------------------------
        public static Color Ink900 { get; private set; }
        public static Color Ink800 { get; private set; }
        public static Color Ink700 { get; private set; }
        public static Color Ink600 { get; private set; }
        public static Color Ink500 { get; private set; }
        /// <summary>Secondary text: 4.5:1 or more on white and on every panel tint down to Ink100.</summary>
        public static Color Ink400 { get; private set; }
        public static Color Ink300 { get; private set; }
        public static Color Ink200 { get; private set; }
        public static Color Ink150 { get; private set; }
        public static Color Ink100 { get; private set; }
        public static Color Ink50 { get; private set; }

        // ---- paper ------------------------------------------------------------------------------------------------------
        public static Color Paper { get; private set; }
        /// <summary>The panels' glass: white at 94 % (solid with high contrast).</summary>
        public static Color PaperGlass { get; private set; }
        public static Color WorldBg { get; private set; }
        /// <summary>The hairline round panels and cards: ink at 8 % (40 % with high contrast).</summary>
        public static Color Hairline { get; private set; }
        /// <summary>The dim behind a dialog.</summary>
        public static Color Scrim { get; private set; }

        // ---- blue (the interface's own colour) --------------------------------------------------------------------------
        public static Color Blue800 { get; private set; }
        public static Color Blue700 { get; private set; }
        public static Color Blue600 { get; private set; }
        public static Color Blue500 { get; private set; }
        public static Color Blue300 { get; private set; }
        public static Color Blue200 { get; private set; }
        public static Color Blue100 { get; private set; }
        public static Color Blue50 { get; private set; }
        /// <summary>The ring round the control that has the keys (high contrast draws it: Hud.BuildFocusRing).</summary>
        public static Color Focus { get; private set; }

        // ---- status ------------------------------------------------------------------------------------------------------
        public static Color Green800 { get; private set; }
        public static Color Green700 { get; private set; }
        public static Color Green600 { get; private set; }
        public static Color Green500 { get; private set; }
        public static Color Green100 { get; private set; }
        public static Color Green50 { get; private set; }

        public static Color Amber700 { get; private set; }
        public static Color Amber600 { get; private set; }
        public static Color Amber500 { get; private set; }
        public static Color Amber100 { get; private set; }
        public static Color Amber50 { get; private set; }

        public static Color Red700 { get; private set; }
        public static Color Red500 { get; private set; }
        public static Color Red100 { get; private set; }
        public static Color Red50 { get; private set; }

        public static Color Violet700 { get; private set; }
        public static Color Violet500 { get; private set; }
        public static Color Violet100 { get; private set; }

        static Color accentInk;

        /// <summary>A tone's text colour (primitives' .text-* and the chips' ink): readable on white and on its soft tint.</summary>
        public static Color ToneInk(Tone t)
        {
            switch (t)
            {
                case Tone.good: return Green700;
                case Tone.info: return Blue700;
                case Tone.warn: return Amber700;
                case Tone.bad: return Red700;
                case Tone.accent: return accentInk;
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
