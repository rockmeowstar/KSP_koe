using System;
using System.Collections.Generic;
using System.Linq;

namespace Soe.Menu
{
    internal static class CloudLayerOrderingKernel
    {
        private const int Limit = 24;

        private static class Permutations<T>
        {
            [ThreadStatic]
            private static int[][] byCount;

            internal static int[] Get(int count)
            {
                if (byCount == null) byCount = new int[Limit + 1][];
                var order = byCount[count];
                if (order != null) return order;
                byCount[count] = order = new int[count];
                for (int index = 0; index < count; ++index) order[index] = index;
                return order;
            }
        }

        // The admitted caller owns the list and uses a pure float field selector.
        internal static List<T> Sort<T>(IEnumerable<T> source, Func<T, float> distance)
        {
            var list = source as List<T>;
            if (list == null || list.Count > Limit) return source.OrderBy(distance).ToList();
            if (list.Count < 2) return list;
            if (list.Count > 5) return SortUsingPermutation(list, distance);
            float previous = distance(list[0]);
            for (int index = 1; index < list.Count; ++index)
            {
                float current = distance(list[index]);
                if (Before(current, previous)) return SortByInsertion(list, distance);
                previous = current;
            }
            return list;
        }

        internal static unsafe List<T> SortByInsertion<T>(IEnumerable<T> source, Func<T, float> distance)
        {
            var list = source as List<T>;
            if (list == null || list.Count > Limit) return source.OrderBy(distance).ToList();
            if (list.Count < 2) return list;
            float* keys = stackalloc float[Limit];
            keys[0] = distance(list[0]);
            for (int at = 1; at < list.Count; at++)
            {
                T current = list[at];
                float key = distance(current);
                int insert = at;
                while (insert > 0 && key.CompareTo(keys[insert - 1]) < 0)
                {
                    list[insert] = list[insert - 1];
                    keys[insert] = keys[insert - 1];
                    insert--;
                }
                if (insert != at) list[insert] = current;
                keys[insert] = key;
            }
            return list;
        }

        private static unsafe List<T> SortUsingPermutation<T>(List<T> list, Func<T, float> distance)
        {
            int count = list.Count;
            var order = Permutations<T>.Get(count);
            float* keys = stackalloc float[Limit];
            for (int index = 0; index < count; ++index) keys[index] = distance(list[index]);
            for (int index = 1; index < count; ++index)
            {
                int previous = order[index - 1], current = order[index];
                int comparison = keys[current].CompareTo(keys[previous]);
                if (comparison < 0 || comparison == 0 && current < previous)
                {
                    Order(keys, order);
                    break;
                }
            }

            // Each cycle moves its entries once. The cache stores indices only.
            int visited = 0;
            for (int lead = 0; lead < count; ++lead)
            {
                if ((visited & (1 << lead)) != 0 || order[lead] == lead) continue;
                T held = list[lead];
                int target = lead;
                while (order[target] != lead)
                {
                    int source = order[target];
                    list[target] = list[source];
                    visited |= 1 << target;
                    target = source;
                }
                list[target] = held;
                visited |= 1 << target;
            }
            return list;
        }

        private static bool Before(float first, float second)
        {
            return first < second || float.IsNaN(first) && !float.IsNaN(second);
        }

        private static unsafe void Order(float* keys, int[] order)
        {
            for (int value = 0; value < order.Length; ++value)
            {
                int position = value;
                while (position > 0 && Before(keys[value], keys[order[position - 1]]))
                {
                    order[position] = order[position - 1];
                    position--;
                }
                order[position] = value;
            }
        }
    }
}
