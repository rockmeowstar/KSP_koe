using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;

public static class ConfigStorageCompactionFeature
{
    const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;

    public static string Install(string output)
    {
        var database = GameDatabase.Instance;
        if (database == null || database.root == null) return "GameDatabase has not loaded";
        var valueField = typeof(ConfigNode.ValueList).GetField("values", Instance);
        var nodeField = typeof(ConfigNode.ConfigNodeList).GetField("nodes", Instance);
        if (valueField == null || valueField.FieldType != typeof(List<ConfigNode.Value>) ||
            nodeField == null || nodeField.FieldType != typeof(List<ConfigNode>))
            return "Unsupported stock config list fields";

        var pending = new Stack<ConfigNode>();
        var visited = new HashSet<ConfigNode>();
        var values = new HashSet<List<ConfigNode.Value>>();
        var nodes = new HashSet<List<ConfigNode>>();
        var timer = Stopwatch.StartNew();
        foreach (var entry in database.root.AllConfigs)
        {
            if (entry == null || entry.config == null) continue;
            pending.Push(entry.config);
            while (pending.Count != 0)
            {
                var node = pending.Pop();
                if (node == null || !visited.Add(node)) continue;
                var valueList = (List<ConfigNode.Value>)valueField.GetValue(node.values);
                var nodeList = (List<ConfigNode>)nodeField.GetValue(node.nodes);
                if (valueList != null && node.values.listCapacitySteps > 0) values.Add(valueList);
                if (nodeList == null) continue;
                nodes.Add(nodeList);
                for (int i = nodeList.Count - 1; i >= 0; i--) pending.Push(nodeList[i]);
            }
        }

        var valeffect = Trim(values);
        var nodeEffect = Trim(nodes);
        File.WriteAllText(output, String.Format(CultureInfo.InvariantCulture,
            "nodes\tvalue_lists_trimmed\tnode_lists_trimmed\tslots_removed\tarray_payload_bytes\tarrays_released\tsetup_ms\n{0}\t{1}\t{2}\t{3}\t{4}\t{5}\t{6:F3}\n",
            visited.Count, valeffect.Lists, nodeEffect.Lists, valeffect.Slots + nodeEffect.Slots,
            (valeffect.Slots + nodeEffect.Slots) * IntPtr.Size, valeffect.Empty + nodeEffect.Empty,
            timer.Elapsed.TotalMilliseconds));
        return valeffect.Lists + nodeEffect.Lists == 0 ? "No safely trimmable lists" : "Installed";
    }

    internal struct Effect
    {
        internal long Slots;
        internal int Lists, Empty;
    }

    internal static Effect Trim<T>(IEnumerable<List<T>> entries)
    {
        var effect = new Effect();
        foreach (var list in entries)
        {
            int count = list.Count;
            int removed = list.Capacity - count;
            if (removed == 0) continue;
            list.Capacity = count;
            effect.Slots += removed;
            effect.Lists++;
            if (count == 0) effect.Empty++;
        }
        return effect;
    }
}
