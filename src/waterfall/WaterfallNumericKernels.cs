using System;
using System.Runtime.CompilerServices;

namespace WaterfallWork
{
    public static class WaterfallNumericKernels
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void CopyInitialValues<T>(T[] source, T[] destination, int length)
        {
            if (length == 1 && source.Length == 1 && destination.Length == 1)
            {
                destination[0] = source[0];
                return;
            }
            Array.Copy(source, destination, length);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void IntegrateScalars(int mode, float[] items, float[] modifiers)
        {
            if (items.Length == 1 && modifiers.Length == 1)
            {
                switch (mode)
                {
                    case 0: items[0] = modifiers[0]; break;
                    case 1: items[0] += modifiers[0]; break;
                    case 2: items[0] -= modifiers[0]; break;
                    case 3: items[0] *= modifiers[0]; break;
                }
                return;
            }
            IntegrateArrays(mode, items, modifiers);
        }

        public static void IntegrateArrays(int mode, float[] items, float[] modifiers)
        {
            int count = Math.Min(items.Length, modifiers.Length);
            switch (mode)
            {
                case 0:
                    for (int i = 0; i < count; i++) items[i] = modifiers[i];
                    break;
                case 1:
                    for (int i = 0; i < count; i++) items[i] += modifiers[i];
                    break;
                case 2:
                    for (int i = 0; i < count; i++) items[i] -= modifiers[i];
                    break;
                case 3:
                    for (int i = 0; i < count; i++) items[i] *= modifiers[i];
                    break;
            }
        }
    }
}
