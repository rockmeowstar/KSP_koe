using LibNoise;

namespace Soe.Menu
{
    internal static class PqsVoronoiOrdered
    {
        private struct Nearest
        {
            internal double Distance, X, Y, Z;
            internal int CellOrder;
        }

        internal static unsafe double Evaluate(Voronoi source, double x, double y, double z)
        {
            double sx = x * source.Frequency, sy = y * source.Frequency, sz = z * source.Frequency;
            const double maximum = 1073741824.0;
            if (!(System.Math.Abs(sx) < maximum && System.Math.Abs(sy) < maximum && System.Math.Abs(sz) < maximum))
                return source.GetValue(x, y, z);

            int baseX = Cell(sx), baseY = Cell(sy), baseZ = Cell(sz);
            int seedHash = unchecked(1013 * source.Seed);
            int centerHash = unchecked(seedHash + 1619 * baseX + 31337 * baseY + 6971 * baseZ);
            var nearest = new Nearest
            {
                X = baseX + Jitter(centerHash),
                Y = baseY + Jitter(unchecked(centerHash + 1013)),
                Z = baseZ + Jitter(unchecked(centerHash + 2026)),
                CellOrder = 62
            };
            double dx0 = nearest.X - sx, dy0 = nearest.Y - sy, dz0 = nearest.Z - sz;
            nearest.Distance = dx0 * dx0 + dy0 * dy0 + dz0 * dz0;

            double* lower = stackalloc double[15];
            int* order = stackalloc int[15];
            AxisOrder(sx, baseX, lower, order);
            AxisOrder(sy, baseY, lower + 5, order + 5);
            AxisOrder(sz, baseZ, lower + 10, order + 10);
            for (int zi = 0; zi != 5; ++zi)
            {
                int zIndex = order[zi + 10];
                double zBound = lower[zIndex + 10];
                if (zBound > nearest.Distance) break;
                int cellZ = baseZ + zIndex - 2;
                int zHash = unchecked(seedHash + 6971 * cellZ);
                for (int yi = 0; yi != 5; ++yi)
                {
                    int yIndex = order[yi + 5];
                    double yBound = lower[yIndex + 5];
                    if (yBound + zBound > nearest.Distance) break;
                    int cellY = baseY + yIndex - 2;
                    int rowHash = unchecked(zHash + 31337 * cellY);
                    int rowOrder = zIndex * 25 + yIndex * 5;
                    for (int xi = 0; xi != 5; ++xi)
                    {
                        int xIndex = order[xi];
                        if (lower[xIndex] + yBound + zBound > nearest.Distance) break;
                        int cellOrder = rowOrder + xIndex;
                        if (cellOrder == 62) continue;
                        int cellX = baseX + xIndex - 2;
                        int hash = unchecked(rowHash + 1619 * cellX);
                        double px = cellX + Jitter(hash), py = cellY + Jitter(unchecked(hash + 1013));
                        double pz = cellZ + Jitter(unchecked(hash + 2026));
                        double dx = px - sx, dy = py - sy, dz = pz - sz;
                        double distance = dx * dx + dy * dy + dz * dz;
                        if (distance > nearest.Distance || distance == nearest.Distance && cellOrder >= nearest.CellOrder)
                            continue;
                        nearest.Distance = distance;
                        nearest.CellOrder = cellOrder;
                        nearest.X = px;
                        nearest.Y = py;
                        nearest.Z = pz;
                    }
                }
            }
            double value = source.DistanceEnabled ? System.Math.Sqrt(nearest.Distance) * LibNoise.Math.Sqrt3 - 1.0 : 0.0;
            return value + source.Displacement * source.ValueNoise(Cell(nearest.X), Cell(nearest.Y), Cell(nearest.Z));
        }

        private static int Cell(double coordinate)
        {
            return coordinate > 0.0 ? (int)coordinate : (int)coordinate - 1;
        }

        private static unsafe void AxisOrder(double point, int origin, double* lower, int* order)
        {
            // A generated point stays within one unit of its cell's integer coordinate.
            // The query is in [origin, origin + 1]. Both center cells have a zero lower bound.
            double far = point - (origin - 1.0);
            double left = point - origin;
            double right = (origin + 1.0) - point;
            lower[0] = far * far;
            lower[1] = left * left;
            lower[2] = 0.0;
            lower[3] = 0.0;
            lower[4] = right * right;
            bool negativeFirst = lower[1] <= lower[4];
            order[0] = 2;
            order[1] = 3;
            order[2] = negativeFirst ? 1 : 4;
            order[3] = negativeFirst ? 4 : 1;
            order[4] = 0;
        }

        private static double Jitter(int hash)
        {
            int value = hash & int.MaxValue;
            value = (value >> 13) ^ value;
            value = unchecked(value * (value * value * 60493 + 19990303) + 1376312589) & int.MaxValue;
            return 1.0 - value / 1073741824.0;
        }
    }
}
