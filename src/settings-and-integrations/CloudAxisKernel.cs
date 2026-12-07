using System;
using UnityEngine;

namespace Soe.Menu
{
    internal static class CloudAxisKernel
    {
        // The zero products preserve the stock signed-zero and NaN semantics.
        internal static QuaternionD X(double angle)
        {
            double half = angle * (Math.PI / 180.0) / 2.0;
            double w = Math.Cos(half), s = Math.Sin(half), z = 0.0 * s;
            return new QuaternionD(s, z, z, w);
        }

        internal static QuaternionD Y(double angle)
        {
            double half = angle * (Math.PI / 180.0) / 2.0;
            double w = Math.Cos(half), s = Math.Sin(half), z = 0.0 * s;
            return new QuaternionD(z, s, z, w);
        }

        internal static QuaternionD Z(double angle)
        {
            double half = angle * (Math.PI / 180.0) / 2.0;
            double w = Math.Cos(half), s = Math.Sin(half), z = 0.0 * s;
            return new QuaternionD(z, z, s, w);
        }
    }
}
