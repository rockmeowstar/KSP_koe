using System;
using System.IO;
using System.Linq.Expressions;
using System.Reflection;
using Parallax;

internal static class ParallaxSettings
{
#if SOE_PARALLAX_RELEASE
    internal static string Directory;
    internal static string JoolRgba;

    internal static string Get(string key)
    {
        switch (key)
        {
            case "SOE_PARALLAX_SCATTER_RESIDENCY":
            case "SOE_PARALLAX_SHARED_SCATTER_MESHES":
            case "SOE_PARALLAX_SCATTER_SHADER_PREWARM":
            case "SOE_PARALLAX_SCATTER_BIOME_PREWARM":
            case "SOE_PARALLAX_UV_POOL_LIMIT":
            case "SOE_PARALLAX_DOWNGRADE_DISTANT":
            case "SOE_PARALLAX_ACTIVE_DISTANT":
            case "SOE_STOCK_JOOL_MATERIAL_SLOTS":
#if KOE_RETOOLED
            case "SOE_PARALLAX_STOCK_SKYBOX":
            case "SOE_PARALLAX_JOOL_PREPARE":
            case "SOE_PARALLAX_STOCK_REPLACEMENT":
                return Environment.GetEnvironmentVariable(key) == "0" ? "0" : "1";
#else
                return "1";
#endif
            case "SOE_KOPERNICUS_PQS_PREWARM":
            case "SOE_STOCK_SCALED_NATIVE_PROBE":
            case "SOE_STOCK_SCENERY_EVICTION":
            case "SOE_STOCK_FACILITY_EVICTION":
            case "SOE_STOCK_FACILITY_MASKS":
            case "SOE_STOCK_LANDMARK_EVICTION":
            case "SOE_STOCK_FALLBACK_ATLAS_EVICTION":
            case "SOE_STOCK_TERRAIN_EVICTION":
            case "SOE_STOCK_FACILITY_EFFECTS":
            case "SOE_STOCK_SLICED_SCENERY":
            case "SOE_STOCK_WATER_EFFECTS":
            case "SOE_STOCK_PQS_FAR_BUILD":
            case "SOE_STOCK_PART_TEXTURE_EVICTION":
            case "SOE_STOCK_PART_VARIANT_EVICTION":
                return "1";
            case "SOE_STOCK_SCALED_EVICTION_INDEX":
                return Path.Combine(Directory, "stock-textures.tsv");
            case "SOE_PARALLAX_DISTANT_MIPS":
#if KOE_RETOOLED
                if (Environment.GetEnvironmentVariable(key) == "0") return null;
#endif
                return SoeParallaxRelease.DistantProfileDirectory;
            case "SOE_STOCK_JOOL_RGBA":
                return JoolRgba;
            default:
                return null;
        }
    }
#else
    internal static string Get(string key)
    {
        return Environment.GetEnvironmentVariable(key);
    }
#endif
}

internal static class ParallaxScaledLoadState
{
    private static readonly Func<ParallaxScaledBody, bool> Reloading = Bind();

    internal static bool IsReloading(ParallaxScaledBody body)
    {
        return Reloading(body);
    }

    internal static void Check()
    {
        GC.KeepAlive(Reloading);
    }

    private static Func<ParallaxScaledBody, bool> Bind()
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        var type = typeof(ParallaxScaledBody);
        var field = type.GetField("texturesReloading", flags);
        if (field != null && field.FieldType == typeof(bool))
        {
            var instance = Expression.Parameter(type, "body");
            return Expression.Lambda<Func<ParallaxScaledBody, bool>>(
                Expression.Field(instance, field), instance).Compile();
        }

        foreach (var method in type.GetMethods(flags))
            if (method.Name == "ReloadTexture")
                throw new MissingFieldException(type.FullName, "texturesReloading");

        // Earlier Parallax builds expose Load and LoadAsync, both covered by IsLoading.
        return body => false;
    }
}
