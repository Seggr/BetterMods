using System.IO;
using System.Linq;
using System.Text;
using BetterMods.Config;
using Newtonsoft.Json.Linq;
using Xunit;

namespace BetterMods.Tests
{
    public class ConfigFileIoTests
    {
        private static ConfigPath P(string text)
        {
            Assert.True(ConfigPath.TryParse(text, out ConfigPath path, out string error), error);
            return path;
        }

        private static void AssertNoTempFiles(ConfigTempFolder temp)
        {
            string[] leftovers = Directory.GetFiles(temp.Path, "*" + ConfigFileIo.TempSuffix, SearchOption.AllDirectories);
            Assert.Empty(leftovers);
        }

        // ---------------------------------------------------------------- reading

        [Fact]
        public void RoundTrip_LoadEditSaveLoad()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string path = temp.Write("mymod.json", "{\"rate\": 1.5, \"name\": \"x\", \"list\": [1, /* keep */ 2], \"Extra\": {\"k\": true}}");

            ConfigDocument doc = ConfigFileIo.Load(path, out string error);
            Assert.True(doc != null, error);
            Assert.True(doc.TrySet(P("rate"), new JValue(3L), out error), error);
            Assert.True(ConfigFileIo.Save(doc, path, out error), error);

            ConfigDocument again = ConfigFileIo.Load(path, out error);
            Assert.True(again != null, error);
            Assert.Equal(JTokenType.Float, again.Root["rate"].Type);
            Assert.Equal(3.0, again.Root["rate"].Value<double>());
            Assert.Equal("x", again.Root["name"].Value<string>());
            Assert.True(again.Root["Extra"]["k"].Value<bool>());
            Assert.Equal(1, again.CommentsKept);
            Assert.Equal(doc.Serialize(), ConfigFileIo.ReadText(path, out _));
            AssertNoTempFiles(temp);
        }

        [Fact]
        public void ReadText_WritesAndReadsUtf8WithoutBom()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string path = temp.File("u.json");
            const string text = "{\"name\": \"Grüße ☃\"}";

            Assert.True(ConfigFileIo.WriteAtomically(path, text, out string error), error);
            byte[] bytes = File.ReadAllBytes(path);
            Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, "a BOM was written");
            Assert.Equal(text, ConfigFileIo.ReadText(path, out error));
            Assert.Null(error);
        }

        [Fact]
        public void ReadText_Utf8Bom_IsStripped()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string path = temp.File("bom.json");
            File.WriteAllBytes(path, new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("{\"a\": 1}")).ToArray());

            Assert.Equal("{\"a\": 1}", ConfigFileIo.ReadText(path, out string error));
            Assert.Null(error);

            ConfigDocument doc = ConfigFileIo.Load(path, out error);
            Assert.True(doc != null, error);
            Assert.Equal(1L, doc.Root["a"].Value<long>());
        }

        [Fact]
        public void ReadText_Utf16Bom_IsDetected()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string path = temp.File("utf16.json");
            File.WriteAllText(path, "{\"a\": \"é\"}", new UnicodeEncoding(bigEndian: false, byteOrderMark: true));

            Assert.Equal("{\"a\": \"é\"}", ConfigFileIo.ReadText(path, out string error));
            Assert.Null(error);
        }

        [Fact]
        public void ReadText_SizeCap()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string atCap = temp.File("at.json");
            string overCap = temp.File("over.json");
            using (FileStream s = new FileStream(atCap, FileMode.CreateNew)) s.SetLength(ConfigFileIo.MaxFileBytes);
            using (FileStream s = new FileStream(overCap, FileMode.CreateNew)) s.SetLength(ConfigFileIo.MaxFileBytes + 1);

            Assert.NotNull(ConfigFileIo.ReadText(atCap, out string error));
            Assert.Null(error);

            Assert.Null(ConfigFileIo.ReadText(overCap, out error));
            Assert.Contains("8 MB", error);
            Assert.Null(ConfigFileIo.Load(overCap, out error));
            Assert.Contains("8 MB", error);
        }

        [Fact]
        public void ReadText_MissingFile()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            Assert.Null(ConfigFileIo.ReadText(temp.File("gone.json"), out string error));
            Assert.Equal("the file does not exist", error);
            Assert.Null(ConfigFileIo.Load(temp.File("gone.json"), out error));
            Assert.Equal("the file does not exist", error);
        }

        [Fact]
        public void ReadText_BadPath_IsAnErrorNotAnException()
        {
            Assert.Null(ConfigFileIo.ReadText(null, out string error));
            Assert.False(string.IsNullOrEmpty(error));
            Assert.Null(ConfigFileIo.ReadText("", out error));
            Assert.False(string.IsNullOrEmpty(error));
        }

        [Fact]
        public void Load_InvalidJson_IsAnError()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string path = temp.Write("bad.json", "{ not json");
            Assert.Null(ConfigFileIo.Load(path, out string error));
            Assert.False(string.IsNullOrEmpty(error));
        }

        [Fact]
        public void ReadText_WhileAnotherHandleWrites()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string path = temp.Write("held.json", "{\"a\": 1}");
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
            {
                Assert.Equal("{\"a\": 1}", ConfigFileIo.ReadText(path, out string error));
                Assert.Null(error);
            }
        }

        // ---------------------------------------------------------------- atomic writes

        [Fact]
        public void WriteAtomically_OverAnExistingFile()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string path = temp.Write("existing.json", "{\"old\": true, \"padding\": \"" + new string('x', 4096) + "\"}");

            Assert.True(ConfigFileIo.WriteAtomically(path, "{\"new\": 1}", out string error), error);
            Assert.Null(error);
            Assert.Equal("{\"new\": 1}", File.ReadAllText(path));
            Assert.Equal(new[] { "existing.json" }, Directory.GetFiles(temp.Path).Select(Path.GetFileName));
            AssertNoTempFiles(temp);
        }

        [Fact]
        public void WriteAtomically_NewFile()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string path = temp.File("fresh.json");

            Assert.True(ConfigFileIo.WriteAtomically(path, "{}", out string error), error);
            Assert.Equal("{}", File.ReadAllText(path));
            Assert.Equal(new[] { "fresh.json" }, Directory.GetFiles(temp.Path).Select(Path.GetFileName));
            AssertNoTempFiles(temp);
        }

        [Fact]
        public void WriteAtomically_NullTextWritesAnEmptyFile()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string path = temp.File("empty.json");
            Assert.True(ConfigFileIo.WriteAtomically(path, null, out string error), error);
            Assert.Equal(0, new FileInfo(path).Length);
        }

        [Fact]
        public void WriteAtomically_MissingFolder_Fails()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string path = temp.File("no-such-folder\\x.json");

            Assert.False(ConfigFileIo.WriteAtomically(path, "{}", out string error));
            Assert.Equal("the folder does not exist", error);
            Assert.False(Directory.Exists(temp.File("no-such-folder")));
        }

        [Fact]
        public void WriteAtomically_ReadOnlyTarget_FailsAndLeavesTheOriginal()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string path = temp.Write("locked.json", "{\"original\": true}");
            File.SetAttributes(path, FileAttributes.ReadOnly);

            bool saved = ConfigFileIo.WriteAtomically(path, "{\"replaced\": true}", out string error);

            File.SetAttributes(path, FileAttributes.Normal);
            Assert.False(saved, "a read-only file was overwritten");
            Assert.False(string.IsNullOrEmpty(error));
            Assert.Equal("{\"original\": true}", File.ReadAllText(path));
            AssertNoTempFiles(temp);
        }

        [Fact]
        public void WriteAtomically_TargetIsAFolder_Fails()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            Directory.CreateDirectory(temp.File("dir.json"));

            Assert.False(ConfigFileIo.WriteAtomically(temp.File("dir.json"), "{}", out string error));
            Assert.False(string.IsNullOrEmpty(error));
            Assert.True(Directory.Exists(temp.File("dir.json")));
            AssertNoTempFiles(temp);
        }

        [Fact]
        public void Save_NullDocument_Fails()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            Assert.False(ConfigFileIo.Save(null, temp.File("x.json"), out string error));
            Assert.Equal("nothing to save", error);
            Assert.False(File.Exists(temp.File("x.json")));
        }

        [Fact]
        public void TempSuffix_IsNeverACandidate()
        {
            Assert.False(ConfigFileIo.TempSuffix.EndsWith(".json"));
            Assert.False(ConfigDiscovery.IsCandidate(".mymod.json.abc" + ConfigFileIo.TempSuffix));
        }
    }
}
