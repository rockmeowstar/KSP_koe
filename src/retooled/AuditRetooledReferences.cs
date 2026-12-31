using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;

internal static class AuditRetooledReferences
{
    private static int Main(string[] args)
    {
        if (args.Length < 2)
        {
            Console.Error.WriteLine("Usage: AuditRetooledReferences <managed-dir> <package-dir> [dependency-dir...]");
            return 2;
        }

        var resolver = new DefaultAssemblyResolver();
        resolver.RemoveSearchDirectory(".");
        resolver.RemoveSearchDirectory("bin");
        resolver.AddSearchDirectory(args[0]);
        foreach (string dependency in args.Skip(2))
            resolver.AddSearchDirectory(dependency);

        string root = Path.GetFullPath(args[1]);
        string rootPrefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        int managed = 0;
        int missing = 0;
        foreach (string path in Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .Where(IsAssemblyFile).OrderBy(path => path, StringComparer.Ordinal))
        {
            string name = path.Substring(rootPrefix.Length);
            ModuleDefinition module;
            try
            {
                module = ModuleDefinition.ReadModule(path, new ReaderParameters { AssemblyResolver = resolver });
            }
            catch (BadImageFormatException)
            {
                Console.WriteLine("native\t" + name);
                continue;
            }

            managed++;
            Console.WriteLine("managed\t" + name + "\t" + module.Assembly.Name.Name);
            var unresolved = new SortedSet<string>(StringComparer.Ordinal);
            foreach (TypeReference type in module.GetTypeReferences().Where(IsPlatformType))
                if (!Resolves(() => type.Resolve()))
                    unresolved.Add(type.FullName);

            foreach (MemberReference member in module.GetMemberReferences())
            {
                if (!IsPlatformType(member.DeclaringType))
                    continue;
                var method = member as MethodReference;
                var field = member as FieldReference;
                if ((method != null && !Resolves(() => method.Resolve())) ||
                    (field != null && !Resolves(() => field.Resolve())))
                    unresolved.Add(member.FullName);
            }

            foreach (string symbol in unresolved)
                Console.WriteLine("unresolved\t" + name + "\t" + symbol);
            missing += unresolved.Count;
        }

        Console.WriteLine("Audited " + managed + " managed assemblies, " + missing + " unresolved references.");
        return managed != 0 && missing == 0 ? 0 : 1;
    }

    private static bool IsAssemblyFile(string path)
    {
        const string packagedExtension = ".koefile";
        if (path.EndsWith(packagedExtension, StringComparison.OrdinalIgnoreCase))
            path = path.Substring(0, path.Length - packagedExtension.Length);
        return path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".dll.bin", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".dll.koepayload", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPlatformType(TypeReference type)
    {
        var scope = type == null ? null : type.Scope;
        return scope != null &&
            (scope.Name == "Assembly-CSharp" || scope.Name == "Assembly-CSharp-firstpass" || scope.Name == "KSPAssets" ||
             scope.Name.StartsWith("UnityEngine", StringComparison.Ordinal) ||
             scope.Name.StartsWith("Unity.", StringComparison.Ordinal) ||
             scope.Name.StartsWith("KSP.", StringComparison.Ordinal) ||
             scope.Name.StartsWith("Retooled.", StringComparison.Ordinal));
    }

    private static bool Resolves(Func<object> find)
    {
        try { return find() != null; }
        catch (AssemblyResolutionException) { return false; }
        catch (ResolutionException) { return false; }
    }
}
