using System;
using Koe.Retooled;
using UnityEngine;

namespace Soe.Menu
{
    internal static class StartupOptions
    {
        internal const string FreeIvaRenderers = "freeiva-renderer-visits";
        internal const string FreeIvaSpeed = "freeiva-shared-speed";
        internal const string FreeIvaPortals = "freeiva-hatch-visibility";
        internal const string FreeIvaHatches = "freeiva-hatch-refresh";
        internal const string CameraToolbar = "cameratools-toolbar-lifetime";
        internal const string PlanetShineLighting = "planetshine-lighting";

        private static readonly Lazy<bool> Supported = new Lazy<bool>(() =>
            RetooledRuntime.IsSupported(Versioning.version_major, Versioning.version_minor,
                Application.unityVersion, AppDomain.CurrentDomain.GetAssemblies()));

        internal static bool Enabled(string key)
        {
            return Supported.Value && RetooledOptions.Enabled(key);
        }
    }
}
