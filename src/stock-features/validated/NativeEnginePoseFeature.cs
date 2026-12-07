using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using HarmonyLib;
using UnityEngine;

public static class NativeEnginePoseFeature
{
    const string Owner = "stockoverengineering.engine-pose";
    const string UnityHash = "E661981F033E2F1D32DB6E44D43C0E0C1783B4CB3115CAF393E7722673473317";
    const int SynchronizedPose = 0xdd9c00;
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate void ReadPose(IntPtr transform, out Vector3 position, out Quaternion rotation);
    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode)]
    static extern IntPtr GetModuleHandle(string name);

    static MethodInfo target;
    static Harmony harmony;
    static Func<Transform, IntPtr> address;
    static ReadPose read;
    [ThreadStatic] static Transform saved;
    [ThreadStatic] static Vector3 position;
    static bool enabled;
    static long applications;
    static string proof;
    static int checkedReads;

    public static string Install()
    {
        if (IntPtr.Size != 8 || Environment.OSVersion.Platform != PlatformID.Win32NT) return "Unsupported Unity platform";
        var unity = GetModuleHandle("UnityPlayer.dll");
        if (unity == IntPtr.Zero) return "Unity player module unavailable";
        using (var hash = SHA256.Create())
        using (var input = File.OpenRead(Path.Combine(KSPUtil.ApplicationRootPath, "UnityPlayer.dll")))
            if (BitConverter.ToString(hash.ComputeHash(input)).Replace("-", "") != UnityHash)
                return "Unity pose layout differs from measured binary";
        target = AccessTools.DeclaredMethod(typeof(ModuleEngines), "ThrustUpdate");
        var field = AccessTools.DeclaredField(typeof(UnityEngine.Object), "m_CachedPtr");
        if (target == null || Harmony.GetPatchInfo(target) != null || field == null || field.FieldType != typeof(IntPtr))
            return "Stock engine pose path unavailable";
        var method = new DynamicMethod("ReadTransformAddress", typeof(IntPtr), new[] { typeof(Transform) },
            typeof(NativeEnginePoseFeature), true);
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, field);
        il.Emit(OpCodes.Ret);
        address = (Func<Transform, IntPtr>)method.CreateDelegate(typeof(Func<Transform, IntPtr>));
        read = (ReadPose)Marshal.GetDelegateForFunctionPointer(IntPtr.Add(unity, SynchronizedPose), typeof(ReadPose));
        harmony = new Harmony(Owner);
        return "Installed";
    }

    public static string Backend() { return "One synchronized Unity position and rotation read per engine thrust transform"; }
    public static long Applications() { return applications; }
    public static long[] ReadCounters() { return new long[4]; }
    public static void StartCapture(string path) { proof = path; checkedReads = 0; }

    public static void StopCapture()
    {
        if (checkedReads == 0) throw new InvalidOperationException("No live engine transform comparisons");
        File.WriteAllText(proof, "bitwise_pose_reads\n" + checkedReads + "\n");
        proof = null;
    }

    public static void SetEnabled(bool value)
    {
        if (enabled == value) return;
        if (value)
        {
            var own = typeof(NativeEnginePoseFeature);
            try
            {
                harmony.Patch(target, transpiler: new HarmonyMethod(own, "Rewrite"),
                    finalizer: new HarmonyMethod(own, "Clear"));
            }
            catch
            {
                harmony.UnpatchAll(Owner);
                throw;
            }
        }
        else harmony.UnpatchAll(Owner);
        enabled = value;
    }

    static Exception Clear(Exception __exception) { saved = null; return __exception; }

    static Vector3 Forward(Transform transform)
    {
        saved = null;
        if (ReferenceEquals(transform, null)) return transform.forward;
        var pointer = address(transform);
        if (pointer == IntPtr.Zero) return transform.forward;
        Quaternion rotation;
        read(pointer, out position, out rotation);
        Vector3 result = rotation * Vector3.forward;
        if (proof != null && checkedReads < 4096)
        {
            if (!Same(position, transform.position) || !Same(result, transform.forward))
                throw new InvalidOperationException("Combined Unity pose differs from stock");
            checkedReads++;
        }
        saved = transform;
        return result;
    }

    static Vector3 Position(Transform transform)
    {
        bool matched = !ReferenceEquals(saved, null) && ReferenceEquals(saved, transform);
        saved = null;
        if (!matched) return transform.position;
        applications++;
        return position;
    }

    static unsafe bool Same(Vector3 a, Vector3 b)
    {
        var left = (int*)&a;
        var right = (int*)&b;
        return left[0] == right[0] && left[1] == right[1] && left[2] == right[2];
    }

    static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> original)
    {
        var body = new List<CodeInstruction>(original);
        var forward = AccessTools.DeclaredPropertyGetter(typeof(Transform), "forward");
        var positionMethod = AccessTools.DeclaredPropertyGetter(typeof(Transform), "position");
        int first = body.FindIndex(op => op.Calls(forward)), second = body.FindIndex(op => op.Calls(positionMethod));
        if (first < 0 || second <= first || first != body.FindLastIndex(op => op.Calls(forward)) ||
            second != body.FindLastIndex(op => op.Calls(positionMethod)))
            throw new InvalidOperationException("Stock engine thrust pose is no longer a single ordered pair");
        body[first].opcode = body[second].opcode = OpCodes.Call;
        body[first].operand = AccessTools.DeclaredMethod(typeof(NativeEnginePoseFeature), "Forward");
        body[second].operand = AccessTools.DeclaredMethod(typeof(NativeEnginePoseFeature), "Position");
        return body;
    }
}
