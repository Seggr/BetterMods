using System;
using System.Collections.Generic;
using System.Linq;
using BetterMods.Startup;
using Xunit;

namespace BetterMods.Tests
{
    public class EarlyLoadRulesTests
    {
        private const string GameVersion = "1.22.7";

        // ---------------------------------------------------------------- helpers

        /// <summary>A plain minimum-version test standing in for <c>ModLoader.SatisfiesVersion</c>.</summary>
        private static bool AtLeast(string required, string provided)
        {
            return Parse(provided).CompareTo(Parse(required)) >= 0;
        }

        private static Version Parse(string version)
        {
            int dash = version.IndexOf('-');
            if (dash > 0) version = version.Substring(0, dash);
            string[] parts = version.Split('.');
            int[] numbers = new int[4];
            for (int i = 0; i < parts.Length && i < 4; i++) numbers[i] = int.Parse(parts[i]);
            return new Version(numbers[0], numbers[1], numbers[2], numbers[3]);
        }

        private static EarlyLoadDeclaration Decl(bool withUnload = false)
        {
            return new EarlyLoadDeclaration
            {
                EarlyLoad = new EarlyLoadEntryPoint { TypeName = "Ns.Boot", MethodName = "Load" },
                EarlyUnload = withUnload ? new EarlyLoadEntryPoint { TypeName = "Ns.Boot", MethodName = "Unload" } : null
            };
        }

        /// <summary>A code mod that declares an early load and has exactly one root dll named after its id.</summary>
        private static EarlyLoadCopy Mod(string id, string version = "1.0.0", params (string id, string version)[] deps)
        {
            EarlyLoadCopy copy = new EarlyLoadCopy
            {
                ModId = id,
                Version = version,
                ModType = "code",
                Side = null,
                Declaration = Decl(),
                Path = "C:/Mods/" + id + "_" + version + ".zip",
                IsZip = true,
                Files = new List<string> { "modinfo.json", id + ".dll", "assets/" + id + "/lang/en.json" },
                FilesComplete = true
            };

            foreach ((string depId, string depVersion) in deps) copy.Dependencies.Add(new KeyValuePair<string, string>(depId, depVersion));
            return copy;
        }

        /// <summary>A code mod that does not declare an early load.</summary>
        private static EarlyLoadCopy Plain(string id, string version = "1.0.0", string type = "code", params string[] files)
        {
            EarlyLoadCopy copy = Mod(id, version);
            copy.Declaration = null;
            copy.ModType = type;
            if (files.Length > 0) copy.Files = new List<string>(files);
            return copy;
        }

        private static EarlyLoadInputs Inputs(params EarlyLoadCopy[] installed)
        {
            return new EarlyLoadInputs
            {
                Installed = new List<EarlyLoadCopy>(installed),
                GameVersion = GameVersion,
                Satisfies = AtLeast
            };
        }

        private static EarlyLoadPlan Run(EarlyLoadInputs inputs)
        {
            EarlyLoadPlan plan = EarlyLoadRules.Plan(inputs);
            AssertOneReasonEach(inputs, plan);
            return plan;
        }

        private static EarlyLoadPlan Run(params EarlyLoadCopy[] installed) => Run(Inputs(installed));

        /// <summary>
        /// Every mod with a declaring copy is either in Order or in Skipped, never both, at most once,
        /// with exactly one non-empty reason; nothing else is reported.
        /// </summary>
        private static void AssertOneReasonEach(EarlyLoadInputs inputs, EarlyLoadPlan plan)
        {
            HashSet<string> declaring = new HashSet<string>(
                inputs.Installed.Where(c => c?.ModId != null && (c.Declaration != null || c.DeclarationProblem != null)).Select(c => c.ModId),
                StringComparer.Ordinal);

            List<string> ordered = plan.Order.Select(c => c.ModId).ToList();
            List<string> skipped = plan.Skipped.Select(s => s.ModId).ToList();

            Assert.Equal(ordered.Count, ordered.Distinct().Count());
            Assert.Equal(skipped.Count, skipped.Distinct().Count());
            Assert.Empty(ordered.Intersect(skipped));
            Assert.Equal(declaring.OrderBy(x => x, StringComparer.Ordinal), ordered.Concat(skipped).OrderBy(x => x, StringComparer.Ordinal));

            foreach (EarlyLoadSkip skip in plan.Skipped)
            {
                Assert.False(string.IsNullOrWhiteSpace(skip.Reason), "skip of " + skip.ModId + " has no reason");
            }

            foreach (EarlyLoadCopy copy in plan.Order)
            {
                Assert.True(plan.RootDll.ContainsKey(copy.ModId), copy.ModId + " has no root dll");
                Assert.True(plan.CodeDependencies.ContainsKey(copy.ModId), copy.ModId + " has no code dependency list");
            }
        }

        private static string Reason(EarlyLoadPlan plan, string id)
        {
            EarlyLoadSkip skip = plan.Skipped.SingleOrDefault(s => s.ModId == id);
            Assert.True(skip != null, id + " was not skipped; order: " + string.Join(",", plan.Order.Select(c => c.ModId)));
            return skip.Reason;
        }

        private static void AssertSkipped(EarlyLoadPlan plan, string id, string reasonFragment)
        {
            Assert.Contains(reasonFragment, Reason(plan, id));
            Assert.DoesNotContain(plan.Order, c => c.ModId == id);
        }

        private static void AssertPlanned(EarlyLoadPlan plan, EarlyLoadCopy copy)
        {
            Assert.Contains(copy, plan.Order);
            Assert.DoesNotContain(plan.Skipped, s => s.ModId == copy.ModId);
        }

        private static List<string> L(params string[] items) => new List<string>(items);

        [Fact]
        public void OpenLicense_IsSkipped_WithItsDependents()
        {
            EarlyLoadCopy licensed = Mod("alpha");
            EarlyLoadCopy dependent = Mod("beta", "1.0.0", ("alpha", "1.0.0"));
            EarlyLoadCopy other = Mod("gamma");
            AssertPlanned(Run(licensed, dependent, other), licensed);

            licensed.LicenseOpen = true;
            EarlyLoadPlan plan = Run(licensed, dependent, other);

            AssertSkipped(plan, "alpha", "license has not been accepted");
            Assert.DoesNotContain(plan.Order, c => c.ModId == "beta");
            AssertPlanned(plan, other);
        }

        // ---------------------------------------------------------------- entry point

        [Theory]
        [InlineData("Ns.Type.Method", "Ns.Type", "Method")]
        [InlineData("Type.Method", "Type", "Method")]
        [InlineData("A.B.C.D.Init", "A.B.C.D", "Init")]
        [InlineData("Ns.Outer+Inner.Init", "Ns.Outer+Inner", "Init")]
        [InlineData("Ns.Outer+Mid+Inner.Init", "Ns.Outer+Mid+Inner", "Init")]
        [InlineData("_ns._Type._m1", "_ns._Type", "_m1")]
        [InlineData("Ns.Gen`1.Init", "Ns.Gen`1", "Init")]
        public void EntryPoint_ParsesValidShapes(string spec, string type, string method)
        {
            Assert.True(EarlyLoadEntryPoint.TryParse(spec, out EarlyLoadEntryPoint point, out string problem));
            Assert.Null(problem);
            Assert.Equal(type, point.TypeName);
            Assert.Equal(method, point.MethodName);
            Assert.Equal(spec, point.ToString());
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("NoDot")]
        [InlineData(".Method")]
        [InlineData("Ns.Type.")]
        [InlineData("Ns.Type.1Method")]
        [InlineData("Ns.Type.Me-thod")]
        [InlineData("Ns.Type.Method()")]
        [InlineData("Ns..Type.Method")]
        [InlineData("Ns.1Type.Method")]
        [InlineData("Ns.Ty pe.Method")]
        [InlineData("Ns.Outer+.Method")]
        [InlineData("Ns.+Inner.Method")]
        [InlineData("Ns.Type/Other.Method")]
        [InlineData("Ns.`1.Method")]
        public void EntryPoint_RefusesBadShapes(string spec)
        {
            Assert.False(EarlyLoadEntryPoint.TryParse(spec, out EarlyLoadEntryPoint point, out string problem));
            Assert.Null(point);
            Assert.False(string.IsNullOrWhiteSpace(problem));
        }

        // ---------------------------------------------------------------- declaration

        private static bool Declaration(string json, out EarlyLoadDeclaration declaration, out string problem)
        {
            return EarlyLoadRules.TryParseDeclaration(json, out declaration, out problem);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("{")]
        [InlineData("not json")]
        [InlineData("[1,2]")]
        [InlineData("\"betterMods\"")]
        [InlineData("{ \"modid\": \"x\" }")]
        [InlineData("{ \"betterMods\": null }")]
        [InlineData("{ \"betterMods\": {} }")]
        [InlineData("{ \"betterMods\": { \"other\": \"Ns.T.M\" } }")]
        [InlineData("{ \"betterMods\": { \"earlyLoad\": null } }")]
        [InlineData("{ \"betterMods\": { \"earlyLoad\": null, \"earlyUnload\": null } }")]
        [InlineData("{ \"earlyLoad\": \"Ns.T.M\" }")]
        public void Declaration_NothingDeclared_FalseWithoutProblem(string json)
        {
            Assert.False(Declaration(json, out EarlyLoadDeclaration declaration, out string problem));
            Assert.Null(declaration);
            Assert.Null(problem);
        }

        [Theory]
        [InlineData("\"Ns.T.M\"")]
        [InlineData("[]")]
        [InlineData("[ { \"earlyLoad\": \"Ns.T.M\" } ]")]
        [InlineData("1")]
        [InlineData("true")]
        public void Declaration_BlockNotAnObject_Problem(string block)
        {
            Assert.False(Declaration("{ \"betterMods\": " + block + " }", out EarlyLoadDeclaration declaration, out string problem));
            Assert.Null(declaration);
            Assert.Equal("\"betterMods\" is not an object", problem);
        }

        [Fact]
        public void Declaration_UnloadWithoutLoad_Problem()
        {
            Assert.False(Declaration("{ \"betterMods\": { \"earlyUnload\": \"Ns.T.Off\" } }", out EarlyLoadDeclaration declaration, out string problem));
            Assert.Null(declaration);
            Assert.Equal("\"earlyUnload\" without \"earlyLoad\"", problem);

            Assert.False(Declaration("{ \"betterMods\": { \"earlyLoad\": null, \"earlyUnload\": \"Ns.T.Off\" } }", out _, out problem));
            Assert.Equal("\"earlyUnload\" without \"earlyLoad\"", problem);
        }

        [Theory]
        [InlineData("1")]
        [InlineData("true")]
        [InlineData("[\"Ns.T.M\"]")]
        [InlineData("{ \"type\": \"Ns.T\" }")]
        public void Declaration_LoadNotAString_Problem(string value)
        {
            Assert.False(Declaration("{ \"betterMods\": { \"earlyLoad\": " + value + " } }", out EarlyLoadDeclaration declaration, out string problem));
            Assert.Null(declaration);
            Assert.Equal("\"earlyLoad\" is not a string", problem);
        }

        [Theory]
        [InlineData("1")]
        [InlineData("false")]
        [InlineData("[]")]
        [InlineData("{}")]
        public void Declaration_UnloadNotAString_Problem(string value)
        {
            Assert.False(Declaration("{ \"betterMods\": { \"earlyLoad\": \"Ns.T.On\", \"earlyUnload\": " + value + " } }",
                out EarlyLoadDeclaration declaration, out string problem));
            Assert.Null(declaration);
            Assert.Equal("\"earlyUnload\" is not a string", problem);
        }

        [Theory]
        [InlineData("")]
        [InlineData("NoDot")]
        [InlineData("Ns.Type.")]
        [InlineData("Ns..Type.M")]
        [InlineData("Ns.Type.M()")]
        public void Declaration_BadLoadShape_ProblemNamesTheKey(string spec)
        {
            Assert.False(Declaration("{ \"betterMods\": { \"earlyLoad\": \"" + spec + "\" } }", out EarlyLoadDeclaration declaration, out string problem));
            Assert.Null(declaration);
            Assert.StartsWith("\"earlyLoad\": ", problem);
        }

        [Theory]
        [InlineData("")]
        [InlineData("NoDot")]
        [InlineData(".M")]
        [InlineData("Ns.Outer+.M")]
        public void Declaration_BadUnloadShape_ProblemNamesTheKey(string spec)
        {
            Assert.False(Declaration("{ \"betterMods\": { \"earlyLoad\": \"Ns.T.On\", \"earlyUnload\": \"" + spec + "\" } }",
                out EarlyLoadDeclaration declaration, out string problem));
            Assert.Null(declaration);
            Assert.StartsWith("\"earlyUnload\": ", problem);
        }

        [Fact]
        public void Declaration_LoadOnly()
        {
            Assert.True(Declaration("{ \"modid\": \"x\", \"betterMods\": { \"earlyLoad\": \"Ns.Boot.Load\" } }", out EarlyLoadDeclaration declaration, out string problem));
            Assert.Null(problem);
            Assert.Equal("Ns.Boot", declaration.EarlyLoad.TypeName);
            Assert.Equal("Load", declaration.EarlyLoad.MethodName);
            Assert.Null(declaration.EarlyUnload);
        }

        [Fact]
        public void Declaration_LoadAndUnload()
        {
            Assert.True(Declaration("{ \"betterMods\": { \"earlyLoad\": \"Ns.Boot.Load\", \"earlyUnload\": \"Ns.Boot.Unload\" } }",
                out EarlyLoadDeclaration declaration, out string problem));
            Assert.Null(problem);
            Assert.Equal("Ns.Boot.Load", declaration.EarlyLoad.ToString());
            Assert.Equal("Ns.Boot.Unload", declaration.EarlyUnload.ToString());
        }

        [Fact]
        public void Declaration_NullUnload_IsNotDeclared()
        {
            Assert.True(Declaration("{ \"betterMods\": { \"earlyLoad\": \"Ns.Boot.Load\", \"earlyUnload\": null } }",
                out EarlyLoadDeclaration declaration, out string problem));
            Assert.Null(problem);
            Assert.Null(declaration.EarlyUnload);
        }

        [Theory]
        [InlineData("betterMods", "earlyLoad", "earlyUnload")]
        [InlineData("BETTERMODS", "EARLYLOAD", "EARLYUNLOAD")]
        [InlineData("bettermods", "earlyload", "earlyunload")]
        [InlineData("BetterMods", "EarlyLoad", "EarlyUnload")]
        public void Declaration_KeysMatchAnyCase(string block, string load, string unload)
        {
            string json = "{ \"" + block + "\": { \"" + load + "\": \"Ns.Boot.Load\", \"" + unload + "\": \"Ns.Boot.Unload\" } }";
            Assert.True(Declaration(json, out EarlyLoadDeclaration declaration, out string problem));
            Assert.Null(problem);
            Assert.Equal("Load", declaration.EarlyLoad.MethodName);
            Assert.Equal("Unload", declaration.EarlyUnload.MethodName);
        }

        [Fact]
        public void Declaration_LastMatchingKeyWins()
        {
            string json = "{ \"betterMods\": { \"earlyLoad\": \"Ns.A.First\" }, \"BETTERMODS\": { \"earlyLoad\": \"Ns.B.Second\", \"EarlyLoad\": \"Ns.B.Third\" } }";
            Assert.True(Declaration(json, out EarlyLoadDeclaration declaration, out _));
            Assert.Equal("Ns.B.Third", declaration.EarlyLoad.ToString());
        }

        [Fact]
        public void Declaration_NestedTypeKeepsThePlus()
        {
            Assert.True(Declaration("{ \"betterMods\": { \"earlyLoad\": \"Ns.Outer+Inner.Load\", \"earlyUnload\": \"Ns.Outer+Inner.Unload\" } }",
                out EarlyLoadDeclaration declaration, out _));
            Assert.Equal("Ns.Outer+Inner", declaration.EarlyLoad.TypeName);
            Assert.Equal("Ns.Outer+Inner", declaration.EarlyUnload.TypeName);
        }

        [Fact]
        public void Declaration_ToleratesBomCommentsAndTrailingCommas()
        {
            string json = "\uFEFF{ // the mod\n \"modid\": \"x\", /* block */ \"betterMods\": { \"earlyLoad\": \"Ns.Boot.Load\", }, }";
            Assert.True(Declaration(json, out EarlyLoadDeclaration declaration, out string problem));
            Assert.Null(problem);
            Assert.Equal("Ns.Boot.Load", declaration.EarlyLoad.ToString());
        }

        // ---------------------------------------------------------------- declaration: custom.betterMods

        private static bool Declaration(string json, out EarlyLoadDeclaration declaration, out string problem, out EarlyLoadDeclarationLocation location)
        {
            return EarlyLoadRules.TryParseDeclaration(json, out declaration, out problem, out location);
        }

        /// <summary>A modinfo with <paramref name="block"/> as <c>custom.betterMods</c> (raw JSON).</summary>
        private static string Nested(string block) => "{ \"modid\": \"x\", \"custom\": { \"betterMods\": " + block + " } }";

        private const string RootValid = "\"betterMods\": { \"earlyLoad\": \"Ns.Root.Load\" }";

        [Fact]
        public void Keys_AreCustomAndBetterMods()
        {
            Assert.Equal("custom", EarlyLoadRules.CustomKey);
            Assert.Equal("betterMods", EarlyLoadRules.DeclarationKey);
        }

        [Fact]
        public void Custom_LoadOnly()
        {
            Assert.True(Declaration(Nested("{ \"earlyLoad\": \"Ns.Boot.Load\" }"),
                out EarlyLoadDeclaration declaration, out string problem, out EarlyLoadDeclarationLocation location));
            Assert.Null(problem);
            Assert.Equal(EarlyLoadDeclarationLocation.Custom, location);
            Assert.Equal("Ns.Boot", declaration.EarlyLoad.TypeName);
            Assert.Equal("Load", declaration.EarlyLoad.MethodName);
            Assert.Null(declaration.EarlyUnload);
        }

        [Fact]
        public void Custom_LoadAndUnload()
        {
            Assert.True(Declaration(Nested("{ \"earlyLoad\": \"Ns.Boot.Load\", \"earlyUnload\": \"Ns.Outer+Inner.Unload\" }"),
                out EarlyLoadDeclaration declaration, out string problem, out EarlyLoadDeclarationLocation location));
            Assert.Null(problem);
            Assert.Equal(EarlyLoadDeclarationLocation.Custom, location);
            Assert.Equal("Ns.Boot.Load", declaration.EarlyLoad.ToString());
            Assert.Equal("Ns.Outer+Inner", declaration.EarlyUnload.TypeName);
            Assert.Equal("Unload", declaration.EarlyUnload.MethodName);
        }

        [Fact]
        public void Custom_NullUnload_IsNotDeclared()
        {
            Assert.True(Declaration(Nested("{ \"earlyLoad\": \"Ns.Boot.Load\", \"earlyUnload\": null }"),
                out EarlyLoadDeclaration declaration, out string problem, out EarlyLoadDeclarationLocation location));
            Assert.Null(problem);
            Assert.Equal(EarlyLoadDeclarationLocation.Custom, location);
            Assert.Null(declaration.EarlyUnload);
        }

        [Fact]
        public void Custom_ThreeParameterOverloadAgrees()
        {
            string json = Nested("{ \"earlyLoad\": \"Ns.Boot.Load\", \"earlyUnload\": \"Ns.Boot.Unload\" }");
            Assert.True(Declaration(json, out EarlyLoadDeclaration declaration, out string problem));
            Assert.Null(problem);
            Assert.Equal("Ns.Boot.Load", declaration.EarlyLoad.ToString());
            Assert.Equal("Ns.Boot.Unload", declaration.EarlyUnload.ToString());

            Assert.False(Declaration(Nested("\"Ns.T.M\""), out declaration, out problem));
            Assert.Null(declaration);
            Assert.Equal("\"custom.betterMods\" is not an object", problem);
        }

        [Fact]
        public void Custom_SiblingKeysInCustomAreIgnored()
        {
            string json = "{ \"custom\": { \"othermod\": { \"x\": 1 }, \"betterMods\": { \"earlyLoad\": \"Ns.Boot.Load\" }, \"flag\": true } }";
            Assert.True(Declaration(json, out EarlyLoadDeclaration declaration, out string problem, out EarlyLoadDeclarationLocation location));
            Assert.Null(problem);
            Assert.Equal(EarlyLoadDeclarationLocation.Custom, location);
            Assert.Equal("Ns.Boot.Load", declaration.EarlyLoad.ToString());
        }

        [Fact]
        public void Root_StillParsed_AsLegacy()
        {
            Assert.True(Declaration("{ \"modid\": \"x\", " + RootValid + " }",
                out EarlyLoadDeclaration declaration, out string problem, out EarlyLoadDeclarationLocation location));
            Assert.Null(problem);
            Assert.Equal(EarlyLoadDeclarationLocation.Root, location);
            Assert.Equal("Ns.Root.Load", declaration.EarlyLoad.ToString());
            Assert.NotNull(EarlyLoadRules.DeclarationNote(location));
        }

        [Fact]
        public void Root_Broken_LocationRoot_RootProblem()
        {
            Assert.False(Declaration("{ \"betterMods\": [] }",
                out EarlyLoadDeclaration declaration, out string problem, out EarlyLoadDeclarationLocation location));
            Assert.Null(declaration);
            Assert.Equal(EarlyLoadDeclarationLocation.Root, location);
            Assert.Equal("\"betterMods\" is not an object", problem);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Both_Valid_CustomWins(bool rootFirst)
        {
            string custom = "\"custom\": { \"betterMods\": { \"earlyLoad\": \"Ns.Custom.Load\", \"earlyUnload\": \"Ns.Custom.Unload\" } }";
            string root = "\"betterMods\": { \"earlyLoad\": \"Ns.Root.Load\", \"earlyUnload\": \"Ns.Root.Unload\" }";
            string json = rootFirst ? "{ " + root + ", " + custom + " }" : "{ " + custom + ", " + root + " }";

            Assert.True(Declaration(json, out EarlyLoadDeclaration declaration, out string problem, out EarlyLoadDeclarationLocation location));
            Assert.Null(problem);
            Assert.Equal(EarlyLoadDeclarationLocation.CustomAndRoot, location);
            Assert.Equal("Ns.Custom.Load", declaration.EarlyLoad.ToString());
            Assert.Equal("Ns.Custom.Unload", declaration.EarlyUnload.ToString());
        }

        [Theory]
        [InlineData("\"Ns.T.M\"", "\"custom.betterMods\" is not an object")]
        [InlineData("[]", "\"custom.betterMods\" is not an object")]
        [InlineData("1", "\"custom.betterMods\" is not an object")]
        [InlineData("{ \"earlyLoad\": 1 }", "\"earlyLoad\" is not a string")]
        [InlineData("{ \"earlyUnload\": \"Ns.T.Off\" }", "\"earlyUnload\" without \"earlyLoad\"")]
        [InlineData("{ \"earlyLoad\": \"Ns.T.On\", \"earlyUnload\": false }", "\"earlyUnload\" is not a string")]
        [InlineData("{ \"earlyLoad\": \"NoDot\" }", "\"earlyLoad\": 'NoDot' is not Namespace.Type.Method")]
        public void Both_NestedBroken_RootValid_NestedProblemWins(string nestedBlock, string expectedProblem)
        {
            string json = "{ " + RootValid + ", \"custom\": { \"betterMods\": " + nestedBlock + " } }";
            Assert.False(Declaration(json, out EarlyLoadDeclaration declaration, out string problem, out EarlyLoadDeclarationLocation location));
            Assert.Null(declaration);
            Assert.Equal(EarlyLoadDeclarationLocation.CustomAndRoot, location);
            Assert.Equal(expectedProblem, problem);
        }

        [Theory]
        [InlineData("{}")]
        [InlineData("{ \"earlyLoad\": null }")]
        public void Both_NestedDeclaresNothing_RootIgnored(string nestedBlock)
        {
            // A non-null custom.betterMods is THE declaration even when it declares nothing.
            string json = "{ " + RootValid + ", \"custom\": { \"betterMods\": " + nestedBlock + " } }";
            Assert.False(Declaration(json, out EarlyLoadDeclaration declaration, out string problem, out EarlyLoadDeclarationLocation location));
            Assert.Null(declaration);
            Assert.Null(problem);
            Assert.Equal(EarlyLoadDeclarationLocation.CustomAndRoot, location);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("null")]
        [InlineData("\"text\"")]
        [InlineData("[]")]
        [InlineData("[ { \"betterMods\": { \"earlyLoad\": \"Ns.T.M\" } } ]")]
        [InlineData("1")]
        [InlineData("{}")]
        [InlineData("{ \"betterMods\": null }")]
        [InlineData("{ \"other\": { \"earlyLoad\": \"Ns.T.M\" } }")]
        public void NoNestedBlock_FallsBackToRoot(string customValue)
        {
            string custom = customValue == null ? "" : ", \"custom\": " + customValue;

            Assert.True(Declaration("{ " + RootValid + custom + " }",
                out EarlyLoadDeclaration declaration, out string problem, out EarlyLoadDeclarationLocation location));
            Assert.Null(problem);
            Assert.Equal(EarlyLoadDeclarationLocation.Root, location);
            Assert.Equal("Ns.Root.Load", declaration.EarlyLoad.ToString());

            Assert.False(Declaration("{ \"modid\": \"x\"" + custom + " }", out declaration, out problem, out location));
            Assert.Null(declaration);
            Assert.Null(problem);
            Assert.Equal(EarlyLoadDeclarationLocation.None, location);
        }

        [Fact]
        public void BetterModsOutsideCustom_NotRead()
        {
            string json = "{ \"other\": { \"betterMods\": { \"earlyLoad\": \"Ns.T.M\" } }, \"custom\": { \"inner\": { \"betterMods\": { \"earlyLoad\": \"Ns.T.M\" } } } }";
            Assert.False(Declaration(json, out EarlyLoadDeclaration declaration, out string problem, out EarlyLoadDeclarationLocation location));
            Assert.Null(declaration);
            Assert.Null(problem);
            Assert.Equal(EarlyLoadDeclarationLocation.None, location);
        }

        [Theory]
        [InlineData("\"Ns.T.M\"")]
        [InlineData("[]")]
        [InlineData("[ { \"earlyLoad\": \"Ns.T.M\" } ]")]
        [InlineData("1")]
        [InlineData("true")]
        public void Custom_BlockNotAnObject_Problem(string block)
        {
            Assert.False(Declaration(Nested(block), out EarlyLoadDeclaration declaration, out string problem, out EarlyLoadDeclarationLocation location));
            Assert.Null(declaration);
            Assert.Equal(EarlyLoadDeclarationLocation.Custom, location);
            Assert.Equal("\"custom.betterMods\" is not an object", problem);
        }

        [Theory]
        [InlineData("custom", "betterMods", "earlyLoad", "earlyUnload")]
        [InlineData("Custom", "BETTERMODS", "EarlyLoad", "EarlyUnload")]
        [InlineData("CUSTOM", "BetterMods", "EARLYLOAD", "EARLYUNLOAD")]
        [InlineData("cUsToM", "bettermods", "earlyload", "earlyunload")]
        public void Custom_KeysMatchAnyCase(string customKey, string block, string load, string unload)
        {
            string json = "{ \"" + customKey + "\": { \"" + block + "\": { \"" + load + "\": \"Ns.Boot.Load\", \"" + unload + "\": \"Ns.Boot.Unload\" } } }";
            Assert.True(Declaration(json, out EarlyLoadDeclaration declaration, out string problem, out EarlyLoadDeclarationLocation location));
            Assert.Null(problem);
            Assert.Equal(EarlyLoadDeclarationLocation.Custom, location);
            Assert.Equal("Load", declaration.EarlyLoad.MethodName);
            Assert.Equal("Unload", declaration.EarlyUnload.MethodName);
        }

        [Fact]
        public void Custom_LastMatchingCustomKeyWins()
        {
            string json = "{ \"custom\": { \"betterMods\": { \"earlyLoad\": \"Ns.A.First\" } }, \"Custom\": { \"betterMods\": { \"earlyLoad\": \"Ns.B.Second\" } } }";
            Assert.True(Declaration(json, out EarlyLoadDeclaration declaration, out _, out EarlyLoadDeclarationLocation location));
            Assert.Equal(EarlyLoadDeclarationLocation.Custom, location);
            Assert.Equal("Ns.B.Second", declaration.EarlyLoad.ToString());
        }

        [Theory]
        [InlineData("null")]
        [InlineData("{}")]
        [InlineData("{ \"betterMods\": null }")]
        [InlineData("\"text\"")]
        public void Custom_LastCustomKeyWithoutBlock_HidesAnEarlierOne(string lastCustom)
        {
            string earlier = "\"custom\": { \"betterMods\": { \"earlyLoad\": \"Ns.A.First\" } }";

            Assert.False(Declaration("{ " + earlier + ", \"CUSTOM\": " + lastCustom + " }",
                out EarlyLoadDeclaration declaration, out string problem, out EarlyLoadDeclarationLocation location));
            Assert.Null(declaration);
            Assert.Null(problem);
            Assert.Equal(EarlyLoadDeclarationLocation.None, location);

            Assert.True(Declaration("{ " + earlier + ", \"CUSTOM\": " + lastCustom + ", " + RootValid + " }",
                out declaration, out problem, out location));
            Assert.Null(problem);
            Assert.Equal(EarlyLoadDeclarationLocation.Root, location);
            Assert.Equal("Ns.Root.Load", declaration.EarlyLoad.ToString());
        }

        [Fact]
        public void Custom_LastMatchingBlockAndEntryKeyWins()
        {
            string json = Nested("{ \"earlyLoad\": \"Ns.A.First\" }, \"BETTERMODS\": { \"earlyLoad\": \"Ns.B.Second\", \"EarlyLoad\": \"Ns.B.Third\" }");
            Assert.True(Declaration(json, out EarlyLoadDeclaration declaration, out _, out EarlyLoadDeclarationLocation location));
            Assert.Equal(EarlyLoadDeclarationLocation.Custom, location);
            Assert.Equal("Ns.B.Third", declaration.EarlyLoad.ToString());
        }

        [Fact]
        public void Custom_LastBlockKeyNull_NestedAbsent()
        {
            string json = Nested("{ \"earlyLoad\": \"Ns.A.First\" }, \"BetterMods\": null");
            Assert.False(Declaration(json, out EarlyLoadDeclaration declaration, out string problem, out EarlyLoadDeclarationLocation location));
            Assert.Null(declaration);
            Assert.Null(problem);
            Assert.Equal(EarlyLoadDeclarationLocation.None, location);
        }

        [Fact]
        public void Root_LastMatchWins_AlongsideCustom()
        {
            // The top-level block's own last-match rule still decides presence: a trailing null hides it.
            string json = "{ " + RootValid + ", \"BETTERMODS\": null, \"custom\": { \"betterMods\": { \"earlyLoad\": \"Ns.Custom.Load\" } } }";
            Assert.True(Declaration(json, out EarlyLoadDeclaration declaration, out _, out EarlyLoadDeclarationLocation location));
            Assert.Equal(EarlyLoadDeclarationLocation.Custom, location);
            Assert.Equal("Ns.Custom.Load", declaration.EarlyLoad.ToString());
        }

        [Theory]
        [InlineData("{}")]
        [InlineData("{ \"other\": \"Ns.T.M\" }")]
        [InlineData("{ \"earlyLoad\": null }")]
        [InlineData("{ \"earlyLoad\": null, \"earlyUnload\": null }")]
        public void Custom_BlockDeclaresNothing_FalseWithoutProblem(string block)
        {
            Assert.False(Declaration(Nested(block), out EarlyLoadDeclaration declaration, out string problem, out EarlyLoadDeclarationLocation location));
            Assert.Null(declaration);
            Assert.Null(problem);
            Assert.Equal(EarlyLoadDeclarationLocation.Custom, location);
        }

        [Fact]
        public void Custom_UnloadWithoutLoad_Problem()
        {
            Assert.False(Declaration(Nested("{ \"earlyUnload\": \"Ns.T.Off\" }"), out EarlyLoadDeclaration declaration, out string problem, out EarlyLoadDeclarationLocation location));
            Assert.Null(declaration);
            Assert.Equal(EarlyLoadDeclarationLocation.Custom, location);
            Assert.Equal("\"earlyUnload\" without \"earlyLoad\"", problem);

            Assert.False(Declaration(Nested("{ \"earlyLoad\": null, \"earlyUnload\": \"Ns.T.Off\" }"), out _, out problem, out _));
            Assert.Equal("\"earlyUnload\" without \"earlyLoad\"", problem);
        }

        [Theory]
        [InlineData("1")]
        [InlineData("true")]
        [InlineData("[\"Ns.T.M\"]")]
        [InlineData("{ \"type\": \"Ns.T\" }")]
        public void Custom_LoadNotAString_Problem(string value)
        {
            Assert.False(Declaration(Nested("{ \"earlyLoad\": " + value + " }"), out EarlyLoadDeclaration declaration, out string problem, out EarlyLoadDeclarationLocation location));
            Assert.Null(declaration);
            Assert.Equal(EarlyLoadDeclarationLocation.Custom, location);
            Assert.Equal("\"earlyLoad\" is not a string", problem);
        }

        [Theory]
        [InlineData("1")]
        [InlineData("false")]
        [InlineData("[]")]
        [InlineData("{}")]
        public void Custom_UnloadNotAString_Problem(string value)
        {
            Assert.False(Declaration(Nested("{ \"earlyLoad\": \"Ns.T.On\", \"earlyUnload\": " + value + " }"),
                out EarlyLoadDeclaration declaration, out string problem, out EarlyLoadDeclarationLocation location));
            Assert.Null(declaration);
            Assert.Equal(EarlyLoadDeclarationLocation.Custom, location);
            Assert.Equal("\"earlyUnload\" is not a string", problem);
        }

        [Theory]
        [InlineData("")]
        [InlineData("NoDot")]
        [InlineData("Ns.Type.")]
        [InlineData("Ns..Type.M")]
        [InlineData("Ns.Type.M()")]
        public void Custom_BadLoadShape_SameProblemAsRoot(string spec)
        {
            string block = "{ \"earlyLoad\": \"" + spec + "\" }";
            Assert.False(Declaration(Nested(block), out EarlyLoadDeclaration declaration, out string problem, out EarlyLoadDeclarationLocation location));
            Assert.Null(declaration);
            Assert.Equal(EarlyLoadDeclarationLocation.Custom, location);
            Assert.StartsWith("\"earlyLoad\": ", problem);

            Assert.False(Declaration("{ \"betterMods\": " + block + " }", out _, out string rootProblem));
            Assert.Equal(rootProblem, problem);
        }

        [Theory]
        [InlineData("")]
        [InlineData("NoDot")]
        [InlineData(".M")]
        [InlineData("Ns.Outer+.M")]
        public void Custom_BadUnloadShape_SameProblemAsRoot(string spec)
        {
            string block = "{ \"earlyLoad\": \"Ns.T.On\", \"earlyUnload\": \"" + spec + "\" }";
            Assert.False(Declaration(Nested(block), out EarlyLoadDeclaration declaration, out string problem, out EarlyLoadDeclarationLocation location));
            Assert.Null(declaration);
            Assert.Equal(EarlyLoadDeclarationLocation.Custom, location);
            Assert.StartsWith("\"earlyUnload\": ", problem);

            Assert.False(Declaration("{ \"betterMods\": " + block + " }", out _, out string rootProblem));
            Assert.Equal(rootProblem, problem);
        }

        [Fact]
        public void Custom_ToleratesBomCommentsAndTrailingCommas()
        {
            string json = "﻿{ // the mod\n \"modid\": \"x\", /* other mods */ \"custom\": { // ours\n \"betterMods\": { \"earlyLoad\": \"Ns.Boot.Load\", /* x */ \"earlyUnload\": \"Ns.Boot.Unload\", }, }, }";
            Assert.True(Declaration(json, out EarlyLoadDeclaration declaration, out string problem, out EarlyLoadDeclarationLocation location));
            Assert.Null(problem);
            Assert.Equal(EarlyLoadDeclarationLocation.Custom, location);
            Assert.Equal("Ns.Boot.Load", declaration.EarlyLoad.ToString());
            Assert.Equal("Ns.Boot.Unload", declaration.EarlyUnload.ToString());
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("{")]
        [InlineData("not json")]
        [InlineData("[1,2]")]
        [InlineData("\"custom\"")]
        [InlineData("{ \"custom\": { \"betterMods\": { \"earlyLoad\": \"Ns.T.M\" } }")]
        [InlineData("{ \"custom\": { \"betterMods\": { \"earlyLoad\": \"Ns.T.M\" } } } trailing")]
        [InlineData("{ \"custom\": { \"betterMods\": [ } }")]
        public void Unreadable_FalseNone(string json)
        {
            Assert.False(Declaration(json, out EarlyLoadDeclaration declaration, out string problem, out EarlyLoadDeclarationLocation location));
            Assert.Null(declaration);
            Assert.Null(problem);
            Assert.Equal(EarlyLoadDeclarationLocation.None, location);
        }

        [Theory]
        [InlineData(EarlyLoadDeclarationLocation.None)]
        [InlineData(EarlyLoadDeclarationLocation.Custom)]
        public void DeclarationNote_NothingToSay(EarlyLoadDeclarationLocation location)
        {
            Assert.Null(EarlyLoadRules.DeclarationNote(location));
        }

        [Fact]
        public void DeclarationNote_Root()
        {
            string note = EarlyLoadRules.DeclarationNote(EarlyLoadDeclarationLocation.Root);
            Assert.StartsWith("declares its betterMods block at the top level of modinfo.json; ", note);
            Assert.Contains("\"custom\"", note);
            Assert.DoesNotContain("\n", note);
        }

        [Fact]
        public void DeclarationNote_CustomAndRoot()
        {
            string note = EarlyLoadRules.DeclarationNote(EarlyLoadDeclarationLocation.CustomAndRoot);
            Assert.StartsWith("has both custom.betterMods and a top-level betterMods block; using custom.betterMods ", note);
            Assert.DoesNotContain("\n", note);
        }

        [Fact]
        public void DeclarationNote_EveryLocationCovered()
        {
            foreach (EarlyLoadDeclarationLocation location in Enum.GetValues(typeof(EarlyLoadDeclarationLocation)))
            {
                bool expectNote = location == EarlyLoadDeclarationLocation.Root || location == EarlyLoadDeclarationLocation.CustomAndRoot;
                Assert.Equal(expectNote, EarlyLoadRules.DeclarationNote(location) != null);
            }

            Assert.NotEqual(EarlyLoadRules.DeclarationNote(EarlyLoadDeclarationLocation.Root),
                EarlyLoadRules.DeclarationNote(EarlyLoadDeclarationLocation.CustomAndRoot));
        }

        // ---------------------------------------------------------------- IsCode / IncludesClient / IsDisabled

        [Theory]
        [InlineData("code", true)]
        [InlineData("Code", true)]
        [InlineData("CODE", true)]
        [InlineData("  code ", true)]
        [InlineData("2", true)]
        [InlineData("content", false)]
        [InlineData("Content", false)]
        [InlineData("theme", false)]
        [InlineData("THEME", false)]
        [InlineData("0", false)]
        [InlineData("1", false)]
        [InlineData(null, null)]
        [InlineData("", null)]
        [InlineData("   ", null)]
        [InlineData("mod", null)]
        [InlineData("3", null)]
        [InlineData("-1", null)]
        [InlineData("code,content", null)]
        [InlineData("codes", null)]
        public void IsCode(string type, bool? expected)
        {
            Assert.Equal(expected, EarlyLoadRules.IsCode(type));
        }

        [Theory]
        [InlineData(null, true)]
        [InlineData("universal", true)]
        [InlineData("Universal", true)]
        [InlineData("client", true)]
        [InlineData("CLIENT", true)]
        [InlineData(" Client ", true)]
        [InlineData("3", true)]
        [InlineData("2", true)]
        [InlineData("6", true)]
        [InlineData("server, client", true)]
        [InlineData("Server,Client", true)]
        [InlineData("1,2", true)]
        [InlineData("server,universal", true)]
        [InlineData("server", false)]
        [InlineData("Server", false)]
        [InlineData("1", false)]
        [InlineData("0", false)]
        [InlineData("server,1", false)]
        [InlineData("", null)]
        [InlineData("   ", null)]
        [InlineData("both", null)]
        [InlineData("-2", null)]
        [InlineData("client,junk", null)]
        [InlineData("server,", null)]
        public void IncludesClient(string side, bool? expected)
        {
            Assert.Equal(expected, EarlyLoadRules.IncludesClient(side));
        }

        [Fact]
        public void IsDisabled_BareIdOrExactVersion()
        {
            Assert.True(EarlyLoadRules.IsDisabled(L("foo"), "foo", "1.0.0"));
            Assert.True(EarlyLoadRules.IsDisabled(L("foo@1.0.0"), "foo", "1.0.0"));
            Assert.False(EarlyLoadRules.IsDisabled(L("foo@2.0.0"), "foo", "1.0.0"));
            Assert.False(EarlyLoadRules.IsDisabled(L("Foo"), "foo", "1.0.0"));
            Assert.False(EarlyLoadRules.IsDisabled(L("foobar"), "foo", "1.0.0"));
            Assert.False(EarlyLoadRules.IsDisabled(L(), "foo", "1.0.0"));
            Assert.False(EarlyLoadRules.IsDisabled(null, "foo", "1.0.0"));
        }

        [Fact]
        public void AppContextKey_IsPrefixPlusExactId()
        {
            Assert.Equal("BetterMods.EarlyLoaded.mymod", EarlyLoadRules.AppContextKey("mymod"));
            Assert.Equal("BetterMods.EarlyLoaded.MyMod", EarlyLoadRules.AppContextKey("MyMod"));
            Assert.StartsWith(EarlyLoadRules.AppContextKeyPrefix, EarlyLoadRules.AppContextKey("x"));
        }

        // ---------------------------------------------------------------- ClassifyFiles

        [Fact]
        public void ClassifyFiles_NullOrEmpty()
        {
            EarlyLoadRules.FileLayout layout = EarlyLoadRules.ClassifyFiles(null);
            Assert.Empty(layout.RootDlls);
            Assert.Empty(layout.NestedDlls);
            Assert.Empty(layout.SourceFiles);
            Assert.False(layout.HasIgnoreFile);

            layout = EarlyLoadRules.ClassifyFiles(new[] { null, "", "/" });
            Assert.Empty(layout.RootDlls);
            Assert.Empty(layout.NestedDlls);
            Assert.Empty(layout.SourceFiles);
        }

        [Fact]
        public void ClassifyFiles_RootDllAnyCase()
        {
            EarlyLoadRules.FileLayout layout = EarlyLoadRules.ClassifyFiles(new[] { "modinfo.json", "A.dll", "B.DLL", "C.Dll", "d.pdb", "readme.txt" });
            Assert.Equal(new[] { "A.dll", "B.DLL", "C.Dll" }, layout.RootDlls);
            Assert.Empty(layout.NestedDlls);
            Assert.Empty(layout.SourceFiles);
        }

        [Fact]
        public void ClassifyFiles_NumericExtensionCountsLikeTheGame()
        {
            // Enum.TryParse accepts the number: ".1" is DLL, ".0" is CS.
            EarlyLoadRules.FileLayout layout = EarlyLoadRules.ClassifyFiles(new[] { "x.1", "y.0" });
            Assert.Equal(new[] { "x.1" }, layout.RootDlls);
            Assert.Equal(new[] { "y.0" }, layout.SourceFiles);
        }

        [Fact]
        public void ClassifyFiles_NativeDllsSkipped_OtherNestedDllsReported()
        {
            EarlyLoadRules.FileLayout layout = EarlyLoadRules.ClassifyFiles(new[]
            {
                "Main.dll",
                "native/sqlite.dll",
                "native/x64/lib.DLL",
                "lib/Helper.dll",
                "sub/native/bad.dll"
            });

            Assert.Equal(new[] { "Main.dll" }, layout.RootDlls);
            Assert.Equal(new[] { "lib/Helper.dll", "sub/native/bad.dll" }, layout.NestedDlls);
        }

        [Fact]
        public void ClassifyFiles_SourceFilesAnywhere()
        {
            EarlyLoadRules.FileLayout layout = EarlyLoadRules.ClassifyFiles(new[] { "Main.cs", "src/Other.CS", "native/x.cs", "a/b/c.Cs" });
            Assert.Equal(new[] { "Main.cs", "src/Other.CS", "native/x.cs", "a/b/c.Cs" }, layout.SourceFiles);
            Assert.Empty(layout.RootDlls);
        }

        [Fact]
        public void ClassifyFiles_IgnoreFileOnlyAtRoot()
        {
            Assert.True(EarlyLoadRules.ClassifyFiles(new[] { ".ignore" }).HasIgnoreFile);
            Assert.True(EarlyLoadRules.ClassifyFiles(new[] { "/.ignore" }).HasIgnoreFile);
            Assert.False(EarlyLoadRules.ClassifyFiles(new[] { "assets/.ignore" }).HasIgnoreFile);
            Assert.False(EarlyLoadRules.ClassifyFiles(new[] { "x.ignore", ".ignore.txt" }).HasIgnoreFile);
        }

        [Fact]
        public void ClassifyFiles_GitFoldersNotVisited()
        {
            EarlyLoadRules.FileLayout layout = EarlyLoadRules.ClassifyFiles(new[]
            {
                ".git/objects/x.dll",
                ".git/hook.cs",
                "sub/.git/y.dll",
                ".git\\z.cs",
                "Main.dll"
            });

            Assert.Equal(new[] { "Main.dll" }, layout.RootDlls);
            Assert.Empty(layout.NestedDlls);
            Assert.Empty(layout.SourceFiles);
        }

        [Fact]
        public void ClassifyFiles_BackslashSeparators()
        {
            EarlyLoadRules.FileLayout layout = EarlyLoadRules.ClassifyFiles(new[]
            {
                "Main.dll",
                "lib\\Helper.dll",
                "native\\x64\\n.dll",
                "src\\Code.cs",
                "\\Root2.dll"
            });

            Assert.Equal(new[] { "Main.dll", "Root2.dll" }, layout.RootDlls);
            Assert.Equal(new[] { "lib\\Helper.dll" }, layout.NestedDlls);
            Assert.Equal(new[] { "src\\Code.cs" }, layout.SourceFiles);
        }

        // ---------------------------------------------------------------- Plan: basics

        [Fact]
        public void Plan_NullInputs_EmptyPlan()
        {
            Assert.Empty(EarlyLoadRules.Plan(null).Order);
            Assert.Empty(EarlyLoadRules.Plan(new EarlyLoadInputs { Installed = null }).Order);
        }

        [Fact]
        public void Plan_SingleEligibleMod()
        {
            EarlyLoadCopy mod = Mod("alpha");
            EarlyLoadPlan plan = Run(mod);

            Assert.Equal(new[] { mod }, plan.Order);
            Assert.Equal("alpha.dll", plan.RootDll["alpha"]);
            Assert.Empty(plan.CodeDependencies["alpha"]);
            Assert.Empty(plan.Skipped);
        }

        [Fact]
        public void Plan_FolderModWithOnlyRootFilesListed_Skipped()
        {
            EarlyLoadCopy mod = Mod("alpha");
            mod.FilesComplete = false;
            AssertSkipped(Run(mod), "alpha", "files could not be listed");
        }

        [Fact]
        public void Plan_NonDeclaringModsAreNeverReported()
        {
            EarlyLoadPlan plan = Run(Plain("lib"), Plain("content", type: "content"), Plain("broken", type: null));
            Assert.Empty(plan.Order);
            Assert.Empty(plan.Skipped);
        }

        [Fact]
        public void Plan_DeclarationProblem_Skipped()
        {
            EarlyLoadCopy mod = Mod("alpha");
            mod.Declaration = null;
            mod.DeclarationProblem = "\"earlyLoad\" is not a string";

            AssertSkipped(Run(mod), "alpha", "betterMods block cannot be used: \"earlyLoad\" is not a string");
        }

        // ---------------------------------------------------------------- Plan: which copy

        [Fact]
        public void Plan_DisabledByBareId_Skipped()
        {
            EarlyLoadInputs inputs = Inputs(Mod("alpha", "1.0.0"), Mod("alpha", "2.0.0"));
            inputs.DisabledMods = L("alpha");

            EarlyLoadPlan plan = Run(inputs);
            AssertSkipped(plan, "alpha", "switched off");
            Assert.Null(plan.Skipped.Single().Copy);
        }

        [Fact]
        public void Plan_DisabledByIdAtVersion_Skipped()
        {
            EarlyLoadInputs inputs = Inputs(Mod("alpha", "1.0.0"));
            inputs.DisabledMods = L("alpha@1.0.0");
            AssertSkipped(Run(inputs), "alpha", "switched off");
        }

        [Fact]
        public void Plan_DisabledOtherVersion_StillLoads()
        {
            EarlyLoadCopy mod = Mod("alpha", "1.0.0");
            EarlyLoadInputs inputs = Inputs(mod);
            inputs.DisabledMods = L("alpha@2.0.0", "Alpha");
            AssertPlanned(Run(inputs), mod);
        }

        [Fact]
        public void Plan_NewestDisabled_OlderEnabledCopyIsTheOne()
        {
            EarlyLoadCopy older = Mod("alpha", "1.0.0");
            EarlyLoadCopy newer = Mod("alpha", "2.0.0");
            EarlyLoadInputs inputs = Inputs(newer, older);
            inputs.DisabledMods = L("alpha@2.0.0");

            EarlyLoadPlan plan = Run(inputs);
            Assert.Equal(new[] { older }, plan.Order);
        }

        [Fact]
        public void Plan_SameVersionTie_Skipped()
        {
            EarlyLoadCopy a = Mod("alpha", "1.0.0");
            EarlyLoadCopy b = Mod("alpha", "1.0.0");
            b.Path = "C:/Mods/alpha-copy";

            EarlyLoadPlan plan = Run(a, b);
            AssertSkipped(plan, "alpha", "none is newer");
            Assert.Null(plan.Skipped.Single().Copy);
        }

        [Fact]
        public void Plan_SameVersionTieAmongEnabled_OnlyEnabledCount()
        {
            EarlyLoadCopy a = Mod("alpha", "1.0.0");
            EarlyLoadCopy b = Mod("alpha", "1.0");
            EarlyLoadCopy c = Mod("alpha", "0.5.0");
            EarlyLoadInputs inputs = Inputs(a, b, c);

            AssertSkipped(Run(inputs), "alpha", "3 enabled copies");
        }

        [Fact]
        public void Plan_NewestWins_RegardlessOfOrder()
        {
            EarlyLoadCopy older = Mod("alpha", "1.2.9");
            EarlyLoadCopy newer = Mod("alpha", "1.2.10");

            Assert.Equal(new[] { newer }, Run(older, newer).Order);
            Assert.Equal(new[] { newer }, Run(newer, older).Order);
        }

        [Fact]
        public void Plan_OnlyOlderCopyDeclares_Skipped()
        {
            EarlyLoadCopy older = Mod("alpha", "1.0.0");
            EarlyLoadCopy newer = Plain("alpha", "2.0.0");

            EarlyLoadPlan plan = Run(older, newer);
            AssertSkipped(plan, "alpha", "version 2.0.0 (the one that loads) does not declare an early load");
            Assert.Same(newer, plan.Skipped.Single().Copy);
        }

        [Fact]
        public void Plan_DotNamedCopy_Skipped()
        {
            EarlyLoadCopy good = Mod("alpha", "2.0.0");
            EarlyLoadCopy dotted = Mod("alpha", "1.0.0");
            dotted.DotName = true;
            dotted.Path = "C:/Mods/.alpha";

            AssertSkipped(Run(good, dotted), "alpha", "starts with '.'");
        }

        [Fact]
        public void Plan_DotNamedCopyEvenWhenDisabled_Skipped()
        {
            EarlyLoadCopy good = Mod("alpha", "2.0.0");
            EarlyLoadCopy dotted = Mod("alpha", "1.0.0");
            dotted.DotName = true;
            EarlyLoadInputs inputs = Inputs(good, dotted);
            inputs.DisabledMods = L("alpha@1.0.0");

            AssertSkipped(Run(inputs), "alpha", "starts with '.'");
        }

        [Fact]
        public void Plan_Blocked_Skipped()
        {
            EarlyLoadCopy mod = Mod("alpha", "1.4.0");
            mod.Blocked = true;
            AssertSkipped(Run(mod), "alpha", "version 1.4.0 is on the game's mod blocklist");
        }

        [Fact]
        public void Plan_UnreadableTypeOrSide_Skipped()
        {
            EarlyLoadCopy noType = Mod("alpha");
            noType.ModType = null;
            EarlyLoadCopy badSide = Mod("beta");
            badSide.Side = "everywhere";

            EarlyLoadPlan plan = Run(noType, badSide);
            AssertSkipped(plan, "alpha", "no readable \"type\"");
            AssertSkipped(plan, "beta", "unreadable \"side\"");
        }

        // ---------------------------------------------------------------- Plan: game dependencies

        [Theory]
        [InlineData("game")]
        [InlineData("creative")]
        [InlineData("survival")]
        public void Plan_GameProvidedDependency_Met(string dep)
        {
            foreach (string required in new[] { "1.22.0", "1.22.7", "", "*" })
            {
                EarlyLoadCopy mod = Mod("alpha", "1.0.0", (dep, required));
                EarlyLoadPlan plan = Run(mod);
                AssertPlanned(plan, mod);
                Assert.Empty(plan.CodeDependencies["alpha"]);
            }
        }

        [Theory]
        [InlineData("game")]
        [InlineData("creative")]
        [InlineData("survival")]
        public void Plan_GameProvidedDependency_TooNew_Skipped(string dep)
        {
            AssertSkipped(Run(Mod("alpha", "1.0.0", (dep, "1.23.0"))), "alpha",
                "it needs " + dep + " 1.23.0 and this is game version 1.22.7");
        }

        [Theory]
        [InlineData("survival")]
        [InlineData("survival@1.22.7")]
        public void Plan_GameProvidedDependency_SwitchedOff_Skipped(string disabledEntry)
        {
            EarlyLoadInputs inputs = Inputs(Mod("alpha", "1.0.0", ("survival", "1.22.0")));
            inputs.DisabledMods = L(disabledEntry);
            AssertSkipped(Run(inputs), "alpha", "it needs survival, which is switched off");
        }

        [Fact]
        public void Plan_SatisfiesMissingOrThrowing_NeverGuesses()
        {
            EarlyLoadInputs missing = Inputs(Mod("alpha", "1.0.0", ("game", "1.22.0")));
            missing.Satisfies = null;
            AssertSkipped(Run(missing), "alpha", "it needs game 1.22.0");

            EarlyLoadInputs throwing = Inputs(Mod("alpha", "1.0.0", ("game", "1.22.0")));
            throwing.Satisfies = (required, provided) => throw new FormatException();
            AssertSkipped(Run(throwing), "alpha", "it needs game 1.22.0");
        }

        /// <summary>
        /// A mix for the unknown-game-version tests: a game dependency, a wildcard survival dependency,
        /// no dependencies, a code dependency on another declaring mod, a non-declaring code mod and a
        /// copy whose betterMods block is broken.
        /// </summary>
        private static EarlyLoadInputs UnknownVersionMix(string gameVersion)
        {
            EarlyLoadCopy broken = Mod("broken");
            broken.Declaration = null;
            broken.DeclarationProblem = "\"earlyLoad\" is not a string";

            EarlyLoadInputs inputs = Inputs(
                Mod("needsgame", "1.0.0", ("game", "1.22.0")),
                Mod("needssurvival", "1.0.0", ("survival", "*")),
                Mod("nodeps"),
                Mod("base"),
                Mod("dependent", "1.0.0", ("base", "1.0.0")),
                Plain("lib"),
                broken);
            inputs.GameVersion = gameVersion;
            return inputs;
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void Plan_GameVersionUnknown_FailsClosed(string gameVersion)
        {
            EarlyLoadInputs inputs = UnknownVersionMix(gameVersion);
            EarlyLoadPlan plan = Run(inputs);

            Assert.Empty(plan.Order);
            Assert.Empty(plan.RootDll);
            Assert.Empty(plan.CodeDependencies);

            string[] declaring = { "base", "broken", "dependent", "needsgame", "needssurvival", "nodeps" };
            Assert.Equal(declaring, plan.Skipped.Select(s => s.ModId).OrderBy(x => x, StringComparer.Ordinal));

            foreach (string id in declaring)
            {
                EarlyLoadSkip skip = plan.Skipped.Single(s => s.ModId == id);
                Assert.Equal("the running game version is unknown", skip.Reason);
                Assert.Same(inputs.Installed.Single(c => c.ModId == id), skip.Copy);
            }

            Assert.DoesNotContain(plan.Skipped, s => s.ModId == "lib");
        }

        [Fact]
        public void Plan_GameVersionKnown_SameMixIsPlanned()
        {
            EarlyLoadInputs inputs = UnknownVersionMix("1.22.7");
            EarlyLoadPlan plan = Run(inputs);

            EarlyLoadCopy Copy(string id) => inputs.Installed.Single(c => c.ModId == id);

            AssertPlanned(plan, Copy("nodeps"));
            AssertPlanned(plan, Copy("needsgame"));
            AssertPlanned(plan, Copy("needssurvival"));
            AssertPlanned(plan, Copy("base"));
            AssertPlanned(plan, Copy("dependent"));
            Assert.Equal(new[] { "base" }, plan.CodeDependencies["dependent"]);
            Assert.True(plan.Order.IndexOf(Copy("base")) < plan.Order.IndexOf(Copy("dependent")));
            AssertSkipped(plan, "broken", "betterMods block cannot be used");
            Assert.DoesNotContain(plan.Skipped, s => s.ModId == "lib");
        }

        // ---------------------------------------------------------------- Plan: kind of mod

        [Theory]
        [InlineData("server")]
        [InlineData("Server")]
        [InlineData("1")]
        public void Plan_ServerOnly_Skipped(string side)
        {
            EarlyLoadCopy mod = Mod("alpha");
            mod.Side = side;
            AssertSkipped(Run(mod), "alpha", "server-side");
        }

        [Theory]
        [InlineData("client")]
        [InlineData("Universal")]
        [InlineData("server,client")]
        public void Plan_ClientSide_Planned(string side)
        {
            EarlyLoadCopy mod = Mod("alpha");
            mod.Side = side;
            AssertPlanned(Run(mod), mod);
        }

        [Theory]
        [InlineData("content")]
        [InlineData("theme")]
        [InlineData("1")]
        public void Plan_NonCodeMod_Skipped(string type)
        {
            EarlyLoadCopy mod = Mod("alpha");
            mod.ModType = type;
            AssertSkipped(Run(mod), "alpha", "not a code mod");
        }

        // ---------------------------------------------------------------- Plan: files

        [Fact]
        public void Plan_NoRootDll_Skipped()
        {
            EarlyLoadCopy mod = Mod("alpha");
            mod.Files = L("modinfo.json", "native/x.dll");
            AssertSkipped(Run(mod), "alpha", "no dll at its root");
        }

        [Fact]
        public void Plan_TwoRootDlls_Skipped()
        {
            EarlyLoadCopy mod = Mod("alpha");
            mod.Files = L("modinfo.json", "alpha.dll", "AlphaLib.DLL");
            AssertSkipped(Run(mod), "alpha", "2 dlls at its root");
        }

        [Fact]
        public void Plan_NativeDll_Allowed()
        {
            EarlyLoadCopy mod = Mod("alpha");
            mod.Files.Add("native/x64/sqlite.dll");
            AssertPlanned(Run(mod), mod);
        }

        [Fact]
        public void Plan_NestedDll_Skipped()
        {
            EarlyLoadCopy mod = Mod("alpha");
            mod.Files.Add("lib/Helper.dll");
            AssertSkipped(Run(mod), "alpha", "dll outside its root folder (lib/Helper.dll)");
        }

        [Fact]
        public void Plan_SourceFiles_Skipped()
        {
            EarlyLoadCopy mod = Mod("alpha");
            mod.Files.Add("src/Code.cs");
            AssertSkipped(Run(mod), "alpha", ".cs source files");
        }

        [Fact]
        public void Plan_IgnoreFile_Skipped()
        {
            EarlyLoadCopy mod = Mod("alpha");
            mod.Files.Add(".ignore");
            AssertSkipped(Run(mod), "alpha", ".ignore file");
        }

        [Fact]
        public void Plan_GitFolderContents_DoNotCount()
        {
            EarlyLoadCopy mod = Mod("alpha");
            mod.Files.Add(".git/objects/old.dll");
            mod.Files.Add(".git/Script.cs");
            AssertPlanned(Run(mod), mod);
        }

        // ---------------------------------------------------------------- Plan: dll name clashes

        [Fact]
        public void Plan_ClashWithLooseDll_Skipped_AnyCase()
        {
            EarlyLoadInputs inputs = Inputs(Mod("alpha"));
            inputs.LooseAssemblyNames = L("ALPHA");
            AssertSkipped(Run(inputs), "alpha", "a loose dll in a mod folder is also named alpha");
        }

        [Fact]
        public void Plan_ClashWithAnotherLoadedMod_Skipped()
        {
            EarlyLoadCopy mod = Mod("alpha");
            EarlyLoadCopy other = Plain("other", files: new[] { "modinfo.json", "Alpha.dll" });

            AssertSkipped(Run(mod, other), "alpha", "mod other also has a dll named Alpha.dll");
        }

        [Fact]
        public void Plan_SameNameInADisabledMod_NoClash()
        {
            EarlyLoadCopy mod = Mod("alpha");
            EarlyLoadCopy other = Plain("other", files: new[] { "modinfo.json", "alpha.dll" });
            EarlyLoadInputs inputs = Inputs(mod, other);
            inputs.DisabledMods = L("other");

            AssertPlanned(Run(inputs), mod);
        }

        [Fact]
        public void Plan_SameNameInOlderCopyOfItself_NoClash()
        {
            EarlyLoadCopy older = Mod("alpha", "1.0.0");
            EarlyLoadCopy newer = Mod("alpha", "2.0.0");
            AssertPlanned(Run(older, newer), newer);
        }

        [Theory]
        [InlineData("BetterMods.dll")]
        [InlineData("bettermods.DLL")]
        [InlineData("BetterModsHook.dll")]
        public void Plan_DllNamedLikeBetterMods_Skipped(string dll)
        {
            EarlyLoadCopy mod = Mod("alpha");
            mod.Files = L("modinfo.json", dll);
            AssertSkipped(Run(mod), "alpha", "named like BetterMods' own");
        }

        // ---------------------------------------------------------------- Plan: mod dependencies

        [Fact]
        public void Plan_DependencyOnContentMod_NotACodeDependency()
        {
            EarlyLoadCopy mod = Mod("alpha", "1.0.0", ("textures", "1.0.0"));
            EarlyLoadCopy textures = Plain("textures", "1.1.0", "content", "modinfo.json", "assets/x.png");

            EarlyLoadPlan plan = Run(mod, textures);
            Assert.Equal(new[] { mod }, plan.Order);
            Assert.Empty(plan.CodeDependencies["alpha"]);
        }

        [Fact]
        public void Plan_DependencyOnThemeMod_NotACodeDependency()
        {
            EarlyLoadCopy mod = Mod("alpha", "1.0.0", ("look", ""));
            EarlyLoadCopy look = Plain("look", "1.0.0", "theme", "modinfo.json");

            EarlyLoadPlan plan = Run(mod, look);
            Assert.Equal(new[] { mod }, plan.Order);
            Assert.Empty(plan.CodeDependencies["alpha"]);
        }

        [Fact]
        public void Plan_DependencyNotInstalled_Skipped()
        {
            AssertSkipped(Run(Mod("alpha", "1.0.0", ("missing", "1.0.0"))), "alpha",
                "it needs missing, which will not load (it is not installed as a folder or zip mod)");
        }

        [Fact]
        public void Plan_DependencySwitchedOff_Skipped()
        {
            EarlyLoadInputs inputs = Inputs(Mod("alpha", "1.0.0", ("textures", "")), Plain("textures", type: "content"));
            inputs.DisabledMods = L("textures@1.0.0");
            AssertSkipped(Run(inputs), "alpha", "it needs textures, which will not load (it is switched off in the mod manager)");
        }

        [Fact]
        public void Plan_DependencyTooOld_Skipped()
        {
            EarlyLoadPlan plan = Run(Mod("alpha", "1.0.0", ("lib", "2.0.0")), Plain("lib", "1.5.0", "content"));
            AssertSkipped(plan, "alpha", "it needs lib 2.0.0 and 1.5.0 is the one that loads");
        }

        [Fact]
        public void Plan_DependencyOnBetterMods_CountsAsLoaded()
        {
            EarlyLoadCopy mod = Mod("alpha", "1.0.0", ("bettermods", "1.2.0"));
            EarlyLoadCopy self = Plain("bettermods", "1.2.5", "code", "modinfo.json", "BetterMods.dll");

            EarlyLoadPlan plan = Run(mod, self);
            Assert.Equal(new[] { mod }, plan.Order);
            Assert.Empty(plan.CodeDependencies["alpha"]);
        }

        [Fact]
        public void Plan_DependencyOnBetterMods_VersionStillChecked()
        {
            EarlyLoadCopy mod = Mod("alpha", "1.0.0", ("bettermods", "9.0.0"));
            EarlyLoadCopy self = Plain("bettermods", "1.2.5", "code", "modinfo.json", "BetterMods.dll");
            AssertSkipped(Run(mod, self), "alpha", "it needs bettermods 9.0.0");
        }

        [Fact]
        public void Plan_DependencyOnIneligibleCodeMod_Skipped()
        {
            EarlyLoadCopy mod = Mod("alpha", "1.0.0", ("lib", "1.0.0"));
            EarlyLoadCopy lib = Plain("lib", "1.0.0", "code", "modinfo.json", "lib.dll");

            EarlyLoadPlan plan = Run(mod, lib);
            AssertSkipped(plan, "alpha", "its code dependency lib is not early-loaded (version 1.0.0 (the one that loads) does not declare an early load)");
            Assert.DoesNotContain(plan.Skipped, s => s.ModId == "lib");
        }

        [Fact]
        public void Plan_DependencyOnSkippedDeclaringCodeMod_BothSkipped()
        {
            EarlyLoadCopy mod = Mod("alpha", "1.0.0", ("lib", "1.0.0"));
            EarlyLoadCopy lib = Mod("lib", "1.0.0");
            lib.Side = "server";

            EarlyLoadPlan plan = Run(mod, lib);
            AssertSkipped(plan, "lib", "server-side");
            AssertSkipped(plan, "alpha", "its code dependency lib is not early-loaded (it is a server-side mod)");
        }

        [Fact]
        public void Plan_ChainOrderedDependenciesFirst()
        {
            // Alphabetical order is the reverse of the dependency order.
            EarlyLoadCopy a = Mod("aaa", "1.0.0", ("bbb", "1.0.0"), ("game", "1.22.0"));
            EarlyLoadCopy b = Mod("bbb", "1.0.0", ("ccc", "1.0.0"));
            EarlyLoadCopy c = Mod("ccc", "1.0.0");

            EarlyLoadPlan plan = Run(a, b, c);
            Assert.Equal(new[] { c, b, a }, plan.Order);
            Assert.Equal(new[] { "bbb" }, plan.CodeDependencies["aaa"]);
            Assert.Equal(new[] { "ccc" }, plan.CodeDependencies["bbb"]);
            Assert.Empty(plan.CodeDependencies["ccc"]);
            Assert.Equal("aaa.dll", plan.RootDll["aaa"]);
            Assert.Equal("bbb.dll", plan.RootDll["bbb"]);
            Assert.Equal("ccc.dll", plan.RootDll["ccc"]);
        }

        [Fact]
        public void Plan_DiamondOrderedOnce()
        {
            EarlyLoadCopy top = Mod("aaa", "1.0.0", ("left", ""), ("right", ""));
            EarlyLoadCopy left = Mod("left", "1.0.0", ("zbase", ""));
            EarlyLoadCopy right = Mod("right", "1.0.0", ("zbase", ""), ("textures", ""));
            EarlyLoadCopy zbase = Mod("zbase");
            EarlyLoadCopy textures = Plain("textures", type: "content", files: new[] { "modinfo.json" });

            EarlyLoadPlan plan = Run(top, left, right, zbase, textures);
            Assert.Equal(4, plan.Order.Count);
            int Index(EarlyLoadCopy copy) => plan.Order.IndexOf(copy);
            Assert.True(Index(zbase) < Index(left));
            Assert.True(Index(zbase) < Index(right));
            Assert.True(Index(left) < Index(top));
            Assert.True(Index(right) < Index(top));
            Assert.Equal(new[] { "left", "right" }, plan.CodeDependencies["aaa"]);
            Assert.Equal(new[] { "zbase" }, plan.CodeDependencies["right"]);
        }

        [Fact]
        public void Plan_DuplicateDependencyListedOnce()
        {
            EarlyLoadCopy a = Mod("aaa", "1.0.0", ("lib", "1.0.0"), ("lib", ""));
            EarlyLoadCopy lib = Mod("lib");

            EarlyLoadPlan plan = Run(a, lib);
            Assert.Equal(new[] { lib, a }, plan.Order);
            Assert.Equal(new[] { "lib" }, plan.CodeDependencies["aaa"]);
        }

        [Fact]
        public void Plan_Cycle_AllSkipped()
        {
            EarlyLoadCopy a = Mod("aaa", "1.0.0", ("bbb", ""));
            EarlyLoadCopy b = Mod("bbb", "1.0.0", ("aaa", ""));

            EarlyLoadPlan plan = Run(a, b);
            Assert.Empty(plan.Order);
            Assert.Contains("cycle", Reason(plan, "aaa"));
            Assert.Contains("cycle", Reason(plan, "bbb"));
        }

        [Fact]
        public void Plan_CycleOfThree_AllSkipped_BystanderPlanned()
        {
            EarlyLoadCopy a = Mod("aaa", "1.0.0", ("bbb", ""));
            EarlyLoadCopy b = Mod("bbb", "1.0.0", ("ccc", ""));
            EarlyLoadCopy c = Mod("ccc", "1.0.0", ("aaa", ""));
            EarlyLoadCopy free = Mod("free");

            EarlyLoadPlan plan = Run(a, b, c, free);
            Assert.Equal(new[] { free }, plan.Order);
            Assert.Contains("cycle", Reason(plan, "aaa"));
            Assert.Contains("cycle", Reason(plan, "bbb"));
            Assert.Contains("cycle", Reason(plan, "ccc"));
        }

        [Fact]
        public void Plan_SelfDependency_Skipped()
        {
            AssertSkipped(Run(Mod("aaa", "1.0.0", ("aaa", ""))), "aaa", "cycle");
        }

        [Fact]
        public void Plan_BetterModsItself_NeverPlanned()
        {
            EarlyLoadCopy self = Mod("bettermods", "1.2.5");
            self.Files = L("modinfo.json", "BetterMods.dll");

            EarlyLoadPlan plan = Run(self);
            Assert.Empty(plan.Order);
            AssertSkipped(plan, "bettermods", "BetterMods itself");
        }

        [Fact]
        public void Plan_BetterModsItself_NeverPlanned_EvenWithAnOddDllName()
        {
            EarlyLoadCopy self = Mod("bettermods", "1.2.5");
            EarlyLoadPlan plan = Run(self);
            Assert.Empty(plan.Order);
            AssertSkipped(plan, "bettermods", "BetterMods itself");
        }

        [Fact]
        public void Plan_SelfModIdIsHonoured()
        {
            EarlyLoadCopy renamed = Mod("bmdev");
            EarlyLoadInputs inputs = Inputs(renamed);
            inputs.SelfModId = "bmdev";
            AssertSkipped(Run(inputs), "bmdev", "BetterMods itself");
        }

        [Fact]
        public void Plan_ManyFailures_OneReasonEach_EligibleStillPlanned()
        {
            EarlyLoadCopy ok = Mod("ok");
            EarlyLoadCopy off = Mod("off");
            EarlyLoadCopy blocked = Mod("blocked"); blocked.Blocked = true;
            EarlyLoadCopy server = Mod("server"); server.Side = "server";
            EarlyLoadCopy content = Mod("content"); content.ModType = "content";
            EarlyLoadCopy twoDlls = Mod("twodlls"); twoDlls.Files.Add("extra.dll");
            EarlyLoadCopy needsGame = Mod("needsgame", "1.0.0", ("game", "2.0.0"));
            EarlyLoadCopy needsOk = Mod("needsok", "1.0.0", ("ok", "1.0.0"));
            EarlyLoadCopy needsOff = Mod("needsoff", "1.0.0", ("off", ""));
            EarlyLoadCopy tieA = Mod("tie", "1.0.0");
            EarlyLoadCopy tieB = Mod("tie", "1.0.0");

            EarlyLoadInputs inputs = Inputs(ok, off, blocked, server, content, twoDlls, needsGame, needsOk, needsOff, tieA, tieB);
            inputs.DisabledMods = L("off");

            EarlyLoadPlan plan = Run(inputs);
            Assert.Equal(new[] { ok, needsOk }, plan.Order);
            Assert.Equal(8, plan.Skipped.Count);
            AssertSkipped(plan, "needsoff", "it needs off, which will not load (it is switched off in the mod manager)");
        }

        // ---------------------------------------------------------------- the rest of the session

        [Theory]
        [InlineData(true, true, EarlyLoadState.Loaded, EarlyLoadAction.None)]
        [InlineData(true, false, EarlyLoadState.Loaded, EarlyLoadAction.None)]
        [InlineData(false, true, EarlyLoadState.Loaded, EarlyLoadAction.Unload)]
        [InlineData(false, false, EarlyLoadState.Loaded, EarlyLoadAction.None)]
        [InlineData(true, true, EarlyLoadState.Unloaded, EarlyLoadAction.Reload)]
        [InlineData(true, false, EarlyLoadState.Unloaded, EarlyLoadAction.Reload)]
        [InlineData(false, true, EarlyLoadState.Unloaded, EarlyLoadAction.None)]
        [InlineData(false, false, EarlyLoadState.Unloaded, EarlyLoadAction.None)]
        [InlineData(true, true, EarlyLoadState.UnloadFailed, EarlyLoadAction.None)]
        [InlineData(true, false, EarlyLoadState.UnloadFailed, EarlyLoadAction.None)]
        [InlineData(false, true, EarlyLoadState.UnloadFailed, EarlyLoadAction.None)]
        [InlineData(false, false, EarlyLoadState.UnloadFailed, EarlyLoadAction.None)]
        public void NextAction_EveryCombination(bool selected, bool hasUnload, EarlyLoadState state, EarlyLoadAction expected)
        {
            Assert.Equal(expected, EarlyLoadRules.NextAction(selected, hasUnload, state));
        }

        [Theory]
        [InlineData(true, EarlyLoadState.Loaded, false)]
        [InlineData(false, EarlyLoadState.Loaded, true)]
        [InlineData(true, EarlyLoadState.Unloaded, false)]
        [InlineData(false, EarlyLoadState.Unloaded, false)]
        [InlineData(true, EarlyLoadState.UnloadFailed, true)]
        [InlineData(false, EarlyLoadState.UnloadFailed, true)]
        public void TurnOffNeedsRestart_EveryCombination(bool hasUnload, EarlyLoadState state, bool expected)
        {
            Assert.Equal(expected, EarlyLoadRules.TurnOffNeedsRestart(hasUnload, state));
        }

        [Fact]
        public void Describe_IsOneLine()
        {
            Assert.Equal("", EarlyLoadRules.Describe(null));
            Assert.Equal("InvalidOperationException: a b", EarlyLoadRules.Describe(new InvalidOperationException("a\r\nb".Replace("\r\n", "\n"))));
            Assert.DoesNotContain("\n", EarlyLoadRules.Describe(new Exception("x\r\ny")));
        }
    }
}
