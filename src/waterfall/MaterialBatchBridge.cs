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
        private const string PlayerHash = "E661981F033E2F1D32DB6E44D43C0E0C1783B4CB3115CAF393E7722673473317";
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int Bind();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int ApplyBatch(NativeMaterialWrite* writes, int count);

        private readonly Func<UnityEngine.Object, IntPtr> getPtr;
        private readonly ApplyBatch apply;
        private IntPtr module;

        internal MaterialBatchBridge()
        {
            string player = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "UnityPlayer.dll");
            using (var stream = File.OpenRead(player))
            using (var sha = SHA256.Create())
                if (BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "") != PlayerHash)
                    throw new InvalidOperationException("UnityPlayer.dll does not match the native batch ABI");
            string directory = Path.GetDirectoryName(typeof(MaterialBatchBridge).Assembly.Location);
            string plugin = Path.Combine(directory, "WaterfallMaterialBatch.bin");
            var cachedPtr = typeof(UnityEngine.Object).GetMethod("GetCachedPtr", BindingFlags.Instance | BindingFlags.NonPublic);
            getPtr = (Func<UnityEngine.Object, IntPtr>)Delegate.CreateDelegate(typeof(Func<UnityEngine.Object, IntPtr>), cachedPtr);
            module = LoadLibrary(plugin);
            if (module == IntPtr.Zero)
                throw new InvalidOperationException("Unable to load isolated material batch: " + Marshal.GetLastWin32Error());
            try
            {
                var bind = (Bind)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "BindWaterfallMaterialBatch"), typeof(Bind));
                if (bind() != 1) throw new InvalidOperationException("Unity material setter ABI was not recognized");
                apply = (ApplyBatch)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "WriteWaterfallMaterialBatch"), typeof(ApplyBatch));
            }
            catch
            {
                Dispose();
                throw;
            }
        }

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
