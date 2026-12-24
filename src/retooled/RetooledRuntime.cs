using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;

namespace Koe.Retooled
{
    internal static class RetooledRuntime
    {
        private static readonly Guid ReviewedRc41Assembly =
            new Guid("b2313680-0888-48c4-9adc-311fd0c0126e");
        private static readonly Guid ReviewedRc38Assembly =
            new Guid("9e7f7a5c-1656-4821-af82-5f418479932b");
        private static readonly Guid ReviewedStableAssembly =
            new Guid("b3526633-53e4-4240-8a13-33f4a5b2bca7");
        private const string StableUnixIdentity = "KOE.Retooled.VerifiedUnixAssembly.1.13.0.11134";

        internal static bool IsStableAssembly(Assembly assembly)
        {
            return assembly.ManifestModule.ModuleVersionId == ReviewedStableAssembly;
        }

        // The official stable Unix builds use separate gameplay assemblies.
        // Their distribution identity routes them to the stable payload. Stock
        // patches still use the stricter reviewed-assembly checks below.
        internal static bool IsStableDistribution(Assembly assembly)
        {
            if (IsStableAssembly(assembly)) return true;
            if (Environment.OSVersion.Platform == PlatformID.Win32NT) return false;
            var domain = AppDomain.CurrentDomain;
            if (ReferenceEquals(domain.GetData(StableUnixIdentity), assembly)) return true;
            try
            {
                using (var file = File.OpenRead(assembly.Location))
                using (var sha = SHA256.Create())
                {
                    string hash = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "");
                    if (hash != "036A5098D953CB918EFBD4D54A7C3320FA7803F13EFC9EF4AB20DE6DC290B751" &&
                        hash != "7A233CEB8243A59495D5F48D5DFCCE2B2853919DA59C929542A9102CA7A5844E" &&
                        hash != "7D9609B92558896324BA985E21DA3C4EB0FFB7E4F1DE3E9215E2C0B4134C7A21")
                        return false;
                    domain.SetData(StableUnixIdentity, assembly);
                    return true;
                }
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        internal static bool IsReviewedAssembly(Assembly assembly)
        {
            return assembly.ManifestModule.ModuleVersionId == ReviewedRc41Assembly || IsStableAssembly(assembly);
        }

        internal static bool HasParallaxProfile(Assembly assembly, string directory)
        {
            Guid build = assembly.ManifestModule.ModuleVersionId;
            if (build != ReviewedRc41Assembly && build != ReviewedRc38Assembly && build != ReviewedStableAssembly)
            {
                if (!IsStableDistribution(assembly)) return false;
                // The profile still verifies each source bundle and exact texture range.
                build = ReviewedStableAssembly;
            }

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
            return build == ReviewedRc38Assembly || build == ReviewedRc41Assembly || build == ReviewedStableAssembly;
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
