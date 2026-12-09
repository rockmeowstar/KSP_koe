using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Firefly;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace FireflyIdleFix
{
    internal static class NativeDepth
    {
        [DllImport("kernel32", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern IntPtr GetModuleHandleW(string name);

        [DllImport("kernel32", CharSet = CharSet.Ansi, ExactSpelling = true)]
        private static extern IntPtr GetProcAddress(IntPtr module, string name);

#if KOE_RETOOLED
        [DllImport("kernel32", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern IntPtr LoadLibraryW(string path);
        [DllImport("kernel32", ExactSpelling = true)]
        private static extern bool FreeLibrary(IntPtr library);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        private delegate int Initialize(string assets, int mode);
#endif
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr RegisterTexture(IntPtr texture);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void UnregisterTexture(IntPtr registration);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr RenderEvent();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate ulong Counter();

        private sealed class Registration
        {
            public Camera Camera;
            public IntPtr Token;
            public CommandBuffer Begin, End;

            public void Dispose()
            {
                if (Camera != null)
                {
                    if (Begin != null) Camera.RemoveCommandBuffer(CameraEvent.BeforeForwardOpaque, Begin);
                    if (End != null) Camera.RemoveCommandBuffer(CameraEvent.AfterEverything, End);
                }
                if (Token != IntPtr.Zero) unregisterTexture(Token);
                if (Begin != null) Begin.Dispose();
                if (End != null) End.Dispose();
            }
        }

        private static readonly Dictionary<AtmoFxModule, Registration> registrations =
            new Dictionary<AtmoFxModule, Registration>();
        private static RegisterTexture registerTexture;
        private static UnregisterTexture unregisterTexture;
        private static Counter omissions, scopes;
        private static IntPtr callback;

        private static T BindDelegate<T>(IntPtr library, string name) where T : class
        {
            IntPtr symbol = GetProcAddress(library, name);
            return symbol == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer(symbol, typeof(T)) as T;
        }

        internal static bool Bind(Harmony harmony)
        {
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11)
                return false;
#if KOE_RETOOLED
            if (GetModuleHandleW("renderdoc.dll") != IntPtr.Zero)
                return false;
            var directory = Path.GetDirectoryName(typeof(NativeDepth).Assembly.Location);
            var library = LoadLibraryW(Path.Combine(directory, "KoeRetooledD3D11.koedata"));
#else
            var library = GetModuleHandleW("KoeInstancedLights.dll");
#endif
            if (library == IntPtr.Zero)
                return false;
            registerTexture = BindDelegate<RegisterTexture>(library, "RegisterFireflyDepthCamera");
            unregisterTexture = BindDelegate<UnregisterTexture>(library, "UnregisterFireflyDepthCamera");
            var render = BindDelegate<RenderEvent>(library, "GetFireflyDepthRenderEvent");
            omissions = BindDelegate<Counter>(library, "CountFireflyDepthOmissions");
            scopes = BindDelegate<Counter>(library, "CountFireflyDepthScopes");
            if (registerTexture == null || unregisterTexture == null || render == null ||
                omissions == null || scopes == null)
            {
#if KOE_RETOOLED
                FreeLibrary(library);
#endif
                return false;
            }
            callback = render();
            if (callback == IntPtr.Zero)
            {
#if KOE_RETOOLED
                FreeLibrary(library);
#endif
                return false;
            }
#if KOE_RETOOLED
            var initialize = BindDelegate<Initialize>(library, "InitializeInstancedLights");
            int status = initialize == null ? -1 : initialize(directory, 0);
            if (status != 0)
            {
                FreeLibrary(library);
                Debug.LogWarning("[KOE Firefly NativeDepth] D3D11 initialization failed: " + status);
                return false;
            }
#endif
            harmony.Patch(AccessTools.Method(typeof(AtmoFxModule), "CreateVesselFx"),
                postfix: new HarmonyMethod(typeof(NativeDepth), "Register"));
            harmony.Patch(AccessTools.Method(typeof(AtmoFxModule), "RemoveVesselFx", new[] { typeof(bool) }),
                prefix: new HarmonyMethod(typeof(NativeDepth), "Unregister"));
            Debug.Log("[SOE Firefly NativeDepth] D3D11 scope available");
            return true;
        }

        private static void Register(AtmoFxModule __instance)
        {
            var effect = __instance.fxVessel;
            if (!__instance.isLoaded || effect == null)
                return;
            var camera = effect.airstreamCamera;
            if (camera == null || camera.targetTexture == null || camera.stereoEnabled ||
                camera.actualRenderingPath != RenderingPath.Forward ||
                camera.targetTexture.format != RenderTextureFormat.Depth || !camera.targetTexture.IsCreated())
                return;
            Unregister(__instance);
            var registration = new Registration { Camera = camera };
            try
            {
                registration.Token = registerTexture(camera.targetTexture.GetNativeTexturePtr());
                if (registration.Token == IntPtr.Zero)
                    return;
                registration.Begin = new CommandBuffer { name = "SOE Firefly depth begin" };
                registration.End = new CommandBuffer { name = "SOE Firefly depth end" };
                registration.Begin.IssuePluginEventAndData(callback, 0, registration.Token);
                registration.End.IssuePluginEventAndData(callback, 1, registration.Token);
                camera.AddCommandBuffer(CameraEvent.BeforeForwardOpaque, registration.Begin);
                camera.AddCommandBuffer(CameraEvent.AfterEverything, registration.End);
                registrations.Add(__instance, registration);
            }
            catch (Exception error)
            {
                registration.Dispose();
                Debug.LogWarning("[SOE Firefly NativeDepth] Original depth path restored: " + error);
            }
        }

        private static void Unregister(AtmoFxModule __instance)
        {
            Registration entry;
            if (registrations.TryGetValue(__instance, out entry))
            {
                registrations.Remove(__instance);
                entry.Dispose();
            }
        }

        internal static void Stop()
        {
            foreach (var entry in registrations.Values)
                entry.Dispose();
            registrations.Clear();
        }

        internal static long CountOmissions() { return omissions == null ? 0 : (long)omissions(); }
        internal static long CountScopes() { return scopes == null ? 0 : (long)scopes(); }
        internal static int CountCameras() { return registrations.Count; }
    }
}
