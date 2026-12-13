using System;
using System.Collections.Generic;
using BetterMods.Config;
using Xunit;

namespace BetterMods.Tests
{
    /// <summary>
    /// In-memory file IO for <see cref="ConfigFileSession"/> / <see cref="SettingsTabsSession"/>: file text keyed by
    /// <see cref="ConfigFileEntry.FullPath"/>, read with <see cref="ConfigDocument.Parse"/> and modelled with
    /// <see cref="ConfigDisplayBuilder.Build"/> (the entry's declaration, if any), written with
    /// <see cref="ConfigDocument.Serialize"/>.
    /// </summary>
    internal sealed class ConfigSessionFakes
    {
        public const string Dir = "C:\\Game\\ModConfig\\";

        public readonly Dictionary<string, string> Files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public int Opens;
        public int Saves;

        /// <summary>When set, the next open fails with this error (and the flag is cleared).</summary>
        public string FailNextOpen;

        /// <summary>When set, every save fails with this error.</summary>
        public string FailSave;

        public bool ThrowOnOpen;
        public bool ThrowOnSave;

        public readonly List<string> Log = new List<string>();

        public static ConfigFileEntry Entry(string name, ConfigDeclaration declaration = null)
        {
            return new ConfigFileEntry { FileName = name, FullPath = Dir + name, Declaration = declaration, Match = ConfigFileMatch.Declared };
        }

        public static ConfigPath P(string text)
        {
            Assert.True(ConfigPath.TryParse(text, out ConfigPath path, out string error), error);
            return path;
        }

        public bool Open(ConfigFileEntry entry, out ConfigDocument document, out ConfigDisplayModel model, out string error)
        {
            Opens++;
            document = null;
            model = null;
            error = null;

            if (ThrowOnOpen) throw new InvalidOperationException("open boom");

            if (FailNextOpen != null)
            {
                error = FailNextOpen;
                FailNextOpen = null;
                return false;
            }

            if (entry == null || !Files.TryGetValue(entry.FullPath ?? "", out string text))
            {
                error = "file not found";
                return false;
            }

            document = ConfigDocument.Parse(text, out error);
            if (document == null) return false;

            model = ConfigDisplayBuilder.Build(entry.FileName, document.Root, entry.Declaration, null);
            return true;
        }

        public bool Save(ConfigFileEntry entry, ConfigDocument document, out string error)
        {
            error = null;
            if (ThrowOnSave) throw new InvalidOperationException("save boom");

            if (FailSave != null)
            {
                error = FailSave;
                return false;
            }

            Saves++;
            Files[entry.FullPath] = document.Serialize();
            return true;
        }

        public void Logger(string line) => Log.Add(line);
    }
}
