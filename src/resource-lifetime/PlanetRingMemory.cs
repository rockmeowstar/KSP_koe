using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Soe.Menu;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

[KSPAddon(KSPAddon.Startup.MainMenu, true)]
public sealed class PlanetRingMemory : MonoBehaviour
{
    private const string Log = "[KOE Rings] ";
    private const string TextureRoot = "SPVE/PluginData/";

    private sealed class Installed
    {
        internal Texture2D Texture;
        internal IntPtr Request;
    }

    private readonly List<Installed> installed = new List<Installed>();
    private FieldInfo cacheField, textureField;
    private PropertyInfo loaderInstance;
    private NativeTiles native;

    private IEnumerator Start()
    {
        if (!StartupOptions.Enabled("terrain") || SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11 ||
            Environment.OSVersion.Platform != PlatformID.Win32NT)
        {
            Debug.Log(Log + "Planet ring sharing is disabled for the current settings or renderer.");
            yield break;
        }
        string root = Path.Combine(KSPUtil.ApplicationRootPath, "GameData");
        string directory = Path.Combine(root, "KerbalOverEngineering", "PluginData", "RingTiles");
        var index = Path.Combine(directory, "rings.tsv");
        if (!File.Exists(index))
        {
            Debug.LogWarning(Log + "No ring tile catalog was found.");
            yield break;
        }
        if (!BindTextureHandles())
        {
            Debug.LogWarning(Log + "KSPTextureLoader ownership contract was unavailable.");
            yield break;
        }
        try { native = new NativeTiles(Path.Combine(directory, "KOE.SharedTextureTiles.dll.bin")); }
        catch (Exception error) { Debug.LogWarning(Log + error.Message); }
        if (native == null) yield break;

        DontDestroyOnLoad(gameObject);
        yield return new WaitForEndOfFrame();
        foreach (var row in File.ReadAllLines(index))
        {
            var fields = row.Split('\t');
            if (fields.Length != 2 || (fields[0] != "Jool_Ring" && fields[0] != "Dres_Ring")) continue;
            string url = TextureRoot + fields[0] + ".png";
            string source = SourceHash(Path.Combine(root, url));
            if (source == null) continue;
            string cache = Path.Combine(directory, "Generated", fields[0] + "-" + source + ".ringmap");
            string plan = !File.Exists(cache) && string.Equals(source, fields[1], StringComparison.OrdinalIgnoreCase)
                ? Path.Combine(directory, fields[0] + ".ringmap") : cache;
            var images = Resources.FindObjectsOfTypeAll<Texture2D>().Where(image => image != null && image.name == url).ToArray();
            if (images.Length != 1 || images[0].isReadable || images[0].streamingMipmaps)
            {
                Debug.Log(Log + "Original asset retained for " + url + ", matching textures=" + images.Length +
                    (images.Length == 1 ? ", readable=" + images[0].isReadable + ", streaming=" + images[0].streamingMipmaps : ""));
                continue;
            }
            var optimization = Optimize(images[0], plan, cache);
            while (optimization.MoveNext()) yield return optimization.Current;
        }
        if (installed.Count != 0) StartCoroutine(ReleaseUnused());
    }

    private bool BindTextureHandles()
    {
        var library = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(assembly => assembly.GetName().Name == "KSPTextureLoader");
        if (library == null || !AppDomain.CurrentDomain.GetAssemblies().Any(assembly => assembly.GetName().Name == "Kopernicus"))
            return false;
        var loader = library.GetType("KSPTextureLoader.TextureLoader", false);
        var handle = library.GetType("KSPTextureLoader.TextureHandleImpl", false);
        if (loader == null || handle == null) return false;
        const BindingFlags member = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        cacheField = loader.GetField("textures", member | BindingFlags.Static);
        textureField = handle.GetField("texture", member);
        loaderInstance = loader.GetProperty("Instance", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        return cacheField != null && typeof(IDictionary).IsAssignableFrom(cacheField.FieldType) && textureField != null &&
            textureField.FieldType == typeof(Texture) && (cacheField.IsStatic ||
                loaderInstance != null && loaderInstance.PropertyType == loader);
    }

    private List<object> FindHandles(Texture2D image)
    {
        var cache = (IDictionary)cacheField.GetValue(cacheField.IsStatic ? null : loaderInstance.GetValue(null, null));
        var targets = new List<object>();
        if (cache == null) return targets;
        foreach (var entry in cache.Values)
        {
            if (entry == null) continue;
            var target = new object[1];
            var tryGet = entry.GetType().GetMethod("TryGetTarget");
            if (tryGet != null && (bool)tryGet.Invoke(entry, target) && ReferenceEquals(textureField.GetValue(target[0]), image))
                targets.Add(target[0]);
        }
        return targets;
    }

    private IEnumerator Optimize(Texture2D original, string plan, string cache)
    {
        var request = native.Request(original.GetNativeTexturePtr(), plan, cache);
        if (request == IntPtr.Zero)
        {
            Debug.LogWarning(Log + "Native handle was unavailable for " + original.name);
            yield break;
        }
        bool adopted = false;
        try
        {
            native.Submit(request, 0);
            float deadline = Time.realtimeSinceStartup + 12;
            while (Time.realtimeSinceStartup < deadline && original != null)
            {
                yield return new WaitForEndOfFrame();
                int result, logical, physical;
                IntPtr texture;
                var state = native.Status(request, out result, out logical, out physical, out texture);
                if (state < 0)
                {
                    Debug.LogWarning(Log + original.name + " retained after GPU check, HRESULT=0x" + result.ToString("X8"));
                    break;
                }
                if (state == 1 || state == 3 || state == 5) native.Submit(request, 1);
                if (state != 2) continue;
                adopted = Install(original, texture, request, logical, physical);
                break;
            }
        }
        finally { if (!adopted) native.Release(request); }
    }


    private bool Install(Texture2D original, IntPtr pointer, IntPtr request, int logical, int physical)
    {
        if (pointer == IntPtr.Zero) return false;
        var materials = new List<KeyValuePair<Material, int>>();
        var properties = new List<int>();
        foreach (var material in Resources.FindObjectsOfTypeAll<Material>())
        {
            if (material == null || material.shader == null) continue;
            properties.Clear();
            material.GetTexturePropertyNameIDs(properties);
            foreach (int property in properties)
            {
                if (!ReferenceEquals(material.GetTexture(property), original)) continue;
                if (material.shader.name != "Kopernicus/Rings")
                {
                    Debug.LogWarning(Log + "Additional texture owner: " + material.name + ", shader=" + material.shader.name);
                    return false;
                }
                materials.Add(new KeyValuePair<Material, int>(material, property));
            }
        }
        if (materials.Count == 0)
        {
            Debug.LogWarning(Log + "No Kopernicus material currently owns " + original.name);
            return false;
        }
        var handles = FindHandles(original);
        var replacement = Texture2D.CreateExternalTexture(original.width, original.height, original.format,
            original.mipmapCount > 1, !GraphicsFormatUtility.IsSRGBFormat(original.graphicsFormat), pointer);
        if (replacement == null || replacement.mipmapCount != original.mipmapCount || replacement.graphicsFormat != original.graphicsFormat)
        {
            Debug.LogWarning(Log + "Unity rejected the native texture layout for " + original.name +
                (replacement == null ? "" : ", mips=" + replacement.mipmapCount + ", format=" + replacement.graphicsFormat));
            if (replacement != null) Destroy(replacement);
            return false;
        }
        replacement.name = original.name;
        replacement.filterMode = original.filterMode;
        replacement.wrapModeU = original.wrapModeU;
        replacement.wrapModeV = original.wrapModeV;
        replacement.wrapModeW = original.wrapModeW;
        replacement.anisoLevel = original.anisoLevel;
        replacement.mipMapBias = original.mipMapBias;
        try
        {
            foreach (var handle in handles) textureField.SetValue(handle, replacement);
            foreach (var binding in materials) binding.Key.SetTexture(binding.Value, replacement);
        }
        catch (Exception error)
        {
            foreach (var handle in handles) textureField.SetValue(handle, original);
            foreach (var binding in materials) if (binding.Key != null) binding.Key.SetTexture(binding.Value, original);
            Destroy(replacement);
            Debug.LogWarning(Log + error);
            return false;
        }
        installed.Add(new Installed { Texture = replacement, Request = request });
        Destroy(original);
        Debug.Log(Log + replacement.name + " GPU mip bytes identical, tiles " + logical + " -> " + physical +
            ", material owners=" + materials.Count + ", handles=" + handles.Count);
        return true;
    }

    private IEnumerator ReleaseUnused()
    {
        while (installed.Count != 0)
        {
            yield return new WaitForSecondsRealtime(15);
            for (int i = installed.Count - 1; i >= 0; --i)
            {
                if (installed[i].Texture != null) continue;
                native.Release(installed[i].Request);
                installed.RemoveAt(i);
            }
        }
    }

    private static string SourceHash(string path)
    {
        try
        {
            using (var input = File.OpenRead(path))
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "");
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    internal sealed class NativeTiles
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        internal delegate IntPtr RequestTexture(IntPtr texture, string plan, string cache);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate IntPtr RequestAlias(IntPtr duplicate, IntPtr canonical);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate IntPtr RenderTextureEvent(IntPtr request);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate int ReadStatus(IntPtr request, out int error, out int logical, out int physical, out IntPtr texture);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate void ReleaseTexture(IntPtr request);

        internal readonly RequestTexture Request;
        internal readonly RequestAlias Alias;
        internal readonly RenderTextureEvent RenderEvent;
        internal readonly ReadStatus Status;
        internal readonly ReleaseTexture Release;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibrary(string path);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
        private static extern IntPtr GetProcAddress(IntPtr module, string name);

        internal NativeTiles(string path)
        {
            var module = LoadLibrary(path);
            if (module == IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            Request = (RequestTexture)Bind(module, "RequestTextureTiles", typeof(RequestTexture));
            var alias = GetProcAddress(module, "RequestTextureAlias");
            if (alias != IntPtr.Zero)
                Alias = (RequestAlias)Marshal.GetDelegateForFunctionPointer(alias, typeof(RequestAlias));
            RenderEvent = (RenderTextureEvent)Bind(module, "TextureTileRenderEvent", typeof(RenderTextureEvent));
            Status = (ReadStatus)Bind(module, "TextureTileStatus", typeof(ReadStatus));
            Release = (ReleaseTexture)Bind(module, "ReleaseTextureTiles", typeof(ReleaseTexture));
        }

        internal void Submit(IntPtr request, int phase)
        {
            using (var commands = new CommandBuffer())
            {
                IntPtr callback = RenderEvent(request);
                if (callback == IntPtr.Zero) throw new InvalidOperationException("The render callback is unavailable.");
                try
                {
                    commands.IssuePluginEventAndData(callback, phase, request);
                    Graphics.ExecuteCommandBuffer(commands);
                }
                catch
                {
                    Release(request);
                    throw;
                }
            }
        }

        private static Delegate Bind(IntPtr module, string name, Type delegateType)
        {
            var entry = GetProcAddress(module, name);
            if (entry == IntPtr.Zero) throw new EntryPointNotFoundException(name);
            return Marshal.GetDelegateForFunctionPointer(entry, delegateType);
        }
    }
}
