using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

[assembly: KSPAssembly("KOE.Retooled.ReStock", 0, 17, 3)]

namespace Koe.Retooled
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class RetooledReStock : MonoBehaviour
    {
        private const string LogPrefix = "[KOE Retooled ReStock] ";
        private const string PatchId = "koe.retooled.restock-blacklist";
        private static readonly Guid ReviewedRestock = new Guid("a05f23fc-b1f2-4e5a-97f1-1b0a23e8c49b");
        private static MethodInfo blacklist;
        private static WeakReference<UrlDir> appliedRoot;

        private void Awake()
        {
            try
            {
                if (Application.unityVersion != "6000.7.0b11" ||
                    !RetooledRuntime.IsSupportedVersion(Versioning.version_major, Versioning.version_minor,
                        Application.unityVersion) || !RetooledRuntime.IsReviewedManagedAssembly(typeof(GameDatabase).Assembly))
                    return;

                var restock = AppDomain.CurrentDomain.GetAssemblies()
                    .SingleOrDefault(assembly => assembly.GetName().Name == "Restock");
                if (restock == null) return;
                if (restock.ManifestModule.ModuleVersionId != ReviewedRestock)
                    throw new NotSupportedException("The installed ReStock assembly has not been reviewed.");
                var resourceFilter = restock.GetType("Restock.ResourceBlacklist", true);
                blacklist = AccessTools.DeclaredMethod(resourceFilter, "Start", Type.EmptyTypes);
                var pipeline = typeof(GameDatabase).Assembly.GetType("KSP.Retooled.Fixes.Textures.BundlePipeline", true);
                var item = pipeline.GetNestedType("Item", BindingFlags.Public | BindingFlags.NonPublic);
                var start = item == null ? null : AccessTools.DeclaredMethod(pipeline, "Start",
                    new[] { typeof(IEnumerable<>).MakeGenericType(item) });
                if (!typeof(Behaviour).IsAssignableFrom(resourceFilter) || blacklist == null || blacklist.IsStatic ||
                    blacklist.ReturnType != typeof(void) || start == null || !start.IsStatic || start.ReturnType != pipeline ||
                    Harmony.GetPatchInfo(start) != null)
                    throw new NotSupportedException("The ReStock or DDS startup path has changed.");

                var harmony = new Harmony(PatchId);
                try
                {
                    harmony.Patch(start, prefix: new HarmonyMethod(typeof(RetooledReStock), "BeforeDdsCapture")
                    {
                        priority = Priority.First
                    });
                }
                catch
                {
                    harmony.UnpatchAll(PatchId);
                    throw;
                }
            }
            catch (Exception error)
            {
                Debug.LogWarning(LogPrefix + error.Message);
            }
            finally
            {
                Destroy(this);
            }
        }

        private static void BeforeDdsCapture()
        {
            GameObject temporary = null;
            Behaviour filter = null;
            bool disabled = false;
            bool applied = false;
            try
            {
                var database = GameDatabase.Instance;
                var root = database == null ? null : database.root;
                UrlDir prior;
                if (root == null || (appliedRoot != null && appliedRoot.TryGetTarget(out prior) &&
                    ReferenceEquals(root, prior))) return;
                if (Harmony.GetPatchInfo(blacklist) != null)
                    throw new NotSupportedException("Another patch owns ReStock's blacklist startup.");

                var instances = UnityEngine.Object.FindObjectsByType(blacklist.DeclaringType);
                if (instances.Length > 1 || (instances.Length == 0 && appliedRoot == null))
                    throw new InvalidOperationException("Expected one ReStock filter during initial loading.");
                if (instances.Length == 1)
                {
                    filter = (Behaviour)instances[0];
                    if (!filter.isActiveAndEnabled) return;
                    // Calling Start directly lets ReStock use the completed tree and its full whitelist.
                    // Disabling the component prevents Unity from calling Start a second time.
                    filter.enabled = false;
                    disabled = true;
                }
                else
                {
                    // ReStock's once-only addon was destroyed after the previous database load.
                    temporary = new GameObject("KOE ReStock blacklist reload");
                    temporary.SetActive(false);
                    filter = (Behaviour)temporary.AddComponent(blacklist.DeclaringType);
                }

                var modelPaths = Exclusions("KOE.StockModels.restockblacklist");
                var texturePaths = Exclusions("KOE.StockTextures.restockblacklist");
                int modelsBefore = Count(root, UrlDir.FileType.Model, modelPaths);
                int texturesBefore = Count(root, UrlDir.FileType.Texture, texturePaths);
                blacklist.Invoke(filter, null);
                appliedRoot = new WeakReference<UrlDir>(root);
                applied = true;
                Debug.Log(LogPrefix + "Before DDS capture, stock models " + modelsBefore + " -> " +
                    Count(root, UrlDir.FileType.Model, modelPaths) + " of " + modelPaths.Count +
                    " listed, stock textures " + texturesBefore + " -> " +
                    Count(root, UrlDir.FileType.Texture, texturePaths) + " of " + texturePaths.Count + " listed.");
            }
            catch (Exception error)
            {
                Debug.LogWarning(LogPrefix + "Early blacklist failed. " + (error.InnerException ?? error).Message);
            }
            finally
            {
                if (!applied && disabled && filter != null) filter.enabled = true;
                if (!applied && temporary != null) Destroy(temporary);
            }
        }

        private static HashSet<string> Exclusions(string name)
        {
            var paths = new HashSet<string>(StringComparer.Ordinal);
            string file = Path.Combine(KSPUtil.ApplicationRootPath, "GameData/KerbalOverEngineering/mod/ReStock", name);
            if (!File.Exists(file)) return paths;
            foreach (string line in File.ReadLines(file))
            {
                int comment = line.IndexOf("//", StringComparison.Ordinal);
                string path = (comment < 0 ? line : line.Substring(0, comment)).Trim();
                if (path.Length != 0) paths.Add(path);
            }
            return paths;
        }

        private static int Count(UrlDir root, UrlDir.FileType type, HashSet<string> paths)
        {
            return paths.Count == 0 ? 0 : root.GetFiles(type).Count(file => paths.Contains(file.url + "." + file.fileExtension));
        }
    }
}
