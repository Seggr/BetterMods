using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using BetterMods.Diagnostics;
using Xunit;

namespace BetterMods.Tests
{
    /// <summary>The data bundle: pure planning helpers, and <see cref="DiagnosticsBundle.Generate"/> on a temp folder.</summary>
    public class DiagnosticsBundleTests
    {
        private const string Prefix = "window.BETTERMODS_DIAG = ";

        private const string OldId = "20261216-090000-00aa";
        private const string MidId = "20261217-090000-00bb";
        private const string NewId = "20261218-090000-00cc";

        private static BundleSource Part(string id, int part, bool plain = false) => new BundleSource
        {
            BundlePath = "sessions/" + DiagnosticsFileNames.PartFileName(id, part, true),
            SessionId = id,
            Part = part,
            Plain = plain
        };

        private static BundleSource Rollup(string id) => new BundleSource
        {
            BundlePath = "rollups/" + DiagnosticsFileNames.RollupFileName(id),
            SessionId = id,
            Rollup = true
        };

        private static string Name(BundleSource s) => (s.Rollup ? "R:" : "S:") + s.SessionId + (s.Rollup ? "" : ":" + s.Part + (s.Plain ? "p" : ""));

        // ================================================================ pure

        [Theory]
        [InlineData(0L, 0L)]
        [InlineData(-5L, 0L)]
        [InlineData(1L, 4L)]
        [InlineData(2L, 4L)]
        [InlineData(3L, 4L)]
        [InlineData(4L, 8L)]
        [InlineData(48L * 1024 * 1024, 64L * 1024 * 1024)]
        public void Base64Length_IsPaddedLength(long bytes, long expected)
        {
            Assert.Equal(expected, DiagnosticsBundle.Base64Length(bytes));
            if (bytes > 0 && bytes < 1000) Assert.Equal(Convert.ToBase64String(new byte[bytes]).Length, expected);
        }

        [Fact]
        public void Order_RollupsFirst_ThenSessions_EachNewestFirst_PartsDescending()
        {
            List<BundleSource> input = new List<BundleSource>
            {
                Part(OldId, 1), Rollup(OldId), Part(NewId, 1), Part(MidId, 2), Rollup(MidId), Part(NewId, 3, plain: true),
                Part(MidId, 1), Part(NewId, 2), null
            };

            List<BundleSource> ordered = DiagnosticsBundle.Order(input);

            Assert.Equal(
                new[]
                {
                    "R:" + MidId, "R:" + OldId,
                    "S:" + NewId + ":3p", "S:" + NewId + ":2", "S:" + NewId + ":1",
                    "S:" + MidId + ":2", "S:" + MidId + ":1",
                    "S:" + OldId + ":1"
                },
                ordered.ConvertAll(Name));
            Assert.Equal(9, input.Count); // input untouched
            Assert.Null(input[8]);
        }

        [Fact]
        public void Order_PlainPartWithGzTwin_Dropped()
        {
            List<BundleSource> ordered = DiagnosticsBundle.Order(new[] { Part(NewId, 2, plain: true), Part(NewId, 2), Part(NewId, 3, plain: true) });

            Assert.Equal(new[] { "S:" + NewId + ":3p", "S:" + NewId + ":2" }, ordered.ConvertAll(Name));
        }

        [Fact]
        public void Order_Null_IsEmpty()
        {
            Assert.Empty(DiagnosticsBundle.Order(null));
        }

        [Fact]
        public void FitPrefix_TakesWhileBase64Fits_FirstMisfitEndsList()
        {
            long[] sizes = { 3, 3, 30, 3 }; // base64: 4, 4, 40, 4

            Assert.Equal(4, DiagnosticsBundle.FitPrefix(sizes, 52));
            Assert.Equal(3, DiagnosticsBundle.FitPrefix(sizes, 51));
            Assert.Equal(2, DiagnosticsBundle.FitPrefix(sizes, 47));  // the third does not fit; the fourth would, but is not tried
            Assert.Equal(2, DiagnosticsBundle.FitPrefix(sizes, 8));
            Assert.Equal(1, DiagnosticsBundle.FitPrefix(sizes, 7));
            Assert.Equal(0, DiagnosticsBundle.FitPrefix(sizes, 3));
            Assert.Equal(0, DiagnosticsBundle.FitPrefix(null, 100));
            Assert.Equal(0, DiagnosticsBundle.FitPrefix(new long[0], 0));
        }

        [Fact]
        public void FitPrefix_At64MiBLimit()
        {
            long limit = DiagnosticsFormat.BundleMaxBase64Bytes;
            Assert.Equal(64L * 1024 * 1024, limit);

            long half = 24L * 1024 * 1024; // 32 MiB of base64 each
            Assert.Equal(2, DiagnosticsBundle.FitPrefix(new[] { half, half }, limit));
            Assert.Equal(1, DiagnosticsBundle.FitPrefix(new[] { half, half + 1 }, limit));
            Assert.Equal(0, DiagnosticsBundle.FitPrefix(new[] { 48L * 1024 * 1024 + 1 }, limit));
        }

        [Theory]
        [InlineData("plain")]
        [InlineData("quote \" here")]
        [InlineData("back\\slash")]
        [InlineData("ctl \n \r \t \u0001 \u001f")]
        [InlineData("</script><script>alert(1)</script>")]
        [InlineData("line\u2028para\u2029end")]
        [InlineData("C:\\Users\\Jörg\\AppData & 'x' + y")]
        [InlineData("")]
        public void JsonString_RoundTrips_ScriptSafe_AsciiOnly(string value)
        {
            string json = DiagnosticsBundle.JsonString(value);

            Assert.StartsWith("\"", json);
            Assert.EndsWith("\"", json);
            Assert.Equal(value, JsonSerializer.Deserialize<string>(json));

            string inner = json.Substring(1, json.Length - 2);
            Assert.DoesNotContain("<", inner);
            Assert.DoesNotContain(">", inner);
            Assert.DoesNotContain("\u2028", inner);
            Assert.DoesNotContain("\u2029", inner);
            foreach (char c in inner) Assert.True(c >= 0x20 && c < 0x7f, "char U+" + ((int)c).ToString("X4"));

            // Every quote and backslash in the body is escaped: no bare quote ends the literal early.
            for (int i = 0; i < inner.Length; i++)
            {
                if (inner[i] == '\\')
                {
                    i++;
                    continue;
                }

                Assert.NotEqual('"', inner[i]);
            }
        }

        [Fact]
        public void JsonString_Null_IsEmptyString()
        {
            Assert.Equal("\"\"", DiagnosticsBundle.JsonString(null));
        }

        // ================================================================ Generate

        private static byte[] Gzip(string text)
        {
            using MemoryStream buffer = new MemoryStream();
            using (GZipStream gzip = new GZipStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
            {
                byte[] bytes = Encoding.UTF8.GetBytes(text);
                gzip.Write(bytes, 0, bytes.Length);
            }

            return buffer.ToArray();
        }

        private static string Gunzip(byte[] data)
        {
            using MemoryStream input = new MemoryStream(data);
            using GZipStream gzip = new GZipStream(input, CompressionMode.Decompress);
            using StreamReader reader = new StreamReader(gzip, Encoding.UTF8);
            return reader.ReadToEnd();
        }

        private static string WriteBytes(string root, string relative, byte[] bytes)
        {
            string full = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            File.WriteAllBytes(full, bytes);
            return full;
        }

        /// <summary>Parses the bundle file as the viewer would, after checking the one-statement script shape.</summary>
        private static JsonElement ReadBundle(string root, out string raw)
        {
            raw = File.ReadAllText(Path.Combine(root, DiagnosticsFormat.DataFileName), Encoding.ASCII);
            Assert.StartsWith(Prefix, raw);
            string trimmed = raw.TrimEnd('\n', '\r');
            Assert.EndsWith("};", trimmed);
            foreach (char c in raw) Assert.True(c < 128, "non-ASCII char U+" + ((int)c).ToString("X4"));

            string json = trimmed.Substring(Prefix.Length, trimmed.Length - Prefix.Length - 1);
            return JsonDocument.Parse(json).RootElement.Clone();
        }

        [Fact]
        public void Generate_EmptyRoot_FailsWithoutThrowing()
        {
            Assert.False(DiagnosticsBundle.Generate(null, 1, 100, null, out BundleResult result, out string error));
            Assert.NotNull(result);
            Assert.False(string.IsNullOrEmpty(error));
        }

        [Fact]
        public void Generate_WritesContract_GzEntriesVerbatim_PlainPartsGzippedOnTheFly()
        {
            using ConfigTempFolder tmp = new ConfigTempFolder();
            string root = Path.Combine(tmp.Path, "Diag & 'x' Jörg");

            string rollupText = "{\"type\":\"header\",\"kind\":\"rollup\"}\n{\"type\":\"perf_hour\"}\n";
            string oldPartText = "{\"type\":\"header\",\"part\":1}\n{\"type\":\"log\",\"msg\":\"</script>\"}\n";
            string livePartText = "{\"type\":\"header\",\"part\":2}\n{\"type\":\"event\"}\n{\"type\":\"log\",\"msg\":\"cut sho";

            byte[] rollupGz = Gzip(rollupText);
            byte[] oldPartGz = Gzip(oldPartText);
            WriteBytes(root, "rollups/" + DiagnosticsFileNames.RollupFileName(OldId), rollupGz);
            WriteBytes(root, "sessions/" + DiagnosticsFileNames.PartFileName(NewId, 1, true), oldPartGz);
            WriteBytes(root, "sessions/" + DiagnosticsFileNames.PartFileName(NewId, 2, false), Encoding.UTF8.GetBytes(livePartText));
            WriteBytes(root, "sessions/not-a-part.txt", new byte[] { 1, 2, 3 });
            WriteBytes(root, "rollups/junk.hourly.jsonl.gz", new byte[] { 1 });

            Assert.True(DiagnosticsBundle.Generate(root, 1797604800123, DiagnosticsFormat.BundleMaxBase64Bytes, null, out BundleResult result, out string error), error);

            Assert.Null(error);
            Assert.Equal(3, result.Files);
            Assert.Equal(3, result.Available);
            Assert.False(result.Truncated);
            Assert.False(File.Exists(Path.Combine(root, DiagnosticsFormat.DataFileName + ".tmp")));

            JsonElement bundle = ReadBundle(root, out string raw);
            Assert.Equal(DiagnosticsFormat.BundleFormat, bundle.GetProperty("format").GetInt32());
            Assert.Equal(1, bundle.GetProperty("format").GetInt32());
            Assert.Equal(Path.GetFullPath(root), bundle.GetProperty("folder").GetString());
            Assert.Equal(1797604800123, bundle.GetProperty("generated").GetInt64());
            Assert.False(bundle.GetProperty("truncated").GetBoolean());
            Assert.DoesNotContain("<", raw);
            Assert.DoesNotContain("&", raw);

            JsonElement[] files = new List<JsonElement>(bundle.GetProperty("files").EnumerateArray()).ToArray();
            Assert.Equal(3, files.Length);
            Assert.Equal("rollups/" + OldId + ".hourly.jsonl.gz", files[0].GetProperty("path").GetString());
            Assert.Equal("sessions/" + NewId + ".p002.jsonl.gz", files[1].GetProperty("path").GetString());
            Assert.Equal("sessions/" + NewId + ".p001.jsonl.gz", files[2].GetProperty("path").GetString());

            long b64Total = 0;
            foreach (JsonElement file in files)
            {
                byte[] gz = Convert.FromBase64String(file.GetProperty("b64").GetString());
                Assert.Equal(gz.Length, file.GetProperty("bytes").GetInt64());
                Assert.Equal(0x1f, gz[0]);
                Assert.Equal(0x8b, gz[1]);
                b64Total += file.GetProperty("b64").GetString().Length;
            }

            Assert.Equal(b64Total, result.Base64Bytes);
            Assert.Equal(rollupGz, Convert.FromBase64String(files[0].GetProperty("b64").GetString()));
            Assert.Equal(oldPartGz, Convert.FromBase64String(files[2].GetProperty("b64").GetString()));
            Assert.Equal(rollupText, Gunzip(Convert.FromBase64String(files[0].GetProperty("b64").GetString())));
            Assert.Equal(livePartText, Gunzip(Convert.FromBase64String(files[1].GetProperty("b64").GetString())));
            Assert.Equal(oldPartText, Gunzip(Convert.FromBase64String(files[2].GetProperty("b64").GetString())));

            // The live part is left plain on disk.
            Assert.True(File.Exists(Path.Combine(root, "sessions", DiagnosticsFileNames.PartFileName(NewId, 2, false))));
        }

        [Fact]
        public void Generate_LargeFile_Base64ChunkedCorrectly()
        {
            using ConfigTempFolder tmp = new ConfigTempFolder();
            byte[] random = new byte[200_001];
            new Random(42).NextBytes(random);
            string path = WriteBytes(tmp.Path, "sessions/" + DiagnosticsFileNames.PartFileName(NewId, 1, true), random);

            Assert.True(DiagnosticsBundle.Generate(tmp.Path, 5, DiagnosticsFormat.BundleMaxBase64Bytes, null, out BundleResult _, out string error), error);

            JsonElement file = Assert.Single(ReadBundle(tmp.Path, out _).GetProperty("files").EnumerateArray());
            Assert.Equal(File.ReadAllBytes(path), Convert.FromBase64String(file.GetProperty("b64").GetString()));
        }

        [Fact]
        public void Generate_EmptyFolder_EmptyFilesNotTruncated()
        {
            using ConfigTempFolder tmp = new ConfigTempFolder();
            string root = Path.Combine(tmp.Path, "new");

            Assert.True(DiagnosticsBundle.Generate(root, 7, 1000, null, out BundleResult result, out string error), error);

            JsonElement bundle = ReadBundle(root, out _);
            Assert.Equal(0, bundle.GetProperty("files").GetArrayLength());
            Assert.False(bundle.GetProperty("truncated").GetBoolean());
            Assert.Equal(0, result.Files);
        }

        [Fact]
        public void Generate_OverBudget_DropsOldestSessionPartsFirst_TruncatedTrue()
        {
            using ConfigTempFolder tmp = new ConfigTempFolder();
            byte[] gz300 = new byte[300]; // 400 base64 chars each; contents do not matter to the bundle
            gz300[0] = 0x1f;
            gz300[1] = 0x8b;

            WriteBytes(tmp.Path, "rollups/" + DiagnosticsFileNames.RollupFileName(OldId), gz300);
            WriteBytes(tmp.Path, "sessions/" + DiagnosticsFileNames.PartFileName(OldId, 1, true), gz300);
            WriteBytes(tmp.Path, "sessions/" + DiagnosticsFileNames.PartFileName(MidId, 1, true), gz300);
            WriteBytes(tmp.Path, "sessions/" + DiagnosticsFileNames.PartFileName(NewId, 1, true), gz300);

            Assert.True(DiagnosticsBundle.Generate(tmp.Path, 9, 1200, null, out BundleResult result, out string error), error);

            Assert.True(result.Truncated);
            Assert.Equal(3, result.Files);
            Assert.Equal(4, result.Available);
            Assert.Equal(1200, result.Base64Bytes);

            JsonElement bundle = ReadBundle(tmp.Path, out string raw);
            Assert.True(bundle.GetProperty("truncated").GetBoolean());
            Assert.EndsWith("\"truncated\":true};", raw.TrimEnd('\n'));
            List<string> paths = new List<string>();
            foreach (JsonElement f in bundle.GetProperty("files").EnumerateArray()) paths.Add(f.GetProperty("path").GetString());
            Assert.Equal(new[]
            {
                "rollups/" + OldId + ".hourly.jsonl.gz",
                "sessions/" + NewId + ".p001.jsonl.gz",
                "sessions/" + MidId + ".p001.jsonl.gz"
            }, paths);
        }

        [Fact]
        public void Generate_PlainPartWithGzTwin_OnlyGzCarried()
        {
            using ConfigTempFolder tmp = new ConfigTempFolder();
            byte[] gz = Gzip("{\"type\":\"header\"}\n");
            WriteBytes(tmp.Path, "sessions/" + DiagnosticsFileNames.PartFileName(NewId, 1, true), gz);
            WriteBytes(tmp.Path, "sessions/" + DiagnosticsFileNames.PartFileName(NewId, 1, false), Encoding.UTF8.GetBytes("{\"type\":\"other\"}\n"));

            Assert.True(DiagnosticsBundle.Generate(tmp.Path, 1, DiagnosticsFormat.BundleMaxBase64Bytes, null, out BundleResult result, out string error), error);

            JsonElement file = Assert.Single(ReadBundle(tmp.Path, out _).GetProperty("files").EnumerateArray());
            Assert.Equal(gz, Convert.FromBase64String(file.GetProperty("b64").GetString()));
            Assert.False(result.Truncated);
        }

        [Fact]
        public void Generate_Cancelled_KeepsOldBundle_NoTempLeft()
        {
            using ConfigTempFolder tmp = new ConfigTempFolder();
            WriteBytes(tmp.Path, "sessions/" + DiagnosticsFileNames.PartFileName(NewId, 1, true), Gzip("x\n"));
            string target = Path.Combine(tmp.Path, DiagnosticsFormat.DataFileName);
            File.WriteAllText(target, "old");

            Assert.False(DiagnosticsBundle.Generate(tmp.Path, 1, DiagnosticsFormat.BundleMaxBase64Bytes, () => true, out BundleResult _, out string error));

            Assert.Null(error);
            Assert.Equal("old", File.ReadAllText(target));
            Assert.False(File.Exists(target + DiagnosticsFileNames.TempSuffix));
        }

        [Fact]
        public void Generate_ReplacesPreviousBundle()
        {
            using ConfigTempFolder tmp = new ConfigTempFolder();
            string target = Path.Combine(tmp.Path, DiagnosticsFormat.DataFileName);
            File.WriteAllText(target, "old");

            Assert.True(DiagnosticsBundle.Generate(tmp.Path, 42, 100, null, out BundleResult _, out string error), error);

            Assert.Equal(42, ReadBundle(tmp.Path, out _).GetProperty("generated").GetInt64());
        }

        [Fact]
        public void Scan_ListsPartsAndRollups_PlainPartsNamedGz()
        {
            using ConfigTempFolder tmp = new ConfigTempFolder();
            WriteBytes(tmp.Path, "sessions/" + DiagnosticsFileNames.PartFileName(NewId, 4, false), new byte[10]);
            WriteBytes(tmp.Path, "sessions/" + DiagnosticsFileNames.PartFileName(NewId, 3, true), new byte[7]);
            WriteBytes(tmp.Path, "rollups/" + DiagnosticsFileNames.RollupFileName(MidId), new byte[5]);
            WriteBytes(tmp.Path, "sessions/" + DiagnosticsFileNames.PartFileName(NewId, 3, true) + ".tmp", new byte[1]);

            List<BundleSource> scanned = DiagnosticsBundle.Scan(tmp.Path);

            Assert.Equal(3, scanned.Count);
            BundleSource plain = scanned.Find(s => s.Part == 4);
            Assert.True(plain.Plain);
            Assert.Equal("sessions/" + NewId + ".p004.jsonl.gz", plain.BundlePath);
            Assert.Equal(0, plain.GzBytes);
            Assert.Equal(7, scanned.Find(s => s.Part == 3).GzBytes);
            BundleSource rollup = scanned.Find(s => s.Rollup);
            Assert.Equal(MidId, rollup.SessionId);
            Assert.Equal(5, rollup.GzBytes);
            Assert.Empty(DiagnosticsBundle.Scan(null));
            Assert.Empty(DiagnosticsBundle.Scan(Path.Combine(tmp.Path, "missing")));
        }
    }
}
