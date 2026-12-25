// SPDX-License-Identifier: MIT
// Standalone Unity player fixture. Only copy into an empty test project.
using System;
using System.Collections;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

public sealed class UnixGraphicsScene : MonoBehaviour
{
    [DllImport("libdl.so.2")] static extern IntPtr dlopen(string path, int flags);
    [DllImport("libdl.so.2")] static extern IntPtr dlsym(IntPtr module, string name);
    [DllImport("libdl.so.2")] static extern int dlclose(IntPtr module);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Toggle(int value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Devices();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void Read([Out, MarshalAs(UnmanagedType.LPArray, SizeConst = 3)] long[] counters);

    public Material material;
    private IntPtr layer;
    private Read read;

    private T Export<T>(string symbol) where T : Delegate
    {
        var address = dlsym(layer, symbol);
        if (address == IntPtr.Zero) throw new EntryPointNotFoundException(symbol);
        return Marshal.GetDelegateForFunctionPointer<T>(address);
    }

    private void Awake()
    {
        Application.runInBackground = true;
        Debug.Log("KOE_FIXTURE backend=" + SystemInfo.graphicsDeviceType + " gpu=" + SystemInfo.graphicsDeviceName);
        var path = Environment.GetEnvironmentVariable("KOE_VK_BINDINGS_LAYER");
        if (!string.IsNullOrEmpty(path))
        {
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Vulkan)
                throw new InvalidOperationException("Expected Vulkan");
            layer = dlopen(path, 2 | 4); // RTLD_NOW | RTLD_NOLOAD
            if (layer == IntPtr.Zero || Export<Devices>("KoeVertexBindingDevices")() == 0)
                throw new InvalidOperationException("Missing KOE device");
            read = Export<Read>("KoeReadVertexBindings");
            var active = Environment.GetEnvironmentVariable("KOE_FIXTURE_CACHE") == "1";
            if (Export<Toggle>("KoeEnableVertexBindings")(active ? 1 : 0) != 0)
                throw new InvalidOperationException("Cannot set layer state");
        }
        for (var i = 0; i < 49; i++)
        {
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.transform.position = new Vector3(i % 7 - 3, i / 7 - 3, 0);
            quad.transform.localScale = Vector3.one * 0.875f;
            quad.GetComponent<Renderer>().sharedMaterial = material;
        }
    }

    private IEnumerator Start()
    {
        for (var i = 0; i < 24; ++i) yield return new WaitForEndOfFrame();
        var image = new Texture2D(Screen.width, Screen.height, TextureFormat.RGBA32, false);
        image.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0);
        var values = new long[3];
        read?.Invoke(values);
        Debug.Log("KOE_FIXTURE inspected=" + values[0] + " duplicate=" + values[1] + " forwarded=" + values[2]);
        if (layer != IntPtr.Zero && Environment.GetEnvironmentVariable("KOE_VK_PUSH_CONSTANTS") == "1")
        {
            var pushes = new long[3];
            Export<Read>("KoeReadPushConstants")(pushes);
            Debug.Log("KOE_FIXTURE pushes=" + pushes[0] + " omitted=" + pushes[1]);
        }
        File.WriteAllBytes(Path.Combine(Environment.GetEnvironmentVariable("KOE_FIXTURE_OUTPUT"), "grid.png"), image.EncodeToPNG());
        if (layer != IntPtr.Zero) dlclose(layer);
        Application.Quit(0);
    }
}

#if UNITY_EDITOR
public static class BuildUnixGraphicsScene
{
    public static void Build()
    {
        var scene = UnityEditor.SceneManagement.EditorSceneManager.NewScene(
            UnityEditor.SceneManagement.NewSceneSetup.EmptyScene);
        var camera = new GameObject("Camera").AddComponent<Camera>();
        camera.transform.position = new Vector3(0, 0, -10);
        camera.orthographic = true;
        camera.orthographicSize = 4;
        camera.backgroundColor = Color.black;
        camera.clearFlags = CameraClearFlags.SolidColor;
        var material = new Material(Shader.Find("Unlit/Color"));
        material.color = new Color(0.1f, 0.75f, 0.45f, 1);
        UnityEditor.AssetDatabase.CreateAsset(material, "Assets/Grid.mat");
        camera.gameObject.AddComponent<UnixGraphicsScene>().material = material;
        const string path = "Assets/Grid.unity";
        if (!UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene, path))
            throw new IOException(path);
        var target = UnityEditor.BuildTarget.StandaloneLinux64;
        UnityEditor.PlayerSettings.SetUseDefaultGraphicsAPIs(target, false);
        UnityEditor.PlayerSettings.SetGraphicsAPIs(target, new[] { GraphicsDeviceType.Vulkan, GraphicsDeviceType.OpenGLCore });
        var report = UnityEditor.BuildPipeline.BuildPlayer(new[] { path }, "Build/KSP.x86_64", target,
            UnityEditor.BuildOptions.None);
        if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
            throw new Exception("Graphics fixture build failed");
    }
}
#endif
