using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Soe.Menu
{
    // Owns the view for exactly the lifetime of the DDS reader.
    internal sealed unsafe class CloudDdsMappedStream : UnmanagedMemoryStream
    {
        private MappedView view;

        internal CloudDdsMappedStream(string path)
        {
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                Map(file);
        }

        internal CloudDdsMappedStream(FileStream file)
        {
            Map(file);
        }

        private void Map(FileStream file)
        {
            long length = file.Length;
            using (var map = CreateFileMapping(file.SafeFileHandle, IntPtr.Zero, PageReadOnly, 0, 0, IntPtr.Zero))
            {
                if (map.IsInvalid) throw MapError();
                view = MapViewOfFile(map, FileMapRead, 0, 0, UIntPtr.Zero);
                try
                {
                    if (view.IsInvalid) throw MapError();
                    var start = (byte*)view.DangerousGetHandle();
                    Initialize(start, length, length, FileAccess.Read);
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }
        }

        internal IntPtr Take(int count, out int available)
        {
            if (count < 0) throw new ArgumentOutOfRangeException("count");
            var begin = PositionPointer;
            available = (int)Math.Min(count, Math.Max(0, Length - Position));
            Position += available;
            return (IntPtr)begin;
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (view == null) return;
            view.Dispose();
            view = null;
        }

        private static IOException MapError()
        {
            return new IOException("Could not map DDS file", new Win32Exception(Marshal.GetLastWin32Error()));
        }

        private const uint PageReadOnly = 0x02;
        private const uint FileMapRead = 0x04;

        [DllImport("kernel32.dll", EntryPoint = "CreateFileMappingW", SetLastError = true)]
        private static extern MappingHandle CreateFileMapping(SafeFileHandle file, IntPtr security, uint protection,
            uint sizeHigh, uint sizeLow, IntPtr name);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern MappedView MapViewOfFile(MappingHandle mapping, uint access, uint offsetHigh,
            uint offsetLow, UIntPtr size);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll")]
        private static extern bool UnmapViewOfFile(IntPtr address);

        private sealed class MappingHandle : SafeHandleZeroOrMinusOneIsInvalid
        {
            private MappingHandle() : base(true) { }
            protected override bool ReleaseHandle() { return CloseHandle(handle); }
        }

        private sealed class MappedView : SafeHandleZeroOrMinusOneIsInvalid
        {
            private MappedView() : base(true) { }
            protected override bool ReleaseHandle() { return UnmapViewOfFile(handle); }
        }
    }
}
