using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Koe.Rendering
{
    internal sealed class UnixNativeLibrary : IDisposable
    {
        private readonly bool mac;
        private IntPtr module;

        private UnixNativeLibrary(bool mac, IntPtr module)
        {
            this.mac = mac;
            this.module = module;
        }

        internal static UnixNativeLibrary OpenLoaded(string path, bool mac)
        {
            return Open(path, mac, mac ? 0x12 : 0x06);
        }

        internal static UnixNativeLibrary Load(string path, bool mac)
        {
            return Open(path, mac, mac ? 0x06 : 0x02);
        }

        private static UnixNativeLibrary Open(string path, bool mac, int flags)
        {
            if (string.IsNullOrEmpty(path) || !Path.IsPathRooted(path)) return null;
            var handle = mac ? MacOpen(path, flags) : LinuxOpen(path, flags);
            return handle == IntPtr.Zero ? null : new UnixNativeLibrary(mac, handle);
        }

        internal T Export<T>(string name) where T : class
        {
            var entry = mac ? MacSymbol(module, name) : LinuxSymbol(module, name);
            if (entry == IntPtr.Zero) throw new EntryPointNotFoundException(name);
            return Marshal.GetDelegateForFunctionPointer(entry, typeof(T)) as T;
        }

        public void Dispose()
        {
            if (module == IntPtr.Zero) return;
            if (mac) MacClose(module);
            else LinuxClose(module);
            module = IntPtr.Zero;
        }

        private const string Linux = "libdl.so.2";
        private const string Mac = "/usr/lib/libSystem.B.dylib";
        [DllImport(Linux, EntryPoint = "dlopen", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr LinuxOpen(string path, int flags);
        [DllImport(Linux, EntryPoint = "dlsym", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr LinuxSymbol(IntPtr module, string name);
        [DllImport(Linux, EntryPoint = "dlclose", CallingConvention = CallingConvention.Cdecl)]
        private static extern int LinuxClose(IntPtr module);
        [DllImport(Mac, EntryPoint = "dlopen", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr MacOpen(string path, int flags);
        [DllImport(Mac, EntryPoint = "dlsym", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr MacSymbol(IntPtr module, string name);
        [DllImport(Mac, EntryPoint = "dlclose", CallingConvention = CallingConvention.Cdecl)]
        private static extern int MacClose(IntPtr module);
    }
}
