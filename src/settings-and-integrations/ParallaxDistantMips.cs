using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection.Emit;
using System.Threading.Tasks;
using HarmonyLib;
using Parallax;
using Parallax.Scaled_System;
using UnityEngine;
using Debug = UnityEngine.Debug;

internal sealed class ParallaxDistantMips
{
    const string Log = "[SOE Distant Mips] ";
    const float FullDetailDiameter = 160;
    const float ReturnToDistantDiameter = 128;
    const float ReturnToDistantDelay = 2;
    const int WarmBatchSize = 8;
    const double UploadBudgetMs = 2;
    static ParallaxDistantMips current;
    readonly Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<ParallaxScaledBody> bound = new HashSet<ParallaxScaledBody>();
    readonly HashSet<ParallaxScaledBody> unsupported = new HashSet<ParallaxScaledBody>();
    readonly bool replaceDistantFullDetail = ParallaxSettings.Get("SOE_PARALLAX_DOWNGRADE_DISTANT") == "1";
    readonly bool deferActiveDetail = ParallaxSettings.Get("SOE_PARALLAX_ACTIVE_DISTANT") == "1";
    readonly Dictionary<ParallaxScaledBody, float> belowDetailSince = new Dictionary<ParallaxScaledBody, float>();
    readonly MonoBehaviour host;
    Coroutine warming;
    bool ready;
    int lastDowngradeFrame = -1;
    CelestialBody deferredTerrain;

    internal ParallaxDistantMips(MonoBehaviour host, Harmony harmony, string directory)
    {
        this.host = host;
        var index = Path.Combine(directory, "distant-mips.tsv");
        var pack = Path.Combine(directory, "distant-mips.bin");
        if (!File.Exists(index))
            throw new FileNotFoundException("Distant mip index is missing", index);
#if !SOE_PARALLAX_RELEASE
        if (!File.Exists(pack))
            throw new FileNotFoundException("Distant mip pack is incomplete", directory);
#endif
        var update = AccessTools.DeclaredMethod(typeof(ScaledOnDemandComponent), "UpdateVisibility");
        var shadows = AccessTools.DeclaredMethod(typeof(RaymarchedShadowsRenderer), "RenderShadows");
        if (update == null || shadows == null)
            throw new MissingMethodException("Parallax distant binding entry point");
        harmony.Patch(update, prefix: new HarmonyMethod(typeof(ParallaxDistantMips), "BeforeVisibility"));
        harmony.Patch(shadows, transpiler: new HarmonyMethod(typeof(ParallaxDistantMips), "KeepDistantShadows"));
        if (deferActiveDetail)
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Parallax.EventHandler), "RequestLoad"),
                          prefix: new HarmonyMethod(typeof(ParallaxDistantMips), "BeforeTerrainRequest"));
        current = this;
        warming = host.StartCoroutine(Warm(index, pack));
    }

    internal void SceneSwitch()
    {
        bound.Clear();
        unsupported.Clear();
        belowDetailSince.Clear();
        deferredTerrain = null;
    }

    internal void Dispose()
    {
        current = null;
        if (warming != null)
            host.StopCoroutine(warming);
        foreach (var texture in textures.Values)
            UnityEngine.Object.Destroy(texture);
        textures.Clear();
    }

    IEnumerator Warm(string index, string pack)
    {
        var read = Task.Run(() => File.ReadAllLines(index).Select(line => new MipEntry(line)).ToArray());
        while (!read.IsCompleted)
            yield return null;
        if (read.IsFaulted)
        {
            Debug.LogException(read.Exception);
            yield break;
        }
        long bytes = 0;
        double peakMs = 0;
        var total = Stopwatch.StartNew();
        var upload = new Stopwatch();
        var entries = read.Result;
        bool requireExactFormat = Application.platform != RuntimePlatform.WindowsPlayer;
        for (int start = 0; start < entries.Length; start += WarmBatchSize)
        {
            int first = start;
            int count = Math.Min(WarmBatchSize, entries.Length - first);
            var payload = Task.Run(() => ReadBatch(pack, entries, first, count));
            while (!payload.IsCompleted)
                yield return null;
            if (payload.IsFaulted)
            {
                Debug.LogException(payload.Exception);
                yield break;
            }
            upload.Restart();
            for (int i = 0; i < count; i++)
            {
                var entry = entries[first + i];
                if (payload.Result[i] == null) continue;
                var texture = entry.Create(payload.Result[i], requireExactFormat);
                if (texture != null)
                {
                    textures.Add(entry.Path, texture);
                    bytes += entry.Length;
                }
                payload.Result[i] = null;
                if (upload.Elapsed.TotalMilliseconds >= UploadBudgetMs && i + 1 < count)
                {
                    peakMs = Math.Max(peakMs, upload.Elapsed.TotalMilliseconds);
                    yield return null;
                    upload.Restart();
                }
            }
            peakMs = Math.Max(peakMs, upload.Elapsed.TotalMilliseconds);
            yield return null;
        }
        ready = textures.Count != 0;
        warming = null;
        Debug.Log(Log + "ready textures=" + textures.Count + " bytes=" + bytes +
                  " warmMs=" + total.Elapsed.TotalMilliseconds.ToString("F1") +
                  " peakUploadMs=" + peakMs.ToString("F2"));
    }

    static byte[][] ReadBatch(string pack, MipEntry[] entries, int start, int count)
    {
#if SOE_PARALLAX_RELEASE
        var payload = SoeParallaxRelease.ReadMips(start, count);
        for (int i = 0; i < count; i++)
        {
            if (payload[i] == null) continue;
            try { entries[start + i].Verify(payload[i]); }
            catch (InvalidDataException error)
            {
                payload[i] = null;
                Debug.LogWarning(Log + error.Message + "; keeping the original texture");
            }
        }
        return payload;
#else
        var payload = new byte[count][];
        using (var stream = File.OpenRead(pack))
            for (int i = 0; i < count; i++)
                payload[i] = entries[start + i].Read(stream);
        return payload;
#endif
    }

    static bool BeforeVisibility(ScaledOnDemandComponent __instance)
    {
        return current == null || current.UseStock(__instance);
    }

    static bool BeforeTerrainRequest(string __0, string __1)
    {
        var instance = current;
        var body = FlightGlobals.currentMainBody;
        var scaled = ScaledCamera.Instance;
        ParallaxScaledBody definition;
        if (instance == null || !instance.ready || __1 != "EventHandler" || body == null || body.scaledBody == null ||
            body.bodyName != __0 || scaled == null || scaled.cam == null ||
            !CanUseDistantActiveBody(body, DiameterPixels(body, scaled.cam)) ||
            !ConfigLoader.parallaxScaledBodies.TryGetValue(__0, out definition) ||
            definition.scaledMaterial == null || definition.Loaded || definition.IsLoading ||
            !instance.HasAllMips(definition))
            return true;
        instance.deferredTerrain = body;
        Debug.Log(Log + "distant active body " + __0 + ": terrain request deferred");
        return false;
    }

    internal void UpdateTerrain()
    {
        if (deferredTerrain == null)
            return;
        var body = deferredTerrain;
        if (body != FlightGlobals.currentMainBody || !HighLogic.LoadedSceneIsFlight)
        {
            deferredTerrain = null;
            return;
        }
        var scaled = ScaledCamera.Instance;
        if (body.scaledBody != null && scaled != null && scaled.cam != null &&
            CanUseDistantActiveBody(body, DiameterPixels(body, scaled.cam)))
            return;
        deferredTerrain = null;
        Debug.Log(Log + "near terrain requested " + body.bodyName);
        Parallax.EventHandler.RequestLoad(body.bodyName, "SOE");
    }

    static bool CanUseDistantActiveBody(CelestialBody body, float diameter)
    {
        if (!HighLogic.LoadedSceneIsFlight || !FlightGlobals.ready || MapView.MapIsEnabled ||
            TimeWarp.CurrentRate != 1 || !(diameter < ReturnToDistantDiameter))
            return false;
        var vessel = FlightGlobals.ActiveVessel;
        if (vessel == null || vessel.mainBody != body)
            return false;
        double distance = body.Radius + Math.Max(1000000d, body.Radius * 3d);
        return (vessel.GetWorldPos3D() - body.position).sqrMagnitude > distance * distance;
    }

    bool UseStock(ScaledOnDemandComponent component)
    {
        var body = component.scaledBody;
        var celestial = component.celestialBody;
        if (!ready || body == null || celestial == null || !HighLogic.LoadedSceneIsFlight ||
            body.scaledMaterial == null || ParallaxScaledLoadState.IsReloading(body) || unsupported.Contains(body))
            return true;
        if (body.Loaded && !replaceDistantFullDetail)
        {
            bound.Remove(body);
            return true;
        }
        var scaled = ScaledCamera.Instance;
        bool active = celestial == FlightGlobals.currentMainBody ||
                      celestial.pqsController != null && celestial.pqsController.isActive;
        if (body.IsLoading || scaled == null || scaled.cam == null ||
            active && (!deferActiveDetail || body.Loaded))
        {
            if (replaceDistantFullDetail)
                belowDetailSince.Remove(body);
            if (body.Loaded)
                bound.Remove(body);
            return true;
        }
        float diameter = DiameterPixels(celestial, scaled.cam);
        if (active && !CanUseDistantActiveBody(celestial, diameter))
            return true;
        if (body.Loaded)
        {
            bound.Remove(body);
            if (!CanReturnToDistant(body, celestial, diameter))
                return true;
            if (body.terrainBody == null || ConfigLoader.parallaxScaledBodies.Values.Any(other =>
                other != body && ReferenceEquals(other.terrainBody, body.terrainBody)))
            {
                unsupported.Add(body);
                belowDetailSince.Remove(body);
                return true;
            }
            if (!HasAllMips(body))
                return true;
            long started = Stopwatch.GetTimestamp();
            body.Unload();
            BindMips(body, celestial, diameter);
            belowDetailSince.Remove(body);
            lastDowngradeFrame = Time.frameCount;
            double ms = (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency;
            Debug.Log(Log + "released full detail " + body.planetName + " diameterPx=" +
                      diameter.ToString("F1") + " ms=" + ms.ToString("F3"));
            return false;
        }
        if (diameter >= FullDetailDiameter)
            return true;
        if (diameter < ScaledOnDemandComponent.loadScreenSizePixels)
        {
            bound.Remove(body);
            return false;
        }
        if (bound.Contains(body))
            return false;
        if (!HasAllMips(body))
            return true;
        BindMips(body, celestial, diameter);
        return false;
    }

    bool CanReturnToDistant(ParallaxScaledBody body, CelestialBody celestial, float diameter)
    {
        var vessel = FlightGlobals.ActiveVessel;
        var next = vessel == null || vessel.orbit == null ? null : vessel.orbit.nextPatch;
        if (!FlightGlobals.ready || MapView.MapIsEnabled || diameter > ReturnToDistantDiameter ||
            diameter < ScaledOnDemandComponent.unloadScreenSizePixels ||
            (next != null && next.referenceBody == celestial))
        {
            belowDetailSince.Remove(body);
            return false;
        }
        float now = Time.realtimeSinceStartup;
        float since;
        if (!belowDetailSince.TryGetValue(body, out since))
        {
            belowDetailSince.Add(body, now);
            return false;
        }
        return now - since >= ReturnToDistantDelay && Time.frameCount != lastDowngradeFrame;
    }

    bool HasAllMips(ParallaxScaledBody body)
    {
        foreach (var entry in body.scaledMaterialParams.shaderProperties.shaderTextures)
        {
            if (textures.ContainsKey(entry.Value))
                continue;
            unsupported.Add(body);
            Debug.Log(Log + "stock " + body.planetName + " missing=" + entry.Value);
            return false;
        }
        return true;
    }

    void BindMips(ParallaxScaledBody body, CelestialBody celestial, float diameter)
    {
        var properties = body.scaledMaterialParams.shaderProperties.shaderTextures;
        foreach (var entry in properties)
        {
            var texture = textures[entry.Value];
            body.scaledMaterial.SetTexture(entry.Key, texture);
            if (entry.Key == "_HeightMap" && body.shadowCasterMaterial != null)
                body.shadowCasterMaterial.SetTexture(entry.Key, texture);
        }
        if (body.scaledMaterialParams.shaderKeywords.Contains("OCEAN") && celestial.pqsController != null)
            body.scaledMaterial.SetColor("_OceanColor", celestial.pqsController.mapOceanColor);
        bound.Add(body);
        Debug.Log(Log + "bound " + body.planetName + " slots=" + properties.Count +
                  " diameterPx=" + diameter.ToString("F1"));
    }

    static float DiameterPixels(CelestialBody body, Camera camera)
    {
        float radius = (float)body.Radius * ScaledSpace.InverseScaleFactor;
        float squaredDistance = (body.scaledBody.transform.position - camera.transform.position).sqrMagnitude;
        if (squaredDistance <= radius * radius)
            return float.PositiveInfinity;
        return radius * Screen.height / (Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * .5f) *
                                         Mathf.Sqrt(squaredDistance - radius * radius));
    }

    static bool HasShadowTextures(ParallaxScaledBody body)
    {
        return body.Loaded || current != null && current.bound.Contains(body);
    }

    static IEnumerable<CodeInstruction> KeepDistantShadows(IEnumerable<CodeInstruction> input)
    {
        var getter = AccessTools.PropertyGetter(typeof(ParallaxScaledBody), "Loaded");
        var replacement = AccessTools.DeclaredMethod(typeof(ParallaxDistantMips), "HasShadowTextures");
        var instructions = input.ToList();
        var matches = instructions.Where(instruction => instruction.Calls(getter)).ToArray();
        if (matches.Length != 1)
            throw new InvalidOperationException("Unexpected Parallax shadow load check");
        matches[0].opcode = OpCodes.Call;
        matches[0].operand = replacement;
        return instructions;
    }

    sealed class MipEntry
    {
        internal readonly string Path;
        internal readonly int Length;
        readonly long offset;
        readonly int width, height, mips, format, color, filter, aniso, wrapU, wrapV, wrapW;
        readonly float bias;
        readonly string hash;

        internal MipEntry(string row)
        {
            string[] fields = row.Split('\t');
            if (fields.Length != 16)
                throw new InvalidDataException("Malformed distant mip entry");
            Path = fields[0];
            width = Number(fields[1]);
            height = Number(fields[2]);
            mips = Number(fields[3]);
            format = Number(fields[4]);
            color = Number(fields[5]);
            filter = Number(fields[6]);
            aniso = Number(fields[7]);
            bias = float.Parse(fields[8], CultureInfo.InvariantCulture);
            wrapU = Number(fields[9]);
            wrapV = Number(fields[10]);
            wrapW = Number(fields[11]);
            offset = long.Parse(fields[12], CultureInfo.InvariantCulture);
            Length = Number(fields[13]);
            hash = fields[14];
            if (width < 1 || height < 1 || width > 4096 || height > 4096 || mips < 1 ||
                Length < 1 || Length > 32 * 1024 * 1024 || offset < 0 || hash.Length != 64)
                throw new InvalidDataException("Invalid distant mip dimensions or pack range");
        }

        static int Number(string text)
        {
            return int.Parse(text, CultureInfo.InvariantCulture);
        }

        internal byte[] Read(FileStream stream)
        {
            stream.Position = offset;
            var payload = new byte[Length];
            int received = 0;
            while (received < Length)
            {
                int count = stream.Read(payload, received, Length - received);
                if (count == 0)
                    throw new EndOfStreamException(Path);
                received += count;
            }
            Verify(payload);
            return payload;
        }

        internal void Verify(byte[] payload)
        {
            if (payload.Length != Length)
                throw new InvalidDataException("Distant mip length differs: " + Path);
            string actual = BitConverter.ToString(StockScaledTextureSource.ComputeHash(payload)).Replace("-", "");
            if (!string.Equals(actual, hash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Distant mip checksum differs: " + Path);
        }

        internal Texture2D Create(byte[] payload, bool requireExactFormat)
        {
            var requested = (TextureFormat)format;
            if (requireExactFormat && !SystemInfo.SupportsTextureFormat(requested)) return null;
            var texture = new Texture2D(width, height, requested, mips, color == 0);
            try
            {
                if (requireExactFormat && (texture.format != requested || texture.mipmapCount != mips))
                {
                    UnityEngine.Object.Destroy(texture);
                    return null;
                }
                texture.name = "SOE distant/" + Path;
                texture.filterMode = (FilterMode)filter;
                texture.anisoLevel = aniso;
                texture.mipMapBias = bias;
                texture.wrapModeU = (TextureWrapMode)wrapU;
                texture.wrapModeV = (TextureWrapMode)wrapV;
                texture.wrapModeW = (TextureWrapMode)wrapW;
                texture.LoadRawTextureData(payload);
                texture.Apply(false, true);
                return texture;
            }
            catch
            {
                UnityEngine.Object.Destroy(texture);
                throw;
            }
        }
    }
}
