using System;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace Koe.Retooled
{
    internal static class RetooledStockModules
    {
        internal static void Install(string data)
        {
            string manifest = Path.Combine(data, "retooled-modules.tsv");
            if (!File.Exists(manifest))
                return;

            string payloadDirectory = Path.Combine(data, "Payloads");
            foreach (string line in File.ReadLines(manifest))
            {
                if (line.Length == 0 || line[0] == '#')
                    continue;
                string[] entry = line.Split('\t');
                if (entry.Length != 4)
                {
                    Debug.LogError("[KOE Retooled] Invalid module manifest entry: " + line);
                    continue;
                }

                try
                {
                    if (!RetooledOptions.Enabled(RetooledOptions.StockCategory(entry[0])) ||
                        !RetooledOptions.Enabled("module." + entry[0]))
                        continue;
                    string result = StartModule(payloadDirectory, data, entry);
                    Debug.Log("[KOE Retooled] Module " + entry[0] + ": " + result);
                }
                catch (Exception error)
                {
                    Debug.LogError("[KOE Retooled] Module " + entry[0] + " failed: " + error);
                }
            }
        }

        private static string StartModule(string payloadDirectory, string data, string[] entry)
        {
            Type feature = Assembly.LoadFrom(Path.Combine(payloadDirectory, entry[1])).GetType(entry[2], true);
            bool usesOutput = entry[3].Length != 0;
            Type[] signature = usesOutput ? new[] { typeof(string) } : Type.EmptyTypes;
            const BindingFlags publicStatic = BindingFlags.Public | BindingFlags.Static;
            MethodInfo install = feature.GetMethod("Install", publicStatic, null, signature, null);
            MethodInfo enable = usesOutput ? null :
                feature.GetMethod("SetEnabled", publicStatic, null, new[] { typeof(bool) }, null);
            if (install == null || install.ReturnType != typeof(string) ||
                (!usesOutput && (enable == null || enable.ReturnType != typeof(void))))
                return "Entry point changed";

            object[] arguments = usesOutput ? new object[] { Path.Combine(data, entry[3]) } : null;
            string result = (string)install.Invoke(null, arguments);
            if (result == "Installed" && enable != null)
                enable.Invoke(null, new object[] { true });
            return result ?? "Missing installation result";
        }
    }
}
