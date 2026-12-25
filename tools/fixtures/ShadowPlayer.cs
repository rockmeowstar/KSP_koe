// SPDX-License-Identifier: MIT
// Standalone experiment for the Unity player. Never install this probe into GameData.
using System;
using System.IO;
using System.Linq;
using System.Collections;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.Rendering;
using Koe.Rendering;
using Debug = UnityEngine.Debug;

public sealed class ShadowPlayer : MonoBehaviour
{
    public Shader program;
    static readonly Vector3[] positions = {
        new Vector3(-1,-1,0), new Vector3(-1,1,0), new Vector3(1,1,0), new Vector3(1,-1,0)
    };
    static readonly Vector3[] normals = {
        Vector3.forward, Vector3.right, Vector3.back, Vector3.up
    };
    static readonly ushort[] faces = { 0,1,2, 0,2,3 };

    private IEnumerator Start()
    {
        Application.runInBackground = true;
        yield return null;
        try
        {
            Debug.Log("KOE_SHADOW api=" + SystemInfo.graphicsDeviceType + " driver=" + SystemInfo.graphicsDeviceName);
            if (program == null || !program.isSupported) throw new Exception("Unsupported player shader");
            using (var queue = new UnityShadowBank(4 * 24, 6 * 24))
            {
                Check(queue, 1, false);
                Check(queue, 7, true);
                Check(queue, 24, false);
                Check(queue, 24, true);
            }
            string directory = Environment.GetEnvironmentVariable("KOE_SHADOW_FIXTURES");
            if (!string.IsNullOrEmpty(directory)) ReplayGeometry(Path.Combine(directory,"geometry.bin"));
            Debug.Log("KOE_SHADOW PASS");
            Application.Quit(0);
        }
        catch (Exception e) { Debug.LogException(e); Application.Quit(3); }
    }

    private void Check(UnityShadowBank queue, int count, bool overlap)
    {
        const int side = 384;
        var reference = new Mesh {vertices = positions, normals = normals, triangles = new int[] {0,1,2,0,2,3}};
        var target = RenderTexture.GetTemporary(side, side, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
        var original = RenderTexture.active;
        var readback = new Texture2D(side, side, TextureFormat.RGBA32, false, true);
        var material = new Material(program);
        Mesh packet = null;
        var serial = new CommandBuffer();
        var grouped = new CommandBuffer();
        try
        {
            foreach (var cb in new[] { serial, grouped })
            {
                cb.SetRenderTarget(target);
                cb.ClearRenderTarget(true, true, Color.clear);
            }
            queue.Clear();
            var geometry = new Vector3[8];
            for (int i=0;i<4;i++)
            {
                geometry[2*i] = positions[i];
                geometry[2*i+1] = normals[i];
            }
            var all = new Matrix4x4[count];
            var bank = new Matrix4x4[UnityShadowBank.Capacity];
            var one = new MaterialPropertyBlock();
            for (int i=0; i<count; ++i)
            {
                var from = new Vector3((i%6-2.5f)*0.311f, (i/6-1.5f)*0.472f, (i+2)/29f);
                var m = Matrix4x4.TRS(from, Quaternion.Euler(0,0,7*i),
                    new Vector3(overlap ? 0.193f : 0.119f,overlap ? 0.263f : 0.174f,0.04f));
                all[i]=bank[0]=m;
                one.SetMatrixArray("ClipFromObject", bank);
                serial.DrawMesh(reference, Matrix4x4.identity, material, 0, 0, one);
                if (i==1 && queue.Push(24, geometry, faces, m)) throw new Exception("State boundary missed");
                if (!queue.Push(23,geometry,faces,m)) throw new Exception("Record missing");
            }
            if (count==24 && queue.Push(23,geometry,faces,Matrix4x4.identity))
                throw new Exception("Capacity boundary missed");
            int vBytes,iBytes;
            packet = queue.Seal(out vBytes,out iBytes);
            if (packet.vertexCount!=4*count || vBytes!=112*count || iBytes!=24*count || packet.isReadable)
                throw new Exception("Geometry storage mismatch");
            queue.Submit(grouped,material,1);
            bool sealedGuard = false;
            try { queue.Push(1,geometry,faces,Matrix4x4.identity); }
            catch (InvalidOperationException) { sealedGuard = true; }
            if (!sealedGuard) throw new Exception("Sealed queue accepted mutation");
            var baseline = Pixels(serial,target,readback);
            var merged = Pixels(grouped,target,readback);
            int hits=0, mismatch=0;
            for (int n=0;n<baseline.Length;n++)
            {
                if (baseline[n].a!=0) hits++;
                if (!baseline[n].Equals(merged[n])) mismatch++;
            }
            Debug.Log("KOE_SHADOW originals=" + count + " overlap=" + overlap + " covered=" + hits +
                " diff=" + mismatch + " packed=" + (vBytes+iBytes) + " CB=" + serial.sizeInBytes + "/" + grouped.sizeInBytes);
            if (hits < 400*count || mismatch!=0) throw new InvalidOperationException("Shadow parity");
            if (count == 1)
            {
                serial.Clear();
                grouped.Clear();
                serial.SetRenderTarget(target);
                grouped.SetRenderTarget(target);
                serial.ClearRenderTarget(true,true,Color.clear);
                grouped.ClearRenderTarget(true,true,Color.clear);
                var moved = bank[0];
                moved.m03 += 0.32f;
                bank[0] = moved;
                one.SetMatrixArray("ClipFromObject",bank);
                serial.DrawMesh(reference,Matrix4x4.identity,material,0,0,one);
                queue.Submit(grouped,material,1,new[] {moved});
                var movedFrame = Pixels(serial,target,readback);
                if (baseline.SequenceEqual(movedFrame) || !movedFrame.SequenceEqual(Pixels(grouped,target,readback)))
                    throw new InvalidOperationException("Matrix refresh mismatch");
                Debug.Log("KOE_SHADOW transform change PASS");
            }
            if (count == 24 && overlap)
            {
                // Separate submitted CPU work from synchronous readback and from packet construction.
                var l=new double[9];
                var r=new double[9];
                for (int p=0;p<9;p++)
                {
                    if ((p&1)==0) { l[p]=Submit(serial); r[p]=Submit(grouped); }
                    else { r[p]=Submit(grouped); l[p]=Submit(serial); }
                }
                Array.Sort(l);
                Array.Sort(r);
                Debug.Log("KOE_SHADOW 64 submissions original-ms="+l[4]+" bank-ms="+r[4]);
            }
        }
        finally
        {
            RenderTexture.active=original;
            serial.Release();
            grouped.Release();
            RenderTexture.ReleaseTemporary(target);
            if (packet) Destroy(packet);
            Destroy(reference);
            Destroy(material);
            Destroy(readback);
        }
    }

    private void ReplayGeometry(string file)
    {
        const int side = 512;
        int count;
        Matrix4x4[] transformBank;
        Vector3[][] raw;
        ushort[][] indices;
        using (var input = new BinaryReader(File.OpenRead(file)))
        {
            count = input.ReadInt32();
            if (count < 2 || count > UnityShadowBank.Capacity || input.BaseStream.Length > 64*1024*1024)
                throw new InvalidDataException("Local snapshot limits");
            transformBank = new Matrix4x4[count];
            raw = new Vector3[count][];
            indices = new ushort[count][];
            for (int i = 0; i < count; ++i)
            {
                int vect = input.ReadInt32(), length = input.ReadInt32();
                if (vect < 6 || vect > 131070 || vect % 2 != 0 || length < 3 || length > 1048576 || length % 3 != 0)
                    throw new InvalidDataException("Geometry dimensions");
                for (int n = 0; n < 16; ++n) transformBank[i][n] = input.ReadSingle();
                raw[i] = new Vector3[vect];
                indices[i] = new ushort[length];
                for (int n = 0; n < vect; ++n)
                    raw[i][n] = new Vector3(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
                for (int n = 0; n < length; ++n)
                {
                    ushort id = input.ReadUInt16();
                    if (id >= vect / 2) throw new InvalidDataException("Submesh index");
                    indices[i][n] = id;
                }
            }
            if (input.BaseStream.Position != input.BaseStream.Length) throw new InvalidDataException("Trailing geometry");
        }

        var target = RenderTexture.GetTemporary(side,side,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);
        var previous = RenderTexture.active;
        var cpu = new Texture2D(side,side,TextureFormat.RGBA32,false,true);
        var mat = new Material(program);
        var draws = new Mesh[count];
        var serial = new CommandBuffer();
        var grouped = new CommandBuffer();
        Mesh uploaded = null;
        try
        {
            var slots = new Matrix4x4[UnityShadowBank.Capacity];
            var block = new MaterialPropertyBlock();
            serial.SetRenderTarget(target);
            serial.ClearRenderTarget(true,true,Color.clear);
            grouped.SetRenderTarget(target);
            grouped.ClearRenderTarget(true,true,Color.clear);
            for (int i=0; i<count; ++i)
            {
                var positions = new Vector3[raw[i].Length/2];
                var normals = new Vector3[positions.Length];
                for(int k=0;k<positions.Length;++k)
                {
                    positions[k] = raw[i][k*2];
                    normals[k] = raw[i][k*2+1];
                }
                int shared=-1;
                for (int j=0; j<i; ++j)
                    if (raw[j].SequenceEqual(raw[i]) && indices[i].SequenceEqual(indices[j])) { shared=j; break; }
                var m = draws[i] = shared >= 0 ? draws[shared] : new Mesh { vertices=positions,normals=normals,triangles=Array.ConvertAll(indices[i], n=>(int)n) };
                slots[0] = transformBank[i];
                block.SetMatrixArray("ClipFromObject",slots);
                serial.DrawMesh(m,Matrix4x4.identity,mat,0,0,block);
            }
            int vb, ib;
            using (var queue = new UnityShadowBank(raw.Sum(b=>b.Length)/2,indices.Sum(b=>b.Length)))
            {
                for(int i=0;i<count;++i)
                    if (!queue.Push(1,raw[i],indices[i],transformBank[i])) throw new InvalidOperationException("Partial geometry");
                uploaded = queue.Seal(out vb,out ib);
                queue.Submit(grouped,mat,1);
            }
            var expected=Pixels(serial,target,cpu);
            var actual=Pixels(grouped,target,cpu);
            int countHit=0, bad=0;
            for(int i=0;i<expected.Length;i++)
            {
                if(expected[i].a>0) ++countHit;
                if(!expected[i].Equals(actual[i])) ++bad;
            }
            if (countHit<500 || bad>0) throw new InvalidDataException("Flight geometry failed: coverage="+countHit+" diff="+bad);
            ReplayInstances(raw,indices,transformBank,draws,target,cpu,mat,expected,serial,grouped);
            var original=new double[9];
            var banked=new double[9];
            for(int i=0;i<original.Length;i++)
            {
                if((i&1)==0){original[i]=Submit(serial);banked[i]=Submit(grouped);}
                else {banked[i]=Submit(grouped);original[i]=Submit(serial);}
            }
            Array.Sort(original);
            Array.Sort(banked);
            Debug.Log("KOE_SHADOW capture draws="+count+" coverage="+countHit+" diff="+bad+" vertex="+vb+" indices="+ib+
                " commands="+serial.sizeInBytes+"/"+grouped.sizeInBytes+" ms64="+original[4]+"/"+banked[4]);
        }
        finally
        {
            RenderTexture.active = previous;
            serial.Release();
            grouped.Release();
            if(uploaded) Destroy(uploaded);
            foreach(var mesh in draws.Distinct()) if(mesh) Destroy(mesh);
            Destroy(cpu);
            Destroy(mat);
            RenderTexture.ReleaseTemporary(target);
        }
    }

    private static void ReplayInstances(Vector3[][] raw, ushort[][] faces, Matrix4x4[] transforms, Mesh[] source,
        RenderTexture target, Texture2D cpu, Material pass, Color32[] expected, CommandBuffer baseline, CommandBuffer bank)
    {
        int uniqueBytes = 0;
        var used = new System.Collections.Generic.HashSet<Mesh>();
        for (int n=0; n<source.Length; ++n)
            if (used.Add(source[n])) uniqueBytes += 12*raw[n].Length + 2*faces[n].Length;
        var instances = new UnityShadowInstances(source);
        var shader = new Material(pass);
        var buffer = new CommandBuffer();
        try
        {
            shader.enableInstancing = false;
            if (instances.TrySubmit(buffer,shader,2,transforms))
                throw new Exception("Non-instanced material passed admission");
            shader.enableInstancing = true;
            buffer.SetRenderTarget(target);
            buffer.ClearRenderTarget(true,true,Color.clear);
            if (!instances.TrySubmit(buffer,shader,2,transforms))
                throw new Exception("Owned instancing unavailable on player");
            var reply=Pixels(buffer,target,cpu);
            int bad=expected.Zip(reply,(x,y)=>x.Equals(y)?0:1).Sum();
            Debug.Log("KOE_SHADOW instances="+source.Length+" groups="+instances.GroupCount+" unique="+uniqueBytes+
                " commands="+buffer.sizeInBytes+" mismatch="+bad);
            if (bad != 0) throw new InvalidOperationException("Instanced depth mismatch");
            var stream = new[] {baseline,bank,buffer};
            var elapsed = new[] {new double[9],new double[9],new double[9]};
            for (int round=-3;round<9;++round)
            for (int step=0;step<3;++step)
            {
                int choice=(round+step+3)%3;
                var cb=stream[choice];
                var timer=Stopwatch.StartNew();
                for (int i=0;i<8;++i) Graphics.ExecuteCommandBuffer(cb);
                RenderTexture.active=target;
                cpu.ReadPixels(new Rect(0,0,1,1),0,0,false);
                timer.Stop();
                if(round>=0) elapsed[choice][round]=timer.Elapsed.TotalMilliseconds;
            }
            foreach(var list in elapsed) Array.Sort(list);
            Debug.Log("KOE_SHADOW sync eight passes ms="+elapsed[0][4]+"/"+elapsed[1][4]+"/"+elapsed[2][4]);
        }
        finally
        {
            buffer.Release();
            Destroy(shader);
        }
    }

    static double Submit(CommandBuffer buffer)
    {
        var timer = Stopwatch.StartNew();
        for(int i=0;i<64;++i) Graphics.ExecuteCommandBuffer(buffer);
        return timer.Elapsed.TotalMilliseconds;
    }

    static Color32[] Pixels(CommandBuffer cb,RenderTexture output,Texture2D cpu)
    {
        Graphics.ExecuteCommandBuffer(cb);
        RenderTexture.active=output;
        cpu.ReadPixels(new Rect(0,0,output.width,output.height),0,0,false);
        return cpu.GetPixels32();
    }
}

#if UNITY_EDITOR
public static class BuildShadowPlayer
{
    public static void Build()
    {
        var shader = UnityEditor.AssetDatabase.LoadAssetAtPath<Shader>("Assets/ShadowBankProof.shader");
        // Without the owned instancing variant Unity silently renders the fallback transform.
        var policy = Path.Combine(Directory.GetParent(Application.dataPath).FullName,"ProjectSettings","GraphicsSettings.asset");
        if (!File.ReadAllText(policy).Contains("m_InstancingStripping: 2"))
            throw new InvalidOperationException("This isolated fixture requires GPU Instancing Variants = Keep All");
        if (shader == null || UnityEditor.ShaderUtil.ShaderHasError(shader))
            throw new InvalidOperationException("Missing shader");
        for (int pass=0;pass<3;pass++)
        foreach (var stage in new[] { UnityEditor.Rendering.ShaderType.Vertex, UnityEditor.Rendering.ShaderType.Fragment })
        {
            var variant = UnityEditor.ShaderUtil.GetShaderData(shader).GetSubshader(0).GetPass(pass);
            var result = variant.CompileVariant(stage, pass==2?new[] { "INSTANCING_ON" }:Array.Empty<string>(), UnityEditor.Rendering.ShaderCompilerPlatform.Metal,
                UnityEditor.BuildTarget.StandaloneOSX);
            if (!result.Success || result.ShaderData.Length == 0)
                throw new InvalidOperationException("Metal shadow shader rejected: " +
                    string.Join("\n",Array.ConvertAll(result.Messages, x=>x.message)));
            Debug.Log("KOE_SHADOW Metal variant="+pass+" stage="+stage+" size="+result.ShaderData.Length);
        }
        var scene=UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene);
        var actor = new GameObject("Shadow fixture").AddComponent<ShadowPlayer>();
        actor.program = shader;
        const string sceneName = "Assets/ShadowTest.unity";
        if (!UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene, sceneName)) throw new IOException(sceneName);
        var target = UnityEditor.BuildTarget.StandaloneLinux64;
        UnityEditor.PlayerSettings.SetUseDefaultGraphicsAPIs(target,false);
        UnityEditor.PlayerSettings.SetGraphicsAPIs(target,new[] {GraphicsDeviceType.OpenGLCore, GraphicsDeviceType.Vulkan});
        if (UnityEditor.BuildPipeline.BuildPlayer(new[] { sceneName }, "ShadowBuild/KSP.x86_64", target,
            UnityEditor.BuildOptions.None).summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
            throw new InvalidOperationException("Shadow stand build failed");
    }
}
#endif
