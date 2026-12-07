using System;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace StockOverEngineering
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class ConfigGrowth : MonoBehaviour
    {
        void Awake()
        {
            var harmony = Path.Combine(KSPUtil.ApplicationRootPath, "GameData", "000_Harmony", "0Harmony.dll");
            if (!File.Exists(harmony))
            {
                Debug.LogWarning("[StockOverEngineering] config-growth requires Harmony");
                return;
            }
            try
            {
                Assembly.LoadFrom(harmony);
                Debug.Log("[StockOverEngineering] config-growth " + ConfigValueGrowthFeature.Install(null));
            }
            catch (Exception error)
            {
                Debug.LogWarning("[StockOverEngineering] config-growth unavailable: " + error.Message);
            }
        }
    }
}
