using System;
using System.Runtime.InteropServices;

namespace Soe.Menu
{
    internal static unsafe class CloudPayloadBytes
    {
        internal static bool Equal(byte* first, byte* second, int count, bool windows)
        {
            if (windows)
                return Compare((IntPtr)first, (IntPtr)second, new UIntPtr((uint)count)) == 0;

            if ((((ulong)first | (ulong)second) & 7) == 0)
            {
                while (count >= 32)
                {
                    var a = (ulong*)first;
                    var b = (ulong*)second;
                    if (((a[0] ^ b[0]) | (a[1] ^ b[1]) | (a[2] ^ b[2]) | (a[3] ^ b[3])) != 0) return false;
                    first += 32;
                    second += 32;
                    count -= 32;
                }
            }
            for (int i = 0; i < count; ++i)
                if (first[i] != second[i]) return false;
            return true;
        }

        [DllImport("msvcrt.dll", EntryPoint = "memcmp", CallingConvention = CallingConvention.Cdecl)]
        private static extern int Compare(IntPtr first, IntPtr second, UIntPtr count);
    }
}
