using System;

namespace Soe.Menu
{
    // A screen-space overestimate of a hatch, independent of its normal. No
    // "incoming edge" shortcut: a cycle can expose a second view into a cabin.
    internal struct HatchWindow
    {
        internal float Left, Right, Bottom, Top;

        internal static readonly HatchWindow Full = new HatchWindow(-1, 1, -1, 1);
        internal static readonly HatchWindow Empty = new HatchWindow(1, -1, 1, -1);

        internal HatchWindow(float left, float right, float bottom, float top)
        {
            Left = left;
            Right = right;
            Bottom = bottom;
            Top = top;
        }

        internal bool Visible => Left <= Right && Bottom <= Top;

        internal static HatchWindow Project(float x, float y, float z, float radius, float sx, float sy)
        {
            // Unity view space, positive z forward. Protect the near plane and
            // unsupported projections by widening the aperture, never shrinking it.
            if (!(radius > 0 && radius < 100 && sx > 0 && sx < 100 && sy > 0 && sy < 100 &&
                Math.Abs(x) < 10000 && Math.Abs(y) < 10000 && Math.Abs(z) < 10000)) return Full;
            if (z + radius < -0.01f) return Empty;
            // A sideways glance can put the eye plane through the enclosing box.
            // Even in that case the entire box can lie outside the frustum.
            if (Math.Abs(x) - radius > (z + radius) * 1.02f / sx + .01f ||
                Math.Abs(y) - radius > (z + radius) * 1.02f / sy + .01f) return Empty;
            if (z - radius <= 0.01f) return Full;
            float near = z - radius;
            float far = z + radius;
            // Enclose the sphere in a camera-aligned cube. Select the extremal
            // corners independently on both axes, with a two-percent guard band.
            return new HatchWindow(
                (x - radius) * sx / (x < radius ? near : far) - .02f,
                (x + radius) * sx / (x > -radius ? near : far) + .02f,
                (y - radius) * sy / (y < radius ? near : far) - .02f,
                (y + radius) * sy / (y > -radius ? near : far) + .02f);
        }

        internal HatchWindow Clip(HatchWindow b)
        {
            return new HatchWindow(Math.Max(Left, b.Left), Math.Min(Right, b.Right),
                Math.Max(Bottom, b.Bottom), Math.Min(Top, b.Top));
        }

        internal bool Grow(HatchWindow b)
        {
            if (!b.Visible || (Left <= b.Left && Right >= b.Right && Bottom <= b.Bottom && Top >= b.Top))
                return false;
            Left = Math.Min(Left, b.Left);
            Right = Math.Max(Right, b.Right);
            Bottom = Math.Min(Bottom, b.Bottom);
            Top = Math.Max(Top, b.Top);
            return true;
        }
    }

    // Fixed storage per topology. Unknown apertures use Full, never Empty.
    internal sealed class HatchGraph
    {
        private readonly int[] first, next, destination, work;
        private readonly bool[] queued;
        internal readonly HatchWindow[] Windows, Passages;

        internal HatchGraph(int cabins, int links)
        {
            first = new int[cabins];
            work = new int[cabins];
            queued = new bool[cabins];
            Windows = new HatchWindow[cabins];
            next = new int[links];
            destination = new int[links];
            Passages = new HatchWindow[links];
            for (int i = 0; i < cabins; i++) first[i] = -1;
        }

        internal void Link(int index, int from, int to)
        {
            destination[index] = to;
            next[index] = first[from];
            first[from] = index;
            Passages[index] = HatchWindow.Full;
        }

        // A point seen through a sequence of doors must lie in every window on
        // that path. Union incoming windows before continuing, including on loops.
        internal int Walk(int origin)
        {
            int count = Windows.Length;
            if ((uint)origin >= (uint)count) return -1;
            for (int i = 0; i < count; i++)
            {
                Windows[i] = HatchWindow.Empty;
                queued[i] = false;
            }
            int head = 0, tail = 0, visible = 1, budget = Math.Max(64, 8 * Passages.Length);
            Windows[origin] = HatchWindow.Full;
            queued[origin] = true;
            work[tail++] = origin;
            while (head < tail)
            {
                int node = work[head++ % count];
                queued[node] = false;
                var parent = Windows[node];
                for (int k = first[node]; k >= 0; k = next[k])
                {
                    if (--budget < 0) return -1;
                    int child = destination[k];
                    bool known = Windows[child].Visible;
                    if (!Windows[child].Grow(parent.Clip(Passages[k]))) continue;
                    if (!known && ++visible == count) return count;
                    if (queued[child]) continue;
                    queued[child] = true;
                    work[tail++ % count] = child;
                }
            }
            return visible;
        }
    }
}
