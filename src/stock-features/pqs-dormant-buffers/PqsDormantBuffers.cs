using System;
using UnityEngine;

public sealed class PqsDormantBuffers
{
    readonly Vector3[] vertices;
    readonly Vector3[] normals;
    readonly Vector3[] deferredVertices = new Vector3[0];
    readonly Vector3[] deferredNormals = new Vector3[0];

    public PqsDormantBuffers(Vector3[] vertices, Vector3[] normals)
    {
        this.vertices = (Vector3[])vertices.Clone();
        this.normals = (Vector3[])normals.Clone();
    }

    public int Defer(PQ quad)
    {
        int bytes = 0;
        if (Equal(quad.verts, vertices))
        {
            bytes += quad.verts.Length * 12;
            quad.verts = deferredVertices;
        }
        if (Equal(quad.vertNormals, normals))
        {
            bytes += quad.vertNormals.Length * 12;
            quad.vertNormals = deferredNormals;
        }
        return bytes;
    }

    public void Restore(PQ quad)
    {
        if (ReferenceEquals(quad.verts, deferredVertices)) quad.verts = (Vector3[])vertices.Clone();
        if (ReferenceEquals(quad.vertNormals, deferredNormals)) quad.vertNormals = (Vector3[])normals.Clone();
    }

    public static unsafe bool Equal(Vector3[] actual, Vector3[] expected)
    {
        if (actual == null || expected == null || actual.Length != expected.Length) return false;
        fixed (Vector3* a = actual, b = expected)
        {
            uint* lhs = (uint*)a, rhs = (uint*)b;
            for (int i = 0; i < actual.Length * 3; i++)
                if (lhs[i] != rhs[i]) return false;
        }
        return true;
    }
}
