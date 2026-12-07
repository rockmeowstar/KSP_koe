using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

public static class VertexBindingsFeature
{
    delegate int Start();
    delegate int Toggle(int value);
    delegate void Proof(int value);
    delegate long Count();
    static Toggle enable;
    static Proof validate;
    static Count applications, comparisons, mismatches;
    static string proof;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr LoadLibrary(string path);
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
    static extern IntPtr GetProcAddress(IntPtr module, string name);

    public static string Install()
    {
        if (IntPtr.Size != 8 || SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Direct3D11)
            return "Requires D3D11 x64";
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

    public static string Backend() { return "Redundant read-only D3D11 vertex bindings with context invalidation"; }
    public static long Applications() { return applications(); }
    public static long[] ReadCounters() { return new long[4]; }
    public static void SetEnabled(bool value)
    {
        int status = enable(value ? 1 : 0);
        if (status != 0) throw new InvalidOperationException("Vertex binding activation failed: " + status);
    }

    public static void StartCapture(string path) { proof = path; validate(1); }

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
