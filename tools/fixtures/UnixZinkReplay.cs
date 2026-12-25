// SPDX-License-Identifier: MIT
// Isolated stand telemetry. Never include this fixture in GameData for release.
using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

[KSPAddon(KSPAddon.Startup.Instantly, true)]
public sealed class UnixZinkReplay : MonoBehaviour
{
    [DllImport("libdl.so.2", EntryPoint="dlopen")] static extern IntPtr Open(string path,int flags);
    [DllImport("libdl.so.2", EntryPoint="dlsym")] static extern IntPtr Symbol(IntPtr handle,string name);
    [DllImport("libdl.so.2", EntryPoint="dlclose")] static extern int Close(IntPtr handle);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Devices();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Toggle(int enable);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] unsafe delegate void Read(ulong* output);
    IntPtr module;
    Devices count;
    Toggle set;
    Read vertex, push;
    string file;
    int frame;
    GameScenes previous;
    bool changed;
    Action<bool> managed;

    T Resolve<T>(string name) where T:class
    {
        var pointer=Symbol(module,name);
        if(pointer==IntPtr.Zero) throw new EntryPointNotFoundException(name);
        return Marshal.GetDelegateForFunctionPointer(pointer,typeof(T)) as T;
    }

    void Awake()
    {
        var log=Environment.GetEnvironmentVariable("KOE_OFFLINE_STAND_LOG");
        var layer=Environment.GetEnvironmentVariable("KOE_VK_BINDINGS_LAYER");
        if (string.IsNullOrEmpty(log) || string.IsNullOrEmpty(layer) || !Path.IsPathRooted(layer) ||
            Application.platform!=RuntimePlatform.LinuxPlayer ||
            SystemInfo.graphicsDeviceName.IndexOf("zink",StringComparison.OrdinalIgnoreCase)<0) { enabled=false; return; }
        try
        {
            module=Open(layer,6); // RTLD_NOW | RTLD_NOLOAD. Never load another layer copy.
            if(module==IntPtr.Zero)throw new InvalidOperationException("No active layer");
            count=Resolve<Devices>("KoeVertexBindingDevices");
            set=Resolve<Toggle>("KoeEnableVertexBindings");
            vertex=Resolve<Read>("KoeReadVertexBindings");
            push=Resolve<Read>("KoeReadPushConstants");
            file=Path.Combine(log,"zink.tsv");
            File.WriteAllText(file,"frame\tscene\tdevices\tinspected\tredundant\tforwarded\tpush\tomitted\n");
            bool requested=Environment.GetEnvironmentVariable("KOE_OFFLINE_ZINK_WRITES")=="1";
            if(count()<1) throw new InvalidOperationException("No reviewed device");
            if (Environment.GetEnvironmentVariable("KOE_OFFLINE_ZINK_WRITES")=="managed")
            {
                var path=Path.Combine(KSPUtil.ApplicationRootPath,"GameData","KerbalOverEngineering","PluginData",
                    "Runtimes","1.12.5","PluginData","Payloads","VertexBindingsFeature.dll.bin.koefile");
                var assembly=System.Reflection.Assembly.Load(File.ReadAllBytes(path));
                var adapter=assembly.GetType("VertexBindingsFeature",true);
                string installed=(string)adapter.GetMethod("Install").Invoke(null,null);
                if (installed!="Installed") throw new InvalidOperationException(installed);
                var backend=(string)adapter.GetMethod("Backend").Invoke(null,null);
                if(!backend.Contains("Zink")) throw new InvalidOperationException(backend);
                managed=(Action<bool>)Delegate.CreateDelegate(typeof(Action<bool>),adapter.GetMethod("SetEnabled"));
                managed(true);
                requested=true;
                Debug.Log("[KOE Zink stand] managed="+backend);
            }
            else if (set(requested?1:0)!=0) throw new InvalidOperationException("Layer activation refused");
            changed=true;
            Report();
            DontDestroyOnLoad(gameObject);
            Debug.Log("[KOE Zink stand] active="+requested);
        }
        catch(Exception e)
        {
            Debug.LogWarning("[KOE Zink stand] "+e.Message);
            enabled=false;
        }
    }

    void LateUpdate()
    {
        if(!changed)return;
        if(++frame%32==0 || previous!=HighLogic.LoadedScene)Report();
    }

    private unsafe void Report()
    {
        previous=HighLogic.LoadedScene;
        ulong* rows=stackalloc ulong[5];
        vertex(rows);
        push(rows+3);
        File.AppendAllText(file,frame+"\t"+previous+"\t"+count()+"\t"+rows[0]+"\t"+rows[1]+"\t"+
            rows[2]+"\t"+rows[3]+"\t"+rows[4]+"\n");
    }

    void OnDestroy()
    {
        if(module==IntPtr.Zero)return;
        if(changed) { Report(); if (managed!=null) managed(false); else set(0); }
        Close(module);
        module=IntPtr.Zero;
    }
}
