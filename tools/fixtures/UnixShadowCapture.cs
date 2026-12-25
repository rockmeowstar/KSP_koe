// SPDX-License-Identifier: MIT
// Isolated stock test fixture. The geometry trace is local input, not a distributable asset.
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.Rendering;
using Koe.Rendering;
using Debug = UnityEngine.Debug;

[KSPAddon(KSPAddon.Startup.Flight, true)]
public sealed class UnixShadowCapture : MonoBehaviour
{
    private sealed class Draw
    {
        internal Mesh mesh;
        internal Transform transform;
        internal int section;
        internal Material source;
    }

    private void LateUpdate()
    {
        if (!FlightGlobals.ready || FlightGlobals.ActiveVessel == null || FlightGlobals.ActiveVessel.packed) return;
        enabled = false;
        string output=Environment.GetEnvironmentVariable("KOE_OFFLINE_STAND_LOG");
        if (string.IsNullOrWhiteSpace(output)) return;
        try { Collect(FlightGlobals.ActiveVessel, output); }
        catch (Exception error) { Debug.LogException(error); }
    }

    // Controlled offscreen draw. No command is attached to a live camera or light.
    // This probe uses one cloned material and never changes a craft renderer.
    static void Play(Draw[] input, Matrix4x4[] transforms, Vector3 center, float radius)
    {
        var common = input[0].source;
        Debug.Log("KOE_SHADOW installed shader="+common.shader.name+" sourceEnabled="+common.enableInstancing+
            " originalStates="+input.Select(o=>o.source).Distinct().Count()+" passtotal="+common.passCount+
            " caster="+common.FindPass("ShadowCaster")+" instances="+SystemInfo.supportsInstancing+
            " unique="+input.Select(o=>o.mesh).Distinct().Count());
        if (input.Any(o=>o.section!=0 || o.mesh.subMeshCount!=1) || !SystemInfo.supportsInstancing)
        {
            Debug.Log("KOE_SHADOW no standalone instancing admission");
            return;
        }
        var originals = input.Select(o=>o.mesh).ToArray();
        var set = new UnityShadowInstances(originals);
        if (set.GroupCount==originals.Length)
        {
            Debug.Log("KOE_SHADOW each original mesh is unique, retaining serial calls");
            return;
        }
        var saved = RenderTexture.active;
        var target = RenderTexture.GetTemporary(384,384,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);
        var readback = new Texture2D(384,384,TextureFormat.RGBA32,false,true);
        var reference = new CommandBuffer();
        var combined = new CommandBuffer();
        Material mat = null;
        try
        {
            var view=Matrix4x4.Translate(new Vector3(0,0,-2*radius))*Matrix4x4.Rotate(Quaternion.Euler(41,29,13))*
                Matrix4x4.Translate(-center);
            var projection=Matrix4x4.Ortho(-radius,radius,-radius,radius,.01f,4*radius);
            foreach(var command in new[] {reference,combined})
            {
                command.SetRenderTarget(target);
                command.ClearRenderTarget(true,true,Color.magenta);
                command.SetViewProjectionMatrices(view,projection);
            }
            mat = new Material(common) { enableInstancing=true };
            int pass = mat.FindPass("ForwardBase");
            if (pass<0)pass=0;
            for (int i=0;i<input.Length;i++)
                reference.DrawMesh(originals[i],transforms[i],mat,0,pass);
            if (!set.TrySubmit(combined, mat, pass, transforms))
            {
                Debug.Log("KOE_SHADOW unsupported material, retain original");
                return;
            }
            var first=Pixels(reference,target,readback);
            var second=Pixels(combined,target,readback);
            int covered=0, mismatch=0;
            for (int i=0;i<first.Length;i++)
            {
                if (first[i].g!=0 || first[i].r<255 || first[i].b<255) ++covered;
                if (!first[i].Equals(second[i]))++mismatch;
            }
            Debug.Log("KOE_SHADOW player grouped="+set.GroupCount+" serial="+input.Length+
                " coverage="+covered+" mismatch="+mismatch+" command="+reference.sizeInBytes+"/"+combined.sizeInBytes);
        }
        finally
        {
            RenderTexture.active = saved;
            reference.Release();
            combined.Release();
            Destroy(mat);
            Destroy(readback);
            RenderTexture.ReleaseTemporary(target);
        }
    }

    static Color32[] Pixels(CommandBuffer command, RenderTexture output, Texture2D cpu)
    {
        Graphics.ExecuteCommandBuffer(command);
        RenderTexture.active=output;
        cpu.ReadPixels(new Rect(0,0,output.width,output.height),0,0,false);
        return cpu.GetPixels32();
    }

    static void Collect(Vessel vessel,string output)
    {
        // Within the controlled depth-only replay, our one shader defines
        // all pass state. A common source shader alone is not a live batching key. Only capture
        // ordinary readable triangle streams from this private stock craft.
        var groups = new Dictionary<Shader, List<Draw>>();
        int renderers=0, readable=0, total=0;
        foreach(var r in vessel.parts.Where(item=>item!=null)
            .SelectMany(item=>item.FindModelComponents<MeshRenderer>()).Distinct())
        {
            total++;
            if (!r.enabled || r.shadowCastingMode==ShadowCastingMode.Off) continue;
            renderers++;
            var filter=r.GetComponent<MeshFilter>();
            var mesh=filter ? filter.sharedMesh : null;
            if (!mesh || !mesh.isReadable || mesh.vertexCount>65535 ||
                !mesh.HasVertexAttribute(VertexAttribute.Normal)) continue;
            readable++;
            var materials=r.sharedMaterials;
            for (int i=0;i<Math.Min(mesh.subMeshCount,materials.Length);i++)
            {
                var material=materials[i];
                if (!material || !material.shader || material.renderQueue>2500 ||
                    mesh.GetTopology(i)!=MeshTopology.Triangles || mesh.GetIndexCount(i)==0) continue;
                List<Draw> bucket;
                if(!groups.TryGetValue(material.shader,out bucket)) groups.Add(material.shader,bucket=new List<Draw>());
                bucket.Add(new Draw {mesh=mesh, transform=r.transform,section=i, source=material});
            }
        }
        Debug.Log("KOE_SHADOW census models="+total+" cast="+renderers+" readable="+readable+
            " groups="+groups.Count+" max="+groups.Values.Select(items=>items.Count).DefaultIfEmpty(0).Max());
        var chosen=groups.Values.OrderByDescending(g=>g.Count).FirstOrDefault();
        if(chosen==null || chosen.Count<2) throw new InvalidOperationException("No compatible group");
        var frames=chosen.Take(UnityShadowBank.Capacity).ToArray();
        var root=vessel.transform.worldToLocalMatrix;
        var transforms=frames.Select(d => root*d.transform.localToWorldMatrix).ToArray();
        var bounds=new Bounds(transforms[0].MultiplyPoint3x4(frames[0].mesh.bounds.center),Vector3.zero);
        var vertices=new Vector3[frames.Length][];
        var indices=new ushort[frames.Length][];
        for (int j=0;j<frames.Length;j++)
        {
            var d=frames[j];
            var pos=d.mesh.vertices;
            var norm=d.mesh.normals;
            vertices[j]=new Vector3[pos.Length*2];
            for(int k=0;k<pos.Length;k++)
            {
                bounds.Encapsulate(transforms[j].MultiplyPoint3x4(pos[k]));
                vertices[j][2*k]=pos[k];
                vertices[j][2*k+1]=norm[k];
            }
            indices[j]=Array.ConvertAll(d.mesh.GetTriangles(d.section),i=>checked((ushort)i));
        }
        var radial=Mathf.Max(bounds.extents.magnitude,0.001f);
        Play(frames,transforms,bounds.center,radial);
        var toClip=Matrix4x4.Translate(new Vector3(0,0,0.5f))*Matrix4x4.Scale(new Vector3(.93f,.93f,.43f)/radial)*
            Matrix4x4.Rotate(Quaternion.Euler(38,29,17))*Matrix4x4.Translate(-bounds.center);
        for(int j=0;j<frames.Length;j++) transforms[j]=toClip*transforms[j];
        using(var writer = new BinaryWriter(File.Create(Path.Combine(output,"geometry.bin"))))
        {
            writer.Write(frames.Length);
            for(int j=0;j<frames.Length;j++)
            {
                writer.Write(vertices[j].Length);
                writer.Write(indices[j].Length);
                for(int n=0;n<16;n++) writer.Write(transforms[j][n]);
                foreach(var point in vertices[j]){writer.Write(point.x);writer.Write(point.y);writer.Write(point.z);}
                foreach(ushort index in indices[j])writer.Write(index);
            }
        }
        var timer=Stopwatch.StartNew();
        int v=vertices.Sum(z=>z.Length)/2;
        int iCount=indices.Sum(z=>z.Length);
        using(var batch=new UnityShadowBank(v,iCount))
        {
            for(int j=0;j<frames.Length;j++)
                if(!batch.Push(1,vertices[j],indices[j],transforms[j]))throw new InvalidOperationException("Full");
            int vb,ib;
            var mesh=batch.Seal(out vb,out ib);
            timer.Stop();
            if(mesh.isReadable || mesh.vertexCount!=v || mesh.GetIndexCount(0)!=iCount)throw new Exception("ABI mismatch");
            Debug.Log("KOE_SHADOW flight parts="+vessel.parts.Count+" renderers="+renderers+" groups="+groups.Count+
                " group="+chosen.Count+" draws="+frames.Length+" vertices="+v+" indices="+iCount+
                " vb="+vb+" ib="+ib+" seal-us="+timer.ElapsedTicks*1000000/Stopwatch.Frequency);
            Destroy(mesh);
        }
    }
}
