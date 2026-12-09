using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
#if KOE_RETOOLED
using TextureIdentity = UnityEngine.EntityId;
#else
using TextureIdentity = System.Int32;
#endif

namespace Soe.Menu
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class CloudRenderTextureBacking : MonoBehaviour
    {
        private const string PatchId = "StockOverEngineering.Eve.CompressedBacking";
        private const string Root = "StockVolumetricClouds/Clouds/Textures/PluginData/";
        private static readonly HashSet<string> RendererMaps = new HashSet<string>(StringComparer.Ordinal) {
            Root + "Kerbin/base/scaled", Root + "Kerbin/base/normals", Root + "Kerbin/top/scaled",
            Root + "Kerbin/top/normals", Root + "Jool/JoolNormals", Root + "Laythe/base/scaled",
            Root + "Laythe/base/normals", Root + "Laythe/pyro/scaled", Root + "Laythe/pyro/normals"
        };
        private static readonly HashSet<string> VolumeMaps = new HashSet<string>(StringComparer.Ordinal) {
            Root + "Kerbin/top/type", Root + "Laythe/pyro/type", Root + "Laythe/pyro/coverage",
            Root + "Duna/DunaDuststormBigCloudType", Root + "Duna/DunaDuststormBigCoverage",
            "SPVE/PluginData/Supercell/Tornado-type", "SPVE/PluginData/Supercell/Tornado-type2",
            "SPVE/PluginData/Supercell/Tornado-flow", "SPVE/PluginData/Supercell/Supercell_Flank_Coverage",
            "SPVE/PluginData/Supercell/Supercell_Flank_Type", "SPVE/PluginData/Duna_dustDevil_Coverage",
            "SPVE/PluginData/ringcoverage1", "SPVE/PluginData/ringcoverage2"
        };
        private static readonly Dictionary<object, Resident> Residents = new Dictionary<object, Resident>();
        private static readonly Dictionary<string, Resident> Names = new Dictionary<string, Resident>(StringComparer.Ordinal);
        private static readonly Queue<object> PendingVolumes = new Queue<object>();
        private static readonly Dictionary<string, TextureIdentity> ScannedVolumes =
            new Dictionary<string, TextureIdentity>(StringComparer.Ordinal);
        private static FieldInfo database, entryTexture, leaseCount, wrapperName, wrapperTexture, cloudSettings;
        private static FieldInfo normalMap, scaledMap;
        private static FieldInfo cloudVolume;
        private static FieldInfo[] volumeWrappers;
        private static MethodInfo listClouds;
        private static long releasedBytes, activeBytes, peakBytes;
        private bool installed;

        internal static string UnavailableReason { get; private set; }

        private sealed class Resident
        {
            internal readonly string Name;
            internal readonly object Entry;
            internal Texture2D Texture;
            internal readonly CloudCompressedBacking Backing;
            internal readonly int Limit;
            internal bool Restored, BackingClosed, Accounted;

            internal Resident(string name, object entry, Texture2D texture, CloudCompressedBacking backing)
            {
                Name = name;
                Entry = entry;
                Texture = texture;
                Backing = backing;
                Limit = TextureMipmapLimit;
            }
        }

        private void Awake()
        {
#if KOE_RETOOLED
            if (!StartupOptions.Enabled(StartupOptions.EveRenderTextureBacking) ||
                !StartupOptions.AssemblyInstalled("EVEManager"))
            {
                StartupOptions.Disarm(this);
                return;
            }
#else
            if (!StartupOptions.Enabled(StartupOptions.EveRenderTextureBacking))
            {
                if (Environment.OSVersion.Platform != PlatformID.Win32NT ||
                    SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11)
                    UnavailableReason = "Requires Windows and Direct3D 11.";
                else if (CloudDdsUpload.FindLoader() == null)
                    UnavailableReason = "Requires the EVE DDS loader.";
                StartupOptions.Disarm(this);
                return;
            }
#endif
            try
            {
                if (Environment.OSVersion.Platform != PlatformID.Win32NT ||
                    SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11)
                    throw new NotSupportedException("Compressed cloud texture backing requires Windows and D3D11.");
                BindAndPatch(new Harmony(PatchId));
                DontDestroyOnLoad(this);
                installed = true;
#if KOE_RETOOLED
                Debug.Log("[SOE EVE Backing] Compressed texture backing installed.");
#endif
            }
            catch (Exception error)
            {
                new Harmony(PatchId).UnpatchAll(PatchId);
                UnavailableReason = error.Message;
                Debug.LogWarning("[SOE EVE Backing] " + error.Message);
                StartupOptions.Disarm(this);
            }
        }

        private static void BindAndPatch(Harmony harmony)
        {
            var converter = CloudDdsUpload.FindLoader();
            if (converter == null) throw new NotSupportedException("EVE DDS loader missing.");
            var utils = converter.DeclaringType.Assembly;
            var eveDirectory = Path.GetDirectoryName(utils.Location);
            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            if (assemblies.Any(item => !item.IsDynamic && item.GetReferencedAssemblies().Any(reference =>
                reference.FullName == utils.FullName) && !string.Equals(Path.GetDirectoryName(item.Location),
                eveDirectory, StringComparison.OrdinalIgnoreCase)))
                throw new NotSupportedException("Another mod directly consumes EVE texture APIs.");
            var atmosphere = assemblies.Single(item => item.GetName().Name == "Atmosphere");
            var manager = assemblies.Single(item => item.GetName().Name == "EVEManager");
            var onDemand = utils.GetType("Utils.TextureOnDemand", true);
            var loader = utils.GetType("Utils.TextureOnDemandLoader", true);
            var wrapper = utils.GetType("Utils.TextureWrapper", true);
            var clouds = atmosphere.GetType("Atmosphere.CloudsObject", true);
            var material = atmosphere.GetType("Atmosphere.CloudsMaterial", true);
            var generic = manager.GetType("EVEManager.GenericEVEManager`1", true).MakeGenericType(clouds);
            database = RequireField(loader, "textureOnDemandDictionary");
            entryTexture = RequireField(onDemand, "texture");
            leaseCount = RequireField(onDemand, "usageCount");
            wrapperName = RequireField(wrapper, "value");
            wrapperTexture = RequireField(wrapper, "textureValue");
            cloudSettings = RequireField(clouds, "settings");
            scaledMap = RequireField(material, "_MainTex");
            normalMap = RequireField(material, "_BumpMap");
            listClouds = RequireMethod(generic, "GetObjectList", Type.EmptyTypes);
            if (!typeof(IDictionary).IsAssignableFrom(database.FieldType) ||
                !typeof(IList).IsAssignableFrom(listClouds.ReturnType) || cloudSettings.FieldType != material ||
                scaledMap.FieldType != wrapper || normalMap.FieldType != wrapper || entryTexture.FieldType != typeof(Texture2D) ||
                wrapperTexture.FieldType != typeof(Texture2D) || leaseCount.FieldType != typeof(int) ||
                wrapperName.FieldType != typeof(string))
                throw new NotSupportedException("EVE changed cloud texture ownership.");
            var method = RequireMethod(material, "ApplyMaterialProperties", new[] { typeof(Material), typeof(float) });
            var unload = RequireMethod(onDemand, "UnloadIfNeeded", Type.EmptyTypes);
            var lookup = RequireMethod(loader, "GetTexture", new[] { typeof(string) });
            var get = RequireMethod(wrapper, "GetTexture", Type.EmptyTypes);
            var sample = RequireMethod(wrapper, "Sample", new[] { typeof(Vector3) });
            var video = typeof(GameSettings).Assembly.GetType("VideoSettings", true);
            foreach (var target in new[] { RequireMethod(typeof(GameSettings), "ApplySettings"),
                RequireMethod(typeof(GameSettings), "ApplyEngineSettings"), RequireMethod(video, "ApplySettings") })
                harmony.Patch(target, transpiler: Patch("TrackQualityLimit"));
            harmony.Patch(method, postfix: Patch("AfterMaterial"));
            harmony.Patch(unload, postfix: Patch("AfterUnload"));
            harmony.Patch(lookup, prefix: Patch("BeforeAcquiring"));
            harmony.Patch(get, prefix: Patch("BeforeReading"));
            harmony.Patch(sample, prefix: Patch("BeforeReading"));
            BindVolumeMaps(harmony, atmosphere, clouds, wrapper);
        }

        private static void BindVolumeMaps(Harmony harmony, Assembly atmosphere, Type clouds, Type wrapper)
        {
            var volume = atmosphere.GetType("Atmosphere.CloudsRaymarchedVolume", false);
            cloudVolume = AccessTools.DeclaredField(clouds, "layerRaymarchedVolumeV5");
            if (volume == null || cloudVolume == null || cloudVolume.FieldType != volume)
            {
                cloudVolume = null;
                return;
            }
            var apply = AccessTools.DeclaredMethod(volume, "ApplyCloudTexture",
                new[] { wrapper, typeof(string), typeof(Material), typeof(int) });
            var fields = new[] { "coverageMap", "detailTex", "cloudTypeMap", "cloudColorMap" }
                .Select(name => AccessTools.DeclaredField(volume, name)).ToArray();
            if (apply == null || fields.Any(field => field == null || field.FieldType != wrapper))
            {
                cloudVolume = null;
                return;
            }
            volumeWrappers = fields;
            harmony.Patch(apply, postfix: Patch("QueueVolumeBacking"));
        }

        private static FieldInfo RequireField(Type type, string name)
        {
            var field = AccessTools.DeclaredField(type, name);
            if (field == null) throw new NotSupportedException(type.Name + "." + name);
            return field;
        }

        private static MethodInfo RequireMethod(Type type, string name, Type[] arguments = null)
        {
            var method = AccessTools.DeclaredMethod(type, name, arguments);
            if (method == null) throw new NotSupportedException(type.Name + "." + name);
            return method;
        }

        private static HarmonyMethod Patch(string name)
        {
            return new HarmonyMethod(typeof(CloudRenderTextureBacking), name);
        }

        private static void AfterMaterial(object __instance)
        {
            // EVE clones and binds its menu layers again during setup, which can reacquire these mipmaps.
            if (HighLogic.LoadedScene == GameScenes.MAINMENU) return;
            TryRelease(scaledMap.GetValue(__instance), RendererMaps);
            TryRelease(normalMap.GetValue(__instance), RendererMaps);
        }

        private static void QueueVolumeBacking(object __0)
        {
            if (__0 == null || HighLogic.LoadedScene == GameScenes.MAINMENU) return;
            string name = wrapperName.GetValue(__0) as string;
            if (name == null || !VolumeMaps.Contains(name)) return;
            var texture = wrapperTexture.GetValue(__0) as Texture2D;
            if (texture == null) return;
#if KOE_RETOOLED
            TextureIdentity id = texture.GetEntityId();
#else
            TextureIdentity id = texture.GetInstanceID();
#endif
            TextureIdentity previous;
            if (ScannedVolumes.TryGetValue(name, out previous) && previous == id) return;
            ScannedVolumes[name] = id;
            PendingVolumes.Enqueue(__0);
        }

        private void LateUpdate()
        {
            if (PendingVolumes.Count != 0) TryRelease(PendingVolumes.Dequeue(), VolumeMaps);
        }

        private static void TryRelease(object wrapper, HashSet<string> eligible)
        {
            if (wrapper == null) return;
            string name = wrapperName.GetValue(wrapper) as string;
            if (name == null || !eligible.Contains(name) || Names.ContainsKey(name)) return;
            var entry = ((IDictionary)database.GetValue(null))[name];
            if (entry == null) return;
            var texture = (Texture2D)entryTexture.GetValue(entry);
            HashSet<object> owners;
            if (texture == null || !texture.isReadable || !ReferenceEquals(wrapperTexture.GetValue(wrapper), texture) ||
                !OwnersMatch(entry, texture, out owners)) return;

            string path = Path.Combine(KSPUtil.ApplicationRootPath, "GameData", name + ".dds");
            try
            {
                var backing = CloudCompressedBacking.TryOpen(path, texture);
                if (backing == null) return;
                var item = new Resident(name, entry, texture, backing);
                Residents.Add(entry, item);
                Names.Add(name, item);
#if !SOE_CLOUD_RELEASE
                if (Environment.GetEnvironmentVariable("SOE_CLOUD_BACKING_MILESTONES") == "1")
                    Debug.Log("[SOE EVE Backing] Upload before discarding the CPU copy of " + name);
#endif
                try { texture.Apply(false, true); }
                finally
                {
                    if (texture.isReadable) Forget(item);
                    else
                    {
                        item.Accounted = true;
                        releasedBytes += backing.Bytes;
                        activeBytes += backing.Bytes;
                        peakBytes = Math.Max(peakBytes, activeBytes);
                        Debug.Log("[SOE EVE Backing] Released " + backing.Bytes + " CPU bytes for " + name);
                    }
                }
            }
            catch (Exception error) { Debug.LogWarning("[SOE EVE Backing] " + name + " " + error.Message); }
        }

        private static bool OwnersMatch(object entry, Texture2D texture, out HashSet<object> wrappers)
        {
            wrappers = new HashSet<object>();
            foreach (object cloud in (IList)listClouds.Invoke(null, null))
            {
                var settings = cloudSettings.GetValue(cloud);
                if (settings != null)
                {
                    Collect(scaledMap.GetValue(settings), texture, wrappers);
                    Collect(normalMap.GetValue(settings), texture, wrappers);
                }
                var volume = cloudVolume == null ? null : cloudVolume.GetValue(cloud);
                if (volume != null)
                    foreach (var field in volumeWrappers) Collect(field.GetValue(volume), texture, wrappers);
            }
            return wrappers.Count > 0 && wrappers.Count == (int)leaseCount.GetValue(entry);
        }

        private static void Collect(object wrapper, Texture2D texture, HashSet<object> owners)
        {
            if (wrapper != null && ReferenceEquals(wrapperTexture.GetValue(wrapper), texture)) owners.Add(wrapper);
        }

        private static void BeforeAcquiring(string __0)
        {
            Resident item;
            if (__0 != null && Names.TryGetValue(__0, out item)) Restore(item);
        }

        private static void BeforeReading(object __instance)
        {
            if (Names.Count != 0) BeforeAcquiring(wrapperName.GetValue(__instance) as string);
        }

        private static void AfterUnload(object __instance, bool __result)
        {
            Resident item;
            if (__result && Residents.TryGetValue(__instance, out item)) Forget(item);
        }

        private static void Forget(Resident item)
        {
            Residents.Remove(item.Entry);
            Names.Remove(item.Name);
            CloseBacking(item);
        }

        private static void CloseBacking(Resident item)
        {
            if (item.BackingClosed) return;
            item.Backing.Dispose();
            item.BackingClosed = true;
            if (item.Accounted) activeBytes -= item.Backing.Bytes;
        }

        private static IEnumerable<CodeInstruction> TrackQualityLimit(IEnumerable<CodeInstruction> source)
        {
#if KOE_RETOOLED
            var setter = AccessTools.PropertySetter(typeof(QualitySettings), "globalTextureMipmapLimit");
#else
            var setter = AccessTools.PropertySetter(typeof(QualitySettings), "masterTextureLimit");
#endif
            var code = source.Select(instruction => new CodeInstruction(instruction)).ToList();
            var calls = code.Where(instruction => instruction.Calls(setter)).ToList();
            if (calls.Count != 1) throw new NotSupportedException("KSP changed the texture quality call site.");
            calls[0].opcode = OpCodes.Call;
            calls[0].operand = AccessTools.DeclaredMethod(typeof(CloudRenderTextureBacking), "SetTextureLimit");
            return code;
        }

        private static void SetTextureLimit(int limit)
        {
            foreach (var item in Residents.Values)
                if (limit != item.Limit) Restore(item);
            TextureMipmapLimit = limit;
        }

        private static int TextureMipmapLimit
        {
#if KOE_RETOOLED
            get { return QualitySettings.globalTextureMipmapLimit; }
            set { QualitySettings.globalTextureMipmapLimit = value; }
#else
            get { return QualitySettings.masterTextureLimit; }
            set { QualitySettings.masterTextureLimit = value; }
#endif
        }

        private static void Restore(Resident item)
        {
            if (item.Restored) return;
            HashSet<object> wrappers;
            if (!OwnersMatch(item.Entry, item.Texture, out wrappers))
            {
                Debug.LogError("[SOE EVE Backing] Could not recover every texture owner for " + item.Name);
                return;
            }
            var bindings = new List<KeyValuePair<Material, int>>();
            var ids = new List<int>();
            foreach (var material in Resources.FindObjectsOfTypeAll<Material>())
            {
                if (material == null || material.shader == null) continue;
                ids.Clear();
                material.GetTexturePropertyNameIDs(ids);
                foreach (int id in ids)
                    if (ReferenceEquals(material.GetTexture(id), item.Texture))
                        bindings.Add(new KeyValuePair<Material, int>(material, id));
            }
            var replacement = item.Backing.Restore(item.Texture);
            try { Assign(item.Entry, wrappers, bindings, replacement); }
            catch
            {
                try { Assign(item.Entry, wrappers, bindings, item.Texture); }
                finally { Object.Destroy(replacement); }
                throw;
            }
            item.Restored = true;
            CloseBacking(item);
            Object.Destroy(item.Texture);
            item.Texture = replacement;
            Debug.Log("[SOE EVE Backing] Restored readable mip data for " + item.Name);
        }

        private static void Assign(object entry, HashSet<object> wrappers,
                                   List<KeyValuePair<Material, int>> bindings, Texture2D texture)
        {
            entryTexture.SetValue(entry, texture);
            foreach (var wrapper in wrappers) wrapperTexture.SetValue(wrapper, texture);
            foreach (var binding in bindings) binding.Key.SetTexture(binding.Value, texture);
        }

        private void OnApplicationQuit()
        {
            if (!installed) return;
            foreach (var item in Residents.Values) CloseBacking(item);
            Residents.Clear();
            Names.Clear();
            PendingVolumes.Clear();
            ScannedVolumes.Clear();
            Debug.Log("[SOE EVE Backing] Total CPU payloads released " + releasedBytes +
                ", peak simultaneously released " + peakBytes + ", backing bytes after shutdown " + activeBytes);
        }
    }
}
