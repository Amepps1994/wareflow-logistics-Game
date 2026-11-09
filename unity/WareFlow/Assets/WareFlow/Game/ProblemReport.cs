using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace WareFlow.Game
{
    /// <summary>
    /// A problem report (Settings → Advanced → Problem report, and the title screen's notice after a run that did not
    /// close): texts and files zipped into the one file the player picks, with a README.txt listing what is in it, what
    /// was left out and why. In every text and log the Windows user's folder is written %USERPROFILE% and the temporary
    /// folder %TEMP%, so the user name does not travel with them; a save goes in byte for byte. A log longer than its
    /// limit keeps its last part, from the start of a line. The zip is written beside its name first and only then takes
    /// it, so a failure never leaves half a report. Nothing is sent anywhere. Also the build's stamp
    /// (WareFlow_Data/build-info.json, which Editor/BuildTools writes), the saves folder's list, Unity's newest crash
    /// folder and whether a log ends in Unity's crash report. No Unity in here, so the tests run it (ProblemReportTests);
    /// Game/ProblemReporter.cs gathers what goes in.
    /// </summary>
    public sealed class ProblemReport
    {
        /// <summary>The list of what is in the report (written last).</summary>
        public const string README = "README.txt";
        /// <summary>The build's stamp, beside the player's data (Application.dataPath).</summary>
        public const string STAMP_FILE = "build-info.json";

        static readonly Encoding Utf8 = new UTF8Encoding(false);
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        const string NL = "\r\n";

        sealed class Part
        {
            public string name, what, text, file;
            public long max;
            public bool asText;
        }

        readonly List<Part> parts = new List<Part>();
        readonly List<string> notes = new List<string>();
        readonly string profile, temp;
        readonly List<string> names = new List<string>();

        /// <summary>
        /// A report whose texts have `profileDir` (the Windows user's folder) written %USERPROFILE%, `tempDir` %TEMP% and
        /// the Windows user's names (`userNames`: the account name, and the profile folder's own name when that differs)
        /// %USERNAME%; any may be null.
        /// </summary>
        public ProblemReport(string profileDir, string tempDir = null, IEnumerable<string> userNames = null)
        {
            profile = profileDir;
            temp = tempDir;
            if (userNames != null)
                foreach (var n in userNames)
                    if (!string.IsNullOrWhiteSpace(n) && !names.Contains(n.Trim())) names.Add(n.Trim());
        }

        /// <summary>A text written into the report as `name`, the player's folders taken out; `what` says what it is in the README.</summary>
        public void AddText(string name, string text, string what = null) => parts.Add(new Part { name = name, what = what, text = text ?? "" });

        /// <summary>Lines of "name: value", lined up (<see cref="Facts"/>).</summary>
        public void AddFacts(string name, IEnumerable<(string key, string value)> facts, string what = null) => AddText(name, Facts(facts), what);

        /// <summary>
        /// A file read when the report is written: as text (`asText`: its last `max` bytes from the start of a line, the
        /// player's folders taken out) or as it is on the disk (left out when over `max`); 0 is no limit. A file that is
        /// not there, or cannot be read, is left out and the README says so.
        /// </summary>
        public void AddFile(string name, string path, long max, bool asText, string what = null) =>
            parts.Add(new Part { name = name, what = what, file = path ?? "", max = max, asText = asText });

        /// <summary>A line under the README's Notes (the player's folders taken out).</summary>
        public void Note(string line)
        {
            if (!string.IsNullOrEmpty(line)) notes.Add(line);
        }

        /// <summary>This report's folders and the user's names taken out of a text.</summary>
        public string Redact(string text) => Redact(text, profile, temp, names);

        /// <summary>Write the zip to `zipPath` (replacing a file there): null when it was written, else why not (the system's words). Never throws.</summary>
        public string Write(string zipPath, DateTime nowUtc)
        {
            string full;
            try
            {
                full = Path.GetFullPath(zipPath);
            }
            catch (Exception e)
            {
                return e.Message;
            }
            foreach (var p in parts)
                if (!string.IsNullOrEmpty(p.file) && SamePath(p.file, full))
                    return $"{Path.GetFileName(full)} is one of the files that go into the report: pick another name.";
            string tmp = full + ".tmp";
            try
            {
                string dir = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var listed = new List<string>();
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    using (var zip = new ZipArchive(fs, ZipArchiveMode.Create, true))
                    {
                        foreach (var p in parts) listed.Add(Put(zip, p));
                        PutBytes(zip, README, Utf8.GetBytes(Readme(listed, nowUtc)));
                    }
                    // on the disk itself, not only in the system's cache, before it takes the name (as SafeFile)
                    fs.Flush(true);
                }
                if (File.Exists(full)) File.Replace(tmp, full, null);
                else File.Move(tmp, full);
                return null;
            }
            catch (Exception e)
            {
                try
                {
                    if (File.Exists(tmp)) File.Delete(tmp);
                }
                catch (Exception)
                {
                    // (written over by the next report)
                }
                return e.Message;
            }
        }

        /// <summary>One part into the zip; its README line.</summary>
        string Put(ZipArchive zip, Part p)
        {
            string head = "- " + p.name + (!string.IsNullOrEmpty(p.what) ? ": " + p.what : "");
            if (p.file == null)
            {
                var bytes = Utf8.GetBytes(Redact(p.text));
                PutBytes(zip, p.name, bytes);
                return $"{head} ({Size(bytes.Length)})";
            }
            if (p.file.Length == 0 || !File.Exists(p.file)) return $"{head}: not on this computer, so left out";
            try
            {
                if (p.asText)
                {
                    // (read whole before the entry is made, so a failure leaves no half entry)
                    string text = ReadTail(p.file, p.max, out long length, out bool cut);
                    var bytes = Utf8.GetBytes(Redact(text));
                    PutBytes(zip, p.name, bytes);
                    return cut ? $"{head} (the last {Size(bytes.Length)} of {Size(length)})" : $"{head} ({Size(bytes.Length)})";
                }
                long len = new FileInfo(p.file).Length;
                if (p.max > 0 && len > p.max) return $"{head}: {Size(len)}, more than the {Size(p.max)} a report takes, so left out";
                var all = ReadAll(p.file);
                PutBytes(zip, p.name, all);
                return $"{head} ({Size(all.Length)}, as it is on the disk)";
            }
            catch (Exception e)
            {
                return $"{head}: could not be read ({Redact(e.Message)}), so left out";
            }
        }

        static void PutBytes(ZipArchive zip, string name, byte[] bytes)
        {
            var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
            using (var s = entry.Open()) s.Write(bytes, 0, bytes.Length);
        }

        string Readme(List<string> listed, DateTime nowUtc)
        {
            var sb = new StringBuilder();
            sb.Append("WareFlow problem report").Append(NL);
            sb.Append("Saved ").Append(nowUtc.ToUniversalTime().ToString("yyyy-MM-dd HH:mm", Inv)).Append(" UTC. Nothing was sent: the game wrote this file where you chose, and it goes no further unless you send it. Attach it to your message with a note of what you were doing when the problem came up.").Append(NL).Append(NL);
            sb.Append("In this report:").Append(NL);
            foreach (var l in listed) sb.Append(l).Append(NL);
            if (notes.Count > 0)
            {
                sb.Append(NL).Append("Notes:").Append(NL);
                foreach (var n in notes) sb.Append("- ").Append(Redact(n)).Append(NL);
            }
            if (!string.IsNullOrEmpty(profile) || !string.IsNullOrEmpty(temp))
                sb.Append(NL).Append("In the logs and lists your Windows user folder is written %USERPROFILE%, the temporary folder %TEMP% and your Windows user name %USERNAME%, so your user name is not in them. A saved game is as the game wrote it.").Append(NL);
            return sb.ToString();
        }

        // ------------------------------------------------------------------ reading files

        static FileStream OpenShared(string path) => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        static byte[] ReadAll(string path)
        {
            using (var fs = OpenShared(path))
            using (var m = new MemoryStream())
            {
                fs.CopyTo(m);
                return m.ToArray();
            }
        }

        /// <summary>
        /// A text file (one the game may still be writing: Unity holds Player.log open) as UTF-8: whole, or with `max`
        /// over 0 and the file longer, its last `max` bytes from the start of a line (`cut`). `length` is the whole file's.
        /// </summary>
        internal static string ReadTail(string path, long max, out long length, out bool cut)
        {
            using (var fs = OpenShared(path))
            {
                length = fs.Length;
                cut = max > 0 && length > max;
                bool midLine = false;
                if (cut)
                {
                    // the byte before the cut says whether it falls at the start of a line
                    fs.Seek(length - max - 1, SeekOrigin.Begin);
                    midLine = fs.ReadByte() != '\n';
                }
                string text;
                using (var reader = new StreamReader(fs, Utf8, !cut))
                    text = reader.ReadToEnd();
                if (midLine)
                {
                    int nl = text.IndexOf('\n');
                    if (nl >= 0) text = text.Substring(nl + 1);
                }
                return text;
            }
        }

        /// <summary>A text file's last `max` bytes (<see cref="ReadTail"/>), or null when it is not there or cannot be read.</summary>
        public static string ReadTailOrNull(string path, long max)
        {
            try
            {
                return string.IsNullOrEmpty(path) || !File.Exists(path) ? null : ReadTail(path, max, out _, out _);
            }
            catch (Exception)
            {
                return null;
            }
        }

        static bool SamePath(string a, string b)
        {
            try
            {
                return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                return false;
            }
        }

        // ------------------------------------------------------------------ the player's folders

        /// <summary>
        /// `text` with the temp folder written %TEMP% and then the user's folder %USERPROFILE%, with either slash and in any
        /// case, where the folder's name ends there (C:\Users\sam is not taken out of C:\Users\samantha); a folder shorter
        /// than four characters (a drive's root) is not taken out. Then the user's name where it stands outside a folder:
        /// Unity's own two forms in a log and a crash report (UserName: 'sam', run by sam.), whatever the name, and every
        /// whole word that is one of `userNames` (three characters or more), all written %USERNAME%.
        /// </summary>
        public static string Redact(string text, string profileDir, string tempDir, IList<string> userNames = null)
        {
            if (string.IsNullOrEmpty(text)) return text ?? "";
            // the temp folder first: it is usually inside the user's, and Windows may give it in its short form (SAM~1)
            text = Hide(text, tempDir, "%TEMP%");
            text = Hide(text, profileDir, "%USERPROFILE%");
            // Unity's stack walker ("SymInit: ... UserName: 'sam'") and crash handler ("WareFlow.exe, run by sam.")
            text = Regex.Replace(text, @"(UserName:\s*')[^'\r\n]*(')", "$1%USERNAME%$2", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            text = Regex.Replace(text, @"(\brun by\s+)[^\s.,;:'""]+", "$1%USERNAME%", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (userNames != null)
                foreach (var name in userNames)
                    if (!string.IsNullOrEmpty(name) && name.Length >= 3 && name != "%USERNAME%") text = ReplaceWord(text, name, "%USERNAME%");
            return text;
        }

        /// <summary>Every whole-word match of `find` (any case: letters or digits on neither side) written `with`.</summary>
        static string ReplaceWord(string text, string find, string with)
        {
            int at = text.IndexOf(find, StringComparison.OrdinalIgnoreCase);
            if (at < 0) return text;
            var sb = new StringBuilder(text.Length);
            int from = 0;
            while (at >= 0)
            {
                int end = at + find.Length;
                bool whole = (at == 0 || !char.IsLetterOrDigit(text[at - 1])) && (end >= text.Length || !char.IsLetterOrDigit(text[end]));
                sb.Append(text, from, at - from).Append(whole ? with : text.Substring(at, find.Length));
                from = end;
                at = text.IndexOf(find, from, StringComparison.OrdinalIgnoreCase);
            }
            sb.Append(text, from, text.Length - from);
            return sb.ToString();
        }

        static string Hide(string text, string dir, string token)
        {
            if (string.IsNullOrEmpty(dir)) return text;
            string back = dir.Replace('/', '\\').TrimEnd('\\');
            if (back.Length < 4) return text;
            text = ReplaceWhole(text, back, token);
            return ReplaceWhole(text, back.Replace('\\', '/'), token);
        }

        static string ReplaceWhole(string text, string find, string with)
        {
            int at = text.IndexOf(find, StringComparison.OrdinalIgnoreCase);
            if (at < 0) return text;
            var sb = new StringBuilder(text.Length);
            int from = 0;
            while (at >= 0)
            {
                int end = at + find.Length;
                bool whole = end >= text.Length || !char.IsLetterOrDigit(text[end]);
                sb.Append(text, from, at - from).Append(whole ? with : text.Substring(at, find.Length));
                from = end;
                at = text.IndexOf(find, from, StringComparison.OrdinalIgnoreCase);
            }
            sb.Append(text, from, text.Length - from);
            return sb.ToString();
        }

        // ------------------------------------------------------------------ what goes in

        /// <summary>A size as people read it: 512 bytes, 1.5 KB, 8.0 MB.</summary>
        public static string Size(long bytes)
        {
            if (bytes < 1024) return $"{bytes} bytes";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.0", Inv) + " KB";
            return (bytes / (1024.0 * 1024.0)).ToString("0.0", Inv) + " MB";
        }

        /// <summary>One "name: value" line for each fact, the values lined up after the longest name (CRLF, for Notepad).</summary>
        public static string Facts(IEnumerable<(string key, string value)> facts)
        {
            var list = new List<(string key, string value)>(facts ?? Array.Empty<(string, string)>());
            int width = 0;
            foreach (var (k, _) in list) width = Math.Max(width, (k ?? "").Length);
            var sb = new StringBuilder();
            foreach (var (k, v) in list)
            {
                string key = k ?? "";
                sb.Append(key).Append(':').Append(' ', width - key.Length + 1).Append(v ?? "").Append(NL);
            }
            return sb.ToString();
        }

        /// <summary>The files in a folder (not what is in them): each name, size and time, then its folders; or why there is no list.</summary>
        public static string Listing(string dir)
        {
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return "(the folder is not there)" + NL;
                var info = new DirectoryInfo(dir);
                var files = new List<FileInfo>(info.GetFiles());
                files.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
                var dirs = new List<DirectoryInfo>(info.GetDirectories());
                dirs.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
                if (files.Count == 0 && dirs.Count == 0) return "(the folder is empty)" + NL;
                var sb = new StringBuilder();
                foreach (var f in files)
                    sb.Append(f.Name).Append("  ").Append(Size(f.Length)).Append("  ").Append(f.LastWriteTimeUtc.ToString("yyyy-MM-dd HH:mm:ss", Inv)).Append(" UTC").Append(NL);
                foreach (var d in dirs) sb.Append(d.Name).Append("/  folder").Append(NL);
                return sb.ToString();
            }
            catch (Exception e)
            {
                return $"(the folder could not be read: {e.Message})" + NL;
            }
        }

        /// <summary>The newest folder in `root` changed at or after `notBeforeUtc` (Unity's crash folders), or null. Never throws.</summary>
        public static string NewestFolder(string root, DateTime notBeforeUtc)
        {
            try
            {
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return null;
                DirectoryInfo best = null;
                foreach (var d in new DirectoryInfo(root).GetDirectories())
                    if (d.LastWriteTimeUtc >= notBeforeUtc && (best == null || d.LastWriteTimeUtc > best.LastWriteTimeUtc)) best = d;
                return best?.FullName;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>A Unity log that ends in its crash report (a native crash: "Crash!!!" and the stack it outputs), not one with errors or exceptions only.</summary>
        public static bool LooksLikeCrash(string log) =>
            !string.IsNullOrEmpty(log) && (log.IndexOf("Crash!!!", StringComparison.Ordinal) >= 0 || log.IndexOf("OUTPUTTING STACK TRACE", StringComparison.Ordinal) >= 0);

        /// <summary>The name Save As starts with: the local date and time, so reports never overwrite each other.</summary>
        public static string SuggestedName(DateTime local) => "wareflow-problem-report-" + local.ToString("yyyy-MM-dd-HHmm", Inv) + ".zip";

        // ------------------------------------------------------------------ the build's stamp

        /// <summary>What build-info.json says: the version, git's commit (null when git was not there), whether C# under Assets had changes not yet committed, when and with which Unity.</summary>
        public sealed class Stamp
        {
            public string version, commit, builtAt, unity;
            public bool dirty;
        }

        /// <summary>build-info.json's text (Editor/BuildTools writes it beside the player's data).</summary>
        public static string StampJson(string version, string commit, bool dirty, DateTime builtUtc, string unity) => new JObject
        {
            ["version"] = version,
            ["commit"] = commit,
            ["dirty"] = dirty,
            ["builtAt"] = builtUtc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", Inv),
            ["unity"] = unity,
        }.ToString(Formatting.Indented);

        /// <summary>A build-info.json read back, or null when it is not there or is not one.</summary>
        public static Stamp ReadStamp(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                var o = ReadObject(File.ReadAllText(path));
                if (o == null) return null;
                return new Stamp
                {
                    version = Str(o, "version"),
                    commit = Str(o, "commit"),
                    builtAt = Str(o, "builtAt"),
                    unity = Str(o, "unity"),
                    dirty = o["dirty"] is JValue d && d.Type == JTokenType.Boolean && (bool)d,
                };
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>A JSON object read with its dates kept as the strings they were written as, not DateTimes (as SlotStore.Parse); null when the text is another kind of JSON. Throws on text that is not JSON.</summary>
        internal static JObject ReadObject(string text)
        {
            using (var reader = new JsonTextReader(new StringReader(text ?? "")) { DateParseHandling = DateParseHandling.None })
                return JToken.ReadFrom(reader) as JObject;
        }

        internal static string Str(JObject o, string key) => o[key] is JValue v && v.Type == JTokenType.String ? (string)v : null;

        /// <summary>The report's Build line.</summary>
        public static string StampText(Stamp s)
        {
            if (s == null) return "unknown (this copy has no build-info.json)";
            string commit = s.commit != null ? $"commit {s.commit}{(s.dirty ? " plus changes not yet committed" : "")}" : "commit unknown (git was not there when it was built)";
            return commit + (s.builtAt != null ? $", built {s.builtAt}" : "") + (s.unity != null ? $" with Unity {s.unity}" : "");
        }
    }

    /// <summary>
    /// running.json in the saves folder while the game runs: written as a Windows player starts and taken away when it
    /// quits (Game/ProblemReporter), so one still there at the next start means that run never quit: it crashed, or was
    /// stopped by Windows, Task Manager or a power cut. It holds when that run started, its version and its process.
    /// Written whole or not at all (SafeFile). No Unity in here.
    /// </summary>
    public static class RunMarker
    {
        public const string FILE = "running.json";

        /// <summary>A run that never quit: when it started (ISO 8601, UTC), its version and process id; null (0) where the marker could not be read.</summary>
        public sealed class Run
        {
            public string startedAt, version;
            public long pid;
        }

        public static string PathIn(string dir) => Path.Combine(dir, FILE);

        /// <summary>
        /// A run starts in `dir`: what the run before it left there, when it never quit (else null), and then this run's
        /// marker in its place. `why` says why the marker could not be written (null when it was). Never throws; a folder
        /// that is not given is refused (never the current folder).
        /// </summary>
        public static Run Begin(string dir, string version, long pid, DateTime nowUtc, out string why)
        {
            Run left = null;
            if (string.IsNullOrEmpty(dir))
            {
                why = "no folder to write it in";
                return null;
            }
            try
            {
                string path = PathIn(dir);
                left = Read(path);
                var o = new JObject
                {
                    ["startedAt"] = nowUtc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
                    ["version"] = version,
                    ["pid"] = pid,
                };
                why = SafeFile.WriteAtomic(path, o.ToString(Formatting.None), null);
            }
            catch (Exception e)
            {
                why = e.Message;
            }
            return left;
        }

        /// <summary>The marker at `path`, or null when there is none; one that cannot be read still says its run never quit.</summary>
        public static Run Read(string path)
        {
            if (!File.Exists(path)) return null;
            var run = new Run();
            try
            {
                var o = ProblemReport.ReadObject(File.ReadAllText(path));
                if (o != null)
                {
                    run.startedAt = ProblemReport.Str(o, "startedAt");
                    run.version = ProblemReport.Str(o, "version");
                    run.pid = o["pid"] is JValue p && p.Type == JTokenType.Integer ? (long)p : 0;
                }
            }
            catch (Exception)
            {
                // (still a run that never quit)
            }
            return run;
        }

        /// <summary>The run quits: its marker goes. Never throws (a marker left is one notice too many, nothing lost).</summary>
        public static void End(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return;
            try
            {
                string path = PathIn(dir);
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception)
            {
                // (the next start says this run did not close)
            }
        }
    }
}
