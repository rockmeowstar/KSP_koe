using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using UnityEngine;
#if KOE_RETOOLED
using Koe.Rendering;
#endif

namespace WaterfallWork
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeMaterialWrite
    {
        internal IntPtr Target;
        internal int Property;
        internal float Value;
    }

    internal sealed unsafe class MaterialBatchBridge : IDisposable
    {
#if KOE_RETOOLED
        private const string PlayerHash = "8E33ED70CCA9EB190273F33723E49FBCFA19687F46352D7383ED32F847E62C11";
        private const string CoreHash = "E9C4598DD40CB248BDC8F357803BB9C39CB69E865E41477E76A2B987A7FABF06";
        // Stable 1.13.0 keeps the same native player and Mono runtime. The
        // injected material setter and cached-pointer accessor also match RC41.
        private const string StableCoreHash = "E19CAFF18612CC4B57E46CB8A6EF9875CAEF0A0FA906C78DD9BA7A5E5045B74C";
        private const string MonoHash = "ABF482A21DA539375E32256F7694085D347DD7B25DAE741C1FDAE7345D6B6BB2";
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int Bind(IntPtr method);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int BindUnix(IntPtr method, [MarshalAs(UnmanagedType.LPUTF8Str)] string monoPath);
        private UnixNativeLibrary unixModule;
#else
        private const string PlayerHash = "E661981F033E2F1D32DB6E44D43C0E0C1783B4CB3115CAF393E7722673473317";
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int Bind();
#endif
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int ApplyBatch(NativeMaterialWrite* writes, int count);

        private readonly Func<UnityEngine.Object, IntPtr> getPtr;
        private readonly ApplyBatch apply;
        private IntPtr module;

        internal MaterialBatchBridge()
        {
#if KOE_RETOOLED
            if (Application.platform == RuntimePlatform.LinuxPlayer || Application.platform == RuntimePlatform.OSXPlayer)
            {
                string unixMonoPath;
                bool mac = Application.platform == RuntimePlatform.OSXPlayer;
                string name = mac ? "macOS/libKoeWaterfallBatch.dylib" : "Linux-x64/libKoeWaterfallBatch.so";
                string pluginPath = Path.Combine(KSPUtil.ApplicationRootPath,
                    "GameData/KerbalOverEngineering/PluginData/Native/Waterfall", name);
                if (!File.Exists(pluginPath)) throw new NotSupportedException("The Retooled Unix material batch library is missing.");
                VerifyUnixPlayer(mac, out unixMonoPath);
                var setter = RequireInjectedSetter();
                getPtr = BindCachedPointer();
                unixModule = UnixNativeLibrary.Load(pluginPath, mac);
                if (unixModule == null) throw new NotSupportedException("Could not load the Retooled Unix material batch library.");
                try
                {
                    var bind = unixModule.Export<BindUnix>("BindWaterfallMaterialBatchUnix");
                    if (bind(setter.MethodHandle.Value, unixMonoPath) != 1)
                        throw new NotSupportedException("The Unix Mono player did not resolve the material internal call.");
                    apply = unixModule.Export<ApplyBatch>("WriteWaterfallMaterialBatch");
                    VerifyMaterialWrites();
                }
                catch
                {
                    Dispose();
                    throw;
                }
                return;
            }
#endif
            string player = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "UnityPlayer.dll");
            if (!Matches(player, PlayerHash))
                throw new InvalidOperationException("UnityPlayer.dll does not match the native batch ABI");
            string directory = Path.GetDirectoryName(typeof(MaterialBatchBridge).Assembly.Location);
#if KOE_RETOOLED
            string mono = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "MonoBleedingEdge/EmbedRuntime/mono-2.0-bdwgc.dll");
            string core = Digest(typeof(Material).Assembly.Location);
            if ((core != CoreHash && core != StableCoreHash) || !Matches(mono, MonoHash))
                throw new InvalidOperationException("The Unity material bindings or Mono runtime have changed.");
            var injected = RequireInjectedSetter();
            string plugin = Path.Combine(directory, "WaterfallMaterialBatch.Unity6.koedata");
#else
            string plugin = Path.Combine(directory, "WaterfallMaterialBatch.bin");
#endif
            getPtr = BindCachedPointer();
            module = LoadLibrary(plugin);
            if (module == IntPtr.Zero)
                throw new InvalidOperationException("Unable to load isolated material batch: " + Marshal.GetLastWin32Error());
            try
            {
                var bind = (Bind)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "BindWaterfallMaterialBatch"), typeof(Bind));
#if KOE_RETOOLED
                if (bind(injected.MethodHandle.Value) != 1)
                    throw new InvalidOperationException("Mono did not resolve the tested Unity material internal call.");
#else
                if (bind() != 1) throw new InvalidOperationException("Unity material setter ABI was not recognized");
#endif
                apply = (ApplyBatch)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "WriteWaterfallMaterialBatch"), typeof(ApplyBatch));
#if KOE_RETOOLED
                VerifyMaterialWrites();
#endif
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private static bool Matches(string path, string expected)
        {
            return Digest(path) == expected;
        }

        private static Func<UnityEngine.Object, IntPtr> BindCachedPointer()
        {
            var cachedPtr = typeof(UnityEngine.Object).GetMethod("GetCachedPtr", BindingFlags.Instance | BindingFlags.NonPublic);
            return (Func<UnityEngine.Object, IntPtr>)Delegate.CreateDelegate(typeof(Func<UnityEngine.Object, IntPtr>), cachedPtr);
        }

        private static string Digest(string path)
        {
            using (var stream = File.OpenRead(path))
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
        }

#if KOE_RETOOLED
        private static MethodInfo RequireInjectedSetter()
        {
            var injected = typeof(Material).GetMethod("SetFloatImpl_Injected", BindingFlags.Static | BindingFlags.NonPublic,
                null, new[] { typeof(IntPtr), typeof(int), typeof(float) }, null);
            if (injected == null || injected.ReturnType != typeof(void) ||
                (injected.GetMethodImplementationFlags() & MethodImplAttributes.InternalCall) == 0)
                throw new MissingMethodException("UnityEngine.Material", "SetFloatImpl_Injected");
            return injected;
        }

        private static void VerifyUnixPlayer(bool mac, out string mono)
        {
            if (IntPtr.Size != 8) throw new NotSupportedException("Retooled material batching requires a 64-bit player.");
            string core = typeof(Material).Assembly.Location;
            if (!mac)
            {
                mono = Path.Combine(Application.dataPath, "MonoBleedingEdge/x86_64/libmonobdwgc-2.0.so");
                string player = Path.Combine(KSPUtil.ApplicationRootPath, "UnityPlayer.so");
                if (Matches(core, "41130529A25AD5C62C607334281F7FAC82444705D74E99912F817733718A3652") &&
                    Matches(player, "F2C7961C7EBC16605C13AECCAC7DCF09ADC16D79A48162B450964339B34933BC") &&
                    Matches(mono, "41BB9238E50281D8D7349490485B720FB16ECA328BA3300AE9E268DFBC8B35B8")) return;
            }
            else
            {
                var bundle = new DirectoryInfo(Application.dataPath);
                if (bundle.Name == "Data" && bundle.Parent != null && bundle.Parent.Name == "Resources")
                    bundle = bundle.Parent.Parent;
                if (bundle == null || bundle.Name != "Contents")
                    throw new NotSupportedException("The Retooled application bundle is missing.");
                string frameworks = Path.Combine(bundle.FullName, "Frameworks");
                mono = Path.Combine(frameworks, "libmonobdwgc-2.0.dylib");
                if (Matches(core, "30351F87BE36BBD422CB83B8336AB66177EC4D59A1D7FF7F7154F5A4F030184B"))
                {
                    string player = Digest(Path.Combine(frameworks, "UnityPlayer.dylib"));
                    if (player == "3415CF065E86C336D7865F6E6B202A9BD3641F7F1F5FCE16EDF3C59962D6DE6B" &&
                        Matches(mono, "9996353833F763A69C20A55BAB79442ACAFEEFD586AFCC49F72452F7C127A471")) return;
                    if (player == "2D8367FDB1FC17B14B57250B51D7E0202EE1343E6C8DD020E2A18FF6C230C1FC" &&
                        Matches(mono, "54C84DB702960987ED4B8EC4868200EF51EA1FC89D055BFE0642D7585753D9CD")) return;
                }
            }
            throw new NotSupportedException("Retooled's Unix player, material binding or Mono identity differs from the reviewed stable distribution.");
        }

        private void VerifyMaterialWrites()
        {
            var shader = Shader.Find("KSP/Bumped Specular");
            if (shader == null) throw new InvalidOperationException("No shader is available for the material batch probe.");
            Material first = null, second = null;
            try
            {
                first = new Material(shader);
                second = new Material(shader);
                int property = Shader.PropertyToID("_Shininess");
                if (!first.HasProperty(property))
                    throw new InvalidOperationException("The material batch probe property is missing.");
                NativeMaterialWrite* writes = stackalloc NativeMaterialWrite[3];
                writes[0] = MakeWrite(first, property, .25f);
                writes[1] = MakeWrite(second, property, .5f);
                writes[2] = MakeWrite(first, property, .75f);
                if (!Write(writes, 3) || first.GetFloat(property) != .75f || second.GetFloat(property) != .5f)
                    throw new InvalidOperationException("The Unity 6 material write round trip failed.");
            }
            finally
            {
                if (first != null) UnityEngine.Object.Destroy(first);
                if (second != null) UnityEngine.Object.Destroy(second);
            }
        }
#endif

        internal NativeMaterialWrite MakeWrite(Material target, int property, float value)
        {
            return new NativeMaterialWrite { Target = getPtr(target), Property = property, Value = value };
        }

        internal bool Write(NativeMaterialWrite* rows, int count)
        {
            return apply(rows, count) == count;
        }

        public void Dispose()
        {
#if KOE_RETOOLED
            if (unixModule != null)
            {
                unixModule.Dispose();
                unixModule = null;
            }
#endif
            if (module == IntPtr.Zero) return;
            FreeLibrary(module);
            module = IntPtr.Zero;
        }

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibrary(string fileName);
        [DllImport("kernel32", CharSet = CharSet.Ansi, ExactSpelling = true)]
        private static extern IntPtr GetProcAddress(IntPtr module, string procName);
        [DllImport("kernel32")]
        private static extern bool FreeLibrary(IntPtr module);
    }
}
