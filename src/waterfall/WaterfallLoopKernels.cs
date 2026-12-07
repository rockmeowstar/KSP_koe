using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace WaterfallWork
{
    public static class WaterfallLoopKernels
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void FillFloatOutput(float[] output, float value)
        {
            if (output.Length == 1)
            {
                output[0] = value;
                return;
            }
            for (int i = 0; i < output.Length; i++) output[i] = value;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool ContainsDisabledTransform(HashSet<string> disabled, string name)
        {
            return disabled.Count != 0 && disabled.Contains(name);
        }
    }
}
