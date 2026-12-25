using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

internal sealed class NativeOcclusionProject
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct Result
    {
        internal double MinimumDot, MaximumDot;
        internal float MinX, MinZ, MaxX, MaxZ;
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool IsProcessorFeaturePresent(uint feature);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr LoadLibrary(string path);
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true, SetLastError = true)]
    static extern IntPtr GetProcAddress(IntPtr library, string name);
    [DllImport("kernel32.dll", ExactSpelling = true)]
    static extern bool FreeLibrary(IntPtr library);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    unsafe delegate int Project(Matrix4x4* matrix, Vector3* axis, OcclusionRotationPlane* plane, Vector3* corners,
        Vector3* points, float* dots, Result* result);
    readonly Project kernel;
    // Keep the module referenced while Harmony can call the delegate.
    readonly Koe.Rendering.UnixNativeLibrary module;

    NativeOcclusionProject(Project kernel, Koe.Rendering.UnixNativeLibrary module = null)
    {
        this.kernel = kernel;
        this.module = module;
    }

    internal string Backend { get { return module == null ? "AVX2" : "Unix SIMD"; } }

    static NativeOcclusionProject LoadUnix(bool mac)
    {
        string file = mac ? "macOS/libKoeOcclusionProject.dylib" : "Linux-x64/libKoeOcclusionProject.so";
        string library = Path.Combine(KSPUtil.ApplicationRootPath,
            "GameData/KerbalOverEngineering/PluginData/Native/Occlusion", file);
        if (!File.Exists(library)) return null;
        var handle = Koe.Rendering.UnixNativeLibrary.Load(library, mac);
        if (handle == null) return null;
        try
        {
            return new NativeOcclusionProject(handle.Export<Project>("koe_project_occlusion_cube"), handle);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    internal static NativeOcclusionProject Load(string path)
    {
        if (IntPtr.Size == 8 && (Application.platform == RuntimePlatform.LinuxPlayer ||
            Application.platform == RuntimePlatform.OSXPlayer))
            return LoadUnix(Application.platform == RuntimePlatform.OSXPlayer);
        if (String.IsNullOrEmpty(path) || Environment.OSVersion.Platform != PlatformID.Win32NT ||
            IntPtr.Size != 8 || !IsProcessorFeaturePresent(40)) return null;
        IntPtr handle = LoadLibrary(Path.GetFullPath(path));
        if (handle == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "Loading projection kernel");
        IntPtr entry = GetProcAddress(handle, "koe_project_occlusion_cube");
        if (entry == IntPtr.Zero)
        {
            int error = Marshal.GetLastWin32Error();
            FreeLibrary(handle);
            throw new Win32Exception(error, "Resolving projection kernel");
        }
        return new NativeOcclusionProject((Project)Marshal.GetDelegateForFunctionPointer(entry, typeof(Project)));
    }

    internal unsafe bool TryProject(ref Matrix4x4 matrix, Vector3 axis, OcclusionRotationPlane plane, Vector3[] corners,
        Vector3[] points, float[] dots, out Result result)
    {
        result = default(Result);
        if (corners == null || corners.Length != 8 || points == null || points.Length != 8 || dots == null || dots.Length != 8)
            return false;
        fixed (Matrix4x4* matrixAddress = &matrix)
        fixed (Vector3* source = corners, target = points)
        fixed (float* projection = dots)
        fixed (Result* output = &result)
            return kernel(matrixAddress, &axis, &plane, source, target, projection, output) == 1;
    }
}
