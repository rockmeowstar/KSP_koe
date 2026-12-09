using System;
using System.IO;
using System.Reflection;

namespace Koe.Retooled
{
    internal static class RetooledRuntime
    {
        private static readonly Guid ReviewedRc41Assembly =
            new Guid("b2313680-0888-48c4-9adc-311fd0c0126e");
        private static readonly Guid ReviewedRc38Assembly =
            new Guid("9e7f7a5c-1656-4821-af82-5f418479932b");

        internal static bool IsReviewedAssembly(Assembly assembly)
        {
            return assembly.ManifestModule.ModuleVersionId == ReviewedRc41Assembly;
        }

        internal static bool HasParallaxProfile(Assembly assembly, string directory)
        {
            Guid build = assembly.ManifestModule.ModuleVersionId;
            if (build != ReviewedRc41Assembly && build != ReviewedRc38Assembly)
                return false;

            string path = Path.Combine(directory, "runtime-mvid.txt");
            try
            {
                Guid profileBuild;
                return Guid.TryParse(File.ReadAllText(path).Trim(), out profileBuild) && build == profileBuild;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        internal static bool IsReviewedManagedAssembly(Assembly assembly)
        {
            Guid build = assembly.ManifestModule.ModuleVersionId;
            return build == ReviewedRc38Assembly || build == ReviewedRc41Assembly;
        }

        internal static bool HasRetooledTextureLoader(Assembly[] assemblies)
        {
            Assembly loader = null;
            foreach (var assembly in assemblies)
            {
                if (assembly.GetName().Name != "KSPTextureLoader")
                    continue;
                if (loader != null)
                    return false;
                loader = assembly;
            }
            if (loader == null)
                return false;
            foreach (var reference in loader.GetReferencedAssemblies())
                if (reference.Name == "UnityEngine.BurstModule")
                    return true;
            return false;
        }

        internal static bool IsSupported(
            int gameMajor,
            int gameMinor,
            string unityVersion,
            Assembly[] loadedAssemblies)
        {
            return IsSupportedVersion(gameMajor, gameMinor, unityVersion) &&
                HasType(loadedAssemblies, "Retooled.Native", "Retooled.Native.NativeAPI") &&
                HasType(loadedAssemblies, "KSP.EntitiesShim", "KSP.EntitiesShim.TypeRegistration");
        }

        internal static bool IsSupportedVersion(int gameMajor, int gameMinor, string unityVersion)
        {
            const string engineSeries = "6000.7.";
            return gameMajor == 1 && gameMinor == 13 &&
                unityVersion != null &&
                unityVersion.StartsWith(engineSeries, StringComparison.Ordinal) &&
                unityVersion.Length > engineSeries.Length &&
                unityVersion[engineSeries.Length] >= '0' &&
                unityVersion[engineSeries.Length] <= '9';
        }

        private static bool HasType(Assembly[] assemblies, string assemblyName, string typeName)
        {
            foreach (Assembly assembly in assemblies)
            {
                if (string.Equals(assembly.GetName().Name, assemblyName, StringComparison.Ordinal))
                    return assembly.GetType(typeName, false) != null;
            }
            return false;
        }
    }
}
