using System;
using System.IO;
using System.Runtime.InteropServices;
using Koe.Rendering;
using UnityEngine;

public static class VertexBindingsFeature
{
    delegate int Start();
    delegate int Toggle(int value);
    delegate void Proof(int value);
    delegate long Count();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate int LinuxToggle(int value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate int LinuxReady();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate void LinuxCounters([Out, MarshalAs(UnmanagedType.LPArray, SizeConst = 3)] long[] values);
    static Toggle enable;
    static Proof validate;
    static Count applications, comparisons, mismatches;
    static string proof;
    static LinuxToggle linuxEnable;
    static LinuxCounters linuxRead;
    static UnixNativeLibrary linuxModule;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr LoadLibrary(string path);
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
    static extern IntPtr GetProcAddress(IntPtr module, string name);

    // A Zink player reports OpenGLCore. The explicit launch and the active
    // command stream are both required. A Vulkan-capable GPU alone proves nothing.
    static bool ZinkRequested()
    {
        if (Application.platform != RuntimePlatform.LinuxPlayer ||
            SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.OpenGLCore ||
            Environment.GetEnvironmentVariable("KOE_VK_ZINK") != "1") return false;
        var name = SystemInfo.graphicsDeviceName;
        return !string.IsNullOrEmpty(name) && name.StartsWith("zink (", StringComparison.OrdinalIgnoreCase);
    }

    public static string Install()
    {
        if (Application.platform == RuntimePlatform.LinuxPlayer &&
            (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Vulkan || ZinkRequested()))
            return InstallLinux();
        if (Application.platform != RuntimePlatform.WindowsPlayer || IntPtr.Size != 8 ||
            SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Direct3D11)
            return "Requires Windows x64 D3D11 or the KOE Linux Vulkan layer";
        var folder = Path.GetDirectoryName(typeof(VertexBindingsFeature).Assembly.Location);
        var module = LoadLibrary(Path.Combine(folder, "SoeVertexBindings.dll"));
        if (module == IntPtr.Zero) return "Vertex binding module could not load";
        var start = Export<Start>(module, "Initialize");
        enable = Export<Toggle>(module, "Enable");
        validate = Export<Proof>(module, "Validate");
        applications = Export<Count>(module, "Applications");
        comparisons = Export<Count>(module, "Comparisons");
        mismatches = Export<Count>(module, "Mismatches");
        int result = start();
        return result == 0 ? "Installed" : "Vertex binding setup returned " + result;
    }

    static string InstallLinux()
    {
        if (linuxEnable != null) return "Installed";
        string path = Environment.GetEnvironmentVariable("KOE_VK_BINDINGS_LAYER");
        if (string.IsNullOrEmpty(path) || !Path.IsPathRooted(path))
            return "Launch with the KOE Vulkan layer to enable vertex binding reuse";
        UnixNativeLibrary module = null;
        try
        {
            module = UnixNativeLibrary.OpenLoaded(path, false);
            if (module == null) return "The Vulkan loader has not activated the KOE layer";
            var ready = module.Export<LinuxReady>("KoeVertexBindingDevices");
            if (ready() == 0) return "The Vulkan layer has no compatible command stream";
            var read = module.Export<LinuxCounters>("KoeReadVertexBindings");
            linuxEnable = module.Export<LinuxToggle>("KoeEnableVertexBindings");
            linuxRead = read;
            linuxModule = module;
            return "Installed";
        }
        catch (DllNotFoundException error) { return error.Message; }
        catch (EntryPointNotFoundException error) { return error.Message; }
        finally
        {
            if (linuxModule == null && module != null) module.Dispose();
        }
    }

    public static string Backend()
    {
        return linuxEnable == null ? "D3D11 vertex bindings with context invalidation" :
            ZinkRequested() ? "OpenGL via Zink: Vulkan vertex bindings scoped to recording" :
            "Vulkan vertex bindings scoped to command-buffer recording";
    }

    public static long Applications()
    {
        if (linuxRead == null) return applications == null ? 0 : applications();
        var values = ReadCounters();
        return values[0] - values[2];
    }

    public static long[] ReadCounters()
    {
        var values = new long[3];
        if (linuxRead != null) linuxRead(values);
        return values;
    }

    public static void SetEnabled(bool value)
    {
        int status = linuxEnable != null ? linuxEnable(value ? 1 : 0) : enable(value ? 1 : 0);
        if (status != 0) throw new InvalidOperationException("Vertex binding activation failed: " + status);
    }

    public static void StartCapture(string path)
    {
        if (validate == null) throw new NotSupportedException("D3D11 live state capture requires the D3D11 adapter.");
        proof = path;
        validate(1);
    }

    public static void StopCapture()
    {
        validate(0);
        long checkedCount = comparisons(), errors = mismatches();
        File.WriteAllText(proof, "identical_checked\tmismatches\n" + checkedCount + "\t" + errors + "\n");
        if (checkedCount == 0 || errors != 0)
            throw new InvalidOperationException("D3D11 vertex bindings did not reproduce live state");
    }

    static T Export<T>(IntPtr module, string name) where T : class
    {
        var entry = GetProcAddress(module, name);
        if (entry == IntPtr.Zero) throw new EntryPointNotFoundException(name);
        return Marshal.GetDelegateForFunctionPointer(entry, typeof(T)) as T;
    }

}
