using System.Collections.Generic;
using System.Runtime.CompilerServices;

internal static class PartSetPullMath
{
    internal static double ProcessPriority(Part requester, PartSet.ResourcePrioritySet resources,
        double demand, bool inlineTransfer)
    {
        var groups = resources.lists;
        double needed = demand;
        for (int i = groups.Count - 1; i >= 0; --i)
        {
            var group = groups[i];
            double contents = AddContents(group, 0.0);
            if (contents == 0.0) continue;

            if (contents > needed)
            {
                double fraction = (0.0 - needed) / contents;
                double moved = 0.0;
                for (int j = group.Count - 1; j >= 0; --j)
                {
                    var resource = group[j];
                    moved += Transfer(requester, resource, fraction * resource.amount, inlineTransfer);
                }
                double next = needed - moved;
                if (next != needed)
                {
                    needed = next;
                    if (needed <= requester.resourceRequestRemainingThreshold) break;
                    continue;
                }
                needed = next;
            }

            double filled = 0.0;
            for (int j = group.Count - 1; j >= 0; --j)
            {
                filled += Transfer(requester, group[j], 0.0 - demand, inlineTransfer);
                double next = needed - filled;
                if (next <= requester.resourceRequestRemainingThreshold) return demand - next;
            }
            needed -= filled;
        }
        return demand - needed;
    }

    static double AddContents(List<PartResource> group, double sum)
    {
        for (int i = group.Count - 1; i >= 0; --i) sum += group[i].amount;
        return sum;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static double Transfer(Part requester, PartResource resource, double amount, bool inlineTransfer)
    {
        var owner = resource.part;
        if (inlineTransfer && amount < 0.0 && resource.info != null &&
            !ReferenceEquals(owner, null) && owner.GetType() == typeof(Part))
        {
            int mode = (int)resource.flowMode;
            if (mode == 0 || mode == 2) return 0.0;
            double remaining;
            double taken = FuelPullMath.Pull(amount, resource.amount, mode, out remaining);
            resource.amount = remaining;
            return taken;
        }
        return owner.TransferResource(resource, amount, requester, true);
    }
}
