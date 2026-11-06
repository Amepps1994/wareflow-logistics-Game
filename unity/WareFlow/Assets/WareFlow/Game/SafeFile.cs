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
        /// that is given. Null when it worked, or why it did not (the system's own words): it never throws, and on a
        /// failure the file there before is left as it was and the .tmp beside it is taken away.
        /// </summary>
        public static string WriteAtomic(string path, string text, string backupPath)
        {
            string tmp = path + ".tmp";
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
                if (replacing) File.Replace(tmp, path, backupPath);
                else File.Move(tmp, path);
                return null;
            }
            catch (Exception e)
            {
                try
                {
                    // a replace that failed after the old file became the backup: the old file goes back under its name
                    if (replacing && backupPath != null && !File.Exists(path) && File.Exists(backupPath)) File.Copy(backupPath, path);
                }
                catch (Exception)
                {
                    // (the backup still holds it)
                }
                try
                {
                    if (File.Exists(tmp)) File.Delete(tmp);
                }
                catch (Exception)
                {
                    // (a .tmp that cannot be taken away is written over by the next try)
                }
                return e.Message;
            }
        }
    }
}
