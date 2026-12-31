using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;

[assembly: KSPAssembly("KOE.RuntimeRouter", 0, 17, 6)]

namespace Koe.Distribution
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class RuntimeRouter : MonoBehaviour
    {
        const string Prefix = "[KOE Runtime] ";

        void Awake()
        {
            string lane = null;
            try
            {
                lane = SelectRuntime();
                if (lane == null)
                {
                    string reason = "Unsupported runtime " + Versioning.GetVersionStringWithPrerelease();
                    Debug.LogWarning(Prefix + reason);
                    ReportPotatoFailure(reason);
                    return;
                }
                string pluginDirectory = Path.GetDirectoryName(typeof(RuntimeRouter).Assembly.Location);
                string gameData = Path.GetDirectoryName(pluginDirectory);
                if (lane == "Retooled-1.13-Stable" && !File.Exists(Path.Combine(gameData, "PluginData", "Runtimes", lane, "files.tsv")))
                {
                    Debug.LogWarning(Prefix + "Stable runtime missing; using the guarded Retooled compatibility runtime.");
                    lane = "Retooled-1.13";
                }
                RuntimeHost host = RuntimePlatformPolicy.Detect(Application.platform);
                Debug.Log(Prefix + "Platform " + host + ", " + (IntPtr.Size * 8) + "-bit, " +
                    SystemInfo.graphicsDeviceType + ", Unity " + Application.unityVersion);
                var runtime = RuntimeFiles.Open(gameData, KSPUtil.ApplicationRootPath, lane, host);
                if (!AssemblyLoader.loadedAssemblies.Contains("0Harmony"))
                    throw new InvalidOperationException("HarmonyKSP is required. Install HarmonyKSP before using KOE.");
                int plugins = LoadPlugins(runtime);
                Debug.Log(Prefix + "Selected " + lane + ", registered " + plugins + " plugins");
            }
            catch (Exception error)
            {
                Debug.LogError(Prefix + lane + ": " + error.GetBaseException());
                ReportPotatoFailure(error.GetBaseException().Message);
            }
        }

        static void ReportPotatoFailure(string reason)
        {
            string failure = Environment.GetEnvironmentVariable("KOE_POTATO_FAILURE");
            if (string.IsNullOrEmpty(failure) ||
                !string.Equals(Path.GetDirectoryName(failure),
                    Path.GetFullPath(KSPUtil.ApplicationRootPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                    StringComparison.OrdinalIgnoreCase) ||
                !Path.GetFileName(failure).StartsWith("KOE-failure-", StringComparison.Ordinal)) return;
            try { File.WriteAllText(failure, reason); }
            catch (IOException error) { Debug.LogWarning(Prefix + error.Message); }
            catch (UnauthorizedAccessException error) { Debug.LogWarning(Prefix + error.Message); }
            Application.Quit(1);
        }

        static string SelectRuntime()
        {
            if (Versioning.version_major == 1 && Versioning.version_minor == 12 && Versioning.Revision == 5)
                return "1.12.5";
            if (Retooled.RetooledRuntime.IsSupported(Versioning.version_major, Versioning.version_minor,
                Application.unityVersion, AppDomain.CurrentDomain.GetAssemblies()))
                return Retooled.RetooledRuntime.IsStableDistribution(typeof(Versioning).Assembly)
                    ? "Retooled-1.13-Stable" : "Retooled-1.13";
            return null;
        }

        int LoadPlugins(RuntimeFiles runtime)
        {
            var loader = AddonLoader.Instance;
            var startAddon = typeof(AddonLoader).GetMethod("StartAddon", BindingFlags.Instance | BindingFlags.NonPublic,
                null, new[] { typeof(AssemblyLoader.LoadedAssembly), typeof(Type), typeof(KSPAddon),
                    typeof(KSPAddon.Startup) }, null);
            if (loader == null || startAddon == null)
                throw new MissingMethodException("KSP AddonLoader.StartAddon");

            var existing = new List<AssemblyLoader.LoadedAssembly>(AssemblyLoader.loadedAssemblies);
            var candidates = new List<AssemblyLoader.LoadedAssembly>();
            foreach (string path in runtime.Plugins)
            {
                string name = Path.GetFileNameWithoutExtension(path);
                if (AssemblyLoader.loadedAssemblies.Contains(name))
                    throw new InvalidOperationException("Remove the previous KOE installation. Duplicate plugin: " + name);
                candidates.Add(new AssemblyLoader.LoadedAssembly(null, path, "KerbalOverEngineering/Plugins", null));
            }
            existing.AddRange(candidates);
            foreach (var candidate in candidates) candidate.CheckDependencies(existing);

            var order = new List<AssemblyLoader.LoadedAssembly>();
            var pending = new HashSet<AssemblyLoader.LoadedAssembly>(candidates);
            var visiting = new HashSet<AssemblyLoader.LoadedAssembly>();
            foreach (var candidate in candidates)
                Schedule(candidate, pending, visiting, order);
            if (order.Count == 0) throw new InvalidOperationException("No plugins satisfied their KSP dependencies.");

            foreach (var candidate in order) AssemblyLoader.loadedAssemblies.Add(candidate);
            foreach (var candidate in order) candidate.Load();

            var instantAddons = new List<Action>();
            Action prepareTextureCache = null;
            foreach (var candidate in order)
            {
                if (candidate.assembly == null)
                    throw new InvalidOperationException("KSP did not load " + candidate.name);
                foreach (var type in candidate.assembly.GetTypes())
                {
                    // EVE owns its on-demand textures. Replacing their GPU storage in place
                    // can crash D3D11 when EVE unloads a body. Keep CPU backing recovery,
                    // ring tiling and static database sharing independent of that hook.
                    if (type.FullName == "CloudTileMemory" &&
                        candidate.assembly.GetName().Name == "KOE.PlanetRingMemory")
                    {
                        Debug.Log(Prefix + "EVE keeps its native GPU textures during body changes.");
                        continue;
                    }
                    foreach (var baseType in AssemblyLoader.loadedTypes)
                    {
                        if (!type.IsSubclassOf(baseType)) continue;
                        candidate.types.Add(baseType, type);
                        candidate.typesDictionary.Add(baseType, type);
                    }
                    if (!type.IsSubclassOf(typeof(MonoBehaviour))) continue;
                    var attributes = type.GetCustomAttributes(typeof(KSPAddon), true);
                    if (attributes.Length == 0) continue;
                    var addon = (KSPAddon)attributes[0];
                    Action start = () => startAddon.Invoke(loader,
                        new object[] { candidate, type, addon, KSPAddon.Startup.Instantly });
                    if (runtime.PotatoBudget && candidate.name == "StockTextureCacheBootstrap" &&
                        type.FullName == "StockTextureCacheBootstrap")
                        prepareTextureCache = start;
                    else
                        instantAddons.Add(start);
                }
            }

            // Both KSP loaders snapshot the plugin count at the start of this pass.
            // Run the new entries through KSP's own once/scene checks for this pass.
            foreach (var start in instantAddons) start();
            if (prepareTextureCache != null) StartCoroutine(PrepareAfterBootUploads(prepareTextureCache));
            return order.Count;
        }

        static IEnumerator PrepareAfterBootUploads(Action prepare)
        {
            // Cache initialization synchronizes the render thread. Finish the frame that
            // retired the stock fallback atlases before submitting the native setup.
            yield return new WaitForEndOfFrame();
            yield return null;
            try { prepare(); }
            catch (Exception error) { Debug.LogError(Prefix + "Stock texture cache: " + error.GetBaseException()); }
        }

        static void Schedule(AssemblyLoader.LoadedAssembly candidate, HashSet<AssemblyLoader.LoadedAssembly> pending,
            HashSet<AssemblyLoader.LoadedAssembly> visiting, List<AssemblyLoader.LoadedAssembly> order)
        {
            if (!pending.Contains(candidate) || !candidate.dependenciesMet) return;
            if (!visiting.Add(candidate))
                throw new InvalidOperationException("Circular dependency: " + candidate.name);
            foreach (var dependency in candidate.deps) Schedule(dependency, pending, visiting, order);
            visiting.Remove(candidate);
            pending.Remove(candidate);
            order.Add(candidate);
        }
    }
}
