using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Koe.Retooled
{
    internal static class RetooledOptions
    {
        private static readonly Lazy<Dictionary<string, bool>> Values =
            new Lazy<Dictionary<string, bool>>(Read);

        internal static bool Enabled(string option)
        {
            bool enabled;
            return Values.Value.TryGetValue(option, out enabled) ? enabled : option != "freeiva-hatch-visibility" && option != "freeiva-shared-speed";
        }

        internal static string StockCategory(string module)
        {
            switch (module)
            {
                case "drag-cube": case "buoyancy-pose": case "origin-velocity": case "drag-axis-area":
                case "zero-force": case "thermal-corners": case "thermal-basis": case "sync-gate":
                case "lift-projection": case "flight-shock-tangent":
                    return "physics";
                case "engine-groups": case "priority-fuel": case "resource-mass": case "fuel-index":
                case "module-slot": case "engine-pose": case "fuel-totals-array": case "event-paths":
                    return "parts";
                case "vertex-bindings": case "particle-effect": case "prefab-fx-unused-velocity":
                    return "rendering";
                case "pqs-pool": case "terrain-blend": case "maps-cached":
                    return "terrain";
                case "crew-pause":
                    return "loading";
                default:
                    return "loading";
            }
        }

        private static Dictionary<string, bool> Read()
        {
            string assemblyDirectory = Path.GetDirectoryName(typeof(RetooledOptions).Assembly.Location);
            string parent = Path.GetDirectoryName(assemblyDirectory);
            string data = Path.GetFileName(assemblyDirectory) == "Payloads" ? parent : Path.Combine(parent, "PluginData");
            string path = Path.Combine(data, "options.cfg");
            var values = new Dictionary<string, bool>(StringComparer.Ordinal);
            try
            {
                if (!File.Exists(path))
                    return values;
                foreach (string line in File.ReadLines(path))
                {
                    int separator = line.IndexOf('=');
                    bool value;
                    if (separator > 0 && bool.TryParse(line.Substring(separator + 1).Trim(), out value))
                        values[line.Substring(0, separator).Trim()] = value;
                }
            }
            catch (IOException error) { Debug.LogWarning("[KOE Retooled] " + error.Message); }
            catch (UnauthorizedAccessException error) { Debug.LogWarning("[KOE Retooled] " + error.Message); }
            return values;
        }
    }
}
