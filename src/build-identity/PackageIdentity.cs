using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class PackageIdentity
{
    private const string OldFolder = "StockOverEngineering";
    private const string NewFolder = "KerbalOverEngineering";

    private static System.Collections.Generic.IEnumerable<TypeDefinition> Types(TypeDefinition type)
    {
        yield return type;
        foreach (var nested in type.NestedTypes.SelectMany(Types))
            yield return nested;
    }

    private static int Main(string[] args)
    {
        bool audit = args.Length == 1;
        var module = ModuleDefinition.ReadModule(args[0]);
        {
            int changed = 0;
            foreach (var method in module.Types.SelectMany(Types).SelectMany(type => type.Methods).Where(method => method.HasBody))
            {
                foreach (var op in method.Body.Instructions.Where(op => op.OpCode == OpCodes.Ldstr))
                {
                    string original = (string)op.Operand;
                    if (audit && (original.Contains(OldFolder) || original.Contains("Kerbal Overengineering")))
                        Console.WriteLine(Path.GetFileName(args[0]) + "\t" + method.FullName + "\t" + original);
                    string replacement = original
                        .Replace(OldFolder + "/", NewFolder + "/")
                        .Replace(OldFolder + "\\", NewFolder + "\\")
                        .Replace("Kerbal Overengineering", "Kerbal OverEngineering");
                    if (original == OldFolder && (method.DeclaringType.Name == "FontAtlasMemory"
                        || method.DeclaringType.Name == "PartTextureMemory" || method.DeclaringType.Name == "StockTextureCacheBootstrap"))
                        replacement = NewFolder;
                    if (replacement == original) continue;
                    op.Operand = replacement;
                    changed++;
                }
            }
            if (!audit && changed != 0)
            {
                if (module.Assembly.Name.HasPublicKey)
                    throw new InvalidOperationException("Cannot rewrite a signed assembly " + module.Name);
                module.Write(args[1]);
                Console.WriteLine(Path.GetFileName(args[0]) + "\t" + changed);
            }
        }
        return 0;
    }
}
