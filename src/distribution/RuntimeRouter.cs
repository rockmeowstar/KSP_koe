using System;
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
            string lane = SelectRuntime();
            if (lane == null)
            {
                Debug.LogWarning(Prefix + "Unsupported runtime " + Versioning.GetVersionStringWithPrerelease());
                return;
            }

            try
            {
                string pluginDirectory = Path.GetDirectoryName(typeof(RuntimeRouter).Assembly.Location);
                string gameData = Path.GetDirectoryName(pluginDirectory);
                var runtime = RuntimeFiles.Open(gameData, KSPUtil.ApplicationRootPath, lane);
                int plugins = LoadPlugins(runtime);
                Debug.Log(Prefix + "Selected " + lane + ", registered " + plugins + " plugins");
            }
            catch (Exception error)
            {
                Debug.LogError(Prefix + lane + ": " + error.GetBaseException());
            }
        }

        static string SelectRuntime()
        {
            if (Versioning.version_major == 1 && Versioning.version_minor == 12 && Versioning.Revision == 5)
                return "1.12.5";
            if (Retooled.RetooledRuntime.IsSupported(Versioning.version_major, Versioning.version_minor,
                Application.unityVersion, AppDomain.CurrentDomain.GetAssemblies()))
                return "Retooled-1.13";
            return null;
        }

        static int LoadPlugins(RuntimeFiles runtime)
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
            foreach (var candidate in order)
            {
                if (candidate.assembly == null)
                    throw new InvalidOperationException("KSP did not load " + candidate.name);
                foreach (var type in candidate.assembly.GetTypes())
                {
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
                    instantAddons.Add(() => startAddon.Invoke(loader,
                        new object[] { candidate, type, addon, KSPAddon.Startup.Instantly }));
                }
            }

            // Both KSP loaders snapshot the plugin count at the start of this pass.
            // Run the new entries through KSP's own once/scene checks for this pass.
            foreach (var start in instantAddons) start();
            return order.Count;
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
