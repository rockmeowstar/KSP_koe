using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using UnityEngine;
#if KOE_RETOOLED
using UnityEngine.Rendering;
#else
using KerbalOverEngineering.Options;
#endif

namespace KerbalOverEngineering.InstancedPointLights
{
#if KOE_RETOOLED
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
#endif
    public sealed class Bootstrap : MonoBehaviour
    {
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr LoadLibraryW(string path);
        [DllImport("kernel32", CharSet = CharSet.Ansi, ExactSpelling = true)]
        static extern IntPtr GetProcAddress(IntPtr module, string name);
        [DllImport("kernel32", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern IntPtr GetModuleHandleW(string name);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        delegate int Initialize(string folder, int mode);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate int Configure(int value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void Set(int value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate IntPtr Pointer();
#if KOE_RETOOLED
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void Read([In, Out] long[] values, int count);
        private static Read counters;
        private static Read uniformUploads;

        public static long[] Counters()
        {
            var values = new long[18];
            if (counters != null) counters(values, values.Length);
            return values;
        }

        public static long[] UniformUploads()
        {
            var values = new long[4];
            if (uniformUploads != null) uniformUploads(values, values.Length);
            return values;
        }
#endif
        Set scene, mode;
        IntPtr renderEvent;
        bool lastAllowed;
        static T Function<T>(IntPtr module, string name)
            where T : class
        {
            IntPtr pointer = GetProcAddress(module, name);
            if (pointer == IntPtr.Zero)
                throw new MissingMethodException(name);
            return Marshal.GetDelegateForFunctionPointer(pointer, typeof(T)) as T;
        }

        public void Awake()
        {
#if KOE_RETOOLED
            bool auditUniforms = Environment.GetEnvironmentVariable("KOE_RETOOLED_UNIFORM_AUDIT") == "1";
            if ((!auditUniforms && Environment.GetEnvironmentVariable("KOE_RETOOLED_POINT_LIGHTS") != "1") ||
                !Koe.Retooled.RetooledOptions.Enabled("rendering") ||
                !Koe.Retooled.RetooledRuntime.IsReviewedManagedAssembly(typeof(Versioning).Assembly) ||
                SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11 ||
                GraphicsSettings.currentRenderPipeline != null)
#else
            if (!Settings.Enabled("Rendering.InstancedPointLights"))
#endif
            {
                Destroy(gameObject);
                return;
            }

            try
            {
                // AI-generated comment: RenderDoc wraps the D3D11 context; keep original
                // Unity draws instead of installing a second set of native hooks.
                if (GetModuleHandleW("renderdoc.dll") != IntPtr.Zero)
                {
                    Debug.Log("[KOE PointLights] RenderDoc detected; using original Unity lights for capture");
                    Destroy(gameObject);
                    return;
                }
#if KOE_RETOOLED
                string parent = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                string folder = Path.Combine(Path.GetDirectoryName(parent), "PluginData/Payloads");
                IntPtr module = LoadLibraryW(Path.Combine(folder, "KoeRetooledD3D11.koedata"));
#else
                string folder = NativeAssets.Extract(Assembly.GetExecutingAssembly());
                IntPtr module = LoadLibraryW(Path.Combine(folder, "KoeInstancedLights.dll"));
#endif
                if (module == IntPtr.Zero)
                    throw new InvalidOperationException("Native loader: " + Marshal.GetLastWin32Error());
#if KOE_RETOOLED
                if (auditUniforms)
                {
                    var read = Function<Read>(module, "ReadRetooledUniformUploads");
                    int status = Function<Initialize>(module, "InitializeInstancedLights")(folder, 3);
                    if (status != 0) throw new InvalidOperationException("Uniform upload audit: " + status);
                    uniformUploads = read;
                    DontDestroyOnLoad(gameObject);
                    enabled = false;
                    Debug.Log("[KOE Retooled] Direct3D 11 uniform upload audit active.");
                    return;
                }
#endif
#if KOE_RETOOLED
                bool normalize = false;
#else
                bool normalize = Settings.Enabled("Rendering.BlendFactorNormalization");
#endif
                IntPtr configurePointer = GetProcAddress(module, "ConfigureBlendFactorNormalization");
                if (configurePointer != IntPtr.Zero)
                {
                    var configure = (Configure)Marshal.GetDelegateForFunctionPointer(configurePointer, typeof(Configure));
                    if (configure(normalize ? 1 : 0) != 0) throw new InvalidOperationException("Blend-factor configuration arrived after native initialization");
                }
                else if (normalize) Debug.LogWarning("[KOE PointLights] BlendFactorNormalization unavailable in this native adapter");
                scene = Function<Set>(module, "SetInstancedLightsScene");
                mode = Function<Set>(module, "SetInstancedLightsMode");
                renderEvent = Function<Pointer>(module, "GetInstancedLightsRenderEvent")();
                int result = Function<Initialize>(module, "InitializeInstancedLights")(folder, 1);
                if (result != 0)
                    throw new InvalidOperationException("Native init: " + result);
#if KOE_RETOOLED
                counters = Function<Read>(module, "ReadInstancedLights");
                DontDestroyOnLoad(gameObject);
#endif
                Camera.onPostRender += PostRender;
                Debug.Log("[KOE PointLights] enabled; individual point sources; unknown shader/shadow/cookie paths unchanged");
            }
            catch (Exception error)
            {
                if (mode != null)
                    mode(0);
                Debug.LogError("[KOE PointLights] disabled: " + error);
                Destroy(gameObject);
            }
        }

        public void Update()
        {
            if (scene == null)
                return;
            bool allowed = HighLogic.LoadedSceneIsFlight
                || HighLogic.LoadedSceneIsEditor
                || HighLogic.LoadedScene == GameScenes.SPACECENTER;
            if (allowed != lastAllowed)
            {
                scene(allowed ? 1 : 0);
                lastAllowed = allowed;
            }
        }

        void PostRender(Camera camera)
        {
            if (renderEvent != IntPtr.Zero)
                GL.IssuePluginEvent(renderEvent, 1);
        }

        public void OnApplicationQuit()
        {
            if (mode != null)
                mode(0);
        }

        public void OnDestroy()
        {
            Camera.onPostRender -= PostRender;
            if (mode != null)
                mode(0);
        }
    }
}
