using System;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace Koe.Retooled
{
    internal static class RetooledOptionalModules
    {
        internal static void Install(string data)
        {
            Install(data, "Waterfall", "KOE.Retooled.Waterfall.dll.koepayload", "WaterfallWork.WaterfallCompatibility");
            Install(data, "Firefly", "KOE.Retooled.Firefly.dll.koepayload", "Koe.Retooled.FireflyIntegration");
            Install(data, "FerramAerospaceResearch", "KOE.Retooled.Far.dll.koepayload", "Soe.Menu.FlightModCompatibility");
        }

        private static void Install(string data, string dependency, string file, string type)
        {
            string path = Path.Combine(data, "Payloads", file);
            if (!File.Exists(path) || !IsLoaded(dependency))
                return;
            try
            {
                var adapter = Assembly.LoadFrom(path).GetType(type, true);
                adapter.GetMethod("Initialize", BindingFlags.Public | BindingFlags.Static).Invoke(null, null);
            }
            catch (Exception error)
            {
                Debug.LogError("[KOE Retooled] " + dependency + " integration failed: " + error);
            }
        }

        private static bool IsLoaded(string name)
        {
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
                if (assembly.GetName().Name == name)
                    return true;
            return false;
        }
    }
}
