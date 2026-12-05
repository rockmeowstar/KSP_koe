using System;
using System.Threading.Tasks;
using UnityEngine;

namespace KoeParallelThermalOcclusion
{
    internal sealed class OverlapBatch
    {
        internal const int Rows = 32;
        internal const int MinColumns = 192;
        internal const int MaxColumns = 1024;

        internal struct Bounds
        {
            internal Vector2 Min, Max;
        }

        internal struct Cylinder
        {
            internal Vector2 Offset, Extents;
        }

        internal delegate double Rectangle(double extentX, double extentY, double minX, double maxX, double minY, double maxY);

        internal static int WorkerLimit(int logicalProcessors)
        {
            return logicalProcessors < 8 ? 1 : Math.Min(8, logicalProcessors - 2);
        }

        internal readonly Bounds[] Targets = new Bounds[Rows];
        internal readonly Cylinder[] Cylinders = new Cylinder[MaxColumns];
        internal readonly double[] Results = new double[Rows * MaxColumns];
        readonly ParallelOptions options;
        readonly Action<int> compute;
        readonly Rectangle rectangle;
        int columns;
        internal long CompletedBatches { get; private set; }

        internal OverlapBatch(int workers, Rectangle rectangle)
        {
            options = new ParallelOptions { MaxDegreeOfParallelism = workers, TaskScheduler = TaskScheduler.Default };
            compute = ComputeRow;
            this.rectangle = rectangle;
        }

        internal void Compute(int rows, int columnCount)
        {
            columns = columnCount;
            Parallel.For(0, rows, options, compute);
            CompletedBatches++;
        }

        void ComputeRow(int row)
        {
            Bounds target = Targets[row];
            int index = row * MaxColumns;
            for (int column = 0; column < columns; column++)
            {
                Cylinder cylinder = Cylinders[column];
                double overlap = rectangle(cylinder.Extents.x, cylinder.Extents.y,
                    (float)(cylinder.Offset.x + target.Min.x), (float)(cylinder.Offset.x + target.Max.x),
                    (float)(cylinder.Offset.y + target.Min.y), (float)(cylinder.Offset.y + target.Max.y));
                Results[index + column] = double.IsNaN(overlap) ? 0 : overlap;
            }
        }
    }
}
