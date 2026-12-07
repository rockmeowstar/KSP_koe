using System.Runtime.CompilerServices;
using UnityEngine;

namespace Soe.Menu
{
    internal static class ScattererMotionKernel
    {
        private const float Tolerance = 1E-05f;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool Differs(float a, float b)
        {
            float difference = a - b;
            return difference > Tolerance | difference < -Tolerance;
        }

        internal static bool TranslationFirst(Matrix4x4 a, Matrix4x4 b)
        {
            return Differs(a.m03, b.m03) || Differs(a.m13, b.m13) || Differs(a.m23, b.m23) ||
                Differs(a.m00, b.m00) || Differs(a.m10, b.m10) || Differs(a.m20, b.m20) || Differs(a.m30, b.m30) ||
                Differs(a.m01, b.m01) || Differs(a.m11, b.m11) || Differs(a.m21, b.m21) || Differs(a.m31, b.m31) ||
                Differs(a.m02, b.m02) || Differs(a.m12, b.m12) || Differs(a.m22, b.m22) || Differs(a.m32, b.m32) ||
                Differs(a.m33, b.m33);
        }

        internal static bool TranslationAndBits(Matrix4x4 a, Matrix4x4 b)
        {
            return TranslationAndBitsByReference(ref a, ref b);
        }

        internal static unsafe bool TranslationAndBitsByReference(ref Matrix4x4 a, ref Matrix4x4 b)
        {
            if (Differs(a.m03, b.m03) || Differs(a.m13, b.m13) || Differs(a.m23, b.m23)) return true;
            fixed (Matrix4x4* current = &a, previous = &b)
            {
                var first = (long*)current;
                var second = (long*)previous;
                long differentBits = (first[0] ^ second[0]) | (first[1] ^ second[1]) |
                    (first[2] ^ second[2]) | (first[3] ^ second[3]) | (first[4] ^ second[4]) |
                    (first[5] ^ second[5]) | (first[6] ^ second[6]) | (first[7] ^ second[7]);
                if (differentBits == 0) return false;
            }
            return Differs(a.m00, b.m00) || Differs(a.m10, b.m10) || Differs(a.m20, b.m20) || Differs(a.m30, b.m30) ||
                Differs(a.m01, b.m01) || Differs(a.m11, b.m11) || Differs(a.m21, b.m21) || Differs(a.m31, b.m31) ||
                Differs(a.m02, b.m02) || Differs(a.m12, b.m12) || Differs(a.m22, b.m22) || Differs(a.m32, b.m32) ||
                Differs(a.m33, b.m33);
        }
    }
}
