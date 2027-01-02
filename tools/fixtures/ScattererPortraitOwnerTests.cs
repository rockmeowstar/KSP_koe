// SPDX-License-Identifier: MIT
// Compile with ScattererEvaPortrait.cs only. Unity null semantics and Harmony are tested by the flight probe.
using System;
using System.Reflection;
using System.Collections;
using System.Linq;
using UnityEngine;
using Soe.Menu;
[assembly:AssemblyVersion("0.908.0.0")]
public class KSPAddon:Attribute
{
    public enum Startup { Instantly }
    public KSPAddon(Startup s,bool persistent){}
}
public class KerbalEVA
{
    public Camera kerbalCam00,kerbalCam01,kerbalCamSkyBox,kerbalCamAtmos,kerbalPortraitCamera;
    public RenderTexture AvatarTexture;
    protected virtual IEnumerator kerbalAvatarUpdateCycle(){yield break;}
    protected virtual void OnDestroy(){}
}
public class Kerbal
{
    public Camera kerbalCam;public RenderTexture avatarTexture;
    protected virtual IEnumerator kerbalAvatarUpdateCycle(){yield break;}
    protected virtual void OnDestroy(){}
}
namespace UnityEngine
{
    public class MonoBehaviour { public void Destroy(object a){} }
    public class RenderTexture{}
    public class Camera{public RenderTexture targetTexture;}
    static class Debug{public static void Log(string x){}public static void LogWarning(string x){throw new Exception(x);}}
}
namespace Scatterer
{
    class OceanCommandBuffer { public Camera targetCamera; public void EnableForThisFrame(){} }
    class ScatteringCommandBuffer {public Camera targetCamera; public void EnableForThisFrame(){}}
    class ScreenCopyCommandBuffer {public static void EnableScreenCopyForFrame(Camera cam){}}
}
namespace HarmonyLib
{
    public class HarmonyMethod
    {
        public HarmonyMethod(Type t, string name){if(t.GetMethod(name,BindingFlags.NonPublic|BindingFlags.Static)==null)throw new Exception(name);}
    }
    public class Harmony
    {
        public static int count;
        public Harmony(string id){}
        public void Patch(MethodBase original,HarmonyMethod prefix){if(original==null||prefix==null)throw new Exception();count++;}
        public void UnpatchAll(string owner){count=0;}
    }
    public class AccessTools
    {
        public static Type TypeByName(string s)=>typeof(AccessTools).Assembly.GetType(s);
        const BindingFlags Flags=BindingFlags.Static|BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly;
        public static MethodInfo DeclaredMethod(Type t,string n,Type[] p)=>t.GetMethod(n,Flags,null,p,null);
        public static FieldInfo DeclaredField(Type t,string n)=>t.GetField(n,Flags);
    }
}
internal static class TestScattererPortraitOwners
{
    static int checks;
    static void Check(bool x){if(!x)throw new Exception("Wrong guard "+checks);checks++;}
    static object Invoke(string key,object arg)=>typeof(ScattererEvaPortrait).GetMethod(key,BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new[]{arg});
    static void Expect(Camera c,bool allow)
    {
        Check((bool)Invoke("AllowCapture",c)==allow);
        Check((bool)Invoke("AllowScattering",c)==allow);
    }
    static void Main()
    {
        typeof(ScattererEvaPortrait).GetMethod("Awake",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(new ScattererEvaPortrait(),null);
        Check(HarmonyLib.Harmony.count==7);
        Expect(null,true);
        var main=new Camera();
        var reflection=new Camera{targetTexture=new RenderTexture()};
        for(int j=0;j<50;j++)
        {
            var rt=new RenderTexture();
            var eva=new KerbalEVA{AvatarTexture=rt,kerbalCam00=new Camera(),kerbalCam01=new Camera(),
                kerbalCamAtmos=new Camera(),kerbalCamSkyBox=new Camera(),kerbalPortraitCamera=new Camera()};
            var iva=new Kerbal{avatarTexture=new RenderTexture(),kerbalCam=new Camera()};
            iva.kerbalCam.targetTexture=iva.avatarTexture;
            foreach(var c in new[]{eva.kerbalCam00,eva.kerbalCam01,eva.kerbalCamAtmos,eva.kerbalCamSkyBox,eva.kerbalPortraitCamera})
                c.targetTexture=rt;
            Expect(eva.kerbalCam00,true);
            Invoke("WatchEva",eva);Invoke("WatchEva",eva);Invoke("WatchCrew",iva);
            Expect(main,true);Expect(reflection,true);Expect(new Camera{targetTexture=rt},true);
            Expect(iva.kerbalCam,false);Expect(eva.kerbalCam00,false);Expect(eva.kerbalCam01,false);
            Expect(eva.kerbalCamAtmos,false);Expect(eva.kerbalCamSkyBox,false);Expect(eva.kerbalPortraitCamera,false);
            eva.kerbalCam00.targetTexture=reflection.targetTexture;Expect(eva.kerbalCam00,true);
            eva.kerbalCam00.targetTexture=null;Expect(eva.kerbalCam00,true);
            eva.kerbalCam00.targetTexture=rt;eva.AvatarTexture=null;Expect(eva.kerbalCam00,true);
            eva.AvatarTexture=rt;Invoke("ForgetEva",eva);Expect(eva.kerbalCam00,true);
            Expect(iva.kerbalCam,false);Invoke("ForgetCrew",iva);Expect(iva.kerbalCam,true);
        }
        Console.WriteLine("Camera ownership assertions: "+checks);
    }
}
