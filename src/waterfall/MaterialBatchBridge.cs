using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using UnityEngine;

namespace WaterfallWork
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeMaterialWrite
    {
        internal IntPtr Target;
        internal int Property;
        internal float Value;
    }

    internal sealed unsafe class MaterialBatchBridge : IDisposable
    {
#if KOE_RETOOLED
        private const string PlayerHash = "8E33ED70CCA9EB190273F33723E49FBCFA19687F46352D7383ED32F847E62C11";
        private const string CoreHash = "E9C4598DD40CB248BDC8F357803BB9C39CB69E865E41477E76A2B987A7FABF06";
        private const string MonoHash = "ABF482A21DA539375E32256F7694085D347DD7B25DAE741C1FDAE7345D6B6BB2";
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int Bind(IntPtr method);
#else
        private const string PlayerHash = "E661981F033E2F1D32DB6E44D43C0E0C1783B4CB3115CAF393E7722673473317";
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int Bind();
#endif
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int ApplyBatch(NativeMaterialWrite* writes, int count);

        private readonly Func<UnityEngine.Object, IntPtr> getPtr;
        private readonly ApplyBatch apply;
        private IntPtr module;

        internal MaterialBatchBridge()
        {
            string player = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "UnityPlayer.dll");
            if (!Matches(player, PlayerHash))
                throw new InvalidOperationException("UnityPlayer.dll does not match the native batch ABI");
            string directory = Path.GetDirectoryName(typeof(MaterialBatchBridge).Assembly.Location);
#if KOE_RETOOLED
            string mono = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "MonoBleedingEdge/EmbedRuntime/mono-2.0-bdwgc.dll");
            if (!Matches(typeof(Material).Assembly.Location, CoreHash) || !Matches(mono, MonoHash))
                throw new InvalidOperationException("The Unity material bindings or Mono runtime have changed.");
            var injected = typeof(Material).GetMethod("SetFloatImpl_Injected", BindingFlags.Static | BindingFlags.NonPublic,
                null, new[] { typeof(IntPtr), typeof(int), typeof(float) }, null);
            if (injected == null || injected.ReturnType != typeof(void) ||
                (injected.GetMethodImplementationFlags() & MethodImplAttributes.InternalCall) == 0)
                throw new MissingMethodException("UnityEngine.Material", "SetFloatImpl_Injected");
            string plugin = Path.Combine(directory, "WaterfallMaterialBatch.Unity6.koedata");
#else
            string plugin = Path.Combine(directory, "WaterfallMaterialBatch.bin");
#endif
            var cachedPtr = typeof(UnityEngine.Object).GetMethod("GetCachedPtr", BindingFlags.Instance | BindingFlags.NonPublic);
            getPtr = (Func<UnityEngine.Object, IntPtr>)Delegate.CreateDelegate(typeof(Func<UnityEngine.Object, IntPtr>), cachedPtr);
            module = LoadLibrary(plugin);
            if (module == IntPtr.Zero)
                throw new InvalidOperationException("Unable to load isolated material batch: " + Marshal.GetLastWin32Error());
            try
            {
                var bind = (Bind)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "BindWaterfallMaterialBatch"), typeof(Bind));
#if KOE_RETOOLED
                if (bind(injected.MethodHandle.Value) != 1)
                    throw new InvalidOperationException("Mono did not resolve the tested Unity material internal call.");
#else
                if (bind() != 1) throw new InvalidOperationException("Unity material setter ABI was not recognized");
#endif
                apply = (ApplyBatch)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "WriteWaterfallMaterialBatch"), typeof(ApplyBatch));
#if KOE_RETOOLED
                VerifyMaterialWrites();
#endif
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private static bool Matches(string path, string expected)
        {
            using (var stream = File.OpenRead(path))
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "") == expected;
        }

#if KOE_RETOOLED
        private void VerifyMaterialWrites()
        {
            var shader = Shader.Find("KSP/Bumped Specular");
            if (shader == null) throw new InvalidOperationException("No shader is available for the material batch probe.");
            Material first = null, second = null;
            try
            {
                first = new Material(shader);
                second = new Material(shader);
                int property = Shader.PropertyToID("_Shininess");
                if (!first.HasProperty(property))
                    throw new InvalidOperationException("The material batch probe property is missing.");
                NativeMaterialWrite* writes = stackalloc NativeMaterialWrite[3];
                writes[0] = MakeWrite(first, property, .25f);
                writes[1] = MakeWrite(second, property, .5f);
                writes[2] = MakeWrite(first, property, .75f);
                if (!Write(writes, 3) || first.GetFloat(property) != .75f || second.GetFloat(property) != .5f)
                    throw new InvalidOperationException("The Unity 6 material write round trip failed.");
            }
            finally
            {
                if (first != null) UnityEngine.Object.Destroy(first);
                if (second != null) UnityEngine.Object.Destroy(second);
            }
        }
#endif

        internal NativeMaterialWrite MakeWrite(Material target, int property, float value)
        {
            return new NativeMaterialWrite { Target = getPtr(target), Property = property, Value = value };
        }

        internal bool Write(NativeMaterialWrite* rows, int count)
        {
            return apply(rows, count) == count;
        }

        public void Dispose()
        {
            if (module == IntPtr.Zero) return;
            FreeLibrary(module);
            module = IntPtr.Zero;
        }

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibrary(string fileName);
        [DllImport("kernel32", CharSet = CharSet.Ansi, ExactSpelling = true)]
        private static extern IntPtr GetProcAddress(IntPtr module, string procName);
        [DllImport("kernel32")]
        private static extern bool FreeLibrary(IntPtr module);
    }
}
