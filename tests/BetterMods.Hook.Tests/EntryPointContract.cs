using System.Collections.Generic;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
using Xunit;

namespace BetterMods.Hook.Tests
{
    /// <summary>
    /// The only thing an already-installed hook and a newer BetterMods agree on: the type and method
    /// the hook calls by name. Read from metadata, so no hook code runs.
    /// </summary>
    internal static class EntryPointContract
    {
        /// <summary>
        /// Asserts that the type and method named by this hook's constants are what the current
        /// PatchBootstrap.cs declares, as a public static parameterless void method.
        /// </summary>
        public static void AssertMatchesCurrentSource(string hookDll)
        {
            Dictionary<string, string> constants = ReadConstants(hookDll);
            string source = File.ReadAllText(TestEnvironment.PatchBootstrapSource);

            string ns = Regex.Match(source, @"^namespace (\S+)", RegexOptions.Multiline).Groups[1].Value;
            Assert.Matches(new Regex(@"^\s*public static class PatchBootstrap\b", RegexOptions.Multiline), source);
            Assert.Equal(ns + ".PatchBootstrap", constants["BootstrapTypeName"]);
            Assert.Matches(new Regex(@"^\s*public static void " + Regex.Escape(constants["ApplyPatchesMethodName"]) + @"\(\)",
                RegexOptions.Multiline), source);
        }

        private static Dictionary<string, string> ReadConstants(string dll)
        {
            using FileStream stream = new FileStream(dll, FileMode.Open, FileAccess.Read, FileShare.Read);
            using PEReader pe = new PEReader(stream);
            MetadataReader metadata = pe.GetMetadataReader();
            Dictionary<string, string> constants = new Dictionary<string, string>();

            foreach (TypeDefinitionHandle typeHandle in metadata.TypeDefinitions)
            {
                TypeDefinition type = metadata.GetTypeDefinition(typeHandle);
                if (metadata.GetString(type.Name) != "HookBootstrap") continue;

                foreach (FieldDefinitionHandle fieldHandle in type.GetFields())
                {
                    FieldDefinition field = metadata.GetFieldDefinition(fieldHandle);
                    if (field.GetDefaultValue().IsNil) continue;

                    Constant constant = metadata.GetConstant(field.GetDefaultValue());
                    if (constant.TypeCode != ConstantTypeCode.String) continue;

                    BlobReader value = metadata.GetBlobReader(constant.Value);
                    constants[metadata.GetString(field.Name)] = value.ReadUTF16(value.Length);
                }
            }

            return constants;
        }
    }
}
