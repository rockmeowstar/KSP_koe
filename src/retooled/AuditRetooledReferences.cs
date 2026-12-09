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
        foreach (string path in Directory.GetFiles(root, "*", SearchOption.AllDirectories).OrderBy(s => s))
        {
            if (!path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) &&
                !path.EndsWith(".dll.bin", StringComparison.OrdinalIgnoreCase) &&
                !path.EndsWith(".dll.koepayload", StringComparison.OrdinalIgnoreCase))
                continue;

            ModuleDefinition module;
            try
            {
                module = ModuleDefinition.ReadModule(path, new ReaderParameters { AssemblyResolver = resolver });
            }
            catch (BadImageFormatException)
            {
                Console.WriteLine("native\t" + path.Substring(root.Length + 1));
                continue;
            }

            string name = path.Substring(root.Length + 1);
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
        }
        return 0;
    }

    private static bool IsPlatformType(TypeReference type)
    {
        var scope = type == null ? null : type.Scope;
        return scope != null &&
            (scope.Name == "Assembly-CSharp" || scope.Name == "Assembly-CSharp-firstpass" ||
             scope.Name.StartsWith("UnityEngine", StringComparison.Ordinal));
    }

    private static bool Resolves(Func<object> find)
    {
        try { return find() != null; }
        catch (AssemblyResolutionException) { return false; }
        catch (ResolutionException) { return false; }
    }
}
