// SPDX-License-Identifier: MIT
// Standalone Unity graphics diagnostic. Never place the scene script in GameData.
using System;
using System.IO;
using System.Collections;
using System.IO.Compression;
using UnityEngine;
using UnityEngine.Rendering;
using Koe.Rendering;

public sealed class RingPlayer : MonoBehaviour
{
    public Shader samplerProgram;

    private IEnumerator Start()
    {
        Application.runInBackground = true;
        var root = Environment.GetEnvironmentVariable("KOE_RING_FIXTURES");
        Debug.Log("KOE_RING renderer=" + SystemInfo.graphicsDeviceType + " driver=" + SystemInfo.graphicsDeviceName);
        if (String.IsNullOrEmpty(root) || samplerProgram == null || !samplerProgram.isSupported)
        {
            Debug.LogError("Missing ring fixture or shader");
            Application.Quit(3);
            yield break;
        }
        foreach (var id in new[] { "Dres_Ring", "Jool_Ring" })
        {
            var test = Check(Path.Combine(root, id + ".mips.gz"));
            try
            {
                while (true)
                {
                    bool more;
                    try { more = test.MoveNext(); }
                    catch (Exception error)
                    {
                        Debug.LogError(error);
                        Application.Quit(3);
                        yield break;
                    }
                    if (!more) break;
                    yield return test.Current;
                }
            }
            finally { ((IDisposable)test).Dispose(); }
        }
        Debug.Log("KOE_RING PASS");
        Application.Quit(0);
    }

    private IEnumerator Check(string file)
    {
        var material = new Material(samplerProgram);
        Texture2D source = null;
        var atlas = new RingTileAtlas(true, false);
        using (var reader = new BinaryReader(new GZipStream(File.OpenRead(file), CompressionMode.Decompress)))
        {
            int levels = reader.ReadInt32();
            if (levels < 1 || levels > 16) throw new InvalidDataException("Mip range");
            for (int mip = 0; mip < levels; ++mip)
            {
                int width = reader.ReadInt32();
                int height = reader.ReadInt32();
                if (mip == 0)
                {
                    source = new Texture2D(width, height, TextureFormat.RGBA32, true, true);
                    source.name = Path.GetFileName(file);
                    source.filterMode = FilterMode.Trilinear;
                    source.anisoLevel = 0;
                    source.wrapModeU = TextureWrapMode.Repeat;
                    source.wrapModeV = TextureWrapMode.Clamp;
                }
                var buffer = reader.ReadBytes(checked(width * height * 4));
                source.SetPixelData(buffer, mip);
                atlas.AddMip(width, height, buffer);
            }
            source.Apply(false, true);
        }
        int widthOut = 512, heightOut = 256;
        var output = RenderTexture.GetTemporary(widthOut, heightOut, 0, RenderTextureFormat.ARGB32,
            RenderTextureReadWrite.Linear);
        var readback = new Texture2D(widthOut, heightOut, TextureFormat.RGBA32, false, true);
        var previous = RenderTexture.active;
        try
        {
            var sibling = new Material(samplerProgram);
            using (var lease = new RingAtlasLease(source, atlas))
            {
                lease.Attach(material);
                lease.Attach(sibling);
                if (sibling.GetTexture("_KoeTileAtlas") != material.GetTexture("_KoeTileAtlas"))
                    throw new InvalidOperationException("Duplicate owner textures");
                sibling.SetTexture("_KoeTileAtlas", Texture2D.blackTexture);
                var a = material.GetTexture("_KoeTileAtlas") as Texture2D;
                var b = material.GetTexture("_KoeTilePages") as Texture2D;
                if (a == null || b == null || a.isReadable || b.isReadable)
                    throw new InvalidOperationException("Missing or CPU-readable GPU pages");
                var scales = new[] { 0.027f, 0.129f, 0.88f, 1.3f };
                var originals = new Color32[scales.Length][];
                for (int n = 0; n < scales.Length; ++n)
                {
                    material.SetFloat("_Scale", scales[n]);
                    Graphics.Blit(source, output, material, 0);
                    RenderTexture.active = output;
                    readback.ReadPixels(new Rect(0, 0, widthOut, heightOut), 0, 0, false);
                    originals[n] = readback.GetPixels32();
                }
                var name = source.name;
                int slot = Shader.PropertyToID("_MainTex");
                material.SetTexture(slot, source);
                sibling.SetTexture(slot, source);
                // A late, unrelated owner or a superseded atlas must veto the
                // transfer before the first property is changed.
                if (lease.DetachSource(source, slot, samplerProgram) || material.GetTexture(slot) != source ||
                    sibling.GetTexture(slot) != source) throw new InvalidOperationException("Stale binding accepted");
                lease.Attach(sibling);
                var external = new Material(samplerProgram);
                external.SetTexture(slot, source);
                if (lease.DetachSource(source, slot, samplerProgram)) throw new InvalidOperationException("Foreign owner accepted");
                external.SetTexture(slot, null);
                Destroy(external);
                if (!lease.DetachSource(source, slot, samplerProgram) || material.GetTexture(slot) == source ||
                    sibling.GetTexture(slot) == source) throw new InvalidOperationException("Incomplete transfer");
                sibling.SetTexture("_KoeTileAtlas", Texture2D.blackTexture);
                var allBytes = Texture.currentTextureMemory;
                Destroy(source);
                yield return null;
                if (source != null) throw new InvalidOperationException("Standalone ring source still alive");
                var retained = Texture.currentTextureMemory;
                Debug.Log("KOE_RING " + name + " before-release=" + allBytes + " after-release=" + retained);
                for (int n = 0; n < scales.Length; ++n)
                {
                    var scale = scales[n];
                    material.SetFloat("_Scale", scale);
                    var left = originals[n];
                    int total = 0, bad = 0, worst = 0;
                    foreach (var component in left)
                        if (!component.Equals(left[0])) total++;
                    // The compact pass must not rely on a hidden source texture.
                    Graphics.Blit(Texture2D.whiteTexture, output, material, 1);
                    RenderTexture.active = output;
                    readback.ReadPixels(new Rect(0,0,widthOut,heightOut), 0, 0, false);
                    var right = readback.GetPixels32();
                    for (int i = 0; i < right.Length; ++i)
                        for (int k = 0; k < 4; ++k)
                        {
                            var delta = Math.Abs((int)left[i][k] - right[i][k]);
                            if (delta > worst) worst = delta;
                            if (delta > 1) bad++;
                        }
                    Debug.Log("KOE_RING " + name + " scale=" + scale + " baseline=" + lease.SourceBytes +
                        " atlas=" + lease.AtlasBytes + " nonuniform=" + total + " max-delta=" + worst + " outside=" + bad);
                    if (total == 0 || bad > 0) throw new InvalidOperationException("Ring reference mismatch");
                }
            }
            if (sibling.GetTexture("_KoeTileAtlas") != Texture2D.blackTexture)
                throw new InvalidOperationException("Replacement owner was overwritten");
            Destroy(sibling);
            if (material.GetTexture("_KoeTileAtlas") != null || material.GetTexture("_KoeTilePages") != null)
                throw new InvalidOperationException("Leaked ring owner");
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(output);
            Destroy(readback);
            Destroy(material);
            if (source != null) Destroy(source);
        }
    }
}

#if UNITY_EDITOR
public static class BuildRingPlayer
{
    public static void Build()
    {
        var asset = UnityEditor.AssetDatabase.LoadAssetAtPath<Shader>("Assets/RingReadback.shader");
        var variant = UnityEditor.ShaderUtil.GetShaderData(asset).GetSubshader(0).GetPass(1);
        foreach (var stage in new[] { UnityEditor.Rendering.ShaderType.Vertex, UnityEditor.Rendering.ShaderType.Fragment })
        {
            var result = variant.CompileVariant(stage, Array.Empty<string>(), UnityEditor.Rendering.ShaderCompilerPlatform.Metal,
                UnityEditor.BuildTarget.StandaloneOSX);
            if (!result.Success || result.ShaderData.Length == 0)
                throw new InvalidOperationException("Metal ring build failed " + stage + ": " +
                    string.Join("\n", Array.ConvertAll(result.Messages, m => m.message)));
            Debug.Log("KOE_RING Metal " + stage + " bytes=" + result.ShaderData.Length);
        }
        var scene = UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene);
        var go = new GameObject("Rings");
        var player = go.AddComponent<RingPlayer>();
        player.samplerProgram = UnityEditor.AssetDatabase.LoadAssetAtPath<Shader>("Assets/RingReadback.shader");
        if (player.samplerProgram == null || UnityEditor.ShaderUtil.ShaderHasError(player.samplerProgram))
            throw new InvalidOperationException("Missing shader");
        string name = "Assets/Rings.unity";
        if (!UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene, name)) throw new IOException(name);
        var target = UnityEditor.BuildTarget.StandaloneLinux64;
        UnityEditor.PlayerSettings.SetUseDefaultGraphicsAPIs(target, false);
        UnityEditor.PlayerSettings.SetGraphicsAPIs(target, new[] { GraphicsDeviceType.OpenGLCore, GraphicsDeviceType.Vulkan });
        if (UnityEditor.BuildPipeline.BuildPlayer(new[] { name }, "Build/KSP.x86_64", target,
            UnityEditor.BuildOptions.None).summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
            throw new Exception("Failed to build the ring player.");
    }
}
#endif
