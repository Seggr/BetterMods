using System;
using System.IO;
using System.Text;

namespace BetterMods.Config
{
    /// <summary>
    /// Reads and writes mod config files on disk. Game-free (plain <c>System.IO</c>), so it runs
    /// against a temp folder in tests. Never throws: failures are an error string.
    /// <para>
    /// Reads share the file (<c>FileShare.ReadWrite | Delete</c>) so a running mod that holds it
    /// open does not block the editor. Writes are atomic: the new text goes to a hidden temp file in
    /// the same folder, is flushed to the device, then replaces the target in one step
    /// (<see cref="File.Replace(string,string,string,bool)"/>, falling back to
    /// <see cref="File.Move(string,string,bool)"/> with overwrite where Replace is refused). The
    /// target is never missing or half-written; a failed write leaves the old file as it was.
    /// </para>
    /// </summary>
    public static class ConfigFileIo
    {
        /// <summary>Larger files are refused: no hand-written mod config comes near it, and the editor reads into memory.</summary>
        public const long MaxFileBytes = 8L * 1024 * 1024;

        /// <summary>Suffix of the temp file a save writes before swapping it in. Never ends in <c>.json</c>, so discovery skips it.</summary>
        public const string TempSuffix = ".bettermods-tmp";

        /// <summary>Reads the whole file (BOM-aware, UTF-8 default). Null with an error on failure.</summary>
        public static string ReadText(string path, out string error)
        {
            error = null;
            try
            {
                FileInfo info = new FileInfo(path);
                if (!info.Exists)
                {
                    error = "the file does not exist";
                    return null;
                }

                if (info.Length > MaxFileBytes)
                {
                    error = "the file is larger than " + (MaxFileBytes / (1024 * 1024)) + " MB";
                    return null;
                }

                using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (StreamReader reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true))
                {
                    return reader.ReadToEnd();
                }
            }
            catch (Exception e)
            {
                error = e.Message;
                return null;
            }
        }

        /// <summary>Reads and parses a config file. Null with an error on failure.</summary>
        public static ConfigDocument Load(string path, out string error)
        {
            string text = ReadText(path, out error);
            return text == null ? null : ConfigDocument.Parse(text, out error);
        }

        /// <summary>Writes the document to <paramref name="path"/> atomically.</summary>
        public static bool Save(ConfigDocument document, string path, out string error)
        {
            if (document == null)
            {
                error = "nothing to save";
                return false;
            }

            return WriteAtomically(path, document.Serialize(), out error);
        }

        /// <summary>
        /// Writes <paramref name="text"/> (UTF-8, no BOM) to <paramref name="path"/> via a temp file
        /// in the same folder. The folder must exist: the editor only rewrites files it found.
        /// </summary>
        public static bool WriteAtomically(string path, string text, out string error)
        {
            error = null;
            string temp = null;

            try
            {
                string folder = Path.GetDirectoryName(Path.GetFullPath(path));
                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
                {
                    error = "the folder does not exist";
                    return false;
                }

                temp = Path.Combine(folder, "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + TempSuffix);

                using (FileStream stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    byte[] bytes = new UTF8Encoding(false).GetBytes(text ?? "");
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(flushToDisk: true);
                }

                if (File.Exists(path))
                {
                    try
                    {
                        File.Replace(temp, path, null, ignoreMetadataErrors: true);
                    }
                    catch (Exception)
                    {
                        // Some filesystems refuse Replace; a same-folder rename with overwrite is
                        // still a single step (MoveFileEx / rename(2)).
                        File.Move(temp, path, overwrite: true);
                    }
                }
                else
                {
                    File.Move(temp, path);
                }

                temp = null;
                return true;
            }
            catch (Exception e)
            {
                error = e.Message;
                return false;
            }
            finally
            {
                if (temp != null)
                {
                    try
                    {
                        if (File.Exists(temp)) File.Delete(temp);
                    }
                    catch (Exception)
                    {
                        // Best effort; the name is hidden and never matches *.json.
                    }
                }
            }
        }
    }
}
