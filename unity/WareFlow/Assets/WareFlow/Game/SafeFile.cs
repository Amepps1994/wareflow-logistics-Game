using System;
using System.IO;
using System.Text;

namespace WareFlow.Game
{
    /// <summary>
    /// Writing a file so that a failure part way never leaves it half written: the text goes to a file beside it
    /// (path.tmp), is flushed to the disk, and only then takes the old file's place in one step (keeping the old one as a
    /// backup when asked). The save slots, the import, the settings, the profile and the window's place are written this
    /// way. No Unity in here, so the tests run it.
    /// </summary>
    public static class SafeFile
    {
        static readonly Encoding Utf8 = new UTF8Encoding(false);

        /// <summary>
        /// Write `text` to `path` (UTF-8, as File.WriteAllText writes it), the file it replaces kept as `backupPath` when
        /// that is given. Null when it worked, or why it did not (the system's own words): it never throws. On a failure
        /// the file there before is left as it was (or, when a replace failed part way, the new text is moved in and the
        /// write counts as done), and the .tmp beside it is taken away unless it is the last copy of the text.
        /// </summary>
        public static string WriteAtomic(string path, string text, string backupPath)
        {
            string tmp = path + ".tmp";
            // the replace always gets a backup name: a replace that fails part way (Windows' ReplaceFile can leave the
            // old file moved aside and the new one not yet in place) then leaves the old text where Recover finds it
            string bak = backupPath ?? path + ".old";
            bool replacing = false;
            try
            {
                string dir = Path.GetDirectoryName(Path.GetFullPath(path));
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var bytes = Utf8.GetBytes(text ?? "");
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    fs.Write(bytes, 0, bytes.Length);
                    // on the disk itself, not only in the system's cache, before it takes the old file's place
                    fs.Flush(true);
                }
                replacing = File.Exists(path);
                if (replacing)
                {
                    File.Replace(tmp, path, bak);
                    if (backupPath == null) TryDelete(bak);
                }
                else File.Move(tmp, path);
                return null;
            }
            catch (Exception e)
            {
                return Recover(path, tmp, bak, backupPath != null, replacing) ? null : e.Message;
            }
        }

        /// <summary>
        /// After a write that threw. When it was replacing a file and the file is no longer under its name (the old one
        /// already moved to `bak`), the new text in the .tmp takes its place, or failing that the old text is copied back
        /// from `bak`. True when the new text ended up in place (the write worked after all). The .tmp is taken away
        /// unless it is the last copy of anything; an internal backup (`keepBak` false) goes once it is not needed.
        /// </summary>
        internal static bool Recover(string path, string tmp, string bak, bool keepBak, bool replacing)
        {
            if (replacing && !File.Exists(path))
            {
                try
                {
                    if (File.Exists(tmp))
                    {
                        File.Move(tmp, path);
                        if (!keepBak) TryDelete(bak);
                        return true;
                    }
                }
                catch (Exception)
                {
                    // (the old text comes back from the backup instead)
                }
                try
                {
                    if (File.Exists(bak)) File.Copy(bak, path);
                }
                catch (Exception)
                {
                    // (the backup still holds it)
                }
            }
            // a .tmp that cannot be taken away is written over by the next try; one is kept only while nothing else
            // holds the text that was there
            if (!replacing || File.Exists(path)) TryDelete(tmp);
            return false;
        }

        static void TryDelete(string file)
        {
            try
            {
                if (File.Exists(file)) File.Delete(file);
            }
            catch (Exception)
            {
                // (left for the next write to replace)
            }
        }
    }
}
