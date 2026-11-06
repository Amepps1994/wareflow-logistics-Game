using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace WareFlow.Game
{
    /// <summary>
    /// The player's profile (the original `game/save/profile.ts`): the name, job title and badge colour shown in the top
    /// bar and on the title screen. The player makes it in the game (there is no online account), and it is kept on this
    /// computer apart from the save slots (ProfileStore, profile.json beside them): every career on the computer shows it,
    /// and saves and exported save files never carry it.
    /// </summary>
    public sealed class PlayerProfile
    {
        public int version = 1;
        public string name;
        public string title;
        public string badge;
        public string createdAt;

        /// <summary>The profile as the original stores it (JSON.stringify of its fields, in their order).</summary>
        public string ToJson() =>
            new JObject { ["version"] = version, ["name"] = name, ["title"] = title, ["badge"] = badge, ["createdAt"] = createdAt }.ToString(Formatting.None);
    }

    /// <summary>The profile's rules, as the original's: cleaning what the player typed, initials, the first name, making and reading a profile.</summary>
    public static class Profiles
    {
        /// <summary>Badge colours: a light and a dark stop for the avatar's gradient, and the name each swatch says.</summary>
        public static readonly (string id, string light, string dark, string label)[] BADGES =
        {
            ("amber", "#ffcf8a", "#f08a4b", "Amber"),
            ("blue", "#8fb1ff", "#2554e8", "Blue"),
            ("teal", "#7fe0cf", "#11a58c", "Teal"),
            ("green", "#a8e6a1", "#37a24b", "Green"),
            ("violet", "#c3b8ff", "#6d5ce0", "Violet"),
            ("rose", "#ffb3c1", "#e14b6f", "Rose"),
            ("slate", "#b7c2d6", "#4a5874", "Slate"),
        };

        public const int NAME_MAX = 32, TITLE_MAX = 32;
        public const string DEFAULT_TITLE = "Operations Manager";

        static int BadgeIndex(string badge)
        {
            for (int i = 0; i < BADGES.Length; i++) if (BADGES[i].id == badge) return i;
            return -1;
        }

        /// <summary>A badge's two stops (amber's for one it does not know).</summary>
        public static (string light, string dark) BadgeColors(string badge)
        {
            int i = BadgeIndex(badge);
            var b = BADGES[i < 0 ? 0 : i];
            return (b.light, b.dark);
        }

        static readonly Regex Control = new Regex(@"\p{Cc}");
        // JavaScript's \s, which also takes the byte order mark
        static readonly Regex Spaces = new Regex(@"[\s﻿]+");

        /// <summary>The text's user-perceived characters (grapheme clusters, as Intl.Segmenter splits them).</summary>
        static List<string> Graphemes(string text)
        {
            var all = new List<string>();
            var e = StringInfo.GetTextElementEnumerator(text);
            while (e.MoveNext()) all.Add((string)e.Current);
            return all;
        }

        /// <summary>One line of text: no control characters, single spaces, at most `max` characters.</summary>
        public static string CleanText(string text, int max)
        {
            if (text == null) return "";
            string one = Spaces.Replace(Control.Replace(text, " "), " ").Trim(' ');
            var g = Graphemes(one);
            var sb = new StringBuilder();
            for (int i = 0; i < g.Count && i < max; i++) sb.Append(g[i]);
            return sb.ToString().Trim(' ');
        }

        /// <summary>"Andrew Epps" → "AE", "Andrew" → "A", "maría josé garcía" → "MG".</summary>
        public static string Initials(string name)
        {
            var words = CleanText(name, NAME_MAX).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return "";
            var first = Graphemes(words[0]);
            string a = first.Count > 0 ? first[0] : "";
            string b = "";
            if (words.Length > 1)
            {
                var last = Graphemes(words[words.Length - 1]);
                b = last.Count > 0 ? last[0] : "";
            }
            return (a + b).ToUpper(CultureInfo.CurrentCulture);
        }

        /// <summary>The name to greet the player by: the first word of their name.</summary>
        public static string FirstName(PlayerProfile profile) => profile.name.Split(' ')[0];

        /// <summary>Why the input can't be saved yet, or null when it can.</summary>
        public static string Problem(string name) => CleanText(name, NAME_MAX).Length > 0 ? null : "Enter your name.";

        /// <summary>The time now as JavaScript's toISOString writes it.</summary>
        public static string IsoNow() => DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

        /// <summary>A profile from the player's input, keeping when it was first made. Null if the name is empty.</summary>
        public static PlayerProfile Make(string name, string title, string badge, string createdAt = null)
        {
            string n = CleanText(name, NAME_MAX);
            if (n.Length == 0) return null;
            string t = CleanText(title, TITLE_MAX);
            return new PlayerProfile
            {
                version = 1,
                name = n,
                title = t.Length > 0 ? t : DEFAULT_TITLE,
                badge = BadgeIndex(badge) >= 0 ? badge : "amber",
                createdAt = createdAt ?? IsoNow(),
            };
        }

        static string StringOf(JObject o, string key) => o.TryGetValue(key, out var v) && v.Type == JTokenType.String ? (string)v : null;

        /// <summary>A stored profile checked over; null when there is none or it is unusable.</summary>
        public static PlayerProfile Read(JToken raw)
        {
            if (!(raw is JObject o)) return null;
            string createdAt = StringOf(o, "createdAt") ?? "1970-01-01T00:00:00.000Z";
            return Make(StringOf(o, "name"), StringOf(o, "title"), StringOf(o, "badge"), createdAt);
        }

        /// <summary>A stored profile's text; null when it is not JSON or not a usable profile.</summary>
        public static PlayerProfile Parse(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            try
            {
                // as JToken.Parse, but createdAt stays the ISO string it was written as (read as a date, it is not a string
                // and Read would take the profile as made in 1970)
                using var reader = new JsonTextReader(new StringReader(text)) { DateParseHandling = DateParseHandling.None };
                var raw = JToken.ReadFrom(reader);
                while (reader.Read())
                {
                    // (anything after the profile but a comment is refused by the reader, as JToken.Parse refuses it)
                }
                return Read(raw);
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }
}
