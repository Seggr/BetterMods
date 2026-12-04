using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace BetterMods.Tests
{
    /// <summary>
    /// A fresh folder under the system temp path for the config IO tests, deleted (read-only
    /// attributes cleared first) on dispose.
    /// </summary>
    internal sealed class ConfigTempFolder : IDisposable
    {
        public ConfigTempFolder()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "BetterMods.Tests", "config-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public string File(string relative) => System.IO.Path.Combine(Path, relative);

        /// <summary>Writes UTF-8 (no BOM) text, creating parent folders.</summary>
        public string Write(string relative, string text)
        {
            string full = File(relative);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full));
            System.IO.File.WriteAllText(full, text, new UTF8Encoding(false));
            return full;
        }

        /// <summary>Creates a zip whose entries are written with exactly the given names.</summary>
        public string Zip(string relative, params (string Name, string Text)[] entries)
        {
            string full = File(relative);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full));
            using (FileStream stream = new FileStream(full, FileMode.CreateNew, FileAccess.ReadWrite))
            using (ZipArchive archive = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                foreach ((string name, string text) in entries)
                {
                    ZipArchiveEntry entry = archive.CreateEntry(name);
                    using (Stream s = entry.Open())
                    {
                        byte[] bytes = new UTF8Encoding(false).GetBytes(text);
                        s.Write(bytes, 0, bytes.Length);
                    }
                }
            }

            return full;
        }

        public void Dispose()
        {
            try
            {
                if (!Directory.Exists(Path)) return;
                foreach (string file in Directory.EnumerateFiles(Path, "*", SearchOption.AllDirectories))
                {
                    try { System.IO.File.SetAttributes(file, FileAttributes.Normal); }
                    catch (Exception) { }
                }

                Directory.Delete(Path, recursive: true);
            }
            catch (Exception)
            {
                // Best effort: a leftover temp folder must not fail a test.
            }
        }
    }
}
