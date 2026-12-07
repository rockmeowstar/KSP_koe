using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

public static class NativeSyncFeature
{
    const string ExpectedUnity = "E661981F033E2F1D32DB6E44D43C0E0C1783B4CB3115CAF393E7722673473317";
    delegate int Switch(int value);
    delegate long Count();
    static Switch enable;
    static Count calls;
    static bool inner;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr LoadLibrary(string path);
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
    static extern IntPtr GetProcAddress(IntPtr module, string name);

    public static string Install()
    {
        if (IntPtr.Size != 8 || Environment.OSVersion.Platform != PlatformID.Win32NT) return "Unsupported Unity platform";
        using (var algorithm = SHA256.Create())
        using (var file = File.OpenRead(Path.Combine(KSPUtil.ApplicationRootPath, "UnityPlayer.dll")))
            if (BitConverter.ToString(algorithm.ComputeHash(file)).Replace("-", "") != ExpectedUnity)
                return "Unity runtime layout differs from measured binary";
        var root = Path.GetDirectoryName(typeof(NativeSyncFeature).Assembly.Location);
        var module = LoadLibrary(Path.Combine(root, "SoeNativeSync.dll"));
        if (module == IntPtr.Zero) return "StockOverEngineering native sync module could not load";
        inner = Environment.GetEnvironmentVariable("SOE_SYNC_INNER") == "1";
        var start = Export<Switch>(module, "Initialize");
        enable = Export<Switch>(module, "Enable");
        calls = Export<Count>(module, "Applications");
        int status = start(inner ? 1 : 0);
        return status == 0 ? "Installed" : "Native sync hook returned " + status;
    }

    public static string Backend() { return inner ? "Empty dispatch drain" : "Main-thread empty SyncTransforms"; }
    public static long Applications() { return calls(); }
    public static long[] ReadCounters() { return new[] { 0L, 0L, 0L, 0L }; }
    public static void SetEnabled(bool value)
    {
        int status = enable(value ? 1 : 0);
        if (status != 0) throw new InvalidOperationException("Native sync activation failed: " + status);
    }

    static T Export<T>(IntPtr module, string name) where T : class
    {
        var entry = GetProcAddress(module, name);
        if (entry == IntPtr.Zero) throw new EntryPointNotFoundException(name);
        return Marshal.GetDelegateForFunctionPointer(entry, typeof(T)) as T;
    }
}
