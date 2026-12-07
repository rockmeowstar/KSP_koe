using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

// An integration describes only resources it replaces. Stock residency owns the
// lifecycle and is initialized independently of this registration.
public sealed class KoeTextureReplacement
{
    public readonly MethodInfo QuadBuilt;
    public readonly Func<PQS, PQSMod> TerrainOwner;
    public readonly Predicate<string> ReplacesScaledSlot;
    public readonly Func<HashSet<Material>> ProtectedMaterials;
    public readonly Func<string> GasRgba;
    public readonly Func<bool> InitialSpaceCenterReady;
    public readonly Func<string, int, int, int, int, long, int, GraphicsFormat, string, KoeTextureUpload> RequestGas;
    public readonly Action<CelestialBody> CueTerrain;
    internal static KoeTextureReplacement Current { get; private set; }

    public KoeTextureReplacement(MethodInfo quadBuilt, Func<PQS, PQSMod> terrainOwner,
        Predicate<string> replacesScaledSlot, Func<HashSet<Material>> protectedMaterials,
        Func<string> gasRgba, Func<bool> initialSpaceCenterReady,
        Func<string, int, int, int, int, long, int, GraphicsFormat, string, KoeTextureUpload> requestGas,
        Action<CelestialBody> cueTerrain)
    {
        if (quadBuilt == null)
            throw new ArgumentNullException("quadBuilt");
        QuadBuilt = quadBuilt;
        TerrainOwner = terrainOwner;
        ReplacesScaledSlot = replacesScaledSlot;
        ProtectedMaterials = protectedMaterials;
        GasRgba = gasRgba;
        InitialSpaceCenterReady = initialSpaceCenterReady;
        RequestGas = requestGas;
        CueTerrain = cueTerrain;
    }

    public void Register()
    {
        if (Current != null && !ReferenceEquals(Current, this))
            throw new InvalidOperationException("A stock texture replacement integration is already registered");
        Current = this;
    }
}

public sealed class KoeTextureUpload
{
    public readonly Func<bool> Complete;
    public readonly Func<Texture2D> GetTexture;
    public readonly GraphicsFormat Format;

    public KoeTextureUpload(Func<bool> complete, Func<Texture2D> getTexture, GraphicsFormat format)
    {
        Complete = complete;
        GetTexture = getTexture;
        Format = format;
    }
}
