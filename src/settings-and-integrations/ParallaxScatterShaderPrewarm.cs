using System;
using System.Diagnostics;
using HarmonyLib;
using Parallax;
using UnityEngine;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

internal sealed class ParallaxScatterShaderPrewarm
{
    static ParallaxScatterShaderPrewarm current;
    string bodyName;
    Scatter[] scatters;
    ComputeShader[] staged;
    readonly Func<CBAttributeMapSO, byte[]> readBiomeIndices;
    CBAttributeMapSO stagedBiomeSource;
    byte[] stagedBiomeBytes;
    Texture2D stagedBiome;
    bool attemptedBiome;
    int next, consumed;
    double maxMs;
    float lostCueAt = -1;

    internal ParallaxScatterShaderPrewarm(Harmony harmony)
    {
        var target = AccessTools.DeclaredMethod(typeof(Scatter), "InitShader");
        if (target == null)
            throw new MissingMethodException(typeof(Scatter).FullName, "InitShader");
        harmony.Patch(target, prefix: new HarmonyMethod(typeof(ParallaxScatterShaderPrewarm), "Take"));
        if (ParallaxSettings.Get("SOE_PARALLAX_SCATTER_BIOME_PREWARM") == "1")
        {
            var reader = AccessTools.DeclaredMethod(typeof(ScatterManager), "GetBiomeIndices");
            var update = AccessTools.DeclaredMethod(typeof(ScatterManager), "UpdateBiomeIndexMap");
            if (reader != null && update != null)
            {
                readBiomeIndices = (Func<CBAttributeMapSO, byte[]>)Delegate.CreateDelegate(
                    typeof(Func<CBAttributeMapSO, byte[]>), reader);
                harmony.Patch(update, prefix: new HarmonyMethod(typeof(ParallaxScatterShaderPrewarm), "TakeBiome"));
            }
        }
        current = this;
    }

    internal void Cue(CelestialBody destination)
    {
        string name = destination == null ? null : destination.bodyName;
        if (name == null && staged != null)
        {
            // The old orbit patch disappears before Parallax receives the
            // corresponding SOI change. Keep prepared shaders through that gap.
            if (lostCueAt < 0)
                lostCueAt = Time.realtimeSinceStartup;
            return;
        }
        if (bodyName == name)
        {
            lostCueAt = -1;
            return;
        }
        Clear();
        ParallaxScatterBody definition;
        if (name == null || !ConfigLoader.parallaxScatterBodies.TryGetValue(name, out definition) ||
            definition.fastScatters.Length == 0)
            return;
        bodyName = name;
        scatters = definition.fastScatters;
        staged = new ComputeShader[scatters.Length];
        if (readBiomeIndices != null)
            stagedBiomeSource = destination.BiomeMap;
    }

    internal void WarmOne()
    {
        if (lostCueAt >= 0)
        {
            if (Time.realtimeSinceStartup - lostCueAt >= .5f)
                Clear();
            return;
        }
        if (staged == null || next >= staged.Length)
            return;
        if (!attemptedBiome && readBiomeIndices != null && stagedBiomeSource != null)
        {
            attemptedBiome = true;
            WarmBiome();
            return;
        }
        ComputeShader source;
        if (!AssetBundleLoader.parallaxComputeShaders.TryGetValue("TerrainScatters", out source) || source == null)
        {
            Clear();
            return;
        }
        long started = Stopwatch.GetTimestamp();
        try
        {
            staged[next] = Object.Instantiate(source);
            next++;
            maxMs = Math.Max(maxMs, (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency);
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[SOE Scatter Shader Prewarm] " + exception.GetBaseException().Message);
            Clear();
        }
    }

    void WarmBiome()
    {
        long started = Stopwatch.GetTimestamp();
        try
        {
            int width = stagedBiomeSource.Width, height = stagedBiomeSource.Height;
            stagedBiomeBytes = readBiomeIndices(stagedBiomeSource);
            if (stagedBiomeBytes == null || (long)width * height != stagedBiomeBytes.Length)
                return;
            stagedBiome = new Texture2D(width, height, TextureFormat.R8, false, true);
            stagedBiome.filterMode = FilterMode.Point;
            stagedBiome.wrapMode = TextureWrapMode.Clamp;
            stagedBiome.LoadRawTextureData(stagedBiomeBytes);
            stagedBiome.Apply(false, false);
            double ms = (Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency;
            Debug.Log("[SOE Scatter Biome Prewarm] " + bodyName + " preparedMs=" + ms.ToString("F2"));
        }
        catch (Exception exception)
        {
            Object.Destroy(stagedBiome);
            stagedBiome = null;
            stagedBiomeBytes = null;
            Debug.LogWarning("[SOE Scatter Biome Prewarm] " + exception.GetBaseException().Message);
        }
    }

    static bool Take(Scatter __instance)
    {
        var owner = current;
        if (owner == null || owner.staged == null)
            return true;
        int index = Array.IndexOf(owner.scatters, __instance, 0, owner.next);
        if (index < 0 || owner.staged[index] == null)
            return true;
        __instance.shader = owner.staged[index];
        owner.staged[index] = null;
        owner.consumed++;
        return false;
    }

    static bool TakeBiome(CBAttributeMapSO __0)
    {
        var owner = current;
        if (owner == null || __0 == null || owner.stagedBiome == null || owner.stagedBiomeSource != __0 ||
            owner.stagedBiome.width != __0.Width || owner.stagedBiome.height != __0.Height ||
            !ReferenceEquals(owner.stagedBiomeBytes, owner.readBiomeIndices(__0)))
            return true;
        Object.Destroy(ScatterManager.biomeIndexMap);
        ScatterManager.biomeIndexMap = owner.stagedBiome;
        owner.stagedBiome = null;
        Debug.Log("[SOE Scatter Biome Prewarm] " + owner.bodyName + " used");
        return false;
    }

    internal static void Finish(string loadedBody)
    {
        if (current != null && current.bodyName == loadedBody)
            current.Clear();
    }

    internal void Clear()
    {
        if (staged == null)
            return;
        for (int i = 0; i < next; i++)
            if (staged[i] != null)
                Object.Destroy(staged[i]);
        Debug.Log("[SOE Scatter Shader Prewarm] body=" + bodyName + " staged=" + next +
                  " consumed=" + consumed + " peakMs=" + maxMs.ToString("F3"));
        staged = null;
        scatters = null;
        bodyName = null;
        next = consumed = 0;
        maxMs = 0;
        lostCueAt = -1;
        Object.Destroy(stagedBiome);
        stagedBiome = null;
        stagedBiomeSource = null;
        stagedBiomeBytes = null;
        attemptedBiome = false;
    }

    internal void Dispose()
    {
        Clear();
        if (current == this)
            current = null;
    }
}
