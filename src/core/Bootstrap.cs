using System;
using System.IO;
using System.Reflection;
using UnityEngine;

[assembly: KSPAssembly("StockOverEngineering", 0, 1)]

namespace StockOverEngineering
{
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public sealed class Bootstrap : MonoBehaviour
    {
        void Awake()
        {
            var root = Path.GetDirectoryName(Path.GetDirectoryName(typeof(Bootstrap).Assembly.Location));
            var data = Path.Combine(root, "PluginData");
            var payloads = Path.Combine(data, "Payloads");
            var harmony = Path.Combine(KSPUtil.ApplicationRootPath, "GameData", "000_Harmony", "0Harmony.dll");
            if (!File.Exists(harmony))
            {
                Debug.LogWarning("[StockOverEngineering] Harmony is required");
                return;
            }
            Assembly.LoadFrom(harmony);
            foreach (string entry in File.ReadLines(Path.Combine(data, "modules.tsv")))
            {
                var columns = entry.Split('\t');
                string name = columns[0];
                try
                {
                    var assembly = Assembly.LoadFrom(Path.Combine(payloads, columns[1]));
                    var type = assembly.GetType(columns[2], true);
                    string result;
                    const string variable = "KOE_STOCK_NATIVE_FEATURE";
                    var previous = Environment.GetEnvironmentVariable(variable);
                    string setting = columns.Length > 6 ? columns[5] : "";
                    string oldSetting = setting.Length == 0 ? null : Environment.GetEnvironmentVariable(setting);
                    try
                    {
                        if (columns[3].Length != 0)
                            Environment.SetEnvironmentVariable(variable, Path.Combine(payloads, columns[3]));
                        if (setting.Length != 0) Environment.SetEnvironmentVariable(setting, columns[6]);
                        var arguments = columns[4].Length == 0 ? null :
                            new object[] { Path.Combine(data, columns[4]) };
                        result = (string)type.GetMethod("Install").Invoke(null, arguments);
                    }
                    finally
                    {
                        Environment.SetEnvironmentVariable(variable, previous);
                        if (setting.Length != 0) Environment.SetEnvironmentVariable(setting, oldSetting);
                    }
                    if (result == "Installed" && columns[4].Length == 0)
                        type.GetMethod("SetEnabled").Invoke(null, new object[] { true });
                    if (result.StartsWith("Installed", StringComparison.Ordinal) ||
                        (name == "scene-lifetime" && result.Contains("MapView: Installed") && result.Contains("StageGroup: Installed")))
                        Debug.Log("[StockOverEngineering] " + name + " " + result);
                    else
                        Debug.LogWarning("[StockOverEngineering] " + name + " " + result);
                }
                catch (Exception error)
                {
                    Debug.LogError("[StockOverEngineering] " + name + " failed: " + error);
                }
            }
        }
    }
}
