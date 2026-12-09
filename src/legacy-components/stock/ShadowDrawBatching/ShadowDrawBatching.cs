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

namespace KerbalOverEngineering.ShadowDrawBatching
{
#if KOE_RETOOLED
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
#endif
    public sealed class Bootstrap : MonoBehaviour
    {
        [DllImport("kernel32",CharSet=CharSet.Unicode)] static extern IntPtr LoadLibraryW(string path);
        [DllImport("kernel32",CharSet=CharSet.Unicode)] static extern IntPtr GetModuleHandleW(string name);
        [DllImport("kernel32",CharSet=CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr module,string name);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl,CharSet=CharSet.Unicode)] delegate int Initialize(string shader);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Mode(uint enabled);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Clear();
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr RenderEvent();
#if KOE_RETOOLED
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Read([In, Out] ulong[] values, uint count);
        private static Read read;

        public static ulong[] Counters()
        {
            var values = new ulong[15];
            if (read != null) read(values, (uint)values.Length);
            return values;
        }
#endif
        Mode mode;
        Clear clear;
        IntPtr renderEvent;
        bool camerasSubscribed,scenesSubscribed;
        static T Function<T>(IntPtr module,string name) where T:class
        {
            IntPtr address=GetProcAddress(module,name);
            if(address==IntPtr.Zero)throw new MissingMethodException(name);
            return Marshal.GetDelegateForFunctionPointer(address,typeof(T)) as T;
        }
        public void Awake()
        {
#if KOE_RETOOLED
            if (Environment.GetEnvironmentVariable("KOE_RETOOLED_SHADOW_BATCH") != "1" ||
                Environment.GetEnvironmentVariable("KOE_RETOOLED_POINT_LIGHTS") == "1" ||
                Environment.GetEnvironmentVariable("KOE_RETOOLED_FIREFLY_NATIVE_DEPTH") == "1" ||
                Environment.GetEnvironmentVariable("KOE_RETOOLED_UNIFORM_AUDIT") == "1" ||
                !Koe.Retooled.RetooledOptions.Enabled("rendering") ||
                !Koe.Retooled.RetooledRuntime.IsReviewedManagedAssembly(typeof(Versioning).Assembly) ||
                SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11 ||
                GraphicsSettings.currentRenderPipeline != null ||
                GetModuleHandleW("renderdoc.dll") != IntPtr.Zero)
            {
                Destroy(gameObject);
                return;
            }
#else
            if(!Settings.Enabled("Rendering.ShadowDrawBatching")||GetModuleHandleW("renderdoc.dll")!=IntPtr.Zero){Destroy(gameObject);return;}
#endif
            try{
#if KOE_RETOOLED
                string parent = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                string folder = Path.Combine(Path.GetDirectoryName(parent), "PluginData/Payloads");
                IntPtr module = LoadLibraryW(Path.Combine(folder, "KoeRetooledShadows.koedata"));
#else
                string folder=NativeAssets.Extract(Assembly.GetExecutingAssembly());
                IntPtr module=LoadLibraryW(Path.Combine(folder,"KoeShadowBatches.dll"));
#endif
                if(module==IntPtr.Zero)throw new InvalidOperationException("Shadow native adapter did not load");
                int result=Function<Initialize>(module,"InitializeShadowBatches")(Path.Combine(folder,"banked-vs.dxbc"));
                if(result!=0)throw new InvalidOperationException("Shadow initialization: "+result);
                mode=Function<Mode>(module,"ShadowMode");clear=Function<Clear>(module,"ClearShadowBatchCaches");
                renderEvent=Function<RenderEvent>(module,"GetRenderEventFunc")();
                if(renderEvent==IntPtr.Zero||mode(1)!=0)throw new InvalidOperationException("Shadow adapter could not start");
#if KOE_RETOOLED
                read = Function<Read>(module, "ReadShadowDrawBatching");
                DontDestroyOnLoad(gameObject);
#endif
                Camera.onPostRender+=PostRender;camerasSubscribed=true;
                GameEvents.onGameSceneLoadRequested.Add(SceneLoad);scenesSubscribed=true;
                Debug.Log("[KOE ShadowBatches] enabled; GPU matrix bank, Rust geometry packets, original-draw recovery");
            }catch(Exception error){if(mode!=null)mode(0);Debug.LogError("[KOE ShadowBatches] disabled: "+error);Destroy(gameObject);}
        }
        void PostRender(Camera camera){if(renderEvent!=IntPtr.Zero)GL.IssuePluginEvent(renderEvent,1);}
        void SceneLoad(GameScenes scene){if(clear!=null)clear();}
        public void OnDestroy(){if(camerasSubscribed)Camera.onPostRender-=PostRender;if(scenesSubscribed)GameEvents.onGameSceneLoadRequested.Remove(SceneLoad);if(mode!=null)mode(0);}
        public void OnApplicationQuit(){if(mode!=null)mode(0);}
    }
}
