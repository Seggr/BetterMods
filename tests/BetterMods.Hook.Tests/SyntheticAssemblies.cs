using System;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;

namespace BetterMods.Hook.Tests
{
    /// <summary>Tiny real assemblies, emitted at run time so no binary has to be committed.</summary>
    internal static class SyntheticAssemblies
    {
        /// <summary>Set for the child process; the fake mod appends one line per call to this file.</summary>
        public const string MarkerVariable = "BM_PROBE_MARKER";

        /// <summary>
        /// A harmless <c>BetterMods.dll</c> whose <c>PatchBootstrap.ApplyPatches()</c> appends
        /// <c>"&lt;version&gt;\n"</c> to the marker file and does nothing else.
        /// </summary>
        public static byte[] Mod(string version)
        {
            return Build("BetterMods", module =>
            {
                TypeBuilder type = module.DefineType("BetterMods.PatchBootstrap",
                    TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.Class);
                ILGenerator il = type.DefineMethod("ApplyPatches", MethodAttributes.Public | MethodAttributes.Static,
                    typeof(void), Type.EmptyTypes).GetILGenerator();
                il.Emit(OpCodes.Ldstr, MarkerVariable);
                il.Emit(OpCodes.Call, typeof(Environment).GetMethod("GetEnvironmentVariable", new[] { typeof(string) }));
                il.Emit(OpCodes.Ldstr, version + "\n");
                il.Emit(OpCodes.Call, typeof(File).GetMethod("AppendAllText", new[] { typeof(string), typeof(string) }));
                il.Emit(OpCodes.Ret);
                type.CreateType();
            });
        }

        /// <summary>The one member of VintagestoryLib the hook watches.</summary>
        public static byte[] GameLib()
        {
            return Build("VintagestoryLib", module =>
            {
                TypeBuilder type = module.DefineType("Vintagestory.Client.ClientProgram", TypeAttributes.Public | TypeAttributes.Class);
                type.DefineField("screenManager", typeof(object), FieldAttributes.Public | FieldAttributes.Static);
                type.CreateType();
            });
        }

        public static byte[] Empty(string name)
        {
            return Build(name, module => module.DefineType("Placeholder", TypeAttributes.Public | TypeAttributes.Class).CreateType());
        }

        private static byte[] Build(string name, Action<ModuleBuilder> define)
        {
            PersistedAssemblyBuilder assembly = new PersistedAssemblyBuilder(
                new AssemblyName(name) { Version = new Version(1, 0, 0, 0) }, typeof(object).Assembly);
            define(assembly.DefineDynamicModule(name));

            using MemoryStream stream = new MemoryStream();
            assembly.Save(stream);
            return stream.ToArray();
        }
    }
}
